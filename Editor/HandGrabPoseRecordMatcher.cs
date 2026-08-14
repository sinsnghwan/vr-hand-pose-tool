using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// Record 파일명이 아니라 Scene/GlobalObjectId/계층 Locator와 HandSide로 Target 일치를 판정합니다.
    /// 이름만 일치하는 기존 Record는 수동 선택 후보로만 제공합니다.
    /// </summary>
    internal static class HandGrabPoseRecordMatcher
    {
        internal enum MatchKind
        {
            None = 0,
            ExactGlobalObjectId = 1,
            ExactHierarchyLocator = 2,
            LegacyNameOnly = 3,
        }

        internal struct TargetIdentity
        {
            public string scenePath;
            public string globalObjectId;
            public int[] siblingIndexPath;
            public string[] transformNamePath;
            public string objectName;
        }

        internal struct FindResult
        {
            public HandGrabPoseRecord record;
            public MatchKind matchKind;
            public List<HandGrabPoseRecord> exactCandidates;
            public List<HandGrabPoseRecord> manualCandidates;
            public string message;
        }

        internal static bool TryBuildTargetIdentity(
            GameObject targetObject,
            out TargetIdentity identity,
            out string errorMessage)
        {
            identity = default;
            errorMessage = null;
            if (targetObject == null)
            {
                errorMessage = "Target이 null입니다.";
                return false;
            }

            var scene = targetObject.scene;
            if (!scene.IsValid() || string.IsNullOrWhiteSpace(scene.path))
            {
                errorMessage = "Target이 저장된 Scene 오브젝트가 아닙니다.";
                return false;
            }

            if (!HandSceneObjectLocator.TryBuildHierarchyPaths(
                    targetObject.transform,
                    out var siblingPath,
                    out var namePath,
                    out errorMessage))
                return false;

            var goidString = string.Empty;
            try
            {
                var goid = GlobalObjectId.GetGlobalObjectIdSlow(targetObject);
                goidString = goid.ToString();
                if (!IsUsableGlobalObjectId(goidString))
                    goidString = string.Empty;
            }
            catch
            {
                goidString = string.Empty;
            }

            identity = new TargetIdentity
            {
                scenePath = scene.path,
                globalObjectId = goidString,
                siblingIndexPath = siblingPath,
                transformNamePath = namePath,
                objectName = targetObject.name,
            };
            return true;
        }

        internal static MatchKind Match(
            HandGrabPoseRecord record,
            HandSide handSide,
            TargetIdentity target)
        {
            if (record == null || !record.MatchesHandSide(handSide))
                return MatchKind.None;

            if (record.HasTargetIdentity)
            {
                if (!string.Equals(
                        record.TargetScenePath,
                        target.scenePath,
                        StringComparison.OrdinalIgnoreCase))
                    return MatchKind.None;

                if (IsUsableGlobalObjectId(record.TargetGlobalObjectId)
                    && IsUsableGlobalObjectId(target.globalObjectId)
                    && string.Equals(
                        record.TargetGlobalObjectId,
                        target.globalObjectId,
                        StringComparison.Ordinal))
                    return MatchKind.ExactGlobalObjectId;

                if (SequenceEqual(record.TargetSiblingIndexPath, target.siblingIndexPath)
                    && SequenceEqual(record.TargetTransformNamePath, target.transformNamePath))
                    return MatchKind.ExactHierarchyLocator;

                return MatchKind.None;
            }

            return string.Equals(
                record.TargetObjectName,
                target.objectName,
                StringComparison.Ordinal)
                ? MatchKind.LegacyNameOnly
                : MatchKind.None;
        }

        internal static FindResult FindForTarget(GameObject targetObject, HandSide handSide)
        {
            var result = new FindResult
            {
                exactCandidates = new List<HandGrabPoseRecord>(),
                manualCandidates = new List<HandGrabPoseRecord>(),
            };

            if (!TryBuildTargetIdentity(targetObject, out var identity, out var identityError))
            {
                result.message = identityError;
                return result;
            }

            if (!AssetDatabase.IsValidFolder(HandGrabPoseRecordFactory.OutputFolder))
            {
                result.message =
                    $"{HandSideUtility.GetLabel(handSide)} Record 저장 폴더가 아직 없습니다.";
                return result;
            }

            var guids = AssetDatabase.FindAssets(
                "t:HandGrabPoseRecord",
                new[] { HandGrabPoseRecordFactory.OutputFolder });
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var record = AssetDatabase.LoadAssetAtPath<HandGrabPoseRecord>(path);
                var match = Match(record, handSide, identity);
                if (match == MatchKind.ExactGlobalObjectId
                    || match == MatchKind.ExactHierarchyLocator)
                {
                    result.exactCandidates.Add(record);
                }
                else if (match == MatchKind.LegacyNameOnly)
                {
                    result.manualCandidates.Add(record);
                }
            }

            if (result.exactCandidates.Count > 0)
            {
                result.record = SelectNewest(result.exactCandidates);
                result.matchKind = Match(result.record, handSide, identity);
                result.message =
                    $"{HandSideUtility.GetLabel(handSide)} Record 확인 완료: {result.record.name} " +
                    $"(recordId={result.record.RecordId}, {result.matchKind})";
                return result;
            }

            result.message = result.manualCandidates.Count > 0
                ? $"이름만 일치하는 기존 {HandSideUtility.GetLabel(handSide)} Record가 " +
                  $"{result.manualCandidates.Count}개 있습니다. 자동 연결하지 않고 직접 선택해야 합니다."
                : $"Target Locator와 일치하는 {HandSideUtility.GetLabel(handSide)} Record를 찾지 못했습니다.";
            return result;
        }

        internal static bool TryUpdateTargetIdentity(
            HandGrabPoseRecord record,
            GameObject targetObject,
            out bool changed,
            out string message)
        {
            changed = false;
            message = null;
            if (record == null)
            {
                message = "Record가 null이어서 Target identity를 갱신할 수 없습니다.";
                return false;
            }

            if (!TryBuildTargetIdentity(targetObject, out var identity, out message))
                return false;

            try
            {
                var serializedRecord = new SerializedObject(record);
                var objectName = serializedRecord.FindProperty("m_TargetObjectName");
                var scenePath = serializedRecord.FindProperty("m_TargetScenePath");
                var globalObjectId = serializedRecord.FindProperty("m_TargetGlobalObjectId");
                var siblingPath = serializedRecord.FindProperty("m_TargetSiblingIndexPath");
                var namePath = serializedRecord.FindProperty("m_TargetTransformNamePath");
                if (objectName == null || scenePath == null || globalObjectId == null
                    || siblingPath == null || namePath == null)
                {
                    message = "Record의 Target identity 직렬화 필드를 찾지 못했습니다.";
                    return false;
                }

                changed = !string.Equals(record.TargetObjectName, identity.objectName, StringComparison.Ordinal)
                    || !string.Equals(record.TargetScenePath, identity.scenePath, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(record.TargetGlobalObjectId, identity.globalObjectId, StringComparison.Ordinal)
                    || !SequenceEqual(record.TargetSiblingIndexPath, identity.siblingIndexPath)
                    || !SequenceEqual(record.TargetTransformNamePath, identity.transformNamePath);
                if (!changed)
                {
                    message = "Record의 Target identity가 이미 현재 Target과 일치합니다.";
                    return true;
                }

                Undo.RecordObject(record, "Update Grab Pose Record Target Identity");
                objectName.stringValue = identity.objectName ?? string.Empty;
                scenePath.stringValue = identity.scenePath ?? string.Empty;
                globalObjectId.stringValue = identity.globalObjectId ?? string.Empty;
                SetArray(siblingPath, identity.siblingIndexPath);
                SetArray(namePath, identity.transformNamePath);
                serializedRecord.ApplyModifiedProperties();
                EditorUtility.SetDirty(record);

                var assetPath = AssetDatabase.GetAssetPath(record);
                if (!string.IsNullOrWhiteSpace(assetPath))
                    AssetDatabase.SaveAssets();

                message = "레거시 Record의 Target identity/locator를 현재 Target 기준으로 갱신했습니다.";
                return true;
            }
            catch (Exception ex)
            {
                message = $"Record Target identity 갱신 중 예외가 발생했습니다: {ex.Message}";
                Debug.LogException(ex, record);
                return false;
            }
        }

        static HandGrabPoseRecord SelectNewest(List<HandGrabPoseRecord> records)
        {
            HandGrabPoseRecord selected = null;
            var selectedTime = DateTime.MinValue;
            foreach (var record in records)
            {
                if (record == null)
                    continue;

                var time = DateTime.MinValue;
                DateTime.TryParse(record.CapturedAtUtc, out time);
                if (selected == null || time > selectedTime)
                {
                    selected = record;
                    selectedTime = time;
                }
            }

            return selected;
        }

        internal static bool IsUsableGlobalObjectId(string value)
        {
            return !string.IsNullOrWhiteSpace(value)
                && !value.StartsWith("GlobalObjectId_V1-0-", StringComparison.Ordinal)
                && !string.Equals(
                    value,
                    "GlobalObjectId_V1-0-00000000000000000000000000000000-0-0",
                    StringComparison.Ordinal);
        }

        static bool SequenceEqual(IReadOnlyList<int> left, IReadOnlyList<int> right)
        {
            if (left == null || right == null || left.Count != right.Count)
                return false;
            for (var i = 0; i < left.Count; i++)
                if (left[i] != right[i])
                    return false;
            return true;
        }

        static bool SequenceEqual(IReadOnlyList<string> left, IReadOnlyList<string> right)
        {
            if (left == null || right == null || left.Count != right.Count)
                return false;
            for (var i = 0; i < left.Count; i++)
                if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                    return false;
            return true;
        }

        static void SetArray(SerializedProperty property, IReadOnlyList<int> values)
        {
            property.arraySize = values?.Count ?? 0;
            for (var i = 0; i < property.arraySize; i++)
                property.GetArrayElementAtIndex(i).intValue = values[i];
        }

        static void SetArray(SerializedProperty property, IReadOnlyList<string> values)
        {
            property.arraySize = values?.Count ?? 0;
            for (var i = 0; i < property.arraySize; i++)
                property.GetArrayElementAtIndex(i).stringValue = values[i] ?? string.Empty;
        }
    }
}
