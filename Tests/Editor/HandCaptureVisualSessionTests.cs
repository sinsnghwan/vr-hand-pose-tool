using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace VRHandPoseTool.Editor.Tests
{
    public sealed class HandCaptureVisualSessionTests
    {
        readonly List<Object> m_Owned = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = m_Owned.Count - 1; i >= 0; i--)
                if (m_Owned[i] != null) Object.DestroyImmediate(m_Owned[i]);
            m_Owned.Clear();
        }

        [Test]
        public void RendererScope_RestoresEnabledAndOriginallyDisabledStates()
        {
            var unityVisual = Go("UnityVisual");
            var enabled = Go("Enabled", unityVisual.transform).AddComponent<MeshRenderer>();
            var disabled = Go("Disabled", unityVisual.transform).AddComponent<MeshRenderer>();
            disabled.enabled = false;
            var custom = Go("Custom");

            using (var scope = new HandRendererVisibilityScope())
            {
                scope.Hide(unityVisual.transform, custom.transform);
                Assert.IsFalse(enabled.enabled);
                Assert.IsFalse(disabled.enabled);
            }

            Assert.IsTrue(enabled.enabled);
            Assert.IsFalse(disabled.enabled);
        }

        [Test]
        public void TemporarySource_IsDontSaveAndRemovedWithSession()
        {
            var session = new HandCaptureVisualSession();
            var source = session.CreateTemporarySourceForTests(HandSide.Left);
            Assert.That(source.hideFlags & HideFlags.DontSave, Is.Not.EqualTo(0));
            var sourceObject = source.gameObject;
            session.Dispose();
            Assert.IsTrue(sourceObject == null);
        }

        [TestCase(18)]
        [TestCase(26)]
        [TestCase(34)]
        [TestCase(70)]
        public void CustomRigProfile_AcceptsVariableBoneCountsAndPreservesHelpers(int boneCount)
        {
            var root = CreateRig(HandSide.Left, boneCount, Quaternion.Euler(12f, 24f, 36f));
            var result = HandCustomRigProfileService.Analyze(root.transform, HandSide.Left);

            Assert.IsTrue(result.success, result.message);
            Assert.AreEqual(boneCount, result.profile.BoneRelativePaths.Count);
            Assert.That(result.profile.BoneRelativePaths.Any(path => path.Contains("Helper")), Is.EqualTo(boneCount > 17));
            Assert.That(result.profile.Joints.Any(binding => binding.bindRotationOffset != Quaternion.identity), Is.True);
        }

        [Test]
        public void CustomRigProfile_DuplicateBoneNamesRemainDistinctByRelativePath()
        {
            var root = CreateRig(HandSide.Left, 26, Quaternion.identity);
            var a = Go("Twist", Find(root.transform, "L_Index_0"));
            var b = Go("Twist", Find(root.transform, "L_Middle_0"));
            AssignRendererBones(root, root.GetComponentsInChildren<Transform>().Where(t => t != root.transform).ToArray());

            var result = HandCustomRigProfileService.Analyze(root.transform, HandSide.Left);
            Assert.IsTrue(result.success, result.message);
            Assert.Contains(Path(root.transform, a.transform), result.profile.BoneRelativePaths.ToList());
            Assert.Contains(Path(root.transform, b.transform), result.profile.BoneRelativePaths.ToList());
        }

        [Test]
        public void CustomRigProfile_FingerprintChangesWithRigStructure()
        {
            var root = CreateRig(HandSide.Right, 26, Quaternion.identity);
            var first = HandCustomRigProfileService.Analyze(root.transform, HandSide.Right);
            var extra = Go("R_HelperStructureChange", root.transform);
            AssignRendererBones(root, root.GetComponentsInChildren<Transform>().Where(t => t != root.transform).ToArray());
            var second = HandCustomRigProfileService.Analyze(root.transform, HandSide.Right);
            Assert.IsTrue(first.success, first.message);
            Assert.IsTrue(second.success, second.message);
            Assert.AreNotEqual(first.fingerprint, second.fingerprint);
        }

        [Test]
        public void CustomRigProfile_RejectsIncompleteFingerStructure()
        {
            var root = CreateRig(HandSide.Left, 18, Quaternion.identity);
            Object.DestroyImmediate(Find(root.transform, "L_Little_0").gameObject);
            AssignRendererBones(root, root.GetComponentsInChildren<Transform>().Where(t => t != root.transform).ToArray());

            var result = HandCustomRigProfileService.Analyze(root.transform, HandSide.Left);
            Assert.IsFalse(result.success);
            StringAssert.Contains("소지", result.message);
        }

        GameObject CreateRig(HandSide side, int boneCount, Quaternion bindRotation)
        {
            var prefix = side == HandSide.Left ? "L_" : "R_";
            var root = Go(prefix + "CustomHand");
            var bones = new List<Transform>();
            var wrist = Go(prefix + "Wrist", root.transform).transform;
            wrist.localRotation = bindRotation;
            bones.Add(wrist);
            bones.Add(Go(prefix + "Palm", wrist).transform);
            foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
            {
                var parent = wrist;
                for (var i = 0; i < 3; i++)
                {
                    parent = Go(prefix + finger + "_" + i, parent).transform;
                    bones.Add(parent);
                }
            }
            while (bones.Count < boneCount)
                bones.Add(Go(prefix + "Helper_" + bones.Count, wrist).transform);
            AssignRendererBones(root, bones.Take(boneCount).ToArray());
            return root;
        }

        void AssignRendererBones(GameObject root, Transform[] bones)
        {
            var renderer = root.GetComponent<SkinnedMeshRenderer>();
            if (renderer == null)
                renderer = root.AddComponent<SkinnedMeshRenderer>();
            if (renderer.sharedMesh == null)
            {
                renderer.sharedMesh = new Mesh { name = "FixtureMesh" };
                m_Owned.Add(renderer.sharedMesh);
            }
            renderer.rootBone = root.transform;
            renderer.bones = bones;
        }

        GameObject Go(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            m_Owned.Add(go);
            return go;
        }

        static string Path(Transform root, Transform target) =>
            HandSkinnedRigPoseCapture.GetRelativePath(root, target);

        static Transform Find(Transform root, string name) =>
            root.GetComponentsInChildren<Transform>(true).First(item => item.name == name);
    }
}
