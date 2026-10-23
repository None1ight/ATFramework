using System;
using System.Collections.Generic;
using ATFramework.Battle;

namespace ATFramework.Application
{
    public sealed class BattleCatalogPlannerOptions
    {
        public int MaxEvaluations { get; }
        public double TimeoutMilliseconds { get; }
        public BattleCatalogPlannerOptions(int maxEvaluations = 128, double timeoutMilliseconds = 100)
        {
            if (maxEvaluations < 1 || maxEvaluations > 512 || double.IsNaN(timeoutMilliseconds) ||
                double.IsInfinity(timeoutMilliseconds) || timeoutMilliseconds <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxEvaluations), "候选校验须在1～512次，时间须为正有限毫秒");
            MaxEvaluations = maxEvaluations; TimeoutMilliseconds = timeoutMilliseconds;
        }
    }

    public sealed class BattleAbilityCandidate
    {
        public BattleViewSnapshot Snapshot { get; }
        public ActorViewSnapshot Actor { get; }
        public BattleAbilityDefinition Ability { get; }
        public BattleActionIntent Intent { get; }
        public BattlePreview Preview { get; }
        internal BattleAbilityCandidate(BattleViewSnapshot snapshot, ActorViewSnapshot actor,
            BattleAbilityDefinition ability, BattleActionIntent intent, BattlePreview preview)
        { Snapshot = snapshot; Actor = actor; Ability = ability; Intent = intent; Preview = preview; }

        public IEnumerable<ActorViewSnapshot> Targets()
        {
            foreach (var target in Snapshot.Actors)
            {
                if (!target.IsAlive || !Allows(Actor, target, Ability.Targeting.Relations)) continue;
                if (Ability.Targeting.Kind == BattleTargetKind.Self && target.ActorId != Actor.ActorId) continue;
                if (Ability.Targeting.Kind == BattleTargetKind.SingleActor && target.ActorId != Intent.TargetActorId) continue;
                if (Ability.Targeting.Kind == BattleTargetKind.GroundCircle &&
                    (!Intent.GroundTarget.HasValue || target.Position.DistanceTo(Intent.GroundTarget.Value) > Ability.Targeting.Radius)) continue;
                yield return target;
            }
        }

        internal static bool Allows(ActorViewSnapshot source, ActorViewSnapshot target, BattleTargetRelation relations)
        {
            var relation = source.ActorId == target.ActorId ? BattleTargetRelation.Self :
                source.Team == target.Team ? BattleTargetRelation.Ally : BattleTargetRelation.Enemy;
            return (relations & relation) != 0;
        }
    }

    /// <summary>可替换的决策评分；新效果可以在调用方注入自己的规则，无需修改会话或候选生成器。</summary>
    public interface IBattleAbilityScorer
    {
        double Score(BattleAbilityCandidate candidate);
    }

    /// <summary>优先消费核心预览的受控效果；复杂周期效果可替换评分，能力 ID 不参与玩法推断。</summary>
    public sealed class DefaultBattleAbilityScorer : IBattleAbilityScorer
    {
        public double Score(BattleAbilityCandidate candidate)
        {
            double score = 0;
            foreach (var outcome in candidate.Preview.PredictedEffects)
            {
                var target = candidate.Snapshot.GetActor(outcome.TargetActorId);
                var friendly = target.Team == candidate.Actor.Team;
                if (outcome is BattleDamageOutcome damage)
                    score += (friendly ? -1 : 1) * (double)Math.Min(target.Hp, damage.Amount);
                else if (outcome is BattleHealOutcome heal)
                    score += (friendly ? 1 : -1) * (double)Math.Min(target.Definition.MaxHp - target.Hp, heal.Amount);
                else if (outcome is BattleDefenseOutcome defense)
                    score += friendly && defense.Defending && !target.IsDefending ? 1 : 0;
                else if (outcome is BattleApplyStatusOutcome status)
                    score += ScoreStatus(candidate, target, status);
            }
            return score;
        }

        private static double ScoreStatus(BattleAbilityCandidate candidate, ActorViewSnapshot target, BattleApplyStatusOutcome applied)
        {
            foreach (var active in target.Statuses)
                if (active.StatusId == applied.StatusId) return 0;
            var status = candidate.Snapshot.Definition.GetStatus(applied.StatusId);
            var friendly = target.Team == candidate.Actor.Team;
            double score = 0;
            // 第一版只估计声明了直接数值的周期伤害/治疗；不复制核心物理和魔法公式。
            foreach (var tick in status.TickEffects)
            {
                var total = (double)tick.Amount * status.TickCount * applied.Stacks;
                if (tick.EffectId == BattleEffectIds.DirectDamage) score += (friendly ? -1 : 1) * Math.Min(target.Hp, total);
                else if (tick.EffectId == BattleEffectIds.Heal) score += (friendly ? 1 : -1) * Math.Min(target.Definition.MaxHp - target.Hp, total);
            }
            return score;
        }
    }

    /// <summary>
    /// 从角色持有的冻结能力目录生成目标并统一 Evaluate。旧四指令角色沿用原策略；
    /// 有扩展能力时按效果评分，最终意图仍经 Submit 校验。空间校验和时长均有明确次数上限。
    /// </summary>
    public sealed class CatalogBattleDecisionPlanner : IBattleDecisionPlanner
    {
        private const double RangeInsetMetres = 0.01;
        private readonly IBattleAbilityScorer scorer;
        private readonly BattleCatalogPlannerOptions options;
        private readonly IBattleDecisionPlanner fallback;
        public CatalogBattleDecisionPlanner(IBattleAbilityScorer scorer = null, BattleCatalogPlannerOptions options = null,
            IBattleDecisionPlanner fallback = null)
        { this.scorer = scorer ?? new DefaultBattleAbilityScorer(); this.options = options ?? new BattleCatalogPlannerOptions(); this.fallback = fallback ?? new DefaultBattleDecisionPlanner(); }

        public BattleAiPlan Plan(IBattleDecisionContext context, IBattlePlanningClock clock)
        {
            if (context == null || clock == null) throw new ArgumentNullException(context == null ? nameof(context) : nameof(clock));
            var snapshot = context.Snapshot;
            if (snapshot.Phase != BattlePhase.AwaitDecision || !snapshot.DecisionActorId.HasValue || !snapshot.DecisionToken.HasValue)
                throw new InvalidOperationException("目录策略需要当前决策");
            var actor = snapshot.GetActor(snapshot.DecisionActorId.Value);
            var abilities = new List<string>(actor.Definition.Abilities);
            abilities.Sort(StringComparer.Ordinal);
            var extended = abilities.Exists(id => id != BattleAbilityIds.Attack && id != BattleAbilityIds.Defend &&
                id != BattleAbilityIds.Wait && id != BattleAbilityIds.Fireball);
            var legacyCompatible = CanUseLegacyFallback(snapshot, actor);
            if (!extended && legacyCompatible) return fallback.Plan(context, clock);
            var started = clock.ElapsedMilliseconds;
            if (!Finite(started)) throw new InvalidOperationException("规划时钟须为有限值");
            var evaluated = 0; double elapsed = 0; var exhausted = false;
            BattleAbilityCandidate best = null; double bestScore = double.NegativeInfinity;
            BattleAbilityCandidate activeBest = null; double activeScore = double.NegativeInfinity;
            foreach (var id in abilities)
            {
                var ability = snapshot.Definition.GetAbility(id);
                if (ability.EpCost > actor.Ep) continue;
                foreach (var intent in Generate(snapshot, actor, ability))
                {
                    var now = clock.ElapsedMilliseconds;
                    if (!Finite(now) || now < started) throw new InvalidOperationException("规划时钟须单调递增");
                    elapsed = now - started;
                    if (evaluated >= options.MaxEvaluations || elapsed >= options.TimeoutMilliseconds) { exhausted = true; break; }
                    evaluated++;
                    var preview = context.Evaluate(intent);
                    now = clock.ElapsedMilliseconds;
                    if (!Finite(now) || now < started + elapsed) throw new InvalidOperationException("规划时钟须单调递增");
                    elapsed = now - started;
                    exhausted = elapsed >= options.TimeoutMilliseconds;
                    if (preview.RejectCode == BattleRejectCode.BattleFaulted)
                        return new BattleAiPlan(null, false, preview.Message, evaluated, 0, elapsed);
                    if (!preview.IsValid) { if (exhausted) break; continue; }
                    var candidate = new BattleAbilityCandidate(snapshot, actor, ability, intent, preview);
                    var score = scorer.Score(candidate);
                    if (!Finite(score)) throw new InvalidOperationException("策略评分须为有限值");
                    if (score > bestScore || (best != null && score == bestScore && preview.MovementAtCost < best.Preview.MovementAtCost))
                    { best = candidate; bestScore = score; }
                    if (score > 0 && HasActiveBenefit(candidate) && (score > activeScore ||
                        (activeBest != null && score == activeScore && preview.MovementAtCost < activeBest.Preview.MovementAtCost)))
                    { activeBest = candidate; activeScore = score; }
                    if (exhausted) break;
                }
                if (exhausted) break;
            }
            // 防御/待机是保底，不应挡住旧接近策略：没有主动收益时，仍要缩短与敌人的距离。
            if (activeBest != null) best = activeBest;
            if (best != null && (activeBest != null || !legacyCompatible || exhausted))
                return new BattleAiPlan(best.Intent, false, "能力目录选择 " + best.Ability.AbilityId + (exhausted ? "；候选预算已用尽" : "") + "；空间查询数未计", evaluated, 0, elapsed);
            if (exhausted)
                return legacyCompatible ? new BattleAiPlan(BattleActionIntent.UseAbility(actor.ActorId, snapshot.DecisionToken.Value, BattleAbilityIds.Wait),
                    true, "能力目录预算已用尽，回退待机一次；空间查询数未计", evaluated, 0, elapsed) :
                    new BattleAiPlan(null, false, "NoLegalAction: 能力目录预算内没有合法候选", evaluated, 0, elapsed);
            if (!legacyCompatible)
                return new BattleAiPlan(null, false, "NoLegalAction: 持有能力没有合法目标或资源不足", evaluated, 0, elapsed);
            // 目录没有正收益候选时沿用既有移动/防御/应急待机路径。
            return fallback.Plan(context, clock);
        }

        private static bool HasActiveBenefit(BattleAbilityCandidate candidate)
        {
            foreach (var outcome in candidate.Preview.PredictedEffects)
            {
                var target = candidate.Snapshot.GetActor(outcome.TargetActorId);
                if (outcome is BattleDamageOutcome damage && damage.Amount > 0 && target.Hp > 0 && target.Team != candidate.Actor.Team) return true;
                if (outcome is BattleHealOutcome heal && heal.Amount > 0 && target.Hp < target.Definition.MaxHp && target.Team == candidate.Actor.Team) return true;
                if (outcome is BattleApplyStatusOutcome status)
                {
                    var present = false;
                    foreach (var active in target.Statuses) if (active.StatusId == status.StatusId) { present = true; break; }
                    if (!present) return true;
                }
            }
            return false;
        }

        internal static bool CanUseLegacyFallback(BattleViewSnapshot snapshot, ActorViewSnapshot actor)
        {
            var granted = new HashSet<string>(actor.Definition.Abilities, StringComparer.Ordinal);
            if (!granted.Contains(BattleAbilityIds.Attack) || !granted.Contains(BattleAbilityIds.Defend) || !granted.Contains(BattleAbilityIds.Wait)) return false;
            var wait = snapshot.Definition.GetAbility(BattleAbilityIds.Wait);
            var defend = snapshot.Definition.GetAbility(BattleAbilityIds.Defend);
            var attack = snapshot.Definition.GetAbility(BattleAbilityIds.Attack);
            return wait.EpCost == 0 && !wait.Timing.IsDelayed && wait.Effects.Count == 0 &&
                wait.Targeting.Kind == BattleTargetKind.Self && (wait.Targeting.Relations & BattleTargetRelation.Self) != 0 &&
                defend.Targeting.Kind == BattleTargetKind.Self && attack.Targeting.Kind == BattleTargetKind.SingleActor &&
                (attack.Targeting.Relations & BattleTargetRelation.Enemy) != 0;
        }

        private static IEnumerable<BattleActionIntent> Generate(BattleViewSnapshot snapshot, ActorViewSnapshot actor, BattleAbilityDefinition ability)
        {
            var token = snapshot.DecisionToken.Value;
            if (ability.Targeting.Kind == BattleTargetKind.Self)
            {
                yield return BattleActionIntent.UseAbility(actor.ActorId, token, ability.AbilityId);
                yield break;
            }
            var targets = new List<ActorViewSnapshot>();
            foreach (var target in snapshot.Actors)
                if (target.IsAlive && BattleAbilityCandidate.Allows(actor, target, ability.Targeting.Relations)) targets.Add(target);
            targets.Sort((left, right) => left.ActorId.CompareTo(right.ActorId));
            foreach (var target in targets)
            {
                var single = ability.Targeting.Kind == BattleTargetKind.SingleActor;
                yield return BattleActionIntent.UseAbility(actor.ActorId, token, ability.AbilityId,
                    targetActorId: single ? target.ActorId : (int?)null, groundTarget: single ? (BattlePoint?)null : target.Position);
                var distance = actor.Position.DistanceTo(target.Position);
                var travel = Math.Min(actor.Definition.MovementBudget, Math.Max(0, distance - Math.Max(0, ability.Targeting.RangeFor(actor.Definition) - RangeInsetMetres)));
                if (travel <= 0 || distance <= 0) continue;
                var destination = new BattlePoint(actor.Position.X + (target.Position.X - actor.Position.X) * travel / distance,
                    actor.Position.Z + (target.Position.Z - actor.Position.Z) * travel / distance);
                yield return BattleActionIntent.UseAbility(actor.ActorId, token, ability.AbilityId, destination,
                    single ? target.ActorId : (int?)null, single ? (BattlePoint?)null : target.Position);
            }
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
