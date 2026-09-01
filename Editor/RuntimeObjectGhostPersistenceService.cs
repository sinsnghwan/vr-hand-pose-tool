using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// Play Mode에서만 존재하는 Grab Object의 시각 구조를 Prefab으로 보존하고,
    /// Edit Mode 복귀 후 영속 Scene Anchor 아래에 Object Ghost로 복원합니다.
    /// </summary>
    internal static class RuntimeObjectGhostPersistenceService
    {
        internal const string PrefabFolder = "Assets/VRHandPoseToolOutput/ObjectGhosts";

        internal struct CaptureResult
        {
            public bool success;
            public string message;
            public string prefabPath;
            public string ghostName;
            public Vector3 anchorLocalPosition;
            public Quaternion anchorLocalRotation;
            public Vector3 worldScale;
            public int rendererCount;
            public int removedComponentCount;
        }

        internal struct RestoreResult
        {
            public bool success;
            public string message;
            public GameObject ghost;
        }

        internal static CaptureResult CaptureDuringPlay(
            GameObject source,
            GameObject persistentAnchor,
            HandGhostAppearanceSettings appearance)
        {
            if (!EditorApplication.isPlaying)
                return CaptureFailed("런타임 Object Ghost 촬영은 Play Mode에서만 가능합니다.");
            if (source == null)
                return CaptureFailed("Play Mode에서 잡을 실제 물체가 지정되지 않았습니다.");
            if (persistentAnchor == null)
                return CaptureFailed("Play 종료 후 Ghost를 둘 Scene Anchor가 지정되지 않았습니다.");
            if (!source.scene.IsValid() || source.scene != persistentAnchor.scene)
                return CaptureFailed("실제 물체와 Ghost 저장 Anchor가 같은 Scene에 있지 않습니다.");

            var sourceRenderers = source.GetComponentsInChildren<Renderer>(true);
            if (sourceRenderers.Length == 0)
                return CaptureFailed("잡을 실제 물체 아래에서 Renderer를 찾지 못했습니다.");

            var result = new CaptureResult
            {
                ghostName = GetStableSourceName(source.name) + ObjectGhostPreviewService.GhostSuffix,
                anchorLocalPosition = persistentAnchor.transform.InverseTransformPoint(source.transform.position),
                anchorLocalRotation = NormalizeOrIdentity(
                    Quaternion.Inverse(persistentAnchor.transform.rotation) * source.transform.rotation),
                worldScale = source.transform.lossyScale,
            };

            GameObject preparedGhost = null;
            try
            {
                var material = ObjectGhostMaterialUtility.GetOrCreateMaterial(appearance);
                preparedGhost = UnityEngine.Object.Instantiate(source);
                preparedGhost.name = result.ghostName;

                result.removedComponentCount =
                    ObjectGhostPreviewService.StripNonVisualComponents(preparedGhost);
                var renderers = preparedGhost.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                    throw new InvalidOperationException("복제된 Object Ghost에서 Renderer가 모두 사라졌습니다.");

                foreach (var renderer in renderers)
                    ObjectGhostMaterialUtility.Apply(renderer, material);

                var displaySettings = preparedGhost.GetComponent<GhostDisplaySettings>();
                if (displaySettings == null)
                    displaySettings = preparedGhost.AddComponent<GhostDisplaySettings>();
                displaySettings.Configure(true, appearance.rimColor);

                // 배치 정보는 Pending 데이터에 별도로 보관합니다. Prefab Root는 identity로 저장해
                // 다른 부모 Scale 아래에서도 캡처 당시 world scale을 정확히 복원할 수 있게 합니다.
                preparedGhost.transform.SetParent(null, true);
                preparedGhost.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                preparedGhost.transform.localScale = Vector3.one;

                EnsurePrefabFolder();
                result.prefabPath = GetPrefabPath(source.name);
                PrefabUtility.SaveAsPrefabAsset(preparedGhost, result.prefabPath, out var saved);
                if (!saved || AssetDatabase.LoadAssetAtPath<GameObject>(result.prefabPath) == null)
                    throw new InvalidOperationException("Object Ghost Prefab 저장 후 다시 불러오지 못했습니다.");

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                result.rendererCount = renderers.Length;
                result.success = true;
                result.message =
                    $"런타임 물체 보존 완료: {result.prefabPath}\n" +
                    $"Renderer {result.rendererCount}개 · 비시각 컴포넌트 {result.removedComponentCount}개 제거";
                return result;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, source);
                return CaptureFailed("런타임 Object Ghost 보존 실패: " + exception.Message);
            }
            finally
            {
                if (preparedGhost != null)
                    UnityEngine.Object.DestroyImmediate(preparedGhost);
            }
        }

        internal static RestoreResult RestoreInEditMode(
            GameObject persistentAnchor,
            string prefabPath,
            string ghostName,
            Vector3 anchorLocalPosition,
            Quaternion anchorLocalRotation,
            Vector3 worldScale)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return RestoreFailed("Object Ghost 복원은 Edit Mode에서만 가능합니다.");
            if (persistentAnchor == null)
                return RestoreFailed("Object Ghost 저장 Anchor를 복원하지 못했습니다.");
            if (!persistentAnchor.scene.IsValid() || !persistentAnchor.scene.isLoaded)
                return RestoreFailed("Object Ghost 저장 Anchor가 열린 Scene에 없습니다.");
            if (string.IsNullOrWhiteSpace(prefabPath))
                return RestoreFailed("Object Ghost Prefab 경로가 비어 있습니다.");

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                return RestoreFailed($"Object Ghost Prefab을 찾지 못했습니다. ({prefabPath})");

            try
            {
                var container = GetOrCreateContainer(persistentAnchor);
                var resolvedName = string.IsNullOrWhiteSpace(ghostName)
                    ? prefab.name
                    : ghostName.Trim();
                var ghost = FindDirectChild(container.transform, resolvedName);
                var created = ghost == null;
                if (created)
                {
                    ghost = PrefabUtility.InstantiatePrefab(prefab, persistentAnchor.scene) as GameObject;
                    if (ghost == null)
                        throw new InvalidOperationException("Object Ghost Prefab 인스턴스 생성에 실패했습니다.");

                    ghost.name = resolvedName;
                    Undo.RegisterCreatedObjectUndo(ghost, "Restore Runtime Object Ghost");
                    Undo.SetTransformParent(ghost.transform, container.transform, "Parent Runtime Object Ghost");
                }
                else
                {
                    Undo.RecordObject(ghost.transform, "Update Runtime Object Ghost Pose");
                }

                ghost.transform.localPosition = anchorLocalPosition;
                ghost.transform.localRotation = NormalizeOrIdentity(anchorLocalRotation);
                SetWorldScale(ghost.transform, worldScale);
                ghost.SetActive(true);

                var displaySettings = ghost.GetComponent<GhostDisplaySettings>();
                if (displaySettings == null)
                {
                    displaySettings = Undo.AddComponent<GhostDisplaySettings>(ghost);
                    displaySettings.Configure(
                        true,
                        HandGhostAppearanceSettings.Default.rimColor);
                }
                else
                {
                    displaySettings.ApplyDisplaySettings();
                }

                EditorSceneManager.MarkSceneDirty(persistentAnchor.scene);
                SceneView.RepaintAll();
                return new RestoreResult
                {
                    success = true,
                    ghost = ghost,
                    message =
                        $"{(created ? "생성" : "갱신")} 완료: " +
                        $"{persistentAnchor.name}/{ObjectGhostPreviewService.GhostRootName}/{ghost.name}",
                };
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, persistentAnchor);
                return RestoreFailed("Object Ghost Scene 복원 실패: " + exception.Message);
            }
        }

        internal static string GetPrefabPath(string sourceName)
        {
            var safeName = HandPoseAssetFactory.SanitizeFileName(
                GetStableSourceName(sourceName));
            return $"{PrefabFolder}/{safeName}{ObjectGhostPreviewService.GhostSuffix}.prefab";
        }

        /// <summary>
        /// 이전 버전의 런타임 캡처가 Anchor 아래에 남긴 Object Ghost만 제거합니다.
        /// Object Ghost Maker로 만든 다른 이름의 Ghost는 건드리지 않습니다.
        /// </summary>
        internal static bool RemoveRestoredGhost(GameObject persistentAnchor, string sourceName)
        {
            if (persistentAnchor == null)
                return false;

            var container = FindDirectChild(
                persistentAnchor.transform,
                ObjectGhostPreviewService.GhostRootName);
            if (container == null)
                return false;

            var ghostName = RuntimeHandGhostAttachment.GetStableObjectName(sourceName)
                + ObjectGhostPreviewService.GhostSuffix;
            var ghost = FindDirectChild(container.transform, ghostName);
            if (ghost == null)
                return false;

            Undo.DestroyObjectImmediate(ghost);
            if (container.transform.childCount == 0)
                Undo.DestroyObjectImmediate(container);

            if (persistentAnchor.scene.IsValid())
                EditorSceneManager.MarkSceneDirty(persistentAnchor.scene);
            return true;
        }

        /// <summary>
        /// 새 방식의 손 Ghost를 촬영한 현재 Play 세션에서는 이전 버전이 남긴 Object Ghost를
        /// 즉시 숨깁니다. Play 종료 후에는 RuntimeHandGhostAttachment 설정 성공 시 영구 제거됩니다.
        /// </summary>
        internal static bool HideRestoredGhostDuringPlay(
            GameObject persistentAnchor,
            string sourceName)
        {
            if (!EditorApplication.isPlaying || persistentAnchor == null)
                return false;

            var container = FindDirectChild(
                persistentAnchor.transform,
                ObjectGhostPreviewService.GhostRootName);
            if (container == null)
                return false;

            var ghostName = RuntimeHandGhostAttachment.GetStableObjectName(sourceName)
                + ObjectGhostPreviewService.GhostSuffix;
            var ghost = FindDirectChild(container.transform, ghostName);
            if (ghost == null)
                return false;

            ghost.SetActive(false);
            return true;
        }

        static string GetStableSourceName(string sourceName)
        {
            var value = string.IsNullOrWhiteSpace(sourceName)
                ? "RuntimeObject"
                : sourceName.Trim();
            const string cloneSuffix = "(Clone)";
            if (value.EndsWith(cloneSuffix, StringComparison.Ordinal))
                value = value.Substring(0, value.Length - cloneSuffix.Length).TrimEnd();
            return string.IsNullOrWhiteSpace(value) ? "RuntimeObject" : value;
        }

        static GameObject GetOrCreateContainer(GameObject anchor)
        {
            var existing = FindDirectChild(anchor.transform, ObjectGhostPreviewService.GhostRootName);
            if (existing != null)
                return existing;

            var container = new GameObject(ObjectGhostPreviewService.GhostRootName);
            Undo.RegisterCreatedObjectUndo(container, "Create Runtime Object Ghost Root");
            Undo.SetTransformParent(container.transform, anchor.transform, "Parent Runtime Object Ghost Root");
            container.transform.localPosition = Vector3.zero;
            container.transform.localRotation = Quaternion.identity;
            container.transform.localScale = Vector3.one;
            return container;
        }

        static GameObject FindDirectChild(Transform parent, string childName)
        {
            if (parent == null || string.IsNullOrWhiteSpace(childName))
                return null;

            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (string.Equals(child.name, childName, StringComparison.Ordinal))
                    return child.gameObject;
            }

            return null;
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

        static void EnsurePrefabFolder()
        {
            const string outputRoot = "Assets/VRHandPoseToolOutput";
            if (!AssetDatabase.IsValidFolder(outputRoot))
                AssetDatabase.CreateFolder("Assets", "VRHandPoseToolOutput");
            if (!AssetDatabase.IsValidFolder(PrefabFolder))
                AssetDatabase.CreateFolder(outputRoot, "ObjectGhosts");
        }

        static CaptureResult CaptureFailed(string message) =>
            new() { success = false, message = message };

        static RestoreResult RestoreFailed(string message) =>
            new() { success = false, message = message };
    }
}
