using System;
using UnityEditor;
using UnityEngine;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// HandGrabPoseRecord ScriptableObject를 Project Asset으로 저장합니다.
    /// </summary>
    public static class HandGrabPoseRecordFactory
    {
        public const string OutputFolder = "Assets/VRHandPoseToolOutput/GrabPoses";

        public struct SaveResult
        {
            public bool success;
            public string message;
            public string assetPath;
            public HandGrabPoseRecord asset;
            public bool pendingApplyRegistered;
            public string pendingApplyMessage;
        }

        public struct SaveOptions
        {
            public GameObject pendingApplyTarget;
            public HandSide pendingApplyHandSide;
            public bool registerPendingApply;
            public string pendingGhostSourceLocatorJson;
            public GameObject pendingObjectGhostAnchor;
            public string pendingObjectGhostAnchorLocatorJson;
        }

        public static string BuildDefaultFileName(string targetObjectName, HandSide handSide)
        {
            var sanitizedTarget = HandPoseAssetFactory.SanitizeFileName(
                string.IsNullOrWhiteSpace(targetObjectName) ? "Target" : targetObjectName.Trim());
            var sideLabel = HandSideUtility.GetHandSideLabelForMarker(handSide);
            return $"{sanitizedTarget}_{sideLabel}_GrabPose";
        }

        public static SaveResult SaveRecord(
            HandGrabPoseRecord record,
            string fileNameBase,
            SaveOptions? options = null)
        {
            var saveResult = new SaveResult();

            if (record == null)
            {
                saveResult.message = "저장할 HandGrabPoseRecord가 null입니다.";
                return saveResult;
            }

            if (!record.HasBoneData)
            {
                saveResult.message = "Bone 데이터가 없어 Record를 저장할 수 없습니다.";
                return saveResult;
            }

            if (string.IsNullOrWhiteSpace(fileNameBase))
            {
                saveResult.message = "파일 이름이 비어 있습니다.";
                return saveResult;
            }

            EnsureOutputFolderExists();

            var sanitizedName = HandPoseAssetFactory.SanitizeFileName(fileNameBase.Trim());
            var basePath = $"{OutputFolder}/{sanitizedName}.asset";
            var assetPath = basePath;

            try
            {
                var existingRecord = AssetDatabase.LoadAssetAtPath<HandGrabPoseRecord>(basePath);
                var updatedExisting = false;

                if (existingRecord != null)
                {
                    var canSafelyUpdate = !options.HasValue
                        || options.Value.pendingApplyTarget == null;
                    if (!canSafelyUpdate
                        && HandGrabPoseRecordMatcher.TryBuildTargetIdentity(
                            options.Value.pendingApplyTarget,
                            out var targetIdentity,
                            out _))
                    {
                        var match = HandGrabPoseRecordMatcher.Match(
                            existingRecord,
                            options.Value.pendingApplyHandSide,
                            targetIdentity);
                        canSafelyUpdate = match == HandGrabPoseRecordMatcher.MatchKind.ExactGlobalObjectId
                            || match == HandGrabPoseRecordMatcher.MatchKind.ExactHierarchyLocator;
                    }

                    updatedExisting = canSafelyUpdate;
                    if (!updatedExisting)
                    {
                        var priorExact = options.HasValue
                            && options.Value.pendingApplyTarget != null
                                ? HandGrabPoseRecordMatcher.FindForTarget(
                                    options.Value.pendingApplyTarget,
                                    options.Value.pendingApplyHandSide).record
                                : null;
                        if (priorExact != null)
                        {
                            existingRecord = priorExact;
                            assetPath = AssetDatabase.GetAssetPath(priorExact);
                            updatedExisting = !string.IsNullOrEmpty(assetPath);
                        }

                        if (!updatedExisting)
                            assetPath = AssetDatabase.GenerateUniqueAssetPath(basePath);
                    }
                }

                if (updatedExisting)
                {
                    // 동일 Target + HandSide 재캡처는 새 " 1", " 2" Asset을 만들지 않습니다.
                    // 기존 Asset의 GUID를 유지한 채 내용만 갱신하여 Binding 참조도 안정적으로 보존합니다.
                    EditorUtility.CopySerialized(record, existingRecord);
                    EditorUtility.SetDirty(existingRecord);
                    UnityEngine.Object.DestroyImmediate(record);
                }
                else
                {
                    // 같은 경로를 다른 Asset 타입이 점유한 예외 상황에서만 안전한 고유 경로를 사용합니다.
                    if (string.Equals(assetPath, basePath, StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(basePath)))
                        assetPath = AssetDatabase.GenerateUniqueAssetPath(basePath);

                    AssetDatabase.CreateAsset(record, assetPath);
                    EditorUtility.SetDirty(record);
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();

                var savedAsset = AssetDatabase.LoadAssetAtPath<HandGrabPoseRecord>(assetPath);
                if (savedAsset == null)
                {
                    saveResult.message = $"에셋 저장 후 재로드 실패: {assetPath}";
                    return saveResult;
                }

                Selection.activeObject = savedAsset;
                EditorGUIUtility.PingObject(savedAsset);

                saveResult.success = true;
                saveResult.asset = savedAsset;
                saveResult.assetPath = assetPath;
                saveResult.message = updatedExisting
                    ? $"Grab Pose Record 갱신 완료: {assetPath}"
                    : $"Grab Pose Record 저장 완료: {assetPath}";

                if (options.HasValue
                    && options.Value.registerPendingApply
                    && options.Value.pendingApplyTarget != null)
                {
                    var pendingResult = HandGrabPosePendingApplyBridge.TryRegisterPending(
                        options.Value.pendingApplyTarget,
                        options.Value.pendingApplyHandSide,
                        assetPath,
                        options.Value.pendingGhostSourceLocatorJson,
                        options.Value.pendingObjectGhostAnchor,
                        options.Value.pendingObjectGhostAnchorLocatorJson);

                    saveResult.pendingApplyRegistered = pendingResult.success;
                    saveResult.pendingApplyMessage = pendingResult.message;

                    if (pendingResult.success)
                    {
                        saveResult.message += "\n" + pendingResult.message;
                    }
                    else
                    {
                        saveResult.message +=
                            "\nRecord Asset은 생성되었지만 Attach/Binding 자동 적용은 예약되지 않았습니다.\n" +
                            pendingResult.message;
                    }
                }
            }
            catch (Exception ex)
            {
                if (record != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(record)))
                    UnityEngine.Object.DestroyImmediate(record);

                saveResult.message = $"Grab Pose Record 저장 실패: {ex.Message}";
            }

            return saveResult;
        }

        static void EnsureOutputFolderExists()
        {
            if (!AssetDatabase.IsValidFolder("Assets/VRHandPoseToolOutput"))
                AssetDatabase.CreateFolder("Assets", "VRHandPoseToolOutput");

            if (!AssetDatabase.IsValidFolder(OutputFolder))
                AssetDatabase.CreateFolder("Assets/VRHandPoseToolOutput", "GrabPoses");
        }
    }
}
