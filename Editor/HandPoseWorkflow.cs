using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    public enum HandPoseWorkflowMode { BasicOpenGrip, ObjectGrabPose }
    public enum HandPoseWorkflowPhase { Idle, AwaitingOpen, AwaitingGrip, Applying, Completed, Failed }
    public enum HandObjectGrabCaptureSource { TrackingHands, SceneHands }

    /// <summary>단일 화면에서 사용하는 캡처 세션과 자동 후처리 실행기.</summary>
    public sealed class HandPoseWorkflow
    {
        public HandPoseWorkflowMode Mode { get; private set; }
        public HandPoseWorkflowPhase Phase { get; private set; } = HandPoseWorkflowPhase.Idle;
        public HandCaptureSelection? SessionSelection { get; private set; }
        public string Message { get; private set; } = "Play를 실행하고 Open Pose를 만든 뒤 촬영하세요.";
        public bool HasError => Phase == HandPoseWorkflowPhase.Failed;

        readonly Dictionary<HandSide, XRHandPoseAsset> m_Open = new();
        readonly Dictionary<HandSide, XRHandPoseAsset> m_Grip = new();
        readonly Dictionary<HandSide, HandGrabPoseRecord> m_Records = new();

        public void SetMode(HandPoseWorkflowMode mode)
        {
            if (Mode == mode) return;
            Mode = mode;
            Reset("모드가 변경되어 예약과 현재 캡처 세션을 취소했습니다.");
        }

        public void Reset(string message = null)
        {
            Phase = HandPoseWorkflowPhase.Idle;
            SessionSelection = null;
            Message = message ?? (Mode == HandPoseWorkflowMode.BasicOpenGrip
                ? "Play를 실행하고 Open Pose를 만든 뒤 F5/F6/F7로 촬영하세요."
                : "Target을 선택하고 Play에서 잡기 Pose를 만든 뒤 F5/F6/F7로 촬영하세요.");
        }

        public bool CanUseSelection(HandCaptureSelection selection, out string reason)
        {
            if (Mode == HandPoseWorkflowMode.BasicOpenGrip
                && Phase == HandPoseWorkflowPhase.AwaitingGrip
                && SessionSelection != selection)
            {
                reason = $"현재 {SessionSelection} Grip 촬영을 기다리고 있습니다. 같은 단축키를 사용하세요.";
                return false;
            }
            reason = null;
            return true;
        }

        public bool PrepareMode2Target(GameObject target)
        {
            if (target == null) return Fail("Target을 선택하세요.");
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return true;
            var setup = HandGrabTargetResolver.TryEnsureGrabConfiguration(target, null);
            if (!setup.success) return Fail(setup.message);
            Message = setup.changed
                ? "Target Grab 구성을 준비했습니다. Play를 실행하고 Pose를 만드세요."
                : "기존 Target Grab 구성을 재사용합니다. Play를 실행하고 Pose를 만드세요.";
            if (Phase == HandPoseWorkflowPhase.Failed) Phase = HandPoseWorkflowPhase.Idle;
            return true;
        }

        public bool Capture(
            HandCaptureSelection selection,
            Transform leftTracking,
            Transform rightTracking,
            GameObject target,
            Transform leftPlayback,
            Transform rightPlayback,
            InputActionReference leftGripAction,
            InputActionReference rightGripAction,
            HandObjectGrabCaptureSource objectGrabCaptureSource = HandObjectGrabCaptureSource.TrackingHands,
            Transform leftSceneHand = null,
            Transform rightSceneHand = null,
            GameObject runtimeObjectGhostAnchor = null,
            string leftRuntimeObjectGhostAnchorLocatorJson = null,
            string rightRuntimeObjectGhostAnchorLocatorJson = null)
        {
            if (!CanUseSelection(selection, out var reason)) return Fail(reason);
            if (Mode == HandPoseWorkflowMode.BasicOpenGrip)
            {
                if (!EditorApplication.isPlaying) return Fail("촬영은 Play Mode에서만 가능합니다.");
                return CaptureMode1(
                    selection,
                    leftTracking,
                    rightTracking,
                    leftPlayback,
                    rightPlayback,
                    leftGripAction,
                    rightGripAction);
            }

            return objectGrabCaptureSource == HandObjectGrabCaptureSource.SceneHands
                ? CaptureMode2FromSceneHands(
                    selection,
                    leftSceneHand,
                    rightSceneHand,
                    target,
                    runtimeObjectGhostAnchor,
                    leftRuntimeObjectGhostAnchorLocatorJson,
                    rightRuntimeObjectGhostAnchorLocatorJson)
                : CaptureMode2FromTrackingHands(selection, leftTracking, rightTracking, target);
        }

        bool CaptureMode1(
            HandCaptureSelection selection, Transform left, Transform right,
            Transform leftPlayback, Transform rightPlayback,
            InputActionReference leftAction, InputActionReference rightAction)
        {
            var sides = HandCaptureSelectionPolicy.GetSides(selection);
            var roots = new Dictionary<HandSide, Transform> { [HandSide.Left] = left, [HandSide.Right] = right };
            foreach (var side in sides)
            {
                var readiness = HandPoseCaptureService.EvaluateReadiness(roots[side], null, side);
                if (!readiness.canCapture)
                    return Fail($"{side} 촬영 준비 실패: {string.Join(" / ", readiness.blockers)}");
            }

            var isOpen = Phase != HandPoseWorkflowPhase.AwaitingGrip;
            var captures = new Dictionary<HandSide, HandPoseCaptureResult>();
            foreach (var side in sides)
            {
                var root = roots[side];
                captures[side] = HandPoseCaptureService.Capture(
                    root, root.GetComponent<XRHandSkeletonDriver>(), root.GetComponent<XRHandTrackingEvents>(),
                    null, isOpen ? HandSideUtility.GetOpenPoseName(side) : HandSideUtility.GetGrabPoseName(side), side);
                if (!captures[side].success)
                    return Fail($"{side} 촬영 실패: {captures[side].message}");
            }

            var saved = new Dictionary<HandSide, XRHandPoseAsset>();
            foreach (var side in sides)
            {
                var save = HandPoseAssetFactory.SavePoseAsset(captures[side],
                    isOpen ? HandSideUtility.GetOpenPoseName(side) : HandSideUtility.GetGrabPoseName(side));
                if (!save.success) return Fail(save.message);
                saved[side] = save.asset;
            }

            if (isOpen)
            {
                foreach (var pair in saved) m_Open[pair.Key] = pair.Value;
                SessionSelection = selection;
                Phase = HandPoseWorkflowPhase.AwaitingGrip;
                Message = $"{selection} Open 저장 완료. 같은 단축키로 Grip Pose를 촬영하세요.";
                return true;
            }

            foreach (var pair in saved) m_Grip[pair.Key] = pair.Value;
            Phase = HandPoseWorkflowPhase.Applying;
            foreach (var side in sides)
            {
                var openClip = HandPoseAnimationClipExporter.ExportPoseAsset(m_Open[side], HandSideUtility.GetOpenPoseName(side));
                var gripClip = HandPoseAnimationClipExporter.ExportPoseAsset(m_Grip[side], HandSideUtility.GetGrabPoseName(side));
                if (!openClip.success || !gripClip.success)
                    return Fail(openClip.success ? gripClip.message : openClip.message);

                var playback = side == HandSide.Left ? leftPlayback : rightPlayback;
                var action = side == HandSide.Left ? leftAction : rightAction;
                if (playback != null)
                {
                    var controller = HandAnimatorControllerSetupService.CreateOrConnect(side, playback, openClip.clip, gripClip.clip);
                    if (!controller.success) return Fail(controller.message);
                    if (action != null)
                    {
                        var setup = HandPoseControllerHandSetupService.ApplySetup(
                            playback, controller.controller, action, "Grip", true, 12f, side);
                        if (!setup.success) return Fail(setup.message);
                    }
                }
            }
            Phase = HandPoseWorkflowPhase.Completed;
            SessionSelection = null;
            Message = $"{selection} Open/Grip 생성과 적용이 완료되었습니다.";
            return true;
        }

        bool CaptureMode2FromTrackingHands(
            HandCaptureSelection selection,
            Transform left,
            Transform right,
            GameObject target)
        {
            if (!EditorApplication.isPlaying)
                return Fail("XR 추적 손 촬영은 Play Mode에서만 가능합니다.");
            if (target == null) return Fail("Target을 선택하세요.");
            var sides = HandCaptureSelectionPolicy.GetSides(selection);
            var roots = new Dictionary<HandSide, Transform> { [HandSide.Left] = left, [HandSide.Right] = right };
            foreach (var side in sides)
            {
                var ready = HandGrabPoseCaptureService.EvaluateTrackingReadiness(side, roots[side], target);
                if (!ready.canCapture)
                    return Fail($"{side} 촬영 준비 실패: {string.Join(" / ", ready.blockers)}");
            }
            var newRecords = new Dictionary<HandSide, HandGrabPoseRecord>();
            foreach (var side in sides)
            {
                var captured = HandGrabPoseCaptureService.CaptureAndSaveFromTrackingHand(side, roots[side], target);
                if (!captured.success) return Fail(captured.message);
                newRecords[side] = captured.saveResult.asset;
            }
            foreach (var pair in newRecords) m_Records[pair.Key] = pair.Value;
            Phase = HandPoseWorkflowPhase.Completed;
            Message = $"{selection} Record 저장 완료. Play 종료 후 Attach/Binding/Ghost를 자동 적용합니다.";
            return true;
        }

        bool CaptureMode2FromSceneHands(
            HandCaptureSelection selection,
            Transform left,
            Transform right,
            GameObject target,
            GameObject runtimeObjectGhostAnchor,
            string leftRuntimeObjectGhostAnchorLocatorJson,
            string rightRuntimeObjectGhostAnchorLocatorJson)
        {
            if (!EditorApplication.isPlaying)
                return Fail("Scene 손 촬영은 Play Mode에서만 가능합니다.");
            if (target == null) return Fail("Target을 선택하세요.");

            var sides = HandCaptureSelectionPolicy.GetSides(selection);
            var roots = new Dictionary<HandSide, Transform>
            {
                [HandSide.Left] = left,
                [HandSide.Right] = right,
            };

            foreach (var side in sides)
            {
                var ready = HandGrabPoseCaptureService.EvaluateSceneHandReadiness(side, roots[side], target);
                if (!ready.canCapture)
                    return Fail($"{side} Scene 손 촬영 준비 실패: {string.Join(" / ", ready.blockers)}");
            }

            var newRecords = new Dictionary<HandSide, HandGrabPoseRecord>();
            var captureMessages = new List<string>();
            foreach (var side in sides)
            {
                var anchorLocatorJson = side == HandSide.Left
                    ? leftRuntimeObjectGhostAnchorLocatorJson
                    : rightRuntimeObjectGhostAnchorLocatorJson;
                var captured = HandGrabPoseCaptureService.CaptureAndSaveFromSceneHand(
                    side,
                    roots[side],
                    target,
                    runtimeObjectGhostAnchor,
                    anchorLocatorJson);
                if (!captured.success)
                    return Fail($"{side} Scene 손 촬영 실패: {captured.message}");
                newRecords[side] = captured.saveResult.asset;
                captureMessages.Add(
                    $"[{HandSideUtility.GetLabel(side)} 촬영 결과]\n{captured.message}");
            }

            foreach (var pair in newRecords) m_Records[pair.Key] = pair.Value;
            Phase = HandPoseWorkflowPhase.Completed;
            SessionSelection = selection;
            Message =
                $"{selection} Scene 손 촬영 완료. 현재 Play Mode의 실제 물체에 손 Ghost를 즉시 표시했습니다.\n" +
                (runtimeObjectGhostAnchor != null
                    ? "Play Mode를 종료하면 다음 실행에서도 자동 생성되도록 연결 설정을 저장합니다."
                    : "Play Mode를 종료하면 Attach/Binding/Ghost를 자동 적용합니다.") +
                "\n\n" + string.Join("\n\n", captureMessages);
            return true;
        }

        public void FinalizeMode2(GameObject target, Transform leftPlayback, Transform rightPlayback)
        {
            FinalizeMode2(target, leftPlayback, rightPlayback, null, null);
        }

        public void FinalizeMode2(
            GameObject target,
            Transform leftPlayback,
            Transform rightPlayback,
            Transform leftSceneHand,
            Transform rightSceneHand)
        {
            if (Mode != HandPoseWorkflowMode.ObjectGrabPose || target == null || m_Records.Count == 0) return;
            foreach (var pair in m_Records)
            {
                if (!HandGrabPosePendingApplyBridge.TryApplyRecordToTargetNow(target, pair.Key, pair.Value, true, out var applyMessage))
                { Fail(applyMessage); return; }
                var usesSceneHand = string.Equals(
                    pair.Value.CaptureSource,
                    HandGrabPoseCaptureService.CaptureSourceSceneHand,
                    StringComparison.Ordinal);
                var playback = usesSceneHand
                    ? pair.Key == HandSide.Left ? leftSceneHand : rightSceneHand
                    : pair.Key == HandSide.Left ? leftPlayback : rightPlayback;
                if (playback == null)
                {
                    Fail(usesSceneHand
                        ? $"{pair.Key} Scene 손 Root를 Play 종료 후 복원하지 못했습니다."
                        : $"{pair.Key} Playback Hand를 찾지 못했습니다.");
                    return;
                }
                var ghost = HandGhostPreviewService.CreateOrUpdateGhostFromRecord(
                    target, playback, pair.Value, HandGhostAppearanceSettings.Default, pair.Key);
                if (!ghost.success) { Fail(ghost.message); return; }
            }
            Phase = HandPoseWorkflowPhase.Completed;
            Message = "Attach, Binding, Runtime, Ghost 자동 적용과 검증이 완료되었습니다.";
        }

        bool Fail(string message) { Phase = HandPoseWorkflowPhase.Failed; Message = message; return false; }
    }
}
