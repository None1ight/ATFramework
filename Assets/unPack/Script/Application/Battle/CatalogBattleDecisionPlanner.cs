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

    /// <summary>保存一次只读能力试算的输入与结果，并提取成功 Buff 的实际净变化供策略判断。</summary>
    public sealed class BattleAbilityCandidate
    {
        public BattleViewSnapshot Snapshot { get; }
        public ActorViewSnapshot Actor { get; }
        public BattleAbilityDefinition Ability { get; }
        public BattleActionIntent Intent { get; }
        public BattlePreview Preview { get; }

        /// <summary>成功施加 Buff 后，完整候选是否留下实际实例、层、持续、周期或来源数值变化。</summary>
        internal bool HasBuffChange { get; }

        /// <summary>完整候选的 Buff 估值；有效属性每个变化方向各计一分，友方新增贡献或次数增长计一分。</summary>
        internal double BuffScore { get; }

        /// <summary>冻结本次决策的输入引用，并只从成功的完整执行结果计算 Buff 变化。</summary>
        internal BattleAbilityCandidate(BattleViewSnapshot snapshot, ActorViewSnapshot actor,
            BattleAbilityDefinition ability, BattleActionIntent intent, BattlePreview preview)
        {
            Snapshot = snapshot;
            Actor = actor;
            Ability = ability;
            Intent = intent;
            Preview = preview;
            BuffScore = BattleBuffCandidateBenefit.Score(this, out var hasBuffChange);
            HasBuffChange = hasBuffChange;
        }

        public IEnumerable<ActorViewSnapshot> Targets()
        {
            foreach (var target in Snapshot.Actors)
            {
                if (!target.IsAlive || !Ability.Targeting.AllowsTarget(Actor.Definition, target.Definition)) continue;
                if (Ability.Targeting.Kind == BattleTargetKind.Self && target.ActorId != Actor.ActorId) continue;
                if (Ability.Targeting.Kind == BattleTargetKind.SingleActor && target.ActorId != Intent.TargetActorId) continue;
                if (Ability.Targeting.Kind == BattleTargetKind.GroundCircle &&
                    (!Intent.GroundTarget.HasValue || target.Position.DistanceTo(Intent.GroundTarget.Value) > Ability.Targeting.Radius)) continue;
                yield return target;
            }
        }

    }

    /// <summary>
    /// 从完整候选的成功 Buff 事实及结束快照提取净变化，不把请求层数或排程代数当作收益。
    /// 只保存局部比较数据；延迟能力使用明确可用的条件落地估计，不承诺未来一定生效。
    /// </summary>
    internal static class BattleBuffCandidateBenefit
    {
        /// <summary>
        /// 每个目标只计一次最终净变化，避免叠层、反应或替换事实重复得分。
        /// 不同属性单位不相加；按属性增减方向估值，友方新增贡献或次数增长给基础分，纯续期交给自定义策略。
        /// </summary>
        internal static double Score(BattleAbilityCandidate candidate, out bool hasChange)
        {
            hasChange = false;
            var resolved = candidate.Ability.Timing.IsDelayed
                ? candidate.Preview.ConditionalEstimate
                : candidate.Preview.Candidate;
            if (resolved == null || !resolved.IsAvailable || resolved.CombatFacts.Count == 0)
            {
                return 0;
            }

            var visitedTargets = new HashSet<int>();
            double score = 0;
            foreach (var fact in resolved.CombatFacts)
            {
                if (fact.Kind != BattleCombatFactKind.BuffApplied || !visitedTargets.Add(fact.TargetActorId))
                {
                    continue;
                }

                var before = candidate.Snapshot.GetActor(fact.TargetActorId);
                var after = resolved.Snapshot.GetActor(fact.TargetActorId);
                if (!after.IsAlive || SameBuffs(before.Buffs, after.Buffs, candidate.Snapshot.Definition.Features.Buffs))
                {
                    continue;
                }

                hasChange = true;
                var attributeScore = CompareAttributes(before.Attributes, after.Attributes, out var attributesChanged);
                if (!attributesChanged && HasGrowth(before.Buffs, after.Buffs))
                {
                    attributeScore = 1;
                }
                score += before.Team == candidate.Actor.Team ? attributeScore : -attributeScore;
            }
            return score;
        }

        /// <summary>比较实际有效值的方向，避免整数溢出以及把 BP、米与资源上限直接相加。</summary>
        private static int CompareAttributes(BattleAttributeValues before, BattleAttributeValues after, out bool changed)
        {
            changed = false;
            var score = 0;
            for (var attribute = BattleAttributeId.MaxHp; attribute <= BattleAttributeId.CritMultiplier; attribute++)
            {
                var direction = after[attribute].CompareTo(before[attribute]);
                changed |= direction != 0;
                score += direction;
            }
            var movementDirection = after.MovementBudget.CompareTo(before.MovementBudget);
            var rangeDirection = after.AttackRange.CompareTo(before.AttackRange);
            changed |= movementDirection != 0 || rangeDirection != 0;
            return score + movementDirection + rangeDirection;
        }

        /// <summary>将实例看作语义状态的多重集合；等值 Replace 即使改变顺序与实例标识也保持相等。</summary>
        private static bool SameBuffs(
            IReadOnlyList<BattleBuffSnapshot> before,
            IReadOnlyList<BattleBuffSnapshot> after,
            BattleBuffCatalog catalog)
        {
            if (before.Count != after.Count)
            {
                return false;
            }
            if (before.Count == 0)
            {
                return true;
            }

            var matched = new bool[before.Count];
            foreach (var current in after)
            {
                var found = false;
                for (var index = 0; index < before.Count; index++)
                {
                    if (!matched[index] && SameBuff(before[index], current, catalog.Get(current.BuffId)))
                    {
                        matched[index] = true;
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>忽略实例号、到期代数及捕获修订；只有快照周期效果读取层来源值，其他 Buff 不因此刷分。</summary>
        private static bool SameBuff(
            BattleBuffSnapshot before,
            BattleBuffSnapshot after,
            BattleBuffDefinition definition)
        {
            if (!SameSource(before, after) || before.SourceActorId != after.SourceActorId
                || before.ExpiresAt != after.ExpiresAt || before.NextTickAt != after.NextTickAt
                || before.RemainingSignalDuration != after.RemainingSignalDuration
                || before.RemainingTicks != after.RemainingTicks || before.RemainingUses != after.RemainingUses
                || before.Layers.Count != after.Layers.Count)
            {
                return false;
            }

            if (definition.SourceRead != BattleBuffSourceRead.SnapshotOnApply || definition.TickEffects.Count == 0)
            {
                return true;
            }

            for (var index = 0; index < before.Layers.Count; index++)
            {
                CompareAttributes(before.Layers[index].SourceAttributes, after.Layers[index].SourceAttributes,
                    out var attributesChanged);
                if (attributesChanged)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>识别实际新增实例、追加层或恢复次数；纯时长刷新不获得默认分，避免满层 Buff 反复抢占行动。</summary>
        private static bool HasGrowth(IReadOnlyList<BattleBuffSnapshot> before, IReadOnlyList<BattleBuffSnapshot> after)
        {
            if (after.Count > before.Count)
            {
                return true;
            }

            foreach (var current in after)
            {
                BattleBuffSnapshot previous = null;
                foreach (var existing in before)
                {
                    if (existing.InstanceId == current.InstanceId)
                    {
                        previous = existing;
                        break;
                    }
                    if (previous == null && SameSource(existing, current))
                    {
                        previous = existing;
                    }
                }
                if (previous == null || current.Layers.Count > previous.Layers.Count
                    || current.RemainingTicks > previous.RemainingTicks
                    || (previous.RemainingUses >= 0
                        && (current.RemainingUses < 0 || current.RemainingUses > previous.RemainingUses)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>使用定义与结构化来源的稳定键识别同类贡献，不依赖 Replace 分配的新实例号。</summary>
        private static bool SameSource(BattleBuffSnapshot before, BattleBuffSnapshot after)
        {
            return string.Equals(before.BuffId, after.BuffId, StringComparison.Ordinal)
                && before.Source.Equals(after.Source);
        }
    }

    /// <summary>可替换的决策评分；新效果可以在调用方注入自己的规则，无需修改会话或候选生成器。</summary>
    public interface IBattleAbilityScorer
    {
        double Score(BattleAbilityCandidate candidate);
    }

    /// <summary>消费核心效果投影及成功 Buff 的完整候选净变化；复杂周期与策略价值仍可替换评分。</summary>
    public sealed class DefaultBattleAbilityScorer : IBattleAbilityScorer
    {
        /// <summary>合并原有伤害、治疗、状态评分与实际 Buff 净变化，不模拟 Buff 申请或资源落地。</summary>
        public double Score(BattleAbilityCandidate candidate)
        {
            var score = candidate.BuffScore;
            foreach (var outcome in candidate.Preview.PredictedEffects)
            {
                var target = candidate.Snapshot.GetActor(outcome.TargetActorId);
                var friendly = target.Team == candidate.Actor.Team;
                if (outcome is BattleDamageOutcome damage)
                    score += (friendly ? -1 : 1) * (double)Math.Min(target.Hp, damage.Amount);
                else if (outcome is BattleHealOutcome heal)
                    score += (friendly ? 1 : -1) * (double)Math.Min(target.Attributes.MaxHp - target.Hp, heal.Amount);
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
            // 结合宿主参数包估计声明了直接数值的周期伤害/治疗；不复制核心物理和魔法公式。
            foreach (var tick in status.TickEffects)
            {
                var valueKey = tick.Spec is BattleDirectDamageSpec directSpec
                    ? directSpec.ValueKey
                    : tick.Spec is BattleHealSpec healSpec
                        ? healSpec.ValueKey
                        : null;
                var amount = status.TickParameters != null && (status.TickParameters.BaseValue > 0 || !string.IsNullOrEmpty(valueKey))
                    ? status.TickParameters.ResolveBaseValue(valueKey)
                    : tick.Amount;
                var total = (double)amount * status.TickCount * applied.Stacks;
                if (tick.EffectId == BattleEffectIds.DirectDamage) score += (friendly ? -1 : 1) * Math.Min(target.Hp, total);
                else if (tick.EffectId == BattleEffectIds.Heal) score += (friendly ? 1 : -1) * Math.Min(target.Attributes.MaxHp - target.Hp, total);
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
            var abilities = new List<string>(actor.Abilities);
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
                    if (score > bestScore || (best != null && score == bestScore && preview.ScheduleCost < best.Preview.ScheduleCost))
                    { best = candidate; bestScore = score; }
                    if (score > 0 && HasActiveBenefit(candidate) && (score > activeScore ||
                        (activeBest != null && score == activeScore && preview.ScheduleCost < activeBest.Preview.ScheduleCost)))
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

        /// <summary>正分还需存在主动收益；新 Buff 读取成功候选净变化，防御和无变化请求继续交给旧接近策略。</summary>
        private static bool HasActiveBenefit(BattleAbilityCandidate candidate)
        {
            if (candidate.HasBuffChange)
            {
                return true;
            }

            foreach (var outcome in candidate.Preview.PredictedEffects)
            {
                var target = candidate.Snapshot.GetActor(outcome.TargetActorId);
                if (outcome is BattleDamageOutcome damage && damage.Amount > 0 && target.Hp > 0 && target.Team != candidate.Actor.Team) return true;
                if (outcome is BattleHealOutcome heal && heal.Amount > 0 && target.Hp < target.Attributes.MaxHp && target.Team == candidate.Actor.Team) return true;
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
            var granted = new HashSet<string>(actor.Abilities, StringComparer.Ordinal);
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
                if (target.IsAlive && ability.Targeting.AllowsTarget(actor.Definition, target.Definition)) targets.Add(target);
            targets.Sort((left, right) => left.ActorId.CompareTo(right.ActorId));
            foreach (var target in targets)
            {
                var single = ability.Targeting.Kind == BattleTargetKind.SingleActor;
                yield return BattleActionIntent.UseAbility(actor.ActorId, token, ability.AbilityId,
                    targetActorId: single ? target.ActorId : (int?)null, groundTarget: single ? (BattlePoint?)null : target.Position);
                var distance = actor.Position.DistanceTo(target.Position);
                var travel = Math.Min(actor.Attributes.MovementBudget, Math.Max(0, distance - Math.Max(0, ability.Targeting.RangeFor(actor) - RangeInsetMetres)));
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
