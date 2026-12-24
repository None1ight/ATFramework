using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 排程策略的私有可变状态；挂在 BattleWorldData 中，随 Fork 深拷贝以维持同步事务原子性。
    /// </summary>
    public interface IBattleScheduleState
    {
        /// <summary>深拷贝策略私有状态；返回副本的修改不得影响原状态。</summary>
        IBattleScheduleState Clone();
    }

    /// <summary>
    /// 策略对一次合法行动预演出的时间轴落地与下次就绪信息。
    /// </summary>
    public sealed class BattleSchedulePreview
    {
        /// <summary>移动产生的排程代价（AT 制为移动基础 AT，大回合制通常为 0）。</summary>
        public long MovementCost
        {
            get;
        }

        /// <summary>延迟技能预计落地的绝对主刻度；非延迟或信号驱动蓄力时可为空。</summary>
        public long? ResolveTick
        {
            get;
        }

        /// <summary>行动结束后预计下一次就绪的绝对主刻度；持续窗口或未立刻重排时可为空。</summary>
        public long? NextReadyTick
        {
            get;
        }

        /// <summary>用于跨回合制 AI 同分决胜的通用排程代价指标（数值越小越优）。</summary>
        public long ScheduleCost
        {
            get;
        }

        /// <summary>供 UI 预览显示的文本标签。</summary>
        public string DisplayLabel
        {
            get;
        }

        /// <summary>保存本次行动的排程预演结果。</summary>
        public BattleSchedulePreview(
            long movementCost,
            long? resolveTick,
            long? nextReadyTick,
            long scheduleCost = 0,
            string displayLabel = ""
        )
        {
            MovementCost = movementCost;
            ResolveTick = resolveTick;
            NextReadyTick = nextReadyTick;
            ScheduleCost = scheduleCost;
            DisplayLabel = displayLabel ?? "";
        }
    }

    /// <summary>
    /// 暴露给排程策略的只读战斗上下文；不暴露 BattleWorldData 或可写角色对象。
    /// </summary>
    public interface IBattleScheduleReadContext
    {
        /// <summary>本场冻结的开战初始快照与定义。</summary>
        BattleInitialSnapshot Initial { get; }

        /// <summary>本场冻结的战斗规则。</summary>
        BattleRules Rules { get; }

        /// <summary>当前逻辑主刻度。</summary>
        long CurrentTick { get; }

        /// <summary>当前战斗阶段。</summary>
        BattlePhase Phase { get; }

        /// <summary>当前开放的决策窗口；非等待决策阶段为空。</summary>
        BattleDecisionWindow DecisionWindow { get; }

        /// <summary>本数据版本中策略私有的可变状态。</summary>
        IBattleScheduleState ScheduleState { get; }

        /// <summary>读取当前所有角色的不可变快照列表（按 ActorId 升序）。</summary>
        IReadOnlyList<ActorViewSnapshot> Actors();

        /// <summary>读取指定角色的不可变快照。</summary>
        ActorViewSnapshot Actor(int actorId);

        /// <summary>尝试读取指定角色的不可变快照。</summary>
        bool TryActor(int actorId, out ActorViewSnapshot actor);

        /// <summary>读取当前时间轴中全部仍有效的有序条目。</summary>
        IReadOnlyList<BattleTimelineEntry> ValidEntries();
    }

    /// <summary>
    /// 暴露给排程策略的受控写入上下文，仅在当前 Fork 事务内使用。
    /// 策略通过本接口操作时间轴条目、决策窗口与标准信号，不直接修改核心内部集合。
    /// </summary>
    public interface IBattleScheduleExecutionContext : IBattleScheduleReadContext
    {
        /// <summary>
        /// 为角色安排下一次就绪条目，递增 ReadyGeneration 并更新 ReadyAt，同时使该角色旧就绪条目失效。
        /// </summary>
        void ScheduleActorReady(int actorId, long tick, long sortKey = 0, long? actionId = null, string tag = "");

        /// <summary>递增角色 ReadyGeneration 并清空 ReadyAt，使该角色尚未执行的就绪条目失效。</summary>
        void InvalidateActorReady(int actorId);

        /// <summary>追加一条延迟吟唱完成条目。</summary>
        void ScheduleCastComplete(int actorId, long actionId, long tick, long sortKey = 0);

        /// <summary>向有序轴追加一条标准生命周期信号条目。</summary>
        void ScheduleSignal(long tick, int priority, long sortKey, BattleLifecycleSignal signal);

        /// <summary>在指定主刻度以 Immediate 最高优先级插入紧急行动条目。</summary>
        void ScheduleImmediate(int actorId, long tick, long sortKey = 0, long? actionId = null, string tag = "");

        /// <summary>向有序轴追加一条模式 C（CollectBatch）单条执行条目。</summary>
        void ScheduleBatchAction(int actorId, long tick, long sortKey, long batchIntentId, string tag = "");

        /// <summary>将当前校验通过的意图登记为模式 C 暂存条目，返回分配的 batchIntentId。</summary>
        long StoreBatchIntent(BattleActionIntent intent, BattleAbilityDefinition ability);

        /// <summary>移除指定角色尚未执行的模式 C 暂存意图。</summary>
        void DiscardBatchIntentsForActor(int actorId);

        /// <summary>按指定模式开放或刷新决策窗口，分配新的单调递增决策令牌。</summary>
        void OpenDecisionWindow(
            BattleWindowCommitMode mode,
            IReadOnlyList<int> allowedActorIds,
            bool allowEndWindow = false,
            IReadOnlyList<int> submittedActorIds = null,
            string label = ""
        );

        /// <summary>关闭当前决策窗口，将阶段置回 CanAdvance。</summary>
        void CloseDecisionWindow();

        /// <summary>立刻在当前事务中广播一次生命周期信号，驱动订阅该信号的 Buff、吟唱与冷却。</summary>
        void EmitSignal(BattleLifecycleSignal signal);

        /// <summary>解除指定角色上一轮防御姿态并记录对应事实。</summary>
        void ClearActorDefense(int actorId);
    }

    /// <summary>
    /// 可插拔的排程与重排策略接口；实例本身须保持无状态，可变进度全部存于 IBattleScheduleState。
    /// 接入新回合制玩法只需实现此接口并传入 BattleRuntime.Create，无需修改 BattleWorld 核心代码。
    /// </summary>
    public interface IBattleSchedulePolicy
    {
        /// <summary>策略的稳定标识名称（如 "AT"、"Round"）。</summary>
        string PolicyId { get; }

        /// <summary>为本场战斗创建初始策略私有状态。</summary>
        IBattleScheduleState CreateInitialState(BattleInitialSnapshot initial);

        /// <summary>开战初始化后排入首轮时间轴条目（开战已满足胜负时不会调用）。</summary>
        void Initialize(IBattleScheduleExecutionContext context);

        /// <summary>为一次合法行动预演延迟落地时刻、下次就绪时刻与排程代价，不修改状态。</summary>
        BattleSchedulePreview PreviewAction(
            IBattleScheduleReadContext context,
            ActorViewSnapshot actor,
            BattleAbilityDefinition ability,
            double pathLengthMetres
        );

        /// <summary>消费有效 ActorReady 条目时决定如何开放决策窗口（模式 A / B / C）。</summary>
        void OnActorReady(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry);

        /// <summary>消费有效 Immediate 插队条目时决定如何处理（默认开放单人决策窗口或由策略定制）。</summary>
        void OnImmediateAction(IBattleScheduleExecutionContext context, int actorId, BattleTimelineEntry entry);

        /// <summary>一次立即或延迟行动提交并落地后，由策略决定关窗重排或刷新窗口继续。</summary>
        void OnActionCommitted(
            IBattleScheduleExecutionContext context,
            int actorId,
            BattleAbilityDefinition ability,
            long actionId,
            double pathLengthMetres,
            BattleSchedulePreview preview
        );

        /// <summary>模式 B 下玩家主动提交 EndWindow 意图时，由策略广播阶段结束信号并关窗。</summary>
        void OnWindowEnded(IBattleScheduleExecutionContext context, int actorId);

        /// <summary>模式 C（CollectBatch）下收到一名角色的合法意图后暂存，并在全员集齐时统一入轴。</summary>
        void OnBatchIntentCollected(
            IBattleScheduleExecutionContext context,
            BattleActionIntent intent,
            BattleAbilityDefinition ability
        );

        /// <summary>收到有序轴弹出的标准生命周期信号后，由策略推进阶段与下一轮排程。</summary>
        void OnSignalEmitted(IBattleScheduleExecutionContext context, BattleLifecycleSignal signal);

        /// <summary>角色属性（如速度）变化时，由策略决定是否原地重排尚未执行的条目。</summary>
        void OnActorAttributeChanged(IBattleScheduleExecutionContext context, int actorId);

        /// <summary>角色死亡清理后，由策略回收该角色的私有待办、剩余 AP 或未执行批量意图。</summary>
        void OnActorDied(IBattleScheduleExecutionContext context, int actorId);

        /// <summary>在当前主刻度以最高优先级插入紧急行动（如大招插队、1 More、追击）。</summary>
        bool TryInsertImmediate(
            IBattleScheduleExecutionContext context,
            int actorId,
            long? actionId = null,
            string tag = ""
        );

        /// <summary>供拉条、推条或加速效果调整角色排程进度；不支持该语义的策略返回 false。</summary>
        bool TryAdjustProgress(IBattleScheduleExecutionContext context, int actorId, long deltaOrBp);

        /// <summary>输出供 UI 展示的通用行动顺序预览。</summary>
        IReadOnlyList<BattleTurnOrderEntry> BuildTurnOrderPreview(
            IBattleScheduleReadContext context,
            int maxEntries = 32
        );
    }
}
