using System;
using Spine.Unity;
using UnityEngine;

namespace ATFramework.Presentation
{
    /// <summary>只播放表现。根对象位置、命中与行动结束由外部逻辑决定。</summary>
    [DisallowMultipleComponent]
    public sealed class SpineCharacterView : MonoBehaviour
    {
        [SerializeField] private CharacterAnimationProfile profile;
        [SerializeField] private SkeletonAnimation skeletonAnimation;
        public CharacterAnimationProfile Profile => profile;
        public SkeletonAnimation Animation => skeletonAnimation;
        private SpineAnimancerDriver driver;
        public SpineAnimancerDriver Driver { get { EnsureInitialized(); return driver; } }
        public string CurrentAnimationName => driver?.CurrentState?.SpineAnimation.Name;
        public float CurrentAnimationDurationSeconds => driver?.CurrentState?.Length ?? 0;
        public float PlaybackSpeed { get => Driver.PlaybackSpeed; set => Driver.PlaybackSpeed = value; }

        public void Configure(CharacterAnimationProfile value, SkeletonAnimation renderer)
        {
            if (profile == value && skeletonAnimation == renderer) return;
            // 重配会取消旧代回调；复用 Animator，避免 Destroy 的帧末延迟误删新图的输出目标。
            var previous = driver;
            driver = null;
            profile = value;
            skeletonAnimation = renderer;
            previous?.Dispose(false);
        }

        private void Start() { if (driver?.CurrentState == null) Play(CharacterMotion.Idle); }
        private void Update() => driver?.Tick(Mathf.Min(Time.unscaledDeltaTime, SpineAnimancerDriver.MaximumAnimationStepSeconds));
        private void LateUpdate() => driver?.RenderMesh();
        private void OnDestroy() { driver?.Dispose(); driver = null; }

        public void SetFacing(bool left)
        {
            EnsureInitialized();
            // 只翻转骨骼，不翻转逻辑根、碰撞或 UI。
            skeletonAnimation.Skeleton.FlipX = left;
        }

        public void Play(CharacterMotion motion) => Play(motion, true);

        public CharacterAnimationPlayback Play(CharacterMotion motion, bool restart)
        {
            EnsureInitialized();
            return driver.Play(motion, restart);
        }

        public void SetPaused(bool paused) => Driver.SetPaused(paused);
        public void AdvanceAnimation(float seconds)
        {
            EnsureInitialized();
            driver.Tick(seconds);
            // 动画事件可以同步重配／销毁角色；只渲染回调结束后仍存在的当前播放器。
            driver?.RenderMesh();
        }

        private void EnsureInitialized()
        {
            if (!profile || !skeletonAnimation)
                throw new InvalidOperationException("SpineCharacterView 需要动作配置和 SkeletonAnimation 子对象");
            skeletonAnimation.Initialize(false);
            if (skeletonAnimation.AnimationState == null)
                throw new InvalidOperationException($"{profile.DisplayName} ({profile.CharacterId}) 骨骼初始化失败");
            if (driver == null) driver = new SpineAnimancerDriver(gameObject, skeletonAnimation, profile);
        }
    }
}
