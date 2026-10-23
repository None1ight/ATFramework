using System;
using ATFramework.Battle;
using QFramework;

namespace ATFramework.Application
{
    public enum BattleSessionPhase { Unbound, Ready, Active, Playing, Ended, Faulted }
    public enum BattlePlaybackStatus { Completed, Cancelled, TimedOut, Faulted }

    /// <summary>Unity implements this port. Completion is observation, never a damage command.</summary>
    public interface IBattlePlayback
    {
        void Play(long sessionId, BattleEventBatch batch, Action<BattlePlaybackStatus> completed);
        void Cancel();
        void SetPaused(bool paused);
    }

    public sealed class BattleSessionReply
    {
        public bool Accepted { get; }
        public string Reason { get; }
        public SubmitResult Submission { get; }
        public BattlePreview Preview { get; }
        public BattleActionIntent Intent { get; }
        public BattleSessionReply(bool accepted, string reason = "", SubmitResult submission = null, BattlePreview preview = null,
            BattleActionIntent intent = null)
        { Accepted = accepted; Reason = reason ?? ""; Submission = submission; Preview = preview; Intent = intent; }
    }

    /// <summary>Application contract; concrete QF system is registered by the HotUpdate entry.</summary>
    public interface IBattleSessionSystem : ISystem
    {
        long SessionId { get; }
        long BindingId { get; }
        BattleSessionPhase Phase { get; }
        bool IsPaused { get; }
        string Diagnostic { get; }
        BattleViewSnapshot Snapshot { get; }
        BattleEventBatch PendingBatch { get; }
        BattleInitialSnapshot InitialSnapshot { get; }
        event Action Changed;
        void Bind(IBattleSpace space, IBattlePlayback playback, IBattleDecisionPlanner decisionPlanner = null,
            BattleEffectRegistry effects = null);
        BattleSessionReply Begin(BattleInitialSnapshot initial);
        BattleSessionReply Evaluate(long expectedSessionId, BattleActionIntent intent);
        BattleSessionReply Submit(long expectedSessionId, BattleActionIntent intent, BattlePresentedMovement presentedMovement = null);
        BattleSessionReply PlanAi(long expectedSessionId, IBattlePlanningClock clock = null);
        bool Pump(long expectedSessionId);
        BattleSessionReply Retry(long expectedSessionId);
        bool End(long expectedSessionId);
        void Unbind();
        bool SetPaused(long expectedBindingId, bool paused);
        string ExportDiagnostics();
    }

    public sealed class SubmitBattleActionCommand : AbstractCommand<BattleSessionReply>
    {
        private readonly long sessionId;
        private readonly BattleActionIntent intent;
        private readonly BattlePresentedMovement presentedMovement;
        public SubmitBattleActionCommand(long expectedSessionId, BattleActionIntent value, BattlePresentedMovement movement = null)
        { sessionId = expectedSessionId; intent = value; presentedMovement = movement; }
        protected override BattleSessionReply OnExecute()
        {
            var session = this.GetSystem<IBattleSessionSystem>();
            return session == null ? new BattleSessionReply(false, "NotReady") : session.Submit(sessionId, intent, presentedMovement);
        }
    }

    public sealed class EvaluateBattleActionQuery : AbstractQuery<BattleSessionReply>
    {
        private readonly long sessionId;
        private readonly BattleActionIntent intent;
        public EvaluateBattleActionQuery(long expectedSessionId, BattleActionIntent value) { sessionId = expectedSessionId; intent = value; }
        protected override BattleSessionReply OnDo()
        {
            var session = this.GetSystem<IBattleSessionSystem>();
            return session == null ? new BattleSessionReply(false, "NotReady") : session.Evaluate(sessionId, intent);
        }
    }
}
