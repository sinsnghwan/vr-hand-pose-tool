using UnityEngine;

namespace VRHandPoseTool
{
    /// <summary>
    /// 생성된 Ghost GameObject는 활성 상태로 유지하면서, 이 Ghost가 소유한 Renderer만
    /// 표시하거나 숨기고 Fresnel 색상을 개별 설정합니다.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class GhostDisplaySettings : MonoBehaviour
    {
        static readonly int RimColorId = Shader.PropertyToID("_RimColor");

        [SerializeField]
        [InspectorName("고스트 표시")]
        [Tooltip("체크를 끄면 Ghost GameObject는 남겨 두고 Renderer만 숨깁니다.")]
        bool m_GhostVisible = true;

        [SerializeField]
        [InspectorName("고스트 색상")]
        [ColorUsage(false, true)]
        [Tooltip("이 Ghost에만 적용되는 Fresnel 색상입니다.")]
        Color m_GhostColor = new(0.35f, 0.85f, 1f, 1f);

        MaterialPropertyBlock m_PropertyBlock;

        public bool GhostVisible => m_GhostVisible;
        public Color GhostColor => m_GhostColor;

        public void Configure(bool visible, Color color)
        {
            m_GhostVisible = visible;
            m_GhostColor = color;
            ApplyDisplaySettings();
        }

        public void ApplyDisplaySettings()
        {
            m_PropertyBlock ??= new MaterialPropertyBlock();

            foreach (var renderer in GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || FindNearestSettings(renderer.transform) != this)
                    continue;

                renderer.enabled = m_GhostVisible;
                renderer.GetPropertyBlock(m_PropertyBlock);
                m_PropertyBlock.SetColor(RimColorId, m_GhostColor);
                renderer.SetPropertyBlock(m_PropertyBlock);
                m_PropertyBlock.Clear();
            }
        }

        void OnEnable() => ApplyDisplaySettings();

        void OnValidate() => ApplyDisplaySettings();

        void OnTransformChildrenChanged() => ApplyDisplaySettings();

        static GhostDisplaySettings FindNearestSettings(Transform child)
        {
            var current = child;
            while (current != null)
            {
                var settings = current.GetComponent<GhostDisplaySettings>();
                if (settings != null)
                    return settings;
                current = current.parent;
            }

            return null;
        }
    }
}
