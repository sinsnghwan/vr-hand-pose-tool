using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Hands;
using Unity.XR.CoreUtils;

namespace VRHandPoseTool.Editor
{
    public static class HandCapturePreflightService
    {
        public struct Result
        {
            public bool packageInstalled;
            public bool providerAvailable;
            public bool subsystemRunning;
            public bool xrOriginPresent;
            public bool leftSourcePresent;
            public bool rightSourcePresent;
            public bool sampleImported;
            public string userMessage;
        }

        public static Result Evaluate()
        {
            var result = new Result();
            result.packageInstalled = XrHandsPackageResolver.IsInstalled(out _, out var packageMessage);
            if (!result.packageInstalled)
            {
                result.userMessage = packageMessage;
                return result;
            }

            var descriptors = new List<XRHandSubsystemDescriptor>();
            SubsystemManager.GetSubsystemDescriptors(descriptors);
            result.providerAvailable = descriptors.Count > 0
                || HandTrackingProviderBootstrapService.HasStartCapableConfiguration();
            result.subsystemRunning = HandPoseCaptureService.TryGetRunningSubsystem(out _, out _);

            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid() && scene.isLoaded)
            {
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.GetComponentInChildren<XROrigin>(true) != null) result.xrOriginPresent = true;
                    foreach (var eventsComponent in root.GetComponentsInChildren<XRHandTrackingEvents>(true))
                    {
                        if (eventsComponent.handedness == Handedness.Left) result.leftSourcePresent = true;
                        if (eventsComponent.handedness == Handedness.Right) result.rightSourcePresent = true;
                    }
                }
            }

            result.sampleImported = HandVisualizerSampleImportService.TryGetImportedSample(out _, out _);
            result.userMessage = result.subsystemRunning
                ? "XR 손 추적을 사용할 수 있습니다"
                : result.providerAvailable
                    ? "Play Mode를 시작하면 손을 자동으로 연결합니다"
                    : "현재 프로젝트에서 사용할 수 있는 XR 손 추적 Provider가 없습니다";
            return result;
        }
    }
}
