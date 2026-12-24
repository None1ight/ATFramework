using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ATFramework.Battle;

namespace ATFramework.Battle.Tests
{
    /// <summary>Shared public-entry scenarios, executable under NUnit and the dependency-free SDK runner.</summary>
    public static class BattleCoreScenarios
    {
        public sealed class TestSpace : IBattleSpace
        {
            public long MapVersion => 1;
            public int QueryCount;
            public Action OnQuery;
            public Func<BattlePoint, double, bool> PointRule;
            public Func<BattlePoint, BattlePoint, double, BattlePathResult> PathRule;
            public Func<IReadOnlyList<BattlePoint>, double, bool> WholePathRule;
            public Func<BattlePoint, BattlePoint, bool> SightRule;
            private void Count() { QueryCount++; OnQuery?.Invoke(); }
            public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double radius)
            { Count(); return PathRule != null ? PathRule(start, destination, radius) : new BattlePathResult(BattlePathStatus.Complete, new[] { start, destination }); }
            public bool IsPointWalkable(BattlePoint point, double radius)
            { Count(); return PointRule != null ? PointRule(point, radius) : point.IsFinite && Math.Abs(point.X) <= 30 - radius && Math.Abs(point.Z) <= 30 - radius; }
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius)
            { Count(); return WholePathRule == null || WholePathRule(path, radius); }
            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            { Count(); return SightRule == null || SightRule(start, destination); }
        }
        public sealed class ManualClock : IBattlePlanningClock
        { public double Milliseconds; public double ElapsedMilliseconds => Milliseconds; }

        public static void C01_ConfigurationAndIsolation()
        {
            var invalid = new ActorDefinition(1, "invalid", BattleTeam.Player, 10, 0, 1, 0, 0, 0, 0, 1, 1);
            var enemy = new ActorDefinition(3, "enemy", BattleTeam.Enemy, 10, 0, 1, 0, 0, 0, 100, 1, 1);
            Throws<BattlePreparationException>(() => BattleRuntime.Create(new BattleInitialSnapshot(new BattleDefinition(new[] { invalid, enemy }),
                new[] { new ActorInitialState(1, P(0, 0), 10, 0), new ActorInitialState(3, P(3, 0), 10, 0) }), new TestSpace()), "SPD0必须在准备阶段拒绝");
            var definitions = new List<ActorDefinition>(BattleDemoDefinitions.CreateDefinition().Actors);
            var states = new List<ActorInitialState>(BattleDemoDefinitions.CreateInitial().Actors);
            var definition = new BattleDefinition(definitions); var initial = new BattleInitialSnapshot(definition, states);
            definitions.Clear(); states.Clear();
            var runtime = BattleRuntime.Create(initial, new TestSpace());
            Equal(4, runtime.ReadSnapshot().Actors.Count, "输入集合已冻结");
            var held = runtime.ReadSnapshot();
            Throws<NotSupportedException>(() => ((IList<ActorViewSnapshot>)held.Actors).Clear(), "快照集合不可写");
            Throws<NotSupportedException>(() => ((IList<ActorDefinition>)definition.Actors).Clear(), "定义集合不可写");
            runtime.Advance(); var intent = Current(runtime, BattleCommandKind.Wait); var preview = runtime.Evaluate(intent);
            Throws<NotSupportedException>(() => ((IList<BattlePoint>)preview.Path)[0] = P(999, 999), "路径集合不可写");
            Require(runtime.Submit(intent).Accepted, "正常提交");
            Equal(0L, held.At, "旧快照时间保持不变"); Equal(BattlePhase.CanAdvance, held.Phase, "旧快照阶段保持不变");
            var nan = ReplaceInitial(BattleDemoDefinitions.CreateInitial(), 1, position: P(double.NaN, 0));
            Throws<BattlePreparationException>(() => BattleRuntime.Create(nan, new TestSpace()), "非有限初始坐标拒绝");
            var overlap = ReplaceInitial(BattleDemoDefinitions.CreateInitial(), 2, position: P(-4, -4));
            Throws<BattlePreparationException>(() => BattleRuntime.Create(overlap, new TestSpace()), "初始重叠拒绝");
        }

        public static void C02_PreviewDoesNotMutate()
        {
            var runtime = OpenFixture(BattleDemoFixture.F18A, out _); var before = Fingerprint(runtime.ReadSnapshot());
            var intent = Current(runtime, BattleCommandKind.Fireball, ground: P(5, 0));
            for (var index = 0; index < 12; index++)
            {
                var preview = runtime.Evaluate(intent); Require(preview.IsValid, "重复火球预览合法");
                Equal(156L, preview.ResolveAt.Value, "H02完成156"); Equal(290L, preview.NextReadyAt.Value, "H02恢复290");
                Equal(before, Fingerprint(runtime.ReadSnapshot()), "预览不改变所有状态与序号");
            }
            // Cancelling a UI draft is represented by discarding it; it has no runtime command.
            Equal(before, Fingerprint(runtime.ReadSnapshot()), "丢弃草稿不改变核心");
        }

        public static void C03_AtomicRejectionAndTokens()
        {
            var initial = ReplaceInitial(BattleDemoDefinitions.CreateFixture(BattleDemoFixture.F18A), 2, ep: 0);
            var space = new TestSpace(); var runtime = BattleRuntime.Create(initial, space); runtime.Advance();
            var before = Fingerprint(runtime.ReadSnapshot());
            var rejected = runtime.Submit(Current(runtime, BattleCommandKind.Fireball, destination: P(4, 1), ground: P(5, 0)));
            Equal(BattleRejectCode.InsufficientEp, rejected.RejectCode, "EP不足"); Equal(before, Fingerprint(runtime.ReadSnapshot()), "EP不足不先移动");
            space.PathRule = (a, b, radius) => new BattlePathResult(BattlePathStatus.Partial, new[] { a, b });
            rejected = runtime.Submit(Current(runtime, BattleCommandKind.Wait, destination: P(4, 1)));
            Equal(BattleRejectCode.IncompletePath, rejected.RejectCode, "部分路径拒绝"); Equal(before, Fingerprint(runtime.ReadSnapshot()), "部分路径零变更");
            space.PathRule = null;
            var stale = new BattleActionIntent(2, runtime.ReadSnapshot().DecisionToken.Value + 1, BattleCommandKind.Wait);
            Equal(BattleRejectCode.StaleDecisionToken, runtime.Submit(stale).RejectCode, "旧令牌拒绝"); Equal(before, Fingerprint(runtime.ReadSnapshot()), "旧令牌零变更");
            var acceptedIntent = Current(runtime, BattleCommandKind.Wait, destination: P(4, 1));
            var accepted = runtime.Submit(acceptedIntent); Require(accepted.Accepted, "完整行动接受一次");
            var after = Fingerprint(runtime.ReadSnapshot());
            Require(!runtime.Submit(acceptedIntent).Accepted, "重复确认不接受"); Equal(after, Fingerprint(runtime.ReadSnapshot()), "重复提交不增序号");
            var unknown = (BattleCommandKind)99; runtime.Advance();
            Equal(BattleRejectCode.InvalidCommand, runtime.Submit(Current(runtime, unknown)).RejectCode, "未知指令拒绝");
        }

        public static void C04_AtFormulasAndOrdering()
        {
            Equal(56L, BattleRuntime.SpeedAdjusted(50, 90), "禁止先整数除法再ceil");
            Equal(1L, BattleRuntime.SpeedAdjusted(0, 100), "AT最少1");
            var runtime = BattleRuntime.Create(BattleDemoDefinitions.CreateInitial(), new TestSpace());
            var ids = new[] { 3, 1, 4, 2 }; var times = new long[] { 91, 100, 106, 112 };
            for (var index = 0; index < ids.Length; index++)
            {
                var step = runtime.Advance(); Equal(ids[index], step.DecisionActorId.Value, "正常初序"); Equal(times[index], step.At, "正常初AT");
                Require(step.Batch.ActionId == null, "决策批次无ActionId"); Require(runtime.Submit(Current(runtime, BattleCommandKind.Wait)).Accepted, "初序待机");
            }
            var preemptive = BattleRuntime.Create(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive), new TestSpace());
            var first = preemptive.Advance(); Equal(1, first.DecisionActorId.Value, "先制仅领队优先"); Equal(0L, first.At, "领队初AT0");
            Equal(91L, FindReady(preemptive.ReadSnapshot(), 3), "敌方保持正常AT");
            foreach (var pair in new[] { Tuple.Create(BattleCommandKind.Wait, 0.0, 140L), Tuple.Create(BattleCommandKind.Defend, 0.0, 160L),
                Tuple.Create(BattleCommandKind.Wait, 3.0, 170L), Tuple.Create(BattleCommandKind.Defend, 3.0, 190L) })
            {
                var demo = TeachingRuntime(); var result = demo.Submit(Current(demo, pair.Item1, P(pair.Item2, 0)));
                Require(result.Accepted, "教学指令通过"); Equal(pair.Item3, result.Preview.NextReadyAt.Value, "待机/防御恢复差异");
                Equal(pair.Item1 == BattleCommandKind.Defend, demo.ReadSnapshot().GetActor(2).IsDefending, "待机无防御状态");
            }
            var fireball = TeachingRuntime(); var fireResult = fireball.Submit(Current(fireball, BattleCommandKind.Fireball, P(3, 0), ground: P(5, 0)));
            Require(fireResult.Accepted, "教学移动火球"); Equal(48, fireball.ReadSnapshot().GetActor(2).Ep, "教学EP48");
            Equal(150L, fireResult.Preview.ResolveAt.Value, "教学150完成"); Equal(300L, fireResult.Preview.NextReadyAt.Value, "教学300就绪");
            // Same kind and AT use actor ID, independent of supplied definition/initial list order.
            var original = BattleDemoDefinitions.CreateInitial(); var reversed = new List<ActorInitialState>();
            foreach (var actor in original.Actors) reversed.Insert(0, new ActorInitialState(actor.ActorId, actor.Position, actor.Hp, actor.Ep, 100));
            runtime = BattleRuntime.Create(new BattleInitialSnapshot(original.Definition, reversed), new TestSpace());
            Equal(1, runtime.Advance().DecisionActorId.Value, "同刻就绪按数值ActorId");
        }

        public static void C05_DelayedFireballFixtures()
        {
            foreach (var fixture in new[] { BattleDemoFixture.F18A, BattleDemoFixture.F18B })
            {
                var runtime = OpenFixture(fixture, out _); var cast = runtime.Submit(Current(runtime, BattleCommandKind.Fireball, ground: P(5, 0)));
                Require(cast.Accepted, "空圆心也允许火球"); Equal(48, runtime.ReadSnapshot().GetActor(2).Ep, "立即扣EP12");
                Equal(P(5, 0), runtime.ReadSnapshot().GetActor(2).CastGroundTarget.Value, "诊断快照保留锁定地面圆心");
                Equal(290L, FindReady(runtime.ReadSnapshot(), 2), "同一行动已登记恢复");
                Equal(3, runtime.Advance().DecisionActorId.Value, "E01于120决策");
                var moving = runtime.Submit(Current(runtime, BattleCommandKind.Wait, fixture == BattleDemoFixture.F18A ? P(8, 0) : P(5, 0)));
                Require(moving.Accepted, "E01完整移动待机"); Equal(184L, moving.Preview.NextReadyAt.Value, "移动3米E01就绪184");
                var resolved = runtime.Advance(); Equal(156L, resolved.At, "按实际H02速度完成"); Equal(cast.ActionId.Value, resolved.Batch.ActionId.Value, "起手和完成同一ActionId");
                Equal(fixture == BattleDemoFixture.F18A ? 100 : 59, resolved.Snapshot.GetActor(3).Hp, "重查移出/移入目标");
                Equal(90, resolved.Snapshot.GetActor(4).Hp, "范围外E02不受伤");
                Require(resolved.Snapshot.GetActor(2).CastingActionId == null, "吟唱结束清除");
            }
            var wallRuntime = OpenFixture(BattleDemoFixture.F19, out var wallSpace);
            wallSpace.SightRule = WallSight;
            var wallIntent = Current(wallRuntime, BattleCommandKind.Fireball, ground: P(1.5, 0));
            var preview = wallRuntime.Evaluate(wallIntent); Equal(1, preview.PredictedHits.Count, "预览过滤隔墙目标"); Equal(4, preview.PredictedHits[0].TargetActorId, "合法命中E02");
            Require(wallRuntime.Submit(wallIntent).Accepted, "隔墙局面施法合法"); var completion = wallRuntime.Advance();
            Equal(156L, completion.At, "F19完成156"); Equal(100, completion.Snapshot.GetActor(3).Hp, "隔墙E01不受伤"); Equal(48, completion.Snapshot.GetActor(4).Hp, "E02受42伤害");
        }

        public static void C06_DeathAndSameTickCancellation()
        {
            var death = OpenFixture(BattleDemoFixture.F20, out _);
            Require(death.Submit(Current(death, BattleCommandKind.Fireball, ground: P(5, 0))).Accepted, "F20起手");
            Equal(120L, death.Advance().At, "F20 E01时刻120");
            var lethal = death.Submit(Current(death, BattleCommandKind.Attack, target: 2)); Require(lethal.Accepted, "E01依法击倒施法者");
            var attackTargetRecorded = false;
            foreach (var item in lethal.Step.Batch.Events)
                if (item.Kind == BattleEventKind.ActionStarted) attackTargetRecorded = item.ActorId == 3 && item.TargetActorId == 2;
            Require(attackTargetRecorded, "普攻起手事件记录实际行动者与目标");
            var snapshot = death.ReadSnapshot(); Equal(0, snapshot.GetActor(2).Hp, "施法者死亡"); Equal(48, snapshot.GetActor(2).Ep, "死亡不退EP");
            Require(snapshot.GetActor(2).CastingActionId == null && snapshot.GetActor(2).ReadyAt == null, "死亡取消吟唱及就绪");
            foreach (var entry in snapshot.Timeline) Require(entry.ActorId != 2, "无H02有效旧条目");
            var afterCancelled = death.Advance(); Equal(200L, afterCancelled.At, "跳过156旧吟唱"); Equal(100, afterCancelled.Snapshot.GetActor(3).Hp, "E01无火球伤害"); Equal(90, afterCancelled.Snapshot.GetActor(4).Hp, "E02无火球伤害");
            var nonlethalInitial = ReplaceInitial(BattleDemoDefinitions.CreateFixture(BattleDemoFixture.F20), 2, hp: 110);
            var nonlethal = BattleRuntime.Create(nonlethalInitial, new TestSpace()); nonlethal.Advance();
            Require(nonlethal.Submit(Current(nonlethal, BattleCommandKind.Fireball, ground: P(5, 0))).Accepted, "普通受击前火球起手");
            nonlethal.Advance(); Require(nonlethal.Submit(Current(nonlethal, BattleCommandKind.Attack, target: 2)).Accepted, "非致死普通受击");
            Equal(93, nonlethal.ReadSnapshot().GetActor(2).Hp, "非致死受17伤害"); Require(nonlethal.ReadSnapshot().GetActor(2).CastingActionId.HasValue, "普通受击不打断吟唱");
            Equal(156L, nonlethal.Advance().At, "普通受击后仍156完成"); Equal(59, nonlethal.ReadSnapshot().GetActor(3).Hp, "普通受击后火球正常结算");
            var same = OpenFixture(BattleDemoFixture.F21, out _);
            Require(same.Submit(Current(same, BattleCommandKind.Fireball, ground: P(5, 0))).Accepted, "F21起手");
            var result = same.Advance(); Equal(156L, result.At, "F21同刻完成"); Equal(BattlePhase.CanAdvance, result.Phase, "完成后未开放就绪");
            Equal(0, result.Snapshot.GetActor(3).Hp, "先完成击倒E01"); Equal(90, result.Snapshot.GetActor(4).Hp, "E02仍活，排序不靠提前结束掩盖");
            Equal(1, same.Advance().DecisionActorId.Value, "E01同刻旧就绪被跳过");
        }

        public static void C07_BatchesDefenseAndBoundaries()
        {
            var initial = BattleDemoDefinitions.CreateFixture(BattleDemoFixture.F18A);
            initial = ReplaceInitial(initial, 1, position: P(3, -2), ready: 100);
            initial = ReplaceInitial(initial, 2, position: P(8, -4), ready: 1000);
            initial = ReplaceInitial(initial, 3, position: P(3, -1), ready: 120);
            var runtime = BattleRuntime.Create(initial, new TestSpace()); runtime.Advance();
            Require(runtime.Submit(Current(runtime, BattleCommandKind.Defend)).Accepted, "H01防御");
            runtime.Advance(); var guarded = runtime.Evaluate(Current(runtime, BattleCommandKind.Attack, target: 1));
            Equal(7, guarded.PredictedHits[0].Damage, "先DEF再向上减半"); Require(runtime.Submit(Current(runtime, BattleCommandKind.Attack, target: 1)).Accepted, "防御期间受击");
            var next = runtime.Advance(); Equal(160L, next.At, "H01下次决策160"); Require(!next.Snapshot.GetActor(1).IsDefending, "开放决策前移除防御");
            Equal(BattleEventKind.DefenseChanged, next.Batch.Events[0].Kind, "先移除防御事件"); Equal(BattleEventKind.DecisionOpened, next.Batch.Events[1].Kind, "后开放输入");

            var mass = ReplaceInitial(BattleDemoDefinitions.CreateFixture(BattleDemoFixture.F18A), 3, hp: 30, ready: 1000);
            mass = ReplaceInitial(mass, 4, hp: 30, position: P(5, 2), ready: 1000);
            runtime = BattleRuntime.Create(mass, new TestSpace()); runtime.Advance();
            Require(runtime.Submit(Current(runtime, BattleCommandKind.Fireball, ground: P(5, 0))).Accepted, "多目标火球");
            var batch = runtime.Advance(); Equal(BattlePhase.Ended, batch.Phase, "整批后判胜"); Equal(BattleOutcome.Victory, batch.Result.Outcome, "敌方全灭胜利");
            Equal(0, batch.Snapshot.GetActor(3).Hp, "目标3击倒"); Equal(0, batch.Snapshot.GetActor(4).Hp, "目标4击倒");
            var damageCount = 0; var deathCount = 0; var endCount = 0; var firstDeath = int.MaxValue; var lastDamage = -1;
            for (var index = 0; index < batch.Batch.Events.Count; index++)
            {
                var item = batch.Batch.Events[index];
                if (item.Kind == BattleEventKind.DamageApplied) { damageCount++; lastDamage = index; }
                if (item.Kind == BattleEventKind.ActorDied) { deathCount++; firstDeath = Math.Min(firstDeath, index); }
                if (item.Kind == BattleEventKind.BattleEnded) endCount++;
            }
            Equal(2, damageCount, "两笔伤害完整应用"); Equal(2, deathCount, "两笔死亡"); Equal(1, endCount, "只结束一次"); Require(lastDamage < firstDeath, "完整伤害先于全部死亡整理");
            var ended = Fingerprint(runtime.ReadSnapshot()); Require(runtime.Advance().Batch == null, "结束后不重复发批次"); Equal(ended, Fingerprint(runtime.ReadSnapshot()), "结束后零变更");
            var allDead = BattleDemoDefinitions.CreateInitial(); foreach (var actor in new List<ActorInitialState>(allDead.Actors)) allDead = ReplaceInitial(allDead, actor.ActorId, hp: 0);
            var doubleKo = BattleRuntime.Create(allDead, new TestSpace()); Equal(BattleOutcome.Defeat, doubleKo.ReadSnapshot().Result.Outcome, "双全灭判负");
            Require(doubleKo.Advance().Batch.ActionId == null, "初态结束无行动编号");

            foreach (var offset in new[] { -0.000001, 0.0, 0.000001 })
            {
                runtime = TwoActorRuntime(1.2 + offset); var attack = runtime.Evaluate(Current(runtime, BattleCommandKind.Attack, target: 3));
                Equal(offset <= 0, attack.IsValid, "普攻射程包含等号，不套用占位容差");
            }
            runtime = TwoActorRuntime(10); Require(runtime.Evaluate(Current(runtime, BattleCommandKind.Wait, P(5, 0))).IsValid, "移动预算等号合法");
            Equal(BattleRejectCode.MovementBudgetExceeded, runtime.Evaluate(Current(runtime, BattleCommandKind.Wait, P(5.0000001, 0))).RejectCode, "预算外微量拒绝");
            runtime = TwoActorRuntime(3);
            Equal(BattleRejectCode.DestinationOccupied, runtime.Evaluate(Current(runtime, BattleCommandKind.Wait, P(2.5, 0))).RejectCode, "落点被活人占用");
            Require(runtime.Evaluate(Current(runtime, BattleCommandKind.Wait, P(2.3005, 0))).IsValid, "终点重叠仅使用0.001米容差");
            Equal(BattleRejectCode.DestinationOccupied, runtime.Evaluate(Current(runtime, BattleCommandKind.Wait, P(2.3011, 0))).RejectCode, "超过占位容差拒绝");
            FireballBoundary(6, 8.5, true, true); FireballBoundary(6.000001, 8.5, false, false); FireballBoundary(6, 8.500001, true, false); FireballBoundary(6, 8.499999, true, true);
        }

        public static void C08_AiChoiceBudgetsAndFallback()
        {
            var clock = new ManualClock(); BattleAiPlan reference = null;
            for (var index = 0; index < 3; index++)
            {
                var runtime = AiRuntime(out var space); space.QueryCount = 0;
                var plan = BattleAiPlanner.Plan(runtime, clock); Require(!plan.IsFallback, "正常AI完整候选评估");
                Equal(1, plan.Intent.TargetActorId.Value, "绝对HP相等，整数毫米相等后ActorId破同");
                Require(plan.CandidateCount <= 51 && plan.QueryCount <= 508, "候选与查询上限");
                if (reference != null) Equal(IntentKey(reference.Intent), IntentKey(plan.Intent), "固定状态选择一致");
                reference = plan; Require(BattleAiPlanner.Submit(runtime, plan).Accepted, "AI走公共提交规则"); Require(space.QueryCount <= 512, "含最终重新校验总查询不超过512");
            }
            var absolute = AiRuntime(out _, playerOneHp: 120, playerTwoHp: 100);
            Equal(2, BattleAiPlanner.Plan(absolute, clock).Intent.TargetActorId.Value, "选绝对HP100，不能选百分比更低的120/160");
            var ranged = AiRuntime(out _, ranged: true, playerOneHp: 100, playerTwoHp: 90);
            var rangedPlan = BattleAiPlanner.Plan(ranged, clock); Require(!rangedPlan.IsFallback, "远程原地合法"); Require(!rangedPlan.Intent.Destination.HasValue, "远程原地优先"); Equal(2, rangedPlan.Intent.TargetActorId.Value, "远程最低绝对HP");
            var approachInitial = ReplaceInitial(AiRuntime(out _).InitialSnapshot, 1, position: P(15, 0));
            approachInitial = ReplaceInitial(approachInitial, 2, position: P(0, 15));
            var approachRuntime = BattleRuntime.Create(approachInitial, new TestSpace()); approachRuntime.Advance();
            var approach = BattleAiPlanner.Plan(approachRuntime, clock); Require(!approach.IsFallback && approach.Intent.Command == BattleCommandKind.Wait, "无攻击点时合法接近并待机");
            Equal(P(4.5, 0), approach.Intent.Destination.Value, "接近按目标HP、剩余路径、移动毫米及ID排序");
            var trapped = AiRuntime(out var trappedSpace); trappedSpace.PathRule = (start, end, radius) => new BattlePathResult(BattlePathStatus.Partial, new[] { start });
            var defend = BattleAiPlanner.Plan(trapped, clock); Require(!defend.IsFallback && defend.Intent.Command == BattleCommandKind.Defend, "完整评估后无接近点原地防御");
            var budget = AiRuntime(out var budgetSpace); budgetSpace.QueryCount = 0;
            var exhausted = BattleAiPlanner.Plan(budget, clock, new BattleAiOptions(maxQueries: 4));
            Require(exhausted.IsFallback && exhausted.Intent.Command == BattleCommandKind.Wait && !exhausted.Intent.Destination.HasValue, "预算耗尽原地待机");
            Require(BattleAiPlanner.Submit(budget, exhausted).Accepted, "预算回退提交一次"); Require(budgetSpace.QueryCount <= 4, "小预算仍为最终校验留足查询");
            var partial = AiRuntime(out _); var partiallyEvaluated = BattleAiPlanner.Plan(partial, clock, new BattleAiOptions(maxQueries: 30));
            Require(partiallyEvaluated.IsFallback && partiallyEvaluated.QueryCount == 26 && partiallyEvaluated.Intent.Command == BattleCommandKind.Wait, "中途预算耗尽丢弃部分最佳结果");
            var candidateBudget = AiRuntime(out _); var candidates = BattleAiPlanner.Plan(candidateBudget, clock, new BattleAiOptions(maxCandidates: 1));
            Require(candidates.IsFallback && candidates.CandidateCount <= 1, "候选上限触发时丢弃部分结果");
            var timeout = AiRuntime(out var timeoutSpace); var timeoutClock = new ManualClock(); timeoutSpace.QueryCount = 0;
            timeoutSpace.OnQuery = () => timeoutClock.Milliseconds += 101;
            var timedOut = BattleAiPlanner.Plan(timeout, timeoutClock); Require(timedOut.IsFallback, "注入单查询超时回退"); Equal(1, timeoutSpace.QueryCount, "超时后不再发下一次规划查询");
            timeoutSpace.OnQuery = null; Require(BattleAiPlanner.Submit(timeout, timedOut).Accepted, "超时回退仍完整校验待机");
            var exceptionRuntime = AiRuntime(out var exceptionSpace); var thrown = false;
            exceptionSpace.OnQuery = () => { if (!thrown) { thrown = true; throw new InvalidOperationException("测试空间异常"); } };
            var exceptionPlan = BattleAiPlanner.Plan(exceptionRuntime, clock); Require(exceptionPlan.IsFallback, "AI空间异常只回退一次");
            Require(BattleAiPlanner.Submit(exceptionRuntime, exceptionPlan).Accepted, "恢复后合法待机");
            var cannotWait = AiRuntime(out var cannotWaitSpace); var fallback = BattleAiPlanner.Plan(cannotWait, clock, new BattleAiOptions(maxQueries: 4));
            cannotWaitSpace.PointRule = (point, radius) => false;
            Require(!BattleAiPlanner.Submit(cannotWait, fallback).Accepted, "兜底不合法不得循环重提"); Equal(BattlePhase.Faulted, cannotWait.ReadSnapshot().Phase, "兜底拒绝停机");
        }

        public static void C09_OldFallbackPlansDoNotFault()
        {
            var runtime = AiRuntime(out _);
            var plan = BattleAiPlanner.Plan(runtime, new ManualClock(), new BattleAiOptions(maxQueries: 4));
            Require(plan.IsFallback && BattleAiPlanner.Submit(runtime, plan).Accepted, "当前回退提交成功");
            var before = Fingerprint(runtime.ReadSnapshot());
            Equal(BattleRejectCode.NotAwaitingDecision, BattleAiPlanner.Submit(runtime, plan).RejectCode, "重复回退普通拒绝");
            Equal(before, Fingerprint(runtime.ReadSnapshot()), "重复回退不改变任何核心状态");
            runtime.Advance();
            Equal(plan.Intent.ActorId, runtime.ReadSnapshot().DecisionActorId.Value, "再次轮到原角色");
            before = Fingerprint(runtime.ReadSnapshot());
            Equal(BattleRejectCode.StaleDecisionToken, BattleAiPlanner.Submit(runtime, plan).RejectCode, "同角色旧令牌普通拒绝");
            Equal(before, Fingerprint(runtime.ReadSnapshot()), "旧令牌回退保持当前合法决策");
            for (var safety = 0; safety < 40 && runtime.ReadSnapshot().DecisionActorId == plan.Intent.ActorId; safety++)
            {
                Require(runtime.Submit(Current(runtime, BattleCommandKind.Wait)).Accepted, "推进到别的角色决策");
                runtime.Advance();
            }
            Require(runtime.ReadSnapshot().DecisionActorId != plan.Intent.ActorId, "已经轮到其他角色");
            before = Fingerprint(runtime.ReadSnapshot());
            Equal(BattleRejectCode.WrongActor, BattleAiPlanner.Submit(runtime, plan).RejectCode, "别的角色决策时旧回退普通拒绝");
            Equal(before, Fingerprint(runtime.ReadSnapshot()), "跨角色回退不改变新决策");
        }

        public static void C10_ExplicitAiStrategySurvivesRangeChanges()
        {
            foreach (var range in new[] { 1.9, 2.1 })
                foreach (var strategy in new[] { BattleAiStrategy.FullCandidates, BattleAiStrategy.StationaryFirst })
                {
                    var player = new ActorDefinition(1, "玩家", BattleTeam.Player, 100, 0, 10, 0, 0, 0, 100, 1, 1);
                    var enemy = new ActorDefinition(3, "敌人", BattleTeam.Enemy, 100, 0, 10, 0, 0, 0, 100, 2, range, aiStrategy: strategy);
                    var initial = new BattleInitialSnapshot(new BattleDefinition(new[] { player, enemy }), new[]
                    {
                        new ActorInitialState(1, P(1, 0), 100, 0, 1000), new ActorInitialState(3, P(0, 0), 100, 0, 0)
                    });
                    var runtime = BattleRuntime.Create(initial, new TestSpace()); runtime.Advance();
                    var plan = BattleAiPlanner.Plan(runtime, new ManualClock());
                    Require(!plan.IsFallback && plan.Intent.Command == BattleCommandKind.Attack, "跨旧射程阈值均合法攻击");
                    Equal(strategy == BattleAiStrategy.FullCandidates, plan.Intent.Destination.HasValue, "策略由显式字段控制");
                    if (strategy == BattleAiStrategy.StationaryFirst) Equal(1, plan.CandidateCount, "原地优先提前结束");
                    else Require(plan.CandidateCount > 1, "完整搜索不会因射程变大而提前结束");
                }
            var definitions = BattleDemoDefinitions.CreateDefinition();
            Equal(BattleAiStrategy.FullCandidates, definitions.Actors[0].AiStrategy, "默认策略为完整候选");
            Equal(BattleAiStrategy.StationaryFirst, definitions.Actors[3].AiStrategy, "E02显式选择原地优先");
        }

        public static void C11_ConfiguredRulesAndPreparationBounds()
        {
            var actors = new[]
            {
                new ActorDefinition(2, "法师", BattleTeam.Player, 100, 60, 30, 31, 0, 0, 100, 5, 6, true),
                new ActorDefinition(3, "目标", BattleTeam.Enemy, 100, 0, 10, 0, 6, 5, 100, 5, 1)
            };
            var rules = new BattleRules(movementAtPerMetre: 7, defenseDamageDivisor: 3);
            var fireball = new BattleAbilityDefinition(
                BattleAbilityIds.Fireball,
                "火球",
                new BattleTargetingDefinition(BattleTargetKind.GroundCircle, range: 6, radius: 2.5),
                new BattleTimingDefinition(120, 50, true),
                new[] { BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec()) },
                epCost: 12,
                parameters: new BattleEffectParameters(baseValue: 11, scaleBp: 15000)
            );
            var customAbilities = new List<BattleAbilityDefinition>();
            foreach (var item in BattleBuiltInAbilities.Create())
            {
                customAbilities.Add(item.AbilityId == BattleAbilityIds.Fireball ? fireball : item);
            }
            var definition = new BattleDefinition(actors, rules: rules, abilities: customAbilities);
            BattleDefinitionValidator.Validate(definition);
            var states = new[] { new ActorInitialState(2, P(0, 0), 100, 60, 100), new ActorInitialState(3, P(5, 0), 100, 0, 1000) };
            var initial = new BattleInitialSnapshot(definition, states, leaderActorId: 2);
            var runtime = BattleRuntime.Create(initial, new TestSpace()); runtime.Advance();
            var preview = runtime.Evaluate(Current(runtime, BattleCommandKind.Fireball, P(3, 0), ground: P(5, 0)));
            Require(preview.IsValid, "配置火球合法");
            Equal(21L, preview.MovementAtCost, "每米移动系数生效");
            Equal(291L, preview.NextReadyAt.Value, "移动系数参与恢复 AT");
            Equal(52, preview.PredictedHits[0].Damage, "先倍率整数除法再扣魔防");
            // 新配置只创建新定义，旧初始快照继续持有本场冻结系数，重试也复用它。
            rules = new BattleRules(movementAtPerMetre: 99);
            var replacement = new BattleDefinition(actors, rules: rules);
            Equal(99d, replacement.Rules.MovementAtPerMetre, "后续配置拥有新系数");
            Equal(7d, runtime.ReadSnapshot().Definition.Rules.MovementAtPerMetre, "旧场规则保持冻结");
            var retry = BattleRuntime.Create(initial, new TestSpace()); retry.Advance();
            Equal(52, retry.Evaluate(Current(retry, BattleCommandKind.Fireball, ground: P(5, 0))).PredictedHits[0].Damage, "重试复用旧伤害系数");
            var defenseStates = new[] { new ActorInitialState(2, P(0, 0), 100, 60, 1), new ActorInitialState(3, P(1, 0), 100, 0, 0) };
            var defended = BattleRuntime.Create(new BattleInitialSnapshot(definition, defenseStates, leaderActorId: 2), new TestSpace());
            defended.Advance(); Require(defended.Submit(Current(defended, BattleCommandKind.Defend)).Accepted, "目标先防御"); defended.Advance();
            Equal(18, defended.Evaluate(Current(defended, BattleCommandKind.Fireball, ground: P(1, 0))).PredictedHits[0].Damage, "防御除数向上取整");
            Equal(8, defended.Evaluate(Current(defended, BattleCommandKind.Attack, target: 3)).PredictedHits[0].Damage, "物理伤害共用防御除数");
            var cast = defended.Submit(Current(defended, BattleCommandKind.Fireball, ground: P(1, 0)));
            Require(cast.Accepted, "配置火球正式提交");
            Equal(82, defended.Advance().Snapshot.GetActor(3).Hp, "配置伤害实际结算保持预览取整");

            var huge = new ActorDefinition(2, "非法魔攻", BattleTeam.Player, 100, 60, 30, int.MaxValue, 0, 0, 100, 5, 6, true);
            PreparationErrorContains(() => BattleDefinitionValidator.Validate(new BattleDefinition(new[] { huge, actors[1] })), "Actors[0].MagicAttack");
            var invalidRules = new[]
            {
                new BattleRules(movementAtPerMetre: double.PositiveInfinity),
                new BattleRules(defenseDamageDivisor: 0)
            };
            var fields = new[] { "Rules.MovementAtPerMetre", "Rules.DefenseDamageDivisor" };
            for (var index = 0; index < invalidRules.Length; index++)
            {
                var invalidDefinition = new BattleDefinition(actors, rules: invalidRules[index]);
                PreparationErrorContains(() => BattleDefinitionValidator.Validate(invalidDefinition), fields[index]);
            }
            var negativeBaseFireball = new BattleAbilityDefinition(
                BattleAbilityIds.Fireball,
                "火球",
                new BattleTargetingDefinition(BattleTargetKind.GroundCircle, range: 6, radius: 2.5),
                new BattleTimingDefinition(120, 50, true),
                new[] { BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec()) },
                epCost: 12,
                parameters: new BattleEffectParameters(baseValue: -1, scaleBp: 12000)
            );
            var invalidWait = new BattleAbilityDefinition(
                BattleAbilityIds.Wait,
                "待机",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(long.MaxValue),
                Array.Empty<BattleEffectDefinition>()
            );
            PreparationErrorContains(
                () => BattleDefinitionValidator.Validate(new BattleDefinition(actors, abilities: ReplaceAbility(BattleBuiltInAbilities.Create(), negativeBaseFireball))),
                "Abilities[fireball]"
            );
            PreparationErrorContains(
                () => BattleDefinitionValidator.Validate(new BattleDefinition(actors, abilities: ReplaceAbility(BattleBuiltInAbilities.Create(), invalidWait))),
                "Abilities[wait]"
            );
            var overflowMove = new BattleDefinition(actors, rules: new BattleRules(movementAtPerMetre: 1e18));
            PreparationErrorContains(() => BattleDefinitionValidator.Validate(overflowMove), "Actors[0].MovementBudget");
            // 每个阶段单独可折算，不代表吟唱结束后再加移动恢复仍在 Int64 内。
            var maximumBaseAt = long.MaxValue / BattleRuleConstants.SpeedReference;
            var boundaryTarget = new ActorDefinition(3, "边界目标", BattleTeam.Enemy, 100, 0, 1, 0, 0, 0, 100, 0, 1);
            var slowCaster = new ActorDefinition(2, "慢速法师", BattleTeam.Player, 100, 60, 1, 1, 0, 0, 1, 0, 6, true);
            var overflowingFireball = new BattleAbilityDefinition(
                BattleAbilityIds.Fireball,
                "火球",
                new BattleTargetingDefinition(BattleTargetKind.GroundCircle, range: 6, radius: 2.5),
                new BattleTimingDefinition(maximumBaseAt, maximumBaseAt, true),
                new[] { BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec()) },
                epCost: 12,
                parameters: new BattleEffectParameters(baseValue: 10, scaleBp: 12000)
            );
            var overflowingCast = new BattleDefinition(
                new[] { slowCaster, boundaryTarget },
                abilities: ReplaceAbility(BattleBuiltInAbilities.Create(), overflowingFireball)
            );
            PreparationErrorContains(() => BattleDefinitionValidator.Validate(overflowingCast), "Abilities[fireball]");
            var castSpace = new TestSpace();
            Throws<BattlePreparationException>(() => BattleRuntime.Create(new BattleInitialSnapshot(overflowingCast,
                states, BattleOpening.Preemptive, leaderActorId: 2), castSpace), "吟唱与恢复相加溢出在先制开战前拒绝");
            Equal(0, castSpace.QueryCount, "吟唱组合非法时不查询空间");
            var mobileCaster = new ActorDefinition(2, "移动法师", BattleTeam.Player, 100, 60, 1, 1, 0, 0, 1, 1, 6, true);
            var halfOverflowFireball = new BattleAbilityDefinition(
                BattleAbilityIds.Fireball,
                "火球",
                new BattleTargetingDefinition(BattleTargetKind.GroundCircle, range: 6, radius: 2.5),
                new BattleTimingDefinition(maximumBaseAt / 2, maximumBaseAt / 2, true),
                new[] { BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec()) },
                epCost: 12,
                parameters: new BattleEffectParameters(baseValue: 10, scaleBp: 12000)
            );
            var movementOverflow = new BattleDefinition(
                new[] { mobileCaster, boundaryTarget },
                rules: new BattleRules(movementAtPerMetre: 1),
                abilities: ReplaceAbility(BattleBuiltInAbilities.Create(), halfOverflowFireball)
            );
            PreparationErrorContains(() => BattleDefinitionValidator.Validate(movementOverflow), "Abilities[fireball]");
            foreach (var speed in new[] { 1, 2 })
            {
                var caster = new ActorDefinition(2, "边界法师", BattleTeam.Player, 100, 60, 1, 1, 0, 0, speed, 0, 6, true);
                var stageBaseAt = speed == 1 ? maximumBaseAt / 2 : maximumBaseAt;
                var boundaryFireball = new BattleAbilityDefinition(
                    BattleAbilityIds.Fireball,
                    "火球",
                    new BattleTargetingDefinition(BattleTargetKind.GroundCircle, range: 6, radius: 2.5),
                    new BattleTimingDefinition(stageBaseAt, stageBaseAt, true),
                    new[] { BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec()) },
                    epCost: 12,
                    parameters: new BattleEffectParameters(baseValue: 10, scaleBp: 12000)
                );
                var boundaryDefinition = new BattleDefinition(
                    new[] { caster, boundaryTarget },
                    abilities: ReplaceAbility(BattleBuiltInAbilities.Create(), boundaryFireball)
                );
                BattleDefinitionValidator.Validate(boundaryDefinition);
                var boundaryStates = new[] { new ActorInitialState(2, P(0, 0), 100, 60), new ActorInitialState(3, P(5, 0), 100, 0) };
                var boundary = BattleRuntime.Create(new BattleInitialSnapshot(boundaryDefinition, boundaryStates,
                    BattleOpening.Preemptive, leaderActorId: 2), new TestSpace());
                boundary.Advance();
                var boundaryPreview = boundary.Evaluate(Current(boundary, BattleCommandKind.Fireball, ground: P(5, 0)));
                Require(boundaryPreview.IsValid, "分别折算的合法上界不能因原始 AT 相加而被误拒绝");
                Equal(long.MaxValue - 7, boundaryPreview.NextReadyAt.Value, "吟唱和恢复总 AT 的合法整数上界");
            }
            var untouchedSpace = new TestSpace();
            Throws<BattlePreparationException>(() => BattleRuntime.Create(new BattleInitialSnapshot(new BattleDefinition(new[] { huge, actors[1] }), states, leaderActorId: 2), untouchedSpace), "Create复用准备校验");
            Equal(0, untouchedSpace.QueryCount, "非法数值在访问空间前拒绝");
        }

        private static void PreparationErrorContains(Action action, string path)
        {
            try { action(); }
            catch (BattlePreparationException exception)
            {
                Require(exception.Message.Contains(path), "错误应指出字段路径 " + path + ": " + exception.Message);
                return;
            }
            throw new Exception("应在准备阶段拒绝 " + path);
        }

        public static void InternalErrorsFaultAndOrdinarySpaceRejectionsDoNot()
        {
            var runtime = TwoActorRuntime(3); var space = new TestSpace();
            var initial = runtime.InitialSnapshot; runtime = BattleRuntime.Create(initial, space); runtime.Advance();
            space.PathRule = (start, end, radius) => new BattlePathResult(BattlePathStatus.Complete, new[] { start, P(0, 4), end });
            Equal(BattleRejectCode.MovementBudgetExceeded, runtime.Evaluate(Current(runtime, BattleCommandKind.Wait, P(3, 0))).RejectCode, "绕行折线9米不能用直线3米代替");
            space.PathRule = (start, end, radius) => new BattlePathResult(BattlePathStatus.Complete, new[] { start, P(0, 1), end });
            var detour = runtime.Evaluate(Current(runtime, BattleCommandKind.Wait, P(2, 0))); Require(detour.IsValid, "预算内折线预览");
            Equal(33L, detour.MovementAtCost, "1+sqrt5米按实际折线ceil至33");
            space.PathRule = null;
            space.WholePathRule = (path, radius) => false; var before = Fingerprint(runtime.ReadSnapshot());
            Equal(BattleRejectCode.InvalidPath, runtime.Submit(Current(runtime, BattleCommandKind.Wait, P(1, 0))).RejectCode, "整段路径非法普通拒绝"); Equal(before, Fingerprint(runtime.ReadSnapshot()), "整段路径拒绝零变更");
            space.WholePathRule = null; space.OnQuery = () => throw new InvalidOperationException("注入空间故障");
            runtime.Evaluate(Current(runtime, BattleCommandKind.Wait)); Equal(BattlePhase.Faulted, runtime.ReadSnapshot().Phase, "普通预览空间异常停机");
            var faultyWait = new BattleAbilityDefinition(BattleAbilityIds.Wait, "待机",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(long.MaxValue), Array.Empty<BattleEffectDefinition>());
            var faulty = new BattleDefinition(initial.Definition.Actors, abilities: ReplaceAbility(BattleBuiltInAbilities.Create(), faultyWait));
            Throws<BattlePreparationException>(() => BattleRuntime.Create(new BattleInitialSnapshot(faulty, initial.Actors), new TestSpace()), "非法恢复 AT 在准备阶段拒绝");
            var lateStates = new List<ActorInitialState>();
            foreach (var actor in initial.Actors)
                lateStates.Add(new ActorInitialState(actor.ActorId, actor.Position, actor.Hp, actor.Ep, long.MaxValue - 1));
            runtime = BattleRuntime.Create(new BattleInitialSnapshot(initial.Definition, lateStates), new TestSpace()); runtime.Advance();
            var result = runtime.Submit(Current(runtime, BattleCommandKind.Wait)); Require(!result.Accepted, "溢出不是接受"); Equal(BattlePhase.Faulted, runtime.ReadSnapshot().Phase, "AT溢出停机");
            var stopped = Fingerprint(runtime.ReadSnapshot()); runtime.Advance(); Equal(stopped, Fingerprint(runtime.ReadSnapshot()), "Faulted不再推进");
        }

        public static void C12_CompleteStandaloneTwoVersusTwo()
        {
            foreach (var opening in new[] { BattleOpening.Normal, BattleOpening.Preemptive })
            {
                var runtime = BattleRuntime.Create(BattleDemoDefinitions.CreateInitial(opening), new TestSpace());
                var actions = 0; var batches = 0; var lastBatch = 0L; var lastEvent = 0L;
                for (var safety = 0; safety < 2000 && runtime.ReadSnapshot().Phase != BattlePhase.Ended; safety++)
                {
                    var snapshot = runtime.ReadSnapshot(); BattleStep step;
                    if (snapshot.Phase == BattlePhase.CanAdvance) step = runtime.Advance();
                    else if (snapshot.Phase == BattlePhase.AwaitDecision)
                    {
                        var actor = snapshot.GetActor(snapshot.DecisionActorId.Value);
                        SubmitResult submitted = null;
                        if (actor.ActorId == 2 && actor.Ep >= 12)
                        {
                            foreach (var target in snapshot.Actors)
                            {
                                if (!target.IsAlive || target.Team == actor.Team) continue;
                                var intent = Current(runtime, BattleCommandKind.Fireball, ground: target.Position);
                                if (runtime.Evaluate(intent).IsValid) { submitted = runtime.Submit(intent); break; }
                            }
                        }
                        if (submitted == null) submitted = BattleAiPlanner.Submit(runtime, BattleAiPlanner.Plan(runtime, new ManualClock()));
                        Require(submitted.Accepted, "完整2v2所有提交通过公共入口: " + submitted.Message); actions++; step = submitted.Step;
                    }
                    else throw new Exception("完整战斗异常阶段: " + snapshot.Phase + " " + snapshot.Fault);
                    if (step.Batch != null)
                    {
                        Require(step.Batch.BatchId > lastBatch, "批次编号严格递增"); lastBatch = step.Batch.BatchId; batches++;
                        foreach (var item in step.Batch.Events) { Require(item.Sequence > lastEvent, "事件序号严格递增"); lastEvent = item.Sequence; }
                    }
                }
                var final = runtime.ReadSnapshot(); Equal(BattlePhase.Ended, final.Phase, "独立完整2v2结束"); Require(final.Result != null, "完整战斗有结果");
                Require(actions > 4 && batches > actions, "多轮战斗含决策和吟唱批次");
                Console.WriteLine("2v2 " + opening + ": " + final.Result.Outcome + ", AT=" + final.At + ", actions=" + actions + ", batches=" + batches);
            }
        }

        public static void C13_DefinitionAbilitiesAndFiniteStatus()
        {
            var bolt = FeatureRuntime(); var held = bolt.ReadSnapshot();
            var intent = FeatureIntent(bolt, "bolt", target: 3);
            var preview = bolt.Evaluate(intent);
            Equal(23, preview.PredictedHits[0].Damage, "第二伤害技能复用魔法公式");
            Equal(1, preview.PredictedEffects.Count, "通用效果预览");
            Equal(100, held.GetActor(3).Hp, "旧快照不改变");
            var hit = bolt.Submit(intent); Require(hit.Accepted, "定义伤害技能可提交");
            Equal(77, hit.Step.Snapshot.GetActor(3).Hp, "按定义结算第二伤害技能");
            Equal(27, hit.Step.Snapshot.GetActor(1).Ep, "按定义扣EP");
            Require(hit.Step.Batch.Events[hit.Step.Batch.Events.Count - 1].Payload is BattleDamageAppliedPayload, "伤害事实强类型");
            foreach (var item in hit.Step.Batch.Events)
            {
                if (item.Payload is BattleActionPayload) Equal("bolt", item.Payload.AbilityId, "行动事实保留通用能力ID");
                if (item.Payload is BattleResourceChangedPayload resource) Equal("ep", resource.ResourceId, "资源种类明确");
            }

            foreach (var effects in new[]
            {
                new[] { BattleEffectDefinition.DirectDamage(5), BattleEffectDefinition.DirectDamage(7) },
                new[] { BattleEffectDefinition.DirectDamage(5), BattleEffectDefinition.Heal(20), BattleEffectDefinition.DirectDamage(7) }
            })
            {
                var multiple = FeatureRuntime(extra: new BattleAbilityDefinition("multiple", "致死多效果",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5), new BattleTimingDefinition(5), effects), enemyHp: 5);
                var multipleIntent = FeatureIntent(multiple, "multiple", target: 3);
                var multiplePreview = multiple.Evaluate(multipleIntent);
                Equal(1, multiplePreview.PredictedHits.Count, "预览在首个致死伤害后跳过后续效果");
                var multipleResult = multiple.Submit(multipleIntent); Require(multipleResult.Accepted, "致死多效果可提交");
                var damageFacts = 0;
                foreach (var item in multipleResult.Step.Batch.Events)
                {
                    Require(!(item.Payload is BattleHealedPayload), "致死后的治疗不能复活目标");
                    if (!(item.Payload is BattleDamageAppliedPayload damage)) continue;
                    var predicted = multiplePreview.PredictedHits[damageFacts++];
                    Equal(predicted.TargetActorId, damage.TargetActorId.Value, "多效果预览与伤害事实目标一致");
                    Equal(predicted.Damage, damage.Amount, "多效果预览与伤害事实数量一致");
                    Equal(predicted.HpBefore, damage.Before.Hp, "多效果预览与伤害事实起始HP一致");
                    Equal(predicted.HpAfter, damage.After.Hp, "多效果预览与伤害事实结束HP一致");
                }
                Equal(multiplePreview.PredictedHits.Count, damageFacts, "多效果预览与提交伤害事实次数相同");
                Equal(multiplePreview.PredictedHits[0].HpAfter, multipleResult.Step.Snapshot.GetActor(3).Hp, "致死多效果预览与提交终态HP一致");
                Equal(0, multipleResult.Step.Snapshot.GetActor(3).Hp, "致死后目标保持零HP");
            }

            var healing = FeatureRuntime();
            Equal(BattleRejectCode.InvalidTarget, healing.Evaluate(FeatureIntent(healing, "mend", target: 3)).RejectCode, "治疗关系拒绝敌人");
            var healed = healing.Submit(FeatureIntent(healing, "mend", target: 2)); Require(healed.Accepted, "定义治疗技能可提交");
            Equal(65, healed.Step.Snapshot.GetActor(2).Hp, "盟友治疗");
            Require(healed.Step.Batch.Events[healed.Step.Batch.Events.Count - 1].Payload is BattleHealedPayload, "治疗事实强类型");

            var self = FeatureRuntime(extra: new BattleAbilityDefinition("self-mend", "移动后自疗",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Self),
                new BattleTimingDefinition(5), new[] { BattleEffectDefinition.Heal(1) }));
            Require(self.Evaluate(FeatureIntent(self, "self-mend", target: 1, destination: P(1, 0))).IsValid,
                "单体自身目标使用提交落点，零射程也可移动后自疗");

            var delayedDefinition = new BattleAbilityDefinition("delayed-bolt", "延迟冰箭",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5), new BattleTimingDefinition(5, 10),
                new[] { BattleEffectDefinition.MagicDamage(5, 2) }, 3);
            var delayedSource = FeatureRuntime(extra: delayedDefinition);
            var delayed = BattleRuntime.Create(ReplaceInitial(delayedSource.InitialSnapshot, 3, ready: 5), new TestSpace()); delayed.Advance();
            Require(delayed.Submit(FeatureIntent(delayed, "delayed-bolt", target: 3)).Accepted, "通用单体延迟技能可提交");
            Equal("delayed-bolt", delayed.ReadSnapshot().GetActor(1).CastAbilityId, "待结算记录能力而非火球中心");
            Equal(3, delayed.Advance().DecisionActorId.Value, "目标先于技能完成移动");
            Require(delayed.Submit(Current(delayed, BattleCommandKind.Wait, destination: P(6, 0))).Accepted, "目标离开射程");
            var resolved = delayed.Advance(); Equal(10L, resolved.At, "通用延迟结算AT");
            Equal(100, resolved.Snapshot.GetActor(3).Hp, "延迟技能落地重新查询目标范围");
            Require(resolved.Batch.Events[0].Payload is BattleActionPayload complete && complete.AbilityId == "delayed-bolt", "通用吟唱完成事实");

            var poison = FeatureRuntime(); var applied = poison.Submit(FeatureIntent(poison, "venom", target: 3));
            Require(applied.Accepted, "定义中毒技能可提交");
            var buff = applied.Step.Snapshot.GetActor(3).Buffs[0];
            Equal(1, buff.SourceActorId, "周期 Buff 保留来源"); Equal(2, buff.Layers.Count, "周期 Buff 保留两层");
            Equal(30L, buff.ExpiresAt.Value, "有限周期 Buff 到期 AT"); Equal(3, buff.RemainingTicks, "有限周期 Buff 剩余次数");
            var ticks = 0; var expired = 0;
            for (var index = 0; index < 3; index++)
            {
                var step = poison.Advance(); Equal((index + 1) * 10L, step.At, "周期按AT调度");
                foreach (var item in step.Batch.Events)
                {
                    if (item.Payload is BattleDamageAppliedPayload && item.EffectOrigin?.BuffInstanceId == buff.InstanceId) ticks++;
                    if (item.Payload is BattleBuffChangedPayload changed && changed.Buff?.BuffId == "poison" && changed.Reason == "Expired") expired++;
                }
            }
            var expiryStep = poison.Advance();
            Equal(30L, expiryStep.At, "同 AT 到期清理");
            foreach (var item in expiryStep.Batch.Events)
                if (item.Payload is BattleBuffChangedPayload changed && changed.Buff?.BuffId == "poison" && changed.Reason == "Expired") expired++;
            Equal(3, ticks, "有限三次tick"); Equal(1, expired, "到期仅移除一次");
            Equal(82, poison.ReadSnapshot().GetActor(3).Hp, "周期直伤按两层计算");
            Equal(0, poison.ReadSnapshot().GetActor(3).Buffs.Count, "到期周期 Buff 已移除");
            Equal(3, buff.RemainingTicks, "旧 Buff 快照不可变");
            foreach (var entry in poison.ReadSnapshot().Timeline) Require(entry.Kind != BattleTimelineKind.BuffTick && entry.Kind != BattleTimelineKind.BuffExpire, "到期无有效周期工作");

            var lethal = FeatureRuntime(enemyHp: 8); Require(lethal.Submit(FeatureIntent(lethal, "venom", target: 3)).Accepted, "致死周期施加");
            lethal.Advance(); var death = lethal.Advance(); Equal(BattlePhase.Ended, death.Phase, "周期致死也结算胜负");
            Equal(0, death.Snapshot.GetActor(3).Buffs.Count, "死亡立即使周期 Buff 失效");
            Equal(0, death.Snapshot.Timeline.Count, "死亡后无有效周期或就绪工作");
        }

        public static void C14_StagedFailuresAndTypedPayloadSchemas()
        {
            var handler = new StatusBurstHandler();
            var burst = new BattleAbilityDefinition("burst", "事务压力技能",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5), new BattleTimingDefinition(100),
                new[] { BattleEffectDefinition.DirectDamage(7), new BattleEffectDefinition(handler.EffectId) }, epCost: 4);
            var runtime = FeatureRuntime(new BattleEffectRegistry(new[] { handler }), burst);
            var before = runtime.ReadSnapshot();
            var submitted = runtime.Submit(FeatureIntent(runtime, "burst", target: 3, destination: P(1, 0)));
            Require(!submitted.Accepted, "状态实例超限使整次提交失败"); Equal(BattlePhase.Faulted, submitted.Step.Phase, "异常有明确Faulted诊断");
            Equal(before.At, submitted.Step.At, "失败不改变AT"); Equal(before.LastActionId, submitted.Step.Snapshot.LastActionId, "失败不发布行动号");
            Equal(before.GetActor(1).Position, submitted.Step.Snapshot.GetActor(1).Position, "已暂存移动整体回滚");
            Equal(before.GetActor(1).Ep, submitted.Step.Snapshot.GetActor(1).Ep, "已暂存扣费整体回滚");
            Equal(before.GetActor(3).Hp, submitted.Step.Snapshot.GetActor(3).Hp, "前一个伤害效果整体回滚");
            Equal(0, submitted.Step.Snapshot.GetActor(3).Buffs.Count, "已暂存 Buff 整体回滚");
            Equal(1, submitted.Step.Batch.Events.Count, "异常只发布故障事实");
            Require(submitted.Step.Batch.Events[0].Payload is BattleFaultedPayload, "故障载荷强类型");

            var tickPost = BattleEffectPostProcessorRegistration.Create(
                "tick-failure-post",
                BattleEffectIds.DirectDamage,
                new TickFailurePostProcessor()
            );
            var tick = FeatureRuntime(new BattleEffectRegistry(postProcessors: new[] { tickPost }));
            Require(tick.Submit(FeatureIntent(tick, "venom", target: 3)).Accepted, "故障tick前合法施加");
            var tickBefore = tick.ReadSnapshot(); var fault = tick.Advance();
            Equal(BattlePhase.Faulted, fault.Phase, "扩展周期异常停机"); Equal(tickBefore.At, fault.At, "推进AT事务回滚");
            Equal(tickBefore.GetActor(3).Hp, fault.Snapshot.GetActor(3).Hp, "周期规划中先产生伤害也不泄漏");
            Equal(3, fault.Snapshot.GetActor(3).Buffs[0].RemainingTicks, "失败tick不消耗次数");

            var tickHandler = new TickFailureHandler();
            var evaluateFailure = FeatureRuntime(new BattleEffectRegistry(new[] { tickHandler }),
                new BattleAbilityDefinition("bad-preview", "故障预览", new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5),
                    new BattleTimingDefinition(10), new[] { new BattleEffectDefinition(tickHandler.EffectId) }));
            var previewBefore = evaluateFailure.ReadSnapshot();
            Equal(BattleRejectCode.BattleFaulted, evaluateFailure.Evaluate(FeatureIntent(evaluateFailure, "bad-preview", target: 3)).RejectCode, "规划异常转故障");
            var pending = evaluateFailure.TakeFaultStep(); Require(pending?.Batch != null, "预览故障可单独消费");
            Equal(null, evaluateFailure.TakeFaultStep(), "同一故障批次只消费一次");
            Equal(previewBefore.GetActor(3).Hp, pending.Snapshot.GetActor(3).Hp, "预览异常不改资源");

            var actor = before.GetActor(1); var target = before.GetActor(3);
            Throws<ArgumentException>(() => new BattleDecisionOpenedPayload(1, actor, 0), "决策事实拒绝非法token");
            Throws<ArgumentException>(() => new BattleDamageAppliedPayload(1, 3, null, target, 1), "伤害必填目标快照");
            Throws<ArgumentException>(() => new BattleHealedPayload(1, 3, target, actor, 1), "治疗拒绝角色身份不匹配");
            Throws<ArgumentException>(() => new BattleMovedPayload(1, actor, actor, new[] { P(double.NaN, 0) }), "移动事实拒绝非有限路径");
            Throws<ArgumentException>(() => new BattleResourceChangedPayload(1, actor, actor, -1), "资源事实必须匹配实际差值");
            Throws<ArgumentException>(() => new BattleActionPayload(BattleEventKind.DamageApplied, 1, "bolt", actor, actor), "行动事实拒绝其他事实种类");
        }

        public static void C15_FrozenCatalogAndPreparationValidation()
        {
            var runtime = FeatureRuntime(); var definition = runtime.InitialSnapshot.Definition;
            Throws<NotSupportedException>(() => ((IList<string>)definition.Actors[0].Abilities).Clear(), "授予列表冻结");
            Throws<NotSupportedException>(() => ((IList<BattleAbilityDefinition>)definition.Abilities).Clear(), "能力目录冻结");
            Throws<NotSupportedException>(() => ((IList<BattleEffectDefinition>)definition.GetAbility("bolt").Effects).Clear(), "效果配置冻结");
            var duplicate = new List<BattleAbilityDefinition>(definition.Abilities) { definition.GetAbility("bolt") };
            Throws<BattlePreparationException>(() => BattleDefinitionValidator.Validate(new BattleDefinition(definition.Actors, abilities: duplicate, features: definition.Features)), "重复能力准备拒绝");
            Throws<BattlePreparationException>(() => new BattleEffectRegistry(new IBattleEffectHandler[] { new StatusBurstHandler(), new StatusBurstHandler() }), "重复处理器准备拒绝");
            var missing = new List<BattleAbilityDefinition>(definition.Abilities) { new BattleAbilityDefinition("missing", "缺少处理器",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self), new BattleTimingDefinition(10), new[] { new BattleEffectDefinition("not-registered") }) };
            Throws<BattlePreparationException>(() => BattleDefinitionValidator.Validate(new BattleDefinition(definition.Actors, abilities: missing, features: definition.Features)), "缺少处理器准备拒绝");
            var missingBuff = new List<BattleAbilityDefinition>(definition.Abilities) { new BattleAbilityDefinition("missing-buff", "缺少 Buff",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self), new BattleTimingDefinition(10), new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("absent")) }) };
            Throws<BattlePreparationException>(() => BattleDefinitionValidator.Validate(new BattleDefinition(definition.Actors, abilities: missingBuff, features: definition.Features)), "缺少 Buff 准备拒绝");
            Throws<BattlePreparationException>(() => new BattleBuffDefinition("poison", tickIntervalAt: 0, tickCount: 3, tickEffects: new[] { BattleEffectDefinition.DirectDamage(3) }), "非法周期准备拒绝");
            var registry = new BattleEffectRegistry(); Require(ReferenceEquals(registry, registry.Freeze()), "注册表构造即冻结且重试复用");

            var custom = new BattleAbilityDefinition("only-content", "纯定义技能",
                new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5), new BattleTimingDefinition(5),
                new[] { BattleEffectDefinition.DirectDamage(7) });
            var pureActors = new[]
            {
                new ActorDefinition(1, "纯定义玩家", BattleTeam.Player, 30, 0, 5, 0, 0, 0, 100, 2, 1, abilities: new[] { custom.AbilityId }),
                new ActorDefinition(3, "纯定义敌人", BattleTeam.Enemy, 30, 0, 5, 0, 0, 0, 100, 2, 1, abilities: new[] { custom.AbilityId })
            };
            var pureDefinition = new BattleDefinition(pureActors, rules: new BattleRules(), abilities: new[] { custom });
            BattleDefinitionValidator.Validate(pureDefinition);
            var pure = BattleRuntime.Create(new BattleInitialSnapshot(pureDefinition, new[] { new ActorInitialState(1, P(0, 0), 30, 0, 0),
                new ActorInitialState(3, P(2, 0), 30, 0, 1000) }), new TestSpace()); pure.Advance();
            Require(pure.Submit(FeatureIntent(pure, custom.AbilityId, target: 3)).Accepted, "显式完整能力目录不读取无关旧指令参数");
            Equal(23, pure.ReadSnapshot().GetActor(3).Hp, "纯定义能力执行结果");

            var numericActors = new[]
            {
                new ActorDefinition(10, "数值敌人", BattleTeam.Enemy, 30, 0, 5, 0, 0, 0, 100, 2, 1, abilities: new[] { custom.AbilityId }),
                new ActorDefinition(20, "数值玩家", BattleTeam.Player, 30, 0, int.MaxValue, int.MaxValue, 0, 0, 100, 2, 1, abilities: new[] { "numeric" })
            };
            foreach (var effect in new[] { BattleEffectDefinition.MagicDamage(1), BattleEffectDefinition.PhysicalDamage(1) })
            {
                var numeric = new BattleAbilityDefinition("numeric", "数值诊断技能",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5), new BattleTimingDefinition(5), new[] { effect });
                var invalidNumeric = new BattleDefinition(numericActors, abilities: new[] { custom, numeric });
                PreparationErrorContains(() => BattleDefinitionValidator.Validate(invalidNumeric),
                    effect.EffectId == BattleEffectIds.MagicDamage ? "Actors[1].MagicAttack" : "Actors[1].Attack");
                PreparationErrorContains(() => BattleDefinitionValidator.Validate(invalidNumeric),
                    "Abilities[numeric].Effects[" + effect.EffectId + "]");
            }
            var absentGrant = new[] { numericActors[0], new ActorDefinition(20, "授予诊断", BattleTeam.Player, 30, 0, 1, 0, 0, 0, 100, 2, 1,
                abilities: new[] { "absent" }) };
            PreparationErrorContains(() => BattleDefinitionValidator.Validate(new BattleDefinition(absentGrant, abilities: new[] { custom })), "Actors[1].Abilities");

            var schemaHandler = new OverflowSchemaHandler();
            var schemaAbility = new BattleAbilityDefinition("schema", "扩展 schema 诊断",
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self), new BattleTimingDefinition(5),
                new[] { new BattleEffectDefinition(schemaHandler.EffectId) });
            PreparationErrorContains(() => BattleDefinitionValidator.Validate(
                new BattleDefinition(pureActors, abilities: new[] { custom, schemaAbility }), new BattleEffectRegistry(new[] { schemaHandler })),
                "Abilities[schema].Effects[schema-overflow]");
        }

        public static void C16_TargetRelationsStayConsistentAcrossPreviewAndSubmit()
        {
            var cases = new[]
            {
                (Relations: BattleTargetRelation.Self, Allowed: new[] { 1 }),
                (Relations: BattleTargetRelation.Ally, Allowed: new[] { 2 }),
                (Relations: BattleTargetRelation.Enemy, Allowed: new[] { 3 }),
                (Relations: BattleTargetRelation.Self | BattleTargetRelation.Ally, Allowed: new[] { 1, 2 }),
                (Relations: BattleTargetRelation.Self | BattleTargetRelation.Enemy, Allowed: new[] { 1, 3 }),
                (Relations: BattleTargetRelation.Ally | BattleTargetRelation.Enemy, Allowed: new[] { 2, 3 }),
                (Relations: BattleTargetRelation.Self | BattleTargetRelation.Ally | BattleTargetRelation.Enemy, Allowed: new[] { 1, 2, 3 })
            };
            foreach (var sourceTeam in new[] { BattleTeam.Player, BattleTeam.Enemy })
                foreach (var test in cases)
                {
                    var single = RelationRuntime(sourceTeam, BattleTargetKind.SingleActor, test.Relations);
                    var state = single.ReadSnapshot(); var source = state.GetActor(1).Definition;
                    var targeting = state.Definition.GetAbility("relations").Targeting;
                    var allowed = new HashSet<int>(test.Allowed);
                    foreach (var target in state.Actors)
                    {
                        var expected = allowed.Contains(target.ActorId);
                        Equal(expected, targeting.AllowsTarget(source, target.Definition), "定义关系与明确目标集合一致");
                        var preview = single.Evaluate(FeatureIntent(single, "relations", target: target.ActorId));
                        Equal(expected ? BattleRejectCode.None : BattleRejectCode.InvalidTarget, preview.RejectCode,
                            "单体预览只接受允许的身份/阵营；Ally 不含自身");
                        var submitRuntime = RelationRuntime(sourceTeam, BattleTargetKind.SingleActor, test.Relations);
                        var submitted = submitRuntime.Submit(FeatureIntent(submitRuntime, "relations", target: target.ActorId));
                        Equal(expected, submitted.Accepted, "正式提交与预览关系一致");
                        Equal(expected ? 13 : 10, submitRuntime.ReadSnapshot().GetActor(target.ActorId).Hp, "拒绝不改变资源");
                    }
                    var area = RelationRuntime(sourceTeam, BattleTargetKind.GroundCircle, test.Relations);
                    var areaState = area.ReadSnapshot();
                    var areaIntent = BattleActionIntent.UseAbility(1, areaState.DecisionToken.Value, "relations", groundTarget: P(0, 0));
                    var areaPreview = area.Evaluate(areaIntent);
                    Require(areaPreview.IsValid, "地面技能接受合法圆心");
                    var predictedTargets = new HashSet<int>();
                    foreach (var outcome in areaPreview.PredictedEffects) predictedTargets.Add(outcome.TargetActorId);
                    Require(predictedTargets.SetEquals(allowed), "范围效果预览使用相同关系集合");
                    Require(area.Submit(areaIntent).Accepted, "范围效果可提交");
                    foreach (var target in area.ReadSnapshot().Actors)
                        Equal(allowed.Contains(target.ActorId) ? 13 : 10, target.Hp, "范围结算仅影响允许关系");
                }
        }

        private static BattleRuntime RelationRuntime(BattleTeam sourceTeam, BattleTargetKind kind, BattleTargetRelation relations)
        {
            var ability = new BattleAbilityDefinition("relations", "关系契约回归",
                new BattleTargetingDefinition(kind, relations, range: 5, radius: 3, requiresLineOfSight: false),
                new BattleTimingDefinition(5), new[] { BattleEffectDefinition.Heal(3) });
            var otherTeam = sourceTeam == BattleTeam.Player ? BattleTeam.Enemy : BattleTeam.Player;
            var actors = new[]
            {
                new ActorDefinition(1, "来源", sourceTeam, 30, 0, 1, 0, 0, 0, 100, 2, 1, abilities: new[] { ability.AbilityId }),
                new ActorDefinition(2, "同队其他角色", sourceTeam, 30, 0, 1, 0, 0, 0, 100, 2, 1, abilities: new[] { ability.AbilityId }),
                new ActorDefinition(3, "对方角色", otherTeam, 30, 0, 1, 0, 0, 0, 100, 2, 1, abilities: new[] { ability.AbilityId })
            };
            var initial = new BattleInitialSnapshot(new BattleDefinition(actors, abilities: new[] { ability }), new[]
            {
                new ActorInitialState(1, P(0, 0), 10, 0, 0),
                new ActorInitialState(2, P(0, 2), 10, 0, 1000),
                new ActorInitialState(3, P(2, 0), 10, 0, 1000)
            }, BattleOpening.FixedFixture);
            var runtime = BattleRuntime.Create(initial, new TestSpace()); runtime.Advance(); return runtime;
        }

        public static void C17_WorldIsolationAcrossContinuousTransactions()
        {
            var left = FeatureRuntime();
            var right = BattleRuntime.Create(left.InitialSnapshot, new TestSpace()); right.Advance();
            var original = Fingerprint(right.ReadSnapshot());
            var first = left.Submit(FeatureIntent(left, "venom", target: 3, destination: P(1, 0)));
            Require(first.Accepted, "左 World 首次状态行动接受");
            Equal(original, Fingerprint(right.ReadSnapshot()), "共享冻结定义不共享角色或时间轴");
            var firstSnapshot = first.Step.Snapshot;
            Equal(1L, firstSnapshot.GetActor(3).Buffs[0].InstanceId, "左 World Buff 序号从1开始");
            Require(right.Submit(FeatureIntent(right, "venom", target: 3)).Accepted, "右 World 独立施加周期 Buff");
            left.Advance(); right.Advance();
            Equal(94, left.ReadSnapshot().GetActor(3).Hp, "左 World 周期通过当前索引写入当前列表");
            Equal(94, right.ReadSnapshot().GetActor(3).Hp, "右 World 独立执行首跳");
            var rightPaused = Fingerprint(right.ReadSnapshot());
            var leftBeforeReject = Fingerprint(left.ReadSnapshot());
            Equal(BattleRejectCode.NotAwaitingDecision, left.Submit(BattleActionIntent.UseAbility(1, 1, "venom", targetActorId: 3)).RejectCode, "周期之间拒绝旧行动");
            Equal(leftBeforeReject, Fingerprint(left.ReadSnapshot()), "拒绝不接纳候选数据");
            left.Advance(); left.Advance(); left.Advance();
            Equal(82, left.ReadSnapshot().GetActor(3).Hp, "多次推进接纳同一角色的后续周期变更");
            Equal(0, left.ReadSnapshot().GetActor(3).Buffs.Count, "左 World 第一周期准确到期");
            Equal(1, left.Advance().DecisionActorId.Value, "周期结束后恢复原就绪计划");
            var second = left.Submit(FeatureIntent(left, "venom", target: 3, destination: P(0, 0)));
            Require(second.Accepted, "连续行动重新获取当前角色");
            Equal(2L, second.Step.Snapshot.GetActor(3).Buffs[0].InstanceId, "Buff 序号跨多笔事务保留");
            Equal(26, second.Step.Snapshot.GetActor(1).Ep, "连续扣费累计到同一份当前数据");
            Equal(P(0, 0), second.Step.Snapshot.GetActor(1).Position, "后续移动不写入已抛弃的 Actor");
            left.Advance(); left.Advance(); left.Advance(); left.Advance(); left.Advance();
            Require(left.Submit(FeatureIntent(left, "bolt", target: 3)).Accepted, "周期到期后仍可连续提交普通效果");
            Equal(41, left.ReadSnapshot().GetActor(3).Hp, "两轮周期和普通伤害累计一致");
            Equal(rightPaused, Fingerprint(right.ReadSnapshot()), "另一 World 暂停后不被连续事务污染");
            Equal(100, firstSnapshot.GetActor(3).Hp, "旧 Step 的 HP 快照保持首笔提交终态");
            Equal(3, firstSnapshot.GetActor(3).Buffs[0].RemainingTicks, "旧 Step 的 Buff 快照不随新事务递减");
            Equal(3, first.Step.Batch.Events[first.Step.Batch.Events.Count - 1].After.Buffs[0].RemainingTicks,
                "已交付批次中的 After 仍保持当时周期状态");
            Equal(30, left.ReadSnapshot().GetActor(2).Hp, "左 World 盟友初态保留");
            right.Advance(); right.Advance(); right.Advance(); right.Advance();
            Require(right.Submit(FeatureIntent(right, "mend", target: 2)).Accepted, "右 World 可按自己的决策继续");
            Equal(65, right.ReadSnapshot().GetActor(2).Hp, "右 World 治疗独立落地");
            Equal(30, left.ReadSnapshot().GetActor(2).Hp, "右 World 治疗不跨场写入");
        }

        public static void C18_FailedCompletionPreservesCastAndExistingStatus()
        {
            var handler = new StatusBurstHandler(faultAfterAt: 10);
            var abilities = new List<BattleAbilityDefinition>(BattleBuiltInAbilities.Create())
            {
                new BattleAbilityDefinition("quick-poison", "快速毒印", new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5),
                    new BattleTimingDefinition(1), new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("poison")) }, 2,
                    parameters: new BattleEffectParameters(stacks: 2)),
                new BattleAbilityDefinition("cast-burst", "延迟事务压力", new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5),
                    new BattleTimingDefinition(100, 10), new[] { BattleEffectDefinition.DirectDamage(7), new BattleEffectDefinition(handler.EffectId) }, 4)
            };
            var poisonBuff = new BattleBuffDefinition("poison", BattleBuffDurationKind.FixedAt, durationAt: 30,
                stackPolicy: BattleBuffStackPolicy.StackAndRefresh, maxLayers: 2,
                tickIntervalAt: 10, tickCount: 3, tickEffects: new[] { BattleEffectDefinition.DirectDamage(3) });
            var definition = new BattleDefinition(new[]
            {
                new ActorDefinition(1, "施法者", BattleTeam.Player, 100, 30, 20, 10, 3, 2, 100, 4, 2,
                    abilities: new[] { "quick-poison", "cast-burst" }),
                new ActorDefinition(3, "敌人", BattleTeam.Enemy, 100, 0, 10, 0, 3, 2, 100, 4, 2)
            }, abilities: abilities, features: new BattleFeatureSet(new BattleBuffCatalog(new[] { poisonBuff })));
            var initial = new BattleInitialSnapshot(definition, new[] { new ActorInitialState(1, P(0, 0), 100, 30, 0),
                new ActorInitialState(3, P(2, 0), 100, 0, 1000) }, BattleOpening.FixedFixture);
            var registry = new BattleEffectRegistry(new[] { handler });
            var runtime = BattleRuntime.Create(initial, new TestSpace(), registry); runtime.Advance();
            var untouched = BattleRuntime.Create(initial, new TestSpace(), registry); untouched.Advance();
            var untouchedBefore = Fingerprint(untouched.ReadSnapshot());
            Require(runtime.Submit(FeatureIntent(runtime, "quick-poison", target: 3)).Accepted, "先保留一个真实周期实例");
            Equal(1L, runtime.Advance().At, "首跳前获得下一次行动");
            var cast = runtime.Submit(FeatureIntent(runtime, "cast-burst", target: 3, destination: P(1, 0)));
            Require(cast.Accepted, "延迟提交先接受扣费、移动和吟唱事实");
            Equal(10L, runtime.Advance().At, "吟唱期间先完成原周期首跳");
            var before = runtime.ReadSnapshot();
            Equal(2, before.GetActor(3).Buffs[0].RemainingTicks, "故障前周期已通过另一事务递减");
            var fault = runtime.Advance();
            Equal(BattlePhase.Faulted, fault.Phase, "落地异常结果终止本场");
            Equal(before.At, fault.At, "失败不接纳落地AT");
            Equal(before.GetActor(1).CastingActionId, fault.Snapshot.GetActor(1).CastingActionId, "失败不泄漏已清除的吟唱");
            Equal(before.GetActor(1).CastResolveAt, fault.Snapshot.GetActor(1).CastResolveAt, "保留原吟唱截止AT");
            Equal(before.GetActor(1).Ep, fault.Snapshot.GetActor(1).Ep, "已接受起手扣费仍保留");
            Equal(before.GetActor(1).Position, fault.Snapshot.GetActor(1).Position, "已接受起手移动仍保留");
            Equal(before.GetActor(3).Hp, fault.Snapshot.GetActor(3).Hp, "落地前序直伤整体丢弃");
            Equal(1, fault.Snapshot.GetActor(3).Buffs.Count, "落地新增实例整体丢弃并保留旧实例");
            Equal(2, fault.Snapshot.GetActor(3).Buffs[0].RemainingTicks, "保留上次成功事务的周期次数");
            Equal(20L, fault.Snapshot.GetActor(3).Buffs[0].NextTickAt.Value, "保留上次成功事务的周期AT");
            Equal(before.LastActionId, fault.Snapshot.LastActionId, "失败不新增行动号");
            Equal(before.LastCreationSequence, fault.Snapshot.LastCreationSequence, "失败不泄漏新增排程序号");
            Equal(before.LastEventSequence + 1, fault.Snapshot.LastEventSequence, "失败只增加故障事实序号");
            Equal(before.LastBatchId + 1, fault.Snapshot.LastBatchId, "失败只发布一个故障批次");
            Equal(before.Timeline.Count, fault.Snapshot.Timeline.Count, "失败保留原有有效排程");
            Equal(11L, fault.Snapshot.Timeline[0].At, "被候选弹出的吟唱条目仍在权威数据中");
            Equal(1, fault.Batch.Events.Count, "候选移动/伤害/周期事实都不能交付");
            Require(fault.Batch.Events[0].Payload is BattleFaultedPayload, "只交付故障事实");
            Equal(null, runtime.Advance().Batch, "故障之后不重复交付");
            Equal(untouchedBefore, Fingerprint(untouched.ReadSnapshot()), "失败也不污染使用同一定义和注册表的 World");
        }

        private sealed class OverflowSchemaHandler : IBattleEffectHandler
        {
            public string EffectId => "schema-overflow";
            public void Validate(BattleEffectDefinition effect) => throw new OverflowException("扩展 schema 溢出");
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect) => Array.Empty<BattleEffectOutcome>();
        }

        private sealed class StatusBurstHandler : IBattleEffectHandler
        {
            private readonly long _faultAfterAt;
            public StatusBurstHandler(long faultAfterAt = 0) => _faultAfterAt = faultAfterAt;
            public string EffectId => "status-burst";
            public void Validate(BattleEffectDefinition effect) { }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect)
            {
                if (context.At < _faultAfterAt)
                {
                    return new BattleEffectOutcome[] { new BattleApplyBuffOutcome(context.Target.ActorId, "poison") };
                }

                return new BattleEffectOutcome[]
                {
                    new BattleApplyBuffOutcome(context.Target.ActorId, "poison"),
                    new BattleApplyBuffOutcome(context.Target.ActorId, "absent-buff-causes-atomic-fault")
                };
            }
        }
        private sealed class TickFailurePostProcessor : IBattleEffectPostProcessor<BattleDirectDamageSpec>
        {
            public void Validate(BattleDirectDamageSpec effect) { }
            public IReadOnlyList<BattleEffectOutcome> Process(
                BattleEffectContext context,
                BattleDirectDamageSpec effect,
                IReadOnlyList<BattleEffectOutcome> outcomes
            )
            {
                if (context.At >= 10)
                {
                    throw new InvalidOperationException("只读扩展周期故障");
                }

                return outcomes;
            }
        }
        private sealed class TickFailureHandler : IBattleEffectHandler
        {
            public string EffectId => "tick-failure";
            public void Validate(BattleEffectDefinition effect) { }
            public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect) =>
                throw new InvalidOperationException("只读扩展规划故障");
        }
        private static BattleActionIntent FeatureIntent(BattleRuntime runtime, string id, int? target = null, BattlePoint? destination = null)
        {
            var snapshot = runtime.ReadSnapshot();
            return BattleActionIntent.UseAbility(snapshot.DecisionActorId.Value, snapshot.DecisionToken.Value, id, destination, target);
        }
        private static BattleRuntime FeatureRuntime(BattleEffectRegistry registry = null, BattleAbilityDefinition extra = null, int enemyHp = 100, bool faultTick = false)
        {
            var grants = new List<string> { BattleAbilityIds.Attack, BattleAbilityIds.Defend, BattleAbilityIds.Wait, "bolt", "mend", "venom" };
            var abilities = new List<BattleAbilityDefinition>(BattleBuiltInAbilities.Create())
            {
                new BattleAbilityDefinition("bolt", "冰箭", new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5),
                    new BattleTimingDefinition(5), new[] { BattleEffectDefinition.MagicDamage(5, 2) }, 3),
                new BattleAbilityDefinition("mend", "治疗", new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Ally | BattleTargetRelation.Self, 5),
                    new BattleTimingDefinition(5), new[] { BattleEffectDefinition.Heal(35) }, 2),
                new BattleAbilityDefinition("venom", "毒印", new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 5),
                    new BattleTimingDefinition(100), new[] { BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec("poison")) }, 2,
                    parameters: new BattleEffectParameters(stacks: 2))
            };
            if (extra != null) { abilities.Add(extra); grants.Add(extra.AbilityId); }
            var tickEffects = new List<BattleEffectDefinition> { BattleEffectDefinition.DirectDamage(3) };
            if (faultTick) tickEffects.Add(new BattleEffectDefinition("tick-failure"));
            var poisonBuff = new BattleBuffDefinition("poison", BattleBuffDurationKind.FixedAt, durationAt: 30,
                stackPolicy: BattleBuffStackPolicy.StackAndRefresh, maxLayers: 2,
                tickIntervalAt: 10, tickCount: 3, tickEffects: tickEffects);
            var actors = new[]
            {
                new ActorDefinition(1, "施法者", BattleTeam.Player, 100, 30, 20, 10, 3, 2, 100, 4, 2, abilities: grants),
                new ActorDefinition(2, "盟友", BattleTeam.Player, 100, 0, 10, 0, 3, 2, 100, 4, 2),
                new ActorDefinition(3, "敌人", BattleTeam.Enemy, 100, 0, 10, 0, 3, 2, 100, 4, 2)
            };
            var definition = new BattleDefinition(actors, abilities: abilities, features: new BattleFeatureSet(new BattleBuffCatalog(new[] { poisonBuff })));
            var initial = new BattleInitialSnapshot(definition, new[] { new ActorInitialState(1, P(0, 0), 100, 30, 0),
                new ActorInitialState(2, P(0, 3), 30, 0, 1000), new ActorInitialState(3, P(2, 0), enemyHp, 0, 1000) }, BattleOpening.FixedFixture);
            var runtime = BattleRuntime.Create(initial, new TestSpace(), registry); runtime.Advance(); return runtime;
        }

        private static IReadOnlyList<BattleAbilityDefinition> ReplaceAbility(
            IReadOnlyList<BattleAbilityDefinition> source,
            BattleAbilityDefinition replacement
        )
        {
            var result = new List<BattleAbilityDefinition>(source.Count);
            foreach (var item in source)
            {
                result.Add(item.AbilityId == replacement.AbilityId ? replacement : item);
            }
            return result;
        }

        public static string Fingerprint(BattleViewSnapshot snapshot)
        {
            var s = new StringBuilder().Append(snapshot.Phase).Append('|').Append(snapshot.At).Append('|').Append(snapshot.StateRevision).Append('|')
                .Append(snapshot.DecisionActorId).Append('|').Append(snapshot.DecisionToken).Append('|').Append(snapshot.LastActionId).Append('|').Append(snapshot.LastBatchId)
                .Append('|').Append(snapshot.LastEventSequence).Append('|').Append(snapshot.LastCreationSequence).Append('|').Append(snapshot.LastDecisionToken);
            foreach (var actor in snapshot.Actors)
            {
                s.Append('|').Append(actor.ActorId).Append('/').Append(actor.Position).Append('/').Append(actor.Facing).Append('/').Append(actor.Hp).Append('/').Append(actor.Ep)
                    .Append('/').Append(actor.IsDefending).Append('/').Append(actor.ReadyAt).Append('/').Append(actor.CastingActionId).Append('/').Append(actor.CastResolveAt).Append('/').Append(actor.CastGroundTarget).Append('/').Append(actor.CastAbilityId);
                foreach (var buff in actor.Buffs) s.Append('/').Append(buff.InstanceId).Append('/').Append(buff.BuffId).Append('/').Append(buff.SourceActorId)
                    .Append('/').Append(buff.Layers.Count).Append('/').Append(buff.RemainingTicks).Append('/').Append(buff.NextTickAt).Append('/').Append(buff.ExpiresAt);
            }
            foreach (var entry in snapshot.Timeline) s.Append('|').Append(entry.At).Append('/').Append(entry.Kind).Append('/').Append(entry.ActorId).Append('/').Append(entry.CreationSequence).Append('/').Append(entry.ReadyGeneration).Append('/').Append(entry.ActionId);
            return s.Append('|').Append(snapshot.Result?.Outcome).Append('|').Append(snapshot.Fault).ToString();
        }
        private static BattlePoint P(double x, double z) => new BattlePoint(x, z);
        private static BattleRuntime OpenFixture(BattleDemoFixture fixture, out TestSpace space)
        { space = new TestSpace(); var runtime = BattleRuntime.Create(BattleDemoDefinitions.CreateFixture(fixture), space); Equal(2, runtime.Advance().DecisionActorId.Value, "固定局面H02当前决策"); return runtime; }
        private static BattleActionIntent Current(BattleRuntime runtime, BattleCommandKind command, BattlePoint? destination = null, int? target = null, BattlePoint? ground = null)
        { var snapshot = runtime.ReadSnapshot(); return new BattleActionIntent(snapshot.DecisionActorId.Value, snapshot.DecisionToken.Value, command, destination, target, ground); }
        private static long FindReady(BattleViewSnapshot snapshot, int id)
        { foreach (var entry in snapshot.Timeline) if (entry.ActorId == id && entry.Kind == BattleTimelineKind.ActorReady) return entry.At; throw new Exception("找不到就绪条目 " + id); }
        private static BattleInitialSnapshot ReplaceInitial(BattleInitialSnapshot initial, int id, int? hp = null, int? ep = null, BattlePoint? position = null, long? ready = null)
        {
            var actors = new List<ActorInitialState>();
            foreach (var actor in initial.Actors) actors.Add(actor.ActorId == id ? new ActorInitialState(id, position ?? actor.Position, hp ?? actor.Hp, ep ?? actor.Ep, ready ?? actor.ReadyAt, actor.Facing) : actor);
            return new BattleInitialSnapshot(initial.Definition, actors, initial.Opening, initial.LeaderActorId, initial.At, initial.SnapshotId);
        }
        private static BattleRuntime TeachingRuntime()
        {
            var source = BattleDemoDefinitions.CreateDefinition(); var actors = new List<ActorDefinition>();
            foreach (var actor in source.Actors) actors.Add(actor.ActorId == 2 ? new ActorDefinition(2, "H02教学SPD100", actor.Team, actor.MaxHp, actor.MaxEp, actor.Attack, actor.MagicAttack, actor.Defense, actor.MagicDefense, 100, actor.MovementBudget, actor.AttackRange, true) : actor);
            var initial = new BattleInitialSnapshot(new BattleDefinition(actors), new[] { new ActorInitialState(1, P(-4, -4), 160, 0, 1000), new ActorInitialState(2, P(0, 0), 110, 60, 100),
                new ActorInitialState(3, P(5, 0), 100, 0, 1000), new ActorInitialState(4, P(7, 4), 90, 0, 1000) }, BattleOpening.FixedFixture, at: 100);
            var runtime = BattleRuntime.Create(initial, new TestSpace()); runtime.Advance(); return runtime;
        }
        private static BattleRuntime TwoActorRuntime(double distance)
        {
            var definition = BattleDemoDefinitions.CreateDefinition(); var pair = new[] { definition.Actors[0], definition.Actors[2] };
            var runtime = BattleRuntime.Create(new BattleInitialSnapshot(new BattleDefinition(pair), new[] { new ActorInitialState(1, P(0, 0), 160, 0, 0), new ActorInitialState(3, P(distance, 0), 100, 0, 1000) }), new TestSpace()); runtime.Advance(); return runtime;
        }
        private static void FireballBoundary(double groundX, double targetX, bool valid, bool hit)
        {
            var definitions = BattleDemoDefinitions.CreateDefinition(); var initial = new BattleInitialSnapshot(new BattleDefinition(new[] { definitions.Actors[1], definitions.Actors[2] }),
                new[] { new ActorInitialState(2, P(0, 0), 110, 60, 100), new ActorInitialState(3, P(targetX, 0), 100, 0, 1000) }, BattleOpening.FixedFixture, leaderActorId: 2, at: 100);
            var runtime = BattleRuntime.Create(initial, new TestSpace()); runtime.Advance(); var result = runtime.Evaluate(Current(runtime, BattleCommandKind.Fireball, ground: P(groundX, 0)));
            Equal(valid, result.IsValid, "火球施放距离边界"); if (valid) Equal(hit ? 1 : 0, result.PredictedHits.Count, "火球中心范围边界");
        }
        private static BattleRuntime AiRuntime(out TestSpace space, bool ranged = false, int playerOneHp = 100, int playerTwoHp = 100)
        {
            var definition = BattleDemoDefinitions.CreateDefinition();
            var initial = new BattleInitialSnapshot(definition, new[]
            {
                new ActorInitialState(1, P(3.0002, 0), playerOneHp, 0, 1000), new ActorInitialState(2, P(0, 3), playerTwoHp, 60, 1000),
                new ActorInitialState(3, ranged ? P(15, 15) : P(0, 0), 100, 0, ranged ? 1000 : 0),
                new ActorInitialState(4, ranged ? P(0, 0) : P(15, 15), 90, 0, ranged ? 0 : 1000)
            });
            space = new TestSpace(); var runtime = BattleRuntime.Create(initial, space); runtime.Advance(); return runtime;
        }
        private static string IntentKey(BattleActionIntent intent) => intent.ActorId + "/" + intent.DecisionToken + "/" + intent.Command + "/" + intent.Destination + "/" + intent.TargetActorId;
        private static bool WallSight(BattlePoint start, BattlePoint end)
        {
            var low = 0.0; var high = 1.0; var dx = end.X - start.X; var dz = end.Z - start.Z;
            return !(Clip(-dx, start.X, ref low, ref high) && Clip(dx, 1 - start.X, ref low, ref high) && Clip(-dz, start.Z + 2, ref low, ref high) && Clip(dz, 2 - start.Z, ref low, ref high));
        }
        private static bool Clip(double denominator, double numerator, ref double low, ref double high)
        { if (denominator == 0) return numerator >= 0; var t = numerator / denominator; if (denominator < 0) { if (t > high) return false; if (t > low) low = t; } else { if (t < low) return false; if (t < high) high = t; } return true; }
        private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
        private static void Equal<T>(T expected, T actual, string message) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception(message + ": expected=" + expected + ", actual=" + actual); }
        private static void Throws<T>(Action action, string message) where T : Exception
        { try { action(); } catch (T) { return; } throw new Exception(message); }
    }
}
