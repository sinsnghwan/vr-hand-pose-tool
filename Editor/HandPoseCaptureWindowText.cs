using UnityEditor;
using UnityEngine;

namespace VRHandPoseTool.Editor
{
    /// <summary>Workflow 상태를 사용자 화면용 문구로 변환합니다.</summary>
    internal static class HandPoseCaptureWindowText
    {
        internal readonly struct Status
        {
            public readonly string message;
            public readonly MessageType messageType;

            public Status(string message, MessageType messageType)
            {
                this.message = message;
                this.messageType = messageType;
            }
        }

        static readonly HandCaptureDelay[] Delays =
        {
            HandCaptureDelay.Immediate,
            HandCaptureDelay.ThreeSeconds,
            HandCaptureDelay.FiveSeconds,
            HandCaptureDelay.TenSeconds,
        };

        internal static readonly string[] DelayLabels = { "즉시", "3초 후", "5초 후", "10초 후" };

        internal static GUIStyle ShortcutBadgeStyle => new(EditorStyles.miniButton)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold,
        };

        internal static int DelayIndex(HandCaptureDelay delay)
        {
            for (var i = 0; i < Delays.Length; i++)
                if (Delays[i] == delay) return i;
            return 0;
        }

        internal static HandCaptureDelay DelayAt(int index) =>
            Delays[Mathf.Clamp(index, 0, Delays.Length - 1)];

        internal static string SelectionLabel(HandCaptureSelection? selection) => selection switch
        {
            HandCaptureSelection.Left => "왼손",
            HandCaptureSelection.Right => "오른손",
            HandCaptureSelection.Both => "양손",
            _ => "촬영할 때 선택",
        };

        internal static Status BuildStatus(
            HandPoseWorkflowMode mode,
            HandPoseWorkflowPhase phase,
            HandCaptureSelection? selection,
            HandCaptureShortcutScheduler scheduler,
            double now,
            GameObject target,
            HandObjectGrabCaptureSource objectGrabCaptureSource = HandObjectGrabCaptureSource.TrackingHands,
            bool waitsForRuntimeObject = false)
        {
            if (scheduler != null && scheduler.IsPending)
            {
                var seconds = Mathf.CeilToInt((float)scheduler.RemainingSeconds(now));
                return new Status(
                    $"진행 중 · {seconds}초 후 {SelectionLabel(scheduler.Selection)} 자세를 촬영합니다. Esc로 취소할 수 있습니다.",
                    MessageType.Info);
            }

            if (phase == HandPoseWorkflowPhase.Failed)
                return new Status(
                    mode == HandPoseWorkflowMode.BasicOpenGrip
                        ? "확인 필요 · 손을 찾지 못했거나 촬영 준비가 되지 않았습니다. 손이 보이는지 확인한 뒤 다시 촬영하세요."
                        : "확인 필요 · 대상 물체 또는 손을 찾지 못했습니다. 선택 상태를 확인하세요.",
                    MessageType.Error);

            if (phase == HandPoseWorkflowPhase.Applying)
                return new Status("진행 중 · 촬영한 결과를 적용하고 있습니다.", MessageType.Info);

            if (phase == HandPoseWorkflowPhase.Completed)
                return new Status(
                    mode == HandPoseWorkflowMode.BasicOpenGrip
                        ? $"완료 · {SelectionLabel(selection)} Open/Grip 애니메이션이 완성되었습니다."
                        : EditorApplication.isPlaying
                            ? objectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands
                                ? $"촬영 완료 · {SelectionLabel(selection)} 손 Ghost를 현재 실제 물체에 즉시 표시했습니다. Play Mode 종료 후 다음 실행용 연결도 저장합니다."
                                : $"촬영 완료 · {SelectionLabel(selection)} 자세를 저장했습니다. Play Mode를 종료하면 자동 적용합니다."
                            : $"완료 · {SelectionLabel(selection)} 잡기 자세와 고스트가 적용되었습니다.",
                    MessageType.Info);

            if (!EditorApplication.isPlaying)
            {
                if (mode == HandPoseWorkflowMode.ObjectGrabPose
                    && target == null
                    && !waitsForRuntimeObject)
                    return new Status("대기 · 잡기 자세를 적용할 물체를 선택하세요.", MessageType.Info);
                if (mode == HandPoseWorkflowMode.ObjectGrabPose
                    && objectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands)
                {
                    return new Status(
                        waitsForRuntimeObject
                            ? "대기 · Scene 손과 런타임 물체 탐색 부모를 확인한 뒤 Play Mode를 시작하세요. 실제 물체는 Play 중 감지합니다."
                            : "대기 · Scene 손 Root를 지정한 뒤 Play Mode를 시작하세요.",
                        MessageType.Info);
                }
                return new Status(
                    mode == HandPoseWorkflowMode.BasicOpenGrip
                        ? "대기 · Play Mode를 시작하면 손을 자동으로 찾습니다."
                        : "대기 · 물체를 선택한 뒤 Play Mode를 시작하세요.",
                    MessageType.Info);
            }

            if (mode == HandPoseWorkflowMode.ObjectGrabPose && target == null)
                return new Status(
                    waitsForRuntimeObject
                        ? "대기 · 저장 부모 아래에 생성된 Grab 물체를 기다리는 중입니다. 여러 개면 실제 물체를 선택해 연결하세요."
                        : "확인 필요 · 잡기 자세를 적용할 물체를 선택하세요.",
                    waitsForRuntimeObject ? MessageType.Info : MessageType.Warning);

            if (mode == HandPoseWorkflowMode.ObjectGrabPose
                && objectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands)
            {
                return new Status(
                    "대기 · 지정한 Scene 손으로 물체를 잡는 자세를 만든 뒤 촬영하세요. " +
                    "촬영 버튼을 누르면 현재 실제 물체에 손 Ghost가 즉시 표시됩니다.",
                    MessageType.Info);
            }

            return new Status(
                mode == HandPoseWorkflowMode.BasicOpenGrip
                    ? phase == HandPoseWorkflowPhase.AwaitingGrip
                        ? "대기 · 같은 손으로 잡은 자세를 만든 뒤 다시 촬영하세요."
                        : "대기 · 손을 편 상태로 만든 뒤 촬영하세요."
                    : "대기 · 물체를 잡을 손 모양을 만든 뒤 촬영하세요.",
                MessageType.Info);
        }
    }
}
