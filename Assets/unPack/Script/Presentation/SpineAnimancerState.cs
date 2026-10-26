using Animancer;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace ATFramework.Presentation
{
    /// <summary>Animancer 的真实状态节点负责时钟、速度和淡变；Spine 时间线由驱动器采样。</summary>
    public sealed class SpineAnimancerState : AnimancerState
    {
        public Spine.Animation SpineAnimation { get; }
        public CharacterMotion Motion { get; }
        public override float Length => SpineAnimation.Duration;
        public override bool IsLooping { get; }

        public SpineAnimancerState(CharacterMotionBinding binding, Spine.Animation animation)
        {
            Motion = binding.Motion;
            SpineAnimation = animation;
            IsLooping = binding.Loop;
            Key = binding.Motion;
        }

        protected override void CreatePlayable(out Playable playable)
        {
            // 该节点没有 Unity Clip，不伪造骨骼曲线。AnimationMixerPlayable 仅承载原生图时钟。
            playable = AnimationMixerPlayable.Create(Root.Graph, 0);
        }

        public override string ToString() => Motion + " / " + SpineAnimation.Name;
    }
}
