using System.Collections.Generic;

namespace ATFramework.Battle.Content
{
    /// <summary>可选扩展能力与 Buff 样例；仅生成目录内容，不给旧样例角色自动授予技能。</summary>
    public static class BattleSampleContent
    {
        /// <summary>样例冰弹的稳定能力 ID；接入目录后仍须显式授予角色。</summary>
        public const string FrostAbilityId = "frost";
        /// <summary>样例治疗术的稳定能力 ID。</summary>
        public const string HealAbilityId = "heal";
        /// <summary>样例毒刺的稳定能力 ID，与它施加的中毒 Buff ID 分开。</summary>
        public const string PoisonAbilityId = "poison";
        /// <summary>样例中毒的稳定 Buff 定义 ID（Independent 策略，多次施加各自独立实例）。</summary>
        public const string PoisonBuffId = "sample.poison";

        /// <summary>
        /// 创建冰弹、治疗术和毒刺的可选能力列表；数值统一存放于能力宿主 BattleEffectParameters。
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
                    new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec(PoisonBuffId)) },
                    8,
                    "status"
                )
            };
        }

        /// <summary>
        /// 创建每 30 逻辑 AT 跳一次、共三跳、总时长 90 AT 的中毒 Buff 定义；
        /// 采用 Independent 策略保留“每次施加独立实例”语义。
        /// </summary>
        public static IReadOnlyList<BattleBuffDefinition> CreateBuffs()
        {
            return new[]
            {
                new BattleBuffDefinition(
                    PoisonBuffId,
                    durationKind: BattleBuffDurationKind.FixedAt,
                    durationAt: 90,
                    stackPolicy: BattleBuffStackPolicy.Independent,
                    maxLayers: 2,
                    tickIntervalAt: 30,
                    tickCount: 3,
                    tags: new[] { "demo.debuff" },
                    tickEffects: new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()) },
                    tickParameters: new BattleEffectParameters(baseValue: 6)
                )
            };
        }
    }
}
