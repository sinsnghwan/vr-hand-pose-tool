using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRHandPoseTool;
using System.Text;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// Play Mode Grab Pose Record 캡처 후 Edit Mode에서 Attach·Binding을 Scene에 적용합니다.
    /// Pending 메타데이터는 SessionState에만 저장합니다.
    /// </summary>
    [InitializeOnLoad]
    public static class HandGrabPosePendingApplyBridge
    {
        const string LegacyPendingJsonSessionKey = "VRHandPoseTool.HandGrabPose.PendingApplyJson";
        const string PendingBatchJsonSessionKey = "VRHandPoseTool.HandGrabPose.PendingApplyBatchJsonV2";
        const string LastApplyMessageSessionKey = "VRHandPoseTool.HandGrabPose.LastApplyMessage";
        const string LastApplySucceededSessionKey = "VRHandPoseTool.HandGrabPose.LastApplySucceeded";

        [Serializable]
        sealed class PendingApplyData
        {
            public string applyToken;
            public string scenePath;
            public string targetGlobalObjectId;
            public string targetLocatorJson;
            public string sourceHandLocatorJson;
            public string runtimeObjectGhostAnchorLocatorJson;
            public string runtimeObjectGhostPrefabPath;
            public string runtimeObjectGhostName;
            public Vector3 runtimeObjectGhostAnchorLocalPosition;
            public Quaternion runtimeObjectGhostAnchorLocalRotation;
            public Vector3 runtimeObjectGhostWorldScale;
            public bool attachHandGhostToRuntimeTarget;
            public string runtimeTargetName;
            public string[] runtimeTargetRelativeNamePath;
            public Vector3 runtimeTargetAnchorLocalPosition;
            public Quaternion runtimeTargetAnchorLocalRotation;
            public Vector3 runtimeTargetWorldScale;
            public string recordAssetPath;
            public int handSide;
            public string createdAtUtc;
            public string targetDisplayName;
            public bool autoApplyAttempted;
        }

        [Serializable]
        sealed class PendingApplyBatchData
        {
            public List<PendingApplyData> entries = new();
        }

        public struct PendingSummary
        {
            public string targetDisplayName;
            public HandSide handSide;
            public string scenePath;
            public string recordAssetPath;
            public bool autoApplyAttempted;
        }

        public struct RegisterResult
        {
            public bool success;
            public string message;
        }

        static HandGrabPosePendingApplyBridge()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        public static bool HasPendingApply =>
            TryLoadPendingList(out var pendingEntries) && pendingEntries.Count > 0;

        public static bool LastApplySucceeded =>
            SessionState.GetBool(LastApplySucceededSessionKey, false);

        public static string LastApplyMessage =>
            SessionState.GetString(LastApplyMessageSessionKey, string.Empty);

        public static bool HasRetryablePending
        {
            get
            {
                if (!TryLoadPendingList(out var pendingEntries))
                    return false;

                foreach (var pending in pendingEntries)
                {
                    if (pending.autoApplyAttempted)
                        return true;
                }

                return false;
            }
        }

        public static PendingSummary GetPendingSummary()
        {
            var summaries = GetPendingSummaries();
            return summaries.Length > 0 ? summaries[0] : default;
        }

        public static PendingSummary[] GetPendingSummaries()
        {
            if (!TryLoadPendingList(out var pendingEntries))
                return Array.Empty<PendingSummary>();

            var summaries = new PendingSummary[pendingEntries.Count];
            for (var i = 0; i < pendingEntries.Count; i++)
            {
                summaries[i] = ToSummary(pendingEntries[i]);
            }

            return summaries;
        }

        public static bool TryGetPendingSummary(
            GameObject targetObject,
            HandSide handSide,
            out PendingSummary summary)
        {
            summary = default;
            if (targetObject == null || !TryLoadPendingList(out var pendingEntries))
                return false;

            foreach (var pending in pendingEntries)
            {
                if (!PendingMatchesTargetAndSide(pending, targetObject, handSide))
                    continue;

                summary = ToSummary(pending);
                return true;
            }

            return false;
        }

        public static RegisterResult TryRegisterPending(
            GameObject targetObject,
            HandSide handSide,
            string recordAssetPath,
            string sourceHandLocatorJson = null,
            GameObject runtimeObjectGhostAnchor = null,
            string runtimeObjectGhostAnchorLocatorJson = null)
        {
            if (targetObject == null)
                return Failed("Target Object가 null이라 Pending Apply를 등록할 수 없습니다.");

            if (string.IsNullOrWhiteSpace(recordAssetPath))
                return Failed("Record Asset path가 비어 있어 Pending Apply를 등록할 수 없습니다.");

            if (!EditorApplication.isPlaying)
            {
                return Failed("Play Mode에서만 Pending Apply를 등록할 수 있습니다.");
            }

            var grab = targetObject.GetComponent<XRGrabInteractable>();
            if (grab == null)
            {
                return Failed("Target Object에 XRGrabInteractable이 없어 Pending Apply를 등록할 수 없습니다.");
            }

            var scene = targetObject.scene;
            if (!scene.IsValid())
                return Failed("Target Object가 유효한 Scene에 속하지 않습니다.");

            var scenePath = scene.path;
            if (string.IsNullOrWhiteSpace(scenePath))
            {
                return Failed(
                    "저장되지 않은 Scene(Untitled)에서는 Pending Apply를 등록할 수 없습니다. " +
                    "Scene을 저장한 뒤 다시 캡처하세요.");
            }

            var useRuntimeTargetAttachment = runtimeObjectGhostAnchor != null
                || !string.IsNullOrWhiteSpace(runtimeObjectGhostAnchorLocatorJson);
            RuntimeHandGhostAttachmentSetupService.CaptureDescriptor runtimeTarget = default;
            if (useRuntimeTargetAttachment)
            {
                if (runtimeObjectGhostAnchor == null
                    || string.IsNullOrWhiteSpace(runtimeObjectGhostAnchorLocatorJson))
                {
                    return Failed(
                        "런타임 물체 연결에는 Play 종료 후에도 존재하는 Scene 탐색 부모가 필요합니다.");
                }

                var anchorLocator = HandSceneObjectLocator.FromJson(runtimeObjectGhostAnchorLocatorJson);
                if (anchorLocator == null
                    || !anchorLocator.isValid
                    || anchorLocator.handSide != (int)handSide
                    || anchorLocator.targetRole != (int)SceneObjectLocatorRole.RuntimeGhostAnchor
                    || !string.Equals(
                        anchorLocator.scenePath,
                        runtimeObjectGhostAnchor.scene.path,
                        StringComparison.OrdinalIgnoreCase)
                    || !HandSceneObjectLocator.TryBuildHierarchyPaths(
                        runtimeObjectGhostAnchor.transform,
                        out var anchorSiblingPath,
                        out var anchorNamePath,
                        out _)
                    || !PathsEqual(anchorLocator.siblingIndexPath, anchorSiblingPath)
                    || !PathsEqual(anchorLocator.transformNamePath, anchorNamePath))
                {
                    return Failed("런타임 물체 탐색 부모 Locator가 유효하지 않습니다.");
                }

                runtimeTarget = RuntimeHandGhostAttachmentSetupService.CaptureDescriptorFromPlay(
                    targetObject,
                    runtimeObjectGhostAnchor);
                if (!runtimeTarget.success)
                    return Failed(runtimeTarget.message);
            }

            // Component 교체(XRGrabInteractable → HandSideAwareGrabInteractable) 후에도 유지되도록
            // Grab 컴포넌트가 아니라 Target GameObject의 GlobalObjectId를 저장합니다.
            TryGetGlobalObjectIdString(targetObject, out var globalObjectId, out var globalIdError);
            var targetLocatorJson = BuildTargetLocatorJson(targetObject, handSide, globalObjectId);
            if (!useRuntimeTargetAttachment
                && string.IsNullOrWhiteSpace(globalObjectId)
                && string.IsNullOrWhiteSpace(targetLocatorJson))
            {
                return Failed(
                    "Target의 안정적인 Scene Locator를 만들지 못했습니다. " + globalIdError);
            }

            if (!string.IsNullOrWhiteSpace(sourceHandLocatorJson))
            {
                var sourceLocator = HandSceneObjectLocator.FromJson(sourceHandLocatorJson);
                if (sourceLocator == null
                    || !sourceLocator.isValid
                    || sourceLocator.handSide != (int)handSide
                    || sourceLocator.targetRole != (int)SceneObjectLocatorRole.SceneHandRoot
                    || !sourceLocator.hasSkinnedMeshRenderer
                    || !sourceLocator.skeletonValid)
                {
                    return Failed("Scene 손의 저장 Locator가 유효하지 않아 Pending Apply를 등록할 수 없습니다.");
                }
            }

            var pending = new PendingApplyData
            {
                applyToken = Guid.NewGuid().ToString("N"),
                scenePath = scenePath,
                targetGlobalObjectId = globalObjectId,
                targetLocatorJson = targetLocatorJson,
                sourceHandLocatorJson = sourceHandLocatorJson ?? string.Empty,
                runtimeObjectGhostAnchorLocatorJson = runtimeObjectGhostAnchorLocatorJson ?? string.Empty,
                runtimeObjectGhostPrefabPath = string.Empty,
                runtimeObjectGhostName = string.Empty,
                attachHandGhostToRuntimeTarget = useRuntimeTargetAttachment,
                runtimeTargetName = runtimeTarget.targetName ?? string.Empty,
                runtimeTargetRelativeNamePath = runtimeTarget.targetRelativeNamePath ?? Array.Empty<string>(),
                runtimeTargetAnchorLocalPosition = runtimeTarget.anchorLocalPosition,
                runtimeTargetAnchorLocalRotation = runtimeTarget.anchorLocalRotation,
                runtimeTargetWorldScale = runtimeTarget.worldScale,
                recordAssetPath = recordAssetPath,
                handSide = (int)handSide,
                createdAtUtc = DateTime.UtcNow.ToString("o"),
                targetDisplayName = targetObject.name,
                autoApplyAttempted = false,
            };

            if (!TryLoadPendingList(out var pendingEntries))
                pendingEntries = new List<PendingApplyData>();

            // 같은 Target + 같은 손을 다시 캡처하면 오래된 Pending을 새 Record 경로로 교체합니다.
            // 반대 손 또는 다른 Target의 Pending은 그대로 보존하므로 양손을 한 번에 등록할 수 있습니다.
            for (var i = pendingEntries.Count - 1; i >= 0; i--)
            {
                var existing = pendingEntries[i];
                if (existing.handSide == (int)handSide
                    && ((!string.IsNullOrWhiteSpace(existing.targetGlobalObjectId)
                         && !string.IsNullOrWhiteSpace(globalObjectId)
                         && string.Equals(
                            existing.targetGlobalObjectId,
                            globalObjectId,
                            StringComparison.Ordinal))
                        || PendingMatchesTargetAndSide(existing, targetObject, handSide)
                        || (string.Equals(existing.scenePath, scenePath, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(
                                existing.targetDisplayName,
                                targetObject.name,
                                StringComparison.Ordinal))))
                {
                    pendingEntries.RemoveAt(i);
                }
            }

            pendingEntries.Add(pending);
            SavePendingList(pendingEntries);
            ClearLastApplyMessage();

            return new RegisterResult
            {
                success = true,
                message =
                    $"적용 대기 등록: {pending.targetDisplayName} / {HandSideUtility.GetLabel(handSide)} " +
                    $"(전체 {pendingEntries.Count}건)\n" +
                    (useRuntimeTargetAttachment
                        ? "Play Mode를 종료하면 실제 런타임 물체에 손 Ghost를 자동 연결하는 설정이 Scene에 적용됩니다."
                        : "Play Mode를 종료하면 Attach와 Binding이 Scene에 적용됩니다."),
            };
        }

        public static bool TryApplyPendingNow()
        {
            return TryApplyPending(forceRetry: true, out _);
        }

        public static void ClearPending()
        {
            SessionState.EraseString(PendingBatchJsonSessionKey);
            SessionState.EraseString(LegacyPendingJsonSessionKey);
        }

        public static bool PendingMatchesTargetAndSide(GameObject targetObject, HandSide handSide)
        {
            if (targetObject == null || !TryLoadPendingList(out var pendingEntries))
                return false;

            foreach (var pending in pendingEntries)
            {
                if (PendingMatchesTargetAndSide(pending, targetObject, handSide))
                    return true;
            }

            return false;
        }

        public static bool ClearPendingIfMatches(GameObject targetObject, HandSide handSide)
        {
            if (targetObject == null || !TryLoadPendingList(out var pendingEntries))
                return false;

            var removed = false;
            for (var i = pendingEntries.Count - 1; i >= 0; i--)
            {
                if (!PendingMatchesTargetAndSide(pendingEntries[i], targetObject, handSide))
                    continue;

                pendingEntries.RemoveAt(i);
                removed = true;
            }

            if (!removed)
                return false;

            SavePendingList(pendingEntries);
            ClearLastApplyMessage();
            return true;
        }

        static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredEditMode)
                return;

            // Scene 오브젝트가 완전히 복원된 다음 프레임에 적용합니다.
            EditorApplication.delayCall -= TryApplyPendingAfterEditModeReady;
            EditorApplication.delayCall += TryApplyPendingAfterEditModeReady;
        }

        static void TryApplyPendingAfterEditModeReady()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            if (!TryLoadPendingList(out var pendingEntries))
                return;

            var hasUnattempted = false;
            foreach (var pending in pendingEntries)
            {
                if (pending.autoApplyAttempted)
                    continue;

                hasUnattempted = true;
                break;
            }

            if (!hasUnattempted)
                return;

            TryApplyPending(forceRetry: false, out _);
        }

        static bool TryApplyPending(bool forceRetry, out string message)
        {
            message = null;

            if (PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                message = "Prefab Stage에서는 Grab Pose 자동 적용을 수행할 수 없습니다. Scene View에서 Target Scene을 열어 주세요.";
                SetLastApplyMessage(message, succeeded: false);
                MarkAllAutoApplyAttempted();
                return false;
            }

            if (!TryLoadPendingList(out var pendingEntries))
            {
                message = "적용 대기 중인 Grab Pose Record가 없습니다.";
                SetLastApplyMessage(message, succeeded: false);
                return false;
            }

            var remaining = new List<PendingApplyData>();
            var resultSummary = new StringBuilder();
            var appliedCount = 0;
            var failedCount = 0;
            var skippedCount = 0;

            foreach (var pending in pendingEntries)
            {
                if (pending.autoApplyAttempted && !forceRetry)
                {
                    remaining.Add(pending);
                    skippedCount++;
                    continue;
                }

                var side = (HandSide)pending.handSide;
                if (TryApplyPendingInternal(pending, out var entryMessage))
                {
                    appliedCount++;
                    resultSummary.AppendLine(
                        $"[{HandSideUtility.GetLabel(side)}] {pending.targetDisplayName}");
                    resultSummary.AppendLine(entryMessage);
                }
                else
                {
                    failedCount++;
                    pending.autoApplyAttempted = true;
                    remaining.Add(pending);
                    resultSummary.AppendLine(
                        $"[{HandSideUtility.GetLabel(side)}] {pending.targetDisplayName} 적용 실패");
                    resultSummary.AppendLine(entryMessage);
                }

                resultSummary.AppendLine();
            }

            SavePendingList(remaining);

            if (appliedCount == 0 && failedCount == 0)
            {
                message = skippedCount > 0
                    ? LastApplyMessage
                    : "적용할 Grab Pose Record가 없습니다.";
                return false;
            }

            resultSummary.AppendLine(
                $"결과: 성공 {appliedCount}건 / 실패 {failedCount}건" +
                (skippedCount > 0 ? $" / 이전 실패 대기 {skippedCount}건" : string.Empty));
            message = resultSummary.ToString().TrimEnd();

            var succeeded = appliedCount > 0 && failedCount == 0;
            SetLastApplyMessage(message, succeeded);
            return succeeded;
        }

        static bool TryApplyPendingInternal(PendingApplyData pending, out string message)
        {
            message = null;

            if (string.IsNullOrWhiteSpace(pending.applyToken))
            {
                message = "자동 적용 실패: Pending applyToken이 비어 있습니다.";
                return false;
            }

            var activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid())
            {
                message = "자동 적용 실패: 활성 Scene이 없습니다.";
                return false;
            }

            var activeScenePath = activeScene.path;
            if (string.IsNullOrWhiteSpace(activeScenePath))
            {
                message = "자동 적용 실패: 활성 Scene이 저장되지 않았습니다.";
                return false;
            }

            if (!string.Equals(activeScenePath, pending.scenePath, StringComparison.OrdinalIgnoreCase))
            {
                message =
                    $"자동 적용 실패: 활성 Scene('{activeScenePath}')이 Pending Scene('{pending.scenePath}')과 다릅니다. " +
                    "Pending Scene을 연 뒤 다시 시도하세요.";
                return false;
            }

            if (pending.attachHandGhostToRuntimeTarget
                || !string.IsNullOrWhiteSpace(pending.runtimeObjectGhostPrefabPath))
                return TryApplyRuntimeHandGhostAttachmentPending(pending, activeScene, out message);

            var targetGameObject = ResolvePendingTarget(pending, handSide: (HandSide)pending.handSide, out var resolveMessage);
            if (targetGameObject == null)
            {
                message = "자동 적용 실패: 원본 Target Scene Object를 복원하지 못했습니다.\n" + resolveMessage;
                return false;
            }

            if (targetGameObject.scene != activeScene)
            {
                message = "자동 적용 실패: 복원된 Target이 활성 Scene에 속하지 않습니다.";
                return false;
            }

            var grabInteractable = targetGameObject.GetComponent<XRGrabInteractable>();
            if (grabInteractable == null)
            {
                message = "자동 적용 실패: Target에 XRGrabInteractable이 없습니다.";
                return false;
            }

            var record = AssetDatabase.LoadAssetAtPath<HandGrabPoseRecord>(pending.recordAssetPath);
            if (record == null)
            {
                message = $"자동 적용 실패: Record Asset을 찾을 수 없습니다. ({pending.recordAssetPath})";
                return false;
            }

            var handSide = (HandSide)pending.handSide;
            if (!record.MatchesHandSide(handSide))
            {
                message =
                    $"자동 적용 실패: Record handSide={record.HandSide}가 Pending handSide={handSide}와 일치하지 않습니다.";
                return false;
            }

            if (record.HasTargetIdentity)
            {
                if (!HandGrabPoseRecordMatcher.TryBuildTargetIdentity(
                        targetGameObject,
                        out var targetIdentity,
                        out var targetIdentityError))
                {
                    message = "자동 적용 실패: " + targetIdentityError;
                    return false;
                }

                var targetMatch = HandGrabPoseRecordMatcher.Match(
                    record,
                    handSide,
                    targetIdentity);
                if (targetMatch != HandGrabPoseRecordMatcher.MatchKind.ExactGlobalObjectId
                    && targetMatch != HandGrabPoseRecordMatcher.MatchKind.ExactHierarchyLocator)
                {
                    message =
                        "자동 적용 실패: Record의 Target identity/locator가 복원된 Target과 일치하지 않습니다.";
                    return false;
                }
            }
            else
            {
                message =
                    "자동 적용 실패: 레거시 Record에 Target identity/locator가 없습니다. " +
                    "이름으로 자동 연결하지 않으며, 3단계 ObjectField에서 직접 선택해 적용해야 합니다.";
                return false;
            }

            if (!TryApplyToTarget(grabInteractable, handSide, record, out var attachName, out var applyError))
            {
                message = $"자동 적용 실패: {applyError}";
                return false;
            }

            var sb = new StringBuilder();
            sb.AppendLine("적용 완료:");
            sb.AppendLine(attachName);
            sb.AppendLine($"HandGrabPoseBinding {HandSideUtility.GetLabel(handSide)} 슬롯 연결");

            // Auto-add HandGrabPosePlayer for runtime pose application
            if (targetGameObject.GetComponent<HandGrabPosePlayer>() == null)
            {
                Undo.AddComponent<HandGrabPosePlayer>(targetGameObject);
                sb.AppendLine("✓ HandGrabPosePlayer 자동 추가");
            }

            // Auto-migrate to HandSideAwareGrabInteractable
            var migReadiness = HandSideAwareGrabInteractableMigrationService.EvaluateReadiness(targetGameObject);
            if (migReadiness.canMigrate)
            {
                var migResult = HandSideAwareGrabInteractableMigrationService.TryMigrate(targetGameObject);
                sb.AppendLine(migResult.success
                    ? "✓ HandSideAwareGrabInteractable 자동 전환 완료"
                    : $"⚠ 자동 전환 실패 (수동 전환 필요): {migResult.message}");
            }
            else if (migReadiness.existingHandSideAware != null)
            {
                sb.AppendLine("✓ HandSideAwareGrabInteractable 이미 적용됨");
            }
            else
            {
                sb.AppendLine("⚠ HandSideAwareGrabInteractable 전환 불가 — 4단계에서 수동 전환하세요");
            }

            // Window의 비직렬화 상태에 의존하지 않고 Domain Reload 뒤에도 Ghost까지 완성합니다.
            // Scene 손 촬영은 Play 진입 전에 저장한 Edit Mode Locator로 원본 손을 복원합니다.
            if (!TryResolveGhostSource(
                    pending,
                    record,
                    handSide,
                    out var ghostSource,
                    out var ghostSourceMessage))
            {
                message = "자동 적용 일부 실패: Binding/Player는 복구했지만 Ghost 원본 손을 준비하지 못했습니다.\n" +
                          ghostSourceMessage;
                return false;
            }

            var ghost = HandGhostPreviewService.CreateOrUpdateGhostFromRecord(
                targetGameObject,
                ghostSource,
                record,
                HandGhostAppearanceSettings.Default,
                handSide);
            if (!ghost.success)
            {
                message = "자동 적용 일부 실패: Binding/Player는 복구했지만 Ghost 생성에 실패했습니다.\n" + ghost.message;
                return false;
            }
            sb.AppendLine("✓ 손별 Ghost 생성/갱신 및 Target 자식 배치 완료");

            sb.Append("Scene을 저장하세요.");
            EditorSceneManager.MarkSceneDirty(activeScene);

            message = sb.ToString().TrimEnd();
            return true;
        }

        static bool TryApplyRuntimeHandGhostAttachmentPending(
            PendingApplyData pending,
            Scene activeScene,
            out string message)
        {
            message = null;
            var handSide = (HandSide)pending.handSide;
            var record = AssetDatabase.LoadAssetAtPath<HandGrabPoseRecord>(pending.recordAssetPath);
            if (record == null)
            {
                message = $"자동 적용 실패: Record Asset을 찾을 수 없습니다. ({pending.recordAssetPath})";
                return false;
            }

            if (!record.MatchesHandSide(handSide) || !record.HasBoneData)
            {
                message = "자동 적용 실패: 런타임 손 Ghost용 Record의 손 방향 또는 bone 데이터가 유효하지 않습니다.";
                return false;
            }

            var anchorLocator = HandSceneObjectLocator.FromJson(
                pending.runtimeObjectGhostAnchorLocatorJson);
            var anchorResolved = HandSceneObjectLocator.Resolve(
                anchorLocator,
                handSide,
                SceneObjectLocatorRole.RuntimeGhostAnchor,
                allowPlaybackFinderFallback: false);
            if (!anchorResolved.success || anchorResolved.transform == null)
            {
                message = "자동 적용 실패: 런타임 물체 탐색 부모를 복원하지 못했습니다.\n" +
                          anchorResolved.message;
                return false;
            }

            if (anchorResolved.transform.gameObject.scene != activeScene)
            {
                message = "자동 적용 실패: 복원된 런타임 물체 탐색 부모가 활성 Scene에 없습니다.";
                return false;
            }

            if (!TryResolveGhostSource(
                    pending,
                    record,
                    handSide,
                    out var ghostSource,
                    out var ghostSourceMessage))
            {
                message = "자동 적용 실패: 손 Ghost 원본을 준비하지 못했습니다.\n" +
                          ghostSourceMessage;
                return false;
            }

            var isLegacyPending = !pending.attachHandGhostToRuntimeTarget;
            var targetName = isLegacyPending
                ? RuntimeHandGhostAttachmentSetupService.GetTargetNameFromLegacyGhostName(
                    pending.runtimeObjectGhostName)
                : RuntimeHandGhostAttachment.GetStableObjectName(pending.runtimeTargetName);
            var targetRelativeNamePath = isLegacyPending
                ? Array.Empty<string>()
                : pending.runtimeTargetRelativeNamePath ?? Array.Empty<string>();
            var targetAnchorLocalPosition = isLegacyPending
                ? pending.runtimeObjectGhostAnchorLocalPosition
                : pending.runtimeTargetAnchorLocalPosition;
            var targetAnchorLocalRotation = isLegacyPending
                ? pending.runtimeObjectGhostAnchorLocalRotation
                : pending.runtimeTargetAnchorLocalRotation;
            var targetWorldScale = isLegacyPending
                ? pending.runtimeObjectGhostWorldScale
                : pending.runtimeTargetWorldScale;

            var setup = RuntimeHandGhostAttachmentSetupService.CreateOrUpdate(
                anchorResolved.transform.gameObject,
                targetName,
                targetRelativeNamePath,
                targetAnchorLocalPosition,
                targetAnchorLocalRotation,
                targetWorldScale,
                handSide,
                ghostSource,
                record,
                HandGhostAppearanceSettings.Default);
            if (!setup.success)
            {
                message = "자동 적용 실패: " + setup.message;
                return false;
            }

            EditorSceneManager.MarkSceneDirty(activeScene);
            message =
                "런타임 손 Ghost 연결 설정 완료:\n" +
                setup.message + "\n" +
                $"✓ {HandSideUtility.GetLabel(handSide)} 손 Ghost Prefab: {setup.ghostPrefabPath}\n" +
                "Play Mode에서 실제 Grab 물체가 나타나면 손 Ghost가 그 물체의 자식으로 연결됩니다.\n" +
                "실제 물체가 숨겨지거나 제거되면 손 Ghost도 함께 숨겨지거나 제거됩니다.\n" +
                "Scene을 저장하세요.";
            return true;
        }

        static bool TryResolveGhostSource(
            PendingApplyData pending,
            HandGrabPoseRecord record,
            HandSide handSide,
            out Transform ghostSource,
            out string message)
        {
            ghostSource = null;
            message = null;

            if (string.Equals(
                    record.CaptureSource,
                    HandGrabPoseCaptureService.CaptureSourceSceneHand,
                    StringComparison.Ordinal))
            {
                var locator = HandSceneObjectLocator.FromJson(pending.sourceHandLocatorJson);
                if (locator == null
                    && HandSceneObjectLocator.TryGetStored(
                        handSide,
                        SceneObjectLocatorRole.SceneHandRoot,
                        out var storedLocator))
                {
                    locator = storedLocator;
                }

                if (locator == null)
                {
                    message =
                        "Scene 손 Locator가 없습니다. Edit Mode에서 Scene 손 Root를 다시 지정한 뒤 재촬영하세요.";
                    return false;
                }

                var resolved = HandSceneObjectLocator.Resolve(
                    locator,
                    handSide,
                    SceneObjectLocatorRole.SceneHandRoot,
                    allowPlaybackFinderFallback: false);
                if (!resolved.success || resolved.transform == null)
                {
                    message = "Scene 손 Root 복원 실패: " + resolved.message;
                    return false;
                }

                ghostSource = resolved.transform;
                message = resolved.message;
                return true;
            }

            var playback = HandMode2PlaybackHandResolver.Resolve(
                handSide,
                assignedRoot: null,
                mode1Root: null,
                allowSafeSetup: true);
            if (!playback.success || playback.handRoot == null)
            {
                message = playback.message;
                return false;
            }

            ghostSource = playback.handRoot;
            message = playback.message;
            return true;
        }

        static bool TryApplyToTarget(
            XRGrabInteractable grabInteractable,
            HandSide handSide,
            HandGrabPoseRecord record,
            out string attachObjectName,
            out string errorMessage,
            bool useRecordStoredAttach = false)
        {
            attachObjectName = HandGrabPoseBinding.GetAttachObjectName(handSide);
            errorMessage = null;

            var targetRoot = grabInteractable.transform;
            var bindings = targetRoot.GetComponents<HandGrabPoseBinding>();
            if (bindings.Length > 1)
            {
                errorMessage = "HandGrabPoseBinding 컴포넌트가 2개 이상 있어 적용할 수 없습니다.";
                return false;
            }

            if (!TryResolveAttachTransform(targetRoot, handSide, out var attachTransform, out errorMessage))
                return false;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Apply Hand Grab Pose");
            var undoGroup = Undo.GetCurrentGroup();

            try
            {
                Undo.RecordObject(attachTransform, "Apply Grab Attach Pose");
                var wristCorrected = false;
                if (useRecordStoredAttach)
                {
                    attachTransform.localPosition = record.AttachLocalPosition;
                    attachTransform.localRotation = NormalizeOrIdentity(record.AttachLocalRotation);
                    attachTransform.localScale = Vector3.one;
                    attachObjectName += "\n  ✓ Record의 Target-relative Attach Position/Rotation 적용";
                }
                else
                {
                    var (attachPos, attachRot, corrected, corrNote) =
                        ComputeAttachWithWristOffset(handSide, grabInteractable);
                    wristCorrected = corrected;
                    if (wristCorrected)
                    {
                        attachTransform.localPosition = attachPos;
                        attachTransform.localRotation = attachRot;
                        attachTransform.localScale = Vector3.one;
                        attachObjectName += $"\n  {corrNote}";
                    }
                    else
                    {
                        attachTransform.localPosition = record.AttachLocalPosition;
                        attachTransform.localRotation = NormalizeOrIdentity(record.AttachLocalRotation);
                        attachTransform.localScale = Vector3.one;
                        attachObjectName +=
                            $"\n  ✓ Record의 Target-relative Attach 적용 ({corrNote}; Wrist 보정은 ④ 단계에서 재계산 가능)";
                    }
                }

                HandGrabPoseBinding binding;
                if (bindings.Length == 1)
                {
                    binding = bindings[0];
                }
                else
                {
                    binding = Undo.AddComponent<HandGrabPoseBinding>(targetRoot.gameObject);
                }

                Undo.RecordObject(binding, "Apply Hand Grab Pose Binding");
                var setResult = binding.SetBinding(handSide, record, attachTransform);
                if (!setResult.success)
                {
                    errorMessage = setResult.errorMessage;
                    Undo.RevertAllDownToGroup(undoGroup);
                    return false;
                }

                // Controller Wrist Offset 보정 여부를 Binding에 기록합니다.
                // 폴백(보정 불가) 상태는 false → 2차 완료 조건 미충족으로 표시됩니다.
                binding.SetWristCorrectionApplied(handSide, wristCorrected);

                EditorUtility.SetDirty(binding);
                EditorUtility.SetDirty(attachTransform);
            }
            catch (Exception ex)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                errorMessage = $"Binding/Attach 적용 중 예외가 발생했습니다: {ex.Message}";
                Debug.LogException(ex, grabInteractable);
                return false;
            }

            Undo.CollapseUndoOperations(undoGroup);
            return true;
        }

        /// <summary>
        /// Edit Mode에서 이미 저장된 Record를 Target의 손별 Binding에 복구 적용합니다.
        /// 자동 복구는 Target Locator의 정확한 일치를 요구하고, 사용자가 직접 선택한 경우에만 이를 생략할 수 있습니다.
        /// </summary>
        public static bool TryApplyRecordToTargetNow(
            GameObject targetObject,
            HandSide handSide,
            HandGrabPoseRecord record,
            bool requireExactTargetMatch,
            out string message)
        {
            return TryApplyRecordToTargetNow(
                targetObject,
                handSide,
                record,
                requireExactTargetMatch,
                preferredGrabInteractable: null,
                out message);
        }

        public static bool TryApplyRecordToTargetNow(
            GameObject targetObject,
            HandSide handSide,
            HandGrabPoseRecord record,
            bool requireExactTargetMatch,
            XRGrabInteractable preferredGrabInteractable,
            out string message)
        {
            try
            {
                message = null;
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    return FailDirectApply("Record/Binding 복구는 Edit Mode에서 수행하세요.", targetObject, record, out message);

                if (targetObject == null)
                    return FailDirectApply("Target이 지정되지 않았습니다.", targetObject, record, out message);
                if (record == null)
                    return FailDirectApply("Record가 지정되지 않았습니다.", targetObject, record, out message);

                if (!record.MatchesHandSide(handSide))
                    return FailDirectApply(
                        $"{HandSideUtility.GetLabel(handSide)} 슬롯에는 {HandSideUtility.GetLabel(record.HandSide)} Record를 적용할 수 없습니다.",
                        targetObject,
                        record,
                        out message);
                if (!record.HasBoneData)
                    return FailDirectApply("Record bone 데이터가 비어 있어 안전하게 적용할 수 없습니다.", targetObject, record, out message);
                if (!record.AreSpatialRotationsValid)
                    return FailDirectApply("Record의 공간 회전 Quaternion이 유효하지 않아 적용할 수 없습니다.", targetObject, record, out message);

                var grabSetup = HandGrabTargetResolver.TryEnsureGrabConfiguration(
                    targetObject,
                    preferredGrabInteractable);
                if (!grabSetup.success || grabSetup.grabInteractable == null || grabSetup.canonicalTarget == null)
                {
                    return FailDirectApply(
                        "Canonical Grab Target 해석/구성 실패: " + grabSetup.message,
                        targetObject,
                        record,
                        out message);
                }

                var canonicalTarget = grabSetup.canonicalTarget;
                var grab = grabSetup.grabInteractable;

                if (requireExactTargetMatch)
                {
                    if (!HandGrabPoseRecordMatcher.TryBuildTargetIdentity(
                            canonicalTarget,
                            out var identity,
                            out var identityError))
                        return FailDirectApply(identityError, targetObject, record, out message);

                    var match = HandGrabPoseRecordMatcher.Match(record, handSide, identity);
                    if (match != HandGrabPoseRecordMatcher.MatchKind.ExactGlobalObjectId
                        && match != HandGrabPoseRecordMatcher.MatchKind.ExactHierarchyLocator)
                    {
                        return FailDirectApply(
                            "Record의 Target identity/locator가 현재 Target과 정확히 일치하지 않아 자동 연결하지 않았습니다.",
                            canonicalTarget,
                            record,
                            out message);
                    }
                }

                if (!TryApplyToTarget(
                        grab,
                        handSide,
                        record,
                        out var attachName,
                        out var applyError,
                        useRecordStoredAttach: !requireExactTargetMatch))
                    return FailDirectApply(applyError, canonicalTarget, record, out message);

                var player = canonicalTarget.GetComponent<HandGrabPosePlayer>();
                if (player == null)
                    player = Undo.AddComponent<HandGrabPosePlayer>(canonicalTarget);

                var migrationMessage = string.Empty;
                var migration = HandSideAwareGrabInteractableMigrationService.EvaluateReadiness(canonicalTarget);
                if (migration.canMigrate)
                {
                    var migrationResult = HandSideAwareGrabInteractableMigrationService.TryMigrate(canonicalTarget);
                    migrationMessage = migrationResult.success
                        ? "HandSideAwareGrabInteractable 런타임 구성 적용 완료"
                        : $"HandSideAwareGrabInteractable 자동 구성 경고: {migrationResult.message}";
                }
                else if (migration.existingHandSideAware != null)
                {
                    migrationMessage = "HandSideAwareGrabInteractable 런타임 구성 확인 완료";
                }
                else if (migration.blockers != null && migration.blockers.Count > 0)
                {
                    migrationMessage =
                        "HandSideAwareGrabInteractable 자동 구성 경고: " +
                        string.Join(" / ", migration.blockers);
                }

                var identityMessage = string.Empty;
                if (!requireExactTargetMatch)
                {
                    if (!HandGrabPoseRecordMatcher.TryUpdateTargetIdentity(
                            record,
                            canonicalTarget,
                            out _,
                            out var updateMessage))
                        identityMessage = "Record Target identity 갱신 경고: " + updateMessage;
                    else
                        identityMessage = updateMessage;
                }

                var binding = canonicalTarget.GetComponent<HandGrabPoseBinding>();
                EditorUtility.SetDirty(targetObject);
                EditorUtility.SetDirty(canonicalTarget);
                if (binding != null)
                    EditorUtility.SetDirty(binding);
                EditorUtility.SetDirty(record);
                if (player != null)
                    EditorUtility.SetDirty(player);
                if (canonicalTarget.scene.IsValid() && canonicalTarget.scene.isLoaded)
                    EditorSceneManager.MarkSceneDirty(canonicalTarget.scene);

                var sideLabel = HandSideUtility.GetLabel(handSide);
                var result = new StringBuilder();
                result.AppendLine($"{sideLabel} Record를 {canonicalTarget.name} Binding에 적용했습니다.");
                result.AppendLine($"사용자 선택 대상: {HandGrabTargetResolver.GetHierarchyPath(targetObject.transform)}");
                result.AppendLine($"Canonical Grab Target: {HandGrabTargetResolver.GetHierarchyPath(canonicalTarget.transform)}");
                if (grabSetup.changed)
                    result.AppendLine(grabSetup.message);
                result.AppendLine(attachName);
                result.AppendLine("HandGrabPosePlayer 확인 완료");
                if (!string.IsNullOrWhiteSpace(migrationMessage))
                    result.AppendLine(migrationMessage);
                if (!string.IsNullOrWhiteSpace(identityMessage))
                    result.AppendLine(identityMessage);
                message = result.ToString().TrimEnd();
                SetLastApplyMessage(message, succeeded: true);
                Debug.Log($"[HandGrabPoseBinding] {message}", canonicalTarget);
                return true;
            }
            catch (Exception ex)
            {
                message = $"Record를 Binding에 적용하는 중 예외가 발생했습니다: {ex.Message}";
                SetLastApplyMessage(message, succeeded: false);
                Debug.LogException(ex, targetObject != null ? targetObject : record);
                return false;
            }
        }

        static bool FailDirectApply(
            string reason,
            GameObject targetObject,
            HandGrabPoseRecord record,
            out string message)
        {
            message = string.IsNullOrWhiteSpace(reason) ? "알 수 없는 적용 오류가 발생했습니다." : reason;
            SetLastApplyMessage(message, succeeded: false);
            Debug.LogError(
                $"[HandGrabPoseBinding] {message}",
                targetObject != null ? (UnityEngine.Object)targetObject : record);
            return false;
        }

        static Quaternion NormalizeOrIdentity(Quaternion rotation)
        {
            var magnitude = rotation.x * rotation.x + rotation.y * rotation.y
                + rotation.z * rotation.z + rotation.w * rotation.w;
            return magnitude > 0.000001f ? Quaternion.Normalize(rotation) : Quaternion.identity;
        }

        static bool TryResolveAttachTransform(
            Transform targetRoot,
            HandSide handSide,
            out Transform attachTransform,
            out string errorMessage)
        {
            attachTransform = null;
            errorMessage = null;

            var attachName = HandGrabPoseBinding.GetAttachObjectName(handSide);
            Transform firstMatch = null;
            var matchCount = 0;

            for (var i = 0; i < targetRoot.childCount; i++)
            {
                var child = targetRoot.GetChild(i);
                if (!string.Equals(child.name, attachName, StringComparison.Ordinal))
                    continue;

                matchCount++;
                if (firstMatch == null)
                    firstMatch = child;
            }

            if (matchCount > 1)
            {
                errorMessage = $"Target에 '{attachName}' 이름의 Attach Transform이 {matchCount}개 있어 적용할 수 없습니다.";
                return false;
            }

            if (firstMatch != null)
            {
                attachTransform = firstMatch;
                return true;
            }

            var attachObject = new GameObject(attachName);
            Undo.RegisterCreatedObjectUndo(attachObject, "Create Hand Grab Attach");
            attachTransform = attachObject.transform;
            attachTransform.SetParent(targetRoot, false);
            return true;
        }

        static bool TryGetGlobalObjectIdString(
            UnityEngine.Object target,
            out string globalObjectIdString,
            out string errorMessage)
        {
            globalObjectIdString = null;
            errorMessage = null;

            if (target == null)
            {
                errorMessage = "Target GlobalObjectId를 구할 수 없습니다. (null)";
                return false;
            }

            try
            {
                var globalObjectId = GlobalObjectId.GetGlobalObjectIdSlow(target);
                globalObjectIdString = globalObjectId.ToString();
                if (!HandGrabPoseRecordMatcher.IsUsableGlobalObjectId(globalObjectIdString))
                {
                    errorMessage = "Target GlobalObjectId가 Runtime/invalid 값입니다.";
                    globalObjectIdString = string.Empty;
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Target GlobalObjectId를 구하지 못했습니다: {ex.Message}";
                return false;
            }
        }

        static GameObject ResolveGameObject(UnityEngine.Object resolvedObject)
        {
            if (resolvedObject == null)
                return null;

            if (resolvedObject is GameObject gameObject)
                return gameObject;

            if (resolvedObject is Component component)
                return component.gameObject;

            return null;
        }

        static bool TryLoadPendingList(out List<PendingApplyData> pendingEntries)
        {
            pendingEntries = new List<PendingApplyData>();

            var batchJson = SessionState.GetString(PendingBatchJsonSessionKey, string.Empty);
            if (!string.IsNullOrWhiteSpace(batchJson))
            {
                try
                {
                    var batch = JsonUtility.FromJson<PendingApplyBatchData>(batchJson);
                    if (batch?.entries != null)
                    {
                        foreach (var pending in batch.entries)
                        {
                            if (IsValidPending(pending))
                                pendingEntries.Add(pending);
                        }
                    }
                }
                catch
                {
                    pendingEntries.Clear();
                }
            }

            if (pendingEntries.Count > 0)
                return true;

            // 0.2.0의 단일 Pending SessionState가 남아 있으면 V2 목록으로 자동 이관합니다.
            var legacyJson = SessionState.GetString(LegacyPendingJsonSessionKey, string.Empty);
            if (string.IsNullOrWhiteSpace(legacyJson))
                return false;

            try
            {
                var legacyPending = JsonUtility.FromJson<PendingApplyData>(legacyJson);
                if (!IsValidPending(legacyPending))
                    return false;

                pendingEntries.Add(legacyPending);
                SavePendingList(pendingEntries);
                return true;
            }
            catch
            {
                pendingEntries.Clear();
                return false;
            }
        }

        static bool IsValidPending(PendingApplyData pending)
        {
            return pending != null
                && !string.IsNullOrWhiteSpace(pending.applyToken)
                && !string.IsNullOrWhiteSpace(pending.scenePath)
                && (!string.IsNullOrWhiteSpace(pending.targetGlobalObjectId)
                    || !string.IsNullOrWhiteSpace(pending.targetLocatorJson)
                    || (pending.attachHandGhostToRuntimeTarget
                        && !string.IsNullOrWhiteSpace(pending.runtimeObjectGhostAnchorLocatorJson)
                        && !string.IsNullOrWhiteSpace(pending.runtimeTargetName))
                    || (!string.IsNullOrWhiteSpace(pending.runtimeObjectGhostPrefabPath)
                        && !string.IsNullOrWhiteSpace(pending.runtimeObjectGhostAnchorLocatorJson)))
                && !string.IsNullOrWhiteSpace(pending.recordAssetPath)
                && (pending.handSide == (int)HandSide.Left
                    || pending.handSide == (int)HandSide.Right);
        }

        static void SavePendingList(List<PendingApplyData> pendingEntries)
        {
            SessionState.EraseString(LegacyPendingJsonSessionKey);

            if (pendingEntries == null || pendingEntries.Count == 0)
            {
                SessionState.EraseString(PendingBatchJsonSessionKey);
                return;
            }

            var batch = new PendingApplyBatchData { entries = pendingEntries };
            SessionState.SetString(PendingBatchJsonSessionKey, JsonUtility.ToJson(batch));
        }

        static void MarkAllAutoApplyAttempted()
        {
            if (!TryLoadPendingList(out var pendingEntries))
                return;

            foreach (var pending in pendingEntries)
                pending.autoApplyAttempted = true;

            SavePendingList(pendingEntries);
        }

        static PendingSummary ToSummary(PendingApplyData pending)
        {
            return new PendingSummary
            {
                targetDisplayName = pending.targetDisplayName,
                handSide = (HandSide)pending.handSide,
                scenePath = pending.scenePath,
                recordAssetPath = pending.recordAssetPath,
                autoApplyAttempted = pending.autoApplyAttempted,
            };
        }

        static bool PendingMatchesTargetAndSide(
            PendingApplyData pending,
            GameObject targetObject,
            HandSide handSide)
        {
            if (!IsValidPending(pending)
                || targetObject == null
                || (HandSide)pending.handSide != handSide)
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(pending.targetGlobalObjectId)
                && GlobalObjectId.TryParse(pending.targetGlobalObjectId, out var globalObjectId))
            {
                var resolved = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalObjectId);
                if (ResolveGameObject(resolved) == targetObject)
                    return true;
            }

            if (string.IsNullOrWhiteSpace(pending.targetLocatorJson))
                return false;

            try
            {
                var locator = HandSceneObjectLocator.FromJson(pending.targetLocatorJson);
                if (locator == null
                    || !string.Equals(
                        locator.scenePath,
                        targetObject.scene.path,
                        StringComparison.OrdinalIgnoreCase)
                    || !HandSceneObjectLocator.TryBuildHierarchyPaths(
                        targetObject.transform,
                        out var siblingPath,
                        out var namePath,
                        out _))
                    return false;

                return PathsEqual(locator.siblingIndexPath, siblingPath)
                    && PathsEqual(locator.transformNamePath, namePath);
            }
            catch
            {
                return false;
            }
        }

        static void SetLastApplyMessage(string message, bool succeeded)
        {
            SessionState.SetString(LastApplyMessageSessionKey, message ?? string.Empty);
            SessionState.SetBool(LastApplySucceededSessionKey, succeeded);
        }

        static void ClearLastApplyMessage()
        {
            SessionState.EraseString(LastApplyMessageSessionKey);
            SessionState.SetBool(LastApplySucceededSessionKey, false);
        }

        static RegisterResult Failed(string message) =>
            new() { success = false, message = message };

        static string BuildTargetLocatorJson(
            GameObject targetObject,
            HandSide handSide,
            string runtimeGlobalObjectId)
        {
            if (targetObject == null)
                return string.Empty;

            if (HandSceneObjectLocator.TryGetStored(
                    handSide,
                    SceneObjectLocatorRole.GrabTarget,
                    out var stored)
                && HandSceneObjectLocator.TryBuildHierarchyPaths(
                    targetObject.transform,
                    out var currentSiblingPath,
                    out var currentNamePath,
                    out _)
                && PathsEqual(stored.siblingIndexPath, currentSiblingPath)
                && PathsEqual(stored.transformNamePath, currentNamePath))
            {
                return HandSceneObjectLocator.ToJson(stored);
            }

            if (!HandSceneObjectLocator.TryBuildHierarchyPaths(
                    targetObject.transform,
                    out var siblingPath,
                    out var namePath,
                    out _))
                return string.Empty;

            var scene = targetObject.scene;
            return HandSceneObjectLocator.ToJson(new HandSceneObjectLocator.SceneObjectLocatorData
            {
                scenePath = scene.path,
                sceneGuid = AssetDatabase.AssetPathToGUID(scene.path),
                editModeGlobalObjectId = runtimeGlobalObjectId ?? string.Empty,
                siblingIndexPath = siblingPath,
                transformNamePath = namePath,
                handSide = (int)handSide,
                targetRole = (int)SceneObjectLocatorRole.GrabTarget,
                skeletonValid = targetObject.GetComponent<XRGrabInteractable>() != null,
                capturedAtUtc = DateTime.UtcNow.ToString("o"),
                isValid = true,
            });
        }

        static GameObject ResolvePendingTarget(
            PendingApplyData pending,
            HandSide handSide,
            out string message)
        {
            message = null;
            if (!string.IsNullOrWhiteSpace(pending.targetLocatorJson))
            {
                try
                {
                    var locator = HandSceneObjectLocator.FromJson(pending.targetLocatorJson);
                    var located = HandSceneObjectLocator.Resolve(
                        locator,
                        handSide,
                        SceneObjectLocatorRole.GrabTarget,
                        allowPlaybackFinderFallback: false);
                    if (located.success && located.transform != null)
                    {
                        message = "Target Locator로 원본 Scene Object를 복원했습니다.";
                        return located.transform.gameObject;
                    }

                    message = located.message;
                }
                catch (Exception ex)
                {
                    message = "Target Locator 파싱 실패: " + ex.Message;
                }
            }

            if (!string.IsNullOrWhiteSpace(pending.targetGlobalObjectId)
                && GlobalObjectId.TryParse(pending.targetGlobalObjectId, out var globalObjectId))
            {
                var resolvedObject = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalObjectId);
                var target = ResolveGameObject(resolvedObject);
                if (target != null)
                {
                    message = "Target GlobalObjectId fallback으로 복원했습니다.";
                    return target;
                }
            }

            return null;
        }

        static bool PathsEqual<T>(IReadOnlyList<T> left, IReadOnlyList<T> right)
        {
            if (left == null || right == null || left.Count != right.Count)
                return false;
            for (var i = 0; i < left.Count; i++)
                if (!EqualityComparer<T>.Default.Equals(left[i], right[i]))
                    return false;
            return true;
        }

        // ── Wrist Offset 보정 ────────────────────────────────────────────────

        /// <summary>
        /// Ghost Wrist(Target local) × inverse(Controller Wrist in Interactor) 공식으로
        /// Object Attach local Pose를 계산합니다.
        /// Ghost가 없으면 Attach Pose를 변경하지 않습니다.
        /// </summary>
        static (Vector3 pos, Quaternion rot, bool corrected, string note) ComputeAttachWithWristOffset(
            HandSide handSide,
            XRGrabInteractable grabInteractable)
        {
            if (grabInteractable == null)
            {
                return (Vector3.zero, Quaternion.identity, false, "XRGrabInteractable 없음");
            }

            var compute = HandAttachWristCorrectionService.TryComputeAttachLocalPose(
                grabInteractable.transform,
                handSide,
                grabInteractable);

            if (!compute.success)
            {
                return (Vector3.zero, Quaternion.identity, false, compute.errorMessage);
            }

            Debug.Log(compute.validationLog);
            return (
                compute.attachLocalPosition,
                compute.attachLocalRotation,
                true,
                "✓ Ghost Wrist 기준 Wrist Offset 보정");
        }

        static bool TryFindInteractorAttach(
            HandSide handSide,
            XRGrabInteractable grabInteractable,
            out Transform attach,
            out string error)
        {
            return HandAttachWristCorrectionService.TryFindInteractorAttach(
                handSide,
                grabInteractable,
                out attach,
                out error);
        }
    }
}
