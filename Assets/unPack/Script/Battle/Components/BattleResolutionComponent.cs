using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 按效果展开顺序把受控结果落到当前事务，并在整批末尾统一处理新死亡角色。
    /// 公式计算归效果处理器，角色与状态写入归各自组件；本组件再根据双方存活事实确认胜负。
    /// </summary>
    internal sealed class BattleResolutionComponent : IBattleWorldComponent
    {
        /// <summary>
        /// 仅在局部 HP 表上顺序模拟伤害与治疗，把各次伤害的前后 HP 转换为预览。
        /// 前序结果致死后，同批后续伤害和治疗都跳过该目标，与真实落地规则一致；不修改当前角色。
        /// </summary>
        /// <returns>伤害项的有序预览；治疗只更新局部 HP，不单独生成伤害预览项。</returns>
        internal List<BattleDamagePreview> DamagePreviews(BattleReadContext context, List<BattleEffectOutcome> outcomes)
        {
            var previews = new List<BattleDamagePreview>();
            var projectedHpByActorId = new Dictionary<int, int>();
            foreach (var outcome in outcomes)
            {
                var target = context.Actor(outcome.TargetActorId);
                if (!projectedHpByActorId.TryGetValue(outcome.TargetActorId, out var hpBeforeOutcome))
                {
                    hpBeforeOutcome = target.Hp;
                }

                // 与落地一致：前序伤害致死后，本批后续伤害和治疗都跳过该目标。
                if (hpBeforeOutcome <= 0)
                {
                    continue;
                }

                if (outcome is BattleDamageOutcome damage)
                {
                    var hpAfterDamage = Math.Max(0, hpBeforeOutcome - damage.Amount);
                    previews.Add(new BattleDamagePreview(outcome.TargetActorId, damage.Amount, hpBeforeOutcome, hpAfterDamage));
                    projectedHpByActorId[outcome.TargetActorId] = hpAfterDamage;
                }
                else if (outcome is BattleHealOutcome heal)
                {
                    projectedHpByActorId[outcome.TargetActorId] = (int)Math.Min(
                        target.Attributes.MaxHp,
                        (long)hpBeforeOutcome + heal.Amount
                    );
                }
            }

            return previews;
        }

        /// <summary>
        /// 按既有顺序应用已验证的受控结果，任何目标一旦 HP 归零，本批后续结果都跳过它。
        /// 所有结果处理完成后，再按原角色列表的 ActorId 顺序清理本批新死亡角色：
        /// 撤销就绪／防御／吟唱，移除全部状态，最后发布 ActorDied。此方法不独立决定胜负。
        /// </summary>
        /// <param name="context">当前提交、吟唱完成或状态周期事务。</param>
        /// <param name="sourceId">效果来源角色 ID，周期来源允许已经死亡。</param>
        /// <param name="abilityId">关联能力 ID，供角色、状态与伤害事实追溯。</param>
        /// <param name="outcomes">效果组件已校验的结果列表，顺序就是本批应用顺序。</param>
        /// <param name="events">当前步骤的有序事实列表。</param>
        internal void ApplyOutcomes(
            BattleExecutionContext context,
            int sourceId,
            string abilityId,
            List<BattleEffectOutcome> outcomes,
            List<BattleEvent> events
        )
        {
            context.Work = context.Work ?? new BattleWorkBudget(
                "step:" + context.Data.ActionId + ":" + context.Data.EventSequence,
                context.Initial.Definition.Version);
            var wave = outcomes;
            var waveIndex = 0;
            while (wave.Count > 0)
            {
                context.Work.Wave = waveIndex;
                var candidates = new List<BattleRuleCandidate>();
                var subsequent = new List<BattleReactionTask>();
                var lethalFacts = new Dictionary<int, BattleCombatFact>();
                var aliveBeforeWave = new List<int>();
                foreach (var actor in context.Data.Actors)
                {
                    if (actor.Alive)
                    {
                        aliveBeforeWave.Add(actor.Definition.ActorId);
                    }
                }

                foreach (var outcome in wave)
                {
                    ApplyOne(context, sourceId, abilityId, outcome, candidates, subsequent, lethalFacts, events);
                }

                foreach (var targetId in aliveBeforeWave)
                {
                    if (!context.Data.ActorsById[targetId].Alive)
                    {
                        lethalFacts.TryGetValue(targetId, out var lethal);
                        ConfirmDeath(context, targetId, lethal, candidates, events);
                    }
                }

                subsequent.AddRange(BattleReactionRuntime.Admit(context, candidates, events));
                wave = ResolveTasks(context, subsequent);
                waveIndex++;
            }

            context.Data.LastCombatFacts = Frozen.Copy(context.Work.Facts);
        }

        /// <summary>稳定顺序落地单个结果；普通反应须再次核对持有者存活，实际量和触发条件冻结到事实。</summary>
        private static void ApplyOne(BattleExecutionContext context, int sourceId, string abilityId, BattleEffectOutcome outcome,
            List<BattleRuleCandidate> candidates, List<BattleReactionTask> subsequent, Dictionary<int, BattleCombatFact> lethalFacts,
            List<BattleEvent> events)
        {
            var origin = outcome.Origin ?? LegacyOrigin(context, sourceId, abilityId);
            context.Work.Outcome(origin, outcome.TargetActorId, context.Data.CombatFactSequence);
            if (origin.RequiredLivingOwnerActorId.HasValue
                && !context.Data.ActorsById[origin.RequiredLivingOwnerActorId.Value].Alive)
            {
                context.Work.Skip("TaskOwnerDead");
                return;
            }

            var targetBefore = context.Actor(outcome.TargetActorId);
            if (!targetBefore.IsAlive)
            {
                context.Work.Skip("TaskTargetDead");
                return;
            }

            var listeners = BattleReactionRuntime.CaptureBefore(context);
            var sourceBefore = ReadSource(context, origin, targetBefore);
            var actors = context.Get<BattleActorComponent>();
            BattleCombatFactKind? kind = null;
            var requested = 0;
            BattleBuffApplicationResult appliedBuff = null;
            if (outcome is BattleDamageOutcome damage)
            {
                kind = BattleCombatFactKind.Damage;
                requested = damage.Amount;
                actors.Damage(context, origin.SourceActorId ?? sourceId, outcome.TargetActorId, damage.Amount, abilityId, events,
                    origin);
            }
            else if (outcome is BattleHealOutcome heal)
            {
                kind = BattleCombatFactKind.Heal;
                requested = heal.Amount;
                actors.Heal(context, origin.SourceActorId ?? sourceId, outcome.TargetActorId, heal.Amount, abilityId, events, origin);
            }
            else if (outcome is BattleDefenseOutcome defense)
            {
                actors.SetDefense(context, outcome.TargetActorId, defense.Defending, abilityId, events, origin);
            }
            else if (outcome is BattleApplyStatusOutcome status)
            {
                context.Get<BattleStatusComponent>().Apply(
                    context, origin.SourceActorId ?? sourceId, outcome.TargetActorId, status, abilityId, events, origin);
            }
            else if (outcome is BattleApplyBuffOutcome buff)
            {
                appliedBuff = BattleFeatureRuntime.Apply(context, outcome.TargetActorId, buff, origin, events);
                if (appliedBuff.Succeeded)
                {
                    kind = BattleCombatFactKind.BuffApplied;
                    requested = buff.Layers;
                }
            }
            else if (outcome is BattleRemoveBuffOutcome remove)
            {
                BattleFeatureRuntime.Remove(context, outcome.TargetActorId, remove, events, origin);
            }
            else if (outcome is BattleReleaseSourceOutcome release)
            {
                BattleFeatureRuntime.Release(context, outcome.TargetActorId, release.SourceHandle, events, origin);
            }

            if (!kind.HasValue)
            {
                return;
            }

            var targetAfter = context.Actor(outcome.TargetActorId);
            var actual = requested;
            if (kind == BattleCombatFactKind.Damage)
            {
                actual = targetBefore.Hp - targetAfter.Hp;
            }
            else if (kind == BattleCombatFactKind.Heal)
            {
                actual = targetAfter.Hp - targetBefore.Hp;
            }
            var lethal = kind == BattleCombatFactKind.Damage && targetBefore.IsAlive && !targetAfter.IsAlive;
            var fact = CreateFact(context, kind.Value, origin, requested, actual, lethal, sourceBefore,
                ReadSource(context, origin, targetAfter), targetBefore, targetAfter);
            BattleReactionRuntime.AttachFact(context, listeners, fact, candidates);
            if (lethal)
            {
                lethalFacts.Add(outcome.TargetActorId, fact);
            }

            if (appliedBuff != null
                && (appliedBuff.Kind == BattleBuffApplyKind.Applied || appliedBuff.Kind == BattleBuffApplyKind.Replaced)
                && appliedBuff.Instance.Definition.OnApplyEffects.Count > 0)
            {
                context.Work.BeginOnApply(fact, origin, appliedBuff.Instance);
                var causalPath = context.Work.Admit();
                subsequent.Add(new BattleReactionTask
                {
                    OwnerActorId = sourceBefore.ActorId,
                    CapturedSource = origin.SourceActorId.HasValue ? null : sourceBefore,
                    RequiresLivingOwner = false,
                    CreditedSourceActorId = origin.SourceActorId,
                    RuleOwnerActorId = origin.RuleOwnerActorId,
                    Effects = appliedBuff.Instance.Definition.OnApplyEffects,
                    Parameters = appliedBuff.Instance.Definition.OnApplyParameters,
                    Targets = new[] { outcome.TargetActorId },
                    Source = origin.Source,
                    SourceHandle = origin.SourceHandle,
                    AbilityId = origin.AbilityId,
                    Path = origin.EffectPath + "/on-apply",
                    Origin = appliedBuff.Instance.Definition.Origin,
                    RuleId = origin.RuleId,
                    BindingId = origin.BindingId,
                    BuffInstanceId = appliedBuff.Instance.InstanceId,
                    CausalPath = causalPath,
                    Trigger = fact,
                    Depth = origin.Depth + 1,
                    CanTrigger = origin.CanTrigger
                });
            }
        }

        /// <summary>捕获死亡规则与数值后清空贡献，再用死亡账本生成后续准入候选。</summary>
        private static void ConfirmDeath(BattleExecutionContext context, int targetId, BattleCombatFact lethal,
            List<BattleRuleCandidate> candidates, List<BattleEvent> events)
        {
            var before = context.Actor(targetId);
            var listeners = BattleReactionRuntime.CaptureBefore(context);
            var ledger = BattleReactionRuntime.CaptureDeath(context.Data.ActorsById[targetId]);
            context.Get<BattleActorComponent>().ClearOnDeath(context, targetId, events);
            context.Get<BattleStatusComponent>().RemoveAll(context, targetId, events);
            BattleFeatureRuntime.RemoveAll(context, targetId, events);
            context.SchedulePolicy.OnActorDied(new BattleScheduleExecutionContextAdapter(context, events), targetId);
            var after = context.Actor(targetId);
            events.Add(context.Event(new BattleActorDiedPayload(targetId, before, after)));
            var origin = new BattleOutcomeOrigin
            {
                SourceActorId = lethal?.SourceActorId,
                RuleOwnerActorId = lethal?.RuleOwnerActorId,
                Source = lethal?.SourceIdentity ?? BattleSourceIdentity.Environment("death-without-damage"),
                SourceHandle = lethal?.SourceHandle,
                RuleId = lethal?.RuleId,
                BindingId = lethal?.BindingId,
                BuffInstanceId = lethal?.BuffInstanceId,
                CausalPath = lethal?.CausalPath,
                RootId = lethal?.RootId,
                ParentSequence = lethal?.Sequence,
                Depth = lethal?.Depth ?? 0,
                CanTrigger = lethal?.CanTrigger ?? true,
                EffectPath = (lethal?.EffectPath ?? "state") + "/death[" + targetId + "]",
                ContentOrigin = lethal?.Origin ?? "state"
            };
            var fact = CreateFact(context, BattleCombatFactKind.ActorDied, origin, 0, 0, false,
                lethal?.SourceBefore, lethal?.SourceAfter, before, after);
            BattleReactionRuntime.AttachFact(context, listeners, fact, candidates, ledger);
        }

        /// <summary>将已准入任务整波计算，保留普通任务的落地存活门禁；死亡任务使用捕获数值。</summary>
        private static List<BattleEffectOutcome> ResolveTasks(BattleExecutionContext context, List<BattleReactionTask> tasks)
        {
            var wave = new List<BattleEffectOutcome>();
            foreach (var task in tasks)
            {
                context.Work.BeginTask(task);
                if (task.RequiresLivingOwner && !task.Death && !context.Data.ActorsById[task.OwnerActorId].Alive)
                {
                    context.Work.Skip("TaskOwnerDead");
                    continue;
                }

                var source = task.CapturedSource ?? context.Actor(task.OwnerActorId);
                var targets = new List<ActorViewSnapshot>();
                foreach (var targetId in task.Targets)
                {
                    var target = context.Actor(targetId);
                    if (target.IsAlive)
                    {
                        targets.Add(target);
                    }
                }

                if (targets.Count == 0)
                {
                    context.Work.Skip("NoLivingTaskTargets");
                }

                var produced = context.Get<BattleEffectComponent>().ResolveWave(context, source, targets, task.Effects,
                    task.AbilityId, task.Trigger, false, task.Path, task.Parameters);
                foreach (var outcome in produced)
                {
                    outcome.Origin.SourceActorId = task.CreditedSourceActorId;
                    outcome.Origin.RuleOwnerActorId = task.RuleOwnerActorId;
                    outcome.Origin.RequiredLivingOwnerActorId = task.RequiresLivingOwner && !task.Death
                        ? task.OwnerActorId : (int?)null;
                    outcome.Origin.Source = task.Source;
                    outcome.Origin.SourceHandle = task.SourceHandle;
                    outcome.Origin.ContentOrigin = task.Origin;
                    outcome.Origin.RuleId = task.RuleId;
                    outcome.Origin.BindingId = task.BindingId;
                    outcome.Origin.BuffInstanceId = task.BuffInstanceId;
                    outcome.Origin.CausalPath = task.CausalPath;
                    outcome.Origin.RootId = task.Trigger.RootId;
                    outcome.Origin.ParentSequence = task.Trigger.Sequence;
                    outcome.Origin.Depth = task.Depth;
                    outcome.Origin.CanTrigger = task.CanTrigger;
                    wave.Add(outcome);
                }
            }

            return wave;
        }

        /// <summary>分配本场事实序号并冻结因果根、父事件、请求量和实际量。</summary>
        private static BattleCombatFact CreateFact(BattleExecutionContext context, BattleCombatFactKind kind, BattleOutcomeOrigin origin,
            int requested, int actual, bool lethal, ActorViewSnapshot sourceBefore, ActorViewSnapshot sourceAfter,
            ActorViewSnapshot targetBefore, ActorViewSnapshot targetAfter)
        {
            context.Data.CombatFactSequence = checked(context.Data.CombatFactSequence + 1);
            var sequence = context.Data.CombatFactSequence;
            var rootId = origin.RootId ?? context.Work.RootId + "/fact:" + sequence;
            var fact = new BattleCombatFact(sequence, rootId, origin.ParentSequence, origin.Depth, origin.CanTrigger, kind,
                origin.SourceActorId, origin.RuleOwnerActorId, origin.Source, origin.EffectPath, origin.ContentOrigin,
                requested, actual, origin.Critical, lethal, sourceBefore, sourceAfter, targetBefore, targetAfter,
                origin, context.Work.Wave);
            context.Work.Facts.Add(fact);
            return fact;
        }

        /// <summary>常规效果读取当前来源视图，死亡快照与显式环境来源保留捕获值。</summary>
        private static ActorViewSnapshot ReadSource(BattleExecutionContext context, BattleOutcomeOrigin origin, ActorViewSnapshot fallback)
        {
            if (origin.SourceActorId.HasValue && context.TryActor(origin.SourceActorId.Value, out var source))
            {
                return origin.SourceView != null && !origin.SourceView.IsAlive ? origin.SourceView : source;
            }

            return origin.SourceView ?? fallback;
        }

        /// <summary>为旧状态周期构造兼容来源，来源死亡不撤销已施加的周期工作。</summary>
        private static BattleOutcomeOrigin LegacyOrigin(BattleExecutionContext context, int sourceId, string abilityId)
        {
            var source = BattleSourceIdentity.Ability(sourceId, abilityId ?? "legacy");
            return new BattleOutcomeOrigin
            {
                SourceActorId = sourceId,
                SourceView = context.Actor(sourceId),
                Source = source,
                SourceHandle = source.Key,
                AbilityId = abilityId ?? "legacy",
                EffectPath = abilityId ?? "legacy",
                ContentOrigin = abilityId ?? "legacy"
            };
        }

        /// <summary>
        /// 根据当前事务中双方是否仍有存活角色确认战斗是否结束；双方尚存活时不写入。
        /// 玩家仍存活且敌方全灭为胜利，其余单方或双方全灭均为失败。结束时清空决策、
        /// 冻结结果及全体角色快照并追加 BattleEnded，后续时间轴不会再推进。
        /// </summary>
        /// <param name="context">初始化或结果落地之后、尚未接纳的执行事务。</param>
        /// <param name="events">当前步骤的事实列表，结束事实追加到列表末尾。</param>
        /// <returns>已写入结束状态时为 true；双方仍有存活角色时为 false。</returns>
        internal bool CheckVictory(BattleExecutionContext context, List<BattleEvent> events)
        {
            var playerAlive = false;
            var enemyAlive = false;
            foreach (var actor in context.Actors())
            {
                if (actor.IsAlive)
                {
                    if (actor.Team == BattleTeam.Player)
                    {
                        playerAlive = true;
                    }
                    else
                    {
                        enemyAlive = true;
                    }
                }
            }

            if (playerAlive && enemyAlive)
            {
                return false;
            }

            // 当前规则不设平局：玩家也全灭时即使敌方同时全灭，仍归为 Defeat。
            var outcome = playerAlive ? BattleOutcome.Victory : BattleOutcome.Defeat;
            context.Data.Phase = BattlePhase.Ended;
            context.Data.DecisionActorId = null;
            context.Data.DecisionToken = null;
            context.Data.Result = new BattleResult(outcome, context.At, context.Actors());
            events.Add(context.Event(new BattleEndedPayload(outcome)));
            return true;
        }
    }
}
