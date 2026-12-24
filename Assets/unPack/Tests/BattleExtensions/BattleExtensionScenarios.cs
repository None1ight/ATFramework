using System;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Battle.Content;

namespace ATFramework.Tests.BattleExtensions
{
    /// <summary>扩展代码与核心分别编译；只用公开 API 注册内容和处理器。</summary>
    public static class BattleExtensionScenarios
    {
        public static void RunAll()
        {
            Run(nameof(RegisteredDamageAndHeal), RegisteredDamageAndHeal);
            Run(nameof(PeriodicStatusHasFiniteLifetime), PeriodicStatusHasFiniteLifetime);
            Run(nameof(ExternalHandlerUsesControlledMutation), ExternalHandlerUsesControlledMutation);
            Run(nameof(FaultDoesNotPublishPartialEffects), FaultDoesNotPublishPartialEffects);
            Run(nameof(ContentAndGrantsAreFrozen), ContentAndGrantsAreFrozen);
            Run(nameof(BadCatalogsFailBeforePlay), BadCatalogsFailBeforePlay);
            Run(nameof(DelayedPluginFaultKeepsStateAtomic), DelayedPluginFaultKeepsStateAtomic);
            Run(nameof(TypedProcessorUsesExternalAssembly), TypedProcessorUsesExternalAssembly);
            Run(nameof(TypedRegistrationsRejectMissingAndDuplicate), TypedRegistrationsRejectMissingAndDuplicate);
            Run(nameof(TypedSpecMismatchFailsBeforeSpace), TypedSpecMismatchFailsBeforeSpace);
            Run(nameof(TypedBatchKeepsSnapshotAndDeathOrder), TypedBatchKeepsSnapshotAndDeathOrder);
            Run(nameof(LegacyHandlerCanOverrideProjectedBuiltIn), LegacyHandlerCanOverrideProjectedBuiltIn);
            Run(nameof(HostParameterizedEffectsAndValidation), HostParameterizedEffectsAndValidation);
        }
        private static void Run(string name, Action action) { action(); Console.WriteLine("PASS " + name); }
        private static void Require(bool value, string reason) { if (!value) throw new Exception(reason); }
        private static void Equal<T>(T expected, T actual, string reason)
        { Require(EqualityComparer<T>.Default.Equals(expected, actual), reason + ": expected=" + expected + " actual=" + actual); }
        private static BattleActionIntent Intent(BattleRuntime runtime, string abilityId, int? target = null, BattlePoint? ground = null, BattlePoint? move = null)
        {
            var state = runtime.ReadSnapshot();
            return BattleActionIntent.UseAbility(state.DecisionActorId.Value, state.DecisionToken.Value,
                abilityId, move, target, ground);
        }
        private static List<BattleAbilityDefinition> Catalog()
        {
            var abilities = new List<BattleAbilityDefinition>(BattleBuiltInAbilities.Create());
            abilities.AddRange(BattleSampleContent.CreateAbilities()); return abilities;
        }
        private static BattleDefinition Definition(IEnumerable<BattleAbilityDefinition> abilities = null, IEnumerable<string> grants = null)
        {
            var catalog = abilities == null ? Catalog() : new List<BattleAbilityDefinition>(abilities);
            var granted = grants == null ? catalog.Select(a => a.AbilityId).ToArray() : grants.ToArray();
            return new BattleDefinition(new[]
            {
                new ActorDefinition(1, "Caster", BattleTeam.Player, 100, 60, 20, 30, 5, 4, 100, 5, 5, true, abilities: granted),
                new ActorDefinition(2, "Ally", BattleTeam.Player, 100, 0, 20, 0, 5, 4, 100, 5, 5),
                new ActorDefinition(3, "Enemy", BattleTeam.Enemy, 1000, 0, 20, 0, 5, 4, 100, 5, 5)
            }, abilities: catalog, features: new BattleFeatureSet(new BattleBuffCatalog(BattleSampleContent.CreateBuffs())));
        }
        private static BattleInitialSnapshot Initial(BattleDefinition definition) => new BattleInitialSnapshot(definition, new[]
        {
            new ActorInitialState(1, new BattlePoint(0, 0), 40, 60),
            new ActorInitialState(2, new BattlePoint(0, 2), 20, 0, 200),
            new ActorInitialState(3, new BattlePoint(2, 0), 1000, 0, 200)
        }, BattleOpening.Preemptive);
        private static BattleRuntime Ready(BattleDefinition definition = null, BattleEffectRegistry registry = null)
        {
            var runtime = BattleRuntime.Create(Initial(definition ?? Definition()), new OpenSpace(), registry);
            runtime.Advance(); Require(runtime.ReadSnapshot().DecisionToken.HasValue, "首个决策应可用"); return runtime;
        }

        public static void RegisteredDamageAndHeal()
        {
            var damage = Ready(); var before = damage.ReadSnapshot();
            var frost = Intent(damage, BattleSampleContent.FrostAbilityId, ground: new BattlePoint(2, 0));
            var preview = damage.Evaluate(frost); Require(preview.IsValid, "注册冰弹可预览");
            Equal(before.StateRevision, damage.ReadSnapshot().StateRevision, "预览不修改修订");
            Equal(before.GetActor(3).Hp, damage.ReadSnapshot().GetActor(3).Hp, "预览不扣血");
            var submit = damage.Submit(frost); Require(submit.Accepted, "通用意图提交冰弹");
            Equal(52, damage.ReadSnapshot().GetActor(1).Ep, "定义驱动费用");
            Equal(BattleSampleContent.FrostAbilityId, damage.ReadSnapshot().GetActor(1).CastAbilityId, "吟唱保存技能 ID");
            var resolved = damage.Advance(); Equal(20L, resolved.Snapshot.At, "新技能吟唱按定义调度");
            Equal(968, resolved.Snapshot.GetActor(3).Hp, "魔法效果由标准处理器结算");
            Require(resolved.Batch.Events.Any(e => e.Payload is BattleDamageAppliedPayload && e.Payload.AbilityId == "frost"), "事实载荷保留能力 ID");

            var heal = Ready(); var invalid = Intent(heal, BattleSampleContent.HealAbilityId, target: 3);
            Require(!heal.Submit(invalid).Accepted, "治疗术不接受敌人");
            Equal(60, heal.ReadSnapshot().GetActor(1).Ep, "普通拒绝不扣费");
            var result = heal.Submit(Intent(heal, BattleSampleContent.HealAbilityId, target: 2));
            Require(result.Accepted, "友军治疗正式提交"); Equal(55, result.Step.Snapshot.GetActor(2).Hp, "友军获得治疗");
            Require(result.Step.Batch.Events.Any(e => e.Payload is BattleHealedPayload && e.After.ActorId == 2 && e.Amount == 35), "治疗具有独立载荷");
        }

        public static void PeriodicStatusHasFiniteLifetime()
        {
            var runtime = Ready();
            Require(runtime.Submit(Intent(runtime, BattleSampleContent.PoisonAbilityId, target: 3)).Accepted, "注册周期 Buff 可施加");
            var buff = runtime.ReadSnapshot().GetActor(3).Buffs.Single();
            Equal(30L, buff.NextTickAt.Value, "周期 AT 来自 Buff 定义"); Equal(90L, buff.ExpiresAt.Value, "到期固定");
            for (var index = 1; index <= 3; index++)
            {
                var step = runtime.Advance(); Equal(30L * index, step.Snapshot.At, "每次只结算一个周期");
                Equal(1000 - 6 * index, step.Snapshot.GetActor(3).Hp, "周期伤害走统一效果入口");
                Require(step.Batch.Events.Any(e => e.Payload is BattleDamageAppliedPayload && e.EffectOrigin?.BuffInstanceId == buff.InstanceId), "周期伤害事实携带实例信息");
            }
            var expiryStep = runtime.Advance();
            Equal(90L, expiryStep.Snapshot.At, "同 AT 到期移除");
            Require(expiryStep.Batch.Events.Any(e => e.Payload is BattleBuffChangedPayload changed && changed.Reason == "Expired"), "到期发布 Buff 过期事实");
            Equal(0, runtime.ReadSnapshot().GetActor(3).Buffs.Count, "最后一跳到期后移除实例");
            runtime.Advance(); Equal(100L, runtime.ReadSnapshot().At, "周期 Buff 不残留无穷任务");
        }

        public static void ExternalHandlerUsesControlledMutation()
        {
            Require(typeof(ExternalHealHandler).Assembly != typeof(BattleRuntime).Assembly, "处理器必须来自核心之外的真实程序集");
            var catalog = Catalog(); catalog.Add(CustomAbility("external.heal", "extension.heal", BattleTargetRelation.Self | BattleTargetRelation.Ally));
            var runtime = Ready(Definition(catalog), new BattleEffectRegistry(new[] { new ExternalHealHandler() }));
            var reply = runtime.Submit(Intent(runtime, "external.heal", target: 2)); Require(reply.Accepted, "外部注册执行器被真正调用");
            Equal(51, runtime.ReadSnapshot().GetActor(2).Hp, "自定义公式产生受控治疗结果");
            Require(reply.Step.Batch.Events.Any(e => e.Payload is BattleHealedPayload), "外部公式复用通用事实");
        }

        public static void FaultDoesNotPublishPartialEffects()
        {
            var catalog = Catalog(); catalog.Add(CustomAbility("external.invalid", "extension.invalid", BattleTargetRelation.Enemy, ep: 7));
            var runtime = Ready(Definition(catalog), new BattleEffectRegistry(new[] { new InvalidOutcomeHandler() }));
            var before = runtime.ReadSnapshot();
            var reply = runtime.Submit(Intent(runtime, "external.invalid", target: 3, move: new BattlePoint(1, 0)));
            Require(!reply.Accepted, "非法扩展结果不能被接受"); var after = runtime.ReadSnapshot();
            Equal(before.GetActor(1).Position, after.GetActor(1).Position, "异常不暴露已经移动的位置");
            Equal(before.GetActor(1).Ep, after.GetActor(1).Ep, "异常不暴露扣费");
            Equal(before.GetActor(3).Hp, after.GetActor(3).Hp, "第一个伤害不能在第二个效果异常后残留");
            Equal(before.At, after.At, "异常不推进逻辑时间"); Equal(BattlePhase.Faulted, after.Phase, "明确故障停机");
        }

        public static void ContentAndGrantsAreFrozen()
        {
            var effects = new List<BattleEffectDefinition> { BattleEffectDefinition.Heal(9) };
            var catalog = Catalog(); catalog.Add(new BattleAbilityDefinition("frozen.heal", "冻结治疗",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Ally, 6),
                new BattleTimingDefinition(40), effects));
            var grants = catalog.Select(a => a.AbilityId).ToList(); var definition = Definition(catalog, grants);
            effects.Clear(); catalog.Clear(); grants.Clear();
            var runtime = Ready(definition); Require(runtime.Submit(Intent(runtime, "frozen.heal", target: 2)).Accepted, "开战不再读取可变配置集合");
            Equal(29, runtime.ReadSnapshot().GetActor(2).Hp, "定义与授权内容未被外部清空");
        }

        public static void BadCatalogsFailBeforePlay()
        {
            var missing = Catalog(); missing.Add(CustomAbility("missing", "extension.missing", BattleTargetRelation.Ally));
            var space = new OpenSpace(); ExpectPreparation(() => BattleRuntime.Create(Initial(Definition(missing)), space));
            Equal(0, space.QueryCount, "缺处理器应在空间查询前拒绝");
            var duplicates = Catalog(); duplicates.Add(duplicates[0]);
            ExpectPreparation(() => BattleRuntime.Create(Initial(Definition(duplicates)), new OpenSpace()));
            ExpectPreparation(() => new BattleEffectRegistry(new IBattleEffectHandler[] { new ExternalHealHandler(), new ExternalHealHandler() }));
            var ungranted = Ready(Definition(grants: new[] { BattleAbilityIds.Attack, BattleAbilityIds.Defend, BattleAbilityIds.Wait }));
            Require(!ungranted.Submit(Intent(ungranted, "heal", target: 2)).Accepted, "目录存在不等于角色被授予能力");
        }

        public static void DelayedPluginFaultKeepsStateAtomic()
        {
            var catalog = Catalog(); catalog.Add(CustomAbility("external.delayed", "extension.delayed", BattleTargetRelation.Enemy, cast: 10));
            var runtime = Ready(Definition(catalog), new BattleEffectRegistry(new[] { new DelayedFailureHandler() }));
            Require(runtime.Submit(Intent(runtime, "external.delayed", target: 3)).Accepted, "预览时合法的延迟能力接受");
            var before = runtime.ReadSnapshot(); var step = runtime.Advance(); var after = step.Snapshot;
            Equal(BattlePhase.Faulted, after.Phase, "实际完成时异常明确停机");
            Equal(before.GetActor(3).Hp, after.GetActor(3).Hp, "延迟结算不暴露半批效果");
            Equal(before.GetActor(1).CastAbilityId, after.GetActor(1).CastAbilityId, "异常前的吟唱状态不能只清一半");
        }

        public static void TypedProcessorUsesExternalAssembly()
        {
            Require(typeof(TypedHealSpec).Assembly != typeof(BattleRuntime).Assembly, "Spec 来自真实外部程序集");
            Require(typeof(TypedHealProcessor).Assembly != typeof(BattleRuntime).Assembly, "Processor 来自真实外部程序集");
            Require(typeof(BattleSampleContent).Assembly != typeof(BattleRuntime).Assembly, "内容与核心分别编译");
            var bindings = new List<BattleEffectProcessorRegistration>
            { BattleEffectProcessorRegistration.Create(TypedHealSpec.Id, new TypedHealProcessor()) };
            var registry = BattleEffectRegistry.CreateWithProcessors(bindings); bindings.Clear();
            Require(ReferenceEquals(registry, registry.Freeze()) && registry.Contains(TypedHealSpec.Id), "注册复制输入并冻结映射");
            var catalog = Catalog();
            catalog.Add(TypedAbility("external.typed", BattleTargetRelation.Ally, new TypedHealSpec(2, 2)));
            var runtime = Ready(Definition(catalog), registry); var before = runtime.ReadSnapshot();
            var intent = Intent(runtime, "external.typed", target: 2);
            Require(runtime.Evaluate(intent).IsValid, "外部类型化效果可预览");
            Equal(before.GetActor(2).Hp, runtime.ReadSnapshot().GetActor(2).Hp, "类型化预览不改 HP");
            var reply = runtime.Submit(intent); Require(reply.Accepted, "真实外部 Processor 被正式调用");
            Equal(82, reply.Step.Snapshot.GetActor(2).Hp, "专用 Spec 字段参与公式，不能投影回旧 Amount 默认值");
            Require(reply.Step.Batch.Events.Any(e => e.Payload is BattleHealedPayload && e.Amount == 62), "类型化公式复用已提交事实");
        }

        public static void TypedRegistrationsRejectMissingAndDuplicate()
        {
            var catalog = Catalog(); catalog.Add(TypedAbility("external.typed", BattleTargetRelation.Ally, new TypedHealSpec(2, 2)));
            var space = new OpenSpace();
            ExpectPreparation(() => BattleRuntime.Create(Initial(Definition(catalog)), space));
            Equal(0, space.QueryCount, "类型化效果缺 Processor 必须在空间查询前失败");
            var binding = BattleEffectProcessorRegistration.Create(TypedHealSpec.Id, new TypedHealProcessor());
            ExpectPreparation(() => BattleEffectRegistry.CreateWithProcessors(new[] { binding, binding }));
            ExpectPreparation(() => BattleEffectRegistry.CreateWithProcessors(new[]
            {
                binding, BattleEffectProcessorRegistration.Create("extension.other", new TypedHealProcessor())
            }));
            ExpectPreparation(() => BattleEffectRegistry.CreateWithProcessors(new[]
            {
                binding, BattleEffectProcessorRegistration.Create(TypedHealSpec.Id, new MismatchedHealProcessor())
            }));
            ExpectPreparation(() => BattleEffectProcessorRegistration.Create("invalid id", new TypedHealProcessor()));
            ExpectPreparation(() => BattleEffectRegistry.CreateWithProcessors(new BattleEffectProcessorRegistration[] { null }));
            ExpectPreparation(() => BattleEffectProcessorRegistration.Create(BattleEffectIds.Heal, new TypedHealProcessor()));

            // 保留旧 null 调用的源码兼容：不增加可能与现有签名竞争的公开构造器重载。
            Require(new BattleEffectRegistry(null).Contains(BattleEffectIds.Heal), "旧 null 注册构造器仍可用");
            var invalid = new BattleEffectDefinition(null);
            var nullEffects = new BattleAbilityDefinition("compat.empty", "空效果", new BattleTargetingDefinition(BattleTargetKind.Self,
                BattleTargetRelation.Self), new BattleTimingDefinition(40), null);
            Require(invalid.EffectId == null && nullEffects.Effects.Count == 0, "旧 null 定义和 effects 调用不产生重载歧义");
        }

        public static void TypedSpecMismatchFailsBeforeSpace()
        {
            var registry = BattleEffectRegistry.CreateWithProcessors(new[]
            { BattleEffectProcessorRegistration.Create(TypedHealSpec.Id, new TypedHealProcessor()) });
            foreach (var effect in new BattleEffectSpec[] { new MismatchedHealSpec(), new TypedHealSpec(-1, 2) })
            {
                var catalog = Catalog(); catalog.Add(TypedAbility("external.bad-typed", BattleTargetRelation.Ally, effect));
                var space = new OpenSpace();
                ExpectPreparation(() => BattleRuntime.Create(Initial(Definition(catalog)), space, registry));
                Equal(0, space.QueryCount, "Spec 精确类型不匹配和非法专用字段都在空间查询前失败");
            }
            var legacyCatalog = Catalog();
            legacyCatalog.Add(TypedAbility("external.legacy-mismatch", BattleTargetRelation.Ally, new LegacyIdSpec()));
            var legacySpace = new OpenSpace();
            ExpectPreparation(() => BattleRuntime.Create(Initial(Definition(legacyCatalog)), legacySpace,
                new BattleEffectRegistry(new[] { new ExternalHealHandler() })));
            Equal(0, legacySpace.QueryCount, "新 Spec 不得经旧 handler 静默丢失专用字段");
        }

        public static void TypedBatchKeepsSnapshotAndDeathOrder()
        {
            var catalog = Catalog();
            catalog.Add(TypedAbility("typed.defend-damage", BattleTargetRelation.Enemy,
                new BattleDefendSpec(), new BattlePhysicalDamageSpec()));
            var runtime = Ready(Definition(catalog)); var intent = Intent(runtime, "typed.defend-damage", target: 3);
            var preview = runtime.Evaluate(intent); Equal(15, preview.PredictedHits.Single().Damage, "同批公式使用落地前只读目标");
            var reply = runtime.Submit(intent); Require(reply.Accepted, "类型化组合效果可提交");
            Equal(985, reply.Step.Snapshot.GetActor(3).Hp, "前序防御不会改变已计算的同批伤害");
            Require(reply.Step.Snapshot.GetActor(3).IsDefending, "防御结果按原顺序落地");
            var transitions = reply.Step.Batch.Events.Where(e => e.Payload is BattleDefenseChangedPayload || e.Payload is BattleDamageAppliedPayload).ToArray();
            Require(transitions[0].Payload is BattleDefenseChangedPayload && transitions[1].Payload is BattleDamageAppliedPayload,
                "事实保留防御后伤害的落地顺序");

            catalog = Catalog();
            catalog.Add(new BattleAbilityDefinition(
                "typed.lethal-heal-status",
                "typed.lethal-heal-status",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Ally, range: 6),
                new BattleTimingDefinition(40),
                new[]
                {
                    BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()),
                    BattleEffectDefinition.FromSpec(new BattleHealSpec(valueKey: "heal")),
                    BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec(BattleSampleContent.PoisonBuffId))
                },
                parameters: new BattleEffectParameters(
                    baseValue: 100,
                    extra: new Dictionary<string, long> { { "heal", 35 } }
                )
            ));
            runtime = Ready(Definition(catalog)); intent = Intent(runtime, "typed.lethal-heal-status", target: 2);
            preview = runtime.Evaluate(intent); Equal(0, preview.PredictedHits.Single().HpAfter, "预览先伤害致死后不复活");
            reply = runtime.Submit(intent); Require(reply.Accepted, "致死组合事务成功");
            var target = reply.Step.Snapshot.GetActor(2);
            Equal(0, target.Hp, "同批后续治疗跳过死者"); Equal(0, target.Buffs.Count, "死者不再施加 Buff");
            Require(!target.ReadyAt.HasValue, "整批后死亡清理就绪权");
            Require(!reply.Step.Batch.Events.Any(e => e.Payload is BattleHealedPayload || e.Payload is BattleBuffChangedPayload), "跳过效果不发布伪事实");
            Equal(1, reply.Step.Batch.Events.Count(e => e.Payload is BattleActorDiedPayload), "死亡只清理并发布一次");
        }

        public static void LegacyHandlerCanOverrideProjectedBuiltIn()
        {
            var effect = BattleEffectDefinition.Heal(9);
            var ability = new BattleAbilityDefinition("compat.heal", "旧替换公式",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Ally, range: 6),
                new BattleTimingDefinition(40), new[] { effect });
            var definition = new BattleDefinition(new[]
            {
                new ActorDefinition(1, "Caster", BattleTeam.Player, 100, 60, 20, 30, 5, 4, 100, 5, 5, abilities: new[] { ability.AbilityId }),
                new ActorDefinition(2, "Ally", BattleTeam.Player, 100, 0, 20, 0, 5, 4, 100, 5, 5, abilities: Array.Empty<string>()),
                new ActorDefinition(3, "Enemy", BattleTeam.Enemy, 1000, 0, 20, 0, 5, 4, 100, 5, 5, abilities: Array.Empty<string>())
            }, abilities: new[] { ability });
            var runtime = Ready(definition, new BattleEffectRegistry(new[] { new LegacyBuiltInHealHandler() }, includeBuiltIns: false));
            var reply = runtime.Submit(Intent(runtime, ability.AbilityId, target: 2)); Require(reply.Accepted, "旧 handler 仍可显式替换内置公式");
            Equal(30, reply.Step.Snapshot.GetActor(2).Hp, "旧标量入口仍可经自定义 handler 替换");
        }

        public static void HostParameterizedEffectsAndValidation()
        {
            // 同一纯行为 Spec 实例跨不同数值技能零重复复用；数值完全由宿主 BattleEffectParameters 控制。
            var sharedMagic = BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec());
            var sharedKeyedHeal = BattleEffectDefinition.FromSpec(new BattleHealSpec(valueKey: "bonusHeal"));
            var inlineBuff = new BattleBuffDefinition(
                "p3.inline-might",
                BattleBuffDurationKind.FixedAt,
                100,
                BattleBuffStackPolicy.StackAndRefresh,
                maxLayers: 3,
                modifiers: new[]
                {
                    BattleEffectParameters.InlineModifier(BattleAttributeId.MagicAttack, BattleModifierOperation.Flat, 10, "p3.inline-might")
                }
            );
            var sharedBuffApply = BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("p3.inline-might", stacksKey: "mightStacks"));
            var weakBolt = new BattleAbilityDefinition(
                "p3.weak-bolt",
                "微弱魔弹",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 6),
                new BattleTimingDefinition(40),
                new[] { sharedMagic },
                parameters: new BattleEffectParameters(baseValue: 5, scaleBp: 10000)
            );
            var strongBolt = new BattleAbilityDefinition(
                "p3.strong-bolt",
                "强力魔弹",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 6),
                new BattleTimingDefinition(40),
                new[] { sharedMagic },
                parameters: new BattleEffectParameters(baseValue: 20, scaleBp: 15000)
            );
            var supportBless = new BattleAbilityDefinition(
                "p3.bless",
                "祝福",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Self | BattleTargetRelation.Ally, range: 6),
                new BattleTimingDefinition(40),
                new[] { sharedKeyedHeal, sharedBuffApply },
                parameters: new BattleEffectParameters(
                    extra: new Dictionary<string, long>
                    {
                        { "bonusHeal", 18 },
                        { "mightStacks", 2 }
                    }
                )
            );

            var catalog = Catalog();
            catalog.Add(weakBolt);
            catalog.Add(strongBolt);
            catalog.Add(supportBless);
            var granted = catalog.Select(a => a.AbilityId).ToArray();
            var def = new BattleDefinition(
                new[]
                {
                    new ActorDefinition(1, "Caster", BattleTeam.Player, 100, 60, 20, 30, 5, 4, 100, 5, 5, true, abilities: granted),
                    new ActorDefinition(2, "Ally", BattleTeam.Player, 100, 0, 20, 0, 5, 4, 100, 5, 5),
                    new ActorDefinition(3, "Enemy", BattleTeam.Enemy, 1000, 0, 20, 0, 5, 4, 100, 5, 5)
                },
                abilities: catalog,
                features: new BattleFeatureSet(new BattleBuffCatalog(BattleSampleContent.CreateBuffs().Concat(new[] { inlineBuff })))
            );

            // Weak: 5 + 30*10000/10000 - 4 = 31; Strong: 20 + 30*15000/10000 - 4 = 61。
            var rtWeak = Ready(def);
            var weakRes = rtWeak.Submit(Intent(rtWeak, "p3.weak-bolt", target: 3));
            Require(weakRes.Accepted, "微弱魔弹提交成功");
            Equal(969, weakRes.Step.Snapshot.GetActor(3).Hp, "同模板按宿主低参数结算 31 伤害");

            var rtStrong = Ready(def);
            var strongRes = rtStrong.Submit(Intent(rtStrong, "p3.strong-bolt", target: 3));
            Require(strongRes.Accepted, "强力魔弹提交成功");
            Equal(939, strongRes.Step.Snapshot.GetActor(3).Hp, "同模板按宿主高参数结算 61 伤害");

            // 多效果宿主使用命名参数槽 + 内联属性修饰器 Buff：恢复 18 HP 并叠加 2 层 (+20 魔攻)。
            var rtSupport = Ready(def);
            var blessRes = rtSupport.Submit(Intent(rtSupport, "p3.bless", target: 2));
            Require(blessRes.Accepted, "多效果命名参数槽提交成功");
            Equal(38, blessRes.Step.Snapshot.GetActor(2).Hp, "命名槽 bonusHeal 恢复 18 HP（20 -> 38）");
            Equal(2, blessRes.Step.Snapshot.GetActor(2).Buffs.Single().Layers.Count, "命名槽 mightStacks 施加 2 层 Buff");
            Equal(20, blessRes.Step.Snapshot.GetActor(2).Attributes.MagicAttack, "内联修饰器 2 层提供 +20 魔攻");

            // 准备阶段参数校验：缺键与负数必须在任何空间查询前拒绝。
            var missingKeyCatalog = Catalog();
            missingKeyCatalog.Add(new BattleAbilityDefinition(
                "p3.missing-key",
                "缺键技能",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Ally, range: 6),
                new BattleTimingDefinition(40),
                new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec(valueKey: "missingHeal")) }
            ));
            var space = new OpenSpace();
            ExpectPreparation(() => BattleRuntime.Create(Initial(Definition(missingKeyCatalog)), space));
            Equal(0, space.QueryCount, "缺少宿主命名参数键应在空间查询前拒绝");

            var negativeCatalog = Catalog();
            negativeCatalog.Add(new BattleAbilityDefinition(
                "p3.negative",
                "负参数技能",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 6),
                new BattleTimingDefinition(40),
                new[] { BattleEffectDefinition.FromSpec(new BattleDirectDamageSpec()) },
                parameters: new BattleEffectParameters(baseValue: -5)
            ));
            ExpectPreparation(() => BattleRuntime.Create(Initial(Definition(negativeCatalog)), new OpenSpace()));
        }

        private static BattleAbilityDefinition TypedAbility(string id, BattleTargetRelation relation, params BattleEffectSpec[] effects) =>
            new BattleAbilityDefinition(id, id, new BattleTargetingDefinition(BattleTargetKind.SingleActor, relation, range: 6),
                new BattleTimingDefinition(40), effects.Select(BattleEffectDefinition.FromSpec));

        private sealed class TypedHealSpec : BattleEffectSpec
        {
            internal const string Id = "extension.typed-heal";
            public int FlatRecovery { get; }
            public int MagicMultiplier { get; }
            internal TypedHealSpec(int flatRecovery, int magicMultiplier) : base(Id)
            { FlatRecovery = flatRecovery; MagicMultiplier = magicMultiplier; }
        }
        private sealed class TypedHealProcessor : IBattleEffectProcessor<TypedHealSpec>
        {
            public void Validate(TypedHealSpec effect)
            {
                if (effect.FlatRecovery < 0 || effect.MagicMultiplier < 0)
                    throw new BattlePreparationException("FlatRecovery / MagicMultiplier: 必须非负");
            }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, TypedHealSpec effect) => new BattleEffectOutcome[]
            { new BattleHealOutcome(context.Target.ActorId, checked(effect.FlatRecovery + context.Source.Definition.MagicAttack * effect.MagicMultiplier)) };
        }
        private sealed class MismatchedHealSpec : BattleEffectSpec
        { internal MismatchedHealSpec() : base(TypedHealSpec.Id) { } }
        private sealed class MismatchedHealProcessor : IBattleEffectProcessor<MismatchedHealSpec>
        {
            public void Validate(MismatchedHealSpec effect) { }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, MismatchedHealSpec effect) =>
                new BattleEffectOutcome[] { new BattleHealOutcome(context.Target.ActorId, 1) };
        }
        private sealed class LegacyBuiltInHealHandler : IBattleEffectHandler
        {
            public string EffectId => BattleEffectIds.Heal;
            public void Validate(BattleEffectDefinition effect)
            { if (effect.Amount < 0) throw new BattlePreparationException("Amount"); }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect) =>
                new BattleEffectOutcome[] { new BattleHealOutcome(context.Target.ActorId, checked(effect.Amount + 1)) };
        }
        private sealed class LegacyIdSpec : BattleEffectSpec
        { internal LegacyIdSpec() : base("extension.heal") { } }

        private static BattleAbilityDefinition CustomAbility(string id, string effect, BattleTargetRelation relation, int ep = 0, long cast = 0) =>
            new BattleAbilityDefinition(id, id, new BattleTargetingDefinition(BattleTargetKind.SingleActor, relation, range: 6),
                new BattleTimingDefinition(40, cast), new[] { new BattleEffectDefinition(effect, amount: 1) }, ep);
        private static void ExpectPreparation(Action action)
        {
            try { action(); } catch (BattlePreparationException) { return; }
            throw new Exception("非法目录未在准备时拒绝");
        }
        private sealed class ExternalHealHandler : IBattleEffectHandler
        {
            public string EffectId => "extension.heal";
            public void Validate(BattleEffectDefinition effect) { if (effect.Amount < 0) throw new BattlePreparationException("amount"); }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect) =>
                new BattleEffectOutcome[] { new BattleHealOutcome(context.Target.ActorId, effect.Amount + context.Source.Definition.MagicAttack) };
        }
        private sealed class InvalidOutcomeHandler : IBattleEffectHandler
        {
            public string EffectId => "extension.invalid";
            public void Validate(BattleEffectDefinition effect) { }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect) => new BattleEffectOutcome[]
            {
                new BattleDamageOutcome(context.Target.ActorId, 7),
                new BattleApplyBuffOutcome(context.Target.ActorId, "extension.undefined-buff")
            };
        }
        private sealed class DelayedFailureHandler : IBattleEffectHandler
        {
            public string EffectId => "extension.delayed";
            public void Validate(BattleEffectDefinition effect) { }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect) => context.At == 0 ?
                new BattleEffectOutcome[] { new BattleDamageOutcome(context.Target.ActorId, 7) } :
                new BattleEffectOutcome[] { new BattleDamageOutcome(context.Target.ActorId, 7), new BattleApplyBuffOutcome(context.Target.ActorId, "missing") };
        }
        private sealed class OpenSpace : IBattleSpace
        {
            public int QueryCount;
            public long MapVersion => 1;
            public BattlePathResult FindPath(BattlePoint a, BattlePoint b, double radius) { QueryCount++; return new BattlePathResult(BattlePathStatus.Complete, new[] { a, b }); }
            public bool IsPointWalkable(BattlePoint p, double radius) { QueryCount++; return p.IsFinite; }
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius) { QueryCount++; return true; }
            public bool HasLineOfSight(BattlePoint a, BattlePoint b) { QueryCount++; return true; }
        }
    }
}
