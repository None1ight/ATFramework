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
            }, abilities: catalog, statuses: BattleSampleContent.CreateStatuses());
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
            Require(runtime.Submit(Intent(runtime, BattleSampleContent.PoisonAbilityId, target: 3)).Accepted, "注册状态可施加");
            var status = runtime.ReadSnapshot().GetActor(3).Statuses.Single();
            Equal(30L, status.NextTickAt.Value, "周期 AT 来自状态定义"); Equal(90L, status.ExpiresAt, "到期固定");
            for (var index = 1; index <= 3; index++)
            {
                var step = runtime.Advance(); Equal(30L * index, step.Snapshot.At, "每次只结算一个周期");
                Equal(1000 - 6 * index, step.Snapshot.GetActor(3).Hp, "周期伤害走统一效果入口");
                Require(step.Batch.Events.Any(e => e.Payload is BattleStatusChangedPayload), "状态事实有实例信息");
            }
            Equal(0, runtime.ReadSnapshot().GetActor(3).Statuses.Count, "最后一跳后移除实例");
            runtime.Advance(); Equal(100L, runtime.ReadSnapshot().At, "状态不残留无穷任务");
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
                new BattleApplyStatusOutcome(context.Target.ActorId, "extension.undefined-status")
            };
        }
        private sealed class DelayedFailureHandler : IBattleEffectHandler
        {
            public string EffectId => "extension.delayed";
            public void Validate(BattleEffectDefinition effect) { }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect) => context.At == 0 ?
                new BattleEffectOutcome[] { new BattleDamageOutcome(context.Target.ActorId, 7) } :
                new BattleEffectOutcome[] { new BattleDamageOutcome(context.Target.ActorId, 7), new BattleApplyStatusOutcome(context.Target.ActorId, "missing") };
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
