using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>有限状态实例与周期的所有者；周期先计算再变更剩余次数，准确执行末跳后到期。</summary>
    internal sealed class BattleStatusComponent : IBattleWorldComponent
    {
        internal void Apply(
            BattleExecutionContext context,
            int sourceId,
            int targetId,
            BattleApplyStatusOutcome outcome,
            string abilityId,
            List<BattleEvent> events
        )
        {
            var target = context.Data.ActorsById[targetId];
            if (target.Statuses.Count >= BattleContentValidator.MaxStatusesPerActor)
            {
                throw new InvalidOperationException("角色状态实例超过上限");
            }

            var definition = context.Initial.Definition.GetStatus(outcome.StatusId);
            var before = context.Actor(targetId);
            context.Data.StatusSequence = checked(context.Data.StatusSequence + 1);
            var status = new BattleStatusState
            {
                InstanceId = context.Data.StatusSequence,
                AppliedAt = context.At,
                Definition = definition,
                SourceActorId = sourceId,
                TargetActorId = targetId,
                Stacks = outcome.Stacks,
                RemainingTicks = definition.TickCount,
                NextTickAt = checked(context.At + definition.IntervalAt),
                ExpiresAt = checked(context.At + checked(definition.IntervalAt * definition.TickCount)),
                AbilityId = abilityId
            };
            target.Statuses.Add(status);
            context.Get<BattleTimelineComponent>().AddEntry(
                context,
                status.NextTickAt.Value,
                BattleTimelineKind.StatusTick,
                targetId,
                null,
                0,
                status.InstanceId
            );
            events.Add(
                context.Event(
                    new BattleStatusChangedPayload(
                        BattleEventKind.StatusApplied,
                        status.View(),
                        before,
                        context.Actor(targetId),
                        abilityId
                    )
                )
            );
        }

        internal void Advance(BattleExecutionContext context, int targetId, long instanceId, List<BattleEvent> events)
        {
            var target = context.Data.ActorsById[targetId];
            var status = Find(target, instanceId);
            if (status == null)
            {
                throw new InvalidOperationException("有效状态条目缺少状态实例");
            }

            var outcomes = context.Get<BattleEffectComponent>().ResolveStatus(
                context,
                status.View(),
                status.Definition,
                status.AbilityId
            );
            var before = context.Actor(targetId);
            status.RemainingTicks--;
            status.NextTickAt = status.RemainingTicks > 0 ? checked(context.At + status.Definition.IntervalAt) : (long?)null;
            events.Add(
                context.Event(
                    new BattleStatusChangedPayload(
                        BattleEventKind.StatusTicked,
                        status.View(),
                        before,
                        context.Actor(targetId),
                        status.AbilityId
                    )
                )
            );
            context.Get<BattleResolutionComponent>().ApplyOutcomes(
                context,
                status.SourceActorId,
                status.AbilityId,
                outcomes,
                events
            );
            if (!target.Alive || !target.Statuses.Contains(status))
            {
                return;
            }

            if (status.RemainingTicks == 0)
            {
                Remove(context, targetId, status, events);
            }
            else
            {
                context.Get<BattleTimelineComponent>().AddEntry(
                    context,
                    status.NextTickAt.Value,
                    BattleTimelineKind.StatusTick,
                    targetId,
                    null,
                    0,
                    instanceId
                );
            }
        }

        internal void RemoveAll(BattleExecutionContext context, int targetId, List<BattleEvent> events)
        {
            foreach (var status in new List<BattleStatusState>(context.Data.ActorsById[targetId].Statuses))
            {
                Remove(context, targetId, status, events);
            }
        }

        private static BattleStatusState Find(BattleActorState actor, long instanceId)
        {
            foreach (var status in actor.Statuses)
            {
                if (status.InstanceId == instanceId)
                {
                    return status;
                }
            }

            return null;
        }

        private static void Remove(
            BattleExecutionContext context,
            int targetId,
            BattleStatusState status,
            List<BattleEvent> events
        )
        {
            var before = context.Actor(targetId);
            var snapshot = status.View();
            context.Data.ActorsById[targetId].Statuses.Remove(status);
            events.Add(
                context.Event(
                    new BattleStatusChangedPayload(
                        BattleEventKind.StatusExpired,
                        snapshot,
                        before,
                        context.Actor(targetId),
                        status.AbilityId
                    )
                )
            );
        }
    }
}
