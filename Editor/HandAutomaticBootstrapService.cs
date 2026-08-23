using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.XR.CoreUtils;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// 촬영 창에서 사용하는 비파괴 자동 준비/복구 워크플로입니다.
    /// 기존 Scene 구성을 우선 재사용하며, 명확히 안전한 단일 해법만 자동 적용합니다.
    /// </summary>
    [InitializeOnLoad]
    public static class HandAutomaticBootstrapService
    {
        const string ResumeKey = "VRHandPoseTool.AutomaticBootstrap.Resume";
        const string ApprovalKey = "VRHandPoseTool.AutomaticBootstrap.Approved";
        const string ApprovedLeftKey = "VRHandPoseTool.AutomaticBootstrap.Approved.Left";
        const string ApprovedRightKey = "VRHandPoseTool.AutomaticBootstrap.Approved.Right";
        const string ApprovedOriginKey = "VRHandPoseTool.AutomaticBootstrap.Approved.Origin";
        const string XrOriginName = "XR Origin (VR Hand Pose Tool)";
        const string CameraOffsetName = "Camera Offset";

        public enum Step
        {
            InspectPackages,
            InspectProvider,
            EnsureXrOrigin,
            EnsureLeftHand,
            EnsureRightHand,
            Ready,
            WaitingForDomainReload,
            Blocked,
        }

        public readonly struct Plan
        {
            public readonly bool ensureLeft;
            public readonly bool ensureRight;
            public readonly bool allowCreateXrOrigin;

            public Plan(bool ensureLeft, bool ensureRight, bool allowCreateXrOrigin = true)
            {
                this.ensureLeft = ensureLeft;
                this.ensureRight = ensureRight;
                this.allowCreateXrOrigin = allowCreateXrOrigin;
            }

            public static Plan Both => new(true, true);
        }

        public struct Result
        {
            public bool success;
            public bool changed;
            public bool waitingForDomainReload;
            public bool requiresUserApproval;
            public Step step;
            public float progress;
            public string message;
            public Transform leftTracking;
            public Transform rightTracking;
            public Transform leftPlayback;
            public Transform rightPlayback;
            public UnityEngine.InputSystem.InputActionReference leftGripAction;
            public UnityEngine.InputSystem.InputActionReference rightGripAction;
        }

        public static event Action<Result> Completed;
        public static Result LastResult { get; private set; }
        internal static bool HasApprovedWork => EditorPrefs.GetBool(ProjectKey(ApprovalKey), false);
        static bool s_Running;

        static HandAutomaticBootstrapService()
        {
            EditorApplication.delayCall += ResumeIfNeeded;
        }

        public struct Preview
        {
            public bool existingCaptureAvailable;
            public string summary;
        }

        /// <summary>Scene, Asset, Package, Project Settings를 변경하지 않는 계획 검사입니다.</summary>
        public static Preview InspectReadOnly()
        {
            var preflight = HandCapturePreflightService.Evaluate();
            var left = HandPoseTrackedHandFinder.FindTrackedHand(HandSide.Left);
            var right = HandPoseTrackedHandFinder.FindTrackedHand(HandSide.Right);
            var existing = left.success || right.success;
            var missing = new List<string>();
            if (!preflight.packageInstalled) missing.Add("XR Hands 패키지");
            if (!preflight.providerAvailable) missing.Add("Hand Tracking Provider");
            if (!preflight.xrOriginPresent) missing.Add("XR Origin");
            if (!left.success) missing.Add("Left Tracking Hand");
            if (!right.success) missing.Add("Right Tracking Hand");
            return new Preview
            {
                existingCaptureAvailable = existing,
                summary = existing
                    ? "기존 촬영 환경 사용 가능"
                    : missing.Count == 0
                        ? "기존 촬영 손을 찾지 못했습니다."
                        : "부족한 설정: " + string.Join(", ", missing),
            };
        }

        public static Result BeginApproved(Plan plan)
        {
            EditorPrefs.SetBool(ProjectKey(ApprovalKey), true);
            EditorPrefs.SetBool(ProjectKey(ApprovedLeftKey), plan.ensureLeft);
            EditorPrefs.SetBool(ProjectKey(ApprovedRightKey), plan.ensureRight);
            EditorPrefs.SetBool(ProjectKey(ApprovedOriginKey), plan.allowCreateXrOrigin);
            return Run(plan);
        }

        public static Result ResumeApproved()
        {
            if (!HasApprovedWork)
                return Blocked("승인된 촬영 환경 설정 작업이 없습니다.");
            return Run(new Plan(
                EditorPrefs.GetBool(ProjectKey(ApprovedLeftKey), true),
                EditorPrefs.GetBool(ProjectKey(ApprovedRightKey), true),
                EditorPrefs.GetBool(ProjectKey(ApprovedOriginKey), true)));
        }

        public static Result Run(Plan plan)
        {
            if (s_Running) return LastResult;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return Publish(Blocked("자동 준비는 Edit Mode에서 실행됩니다. Play Mode를 종료하면 자동 재개합니다."));

            s_Running = true;
            Undo.IncrementCurrentGroup();
            var undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("VR Hand Pose Tool Automatic Bootstrap");
            try
            {
                var package = XrHandsPackageResolver.ResolveInstalled();
                if (!package.success)
                    return Publish(Blocked(package.message, Step.InspectPackages, 0.08f));

                var provider = HandTrackingProviderBootstrapService.Ensure();
                if (!provider.success)
                {
                    var waiting = provider.resumeRequired && !provider.requiresApproval;
                    if (waiting) SessionState.SetBool(ResumeKey, true);
                    return Publish(new Result
                    {
                        success = false,
                        changed = provider.changed,
                        waitingForDomainReload = waiting,
                        requiresUserApproval = provider.requiresApproval,
                        step = waiting ? Step.WaitingForDomainReload : Step.Blocked,
                        progress = 0.08f + provider.progress * 0.12f,
                        message = provider.message,
                    });
                }

                if (!TryEnsureXrOrigin(plan.allowCreateXrOrigin, out var originChanged, out var originError))
                    return Publish(Blocked(originError, Step.EnsureXrOrigin, 0.25f));

                var result = new Result { changed = originChanged, progress = 0.25f };
                if (plan.ensureLeft && !PrepareHand(HandSide.Left, ref result))
                    return FinishFailure(result, undoGroup);
                if (result.waitingForDomainReload) return Publish(result);

                if (plan.ensureRight && !PrepareHand(HandSide.Right, ref result))
                    return FinishFailure(result, undoGroup);
                if (result.waitingForDomainReload) return Publish(result);

                if (plan.ensureLeft && !ValidatePreparedTrackingHand(
                        HandSide.Left, result.leftTracking, out var leftValidation))
                {
                    result.message = leftValidation;
                    return FinishFailure(result, undoGroup);
                }
                if (plan.ensureRight && !ValidatePreparedTrackingHand(
                        HandSide.Right, result.rightTracking, out var rightValidation))
                {
                    result.message = rightValidation;
                    return FinishFailure(result, undoGroup);
                }

                Undo.CollapseUndoOperations(undoGroup);
                if (result.changed)
                    EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                SessionState.EraseBool(ResumeKey);
                EditorPrefs.DeleteKey(ProjectKey(ApprovalKey));
                EditorPrefs.DeleteKey(ProjectKey(ApprovedLeftKey));
                EditorPrefs.DeleteKey(ProjectKey(ApprovedRightKey));
                EditorPrefs.DeleteKey(ProjectKey(ApprovedOriginKey));
                result.success = true;
                result.step = Step.Ready;
                result.progress = 1f;
                result.message = "Left/Right Tracking Hand 촬영 환경이 완료되었습니다. Play Mode에서 자세를 만든 뒤 F5/F6/F7로 촬영하세요.";
                return Publish(result);
            }
            catch (Exception exception)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                return Publish(Blocked("자동 준비 중 변경을 되돌렸습니다: " + exception.Message));
            }
            finally
            {
                s_Running = false;
            }
        }

        static bool PrepareHand(HandSide side, ref Result result)
        {
            result.step = side == HandSide.Left ? Step.EnsureLeftHand : Step.EnsureRightHand;
            result.progress = side == HandSide.Left ? 0.45f : 0.75f;
            var prep = HandTrackingCaptureEnvironmentSetupService.Ensure(side);
            if (prep.waitingForDomainReload)
            {
                SessionState.SetBool(ResumeKey, true);
                result.waitingForDomainReload = true;
                result.step = Step.WaitingForDomainReload;
                result.message = prep.message;
                return true;
            }
            if (!prep.success)
            {
                result.message = prep.message;
                result.step = Step.Blocked;
                return false;
            }

            result.changed = true;
            if (side == HandSide.Left)
            {
                result.leftTracking = prep.trackingHandRoot;
            }
            else
            {
                result.rightTracking = prep.trackingHandRoot;
            }
            return true;
        }

        static Result FinishFailure(Result result, int undoGroup)
        {
            Undo.RevertAllDownToGroup(undoGroup);
            result.success = false;
            result.changed = false;
            result.step = Step.Blocked;
            result.message = "자동 준비를 완료하지 못해 이번 실행에서 만든 Scene 변경을 되돌렸습니다.\n" + result.message;
            return Publish(result);
        }

        static bool ValidatePreparedTrackingHand(
            HandSide side,
            Transform tracking,
            out string message)
        {
            var trackingError = tracking == null ? "Tracking Hand가 없습니다." : null;
            if (tracking == null || !HandTrackingHandSetupService.TryValidateTrackingInstance(
                    tracking.gameObject, side, out trackingError))
            {
                message = $"{HandSideUtility.GetLabel(side)} Tracking Hand 준비 검증 실패: {trackingError}";
                return false;
            }
            message = null;
            return true;
        }

        internal static bool TryEnsureXrOrigin(bool allowCreate, out bool changed, out string error)
        {
            changed = false;
            error = null;
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
            {
                error = "활성 Scene이 없습니다.";
                return false;
            }

            var origins = new List<XROrigin>();
            foreach (var root in scene.GetRootGameObjects())
                origins.AddRange(root.GetComponentsInChildren<XROrigin>(true));
            origins.RemoveAll(x => x == null || x.gameObject.scene != scene);
            if (origins.Count > 1)
            {
                error = $"활성 Scene에 XR Origin이 {origins.Count}개 있어 안전하게 하나를 선택할 수 없습니다. 사용할 XR Origin 하나만 남겨 주세요.";
                return false;
            }
            if (origins.Count == 1)
            {
                if (origins[0].CameraFloorOffsetObject == null)
                {
                    error = "기존 XR Origin의 Camera Floor Offset Object가 비어 있습니다. 기존 구성을 임의로 교체하지 않습니다.";
                    return false;
                }
                return true;
            }
            if (!allowCreate)
            {
                error = "XR Origin이 없습니다.";
                return false;
            }

            var originObject = new GameObject(XrOriginName);
            Undo.RegisterCreatedObjectUndo(originObject, "Create XR Origin");
            SceneManager.MoveGameObjectToScene(originObject, scene);
            var origin = Undo.AddComponent<XROrigin>(originObject);
            var offset = new GameObject(CameraOffsetName);
            Undo.RegisterCreatedObjectUndo(offset, "Create Camera Offset");
            offset.transform.SetParent(originObject.transform, false);
            origin.CameraFloorOffsetObject = offset;
            changed = true;
            return true;
        }

        static void ResumeIfNeeded()
        {
            if (!HasApprovedWork) return;
            if (!SessionState.GetBool(ResumeKey, false) && !HandVisualizerSampleImportService.HasPendingSetup)
                return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            EditorApplication.delayCall += () => ResumeApproved();
        }

        static Result Blocked(string message, Step step = Step.Blocked, float progress = 0f) =>
            new() { success = false, step = step, progress = progress, message = message };

        static Result Publish(Result result)
        {
            LastResult = result;
            Completed?.Invoke(result);
            return result;
        }

        static string ProjectKey(string suffix) => suffix + "." + Application.dataPath.GetHashCode();
    }
}
