using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VRHandPoseTool.Editor;

namespace VRHandPoseTool.Tests.Editor
{
    public class HandSkinnedRigPoseCaptureTests
    {
        readonly List<Object> m_Created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var item in m_Created)
                if (item != null)
                    Object.DestroyImmediate(item);
            m_Created.Clear();
        }

        [TestCase(18)]
        [TestCase(26)]
        [TestCase(34)]
        [TestCase(70)]
        public void Capture_AcceptsVariableBoneCount(int boneCount)
        {
            var root = CreateRig(boneCount, out _);
            var result = HandSkinnedRigPoseCapture.Capture(root.transform);

            Assert.That(result.success, Is.True, result.message);
            Assert.That(result.bones, Has.Count.EqualTo(boneCount));
            Assert.That(result.bones[0].relativePath, Is.EqualTo("Bone_000"));
            Assert.That(result.bones[^1].relativePath, Does.EndWith($"Bone_{boneCount - 1:000}"));
        }

        [Test]
        public void Capture_IncludesHelperAndTwistBones()
        {
            var root = CreateRig(2, out var renderer);
            renderer.bones[0].name = "Index_Helper";
            renderer.bones[1].name = "Index_Twist";

            var result = HandSkinnedRigPoseCapture.Capture(root.transform);

            Assert.That(result.success, Is.True, result.message);
            Assert.That(result.bones.Exists(b => b.boneName == "Index_Helper"), Is.True);
            Assert.That(result.bones.Exists(b => b.boneName == "Index_Twist"), Is.True);
        }

        [Test]
        public void Capture_RejectsBoneOutsideSelectedRoot()
        {
            var root = CreateRig(1, out var renderer);
            var external = NewObject("ExternalBone");
            renderer.bones = new[] { external.transform };

            var result = HandSkinnedRigPoseCapture.Capture(root.transform);

            Assert.That(result.success, Is.False);
            StringAssert.Contains("Hand Root 밖", result.message);
        }

        [Test]
        public void ResolveBones_RejectsMissingRelativePath()
        {
            var root = CreateRig(1, out _);
            var captured = HandSkinnedRigPoseCapture.Capture(root.transform);
            captured.bones[0].relativePath = "Missing/Bone";

            var success = HandSkinnedRigPoseCapture.TryResolveBones(
                root.transform, captured.bones, out var resolved, out var error);

            Assert.That(success, Is.False);
            Assert.That(resolved, Is.Empty);
            StringAssert.Contains("경로", error);
        }

        GameObject CreateRig(int boneCount, out SkinnedMeshRenderer renderer)
        {
            var root = NewObject("CustomHand");
            var bones = new Transform[boneCount];
            var parent = root.transform;
            for (var i = 0; i < boneCount; i++)
            {
                var bone = NewObject($"Bone_{i:000}");
                bone.transform.SetParent(parent, false);
                bones[i] = bone.transform;
                parent = bone.transform;
            }

            renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = NewMesh();
            renderer.rootBone = root.transform;
            renderer.bones = bones;
            return root;
        }

        GameObject NewObject(string name)
        {
            var value = new GameObject(name);
            m_Created.Add(value);
            return value;
        }

        Mesh NewMesh()
        {
            var value = new Mesh { name = "TestHandMesh" };
            m_Created.Add(value);
            return value;
        }
    }
}
