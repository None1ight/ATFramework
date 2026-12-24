using System;
using ATFramework.Battle;
using QFramework;

namespace ATFramework.Application
{
    /// <summary>会话与表现门禁的生命周期；核心胜负和资源仍以 Runtime 快照为准。</summary>
    public enum BattleSessionPhase
    {
        Unbound,
        Ready,
        Active,
        Playing,
        Ended,
        Faulted
    }

    /// <summary>表现端观察到的批次结束方式；任何结果均不能重新决定战斗事实。</summary>
    public enum BattlePlaybackStatus
    {
        Completed,
        Cancelled,
        TimedOut,
        Faulted
    }

    /// <summary>由 Unity 实现的表现端口；完成回调仅解除播放门禁，不提交伤害或胜负。</summary>
    public interface IBattlePlayback
    {
        /// <summary>观察一个已结算批次；回调可同步发生，会话按会话、绑定与批次身份校验。</summary>
        void Play(long sessionId, BattleEventBatch batch, Action<BattlePlaybackStatus> completed);

        /// <summary>停止当前表现；取消后的迟到回调不能消费后续尝试的批次。</summary>
        void Cancel();

        /// <summary>同步表现端暂停状态，不推进核心时间。</summary>
        void SetPaused(bool paused);
    }

    /// <summary>会话操作的只读回执，可附带核心预览、提交结果或规划意图。</summary>
    public sealed class BattleSessionReply
    {
        /// <summary>本次请求是否被接纳。</summary>
        public bool Accepted { get; }
        /// <summary>拒绝原因或诊断；无说明时为空字符串。</summary>
        public string Reason { get; }
        /// <summary>提交操作产生的核心结果，其他操作为空。</summary>
        public SubmitResult Submission { get; }
        /// <summary>评估操作产生的预览，不直接改写战斗状态。</summary>
        public BattlePreview Preview { get; }
        /// <summary>规划器选择的待提交意图，缺少合法决策时为空。</summary>
        public BattleActionIntent Intent { get; }

        /// <summary>冻结本次回执字段，不持有可写会话状态。</summary>
        public BattleSessionReply(bool accepted, string reason = "", SubmitResult submission = null, BattlePreview preview = null,
            BattleActionIntent intent = null)
        {
            Accepted = accepted;
            Reason = reason ?? "";
            Submission = submission;
            Preview = preview;
            Intent = intent;
        }
    }

    /// <summary>应用层会话契约；HotUpdate 注册实现，内容装配由 Unity 组合根提供。</summary>
    public interface IBattleSessionSystem : ISystem
    {
        /// <summary>每次战斗尝试唯一的会话编号，用于丢弃过期输入与表现回调。</summary>
        long SessionId { get; }
        /// <summary>空间与表现端口的绑定代次；解绑或重绑即改变。</summary>
        long BindingId { get; }
        /// <summary>当前会话和播放门禁状态。</summary>
        BattleSessionPhase Phase { get; }
        /// <summary>暂停期间拒绝推进和新的决策请求。</summary>
        bool IsPaused { get; }
        /// <summary>最近一次拒绝、故障或表现降级说明。</summary>
        string Diagnostic { get; }
        /// <summary>当前 Runtime 发布的不可变快照，未入场或解绑后为空。</summary>
        BattleViewSnapshot Snapshot { get; }
        /// <summary>等待表现端确认的唯一批次。</summary>
        BattleEventBatch PendingBatch { get; }
        /// <summary>本场冻结初态；Retry 使用相同输入，不读取当前配置。</summary>
        BattleInitialSnapshot InitialSnapshot { get; }
        /// <summary>当前 Run 的冻结尝试；旧独立战斗为空。其 Runtime 就是会话推进的唯一实例。</summary>
        RunEncounter RunEncounter { get; }
        /// <summary>会话状态发布后的同步通知；重入后旧调用必须重新检查身份。</summary>
        event Action Changed;

        /// <summary>解绑旧端口并接纳新端口；若有旧 Run 尝试则先显式 Abandon。</summary>
        void Bind(IBattleSpace space, IBattlePlayback playback, IBattleDecisionPlanner decisionPlanner = null,
            BattleEffectRegistry effects = null, IBattleSchedulePolicy schedulePolicy = null);

        /// <summary>兼容独立战斗入口，由会话创建 Runtime，不参与 Run 持久资源交接。</summary>
        BattleSessionReply Begin(BattleInitialSnapshot initial);

        /// <summary>从冻结 Run 目录捕获新遭遇；可提供同目录定义的现场部署与开局，不重新读取内容。</summary>
        BattleSessionReply Begin(RunState run, string encounterId, BattleInitialSnapshot deployment = null);

        /// <summary>按会话身份评估意图，只读取同一 Runtime，不推进时间。</summary>
        BattleSessionReply Evaluate(long expectedSessionId, BattleActionIntent intent);

        /// <summary>向同一 Runtime 提交意图；可携带与当前快照一致的已表现移动。</summary>
        BattleSessionReply Submit(long expectedSessionId, BattleActionIntent intent, BattlePresentedMovement presentedMovement = null);

        /// <summary>只为当前敌方决策窗口生成意图；仍需显式提交。</summary>
        BattleSessionReply PlanAi(long expectedSessionId, IBattlePlanningClock clock = null);

        /// <summary>在无待播批次时显式推进一次 Runtime，并发布结果给表现端。</summary>
        bool Pump(long expectedSessionId);

        /// <summary>仅允许失败终局重试；Run 路径保留冻结输入并更换尝试凭证。</summary>
        BattleSessionReply Retry(long expectedSessionId);

        /// <summary>结束精确当前会话并解绑；不会隐式执行胜利持久化。</summary>
        bool End(long expectedSessionId);

        /// <summary>废弃当前 Run 尝试并释放端口；胜利回写需先由 Run 显式接纳。</summary>
        void Unbind();

        /// <summary>只对精确当前绑定同步暂停状态。</summary>
        bool SetPaused(long expectedBindingId, bool paused);

        /// <summary>导出有限长度的诊断轨迹，不作为确定性重放数据。</summary>
        string ExportDiagnostics();
    }

    /// <summary>经 QFramework 命令通道提交带会话身份的意图。</summary>
    public sealed class SubmitBattleActionCommand : AbstractCommand<BattleSessionReply>
    {
        /// <summary>调用者观察到的尝试编号。</summary>
        private readonly long sessionId;
        /// <summary>本次待提交的不可变意图。</summary>
        private readonly BattleActionIntent intent;
        /// <summary>可选已表现移动，仅在与当前快照匹配时采用。</summary>
        private readonly BattlePresentedMovement presentedMovement;

        /// <summary>捕获提交参数；执行时再次校验会话时效。</summary>
        public SubmitBattleActionCommand(long expectedSessionId, BattleActionIntent value, BattlePresentedMovement movement = null)
        {
            sessionId = expectedSessionId;
            intent = value;
            presentedMovement = movement;
        }

        /// <summary>由当前架构解析会话；未注册时返回 NotReady。</summary>
        protected override BattleSessionReply OnExecute()
        {
            var session = this.GetSystem<IBattleSessionSystem>();
            return session == null ? new BattleSessionReply(false, "NotReady") : session.Submit(sessionId, intent, presentedMovement);
        }
    }

    /// <summary>经 QFramework 查询通道读取当前战斗预览。</summary>
    public sealed class EvaluateBattleActionQuery : AbstractQuery<BattleSessionReply>
    {
        /// <summary>调用者观察到的尝试编号。</summary>
        private readonly long sessionId;
        /// <summary>本次待评估的不可变意图。</summary>
        private readonly BattleActionIntent intent;

        /// <summary>捕获评估参数，查询本身不推进核心时间。</summary>
        public EvaluateBattleActionQuery(long expectedSessionId, BattleActionIntent value)
        {
            sessionId = expectedSessionId;
            intent = value;
        }

        /// <summary>由当前架构解析会话并执行只读评估。</summary>
        protected override BattleSessionReply OnDo()
        {
            var session = this.GetSystem<IBattleSessionSystem>();
            return session == null ? new BattleSessionReply(false, "NotReady") : session.Evaluate(sessionId, intent);
        }
    }
}
