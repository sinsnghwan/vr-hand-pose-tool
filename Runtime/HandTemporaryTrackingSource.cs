using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace VRHandPoseTool
{
    /// <summary>Scene에 저장되지 않고 XRHandSubsystem 관절을 제공하는 세션 전용 Source입니다.</summary>
    public sealed class HandTemporaryTrackingSource : MonoBehaviour
    {
        [SerializeField] HandSide handSide;
        [SerializeField] Transform trackingOrigin;
        readonly Dictionary<XRHandJointID, Pose> m_Poses = new();
        XRHandSubsystem m_Subsystem;

        public HandSide HandSide => handSide;
        public bool IsTracked { get; private set; }
        public int ValidJointCount => m_Poses.Count;

        public void Configure(HandSide side, Transform origin = null)
        {
            handSide = side;
            trackingOrigin = origin;
        }

        public bool TryGetPose(XRHandJointID jointId, out Pose pose) =>
            m_Poses.TryGetValue(jointId, out pose);

        void Update() => Refresh();

        public bool Refresh()
        {
            if (m_Subsystem == null || !m_Subsystem.running)
            {
                var subsystems = new List<XRHandSubsystem>();
                SubsystemManager.GetSubsystems(subsystems);
                m_Subsystem = subsystems.Find(item => item != null && item.running);
            }

            m_Poses.Clear();
            if (m_Subsystem == null)
            {
                IsTracked = false;
                return false;
            }

            var hand = handSide == HandSide.Left ? m_Subsystem.leftHand : m_Subsystem.rightHand;
            IsTracked = hand.isTracked;
            if (!IsTracked) return false;

            for (var id = XRHandJointID.BeginMarker; id < XRHandJointID.EndMarker; ++id)
                if (hand.GetJoint(id).TryGetPose(out var pose))
                {
                    if (trackingOrigin != null)
                    {
                        pose.position = trackingOrigin.TransformPoint(pose.position);
                        pose.rotation = trackingOrigin.rotation * pose.rotation;
                    }
                    m_Poses[id] = pose;
                }
            return m_Poses.Count > 0;
        }
    }
}
