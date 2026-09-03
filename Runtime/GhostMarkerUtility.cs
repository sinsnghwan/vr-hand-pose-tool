using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace VRHandPoseTool
{
    /// <summary>패키지 이전 마커와 프로젝트 로컬 독립 마커를 동일하게 탐색합니다.</summary>
    public static class GhostMarkerUtility
    {
        const string StandaloneMarkerTypeName = "VRHandTools.Generated.ProjectGhostMarker";

        public static bool IsMarker(Component component) =>
            component is HandGhostPreviewMarker
            || component?.GetType().FullName == StandaloneMarkerTypeName;

        public static bool HasMarker(GameObject gameObject)
        {
            if (gameObject == null) return false;
            foreach (var component in gameObject.GetComponents<Component>())
                if (IsMarker(component)) return true;
            return false;
        }

        public static bool HasMarkerInParent(Transform transform)
        {
            for (var current = transform; current != null; current = current.parent)
                if (HasMarker(current.gameObject)) return true;
            return false;
        }

        public static IReadOnlyList<Component> FindAll(bool includeInactive)
        {
            var result = new List<Component>();
            var mode = includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude;
            foreach (var behaviour in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(mode, FindObjectsSortMode.None))
                if (IsMarker(behaviour)) result.Add(behaviour);
            return result;
        }

        public static bool TryRead(
            Component component,
            out int targetInstanceId,
            out string handSide)
        {
            targetInstanceId = 0;
            handSide = string.Empty;
            if (component is HandGhostPreviewMarker legacy)
            {
                targetInstanceId = legacy.TargetGrabObjectInstanceId;
                handSide = legacy.HandSide;
                return true;
            }
            if (!IsMarker(component)) return false;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
            var type = component.GetType();
            targetInstanceId = (int)(type.GetProperty("TargetGrabObjectInstanceId", flags)?.GetValue(component) ?? 0);
            handSide = type.GetProperty("HandSide", flags)?.GetValue(component) as string ?? string.Empty;
            return true;
        }
    }
}
