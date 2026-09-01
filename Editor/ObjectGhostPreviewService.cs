using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// 선택한 일반 GameObject의 보이는 구조만 복제하여 배치 안내용 고스트를 만듭니다.
    /// 원본 오브젝트와 기존 손 고스트 시스템은 수정하지 않습니다.
    /// </summary>
    public static class ObjectGhostPreviewService
    {
        public const string GhostRootName = "VRHandPoseTool_ObjectGhosts";
        public const string GhostSuffix = "_ObjectGhost";

        public struct Result
        {
            public bool success;
            public string message;
            public GameObject ghost;
            public int rendererCount;
            public int removedComponentCount;
        }

        public static Result CreateOrUpdate(
            GameObject source,
            HandGhostAppearanceSettings appearance,
            bool keepSourceParent)
        {
            if (Application.isPlaying)
                return Fail("Play Mode를 종료한 뒤 일반 오브젝트 고스트를 생성하세요.");
            if (source == null)
                return Fail("Source Object를 지정하세요.");
            if (!source.scene.IsValid())
                return Fail("Project의 Prefab Asset이 아니라 Hierarchy의 Scene Object를 지정하세요.");

            var sourceRenderers = source.GetComponentsInChildren<Renderer>(true);
            if (sourceRenderers.Length == 0)
                return Fail("선택한 오브젝트 아래에서 Renderer를 찾지 못했습니다.");

            var ghostName = source.name + GhostSuffix;
            var existingContainer = FindContainer(source, keepSourceParent);
            var existing = existingContainer != null
                ? FindDirectChild(existingContainer.transform, ghostName)
                : null;

            var created = existing == null;
            var desiredPosition = created ? source.transform.position : existing.transform.position;
            var desiredRotation = created ? source.transform.rotation : existing.transform.rotation;
            var desiredLocalScale = created ? source.transform.localScale : existing.transform.localScale;
            var desiredVisibility = existing != null
                && existing.TryGetComponent<GhostDisplaySettings>(out var existingSettings)
                    ? existingSettings.GhostVisible
                    : true;

            GameObject preparedGhost = null;
            GameObject createdContainer = null;
            try
            {
                // Resolve the material before changing the hierarchy. A Git package shader
                // may not be loaded yet, so the material utility resolves its package asset.
                var material = ObjectGhostMaterialUtility.GetOrCreateMaterial(appearance);

                preparedGhost = UnityEngine.Object.Instantiate(source);
                preparedGhost.name = ghostName;

                // The clone is not registered with Undo until it is fully prepared. This
                // prevents a failed strip/material operation from leaving a partial ghost.
                var removedCount = StripNonVisualComponents(preparedGhost);
                var renderers = preparedGhost.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                    throw new InvalidOperationException("복제된 고스트에서 Renderer가 모두 사라졌습니다.");

                foreach (var renderer in renderers)
                    ObjectGhostMaterialUtility.Apply(renderer, material);

                var displaySettings = preparedGhost.GetComponent<GhostDisplaySettings>();
                if (displaySettings == null)
                    displaySettings = preparedGhost.AddComponent<GhostDisplaySettings>();
                displaySettings.Configure(desiredVisibility, appearance.rimColor);

                var container = existingContainer;
                if (container == null)
                {
                    container = GetOrCreateContainer(source, keepSourceParent);
                    createdContainer = container;
                }
                Undo.RegisterCreatedObjectUndo(
                    preparedGhost,
                    created ? "Create Object Ghost" : "Update Object Ghost");
                preparedGhost.transform.SetParent(container.transform, true);
                preparedGhost.transform.SetPositionAndRotation(desiredPosition, desiredRotation);
                preparedGhost.transform.localScale = desiredLocalScale;

                // Replace only after the new ghost is fully prepared and positioned. If any
                // earlier operation fails, the previous valid ghost remains untouched.
                if (existing != null)
                    Undo.DestroyObjectImmediate(existing);

                Selection.activeGameObject = preparedGhost;
                EditorGUIUtility.PingObject(preparedGhost);
                EditorSceneManager.MarkSceneDirty(source.scene);
                SceneView.RepaintAll();

                var result = new Result
                {
                    success = true,
                    ghost = preparedGhost,
                    rendererCount = renderers.Length,
                    removedComponentCount = removedCount,
                    message =
                        $"{(created ? "생성" : "갱신")} 완료: {preparedGhost.name}\n" +
                        $"Renderer {renderers.Length}개 · 비시각 컴포넌트 {removedCount}개 제거\n" +
                        "원본 오브젝트는 수정하지 않았습니다.",
                };
                preparedGhost = null;
                createdContainer = null;
                return result;
            }
            catch (Exception exception)
            {
                if (preparedGhost != null)
                    UnityEngine.Object.DestroyImmediate(preparedGhost);
                if (createdContainer != null && createdContainer.transform.childCount == 0)
                    UnityEngine.Object.DestroyImmediate(createdContainer);

                Debug.LogException(exception);
                return Fail("일반 오브젝트 고스트 생성에 실패했습니다.\n" + exception.Message);
            }
        }

        public static Result RemoveForSource(GameObject source, bool keepSourceParent)
        {
            if (Application.isPlaying)
                return Fail("Play Mode를 종료한 뒤 고스트를 제거하세요.");
            if (source == null)
                return Fail("Source Object를 지정하세요.");

            var container = FindContainer(source, keepSourceParent);
            if (container == null)
                return Fail("이 Source Object용 일반 오브젝트 고스트를 찾지 못했습니다.");

            var ghost = FindDirectChild(container.transform, source.name + GhostSuffix);
            if (ghost == null)
                return Fail("이 Source Object용 일반 오브젝트 고스트를 찾지 못했습니다.");

            Undo.DestroyObjectImmediate(ghost);
            if (container.transform.childCount == 0)
                Undo.DestroyObjectImmediate(container);

            EditorSceneManager.MarkSceneDirty(source.scene);
            SceneView.RepaintAll();
            return new Result { success = true, message = "일반 오브젝트 고스트를 제거했습니다." };
        }

        public static GameObject ResolveSelection()
        {
            var selected = Selection.activeGameObject;
            if (selected == null || !selected.scene.IsValid())
                return null;
            if (selected.name.EndsWith(GhostSuffix, StringComparison.Ordinal))
                return null;
            return selected;
        }

        static GameObject GetOrCreateContainer(GameObject source, bool keepSourceParent)
        {
            var existing = FindContainer(source, keepSourceParent);
            if (existing != null)
                return existing;

            var container = new GameObject(GhostRootName);
            Undo.RegisterCreatedObjectUndo(container, "Create Object Ghost Root");

            if (keepSourceParent && source.transform.parent != null)
                container.transform.SetParent(source.transform.parent, false);
            else
                SceneManager.MoveGameObjectToScene(container, source.scene);

            return container;
        }

        static GameObject FindContainer(GameObject source, bool keepSourceParent)
        {
            if (keepSourceParent && source.transform.parent != null)
            {
                var parent = source.transform.parent;
                for (var i = 0; i < parent.childCount; i++)
                {
                    var child = parent.GetChild(i);
                    if (child.name == GhostRootName)
                        return child.gameObject;
                }
                return null;
            }

            foreach (var root in source.scene.GetRootGameObjects())
            {
                if (root.name == GhostRootName)
                    return root;
            }
            return null;
        }

        static GameObject FindDirectChild(Transform parent, string childName)
        {
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (child.name == childName)
                    return child.gameObject;
            }
            return null;
        }

        internal static int StripNonVisualComponents(GameObject ghost)
        {
            var removed = 0;
            var componentsToRemove = new List<Component>();
            foreach (var transform in ghost.GetComponentsInChildren<Transform>(true))
            {
                foreach (var component in transform.GetComponents<Component>())
                {
                    if (component == null || component is Transform || IsVisualComponent(component))
                        continue;
                    componentsToRemove.Add(component);
                }
            }

            // Remove components that commonly depend on physics first. In particular,
            // user MonoBehaviours may use RequireComponent(Rigidbody); deleting the body
            // first makes Unity reject the operation and leaves behaviour on the ghost.
            componentsToRemove.Sort((left, right) =>
                GetRemovalPriority(right).CompareTo(GetRemovalPriority(left)));

            foreach (var component in componentsToRemove)
            {
                if (component == null)
                    continue;

                UnityEngine.Object.DestroyImmediate(component);
                if (component == null)
                    removed++;
            }

            var remaining = new List<string>();
            foreach (var transform in ghost.GetComponentsInChildren<Transform>(true))
            {
                foreach (var component in transform.GetComponents<Component>())
                {
                    if (component != null && component is not Transform && !IsVisualComponent(component))
                        remaining.Add(component.GetType().Name);
                }
            }

            if (remaining.Count > 0)
                throw new InvalidOperationException(
                    "고스트에서 비시각 컴포넌트를 안전하게 제거하지 못했습니다: " +
                    string.Join(", ", remaining));

            return removed;
        }

        static int GetRemovalPriority(Component component)
        {
            if (component is MonoBehaviour) return 500;
            if (component is Joint) return 400;
            if (component is Collider) return 300;
            if (component is Rigidbody) return 200;
            return 350;
        }

        static bool IsVisualComponent(Component component)
        {
            return component is Renderer
                || component is MeshFilter
                || component is LODGroup
                || component is GhostDisplaySettings;
        }

        static Result Fail(string message) => new() { success = false, message = message };
    }
}
