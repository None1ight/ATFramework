using System;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;

namespace ATFramework.Tests.BattleExtensions
{
    /// <summary>通过独立程序集验证公开后处理扩展端口、所有效果入口及候选事务边界。</summary>
    public static class BattlePostProcessorScenarios
    {
        public static void RunAll()
        {
            OrderedPipelineKeepsReadOnlyInputsAndPreviewParity();
            PostProcessingPrecedesContextAndCriticalWithoutChangingRandomStream();
            ExistingBuffKeySelectsOnlyMatchingConfiguration();
            CustomTypedAndLegacyProcessorsUsePostPipeline();
            InvalidRegistrationsAndConfigurationFailBeforeSpace();
            EveryStageRejectsInvalidResultsAtomically();
            WholeWaveOutcomeLimitCannotBeBypassed();
            BuffLifecycleAndLegacyStatusSharePipeline();
            EventAmountReactionSharesPipelineAndAttribution();
            DelayedPostProcessorFaultRollsBackTick();
            CancelledOutcomeDoesNotCreateFacts();
            Console.WriteLine("PASS 后处理扩展 11 组场景（含非法结果矩阵）");
        }

        public static void PostProcessingPrecedesContextAndCriticalWithoutChangingRandomStream()
        {
            var registration = BattleEffectPostProcessorRegistration.Create("physical-bonus", BattleEffectIds.PhysicalDamage,
                new Transform<BattlePhysicalDamageSpec>((context, spec, outcomes) =>
                    new BattleEffectOutcome[]
                    {
                        new BattleDamageOutcome(context.Target.ActorId, ((BattleDamageOutcome)outcomes[0]).Amount + 3)
                    }));
            var features = new BattleFeatureSet(contributions: new[]
            {
                new BattleActorContribution(1, BattleSourceIdentity.Environment("critical"), "critical", modifiers: new[]
                {
                    new BattleAttributeModifier(BattleAttributeId.CritRate, BattleModifierOperation.Override, 10000, "crit-rate", "critical"),
                    new BattleAttributeModifier(BattleAttributeId.CritMultiplier, BattleModifierOperation.Override, 20000, "crit-mul", "critical")
                }),
                Contribution(3, contextRules: new[] { new BattleContextRule("half", 5000, incoming: true) })
            });
            var ability = Ability(BattleEffectDefinition.FromSpec(new BattlePhysicalDamageSpec()));
            var runtime = Ready(new BattleEffectRegistry(postProcessors: new[] { registration }), new[] { ability }, features);
            var control = Ready(new BattleEffectRegistry(), new[] { ability }, features);
            var randomBefore = runtime.ReadSnapshot().RandomState;
            var preview = runtime.Evaluate(Intent(runtime));
            Require(preview.IsValid, "包含暴击的后处理候选合法");
            Equal(randomBefore, runtime.ReadSnapshot().RandomState, "后处理候选不推进权威随机流");
            var reply = runtime.Submit(Intent(runtime));
            var baseline = control.Submit(Intent(control));
            Require(reply.Accepted && baseline.Accepted, "对照及后处理均可提交");
            Equal(982, reply.Step.Snapshot.GetActor(3).Hp, "((20-5)+3)*50%*200%=18");
            Require(reply.Step.Batch.CombatFacts.Single().IsCritical, "暴击归属仍保留");
            Equal(preview.Candidate.Snapshot.GetActor(3).Hp, reply.Step.Snapshot.GetActor(3).Hp, "暴击候选提交一致");
            Equal(baseline.Step.Snapshot.RandomState, reply.Step.Snapshot.RandomState, "纯后处理不增加随机抽样");
            Equal(baseline.Step.Snapshot.RandomWordsConsumed, reply.Step.Snapshot.RandomWordsConsumed, "随机字消耗一致");
        }

        public static void OrderedPipelineKeepsReadOnlyInputsAndPreviewParity()
        {
            Require(typeof(Transform<BattleDirectDamageSpec>).Assembly != typeof(BattleRuntime).Assembly,
                "后处理器必须在核心外部程序集验证");
            var registrations = new List<BattleEffectPostProcessorRegistration>
            {
                DamagePost("z-last", amount => amount + 5, 10),
                DamagePost("first", amount => amount + 3, 20),
                DamagePost("a-multiply", amount => amount * 2, 10)
            };
            var registry = new BattleEffectRegistry(postProcessors: registrations);
            registrations.Clear();
            var runtime = Ready(registry, new[] { Ability(Damage(10)) });
            var before = runtime.ReadSnapshot();
            var intent = Intent(runtime);
            var preview = runtime.Evaluate(intent);
            Require(preview.IsValid && preview.Candidate.IsAvailable, "整条后处理链可预览");
            Equal(969, preview.Candidate.Snapshot.GetActor(3).Hp, "(10+3)*2+5，稳定排序且读取副本");
            Equal(before.StateRevision, runtime.ReadSnapshot().StateRevision, "预览不写修订");
            Equal(1000, runtime.ReadSnapshot().GetActor(3).Hp, "预览不写真实 HP");
            var reply = runtime.Submit(intent);
            Require(reply.Accepted, "后处理后可提交");
            Equal(preview.Candidate.Snapshot.GetActor(3).Hp, reply.Step.Snapshot.GetActor(3).Hp, "预览和提交一致");
            Equal(31, reply.Step.Batch.CombatFacts.Single().RequestedAmount, "事实记录最终请求量");

            var reversed = new BattleEffectRegistry(postProcessors: new[]
            {
                DamagePost("a-multiply", amount => amount * 2, 10),
                DamagePost("first", amount => amount + 3, 20),
                DamagePost("z-last", amount => amount + 5, 10)
            });
            var repeated = Ready(reversed, new[] { Ability(Damage(10)) });
            Require(repeated.Submit(Intent(repeated)).Accepted, "换注册顺序仍可提交");
            Equal(969, repeated.ReadSnapshot().GetActor(3).Hp, "排序不依赖枚举输入次序");
        }

        public static void ExistingBuffKeySelectsOnlyMatchingConfiguration()
        {
            var registration = BattleEffectPostProcessorRegistration.CreateForKey(
                "double-poison", BattleBuffEffectIds.Apply, "poison", spec => spec.BuffId,
                new Transform<BattleApplyBuffSpec>((context, spec, outcomes) =>
                    new BattleEffectOutcome[] { new BattleApplyBuffOutcome(context.Target.ActorId, spec.BuffId, 2) })
            );
            var features = new BattleFeatureSet(new BattleBuffCatalog(new[]
            {
                new BattleBuffDefinition("poison", stackPolicy: BattleBuffStackPolicy.StackAndRefresh, maxLayers: 3),
                new BattleBuffDefinition("Poison", stackPolicy: BattleBuffStackPolicy.StackAndRefresh, maxLayers: 3)
            }));
            foreach (var key in new[] { "poison", "Poison" })
            {
                var runtime = Ready(new BattleEffectRegistry(postProcessors: new[] { registration }),
                    new[] { Ability(BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec(key))) }, features);
                Require(runtime.Submit(Intent(runtime)).Accepted, "按表字段施加 Buff");
                Equal(key == "poison" ? 2 : 1, runtime.ReadSnapshot().GetActor(3).Buffs.Single().Layers.Count,
                    "Key 使用序数精确比较，其他配置保持默认");
            }
        }

        public static void CustomTypedAndLegacyProcessorsUsePostPipeline()
        {
            var post = BattleEffectPostProcessorRegistration.Create("custom-double", CustomSpec.Id,
                new Transform<CustomSpec>((context, spec, outcomes) =>
                    new BattleEffectOutcome[] { new BattleDamageOutcome(context.Target.ActorId, ((BattleDamageOutcome)outcomes[0]).Amount * 2) }));
            var registry = BattleEffectRegistry.CreateWithProcessors(
                new[] { BattleEffectProcessorRegistration.Create(CustomSpec.Id, new CustomProcessor()) },
                postProcessors: new[] { post });
            var runtime = Ready(registry, new[] { Ability(BattleEffectDefinition.FromSpec(new CustomSpec())) });
            Require(runtime.Submit(Intent(runtime)).Accepted, "自定义 sealed Spec 精确绑定");
            Equal(986, runtime.ReadSnapshot().GetActor(3).Hp, "默认自定义 7 点后再翻倍");

            var legacy = new BattleEffectRegistry(new[] { new LegacyDamageHandler() }, false,
                new[] { DamagePost("legacy-double", amount => amount * 2) });
            var oldRuntime = Ready(legacy, new[] { Ability(new BattleEffectDefinition(BattleEffectIds.DirectDamage, 10)) },
                includeBuiltIns: false);
            Require(oldRuntime.Submit(Intent(oldRuntime)).Accepted, "旧 handler 内置投影也可接后处理");
            Equal(982, oldRuntime.ReadSnapshot().GetActor(3).Hp, "旧 handler 的 9 点结果再翻倍");
        }

        public static void InvalidRegistrationsAndConfigurationFailBeforeSpace()
        {
            var registration = DamagePost("unique", amount => amount);
            ExpectPreparation(() => new BattleEffectRegistry(postProcessors: new[] { registration, registration }));
            ExpectPreparation(() => new BattleEffectRegistry(postProcessors: new BattleEffectPostProcessorRegistration[] { null }));
            ExpectPreparation(() => new BattleEffectRegistry(includeBuiltIns: false, postProcessors: new[] { registration }));
            ExpectPreparation(() => BattleEffectPostProcessorRegistration.Create<BattleDirectDamageSpec>("bad id", BattleEffectIds.DirectDamage, null));
            ExpectPreparation(() => BattleEffectPostProcessorRegistration.Create("mismatch", BattleEffectIds.Heal,
                new Transform<BattleDirectDamageSpec>((context, spec, outcomes) => outcomes)));
            ExpectPreparation(() => BattleEffectPostProcessorRegistration.CreateForKey<BattleDirectDamageSpec>(
                "missing-key", BattleEffectIds.DirectDamage, "", spec => "", null));
            var wrongCustom = BattleEffectPostProcessorRegistration.Create("wrong-custom", CustomSpec.Id,
                new Transform<OtherCustomSpec>((context, spec, outcomes) => outcomes));
            ExpectPreparation(() => BattleEffectRegistry.CreateWithProcessors(
                new[] { BattleEffectProcessorRegistration.Create(CustomSpec.Id, new CustomProcessor()) },
                postProcessors: new[] { wrongCustom }));

            var invalid = BattleEffectPostProcessorRegistration.Create("reject-schema", BattleEffectIds.DirectDamage,
                new Transform<BattleDirectDamageSpec>((context, spec, outcomes) => outcomes,
                    spec => throw new BattlePreparationException("演示字段不合法")));
            var space = new OpenSpace();
            ExpectPreparation(() => Create(new BattleEffectRegistry(postProcessors: new[] { invalid }),
                new[] { Ability(Damage(10)) }, null, space));
            Equal(0, space.QueryCount, "后处理 schema 在空间准备前拒绝");

            var nullKey = BattleEffectPostProcessorRegistration.CreateForKey("null-key", BattleEffectIds.DirectDamage,
                "a", spec => (string)null,
                new Transform<BattleDirectDamageSpec>((context, spec, outcomes) => outcomes));
            ExpectPreparation(() => Create(new BattleEffectRegistry(postProcessors: new[] { nullKey }),
                new[] { Ability(Damage(10)) }, null, new OpenSpace()));
            ExpectPreparation(() => Create(new BattleEffectRegistry(),
                new[] { Ability(BattleEffectDefinition.FromSpec(new BattleEventAmountSpec(heal: true))) }, null, new OpenSpace()));
        }

        public static void EveryStageRejectsInvalidResultsAtomically()
        {
            var invalidResults = new Func<int, IReadOnlyList<BattleEffectOutcome>>[]
            {
                target => null,
                target => new BattleEffectOutcome[] { null },
                target => new BattleEffectOutcome[] { new BattleDamageOutcome(1, 1) },
                target => new BattleEffectOutcome[] { new BattleDamageOutcome(target, -1) },
                target => new BattleEffectOutcome[] { new BattleHealOutcome(target, -1) },
                target => new BattleEffectOutcome[] { new UnsupportedOutcome(target) },
                target => new BattleEffectOutcome[] { new BattleApplyBuffOutcome(target, "absent") },
                target => new BattleEffectOutcome[] { new BattleRemoveBuffOutcome(target, "") },
                target => new BattleEffectOutcome[] { new BattleReleaseSourceOutcome(target, "") },
                target => Enumerable.Range(0, 257).Select(index => (BattleEffectOutcome)new BattleDamageOutcome(target, 1)).ToArray()
            };
            foreach (var invalid in invalidResults)
            {
                foreach (var evaluate in new[] { true, false })
                {
                    var fail = BattleEffectPostProcessorRegistration.Create("bad-stage", BattleEffectIds.DirectDamage,
                        new Transform<BattleDirectDamageSpec>((context, spec, outcomes) => invalid(context.Target.ActorId)), 100);
                    var rescue = DamagePost("cannot-hide-error", amount => 1);
                    var runtime = Ready(new BattleEffectRegistry(postProcessors: new[] { rescue, fail }),
                        new[] { Ability(new[] { BattleEffectDefinition.Heal(5), Damage(10) }, ep: 7) });
                    var before = runtime.ReadSnapshot();
                    var intent = Intent(runtime, move: new BattlePoint(1, 0));
                    if (evaluate)
                    {
                        Require(!runtime.Evaluate(intent).IsValid, "非法阶段不能预览成功");
                    }
                    else
                    {
                        Require(!runtime.Submit(intent).Accepted, "非法阶段不能提交成功");
                    }

                    var after = runtime.ReadSnapshot();
                    Equal(BattlePhase.Faulted, after.Phase, "无效扩展明确停机");
                    Equal(before.GetActor(1).Ep, after.GetActor(1).Ep, "扣费回滚");
                    Equal(before.GetActor(1).Position, after.GetActor(1).Position, "移动回滚");
                    Equal(before.GetActor(3).Hp, after.GetActor(3).Hp, "前序治疗和伤害均不外泄");
                    Equal(before.At, after.At, "时间不推进");
                }
            }
        }

        public static void WholeWaveOutcomeLimitCannotBeBypassed()
        {
            var post = BattleEffectPostProcessorRegistration.Create("expand", BattleEffectIds.DirectDamage,
                new Transform<BattleDirectDamageSpec>((context, spec, outcomes) => Enumerable.Range(0, 129)
                    .Select(index => (BattleEffectOutcome)new BattleDamageOutcome(context.Target.ActorId, 1)).ToArray()));
            var runtime = Ready(new BattleEffectRegistry(postProcessors: new[] { post }),
                new[] { Ability(new[] { Damage(1), Damage(1) }) });
            Require(!runtime.Submit(Intent(runtime)).Accepted, "两个合法局部结果也不能突破整波 256 上限");
            Equal(1000, runtime.ReadSnapshot().GetActor(3).Hp, "越界整波不部分落地");
        }

        public static void BuffLifecycleAndLegacyStatusSharePipeline()
        {
            var features = new BattleFeatureSet(new BattleBuffCatalog(new[]
            {
                new BattleBuffDefinition("poison", tickIntervalAt: 10, tickCount: 1,
                    onApplyEffects: new[] { Damage(4) }, tickEffects: new[] { Damage(7) })
            }), contributions: new[]
            {
                Contribution(3, contextRules: new[] { new BattleContextRule("half", 5000, incoming: true) })
            });
            var registry = new BattleEffectRegistry(postProcessors: new[] { DamagePost("plus-three", amount => amount + 3) });
            var runtime = Ready(registry,
                new[] { Ability(BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("poison"))) }, features);
            Require(runtime.Submit(Intent(runtime)).Accepted, "Buff 施加可提交");
            Equal(997, runtime.ReadSnapshot().GetActor(3).Hp, "OnApply 先 (4+3) 再乘 50% 并取整");
            var tick = runtime.Advance();
            Equal(10L, tick.Snapshot.At, "首跳执行");
            Equal(992, tick.Snapshot.GetActor(3).Hp, "Tick 先 (7+3) 再乘 50%");
            Require(tick.Batch.CombatFacts.Single().BuffInstanceId.HasValue, "后处理保留 Tick 实例身份");

            var stackedFeatures = new BattleFeatureSet(new BattleBuffCatalog(new[]
            {
                new BattleBuffDefinition("stacked-poison", stackPolicy: BattleBuffStackPolicy.StackAndRefresh, maxLayers: 3,
                    tickIntervalAt: 10, tickCount: 1, tickEffects: new[] { Damage(7) })
            }), contributions: new[]
            {
                Contribution(3, contextRules: new[] { new BattleContextRule("half", 5000, incoming: true) })
            });
            var stacked = Ready(registry, new[]
            {
                new BattleAbilityDefinition("post.test", "后处理验证",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, 6),
                    new BattleTimingDefinition(recoveryAt: 100),
                    new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("stacked-poison")) },
                    parameters: new BattleEffectParameters(stacks: 2))
            }, stackedFeatures);
            Require(stacked.Submit(Intent(stacked)).Accepted, "多层周期 Buff 可施加");
            var stackedTick = stacked.Advance();
            Equal(990, stackedTick.Snapshot.GetActor(3).Hp, "两层周期 Buff 分别经后处理 (7+3)*2=20 再乘 50% 落地 10 伤害");
        }

        public static void EventAmountReactionSharesPipelineAndAttribution()
        {
            var reaction = new BattleReactionRule("steal", BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                new[] { BattleEffectDefinition.FromSpec(new BattleEventAmountSpec(heal: true)) },
                parameters: new BattleEffectParameters(scaleBp: 5000));
            var features = new BattleFeatureSet(contributions: new[] { Contribution(1, reactions: new[] { reaction }) });
            var registration = BattleEffectPostProcessorRegistration.Create("steal-bonus", BattleBuffEffectIds.EventAmount,
                new Transform<BattleEventAmountSpec>((context, spec, outcomes) =>
                {
                    Equal(10, context.Trigger.ActualHpLoss, "反应只读上下文携带真实损血");
                    return new BattleEffectOutcome[]
                    {
                        new BattleHealOutcome(context.Target.ActorId, ((BattleHealOutcome)outcomes[0]).Amount + 3)
                    };
                }));
            var runtime = Ready(new BattleEffectRegistry(postProcessors: new[] { registration }), new[] { Ability(Damage(10)) }, features);
            var preview = runtime.Evaluate(Intent(runtime));
            Require(preview.IsValid, "包含反应后处理的整链预览成功");
            Equal(48, preview.Candidate.Snapshot.GetActor(1).Hp, "吸血 10/2+3");
            Equal(40, runtime.ReadSnapshot().GetActor(1).Hp, "预览不治疗真实角色");
            var reply = runtime.Submit(Intent(runtime));
            Require(reply.Accepted, "吸血后处理提交成功");
            Equal(48, reply.Step.Snapshot.GetActor(1).Hp, "预览提交反应结果一致");
            Equal("steal", reply.Step.Batch.CombatFacts.Last().RuleId, "反应来源仍由落地链统一赋值");
        }

        public static void DelayedPostProcessorFaultRollsBackTick()
        {
            var registration = BattleEffectPostProcessorRegistration.Create("tick-fault", BattleEffectIds.DirectDamage,
                new Transform<BattleDirectDamageSpec>((context, spec, outcomes) =>
                {
                    if (context.At >= 10)
                    {
                        throw new InvalidOperationException("tick-fault");
                    }

                    return outcomes;
                }));
            var features = new BattleFeatureSet(new BattleBuffCatalog(new[]
            {
                new BattleBuffDefinition("poison", tickIntervalAt: 10, tickCount: 2, tickEffects: new[] { Damage(7) })
            }));
            var runtime = Ready(new BattleEffectRegistry(postProcessors: new[] { registration }),
                new[] { Ability(BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("poison"))) }, features);
            Require(runtime.Submit(Intent(runtime)).Accepted, "创建周期 Buff");
            var before = runtime.ReadSnapshot();
            var step = runtime.Advance();
            Equal(BattlePhase.Faulted, step.Snapshot.Phase, "周期后处理异常明确停机");
            Equal(before.At, step.Snapshot.At, "周期事务时间回滚");
            Equal(1000, step.Snapshot.GetActor(3).Hp, "周期伤害不外泄");
            Equal(2, step.Snapshot.GetActor(3).Buffs.Single().RemainingTicks, "周期次数不部分消费");
            Equal(0, step.Batch.CombatFacts.Count, "失败不发布部分战斗事实");
            Require(step.Batch.Events.Any(item => item.Diagnostic.Contains("tick-fault")), "故障可定位后处理器");
        }

        public static void CancelledOutcomeDoesNotCreateFacts()
        {
            var registration = BattleEffectPostProcessorRegistration.Create("cancel", BattleEffectIds.DirectDamage,
                new Transform<BattleDirectDamageSpec>((context, spec, outcomes) => Array.Empty<BattleEffectOutcome>()));
            var runtime = Ready(new BattleEffectRegistry(postProcessors: new[] { registration }), new[] { Ability(Damage(10)) });
            var reply = runtime.Submit(Intent(runtime));
            Require(reply.Accepted, "空结果仍表示已接纳行动");
            Equal(1000, reply.Step.Snapshot.GetActor(3).Hp, "取消结果不扣血");
            Equal(0, reply.Step.Batch.CombatFacts.Count, "取消结果不产生虚假伤害事实");
        }

        private static BattleEffectPostProcessorRegistration DamagePost(string id, Func<int, int> transform, int priority = 0)
        {
            return BattleEffectPostProcessorRegistration.Create(id, BattleEffectIds.DirectDamage,
                new Transform<BattleDirectDamageSpec>((context, spec, outcomes) =>
                {
                    var list = outcomes as IList<BattleEffectOutcome>;
                    Require(list != null && list.IsReadOnly, "每阶段输入必须是只读副本");
                    try
                    {
                        list.Clear();
                        throw new Exception("输入可被清空");
                    }
                    catch (NotSupportedException)
                    {
                    }

                    return outcomes.Select(outcome => (BattleEffectOutcome)new BattleDamageOutcome(
                        context.Target.ActorId, transform(((BattleDamageOutcome)outcome).Amount))).ToArray();
                }), priority);
        }

        private static BattleEffectDefinition Damage(int amount)
        {
            return BattleEffectDefinition.DirectDamage(amount);
        }

        private static BattleAbilityDefinition Ability(BattleEffectDefinition effect)
        {
            return Ability(new[] { effect });
        }

        private static BattleAbilityDefinition Ability(IEnumerable<BattleEffectDefinition> effects, int ep = 0)
        {
            return new BattleAbilityDefinition("post.test", "后处理验证",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, 6),
                new BattleTimingDefinition(recoveryAt: 100), effects, epCost: ep);
        }

        private static BattleActorContribution Contribution(int actorId,
            IEnumerable<BattleReactionRule> reactions = null, IEnumerable<BattleContextRule> contextRules = null)
        {
            return new BattleActorContribution(actorId, BattleSourceIdentity.Environment("post-tests"), "post-tests",
                reactions: reactions, contextRules: contextRules);
        }

        private static BattleRuntime Ready(BattleEffectRegistry registry, IEnumerable<BattleAbilityDefinition> abilities,
            BattleFeatureSet features = null, bool includeBuiltIns = true)
        {
            var runtime = Create(registry, abilities, features, new OpenSpace(), includeBuiltIns);
            runtime.Advance();
            Require(runtime.ReadSnapshot().DecisionToken.HasValue, "首个决策可用");
            return runtime;
        }

        private static BattleRuntime Create(BattleEffectRegistry registry, IEnumerable<BattleAbilityDefinition> abilities,
            BattleFeatureSet features, OpenSpace space, bool includeBuiltIns = true)
        {
            var catalog = includeBuiltIns ? BattleBuiltInAbilities.Create().ToList() : new List<BattleAbilityDefinition>();
            catalog.AddRange(abilities);
            var definition = new BattleDefinition(new[]
            {
                new ActorDefinition(1, "Caster", BattleTeam.Player, 100, 60, 20, 30, 5, 4, 100, 5, 5,
                    abilities: catalog.Select(item => item.AbilityId)),
                new ActorDefinition(3, "Enemy", BattleTeam.Enemy, 1000, 0, 20, 0, 5, 4, 100, 5, 5,
                    abilities: includeBuiltIns ? null : new[] { "post.test" })
            }, abilities: catalog, features: features);
            return BattleRuntime.Create(new BattleInitialSnapshot(definition, new[]
            {
                new ActorInitialState(1, new BattlePoint(0, 0), 40, 60),
                new ActorInitialState(3, new BattlePoint(2, 0), 1000, 0, 200)
            }, BattleOpening.Preemptive), space, registry);
        }

        private static BattleActionIntent Intent(BattleRuntime runtime, BattlePoint? move = null)
        {
            var state = runtime.ReadSnapshot();
            return BattleActionIntent.UseAbility(state.DecisionActorId.Value, state.DecisionToken.Value,
                "post.test", move, targetActorId: 3);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception(message);
            }
        }

        private static void Equal<T>(T expected, T actual, string message)
        {
            Require(EqualityComparer<T>.Default.Equals(expected, actual), message + ": expected=" + expected + " actual=" + actual);
        }

        private static void ExpectPreparation(Action action)
        {
            try
            {
                action();
            }
            catch (BattlePreparationException)
            {
                return;
            }

            throw new Exception("预期准备阶段拒绝");
        }

        private sealed class Transform<TSpec> : IBattleEffectPostProcessor<TSpec> where TSpec : BattleEffectSpec
        {
            private readonly Func<BattleEffectContext, TSpec, IReadOnlyList<BattleEffectOutcome>, IReadOnlyList<BattleEffectOutcome>> _transform;
            private readonly Action<TSpec> _validate;

            public Transform(Func<BattleEffectContext, TSpec, IReadOnlyList<BattleEffectOutcome>, IReadOnlyList<BattleEffectOutcome>> transform,
                Action<TSpec> validate = null)
            {
                _transform = transform;
                _validate = validate;
            }

            public void Validate(TSpec effect)
            {
                _validate?.Invoke(effect);
            }

            public IReadOnlyList<BattleEffectOutcome> Process(BattleEffectContext context, TSpec effect, IReadOnlyList<BattleEffectOutcome> outcomes)
            {
                return _transform(context, effect, outcomes);
            }
        }

        private sealed class CustomSpec : BattleEffectSpec
        {
            public const string Id = "post.custom";

            public CustomSpec() : base(Id)
            {
            }
        }

        private sealed class CustomProcessor : IBattleEffectProcessor<CustomSpec>
        {
            public void Validate(CustomSpec effect)
            {
            }

            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, CustomSpec effect)
            {
                return new BattleEffectOutcome[] { new BattleDamageOutcome(context.Target.ActorId, 7) };
            }
        }

        private sealed class OtherCustomSpec : BattleEffectSpec
        {
            public OtherCustomSpec() : base(CustomSpec.Id)
            {
            }
        }

        private sealed class LegacyDamageHandler : IBattleEffectHandler
        {
            public string EffectId => BattleEffectIds.DirectDamage;

            public void Validate(BattleEffectDefinition effect)
            {
            }

            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect)
            {
                return new BattleEffectOutcome[] { new BattleDamageOutcome(context.Target.ActorId, 9) };
            }
        }

        private sealed class UnsupportedOutcome : BattleEffectOutcome
        {
            public UnsupportedOutcome(int actorId) : base(actorId)
            {
            }
        }

        private sealed class OpenSpace : IBattleSpace
        {
            public int QueryCount { get; private set; }
            public long MapVersion => 1;

            public BattlePathResult FindPath(BattlePoint start, BattlePoint end, double radius)
            {
                QueryCount++;
                return new BattlePathResult(BattlePathStatus.Complete, new[] { start, end });
            }

            public bool IsPointWalkable(BattlePoint point, double radius)
            {
                QueryCount++;
                return point.IsFinite;
            }

            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius)
            {
                QueryCount++;
                return true;
            }

            public bool HasLineOfSight(BattlePoint start, BattlePoint end)
            {
                QueryCount++;
                return true;
            }
        }
    }
}
