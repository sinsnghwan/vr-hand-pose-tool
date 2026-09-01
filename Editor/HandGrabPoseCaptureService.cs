using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// Tracking Hand, Playback Hand 또는 Play Mode Scene Hand의 현재 손 모양을
    /// HandGrabPoseRecord로 캡처합니다.
    /// <para>Tracking Hand 캡처: <see cref="EvaluateTrackingReadiness"/> / <see cref="CaptureAndSaveFromTrackingHand"/> 사용.</para>
    /// <para>Playback Hand 캡처(Controller): <see cref="EvaluateReadiness(HandSide,Transform,GameObject)"/> 사용.</para>
    /// </summary>
    public static class HandGrabPoseCaptureService
    {
        public const string CaptureSourcePlaybackHand = "PlaybackHand";
        public const string CaptureSourceTrackingHand = "TrackingHand";
        public const string CaptureSourceSceneHand = "SceneHand";

        public struct Readiness
        {
            public bool canCapture;
            public bool isPlaying;
            public HandSide handSide;
            public Transform playbackHandRoot;
            public XRGrabInteractable targetGrab;
            public XRBaseInteractor interactor;
            public bool isTargetGrabbed;
            public int boneCount;
            public int expectedBoneCount;
            public string playbackHandPath;
            public string interactorPath;
            public string targetName;
            public List<string> blockers;
            public List<string> warnings;
            // ── Hand Tracking 전용 필드 ──
            public bool subsystemRunning;
            public bool handTracked;
            public bool skeletonDriverPresent;
        }

        public struct CaptureResult
        {
            public bool success;
            public string message;
            public int boneCount;
            public HandGrabPoseRecordFactory.SaveResult saveResult;
            public List<string> errors;
            public List<string> warnings;
            public bool pendingApplyRegistered;
            public string pendingApplyMessage;
            public HandGhostPreviewService.GhostResult immediateGhostPreview;
            public bool hidLegacyObjectGhost;
        }

        /// <summary>
        /// Grab/Select 상태 없이 손 모양만 캡처하기 위한 Readiness 평가.
        /// Play Mode + playbackHandRoot + 26본 + targetObject 만 확인합니다.
        /// </summary>
        public static Readiness EvaluateReadiness(
            HandSide handSide,
            Transform playbackHandRoot,
            GameObject targetObject)
        {
            return EvaluateDirectHandReadiness(
                handSide,
                playbackHandRoot,
                targetObject,
                requirePlayMode: true,
                validateManualRoot: false,
                rootLabel: "Playback Hand Root",
                allowMissingTarget: false);
        }

        /// <summary>
        /// 현재 Scene에 배치된 임의의 Skinned Hand Rig가 Play Mode 촬영 전에 준비됐는지 평가합니다.
        /// XR Hand Subsystem이나 이 패키지가 생성한 Playback Hand를 요구하지 않습니다.
        /// </summary>
        public static Readiness EvaluateSceneHandSetupReadiness(
            HandSide handSide,
            Transform sceneHandRoot,
            GameObject targetObject,
            bool allowMissingRuntimeTarget = false)
        {
            return EvaluateDirectHandReadiness(
                handSide,
                sceneHandRoot,
                targetObject,
                requirePlayMode: false,
                validateManualRoot: true,
                rootLabel: "Scene Hand Root",
                allowMissingTarget: allowMissingRuntimeTarget);
        }

        /// <summary>
        /// 현재 Scene에 배치된 임의의 Skinned Hand Rig를 Play Mode에서 직접 촬영할 수 있는지 평가합니다.
        /// </summary>
        public static Readiness EvaluateSceneHandReadiness(
            HandSide handSide,
            Transform sceneHandRoot,
            GameObject targetObject)
        {
            var readiness = EvaluateDirectHandReadiness(
                handSide,
                sceneHandRoot,
                targetObject,
                requirePlayMode: true,
                validateManualRoot: true,
                rootLabel: "Scene Hand Root",
                allowMissingTarget: false);
            if (EditorApplication.isPlaying
                && !HandSceneObjectLocator.TryGetStored(
                    handSide,
                    SceneObjectLocatorRole.SceneHandRoot,
                    out _))
            {
                readiness.blockers.Add(
                    "Scene 손 Root의 저장 Locator가 없습니다. 현재 Scene에 계속 존재하는 손 Root를 다시 지정하세요.");
                readiness.canCapture = false;
            }
            return readiness;
        }

        static Readiness EvaluateDirectHandReadiness(
            HandSide handSide,
            Transform handRoot,
            GameObject targetObject,
            bool requirePlayMode,
            bool validateManualRoot,
            string rootLabel,
            bool allowMissingTarget)
        {
            var readiness = new Readiness
            {
                handSide = handSide,
                expectedBoneCount = HandSkeletonCatalog.RequiredBoneCount,
                blockers = new List<string>(),
                warnings = new List<string>(),
            };

            readiness.isPlaying = EditorApplication.isPlaying;
            if (requirePlayMode && !readiness.isPlaying)
                readiness.blockers.Add("Play Mode가 아닙니다.");

            if (handRoot == null)
            {
                readiness.blockers.Add($"{rootLabel}가 지정되지 않았습니다.");
            }
            else
            {
                readiness.playbackHandRoot = handRoot;
                readiness.playbackHandPath = HandPoseCaptureService.GetHierarchyPath(handRoot);

                var rig = HandSkinnedRigPoseCapture.Capture(handRoot);
                readiness.boneCount = rig.bones?.Count ?? 0;
                readiness.expectedBoneCount = readiness.boneCount;
                if (!rig.success)
                    readiness.blockers.Add(rig.message);

                // Edit Mode에서는 Ghost 원본으로 안전한 Scene Rig인지까지 확인합니다.
                // Play Mode의 Scene 오브젝트는 ValidateManualRoot가 의도적으로 거부하므로,
                // 저장한 Locator 검증과 위 Skinned Rig 캡처 결과를 사용합니다.
                if (validateManualRoot && !Application.isPlaying)
                {
                    var validation = HandMode2PlaybackHandResolver.ValidateManualRoot(handRoot, handSide);
                    if (!validation.success)
                        readiness.blockers.Add(validation.message);
                }
            }

            if (targetObject == null)
            {
                if (!allowMissingTarget)
                    readiness.blockers.Add("Target Grab Object가 지정되지 않았습니다.");
            }
            else
            {
                readiness.targetName = targetObject.name;
                readiness.targetGrab = targetObject.GetComponent<XRGrabInteractable>();
                if (readiness.targetGrab == null)
                    readiness.blockers.Add("Target Object에 XRGrabInteractable이 없습니다.");
            }

            readiness.canCapture = readiness.blockers.Count == 0;
            return readiness;
        }

        /// <summary>
        /// Grab/Select 상태 없이 현재 Playback Hand 손 모양(26본)을 캡처해 Record Asset으로 저장합니다.
        /// Attach 기준점은 XRGrabInteractable.attachTransform → Target Transform 순으로 폴백합니다.
        /// </summary>
        public static CaptureResult CaptureAndSave(
            HandSide handSide,
            Transform playbackHandRoot,
            GameObject targetObject)
        {
            return CaptureAndSaveDirectHand(
                handSide,
                playbackHandRoot,
                targetObject,
                EvaluateReadiness(handSide, playbackHandRoot, targetObject),
                CaptureSourcePlaybackHand,
                "HandPose",
                "Playback Hand",
                useHandRootAsAttach: false,
                pendingGhostSourceLocatorJson: null,
                pendingObjectGhostAnchor: null,
                pendingObjectGhostAnchorLocatorJson: null);
        }

        /// <summary>
        /// 다른 프로젝트에서 가져온 손을 포함해, 현재 Play Mode Scene의 Skinned Hand Rig 포즈를
        /// 그대로 Record Asset으로 저장합니다.
        /// </summary>
        public static CaptureResult CaptureAndSaveFromSceneHand(
            HandSide handSide,
            Transform sceneHandRoot,
            GameObject targetObject,
            GameObject pendingObjectGhostAnchor = null,
            string pendingObjectGhostAnchorLocatorJson = null)
        {
            var readiness = EvaluateSceneHandReadiness(handSide, sceneHandRoot, targetObject);
            string sourceLocatorJson = null;
            if (HandSceneObjectLocator.TryGetStored(
                    handSide,
                    SceneObjectLocatorRole.SceneHandRoot,
                    out var sourceLocator))
            {
                sourceLocatorJson = HandSceneObjectLocator.ToJson(sourceLocator);
            }
            else
            {
                readiness.canCapture = false;
            }

            return CaptureAndSaveDirectHand(
                handSide,
                sceneHandRoot,
                targetObject,
                readiness,
                CaptureSourceSceneHand,
                "SceneHandPose",
                "Scene Hand",
                useHandRootAsAttach: true,
                pendingGhostSourceLocatorJson: sourceLocatorJson,
                pendingObjectGhostAnchor: pendingObjectGhostAnchor,
                pendingObjectGhostAnchorLocatorJson: pendingObjectGhostAnchorLocatorJson);
        }

        static CaptureResult CaptureAndSaveDirectHand(
            HandSide handSide,
            Transform handRoot,
            GameObject targetObject,
            Readiness readiness,
            string captureSource,
            string poseNameSuffix,
            string sourceLabel,
            bool useHandRootAsAttach,
            string pendingGhostSourceLocatorJson,
            GameObject pendingObjectGhostAnchor,
            string pendingObjectGhostAnchorLocatorJson)
        {
            var result = new CaptureResult
            {
                errors = new List<string>(),
                warnings = new List<string>(),
            };

            result.warnings.AddRange(readiness.warnings);

            if (!readiness.canCapture)
            {
                result.errors.AddRange(readiness.blockers);
                result.message = "캡처 조건을 충족하지 못했습니다: " +
                                 string.Join(" / ", readiness.blockers);
                return result;
            }

            var targetTransform = readiness.targetGrab.transform;
            handRoot = readiness.playbackHandRoot;

            if (!TryCapturePlaybackBones(handRoot, handSide, out var bones, out var boneError, out var boneWarnings))
            {
                result.errors.Add(boneError);
                result.message = boneError;
                return result;
            }

            result.warnings.AddRange(boneWarnings);
            result.boneCount = bones.Count;

            var handRelative = HandPoseTargetSpace.ComputeRelativePose(handRoot, targetTransform);
            var attachPoint = useHandRootAsAttach
                ? handRoot
                : readiness.targetGrab.attachTransform != null
                    ? readiness.targetGrab.attachTransform
                    : targetTransform;
            var attachRelative = useHandRootAsAttach
                ? handRelative
                : HandPoseTargetSpace.ComputeRelativePose(attachPoint, targetTransform);
            var attachToHandPosition = useHandRootAsAttach
                ? Vector3.zero
                : attachPoint.InverseTransformPoint(handRoot.position);
            var attachToHandRotation = useHandRootAsAttach
                ? Quaternion.identity
                : Quaternion.Inverse(attachPoint.rotation) * handRoot.rotation;

            var sideLabel = HandSideUtility.GetHandSideLabelForMarker(handSide);
            var poseName = $"{targetObject.name}_{sideLabel}_{poseNameSuffix}";

            var targetIdentity = CaptureTargetIdentity(targetObject);
            var record = ScriptableObject.CreateInstance<HandGrabPoseRecord>();
            record.Initialize(new HandGrabPoseRecord.CaptureData
            {
                poseName = poseName,
                handSide = handSide,
                captureSource = captureSource,
                capturedAtUtc = DateTime.UtcNow.ToString("o"),
                sourceHandRootName = handRoot.name,
                targetObjectName = targetObject.name,
                targetScenePath = targetIdentity.scenePath,
                targetGlobalObjectId = targetIdentity.globalObjectId,
                targetSiblingIndexPath = targetIdentity.siblingIndexPath,
                targetTransformNamePath = targetIdentity.transformNamePath,
                capturedWhileGrabbed = false,
                handRootLocalPosition = handRelative.relativePosition,
                handRootLocalRotation = handRelative.relativeRotation,
                attachLocalPosition = attachRelative.relativePosition,
                attachLocalRotation = attachRelative.relativeRotation,
                interactorAttachLocalPosition = attachRelative.relativePosition,
                interactorAttachLocalRotation = attachRelative.relativeRotation,
                interactorToHandRootLocalPosition = attachToHandPosition,
                interactorToHandRootLocalRotation = attachToHandRotation,
                bones = bones,
            });

            if (!record.HasBoneData)
            {
                UnityEngine.Object.DestroyImmediate(record);
                result.errors.Add("Record bone 데이터가 비어 있습니다.");
                result.message = result.errors[0];
                return result;
            }

            if (!record.AreSpatialRotationsValid)
            {
                UnityEngine.Object.DestroyImmediate(record);
                result.errors.Add("공간 회전 Quaternion이 유효하지 않습니다.");
                result.message = result.errors[0];
                return result;
            }

            var fileName = HandGrabPoseRecordFactory.BuildDefaultFileName(targetObject.name, handSide);
            var saveResult = HandGrabPoseRecordFactory.SaveRecord(
                record,
                fileName,
                new HandGrabPoseRecordFactory.SaveOptions
                {
                    pendingApplyTarget = targetObject,
                    pendingApplyHandSide = handSide,
                    registerPendingApply = EditorApplication.isPlaying,
                    pendingGhostSourceLocatorJson = pendingGhostSourceLocatorJson,
                    pendingObjectGhostAnchor = pendingObjectGhostAnchor,
                    pendingObjectGhostAnchorLocatorJson = pendingObjectGhostAnchorLocatorJson,
                });
            result.saveResult = saveResult;
            result.pendingApplyRegistered = saveResult.pendingApplyRegistered;
            result.pendingApplyMessage = saveResult.pendingApplyMessage;

            if (!saveResult.success)
            {
                result.errors.Add(saveResult.message);
                result.message = saveResult.message;
                return result;
            }

            if (EditorApplication.isPlaying)
            {
                result.immediateGhostPreview =
                    HandGhostPreviewService.CreateOrUpdatePlayModeGhostFromRecord(
                        targetObject,
                        handRoot,
                        saveResult.asset,
                        HandGhostAppearanceSettings.Default,
                        handSide);
                if (!result.immediateGhostPreview.success)
                {
                    result.errors.Add(result.immediateGhostPreview.message);
                    result.message =
                        "손 모양 Record는 저장했지만 촬영 직후 손 Ghost를 표시하지 못했습니다.\n" +
                        "원인:\n" + result.immediateGhostPreview.message + "\n" +
                        "저장된 Record: " + saveResult.assetPath;
                    return result;
                }

                if (pendingObjectGhostAnchor != null)
                {
                    result.hidLegacyObjectGhost =
                        RuntimeObjectGhostPersistenceService.HideRestoredGhostDuringPlay(
                            pendingObjectGhostAnchor,
                            targetObject.name);
                }
            }

            if (pendingObjectGhostAnchor != null && !saveResult.pendingApplyRegistered)
            {
                result.errors.Add(saveResult.pendingApplyMessage);
                result.message =
                    "Record Asset은 저장했지만 런타임 물체의 손 Ghost 연결 예약에 실패했습니다.\n" +
                    saveResult.pendingApplyMessage;
                return result;
            }

            result.success = true;
            var summary = new StringBuilder();
            summary.AppendLine(saveResult.message);
            summary.AppendLine($"Bone {result.boneCount} ({sourceLabel})");
            summary.AppendLine($"captureSource={captureSource} · capturedWhileGrabbed=false");
            if (result.immediateGhostPreview.success)
            {
                summary.AppendLine("✓ 촬영 직후 손 Ghost가 현재 Play Mode의 실제 물체에 표시됐습니다.");
                summary.AppendLine(
                    $"Ghost: {GetHierarchyPath(result.immediateGhostPreview.ghostRoot.transform)}");
            }
            if (result.hidLegacyObjectGhost)
                summary.AppendLine("✓ 이전 버전의 Object Ghost는 현재 Play에서 숨겼습니다.");
            if (pendingObjectGhostAnchor != null)
                summary.AppendLine(
                    $"Play 종료 후 {pendingObjectGhostAnchor.name}에 실제 런타임 물체용 손 Ghost 연결 설정을 적용합니다.");

            if (result.warnings.Count > 0)
            {
                summary.AppendLine("경고:");
                foreach (var warning in result.warnings)
                    summary.AppendLine("• " + warning);
            }

            if (!result.pendingApplyRegistered && !string.IsNullOrWhiteSpace(result.pendingApplyMessage))
            {
                summary.AppendLine("Pending Apply:");
                summary.AppendLine("• " + result.pendingApplyMessage);
            }

            result.message = summary.ToString().TrimEnd();
            return result;
        }

        static string GetHierarchyPath(Transform transform)
        {
            if (transform == null)
                return "(없음)";

            var names = new Stack<string>();
            var current = transform;
            while (current != null)
            {
                names.Push(current.name);
                current = current.parent;
            }

            return string.Join("/", names);
        }

        // ── Hand Tracking 기반 캡처 (Step 2 메인) ──

        /// <summary>
        /// XRHandSkeletonDriver가 구동하는 Tracking Hand의 캡처 가능 여부를 평가합니다.
        /// Controller Grip/Animator 의존 없이 XRHandSubsystem 추적 상태만 확인합니다.
        /// </summary>
        public static Readiness EvaluateTrackingReadiness(
            HandSide handSide,
            Transform trackingHandRoot,
            GameObject targetObject)
        {
            var sideLabel = HandSideUtility.GetLabel(handSide);
            var readiness = new Readiness
            {
                handSide = handSide,
                expectedBoneCount = HandSkeletonCatalog.RequiredBoneCount,
                blockers = new List<string>(),
                warnings = new List<string>(),
            };

            readiness.isPlaying = EditorApplication.isPlaying;
            if (!readiness.isPlaying)
                readiness.blockers.Add("Play Mode가 아닙니다.");

            // XRHandSubsystem 실행 여부 및 추적 상태
            if (HandPoseCaptureService.TryGetRunningSubsystem(out var subsystem, out var subsystemError))
            {
                readiness.subsystemRunning = true;
                var trackedHand = handSide == HandSide.Left ? subsystem.leftHand : subsystem.rightHand;
                readiness.handTracked = trackedHand.isTracked;
                if (!readiness.handTracked)
                    readiness.blockers.Add($"{sideLabel} Hand가 추적 중이지 않습니다. 손을 카메라 앞에 올려놓으세요.");
            }
            else
            {
                readiness.subsystemRunning = false;
                readiness.blockers.Add($"XR Hand Subsystem이 실행 중이지 않습니다: {subsystemError}");
            }

            if (trackingHandRoot == null)
            {
                readiness.blockers.Add("Tracking Hand Root가 지정되지 않았습니다. '자동 탐색' 버튼을 눌러주세요.");
            }
            else
            {
                readiness.playbackHandRoot = trackingHandRoot;
                readiness.playbackHandPath = HandPoseCaptureService.GetHierarchyPath(trackingHandRoot);

                // Controller 손 차단: ControllerHandGripAnimator가 있으면 Tracking 손이 아님
                var controllerAnimator = trackingHandRoot.GetComponent<ControllerHandGripAnimator>();
                if (controllerAnimator != null)
                {
                    readiness.blockers.Add(
                        "지정된 Root에 ControllerHandGripAnimator가 있습니다. " +
                        "Controller 손이 아닌 Tracking 손(XRHandSkeletonDriver 포함)을 지정하세요.");
                }

                // XRHandSkeletonDriver 확인
                var skDriver = trackingHandRoot.GetComponent<XRHandSkeletonDriver>();
                readiness.skeletonDriverPresent = skDriver != null && skDriver.enabled;
                var variableRig = HandSkinnedRigPoseCapture.Capture(trackingHandRoot);
                if (!readiness.skeletonDriverPresent && !variableRig.success)
                {
                    readiness.blockers.Add(
                        "XRHandSkeletonDriver가 없거나 비활성화되어 있습니다. " +
                        "HandVisualizer가 생성한 Tracking Hand Root를 지정하세요.");
                }
                else
                {
                    // 본 유효성 검사
                    var skeletonValidation = HandSkeletonCatalog.Validate(trackingHandRoot, handSide);
                    if (!skeletonValidation.isValid && !variableRig.success)
                    {
                        readiness.blockers.Add($"Tracking Hand skeleton 검증 실패: {skeletonValidation.summary}");
                    }
                    else
                    {
                        readiness.boneCount = skeletonValidation.foundBoneCount;
                        if (readiness.boneCount != readiness.expectedBoneCount)
                            readiness.warnings.Add(
                                $"연결된 본 {readiness.boneCount}개 (기대 {readiness.expectedBoneCount})");
                    }
                }
            }

            if (targetObject == null)
            {
                readiness.blockers.Add("Target Grab Object가 지정되지 않았습니다.");
            }
            else
            {
                readiness.targetName = targetObject.name;
                readiness.targetGrab = targetObject.GetComponent<XRGrabInteractable>();
                if (readiness.targetGrab == null)
                    readiness.blockers.Add("Target Object에 XRGrabInteractable이 없습니다.");
            }

            readiness.canCapture = readiness.blockers.Count == 0;
            return readiness;
        }

        /// <summary>
        /// XRHandSkeletonDriver가 구동하는 Tracking Hand의 현재 본 Pose를 캡처해 Record로 저장합니다.
        /// 실제 손 움직임 → XRHandSubsystem → XRHandSkeletonDriver → 본 Transform → Record.
        /// </summary>
        public static CaptureResult CaptureAndSaveFromTrackingHand(
            HandSide handSide,
            Transform trackingHandRoot,
            GameObject targetObject)
        {
            var result = new CaptureResult
            {
                errors = new List<string>(),
                warnings = new List<string>(),
            };

            var readiness = EvaluateTrackingReadiness(handSide, trackingHandRoot, targetObject);
            result.warnings.AddRange(readiness.warnings);

            if (!readiness.canCapture)
            {
                result.errors.AddRange(readiness.blockers);
                result.message = "캡처 조건을 충족하지 못했습니다.";
                return result;
            }

            var targetTransform = readiness.targetGrab.transform;
            var handRoot = readiness.playbackHandRoot;

            if (!TryCapturePlaybackBones(handRoot, handSide, out var bones, out var boneError, out var boneWarnings))
            {
                result.errors.Add(boneError);
                result.message = boneError;
                return result;
            }

            result.warnings.AddRange(boneWarnings);
            result.boneCount = bones.Count;

            var handRelative = HandPoseTargetSpace.ComputeRelativePose(handRoot, targetTransform);

            // Tracking Hand Root(Wrist)를 Attach 기준으로 사용합니다.
            // XRGrabInteractable.attachTransform이나 Target Transform fallback을 사용하지 않습니다.
            // Controller Grab 시 손 전체 정렬은 이 Wrist 기준 Attach가 담당합니다.
            var wristAttachLocalPosition = targetTransform.InverseTransformPoint(handRoot.position);
            var wristAttachLocalRotation = Quaternion.Inverse(targetTransform.rotation) * handRoot.rotation;

            var sideLabel = HandSideUtility.GetHandSideLabelForMarker(handSide);
            var poseName = $"{targetObject.name}_{sideLabel}_HandTrackingPose";

            var targetIdentity = CaptureTargetIdentity(targetObject);
            var record = ScriptableObject.CreateInstance<HandGrabPoseRecord>();
            record.Initialize(new HandGrabPoseRecord.CaptureData
            {
                poseName = poseName,
                handSide = handSide,
                captureSource = CaptureSourceTrackingHand,
                capturedAtUtc = DateTime.UtcNow.ToString("o"),
                sourceHandRootName = handRoot.name,
                targetObjectName = targetObject.name,
                targetScenePath = targetIdentity.scenePath,
                targetGlobalObjectId = targetIdentity.globalObjectId,
                targetSiblingIndexPath = targetIdentity.siblingIndexPath,
                targetTransformNamePath = targetIdentity.transformNamePath,
                capturedWhileGrabbed = false,
                handRootLocalPosition = handRelative.relativePosition,
                handRootLocalRotation = handRelative.relativeRotation,
                attachLocalPosition = wristAttachLocalPosition,
                attachLocalRotation = wristAttachLocalRotation,
                interactorAttachLocalPosition = wristAttachLocalPosition,
                interactorAttachLocalRotation = wristAttachLocalRotation,
                interactorToHandRootLocalPosition = Vector3.zero,
                interactorToHandRootLocalRotation = Quaternion.identity,
                bones = bones,
            });

            if (!record.HasBoneData)
            {
                UnityEngine.Object.DestroyImmediate(record);
                result.errors.Add("Record bone 데이터가 비어 있습니다.");
                result.message = result.errors[0];
                return result;
            }

            if (!record.AreSpatialRotationsValid)
            {
                UnityEngine.Object.DestroyImmediate(record);
                result.errors.Add("공간 회전 Quaternion이 유효하지 않습니다.");
                result.message = result.errors[0];
                return result;
            }

            var fileName = HandGrabPoseRecordFactory.BuildDefaultFileName(targetObject.name, handSide);
            var saveResult = HandGrabPoseRecordFactory.SaveRecord(
                record,
                fileName,
                new HandGrabPoseRecordFactory.SaveOptions
                {
                    pendingApplyTarget = targetObject,
                    pendingApplyHandSide = handSide,
                    registerPendingApply = EditorApplication.isPlaying,
                });
            result.saveResult = saveResult;
            result.pendingApplyRegistered = saveResult.pendingApplyRegistered;
            result.pendingApplyMessage = saveResult.pendingApplyMessage;

            if (!saveResult.success)
            {
                result.errors.Add(saveResult.message);
                result.message = saveResult.message;
                return result;
            }

            result.success = true;
            var summary = new StringBuilder();
            summary.AppendLine(saveResult.message);
            summary.AppendLine(
                $"연결된 본 {result.boneCount}개 (Tracking Hand, {HandSideUtility.GetBonePrefix(handSide)}*)");
            summary.AppendLine(
                "captureSource=TrackingHand · 손 모양 직접 캡처 (XRI Grab 상태 불필요)");

            if (result.warnings.Count > 0)
            {
                summary.AppendLine("경고:");
                foreach (var warning in result.warnings)
                    summary.AppendLine("• " + warning);
            }

            if (!result.pendingApplyRegistered && !string.IsNullOrWhiteSpace(result.pendingApplyMessage))
            {
                summary.AppendLine("Pending Apply:");
                summary.AppendLine("• " + result.pendingApplyMessage);
            }

            result.message = summary.ToString().TrimEnd();
            return result;
        }

        // ── 아래는 Interactor 기반 오버로드 (Step 4 등에서 재사용) ──

        public static Readiness EvaluateReadiness(
            HandSide handSide,
            Transform playbackHandRoot,
            GameObject targetObject,
            XRBaseInteractor interactor)
        {
            var sideLabel = HandSideUtility.GetLabel(handSide);
            var readiness = new Readiness
            {
                handSide = handSide,
                expectedBoneCount = HandSkeletonCatalog.RequiredBoneCount,
                blockers = new List<string>(),
                warnings = new List<string>(),
            };

            readiness.isPlaying = EditorApplication.isPlaying;
            if (!readiness.isPlaying)
                readiness.blockers.Add("Play Mode가 아닙니다.");

            if (playbackHandRoot == null)
            {
                readiness.blockers.Add("Playback Hand Root가 지정되지 않았습니다.");
            }
            else
            {
                readiness.playbackHandRoot = playbackHandRoot;
                readiness.playbackHandPath = HandPoseCaptureService.GetHierarchyPath(playbackHandRoot);

                if (!HandSideUtility.MatchesHandSide(playbackHandRoot, handSide))
                {
                    readiness.blockers.Add(
                        $"Playback Hand Root가 {sideLabel} 손과 일치하지 않습니다.");
                }

                var skeletonValidation = HandSkeletonCatalog.Validate(playbackHandRoot, handSide);
                if (!skeletonValidation.isValid)
                {
                    readiness.blockers.Add($"Playback Hand skeleton 검증 실패: {skeletonValidation.summary}");
                }
                else
                {
                    readiness.boneCount = skeletonValidation.foundBoneCount;
                    if (readiness.boneCount != readiness.expectedBoneCount)
                    {
                        readiness.warnings.Add(
                            $"Bone 수 {readiness.boneCount} / 기대 {readiness.expectedBoneCount}");
                    }
                }
            }

            if (targetObject == null)
            {
                readiness.blockers.Add("Target Object가 지정되지 않았습니다.");
            }
            else
            {
                readiness.targetName = targetObject.name;
                readiness.targetGrab = targetObject.GetComponent<XRGrabInteractable>();
                if (readiness.targetGrab == null)
                    readiness.blockers.Add("Target Object에 XRGrabInteractable이 없습니다.");
            }

            if (interactor == null)
            {
                readiness.blockers.Add($"{sideLabel} Interactor가 지정되지 않았습니다.");
            }
            else
            {
                readiness.interactor = interactor;
                readiness.interactorPath = HandPoseCaptureService.GetHierarchyPath(interactor.transform);

                if (HandSideUtility.TryResolveInteractorHandSide(interactor.transform, out var interactorSide)
                    && interactorSide != handSide)
                {
                    readiness.blockers.Add(
                        $"{HandSideUtility.GetLabel(interactorSide)} Interactor가 선택 Hand Side({sideLabel})와 일치하지 않습니다.");
                }
            }

            if (readiness.targetGrab != null && readiness.interactor != null)
            {
                readiness.isTargetGrabbed = readiness.interactor.IsSelecting(readiness.targetGrab);
                if (!readiness.isTargetGrabbed)
                {
                    readiness.blockers.Add(
                        "현재 선택 손 Interactor가 Target을 잡고 있지 않습니다. Grip으로 Target을 잡은 뒤 캡처하세요.");
                }
            }

            readiness.canCapture = readiness.blockers.Count == 0;
            return readiness;
        }

        public static CaptureResult CaptureAndSave(
            HandSide handSide,
            Transform playbackHandRoot,
            GameObject targetObject,
            XRBaseInteractor interactor)
        {
            var result = new CaptureResult
            {
                errors = new List<string>(),
                warnings = new List<string>(),
            };

            var readiness = EvaluateReadiness(handSide, playbackHandRoot, targetObject, interactor);
            result.warnings.AddRange(readiness.warnings);

            if (!readiness.canCapture)
            {
                result.errors.AddRange(readiness.blockers);
                result.message = "캡처 조건을 충족하지 못했습니다.";
                return result;
            }

            var targetTransform = readiness.targetGrab.transform;
            var handRoot = readiness.playbackHandRoot;
            var interactorAttach = readiness.interactor.GetAttachTransform(readiness.targetGrab);
            if (interactorAttach == null)
            {
                result.errors.Add("Interactor Attach Transform을 찾지 못했습니다.");
                result.message = result.errors[0];
                return result;
            }

            if (!TryCapturePlaybackBones(handRoot, handSide, out var bones, out var boneError, out var boneWarnings))
            {
                result.errors.Add(boneError);
                result.message = boneError;
                return result;
            }

            result.warnings.AddRange(boneWarnings);
            result.boneCount = bones.Count;

            var handRelative = HandPoseTargetSpace.ComputeRelativePose(handRoot, targetTransform);
            var interactorRelative = HandPoseTargetSpace.ComputeRelativePose(interactorAttach, targetTransform);

            var interactorToHandPosition = interactorAttach.InverseTransformPoint(handRoot.position);
            var interactorToHandRotation = Quaternion.Inverse(interactorAttach.rotation) * handRoot.rotation;

            var sideLabel = HandSideUtility.GetHandSideLabelForMarker(handSide);
            var poseName = $"{targetObject.name}_{sideLabel}_GrabPose";

            var targetIdentity = CaptureTargetIdentity(targetObject);
            var record = ScriptableObject.CreateInstance<HandGrabPoseRecord>();
            record.Initialize(new HandGrabPoseRecord.CaptureData
            {
                poseName = poseName,
                handSide = handSide,
                captureSource = CaptureSourcePlaybackHand,
                capturedAtUtc = DateTime.UtcNow.ToString("o"),
                sourceHandRootName = handRoot.name,
                targetObjectName = targetObject.name,
                targetScenePath = targetIdentity.scenePath,
                targetGlobalObjectId = targetIdentity.globalObjectId,
                targetSiblingIndexPath = targetIdentity.siblingIndexPath,
                targetTransformNamePath = targetIdentity.transformNamePath,
                capturedWhileGrabbed = true,
                handRootLocalPosition = handRelative.relativePosition,
                handRootLocalRotation = handRelative.relativeRotation,
                attachLocalPosition = interactorRelative.relativePosition,
                attachLocalRotation = interactorRelative.relativeRotation,
                interactorAttachLocalPosition = interactorRelative.relativePosition,
                interactorAttachLocalRotation = interactorRelative.relativeRotation,
                interactorToHandRootLocalPosition = interactorToHandPosition,
                interactorToHandRootLocalRotation = interactorToHandRotation,
                bones = bones,
            });

            if (!record.HasBoneData)
            {
                UnityEngine.Object.DestroyImmediate(record);
                result.errors.Add("Record bone 데이터가 비어 있습니다.");
                result.message = result.errors[0];
                return result;
            }

            if (!record.AreSpatialRotationsValid)
            {
                UnityEngine.Object.DestroyImmediate(record);
                result.errors.Add("공간 회전 Quaternion이 유효하지 않습니다.");
                result.message = result.errors[0];
                return result;
            }

            var fileName = HandGrabPoseRecordFactory.BuildDefaultFileName(targetObject.name, handSide);
            var saveResult = HandGrabPoseRecordFactory.SaveRecord(
                record,
                fileName,
                new HandGrabPoseRecordFactory.SaveOptions
                {
                    pendingApplyTarget = targetObject,
                    pendingApplyHandSide = handSide,
                    registerPendingApply = EditorApplication.isPlaying,
                });
            result.saveResult = saveResult;
            result.pendingApplyRegistered = saveResult.pendingApplyRegistered;
            result.pendingApplyMessage = saveResult.pendingApplyMessage;

            if (!saveResult.success)
            {
                result.errors.Add(saveResult.message);
                result.message = saveResult.message;
                return result;
            }

            result.success = true;
            var summary = new StringBuilder();
            summary.AppendLine(saveResult.message);
            summary.AppendLine($"Bone {result.boneCount} (Playback Hand, {HandSideUtility.GetBonePrefix(handSide)}*)");
            summary.AppendLine($"Target-relative Hand Root: pos={handRelative.relativePosition}, rot={handRelative.relativeRotation.eulerAngles}");
            summary.AppendLine($"Target-relative Attach: pos={interactorRelative.relativePosition}, rot={interactorRelative.relativeRotation.eulerAngles}");
            summary.AppendLine("captureSource=PlaybackHand · capturedWhileGrabbed=true");

            if (result.warnings.Count > 0)
            {
                summary.AppendLine("경고:");
                foreach (var warning in result.warnings)
                    summary.AppendLine("• " + warning);
            }

            if (!result.pendingApplyRegistered && !string.IsNullOrWhiteSpace(result.pendingApplyMessage))
            {
                summary.AppendLine("Pending Apply:");
                summary.AppendLine("• " + result.pendingApplyMessage);
            }

            result.message = summary.ToString().TrimEnd();
            return result;
        }

        struct TargetIdentityData
        {
            public string scenePath;
            public string globalObjectId;
            public int[] siblingIndexPath;
            public string[] transformNamePath;
        }

        static TargetIdentityData CaptureTargetIdentity(GameObject targetObject)
        {
            var identity = new TargetIdentityData
            {
                siblingIndexPath = Array.Empty<int>(),
                transformNamePath = Array.Empty<string>(),
            };
            if (targetObject == null)
                return identity;

            var scene = targetObject.scene;
            identity.scenePath = scene.IsValid() ? scene.path ?? string.Empty : string.Empty;

            try
            {
                identity.globalObjectId = GlobalObjectId.GetGlobalObjectIdSlow(targetObject).ToString();
                if (!HandGrabPoseRecordMatcher.IsUsableGlobalObjectId(identity.globalObjectId))
                    identity.globalObjectId = string.Empty;
            }
            catch
            {
                identity.globalObjectId = string.Empty;
            }

            if (HandSceneObjectLocator.TryBuildHierarchyPaths(
                    targetObject.transform,
                    out var siblingPath,
                    out var namePath,
                    out _))
            {
                identity.siblingIndexPath = siblingPath;
                identity.transformNamePath = namePath;
            }

            return identity;
        }

        static bool TryCapturePlaybackBones(
            Transform handRoot,
            HandSide handSide,
            out List<HandBonePoseData> bones,
            out string errorMessage,
            out List<string> warnings)
        {
            warnings = new List<string>();
            var capture = HandSkinnedRigPoseCapture.Capture(handRoot);
            bones = capture.bones ?? new List<HandBonePoseData>();
            errorMessage = capture.success ? null : capture.message;
            if (capture.success)
                warnings.Add(capture.message);
            return capture.success;
        }
    }
}
