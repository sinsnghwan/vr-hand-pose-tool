using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    public enum SceneObjectLocatorRole
    {
        PlaybackHandRoot = 0,
        VisualOffset = 1,
        GrabTarget = 2,
        SceneHandRoot = 3,
        RuntimeGhostAnchor = 4,
    }

    /// <summary>
    /// Scene 오브젝트를 Play Mode 종료 후에도 안정적으로 복원하기 위한 Locator.
    /// Scene 손과 Runtime Ghost Anchor는 Play 중 지정할 수 있으며,
    /// 이때도 런타임 GlobalObjectId만 믿지 않고 저장 Scene과 Hierarchy 경로를 함께 기록합니다.
    /// </summary>
    [InitializeOnLoad]
    public static class HandSceneObjectLocator
    {
        const string StoredJsonKeyPrefix = "VRHandPoseTool.SceneObjectLocator.";
        const string InvalidGoid = "GlobalObjectId_V1-0-00000000000000000000000000000000-0-0";

        [Serializable]
        public sealed class SceneObjectLocatorData
        {
            public string scenePath;
            public string sceneGuid;
            public string editModeGlobalObjectId;
            public int[] siblingIndexPath;
            public string[] transformNamePath;
            public string prefabSourceGuid;
            public int handSide;
            public int targetRole;
            public bool hasSkinnedMeshRenderer;
            public bool skeletonValid;
            public string xrOriginHintName;
            public string controllerHierarchyHint;
            public string capturedAtUtc;
            public bool isValid;
        }

        public struct ResolveResult
        {
            public bool success;
            public Transform transform;
            public string message;
            public string resolveMethod;
            public bool sceneOpenedAdditively;
        }

        static HandSceneObjectLocator()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            // ExitingEditMode: 진입 직전 Edit Mode Locator를 한 번 더 확정할 수 있도록
            // 윈도우 측 Capture 훅이 주 경로입니다. 여기서는 상태만 유지합니다.
            if (state == PlayModeStateChange.ExitingEditMode)
                return;
        }

        public static bool TryCapture(
            Transform target,
            HandSide handSide,
            SceneObjectLocatorRole role,
            out SceneObjectLocatorData data,
            out string errorMessage)
        {
            data = null;
            errorMessage = null;

            var supportsPlayModeAssignment = role == SceneObjectLocatorRole.SceneHandRoot
                || role == SceneObjectLocatorRole.RuntimeGhostAnchor;
            if ((Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                && !supportsPlayModeAssignment)
            {
                errorMessage = "Locator는 Edit Mode에서만 캡처할 수 있습니다.";
                return false;
            }

            if (target == null)
            {
                errorMessage = "Locator 대상 Transform이 null입니다.";
                return false;
            }

            var scene = target.gameObject.scene;
            if (!scene.IsValid())
            {
                errorMessage = "Locator 대상이 유효한 Scene에 속하지 않습니다.";
                return false;
            }

            var scenePath = scene.path;
            if (string.IsNullOrWhiteSpace(scenePath))
            {
                errorMessage =
                    "저장되지 않은 Scene(Untitled)에서는 Locator를 캡처할 수 없습니다. Scene을 저장하세요.";
                return false;
            }

            if (!TryBuildHierarchyPaths(target, out var siblingPath, out var namePath, out var pathError))
            {
                errorMessage = pathError;
                return false;
            }

            string goid = string.Empty;
            TryGetEditModeGlobalObjectId(target.gameObject, out goid, out _);

            string prefabGuid = string.Empty;
            if (PrefabUtility.IsPartOfPrefabInstance(target.gameObject))
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(target.gameObject);
                if (source != null)
                {
                    var prefabPath = AssetDatabase.GetAssetPath(source);
                    if (!string.IsNullOrEmpty(prefabPath))
                        prefabGuid = AssetDatabase.AssetPathToGUID(prefabPath);
                }
            }

            var skeletonValid = false;
            var hasSmr = false;
            if (role == SceneObjectLocatorRole.PlaybackHandRoot)
            {
                var validation = HandSkeletonCatalog.Validate(target, handSide);
                skeletonValid = validation.isValid;
                hasSmr = target.GetComponentInChildren<SkinnedMeshRenderer>(true) != null;
            }
            else if (role == SceneObjectLocatorRole.SceneHandRoot)
            {
                var rig = HandSkinnedRigPoseCapture.Capture(target);
                skeletonValid = rig.success;
                hasSmr = target.GetComponentInChildren<SkinnedMeshRenderer>(true) != null;
            }
            else if (role == SceneObjectLocatorRole.VisualOffset)
            {
                hasSmr = false;
                skeletonValid = true;
            }
            else if (role == SceneObjectLocatorRole.GrabTarget)
            {
                hasSmr = false;
                skeletonValid = target.GetComponent<XRGrabInteractable>() != null;
            }
            else if (role == SceneObjectLocatorRole.RuntimeGhostAnchor)
            {
                hasSmr = false;
                skeletonValid = true;
            }

            FindHierarchyHints(target, out var xrOriginHint, out var controllerHint);

            data = new SceneObjectLocatorData
            {
                scenePath = scenePath,
                sceneGuid = AssetDatabase.AssetPathToGUID(scenePath),
                editModeGlobalObjectId = goid ?? string.Empty,
                siblingIndexPath = siblingPath,
                transformNamePath = namePath,
                prefabSourceGuid = prefabGuid ?? string.Empty,
                handSide = (int)handSide,
                targetRole = (int)role,
                hasSkinnedMeshRenderer = hasSmr,
                skeletonValid = skeletonValid,
                xrOriginHintName = xrOriginHint ?? string.Empty,
                controllerHierarchyHint = controllerHint ?? string.Empty,
                capturedAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                isValid = true,
            };

            return true;
        }

        public static bool CaptureAndStore(
            Transform target,
            HandSide handSide,
            SceneObjectLocatorRole role,
            out SceneObjectLocatorData data,
            out string errorMessage)
        {
            if (!TryCapture(target, handSide, role, out data, out errorMessage))
                return false;

            Store(handSide, role, data);
            return true;
        }

        public static void Store(HandSide handSide, SceneObjectLocatorRole role, SceneObjectLocatorData data)
        {
            if (data == null)
                return;
            SessionState.SetString(StoredKey(handSide, role), JsonUtility.ToJson(data));
        }

        public static bool TryGetStored(
            HandSide handSide,
            SceneObjectLocatorRole role,
            out SceneObjectLocatorData data)
        {
            data = null;
            var json = SessionState.GetString(StoredKey(handSide, role), string.Empty);
            if (string.IsNullOrWhiteSpace(json))
                return false;

            try
            {
                data = JsonUtility.FromJson<SceneObjectLocatorData>(json);
                return data != null && data.isValid && data.handSide == (int)handSide;
            }
            catch
            {
                data = null;
                return false;
            }
        }

        public static void ClearStored(HandSide handSide, SceneObjectLocatorRole role)
        {
            SessionState.EraseString(StoredKey(handSide, role));
        }

        public static void ClearAllStored(HandSide handSide)
        {
            ClearStored(handSide, SceneObjectLocatorRole.PlaybackHandRoot);
            ClearStored(handSide, SceneObjectLocatorRole.VisualOffset);
            ClearStored(handSide, SceneObjectLocatorRole.GrabTarget);
            ClearStored(handSide, SceneObjectLocatorRole.SceneHandRoot);
            ClearStored(handSide, SceneObjectLocatorRole.RuntimeGhostAnchor);
        }

        public static ResolveResult Resolve(
            SceneObjectLocatorData locator,
            HandSide expectedHandSide,
            SceneObjectLocatorRole expectedRole,
            bool allowPlaybackFinderFallback,
            bool allowOpenSceneAdditively = false)
        {
            var result = new ResolveResult();

            if (locator == null || !locator.isValid)
            {
                result.message = "Locator 데이터가 비어 있거나 유효하지 않습니다.";
                return result;
            }

            if ((HandSide)locator.handSide != expectedHandSide)
            {
                result.message =
                    $"Locator handSide={((HandSide)locator.handSide)}가 기대값={expectedHandSide}과 다릅니다.";
                return result;
            }

            if ((SceneObjectLocatorRole)locator.targetRole != expectedRole)
            {
                result.message =
                    $"Locator role={((SceneObjectLocatorRole)locator.targetRole)}가 기대값={expectedRole}과 다릅니다.";
                return result;
            }

            if (!TryFindOrOpenScene(
                    locator.scenePath,
                    locator.sceneGuid,
                    allowOpenSceneAdditively,
                    out var locatorScene,
                    out var sceneOpenedAdditively,
                    out var sceneError))
            {
                result.message = sceneError;
                return result;
            }

            result.sceneOpenedAdditively = sceneOpenedAdditively;

            // 1) Edit Mode GlobalObjectId
            if (!string.IsNullOrWhiteSpace(locator.editModeGlobalObjectId)
                && GlobalObjectId.TryParse(locator.editModeGlobalObjectId, out var goid))
            {
                var resolved = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(goid);
                var go = ResolveGameObject(resolved);
                if (go != null
                    && go.scene == locatorScene
                    && TryValidateResolved(go.transform, locator, expectedHandSide, expectedRole, out _))
                {
                    result.success = true;
                    result.transform = go.transform;
                    result.resolveMethod = "EditModeGlobalObjectId";
                    result.message = BuildResolvedMessage(
                        "Edit Mode GlobalObjectId로 복원했습니다.",
                        sceneOpenedAdditively);
                    return result;
                }
            }

            // 2) Scene Root + sibling index (+ name verification)
            string validateError = string.Empty;
            var siblingResolved = TryResolveBySiblingPath(
                locatorScene,
                locator,
                out var byPath,
                out var pathMessage);
            var siblingValidated = false;
            if (siblingResolved)
                siblingValidated = TryValidateResolved(byPath, locator, expectedHandSide, expectedRole, out validateError);

            if (siblingResolved && siblingValidated)
            {
                result.success = true;
                result.transform = byPath;
                result.resolveMethod = "SiblingIndexPath";
                result.message = BuildResolvedMessage(
                    "Sibling index 경로로 복원했습니다.",
                    sceneOpenedAdditively);
                return result;
            }

            if (byPath != null && !string.IsNullOrEmpty(validateError))
            {
                // continue to fallback
            }

            // 3) Playback finder fallback (exactly one candidate)
            if (allowPlaybackFinderFallback && expectedRole == SceneObjectLocatorRole.PlaybackHandRoot)
            {
                var find = HandPlaybackHandFinder.FindPlaybackHandInScene(
                    expectedHandSide,
                    locatorScene);
                if (find.success && find.handRoot != null && find.candidates != null && find.candidates.Count == 1)
                {
                    if (find.handRoot.gameObject.scene == locatorScene
                        && TryValidateResolved(
                            find.handRoot, locator, expectedHandSide, expectedRole, out _))
                    {
                        result.success = true;
                        result.transform = find.handRoot;
                        result.resolveMethod = "PlaybackHandFinderUnique";
                        result.message = BuildResolvedMessage(
                            "Playback Hand Finder 유일 후보로 복원했습니다.",
                            sceneOpenedAdditively);
                        return result;
                    }
                }

                if (find.candidates != null && find.candidates.Count > 1)
                {
                    result.message =
                        $"Scene 대상 복원 실패: Playback Hand 후보가 {find.candidates.Count}개라 임의 적용하지 않습니다. " +
                        (pathMessage ?? string.Empty);
                    return result;
                }
            }

            result.message =
                "Scene 대상 복원 실패 · Edit Mode에서 다시 적용할 수 있습니다." +
                (string.IsNullOrEmpty(pathMessage) ? string.Empty : "\n" + pathMessage);
            return result;
        }

        static string BuildResolvedMessage(string message, bool sceneOpenedAdditively)
        {
            return sceneOpenedAdditively
                ? "저장된 Scene을 Additive로 자동 로드했습니다. " + message
                : message;
        }

        /// <summary>
        /// 저장된 Scene이 이미 열려 있으면 그대로 사용하고, 명시적으로 허용된 Edit Mode 작업에서는
        /// Scene Asset을 Additive로 연 뒤 기존 활성 Scene을 유지합니다.
        /// </summary>
        internal static bool TryFindOrOpenScene(
            string scenePath,
            string sceneGuid,
            bool allowOpenSceneAdditively,
            out Scene scene,
            out bool openedAdditively,
            out string errorMessage)
        {
            openedAdditively = false;
            if (TryFindLoadedScene(scenePath, sceneGuid, out scene, out errorMessage))
                return true;

            if (!allowOpenSceneAdditively)
                return false;

            if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                errorMessage =
                    "Play Mode 전환 중에는 저장된 Scene을 자동으로 열 수 없습니다. Edit Mode에서 다시 시도하세요.";
                return false;
            }

            if (PrefabStageUtility.GetCurrentPrefabStage() != null)
            {
                errorMessage =
                    "Prefab Stage에서는 저장된 Scene을 자동으로 열지 않습니다. Prefab Stage를 닫고 다시 시도하세요.";
                return false;
            }

            var assetPath = ResolveSceneAssetPath(scenePath, sceneGuid);
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                errorMessage =
                    "Locator에 기록된 Scene Asset을 찾을 수 없습니다. Scene이 이동되거나 삭제되었는지 확인하세요.";
                return false;
            }

            var previousActiveScene = SceneManager.GetActiveScene();
            try
            {
                scene = EditorSceneManager.OpenScene(assetPath, OpenSceneMode.Additive);
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    errorMessage = $"저장된 Scene을 Additive로 열지 못했습니다: {assetPath}";
                    return false;
                }

                openedAdditively = true;
                errorMessage = null;
                return true;
            }
            catch (Exception ex)
            {
                scene = default;
                errorMessage =
                    $"저장된 Scene을 Additive로 여는 중 오류가 발생했습니다: {assetPath}\n{ex.Message}";
                return false;
            }
            finally
            {
                if (previousActiveScene.IsValid()
                    && previousActiveScene.isLoaded
                    && SceneManager.GetActiveScene() != previousActiveScene)
                {
                    SceneManager.SetActiveScene(previousActiveScene);
                }
            }
        }

        static string ResolveSceneAssetPath(string scenePath, string sceneGuid)
        {
            if (!string.IsNullOrWhiteSpace(scenePath)
                && AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null)
            {
                return scenePath;
            }

            if (string.IsNullOrWhiteSpace(sceneGuid))
                return string.Empty;

            var guidPath = AssetDatabase.GUIDToAssetPath(sceneGuid);
            return !string.IsNullOrWhiteSpace(guidPath)
                   && AssetDatabase.LoadAssetAtPath<SceneAsset>(guidPath) != null
                ? guidPath
                : string.Empty;
        }

        /// <summary>
        /// 활성 Scene 여부와 무관하게 현재 로드된 Scene 중 저장 경로 또는 GUID가 일치하는
        /// Scene을 찾습니다. Additive Scene 구성에서도 Locator가 기록한 원래 Scene만 사용합니다.
        /// </summary>
        internal static bool TryFindLoadedScene(
            string scenePath,
            string sceneGuid,
            out Scene scene,
            out string errorMessage)
        {
            scene = default;
            errorMessage = null;
            if (string.IsNullOrWhiteSpace(scenePath)
                && string.IsNullOrWhiteSpace(sceneGuid))
            {
                errorMessage = "Locator에 Scene 경로와 GUID가 모두 없습니다.";
                return false;
            }

            var matches = new List<Scene>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var candidate = SceneManager.GetSceneAt(i);
                if (!candidate.IsValid() || !candidate.isLoaded)
                    continue;

                var pathMatches = !string.IsNullOrWhiteSpace(scenePath)
                    && string.Equals(
                        candidate.path,
                        scenePath,
                        StringComparison.OrdinalIgnoreCase);
                var guidMatches = false;
                if (!pathMatches
                    && !string.IsNullOrWhiteSpace(sceneGuid)
                    && !string.IsNullOrWhiteSpace(candidate.path))
                {
                    var candidateGuid = AssetDatabase.AssetPathToGUID(candidate.path);
                    guidMatches = string.Equals(
                        candidateGuid,
                        sceneGuid,
                        StringComparison.OrdinalIgnoreCase);
                }

                if (pathMatches || guidMatches)
                    matches.Add(candidate);
            }

            if (matches.Count == 1)
            {
                scene = matches[0];
                return true;
            }

            if (matches.Count > 1)
            {
                errorMessage =
                    "Locator Scene과 일치하는 로드된 Scene이 여러 개라 안전하게 선택할 수 없습니다.";
                return false;
            }

            errorMessage =
                $"Locator Scene이 현재 로드되어 있지 않습니다: {scenePath}. " +
                "해당 Scene을 Additive 또는 Single 모드로 연 뒤 다시 시도하세요.";
            return false;
        }

        public static bool TryValidateResolved(
            Transform resolved,
            SceneObjectLocatorData locator,
            HandSide expectedHandSide,
            SceneObjectLocatorRole expectedRole,
            out string errorMessage)
        {
            errorMessage = null;
            if (resolved == null)
            {
                errorMessage = "복원된 Transform이 null입니다.";
                return false;
            }

            if ((HandSide)locator.handSide != expectedHandSide)
            {
                errorMessage = "HandSide 불일치";
                return false;
            }

            if (!string.IsNullOrEmpty(locator.prefabSourceGuid)
                && PrefabUtility.IsPartOfPrefabInstance(resolved.gameObject))
            {
                var source = PrefabUtility.GetCorrespondingObjectFromSource(resolved.gameObject);
                if (source != null)
                {
                    var path = AssetDatabase.GetAssetPath(source);
                    var guid = string.IsNullOrEmpty(path) ? string.Empty : AssetDatabase.AssetPathToGUID(path);
                    if (!string.Equals(guid, locator.prefabSourceGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        errorMessage = "Prefab source GUID가 Locator와 일치하지 않습니다.";
                        return false;
                    }
                }
            }
            else if (!string.IsNullOrEmpty(locator.prefabSourceGuid)
                     && !PrefabUtility.IsPartOfPrefabInstance(resolved.gameObject))
            {
                // Prefab이었던 대상이 일반 오브젝트가 된 경우 — 거부하지 않고 구조 검증으로 진행
            }

            if (expectedRole == SceneObjectLocatorRole.PlaybackHandRoot)
            {
                var validation = HandSkeletonCatalog.Validate(resolved, expectedHandSide);
                if (!validation.isValid)
                {
                    errorMessage = "HandSkeletonCatalog 검증 실패";
                    return false;
                }

                if (resolved.GetComponentInChildren<SkinnedMeshRenderer>(true) == null)
                {
                    errorMessage = "SkinnedMeshRenderer가 없습니다.";
                    return false;
                }

                if (!HandSideUtility.MatchesHandSide(resolved, expectedHandSide)
                    && HandSideUtility.ContainsOppositeHandBonePrefix(resolved.name, expectedHandSide))
                {
                    errorMessage = "반대 손 Root로 보입니다.";
                    return false;
                }
            }
            else if (expectedRole == SceneObjectLocatorRole.SceneHandRoot)
            {
                var rig = HandSkinnedRigPoseCapture.Capture(resolved);
                if (!rig.success)
                {
                    errorMessage = "Scene 손 Skinned Rig 검증 실패: " + rig.message;
                    return false;
                }

                if (resolved.GetComponentInChildren<SkinnedMeshRenderer>(true) == null)
                {
                    errorMessage = "SkinnedMeshRenderer가 없습니다.";
                    return false;
                }
            }
            else if (expectedRole == SceneObjectLocatorRole.VisualOffset)
            {
                var expectedName = "VRHandPoseTool_VisualOffset_"
                    + (expectedHandSide == HandSide.Left ? "Left" : "Right");
                if (!string.Equals(resolved.name, expectedName, StringComparison.Ordinal))
                {
                    errorMessage = $"Visual Offset 이름 불일치 (기대: {expectedName})";
                    return false;
                }
            }
            else if (expectedRole == SceneObjectLocatorRole.GrabTarget)
            {
                if (resolved.GetComponent<XRGrabInteractable>() == null)
                {
                    errorMessage = "XRGrabInteractable이 없는 오브젝트입니다.";
                    return false;
                }

                if (locator.transformNamePath != null
                    && locator.transformNamePath.Length > 0
                    && !string.Equals(
                        resolved.name,
                        locator.transformNamePath[locator.transformNamePath.Length - 1],
                        StringComparison.Ordinal))
                {
                    errorMessage = "Target 이름이 Locator와 일치하지 않습니다.";
                    return false;
                }
            }
            else if (expectedRole == SceneObjectLocatorRole.RuntimeGhostAnchor)
            {
                if (locator.transformNamePath != null
                    && locator.transformNamePath.Length > 0
                    && !string.Equals(
                        resolved.name,
                        locator.transformNamePath[locator.transformNamePath.Length - 1],
                        StringComparison.Ordinal))
                {
                    errorMessage = "Runtime Ghost Anchor 이름이 Locator와 일치하지 않습니다.";
                    return false;
                }
            }

            return true;
        }

        public static bool TryBuildHierarchyPaths(
            Transform target,
            out int[] siblingIndexPath,
            out string[] transformNamePath,
            out string errorMessage)
        {
            siblingIndexPath = null;
            transformNamePath = null;
            errorMessage = null;

            if (target == null)
            {
                errorMessage = "대상이 null입니다.";
                return false;
            }

            var indices = new List<int>();
            var names = new List<string>();
            var current = target;

            while (current != null)
            {
                names.Insert(0, current.name);

                if (current.parent == null)
                {
                    var scene = current.gameObject.scene;
                    if (!scene.IsValid())
                    {
                        errorMessage = "Scene Root를 확인할 수 없습니다.";
                        return false;
                    }

                    var roots = scene.GetRootGameObjects();
                    var rootIndex = -1;
                    for (var i = 0; i < roots.Length; i++)
                    {
                        if (roots[i] != null && roots[i].transform == current)
                        {
                            rootIndex = i;
                            break;
                        }
                    }

                    if (rootIndex < 0)
                    {
                        errorMessage = "Scene Root 목록에서 대상을 찾지 못했습니다.";
                        return false;
                    }

                    indices.Insert(0, rootIndex);
                    break;
                }

                indices.Insert(0, current.GetSiblingIndex());
                current = current.parent;
            }

            siblingIndexPath = indices.ToArray();
            transformNamePath = names.ToArray();
            return true;
        }

        public static bool TryResolveBySiblingPath(
            Scene scene,
            SceneObjectLocatorData locator,
            out Transform resolved,
            out string message)
        {
            resolved = null;
            message = null;

            if (locator?.siblingIndexPath == null || locator.siblingIndexPath.Length == 0)
            {
                message = "sibling index 경로가 비어 있습니다.";
                return false;
            }

            var roots = scene.GetRootGameObjects();
            var rootIndex = locator.siblingIndexPath[0];
            if (rootIndex < 0 || rootIndex >= roots.Length)
            {
                message = $"Scene Root index {rootIndex}가 범위를 벗어났습니다.";
                return false;
            }

            var current = roots[rootIndex].transform;
            if (locator.transformNamePath != null
                && locator.transformNamePath.Length > 0
                && !string.Equals(current.name, locator.transformNamePath[0], StringComparison.Ordinal))
            {
                message =
                    $"Root 이름 불일치 (기대: {locator.transformNamePath[0]}, 실제: {current.name}). " +
                    "이름만으로 대체 탐색하지 않습니다.";
                return false;
            }

            for (var i = 1; i < locator.siblingIndexPath.Length; i++)
            {
                var childIndex = locator.siblingIndexPath[i];
                if (childIndex < 0 || childIndex >= current.childCount)
                {
                    message = $"경로 depth {i}에서 sibling index {childIndex}가 범위를 벗어났습니다.";
                    return false;
                }

                current = current.GetChild(childIndex);
                if (locator.transformNamePath != null
                    && i < locator.transformNamePath.Length
                    && !string.Equals(current.name, locator.transformNamePath[i], StringComparison.Ordinal))
                {
                    message =
                        $"경로 depth {i} 이름 불일치 (기대: {locator.transformNamePath[i]}, 실제: {current.name}).";
                    return false;
                }
            }

            resolved = current;
            message = "Sibling index 경로 해석 성공";
            return true;
        }

        static void FindHierarchyHints(Transform target, out string xrOriginHint, out string controllerHint)
        {
            xrOriginHint = string.Empty;
            controllerHint = string.Empty;
            var current = target;
            while (current != null)
            {
                if (string.IsNullOrEmpty(xrOriginHint)
                    && current.name.IndexOf("XR Origin", StringComparison.OrdinalIgnoreCase) >= 0)
                    xrOriginHint = current.name;

                if (string.IsNullOrEmpty(controllerHint)
                    && (current.name.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0
                        || current.name.IndexOf("LeftHand", StringComparison.OrdinalIgnoreCase) >= 0
                        || current.name.IndexOf("RightHand", StringComparison.OrdinalIgnoreCase) >= 0))
                    controllerHint = current.name;

                current = current.parent;
            }
        }

        static bool TryGetEditModeGlobalObjectId(
            UnityEngine.Object target,
            out string globalObjectIdString,
            out string errorMessage)
        {
            globalObjectIdString = null;
            errorMessage = null;
            if (target == null)
            {
                errorMessage = "null";
                return false;
            }

            try
            {
                var goid = GlobalObjectId.GetGlobalObjectIdSlow(target);
                globalObjectIdString = goid.ToString();
                if (string.IsNullOrWhiteSpace(globalObjectIdString)
                    || globalObjectIdString == InvalidGoid)
                {
                    errorMessage = "invalid goid";
                    globalObjectIdString = string.Empty;
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }

        static GameObject ResolveGameObject(UnityEngine.Object resolvedObject)
        {
            if (resolvedObject == null) return null;
            if (resolvedObject is GameObject go) return go;
            if (resolvedObject is Component c) return c.gameObject;
            return null;
        }

        static string StoredKey(HandSide handSide, SceneObjectLocatorRole role) =>
            StoredJsonKeyPrefix + handSide + "." + role;

        /// <summary>테스트용: Locator JSON 직렬화 왕복.</summary>
        public static string ToJson(SceneObjectLocatorData data) => JsonUtility.ToJson(data);

        public static SceneObjectLocatorData FromJson(string json) =>
            string.IsNullOrWhiteSpace(json) ? null : JsonUtility.FromJson<SceneObjectLocatorData>(json);

        public static string Describe(SceneObjectLocatorData data)
        {
            if (data == null) return "(null)";
            var sb = new StringBuilder();
            sb.Append("role=").Append((SceneObjectLocatorRole)data.targetRole);
            sb.Append(" side=").Append((HandSide)data.handSide);
            sb.Append(" scene=").Append(data.scenePath);
            if (data.siblingIndexPath != null)
                sb.Append(" path=[").Append(string.Join(",", data.siblingIndexPath)).Append(']');
            return sb.ToString();
        }
    }
}
