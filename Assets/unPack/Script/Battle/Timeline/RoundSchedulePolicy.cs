using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 大回合排程策略的私有可变状态；挂在 BattleWorldData.ScheduleState 上随 Fork 深拷贝。
    /// </summary>
    public sealed class RoundScheduleState : IBattleScheduleState
    {
        /// <summary>当前大回合序号（从 1 开始计数，0 表示尚未开局）。</summary>
        public int CurrentRound
        {
            get;
            set;
        }

        /// <summary>当前大回合对应的单调主刻度，所有本回合条目共享同一主刻度并靠 Priority 与 SortKey 排序。</summary>
        public long CurrentRoundTick
        {
            get;
            set;
        }

        /// <summary>本回合尚未执行常规行动的角色集合；角色行动或死亡后移出，用于判定变速是否触发同回合原地重排。</summary>
        public HashSet<int> PendingActorIds
        {
            get;
        } = new HashSet<int>();

        /// <summary>当前开放的决策窗口是否来自紧急插队（如 1 More）；插队行动结束不重复触发常规 TurnEnd。</summary>
        public bool ActiveTurnIsImmediate
        {
            get;
            set;
        }

        /// <inheritdoc/>
        public IBattleScheduleState Clone()
        {
            var copy = new RoundScheduleState
            {
                CurrentRound = CurrentRound,
                CurrentRoundTick = CurrentRoundTick,
                ActiveTurnIsImmediate = ActiveTurnIsImmediate
            };
            foreach (var actorId in PendingActorIds)
            {
                copy.PendingActorIds.Add(actorId);
            }

            return copy;
        }
    }

    /// <summary>
    /// 经典大回合速度序排程策略（参考八方旅人 / P5 节奏）：
    /// 每回合按存活角色当前有效速度降序（SortKey = -Speed）依次行动，回合内速度变化通过 Generation 惰性失效
    /// 在同一主刻度原地重排而不倒退 Tick；支持 TurnStart / TurnEnd / RoundStart / RoundEnd 信号驱动的 Buff 与蓄力，
    /// 以及 1 More 紧急插队（不误扣常规 TurnEnd / RoundEnd 寿命）。
    /// </summary>
    public sealed class RoundSchedulePolicy : IBattleSchedulePolicy
    {
        /// <summary>RoundStart 信号在每回合主刻度上的优先级，早于延迟落地与角色决策，晚于紧急插队。</summary>
        private const int RoundStartPriority = 5;

        /// <summary>无状态默认单例，可供多场大回合战斗安全复用。</summary>
        public static RoundSchedulePolicy Instance
        {
            get;
        } = new RoundSchedulePolicy();

        /// <inheritdoc/>
        public string PolicyId => "Round";

        /// <inheritdoc/>
        public IBattleScheduleState CreateInitialState(BattleInitialSnapshot initial)
        {
            return new RoundScheduleState();
        }

        /// <inheritdoc/>
        public void Initialize(IBattleScheduleExecutionContext context)
        {
            ScheduleNextRound(context);
        }

        /// <inheritdoc/>
        public BattleSchedulePreview PreviewAction(
            IBattleScheduleReadContext context,
            ActorViewSnapshot actor,
            BattleAbilityDefinition ability,
            double pathLengthMetres
        )
        {
            var state = RequireState(context);
            long? resolveTick = null;
            if (ability.Timing.IsDelayed && ability.Timing.Cast.Mode != BattleDurationMode.LifecycleSignal)
            {
                // 兼容复用传统 AT 延迟技能：在大回合模式下于下一回合 CastComplete 优先级落地。
                resolveTick = checked(Math.Max(context.CurrentTick, state.CurrentRoundTick) + 1);
            }

            var nextReadyTick = checked(Math.Max(context.CurrentTick, state.CurrentRoundTick) + 1);
            var scheduleCost = ability.Timing.IsDelayed ? 1L : 0L;
            return new BattleSchedulePreview(
                0,
                resolveTick,
                nextReadyTick,
                scheduleCost,
                "R" + nextReadyTick
            );
        }

        /// <inheritdoc/>
        public void OnActorReady(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry)
        {
            var state = RequireState(context);
            if (!state.PendingActorIds.Remove(actorId))
            {
                return;
            }

            if (!context.TryActor(actorId, out var actor) || !actor.IsAlive || actor.CastingActionId.HasValue)
            {
                return;
            }

            state.ActiveTurnIsImmediate = false;
            context.ClearActorDefense(actorId);
            context.EmitSignal(
                new BattleLifecycleSignal(
                    BattleLifecycleSignalKind.TurnStart,
                    actorId: actorId,
                    team: actor.Team,
                    round: state.CurrentRound,
                    tag: "Round:" + state.CurrentRound
                )
            );

            // TurnStart 信号可能触发周期伤害导致击杀、终局或蓄力状态变化，开窗前需再次核验。
            if (context.Phase == BattlePhase.Ended)
            {
                return;
            }

            if (!context.TryActor(actorId, out var current) || !current.IsAlive || current.CastingActionId.HasValue)
            {
                return;
            }

            context.OpenDecisionWindow(
                BattleWindowCommitMode.ImmediateSingle,
                new[] { actorId },
                allowEndWindow: false,
                label: "Round " + state.CurrentRound
            );
        }

        /// <inheritdoc/>
        public void OnImmediateAction(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry)
        {
            var state = RequireState(context);
            if (!context.TryActor(actorId, out var actor) || !actor.IsAlive || actor.CastingActionId.HasValue)
            {
                return;
            }

            state.ActiveTurnIsImmediate = true;
            context.OpenDecisionWindow(
                BattleWindowCommitMode.ImmediateSingle,
                new[] { actorId },
                allowEndWindow: false,
                label: string.IsNullOrEmpty(entry.Tag) ? "1More" : entry.Tag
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
            var state = RequireState(context);
            context.CloseDecisionWindow();
            if (state.ActiveTurnIsImmediate)
            {
                // 1 More 等额外再动不消费常规回合边界，避免重复扣减 TurnEnd / RoundEnd Buff。
                state.ActiveTurnIsImmediate = false;
                return;
            }

            if (context.TryActor(actorId, out var actor) && actor.IsAlive)
            {
                context.EmitSignal(
                    new BattleLifecycleSignal(
                        BattleLifecycleSignalKind.TurnEnd,
                        actorId: actorId,
                        team: actor.Team,
                        round: state.CurrentRound,
                        tag: "Round:" + state.CurrentRound
                    )
                );
            }
        }

        /// <inheritdoc/>
        public void OnWindowEnded(IBattleScheduleExecutionContext context, int actorId)
        {
            context.CloseDecisionWindow();
        }

        /// <inheritdoc/>
        public void OnBatchIntentCollected(
            IBattleScheduleExecutionContext context,
            BattleActionIntent intent,
            BattleAbilityDefinition ability
        )
        {
            throw new InvalidOperationException("大回合策略不使用批量收集窗口");
        }

        /// <inheritdoc/>
        public void OnSignalEmitted(IBattleScheduleExecutionContext context, BattleLifecycleSignal signal)
        {
            if (signal.Kind == BattleLifecycleSignalKind.RoundEnd && context.Phase != BattlePhase.Ended)
            {
                ScheduleNextRound(context);
            }
        }

        /// <inheritdoc/>
        public void OnActorAttributeChanged(IBattleScheduleExecutionContext context, int actorId)
        {
            var state = RequireState(context);
            if (!state.PendingActorIds.Contains(actorId))
            {
                return;
            }

            if (!context.TryActor(actorId, out var actor) || !actor.IsAlive || actor.CastingActionId.HasValue)
            {
                return;
            }

            // 保持主刻度不变，只递增代数并按最新有效速度写入新的 SortKey，实现同回合原地重排。
            context.ScheduleActorReady(
                actorId,
                state.CurrentRoundTick,
                sortKey: ComputeSortKey(context, state.CurrentRound, actor),
                tag: "Round:" + state.CurrentRound
            );
        }

        /// <inheritdoc/>
        public void OnActorDied(IBattleScheduleExecutionContext context, int actorId)
        {
            var state = RequireState(context);
            state.PendingActorIds.Remove(actorId);
            context.InvalidateActorReady(actorId);
        }

        /// <inheritdoc/>
        public bool TryInsertImmediate(
            IBattleScheduleExecutionContext context,
            int actorId,
            long? actionId = null,
            string tag = ""
        )
        {
            if (!context.TryActor(actorId, out var actor) || !actor.IsAlive || actor.CastingActionId.HasValue)
            {
                return false;
            }

            var state = RequireState(context);
            var tick = Math.Max(context.CurrentTick, state.CurrentRoundTick);
            context.ScheduleImmediate(
                actorId,
                tick,
                sortKey: -(long)actor.Attributes.Speed,
                actionId: actionId,
                tag: string.IsNullOrEmpty(tag) ? "1More" : tag
            );
            return true;
        }

        /// <inheritdoc/>
        public bool TryAdjustProgress(IBattleScheduleExecutionContext context, int actorId, long deltaOrBp)
        {
            return false;
        }

        /// <inheritdoc/>
        public IReadOnlyList<BattleTurnOrderEntry> BuildTurnOrderPreview(
            IBattleScheduleReadContext context,
            int maxEntries = 32
        )
        {
            var limit = Math.Max(0, maxEntries);
            var entries = context.ValidEntries();
            var result = new List<BattleTurnOrderEntry>(Math.Min(limit, entries.Count));
            foreach (var entry in entries)
            {
                if (result.Count >= limit)
                {
                    break;
                }

                if (entry.Kind != BattleTimelineEntryKind.ActorReady
                    && entry.Kind != BattleTimelineEntryKind.Immediate
                    && entry.Kind != BattleTimelineEntryKind.CastComplete)
                {
                    continue;
                }

                var label = entry.Kind == BattleTimelineEntryKind.Immediate
                    ? (string.IsNullOrEmpty(entry.Tag) ? "1More" : entry.Tag)
                    : "R" + entry.Tick;
                result.Add(
                    new BattleTurnOrderEntry(
                        entry.OwnerId,
                        entry.Kind,
                        entry.Tick,
                        entry.SortKey,
                        label,
                        groupIndex: (int)Math.Min(int.MaxValue, entry.Tick),
                        actionId: entry.ActionId,
                        instanceId: entry.InstanceId
                    )
                );
            }

            return result;
        }

        /// <summary>推进大回合编号并把新一轮的 RoundStart、全部存活角色就绪与 RoundEnd 排入同一主刻度。</summary>
        private static void ScheduleNextRound(IBattleScheduleExecutionContext context)
        {
            var state = RequireState(context);
            state.CurrentRound = checked(state.CurrentRound + 1);
            state.CurrentRoundTick = state.CurrentRound == 1
                ? checked(context.CurrentTick + 1)
                : checked(Math.Max(context.CurrentTick, state.CurrentRoundTick) + 1);
            state.PendingActorIds.Clear();
            state.ActiveTurnIsImmediate = false;

            var roundTag = "Round:" + state.CurrentRound;
            context.ScheduleSignal(
                state.CurrentRoundTick,
                RoundStartPriority,
                0,
                new BattleLifecycleSignal(
                    BattleLifecycleSignalKind.RoundStart,
                    round: state.CurrentRound,
                    tag: roundTag
                )
            );

            foreach (var actor in context.Actors())
            {
                if (!actor.IsAlive)
                {
                    continue;
                }

                state.PendingActorIds.Add(actor.ActorId);
                context.ScheduleActorReady(
                    actor.ActorId,
                    state.CurrentRoundTick,
                    sortKey: ComputeSortKey(context, state.CurrentRound, actor),
                    tag: roundTag
                );
            }

            context.ScheduleSignal(
                state.CurrentRoundTick,
                BattleTimelinePriority.Signal,
                0,
                new BattleLifecycleSignal(
                    BattleLifecycleSignalKind.RoundEnd,
                    round: state.CurrentRound,
                    tag: roundTag
                )
            );
        }

        /// <summary>计算同回合动态排序键：有效速度越高 SortKey 越小；首回合先制领队优先行动。</summary>
        private static long ComputeSortKey(IBattleScheduleReadContext context, int round, ActorViewSnapshot actor)
        {
            if (round == 1
                && context.Initial.Opening == BattleOpening.Preemptive
                && actor.ActorId == context.Initial.LeaderActorId)
            {
                return long.MinValue / 2;
            }

            return -(long)actor.Attributes.Speed;
        }

        /// <summary>读取当前事务中的大回合策略私有状态。</summary>
        private static RoundScheduleState RequireState(IBattleScheduleReadContext context)
        {
            if (context.ScheduleState is RoundScheduleState state)
            {
                return state;
            }

            throw new InvalidOperationException("当前排程状态不是 RoundScheduleState");
        }
    }
}
