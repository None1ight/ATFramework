using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 在死亡清理前保存规则绑定与 Buff 使用次数，供清理后的死亡反应在本次结算中继续准入。
    /// 账本中的可变副本只由死亡反应准入更新。
    /// </summary>
    internal sealed class BattleDeathLedger
    {
        /// <summary>按 Buff 实例 ID 保存的剩余事件使用次数，负一表示无限制。</summary>
        internal readonly Dictionary<long, int> BuffUses = new Dictionary<long, int>();

        /// <summary>按绑定 ID 保存的规则状态副本，隔离死亡清理与后续次数、冷却更新。</summary>
        internal readonly Dictionary<long, BattleReactionBindingState> Bindings =
            new Dictionary<long, BattleReactionBindingState>();
    }

    /// <summary>
    /// 将单条事实与落地前捕获的绑定、持有者视图关联，供触发器匹配和后续准入使用。
    /// </summary>
    internal sealed class BattleRuleCandidate
    {
        /// <summary>触发器匹配所依据的已落地事实，由事实附加阶段写入。</summary>
        internal BattleCombatFact Fact;

        /// <summary>结果落地前捕获的绑定引用；普通准入时仍须按 ID 查找现存绑定。</summary>
        internal BattleReactionBindingState Binding;

        /// <summary>结果落地前捕获的持有者视图，死亡候选保留清理前属性。</summary>
        internal ActorViewSnapshot OwnerBefore;

        /// <summary>事实附加时读取的持有者后视图，供后置时刻条件使用。</summary>
        internal ActorViewSnapshot OwnerAfter;

        /// <summary>死亡事实附带的清理前账本；普通事实为空。</summary>
        internal BattleDeathLedger Death;
    }

    /// <summary>
    /// 保存已准入反应或 Buff 附加效果的计算输入，交由结算器在下一波计算并逐项落地。
    /// 次数和冷却已在准入时消耗，后续执行仍须遵守持有者与目标存活门禁。
    /// </summary>
    internal sealed class BattleReactionTask
    {
        /// <summary>提供计算视图并承担执行期门禁的角色 ID。</summary>
        internal int OwnerActorId;

        /// <summary>显式捕获的来源视图；死亡反应使用清理前视图，普通反应为空。</summary>
        internal ActorViewSnapshot CapturedSource;

        /// <summary>下一波按定义顺序计算的效果列表。</summary>
        internal IReadOnlyList<BattleEffectDefinition> Effects;

        /// <summary>当前任务宿主提供的效果数值参数包。</summary>
        internal BattleEffectParameters Parameters;

        /// <summary>准入时选定的目标角色 ID 列表，计算时再过滤已死亡目标。</summary>
        internal IReadOnlyList<int> Targets;

        /// <summary>反应或附加效果保留的来源身份。</summary>
        internal BattleSourceIdentity Source;

        /// <summary>产生该任务的本场来源句柄。</summary>
        internal string SourceHandle;

        /// <summary>效果计算使用的能力 ID；反应任务使用规则 ID。</summary>
        internal string AbilityId;

        /// <summary>本任务效果的定位路径，作为后续结果路径的前缀。</summary>
        internal string Path;

        /// <summary>内容定义提供的诊断来源，传递到结果和预算诊断。</summary>
        internal string Origin;

        /// <summary>实际产生任务的规则 ID；无规则的 Buff 附加任务可为空。</summary>
        internal string RuleId;

        /// <summary>实际产生任务的绑定 ID；任务准入后即使绑定耗尽移除仍保留身份。</summary>
        internal long? BindingId;

        /// <summary>来源 Buff 实例 ID；永久贡献生成的任务为空。</summary>
        internal long? BuffInstanceId;

        /// <summary>本任务已成功准入的因果节点，后续结果据此保留完整父链。</summary>
        internal BattleBudgetCausalPath CausalPath;

        /// <summary>触发本任务的父事实，用于继承因果根与事件数量。</summary>
        internal BattleCombatFact Trigger;

        /// <summary>本任务的反应深度，由父事实深度加一取得。</summary>
        internal int Depth;

        /// <summary>本任务结果是否允许继续触发后续反应。</summary>
        internal bool CanTrigger;

        /// <summary>是否为使用死亡账本准入的死亡反应任务。</summary>
        internal bool Death;

        /// <summary>是否要求持有者在计算与落地时仍存活；死亡任务额外豁免此门禁。</summary>
        internal bool RequiresLivingOwner = true;

        /// <summary>结果归属的来源角色 ID；环境来源可为空，与计算视图角色分别传递。</summary>
        internal int? CreditedSourceActorId;

        /// <summary>结果所属规则的持有者 ID；没有规则归属的附加效果可为空。</summary>
        internal int? RuleOwnerActorId;
    }

    /// <summary>
    /// 负责上下文倍率收集、事实候选捕获和反应准入，任务计算与落地交由结算组件完成。
    /// 准入在当前执行上下文更新预算、次数、冷却与 Buff 使用次数。
    /// 兼容参数 OncePerRoot 仍保留在定义中，但不能关闭首版同根同绑定最多一次的强制门禁。
    /// </summary>
    internal static class BattleReactionRuntime
    {
        /// <summary>
        /// 收集来源的出站规则与目标的入站规则，按优先级降序、规则 ID 序数升序返回倍率。
        /// 条件仅观察传入视图，返回值保持万分比单位供效果计算顺序应用。
        /// </summary>
        internal static List<int> ContextMultipliers(
            BattleReadContext context,
            ActorViewSnapshot source,
            ActorViewSnapshot target,
            string abilityId
        )
        {
            var matching = new List<BattleContextRule>();
            AddContextRules(context, source, source, target, abilityId, false, matching);
            AddContextRules(context, target, source, target, abilityId, true, matching);
            matching.Sort((left, right) =>
            {
                var order = right.Priority.CompareTo(left.Priority);
                return order != 0 ? order : string.CompareOrdinal(left.RuleId, right.RuleId);
            });
            var result = new List<int>(matching.Count);
            foreach (var rule in matching)
            {
                result.Add(rule.MultiplierBp);
            }

            return result;
        }

        /// <summary>
        /// 在单项结果落地前，按角色和绑定遍历顺序捕获现存绑定及其持有者视图。
        /// 绑定保持引用，事实与后视图在结果落地后再附加。
        /// </summary>
        internal static List<BattleRuleCandidate> CaptureBefore(BattleExecutionContext context)
        {
            var candidates = new List<BattleRuleCandidate>();
            foreach (var actor in context.Data.Actors)
            {
                var owner = context.Actor(actor.Definition.ActorId);
                foreach (var binding in actor.Features.Bindings)
                {
                    candidates.Add(new BattleRuleCandidate
                    {
                        Binding = binding,
                        OwnerBefore = owner
                    });
                }
            }

            return candidates;
        }

        /// <summary>
        /// 为允许继续触发的事实附加可选死亡账本，仅为触发器匹配项复制持有者后视图并追加到准入队列。
        /// 每个捕获绑定均先计入规则考察预算，再判断触发器是否匹配。
        /// </summary>
        internal static void AttachFact(
            BattleExecutionContext context,
            List<BattleRuleCandidate> before,
            BattleCombatFact fact,
            List<BattleRuleCandidate> queue,
            BattleDeathLedger death = null
        )
        {
            if (!fact.CanTrigger)
            {
                return;
            }

            foreach (var candidate in before)
            {
                candidate.Fact = fact;
                context.Work.Inspect(fact, candidate.Binding);
                candidate.Death = death;
                if (MatchesTrigger(candidate))
                {
                    candidate.OwnerAfter = context.Actor(candidate.Binding.OwnerActorId);
                    queue.Add(candidate);
                }
            }
        }

        /// <summary>
        /// 在死亡清理前复制 Buff 使用次数与全部绑定状态，供清理后死亡反应使用独立账本。
        /// </summary>
        internal static BattleDeathLedger CaptureDeath(BattleActorState actor)
        {
            var ledger = new BattleDeathLedger();
            foreach (var instance in actor.Features.Buffs)
            {
                ledger.BuffUses.Add(instance.InstanceId, instance.RemainingUses);
            }

            foreach (var binding in actor.Features.Bindings)
            {
                ledger.Bindings.Add(binding.BindingId, binding.Copy());
            }

            return ledger;
        }

        /// <summary>
        /// 按事实序号、优先级降序、持有者 ID、规则 ID 和绑定 ID 排序后逐项尝试准入。
        /// 门禁、条件、次数、冷却及目标检查通过后才抽样；概率通过后计入预算并消耗次数与冷却。
        /// </summary>
        internal static List<BattleReactionTask> Admit(
            BattleExecutionContext context,
            List<BattleRuleCandidate> candidates,
            List<BattleEvent> events
        )
        {
            candidates.Sort((left, right) =>
            {
                var order = left.Fact.Sequence.CompareTo(right.Fact.Sequence);
                if (order == 0)
                {
                    order = right.Binding.Rule.Priority.CompareTo(left.Binding.Rule.Priority);
                }

                if (order == 0)
                {
                    order = left.Binding.OwnerActorId.CompareTo(right.Binding.OwnerActorId);
                }

                if (order == 0)
                {
                    order = string.CompareOrdinal(left.Binding.Rule.RuleId, right.Binding.Rule.RuleId);
                }

                return order != 0 ? order : left.Binding.BindingId.CompareTo(right.Binding.BindingId);
            });
            var tasks = new List<BattleReactionTask>();
            foreach (var candidate in candidates)
            {
                var capturedBinding = candidate.Binding;
                context.Work.BeginReaction(candidate.Fact, capturedBinding);
                var ownerState = context.Data.ActorsById[capturedBinding.OwnerActorId];
                var death = candidate.Death != null && capturedBinding.Rule.Trigger == BattleReactionTrigger.Death;
                var binding = death
                    ? candidate.Death.Bindings[capturedBinding.BindingId]
                    : ownerState.Features.Bindings.Find(current => current.BindingId == capturedBinding.BindingId);
                if (binding == null)
                {
                    context.Work.Skip("BindingRemoved");
                    continue;
                }

                if (!death && !ownerState.Alive)
                {
                    context.Work.Skip("OwnerDead");
                    continue;
                }

                if (!Conditions(candidate))
                {
                    context.Work.Skip("ConditionNotMet");
                    continue;
                }

                var rule = binding.Rule;
                var executionKey = candidate.Fact.RootId + "/binding:" + binding.BindingId;
                if (context.Work.ExecutedBindings.Contains(executionKey))
                {
                    context.Work.Skip("BindingAlreadyExecutedInRoot");
                    continue;
                }

                if (binding.RemainingCharges == 0)
                {
                    context.Work.Skip("ChargesDepleted");
                    continue;
                }

                if (binding.ReadyAt > context.At || binding.RemainingCooldownSignals > 0)
                {
                    context.Work.Skip("CooldownActive");
                    continue;
                }

                BattleBuffInstanceState buff = null;
                var uses = -1;
                if (binding.BuffInstanceId.HasValue)
                {
                    if (death)
                    {
                        uses = candidate.Death.BuffUses[binding.BuffInstanceId.Value];
                    }
                    else
                    {
                        buff = ownerState.Features.Find(binding.BuffInstanceId.Value);
                        if (buff == null)
                        {
                            context.Work.Skip("BuffRemoved");
                            continue;
                        }

                        uses = buff.RemainingUses;
                    }

                    if (uses == 0)
                    {
                        context.Work.Skip("BuffUsesDepleted");
                        continue;
                    }
                }

                var owner = death ? candidate.OwnerBefore : context.Actor(binding.OwnerActorId);
                var targets = SelectTargets(context, owner, candidate.Fact, rule);
                context.Work.SelectTargets(targets);
                if (targets.Count == 0)
                {
                    context.Work.Skip("NoLegalTargets");
                    continue;
                }

                if (!context.Random.RollProbability(rule.ProbabilityBp))
                {
                    context.Work.Skip("ProbabilityMissed");
                    continue;
                }

                var causalPath = context.Work.Admit();
                context.Work.ExecutedBindings.Add(executionKey);
                if (binding.RemainingCharges > 0)
                {
                    binding.RemainingCharges--;
                }

                if (rule.Cooldown.Mode == BattleDurationMode.LifecycleSignal && rule.Cooldown.Amount > 0)
                {
                    binding.RemainingCooldownSignals = rule.Cooldown.Amount;
                }
                else
                {
                    binding.ReadyAt = checked(context.At + rule.CooldownAt);
                }
                if (uses > 0)
                {
                    uses--;
                    if (death)
                    {
                        candidate.Death.BuffUses[binding.BuffInstanceId.Value] = uses;
                    }
                    else
                    {
                        buff.RemainingUses = uses;
                        if (uses == 0)
                        {
                            BattleFeatureRuntime.Remove(
                                context,
                                owner.ActorId,
                                new BattleRemoveBuffOutcome(
                                    owner.ActorId,
                                    buff.Definition.BuffId,
                                    sourceKey: buff.SourceHandle),
                                events);
                        }
                    }
                }

                tasks.Add(new BattleReactionTask
                {
                    OwnerActorId = owner.ActorId,
                    CapturedSource = death ? owner : null,
                    Effects = rule.Effects,
                    Parameters = rule.Parameters,
                    Targets = targets,
                    Source = BattleSourceIdentity.Reaction(owner.ActorId, binding.SourceHandle, rule.RuleId),
                    SourceHandle = binding.SourceHandle,
                    AbilityId = rule.RuleId,
                    Path = rule.RuleId,
                    Origin = rule.Origin,
                    RuleId = rule.RuleId,
                    BindingId = binding.BindingId,
                    BuffInstanceId = binding.BuffInstanceId,
                    CausalPath = causalPath,
                    Trigger = candidate.Fact,
                    Depth = candidate.Fact.Depth + 1,
                    CanTrigger = rule.AllowChain,
                    Death = death,
                    CreditedSourceActorId = owner.ActorId,
                    RuleOwnerActorId = owner.ActorId
                });
            }

            return tasks;
        }

        /// <summary>
        /// 按条件指定的角色与前后时刻选择视图，检查必需标签、禁止标签和严格低于的 HP 万分比。
        /// 选定视图缺失时条件不成立；此方法只读取捕获视图。
        /// </summary>
        internal static bool Condition(
            BattleFactCondition condition,
            ActorViewSnapshot sourceBefore,
            ActorViewSnapshot sourceAfter,
            ActorViewSnapshot targetBefore,
            ActorViewSnapshot targetAfter,
            ActorViewSnapshot ownerBefore,
            ActorViewSnapshot ownerAfter
        )
        {
            var before = condition.Moment == BattleObservationMoment.Before;
            ActorViewSnapshot observed;
            if (condition.Actor == BattleObservationActor.Source)
            {
                observed = before ? sourceBefore : sourceAfter;
            }
            else if (condition.Actor == BattleObservationActor.Target)
            {
                observed = before ? targetBefore : targetAfter;
            }
            else
            {
                observed = before ? ownerBefore : ownerAfter;
            }

            if (observed == null)
            {
                return false;
            }

            return (condition.RequiredTag.Length == 0 || BattleFeatureRuntime.Contains(observed.Tags, condition.RequiredTag))
                && (condition.ForbiddenTag.Length == 0 || !BattleFeatureRuntime.Contains(observed.Tags, condition.ForbiddenTag))
                && (!condition.HpBelowBp.HasValue
                    || (long)observed.Hp * 10000 < (long)observed.Attributes.MaxHp * condition.HpBelowBp.Value);
        }

        /// <summary>
        /// 按规则中的条件顺序检查事实前后视图和持有者视图，首个不满足条件使候选失败。
        /// </summary>
        private static bool Conditions(BattleRuleCandidate candidate)
        {
            foreach (var condition in candidate.Binding.Rule.Conditions)
            {
                if (!Condition(
                    condition,
                    candidate.Fact.SourceBefore,
                    candidate.Fact.SourceAfter,
                    candidate.Fact.TargetBefore,
                    candidate.Fact.TargetAfter,
                    candidate.OwnerBefore,
                    candidate.OwnerAfter))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 按事实分类、实际损血、暴击、致命标记和角色归属判断规则触发器是否匹配。
        /// </summary>
        private static bool MatchesTrigger(BattleRuleCandidate candidate)
        {
            var fact = candidate.Fact;
            var binding = candidate.Binding;
            switch (binding.Rule.Trigger)
            {
                case BattleReactionTrigger.DamageDealt:
                    return fact.ActualHpLoss > 0 && fact.SourceActorId == binding.OwnerActorId;
                case BattleReactionTrigger.DamageTaken:
                    return fact.ActualHpLoss > 0 && fact.TargetActorId == binding.OwnerActorId;
                case BattleReactionTrigger.CriticalDamageDealt:
                    return fact.ActualHpLoss > 0 && fact.IsCritical && fact.SourceActorId == binding.OwnerActorId;
                case BattleReactionTrigger.Kill:
                    return fact.Kind == BattleCombatFactKind.Damage && fact.IsLethal
                        && fact.SourceActorId == binding.OwnerActorId;
                case BattleReactionTrigger.Death:
                    return fact.Kind == BattleCombatFactKind.ActorDied && fact.TargetActorId == binding.OwnerActorId;
                case BattleReactionTrigger.BuffApplied:
                    return fact.Kind == BattleCombatFactKind.BuffApplied && fact.TargetActorId == binding.OwnerActorId;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 按当前上下文的角色枚举顺序选择仍存活的自身、事实来源或目标、同队或敌队角色。
        /// 近邻敌方分支同时检查与持有者的米制距离，目标 ID 按选中顺序返回。
        /// </summary>
        private static List<int> SelectTargets(
            BattleReadContext context,
            ActorViewSnapshot owner,
            BattleCombatFact fact,
            BattleReactionRule rule
        )
        {
            var result = new List<int>();
            foreach (var target in context.Actors())
            {
                if (!target.IsAlive)
                {
                    continue;
                }

                bool selected;
                if (rule.Target == BattleReactionTarget.Self)
                {
                    selected = target.ActorId == owner.ActorId;
                }
                else if (rule.Target == BattleReactionTarget.EventSource)
                {
                    selected = target.ActorId == fact.SourceActorId;
                }
                else if (rule.Target == BattleReactionTarget.EventTarget)
                {
                    selected = target.ActorId == fact.TargetActorId;
                }
                else if (rule.Target == BattleReactionTarget.AllAllies)
                {
                    selected = target.Team == owner.Team;
                }
                else if (rule.Target == BattleReactionTarget.AllEnemies)
                {
                    selected = target.Team != owner.Team;
                }
                else
                {
                    selected = target.Team != owner.Team
                        && owner.Position.DistanceTo(target.Position) <= rule.RadiusMetres;
                }

                if (selected)
                {
                    result.Add(target.ActorId);
                }
            }

            return result;
        }

        /// <summary>
        /// 将指定持有者视图上的上下文规则交给方向、能力及条件筛选流程，追加到调用方集合。
        /// </summary>
        private static void AddContextRules(
            BattleReadContext context,
            ActorViewSnapshot owner,
            ActorViewSnapshot source,
            ActorViewSnapshot target,
            string abilityId,
            bool incoming,
            List<BattleContextRule> matching
        )
        {
            AddMatching(owner.ContextRules, incoming, abilityId, source, target, owner, matching);
        }

        /// <summary>
        /// 按定义顺序筛选方向和能力匹配的规则，再逐项检查全部条件并追加满足项。
        /// 上下文规则的前后时刻都使用本次传入的同一组角色视图。
        /// </summary>
        private static void AddMatching(
            IReadOnlyList<BattleContextRule> rules,
            bool incoming,
            string abilityId,
            ActorViewSnapshot source,
            ActorViewSnapshot target,
            ActorViewSnapshot owner,
            List<BattleContextRule> matching
        )
        {
            foreach (var rule in rules)
            {
                if (rule.Incoming != incoming || (rule.AbilityId.Length > 0 && rule.AbilityId != abilityId))
                {
                    continue;
                }

                var matches = true;
                foreach (var condition in rule.Conditions)
                {
                    matches &= Condition(condition, source, source, target, target, owner, owner);
                }

                if (matches)
                {
                    matching.Add(rule);
                }
            }
        }
    }
}
