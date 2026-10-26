using System;
using Spine.Unity;
using UnityEngine;

namespace ATFramework.Presentation
{
    public enum CharacterMotion { Idle, Walk, Run, Attack, Hurt, Down, Victory, Skill }

    [Serializable]
    public sealed class CharacterMotionBinding
    {
        public CharacterMotion Motion;
        public string Animation;
        public bool Loop;
        [Min(0.01f)] public float Speed = 1;
        [Tooltip("视觉命中提示点，按原动作归一化时间填写；-1 表示未配置，不参与伤害结算。")]
        [Range(-1, 1)] public float VisualImpactNormalizedTime = -1;
    }

    [CreateAssetMenu(menuName = "ATFramework/Character Animation Profile")]
    public sealed class CharacterAnimationProfile : ScriptableObject
    {
        public string CharacterId;
        public string DisplayName;
        public SkeletonDataAsset SkeletonData;
        [Min(0)] public float MixDuration = 0.1f;
        public CharacterMotionBinding[] Motions = Array.Empty<CharacterMotionBinding>();

        public CharacterMotionBinding Find(CharacterMotion motion)
        {
            foreach (var binding in Motions)
                if (binding.Motion == motion) return binding;
            return null;
        }
    }
}
