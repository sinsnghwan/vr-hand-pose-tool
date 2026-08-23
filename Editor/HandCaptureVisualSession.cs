using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Unity.XR.CoreUtils;
using UnityEngine.XR.Hands;

namespace VRHandPoseTool.Editor
{
    public enum HandCaptureVisualChoice { Automatic, UnityDefault, Custom }

    /// <summary>Tracking Source, Capture Visual과 임시 Renderer 상태의 수명주기를 소유합니다.</summary>
    public sealed class HandCaptureVisualSession : IDisposable
    {
        public struct SideResult
        {
            public bool success;
            public bool reusedSceneSource;
            public bool temporarySource;
            public bool temporaryVisual;
            public Transform captureVisual;
            public string message;
        }

        readonly HandRendererVisibilityScope m_RendererScope = new();
        readonly List<GameObject> m_TemporaryObjects = new();
        bool m_Disposed;

        public SideResult Prepare(HandSide side, HandCaptureVisualChoice choice, Transform customRoot)
        {
            if (!EditorApplication.isPlaying)
                return Fail("Play Mode를 시작하면 손을 자동으로 연결합니다.");

            var existing = HandPoseTrackedHandFinder.FindTrackedHand(side);
            var existingSource = FindExistingSource(side);
            var useCustom = choice == HandCaptureVisualChoice.Custom
                || choice == HandCaptureVisualChoice.Automatic && customRoot != null;
            if (useCustom)
            {
                if (customRoot == null) return Fail("커스텀 손 모델을 지정하세요.");
                var analysis = HandCustomRigProfileService.GetOrCreate(customRoot, side, true);
                if (!analysis.success) return Fail(analysis.message);

                var driverObject = new GameObject($"VR Hand Pose Tool {side} Retargeter")
                {
                    hideFlags = HideFlags.HideAndDontSave,
                };
                m_TemporaryObjects.Add(driverObject);
                var retargeter = driverObject.AddComponent<HandCustomRigRetargeter>();
                HandTemporaryTrackingSource source = null;
                string error;
                var configured = existingSource != null
                    ? retargeter.ConfigureExisting(existingSource, customRoot, analysis.profile, out error)
                    : retargeter.Configure(source = CreateTemporarySource(side), customRoot, analysis.profile, out error);
                if (!configured)
                    return Fail(error);

                if (existing.success) HideRenderersExcept(existing.handRoot, customRoot);
                return new SideResult
                {
                    success = true,
                    reusedSceneSource = existingSource != null,
                    temporarySource = source != null,
                    captureVisual = customRoot,
                    message = $"{SideLabel(side)} 준비 완료 · 커스텀 손",
                };
            }

            if (choice != HandCaptureVisualChoice.UnityDefault && existing.success)
            {
                return new SideResult
                {
                    success = true,
                    reusedSceneSource = true,
                    temporarySource = false,
                    captureVisual = existing.handRoot,
                    message = $"{SideLabel(side)} 준비 완료 · 현재 손 Visual 재사용",
                };
            }

            var visual = CreateTemporaryUnityVisual(side, out var visualMessage);
            if (visual == null) return Fail(visualMessage);
            return new SideResult
            {
                success = true,
                reusedSceneSource = existing.success,
                temporarySource = true,
                temporaryVisual = true,
                captureVisual = visual,
                message = $"{SideLabel(side)} 준비 완료 · Unity 기본 손",
            };
        }

        HandTemporaryTrackingSource CreateTemporarySource(HandSide side)
        {
            var go = new GameObject($"VR Hand Pose Tool {side} Tracking Source")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            m_TemporaryObjects.Add(go);
            var source = go.AddComponent<HandTemporaryTrackingSource>();
            var origins = UnityEngine.Object.FindObjectsByType<XROrigin>(FindObjectsInactive.Include);
            source.Configure(side, origins.Length == 1 ? origins[0].transform : null);
            source.Refresh();
            return source;
        }

        internal HandTemporaryTrackingSource CreateTemporarySourceForTests(HandSide side) =>
            CreateTemporarySource(side);

        static Transform FindExistingSource(HandSide side)
        {
            var handedness = side == HandSide.Left ? Handedness.Left : Handedness.Right;
            var candidates = Resources.FindObjectsOfTypeAll<XRHandTrackingEvents>()
                .Where(item => item != null
                    && item.gameObject.scene.IsValid()
                    && item.isActiveAndEnabled
                    && item.handedness == handedness
                    && item.GetComponent<XRHandSkeletonDriver>() != null)
                .Select(item => item.transform)
                .Distinct()
                .ToArray();
            return candidates.Length == 1 ? candidates[0] : null;
        }

        Transform CreateTemporaryUnityVisual(HandSide side, out string message)
        {
            if (!HandVisualizerSampleImportService.TryGetImportedSample(out _, out _))
            {
                var import = HandVisualizerSampleImportService.EnsureImported(side, false);
                message = import.importRequested
                    ? "Unity 기본 손을 준비하고 있습니다. Import가 끝나면 다시 연결합니다."
                    : import.message;
                return null;
            }

            var resolved = HandVisualizerAssetResolver.ResolveTrackingPrefabForImportedSample(side);
            if (!resolved.success || resolved.prefab == null)
            {
                message = resolved.message;
                return null;
            }

            var instance = UnityEngine.Object.Instantiate(resolved.prefab);
            instance.name = $"VR Hand Pose Tool Temporary {side} Visual";
            SetDontSave(instance);
            m_TemporaryObjects.Add(instance);
            message = null;
            return instance.transform;
        }

        void HideRenderersExcept(Transform sceneVisual, Transform customRoot)
        {
            m_RendererScope.Hide(sceneVisual, customRoot);
        }

        public void Dispose()
        {
            if (m_Disposed) return;
            m_Disposed = true;
            m_RendererScope.Dispose();
            for (var i = m_TemporaryObjects.Count - 1; i >= 0; i--)
                if (m_TemporaryObjects[i] != null) UnityEngine.Object.DestroyImmediate(m_TemporaryObjects[i]);
            m_TemporaryObjects.Clear();
        }

        static void SetDontSave(GameObject root)
        {
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                transform.gameObject.hideFlags = HideFlags.HideAndDontSave;
        }

        static SideResult Fail(string message) => new() { message = message };
        static string SideLabel(HandSide side) => side == HandSide.Left ? "왼손" : "오른손";
    }

    internal sealed class HandRendererVisibilityScope : IDisposable
    {
        readonly Dictionary<Renderer, bool> m_States = new();

        internal void Hide(Transform sceneVisual, Transform customRoot)
        {
            if (sceneVisual == null || customRoot == null) return;
            var custom = new HashSet<Renderer>(customRoot.GetComponentsInChildren<Renderer>(true));
            foreach (var renderer in sceneVisual.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || custom.Contains(renderer)) continue;
                if (!m_States.ContainsKey(renderer)) m_States[renderer] = renderer.enabled;
                renderer.enabled = false;
            }
        }

        public void Dispose()
        {
            foreach (var pair in m_States)
                if (pair.Key != null) pair.Key.enabled = pair.Value;
            m_States.Clear();
        }
    }
}
