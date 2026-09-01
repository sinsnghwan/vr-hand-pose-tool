using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Hands;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// 2차 모드에서 Ghost 원본으로 사용할 Edit Mode Playback Hand를 손별로 해석합니다.
    /// Tracking Hand, Runtime Clone, Ghost, 반대 손은 영구 원본으로 허용하지 않습니다.
    /// </summary>
    internal static class HandMode2PlaybackHandResolver
    {
        internal enum ResolveSource
        {
            None = 0,
            AssignedRoot = 1,
            Mode1Root = 2,
            StoredLocator = 3,
            SceneFinder = 4,
            PlaybackSetup = 5,
        }

        internal struct Result
        {
            public bool success;
            public Transform handRoot;
            public ResolveSource source;
            public string message;
            public HandSkeletonValidationResult skeletonValidation;
        }

        internal struct GhostReadiness
        {
            public bool bindingExists;
            public bool recordConnected;
            public bool recordValid;
            public bool playbackHandValid;
            public bool canCreate;
            public HandGrabPoseBinding binding;
            public HandGrabPoseRecord record;
            public Result playbackValidation;
            public string message;
        }

        internal static Result Resolve(
            HandSide handSide,
            Transform assignedRoot,
            Transform mode1Root,
            bool allowSafeSetup,
            Transform placementParent = null)
        {
            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                return Failed("Edit Mode에서만 Playback/Ghost Source Hand를 해석할 수 있습니다.");

            TryAccept(assignedRoot, handSide, ResolveSource.AssignedRoot, out var assigned);
            if (assigned.success)
                return assigned;

            TryAccept(mode1Root, handSide, ResolveSource.Mode1Root, out var mode1);
            if (mode1.success)
                return mode1;

            if (HandSceneObjectLocator.TryGetStored(
                    handSide,
                    SceneObjectLocatorRole.PlaybackHandRoot,
                    out var locator))
            {
                var restored = HandSceneObjectLocator.Resolve(
                    locator,
                    handSide,
                    SceneObjectLocatorRole.PlaybackHandRoot,
                    allowPlaybackFinderFallback: true,
                    allowOpenSceneAdditively: true);
                if (restored.success
                    && TryAccept(restored.transform, handSide, ResolveSource.StoredLocator, out var located))
                {
                    located.message =
                        $"{HandSideUtility.GetLabel(handSide)} Playback Hand 자동 복원 완료 " +
                        $"({restored.resolveMethod}): {HandPoseCaptureService.GetHierarchyPath(located.handRoot)}";
                    return located;
                }

                HandSceneObjectLocator.ClearStored(handSide, SceneObjectLocatorRole.PlaybackHandRoot);
            }

            var find = HandPlaybackHandFinder.FindPlaybackHand(handSide);
            if (find.success
                && TryAccept(find.handRoot, handSide, ResolveSource.SceneFinder, out var found))
            {
                CaptureLocator(found.handRoot, handSide);
                found.message =
                    $"{HandSideUtility.GetLabel(handSide)} Playback Hand 자동 탐색 완료: " +
                    HandPoseCaptureService.GetHierarchyPath(found.handRoot);
                return found;
            }

            if (!allowSafeSetup)
                return Failed(BuildFindFailure(handSide, assigned, mode1, find.message));

            var activeScene = SceneManager.GetActiveScene();
            var safeParent = placementParent;
            if (safeParent == null)
            {
                // Selection이 Target인 경우 Target 아래에 Controller Hand가 생기지 않도록
                // 자동 생성 경로에서는 XR Origin만 안전한 부모로 인정합니다.
                var parent = HandPlaybackSetupService.ResolveFromXROriginOnly(activeScene);
                if (!parent.success || parent.parent == null)
                {
                    return Failed(
                        BuildFindFailure(handSide, assigned, mode1, find.message) +
                        "\n공식 Playback Hand 자동 준비 실패: " + parent.message);
                }

                safeParent = parent.parent;
            }

            var setup = HandPlaybackSetupService.SetupPlaybackHand(handSide, safeParent);
            TryAccept(setup.handRoot, handSide, ResolveSource.PlaybackSetup, out var created);
            if (!setup.success || !created.success)
            {
                return Failed(
                    BuildFindFailure(handSide, assigned, mode1, find.message) +
                    "\n공식 Playback Hand 자동 준비 실패: " +
                    (setup.message ?? created.message ?? "알 수 없는 오류"));
            }

            CaptureLocator(created.handRoot, handSide);
            created.message =
                $"{HandSideUtility.GetLabel(handSide)} Playback Hand 자동 준비 완료: " +
                HandPoseCaptureService.GetHierarchyPath(created.handRoot);
            return created;
        }

        internal static Result ValidateManualRoot(Transform root, HandSide handSide)
        {
            TryAccept(root, handSide, ResolveSource.AssignedRoot, out var result);
            return result;
        }

        /// <summary>
        /// 촬영 직후 같은 Play 세션에서만 사용할 임시 Ghost 원본을 검증합니다.
        /// 영구 Playback Root와 달리 현재 Play Mode Scene Rig와 Runtime Clone을 허용하되,
        /// Ghost를 다시 원본으로 사용하는 경우와 유효하지 않은 Skinned Rig는 거부합니다.
        /// </summary>
        internal static Result ValidateRuntimePreviewRoot(Transform root, HandSide handSide)
        {
            var result = new Result
            {
                source = ResolveSource.AssignedRoot,
                handRoot = root,
            };
            if (root == null)
            {
                result.message = "즉시 Ghost 원본 손 Root가 지정되지 않았습니다.";
                return result;
            }

            var current = root;
            while (current != null)
            {
                if (current.GetComponent<HandGhostPreviewMarker>() != null
                    || string.Equals(
                        current.name,
                        HandGhostPreviewService.GhostsRootName,
                        StringComparison.Ordinal)
                    || current.name.EndsWith(
                        HandGhostPreviewService.CapturePreviewSuffix,
                        StringComparison.Ordinal))
                {
                    result.message = "Ghost 오브젝트는 촬영 직후 미리보기 원본으로 사용할 수 없습니다.";
                    return result;
                }

                current = current.parent;
            }

            var rig = HandSkinnedRigPoseCapture.Capture(root);
            result.skeletonValidation = new HandSkeletonValidationResult
            {
                isValid = rig.success,
                foundBoneCount = rig.bones?.Count ?? 0,
                expectedBoneCount = rig.bones?.Count ?? 0,
                summary = rig.message,
            };
            if (!rig.success)
            {
                result.message =
                    $"{HandSideUtility.GetLabel(handSide)} 즉시 Ghost용 Skinned Rig 검증 실패: " +
                    rig.message;
                return result;
            }

            if (root.GetComponentInChildren<SkinnedMeshRenderer>(true) == null)
            {
                result.message = "SkinnedMeshRenderer가 없어 즉시 Ghost Mesh 원본으로 사용할 수 없습니다.";
                return result;
            }

            result.success = true;
            result.message =
                $"{HandSideUtility.GetLabel(handSide)} 즉시 Ghost 원본 검증 완료: " +
                HandPoseCaptureService.GetHierarchyPath(root);
            return result;
        }

        internal static GhostReadiness EvaluateGhostReadiness(
            GameObject targetObject,
            HandSide handSide,
            Transform playbackHandRoot,
            HandGrabPoseRecord expectedRecord = null)
        {
            var readiness = new GhostReadiness();
            if (targetObject == null)
            {
                readiness.message = "Target이 지정되지 않았습니다.";
                return readiness;
            }

            readiness.binding = targetObject.GetComponent<HandGrabPoseBinding>();
            readiness.bindingExists = readiness.binding != null;
            readiness.record = readiness.bindingExists
                ? readiness.binding.GetRecord(handSide)
                : null;
            readiness.recordConnected = readiness.record != null
                && readiness.record.MatchesHandSide(handSide)
                && (expectedRecord == null || readiness.record == expectedRecord);
            readiness.recordValid = readiness.recordConnected
                && readiness.record.HasBoneData
                && readiness.record.AreSpatialRotationsValid;
            readiness.playbackValidation = ValidateManualRoot(playbackHandRoot, handSide);
            readiness.playbackHandValid = readiness.playbackValidation.success;
            readiness.canCreate = !Application.isPlaying
                && !EditorApplication.isPlayingOrWillChangePlaymode
                && readiness.bindingExists
                && readiness.recordConnected
                && readiness.recordValid
                && readiness.playbackHandValid;

            if (readiness.canCreate)
            {
                readiness.message = $"{HandSideUtility.GetLabel(handSide)} Ghost 생성 준비 완료";
                return readiness;
            }

            if (!readiness.bindingExists)
                readiness.message = "HandGrabPoseBinding이 없습니다.";
            else if (!readiness.recordConnected)
                readiness.message = $"{HandSideUtility.GetLabel(handSide)} Record가 Binding에 연결되지 않았습니다.";
            else if (!readiness.recordValid)
                readiness.message = "Record의 bone 또는 공간 회전 데이터가 유효하지 않습니다.";
            else if (!readiness.playbackHandValid)
                readiness.message = readiness.playbackValidation.message;
            else
                readiness.message = "Play Mode를 종료한 뒤 Ghost를 생성하세요.";
            return readiness;
        }

        internal static bool IsDisallowedRuntimeOrGhost(Transform root, out string reason)
        {
            reason = null;
            if (root == null)
            {
                reason = "Root가 null입니다.";
                return true;
            }

            var current = root;
            while (current != null)
            {
                if (current.name.EndsWith("(Clone)", StringComparison.OrdinalIgnoreCase))
                {
                    reason = "Play Mode Runtime Clone은 Edit Mode Ghost 원본으로 저장할 수 없습니다.";
                    return true;
                }

                if (current.GetComponent<HandGhostPreviewMarker>() != null
                    || string.Equals(
                        current.name,
                        HandGhostPreviewService.GhostsRootName,
                        StringComparison.Ordinal)
                    || current.name.EndsWith(
                        HandSideUtility.GetGhostSuffix(HandSide.Left),
                        StringComparison.Ordinal)
                    || current.name.EndsWith(
                        HandSideUtility.GetGhostSuffix(HandSide.Right),
                        StringComparison.Ordinal))
                {
                    reason = "Ghost 오브젝트는 Playback/Ghost Source Hand로 사용할 수 없습니다.";
                    return true;
                }

                current = current.parent;
            }

            if (root.GetComponent<XRHandSkeletonDriver>() != null
                || root.GetComponentInChildren<XRHandTrackingEvents>(true) != null)
            {
                reason = "Tracking Hand는 Edit Mode Playback/Ghost Source Hand로 사용할 수 없습니다.";
                return true;
            }

            return false;
        }

        static bool TryAccept(
            Transform root,
            HandSide handSide,
            ResolveSource source,
            out Result result)
        {
            result = new Result { source = source, handRoot = root };
            if (root == null)
            {
                result.message = "Root가 지정되지 않았습니다.";
                return false;
            }

            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                result.message = "Play Mode의 Scene 오브젝트는 영구 Playback Root로 저장하지 않습니다.";
                return false;
            }

            var rootScene = root.gameObject.scene;
            if (!rootScene.IsValid() || !rootScene.isLoaded)
            {
                result.message = "현재 로드된 Scene의 Edit Mode 오브젝트가 아닙니다.";
                return false;
            }

            if (IsDisallowedRuntimeOrGhost(root, out var disallowedReason))
            {
                result.message = disallowedReason;
                return false;
            }

            var rig = HandSkinnedRigPoseCapture.Capture(root);
            result.skeletonValidation = new HandSkeletonValidationResult
            {
                isValid = rig.success,
                foundBoneCount = rig.bones?.Count ?? 0,
                expectedBoneCount = rig.bones?.Count ?? 0,
                summary = rig.message,
            };
            if (!rig.success)
            {
                result.message = $"{HandSideUtility.GetLabel(handSide)} Skinned Rig 검증 실패: {rig.message}";
                return false;
            }

            if (root.GetComponentInChildren<SkinnedMeshRenderer>(true) == null)
            {
                result.message = "SkinnedMeshRenderer가 없어 Ghost Mesh 원본으로 사용할 수 없습니다.";
                return false;
            }

            result.success = true;
            result.message =
                $"{HandSideUtility.GetLabel(handSide)} Skinned Rig 검증 완료: " +
                HandPoseCaptureService.GetHierarchyPath(root);
            return true;
        }

        static void CaptureLocator(Transform root, HandSide handSide)
        {
            if (root == null)
                return;

            HandSceneObjectLocator.CaptureAndStore(
                root,
                handSide,
                SceneObjectLocatorRole.PlaybackHandRoot,
                out _,
                out _);
        }

        static Result Failed(string message) => new()
        {
            success = false,
            source = ResolveSource.None,
            message = message,
        };

        static string BuildFindFailure(
            HandSide handSide,
            Result assigned,
            Result mode1,
            string finderMessage)
        {
            var sideLabel = HandSideUtility.GetLabel(handSide);
            var detail = !string.IsNullOrWhiteSpace(assigned.message)
                && assigned.handRoot != null
                    ? assigned.message
                    : !string.IsNullOrWhiteSpace(mode1.message)
                      && mode1.handRoot != null
                        ? mode1.message
                        : finderMessage;
            return
                $"{sideLabel} Edit Mode Playback Hand를 찾지 못했습니다. " +
                "2차 모드의 '고급: Ghost 원본 손 설정'에서 지정하세요." +
                (string.IsNullOrWhiteSpace(detail) ? string.Empty : "\n" + detail);
        }
    }
}
