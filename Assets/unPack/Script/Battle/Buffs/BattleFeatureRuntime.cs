using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 在当前战斗事务内执行 Buff 施加、移除、来源释放与周期结算，并追加对应事件和排程。
    /// 实例与序号归 WorldData 所有；每次调用只操作传入上下文中的状态。
    /// </summary>
    internal static class BattleFeatureRuntime
    {
        /// <summary>
        /// 按当前有效属性上限截断角色 HP 与 EP，供来源和 Buff 变化后的资源校正使用。
        /// </summary>
        internal static void Clamp(BattleActorState actor)
        {
            var attributes = BattleFeatureAttributes.Calculate(actor);
            actor.Hp = Math.Min(actor.Hp, attributes.MaxHp);
            actor.Ep = Math.Min(actor.Ep, attributes.MaxEp);
        }

        /// <summary>
        /// 使用结果携带的来源视图记录施加层属性，向目标申请 Buff 实例或层变化。
        /// 成功后裁剪资源、登记到期与周期排程并发布变更；申请拒绝也追加拒绝事件。
        /// </summary>
        internal static BattleBuffApplicationResult Apply(
            BattleExecutionContext context,
            int targetId,
            BattleApplyBuffOutcome outcome,
            BattleOutcomeOrigin origin,
            List<BattleEvent> events
        )
        {
            var target = context.Data.ActorsById[targetId];
            var before = context.Actor(targetId);
            var definition = context.Initial.Definition.Features.Buffs.Get(outcome.BuffId);
            var result = target.Features.Apply(
                definition,
                targetId,
                origin.SourceActorId,
                origin.Source,
                origin.SourceHandle,
                origin.AbilityId,
                new BattleBuffLayerSnapshot(
                    context.At,
                    origin.SourceView.AttributeRevision,
                    origin.SourceView.Attributes),
                outcome.Layers,
                context.At,
                () => checked(++context.Data.BuffSequence),
                () => checked(++context.Data.BindingSequence)
            );
            if (!result.Succeeded)
            {
                events.Add(context.Event(new BattleBuffChangedPayload(
                    targetId,
                    before,
                    before,
                    null,
                    result.Kind,
                    "ApplyRejected"), origin));
                return result;
            }

            Clamp(target);
            foreach (var removed in result.Removed)
            {
                events.Add(context.Event(new BattleBuffChangedPayload(
                    targetId,
                    before,
                    context.Actor(targetId),
                    removed,
                    result.Kind,
                    "Replaced"), origin));
            }

            var instance = result.Instance;
            if (instance.ExpiresAt.HasValue)
            {
                context.Get<BattleTimelineComponent>().AddEntry(
                    context,
                    instance.ExpiresAt.Value,
                    BattleTimelinePriority.Expire,
                    0,
                    BattleTimelineEntryKind.BuffExpire,
                    targetId,
                    instance.ExpiryGeneration,
                    instanceId: instance.InstanceId);
            }

            if ((result.Kind == BattleBuffApplyKind.Applied || result.Kind == BattleBuffApplyKind.Replaced)
                && instance.NextTickAt.HasValue
                && (!instance.ExpiresAt.HasValue || instance.NextTickAt.Value <= instance.ExpiresAt.Value))
            {
                context.Get<BattleTimelineComponent>().AddEntry(
                    context,
                    instance.NextTickAt.Value,
                    BattleTimelinePriority.PeriodicTick,
                    0,
                    BattleTimelineEntryKind.BuffTick,
                    targetId,
                    0,
                    instanceId: instance.InstanceId);
            }

            events.Add(context.Event(new BattleBuffChangedPayload(
                targetId,
                before,
                context.Actor(targetId),
                new BattleBuffSnapshot(instance),
                result.Kind,
                "Applied"), origin));
            NotifyAttributeChanged(context, targetId, events);
            CompactTimeline(context);
            return result;
        }

        /// <summary>
        /// 按 Buff ID、来源键或句柄及标签筛选目标的实例，按原实例顺序逐项移除并发布事件。
        /// 空筛选字段不限制对应条件，结束后按当前阈值压缩失效排程。
        /// </summary>
        internal static void Remove(
            BattleExecutionContext context,
            int targetId,
            BattleRemoveBuffOutcome outcome,
            List<BattleEvent> events,
            BattleOutcomeOrigin origin = null
        )
        {
            var actor = context.Data.ActorsById[targetId];
            var selected = actor.Features.Buffs.FindAll(instance =>
                (outcome.BuffId.Length == 0 || instance.Definition.BuffId == outcome.BuffId)
                && (outcome.SourceKey.Length == 0
                    || instance.Source.Key == outcome.SourceKey
                    || instance.SourceHandle == outcome.SourceKey)
                && (outcome.RequiredTag.Length == 0 || Contains(instance.Definition.Tags, outcome.RequiredTag)));
            foreach (var instance in selected)
            {
                RemoveInstance(context, actor, instance, "Removed", events, origin);
            }

            CompactTimeline(context);
        }

        /// <summary>
        /// 释放目标上指定句柄的贡献及随来源存在的 Buff，裁剪资源并发布来源释放事件。
        /// 实际释放范围由目标的特性状态决定，随后压缩失效排程。
        /// </summary>
        internal static void Release(
            BattleExecutionContext context,
            int targetId,
            string sourceHandle,
            List<BattleEvent> events,
            BattleOutcomeOrigin origin = null
        )
        {
            var actor = context.Data.ActorsById[targetId];
            var before = context.Actor(targetId);
            actor.Features.Release(sourceHandle);
            Clamp(actor);
            events.Add(context.Event(new BattleBuffChangedPayload(
                targetId,
                before,
                context.Actor(targetId),
                null,
                BattleBuffApplyKind.Applied,
                "SourceReleased:" + sourceHandle), origin));
            NotifyAttributeChanged(context, targetId, events);
            CompactTimeline(context);
        }

        /// <summary>
        /// 供死亡清理使用：先按实例顺序移除 Buff 并发布事件，再清空该角色的全部特性贡献与绑定。
        /// 最后按清理后的有效属性裁剪资源。
        /// </summary>
        internal static void RemoveAll(BattleExecutionContext context, int targetId, List<BattleEvent> events)
        {
            var actor = context.Data.ActorsById[targetId];
            var instances = new List<BattleBuffInstanceState>(actor.Features.Buffs);
            foreach (var instance in instances)
            {
                RemoveInstance(context, actor, instance, "Death", events);
            }

            actor.Features.Clear();
            Clamp(actor);
        }

        /// <summary>
        /// 对 Buff 周期和到期条目，委托当前只读上下文核对存活、实例、时间和代次。
        /// 直接读取底层状态而不创建快照；周期仍允许在到期 AT 执行最后一跳，其他种类不由本入口接纳。
        /// </summary>
        internal static bool IsValid(BattleReadContext context, BattleTimelineEntry item)
        {
            return (item.Kind == BattleTimelineEntryKind.BuffTick || item.Kind == BattleTimelineEntryKind.BuffExpire)
                && context.IsTimelineEntryValid(item);
        }

        /// <summary>
        /// 在合法到期排程执行时移除对应实例并发布到期事件；实例已不存在时直接返回。
        /// </summary>
        internal static void Expire(BattleExecutionContext context, int actorId, long instanceId, List<BattleEvent> events)
        {
            var actor = context.Data.ActorsById[actorId];
            var instance = actor.Features.Find(instanceId);
            if (instance != null)
            {
                RemoveInstance(context, actor, instance, "Expired", events);
            }
        }

        /// <summary>
        /// 为本次合法周期预留独立随机上下文，按效果和层顺序计算并聚合伤害或治疗，再统一落地。
        /// 先更新剩余次数和下跳时间；落地后仅为仍存活且仍持有实例的角色续排下一跳。
        /// </summary>
        internal static void Tick(BattleExecutionContext context, int actorId, long instanceId, List<BattleEvent> events)
        {
            var actor = context.Data.ActorsById[actorId];
            var instance = actor.Features.Find(instanceId);
            if (instance == null)
            {
                throw new InvalidOperationException("合法 BuffTick 缺少实例");
            }

            context.Random = context.Data.Random.ReserveContext();
            var target = context.Actor(actorId);
            var source = instance.SourceActorId.HasValue ? context.Actor(instance.SourceActorId.Value) : target;
            var outcomes = new List<BattleEffectOutcome>();
            for (var effectIndex = 0; effectIndex < instance.Definition.TickEffects.Count; effectIndex++)
            {
                var effect = instance.Definition.TickEffects[effectIndex];
                long damageTotal = 0;
                long healTotal = 0;
                foreach (var layer in instance.Layers)
                {
                    var layerSource = instance.Definition.SourceRead == BattleBuffSourceRead.SnapshotOnApply
                        ? BattleFeatureRuntime.ProjectAttributes(source, layer.SourceAttributes)
                        : source;
                    var layerResults = context.Get<BattleEffectComponent>().ResolveWave(
                        context,
                        layerSource,
                        new[] { target },
                        new[] { effect },
                        instance.AbilityId,
                        null,
                        false,
                        parameters: instance.Definition.TickParameters);
                    foreach (var result in layerResults)
                    {
                        if (result is BattleDamageOutcome damage)
                        {
                            damageTotal = checked(damageTotal + damage.Amount);
                        }
                        else if (result is BattleHealOutcome heal)
                        {
                            healTotal = checked(healTotal + heal.Amount);
                        }
                        else
                        {
                            throw new InvalidOperationException("Buff 周期只允许逐层聚合伤害或治疗");
                        }
                    }
                }

                BattleEffectOutcome aggregate;
                if (effect.Spec is BattleHealSpec)
                {
                    aggregate = new BattleHealOutcome(actorId, checked((int)healTotal));
                }
                else
                {
                    aggregate = new BattleDamageOutcome(actorId, checked((int)damageTotal));
                }

                aggregate.Origin = new BattleOutcomeOrigin
                {
                    SourceActorId = instance.SourceActorId,
                    Source = instance.Source,
                    SourceHandle = instance.SourceHandle,
                    SourceView = source,
                    AbilityId = instance.AbilityId,
                    BuffInstanceId = instance.InstanceId,
                    EffectPath = instance.AbilityId + "/buff:" + instance.InstanceId + "/tick/" + effectIndex,
                    ContentOrigin = instance.Definition.Origin
                };
                outcomes.Add(aggregate);
            }

            instance.RemainingTicks--;
            if (instance.Definition.TickSchedule.Mode == BattleDurationMode.TimelineTicks)
            {
                instance.NextTickAt = instance.RemainingTicks > 0
                    ? checked(context.At + instance.Definition.TickSchedule.Amount)
                    : (long?)null;
            }
            else if (instance.Definition.TickSchedule.Mode == BattleDurationMode.LifecycleSignal)
            {
                instance.RemainingSignalTickInterval = instance.RemainingTicks > 0
                    ? instance.Definition.TickSchedule.Amount
                    : (long?)null;
            }

            context.Get<BattleResolutionComponent>().ApplyOutcomes(
                context,
                instance.SourceActorId ?? actorId,
                instance.AbilityId,
                outcomes,
                events);
            if (!actor.Alive || actor.Features.Find(instanceId) == null)
            {
                return;
            }

            if (instance.NextTickAt.HasValue && (!instance.ExpiresAt.HasValue || instance.NextTickAt <= instance.ExpiresAt))
            {
                context.Get<BattleTimelineComponent>().AddEntry(
                    context,
                    instance.NextTickAt.Value,
                    BattleTimelinePriority.PeriodicTick,
                    0,
                    BattleTimelineEntryKind.BuffTick,
                    actorId,
                    0,
                    instanceId: instanceId);
            }
        }

        /// <summary>
        /// 响应广播的生命周期信号：按稳定角色和实例顺序推进轨道 B（信号驱动）的
        /// Buff 周期跳、Buff 到期移除与反应冷却递减。
        /// </summary>
        internal static void OnSignal(
            BattleExecutionContext context,
            BattleLifecycleSignal signal,
            List<BattleEvent> events
        )
        {
            foreach (var actor in context.Data.Actors)
            {
                if (!actor.Alive)
                {
                    continue;
                }

                var actorId = actor.Definition.ActorId;
                var team = actor.Definition.Team;

                // 先递减反应冷却信号计数。
                foreach (var binding in actor.Features.Bindings)
                {
                    if (binding.RemainingCooldownSignals > 0
                        && binding.Rule.Cooldown.Mode == BattleDurationMode.LifecycleSignal
                        && signal.Matches(binding.Rule.Cooldown.SignalKind, actorId, team))
                    {
                        binding.RemainingCooldownSignals--;
                    }
                }

                // 快照当前 Buff 实例列表，防止周期结算或移除期间修改集合。
                var instances = new List<BattleBuffInstanceState>(actor.Features.Buffs);
                foreach (var instance in instances)
                {
                    if (!actor.Alive || actor.Features.Find(instance.InstanceId) == null)
                    {
                        continue;
                    }

                    // 轨道 B 周期先于同信号到期执行（与轨道 A 同刻 Tick 先于 Expire 一致）。
                    if (instance.RemainingTicks > 0
                        && instance.RemainingSignalTickInterval.HasValue
                        && instance.Definition.TickSchedule.Mode == BattleDurationMode.LifecycleSignal
                        && signal.Matches(instance.Definition.TickSchedule.SignalKind, actorId, team))
                    {
                        instance.RemainingSignalTickInterval = instance.RemainingSignalTickInterval.Value - 1;
                        if (instance.RemainingSignalTickInterval.Value <= 0)
                        {
                            var previousWork = context.Work;
                            if (context.Work == null)
                            {
                                context.Work = new BattleWorkBudget(
                                    "signal-tick:" + signal.Kind + ":" + instance.InstanceId + ":" + context.At,
                                    context.Initial.Definition.Version);
                            }

                            Tick(context, actorId, instance.InstanceId, events);
                            context.Work = previousWork;
                        }
                    }

                    if (!actor.Alive || actor.Features.Find(instance.InstanceId) == null)
                    {
                        continue;
                    }

                    if (instance.RemainingSignalDuration.HasValue
                        && instance.Definition.Duration.Mode == BattleDurationMode.LifecycleSignal
                        && signal.Matches(instance.Definition.Duration.SignalKind, actorId, team))
                    {
                        instance.RemainingSignalDuration = instance.RemainingSignalDuration.Value - 1;
                        if (instance.RemainingSignalDuration.Value <= 0)
                        {
                            Expire(context, actorId, instance.InstanceId, events);
                        }
                    }
                }
            }
        }

        /// <summary>通知排程策略角色属性已变化，供动态速度排序策略决定是否原地重排。</summary>
        private static void NotifyAttributeChanged(
            BattleExecutionContext context,
            int actorId,
            List<BattleEvent> events
        )
        {
            if (context.Phase == BattlePhase.Ended || !context.Data.ActorsById[actorId].Alive)
            {
                return;
            }

            context.SchedulePolicy.OnActorAttributeChanged(
                new BattleScheduleExecutionContextAdapter(context, events),
                actorId
            );
        }

        /// <summary>
        /// 仅替换来源视图的有效属性，保留其资源、位置、Buff、标签、能力和属性修订号。
        /// 周期效果用此视图读取施加层捕获的属性。
        /// </summary>
        internal static ActorViewSnapshot ProjectAttributes(ActorViewSnapshot actor, BattleAttributeValues attributes)
        {
            return new ActorViewSnapshot(
                actor.Definition,
                actor.Position,
                actor.Facing,
                actor.Hp,
                actor.Ep,
                actor.IsDefending,
                actor.ReadyAt,
                actor.CastingActionId,
                actor.CastResolveAt,
                actor.CastGroundTarget,
                actor.CastAbilityId,
                actor.Statuses,
                attributes,
                actor.Buffs,
                actor.Tags,
                actor.Abilities,
                actor.AttributeRevision,
                actor.ContextRules);
        }

        /// <summary>
        /// 时间轴条目数超过角色数乘八再加六十四时，按现有顺序保留仍合法的条目。
        /// </summary>
        internal static void CompactTimeline(BattleExecutionContext context)
        {
            if (context.Data.Entries.Count > context.Data.Actors.Count * 8 + 64)
            {
                context.Data.Entries.RemoveAll(item => !context.Get<BattleTimelineComponent>().IsValid(context, item));
            }
        }

        /// <summary>
        /// 使用序数比较逐项查找标签，找到首个完全相同的名称后返回。
        /// </summary>
        internal static bool Contains(IReadOnlyList<string> names, string name)
        {
            foreach (var candidate in names)
            {
                if (string.Equals(candidate, name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 先捕获待移除实例与角色视图，再移除实例、裁剪资源并追加一次变更事件。
        /// </summary>
        private static void RemoveInstance(
            BattleExecutionContext context,
            BattleActorState actor,
            BattleBuffInstanceState instance,
            string reason,
            List<BattleEvent> events,
            BattleOutcomeOrigin origin = null
        )
        {
            var before = context.Actor(actor.Definition.ActorId);
            var removed = new BattleBuffSnapshot(instance);
            actor.Features.Remove(instance.InstanceId);
            Clamp(actor);
            events.Add(context.Event(new BattleBuffChangedPayload(
                actor.Definition.ActorId,
                before,
                context.Actor(actor.Definition.ActorId),
                removed,
                BattleBuffApplyKind.Applied,
                reason), origin));
            if (!string.Equals(reason, "Death", StringComparison.Ordinal))
            {
                NotifyAttributeChanged(context, actor.Definition.ActorId, events);
            }
        }
    }

    /// <summary>
    /// 冻结一次 Buff 申请、实例变化或来源释放的事件数据，供表现与外部观察者读取。
    /// 实际操作语义由变更分类和原因共同说明。
    /// </summary>
    public sealed class BattleBuffChangedPayload : BattleEventPayload
    {
        /// <summary>本次操作关联的实例快照；申请拒绝或来源释放事件可为空。</summary>
        public BattleBuffSnapshot Buff
        {
            get;
        }

        /// <summary>沿用 Buff 申请结果分类；移除和释放事件需结合原因解释。</summary>
        public BattleBuffApplyKind Change
        {
            get;
        }

        /// <summary>本次申请、替换、移除、到期、死亡清理或来源释放的诊断原因。</summary>
        public string Reason
        {
            get;
        }

        /// <summary>
        /// 以同一角色作为事件来源和目标，保存调用方捕获的前后视图与实例信息。
        /// </summary>
        internal BattleBuffChangedPayload(
            int actorId,
            ActorViewSnapshot before,
            ActorViewSnapshot after,
            BattleBuffSnapshot buff,
            BattleBuffApplyKind change,
            string reason
        )
            : base(BattleEventKind.BuffChanged, actorId, actorId, before, after, diagnostic: reason)
        {
            Buff = buff;
            Change = change;
            Reason = reason;
        }
    }
}
