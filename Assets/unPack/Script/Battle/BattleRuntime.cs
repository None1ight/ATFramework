using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>不依赖空间服务的定义校验；Demo 准备和核心创建共用同一入口。</summary>
    public static class BattleDefinitionValidator
    {
        /// <summary>校验失败抛出带字段路径的准备异常；成功不会改写定义。</summary>
        public static void Validate(BattleDefinition definition)
        {
            Check(definition != null, "Definition", "不能为空");
            Check(!string.IsNullOrWhiteSpace(definition.Version), "Definition.Version", "不能为空");
            var rules = definition.Rules;
            Check(rules != null, "Rules", "不能为空");
            ValidateAt(rules.InitialReadyBase, "Rules.InitialReadyBase");
            ValidateAt(rules.AttackRecovery, "Rules.AttackRecovery");
            ValidateAt(rules.DefendRecovery, "Rules.DefendRecovery");
            ValidateAt(rules.WaitRecovery, "Rules.WaitRecovery");
            ValidateAt(rules.FireballCast, "Rules.FireballCast");
            ValidateAt(rules.FireballRecovery, "Rules.FireballRecovery");
            Check(rules.FireballEp >= 0, "Rules.FireballEp", "必须非负");
            ValidateDistance(rules.FireballRange, "Rules.FireballRange");
            ValidateDistance(rules.FireballRadius, "Rules.FireballRadius");
            Check(FiniteNonnegative(rules.MovementAtPerMetre), "Rules.MovementAtPerMetre", "必须为有限非负数");
            Check(rules.FireballBaseDamage >= 0, "Rules.FireballBaseDamage", "必须非负");
            Check(rules.FireballMagicNumerator >= 0, "Rules.FireballMagicNumerator", "必须非负");
            Check(rules.FireballMagicDenominator > 0, "Rules.FireballMagicDenominator", "必须大于零");
            Check(rules.DefenseDamageDivisor > 0, "Rules.DefenseDamageDivisor", "必须大于零");
            var ids = new HashSet<int>();
            var teams = new HashSet<BattleTeam>();
            for (var index = 0; index < definition.Actors.Count; index++)
            {
                var actor = definition.Actors[index];
                var path = "Actors[" + index + "]";
                Check(actor != null, path, "不能为空");
                Check(actor.ActorId > 0 && ids.Add(actor.ActorId), path + ".ActorId", "必须为正且唯一");
                Check(Enum.IsDefined(typeof(BattleTeam), actor.Team), path + ".Team", "未知阵营");
                Check(Enum.IsDefined(typeof(BattleAiStrategy), actor.AiStrategy), path + ".AiStrategy", "未知策略");
                Check(actor.MaxHp > 0, path + ".MaxHp", "必须大于零");
                Check(actor.MaxEp >= 0, path + ".MaxEp", "必须非负");
                Check(actor.Attack >= 0, path + ".Attack", "必须非负");
                Check(actor.MagicAttack >= 0, path + ".MagicAttack", "必须非负");
                Check(actor.Defense >= 0, path + ".Defense", "必须非负");
                Check(actor.MagicDefense >= 0, path + ".MagicDefense", "必须非负");
                Check(actor.Speed > 0, path + ".Speed", "必须大于零");
                ValidateDistance(actor.MovementBudget, path + ".MovementBudget");
                ValidateDistance(actor.AttackRange, path + ".AttackRange");
                ValidateDistance(actor.Radius, path + ".Radius");
                Check(actor.Radius > 0, path + ".Radius", "必须大于零");
                // 按零魔防、未防御的上界验证，不能等到第一次预览才发生 int 溢出。
                var maximumMagicDamage = (long)rules.FireballBaseDamage +
                    (long)actor.MagicAttack * rules.FireballMagicNumerator / rules.FireballMagicDenominator;
                Check(maximumMagicDamage <= int.MaxValue, path + ".MagicAttack", "与 Rules 火球倍率组合后的伤害超过 Int32 上限");
                var movementAt = Math.Ceiling(actor.MovementBudget * rules.MovementAtPerMetre);
                Check(FiniteNonnegative(movementAt) && movementAt < (double)(long.MaxValue / BattleRuleConstants.SpeedReference),
                    path + ".MovementBudget", "与 Rules.MovementAtPerMetre 组合后的移动 AT 超出可折算区间");
                var maximumRecovery = Math.Max(Math.Max(rules.AttackRecovery, rules.DefendRecovery),
                    Math.Max(rules.WaitRecovery, rules.FireballRecovery));
                try
                {
                    // 最后用整数运算复核，避免大 double 舍入掩盖 AT 上界的数个整数单位。
                    var maximumCost = checked(maximumRecovery + (long)movementAt);
                    BattleRuntime.SpeedAdjusted(maximumCost, actor.Speed);
                }
                catch (OverflowException)
                {
                    throw new BattlePreparationException(path + ".MovementBudget: 移动 AT 与 Rules 恢复 AT 的总和超出可折算区间");
                }
                if (actor.CanUseFireball)
                {
                    try
                    {
                        // 实际运行先单独折算吟唱，再加上移动与恢复合并折算的 AT。
                        // 不能只查每段合法，也不能把两段原始 AT 合并后再按速度折算。
                        var castAt = BattleRuntime.SpeedAdjusted(rules.FireballCast, actor.Speed);
                        var recoveryAt = BattleRuntime.SpeedAdjusted(checked(rules.FireballRecovery + (long)movementAt), actor.Speed);
                        _ = checked(castAt + recoveryAt);
                    }
                    catch (OverflowException)
                    {
                        throw new BattlePreparationException(path + ".Speed / Rules.FireballCast / Rules.FireballRecovery: 吟唱与移动恢复分别按速度折算后的总 AT 溢出");
                    }
                }
                teams.Add(actor.Team);
            }
            Check(teams.Contains(BattleTeam.Player) && teams.Contains(BattleTeam.Enemy), "Actors", "必须包含双方角色");
        }

        private static void ValidateAt(long value, string path)
        {
            Check(value >= 0 && value <= long.MaxValue / BattleRuleConstants.SpeedReference,
                path, "必须非负且乘速度基准后不溢出");
        }
        private static void ValidateDistance(double value, string path)
        {
            // AI 以毫米排序，距离必须也能安全转换为其整数排序键。
            Check(FiniteNonnegative(value) && value * BattleRuleConstants.MillimetresPerMetre < (double)long.MaxValue,
                path, "必须为有限非负数且毫米换算不溢出");
        }
        private static bool FiniteNonnegative(double value) => !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;
        private static void Check(bool valid, string path, string reason)
        {
            if (!valid) throw new BattlePreparationException(path + ": " + reason);
        }
    }

    /// <summary>纯同步战斗权威；公开接口不暴露可写运行状态。</summary>
    public sealed class BattleRuntime
    {
        private sealed class ActorState
        {
            internal ActorDefinition Definition;
            internal BattlePoint Position, Facing;
            internal int Hp, Ep;
            internal bool Defending;
            internal long ReadyGeneration;
            internal long? ReadyAt;
            internal PendingCast Cast;
            internal bool Alive => Hp > 0;
        }
        private sealed class PendingCast
        {
            internal long ActionId, ResolveAt;
            internal BattlePoint Center;
        }
        private sealed class Damage
        {
            internal ActorState Target;
            internal int Amount;
        }
        private sealed class ActionPlan
        {
            internal ActorState Actor;
            internal BattleActionIntent Intent;
            internal BattlePreview Preview;
            internal List<Damage> Hits;
        }
        private readonly BattleInitialSnapshot _initial;
        private readonly IBattleSpace _space;
        private readonly List<ActorState> _actors = new List<ActorState>();
        private readonly Dictionary<int, ActorState> _byId = new Dictionary<int, ActorState>();
        private readonly List<BattleTimelineItem> _timeline = new List<BattleTimelineItem>();
        private BattlePhase _phase;
        private long _at, _revision, _actionId, _batchId, _eventSequence, _decisionSequence, _creationSequence;
        private int? _decisionActor;
        private long? _decisionToken;
        private BattleResult _result;
        private string _fault = "";
        private BattleEventBatch _initialBatch;

        private BattleRuntime(BattleInitialSnapshot initial, IBattleSpace space)
        { _initial = initial; _space = space; _at = initial.At; _phase = BattlePhase.CanAdvance; }

        public BattleInitialSnapshot InitialSnapshot => _initial;
        internal IBattleSpace Space => _space;

        public static BattleRuntime Create(BattleInitialSnapshot initial, IBattleSpace space)
        {
            ValidateDefinition(initial, space);
            var runtime = new BattleRuntime(initial, space);
            try
            {
                foreach (var definition in initial.Definition.Actors)
                {
                    ActorInitialState source = null;
                    foreach (var candidate in initial.Actors) if (candidate.ActorId == definition.ActorId) { source = candidate; break; }
                    var state = new ActorState { Definition = definition, Position = source.Position, Facing = source.Facing, Hp = source.Hp, Ep = source.Ep };
                    runtime._actors.Add(state); runtime._byId.Add(definition.ActorId, state);
                }
                runtime._actors.Sort((a, b) => a.Definition.ActorId.CompareTo(b.Definition.ActorId));
                foreach (var actor in runtime._actors)
                {
                    if (!actor.Alive) continue;
                    if (!space.IsPointWalkable(actor.Position, actor.Definition.Radius))
                        throw new BattlePreparationException("角色 " + actor.Definition.ActorId + " 初始位置不可走");
                    foreach (var other in runtime._actors)
                        if (other.Alive && other.Definition.ActorId < actor.Definition.ActorId && IsOccupied(actor.Position, actor.Definition.Radius, other))
                            throw new BattlePreparationException("初始站位重叠: " + other.Definition.ActorId + "/" + actor.Definition.ActorId);
                }
                var events = new List<BattleEvent>();
                if (runtime.CheckVictory(events))
                {
                    runtime._revision = 1;
                    runtime._initialBatch = runtime.Publish(null, events);
                    return runtime;
                }
                foreach (var source in initial.Actors)
                {
                    var actor = runtime._byId[source.ActorId];
                    if (!actor.Alive) continue;
                    long ready;
                    if (initial.Opening == BattleOpening.Preemptive && source.ActorId == initial.LeaderActorId) ready = initial.At;
                    else ready = source.ReadyAt ?? checked(initial.At + SpeedAdjusted(initial.Definition.Rules.InitialReadyBase, actor.Definition.Speed));
                    runtime.ScheduleReady(actor, ready, null);
                }
                return runtime;
            }
            catch (BattlePreparationException) { throw; }
            catch (Exception exception)
            { throw new BattlePreparationException("开战准备失败: " + exception.GetType().Name + ": " + exception.Message); }
        }

        private static void ValidateDefinition(BattleInitialSnapshot initial, IBattleSpace space)
        {
            if (initial == null || initial.Definition == null || space == null) throw new BattlePreparationException("缺少初始快照、定义或空间服务");
            if (initial.At < 0 || !Enum.IsDefined(typeof(BattleOpening), initial.Opening)) throw new BattlePreparationException("非法开局时间或方式");
            BattleDefinitionValidator.Validate(initial.Definition);
            var ids = new HashSet<int>();
            foreach (var actor in initial.Definition.Actors) ids.Add(actor.ActorId);
            var initialIds = new HashSet<int>();
            foreach (var actor in initial.Actors)
            {
                if (actor == null || !ids.Contains(actor.ActorId) || !initialIds.Add(actor.ActorId) || !actor.Position.IsFinite || !actor.Facing.IsFinite ||
                    actor.Facing.DistanceTo(default) == 0 || (actor.ReadyAt.HasValue && actor.ReadyAt.Value < initial.At))
                    throw new BattlePreparationException("非法或重复角色初态");
                ActorDefinition definition = null;
                foreach (var candidate in initial.Definition.Actors) if (candidate.ActorId == actor.ActorId) { definition = candidate; break; }
                if (actor.Hp < 0 || actor.Hp > definition.MaxHp || actor.Ep < 0 || actor.Ep > definition.MaxEp)
                    throw new BattlePreparationException("角色资源超出定义区间: " + actor.ActorId);
            }
            if (initialIds.Count != ids.Count) throw new BattlePreparationException("角色初态与定义不完整匹配");
            if (!ids.Contains(initial.LeaderActorId)) throw new BattlePreparationException("领队不存在");
            if (initial.Opening == BattleOpening.Preemptive)
            {
                foreach (var actor in initial.Definition.Actors)
                    if (actor.ActorId == initial.LeaderActorId && actor.Team != BattleTeam.Player) throw new BattlePreparationException("先制领队必须属于玩家");
            }
        }

        public BattlePreview Evaluate(BattleActionIntent intent)
        {
            try { return BuildPlan(intent, _space).Preview; }
            catch (Exception exception)
            {
                ReportFault("预览内部错误", exception);
                return new BattlePreview(BattleRejectCode.BattleFaulted, _revision, diagnostic: _fault);
            }
        }

        // AI uses the identical validator with a bounded, cached query decorator. It never receives writable state.
        internal BattlePreview EvaluateForPlanning(BattleActionIntent intent, IBattleSpace queries) => BuildPlan(intent, queries).Preview;

        public SubmitResult Submit(BattleActionIntent intent) => SubmitWithSpace(intent, _space);

        internal SubmitResult SubmitWithSpace(BattleActionIntent intent, IBattleSpace queries)
        {
            try
            {
                var plan = BuildPlan(intent, queries);
                if (!plan.Preview.IsValid)
                    return new SubmitResult(false, plan.Preview.RejectCode, plan.Preview, CurrentStep());
                var actionId = checked(_actionId + 1);
                var events = new List<BattleEvent>();
                var actor = plan.Actor;
                _actionId = actionId;
                _decisionActor = null; _decisionToken = null; _phase = BattlePhase.CanAdvance;
                if (actor.Position != plan.Preview.Destination)
                {
                    var before = View(actor); var previous = actor.Position;
                    actor.Position = plan.Preview.Destination;
                    actor.Facing = Direction(previous, actor.Position, actor.Facing);
                    events.Add(Event(BattleEventKind.Moved, actor.Definition.ActorId, before: before, after: View(actor), path: plan.Preview.Path));
                }
                if (plan.Preview.EpCost != 0)
                {
                    var before = View(actor); actor.Ep = checked(actor.Ep - plan.Preview.EpCost);
                    events.Add(Event(BattleEventKind.ResourceChanged, actor.Definition.ActorId, before: before, after: View(actor), amount: -plan.Preview.EpCost));
                }
                if (intent.TargetActorId.HasValue) actor.Facing = Direction(actor.Position, _byId[intent.TargetActorId.Value].Position, actor.Facing);
                else if (intent.GroundTarget.HasValue) actor.Facing = Direction(actor.Position, intent.GroundTarget.Value, actor.Facing);
                events.Add(Event(BattleEventKind.ActionStarted, actor.Definition.ActorId, target: intent.TargetActorId, after: View(actor), command: intent.Command, ground: intent.GroundTarget));
                if (intent.Command == BattleCommandKind.Fireball)
                {
                    var before = View(actor);
                    actor.Cast = new PendingCast { ActionId = actionId, ResolveAt = plan.Preview.ResolveAt.Value, Center = intent.GroundTarget.Value };
                    events.Add(Event(BattleEventKind.CastStarted, actor.Definition.ActorId, before: before, after: View(actor), command: intent.Command, ground: intent.GroundTarget));
                    AddEntry(actor.Cast.ResolveAt, BattleTimelineKind.CastComplete, actor, actionId, 0);
                }
                else if (intent.Command == BattleCommandKind.Attack) ApplyDamage(actor, plan.Hits, events);
                else if (intent.Command == BattleCommandKind.Defend)
                {
                    var before = View(actor); actor.Defending = true;
                    events.Add(Event(BattleEventKind.DefenseChanged, actor.Definition.ActorId, before: before, after: View(actor)));
                }
                if (!CheckVictory(events) && actor.Alive) ScheduleReady(actor, plan.Preview.NextReadyAt.Value, actionId);
                _revision = checked(_revision + 1);
                var batch = Publish(actionId, events);
                return new SubmitResult(true, BattleRejectCode.None, plan.Preview, CurrentStep(batch), actionId);
            }
            catch (Exception exception)
            {
                var batch = ReportFault("提交内部错误", exception);
                return new SubmitResult(false, BattleRejectCode.BattleFaulted,
                    new BattlePreview(BattleRejectCode.BattleFaulted, _revision, diagnostic: _fault), CurrentStep(batch));
            }
        }

        public BattleStep Advance()
        {
            if (_initialBatch != null) { var batch = _initialBatch; _initialBatch = null; return CurrentStep(batch); }
            if (_phase != BattlePhase.CanAdvance) return CurrentStep();
            try
            {
                _timeline.Sort(CompareEntries);
                BattleTimelineItem entry = null;
                while (_timeline.Count != 0)
                {
                    var next = _timeline[0]; _timeline.RemoveAt(0);
                    if (IsValid(next)) { entry = next; break; }
                }
                if (entry == null) throw new InvalidOperationException("存活战斗没有有效时间轴条目");
                if (entry.At < _at) throw new InvalidOperationException("有效时间轴倒退");
                _at = entry.At;
                var actor = _byId[entry.ActorId]; var events = new List<BattleEvent>();
                long? actionId = null;
                if (entry.Kind == BattleTimelineKind.ActorReady)
                {
                    if (actor.Cast != null) throw new InvalidOperationException("角色仍吟唱时获得就绪权");
                    if (actor.Defending)
                    {
                        var before = View(actor); actor.Defending = false;
                        events.Add(Event(BattleEventKind.DefenseChanged, entry.ActorId, before: before, after: View(actor)));
                    }
                    actor.ReadyAt = null;
                    _decisionActor = entry.ActorId; _decisionSequence = checked(_decisionSequence + 1);
                    _decisionToken = _decisionSequence; _phase = BattlePhase.AwaitDecision;
                    events.Add(Event(BattleEventKind.DecisionOpened, entry.ActorId, after: View(actor), decisionToken: _decisionToken));
                }
                else if (entry.Kind == BattleTimelineKind.CastComplete)
                {
                    var pending = actor.Cast; actionId = pending.ActionId;
                    // Re-query every target before applying any damage. The lock is ground, never a target ID.
                    var hits = FireballHits(actor, pending.Center, _space);
                    var before = View(actor); actor.Cast = null;
                    events.Add(Event(BattleEventKind.CastCompleted, entry.ActorId, before: before, after: View(actor), command: BattleCommandKind.Fireball, ground: pending.Center));
                    ApplyDamage(actor, hits, events);
                    CheckVictory(events);
                }
                else throw new InvalidOperationException("未知有效时间轴种类");
                _revision = checked(_revision + 1);
                return CurrentStep(Publish(actionId, events));
            }
            catch (Exception exception) { return CurrentStep(ReportFault("推进内部错误", exception)); }
        }

        private ActionPlan BuildPlan(BattleActionIntent intent, IBattleSpace space)
        {
            var plan = new ActionPlan { Intent = intent, Hits = new List<Damage>() };
            BattleRejectCode rejection;
            if (_phase == BattlePhase.Ended) rejection = BattleRejectCode.BattleEnded;
            else if (_phase == BattlePhase.Faulted) rejection = BattleRejectCode.BattleFaulted;
            else if (_phase != BattlePhase.AwaitDecision) rejection = BattleRejectCode.NotAwaitingDecision;
            else if (intent == null || !Enum.IsDefined(typeof(BattleCommandKind), intent.Command)) rejection = BattleRejectCode.InvalidCommand;
            else if (intent.ActorId != _decisionActor) rejection = BattleRejectCode.WrongActor;
            else if (intent.DecisionToken != _decisionToken) rejection = BattleRejectCode.StaleDecisionToken;
            else rejection = BattleRejectCode.None;
            if (rejection != BattleRejectCode.None) return Rejected(plan, rejection);
            var actor = _byId[intent.ActorId]; plan.Actor = actor;
            if (!actor.Alive || actor.Cast != null) throw new InvalidOperationException("决策角色状态损坏");
            var destination = intent.Destination ?? actor.Position;
            if (!destination.IsFinite || (intent.GroundTarget.HasValue && !intent.GroundTarget.Value.IsFinite)) return Rejected(plan, BattleRejectCode.InvalidPoint);
            if (intent.Command == BattleCommandKind.Attack)
            {
                if (intent.GroundTarget.HasValue) return Rejected(plan, BattleRejectCode.UnexpectedTarget);
                if (!intent.TargetActorId.HasValue || !_byId.TryGetValue(intent.TargetActorId.Value, out var target) || !target.Alive || target.Definition.Team == actor.Definition.Team)
                    return Rejected(plan, BattleRejectCode.InvalidTarget);
            }
            else if (intent.Command == BattleCommandKind.Fireball)
            {
                if (intent.TargetActorId.HasValue) return Rejected(plan, BattleRejectCode.UnexpectedTarget);
                if (!intent.GroundTarget.HasValue) return Rejected(plan, BattleRejectCode.InvalidTarget);
                if (!actor.Definition.CanUseFireball) return Rejected(plan, BattleRejectCode.SkillUnavailable);
                if (actor.Ep < _initial.Definition.Rules.FireballEp) return Rejected(plan, BattleRejectCode.InsufficientEp);
            }
            else if (intent.TargetActorId.HasValue || intent.GroundTarget.HasValue) return Rejected(plan, BattleRejectCode.UnexpectedTarget);

            if (!space.IsPointWalkable(destination, actor.Definition.Radius)) return Rejected(plan, BattleRejectCode.UnwalkablePoint);
            IReadOnlyList<BattlePoint> path;
            if (destination == actor.Position) path = Frozen.Copy(new[] { actor.Position });
            else
            {
                var result = space.FindPath(actor.Position, destination, actor.Definition.Radius);
                if (result == null) throw new InvalidOperationException("空间返回空路径对象");
                if (result.Status != BattlePathStatus.Complete) return Rejected(plan, BattleRejectCode.IncompletePath);
                path = result.Points;
            }
            if (path.Count == 0 || path[0] != actor.Position || path[path.Count - 1] != destination) return Rejected(plan, BattleRejectCode.InvalidPath);
            foreach (var point in path) if (!point.IsFinite) throw new InvalidOperationException("空间返回非有限路径点");
            if (!space.IsPathWalkable(path, actor.Definition.Radius)) return Rejected(plan, BattleRejectCode.InvalidPath);
            var length = PathLength(path);
            if (length > actor.Definition.MovementBudget) return Rejected(plan, BattleRejectCode.MovementBudgetExceeded);
            foreach (var other in _actors)
                if (other != actor && other.Alive && IsOccupied(destination, actor.Definition.Radius, other)) return Rejected(plan, BattleRejectCode.DestinationOccupied);
            var rules = _initial.Definition.Rules;
            var moveCost = CheckedCeiling(length * rules.MovementAtPerMetre);
            long recovery; long? resolve = null; var epCost = 0;
            if (intent.Command == BattleCommandKind.Attack)
            {
                var target = _byId[intent.TargetActorId.Value];
                if (destination.DistanceTo(target.Position) > actor.Definition.AttackRange) return Rejected(plan, BattleRejectCode.OutOfRange);
                if (!space.HasLineOfSight(destination, target.Position)) return Rejected(plan, BattleRejectCode.LineOfSightBlocked);
                plan.Hits.Add(new Damage { Target = target, Amount = PhysicalDamage(actor, target) }); recovery = rules.AttackRecovery;
            }
            else if (intent.Command == BattleCommandKind.Fireball)
            {
                var center = intent.GroundTarget.Value;
                if (!space.IsPointWalkable(center, 0)) return Rejected(plan, BattleRejectCode.UnwalkablePoint);
                if (destination.DistanceTo(center) > rules.FireballRange) return Rejected(plan, BattleRejectCode.OutOfRange);
                if (!space.HasLineOfSight(destination, center)) return Rejected(plan, BattleRejectCode.LineOfSightBlocked);
                plan.Hits = FireballHits(actor, center, space); epCost = rules.FireballEp;
                resolve = checked(_at + SpeedAdjusted(rules.FireballCast, actor.Definition.Speed)); recovery = rules.FireballRecovery;
            }
            else recovery = intent.Command == BattleCommandKind.Defend ? rules.DefendRecovery : rules.WaitRecovery;
            var nextReady = checked((resolve ?? _at) + SpeedAdjusted(checked(recovery + moveCost), actor.Definition.Speed));
            var previews = new List<BattleDamagePreview>();
            foreach (var hit in plan.Hits) previews.Add(new BattleDamagePreview(hit.Target.Definition.ActorId, hit.Amount, hit.Target.Hp, Math.Max(0, hit.Target.Hp - hit.Amount)));
            plan.Preview = new BattlePreview(BattleRejectCode.None, _revision, destination, path, length, moveCost, epCost, resolve, nextReady, previews);
            return plan;
        }

        private ActionPlan Rejected(ActionPlan plan, BattleRejectCode code)
        { plan.Preview = new BattlePreview(code, _revision); return plan; }

        private List<Damage> FireballHits(ActorState caster, BattlePoint center, IBattleSpace space)
        {
            var hits = new List<Damage>();
            foreach (var target in _actors)
                if (target.Alive && target.Definition.Team != caster.Definition.Team && center.DistanceTo(target.Position) <= _initial.Definition.Rules.FireballRadius && space.HasLineOfSight(center, target.Position))
                    hits.Add(new Damage { Target = target, Amount = MagicDamage(caster, target) });
            return hits;
        }

        private void ApplyDamage(ActorState source, List<Damage> hits, List<BattleEvent> events)
        {
            // Keep target order fixed and apply the full batch before deaths, invalidation and victory.
            foreach (var hit in hits)
            {
                var before = View(hit.Target); hit.Target.Hp = Math.Max(0, hit.Target.Hp - hit.Amount);
                events.Add(Event(BattleEventKind.DamageApplied, source.Definition.ActorId, hit.Target.Definition.ActorId, before, View(hit.Target), amount: hit.Amount));
            }
            foreach (var hit in hits)
            {
                var target = hit.Target;
                if (target.Alive) continue;
                var before = View(target);
                target.ReadyGeneration = checked(target.ReadyGeneration + 1); target.ReadyAt = null;
                if (target.Defending)
                {
                    var defenseBefore = View(target); target.Defending = false;
                    events.Add(Event(BattleEventKind.DefenseChanged, target.Definition.ActorId, before: defenseBefore, after: View(target)));
                }
                if (target.Cast != null)
                {
                    var castBefore = View(target); target.Cast = null;
                    events.Add(Event(BattleEventKind.CastCancelled, target.Definition.ActorId, before: castBefore, after: View(target), diagnostic: "施法者死亡，已扣EP不返还"));
                }
                events.Add(Event(BattleEventKind.ActorDied, target.Definition.ActorId, before: before, after: View(target)));
            }
        }

        private bool CheckVictory(List<BattleEvent> events)
        {
            var playerAlive = false; var enemyAlive = false;
            foreach (var actor in _actors) if (actor.Alive)
            { if (actor.Definition.Team == BattleTeam.Player) playerAlive = true; else enemyAlive = true; }
            if (playerAlive && enemyAlive) return false;
            var outcome = playerAlive ? BattleOutcome.Victory : BattleOutcome.Defeat;
            _phase = BattlePhase.Ended; _decisionActor = null; _decisionToken = null;
            _result = new BattleResult(outcome, _at, ActorViews());
            events.Add(Event(BattleEventKind.BattleEnded, outcome: outcome));
            return true;
        }

        private void ScheduleReady(ActorState actor, long at, long? actionId)
        {
            actor.ReadyGeneration = checked(actor.ReadyGeneration + 1); actor.ReadyAt = at;
            AddEntry(at, BattleTimelineKind.ActorReady, actor, actionId, actor.ReadyGeneration);
        }
        private void AddEntry(long at, BattleTimelineKind kind, ActorState actor, long? actionId, long generation)
        {
            _creationSequence = checked(_creationSequence + 1);
            _timeline.Add(new BattleTimelineItem(at, kind, actor.Definition.ActorId, _creationSequence, actionId, generation));
        }
        private bool IsValid(BattleTimelineItem entry)
        {
            if (!_byId.TryGetValue(entry.ActorId, out var actor) || !actor.Alive) return false;
            if (entry.Kind == BattleTimelineKind.ActorReady) return actor.ReadyGeneration == entry.ReadyGeneration && actor.ReadyAt == entry.At;
            if (entry.Kind == BattleTimelineKind.CastComplete) return actor.Cast != null && actor.Cast.ActionId == entry.ActionId && actor.Cast.ResolveAt == entry.At;
            return false;
        }
        private static int CompareEntries(BattleTimelineItem a, BattleTimelineItem b)
        {
            var comparison = a.At.CompareTo(b.At); if (comparison != 0) return comparison;
            comparison = KindPriority(a.Kind).CompareTo(KindPriority(b.Kind)); if (comparison != 0) return comparison;
            comparison = a.ActorId.CompareTo(b.ActorId); return comparison != 0 ? comparison : a.CreationSequence.CompareTo(b.CreationSequence);
        }
        private static int KindPriority(BattleTimelineKind kind)
        {
            switch (kind) { case BattleTimelineKind.CastComplete: return 0; case BattleTimelineKind.ActorReady: return 1; default: throw new InvalidOperationException("未知时间轴种类"); }
        }

        public BattleViewSnapshot ReadSnapshot()
        {
            var timeline = new List<BattleTimelineItem>();
            if (_phase != BattlePhase.Ended)
                foreach (var entry in _timeline) if (IsValid(entry)) timeline.Add(entry);
            timeline.Sort(CompareEntries);
            return new BattleViewSnapshot(_initial.Definition, _phase, _at, _revision, _decisionActor, _decisionToken,
                ActorViews(), timeline, _result, _fault, _actionId, _batchId, _eventSequence, _decisionSequence, _creationSequence);
        }
        private List<ActorViewSnapshot> ActorViews()
        { var result = new List<ActorViewSnapshot>(_actors.Count); foreach (var actor in _actors) result.Add(View(actor)); return result; }
        private ActorViewSnapshot View(ActorState actor) => new ActorViewSnapshot(actor.Definition, actor.Position, actor.Facing, actor.Hp, actor.Ep,
            actor.Defending, actor.Alive ? actor.ReadyAt : null, actor.Cast?.ActionId, actor.Cast?.ResolveAt, actor.Cast?.Center);
        private BattleStep CurrentStep(BattleEventBatch batch = null) => new BattleStep(ReadSnapshot(), batch);
        private BattleEventBatch Publish(long? actionId, List<BattleEvent> events)
        { _batchId = checked(_batchId + 1); return new BattleEventBatch(_batchId, actionId, _at, events); }
        private BattleEvent Event(BattleEventKind kind, int? actorId = null, int? target = null, ActorViewSnapshot before = null,
            ActorViewSnapshot after = null, IEnumerable<BattlePoint> path = null, int amount = 0, BattleCommandKind? command = null,
            BattlePoint? ground = null, BattleOutcome? outcome = null, long? decisionToken = null, string diagnostic = "")
        {
            _eventSequence = checked(_eventSequence + 1);
            return new BattleEvent(_eventSequence, kind, actorId, target, before, after, path, amount, command, ground, outcome, decisionToken, diagnostic);
        }
        internal BattleEventBatch ReportFault(string context, Exception exception = null)
        {
            if (_phase == BattlePhase.Faulted) return null;
            _fault = context + (exception == null ? "" : ": " + exception.GetType().Name + ": " + exception.Message);
            _phase = BattlePhase.Faulted; _decisionActor = null; _decisionToken = null;
            if (_revision < long.MaxValue) _revision++;
            // Counter exhaustion itself is diagnostic; never overflow again while reporting it.
            if (_eventSequence == long.MaxValue || _batchId == long.MaxValue) return null;
            return Publish(null, new List<BattleEvent> { Event(BattleEventKind.Faulted, diagnostic: _fault) });
        }

        public static long SpeedAdjusted(long baseCost, int speed)
        {
            if (baseCost < 0 || speed <= 0) throw new ArgumentOutOfRangeException();
            var scaled = checked(baseCost * BattleRuleConstants.SpeedReference);
            var quotient = scaled / speed;
            if (scaled % speed != 0) quotient = checked(quotient + 1);
            return Math.Max(1L, quotient);
        }
        public static double PathLength(IReadOnlyList<BattlePoint> path)
        {
            var length = 0.0;
            for (var index = 1; index < path.Count; index++) length += path[index - 1].DistanceTo(path[index]);
            if (double.IsNaN(length) || double.IsInfinity(length)) throw new OverflowException("路径长度溢出");
            return length;
        }
        private static long CheckedCeiling(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value >= (double)long.MaxValue || value < 0) throw new OverflowException("移动AT溢出");
            return checked((long)Math.Ceiling(value));
        }
        private int PhysicalDamage(ActorState source, ActorState target) =>
            WithDefense(Math.Max(1L, (long)source.Definition.Attack - target.Definition.Defense), target.Defending);
        private int MagicDamage(ActorState source, ActorState target)
        {
            var rules = _initial.Definition.Rules;
            // 保持先对魔攻倍率做整数除法，再加基础伤害、减魔防的既有取整顺序。
            var raw = checked((long)rules.FireballBaseDamage +
                checked((long)source.Definition.MagicAttack * rules.FireballMagicNumerator) / rules.FireballMagicDenominator);
            return WithDefense(Math.Max(1L, raw - target.Definition.MagicDefense), target.Defending);
        }
        private int WithDefense(long damage, bool defending)
        {
            var divisor = _initial.Definition.Rules.DefenseDamageDivisor;
            var adjusted = defending ? Math.Max(1L, checked(damage + divisor - 1) / divisor) : damage;
            return checked((int)adjusted);
        }
        private static bool IsOccupied(BattlePoint point, double radius, ActorState other) =>
            point.DistanceTo(other.Position) < radius + other.Definition.Radius - BattleRuleConstants.OccupancyToleranceMetres;
        private static BattlePoint Direction(BattlePoint start, BattlePoint end, BattlePoint previous)
        { var distance = start.DistanceTo(end); return distance == 0 ? previous : new BattlePoint((end.X - start.X) / distance, (end.Z - start.Z) / distance); }
    }
}
