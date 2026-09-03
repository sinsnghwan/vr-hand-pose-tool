using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// Ghost 결과물이 이 패키지를 제거한 뒤에도 동작하도록 최소 런타임 코드와 Shader를
    /// 프로젝트 Assets에 자동 설치하고, 생성물에는 그 프로젝트 로컬 타입만 연결합니다.
    /// </summary>
    [InitializeOnLoad]
    internal static class StandaloneGhostSupportUtility
    {
        internal const string OutputRoot = "Assets/VRHandToolsGenerated";
        internal const string RuntimeFolder = OutputRoot + "/Runtime";
        internal const string ShaderFolder = OutputRoot + "/Shaders";
        internal const string DisplayScriptPath = RuntimeFolder + "/ProjectGhostDisplaySettings.cs";
        internal const string MarkerScriptPath = RuntimeFolder + "/ProjectGhostMarker.cs";
        internal const string AttachmentScriptPath = RuntimeFolder + "/ProjectRuntimeGhostAttachment.cs";
        internal const string ShaderPath = ShaderFolder + "/ProjectGhostFresnel.shader";
        internal const string ShaderName = "VRHandTools/Generated/GhostFresnel";

        const string DisplayTypeName = "VRHandTools.Generated.ProjectGhostDisplaySettings";
        const string MarkerTypeName = "VRHandTools.Generated.ProjectGhostMarker";
        const string AttachmentTypeName = "VRHandTools.Generated.ProjectRuntimeGhostAttachment";
        const string TemplateFolder = "Editor/Templates";

        static StandaloneGhostSupportUtility()
        {
            EditorApplication.delayCall += Bootstrap;
        }

        static void Bootstrap()
        {
            EnsureGeneratedAssets();
            if (!EditorApplication.isCompiling && !EditorApplication.isPlayingOrWillChangePlaymode
                && GetType(DisplayTypeName) != null && GetType(MarkerTypeName) != null
                && GetType(AttachmentTypeName) != null
                && AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath) != null)
                MigrateExistingOutputs();
        }

        internal static bool EnsureReady(out string message)
        {
            EnsureGeneratedAssets();
            if (GetType(DisplayTypeName) != null
                && GetType(MarkerTypeName) != null
                && GetType(AttachmentTypeName) != null
                && AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath) != null)
            {
                message = string.Empty;
                return true;
            }

            message =
                "독립 Ghost 지원 파일을 프로젝트에 설치했습니다. " +
                "Unity 스크립트 컴파일이 끝난 뒤 촬영/생성을 다시 실행하세요.";
            return false;
        }

        internal static void EnsureGeneratedAssets()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating
                || EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            var changed = false;
            changed |= CopyTemplate("ProjectGhostDisplaySettings.cs.txt", DisplayScriptPath);
            changed |= CopyTemplate("ProjectGhostMarker.cs.txt", MarkerScriptPath);
            changed |= CopyTemplate("ProjectRuntimeGhostAttachment.cs.txt", AttachmentScriptPath);
            changed |= CopyTemplate("ProjectGhostFresnel.shader.txt", ShaderPath);
            if (changed)
                AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        }

        internal static Component EnsureDisplaySettings(
            GameObject root,
            bool visible,
            Color color,
            bool useUndo)
        {
            var type = RequireType(DisplayTypeName);
            RemoveLegacyComponent<GhostDisplaySettings>(root);
            var component = root.GetComponent(type)
                ?? (useUndo ? Undo.AddComponent(root, type) : root.AddComponent(type));
            ConfigureDisplay(component, visible, color);
            return component;
        }

        internal static bool TryReadDisplaySettings(
            GameObject root,
            out bool visible,
            out Color color)
        {
            visible = true;
            color = HandGhostAppearanceSettings.Default.rimColor;
            if (root == null)
                return false;

            var localType = GetType(DisplayTypeName);
            var component = localType != null ? root.GetComponent(localType) : null;
            if (component == null)
            {
                var legacy = root.GetComponent<GhostDisplaySettings>();
                if (legacy == null)
                    return false;
                visible = legacy.GhostVisible;
                color = legacy.GhostColor;
                return true;
            }

            var serialized = new SerializedObject(component);
            visible = serialized.FindProperty("m_GhostVisible")?.boolValue ?? true;
            color = serialized.FindProperty("m_GhostColor")?.colorValue ?? color;
            return true;
        }

        internal static Component EnsureMarker(
            GameObject root,
            GameObject target,
            string handSide,
            bool useUndo)
        {
            return EnsureMarkerData(
                root,
                target != null ? target.GetInstanceID() : 0,
                target != null ? target.name : string.Empty,
                handSide,
                useUndo);
        }

        static Component EnsureMarkerData(
            GameObject root,
            int targetId,
            string targetName,
            string handSide,
            bool useUndo)
        {
            var type = RequireType(MarkerTypeName);
            RemoveLegacyComponent<HandGhostPreviewMarker>(root);
            var component = root.GetComponent(type)
                ?? (useUndo ? Undo.AddComponent(root, type) : root.AddComponent(type));
            var serialized = new SerializedObject(component);
            serialized.FindProperty("m_TargetGrabObjectInstanceId").intValue = targetId;
            serialized.FindProperty("m_TargetGrabObjectName").stringValue = targetName ?? string.Empty;
            serialized.FindProperty("m_HandSide").stringValue = handSide ?? string.Empty;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(component);
            return component;
        }

        internal static IEnumerable<Component> GetMarkersInChildren(GameObject root)
        {
            if (root == null)
                return Enumerable.Empty<Component>();
            var markerType = GetType(MarkerTypeName);
            if (markerType == null)
                return root.GetComponentsInChildren<HandGhostPreviewMarker>(true).Cast<Component>();
            return root.GetComponentsInChildren(markerType, true).Cast<Component>();
        }

        internal static bool TryReadMarker(
            Component marker,
            out int targetId,
            out string handSide)
        {
            targetId = 0;
            handSide = string.Empty;
            if (marker == null)
                return false;
            if (marker is HandGhostPreviewMarker legacy)
            {
                targetId = legacy.TargetGrabObjectInstanceId;
                handSide = legacy.HandSide;
                return true;
            }
            if (marker.GetType().FullName != MarkerTypeName)
                return false;
            var serialized = new SerializedObject(marker);
            targetId = serialized.FindProperty("m_TargetGrabObjectInstanceId")?.intValue ?? 0;
            handSide = serialized.FindProperty("m_HandSide")?.stringValue ?? string.Empty;
            return true;
        }

        internal static bool IsStandaloneGhostComponent(Component component)
        {
            var name = component?.GetType().FullName;
            return name == DisplayTypeName || name == MarkerTypeName;
        }

        internal static Component FindMatchingAttachment(
            GameObject anchor,
            string targetName,
            string[] targetPath,
            HandSide handSide)
        {
            var type = RequireType(AttachmentTypeName);
            foreach (var component in anchor.GetComponents(type))
            {
                var method = type.GetMethod("Matches", BindingFlags.Instance | BindingFlags.Public);
                if (method != null && (bool)method.Invoke(component, new object[] { targetName, targetPath, (int)handSide }))
                    return component;
            }
            return null;
        }

        internal static Component EnsureAttachment(GameObject anchor, bool useUndo)
        {
            var type = RequireType(AttachmentTypeName);
            return useUndo ? Undo.AddComponent(anchor, type) : anchor.AddComponent(type);
        }

        internal static void ConfigureAttachment(
            Component component,
            string targetName,
            string[] targetPath,
            HandSide handSide,
            GameObject prefab,
            bool visible,
            Color color)
        {
            var method = component.GetType().GetMethod("Configure", BindingFlags.Instance | BindingFlags.Public);
            if (method == null)
                throw new MissingMethodException(component.GetType().FullName, "Configure");
            method.Invoke(component, new object[] { targetName, targetPath, (int)handSide, prefab, visible, color });
            EditorUtility.SetDirty(component);
        }

        static void ConfigureDisplay(Component component, bool visible, Color color)
        {
            var method = component.GetType().GetMethod("Configure", BindingFlags.Instance | BindingFlags.Public);
            if (method == null)
                throw new MissingMethodException(component.GetType().FullName, "Configure");
            method.Invoke(component, new object[] { visible, color });
            EditorUtility.SetDirty(component);
        }

        static void RemoveLegacyComponent<T>(GameObject root) where T : Component
        {
            var legacy = root.GetComponent<T>();
            if (legacy != null)
                UnityEngine.Object.DestroyImmediate(legacy, true);
        }

        static void MigrateExistingOutputs()
        {
            var localShader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            MigrateMaterialShader(HandGhostMaterialUtility.GhostMaterialAssetPath, localShader);
            MigrateMaterialShader(ObjectGhostMaterialUtility.MaterialAssetPath, localShader);

            var changedScenes = new HashSet<UnityEngine.SceneManagement.Scene>();
            foreach (var settings in UnityEngine.Object.FindObjectsByType<GhostDisplaySettings>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (settings == null || !settings.gameObject.scene.IsValid()) continue;
                var root = settings.gameObject;
                var visible = settings.GhostVisible;
                var color = settings.GhostColor;
                EnsureDisplaySettings(root, visible, color, false);
                changedScenes.Add(root.scene);
            }

            foreach (var marker in UnityEngine.Object.FindObjectsByType<HandGhostPreviewMarker>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (marker == null || !marker.gameObject.scene.IsValid()) continue;
                var root = marker.gameObject;
                EnsureMarkerData(
                    root,
                    marker.TargetGrabObjectInstanceId,
                    marker.TargetGrabObjectName,
                    marker.HandSide,
                    false);
                changedScenes.Add(root.scene);
            }

            foreach (var legacy in UnityEngine.Object.FindObjectsByType<RuntimeHandGhostAttachment>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (legacy == null || !legacy.gameObject.scene.IsValid()) continue;
                var root = legacy.gameObject;
                var local = FindMatchingAttachment(
                    root, legacy.TargetName, legacy.TargetRelativeNamePath, legacy.HandSide)
                    ?? EnsureAttachment(root, false);
                ConfigureAttachment(
                    local,
                    legacy.TargetName,
                    legacy.TargetRelativeNamePath,
                    legacy.HandSide,
                    legacy.HandGhostPrefab,
                    legacy.GhostVisible,
                    legacy.GhostColor);
                UnityEngine.Object.DestroyImmediate(legacy, true);
                changedScenes.Add(root.scene);
            }

            foreach (var scene in changedScenes)
                if (scene.IsValid() && scene.isLoaded) EditorSceneManager.MarkSceneDirty(scene);

            if (!AssetDatabase.IsValidFolder("Assets/VRHandPoseToolOutput")) return;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/VRHandPoseToolOutput" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var root = PrefabUtility.LoadPrefabContents(path);
                var changed = false;
                try
                {
                    foreach (var settings in root.GetComponentsInChildren<GhostDisplaySettings>(true))
                    {
                        var owner = settings.gameObject;
                        EnsureDisplaySettings(owner, settings.GhostVisible, settings.GhostColor, false);
                        changed = true;
                    }
                    foreach (var marker in root.GetComponentsInChildren<HandGhostPreviewMarker>(true))
                    {
                        var owner = marker.gameObject;
                        EnsureMarkerData(
                            owner,
                            marker.TargetGrabObjectInstanceId,
                            marker.TargetGrabObjectName,
                            marker.HandSide,
                            false);
                        changed = true;
                    }
                    if (changed) PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }
            }
            AssetDatabase.SaveAssets();
        }

        static void MigrateMaterialShader(string materialPath, Shader localShader)
        {
            if (localShader == null) return;
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null || material.shader == localShader) return;
            material.shader = localShader;
            EditorUtility.SetDirty(material);
        }

        static Type RequireType(string fullName)
        {
            var type = GetType(fullName);
            if (type == null)
                throw new InvalidOperationException(
                    "독립 Ghost 지원 스크립트가 아직 컴파일되지 않았습니다: " + fullName);
            return type;
        }

        static Type GetType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, false);
                if (type != null)
                    return type;
            }
            return null;
        }

        static bool CopyTemplate(string templateName, string destinationAssetPath)
        {
            var package = PackageInfo.FindForAssembly(typeof(StandaloneGhostSupportUtility).Assembly);
            if (package == null || string.IsNullOrWhiteSpace(package.resolvedPath))
                return false;
            var sourcePath = Path.Combine(package.resolvedPath, TemplateFolder, templateName);
            if (!File.Exists(sourcePath))
                return false;
            var expected = File.ReadAllText(sourcePath).Replace("\r\n", "\n");
            var absoluteDestination = Path.GetFullPath(destinationAssetPath);
            if (File.Exists(absoluteDestination)
                && File.ReadAllText(absoluteDestination).Replace("\r\n", "\n") == expected)
                return false;
            Directory.CreateDirectory(Path.GetDirectoryName(absoluteDestination));
            File.WriteAllText(absoluteDestination, expected);
            return true;
        }
    }
}
