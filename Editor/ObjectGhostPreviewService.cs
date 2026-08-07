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

            var container = GetOrCreateContainer(source, keepSourceParent);
            var ghostName = source.name + GhostSuffix;
            var existing = FindDirectChild(container.transform, ghostName);

            var created = existing == null;
            var desiredPosition = created ? source.transform.position : existing.transform.position;
            var desiredRotation = created ? source.transform.rotation : existing.transform.rotation;
            var desiredLocalScale = created ? source.transform.localScale : existing.transform.localScale;

            if (existing != null)
                Undo.DestroyObjectImmediate(existing);

            var ghost = UnityEngine.Object.Instantiate(source);
            ghost.name = ghostName;
            Undo.RegisterCreatedObjectUndo(ghost, created ? "Create Object Ghost" : "Update Object Ghost");
            ghost.transform.SetParent(container.transform, true);
            ghost.transform.SetPositionAndRotation(desiredPosition, desiredRotation);
            ghost.transform.localScale = desiredLocalScale;

            var removedCount = StripNonVisualComponents(ghost);
            var renderers = ghost.GetComponentsInChildren<Renderer>(true);
            var material = ObjectGhostMaterialUtility.GetOrCreateMaterial(appearance);
            foreach (var renderer in renderers)
                ObjectGhostMaterialUtility.Apply(renderer, material);

            Selection.activeGameObject = ghost;
            EditorGUIUtility.PingObject(ghost);
            EditorSceneManager.MarkSceneDirty(source.scene);
            SceneView.RepaintAll();

            return new Result
            {
                success = true,
                ghost = ghost,
                rendererCount = renderers.Length,
                removedComponentCount = removedCount,
                message =
                    $"{(created ? "생성" : "갱신")} 완료: {ghost.name}\n" +
                    $"Renderer {renderers.Length}개 · 비시각 컴포넌트 {removedCount}개 제거\n" +
                    "원본 오브젝트는 수정하지 않았습니다.",
            };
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

        static int StripNonVisualComponents(GameObject ghost)
        {
            var removed = 0;
            var transforms = ghost.GetComponentsInChildren<Transform>(true);
            foreach (var transform in transforms)
            {
                var components = transform.GetComponents<Component>();
                foreach (var component in components)
                {
                    if (component == null || component is Transform || IsVisualComponent(component))
                        continue;

                    Undo.DestroyObjectImmediate(component);
                    removed++;
                }
            }
            return removed;
        }

        static bool IsVisualComponent(Component component)
        {
            return component is Renderer
                || component is MeshFilter
                || component is LODGroup;
        }

        static Result Fail(string message) => new() { success = false, message = message };
    }
}
