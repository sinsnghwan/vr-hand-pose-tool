using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VRHandPoseTool;

namespace VRHandPoseTool.Tests.Editor
{
    public class HandRecordBoneResolverTests
    {
        readonly List<Object> m_Created = new();
        [TearDown] public void TearDown() { foreach (var o in m_Created) if (o != null) Object.DestroyImmediate(o); }

        [Test]
        public void RelativePath_DistinguishesDuplicateNames()
        {
            var root = NewObject("Hand");
            var a = Child(root.transform, "A"); var b = Child(root.transform, "B");
            Child(a, "Joint"); Child(b, "Joint");
            var record = Record(Bone("Joint", "A/Joint"), Bone("Joint", "B/Joint"));

            var ok = HandRecordBoneResolver.TryBuildMap(
                root.transform, HandSide.Left, record, out var map, out var mode, out var error);

            Assert.That(ok, Is.True, error);
            Assert.That(mode, Is.EqualTo(HandRecordBoneIdentityMode.RelativePath));
            Assert.That(map, Has.Count.EqualTo(2));
            Assert.That(map["A/Joint"], Is.Not.SameAs(map["B/Joint"]));
        }

        [Test]
        public void MixedIdentity_IsRejectedWithoutLegacyFallback()
        {
            var root = NewObject("Hand"); Child(root.transform, "A");
            var record = Record(Bone("A", "A"), Bone("LegacyOnly", null));
            var ok = HandRecordBoneResolver.TryBuildMap(
                root.transform, HandSide.Left, record, out _, out _, out var error);
            Assert.That(ok, Is.False);
            StringAssert.Contains("섞여", error);
        }

        HandGrabPoseRecord Record(params HandBonePoseData[] bones)
        {
            var record = ScriptableObject.CreateInstance<HandGrabPoseRecord>(); m_Created.Add(record);
            record.Initialize(new HandGrabPoseRecord.CaptureData
            { handSide = HandSide.Left, bones = bones, handRootLocalRotation = Quaternion.identity,
              attachLocalRotation = Quaternion.identity, interactorAttachLocalRotation = Quaternion.identity,
              interactorToHandRootLocalRotation = Quaternion.identity });
            return record;
        }
        static HandBonePoseData Bone(string name, string path) => new()
        { boneName = name, relativePath = path, localRotation = Quaternion.identity, localScale = Vector3.one };
        GameObject NewObject(string name) { var go = new GameObject(name); m_Created.Add(go); return go; }
        static Transform Child(Transform parent, string name)
        { var go = new GameObject(name); go.transform.SetParent(parent, false); return go.transform; }
    }
}
