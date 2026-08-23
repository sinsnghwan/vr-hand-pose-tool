using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Unity.XR.CoreUtils;

namespace VRHandPoseTool.Editor.Tests
{
    public class HandAutomaticBootstrapServiceTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void EmptyScene_CreatesSingleReusableXrOrigin()
        {
            Assert.IsTrue(HandAutomaticBootstrapService.TryEnsureXrOrigin(true, out var firstChanged, out var firstError), firstError);
            Assert.IsTrue(firstChanged);

            Assert.IsTrue(HandAutomaticBootstrapService.TryEnsureXrOrigin(true, out var secondChanged, out var secondError), secondError);
            Assert.IsFalse(secondChanged);
            Assert.AreEqual(1, Object.FindObjectsByType<XROrigin>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length);
        }

        [Test]
        public void ReadOnlyInspection_DoesNotModifyEmptyScene()
        {
            var scene = SceneManager.GetActiveScene();
            var beforeRoots = scene.GetRootGameObjects();
            var beforeDirty = scene.isDirty;

            var inspection = HandAutomaticBootstrapService.InspectReadOnly();

            Assert.IsNotNull(inspection.summary);
            Assert.AreEqual(beforeRoots.Length, scene.GetRootGameObjects().Length);
            Assert.AreEqual(beforeDirty, scene.isDirty);
            Assert.AreEqual(0, Object.FindObjectsByType<XROrigin>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length);
        }

        [Test]
        public void OpeningWindow_DoesNotCreateHierarchyObjects()
        {
            var scene = SceneManager.GetActiveScene();
            var beforeRoots = scene.GetRootGameObjects().Length;
            var window = ScriptableObject.CreateInstance<HandPoseCaptureWindow>();
            try
            {
                Assert.AreEqual(beforeRoots, scene.GetRootGameObjects().Length);
                Assert.AreEqual(0, Object.FindObjectsByType<XROrigin>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length);
            }
            finally
            {
                Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void ApprovedSetupOperation_CreatesOnlyWhenExplicitlyInvoked()
        {
            Assert.AreEqual(0, Object.FindObjectsByType<XROrigin>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length);
            Assert.IsTrue(HandAutomaticBootstrapService.TryEnsureXrOrigin(true, out var changed, out var error), error);
            Assert.IsTrue(changed);
            Assert.AreEqual(1, Object.FindObjectsByType<XROrigin>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length);
        }

        [Test]
        public void ExistingXrOrigin_IsPreservedAndReused()
        {
            var root = new GameObject("User XR Origin");
            var offset = new GameObject("User Camera Offset");
            offset.transform.SetParent(root.transform, false);
            var origin = root.AddComponent<XROrigin>();
            origin.CameraFloorOffsetObject = offset;

            Assert.IsTrue(HandAutomaticBootstrapService.TryEnsureXrOrigin(true, out var changed, out var error), error);
            Assert.IsFalse(changed);
            Assert.AreSame(origin, Object.FindFirstObjectByType<XROrigin>(FindObjectsInactive.Include));
            Assert.AreSame(offset, origin.CameraFloorOffsetObject);
        }

        [Test]
        public void MultipleXrOrigins_AreNotModifiedOrDuplicated()
        {
            CreateOrigin("First");
            CreateOrigin("Second");

            Assert.IsFalse(HandAutomaticBootstrapService.TryEnsureXrOrigin(true, out var changed, out var error));
            Assert.IsFalse(changed);
            StringAssert.Contains("2개", error);
            Assert.AreEqual(2, Object.FindObjectsByType<XROrigin>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length);
        }

        static void CreateOrigin(string name)
        {
            var root = new GameObject(name);
            var offset = new GameObject(name + " Offset");
            offset.transform.SetParent(root.transform, false);
            root.AddComponent<XROrigin>().CameraFloorOffsetObject = offset;
            SceneManager.MoveGameObjectToScene(root, SceneManager.GetActiveScene());
        }
    }
}
