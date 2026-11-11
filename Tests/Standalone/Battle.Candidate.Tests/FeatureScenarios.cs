using System;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Battle;
using ATFramework.Battle.Tests;

internal static partial class Program
{
    private const string MarkBuffId = "kernel.mark";
    private const string BoonBuffId = "kernel.boon";
    private const string MarkTag = "kernel.marked";

    private static void BuffCriticalAndReactionCandidateMatchesSubmit()
    {
        var boon = new BattleBuffDefinition(BoonBuffId,
            modifiers: new[] { Flat(BattleAttributeId.MaxHp, 20), Flat(BattleAttributeId.Attack, 3) },
            tags: new[] { "kernel.blessed" },
            onApplyEffects: new[] { BattleEffectDefinition.Heal(12) });
        var mark = MarkBuff();
        var reactions = new[]
        {
            new BattleReactionRule("kernel.critical-boon", BattleReactionTrigger.CriticalDamageDealt,
                BattleReactionTarget.Self, new[] { ApplyBuff(BoonBuffId) }, priority: 10, charges: 2, cooldownAt: 50),
            new BattleReactionRule("kernel.critical-finish", BattleReactionTrigger.CriticalDamageDealt,
                BattleReactionTarget.EventTarget, new[] { BattleEffectDefinition.DirectDamage(80) }, allowChain: true)
        };
        var retaliation = new BattleReactionRule("kernel.death-retaliation", BattleReactionTrigger.Death,
            BattleReactionTarget.EventSource, new[] { BattleEffectDefinition.DirectDamage(3) });
        var features = new BattleFeatureSet(new BattleBuffCatalog(new[] { boon, mark }), new[]
        {
            Contribution(1, "critical", CriticalModifiers(10000), reactions: reactions),
            Contribution(3, "death", reactions: new[] { retaliation })
        }, runSeed: 73, encounterId: "kernel.complete");
        var fixture = Ready(features: features, effects: new[] { BattleEffectDefinition.PhysicalDamage(), ApplyBuff(MarkBuffId) });
        var before = FullFingerprint(fixture.World);
        var intent = Intent(fixture);
        var preview = fixture.Runtime.Evaluate(intent);
        Require(preview.IsValid && preview.Candidate.IsAvailable, "完整特性候选可用");
        var candidate = preview.Candidate;
        Equal(BattlePhase.Ended, candidate.Snapshot.Phase, "反应致死后才确认终局");
        Equal(0, candidate.Snapshot.GetActor(3).Hp, "反应伤害包含在最终 HP");
        Equal(49, candidate.Snapshot.GetActor(1).Hp, "施加回调治疗与死亡反应都已落地");
        Equal(120, candidate.Snapshot.GetActor(1).Attributes.MaxHp, "最终属性包含新 Buff");
        Equal(23, candidate.Snapshot.GetActor(1).Attributes.Attack, "新 Buff 改变有效属性");
        Require(candidate.Snapshot.GetActor(1).Buffs.Any(buff => buff.BuffId == BoonBuffId), "反应施加的 Buff 可见");
        Require(candidate.Snapshot.GetActor(1).Tags.Contains("kernel.blessed"), "反应施加的标签可见");
        Equal(0, candidate.Snapshot.GetActor(3).Buffs.Count, "死亡清理新 Buff");
        Equal(30, preview.PredictedHits.Single().Damage, "旧直接字段只包含根效果暴击请求");
        Equal(70, preview.PredictedHits.Single().HpAfter, "旧直接字段保留根效果 HP 投影");
        Require(candidate.CombatFacts.Any(fact => fact.Kind == BattleCombatFactKind.Damage && fact.IsCritical), "暴击事实可见");
        Require(candidate.CombatFacts.Any(fact => fact.Kind == BattleCombatFactKind.BuffApplied && fact.Depth > 0), "反应 Buff 事实可见");
        Require(candidate.CombatFacts.Any(fact => fact.Kind == BattleCombatFactKind.ActorDied), "死亡事实可见");
        Require(candidate.CombatFacts.Any(fact => fact.Kind == BattleCombatFactKind.Heal && fact.Depth > 0), "施加回调事实可见");
        Require(candidate.CombatFacts.Any(fact => fact.RuleOwnerActorId == 3), "死亡反应保留规则持有者");
        AssertOrderedFacts(candidate);
        Equal(Json(candidate.CombatFacts), Json(candidate.Batch.CombatFacts), "候选与事件批次的完整事实一致");
        Equal(Json(candidate.CombatFacts), Json(candidate.Snapshot.CombatFacts), "候选与快照的完整事实一致");
        Equal(before, FullFingerprint(fixture.World), "完整反应链预览不消耗次数、冷却、序号和 RNG");
        var frozen = Json(preview);
        Throws<NotSupportedException>(() => ((IList<BattleBuffSnapshot>)candidate.Snapshot.GetActor(1).Buffs).Clear());
        Throws<NotSupportedException>(() => ((IList<BattleBuffLayerSnapshot>)candidate.Snapshot.GetActor(1).Buffs[0].Layers).Clear());
        Throws<NotSupportedException>(() => ((IList<string>)candidate.Snapshot.GetActor(1).Tags).Clear());
        var submitted = fixture.Runtime.Submit(intent);
        Require(submitted.Accepted, "重新计算完整特性行动并接纳");
        Equal(Json(candidate.Step), Json(submitted.Step), "完整 Buff、暴击、反应、死亡和 RNG 预览等于提交");
        Equal(frozen, Json(preview), "接纳后完整预览仍然冻结");
        var binding = Data(fixture.World).ActorsById[1].Features.Bindings.Single(item => item.Rule.RuleId == "kernel.critical-boon");
        Equal(1, binding.RemainingCharges, "只消耗正式提交的一次次数");
        Equal(50L, binding.ReadyAt, "只写正式提交的冷却");
    }

    private static void RandomizedFeaturePreviewsAndAiKeepAuthorityUnchanged()
    {
        var fixture = Ready(features: RandomFeatures(), effects: new[] { BattleEffectDefinition.PhysicalDamage(), ApplyBuff(MarkBuffId) });
        var before = FullFingerprint(fixture.World);
        string candidate = null;
        for (var index = 0; index < 100; index++)
        {
            var preview = index % 2 == 0
                ? fixture.Runtime.Evaluate(Intent(fixture))
                : fixture.World.EvaluateForPlanning(Intent(fixture), fixture.Space);
            Require(preview.IsValid && preview.Candidate.IsAvailable, "随机特性候选可用");
            candidate = candidate ?? Json(preview.Candidate.Step);
            Equal(candidate, Json(preview.Candidate.Step), "固定初态反复预览相同暴击、概率反应与事实身份");
            Equal(before, FullFingerprint(fixture.World), "100 次真实特性预览保持权威账本和缓存不变");
        }

        var plan = BattleAiPlanner.Plan(fixture.Runtime, new BattleCoreScenarios.ManualClock());
        Require(plan.Intent != null && !plan.IsFallback, "AI 可完成真实特性候选规划");
        Equal(before, FullFingerprint(fixture.World), "AI 不消耗局部概率、规则次数或冷却");
        Require(fixture.Runtime.TakeFaultStep() == null, "随机预览和 AI 不产生故障通知");
        var submit = fixture.Runtime.Submit(Intent(fixture));
        Require(submit.Accepted, "随机特性正式提交");
        Equal(candidate, Json(submit.Step), "抽样暴击和概率反应预览与重新提交一致");
    }

    private static void PartialBuffBudgetFailureDiscardsCandidate()
    {
        var fixture = PartialFailureFixture();
        fixture.Handler.ResolveRule = context =>
        {
            Require(context.Target.Buffs.Any(buff => buff.BuffId == MarkBuffId), "预算失败发生时 Buff 已落地");
            Require(context.Target.Hp < 100, "预算失败发生时根伤害已落地");
            throw BudgetFailure();
        };
        var before = FullFingerprint(fixture.World);
        AssertBudget(fixture.Runtime.Evaluate(Intent(fixture)));
        AssertBudget(fixture.World.EvaluateForPlanning(Intent(fixture), fixture.Space));
        var submitted = fixture.Runtime.Submit(Intent(fixture));
        AssertBudget(submitted.Preview);
        Require(!submitted.Accepted && submitted.Step.Batch == null, "预算失败不交付部分 Buff 或伤害批次");
        Equal(3, fixture.Handler.Calls, "三次入口都重新执行到部分落地后的失败点");
        Equal(before, FullFingerprint(fixture.World), "完整回滚资源、Buff、属性、来源、事实、序号及 RNG");
        Require(fixture.Runtime.TakeFaultStep() == null, "内容预算拒绝不故障");
        Require(fixture.Runtime.Submit(Wait(fixture)).Accepted, "失败后原决策令牌仍可使用");
    }

    private static void PartialBuffProcessorFailureKeepsLegacyFaultContract()
    {
        var fixture = PartialFailureFixture();
        fixture.Handler.ResolveRule = context =>
        {
            Require(context.Target.Buffs.Count > 0 && context.Target.Hp < 100, "处理器异常发生在实际落地之后");
            throw new InvalidOperationException("kernel.after-buff");
        };
        var before = fixture.Runtime.ReadSnapshot();
        var ledger = FeatureLedger(Data(fixture.World));
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        Equal(BattleRejectCode.BattleFaulted, preview.RejectCode, "内部处理器异常保留 Evaluate 故障契约");
        Equal(BattleCandidateFailureCode.InternalFailure, preview.Failure.Code, "内部失败分类不变");
        var after = fixture.Runtime.ReadSnapshot();
        Equal(Json(before.Actors), Json(after.Actors), "故障丢弃实际落地的伤害和 Buff");
        Equal(Json(before.Timeline), Json(after.Timeline), "故障丢弃新增 Buff 排程");
        Equal(ledger, FeatureLedger(Data(fixture.World)), "故障丢弃来源、次数、冷却和所有随机消耗");
        Require(fixture.Runtime.TakeFaultStep().Batch.Events.Single().Kind == BattleEventKind.Faulted, "仅故障通知被接纳");
        Require(fixture.Runtime.TakeFaultStep() == null, "故障通知只交付一次");
    }

    private static void ReactionDepthBudgetDiscardsPartialFactsAndRng()
    {
        var fixture = ReactionBudgetFixture();
        var before = FullFingerprint(fixture.World);
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        Equal(BattleRejectCode.ContentBudgetExceeded, preview.RejectCode, "真实反应链深度预算拒绝");
        Equal("Depth", preview.Failure.BudgetKind, "报告实际失败预算");
        Equal((long)BattleFeatureLimits.MaxReactionDepth + 1, preview.Failure.Used.Value, "报告首个越界深度");
        Equal((long)BattleFeatureLimits.MaxReactionDepth, preview.Failure.Limit.Value, "报告实际预算上限");
        Require(preview.Failure.Diagnostic.Chain.Count > 0, "保留已执行反应链诊断");
        Require(preview.Candidate == null, "不暴露失败候选的部分终态");
        var planning = fixture.World.EvaluateForPlanning(Intent(fixture), fixture.Space);
        Equal(BattleRejectCode.ContentBudgetExceeded, planning.RejectCode, "AI 预算失败同样拒绝");
        var submit = fixture.Runtime.Submit(Intent(fixture));
        Require(!submit.Accepted && submit.Step.Batch == null, "正式提交丢弃多波部分落地");
        Equal(before, FullFingerprint(fixture.World), "反应链失败回滚 HP、Buff、身份和根随机预留");
        Require(fixture.Runtime.TakeFaultStep() == null, "可识别预算失败不 fault");
    }

    private static void DelayedRandomContextSurvivesInterveningAction()
    {
        var fixture = Ready(castAt: 40, enemyReadyAt: 5, features: RandomFeatures(),
            effects: new[] { BattleEffectDefinition.PhysicalDamage() });
        var before = FullFingerprint(fixture.World);
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        Require(preview.ConditionalEstimate.IsAvailable, "随机延迟估计可用");
        Equal(before, FullFingerprint(fixture.World), "延迟估计不消费权威随机身份");
        var rootReservations = Data(fixture.World).Random.ReservedContexts;
        var submit = fixture.Runtime.Submit(Intent(fixture));
        Require(submit.Accepted, "随机延迟起手被接纳");
        Equal(rootReservations + 1, Data(fixture.World).Random.ReservedContexts, "起手只预留一个局部上下文");
        var pending = Data(fixture.World).ActorsById[1].Cast;
        Equal(0UL, pending.Random.LogicalSamples, "估计暴击和概率反应不进入待落地 RNG");
        Equal(0UL, pending.Random.WordsConsumed, "延迟上下文在真正落地前未抽样");
        var castRandom = Json(pending.Random);
        fixture.Runtime.Advance();
        Equal(3, fixture.Runtime.ReadSnapshot().DecisionActorId.Value, "期间敌方行动打开决策");
        var enemy = fixture.Runtime.ReadSnapshot();
        var attack = new BattleActionIntent(3, enemy.DecisionToken.Value, BattleCommandKind.Attack, targetActorId: 1);
        Require(fixture.Runtime.Submit(attack).Accepted, "中间随机行动被接纳");
        Equal(castRandom, Json(Data(fixture.World).ActorsById[1].Cast.Random), "其他根行动不消费吟唱局部流");
        var mainBeforeCompletion = Json(Data(fixture.World).Random);
        var completion = fixture.Runtime.Advance();
        Equal(40L, completion.Snapshot.At, "下一有效工作是延迟完成");
        Equal(mainBeforeCompletion, Json(Data(fixture.World).Random), "完成沿用保存的上下文，不重新预留主流");
        var estimateDamage = preview.ConditionalEstimate.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.Damage && fact.TargetActorId == 3);
        var actualDamage = completion.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.Damage && fact.TargetActorId == 3);
        Equal(estimateDamage.RequestedAmount, actualDamage.RequestedAmount, "中间行动不改变同根抽样的伤害请求");
        Equal(estimateDamage.IsCritical, actualDamage.IsCritical, "正式完成复现估计暴击抽样");
        Equal(Json(FactShape(preview.ConditionalEstimate.CombatFacts)), Json(FactShape(completion.Batch.CombatFacts)),
            "相同目标条件下正式完成复现概率反应；HP 观察差异只来自中间行动");
    }

    private static void DelayedCancellationKeepsConsumedReservation()
    {
        var fixture = Ready(castAt: 40, enemyReadyAt: 5, sourceHp: 10, features: RandomFeatures(),
            effects: new[] { BattleEffectDefinition.PhysicalDamage() });
        Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "低血施法者起手");
        var saved = Data(fixture.World).ActorsById[1].Cast.Random;
        var savedRandom = Json(saved);
        var reservedAtStart = Data(fixture.World).Random.ReservedContexts;
        fixture.Runtime.Advance();
        var enemy = fixture.Runtime.ReadSnapshot();
        var killed = fixture.Runtime.Submit(new BattleActionIntent(3, enemy.DecisionToken.Value,
            BattleCommandKind.Attack, targetActorId: 1));
        Require(killed.Accepted && killed.Step.Snapshot.Phase == BattlePhase.Ended, "中间行动击杀施法者");
        Require(killed.Step.Batch.Events.Any(item => item.Kind == BattleEventKind.CastCancelled), "发布延迟取消事实");
        Equal(reservedAtStart + 1, Data(fixture.World).Random.ReservedContexts, "取消不退还起手预留，不额外分配完成上下文");
        Equal(savedRandom, Json(saved), "已取消的局部流始终未被正式抽样");
        var after = FullFingerprint(fixture.World);
        Require(fixture.Runtime.Advance().Batch == null, "取消完成项不执行或重试");
        Equal(after, FullFingerprint(fixture.World), "取消后的推进不消耗任何随机身份");
    }

    private static void DelayedReactionEstimateBudgetKeepsLegalStart()
    {
        var fixture = ReactionBudgetFixture(castAt: 40);
        var before = FullFingerprint(fixture.World);
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        AssertUnavailableBudgetEstimate(preview);
        Equal(before, FullFingerprint(fixture.World), "估计超预算不改变资源、次数、冷却、RNG 或序号");
        var planned = fixture.World.EvaluateForPlanning(Intent(fixture), fixture.Space);
        AssertUnavailableBudgetEstimate(planned);
        Equal(before, FullFingerprint(fixture.World), "AI 的合法起手与失败估计仍只写副本");
        Require(fixture.Runtime.TakeFaultStep() == null, "条件估计失败不发布故障通知");

        var reserved = Data(fixture.World).Random.ReservedContexts;
        var submit = fixture.Runtime.Submit(Intent(fixture));
        Require(submit.Accepted, "额外条件估计超预算不阻止合法起手");
        AssertUnavailableBudgetEstimate(submit.Preview);
        Equal(Json(preview.Candidate.Step), Json(submit.Step), "精确起手预览仍等于重新计算后的提交");
        Equal(55, submit.Step.Snapshot.GetActor(1).Ep, "正式起手正常扣费");
        Equal(100, submit.Step.Snapshot.GetActor(3).Hp, "估计中的部分伤害与 Buff 不提前提交");
        Equal(0, submit.Step.Snapshot.GetActor(3).Buffs.Count, "失败估计不带回部分 Buff");
        Equal(reserved + 1, Data(fixture.World).Random.ReservedContexts, "合法起手仅预留一个随机上下文");
        Equal(0UL, Data(fixture.World).ActorsById[1].Cast.Random.WordsConsumed, "失败估计不消费已接纳的局部随机流");

        AssertAdvanceBudgetRollback(fixture);
    }

    private static void AssertAdvanceBudgetRollback(Fixture fixture)
    {
        var accepted = fixture.Runtime.ReadSnapshot();
        var identity = MutableIdentity(fixture.World);
        var ledger = FeatureLedger(Data(fixture.World));
        var fault = fixture.Runtime.Advance();
        Equal(BattlePhase.Faulted, fault.Snapshot.Phase, "真正执行完成链超预算才按 C13 故障");
        Equal(Json(accepted.Actors), Json(fault.Snapshot.Actors), "推进失败保留最后接纳的费用和吟唱");
        Equal(Json(accepted.Timeline), Json(fault.Snapshot.Timeline), "推进失败不消费完成事件");
        Equal(accepted.At, fault.Snapshot.At, "推进失败不接纳未来 AT");
        Equal(identity, MutableIdentity(fixture.World), "推进失败回滚行动及随机身份");
        Equal(ledger, FeatureLedger(Data(fixture.World)), "推进失败丢弃部分反应、Buff、冷却、事实和局部 RNG");
        Require(fault.Snapshot.Fault.Contains("Budget=Depth"), "实际故障保留预算种类");
        Require(fault.Snapshot.Fault.Contains("9/8"), "实际故障保留真实深度与上限");
        Equal(BattleEventKind.Faulted, fault.Batch.Events.Single().Kind, "失败只发布一次故障事件");
        var payload = fault.Batch.Events.Single().Payload as BattleFaultedPayload;
        Require(payload?.BudgetDiagnostic != null, "推进预算故障必须发布强类型诊断");
        var diagnostic = payload.BudgetDiagnostic;
        Equal("Depth", diagnostic.Budget, "结构化故障保留预算种类");
        Equal(9, diagnostic.Attempted, "结构化故障保留真实尝试深度");
        Equal(9, diagnostic.Used, "结构化已用值与尝试深度一致");
        Equal(8, diagnostic.Limit, "结构化故障保持深度上限");
        Equal(9, diagnostic.Wave, "拒绝发生在第九波");
        Equal(9, diagnostic.Depth, "拒绝位置保留第九层深度");
        Equal(8, diagnostic.TriggerFact.Depth, "触发被拒绝准入的事实处于第八层");
        Equal(9, diagnostic.Facts.Count, "有界因果链完整保留根及八层事实");
        Equal(8, diagnostic.Chain.Count, "准入链不包含被拒绝的第九层");
        Equal(fixture.World.Initial.Definition.Version, diagnostic.ContentId, "内容身份来自本场冻结版本");
        Require(new BattleFaultedPayload("兼容故障").BudgetDiagnostic == null, "旧单参数调用保留无预算故障");
        var faulted = FullFingerprint(fixture.World);
        Require(fixture.Runtime.Advance().Batch == null, "预算故障后不逐帧重试");
        Require(fixture.Runtime.TakeFaultStep() == null, "已随推进交付的故障不重复派送");
        Equal(faulted, FullFingerprint(fixture.World), "重复推进没有新的身份或事实");
    }

    private static void DelayedEstimateBudgetCanDisappearBeforeCompletion()
    {
        var fixture = ReactionBudgetFixture(castAt: 40);
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        AssertUnavailableBudgetEstimate(preview);
        Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "失败的未来估计仍允许合法起手");
        var data = Data(fixture.World);
        data.ActorsById[1].Features.Contributions.Clear();
        data.ActorsById[1].Features.Bindings.Clear();
        data.ActorsById[1].Features.Invalidate();
        var random = Json(data.Random);
        var completed = fixture.Runtime.Advance();
        Equal(BattlePhase.CanAdvance, completed.Snapshot.Phase, "落地时规则已变化，无须沿用旧估计故障");
        Equal(40L, completed.Snapshot.At, "按预计完成时间执行");
        Equal(85, completed.Snapshot.GetActor(3).Hp, "当前不含循环规则和暴击加成，根伤害正常落地");
        Equal(1, completed.Snapshot.GetActor(3).Buffs.Count, "当前合法 Buff 效果仍被执行");
        Require(!completed.Snapshot.GetActor(1).CastingActionId.HasValue, "正式完成清理吟唱");
        Equal(random, Json(Data(fixture.World).Random), "正式完成使用预留的局部 RNG");
        Require(fixture.Runtime.TakeFaultStep() == null, "旧条件估计失败不会在成功落地后补发故障");
    }

    private static void DelayedDirectProjectionBudgetRejectsCandidate()
    {
        var fixture = Ready(castAt: 40);
        fixture.Handler.ResolveRule = context => throw BudgetFailure();
        var before = FullFingerprint(fixture.World);
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        AssertBudget(preview);
        AssertBudget(fixture.World.EvaluateForPlanning(Intent(fixture), fixture.Space));
        var submit = fixture.Runtime.Submit(Intent(fixture));
        Require(!submit.Accepted && submit.RejectCode == BattleRejectCode.ContentBudgetExceeded,
            "保留旧直接投影阶段的预算拒绝契约");
        Equal(before, FullFingerprint(fixture.World), "原有必要阶段的预算失败整笔回滚");
        Require(fixture.Runtime.TakeFaultStep() == null, "可识别的预算拒绝不污染权威故障状态");
    }

    private static void DelayedReactionInstalledAfterStartFaultsOnlyOnAdvance()
    {
        var fixture = Ready(castAt: 40, features: RandomFeatures(ReactionDepthBudgetBuffs()),
            effects: new[] { BattleEffectDefinition.PhysicalDamage(), ApplyBuff(MarkBuffId) });
        var submit = fixture.Runtime.Submit(Intent(fixture));
        Require(submit.Accepted && submit.Preview.ConditionalEstimate.IsAvailable, "起手时规则在预算内");
        var data = Data(fixture.World);
        foreach (var contribution in ReactionDepthBudgetContributions())
        {
            data.ActorsById[contribution.ActorId].Features.AddContribution(contribution,
                () => checked(++data.BindingSequence));
        }
        AssertAdvanceBudgetRollback(fixture);
        AssertWrappedAdvanceBudgetDiagnostics();
    }

    private static void AssertWrappedAdvanceBudgetDiagnostics()
    {
        for (var wrappingDepth = 1; wrappingDepth <= 2; wrappingDepth++)
        {
            var fixture = Ready(castAt: 40);
            Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "包装异常前合法起手已接纳");
            var accepted = fixture.Runtime.ReadSnapshot();
            var identity = MutableIdentity(fixture.World);
            var budget = BudgetFailure();
            Exception failure = budget;
            for (var depth = 0; depth < wrappingDepth; depth++)
            {
                failure = new InvalidOperationException("包装预算异常 " + depth, failure);
            }
            fixture.Handler.ResolveRule = context => throw failure;

            var fault = fixture.Runtime.Advance();
            Equal(BattlePhase.Faulted, fault.Snapshot.Phase, "落地异常即使被包装也进入故障");
            Equal(Json(accepted.Actors), Json(fault.Snapshot.Actors), "包装预算失败不接纳部分角色状态");
            Equal(Json(accepted.Timeline), Json(fault.Snapshot.Timeline), "包装预算失败不消费完成事件");
            Equal(identity, MutableIdentity(fixture.World), "包装预算失败不消费随机与排程身份");
            var payload = fault.Batch.Events.Single().Payload as BattleFaultedPayload;
            Require(payload != null && ReferenceEquals(budget.Diagnostic, payload.BudgetDiagnostic),
                "一层及多层包装均原样传递已冻结诊断");
            Require(fault.Snapshot.Fault.Contains("包装预算异常"), "兼容故障文本仍保留外层异常信息");
            Require(fixture.Runtime.Advance().Batch == null, "包装故障不逐帧重试");
        }

        var ordinary = Ready(castAt: 40);
        Require(ordinary.Runtime.Submit(Intent(ordinary)).Accepted, "普通异常前合法起手已接纳");
        ordinary.Handler.ResolveRule = context => throw new InvalidOperationException("普通计算故障",
            new OverflowException("非预算原因"));
        var ordinaryFault = ordinary.Runtime.Advance();
        var ordinaryPayload = ordinaryFault.Batch.Events.Single().Payload as BattleFaultedPayload;
        Require(ordinaryPayload != null && ordinaryPayload.BudgetDiagnostic == null,
            "非预算异常及其内层不伪造预算诊断");
    }

    private static void AssertUnavailableBudgetEstimate(BattlePreview preview)
    {
        Require(preview.IsValid && preview.Candidate.IsAvailable, "C02 精确起手合法，额外估计失败独立呈现");
        Require(preview.Failure == null, "起手本身没有预算失败");
        var estimate = preview.ConditionalEstimate;
        Require(estimate != null && !estimate.IsAvailable, "额外条件估计不可用");
        Equal(BattleCandidateAccuracy.ConditionalEstimate, estimate.Accuracy, "不可用估计仍说明条件性");
        Equal(preview.StateRevision, estimate.ObservedStateRevision, "不可用估计保留观察修订");
        Equal(preview.ResolveAt, estimate.ResolveAt, "不可用估计保留预计落地 AT");
        Require(estimate.Step == null && estimate.Snapshot == null && estimate.Batch == null,
            "不暴露失败估计的部分结束状态或批次");
        Equal(0, estimate.CombatFacts.Count, "不暴露失败估计的部分事实");
        Equal(BattleCandidateFailureCode.ExecutionBudgetExceeded, estimate.Failure.Code, "失败保留预算分类");
        Equal("Depth", estimate.Failure.BudgetKind, "失败保留真实预算种类");
        Equal(9L, estimate.Failure.Used, "失败保留真实超限深度");
        Equal(8L, estimate.Failure.Limit, "失败保留预算上限");
        Require(estimate.Failure.Diagnostic != null && estimate.Failure.Diagnostic.Chain.Count > 0,
            "不可用估计携带结构化父链诊断");
    }

    private static void FeatureForkIsolatesBuffLayersBindingsAndContributions()
    {
        var rule = new BattleReactionRule("kernel.bound", BattleReactionTrigger.DamageTaken,
            BattleReactionTarget.Self, new[] { BattleEffectDefinition.Heal(1) }, charges: 3, cooldownAt: 70);
        var mark = new BattleBuffDefinition(MarkBuffId, BattleBuffDurationKind.FixedAt, durationAt: 100,
            stackPolicy: BattleBuffStackPolicy.StackAndRefresh, maxLayers: 3,
            modifiers: new[] { Flat(BattleAttributeId.Defense, 4) }, tags: new[] { MarkTag }, reactions: new[] { rule });
        var fixture = Ready(features: new BattleFeatureSet(new BattleBuffCatalog(new[] { mark }),
            new[] { Contribution(3, "permanent", tags: new[] { "kernel.permanent" }) }), effects: new[] { ApplyBuff(MarkBuffId) });
        Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "准备真实 Buff、逐层来源与绑定");
        var origin = Data(fixture.World);
        var before = FullFingerprint(fixture.World);
        var copy = origin.Fork();
        var sibling = origin.Fork();
        var features = copy.ActorsById[3].Features;
        features.Buffs[0].RemainingUses = 0;
        features.Buffs[0].ExpiresAt = 1;
        features.Buffs[0].Layers.Clear();
        features.Bindings[0].RemainingCharges = 0;
        features.Bindings[0].ReadyAt = 999;
        features.Contributions.Clear();
        features.Invalidate();
        copy.Random.ReserveContext();
        copy.Timeline.Clear();
        Equal(before, FullFingerprint(fixture.World), "复制后的逐层进度、绑定、来源、缓存和排程不影响权威");
        Equal(FeatureLedger(origin), FeatureLedger(sibling), "兄弟副本的全部特性账本保持原值");
        Require(!ReferenceEquals(origin.ActorsById[3].Features.Buffs[0], features.Buffs[0]), "Buff 实例深复制");
        Require(!ReferenceEquals(origin.ActorsById[3].Features.Bindings[0], features.Bindings[0]), "次数及冷却绑定深复制");
    }

    private static void DelayedCompletionUsesCurrentTagContext()
    {
        var doubled = new BattleContextRule("kernel.tagged-double", 20000, abilityId: AbilityId,
            conditions: new[] { new BattleFactCondition(requiredTag: MarkTag) });
        var targetContribution = Contribution(3, "tagged", tags: new[] { MarkTag });
        var features = new BattleFeatureSet(contributions: new[]
        {
            Contribution(1, "context", contextRules: new[] { doubled }), targetContribution
        });
        var fixture = Ready(castAt: 40, features: features, effects: new[] { BattleEffectDefinition.PhysicalDamage() });
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        Equal(30, preview.PredictedHits.Single().Damage, "观察时标签使直接估计倍率加倍");
        Equal(70, preview.ConditionalEstimate.Snapshot.GetActor(3).Hp, "条件估计使用观察时标签");
        Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "精确起手接纳");
        var target = Data(fixture.World).ActorsById[3];
        target.Features.Contributions.Clear();
        target.Features.Invalidate();
        var completed = fixture.Runtime.Advance();
        Equal(85, completed.Snapshot.GetActor(3).Hp, "正式落地读取当前标签和上下文倍率");
        Require(!completed.Snapshot.GetActor(3).Tags.Contains(MarkTag), "正式结束快照使用当前标签");
    }

    private static void DelayedTickContextDoesNotConsumeCastRandom()
    {
        var dot = new BattleBuffDefinition("kernel.dot", BattleBuffDurationKind.FixedAt, durationAt: 80,
            tickIntervalAt: 10, tickCount: 2, tickEffects: new[] { BattleEffectDefinition.DirectDamage(1) });
        var fixture = Ready(castAt: 40, features: RandomFeatures(new[] { dot }), effects: new[] { BattleEffectDefinition.PhysicalDamage() });
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "准备随机吟唱");
        var data = Data(fixture.World);
        var setup = new BattleExecutionContext(fixture.World, data, fixture.Space);
        var source = BattleSourceIdentity.Ability(1, "kernel.dot-setup");
        var applied = BattleFeatureRuntime.Apply(setup, 3, new BattleApplyBuffOutcome(3, dot.BuffId),
            new BattleOutcomeOrigin
            {
                SourceActorId = 1,
                SourceView = setup.Actor(1),
                Source = source,
                SourceHandle = source.Key,
                AbilityId = "kernel.dot-setup"
            }, new List<BattleEvent>());
        Require(applied.Succeeded, "准备独立 Tick 工作");
        var savedRandom = Json(data.ActorsById[1].Cast.Random);
        var reserved = data.Random.ReservedContexts;
        var firstTick = fixture.Runtime.Advance();
        Equal(10L, firstTick.Snapshot.At, "先执行 Buff Tick");
        Require(firstTick.Batch.CombatFacts.Any(fact => fact.Kind == BattleCombatFactKind.Damage), "Tick 进入完整波次事实");
        Equal(reserved + 1, Data(fixture.World).Random.ReservedContexts, "Tick 使用自己的根随机上下文");
        Equal(savedRandom, Json(Data(fixture.World).ActorsById[1].Cast.Random), "Tick 概率反应不消费吟唱随机流");
        var secondTick = fixture.Runtime.Advance();
        Equal(20L, secondTick.Snapshot.At, "执行第二跳");
        Equal(savedRandom, Json(Data(fixture.World).ActorsById[1].Cast.Random), "多次 Tick 仍保持局部隔离");
        var mainBeforeCompletion = Json(Data(fixture.World).Random);
        var completion = fixture.Runtime.Advance();
        Equal(40L, completion.Snapshot.At, "Tick 后执行延迟完成");
        Equal(mainBeforeCompletion, Json(Data(fixture.World).Random), "延迟完成不再预留主随机流");
        Equal(Json(FactShape(preview.ConditionalEstimate.CombatFacts)), Json(FactShape(completion.Batch.CombatFacts)),
            "Tick 后同根暴击和反应抽样与条件估计一致");
    }

    private static void AppliedBuffPreservesAbilityIdentityForTickContext()
    {
        foreach (var castAt in new[] { 0L, 40L })
        {
            var dot = new BattleBuffDefinition("kernel.context-dot", BattleBuffDurationKind.FixedAt, durationAt: 80,
                tickIntervalAt: 10, tickCount: 1, tickEffects: new[] { BattleEffectDefinition.DirectDamage(2) });
            var doubled = new BattleContextRule("kernel.ability-tick", 20000, abilityId: AbilityId);
            var features = new BattleFeatureSet(new BattleBuffCatalog(new[] { dot }),
                new[] { Contribution(1, "tick-context", contextRules: new[] { doubled }) });
            var fixture = Ready(castAt: castAt, features: features, effects: new[] { ApplyBuff(dot.BuffId) });
            var preview = fixture.Runtime.Evaluate(Intent(fixture));
            Require(preview.IsValid && preview.Candidate.IsAvailable, "带能力上下文的 Buff 候选可用");
            var submit = fixture.Runtime.Submit(Intent(fixture));
            Require(submit.Accepted, "正式施加 Buff 的行动接纳");
            Equal(Json(preview.Candidate.Step), Json(submit.Step), "能力来源的精确候选与提交一致");
            if (castAt > 0)
            {
                Require(preview.ConditionalEstimate.IsAvailable, "延迟 Buff 的落地估计可用");
                fixture.Runtime.Advance();
            }

            var buff = Data(fixture.World).ActorsById[3].Features.Buffs.Single();
            Equal(AbilityId, buff.AbilityId, "Buff 实例记录真实 AbilityId，效果坐标独立保存");
            var tick = fixture.Runtime.Advance();
            Equal(castAt + 10, tick.Snapshot.At, "按实际施加 AT 安排首跳");
            Equal(96, tick.Snapshot.GetActor(3).Hp, "Tick 继续匹配原能力的双倍上下文规则");
            var damage = tick.Batch.CombatFacts.Single(fact => fact.Kind == BattleCombatFactKind.Damage);
            Equal(4, damage.RequestedAmount, "Tick 的上下文倍率进入统一效果执行");
            Require(damage.EffectPath.StartsWith(AbilityId + "/buff:", StringComparison.Ordinal),
                "Tick 诊断从真实 AbilityId 追溯到实例与跳数");
        }
    }

    private static Fixture PartialFailureFixture()
    {
        var buff = new BattleBuffDefinition(MarkBuffId, BattleBuffDurationKind.FixedAt, durationAt: 90,
            modifiers: new[] { Flat(BattleAttributeId.Defense, 4) }, tags: new[] { MarkTag },
            onApplyEffects: new[] { new BattleEffectDefinition(EffectId) });
        var features = new BattleFeatureSet(new BattleBuffCatalog(new[] { buff }),
            new[] { Contribution(1, "partial", CriticalModifiers(5000)) }, runSeed: 71);
        return Ready(features: features, effects: new[] { BattleEffectDefinition.PhysicalDamage(), ApplyBuff(MarkBuffId) });
    }

    private static Fixture ReactionBudgetFixture(long castAt = 0)
    {
        var buffs = new List<BattleBuffDefinition> { MarkBuff() };
        buffs.AddRange(ReactionDepthBudgetBuffs());
        var contributions = new List<BattleActorContribution> { Contribution(1, "depth-source", CriticalModifiers(5000)) };
        contributions.AddRange(ReactionDepthBudgetContributions());
        var features = new BattleFeatureSet(new BattleBuffCatalog(buffs), contributions, runSeed: 71);
        return Ready(castAt: castAt, features: features, effects: new[] { BattleEffectDefinition.PhysicalDamage(), ApplyBuff(MarkBuffId) });
    }

    private static IEnumerable<BattleBuffDefinition> ReactionDepthBudgetBuffs()
    {
        return Enumerable.Range(1, BattleFeatureLimits.MaxReactionDepth + 1)
            .Select(depth => new BattleBuffDefinition("kernel.depth." + depth, tags: new[] { "kernel.depth." + depth }));
    }

    private static IEnumerable<BattleActorContribution> ReactionDepthBudgetContributions()
    {
        return Enumerable.Range(1, BattleFeatureLimits.MaxReactionDepth + 1).Select(depth =>
        {
            var previousTag = depth == 1 ? MarkTag : "kernel.depth." + (depth - 1);
            var rule = new BattleReactionRule("kernel.depth." + depth, BattleReactionTrigger.BuffApplied,
                BattleReactionTarget.EventSource, new[] { ApplyBuff("kernel.depth." + depth) },
                conditions: new[]
                {
                    new BattleFactCondition(moment: BattleObservationMoment.After, requiredTag: previousTag,
                        forbiddenTag: "kernel.depth." + (depth + 1))
                }, allowChain: true);
            return Contribution(depth % 2 == 1 ? 3 : 1, "depth-binding-" + depth, reactions: new[] { rule });
        });
    }

    private static BattleFeatureSet RandomFeatures(IEnumerable<BattleBuffDefinition> extraBuffs = null)
    {
        var reaction = new BattleReactionRule("kernel.random-heal", BattleReactionTrigger.DamageDealt,
            BattleReactionTarget.Self, new[] { BattleEffectDefinition.Heal(6) }, probabilityBp: 5000, charges: 3, cooldownAt: 10);
        var buffs = new List<BattleBuffDefinition> { MarkBuff() };
        buffs.AddRange(extraBuffs ?? Array.Empty<BattleBuffDefinition>());
        return new BattleFeatureSet(new BattleBuffCatalog(buffs), new[]
        {
            Contribution(1, "random-source", CriticalModifiers(5000), reactions: new[] { reaction }),
            Contribution(3, "random-target", CriticalModifiers(5000))
        }, runSeed: 71, encounterOrdinal: 2, encounterId: "kernel.random");
    }

    private static BattleBuffDefinition MarkBuff()
    {
        return new BattleBuffDefinition(MarkBuffId, BattleBuffDurationKind.FixedAt, durationAt: 90,
            modifiers: new[] { Flat(BattleAttributeId.Defense, -2) }, tags: new[] { MarkTag });
    }

    private static BattleEffectDefinition ApplyBuff(string buffId)
    {
        return BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec(buffId));
    }

    private static BattleAttributeModifier Flat(BattleAttributeId attribute, long value)
    {
        return new BattleAttributeModifier(attribute, BattleModifierOperation.Flat, value,
            "kernel.flat." + attribute, "kernel.definition");
    }

    private static BattleAttributeModifier[] CriticalModifiers(int probabilityBp)
    {
        return new[]
        {
            new BattleAttributeModifier(BattleAttributeId.CritRate, BattleModifierOperation.Override,
                probabilityBp, "kernel.crit-rate", "kernel.definition"),
            new BattleAttributeModifier(BattleAttributeId.CritMultiplier, BattleModifierOperation.Override,
                20000, "kernel.crit-multiplier", "kernel.definition")
        };
    }

    private static BattleActorContribution Contribution(
        int actorId,
        string handle,
        IEnumerable<BattleAttributeModifier> modifiers = null,
        IEnumerable<string> tags = null,
        IEnumerable<BattleReactionRule> reactions = null,
        IEnumerable<BattleContextRule> contextRules = null)
    {
        return new BattleActorContribution(actorId, BattleSourceIdentity.Relic("kernel.actor." + actorId, handle),
            "kernel.source." + handle, modifiers, tags, reactions: reactions, contextRules: contextRules);
    }

    private static void AssertOrderedFacts(BattleCandidatePreview candidate)
    {
        var facts = candidate.CombatFacts;
        Equal(string.Join(",", facts.Select(fact => fact.Sequence).OrderBy(sequence => sequence)),
            string.Join(",", facts.Select(fact => fact.Sequence)), "事实按执行序号发布");
        Equal(facts.Count, facts.Select(fact => fact.Sequence).Distinct().Count(), "事实序号不重复");
        foreach (var fact in facts.Where(fact => fact.ParentSequence.HasValue))
        {
            Require(facts.Any(parent => parent.Sequence == fact.ParentSequence && parent.Sequence < fact.Sequence), "派生事实具有较早的真实父事实");
        }
    }

    private static IEnumerable<object> FactShape(IEnumerable<BattleCombatFact> facts)
    {
        return facts.Select(fact => (object)new
        {
            fact.Kind,
            fact.SourceActorId,
            fact.RuleOwnerActorId,
            fact.TargetActorId,
            fact.RequestedAmount,
            fact.ActualAmount,
            fact.IsCritical,
            fact.Depth,
            Source = fact.SourceIdentity.Key
        });
    }

    private static string FullFingerprint(BattleWorld world)
    {
        var data = Data(world);
        return Fingerprint(world) + "|" + Json(new
        {
            data.BatchId,
            data.EventSequence,
            data.DecisionSequence,
            data.InitialBatch,
            data.PendingFaultBatch,
            Ledger = FeatureLedger(data)
        });
    }

    private static string FeatureLedger(BattleWorldData data)
    {
        return Json(new
        {
            data.BuffSequence,
            data.BindingSequence,
            data.CombatFactSequence,
            data.LastCombatFacts,
            data.Random,
            Actors = data.Actors.Select(actor => new
            {
                actor.Definition.ActorId,
                actor.Features.AttributeRevision,
                actor.Features.CachedAttributes,
                actor.Features.Contributions,
                Buffs = actor.Features.Buffs.Select(buff => new
                {
                    buff.InstanceId,
                    buff.Source,
                    buff.SourceHandle,
                    buff.ApplicationSourceHandle,
                    buff.AbilityId,
                    buff.ExpiresAt,
                    buff.ExpiryGeneration,
                    buff.NextTickAt,
                    buff.RemainingTicks,
                    buff.RemainingUses,
                    buff.Layers
                }),
                Bindings = actor.Features.Bindings.Select(binding => new
                {
                    binding.BindingId,
                    binding.SourceHandle,
                    binding.BuffInstanceId,
                    binding.Rule.RuleId,
                    binding.RemainingCharges,
                    binding.ReadyAt
                }),
                CastRandom = actor.Cast?.Random
            })
        });
    }
}
