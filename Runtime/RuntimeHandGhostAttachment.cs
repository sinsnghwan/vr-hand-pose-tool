using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace VRHandPoseTool
{
    /// <summary>
    /// Play Mode에서 Anchor 아래에 생성되는 실제 Grab 물체를 찾아 저장된 손 Ghost를
    /// 그 물체의 자식으로 연결합니다. 실제 물체가 비활성화되거나 제거되면 Ghost도
    /// 같은 생명주기를 따릅니다.
    /// </summary>
    [AddComponentMenu("VR Hand Pose Tool/Runtime Hand Ghost Attachment")]
    public sealed class RuntimeHandGhostAttachment : MonoBehaviour
    {
        public const string GhostContainerName = "VRHandPoseTool_Ghosts";

        [SerializeField]
        [InspectorName("연결 대상 이름")]
        [Tooltip("Play Mode에서 이 이름을 가진 실제 XRGrabInteractable을 찾습니다.")]
        string m_TargetName;

        [SerializeField, HideInInspector]
        string[] m_TargetRelativeNamePath = Array.Empty<string>();

        [SerializeField]
        [InspectorName("손 방향")]
        HandSide m_HandSide;

        [SerializeField]
        [InspectorName("손 Ghost Prefab")]
        GameObject m_HandGhostPrefab;

        [SerializeField]
        [InspectorName("고스트 표시")]
        [Tooltip("실제 물체가 활성 상태일 때 연결된 손 Ghost를 표시합니다.")]
        bool m_GhostVisible = true;

        [SerializeField]
        [InspectorName("고스트 색상")]
        [ColorUsage(false, true)]
        [Tooltip("이 연결에서 생성되는 손 Ghost의 Fresnel 색상입니다.")]
        Color m_GhostColor = new(0.35f, 0.85f, 1f, 1f);

        [SerializeField, HideInInspector, Min(0.05f)]
        float m_RefreshInterval = 0.25f;

        Transform m_AttachedTarget;
        GameObject m_SpawnedGhost;
        float m_NextRefreshTime;

        public string TargetName => m_TargetName;
        public string[] TargetRelativeNamePath => m_TargetRelativeNamePath;
        public HandSide HandSide => m_HandSide;
        public GameObject HandGhostPrefab => m_HandGhostPrefab;
        public bool GhostVisible => m_GhostVisible;
        public Color GhostColor => m_GhostColor;
        public GameObject SpawnedGhost => m_SpawnedGhost;

        public void Configure(
            string targetName,
            string[] targetRelativeNamePath,
            HandSide handSide,
            GameObject handGhostPrefab,
            bool ghostVisible,
            Color ghostColor)
        {
            m_TargetName = GetStableObjectName(targetName);
            m_TargetRelativeNamePath = targetRelativeNamePath != null
                ? (string[])targetRelativeNamePath.Clone()
                : Array.Empty<string>();
            m_HandSide = handSide;
            m_HandGhostPrefab = handGhostPrefab;
            m_GhostVisible = ghostVisible;
            m_GhostColor = ghostColor;

            if (Application.isPlaying)
                RefreshAttachment();
        }

        public bool Matches(string targetName, string[] targetRelativeNamePath, HandSide handSide)
        {
            if (m_HandSide != handSide
                || !string.Equals(
                    GetStableObjectName(m_TargetName),
                    GetStableObjectName(targetName),
                    StringComparison.Ordinal))
                return false;

            if (m_TargetRelativeNamePath == null || m_TargetRelativeNamePath.Length == 0
                || targetRelativeNamePath == null || targetRelativeNamePath.Length == 0)
                return true;

            if (m_TargetRelativeNamePath.Length != targetRelativeNamePath.Length)
                return false;

            for (var i = 0; i < m_TargetRelativeNamePath.Length; i++)
            {
                if (!string.Equals(
                        GetStableObjectName(m_TargetRelativeNamePath[i]),
                        GetStableObjectName(targetRelativeNamePath[i]),
                        StringComparison.Ordinal))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// 즉시 실제 Target을 다시 찾고 Ghost를 연결합니다. 런타임 재생성 대응과 테스트에 사용합니다.
        /// </summary>
        public void RefreshAttachment()
        {
            if (m_HandGhostPrefab == null || string.IsNullOrWhiteSpace(m_TargetName))
            {
                DestroySpawnedGhost();
                m_AttachedTarget = null;
                return;
            }

            var target = ResolveTarget();
            if (target == null)
            {
                DestroySpawnedGhost();
                m_AttachedTarget = null;
                return;
            }

            if (m_AttachedTarget != target || m_SpawnedGhost == null)
            {
                DestroySpawnedGhost();
                m_AttachedTarget = target;
                m_SpawnedGhost = FindOrCreateGhost(target);
            }

            ApplyDisplaySettings();
        }

        public static string GetStableObjectName(string objectName)
        {
            var value = string.IsNullOrWhiteSpace(objectName)
                ? "RuntimeObject"
                : objectName.Trim();
            const string cloneSuffix = "(Clone)";
            while (value.EndsWith(cloneSuffix, StringComparison.Ordinal))
                value = value.Substring(0, value.Length - cloneSuffix.Length).TrimEnd();
            return string.IsNullOrWhiteSpace(value) ? "RuntimeObject" : value;
        }

        void OnEnable()
        {
            m_NextRefreshTime = 0f;
            if (Application.isPlaying)
                RefreshAttachment();
        }

        void Update()
        {
            if (Time.unscaledTime < m_NextRefreshTime)
                return;

            m_NextRefreshTime = Time.unscaledTime + Mathf.Max(0.05f, m_RefreshInterval);
            RefreshAttachment();
        }

        void OnDisable()
        {
            if (Application.isPlaying)
                DestroySpawnedGhost();
            m_AttachedTarget = null;
        }

        void OnValidate()
        {
            m_TargetName = GetStableObjectName(m_TargetName);
            ApplyDisplaySettings();
        }

        Transform ResolveTarget()
        {
            var pathTarget = ResolveByRelativePath();
            if (IsExpectedGrabTarget(pathTarget))
                return pathTarget;

            var grabs = GetComponentsInChildren<XRGrabInteractable>(true);
            Transform matched = null;
            foreach (var grab in grabs)
            {
                if (grab == null
                    || grab.transform == transform
                    || !string.Equals(
                        GetStableObjectName(grab.name),
                        GetStableObjectName(m_TargetName),
                        StringComparison.Ordinal))
                    continue;

                if (matched != null)
                    return null;
                matched = grab.transform;
            }

            return matched;
        }

        Transform ResolveByRelativePath()
        {
            if (m_TargetRelativeNamePath == null || m_TargetRelativeNamePath.Length == 0)
                return null;

            var current = transform;
            foreach (var segment in m_TargetRelativeNamePath)
            {
                Transform next = null;
                for (var i = 0; i < current.childCount; i++)
                {
                    var child = current.GetChild(i);
                    if (!string.Equals(
                            GetStableObjectName(child.name),
                            GetStableObjectName(segment),
                            StringComparison.Ordinal))
                        continue;

                    if (next != null)
                        return null;
                    next = child;
                }

                if (next == null)
                    return null;
                current = next;
            }

            return current;
        }

        bool IsExpectedGrabTarget(Transform candidate)
        {
            return candidate != null
                && candidate != transform
                && candidate.GetComponent<XRGrabInteractable>() != null
                && string.Equals(
                    GetStableObjectName(candidate.name),
                    GetStableObjectName(m_TargetName),
                    StringComparison.Ordinal);
        }

        GameObject FindOrCreateGhost(Transform target)
        {
            var container = FindDirectChild(target, GhostContainerName);
            if (container == null)
            {
                container = new GameObject(GhostContainerName).transform;
                container.SetParent(target, false);
            }

            var expectedName = m_HandGhostPrefab.name;
            var existing = FindDirectChild(container, expectedName);
            if (existing != null)
                return existing.gameObject;

            var instance = Instantiate(m_HandGhostPrefab, container, false);
            instance.name = expectedName;
            instance.SetActive(true);
            return instance;
        }

        void ApplyDisplaySettings()
        {
            if (m_SpawnedGhost == null)
                return;

            var settings = m_SpawnedGhost.GetComponent<GhostDisplaySettings>();
            if (settings == null)
                settings = m_SpawnedGhost.AddComponent<GhostDisplaySettings>();
            settings.Configure(
                m_GhostVisible && IsTargetVisualEnabled(m_AttachedTarget),
                m_GhostColor);
        }

        static bool IsTargetVisualEnabled(Transform target)
        {
            if (target == null)
                return false;
            // 비활성 Target은 부모 계층 자체가 Ghost를 숨깁니다. Renderer 상태는 유지해
            // Target이 활성화되는 같은 프레임에 Ghost도 즉시 보이게 합니다.
            if (!target.gameObject.activeInHierarchy)
                return true;

            var foundTargetRenderer = false;
            foreach (var renderer in target.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || IsInsideGhostContainer(renderer.transform, target))
                    continue;

                foundTargetRenderer = true;
                if (renderer.enabled && renderer.gameObject.activeInHierarchy)
                    return true;
            }

            // Collider/line/custom visual만 쓰는 Target도 있으므로 Renderer가 전혀 없으면
            // GameObject 활성 상태를 표시 상태로 사용합니다.
            return !foundTargetRenderer;
        }

        static bool IsInsideGhostContainer(Transform child, Transform target)
        {
            var current = child;
            while (current != null && current != target)
            {
                if (string.Equals(current.name, GhostContainerName, StringComparison.Ordinal))
                    return true;
                current = current.parent;
            }

            return false;
        }

        void DestroySpawnedGhost()
        {
            if (m_SpawnedGhost == null)
                return;

            if (Application.isPlaying)
                Destroy(m_SpawnedGhost);
            else
                DestroyImmediate(m_SpawnedGhost);
            m_SpawnedGhost = null;
        }

        static Transform FindDirectChild(Transform parent, string childName)
        {
            if (parent == null)
                return null;

            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (string.Equals(child.name, childName, StringComparison.Ordinal))
                    return child;
            }

            return null;
        }
    }
}
