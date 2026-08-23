using System.Collections.Generic;
using UnityEngine;

namespace VRHandPoseTool
{
    /// <summary>XR Source pose를 Profile이 지정한 Capture Visual 관절에 적용합니다.</summary>
    public sealed class HandCustomRigRetargeter : MonoBehaviour
    {
        struct RuntimeBinding
        {
            public Transform target;
            public Transform existingSource;
            public HandRigProfile.JointBinding profile;
            public Quaternion worldOffset;
        }

        HandTemporaryTrackingSource m_Source;
        readonly List<RuntimeBinding> m_Bindings = new();

        public bool IsConfigured => m_Bindings.Count > 0;

        public bool Configure(HandTemporaryTrackingSource source, Transform customRoot,
            HandRigProfile profile, out string error)
        {
            m_Source = source;
            m_Bindings.Clear();
            if (source == null || customRoot == null || profile == null)
            {
                error = "추적 원본, 커스텀 손 또는 Rig Profile이 없습니다.";
                return false;
            }

            source.Refresh();
            foreach (var binding in profile.Joints)
            {
                var target = customRoot.Find(binding.relativePath);
                if (target == null)
                {
                    error = $"커스텀 손에서 관절 경로를 찾을 수 없습니다: {binding.relativePath}";
                    m_Bindings.Clear();
                    return false;
                }

                var offset = binding.bindRotationOffset;
                if (source.TryGetPose(binding.jointId, out var sourcePose))
                    offset = Quaternion.Inverse(sourcePose.rotation) * target.rotation;
                m_Bindings.Add(new RuntimeBinding { target = target, profile = binding, worldOffset = offset });
            }

            error = null;
            return m_Bindings.Count > 0;
        }

        public bool ConfigureExisting(Transform sourceRoot, Transform customRoot,
            HandRigProfile profile, out string error)
        {
            m_Source = null;
            m_Bindings.Clear();
            if (sourceRoot == null || customRoot == null || profile == null)
            {
                error = "기존 손 또는 커스텀 손의 연결 정보가 없습니다.";
                return false;
            }
            var sourceBones = sourceRoot.GetComponentsInChildren<Transform>(true);
            foreach (var binding in profile.Joints)
            {
                var target = customRoot.Find(binding.relativePath);
                var source = System.Array.Find(sourceBones, item =>
                    item != null && item.name.EndsWith(binding.jointId.ToString(), System.StringComparison.OrdinalIgnoreCase));
                if (target == null || source == null) continue;
                m_Bindings.Add(new RuntimeBinding
                {
                    target = target,
                    existingSource = source,
                    profile = binding,
                    worldOffset = Quaternion.Inverse(source.rotation) * target.rotation,
                });
            }
            error = m_Bindings.Count > 0 ? null : "기존 Unity 손의 관절 연결을 확인할 수 없습니다.";
            return m_Bindings.Count > 0;
        }

        void LateUpdate()
        {
            if (m_Source != null && !m_Source.Refresh()) return;
            foreach (var binding in m_Bindings)
            {
                if (binding.existingSource != null)
                    binding.target.rotation = binding.existingSource.rotation * binding.worldOffset;
                else if (m_Source != null && m_Source.TryGetPose(binding.profile.jointId, out var pose))
                    binding.target.rotation = pose.rotation * binding.worldOffset;
            }
        }
    }
}
