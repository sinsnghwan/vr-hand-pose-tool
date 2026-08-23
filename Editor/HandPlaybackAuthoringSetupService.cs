using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

namespace VRHandPoseTool.Editor
{
    /// <summary>Tracking 촬영 환경과 별도로 Playback Hand/Animation 적용 환경을 준비합니다.</summary>
    [InitializeOnLoad]
    internal static class HandPlaybackAuthoringSetupService
    {
        const string ApprovedKey = "VRHandPoseTool.PlaybackAuthoring.Approved";

        internal struct Result
        {
            public bool success;
            public bool waitingForReload;
            public string message;
            public Transform leftPlayback;
            public Transform rightPlayback;
            public InputActionReference leftGrip;
            public InputActionReference rightGrip;
        }

        internal static event Action<Result> Completed;

        static HandPlaybackAuthoringSetupService()
        {
            EditorApplication.delayCall += () =>
            {
                if (IsApproved && HandVisualizerSampleImportService.HasPendingSetup)
                    EditorApplication.delayCall += () => RunApproved();
            };
        }

        internal static bool IsApproved => EditorPrefs.GetBool(ProjectKey, false);

        internal static Result BeginApproved()
        {
            EditorPrefs.SetBool(ProjectKey, true);
            return RunApproved();
        }

        internal static Result RunApproved()
        {
            if (!IsApproved) return Publish(new Result { message = "승인된 재생 손 설정 작업이 없습니다." });
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return Publish(new Result { message = "재생 손 설정은 Edit Mode에서 실행하세요." });

            var left = HandSelectedHandFullPrepService.RunFullPrep(HandSide.Left);
            if (left.importInProgress || left.needsManualContinue)
                return Publish(new Result { waitingForReload = true, message = left.message });
            if (!left.success) return Publish(new Result { message = "Left 재생 손 설정 실패: " + left.message });

            var right = HandSelectedHandFullPrepService.RunFullPrep(HandSide.Right);
            if (right.importInProgress || right.needsManualContinue)
                return Publish(new Result { waitingForReload = true, message = right.message });
            if (!right.success) return Publish(new Result { message = "Right 재생 손 설정 실패: " + right.message });

            EditorPrefs.DeleteKey(ProjectKey);
            return Publish(new Result
            {
                success = true,
                message = "Left/Right Playback Hand와 Animator, Grip Driver, InputActionManager 준비가 완료되었습니다. Open/Grip 촬영 후 AnimationClip과 Controller가 자동 연결됩니다.",
                leftPlayback = left.playbackHandRoot,
                rightPlayback = right.playbackHandRoot,
                leftGrip = left.gripInputAction,
                rightGrip = right.gripInputAction,
            });
        }

        static Result Publish(Result result)
        {
            Completed?.Invoke(result);
            return result;
        }

        static string ProjectKey => ApprovedKey + "." + Application.dataPath.GetHashCode();
    }
}
