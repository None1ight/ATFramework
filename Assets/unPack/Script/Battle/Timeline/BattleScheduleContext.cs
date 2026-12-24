using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 模式 C（CollectBatch）收集阶段的暂存意图容器；随 BattleWorldData.Fork 深拷贝，
    /// 集齐入轴后在各自执行槽位重新校验存活、费用、空间与目标。
    /// </summary>
    internal sealed class BattlePendingBatchIntent
    {
        /// <summary>本场分配的唯一暂存意图标识，与时间轴 BatchAction 条目的 InstanceId 对应。</summary>
        internal long BatchIntentId;

        /// <summary>提交意图的角色 ID。</summary>
        internal int ActorId;

        /// <summary>冻结的玩家或 AI 行动意图。</summary>
        internal BattleActionIntent Intent;

        /// <summary>暂存时匹配到的冻结能力定义。</summary>
        internal BattleAbilityDefinition Ability;

        /// <summary>复制容器；内部意图与能力定义不可变，可安全共享。</summary>
        internal BattlePendingBatchIntent Copy()
        {
            return (BattlePendingBatchIntent)MemberwiseClone();
        }
    }

    /// <summary>
    /// 将 BattleReadContext 适配为公开的只读排程上下文，供外部策略安全查询而不暴露内部可变数据。
    /// </summary>
    internal class BattleScheduleReadContextAdapter : IBattleScheduleReadContext
    {
        /// <summary>底层绑定当前数据版本的只读上下文。</summary>
        protected readonly BattleReadContext Inner;

        /// <summary>包装当前只读上下文；实例只限于本次同步调用期间使用。</summary>
        internal BattleScheduleReadContextAdapter(BattleReadContext inner)
        {
            Inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        /// <inheritdoc/>
        public BattleInitialSnapshot Initial => Inner.Initial;

        /// <inheritdoc/>
        public BattleRules Rules => Inner.Rules;

        /// <inheritdoc/>
        public long CurrentTick => Inner.At;

        /// <inheritdoc/>
        public BattlePhase Phase => Inner.Phase;

        /// <inheritdoc/>
        public BattleDecisionWindow DecisionWindow => Inner.DecisionWindow;

        /// <inheritdoc/>
        public IBattleScheduleState ScheduleState => Inner.ScheduleState;

        /// <inheritdoc/>
        public IReadOnlyList<ActorViewSnapshot> Actors()
        {
            return Inner.Actors();
        }

        /// <inheritdoc/>
        public ActorViewSnapshot Actor(int actorId)
        {
            return Inner.Actor(actorId);
        }

        /// <inheritdoc/>
        public bool TryActor(int actorId, out ActorViewSnapshot actor)
        {
            return Inner.TryActor(actorId, out actor);
        }

        /// <inheritdoc/>
        public IReadOnlyList<BattleTimelineEntry> ValidEntries()
        {
            return Inner.ValidEntries();
        }
    }

    /// <summary>
    /// 将 BattleExecutionContext 与当前步骤事件列表适配为受控写入上下文，
    /// 允许策略在 Fork 事务内安全操作时间轴、决策窗口与生命周期信号。
    /// </summary>
    internal sealed class BattleScheduleExecutionContextAdapter : BattleScheduleReadContextAdapter, IBattleScheduleExecutionContext
    {
        /// <summary>底层当前候选事务上下文。</summary>
        private readonly BattleExecutionContext _execution;

        /// <summary>当前步骤的有序事实列表。</summary>
        private readonly List<BattleEvent> _events;

        /// <summary>包装候选执行上下文与事件列表。</summary>
        internal BattleScheduleExecutionContextAdapter(BattleExecutionContext execution, List<BattleEvent> events)
            : base(execution)
        {
            _execution = execution ?? throw new ArgumentNullException(nameof(execution));
            _events = events ?? throw new ArgumentNullException(nameof(events));
        }

        /// <inheritdoc/>
        public void ScheduleActorReady(int actorId, long tick, long sortKey = 0, long? actionId = null, string tag = "")
        {
            _execution.Get<BattleTimelineComponent>().ScheduleReady(_execution, actorId, tick, actionId, sortKey, tag);
        }

        /// <inheritdoc/>
        public void InvalidateActorReady(int actorId)
        {
            _execution.Get<BattleActorComponent>().InvalidateReady(_execution, actorId);
        }

        /// <inheritdoc/>
        public void ScheduleCastComplete(int actorId, long actionId, long tick, long sortKey = 0)
        {
            _execution.Get<BattleTimelineComponent>().AddEntry(
                _execution,
                tick,
                BattleTimelinePriority.CastComplete,
                sortKey,
                BattleTimelineEntryKind.CastComplete,
                actorId,
                generation: 0,
                actionId: actionId
            );
        }

        /// <inheritdoc/>
        public void ScheduleSignal(long tick, int priority, long sortKey, BattleLifecycleSignal signal)
        {
            if (signal == null || signal.Kind == BattleLifecycleSignalKind.None)
            {
                throw new ArgumentException("必须提供有效的生命周期信号", nameof(signal));
            }

            var ownerId = signal.ActorId ?? (signal.Team.HasValue ? -(int)signal.Team.Value - 1 : 0);
            _execution.Get<BattleTimelineComponent>().AddEntry(
                _execution,
                tick,
                priority,
                sortKey,
                BattleTimelineEntryKind.LifecycleSignal,
                ownerId,
                generation: 0,
                signalKind: signal.Kind,
                signalTeam: signal.Team,
                tag: signal.Tag
            );
        }

        /// <inheritdoc/>
        public void ScheduleImmediate(int actorId, long tick, long sortKey = 0, long? actionId = null, string tag = "")
        {
            _execution.Get<BattleTimelineComponent>().AddEntry(
                _execution,
                tick,
                BattleTimelinePriority.Immediate,
                sortKey,
                BattleTimelineEntryKind.Immediate,
                actorId,
                generation: 0,
                actionId: actionId,
                tag: tag
            );
        }

        /// <inheritdoc/>
        public void ScheduleBatchAction(int actorId, long tick, long sortKey, long batchIntentId, string tag = "")
        {
            _execution.Get<BattleTimelineComponent>().AddEntry(
                _execution,
                tick,
                BattleTimelinePriority.BatchAction,
                sortKey,
                BattleTimelineEntryKind.BatchAction,
                actorId,
                generation: 0,
                instanceId: batchIntentId,
                tag: tag
            );
        }

        /// <inheritdoc/>
        public long StoreBatchIntent(BattleActionIntent intent, BattleAbilityDefinition ability)
        {
            if (intent == null || ability == null)
            {
                throw new ArgumentNullException(intent == null ? nameof(intent) : nameof(ability));
            }

            var id = checked(++_execution.Data.BatchIntentSequence);
            _execution.Data.PendingBatchIntents[id] = new BattlePendingBatchIntent
            {
                BatchIntentId = id,
                ActorId = intent.ActorId,
                Intent = intent,
                Ability = ability
            };
            return id;
        }

        /// <inheritdoc/>
        public void DiscardBatchIntentsForActor(int actorId)
        {
            var keys = new List<long>();
            foreach (var pair in _execution.Data.PendingBatchIntents)
            {
                if (pair.Value.ActorId == actorId)
                {
                    keys.Add(pair.Key);
                }
            }

            foreach (var key in keys)
            {
                _execution.Data.PendingBatchIntents.Remove(key);
            }
        }

        /// <inheritdoc/>
        public void OpenDecisionWindow(
            BattleWindowCommitMode mode,
            IReadOnlyList<int> allowedActorIds,
            bool allowEndWindow = false,
            IReadOnlyList<int> submittedActorIds = null,
            string label = ""
        )
        {
            _execution.Get<BattleActorComponent>().OpenDecisionWindow(
                _execution,
                mode,
                allowedActorIds,
                allowEndWindow,
                submittedActorIds,
                label,
                _events
            );
        }

        /// <inheritdoc/>
        public void CloseDecisionWindow()
        {
            _execution.Data.DecisionWindow = null;
            _execution.Data.DecisionActorId = null;
            _execution.Data.DecisionToken = null;
            if (_execution.Data.Phase == BattlePhase.AwaitDecision)
            {
                _execution.Data.Phase = BattlePhase.CanAdvance;
            }
        }

        /// <inheritdoc/>
        public void EmitSignal(BattleLifecycleSignal signal)
        {
            _execution.Get<BattleTimelineComponent>().EmitSignal(_execution, signal, _events);
        }

        /// <inheritdoc/>
        public void ClearActorDefense(int actorId)
        {
            var actor = _execution.Data.ActorsById[actorId];
            if (actor.Defending)
            {
                _execution.Get<BattleActorComponent>().SetDefense(_execution, actorId, false, null, _events);
            }
        }
    }
}
