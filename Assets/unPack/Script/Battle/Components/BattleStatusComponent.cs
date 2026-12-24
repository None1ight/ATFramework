using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 管理角色身上有限次数的状态实例、周期排程和移除事实，实例进度存放在当前事务角色中。
    /// 每跳先计算效果再更新剩余次数，末跳效果应用后才移除；目标死亡时可由结果组件提前清理。
    /// </summary>
    internal sealed class BattleStatusComponent : IBattleWorldComponent
    {
        /// <summary>
        /// 为受控施加结果创建独立状态实例，分配全场实例 ID，并从当前 AT 排程第一跳。
        /// 同定义状态不会合并或刷新，层数在效果校验阶段已确认；本方法再次限制角色总实例数。
        /// 到期 AT 为当前 AT 加周期乘次数，所有整数时间运算溢出都使所属事务失败。
        /// </summary>
        /// <param name="context">当前效果落地事务。</param>
        /// <param name="sourceId">施加者 ID，后续周期继续沿用该来源。</param>
        /// <param name="targetId">承载新实例的存活目标 ID。</param>
        /// <param name="outcome">已通过类型、状态 ID 和层数校验的施加结果。</param>
        /// <param name="abilityId">施加能力 ID，用于追溯周期和移除事实。</param>
        /// <param name="events">当前步骤的有序事实列表。</param>
        /// <param name="origin">可选的实际效果归属，在施加事件发布时复制。</param>
        /// <exception cref="InvalidOperationException">角色已有状态实例数达到本场限制。</exception>
        internal void Apply(
            BattleExecutionContext context,
            int sourceId,
            int targetId,
            BattleApplyStatusOutcome outcome,
            string abilityId,
            List<BattleEvent> events,
            BattleOutcomeOrigin origin = null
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
                BattleTimelinePriority.PeriodicTick,
                0,
                BattleTimelineEntryKind.StatusTick,
                targetId,
                0,
                instanceId: status.InstanceId
            );
            events.Add(
                context.Event(
                    new BattleStatusChangedPayload(
                        BattleEventKind.StatusApplied,
                        status.View(),
                        before,
                        context.Actor(targetId),
                        abilityId
                    ),
                    origin
                )
            );
        }

        /// <summary>
        /// 消费已通过有效性检查的周期条目，先用递减前的状态快照计算本跳结果。
        /// 再更新次数和下一跳 AT、记录 StatusTicked，随后应用结果并处理可能的死亡。
        /// 若目标仍存活且实例仍存在，末跳移除，否则排下一跳；来源死亡不会单独中止目标状态。
        /// </summary>
        /// <param name="context">当前时间轴推进事务，其 AT 已移动到本跳 AT。</param>
        /// <param name="targetId">持有该实例的目标角色 ID。</param>
        /// <param name="instanceId">有效 StatusTick 条目引用的状态实例 ID。</param>
        /// <param name="events">当前周期步骤的有序事实列表。</param>
        /// <exception cref="InvalidOperationException">有效条目引用的状态实例已经缺失。</exception>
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
            // 处理器看到的是本跳递减之前的 RemainingTicks；事件则记录推进后的周期进度。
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
            // 本跳伤害可能在 ApplyOutcomes 内触发死亡清理，实例已被移除时不能再次到期或续排。
            if (!target.Alive || !target.Statuses.Contains(status))
            {
                return;
            }

            // 剩余次数归零不跳过刚计算的效果，最后一跳完成后才发出移除事实。
            if (status.RemainingTicks == 0)
            {
                Remove(context, targetId, status, events);
            }
            else
            {
                context.Get<BattleTimelineComponent>().AddEntry(
                    context,
                    status.NextTickAt.Value,
                    BattleTimelinePriority.PeriodicTick,
                    0,
                    BattleTimelineEntryKind.StatusTick,
                    targetId,
                    0,
                    instanceId: instanceId
                );
            }
        }

        /// <summary>
        /// 按实例列表当前顺序移除目标的全部状态，供批末死亡清理使用。
        /// 先复制实例列表再遍历，允许 Remove 同时修改原列表；遗留周期条目随后自然失效。
        /// </summary>
        internal void RemoveAll(BattleExecutionContext context, int targetId, List<BattleEvent> events)
        {
            foreach (var status in new List<BattleStatusState>(context.Data.ActorsById[targetId].Statuses))
            {
                Remove(context, targetId, status, events);
            }
        }

        /// <summary>
        /// 在当前角色的状态列表中按实例 ID 定位可变实例，供本次周期推进立即使用。
        /// </summary>
        /// <returns>匹配实例；已移除或不属于此角色时为 null。</returns>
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

        /// <summary>
        /// 捕获移除前的角色与状态快照，从当前角色列表移除实例后产出 StatusExpired。
        /// 自然末跳与死亡清理共用同一种移除事实；此处不删除时间轴中的旧周期条目。
        /// </summary>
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
