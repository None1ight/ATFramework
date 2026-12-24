using System.Collections.Generic;

namespace ATFramework.Battle.Content
{
    /// <summary>可选扩展能力与状态样例；仅生成目录内容，不给旧样例角色自动授予技能。</summary>
    public static class BattleSampleContent
    {
        /// <summary>样例冰弹的稳定能力 ID；接入目录后仍须显式授予角色。</summary>
        public const string FrostAbilityId = "frost";
        /// <summary>样例治疗术的稳定能力 ID。</summary>
        public const string HealAbilityId = "heal";
        /// <summary>样例毒刺的稳定能力 ID，与它施加的状态 ID 分开。</summary>
        public const string PoisonAbilityId = "poison";
        /// <summary>样例中毒的稳定状态定义 ID，多次施加分别产生实例编号。</summary>
        public const string PoisonStatusId = "sample.poison";

        /// <summary>
        /// 创建冰弹、治疗术和毒刺的可选能力列表；调用方负责合并目录并显式授予角色。
        /// </summary>
        public static IReadOnlyList<BattleAbilityDefinition> CreateAbilities()
        {
            return new[]
            {
                new BattleAbilityDefinition(
                    FrostAbilityId,
                    "冰弹",
                    new BattleTargetingDefinition(BattleTargetKind.GroundCircle, range: 6, radius: 1.8),
                    new BattleTimingDefinition(100, 20),
                    new[] { BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec()) },
                    8,
                    "frost",
                    new BattleEffectParameters(baseValue: 6)
                ),
                new BattleAbilityDefinition(
                    HealAbilityId,
                    "治疗术",
                    new BattleTargetingDefinition(
                        BattleTargetKind.SingleActor,
                        BattleTargetRelation.Self | BattleTargetRelation.Ally,
                        range: 6
                    ),
                    new BattleTimingDefinition(80),
                    new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) },
                    6,
                    "heal",
                    new BattleEffectParameters(baseValue: 35)
                ),
                new BattleAbilityDefinition(
                    PoisonAbilityId,
                    "毒刺",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 6),
                    new BattleTimingDefinition(100),
                    new[] { BattleEffectDefinition.FromSpec(new BattleApplyStatusSpec(PoisonStatusId)) },
                    8,
                    "status"
                )
            };
        }

        /// <summary>
        /// 创建每 30 逻辑 AT 跳一次、共三跳的中毒定义；每跳固定伤害按实例层数放大，最多两层。
        /// </summary>
        public static IReadOnlyList<BattleStatusDefinition> CreateStatuses()
        {
            return new[]
            {
                new BattleStatusDefinition(
                    PoisonStatusId,
                    "中毒",
                    30,
                    3,
                    new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()) },
                    maxStacks: 2,
                    tickParameters: new BattleEffectParameters(baseValue: 6)
                )
            };
        }
    }
}
