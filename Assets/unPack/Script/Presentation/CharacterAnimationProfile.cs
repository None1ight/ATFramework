using System;
using Spine.Unity;
using UnityEngine;

namespace ATFramework.Presentation
{
    public enum CharacterMotion { Idle, Walk, Run, Attack, Hurt, Down, Victory, Skill }

    [Serializable]
    public sealed class CharacterMotionBinding
    {
        [InspectorLabel("动作状态")]
        public CharacterMotion Motion;
        [InspectorLabel("Spine 动画名")]
        public string Animation;
        [InspectorLabel("循环播放")]
        public bool Loop;
        [InspectorLabel("播放倍速")]
        [Min(0.01f)] public float Speed = 1;
        [InspectorLabel("视觉命中归一化时刻")]
        [Tooltip("视觉命中提示点，按原动作归一化时间填写；-1 表示未配置，不参与伤害结算。")]
        [Range(-1, 1)] public float VisualImpactNormalizedTime = -1;
    }

    [CreateAssetMenu(menuName = "ATFramework/Character Animation Profile")]
    public sealed class CharacterAnimationProfile : ScriptableObject
    {
        [Header("角色基础信息")]
        [InspectorLabel("角色标识")]
        public string CharacterId;
        [InspectorLabel("显示名称")]
        public string DisplayName;
        [InspectorLabel("Spine 骨骼数据")]
        public SkeletonDataAsset SkeletonData;
        [InspectorLabel("动作混合时长（秒）")]
        [Min(0)] public float MixDuration = 0.1f;

        [Header("动作映射")]
        [InspectorLabel("动作绑定列表")]
        public CharacterMotionBinding[] Motions = Array.Empty<CharacterMotionBinding>();

        public CharacterMotionBinding Find(CharacterMotion motion)
        {
            foreach (var binding in Motions)
                if (binding.Motion == motion) return binding;
            return null;
        }
    }
}
