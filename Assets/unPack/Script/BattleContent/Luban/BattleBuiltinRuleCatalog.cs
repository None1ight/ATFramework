using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Battle.Content
{
    /// <summary>
    /// 内置上下文规则与反应规则目录：将原先拆散在 ContextRule / ReactionRule 两张 Excel 表及多态 Condition DSL 中的规则逻辑
    /// 收口为强类型纯 C# 不可变目录；Buff 与 Relic 表仍通过稳定规则 ID 引用。
    /// </summary>
    public static class BattleBuiltinRuleCatalog
    {
        /// <summary>全部内置上下文规则（按稳定规则 ID 索引）。</summary>
        public static IReadOnlyDictionary<string, BattleContextRule> ContextRules { get; } = CreateContextRules();

        /// <summary>全部内置反应规则（按稳定规则 ID 索引）。</summary>
        public static IReadOnlyDictionary<string, BattleReactionRule> ReactionRules { get; } = CreateReactionRules();

        /// <summary>按稳定规则 ID 尝试查找内置上下文规则。</summary>
        public static bool TryGetContextRule(string ruleId, out BattleContextRule rule)
        {
            if (string.IsNullOrWhiteSpace(ruleId))
            {
                rule = null;
                return false;
            }

            return ContextRules.TryGetValue(ruleId, out rule);
        }

        /// <summary>按稳定规则 ID 尝试查找内置反应规则。</summary>
        public static bool TryGetReactionRule(string ruleId, out BattleReactionRule rule)
        {
            if (string.IsNullOrWhiteSpace(ruleId))
            {
                rule = null;
                return false;
            }

            return ReactionRules.TryGetValue(ruleId, out rule);
        }

        private static IReadOnlyDictionary<string, BattleContextRule> CreateContextRules()
        {
            var rules = new Dictionary<string, BattleContextRule>(StringComparer.Ordinal)
            {
                {
                    "sample.burn.multiplier",
                    new BattleContextRule(
                        "sample.burn.multiplier",
                        15000,
                        false,
                        "",
                        0,
                        new[]
                        {
                            new BattleFactCondition(
                                BattleObservationActor.Target,
                                BattleObservationMoment.Before,
                                requiredTag: "burning"
                            )
                        },
                        "BuiltinRuleCatalog/ContextRule/sample.burn.multiplier"
                    )
                },
                {
                    "demo.guard.incoming",
                    new BattleContextRule(
                        "demo.guard.incoming",
                        5000,
                        true,
                        "",
                        0,
                        Array.Empty<BattleFactCondition>(),
                        "BuiltinRuleCatalog/ContextRule/demo.guard.incoming"
                    )
                }
            };
            return new ReadOnlyDictionary<string, BattleContextRule>(rules);
        }

        private static IReadOnlyDictionary<string, BattleReactionRule> CreateReactionRules()
        {
            var rules = new Dictionary<string, BattleReactionRule>(StringComparer.Ordinal)
            {
                {
                    "sample.heal.on.hit",
                    new BattleReactionRule(
                        "sample.heal.on.hit",
                        BattleReactionTrigger.DamageTaken,
                        BattleReactionTarget.Self,
                        new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) },
                        new[]
                        {
                            new BattleFactCondition(
                                BattleObservationActor.Owner,
                                BattleObservationMoment.After,
                                hpBelowBp: 10000
                            )
                        },
                        0,
                        10000,
                        3,
                        10,
                        true,
                        false,
                        0,
                        "BuiltinRuleCatalog/ReactionRule/sample.heal.on.hit",
                        cooldown: BattleDuration.FromTicks(10),
                        parameters: new BattleEffectParameters(2, 10000, 1)
                    )
                },
                {
                    "sample.crit.burn",
                    new BattleReactionRule(
                        "sample.crit.burn",
                        BattleReactionTrigger.CriticalDamageDealt,
                        BattleReactionTarget.EventTarget,
                        new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("sample.burn")) },
                        Array.Empty<BattleFactCondition>(),
                        0,
                        2500,
                        -1,
                        0,
                        true,
                        false,
                        0,
                        "BuiltinRuleCatalog/ReactionRule/sample.crit.burn",
                        cooldown: BattleDuration.FromTicks(0),
                        parameters: new BattleEffectParameters(0, 10000, 1)
                    )
                },
                {
                    "demo.thorns.on.hit",
                    new BattleReactionRule(
                        "demo.thorns.on.hit",
                        BattleReactionTrigger.DamageTaken,
                        BattleReactionTarget.EventSource,
                        new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()) },
                        Array.Empty<BattleFactCondition>(),
                        0,
                        10000,
                        -1,
                        0,
                        true,
                        false,
                        0,
                        "BuiltinRuleCatalog/ReactionRule/demo.thorns.on.hit",
                        cooldown: BattleDuration.FromTicks(0),
                        parameters: new BattleEffectParameters(6, 10000, 1)
                    )
                }
            };
            return new ReadOnlyDictionary<string, BattleReactionRule>(rules);
        }
    }
}
