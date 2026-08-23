using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRHandPoseTool
{
    public enum HandRecordBoneIdentityMode { RelativePath, LegacyName }

    /// <summary>신규 경로 Record와 레거시 이름 Record의 재생 경계를 한 곳에서 관리합니다.</summary>
    public static class HandRecordBoneResolver
    {
        public static bool TryBuildMap(
            Transform handRoot, HandSide handSide, HandGrabPoseRecord record,
            out Dictionary<string, Transform> map,
            out HandRecordBoneIdentityMode mode,
            out string error)
        {
            map = new Dictionary<string, Transform>(StringComparer.Ordinal);
            mode = HandRecordBoneIdentityMode.RelativePath;
            error = null;
            if (handRoot == null || record == null || !record.HasBoneData)
            { error = "Hand Root 또는 Record bone 데이터가 없습니다."; return false; }

            var pathCount = 0;
            foreach (var bone in record.Bones)
                if (bone != null && !string.IsNullOrEmpty(bone.relativePath)) pathCount++;

            if (pathCount == 0)
            {
                mode = HandRecordBoneIdentityMode.LegacyName;
                if (!HandSkeletonCatalog.TryBuildBoneMap(
                        handRoot, handSide, out var legacyMap, out error))
                    return false;
                map = new Dictionary<string, Transform>(legacyMap, StringComparer.Ordinal);
                return true;
            }
            if (pathCount != record.BoneCount)
            { error = "신규 Record에 상대 경로가 없는 bone이 섞여 있습니다."; return false; }

            foreach (var bone in record.Bones)
            {
                if (map.ContainsKey(bone.relativePath))
                { error = $"Record에 중복 bone 경로가 있습니다: {bone.relativePath}"; map.Clear(); return false; }
                var transform = handRoot.Find(bone.relativePath);
                if (transform == null)
                { error = $"현재 Rig에서 Record bone 경로를 찾지 못했습니다: {bone.relativePath}"; map.Clear(); return false; }
                map.Add(bone.relativePath, transform);
            }
            return map.Count > 0;
        }
    }
}
