using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// Play 중 캡처한 런타임 Target 정보를 영구 Scene Anchor의
    /// RuntimeHandGhostAttachment 설정으로 변환합니다.
    /// </summary>
    internal static class RuntimeHandGhostAttachmentSetupService
    {
        internal struct CaptureDescriptor
        {
            public bool success;
            public string message;
            public string targetName;
            public string[] targetRelativeNamePath;
            public Vector3 anchorLocalPosition;
            public Quaternion anchorLocalRotation;
            public Vector3 worldScale;
        }

        internal struct SetupResult
        {
            public bool success;
            public string message;
            public Component attachment;
            public string ghostPrefabPath;
        }

        internal static CaptureDescriptor CaptureDescriptorFromPlay(
            GameObject runtimeTarget,
            GameObject persistentAnchor)
        {
            if (!EditorApplication.isPlaying)
                return CaptureFailed("런타임 물체 정보는 Play Mode에서만 촬영할 수 있습니다.");
            if (runtimeTarget == null)
                return CaptureFailed("Play Mode에서 생성된 실제 Grab 물체가 지정되지 않았습니다.");
            if (persistentAnchor == null)
                return CaptureFailed("Play 종료 후에도 남는 Scene 탐색 부모가 지정되지 않았습니다.");
            if (!runtimeTarget.scene.IsValid()
                || runtimeTarget.scene != persistentAnchor.scene)
                return CaptureFailed("실제 Grab 물체와 Scene 탐색 부모가 같은 Scene에 있지 않습니다.");

            if (!TryBuildRelativeNamePath(
                    persistentAnchor.transform,
                    runtimeTarget.transform,
                    out var relativeNamePath))
            {
                return CaptureFailed(
                    "실제 Grab 물체가 지정한 Scene 탐색 부모의 자식이 아닙니다. " +
                    "런타임 물체가 생성되는 상위 Scene 오브젝트를 지정하세요.");
            }

            return new CaptureDescriptor
            {
                success = true,
                message = "실제 런타임 Grab 물체 식별 정보 촬영 완료",
                targetName = RuntimeHandGhostAttachment.GetStableObjectName(runtimeTarget.name),
                targetRelativeNamePath = relativeNamePath,
                anchorLocalPosition = persistentAnchor.transform.InverseTransformPoint(
                    runtimeTarget.transform.position),
                anchorLocalRotation = NormalizeOrIdentity(
                    Quaternion.Inverse(persistentAnchor.transform.rotation)
                    * runtimeTarget.transform.rotation),
                worldScale = runtimeTarget.transform.lossyScale,
            };
        }

        internal static SetupResult CreateOrUpdate(
            GameObject persistentAnchor,
            string targetName,
            string[] targetRelativeNamePath,
            Vector3 targetAnchorLocalPosition,
            Quaternion targetAnchorLocalRotation,
            Vector3 targetWorldScale,
            HandSide handSide,
            Transform ghostSource,
            HandGrabPoseRecord record,
            HandGhostAppearanceSettings appearance)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return SetupFailed("런타임 손 Ghost 연결 설정은 Edit Mode에서만 적용할 수 있습니다.");
            if (persistentAnchor == null
                || !persistentAnchor.scene.IsValid()
                || !persistentAnchor.scene.isLoaded)
                return SetupFailed("런타임 물체 탐색 부모를 열린 Scene에서 찾지 못했습니다.");
            if (ghostSource == null)
                return SetupFailed("손 Ghost를 만들 원본 손 Root가 없습니다.");
            if (record == null || !record.HasBoneData || !record.MatchesHandSide(handSide))
                return SetupFailed("손 Ghost Record의 손 방향 또는 bone 데이터가 유효하지 않습니다.");
            if (!StandaloneGhostSupportUtility.EnsureReady(out var supportMessage))
                return SetupFailed(supportMessage);

            var stableTargetName = RuntimeHandGhostAttachment.GetStableObjectName(targetName);
            GameObject proxy = null;
            try
            {
                // 실제 물체는 Play 종료 후 사라졌으므로 같은 Transform을 가진 임시 Target에서
                // 손 Ghost Prefab만 생성합니다. 임시 Target과 Scene Ghost는 즉시 제거됩니다.
                proxy = new GameObject(stableTargetName);
                proxy.transform.SetParent(persistentAnchor.transform, false);
                proxy.transform.localPosition = targetAnchorLocalPosition;
                proxy.transform.localRotation = NormalizeOrIdentity(targetAnchorLocalRotation);
                SetWorldScale(proxy.transform, targetWorldScale);

                var ghost = HandGhostPreviewService.CreateOrUpdateGhostFromRecord(
                    proxy,
                    ghostSource,
                    record,
                    appearance,
                    handSide);
                if (!ghost.success || string.IsNullOrWhiteSpace(ghost.ghostPrefabPath))
                {
                    return SetupFailed(
                        "런타임 물체에 연결할 손 Ghost Prefab 생성 실패:\n" + ghost.message);
                }

                var ghostPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ghost.ghostPrefabPath);
                if (ghostPrefab == null)
                    return SetupFailed("생성한 손 Ghost Prefab을 다시 불러오지 못했습니다.");

                RuntimeHandGhostAttachment legacyAttachment = null;
                foreach (var candidate in persistentAnchor.GetComponents<RuntimeHandGhostAttachment>())
                {
                    if (candidate != null
                        && candidate.Matches(stableTargetName, targetRelativeNamePath, handSide))
                    {
                        legacyAttachment = candidate;
                        break;
                    }
                }

                var attachment = StandaloneGhostSupportUtility.FindMatchingAttachment(
                    persistentAnchor,
                    stableTargetName,
                    targetRelativeNamePath,
                    handSide);
                var created = attachment == null;
                if (created)
                    attachment = StandaloneGhostSupportUtility.EnsureAttachment(persistentAnchor, true);
                else
                    Undo.RecordObject(attachment, "Update Runtime Hand Ghost Attachment");

                var attachmentData = new SerializedObject(attachment);
                var ghostVisible = legacyAttachment != null
                    ? legacyAttachment.GhostVisible
                    : created || (attachmentData.FindProperty("m_GhostVisible")?.boolValue ?? true);
                var ghostColor = legacyAttachment != null
                    ? legacyAttachment.GhostColor
                    : created
                        ? appearance.rimColor
                        : attachmentData.FindProperty("m_GhostColor")?.colorValue ?? appearance.rimColor;

                StandaloneGhostSupportUtility.ConfigureAttachment(
                    attachment,
                    stableTargetName,
                    targetRelativeNamePath,
                    handSide,
                    ghostPrefab,
                    ghostVisible,
                    ghostColor);
                if (legacyAttachment != null)
                    Undo.DestroyObjectImmediate(legacyAttachment);
                EditorUtility.SetDirty(attachment);

                RuntimeObjectGhostPersistenceService.RemoveRestoredGhost(
                    persistentAnchor,
                    stableTargetName);
                EditorSceneManager.MarkSceneDirty(persistentAnchor.scene);

                return new SetupResult
                {
                    success = true,
                    attachment = attachment,
                    ghostPrefabPath = ghost.ghostPrefabPath,
                    message =
                        $"{(created ? "생성" : "갱신")} 완료: " +
                        $"{persistentAnchor.name}의 Runtime Hand Ghost Attachment\n" +
                        $"실제 Target: {stableTargetName} · {HandSideUtility.GetLabel(handSide)} 손\n" +
                        "실제 Target이 나타날 때 손 Ghost가 자식으로 연결됩니다.",
                };
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, persistentAnchor);
                return SetupFailed("런타임 손 Ghost 연결 설정 실패: " + exception.Message);
            }
            finally
            {
                if (proxy != null)
                    UnityEngine.Object.DestroyImmediate(proxy);
                Selection.activeGameObject = persistentAnchor;
                SceneView.RepaintAll();
            }
        }

        internal static bool TryBuildRelativeNamePath(
            Transform ancestor,
            Transform target,
            out string[] relativeNamePath)
        {
            relativeNamePath = Array.Empty<string>();
            if (ancestor == null || target == null || ancestor == target)
                return false;

            var names = new List<string>();
            var current = target;
            while (current != null && current != ancestor)
            {
                names.Add(RuntimeHandGhostAttachment.GetStableObjectName(current.name));
                current = current.parent;
            }

            if (current != ancestor)
                return false;

            names.Reverse();
            relativeNamePath = names.ToArray();
            return relativeNamePath.Length > 0;
        }

        internal static string GetTargetNameFromLegacyGhostName(string ghostName)
        {
            var value = string.IsNullOrWhiteSpace(ghostName)
                ? "RuntimeObject"
                : ghostName.Trim();
            if (value.EndsWith(ObjectGhostPreviewService.GhostSuffix, StringComparison.Ordinal))
            {
                value = value.Substring(
                    0,
                    value.Length - ObjectGhostPreviewService.GhostSuffix.Length);
            }

            return RuntimeHandGhostAttachment.GetStableObjectName(value);
        }

        static void SetWorldScale(Transform target, Vector3 desiredWorldScale)
        {
            var parentScale = target.parent != null ? target.parent.lossyScale : Vector3.one;
            target.localScale = new Vector3(
                SafeDivide(desiredWorldScale.x, parentScale.x),
                SafeDivide(desiredWorldScale.y, parentScale.y),
                SafeDivide(desiredWorldScale.z, parentScale.z));
        }

        static float SafeDivide(float value, float divisor) =>
            Mathf.Abs(divisor) > 0.000001f ? value / divisor : value;

        static Quaternion NormalizeOrIdentity(Quaternion value)
        {
            var magnitude = value.x * value.x + value.y * value.y
                + value.z * value.z + value.w * value.w;
            if (magnitude <= 0.000001f
                || float.IsNaN(magnitude)
                || float.IsInfinity(magnitude))
                return Quaternion.identity;
            return Quaternion.Normalize(value);
        }

        static CaptureDescriptor CaptureFailed(string message) =>
            new() { success = false, message = message };

        static SetupResult SetupFailed(string message) =>
            new() { success = false, message = message };
    }
}
