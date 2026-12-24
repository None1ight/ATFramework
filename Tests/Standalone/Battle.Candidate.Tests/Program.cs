using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using ATFramework.Battle;
using ATFramework.Battle.Tests;

internal static partial class Program
{
    private const string AbilityId = "kernel.probe";
    private const string EffectId = "kernel.effect";
    private const string BuffId = "kernel.buff";

    private static int Main()
    {
        var scenarios = new Action[]
        {
            PlanningAndEffectsAreSeparate,
            ExactCandidateMatchesRecomputedSubmit,
            DirectHitsKeepRequestedDamageAndDeathOrder,
            RepeatedPreviewAndAiKeepAuthorityUnchanged,
            OrdinaryRejectionKeepsAuthorityUnchanged,
            BudgetRejectionKeepsDecisionAndDiagnostics,
            DelayedCandidateSeparatesStartAndEstimate,
            DelayedCompletionReadsCurrentDefense,
            DelayedCompletionReadsCurrentPosition,
            DelayedBudgetFailureFaultsOnlyOnAdvance,
            EvaluateOverflowDiscardsPartialWritesAndDeliversFaultOnce,
            SubmitOverflowDiscardsPartialWrites,
            ProcessorReentryCannotOverwriteNewerSubmit,
            SpaceReentryCannotOverwriteNewerSubmit,
            ReentrantFaultCannotBeOverwritten,
            ForkKeepsMutableStateAndRandomIndependent,
            FrozenPreviewStaysUnchangedAfterSubmit,
            BattleCoreScenarios.C18_FailedCompletionPreservesCastAndExistingStatus,
            BuffCriticalAndReactionCandidateMatchesSubmit,
            RandomizedFeaturePreviewsAndAiKeepAuthorityUnchanged,
            PartialBuffBudgetFailureDiscardsCandidate,
            PartialBuffProcessorFailureKeepsLegacyFaultContract,
            ReactionDepthBudgetDiscardsPartialFactsAndRng,
            DelayedRandomContextSurvivesInterveningAction,
            DelayedCancellationKeepsConsumedReservation,
            DelayedReactionEstimateBudgetKeepsLegalStart,
            DelayedEstimateBudgetCanDisappearBeforeCompletion,
            DelayedDirectProjectionBudgetRejectsCandidate,
            DelayedReactionInstalledAfterStartFaultsOnlyOnAdvance,
            FeatureForkIsolatesBuffLayersBindingsAndContributions,
            DelayedCompletionUsesCurrentTagContext,
            DelayedTickContextDoesNotConsumeCastRandom,
            AppliedBuffPreservesAbilityIdentityForTickContext
        };
        var failures = 0;
        foreach (var scenario in scenarios)
        {
            try
            {
                scenario();
                Console.WriteLine("PASS " + scenario.Method.Name);
            }
            catch (Exception exception)
            {
                failures++;
                Console.Error.WriteLine("FAIL " + scenario.Method.Name + ": " + exception);
            }
        }

        Console.WriteLine((scenarios.Length - failures) + "/" + scenarios.Length + " candidate scenarios passed.");
        return failures == 0 ? 0 : 1;
    }

    private static void PlanningAndEffectsAreSeparate()
    {
        var fixture = Ready();
        var intent = Intent(fixture);
        var before = Fingerprint(fixture.World);
        var plan = fixture.World.Get<BattleActionComponent>().BuildPlan(fixture.World.Read(), intent);
        Require(plan.Preview.IsValid, "单独规划应通过合法性校验");
        Equal(0, fixture.Handler.Calls, "BuildPlan 不展开效果");
        Require(plan.Effects == null || plan.Effects.Count == 0, "BuildPlan 不携带另一套近似结算");
        var preview = fixture.World.EvaluateForPlanning(intent, fixture.Space);
        Require(preview.Candidate.IsAvailable, "AI 入口同样执行完整候选");
        Equal(1, fixture.Handler.Calls, "统一候选只展开一次根效果");
        Equal(before, Fingerprint(fixture.World), "规划及候选不改变权威状态");
    }

    private static void ExactCandidateMatchesRecomputedSubmit()
    {
        var fixture = Ready();
        fixture.Handler.ResolveRule = context => new BattleEffectOutcome[]
        {
            new BattleDamageOutcome(context.Target.ActorId, 7),
            new BattleHealOutcome(context.Target.ActorId, 2),
            new BattleApplyBuffOutcome(context.Target.ActorId, BuffId),
            new BattleDefenseOutcome(context.Target.ActorId)
        };
        var intent = Intent(fixture, new BattlePoint(0, 1));
        var before = Fingerprint(fixture.World);
        var preview = fixture.Runtime.Evaluate(intent);
        Require(preview.IsValid && preview.Candidate.IsAvailable, "即时完整候选可用");
        Equal(BattleCandidateAccuracy.Exact, preview.Candidate.Accuracy, "即时结果标为精确");
        Equal(95, preview.Candidate.Snapshot.GetActor(3).Hp, "最终状态包含伤害和治疗");
        Equal(55, preview.Candidate.Snapshot.GetActor(1).Ep, "最终状态包含费用");
        Equal(1, preview.Candidate.Snapshot.GetActor(3).Buffs.Count, "最终状态包含周期 Buff 实例");
        Require(preview.Candidate.Snapshot.GetActor(3).IsDefending, "最终状态包含姿态");
        Equal(7, preview.PredictedHits.Single().Damage, "旧字段保留直接伤害请求");
        Equal(93, preview.PredictedHits.Single().HpAfter, "旧字段保留直接 HP 投影");
        Equal(before, Fingerprint(fixture.World), "完整落地仍只写候选");
        var submit = fixture.Runtime.Submit(intent);
        Require(submit.Accepted, "正式重新执行后接纳");
        Equal(2, fixture.Handler.Calls, "Submit 不复用旧预览结果");
        Equal(Json(preview.Candidate.Step), Json(submit.Step), "最终快照与有序批次一致");
        Equal(Json(preview.PredictedHits), Json(submit.Preview.PredictedHits), "提交直接字段兼容");
        Equal(Json(preview.PredictedEffects), Json(submit.Preview.PredictedEffects), "提交效果字段兼容");
        Equal(Json(preview.Candidate.CombatFacts), Json(submit.Preview.Candidate.CombatFacts), "额外事实一致");
    }

    private static void DirectHitsKeepRequestedDamageAndDeathOrder()
    {
        var fixture = Ready();
        fixture.Handler.ResolveRule = context => new BattleEffectOutcome[]
        {
            new BattleDamageOutcome(context.Target.ActorId, 150),
            new BattleHealOutcome(context.Target.ActorId, 20),
            new BattleDamageOutcome(context.Target.ActorId, 9)
        };
        var intent = Intent(fixture);
        var preview = fixture.Runtime.Evaluate(intent);
        Equal(1, preview.PredictedHits.Count, "致死后的直接伤害和治疗跳过");
        Equal(150, preview.PredictedHits[0].Damage, "过量请求不可替换成实际损血");
        Equal(100, preview.PredictedHits[0].HpBefore, "直接字段记录原始 HP");
        Equal(0, preview.PredictedHits[0].HpAfter, "直接字段裁剪 HP 下界");
        Equal(BattlePhase.Ended, preview.Candidate.Snapshot.Phase, "完整候选包含死亡和胜负");
        Equal(BattleEventKind.ActorDied, preview.Candidate.Batch.Events[^2].Kind, "死亡先于结束");
        Equal(BattleEventKind.BattleEnded, preview.Candidate.Batch.Events[^1].Kind, "结束事实位于末尾");
        var submit = fixture.Runtime.Submit(intent);
        Require(submit.Accepted, "致死行动接纳");
        Equal(Json(preview.Candidate.Step), Json(submit.Step), "致死预览和正式批次相同");
    }

    private static void RepeatedPreviewAndAiKeepAuthorityUnchanged()
    {
        var fixture = Ready();
        var intent = Intent(fixture);
        var before = Fingerprint(fixture.World);
        string candidate = null;
        for (var index = 0; index < 100; index++)
        {
            var preview = index % 2 == 0
                ? fixture.Runtime.Evaluate(intent)
                : fixture.World.EvaluateForPlanning(intent, fixture.Space);
            Require(preview.IsValid, "重复预览保持合法");
            var current = Json(preview.Candidate.Step);
            candidate = candidate ?? current;
            Equal(candidate, current, "预览身份、排程和有序事实完全来自独立副本");
            Equal(before, Fingerprint(fixture.World), "100 次预览不改变权威事实和 RNG");
        }

        var plan = BattleAiPlanner.Plan(fixture.Runtime, new BattleCoreScenarios.ManualClock());
        Require(plan.Intent != null, "AI 完成有界规划");
        Equal(before, Fingerprint(fixture.World), "AI 候选同样不污染权威状态");
        Require(fixture.Runtime.TakeFaultStep() == null, "合法规划不发布故障通知");
    }

    private static void OrdinaryRejectionKeepsAuthorityUnchanged()
    {
        var fixture = Ready();
        var before = Fingerprint(fixture.World);
        var intent = BattleActionIntent.UseAbility(1, 0, AbilityId, targetActorId: 3);
        Equal(BattleRejectCode.StaleDecisionToken, fixture.Runtime.Evaluate(intent).RejectCode, "预览普通拒绝");
        Equal(BattleRejectCode.StaleDecisionToken, fixture.World.EvaluateForPlanning(intent, fixture.Space).RejectCode,
            "AI 普通拒绝");
        Require(!fixture.Runtime.Submit(intent).Accepted, "提交普通拒绝");
        Equal(before, Fingerprint(fixture.World), "普通拒绝保留全部权威状态");
        Equal(0, fixture.Handler.Calls, "拒绝时不调用处理器");
    }

    private static void BudgetRejectionKeepsDecisionAndDiagnostics()
    {
        var fixture = Ready();
        fixture.Handler.ResolveRule = context => throw BudgetFailure();
        var intent = Intent(fixture);
        var before = Fingerprint(fixture.World);
        AssertBudget(fixture.Runtime.Evaluate(intent));
        AssertBudget(fixture.World.EvaluateForPlanning(intent, fixture.Space));
        var submit = fixture.Runtime.Submit(intent);
        Require(!submit.Accepted && submit.Step.Batch == null, "预算拒绝不发布部分批次");
        AssertBudget(submit.Preview);
        Equal(before, Fingerprint(fixture.World), "预算拒绝保留资源、身份、决策和 RNG");
        Require(fixture.Runtime.TakeFaultStep() == null, "预算拒绝不故障");
        var wait = fixture.Runtime.Submit(Wait(fixture));
        Require(wait.Accepted, "同一决策仍允许选择另一合法行动");
    }

    private static void DelayedCandidateSeparatesStartAndEstimate()
    {
        var fixture = Ready(castAt: 40, enemyReadyAt: 5);
        var intent = Intent(fixture);
        var before = Fingerprint(fixture.World);
        var preview = fixture.Runtime.Evaluate(intent);
        var exact = preview.Candidate;
        var estimate = preview.ConditionalEstimate;
        Equal(BattleCandidateAccuracy.Exact, exact.Accuracy, "起手标为精确");
        Equal(0L, exact.Snapshot.At, "起手不推进 AT");
        Equal(100, exact.Snapshot.GetActor(3).Hp, "起手不提前伤害");
        Equal(55, exact.Snapshot.GetActor(1).Ep, "起手精确扣费");
        Require(exact.Snapshot.GetActor(1).CastingActionId.HasValue, "起手包含吟唱及排程");
        Require(estimate.IsAvailable, "额外条件估计可用");
        Equal(BattleCandidateAccuracy.ConditionalEstimate, estimate.Accuracy, "效果显式标条件估计");
        Equal(preview.StateRevision, estimate.ObservedStateRevision, "估计记录观察修订");
        Equal(40L, estimate.ResolveAt.Value, "估计记录落地 AT");
        Equal(40L, estimate.Snapshot.At, "估计标明落地观察时间");
        Equal(93, estimate.Snapshot.GetActor(3).Hp, "估计调用落地执行器");
        Require(!estimate.Batch.Events.Any(item => item.Kind == BattleEventKind.DecisionOpened),
            "估计不执行其间敌方就绪工作");
        Equal(before, Fingerprint(fixture.World), "起手及估计副本都丢弃");
        var submit = fixture.Runtime.Submit(intent);
        Require(submit.Accepted, "正式接纳起手");
        Equal(Json(exact.Step), Json(submit.Step), "起手候选与正式接纳一致");
        Equal(100, fixture.Runtime.ReadSnapshot().GetActor(3).Hp, "估计结果不可接纳成真正落地");
    }

    private static void DelayedCompletionReadsCurrentDefense()
    {
        var fixture = Ready(castAt: 40, enemyReadyAt: 5);
        fixture.Handler.ResolveRule = context => new BattleEffectOutcome[]
        {
            new BattleDamageOutcome(context.Target.ActorId, context.Target.IsDefending ? 1 : 7)
        };
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        Equal(93, preview.ConditionalEstimate.Snapshot.GetActor(3).Hp, "估计使用当前未防御状态");
        Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "起手接纳");
        fixture.Runtime.Advance();
        Equal(3, fixture.Runtime.ReadSnapshot().DecisionActorId.Value, "期间敌方先决策");
        var snapshot = fixture.Runtime.ReadSnapshot();
        Require(fixture.Runtime.Submit(new BattleActionIntent(3, snapshot.DecisionToken.Value,
            BattleCommandKind.Defend)).Accepted, "敌方进入防御");
        fixture.Runtime.Advance();
        Equal(99, fixture.Runtime.ReadSnapshot().GetActor(3).Hp, "正式落地重新读取届时防御");
    }

    private static void DelayedCompletionReadsCurrentPosition()
    {
        var fixture = Ready(castAt: 40, enemyReadyAt: 5);
        var preview = fixture.Runtime.Evaluate(Intent(fixture));
        Equal(93, preview.ConditionalEstimate.Snapshot.GetActor(3).Hp, "估计在当前射程内");
        Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "起手接纳");
        fixture.Runtime.Advance();
        var snapshot = fixture.Runtime.ReadSnapshot();
        var move = new BattleActionIntent(3, snapshot.DecisionToken.Value, BattleCommandKind.Wait,
            new BattlePoint(7, 0));
        Require(fixture.Runtime.Submit(move).Accepted, "目标在期间移动出射程");
        fixture.Runtime.Advance();
        Equal(100, fixture.Runtime.ReadSnapshot().GetActor(3).Hp, "正式落地按届时位置不命中");
        Require(!fixture.Runtime.ReadSnapshot().GetActor(1).CastingActionId.HasValue, "空命中仍完成吟唱");
    }

    private static void DelayedBudgetFailureFaultsOnlyOnAdvance()
    {
        var fixture = Ready(castAt: 40);
        fixture.Handler.ResolveRule = context => context.At > 0
            ? throw BudgetFailure()
            : new BattleEffectOutcome[] { new BattleDamageOutcome(context.Target.ActorId, 7) };
        Require(fixture.Runtime.Evaluate(Intent(fixture)).IsValid, "当前输入估计不执行未来处理器");
        Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "预算未耗尽的起手接纳");
        var before = fixture.Runtime.ReadSnapshot();
        var dataBefore = MutableIdentity(fixture.World);
        var step = fixture.Runtime.Advance();
        Equal(BattlePhase.Faulted, step.Snapshot.Phase, "必须执行的时间轴预算失败进入故障");
        Equal(Json(before.Actors), Json(step.Snapshot.Actors), "失败保留起手后的费用和吟唱状态");
        Equal(Json(before.Timeline), Json(step.Snapshot.Timeline), "失败不消费完成条目或恢复排程");
        Equal(before.At, step.Snapshot.At, "失败不推进时间");
        Equal(dataBefore, MutableIdentity(fixture.World), "失败不消耗行动、排程、状态和随机身份");
        Require(step.Snapshot.Fault.Contains("EffectResults"), "故障消息保留预算位置");
        Equal(BattleEventKind.Faulted, step.Batch.Events.Single().Kind, "只发布故障事实");
        Require(fixture.Runtime.Advance().Batch == null, "故障之后不每帧重试");
    }

    private static void EvaluateOverflowDiscardsPartialWritesAndDeliversFaultOnce()
    {
        var fixture = Ready();
        Data(fixture.World).EventSequence = long.MaxValue - 3;
        var before = fixture.Runtime.ReadSnapshot();
        var identity = MutableIdentity(fixture.World);
        var preview = fixture.Runtime.Evaluate(Intent(fixture, new BattlePoint(0, 1)));
        Equal(BattleRejectCode.BattleFaulted, preview.RejectCode, "旧 Evaluate 内部异常契约保留");
        Equal(BattleCandidateFailureCode.ArithmeticOverflow, preview.Failure.Code, "结构化溢出诊断");
        var after = fixture.Runtime.ReadSnapshot();
        Equal(Json(before.Actors), Json(after.Actors), "已移动、扣费、伤害的候选全部回滚");
        Equal(Json(before.Timeline), Json(after.Timeline), "排程全部回滚");
        Equal(identity, MutableIdentity(fixture.World), "失败候选的身份和 RNG 全部回滚");
        var fault = fixture.Runtime.TakeFaultStep();
        Equal(BattleEventKind.Faulted, fault.Batch.Events.Single().Kind, "故障通知不含部分行动");
        Require(fixture.Runtime.TakeFaultStep() == null, "故障通知只交付一次");
        fixture.Runtime.Evaluate(IntentFrom(before));
        Require(fixture.Runtime.TakeFaultStep() == null, "已故障预览不重复通知");
    }

    private static void SubmitOverflowDiscardsPartialWrites()
    {
        var fixture = Ready();
        Data(fixture.World).EventSequence = long.MaxValue - 3;
        var before = fixture.Runtime.ReadSnapshot();
        var identity = MutableIdentity(fixture.World);
        var result = fixture.Runtime.Submit(Intent(fixture, new BattlePoint(0, 1)));
        Require(!result.Accepted, "异常提交不接纳");
        Equal(BattleRejectCode.BattleFaulted, result.RejectCode, "提交异常遵循旧故障契约");
        Equal(Json(before.Actors), Json(result.Step.Snapshot.Actors), "部分提交资源和位置回滚");
        Equal(identity, MutableIdentity(fixture.World), "部分提交身份和 RNG 回滚");
        Equal(BattleEventKind.Faulted, result.Step.Batch.Events.Single().Kind, "只返回故障批次");
    }

    private static void ProcessorReentryCannotOverwriteNewerSubmit()
    {
        var fixture = Ready();
        SubmitResult nested = null;
        fixture.Handler.OnResolve = () => nested = fixture.Runtime.Submit(Wait(fixture));
        var result = fixture.Runtime.Submit(Intent(fixture));
        Require(nested != null && nested.Accepted, "同步处理器重入已接纳另一行动");
        Equal(BattleRejectCode.StaleDecisionToken, result.RejectCode, "旧外层候选不能覆盖新事务");
        Equal(Json(nested.Step.Snapshot), Json(fixture.Runtime.ReadSnapshot()), "只保留重入成功事务");
        Equal(100, fixture.Runtime.ReadSnapshot().GetActor(3).Hp, "外层伤害未接纳");
    }

    private static void SpaceReentryCannotOverwriteNewerSubmit()
    {
        var fixture = Ready();
        SubmitResult nested = null;
        fixture.Space.OnQuery = () => nested = fixture.Runtime.Submit(Wait(fixture));
        var result = fixture.Runtime.Submit(Intent(fixture));
        Require(nested != null && nested.Accepted, "同步空间端口重入已接纳另一行动");
        Equal(BattleRejectCode.StaleDecisionToken, result.RejectCode, "端口重入使外层候选过期");
        Equal(Json(nested.Step.Snapshot), Json(fixture.Runtime.ReadSnapshot()), "旧副本不覆盖端口重入结果");
    }

    private static void ReentrantFaultCannotBeOverwritten()
    {
        var fixture = Ready();
        fixture.Handler.OnResolve = () => fixture.World.ReportFault("kernel reentry", null);
        var result = fixture.Runtime.Submit(Intent(fixture));
        Require(!result.Accepted, "重入故障后不接纳旧候选");
        Equal(BattleRejectCode.BattleFaulted, result.RejectCode, "保留重入故障状态");
        Equal(60, fixture.Runtime.ReadSnapshot().GetActor(1).Ep, "旧候选费用全部丢弃");
        Equal(100, fixture.Runtime.ReadSnapshot().GetActor(3).Hp, "旧候选伤害全部丢弃");
    }

    private static void ForkKeepsMutableStateAndRandomIndependent()
    {
        var fixture = Ready(castAt: 40);
        var snapshot = fixture.Runtime.ReadSnapshot();
        var applyBuffIntent = BattleActionIntent.UseAbility(snapshot.DecisionActorId.Value,
            snapshot.DecisionToken.Value, "kernel.apply-buff", targetActorId: 3);
        Require(fixture.Runtime.Submit(applyBuffIntent).Accepted, "先经公开入口施加真实周期 Buff");
        fixture.Runtime.Advance();
        Require(fixture.Runtime.Submit(Intent(fixture)).Accepted, "准备已接纳吟唱");
        var origin = Data(fixture.World);
        origin.Random = BattleRandomStream.FromEncounter(11, 0, "kernel-tests");
        origin.ActorsById[1].Cast.Random = origin.Random.ReserveContext();
        var before = Fingerprint(fixture.World);
        var originalCastWords = origin.ActorsById[1].Cast.Random.WordsConsumed;
        var copy = origin.Fork();
        var sibling = origin.Fork();
        copy.ActorsById[1].Hp = 1;
        copy.ActorsById[1].Ep = 0;
        copy.ActorsById[1].Position = new BattlePoint(10, 10);
        copy.ActorsById[1].Cast.ResolveAt++;
        copy.ActorsById[1].Cast.Random.NextBoundedUInt32(10000);
        copy.ActorsById[3].Features.Buffs[0].RemainingTicks--;
        copy.ActorsById[1].Features.Invalidate();
        copy.Random.ReserveContext();
        copy.CreationSequence++;
        copy.Entries.Clear();
        Equal(before, Fingerprint(fixture.World), "资源、吟唱、周期、缓存修订和主 RNG 独立");
        Equal(originalCastWords, origin.ActorsById[1].Cast.Random.WordsConsumed, "延迟 RNG 与原世界独立");
        Equal(originalCastWords, sibling.ActorsById[1].Cast.Random.WordsConsumed, "延迟 RNG 与兄弟 Fork 独立");
        Equal(origin.Entries.Count, sibling.Entries.Count, "兄弟排程独立");
        Equal(origin.ActorsById[3].Features.Buffs[0].RemainingTicks,
            sibling.ActorsById[3].Features.Buffs[0].RemainingTicks, "兄弟周期 Buff 进度独立");
        Require(ReferenceEquals(origin.Actors[0].Definition, copy.Actors[0].Definition), "仅共享冻结定义");
        Require(!ReferenceEquals(origin.Actors[0].Features, copy.Actors[0].Features), "来源和绑定容器独立");
        Require(ReferenceEquals(copy.Actors[0], copy.ActorsById[copy.Actors[0].Definition.ActorId]),
            "Fork 索引与角色列表同源");
    }

    private static void FrozenPreviewStaysUnchangedAfterSubmit()
    {
        var fixture = Ready();
        var intent = Intent(fixture);
        var preview = fixture.Runtime.Evaluate(intent);
        var frozen = Json(preview);
        Throws<NotSupportedException>(() => ((IList<BattleEvent>)preview.Candidate.Batch.Events).Clear());
        Throws<NotSupportedException>(() => ((IList<BattleCombatFact>)preview.Candidate.CombatFacts).Clear());
        Throws<NotSupportedException>(() => ((IList<ActorViewSnapshot>)preview.Candidate.Snapshot.Actors).Clear());
        Require(fixture.Runtime.Submit(intent).Accepted, "正式接纳");
        fixture.Runtime.Advance();
        Equal(frozen, Json(preview), "旧完整预览在后续行动后保持冻结");
    }

    private static void AssertBudget(BattlePreview preview)
    {
        Equal(BattleRejectCode.ContentBudgetExceeded, preview.RejectCode, "明确内容预算拒绝");
        Require(!preview.IsValid && preview.Candidate == null, "预算候选不可用且不暴露部分终态");
        Equal(BattleCandidateFailureCode.ExecutionBudgetExceeded, preview.Failure.Code, "预算失败分类");
        Equal("kernel.root", preview.Failure.Diagnostic.RootId, "保留根工作身份");
        Equal("EffectResults", preview.Failure.BudgetKind, "保留预算种类");
        Equal(257L, preview.Failure.Used.Value, "保留预算消耗");
        Equal(256L, preview.Failure.Limit.Value, "保留预算上限");
        Equal("kernel.root > kernel.rule", string.Join(" > ", preview.Failure.Diagnostic.Chain), "保留完整父链");
        Equal("abilities/kernel.probe/effects/0", preview.Failure.Diagnostic.EffectPath, "保留失败字段坐标");
    }

    private static BattleBudgetExceededException BudgetFailure()
    {
        return new BattleBudgetExceededException(new BattleBudgetDiagnostic("kernel.root", "EffectResults",
            "abilities/kernel.probe/effects/0", "kernel.origin", 256, 257,
            new[] { "kernel.root", "kernel.rule" }));
    }

    private static Fixture Ready(
        long castAt = 0,
        long enemyReadyAt = 1000,
        BattleFeatureSet features = null,
        IEnumerable<BattleEffectDefinition> effects = null,
        int sourceHp = 40)
    {
        var handler = new ProbeHandler();
        var space = new ProbeSpace();
        var abilities = new List<BattleAbilityDefinition>(BattleBuiltInAbilities.Create())
        {
            new BattleAbilityDefinition(AbilityId, "候选测试",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 6),
                new BattleTimingDefinition(60, castAt), effects ?? new[] { new BattleEffectDefinition(EffectId) }, 5),
            new BattleAbilityDefinition("kernel.apply-buff", "施加周期 Buff",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, range: 6),
                new BattleTimingDefinition(1), new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec(BuffId)) })
        };
        var grants = abilities.Select(ability => ability.AbilityId).ToArray();
        var kernelBuff = new BattleBuffDefinition(BuffId, BattleBuffDurationKind.FixedAt, durationAt: 100,
            stackPolicy: BattleBuffStackPolicy.Independent, maxLayers: 2,
            tickIntervalAt: 50, tickCount: 2,
            tickEffects: new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) },
            tickParameters: new BattleEffectParameters(baseValue: 1));
        var effectiveFeatures = features == null
            ? new BattleFeatureSet(new BattleBuffCatalog(new[] { kernelBuff }))
            : new BattleFeatureSet(
                new BattleBuffCatalog(features.Buffs.Definitions.Concat(new[] { kernelBuff })),
                features.Contributions, features.RunSeed, features.EncounterOrdinal, features.EncounterId);
        var definition = new BattleDefinition(new[]
        {
            new ActorDefinition(1, "施法者", BattleTeam.Player, 100, 60, 20, 30, 5, 4, 100, 5, 5,
                abilities: grants),
            new ActorDefinition(3, "目标", BattleTeam.Enemy, 100, 0, 20, 0, 5, 4, 100, 5, 5)
        }, abilities: abilities, features: effectiveFeatures);
        var initial = new BattleInitialSnapshot(definition, new[]
        {
            new ActorInitialState(1, new BattlePoint(0, 0), sourceHp, 60),
            new ActorInitialState(3, new BattlePoint(2, 0), 100, 0, enemyReadyAt)
        }, BattleOpening.Preemptive);
        var runtime = BattleRuntime.Create(initial, space, new BattleEffectRegistry(new[] { handler }));
        runtime.Advance();
        var world = (BattleWorld)typeof(BattleRuntime).GetField("_world",
            BindingFlags.NonPublic | BindingFlags.Instance).GetValue(runtime);
        return new Fixture(runtime, world, handler, space);
    }

    private static BattleActionIntent Intent(Fixture fixture, BattlePoint? destination = null)
    {
        return IntentFrom(fixture.Runtime.ReadSnapshot(), destination);
    }

    private static BattleActionIntent IntentFrom(BattleViewSnapshot snapshot, BattlePoint? destination = null)
    {
        return BattleActionIntent.UseAbility(snapshot.DecisionActorId.Value, snapshot.DecisionToken.Value,
            AbilityId, destination, targetActorId: 3);
    }

    private static BattleActionIntent Wait(Fixture fixture)
    {
        var snapshot = fixture.Runtime.ReadSnapshot();
        return new BattleActionIntent(snapshot.DecisionActorId.Value, snapshot.DecisionToken.Value,
            BattleCommandKind.Wait);
    }

    private static BattleWorldData Data(BattleWorld world)
    {
        return (BattleWorldData)typeof(BattleWorld).GetField("_data",
            BindingFlags.NonPublic | BindingFlags.Instance).GetValue(world);
    }

    private static string Fingerprint(BattleWorld world)
    {
        return Json(world.Read().Snapshot()) + "|" + MutableIdentity(world);
    }

    private static string MutableIdentity(BattleWorld world)
    {
        var data = Data(world);
        return string.Join("|", data.ActionId, data.CreationSequence,
            data.BuffSequence, data.BindingSequence, data.CombatFactSequence, data.Random?.State,
            data.Random?.WordsConsumed, data.Random?.ReservedContexts,
            string.Join(",", data.Actors.Select(actor => actor.Features.AttributeRevision)));
    }

    private static string Json<T>(T value)
    {
        return JsonSerializer.Serialize(value);
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition)
        {
            throw new InvalidOperationException(reason);
        }
    }

    private static void Equal<T>(T expected, T actual, string reason)
    {
        Require(EqualityComparer<T>.Default.Equals(expected, actual),
            reason + "; expected=" + expected + "; actual=" + actual);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }

        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private sealed class Fixture
    {
        internal readonly BattleRuntime Runtime;
        internal readonly BattleWorld World;
        internal readonly ProbeHandler Handler;
        internal readonly ProbeSpace Space;

        internal Fixture(BattleRuntime runtime, BattleWorld world, ProbeHandler handler, ProbeSpace space)
        {
            Runtime = runtime;
            World = world;
            Handler = handler;
            Space = space;
        }
    }

    private sealed class ProbeHandler : IBattleEffectHandler
    {
        internal int Calls;
        internal Func<BattleEffectContext, IReadOnlyList<BattleEffectOutcome>> ResolveRule;
        internal Action OnResolve;
        public string EffectId => Program.EffectId;

        public void Validate(BattleEffectDefinition effect)
        {
        }

        public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect)
        {
            Calls++;
            var callback = OnResolve;
            OnResolve = null;
            callback?.Invoke();
            return ResolveRule == null
                ? new BattleEffectOutcome[] { new BattleDamageOutcome(context.Target.ActorId, 7) }
                : ResolveRule(context);
        }
    }

    private sealed class ProbeSpace : IBattleSpace
    {
        internal Action OnQuery;
        public long MapVersion => 1;

        private void Query()
        {
            var callback = OnQuery;
            OnQuery = null;
            callback?.Invoke();
        }

        public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double radius)
        {
            Query();
            return new BattlePathResult(BattlePathStatus.Complete, new[] { start, destination });
        }

        public bool IsPointWalkable(BattlePoint point, double radius)
        {
            Query();
            return point.IsFinite;
        }

        public bool IsPathWalkable(IReadOnlyList<BattlePoint> points, double radius)
        {
            Query();
            return true;
        }

        public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
        {
            Query();
            return true;
        }
    }
}
