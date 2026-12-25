using System;
using UnityEngine;

namespace ATFramework.Presentation
{
    /// <summary>森林空地的配色与布景尺寸；只影响表现，不决定导航或碰撞。</summary>
    [CreateAssetMenu(menuName = "ATFramework/森林空地美术配置")]
    public sealed class ForestClearingSettings : ScriptableObject
    {
        [Header("林地配色：保留 Kenney 原始色表，生成独立材质")]
        [InspectorLabel("草地颜色")]
        public Color GrassColor = new Color(0.30f, 0.43f, 0.29f);
        [InspectorLabel("树叶主色")]
        public Color LeafColor = new Color(0.20f, 0.37f, 0.29f);
        [InspectorLabel("深色树叶")]
        public Color DarkLeafColor = new Color(0.15f, 0.25f, 0.22f);
        [InspectorLabel("树皮颜色")]
        public Color BarkColor = new Color(0.36f, 0.25f, 0.17f);
        [InspectorLabel("木材颜色")]
        public Color WoodColor = new Color(0.53f, 0.39f, 0.25f);
        [InspectorLabel("土路颜色")]
        public Color PathColor = new Color(0.48f, 0.43f, 0.34f);
        [InspectorLabel("岩石颜色")]
        public Color RockColor = new Color(0.43f, 0.48f, 0.44f);
        [InspectorLabel("帐篷颜色")]
        public Color TentColor = new Color(0.58f, 0.29f, 0.20f);

        [Header("场景尺寸（米）")]
        [InspectorLabel("装饰地面尺寸（米）")]
        public Vector2 DecorativeGroundSizeMeters = new Vector2(80, 64);
        [InspectorLabel("地面高度偏移（米）")]
        public float GroundSurfaceHeightMeters = -0.015f;
        [InspectorLabel("道路高度偏移（米）")]
        public float PathSurfaceHeightMeters = 0.006f;
        [InspectorLabel("道路宽度（米）")]
        public float PathWidthMeters = 3.2f;
        [InspectorLabel("道路中心点列表（XZ）")]
        public Vector2[] PathCentersXZ = { new Vector2(-18, -0.4f), new Vector2(-8, -0.4f),
            new Vector2(-3, -2.8f), new Vector2(3, -3.4f), new Vector2(10, -1.6f), new Vector2(18, -1.6f) };

        [Header("远景林带：全部位于可走区域之外")]
        [InspectorLabel("远景林带排数")]
        public int BackgroundTreeRows = 3;
        [InspectorLabel("每排树木数量")]
        public int TreesPerRow = 13;
        [InspectorLabel("树木列间距（米）")]
        public float TreeColumnSpacingMeters = 3.7f;
        [InspectorLabel("树木排间距（米）")]
        public float TreeRowSpacingMeters = 4.8f;
        [InspectorLabel("首排林带深度（米）")]
        public float FirstTreeRowDepthMeters = 11;
        [InspectorLabel("树木基准高度（米）")]
        public float TreeBaseHeightMeters = 4.2f;
        [InspectorLabel("树高随机起伏（米）")]
        public float TreeHeightVariationMeters = 0.7f;
        [InspectorLabel("后排逐级抬升（米）")]
        public float RearRowElevationMeters = 0.6f;
        [InspectorLabel("营地纵深（米）")]
        public float CampDepthMeters = 5.6f;
        private const float MinimumRoadSegmentLengthSquared = 0.0001f;

        public void ValidateOrThrow()
        {
            if (PathCentersXZ == null || PathCentersXZ.Length < 2 || PathCentersXZ.Length > 128 ||
                BackgroundTreeRows < 1 || BackgroundTreeRows > 6 || TreesPerRow < 1 || TreesPerRow > 31)
                throw new InvalidOperationException("森林布景的道路节点数或林带数量超出支持范围。");
            foreach (var value in new[] { DecorativeGroundSizeMeters.x, DecorativeGroundSizeMeters.y,
                PathWidthMeters, TreeColumnSpacingMeters, TreeRowSpacingMeters, TreeBaseHeightMeters })
                if (!IsFinite(value) || value <= 0) throw new InvalidOperationException("森林布景尺寸必须为有限正数。");
            foreach (var value in new[] { GroundSurfaceHeightMeters, PathSurfaceHeightMeters, FirstTreeRowDepthMeters,
                TreeHeightVariationMeters, RearRowElevationMeters, CampDepthMeters })
                if (!IsFinite(value)) throw new InvalidOperationException("森林布景参数不能包含非有限值。");
            const float MinimumRearForestDepthMeters = 9;
            if (FirstTreeRowDepthMeters < MinimumRearForestDepthMeters || TreeHeightVariationMeters < 0 || RearRowElevationMeters < 0)
                throw new InvalidOperationException("后景林带须位于地图外，高度变化与坡度须非负。");
            foreach (var color in new[] { GrassColor, LeafColor, DarkLeafColor, BarkColor, WoodColor, PathColor, RockColor, TentColor })
                if (!IsFinite(color.r) || !IsFinite(color.g) || !IsFinite(color.b) || !IsFinite(color.a))
                    throw new InvalidOperationException("森林配色不能包含非有限值。");
            for (var index = 0; index < PathCentersXZ.Length; index++)
            {
                var point = PathCentersXZ[index];
                if (!IsFinite(point.x) || !IsFinite(point.y)) throw new InvalidOperationException("道路节点坐标须为有限值。");
                if (index > 0 && (point - PathCentersXZ[index - 1]).sqrMagnitude < MinimumRoadSegmentLengthSquared)
                    throw new InvalidOperationException("相邻道路节点至少间隔 0.01 米，不能生成退化道路。");
            }
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
