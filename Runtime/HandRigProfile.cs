using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace VRHandPoseTool
{
    [CreateAssetMenu(menuName = "VR Hand Pose Tool/Hand Rig Profile")]
    public sealed class HandRigProfile : ScriptableObject
    {
        [Serializable]
        public sealed class JointBinding
        {
            public XRHandJointID jointId;
            public string relativePath;
            public Quaternion bindRotationOffset = Quaternion.identity;
        }

        [SerializeField] HandSide handSide;
        [SerializeField] string customRootIdentity;
        [SerializeField] string rigFingerprint;
        [SerializeField] List<string> boneRelativePaths = new();
        [SerializeField] List<JointBinding> joints = new();

        public HandSide HandSide => handSide;
        public string CustomRootIdentity => customRootIdentity;
        public string RigFingerprint => rigFingerprint;
        public IReadOnlyList<string> BoneRelativePaths => boneRelativePaths;
        public IReadOnlyList<JointBinding> Joints => joints;

        public void Initialize(HandSide side, string identity, string fingerprint,
            IEnumerable<string> paths, IEnumerable<JointBinding> bindings)
        {
            handSide = side;
            customRootIdentity = identity ?? string.Empty;
            rigFingerprint = fingerprint ?? string.Empty;
            boneRelativePaths = new List<string>(paths ?? Array.Empty<string>());
            joints = new List<JointBinding>(bindings ?? Array.Empty<JointBinding>());
        }
    }
}
