using System;
using Spine.Unity;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Serialization;
using UnityEngine.Scripting.APIUpdating;

namespace ATFramework.Presentation
{
    /// <summary>场景实例的材质替换；保留原角色图集与 Spine 3.6 数据。</summary>
    [MovedFrom(true, sourceNamespace: "ATFramework.Presentation", sourceAssembly: "ATFramework.Presentation", sourceClassName: "SpineSceneLighting")]
    [DisallowMultipleComponent]
    public sealed class SpineLitMaterialBinding : MonoBehaviour
    {
        [FormerlySerializedAs("skeleton"), SerializeField] private SkeletonAnimation skeletonAnimation;
        [FormerlySerializedAs("sources"), SerializeField] private Material[] atlasMaterials;
        [FormerlySerializedAs("replacements"), SerializeField] private Material[] sceneLitMaterials;
        [SerializeField] private ExplorationVisualSettings visualSettings;

        public void Configure(SkeletonAnimation animation, Material[] original, Material[] lit, ExplorationVisualSettings settings)
        {
            if (!animation || original == null || lit == null || original.Length != lit.Length)
                throw new ArgumentException("场景受光材质必须与图集材质一一对应。");
            skeletonAnimation = animation;
            atlasMaterials = original;
            sceneLitMaterials = lit;
            visualSettings = settings;
            Apply();
        }

        private void OnEnable() => Apply();

        private void Apply()
        {
            if (!skeletonAnimation || atlasMaterials == null || sceneLitMaterials == null) return;
            if (atlasMaterials.Length != sceneLitMaterials.Length)
                throw new InvalidOperationException(name + "：图集材质与受光材质数量不一致。");
            // 官方材质使用 _FIXED_NORMALS_MODELSPACE，无需生成逐顶点法线。
            // Spine 3.6 的法线缓存不会随换装缩短，动态顶点数下开启会触发 Mesh 越界。
            skeletonAnimation.addNormals = false;
            skeletonAnimation.zSpacing = visualSettings ? visualSettings.SpineSlotDepthSpacingMeters : ExplorationVisualSettings.DefaultSpineSlotDepthSpacingMeters;
            for (var i = 0; i < atlasMaterials.Length; i++)
                if (atlasMaterials[i] && sceneLitMaterials[i]) skeletonAnimation.CustomMaterialOverride[atlasMaterials[i]] = sceneLitMaterials[i];
            var renderer = skeletonAnimation.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.TwoSided;
            renderer.receiveShadows = true;
        }

        private void OnDisable()
        {
            if (!skeletonAnimation || atlasMaterials == null || sceneLitMaterials == null) return;
            for (var i = 0; i < Mathf.Min(atlasMaterials.Length, sceneLitMaterials.Length); i++)
                if (atlasMaterials[i] && skeletonAnimation.CustomMaterialOverride.TryGetValue(atlasMaterials[i], out var value) && value == sceneLitMaterials[i])
                    skeletonAnimation.CustomMaterialOverride.Remove(atlasMaterials[i]);
        }
    }
}
