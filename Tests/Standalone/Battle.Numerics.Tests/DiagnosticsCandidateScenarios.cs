#if BATTLE_NUMERICS_DIAGNOSTICS && NUMERICS_CURRENT_CORE
using System;
using System.Collections.Generic;
using ATFramework.Battle;

namespace ATFramework.Tests.BattleNumerics
{
    /// <summary>实编当前共同 Core，以真实 Runtime 候选验证缓存命中和 Buff 失效重算的统计边界。</summary>
    internal static class DiagnosticsCandidateScenarios
    {
        /// <summary>仅供本测试授权的自身增益技能标识。</summary>
        private const string AbilityId = "diagnostics.apply";

        /// <summary>含两个独立精确提升乘区的增益定义标识。</summary>
        private const string BuffId = "diagnostics.large";

        /// <summary>准备与预热均在统计外完成，测量作用域只包真实 Runtime.Evaluate 调用。</summary>
        internal static void Run()
        {
            var runtime = CreateRuntime();
            var initial = runtime.ReadSnapshot();
            var actorId = initial.DecisionActorId.Value;
            var decisionToken = initial.DecisionToken.Value;
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                var preview = runtime.Evaluate(BattleActionIntent.UseAbility(actorId, decisionToken, BattleAbilityIds.Wait));
                NumericAssert.True(preview.IsValid && preview.Candidate.IsAvailable, "real cache-hit candidate is valid");
                NumericAssert.Equal(0L, scope.Snapshot.AttributeEvaluationCount, "warm cache creates no recomputations");
                NumericAssert.Equal(0L, scope.Snapshot.ExactFallbackCount, "warm cache performs no rational promotion");
            }

            var intent = BattleActionIntent.UseAbility(actorId, decisionToken, AbilityId);
            for (var repetition = 0; repetition < 2; repetition++)
            {
                using (var scope = BattleNumericsDiagnostics.BeginScope())
                {
                    var preview = runtime.Evaluate(intent);
                    NumericAssert.True(preview.IsValid && preview.Candidate.IsAvailable, "real Buff candidate is valid");
                    NumericAssert.Equal(int.MaxValue, preview.Candidate.Step.Snapshot.GetActor(actorId).Attributes.Attack,
                        "candidate executes actual large modifiers");
                    var statistics = scope.Snapshot;
                    NumericAssert.Equal(1L, statistics.AttributeEvaluationCount, "one actual candidate cache miss");
                    NumericAssert.Equal(11L, statistics.EvaluatedAttributeCount, "candidate recomputes complete catalog");
                    NumericAssert.Equal(2L, statistics.ExactFallbackCount, "candidate has two actual promotions");
                    NumericAssert.Equal(1L, statistics.BigIntegerAttributeCount, "promotions belong to one attribute");
                    NumericAssert.Equal(190, statistics.MaximumNumeratorBits, "candidate observes actual rational product");
                    Console.WriteLine("PASS NUM-DIAG Runtime.Evaluate: recomputations=" + statistics.AttributeEvaluationCount
                        + ", promotions=" + statistics.ExactFallbackCount
                        + ", large_attributes=" + statistics.BigIntegerAttributeCount
                        + ", numerator_bits=" + statistics.MaximumNumeratorBits
                        + ", denominator_bits=" + statistics.MaximumDenominatorBits);
                }

                var authority = runtime.ReadSnapshot();
                NumericAssert.Equal(0, authority.GetActor(actorId).Buffs.Count, "preview does not install authoritative Buff");
                NumericAssert.Equal(initial.GetActor(actorId).Attributes.Attack, authority.GetActor(actorId).Attributes.Attack,
                    "preview does not replace authoritative cache");
            }
        }

        /// <summary>构造有完整内置目录和单项真实 Buff 技能的两角色战斗，预热当前决策快照。</summary>
        private static BattleRuntime CreateRuntime()
        {
            var buff = new BattleBuffDefinition(BuffId, modifiers: DiagnosticsScenarios.LargeModifiers());
            var features = new BattleFeatureSet(new BattleBuffCatalog(new[] { buff }));
            var abilities = new List<BattleAbilityDefinition>(BattleBuiltInAbilities.Create())
            {
                new BattleAbilityDefinition(AbilityId, "诊断增益",
                    new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                    new BattleTimingDefinition(60),
                    new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec(BuffId)) })
            };
            var grants = new[] { BattleAbilityIds.Wait, AbilityId };
            var definition = new BattleDefinition(new[]
            {
                new ActorDefinition(1, "诊断来源", BattleTeam.Player, 100, 40, 100, 50, 10, 20, 100, 5, 3,
                    abilities: grants),
                new ActorDefinition(2, "诊断对手", BattleTeam.Enemy, 100, 0, 20, 0, 5, 5, 100, 5, 3)
            }, abilities: abilities, features: features);
            var initial = new BattleInitialSnapshot(definition, new[]
            {
                new ActorInitialState(1, new BattlePoint(0, 0), 100, 40),
                new ActorInitialState(2, new BattlePoint(2, 0), 100, 0, 1000)
            }, BattleOpening.Preemptive);
            var runtime = BattleRuntime.Create(initial, new OpenSpace());
            runtime.Advance();
            return runtime;
        }

        /// <summary>确定性的空旷测试场地，仅验证数值 hook 接线，不模拟 Unity 寻路。</summary>
        private sealed class OpenSpace : IBattleSpace
        {
            /// <summary>测试期间静态场地保持同一版本。</summary>
            public long MapVersion => 0;

            /// <summary>返回包含真实起终点的直线完整路径。</summary>
            public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
            {
                return new BattlePathResult(BattlePathStatus.Complete, new[] { start, destination });
            }

            /// <summary>固定测试点均位于空旷场地内，角色占位仍由核心校验。</summary>
            public bool IsPointWalkable(BattlePoint point, double actorRadius)
            {
                return true;
            }

            /// <summary>空旷场地不为固定测试路径添加静态障碍。</summary>
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
            {
                return true;
            }

            /// <summary>固定双方之间没有阻断视线的墙体。</summary>
            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            {
                return true;
            }
        }
    }
}
#endif
