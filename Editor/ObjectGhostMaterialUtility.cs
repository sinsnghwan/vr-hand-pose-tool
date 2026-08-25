using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VRHandPoseTool.Editor
{
    /// <summary>
    /// 일반 오브젝트 고스트 전용 Material을 관리합니다.
    /// 손 고스트 Material Asset과 경로를 분리하여 기존 손 고스트 외형을 변경하지 않습니다.
    /// </summary>
    public static class ObjectGhostMaterialUtility
    {
        public const string GhostShaderName = HandGhostMaterialUtility.GhostFresnelShaderName;
        public const string MaterialAssetPath =
            "Assets/VRHandPoseToolOutput/Materials/ObjectGhostFresnel.mat";

        static readonly int BaseAlphaId = Shader.PropertyToID("_BaseAlpha");
        static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        static readonly int RimPowerId = Shader.PropertyToID("_RimPower");
        static readonly int RimIntensityId = Shader.PropertyToID("_RimIntensity");
        static readonly int PulseSpeedId = Shader.PropertyToID("_PulseSpeed");
        static readonly int PulseAmountId = Shader.PropertyToID("_PulseAmount");

        public static Material GetOrCreateMaterial(HandGhostAppearanceSettings appearance)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialAssetPath);
            if (material == null)
            {
                var shader = HandGhostMaterialUtility.FindGhostShader();
                EnsureOutputFolders();
                material = new Material(shader) { name = "ObjectGhostFresnel" };
                ApplyAppearance(material, appearance);
                AssetDatabase.CreateAsset(material, MaterialAssetPath);
            }
            else
            {
                if (material.shader == null || material.shader.name != GhostShaderName)
                    material.shader = HandGhostMaterialUtility.FindGhostShader();
                ApplyAppearance(material, appearance);
                EditorUtility.SetDirty(material);
            }

            AssetDatabase.SaveAssets();
            return material;
        }

        public static void Apply(Renderer renderer, Material material)
        {
            if (renderer == null || material == null)
                return;

            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;

            var slotCount = Mathf.Max(1, renderer.sharedMaterials.Length);
            var materials = new Material[slotCount];
            for (var i = 0; i < slotCount; i++)
                materials[i] = material;

            renderer.sharedMaterials = materials;
        }

        static void ApplyAppearance(Material material, HandGhostAppearanceSettings appearance)
        {
            material.SetFloat(BaseAlphaId, Mathf.Clamp(appearance.baseAlpha, 0.03f, 0.3f));
            material.SetColor(RimColorId, appearance.rimColor);
            material.SetFloat(RimPowerId, Mathf.Clamp(appearance.rimPower, 1f, 8f));
            material.SetFloat(RimIntensityId, Mathf.Clamp(appearance.rimIntensity, 0f, 5f));
            material.SetFloat(PulseSpeedId, Mathf.Max(0f, appearance.pulseSpeed));
            material.SetFloat(PulseAmountId, Mathf.Clamp01(appearance.pulseAmount));
        }

        static void EnsureOutputFolders()
        {
            const string outputRoot = "Assets/VRHandPoseToolOutput";
            const string materialsFolder = outputRoot + "/Materials";

            if (!AssetDatabase.IsValidFolder(outputRoot))
                AssetDatabase.CreateFolder("Assets", "VRHandPoseToolOutput");
            if (!AssetDatabase.IsValidFolder(materialsFolder))
                AssetDatabase.CreateFolder(outputRoot, "Materials");
        }
    }
}
