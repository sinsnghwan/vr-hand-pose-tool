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
        public void PackageShader_IsResolvedFromStableUpmAssetPath()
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

            var removed = ObjectGhostPreviewService.StripNonVisualComponents(clone);

            Assert.AreEqual(5, removed);
            Assert.IsNull(clone.GetComponent<Rigidbody>());
            Assert.IsNull(clone.GetComponent<Collider>());
            Assert.IsNull(clone.GetComponent<Joint>());
            Assert.AreEqual(0, clone.GetComponents<ObjectGhostRigidbodyDependencyFixture>().Length);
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
            Assert.AreEqual(2, source.GetComponents<ObjectGhostRigidbodyDependencyFixture>().Length);
            Assert.IsNotNull(source.GetComponent<Rigidbody>());

            Object.DestroyImmediate(source.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(result.ghost.transform.parent.gameObject);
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
