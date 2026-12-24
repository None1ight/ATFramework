using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 维护广义有序五元组时间轴并逐条推进，统一驱动插队、施法完成、状态/Buff 周期、到期、决策与阶段信号。
    /// 主刻度严格单调递增；同刻度按 Priority → SortKey → OwnerId → CreationSequence 确定性排序。
    /// 已取消条目保留到过滤或弹出时惰性丢弃，组件不保存自己的排程副本。
    /// </summary>
    internal sealed class BattleTimelineComponent : IBattleWorldComponent
    {
        /// <summary>
        /// 为角色写入下一次绝对就绪刻度并递增就绪代数，再追加携带该代数的新 ActorReady 条目。
        /// 旧条目不必逐个删除，后续有效性检查会通过代数和刻度同时识别它们。
        /// </summary>
        internal void ScheduleReady(
            BattleExecutionContext context,
            int actorId,
            long tick,
            long? actionId,
            long sortKey = 0,
            string tag = ""
        )
        {
            var generation = context.Get<BattleActorComponent>().SetReady(context, actorId, tick);
            AddEntry(
                context,
                tick,
                BattleTimelinePriority.Decision,
                sortKey,
                BattleTimelineEntryKind.ActorReady,
                actorId,
                generation,
                actionId: actionId,
                tag: tag
            );
        }

        /// <summary>
        /// 分配全场递增创建序号，把一条不可变的广义时间轴条目加入当前事务的条目列表。
        /// </summary>
        internal void AddEntry(
            BattleExecutionContext context,
            long tick,
            int priority,
            long sortKey,
            BattleTimelineEntryKind kind,
            int ownerId,
            long generation = 0,
            long? actionId = null,
            long? instanceId = null,
            BattleLifecycleSignalKind signalKind = BattleLifecycleSignalKind.None,
            BattleTeam? signalTeam = null,
            string tag = ""
        )
        {
            context.Data.CreationSequence = checked(context.Data.CreationSequence + 1);
            context.Data.Entries.Add(
                new BattleTimelineEntry(
                    tick,
                    priority,
                    sortKey,
                    kind,
                    ownerId,
                    context.Data.CreationSequence,
                    generation,
                    actionId,
                    instanceId,
                    signalKind,
                    signalTeam,
                    tag
                )
            );
        }

        /// <summary>
        /// 委托当前只读上下文核对条目的存活、时间、身份及代次有效性。
        /// </summary>
        internal bool IsValid(BattleReadContext context, BattleTimelineEntry entry)
        {
            return context.IsTimelineEntryValid(entry);
        }

        /// <summary>
        /// 广播一条标准生命周期信号：依次推进轨道 B 的 Buff 周期/到期与反应冷却、信号驱动的延迟蓄力、
        /// 检查胜负，并在战斗未结束时通知排程策略推进下一阶段。
        /// </summary>
        internal void EmitSignal(
            BattleExecutionContext context,
            BattleLifecycleSignal signal,
            List<BattleEvent> events
        )
        {
            if (signal == null || signal.Kind == BattleLifecycleSignalKind.None || context.Phase == BattlePhase.Ended)
            {
                return;
            }

            BattleFeatureRuntime.OnSignal(context, signal, events);
            if (context.Get<BattleResolutionComponent>().CheckVictory(context, events))
            {
                return;
            }

            // 推进轨道 B（信号驱动）的延迟蓄力落地。
            foreach (var actor in context.Data.Actors)
            {
                if (!actor.Alive || actor.Cast == null || !actor.Cast.RemainingCastSignals.HasValue)
                {
                    continue;
                }

                var actorId = actor.Definition.ActorId;
                if (!signal.Matches(actor.Cast.CastSignalKind, actorId, actor.Definition.Team))
                {
                    continue;
                }

                actor.Cast.RemainingCastSignals = actor.Cast.RemainingCastSignals.Value - 1;
                if (actor.Cast.RemainingCastSignals.Value <= 0)
                {
                    context.Get<BattleActionComponent>().CompleteCast(context, actorId, events);
                    if (context.Get<BattleResolutionComponent>().CheckVictory(context, events))
                    {
                        return;
                    }
                }
            }

            if (context.Phase != BattlePhase.Ended)
            {
                context.SchedulePolicy.OnSignalEmitted(
                    new BattleScheduleExecutionContextAdapter(context, events),
                    signal
                );
            }
        }

        /// <summary>
        /// 对候选时间轴按五元组排序，丢弃开头失效条目，消费第一个有效条目并单调推进主刻度。
        /// 只处理这一个条目，随后递增修订并形成步骤批次。
        /// </summary>
        internal BattleStep Advance(BattleExecutionContext context)
        {
            var pendingEntries = context.Data.Entries;
            pendingEntries.Sort(BattleTimelineEntry.Compare);
            BattleTimelineEntry currentEntry = null;
            while (pendingEntries.Count != 0)
            {
                var nextEntry = pendingEntries[0];
                pendingEntries.RemoveAt(0);
                if (IsValid(context, nextEntry))
                {
                    currentEntry = nextEntry;
                    break;
                }
            }

            if (currentEntry == null)
            {
                throw new InvalidOperationException("存活战斗没有有效时间轴条目");
            }

            if (currentEntry.Tick < context.At)
            {
                throw new InvalidOperationException("有效时间轴倒退");
            }

            context.Data.At = currentEntry.Tick;
            context.Data.LastCombatFacts = Array.Empty<BattleCombatFact>();
            context.Work = new BattleWorkBudget(
                currentEntry.Kind + ":" + currentEntry.CreationSequence + ":" + context.At,
                context.Initial.Definition.Version
            );

            var events = new List<BattleEvent>();
            long? actionId = null;
            var scheduleContext = new BattleScheduleExecutionContextAdapter(context, events);

            switch (currentEntry.Kind)
            {
                case BattleTimelineEntryKind.ActorReady:
                    context.SchedulePolicy.OnActorReady(scheduleContext, currentEntry.OwnerId, currentEntry);
                    break;
                case BattleTimelineEntryKind.Immediate:
                    context.SchedulePolicy.OnImmediateAction(scheduleContext, currentEntry.OwnerId, currentEntry);
                    break;
                case BattleTimelineEntryKind.CastComplete:
                    actionId = context.Get<BattleActionComponent>().CompleteCast(context, currentEntry.OwnerId, events);
                    context.Get<BattleResolutionComponent>().CheckVictory(context, events);
                    break;
                case BattleTimelineEntryKind.StatusTick:
                    context.Random = context.Data.Random.ReserveContext();
                    context.Get<BattleStatusComponent>().Advance(
                        context,
                        currentEntry.OwnerId,
                        currentEntry.InstanceId.Value,
                        events
                    );
                    context.Get<BattleResolutionComponent>().CheckVictory(context, events);
                    break;
                case BattleTimelineEntryKind.BuffTick:
                    BattleFeatureRuntime.Tick(context, currentEntry.OwnerId, currentEntry.InstanceId.Value, events);
                    context.Get<BattleResolutionComponent>().CheckVictory(context, events);
                    break;
                case BattleTimelineEntryKind.BuffExpire:
                    BattleFeatureRuntime.Expire(context, currentEntry.OwnerId, currentEntry.InstanceId.Value, events);
                    context.Get<BattleResolutionComponent>().CheckVictory(context, events);
                    break;
                case BattleTimelineEntryKind.BatchAction:
                    actionId = context.Get<BattleActionComponent>().ExecuteBatchAction(
                        context,
                        currentEntry.InstanceId.Value,
                        events
                    );
                    context.Get<BattleResolutionComponent>().CheckVictory(context, events);
                    break;
                case BattleTimelineEntryKind.LifecycleSignal:
                    var signalActorId = currentEntry.SignalKind == BattleLifecycleSignalKind.TurnStart
                        || currentEntry.SignalKind == BattleLifecycleSignalKind.TurnEnd
                        ? currentEntry.OwnerId
                        : (int?)null;
                    EmitSignal(
                        context,
                        new BattleLifecycleSignal(
                            currentEntry.SignalKind,
                            signalActorId,
                            currentEntry.SignalTeam,
                            round: (int)Math.Min(int.MaxValue, currentEntry.Tick),
                            tag: currentEntry.Tag
                        ),
                        events
                    );
                    break;
                default:
                    throw new InvalidOperationException("未知有效时间轴种类: " + currentEntry.Kind);
            }

            context.Data.Revision = checked(context.Data.Revision + 1);
            return context.Step(context.Publish(actionId, events));
        }
    }
}
