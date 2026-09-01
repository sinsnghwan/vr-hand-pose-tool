using NUnit.Framework;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using VRHandPoseTool;
using Object = UnityEngine.Object;

namespace VRHandPoseTool.Editor.Tests
{
    public class RuntimeHandGhostAttachmentTests
    {
        [Test]
        public void RefreshAttachment_ParentsHandGhostToInactiveRuntimeTarget()
        {
            var anchor = new GameObject("Runtime Spawn Anchor");
            var spawnRoot = new GameObject("Spawn Root");
            spawnRoot.transform.SetParent(anchor.transform, false);
            var target = new GameObject("Inspection Device(Clone)");
            target.transform.SetParent(spawnRoot.transform, false);
            target.AddComponent<XRGrabInteractable>();
            target.SetActive(false);
            var ghostPrefab = CreateVisualGhost("Inspection Device_RightHand_Ghost");

            try
            {
                var attachment = anchor.AddComponent<RuntimeHandGhostAttachment>();
                var color = new Color(1f, 0.2f, 0.7f, 1f);
                attachment.Configure(
                    "Inspection Device",
                    new[] { "Spawn Root", "Inspection Device" },
                    HandSide.Right,
                    ghostPrefab,
                    ghostVisible: true,
                    ghostColor: color);

                attachment.RefreshAttachment();

                Assert.IsNotNull(attachment.SpawnedGhost);
                Assert.AreSame(target.transform, attachment.SpawnedGhost.transform.parent.parent);
                Assert.IsFalse(attachment.SpawnedGhost.activeInHierarchy);

                target.SetActive(true);
                attachment.RefreshAttachment();
                Assert.IsTrue(attachment.SpawnedGhost.activeInHierarchy);
                Assert.IsTrue(
                    attachment.SpawnedGhost.GetComponentInChildren<Renderer>(true).enabled);

                var targetRenderer = target.AddComponent<MeshRenderer>();
                targetRenderer.enabled = false;
                attachment.RefreshAttachment();
                Assert.IsFalse(
                    attachment.SpawnedGhost.GetComponentInChildren<Renderer>(true).enabled,
                    "실제 물체 Renderer가 모두 꺼지면 손 Ghost도 숨겨져야 합니다.");
                targetRenderer.enabled = true;
                attachment.RefreshAttachment();
                Assert.IsTrue(
                    attachment.SpawnedGhost.GetComponentInChildren<Renderer>(true).enabled);

                var settings = attachment.SpawnedGhost.GetComponent<GhostDisplaySettings>();
                Assert.IsNotNull(settings);
                Assert.AreEqual(color, settings.GhostColor);

                attachment.Configure(
                    "Inspection Device",
                    new[] { "Spawn Root", "Inspection Device" },
                    HandSide.Right,
                    ghostPrefab,
                    ghostVisible: false,
                    ghostColor: color);
                attachment.RefreshAttachment();
                Assert.IsFalse(
                    attachment.SpawnedGhost.GetComponentInChildren<Renderer>(true).enabled);
            }
            finally
            {
                Object.DestroyImmediate(anchor);
                DestroyVisualGhost(ghostPrefab);
            }
        }

        [Test]
        public void RefreshAttachment_ReattachesWhenRuntimeTargetIsRespawned()
        {
            var anchor = new GameObject("Runtime Spawn Anchor");
            var ghostPrefab = CreateVisualGhost("Runtime Tool_LeftHand_Ghost");
            var attachment = anchor.AddComponent<RuntimeHandGhostAttachment>();
            attachment.Configure(
                "Runtime Tool",
                new[] { "Runtime Tool" },
                HandSide.Left,
                ghostPrefab,
                ghostVisible: true,
                ghostColor: Color.cyan);

            try
            {
                var firstTarget = CreateGrabTarget(anchor.transform, "Runtime Tool(Clone)");
                attachment.RefreshAttachment();
                var firstGhost = attachment.SpawnedGhost;
                Assert.IsNotNull(firstGhost);
                Assert.AreSame(firstTarget.transform, firstGhost.transform.parent.parent);

                Object.DestroyImmediate(firstTarget);
                var secondTarget = CreateGrabTarget(anchor.transform, "Runtime Tool(Clone)");
                attachment.RefreshAttachment();

                Assert.IsNotNull(attachment.SpawnedGhost);
                Assert.AreNotSame(firstGhost, attachment.SpawnedGhost);
                Assert.AreSame(secondTarget.transform, attachment.SpawnedGhost.transform.parent.parent);
            }
            finally
            {
                Object.DestroyImmediate(anchor);
                DestroyVisualGhost(ghostPrefab);
            }
        }

        [Test]
        public void StableObjectName_RemovesRepeatedUnityCloneSuffix()
        {
            Assert.AreEqual(
                "Runtime Tool",
                RuntimeHandGhostAttachment.GetStableObjectName(
                    "Runtime Tool(Clone)(Clone)"));
        }

        static GameObject CreateGrabTarget(Transform parent, string name)
        {
            var target = new GameObject(name);
            target.transform.SetParent(parent, false);
            target.AddComponent<XRGrabInteractable>();
            return target;
        }

        static GameObject CreateVisualGhost(string name)
        {
            var ghost = new GameObject(name);
            var filter = ghost.AddComponent<MeshFilter>();
            filter.sharedMesh = new Mesh { name = name + " Mesh" };
            ghost.AddComponent<MeshRenderer>();
            return ghost;
        }

        static void DestroyVisualGhost(GameObject ghost)
        {
            if (ghost == null)
                return;
            var filter = ghost.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null)
                Object.DestroyImmediate(filter.sharedMesh);
            Object.DestroyImmediate(ghost);
        }
    }
}
