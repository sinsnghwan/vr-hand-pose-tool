using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHandPoseTool.Editor.Tests
{
    [RequireComponent(typeof(Rigidbody))]
    public sealed class ObjectGhostRigidbodyDependencyFixture : MonoBehaviour
    {
    }

    public sealed class ObjectGhostMakerTests
    {
        bool m_HadObjectGhostMaterial;

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            m_HadObjectGhostMaterial =
                AssetDatabase.LoadAssetAtPath<Material>(ObjectGhostMaterialUtility.MaterialAssetPath) != null;
        }

        [TearDown]
        public void TearDown()
        {
            Selection.activeObject = null;
            if (!m_HadObjectGhostMaterial)
                AssetDatabase.DeleteAsset(ObjectGhostMaterialUtility.MaterialAssetPath);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void GhostShader_IsResolvedFromProjectLocalAssetPath()
        {
            var shader = HandGhostMaterialUtility.FindGhostShader();

            Assert.IsNotNull(shader);
            Assert.AreEqual(HandGhostMaterialUtility.GhostFresnelShaderName, shader.name);
            Assert.AreEqual(
                HandGhostMaterialUtility.GhostFresnelShaderAssetPath,
                AssetDatabase.GetAssetPath(shader));
        }

        [Test]
        public void StripNonVisualComponents_RemovesDependentsBeforeRigidbody()
        {
            var clone = CreateVisualObject("PPE Clone");
            clone.AddComponent<Rigidbody>();
            clone.AddComponent<BoxCollider>();
            clone.AddComponent<FixedJoint>();
            clone.AddComponent<ObjectGhostRigidbodyDependencyFixture>();
            clone.AddComponent<ObjectGhostRigidbodyDependencyFixture>();
            clone.AddComponent<GhostDisplaySettings>();

            var removed = ObjectGhostPreviewService.StripNonVisualComponents(clone);

            Assert.AreEqual(6, removed);
            Assert.IsNull(clone.GetComponent<Rigidbody>());
            Assert.IsNull(clone.GetComponent<Collider>());
            Assert.IsNull(clone.GetComponent<Joint>());
            Assert.AreEqual(0, clone.GetComponents<ObjectGhostRigidbodyDependencyFixture>().Length);
            Assert.IsNull(clone.GetComponent<GhostDisplaySettings>());
            Assert.IsNotNull(clone.GetComponent<MeshFilter>());
            Assert.IsNotNull(clone.GetComponent<MeshRenderer>());

            Object.DestroyImmediate(clone.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(clone);
        }

        [Test]
        public void CreateOrUpdate_WithRigidbodyDependentScripts_CreatesVisualOnlyGhost()
        {
            var source = CreateVisualObject("PPE Source");
            source.AddComponent<Rigidbody>();
            source.AddComponent<ObjectGhostRigidbodyDependencyFixture>();
            source.AddComponent<ObjectGhostRigidbodyDependencyFixture>();

            var result = ObjectGhostPreviewService.CreateOrUpdate(
                source,
                new HandGhostAppearanceSettings
                {
                    baseAlpha = 0.07f,
                    rimColor = Color.cyan,
                    rimPower = 3f,
                    rimIntensity = 2f,
                    pulseSpeed = 1.2f,
                    pulseAmount = 0.2f,
                },
                keepSourceParent: false);

            Assert.IsTrue(result.success, result.message);
            Assert.IsNotNull(result.ghost);
            Assert.IsNull(result.ghost.GetComponent<Rigidbody>());
            Assert.AreEqual(0, result.ghost.GetComponents<ObjectGhostRigidbodyDependencyFixture>().Length);
            Assert.AreEqual(
                HandGhostMaterialUtility.GhostFresnelShaderName,
                result.ghost.GetComponent<Renderer>().sharedMaterial.shader.name);
            Assert.IsTrue(StandaloneGhostSupportUtility.TryReadDisplaySettings(
                result.ghost, out _, out _));
            Assert.AreEqual(2, source.GetComponents<ObjectGhostRigidbodyDependencyFixture>().Length);
            Assert.IsNotNull(source.GetComponent<Rigidbody>());

            Object.DestroyImmediate(source.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(result.ghost.transform.parent.gameObject);
        }

        [Test]
        public void GhostDisplaySettings_TogglesOwnedRenderersAndOverridesColor()
        {
            var objectGhost = CreateVisualObject("Object Ghost");
            var objectSettings = objectGhost.AddComponent<GhostDisplaySettings>();
            var handGhost = CreateVisualObject("Hand Ghost");
            handGhost.transform.SetParent(objectGhost.transform, false);
            var handSettings = handGhost.AddComponent<GhostDisplaySettings>();

            var objectRenderer = objectGhost.GetComponent<Renderer>();
            var handRenderer = handGhost.GetComponent<Renderer>();
            var expectedColor = new Color(1f, 0.2f, 0.4f, 1f);

            handSettings.Configure(true, Color.cyan);
            objectSettings.Configure(false, expectedColor);

            Assert.IsFalse(objectRenderer.enabled);
            Assert.IsTrue(handRenderer.enabled, "부모 Object Ghost 설정이 자식 Hand Ghost까지 숨기면 안 됩니다.");

            objectSettings.Configure(true, expectedColor);
            Assert.IsTrue(objectRenderer.enabled);

            var block = new MaterialPropertyBlock();
            objectRenderer.GetPropertyBlock(block);
            Assert.That(
                Vector4.Distance(expectedColor, block.GetColor("_RimColor")),
                Is.LessThan(0.0001f));

            Object.DestroyImmediate(objectGhost.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(handGhost.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(objectGhost);
        }

        [Test]
        public void RestoreRuntimeObjectGhost_ParentsUnderAnchorAndKeepsExistingHandChildren()
        {
            const string prefabPath =
                "Assets/VRHandPoseToolOutput/ObjectGhosts/RuntimeMeter_ObjectGhost.prefab";
            EnsureObjectGhostOutputFolder();

            var prefabSource = new GameObject("RuntimeMeter_ObjectGhost");
            try
            {
                Assert.IsNotNull(PrefabUtility.SaveAsPrefabAsset(prefabSource, prefabPath));
            }
            finally
            {
                Object.DestroyImmediate(prefabSource);
            }

            try
            {
                var anchor = new GameObject("MeasurementAnchor");
                anchor.transform.localScale = Vector3.one * 2f;
                var localPosition = new Vector3(0.2f, 0.3f, -0.4f);
                var localRotation = Quaternion.Euler(5f, 30f, 10f);
                var worldScale = new Vector3(1f, 2f, 3f);

                var first = RuntimeObjectGhostPersistenceService.RestoreInEditMode(
                    anchor,
                    prefabPath,
                    "RuntimeMeter_ObjectGhost",
                    localPosition,
                    localRotation,
                    worldScale);

                Assert.IsTrue(first.success, first.message);
                Assert.IsNotNull(first.ghost);
                Assert.IsTrue(StandaloneGhostSupportUtility.TryReadDisplaySettings(
                    first.ghost, out _, out _));
                Assert.AreSame(anchor.transform, first.ghost.transform.parent.parent);
                Assert.AreEqual(ObjectGhostPreviewService.GhostRootName, first.ghost.transform.parent.name);
                Assert.That(Vector3.Distance(localPosition, first.ghost.transform.localPosition), Is.LessThan(0.0001f));
                Assert.That(Vector3.Distance(worldScale, first.ghost.transform.lossyScale), Is.LessThan(0.0001f));

                var handRoot = new GameObject(HandGhostPreviewService.GhostsRootName);
                handRoot.transform.SetParent(first.ghost.transform, false);

                var second = RuntimeObjectGhostPersistenceService.RestoreInEditMode(
                    anchor,
                    prefabPath,
                    "RuntimeMeter_ObjectGhost",
                    localPosition + Vector3.one,
                    localRotation,
                    worldScale);

                Assert.IsTrue(second.success, second.message);
                Assert.AreSame(first.ghost, second.ghost);
                Assert.AreSame(handRoot.transform, second.ghost.transform.Find(HandGhostPreviewService.GhostsRootName));
                Assert.AreEqual(1, second.ghost.transform.parent.childCount);
            }
            finally
            {
                AssetDatabase.DeleteAsset(prefabPath);
                AssetDatabase.Refresh();
            }
        }

        [Test]
        public void RuntimeGhostAnchorLocator_RestoresOrdinarySceneObjectWithoutGrabComponent()
        {
            EnsureObjectGhostOutputFolder();
            var scenePath = "Assets/VRHandPoseToolOutput/RuntimeGhostAnchorLocatorTest.unity";
            var anchor = new GameObject("RuntimeGhostAnchor");
            EditorSceneManager.SaveScene(anchor.scene, scenePath);

            try
            {
                Assert.IsTrue(
                    HandSceneObjectLocator.TryCapture(
                        anchor.transform,
                        HandSide.Right,
                        SceneObjectLocatorRole.RuntimeGhostAnchor,
                        out var locator,
                        out var captureError),
                    captureError);

                var resolved = HandSceneObjectLocator.Resolve(
                    locator,
                    HandSide.Right,
                    SceneObjectLocatorRole.RuntimeGhostAnchor,
                    allowPlaybackFinderFallback: false);

                Assert.IsTrue(resolved.success, resolved.message);
                Assert.AreSame(anchor.transform, resolved.transform);
                Assert.IsNull(anchor.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>());
            }
            finally
            {
                HandSceneObjectLocator.ClearStored(
                    HandSide.Right,
                    SceneObjectLocatorRole.RuntimeGhostAnchor);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(scenePath);
                AssetDatabase.Refresh();
            }
        }

        [Test]
        public void RemoveRestoredRuntimeGhost_RemovesOnlyMatchingLegacyObjectGhost()
        {
            var anchor = new GameObject("Runtime Anchor");
            var container = new GameObject(ObjectGhostPreviewService.GhostRootName);
            container.transform.SetParent(anchor.transform, false);
            var legacyGhost = new GameObject("Runtime Tool_ObjectGhost");
            legacyGhost.transform.SetParent(container.transform, false);
            var unrelatedGhost = new GameObject("Other Tool_ObjectGhost");
            unrelatedGhost.transform.SetParent(container.transform, false);

            try
            {
                Assert.IsTrue(
                    RuntimeObjectGhostPersistenceService.RemoveRestoredGhost(
                        anchor,
                        "Runtime Tool(Clone)"));
                Assert.IsTrue(legacyGhost == null);
                Assert.IsNotNull(unrelatedGhost);
                Assert.AreSame(container.transform, unrelatedGhost.transform.parent);
            }
            finally
            {
                Object.DestroyImmediate(anchor);
            }
        }

        [Test]
        public void RuntimeObjectGhostPrefabPath_RemovesUnityCloneSuffix()
        {
            Assert.AreEqual(
                "Assets/VRHandPoseToolOutput/ObjectGhosts/RuntimeMeter_ObjectGhost.prefab",
                RuntimeObjectGhostPersistenceService.GetPrefabPath("RuntimeMeter(Clone)"));
        }

        static void EnsureObjectGhostOutputFolder()
        {
            const string root = "Assets/VRHandPoseToolOutput";
            if (!AssetDatabase.IsValidFolder(root))
                AssetDatabase.CreateFolder("Assets", "VRHandPoseToolOutput");
            if (!AssetDatabase.IsValidFolder(RuntimeObjectGhostPersistenceService.PrefabFolder))
                AssetDatabase.CreateFolder(root, "ObjectGhosts");
        }

        static GameObject CreateVisualObject(string name)
        {
            var gameObject = new GameObject(name);
            var meshFilter = gameObject.AddComponent<MeshFilter>();
            meshFilter.sharedMesh = new Mesh { name = name + " Mesh" };
            gameObject.AddComponent<MeshRenderer>();
            return gameObject;
        }
    }
}
