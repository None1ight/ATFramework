using System.Collections.Generic;

namespace ATFramework.Battle.Content
{
    /// <summary>可选扩展样例；只注册内容，不给旧样例角色自动授予新技能。</summary>
    public static class BattleSampleContent
    {
        public const string FrostAbilityId = "frost";
        public const string HealAbilityId = "heal";
        public const string PoisonAbilityId = "poison";
        public const string PoisonStatusId = "sample.poison";
        public static IReadOnlyList<BattleAbilityDefinition> CreateAbilities()
        {
            return new[]
            {
                new BattleAbilityDefinition(
                    FrostAbilityId,
                    "冰弹",
                    new BattleTargetingDefinition(BattleTargetKind.GroundCircle, range: 6, radius: 1.8),
                    new BattleTimingDefinition(100, 20),
                    new[] { BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec(6)) },
                    8,
                    "frost"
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
                    new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec(35)) },
                    6,
                    "heal"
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

        /// <summary>周期以逻辑 AT 计算；伤害仍由标准效果和状态提交链路执行。</summary>
        public static IReadOnlyList<BattleStatusDefinition> CreateStatuses()
        {
            return new[]
            {
                new BattleStatusDefinition(
                    PoisonStatusId,
                    "中毒",
                    30,
                    3,
                    new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec(6)) },
                    maxStacks: 2
                )
            };
        }
    }
}
