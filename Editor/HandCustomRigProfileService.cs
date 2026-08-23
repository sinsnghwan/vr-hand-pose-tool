using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.XR.Hands;

namespace VRHandPoseTool.Editor
{
    public static class HandCustomRigProfileService
    {
        public const string ProfileFolder = "Assets/VRHandPoseToolOutput/RigProfiles";

        public struct AnalysisResult
        {
            public bool success;
            public HandRigProfile profile;
            public string fingerprint;
            public string message;
            public List<string> missingChains;
        }

        static readonly (string token, XRHandJointID[] ids)[] Fingers =
        {
            ("thumb", new[] { XRHandJointID.ThumbMetacarpal, XRHandJointID.ThumbProximal, XRHandJointID.ThumbDistal, XRHandJointID.ThumbTip }),
            ("index", new[] { XRHandJointID.IndexMetacarpal, XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip }),
            ("middle", new[] { XRHandJointID.MiddleMetacarpal, XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip }),
            ("ring", new[] { XRHandJointID.RingMetacarpal, XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip }),
            ("little", new[] { XRHandJointID.LittleMetacarpal, XRHandJointID.LittleProximal, XRHandJointID.LittleIntermediate, XRHandJointID.LittleDistal, XRHandJointID.LittleTip }),
        };

        public static AnalysisResult GetOrCreate(Transform root, HandSide side, bool saveAsset)
        {
            var analyzed = Analyze(root, side);
            if (!analyzed.success || !saveAsset) return analyzed;

            EnsureFolder(ProfileFolder);
            var identity = BuildIdentity(root);
            foreach (var guid in AssetDatabase.FindAssets("t:HandRigProfile", new[] { ProfileFolder }))
            {
                var existing = AssetDatabase.LoadAssetAtPath<HandRigProfile>(AssetDatabase.GUIDToAssetPath(guid));
                if (existing != null && existing.HandSide == side && existing.CustomRootIdentity == identity)
                {
                    if (existing.RigFingerprint == analyzed.fingerprint)
                    {
                        analyzed.profile = existing;
                        analyzed.message = $"{side} 커스텀 손의 기존 Rig Profile을 재사용합니다.";
                        return analyzed;
                    }
                    break;
                }
            }

            var path = AssetDatabase.GenerateUniqueAssetPath(
                $"{ProfileFolder}/{Sanitize(root.name)}_{side}_RigProfile.asset");
            AssetDatabase.CreateAsset(analyzed.profile, path);
            AssetDatabase.SaveAssets();
            analyzed.message = $"{side} 커스텀 손 Rig Profile을 생성했습니다: {path}";
            return analyzed;
        }

        public static AnalysisResult Analyze(Transform root, HandSide side)
        {
            var result = new AnalysisResult { missingChains = new List<string>() };
            var rig = HandSkinnedRigPoseCapture.Capture(root);
            if (!rig.success)
            {
                result.message = rig.message;
                return result;
            }

            var renderer = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(item => item.sharedMesh != null && item.bones != null && item.bones.Length > 0);
            if (renderer == null)
            {
                result.message = "커스텀 손의 SkinnedMeshRenderer bone 연결을 확인할 수 없습니다.";
                return result;
            }

            if (!SideMatches(root, renderer.bones, side))
            {
                result.message = $"선택한 모델을 {side} 손으로 확인할 수 없습니다.";
                return result;
            }

            var bones = renderer.bones.Where(bone => bone != null && (bone == root || bone.IsChildOf(root)))
                .Distinct().ToList();
            var bindings = new List<HandRigProfile.JointBinding>();
            var wrist = FindBest(bones, "wrist", "hand");
            if (wrist == null) result.missingChains.Add("손목");
            else Add(bindings, root, wrist, XRHandJointID.Wrist);

            var palm = FindBest(bones, "palm");
            if (palm != null) Add(bindings, root, palm, XRHandJointID.Palm);

            foreach (var finger in Fingers)
            {
                var chain = bones.Where(bone => Normalize(bone.name).Contains(finger.token))
                    .OrderBy(bone => Depth(bone, root)).ToList();
                if (chain.Count < 3)
                {
                    result.missingChains.Add(FingerLabel(finger.token));
                    continue;
                }

                var count = Math.Min(chain.Count, finger.ids.Length);
                var startBone = chain.Count - count;
                var startJoint = finger.ids.Length - count;
                for (var i = 0; i < count; i++)
                    Add(bindings, root, chain[startBone + i], finger.ids[startJoint + i]);
            }

            if (result.missingChains.Count > 0)
            {
                result.message = "자동 연결할 수 없는 관절: " + string.Join(", ", result.missingChains);
                return result;
            }

            var paths = rig.bones.Select(bone => bone.relativePath).OrderBy(path => path).ToList();
            result.fingerprint = Hash128.Compute(string.Join("|", paths)).ToString();
            var profile = ScriptableObject.CreateInstance<HandRigProfile>();
            profile.Initialize(side, BuildIdentity(root), result.fingerprint, paths, bindings);
            result.profile = profile;
            result.success = true;
            result.message = $"{side} 커스텀 손 자동 연결 완료 · 전체 bone {paths.Count}개";
            return result;
        }

        static void Add(List<HandRigProfile.JointBinding> result, Transform root,
            Transform target, XRHandJointID id)
        {
            var path = HandSkinnedRigPoseCapture.GetRelativePath(root, target);
            if (string.IsNullOrEmpty(path)) return;
            result.Add(new HandRigProfile.JointBinding
            {
                jointId = id,
                relativePath = path,
                bindRotationOffset = target.rotation,
            });
        }

        static Transform FindBest(IEnumerable<Transform> bones, params string[] tokens) =>
            bones.FirstOrDefault(bone => tokens.Any(token => Normalize(bone.name).Contains(token)));

        static bool SideMatches(Transform root, IEnumerable<Transform> bones, HandSide side)
        {
            var all = Normalize(root.name) + " " + string.Join(" ", bones.Select(bone => Normalize(bone.name)));
            var left = all.Contains("left") || all.Contains("l_");
            var right = all.Contains("right") || all.Contains("r_");
            return side == HandSide.Left ? !right || left : !left || right;
        }

        static int Depth(Transform target, Transform root)
        {
            var depth = 0;
            while (target != null && target != root) { depth++; target = target.parent; }
            return depth;
        }

        static string Normalize(string value) => (value ?? string.Empty).ToLowerInvariant()
            .Replace(" ", string.Empty).Replace("-", string.Empty);
        static string FingerLabel(string token) => token switch
        {
            "thumb" => "엄지", "index" => "검지", "middle" => "중지",
            "ring" => "약지", _ => "소지",
        };

        static string BuildIdentity(Transform root)
        {
            var prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root.gameObject);
            var guid = string.IsNullOrEmpty(prefabPath) ? string.Empty : AssetDatabase.AssetPathToGUID(prefabPath);
            var meshes = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Select(item => item.sharedMesh == null ? string.Empty : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(item.sharedMesh)));
            return $"{guid}|{root.name}|{string.Join(",", meshes)}";
        }

        static string Sanitize(string value) => string.Concat((value ?? "Hand").Select(ch =>
            char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_'));

        static void EnsureFolder(string folder)
        {
            var parts = folder.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
