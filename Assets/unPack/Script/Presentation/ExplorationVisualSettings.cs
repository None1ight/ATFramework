using System;
using UnityEngine;

namespace ATFramework.Presentation
{
    /// <summary>探索场景的美术调校入口；生成器读取此资产，不覆盖已有调校值。</summary>
    [CreateAssetMenu(menuName = "ATFramework/探索美术配置", fileName = "ExplorationVisualSettings")]
    public sealed class ExplorationVisualSettings : ScriptableObject
    {
        public const float DefaultCameraPitchDegrees = 22;
        public const float DefaultVerticalFieldOfViewDegrees = 25;
        public const float DefaultFollowDistanceMeters = 22.8f;
        public const float DefaultFollowSmoothTimeSeconds = 0.22f;
        public const float DefaultSpineSlotDepthSpacingMeters = -0.001f;
        public static readonly Vector3 DefaultFramingOffsetMeters = new Vector3(0, 0.65f, 1.1f);
        public static readonly Vector2 DefaultFollowDeadZoneMeters = new Vector2(0.65f, 0.4f);
        public static readonly Vector2 DefaultMinimumFocusXZ = new Vector2(-8, -4.5f);
        public static readonly Vector2 DefaultMaximumFocusXZ = new Vector2(8, 4.5f);

        [Header("镜头：角度为度，距离为米")]
        [InspectorLabel("镜头俯仰角（度）")]
        [Range(15, 50)] public float CameraPitchDegrees = DefaultCameraPitchDegrees;
        [InspectorLabel("垂直视野 FOV（度）")]
        [Range(20, 60)] public float VerticalFieldOfViewDegrees = DefaultVerticalFieldOfViewDegrees;
        [InspectorLabel("跟随距离（米）")]
        [Min(4)] public float FollowDistanceMeters = DefaultFollowDistanceMeters;
        [InspectorLabel("构图偏移（米）")]
        public Vector3 FramingOffsetMeters = DefaultFramingOffsetMeters;
        [InspectorLabel("跟随死区（米）")]
        public Vector2 FollowDeadZoneMeters = DefaultFollowDeadZoneMeters;
        [InspectorLabel("跟随平滑时长（秒）")]
        [Min(0.01f)] public float FollowSmoothTimeSeconds = DefaultFollowSmoothTimeSeconds;
        [InspectorLabel("焦点最小边界（XZ）")]
        public Vector2 MinimumFocusXZ = DefaultMinimumFocusXZ;
        [InspectorLabel("焦点最大边界（XZ）")]
        public Vector2 MaximumFocusXZ = DefaultMaximumFocusXZ;

        [Header("Bokeh 景深：独立于镜头 FOV 的美术参数")]
        [InspectorLabel("景深焦距（毫米）")]
        [Range(1, 300)] public float DepthOfFieldFocalLengthMillimeters = 200;
        [InspectorLabel("景深光圈（F 值）")]
        [Range(1, 32)] public float DepthOfFieldApertureFNumber = 2;
        [InspectorLabel("光圈叶片数")]
        [Range(3, 9)] public int DepthOfFieldBladeCount = 6;
        [InspectorLabel("后处理 Volume 优先级")]
        public float PostProcessingPriority = 10;

        [Header("Spine 角色：轮廓深度与阴影")]
        [InspectorLabel("Spine 插槽深度间距（米）")]
        [Tooltip("负值使后绘制的部件更靠近相机，避免写深度时共面闪烁或缺块。单位：米。")]
        [Range(-0.1f, 0)] public float SpineSlotDepthSpacingMeters = DefaultSpineSlotDepthSpacingMeters;
        [InspectorLabel("角色深度透明裁剪阈值")]
        [Range(0, 1)] public float CharacterDepthAlphaCutoff = 0.05f;
        [InspectorLabel("角色阴影透明裁剪阈值")]
        [Range(0, 1)] public float CharacterShadowAlphaCutoff = 0.1f;

        [Header("环境光、雾与太阳光")]
        [InspectorLabel("环境光颜色")]
        public Color AmbientLightColor = new Color(0.60f, 0.65f, 0.67f);
        [InspectorLabel("雾效颜色")]
        public Color FogColor = new Color(0.22f, 0.36f, 0.32f);
        [InspectorLabel("雾效起始距离（米）")]
        [Min(0)] public float FogStartDistanceMeters = 30;
        [InspectorLabel("雾效结束距离（米）")]
        [Min(0)] public float FogEndDistanceMeters = 55;
        [InspectorLabel("太阳光强度")]
        [Min(0)] public float SunlightIntensity = 1.4f;
        [InspectorLabel("太阳光颜色")]
        public Color SunlightColor = Color.white;
        [InspectorLabel("太阳光欧拉角（度）")]
        public Vector3 SunlightEulerDegrees = new Vector3(50, -35, 0);
        [InspectorLabel("相机远裁面距离（米）")]
        [Min(1)] public float CameraFarClipDistanceMeters = 100;

        /// <summary>在生成场景或绑定镜头之前拒绝非法配置，避免写入 NaN 或反向边界。</summary>
        public void ValidateOrThrow()
        {
            RequireRange(CameraPitchDegrees, 15, 50, nameof(CameraPitchDegrees));
            RequireRange(VerticalFieldOfViewDegrees, 20, 60, nameof(VerticalFieldOfViewDegrees));
            RequireRange(FollowDistanceMeters, 4, float.MaxValue, nameof(FollowDistanceMeters));
            RequireRange(FollowSmoothTimeSeconds, 0.01f, float.MaxValue, nameof(FollowSmoothTimeSeconds));
            RequireRange(DepthOfFieldFocalLengthMillimeters, 1, 300, nameof(DepthOfFieldFocalLengthMillimeters));
            RequireRange(DepthOfFieldApertureFNumber, 1, 32, nameof(DepthOfFieldApertureFNumber));
            RequireRange(DepthOfFieldBladeCount, 3, 9, nameof(DepthOfFieldBladeCount));
            RequireRange(SpineSlotDepthSpacingMeters, -0.1f, 0, nameof(SpineSlotDepthSpacingMeters));
            RequireRange(CharacterDepthAlphaCutoff, 0, 1, nameof(CharacterDepthAlphaCutoff));
            RequireRange(CharacterShadowAlphaCutoff, 0, 1, nameof(CharacterShadowAlphaCutoff));
            RequireRange(FogStartDistanceMeters, 0, float.MaxValue, nameof(FogStartDistanceMeters));
            RequireRange(FogEndDistanceMeters, FogStartDistanceMeters, float.MaxValue, nameof(FogEndDistanceMeters));
            RequireRange(CameraFarClipDistanceMeters, FollowDistanceMeters, float.MaxValue, nameof(CameraFarClipDistanceMeters));
            RequireRange(SunlightIntensity, 0, float.MaxValue, nameof(SunlightIntensity));
            RequireFinite(PostProcessingPriority, nameof(PostProcessingPriority));
            foreach (var value in new[] { FramingOffsetMeters.x, FramingOffsetMeters.y, FramingOffsetMeters.z,
                SunlightEulerDegrees.x, SunlightEulerDegrees.y, SunlightEulerDegrees.z,
                AmbientLightColor.r, AmbientLightColor.g, AmbientLightColor.b, AmbientLightColor.a,
                FogColor.r, FogColor.g, FogColor.b, FogColor.a,
                SunlightColor.r, SunlightColor.g, SunlightColor.b, SunlightColor.a }) RequireFinite(value, "环境与构图参数");
            RequireRange(FollowDeadZoneMeters.x, 0, float.MaxValue, nameof(FollowDeadZoneMeters));
            RequireRange(FollowDeadZoneMeters.y, 0, float.MaxValue, nameof(FollowDeadZoneMeters));
            RequireFinite(MinimumFocusXZ.x, nameof(MinimumFocusXZ));
            RequireFinite(MinimumFocusXZ.y, nameof(MinimumFocusXZ));
            RequireRange(MaximumFocusXZ.x, MinimumFocusXZ.x, float.MaxValue, nameof(MaximumFocusXZ));
            RequireRange(MaximumFocusXZ.y, MinimumFocusXZ.y, float.MaxValue, nameof(MaximumFocusXZ));
            if (FogEndDistanceMeters <= FogStartDistanceMeters || CameraFarClipDistanceMeters <= FollowDistanceMeters)
                throw new InvalidOperationException(name + "：雾结束距离须大于开始距离，远裁面须大于跟随距离。");
        }

        private static void RequireFinite(float value, string field)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidOperationException(field + " 必须是有限值。");
        }

        private static void RequireRange(float value, float minimum, float maximum, string field)
        {
            RequireFinite(value, field);
            if (value < minimum || value > maximum)
                throw new InvalidOperationException($"{field} 必须在 [{minimum}, {maximum}] 内，当前为 {value}。");
        }
    }

    /// <summary>LateUpdate：先移动镜头，再对齐面片，最后更新焦平面。</summary>
    public static class ExplorationVisualUpdateOrder
    {
        public const int CameraFollow = 100;
        public const int CharacterBillboard = 110;
        public const int DepthOfFieldFocus = 120;
    }
}
