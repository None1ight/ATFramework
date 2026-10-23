using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>不依赖空间服务的定义校验；Demo 准备和核心创建共用同一入口。</summary>
    public static class BattleDefinitionValidator
    {
        /// <summary>校验失败抛出带字段路径的准备异常；成功不会改写定义。</summary>
        public static void Validate(BattleDefinition definition, BattleEffectRegistry effects = null)
        {
            Check(definition != null, "Definition", "不能为空");
            Check(!string.IsNullOrWhiteSpace(definition.Version), "Definition.Version", "不能为空");
            var rules = definition.Rules;
            Check(rules != null, "Rules", "不能为空");
            ValidateAt(rules.InitialReadyBase, "Rules.InitialReadyBase");
            Check(FiniteNonnegative(rules.MovementAtPerMetre), "Rules.MovementAtPerMetre", "必须为有限非负数");
            Check(rules.DefenseDamageDivisor > 0, "Rules.DefenseDamageDivisor", "必须大于零");
            if (definition.UsesLegacyAbilityCatalog) BattleLegacyCompatibility.ValidateRules(rules);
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
                var movementAt = Math.Ceiling(actor.MovementBudget * rules.MovementAtPerMetre);
                Check(FiniteNonnegative(movementAt) && movementAt < (double)(long.MaxValue / BattleRuleConstants.SpeedReference),
                    path + ".MovementBudget", "与 Rules.MovementAtPerMetre 组合后的移动 AT 超出可折算区间");
                if (definition.UsesLegacyAbilityCatalog) BattleLegacyCompatibility.ValidateActor(actor, rules, movementAt, path);
                teams.Add(actor.Team);
            }
            Check(teams.Contains(BattleTeam.Player) && teams.Contains(BattleTeam.Enemy), "Actors", "必须包含双方角色");
            BattleContentValidator.Validate(definition, effects ?? new BattleEffectRegistry());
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

    /// <summary>纯同步战斗权威。每次玩法迁移在隔离副本完成，提交后才发布同修订状态和事实。</summary>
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
            internal readonly List<StatusState> Statuses = new List<StatusState>();
            internal bool Alive => Hp > 0;
            internal ActorState Copy()
            {
                var copy = new ActorState { Definition = Definition, Position = Position, Facing = Facing, Hp = Hp,
                    Ep = Ep, Defending = Defending, ReadyGeneration = ReadyGeneration, ReadyAt = ReadyAt,
                    Cast = Cast?.Copy() };
                foreach (var status in Statuses) copy.Statuses.Add(status.Copy());
                return copy;
            }
        }
        private sealed class PendingCast
        {
            internal long ActionId, ResolveAt;
            internal BattleAbilityDefinition Ability;
            internal int? TargetActorId;
            internal BattlePoint? GroundTarget;
            internal PendingCast Copy() => (PendingCast)MemberwiseClone();
        }
        private sealed class StatusState
        {
            internal long InstanceId, AppliedAt, ExpiresAt;
            internal long? NextTickAt;
            internal BattleStatusDefinition Definition;
            internal int SourceActorId, TargetActorId, Stacks, RemainingTicks;
            internal string AbilityId;
            internal StatusState Copy() => (StatusState)MemberwiseClone();
            internal BattleStatusSnapshot View() => new BattleStatusSnapshot(InstanceId, Definition.StatusId, SourceActorId,
                TargetActorId, Stacks, AppliedAt, NextTickAt, ExpiresAt, RemainingTicks);
        }
        private sealed class ActionPlan
        {
            internal ActorState Actor;
            internal BattleActionIntent Intent;
            internal BattleAbilityDefinition Ability;
            internal BattlePreview Preview;
            internal List<BattleEffectOutcome> Effects;
        }
        private readonly BattleInitialSnapshot _initial;
        private readonly IBattleSpace _space;
        private readonly BattleEffectRegistry _effects;
        private List<ActorState> _actors = new List<ActorState>();
        private Dictionary<int, ActorState> _byId = new Dictionary<int, ActorState>();
        private List<BattleTimelineItem> _timeline = new List<BattleTimelineItem>();
        private BattlePhase _phase;
        private long _at, _revision, _actionId, _batchId, _eventSequence, _decisionSequence, _creationSequence, _statusSequence;
        private int? _decisionActor;
        private long? _decisionToken;
        private BattleResult _result;
        private string _fault = "";
        private BattleEventBatch _initialBatch, _pendingFaultBatch;

        private BattleRuntime(BattleInitialSnapshot initial, IBattleSpace space, BattleEffectRegistry effects)
        { _initial = initial; _space = space; _effects = effects; _at = initial.At; _phase = BattlePhase.CanAdvance; }
        public BattleInitialSnapshot InitialSnapshot => _initial;
        internal IBattleSpace Space => _space;

        public static BattleRuntime Create(BattleInitialSnapshot initial, IBattleSpace space, BattleEffectRegistry effects = null)
        {
            effects = (effects ?? new BattleEffectRegistry()).Freeze();
            ValidateDefinition(initial, space, effects);
            var runtime = new BattleRuntime(initial, space, effects);
            try
            {
                foreach (var definition in initial.Definition.Actors)
                {
                    ActorInitialState source = null;
                    foreach (var candidate in initial.Actors) if (candidate.ActorId == definition.ActorId) { source = candidate; break; }
                    var actor = new ActorState { Definition = definition, Position = source.Position, Facing = source.Facing, Hp = source.Hp, Ep = source.Ep };
                    runtime._actors.Add(actor); runtime._byId.Add(definition.ActorId, actor);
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
                    runtime._revision = 1; runtime._initialBatch = runtime.Publish(null, events); return runtime;
                }
                foreach (var source in initial.Actors)
                {
                    var actor = runtime._byId[source.ActorId];
                    if (!actor.Alive) continue;
                    var ready = initial.Opening == BattleOpening.Preemptive && source.ActorId == initial.LeaderActorId ? initial.At :
                        source.ReadyAt ?? checked(initial.At + SpeedAdjusted(initial.Definition.Rules.InitialReadyBase, actor.Definition.Speed));
                    runtime.ScheduleReady(actor, ready, null);
                }
                return runtime;
            }
            catch (BattlePreparationException) { throw; }
            catch (Exception exception) { throw new BattlePreparationException("开战准备失败: " + exception.GetType().Name + ": " + exception.Message); }
        }

        private static void ValidateDefinition(BattleInitialSnapshot initial, IBattleSpace space, BattleEffectRegistry effects)
        {
            if (initial == null || initial.Definition == null || space == null) throw new BattlePreparationException("缺少初始快照、定义或空间服务");
            if (initial.At < 0 || !Enum.IsDefined(typeof(BattleOpening), initial.Opening)) throw new BattlePreparationException("非法开局时间或方式");
            BattleDefinitionValidator.Validate(initial.Definition, effects);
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
                foreach (var actor in initial.Definition.Actors)
                    if (actor.ActorId == initial.LeaderActorId && actor.Team != BattleTeam.Player) throw new BattlePreparationException("先制领队必须属于玩家");
        }

        public BattlePreview Evaluate(BattleActionIntent intent)
        {
            try { return BuildPlan(intent, _space).Preview; }
            catch (Exception exception)
            {
                _pendingFaultBatch = ReportFault("预览内部错误", exception);
                return new BattlePreview(BattleRejectCode.BattleFaulted, _revision, diagnostic: _fault);
            }
        }
        /// <summary>只消费 Evaluate 生成的故障事实，不推进时间轴；会话必须至多交付一次。</summary>
        public BattleStep TakeFaultStep()
        {
            if (_pendingFaultBatch == null) return null;
            var batch = _pendingFaultBatch; _pendingFaultBatch = null; return CurrentStep(batch);
        }
        // AI 使用同一个规划器及受限空间装饰器，不接触可写状态。
        internal BattlePreview EvaluateForPlanning(BattleActionIntent intent, IBattleSpace queries) => BuildPlan(intent, queries).Preview;
        public SubmitResult Submit(BattleActionIntent intent) => SubmitWithSpace(intent, _space);
        internal SubmitResult SubmitWithSpace(BattleActionIntent intent, IBattleSpace queries)
        {
            try
            {
                var staged = Fork();
                var plan = staged.BuildPlan(intent, queries);
                if (!plan.Preview.IsValid) return new SubmitResult(false, plan.Preview.RejectCode, plan.Preview, CurrentStep());
                var result = staged.CommitAction(plan);
                Adopt(staged);
                return result;
            }
            catch (Exception exception)
            {
                var batch = ReportFault("提交内部错误", exception);
                return new SubmitResult(false, BattleRejectCode.BattleFaulted,
                    new BattlePreview(BattleRejectCode.BattleFaulted, _revision, diagnostic: _fault), CurrentStep(batch));
            }
        }
        private SubmitResult CommitAction(ActionPlan plan)
        {
            var actionId = checked(_actionId + 1); _actionId = actionId;
            var actor = plan.Actor; var intent = plan.Intent; var ability = plan.Ability;
            var events = new List<BattleEvent>();
            _decisionActor = null; _decisionToken = null; _phase = BattlePhase.CanAdvance;
            if (actor.Position != plan.Preview.Destination)
            {
                var before = View(actor); var previous = actor.Position; actor.Position = plan.Preview.Destination;
                actor.Facing = Direction(previous, actor.Position, actor.Facing);
                events.Add(Event(new BattleMovedPayload(actor.Definition.ActorId, before, View(actor), plan.Preview.Path, ability.AbilityId)));
            }
            if (ability.EpCost != 0)
            {
                var before = View(actor); actor.Ep = checked(actor.Ep - ability.EpCost);
                events.Add(Event(new BattleResourceChangedPayload(actor.Definition.ActorId, before, View(actor), -ability.EpCost, ability.AbilityId)));
            }
            if (intent.TargetActorId.HasValue) actor.Facing = Direction(actor.Position, _byId[intent.TargetActorId.Value].Position, actor.Facing);
            else if (intent.GroundTarget.HasValue) actor.Facing = Direction(actor.Position, intent.GroundTarget.Value, actor.Facing);
            events.Add(Event(new BattleActionPayload(BattleEventKind.ActionStarted, actor.Definition.ActorId, ability.AbilityId,
                null, View(actor), intent.TargetActorId, intent.GroundTarget)));
            if (ability.Timing.IsDelayed)
            {
                var before = View(actor);
                actor.Cast = new PendingCast { ActionId = actionId, ResolveAt = plan.Preview.ResolveAt.Value, Ability = ability,
                    TargetActorId = intent.TargetActorId, GroundTarget = intent.GroundTarget };
                events.Add(Event(new BattleActionPayload(BattleEventKind.CastStarted, actor.Definition.ActorId, ability.AbilityId,
                    before, View(actor), intent.TargetActorId, intent.GroundTarget)));
                AddEntry(actor.Cast.ResolveAt, BattleTimelineKind.CastComplete, actor, actionId, 0);
            }
            else ApplyOutcomes(actor, ability.AbilityId, plan.Effects, events);
            if (!CheckVictory(events) && actor.Alive) ScheduleReady(actor, plan.Preview.NextReadyAt.Value, actionId);
            _revision = checked(_revision + 1);
            var batch = Publish(actionId, events);
            return new SubmitResult(true, BattleRejectCode.None, plan.Preview, CurrentStep(batch), actionId);
        }

        public BattleStep Advance()
        {
            if (_initialBatch != null) { var batch = _initialBatch; _initialBatch = null; return CurrentStep(batch); }
            if (_phase != BattlePhase.CanAdvance) return CurrentStep();
            try
            {
                var staged = Fork(); var result = staged.AdvanceCore(); Adopt(staged); return result;
            }
            catch (Exception exception) { return CurrentStep(ReportFault("推进内部错误", exception)); }
        }
        private BattleStep AdvanceCore()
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
            var actor = _byId[entry.ActorId]; var events = new List<BattleEvent>(); long? actionId = null;
            if (entry.Kind == BattleTimelineKind.ActorReady)
            {
                if (actor.Cast != null) throw new InvalidOperationException("角色仍吟唱时获得就绪权");
                if (actor.Defending)
                {
                    var before = View(actor); actor.Defending = false;
                    events.Add(Event(new BattleDefenseChangedPayload(entry.ActorId, before, View(actor))));
                }
                actor.ReadyAt = null; _decisionActor = entry.ActorId;
                _decisionSequence = checked(_decisionSequence + 1); _decisionToken = _decisionSequence; _phase = BattlePhase.AwaitDecision;
                events.Add(Event(new BattleDecisionOpenedPayload(entry.ActorId, View(actor), _decisionToken.Value)));
            }
            else if (entry.Kind == BattleTimelineKind.CastComplete)
            {
                var pending = actor.Cast; actionId = pending.ActionId;
                // 延迟行动保存能力及锁定输入；命中者和效果在落地时重新查询。
                var outcomes = ResolveAbility(actor, pending.Ability, actor.Position, pending.TargetActorId, pending.GroundTarget, _space, actor.Ep);
                var before = View(actor); actor.Cast = null;
                events.Add(Event(new BattleActionPayload(BattleEventKind.CastCompleted, entry.ActorId, pending.Ability.AbilityId,
                    before, View(actor), pending.TargetActorId, pending.GroundTarget)));
                ApplyOutcomes(actor, pending.Ability.AbilityId, outcomes, events); CheckVictory(events);
            }
            else if (entry.Kind == BattleTimelineKind.StatusTick)
            {
                AdvanceStatus(actor, FindStatus(actor, entry.StatusInstanceId.Value), events); CheckVictory(events);
            }
            else throw new InvalidOperationException("未知有效时间轴种类");
            _revision = checked(_revision + 1); return CurrentStep(Publish(actionId, events));
        }

        private ActionPlan BuildPlan(BattleActionIntent intent, IBattleSpace space)
        {
            var plan = new ActionPlan { Intent = intent, Effects = new List<BattleEffectOutcome>() };
            BattleRejectCode rejection;
            if (_phase == BattlePhase.Ended) rejection = BattleRejectCode.BattleEnded;
            else if (_phase == BattlePhase.Faulted) rejection = BattleRejectCode.BattleFaulted;
            else if (_phase != BattlePhase.AwaitDecision) rejection = BattleRejectCode.NotAwaitingDecision;
            else if (intent == null || !Enum.IsDefined(typeof(BattleCommandKind), intent.Command) || !BattleContentValidator.ValidId(intent.AbilityId)) rejection = BattleRejectCode.InvalidCommand;
            else if (intent.ActorId != _decisionActor) rejection = BattleRejectCode.WrongActor;
            else if (intent.DecisionToken != _decisionToken) rejection = BattleRejectCode.StaleDecisionToken;
            else rejection = BattleRejectCode.None;
            if (rejection != BattleRejectCode.None) return Rejected(plan, rejection);
            var actor = _byId[intent.ActorId]; plan.Actor = actor;
            if (!actor.Alive || actor.Cast != null) throw new InvalidOperationException("决策角色状态损坏");
            var destination = intent.Destination ?? actor.Position;
            if (!destination.IsFinite || (intent.GroundTarget.HasValue && !intent.GroundTarget.Value.IsFinite)) return Rejected(plan, BattleRejectCode.InvalidPoint);
            BattleAbilityDefinition ability = null;
            foreach (var candidate in _initial.Definition.Abilities) if (candidate.AbilityId == intent.AbilityId) { ability = candidate; break; }
            if (ability == null) return Rejected(plan, BattleRejectCode.SkillUnavailable);
            plan.Ability = ability; var targeting = ability.Targeting;
            if (targeting.Kind == BattleTargetKind.SingleActor)
            {
                if (intent.GroundTarget.HasValue) return Rejected(plan, BattleRejectCode.UnexpectedTarget);
                if (!intent.TargetActorId.HasValue || !_byId.TryGetValue(intent.TargetActorId.Value, out var target) || !target.Alive || !Matches(actor, target, targeting.Relations))
                    return Rejected(plan, BattleRejectCode.InvalidTarget);
            }
            else if (targeting.Kind == BattleTargetKind.GroundCircle)
            {
                if (intent.TargetActorId.HasValue) return Rejected(plan, BattleRejectCode.UnexpectedTarget);
                if (!intent.GroundTarget.HasValue) return Rejected(plan, BattleRejectCode.InvalidTarget);
            }
            else if (intent.TargetActorId.HasValue || intent.GroundTarget.HasValue) return Rejected(plan, BattleRejectCode.UnexpectedTarget);
            var granted = false; foreach (var id in actor.Definition.Abilities) if (id == ability.AbilityId) granted = true;
            if (!granted) return Rejected(plan, BattleRejectCode.SkillUnavailable);
            if (actor.Ep < ability.EpCost) return Rejected(plan, BattleRejectCode.InsufficientEp);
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
            if (targeting.Kind != BattleTargetKind.Self)
            {
                var point = intent.GroundTarget ?? (intent.TargetActorId == actor.Definition.ActorId ? destination : _byId[intent.TargetActorId.Value].Position);
                if (targeting.Kind == BattleTargetKind.GroundCircle && targeting.RequireWalkableGround && !space.IsPointWalkable(point, 0)) return Rejected(plan, BattleRejectCode.UnwalkablePoint);
                if (destination.DistanceTo(point) > targeting.RangeFor(actor.Definition)) return Rejected(plan, BattleRejectCode.OutOfRange);
                if (targeting.RequiresLineOfSight && !space.HasLineOfSight(destination, point)) return Rejected(plan, BattleRejectCode.LineOfSightBlocked);
            }
            var moveCost = CheckedCeiling(length * _initial.Definition.Rules.MovementAtPerMetre);
            long? resolve = ability.Timing.IsDelayed ? checked(_at + SpeedAdjusted(ability.Timing.CastAt, actor.Definition.Speed)) : (long?)null;
            var nextReady = checked((resolve ?? _at) + SpeedAdjusted(checked(ability.Timing.RecoveryAt + moveCost), actor.Definition.Speed));
            plan.Effects = ResolveAbility(actor, ability, destination, intent.TargetActorId, intent.GroundTarget, space, actor.Ep - ability.EpCost);
            var previews = DamagePreviews(plan.Effects);
            plan.Preview = new BattlePreview(BattleRejectCode.None, _revision, destination, path, length, moveCost,
                ability.EpCost, resolve, nextReady, previews, effects: plan.Effects);
            return plan;
        }
        private ActionPlan Rejected(ActionPlan plan, BattleRejectCode code)
        { plan.Preview = new BattlePreview(code, _revision); return plan; }
        private static bool Matches(ActorState source, ActorState target, BattleTargetRelation relations)
        {
            var relation = source == target ? BattleTargetRelation.Self : source.Definition.Team == target.Definition.Team ? BattleTargetRelation.Ally : BattleTargetRelation.Enemy;
            return (relations & relation) != 0;
        }
        private List<BattleEffectOutcome> ResolveAbility(ActorState source, BattleAbilityDefinition ability, BattlePoint sourcePosition,
            int? targetActorId, BattlePoint? ground, IBattleSpace space, int sourceEp)
        {
            var targets = new List<ActorState>(); var targeting = ability.Targeting;
            if (targeting.Kind == BattleTargetKind.Self) targets.Add(source);
            else if (targeting.Kind == BattleTargetKind.SingleActor)
            {
                if (targetActorId.HasValue && _byId.TryGetValue(targetActorId.Value, out var target) && target.Alive && Matches(source, target, targeting.Relations))
                {
                    var targetPosition = target == source ? sourcePosition : target.Position;
                    if (sourcePosition.DistanceTo(targetPosition) <= targeting.RangeFor(source.Definition) &&
                        (!targeting.RequiresLineOfSight || space.HasLineOfSight(sourcePosition, targetPosition))) targets.Add(target);
                }
            }
            else
            {
                foreach (var target in _actors)
                {
                    var position = target == source ? sourcePosition : target.Position;
                    if (target.Alive && Matches(source, target, targeting.Relations) && ground.Value.DistanceTo(position) <= targeting.Radius &&
                        (!targeting.RequiresLineOfSight || space.HasLineOfSight(ground.Value, position))) targets.Add(target);
                }
            }
            var outcomes = new List<BattleEffectOutcome>();
            var facing = Direction(source.Position, sourcePosition, source.Facing);
            if (targetActorId.HasValue)
            {
                var target = _byId[targetActorId.Value];
                facing = Direction(sourcePosition, target == source ? sourcePosition : target.Position, facing);
            }
            else if (ground.HasValue) facing = Direction(sourcePosition, ground.Value, facing);
            var sourceView = View(source, sourcePosition, sourceEp, facing);
            foreach (var target in targets)
            {
                var targetView = target == source ? sourceView : View(target);
                ResolveEffects(new BattleEffectContext(sourceView, targetView, _initial.Definition.Rules, ability.AbilityId, _at), ability.Effects, outcomes);
            }
            return outcomes;
        }
        private void ResolveEffects(BattleEffectContext context, IReadOnlyList<BattleEffectDefinition> effects, List<BattleEffectOutcome> outcomes)
        {
            foreach (var effect in effects)
            {
                var produced = _effects.Get(effect.EffectId).Resolve(context, effect);
                if (produced == null) throw new InvalidOperationException("效果处理器返回空集合: " + effect.EffectId);
                if (produced.Count > BattleContentValidator.MaxOutcomesPerStep - outcomes.Count) throw new InvalidOperationException("效果展开超过本步上限");
                foreach (var outcome in produced)
                {
                    if (outcomes.Count >= BattleContentValidator.MaxOutcomesPerStep) throw new InvalidOperationException("效果展开超过本步上限");
                    if (outcome == null || outcome.TargetActorId != context.Target.ActorId || !_byId.ContainsKey(outcome.TargetActorId))
                        throw new InvalidOperationException("效果必须指向经过目标规则选择的当前目标");
                    if (outcome is BattleDamageOutcome damage && damage.Amount < 0 || outcome is BattleHealOutcome heal && heal.Amount < 0)
                        throw new InvalidOperationException("效果数量必须非负");
                    if (!(outcome is BattleDamageOutcome) && !(outcome is BattleHealOutcome) && !(outcome is BattleDefenseOutcome) && !(outcome is BattleApplyStatusOutcome))
                        throw new InvalidOperationException("未知受控效果类型");
                    if (outcome is BattleApplyStatusOutcome status)
                    {
                        var definition = _initial.Definition.GetStatus(status.StatusId);
                        if (status.Stacks <= 0 || status.Stacks > definition.MaxStacks) throw new InvalidOperationException("状态层数超限");
                        if (context.Status != null) throw new InvalidOperationException("周期效果不能递归施加状态");
                        _ = checked(_at + checked(definition.IntervalAt * definition.TickCount));
                    }
                    outcomes.Add(outcome);
                }
            }
        }
        private List<BattleDamagePreview> DamagePreviews(List<BattleEffectOutcome> outcomes)
        {
            var previews = new List<BattleDamagePreview>(); var hp = new Dictionary<int, int>();
            foreach (var outcome in outcomes)
            {
                if (!hp.TryGetValue(outcome.TargetActorId, out var before)) before = _byId[outcome.TargetActorId].Hp;
                // 与受控提交一致：本批前序伤害致死后，后续伤害和治疗都不再作用于该目标。
                if (before <= 0) continue;
                if (outcome is BattleDamageOutcome damage)
                {
                    var after = Math.Max(0, before - damage.Amount);
                    previews.Add(new BattleDamagePreview(outcome.TargetActorId, damage.Amount, before, after)); hp[outcome.TargetActorId] = after;
                }
                else if (outcome is BattleHealOutcome heal && before > 0)
                    hp[outcome.TargetActorId] = (int)Math.Min(_byId[outcome.TargetActorId].Definition.MaxHp, (long)before + heal.Amount);
            }
            return previews;
        }

        /// <summary>所有玩法写入只在事务副本的受控提交器发生。整批效果先结束，再统一处理死亡和胜负。</summary>
        private void ApplyOutcomes(ActorState source, string abilityId, List<BattleEffectOutcome> outcomes, List<BattleEvent> events)
        {
            var aliveBefore = new HashSet<int>();
            foreach (var actor in _actors) if (actor.Alive) aliveBefore.Add(actor.Definition.ActorId);
            foreach (var outcome in outcomes)
            {
                var target = _byId[outcome.TargetActorId];
                if (!target.Alive) continue; // 本版不支持复活或死亡期间继续叠加效果。
                var before = View(target);
                if (outcome is BattleDamageOutcome damage)
                {
                    target.Hp = Math.Max(0, target.Hp - damage.Amount);
                    events.Add(Event(new BattleDamageAppliedPayload(source.Definition.ActorId, target.Definition.ActorId, before, View(target), damage.Amount, abilityId)));
                }
                else if (outcome is BattleHealOutcome heal)
                {
                    var actual = (int)Math.Min((long)target.Definition.MaxHp - target.Hp, heal.Amount); target.Hp += actual;
                    events.Add(Event(new BattleHealedPayload(source.Definition.ActorId, target.Definition.ActorId, before, View(target), actual, abilityId)));
                }
                else if (outcome is BattleDefenseOutcome defense)
                {
                    target.Defending = defense.Defending;
                    events.Add(Event(new BattleDefenseChangedPayload(target.Definition.ActorId, before, View(target), abilityId)));
                }
                else if (outcome is BattleApplyStatusOutcome status) ApplyStatus(source, target, status, abilityId, events);
            }
            foreach (var target in _actors)
            {
                if (target.Alive || !aliveBefore.Contains(target.Definition.ActorId)) continue;
                var before = View(target); target.ReadyGeneration = checked(target.ReadyGeneration + 1); target.ReadyAt = null;
                if (target.Defending)
                {
                    var defenseBefore = View(target); target.Defending = false;
                    events.Add(Event(new BattleDefenseChangedPayload(target.Definition.ActorId, defenseBefore, View(target))));
                }
                if (target.Cast != null)
                {
                    var castBefore = View(target); var pending = target.Cast; target.Cast = null;
                    events.Add(Event(new BattleActionPayload(BattleEventKind.CastCancelled, target.Definition.ActorId,
                        pending.Ability.AbilityId, castBefore, View(target), pending.TargetActorId, pending.GroundTarget, "施法者死亡，已扣EP不返还")));
                }
                foreach (var status in new List<StatusState>(target.Statuses)) RemoveStatus(target, status, events);
                events.Add(Event(new BattleActorDiedPayload(target.Definition.ActorId, before, View(target))));
            }
        }
        private void ApplyStatus(ActorState source, ActorState target, BattleApplyStatusOutcome outcome, string abilityId, List<BattleEvent> events)
        {
            if (target.Statuses.Count >= BattleContentValidator.MaxStatusesPerActor) throw new InvalidOperationException("角色状态实例超过上限");
            var definition = _initial.Definition.GetStatus(outcome.StatusId); var before = View(target);
            var state = new StatusState { InstanceId = checked(++_statusSequence), AppliedAt = _at, Definition = definition,
                SourceActorId = source.Definition.ActorId, TargetActorId = target.Definition.ActorId, Stacks = outcome.Stacks,
                RemainingTicks = definition.TickCount, NextTickAt = checked(_at + definition.IntervalAt),
                ExpiresAt = checked(_at + checked(definition.IntervalAt * definition.TickCount)), AbilityId = abilityId };
            target.Statuses.Add(state);
            AddEntry(state.NextTickAt.Value, BattleTimelineKind.StatusTick, target, null, 0, state.InstanceId);
            events.Add(Event(new BattleStatusChangedPayload(BattleEventKind.StatusApplied, state.View(), before, View(target), abilityId)));
        }
        private void AdvanceStatus(ActorState target, StatusState status, List<BattleEvent> events)
        {
            var source = _byId[status.SourceActorId]; var outcomes = new List<BattleEffectOutcome>();
            ResolveEffects(new BattleEffectContext(View(source), View(target), _initial.Definition.Rules, status.AbilityId, _at, status.View()), status.Definition.TickEffects, outcomes);
            var before = View(target); status.RemainingTicks--;
            status.NextTickAt = status.RemainingTicks > 0 ? checked(_at + status.Definition.IntervalAt) : (long?)null;
            events.Add(Event(new BattleStatusChangedPayload(BattleEventKind.StatusTicked, status.View(), before, View(target), status.AbilityId)));
            ApplyOutcomes(source, status.AbilityId, outcomes, events);
            if (!target.Alive || !target.Statuses.Contains(status)) return;
            if (status.RemainingTicks == 0) RemoveStatus(target, status, events);
            else AddEntry(status.NextTickAt.Value, BattleTimelineKind.StatusTick, target, null, 0, status.InstanceId);
        }
        private void RemoveStatus(ActorState target, StatusState status, List<BattleEvent> events)
        {
            var before = View(target); var snapshot = status.View(); target.Statuses.Remove(status);
            events.Add(Event(new BattleStatusChangedPayload(BattleEventKind.StatusExpired, snapshot, before, View(target), status.AbilityId)));
        }
        private static StatusState FindStatus(ActorState actor, long instanceId)
        { foreach (var status in actor.Statuses) if (status.InstanceId == instanceId) return status; return null; }

        private bool CheckVictory(List<BattleEvent> events)
        {
            var playerAlive = false; var enemyAlive = false;
            foreach (var actor in _actors) if (actor.Alive)
            { if (actor.Definition.Team == BattleTeam.Player) playerAlive = true; else enemyAlive = true; }
            if (playerAlive && enemyAlive) return false;
            var outcome = playerAlive ? BattleOutcome.Victory : BattleOutcome.Defeat;
            _phase = BattlePhase.Ended; _decisionActor = null; _decisionToken = null;
            _result = new BattleResult(outcome, _at, ActorViews()); events.Add(Event(new BattleEndedPayload(outcome))); return true;
        }
        private void ScheduleReady(ActorState actor, long at, long? actionId)
        {
            actor.ReadyGeneration = checked(actor.ReadyGeneration + 1); actor.ReadyAt = at;
            AddEntry(at, BattleTimelineKind.ActorReady, actor, actionId, actor.ReadyGeneration);
        }
        private void AddEntry(long at, BattleTimelineKind kind, ActorState actor, long? actionId, long generation, long? statusInstanceId = null)
        {
            _creationSequence = checked(_creationSequence + 1);
            _timeline.Add(new BattleTimelineItem(at, kind, actor.Definition.ActorId, _creationSequence, actionId, generation, statusInstanceId));
        }
        private bool IsValid(BattleTimelineItem entry)
        {
            if (!_byId.TryGetValue(entry.ActorId, out var actor) || !actor.Alive) return false;
            if (entry.Kind == BattleTimelineKind.ActorReady) return actor.ReadyGeneration == entry.ReadyGeneration && actor.ReadyAt == entry.At;
            if (entry.Kind == BattleTimelineKind.CastComplete) return actor.Cast != null && actor.Cast.ActionId == entry.ActionId && actor.Cast.ResolveAt == entry.At;
            if (entry.Kind == BattleTimelineKind.StatusTick && entry.StatusInstanceId.HasValue)
            {
                var status = FindStatus(actor, entry.StatusInstanceId.Value);
                return status != null && status.RemainingTicks > 0 && status.NextTickAt == entry.At;
            }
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
            switch (kind) { case BattleTimelineKind.CastComplete: return 0; case BattleTimelineKind.StatusTick: return 1;
                case BattleTimelineKind.ActorReady: return 2; default: throw new InvalidOperationException("未知时间轴种类"); }
        }
        private BattleRuntime Fork()
        {
            var staged = new BattleRuntime(_initial, _space, _effects);
            staged.AdoptScalars(this); staged._timeline = new List<BattleTimelineItem>(_timeline);
            foreach (var actor in _actors) { var copy = actor.Copy(); staged._actors.Add(copy); staged._byId.Add(copy.Definition.ActorId, copy); }
            return staged;
        }
        private void Adopt(BattleRuntime staged)
        { AdoptScalars(staged); _actors = staged._actors; _byId = staged._byId; _timeline = staged._timeline; }
        private void AdoptScalars(BattleRuntime source)
        {
            _phase = source._phase; _at = source._at; _revision = source._revision; _actionId = source._actionId;
            _batchId = source._batchId; _eventSequence = source._eventSequence; _decisionSequence = source._decisionSequence;
            _creationSequence = source._creationSequence; _statusSequence = source._statusSequence;
            _decisionActor = source._decisionActor; _decisionToken = source._decisionToken; _result = source._result;
            _fault = source._fault; _initialBatch = source._initialBatch; _pendingFaultBatch = source._pendingFaultBatch;
        }
        public BattleViewSnapshot ReadSnapshot()
        {
            var timeline = new List<BattleTimelineItem>();
            if (_phase != BattlePhase.Ended) foreach (var entry in _timeline) if (IsValid(entry)) timeline.Add(entry);
            timeline.Sort(CompareEntries);
            return new BattleViewSnapshot(_initial.Definition, _phase, _at, _revision, _decisionActor, _decisionToken,
                ActorViews(), timeline, _result, _fault, _actionId, _batchId, _eventSequence, _decisionSequence, _creationSequence);
        }
        private List<ActorViewSnapshot> ActorViews()
        { var result = new List<ActorViewSnapshot>(_actors.Count); foreach (var actor in _actors) result.Add(View(actor)); return result; }
        private ActorViewSnapshot View(ActorState actor, BattlePoint? position = null, int? ep = null, BattlePoint? facing = null)
        {
            var statuses = new List<BattleStatusSnapshot>(); foreach (var status in actor.Statuses) statuses.Add(status.View());
            return new ActorViewSnapshot(actor.Definition, position ?? actor.Position, facing ?? actor.Facing, actor.Hp, ep ?? actor.Ep,
                actor.Defending, actor.Alive ? actor.ReadyAt : null, actor.Cast?.ActionId, actor.Cast?.ResolveAt,
                actor.Cast?.GroundTarget, actor.Cast?.Ability.AbilityId, statuses);
        }
        private BattleStep CurrentStep(BattleEventBatch batch = null) => new BattleStep(ReadSnapshot(), batch);
        private BattleEventBatch Publish(long? actionId, List<BattleEvent> events)
        { _batchId = checked(_batchId + 1); return new BattleEventBatch(_batchId, actionId, _at, events); }
        private BattleEvent Event(BattleEventPayload payload)
        { _eventSequence = checked(_eventSequence + 1); return new BattleEvent(_eventSequence, payload); }
        internal BattleEventBatch ReportFault(string context, Exception exception = null)
        {
            if (_phase == BattlePhase.Faulted) return null;
            _fault = context + (exception == null ? "" : ": " + exception.GetType().Name + ": " + exception.Message);
            _phase = BattlePhase.Faulted; _decisionActor = null; _decisionToken = null;
            if (_revision < long.MaxValue) _revision++;
            if (_eventSequence == long.MaxValue || _batchId == long.MaxValue) return null;
            return Publish(null, new List<BattleEvent> { Event(new BattleFaultedPayload(_fault)) });
        }
        public static long SpeedAdjusted(long baseCost, int speed)
        {
            if (baseCost < 0 || speed <= 0) throw new ArgumentOutOfRangeException();
            var scaled = checked(baseCost * BattleRuleConstants.SpeedReference); var quotient = scaled / speed;
            if (scaled % speed != 0) quotient = checked(quotient + 1); return Math.Max(1L, quotient);
        }
        public static double PathLength(IReadOnlyList<BattlePoint> path)
        {
            var length = 0.0; for (var index = 1; index < path.Count; index++) length += path[index - 1].DistanceTo(path[index]);
            if (double.IsNaN(length) || double.IsInfinity(length)) throw new OverflowException("路径长度溢出"); return length;
        }
        private static long CheckedCeiling(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value >= (double)long.MaxValue || value < 0) throw new OverflowException("移动AT溢出");
            return checked((long)Math.Ceiling(value));
        }
        private static bool IsOccupied(BattlePoint point, double radius, ActorState other) =>
            point.DistanceTo(other.Position) < radius + other.Definition.Radius - BattleRuleConstants.OccupancyToleranceMetres;
        private static BattlePoint Direction(BattlePoint start, BattlePoint end, BattlePoint previous)
        { var distance = start.DistanceTo(end); return distance == 0 ? previous : new BattlePoint((end.X - start.X) / distance, (end.Z - start.Z) / distance); }
    }
}
