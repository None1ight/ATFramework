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

        public void Configure(CharacterAnimationProfile value, SkeletonAnimation renderer)
        {
            profile = value;
            skeletonAnimation = renderer;
        }

        private void Start() => Play(CharacterMotion.Idle);

        public void SetFacing(bool left)
        {
            EnsureInitialized();
            // 只翻转骨骼，不翻转逻辑根、碰撞或 UI。
            skeletonAnimation.Skeleton.FlipX = left;
        }

        public void Play(CharacterMotion motion)
        {
            EnsureInitialized();
            var binding = profile.Find(motion);
            if (binding == null)
                throw new InvalidOperationException($"{profile.DisplayName} ({profile.CharacterId}) 未配置动作 {motion}");
            if (skeletonAnimation.Skeleton.Data.FindAnimation(binding.Animation) == null)
                throw new InvalidOperationException($"{profile.DisplayName} ({profile.CharacterId}) 缺少动画 {binding.Animation}");

            var entry = skeletonAnimation.AnimationState.SetAnimation(0, binding.Animation, binding.Loop);
            entry.MixDuration = profile.MixDuration;
            entry.TimeScale = binding.Speed;
        }

        private void EnsureInitialized()
        {
            if (!profile || !skeletonAnimation)
                throw new InvalidOperationException("SpineCharacterView 需要动作配置和 SkeletonAnimation 子对象");
            skeletonAnimation.Initialize(false);
            if (skeletonAnimation.AnimationState == null)
                throw new InvalidOperationException($"{profile.DisplayName} ({profile.CharacterId}) 骨骼初始化失败");
        }
    }
}
