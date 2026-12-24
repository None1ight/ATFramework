using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// AT 排程策略的轻量状态容器；AT 模式排程事实均在有序时间轴与角色 ReadyAt 中表达。
    /// </summary>
    public sealed class AtScheduleState : IBattleScheduleState
    {
        /// <summary>AT 策略无额外可变字段，返回独立实例以遵守 Clone 契约。</summary>
        public IBattleScheduleState Clone()
        {
            return new AtScheduleState();
        }
    }

    /// <summary>
    /// 默认的连续空间 AT 时间轴排程策略：
    /// 保留原有速度折算（向上取整至少 1 AT）、先制领队立即就绪、移动基础 AT 合并恢复、
    /// 同刻度按 CastComplete → StatusTick/BuffTick → BuffExpire → ActorReady 排序的完整行为。
    /// </summary>
    public sealed class AtSchedulePolicy : IBattleSchedulePolicy
    {
        /// <summary>共享的无状态默认 AT 排程策略实例。</summary>
        public static AtSchedulePolicy Instance { get; } = new AtSchedulePolicy();

        /// <inheritdoc/>
        public string PolicyId => "AT";

        /// <inheritdoc/>
        public IBattleScheduleState CreateInitialState(BattleInitialSnapshot initial)
        {
            return new AtScheduleState();
        }

        /// <inheritdoc/>
        public void Initialize(IBattleScheduleExecutionContext context)
        {
            var initial = context.Initial;
            foreach (var source in initial.Actors)
            {
                var actor = context.Actor(source.ActorId);
                if (!actor.IsAlive)
                {
                    continue;
                }

                // 先制领队在初始 AT 立即就绪；其余角色优先用显式 ReadyAt，否则按初始基础 AT 折算速度。
                long readyAt;
                if (initial.Opening == BattleOpening.Preemptive && source.ActorId == initial.LeaderActorId)
                {
                    readyAt = initial.At;
                }
                else if (source.ReadyAt.HasValue)
                {
                    readyAt = source.ReadyAt.Value;
                }
                else
                {
                    var initialReadyCostAt = BattleMath.SpeedAdjusted(
                        context.Rules.InitialReadyBase,
                        actor.Attributes.Speed
                    );
                    readyAt = checked(initial.At + initialReadyCostAt);
                }

                context.ScheduleActorReady(actor.ActorId, readyAt, sortKey: 0, actionId: null);
            }
        }

        /// <inheritdoc/>
        public BattleSchedulePreview PreviewAction(
            IBattleScheduleReadContext context,
            ActorViewSnapshot actor,
            BattleAbilityDefinition ability,
            double pathLengthMetres
        )
        {
            // 移动米数先按每米基础 AT 向上取整，再与恢复基础 AT 合并后按角色速度折算。
            // 延迟行动的恢复从落地 AT 开始计算，立即行动则从当前 AT 开始。
            var movementBaseAt = BattleMath.CheckedCeiling(pathLengthMetres * context.Rules.MovementAtPerMetre);
            long? resolveAt = ability.Timing.IsDelayed
                ? checked(context.CurrentTick + BattleMath.SpeedAdjusted(ability.Timing.CastAt, actor.Attributes.Speed))
                : (long?)null;
            var nextReadyAt = checked(
                (resolveAt ?? context.CurrentTick) + BattleMath.SpeedAdjusted(
                    checked(ability.Timing.RecoveryAt + movementBaseAt),
                    actor.Attributes.Speed
                )
            );
            var scheduleCost = checked(nextReadyAt - context.CurrentTick);
            return new BattleSchedulePreview(
                movementBaseAt,
                resolveAt,
                nextReadyAt,
                scheduleCost,
                "AT " + nextReadyAt
            );
        }

        /// <inheritdoc/>
        public void OnActorReady(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry)
        {
            var actor = context.Actor(actorId);
            if (actor.CastingActionId.HasValue)
            {
                throw new InvalidOperationException("角色仍吟唱时获得就绪权");
            }

            if (actor.IsDefending)
            {
                context.ClearActorDefense(actorId);
            }

            context.OpenDecisionWindow(
                BattleWindowCommitMode.ImmediateSingle,
                new[] { actorId },
                allowEndWindow: false,
                label: "AT " + context.CurrentTick
            );
        }

        /// <inheritdoc/>
        public void OnImmediateAction(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry)
        {
            var actor = context.Actor(actorId);
            if (!actor.IsAlive)
            {
                return;
            }

            if (actor.IsDefending)
            {
                context.ClearActorDefense(actorId);
            }

            context.OpenDecisionWindow(
                BattleWindowCommitMode.ImmediateSingle,
                new[] { actorId },
                allowEndWindow: false,
                label: string.IsNullOrEmpty(entry.Tag) ? "Immediate" : entry.Tag
            );
        }

        /// <inheritdoc/>
        public void OnActionCommitted(
            IBattleScheduleExecutionContext context,
            int actorId,
            BattleAbilityDefinition ability,
            long actionId,
            double pathLengthMetres,
            BattleSchedulePreview preview
        )
        {
            if (context.Phase == BattlePhase.Ended)
            {
                return;
            }

            // 广播个人行动结束信号，使订阅 TurnEnd 的轨道 B Buff 也可在 AT 制下生效。
            context.EmitSignal(new BattleLifecycleSignal(BattleLifecycleSignalKind.TurnEnd, actorId: actorId));

            if (context.Phase != BattlePhase.Ended && context.Actor(actorId).IsAlive && preview.NextReadyTick.HasValue)
            {
                context.ScheduleActorReady(actorId, preview.NextReadyTick.Value, sortKey: 0, actionId: actionId);
            }
        }

        /// <inheritdoc/>
        public void OnWindowEnded(IBattleScheduleExecutionContext context, int actorId)
        {
            throw new InvalidOperationException("AT 策略不支持显式 EndWindow");
        }

        /// <inheritdoc/>
        public void OnBatchIntentCollected(
            IBattleScheduleExecutionContext context,
            BattleActionIntent intent,
            BattleAbilityDefinition ability
        )
        {
            throw new InvalidOperationException("AT 策略不支持 CollectBatch 窗口");
        }

        /// <inheritdoc/>
        public void OnSignalEmitted(IBattleScheduleExecutionContext context, BattleLifecycleSignal signal)
        {
            // AT 策略无大回合或阶段切换逻辑；信号已由时间轴组件分发至轨道 B Buff/冷却。
        }

        /// <inheritdoc/>
        public void OnActorAttributeChanged(IBattleScheduleExecutionContext context, int actorId)
        {
            // AT 策略遵循既有规则：速度变化仅影响后续新建排程，不改写已建立的 ReadyAt。
        }

        /// <inheritdoc/>
        public void OnActorDied(IBattleScheduleExecutionContext context, int actorId)
        {
            // AT 策略中角色死亡清理已由 BattleActorComponent.ClearOnDeath 递增 ReadyGeneration 完成。
        }

        /// <inheritdoc/>
        public bool TryInsertImmediate(
            IBattleScheduleExecutionContext context,
            int actorId,
            long? actionId = null,
            string tag = ""
        )
        {
            if (!context.TryActor(actorId, out var actor) || !actor.IsAlive)
            {
                return false;
            }

            context.ScheduleImmediate(actorId, context.CurrentTick, sortKey: 0, actionId: actionId, tag: tag);
            return true;
        }

        /// <inheritdoc/>
        public bool TryAdjustProgress(IBattleScheduleExecutionContext context, int actorId, long deltaOrBp)
        {
            if (!context.TryActor(actorId, out var actor) || !actor.IsAlive || !actor.ReadyAt.HasValue)
            {
                return false;
            }

            var adjusted = checked(actor.ReadyAt.Value + deltaOrBp);
            if (adjusted < context.CurrentTick)
            {
                adjusted = context.CurrentTick;
            }

            context.ScheduleActorReady(actorId, adjusted, sortKey: 0, actionId: null, tag: "adjust-progress");
            return true;
        }

        /// <inheritdoc/>
        public IReadOnlyList<BattleTurnOrderEntry> BuildTurnOrderPreview(
            IBattleScheduleReadContext context,
            int maxEntries = 32
        )
        {
            var valid = context.ValidEntries();
            var limit = maxEntries > 0 ? Math.Min(valid.Count, maxEntries) : valid.Count;
            var result = new List<BattleTurnOrderEntry>(limit);
            for (var index = 0; index < limit; index++)
            {
                var entry = valid[index];
                result.Add(
                    new BattleTurnOrderEntry(
                        entry.OwnerId,
                        entry.Kind,
                        entry.Tick,
                        entry.SortKey,
                        "AT " + entry.Tick,
                        groupIndex: 0,
                        actionId: entry.ActionId,
                        instanceId: entry.InstanceId
                    )
                );
            }

            return result;
        }
    }
}
