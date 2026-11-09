using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>逻辑 AT 排程；同 AT 固定为施法完成、状态周期、角色就绪，再按 ActorId 和创建序号排序。</summary>
    internal sealed class BattleTimelineComponent : IBattleWorldComponent
    {
        internal void ScheduleReady(BattleExecutionContext context, int actorId, long at, long? actionId)
        {
            var generation = context.Get<BattleActorComponent>().SetReady(context, actorId, at);
            AddEntry(context, at, BattleTimelineKind.ActorReady, actorId, actionId, generation);
        }

        internal void AddEntry(
            BattleExecutionContext context,
            long at,
            BattleTimelineKind kind,
            int actorId,
            long? actionId,
            long generation,
            long? statusInstanceId = null
        )
        {
            context.Data.CreationSequence = checked(context.Data.CreationSequence + 1);
            context.Data.Timeline.Add(
                new BattleTimelineItem(
                    at,
                    kind,
                    actorId,
                    context.Data.CreationSequence,
                    actionId,
                    generation,
                    statusInstanceId
                )
            );
        }

        internal bool IsValid(BattleReadContext context, BattleTimelineItem entry)
        {
            if (!context.TryActor(entry.ActorId, out var actor) || !actor.IsAlive)
            {
                return false;
            }

            if (entry.Kind == BattleTimelineKind.ActorReady)
            {
                return context.ReadyGeneration(entry.ActorId) == entry.ReadyGeneration && actor.ReadyAt == entry.At;
            }

            if (entry.Kind == BattleTimelineKind.CastComplete)
            {
                return actor.CastingActionId.HasValue && actor.CastingActionId == entry.ActionId && actor.CastResolveAt == entry.At;
            }

            if (entry.Kind == BattleTimelineKind.StatusTick && entry.StatusInstanceId.HasValue)
            {
                foreach (var status in actor.Statuses)
                {
                    if (status.InstanceId == entry.StatusInstanceId.Value)
                    {
                        return status.RemainingTicks > 0 && status.NextTickAt == entry.At;
                    }
                }
            }

            return false;
        }

        internal BattleStep Advance(BattleExecutionContext context)
        {
            var timeline = context.Data.Timeline;
            timeline.Sort(CompareEntries);
            BattleTimelineItem entry = null;
            while (timeline.Count != 0)
            {
                var next = timeline[0];
                timeline.RemoveAt(0);
                if (IsValid(context, next))
                {
                    entry = next;
                    break;
                }
            }

            if (entry == null)
            {
                throw new InvalidOperationException("存活战斗没有有效时间轴条目");
            }

            if (entry.At < context.At)
            {
                throw new InvalidOperationException("有效时间轴倒退");
            }

            context.Data.At = entry.At;
            var events = new List<BattleEvent>();
            long? actionId = null;
            if (entry.Kind == BattleTimelineKind.ActorReady)
            {
                context.Get<BattleActorComponent>().OpenDecision(context, entry.ActorId, events);
            }
            else if (entry.Kind == BattleTimelineKind.CastComplete)
            {
                actionId = context.Get<BattleActionComponent>().CompleteCast(context, entry.ActorId, events);
                context.Get<BattleResolutionComponent>().CheckVictory(context, events);
            }
            else if (entry.Kind == BattleTimelineKind.StatusTick)
            {
                context.Get<BattleStatusComponent>().Advance(
                    context,
                    entry.ActorId,
                    entry.StatusInstanceId.Value,
                    events
                );
                context.Get<BattleResolutionComponent>().CheckVictory(context, events);
            }
            else
            {
                throw new InvalidOperationException("未知有效时间轴种类");
            }

            context.Data.Revision = checked(context.Data.Revision + 1);
            return context.Step(context.Publish(actionId, events));
        }

        internal static int CompareEntries(BattleTimelineItem a, BattleTimelineItem b)
        {
            var comparison = a.At.CompareTo(b.At);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = KindPriority(a.Kind).CompareTo(KindPriority(b.Kind));
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = a.ActorId.CompareTo(b.ActorId);
            return comparison != 0 ? comparison : a.CreationSequence.CompareTo(b.CreationSequence);
        }

        private static int KindPriority(BattleTimelineKind kind)
        {
            switch (kind)
            {
                case BattleTimelineKind.CastComplete:
                    return 0;
                case BattleTimelineKind.StatusTick:
                    return 1;
                case BattleTimelineKind.ActorReady:
                    return 2;
                default:
                    throw new InvalidOperationException("未知时间轴种类");
            }
        }
    }
}
