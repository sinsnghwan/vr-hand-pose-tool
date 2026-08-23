using System;
using System.Collections.Generic;
using UnityEngine;
using VRHandPoseTool;

namespace VRHandPoseTool.Editor
{
    /// <summary>SkinnedMeshRenderer가 실제 사용하는 Transform만 경로 identity로 캡처합니다.</summary>
    public static class HandSkinnedRigPoseCapture
    {
        public struct Result
        {
            public bool success;
            public Transform handRoot;
            public int rendererCount;
            public List<HandBonePoseData> bones;
            public string message;
        }

        public static Result Capture(Transform handRoot)
        {
            var result = new Result { handRoot = handRoot, bones = new List<HandBonePoseData>() };
            if (handRoot == null)
            {
                result.message = "Hand Root가 지정되지 않았습니다.";
                return result;
            }

            var renderers = handRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (renderers == null || renderers.Length == 0)
            {
                result.message = "Hand Root 아래에 SkinnedMeshRenderer가 없습니다.";
                return result;
            }

            var transformsByPath = new SortedDictionary<string, Transform>(StringComparer.Ordinal);
            foreach (var renderer in renderers)
            {
                if (renderer == null || renderer.sharedMesh == null || renderer.bones == null)
                    continue;

                result.rendererCount++;
                foreach (var bone in renderer.bones)
                {
                    if (bone == null || (bone != handRoot && !bone.IsChildOf(handRoot)))
                    {
                        result.message = $"Renderer '{renderer.name}'의 bone이 선택된 Hand Root 밖을 참조합니다.";
                        result.bones.Clear();
                        return result;
                    }

                    var path = GetRelativePath(handRoot, bone);
                    if (string.IsNullOrEmpty(path))
                        continue;

                    if (transformsByPath.TryGetValue(path, out var existing) && existing != bone)
                    {
                        result.message = $"중복 상대 경로를 발견했습니다: {path}";
                        result.bones.Clear();
                        return result;
                    }

                    transformsByPath[path] = bone;
                }
            }

            foreach (var pair in transformsByPath)
            {
                var bone = pair.Value;
                result.bones.Add(new HandBonePoseData
                {
                    boneName = bone.name,
                    parentBoneName = bone.parent != null ? bone.parent.name : string.Empty,
                    relativePath = pair.Key,
                    parentRelativePath = bone.parent != null && bone.parent != handRoot
                        ? GetRelativePath(handRoot, bone.parent)
                        : string.Empty,
                    localPosition = bone.localPosition,
                    localRotation = bone.localRotation,
                    localScale = bone.localScale,
                });
            }

            result.success = result.rendererCount > 0 && result.bones.Count > 0;
            result.message = result.success
                ? $"Skinned Rig {result.rendererCount}개 Renderer, {result.bones.Count}개 bone을 캡처했습니다."
                : "저장 가능한 Skinned bone이 없습니다.";
            return result;
        }

        public static string GetRelativePath(Transform root, Transform child)
        {
            if (root == null || child == null || child == root)
                return string.Empty;

            var names = new Stack<string>();
            var current = child;
            while (current != null && current != root)
            {
                names.Push(current.name);
                current = current.parent;
            }

            return current == root ? string.Join("/", names) : string.Empty;
        }

        public static bool TryResolveBones(
            Transform handRoot,
            IReadOnlyList<HandBonePoseData> records,
            out Dictionary<string, Transform> byIdentity,
            out string error)
        {
            byIdentity = new Dictionary<string, Transform>(StringComparer.Ordinal);
            error = null;
            if (handRoot == null || records == null || records.Count == 0)
            {
                error = "Hand Root 또는 Pose bone 데이터가 없습니다.";
                return false;
            }

            foreach (var record in records)
            {
                if (record == null || string.IsNullOrEmpty(record.relativePath))
                    continue;
                var transform = handRoot.Find(record.relativePath);
                if (transform == null)
                {
                    error = $"Rig에 저장된 bone 경로가 없습니다: {record.relativePath}";
                    byIdentity.Clear();
                    return false;
                }
                byIdentity[record.relativePath] = transform;
            }

            if (byIdentity.Count == 0)
            {
                error = "경로 identity가 없는 레거시 Pose입니다.";
                return false;
            }

            return true;
        }
    }
}
