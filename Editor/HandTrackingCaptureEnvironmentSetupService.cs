using UnityEditor;
using UnityEngine;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>촬영에 필요한 HandVisualizer Tracking Hand만 준비합니다.</summary>
    internal static class HandTrackingCaptureEnvironmentSetupService
    {
        internal struct Result
        {
            public bool success;
            public bool waitingForDomainReload;
            public Transform trackingHandRoot;
            public string message;
        }

        internal static Result Ensure(HandSide side)
        {
            var package = XrHandsPackageResolver.ResolveInstalled();
            if (!package.success) return Fail(package.message);

            var sample = HandVisualizerSampleImportService.EnsureImported(side, openWindowOnResume: true);
            if (!sample.success) return Fail(sample.message);
            if (sample.importRequested && !sample.alreadyImported)
            {
                EditorApplication.delayCall += () =>
                {
                    AssetDatabase.Refresh();
                    HandSelectedHandFullPrepService.ScheduleResume();
                };
                return new Result
                {
                    waitingForDomainReload = true,
                    message = "HandVisualizer Sample Import 후 Left/Right Tracking Hand 준비를 자동 재개합니다.",
                };
            }

            if (!HandVisualizerSampleImportService.TryGetImportedSample(out var imported, out var importError))
                return Fail(importError);
            var prefab = HandVisualizerAssetResolver.ResolveTrackingPrefab(
                side, imported.assetImportPath ?? imported.importPath);
            if (!prefab.success) return Fail(prefab.message);

            var setup = HandTrackingHandSetupService.EnsureTrackingHand(side, prefab.prefab, prefab.assetPath);
            if (!setup.success) return Fail(setup.message);
            return new Result
            {
                success = true,
                trackingHandRoot = setup.trackingHandRoot,
                message = setup.message,
            };
        }

        static Result Fail(string message) => new() { message = message };
    }
}
