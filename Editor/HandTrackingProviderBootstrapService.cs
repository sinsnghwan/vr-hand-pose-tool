using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace VRHandPoseTool.Editor
{
    /// <summary>활성 Build Target의 기존 XR Provider를 보존하면서 OpenXR Hand Tracking을 자동 준비합니다.</summary>
    [InitializeOnLoad]
    internal static class HandTrackingProviderBootstrapService
    {
        internal const string OpenXrPackageName = "com.unity.xr.openxr";
        const string PendingKey = "VRHandPoseTool.ProviderBootstrap.Pending";
        const string OpenXrLoaderTypeName = "UnityEngine.XR.OpenXR.OpenXRLoader";
        const string HandTrackingFeatureTypeName = "UnityEngine.XR.Hands.OpenXR.HandTracking";
        const string MetaAimFeatureTypeName = "UnityEngine.XR.Hands.OpenXR.MetaHandTrackingAim";
        const string OculusQuestFeatureTypeName = "UnityEngine.XR.OpenXR.Features.OculusQuestSupport.OculusQuestFeature";

        internal enum State { Ready, InstallingPackage, Configuring, ReloadRequired, Unsupported, Failed }

        internal struct Result
        {
            public bool success;
            public bool changed;
            public bool resumeRequired;
            public bool requiresApproval;
            public State state;
            public float progress;
            public string message;
        }

        internal interface IBackend
        {
            bool HasWorkingHandProvider { get; }
            bool IsSupportedTarget { get; }
            bool IsOpenXrPackageInstalled { get; }
            bool IsMetaQuestProject { get; }
            bool InstallOpenXrPackage(out string error);
            bool ConfigureOpenXr(out bool changed, out string error);
            bool ValidateHandProvider(out string error);
        }

        static AddRequest s_AddRequest;

        static HandTrackingProviderBootstrapService()
        {
            EditorApplication.delayCall += ResumeIfPending;
        }

        internal static Result Ensure() => Ensure(new UnityBackend());

        internal static bool HasStartCapableConfiguration()
        {
            return new UnityBackend().ValidateHandProvider(out _);
        }

        internal static Result Ensure(IBackend backend)
        {
            if (backend.HasWorkingHandProvider)
                return Ready("기존 Hand Tracking Provider를 그대로 사용합니다.");
            if (!backend.IsSupportedTarget)
                return Fail(State.Unsupported, "활성 Build Target은 Unity OpenXR 자동 구성 대상이 아닙니다.", true);

            if (!backend.IsOpenXrPackageInstalled)
            {
                EditorPrefs.SetBool(ProjectKey(PendingKey), true);
                if (!backend.InstallOpenXrPackage(out var installError))
                    return Fail(State.Failed, "OpenXR 패키지 자동 설치를 시작하지 못했습니다: " + installError, true);
                return new Result
                {
                    state = State.InstallingPackage,
                    progress = 0.25f,
                    changed = true,
                    resumeRequired = true,
                    message = "OpenXR 패키지를 설치하고 있습니다. 완료 후 자동 준비를 재개합니다.",
                };
            }

            if (!backend.ConfigureOpenXr(out var changed, out var configureError))
                return Fail(State.Failed, "OpenXR 자동 설정에 실패했습니다: " + configureError, true);

            if (!backend.ValidateHandProvider(out var validationError))
            {
                EditorPrefs.SetBool(ProjectKey(PendingKey), true);
                return new Result
                {
                    state = State.ReloadRequired,
                    progress = 0.8f,
                    changed = changed,
                    resumeRequired = true,
                    message = "OpenXR Loader와 Hand Tracking 기능을 설정했습니다. 스크립트 재로드 후 자동 검증을 계속합니다. " + validationError,
                };
            }

            EditorPrefs.DeleteKey(ProjectKey(PendingKey));
            return new Result
            {
                success = true,
                changed = changed,
                state = State.Ready,
                progress = 1f,
                message = backend.IsMetaQuestProject
                    ? "OpenXR Hand Tracking과 Meta Quest 기능 준비가 완료되었습니다."
                    : "OpenXR Hand Tracking 준비가 완료되었습니다.",
            };
        }

        static void ResumeIfPending()
        {
            if (!EditorPrefs.GetBool(ProjectKey(PendingKey), false)) return;
            if (!HandAutomaticBootstrapService.HasApprovedWork) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            EditorApplication.delayCall += () =>
            {
                var result = Ensure();
                if (result.success)
                    HandAutomaticBootstrapService.ResumeApproved();
            };
        }

        static Result Ready(string message) => new()
        {
            success = true,
            state = State.Ready,
            progress = 1f,
            message = message,
        };

        static Result Fail(State state, string message, bool approval) => new()
        {
            state = state,
            requiresApproval = approval,
            message = message,
        };

        static string ProjectKey(string suffix) => suffix + "." + Application.dataPath.GetHashCode();

        sealed class UnityBackend : IBackend
        {
            public bool HasWorkingHandProvider
            {
                get
                {
                    var descriptors = new List<XRHandSubsystemDescriptor>();
                    SubsystemManager.GetSubsystemDescriptors(descriptors);
                    return descriptors.Count > 0;
                }
            }

            public bool IsSupportedTarget
            {
                get
                {
                    var group = CurrentGroup;
                    return group == BuildTargetGroup.Standalone || group == BuildTargetGroup.Android || group == BuildTargetGroup.WSA;
                }
            }

            public bool IsOpenXrPackageInstalled =>
                Array.Exists(UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages(), p => p.name == OpenXrPackageName);

            public bool IsMetaQuestProject
            {
                get
                {
                    if (CurrentGroup != BuildTargetGroup.Android) return false;
                    foreach (var package in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
                    {
                        if (package.name == "com.unity.xr.meta-openxr" || package.name == "com.unity.xr.oculus")
                            return true;
                    }
                    return Type.GetType(OculusQuestFeatureTypeName + ", Unity.XR.OpenXR") != null;
                }
            }

            public bool InstallOpenXrPackage(out string error)
            {
                error = null;
                if (s_AddRequest != null && !s_AddRequest.IsCompleted) return true;
                try
                {
                    s_AddRequest = Client.Add(OpenXrPackageName);
                    EditorApplication.update -= PollPackageInstall;
                    EditorApplication.update += PollPackageInstall;
                    return true;
                }
                catch (Exception exception)
                {
                    error = exception.Message;
                    return false;
                }
            }

            public bool ConfigureOpenXr(out bool changed, out string error)
            {
                changed = false;
                error = null;
                try
                {
                    var generalType = FindType("UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget");
                    var metadataType = FindType("UnityEditor.XR.Management.Metadata.XRPackageMetadataStore");
                    if (generalType == null || metadataType == null)
                        throw new InvalidOperationException("XR Plug-in Management Editor API를 찾지 못했습니다.");

                    var getOrCreate = generalType.GetMethod("GetOrCreate", BindingFlags.Static | BindingFlags.NonPublic);
                    var perTarget = getOrCreate?.Invoke(null, null);
                    var hasManager = generalType.GetMethod("HasManagerSettingsForBuildTarget", BindingFlags.Instance | BindingFlags.Public);
                    var createManager = generalType.GetMethod("CreateDefaultManagerSettingsForBuildTarget", BindingFlags.Instance | BindingFlags.Public);
                    if (perTarget != null && hasManager != null && !(bool)hasManager.Invoke(perTarget, new object[] { CurrentGroup }))
                    {
                        createManager?.Invoke(perTarget, new object[] { CurrentGroup });
                        changed = true;
                    }

                    var getGeneral = generalType.GetMethod("XRGeneralSettingsForBuildTarget", BindingFlags.Static | BindingFlags.Public);
                    var general = getGeneral?.Invoke(null, new object[] { CurrentGroup });
                    var assigned = general?.GetType().GetProperty("AssignedSettings")?.GetValue(general);
                    if (assigned == null) throw new InvalidOperationException("활성 Build Target의 XR Manager Settings를 만들지 못했습니다.");

                    var activeLoaders = assigned.GetType().GetProperty("activeLoaders")?.GetValue(assigned) as System.Collections.IEnumerable;
                    var hasOpenXr = false;
                    if (activeLoaders != null)
                        foreach (var loader in activeLoaders)
                            hasOpenXr |= loader?.GetType().FullName == OpenXrLoaderTypeName;
                    if (!hasOpenXr)
                    {
                        var assign = metadataType.GetMethod("AssignLoader", BindingFlags.Static | BindingFlags.Public);
                        if (assign == null || !(bool)assign.Invoke(null, new[] { assigned, OpenXrLoaderTypeName, (object)CurrentGroup }))
                            throw new InvalidOperationException("OpenXR Loader를 활성화하지 못했습니다.");
                        changed = true;
                    }

                    changed |= EnableFeature(HandTrackingFeatureTypeName, required: true);
                    if (IsMetaQuestProject)
                    {
                        changed |= EnableFeature(OculusQuestFeatureTypeName, required: false);
                        changed |= EnableFeature(MetaAimFeatureTypeName, required: false);
                    }
                    AssetDatabase.SaveAssets();
                    return true;
                }
                catch (Exception exception)
                {
                    error = exception.InnerException?.Message ?? exception.Message;
                    return false;
                }
            }

            public bool ValidateHandProvider(out string error)
            {
                var descriptors = new List<XRHandSubsystemDescriptor>();
                SubsystemManager.GetSubsystemDescriptors(descriptors);
                if (descriptors.Count > 0)
                {
                    error = null;
                    return true;
                }

                // XRHandSubsystemDescriptor는 OpenXR Loader가 초기화되는 Play Mode까지 등록되지 않을 수 있습니다.
                // Edit Mode에서는 현재 Build Target의 Loader/Feature 구성이 시작 가능한 상태인지 검증합니다.
                if (IsOpenXrLoaderAssigned() && IsFeatureEnabled(HandTrackingFeatureTypeName))
                {
                    error = null;
                    return true;
                }

                error = "활성 Build Target의 OpenXR Loader 또는 Hand Tracking Feature가 준비되지 않았습니다.";
                return false;
            }

            bool IsOpenXrLoaderAssigned()
            {
                var generalType = FindType("UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget");
                var getGeneral = generalType?.GetMethod(
                    "XRGeneralSettingsForBuildTarget",
                    BindingFlags.Static | BindingFlags.Public);
                var general = getGeneral?.Invoke(null, new object[] { CurrentGroup });
                var assigned = general?.GetType().GetProperty("AssignedSettings")?.GetValue(general);
                var loaders = assigned?.GetType().GetProperty("activeLoaders")?.GetValue(assigned)
                    as System.Collections.IEnumerable;
                if (loaders == null) return false;
                foreach (var loader in loaders)
                {
                    if (loader?.GetType().FullName == OpenXrLoaderTypeName) return true;
                }
                return false;
            }

            bool IsFeatureEnabled(string fullTypeName)
            {
                var settingsType = FindType("UnityEngine.XR.OpenXR.OpenXRSettings");
                var featureType = FindType(fullTypeName);
                if (settingsType == null || featureType == null) return false;
                var getSettings = settingsType.GetMethod(
                    "GetSettingsForBuildTargetGroup",
                    BindingFlags.Static | BindingFlags.Public);
                var settings = getSettings?.Invoke(null, new object[] { CurrentGroup });
                if (settings == null) return false;
                var features = GetOpenXrFeatures(settingsType, settings);
                if (features == null) return false;
                foreach (var feature in features)
                {
                    if (feature == null || !featureType.IsInstanceOfType(feature)) continue;
                    var enabled = feature.GetType().GetProperty(
                        "enabled",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    return enabled != null && (bool)enabled.GetValue(feature);
                }
                return false;
            }

            bool EnableFeature(string fullTypeName, bool required)
            {
                var settingsType = FindType("UnityEngine.XR.OpenXR.OpenXRSettings");
                var featureType = FindType(fullTypeName);
                if (settingsType == null || featureType == null)
                {
                    if (required) throw new InvalidOperationException(fullTypeName + " 기능을 찾지 못했습니다.");
                    return false;
                }
                var getSettings = settingsType.GetMethod("GetSettingsForBuildTargetGroup", BindingFlags.Static | BindingFlags.Public);
                var settings = getSettings?.Invoke(null, new object[] { CurrentGroup });
                if (settings == null) throw new InvalidOperationException("OpenXR Settings를 찾지 못했습니다.");
                var features = GetOpenXrFeatures(settingsType, settings);
                if (features == null) throw new InvalidOperationException("OpenXR Feature 목록을 읽지 못했습니다.");
                foreach (var feature in features)
                {
                    if (feature == null || !featureType.IsInstanceOfType(feature)) continue;
                    var enabled = feature.GetType().GetProperty("enabled");
                    if (enabled == null || (bool)enabled.GetValue(feature)) return false;
                    enabled.SetValue(feature, true);
                    EditorUtility.SetDirty((UnityEngine.Object)feature);
                    return true;
                }
                throw new InvalidOperationException(fullTypeName + " Feature 인스턴스를 찾지 못했습니다.");
            }

            static System.Collections.IEnumerable GetOpenXrFeatures(Type settingsType, object settings)
            {
                // OpenXR package 버전에 따라 public property, GetFeatures(), serialized field 형태가 다릅니다.
                var property = settingsType.GetProperty(
                    "features",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (property?.GetValue(settings) is System.Collections.IEnumerable propertyFeatures)
                    return propertyFeatures;

                foreach (var method in settingsType.GetMethods(
                             BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (method.Name != "GetFeatures" || method.IsGenericMethodDefinition || method.GetParameters().Length != 0)
                        continue;
                    if (method.Invoke(settings, null) is System.Collections.IEnumerable methodFeatures)
                        return methodFeatures;
                }

                var field = settingsType.GetField(
                    "m_Features",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return field?.GetValue(settings) as System.Collections.IEnumerable;
            }

            static BuildTargetGroup CurrentGroup => BuildPipeline.GetBuildTargetGroup(EditorUserBuildSettings.activeBuildTarget);
        }

        static void PollPackageInstall()
        {
            if (s_AddRequest == null || !s_AddRequest.IsCompleted) return;
            EditorApplication.update -= PollPackageInstall;
            if (s_AddRequest.Status == StatusCode.Success)
            {
                EditorPrefs.SetBool(ProjectKey(PendingKey), true);
                AssetDatabase.Refresh();
            }
            else
                Debug.LogError("[VRHandPoseTool] OpenXR package install failed: " + s_AddRequest.Error?.message);
            s_AddRequest = null;
        }

        static Type FindType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, false);
                if (type != null) return type;
            }
            return null;
        }
    }
}
