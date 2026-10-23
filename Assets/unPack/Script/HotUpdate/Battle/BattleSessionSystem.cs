using System;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using ATFramework.Application;
using ATFramework.Battle;
using QFramework;

namespace ATFramework.HotUpdate.Battle
{
    /// <summary>持有一场战斗及表现门禁；只有显式 Pump 能推进核心时间。</summary>
    public sealed class BattleSessionSystem : AbstractSystem, IBattleSessionSystem
    {
        private static long nextSessionId;
        private IBattleSpace space;
        private IBattlePlayback playback;
        private BattleRuntime runtime;
        private IBattleDecisionPlanner decisionPlanner;
        private BattleEffectRegistry effects;
        private bool accepting;
        private int notificationDepth;
        private long lastPresentedBatchId;
        private const int MaxTraceEntries = 2048;
        private readonly Queue<string> trace = new Queue<string>();
        private long droppedTraceEntries;
        private BattleViewSnapshot cachedSnapshot;
        private BattleAiPlan pendingAiPlan;

        public long SessionId { get; private set; }
        public long BindingId { get; private set; }
        public BattleSessionPhase Phase { get; private set; } = BattleSessionPhase.Unbound;
        public bool IsPaused { get; private set; }
        public string Diagnostic { get; private set; } = "";
        public BattleViewSnapshot Snapshot => cachedSnapshot;
        public BattleEventBatch PendingBatch { get; private set; }
        public BattleInitialSnapshot InitialSnapshot { get; private set; }
        public event Action Changed;

        protected override void OnInit() { }
        protected override void OnDeinit() { Unbind(); Changed = null; }

        public void Bind(IBattleSpace value, IBattlePlayback player, IBattleDecisionPlanner decisionPlanner = null,
            BattleEffectRegistry effects = null)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (player == null) throw new ArgumentNullException(nameof(player));
            var previousBinding = BindingId;
            Unbind();
            if (BindingId != checked(previousBinding + 1)) return;
            space = value;
            playback = player;
            this.decisionPlanner = decisionPlanner ?? new DefaultBattleDecisionPlanner();
            this.effects = effects;
            Phase = BattleSessionPhase.Ready;
            Diagnostic = "";
            var binding = BindingId;
            try
            {
                // 复用播放器的 Cancel 可能保留暂停标记，绑定时必须主动同步。
                playback.SetPaused(false);
            }
            catch (Exception error) { if (binding == BindingId) Fail("Bind pause synchronization failed: " + error.Message); return; }
            if (binding != BindingId) return;
            Notify();
        }

        public BattleSessionReply Begin(BattleInitialSnapshot initial)
        {
            if (accepting || notificationDepth > 0) return Reject("Busy");
            if (space == null || playback == null) return Reject("NotReady");
            if (IsPaused) return Reject("Paused");
            if (Phase == BattleSessionPhase.Faulted) return Reject("Faulted");
            if (runtime != null) return Reject("BattleAlreadyActive");
            accepting = true;
            var preparingBinding = BindingId;
            var preparingSpace = space;
            var preparingPlayback = playback;
            try
            {
                BattleRuntime created;
                try { created = BattleRuntime.Create(initial, preparingSpace, effects); }
                catch (Exception error)
                {
                    if (preparingBinding != BindingId) return Reject("StaleBinding");
                    Diagnostic = error.Message; Record("PreparationFailed " + error.Message); Notify();
                    return Reject("PreparationFailed: " + error.Message);
                }
                // 空间准备端口允许同步回调；旧准备不能发布到回调中新绑定的会话。
                if (preparingBinding != BindingId || !ReferenceEquals(preparingSpace, space) || !ReferenceEquals(preparingPlayback, playback))
                    return Reject("StaleBinding");
                SessionId = NextSessionId();
                InitialSnapshot = initial;
                runtime = created;
                cachedSnapshot = created.ReadSnapshot();
                lastPresentedBatchId = 0;
                PendingBatch = null;
                Diagnostic = "";
                trace.Clear();
                droppedTraceEntries = 0;
                Record("Begin " + initial.SnapshotId + " " + initial.Opening);
                RefreshPhase();
                Notify();
                return new BattleSessionReply(true);
            }
            finally { accepting = false; }
        }

        public BattleSessionReply Evaluate(long expectedSessionId, BattleActionIntent intent)
        {
            var guard = Guard(expectedSessionId);
            if (guard != null) return Reject(guard);
            accepting = true;
            var binding = BindingId; var active = runtime;
            try
            {
                var preview = active.Evaluate(intent);
                if (!IsCurrent(expectedSessionId, binding, active)) return Reject("StaleSession");
                var fault = active.TakeFaultStep();
                if (fault != null) Present(fault);
                // 普通预览不改状态；即便计数耗尽而没有可发布批次，故障快照也必须更新。
                else if (cachedSnapshot.StateRevision != preview.StateRevision ||
                    (preview.RejectCode == BattleRejectCode.BattleFaulted && cachedSnapshot.Phase != BattlePhase.Faulted))
                {
                    CacheSnapshot(active.ReadSnapshot());
                    RefreshPhase();
                    Notify();
                }
                return new BattleSessionReply(preview.IsValid, preview.Message, preview: preview);
            }
            catch (Exception error)
            {
                if (!IsCurrent(expectedSessionId, binding, active)) return Reject("StaleSession");
                Fail("Evaluate failed: " + error.Message); return Reject(Diagnostic);
            }
            finally { accepting = false; }
        }

        public BattleSessionReply Submit(long expectedSessionId, BattleActionIntent intent, BattlePresentedMovement presentedMovement = null)
        {
            var guard = Guard(expectedSessionId);
            if (guard != null) return Reject(guard);
            accepting = true;
            var binding = BindingId; var active = runtime;
            try
            {
                var presented = presentedMovement != null && presentedMovement.Matches(SessionId, cachedSnapshot, intent) ? presentedMovement : null;
                if (presentedMovement != null && presented == null) Record("PresentedMovementMismatch: stale or inconsistent request; normal playback retained");
                var aiPlan = pendingAiPlan;
                pendingAiPlan = null;
                var result = aiPlan != null && ReferenceEquals(aiPlan.Intent, intent)
                    ? DefaultBattleDecisionPlanner.Submit(active, aiPlan) : active.Submit(intent);
                if (!IsCurrent(expectedSessionId, binding, active)) return Reject("StaleSession");
                if (result.Accepted)
                {
                    Record("Submit actor=" + intent.ActorId + " token=" + intent.DecisionToken + " command=" + intent.Command +
                        " destination=" + intent.Destination + " target=" + intent.TargetActorId + " ground=" + intent.GroundTarget);
                    Record("Path " + string.Join(" -> ", result.Preview.Path) + " length=" + result.Preview.PathLength +
                        " ep=" + result.Preview.EpCost + " resolve=" + result.Preview.ResolveAt + " ready=" + result.Preview.NextReadyAt);
                    Present(result.Step, presented);
                }
                else
                {
                    Record("SubmitRejected " + result.RejectCode + " " + result.Message);
                    // 拒绝可携带唯一一次 Faulted 诊断事实；不能只更新缓存而丢掉批次。
                    if (result.Step.Batch != null) Present(result.Step);
                    else
                    {
                        CacheSnapshot(result.Step.Snapshot);
                        RefreshPhase(); Diagnostic = result.Message;
                        Notify();
                    }
                }
                return new BattleSessionReply(result.Accepted, result.Message, result);
            }
            catch (Exception error)
            {
                if (!IsCurrent(expectedSessionId, binding, active)) return Reject("StaleSession");
                Fail("Submit failed: " + error.Message);
                return Reject(Diagnostic);
            }
            finally { accepting = false; }
        }

        public bool Pump(long expectedSessionId)
        {
            if (Guard(expectedSessionId) != null) return false;
            var state = cachedSnapshot;
            if (state.Phase != BattlePhase.CanAdvance &&
                !(state.Phase == BattlePhase.Ended && state.LastBatchId > lastPresentedBatchId)) return false;
            accepting = true;
            var binding = BindingId; var active = runtime;
            try
            {
                var step = active.Advance();
                if (!IsCurrent(expectedSessionId, binding, active)) return false;
                Present(step); return true;
            }
            catch (Exception error) { if (IsCurrent(expectedSessionId, binding, active)) Fail("Advance failed: " + error.Message); return false; }
            finally { accepting = false; }
        }

        public BattleSessionReply PlanAi(long expectedSessionId, IBattlePlanningClock clock = null)
        {
            var guard = Guard(expectedSessionId);
            if (guard != null) return Reject(guard);
            var snapshot = cachedSnapshot;
            if (snapshot.Phase != BattlePhase.AwaitDecision || !snapshot.DecisionActorId.HasValue ||
                snapshot.GetActor(snapshot.DecisionActorId.Value).Team != BattleTeam.Enemy) return Reject("NotEnemyDecision");
            accepting = true;
            var binding = BindingId; var active = runtime;
            try
            {
                BattleAiPlan plan;
                var context = new RuntimeBattleDecisionContext(active);
                try { plan = decisionPlanner.Plan(context, clock ?? new PlanningClock()); }
                finally { context.Invalidate(); }
                if (!IsCurrent(expectedSessionId, binding, active)) return Reject("StaleSession");
                var fault = active.TakeFaultStep();
                if (fault != null) { Present(fault); return Reject(cachedSnapshot.Fault); }
                if (plan == null) { Fail("AI did not produce a plan"); return Reject(Diagnostic); }
                Record("AiPlan IsFallback=" + plan.IsFallback + " CandidateCount=" + plan.CandidateCount +
                    " QueryCount=" + plan.QueryCount + " ElapsedMilliseconds=" +
                    plan.ElapsedMilliseconds.ToString("R", CultureInfo.InvariantCulture) + " Diagnostic=" + plan.Diagnostic);
                if (plan.Intent == null && plan.Diagnostic != null && plan.Diagnostic.StartsWith("NoLegalAction", StringComparison.Ordinal))
                { Fail(plan.Diagnostic); return Reject(Diagnostic); }
                if (plan.Intent == null || plan.Intent.ActorId != snapshot.DecisionActorId || plan.Intent.DecisionToken != snapshot.DecisionToken)
                { Fail("AI did not produce an intent for the current decision: " + plan.Diagnostic); return Reject(Diagnostic); }
                pendingAiPlan = plan;
                Diagnostic = plan.Diagnostic;
                return new BattleSessionReply(true, plan.Diagnostic, intent: plan.Intent);
            }
            catch (Exception error)
            {
                if (!IsCurrent(expectedSessionId, binding, active)) return Reject("StaleSession");
                var fault = active.TakeFaultStep();
                if (fault != null)
                {
                    Record("AiFailed after core fault: " + error.Message);
                    Present(fault);
                }
                else Fail("AI failed: " + error.Message);
                return Reject(Diagnostic);
            }
            finally { accepting = false; }
        }

        public BattleSessionReply Retry(long expectedSessionId)
        {
            if (expectedSessionId != SessionId || runtime == null) return Reject("StaleSession");
            if (IsPaused || accepting || notificationDepth > 0 || PendingBatch != null) return Reject("Busy");
            var state = cachedSnapshot;
            if (state.Phase != BattlePhase.Ended || state.Result == null || state.Result.Outcome != BattleOutcome.Defeat)
                return Reject("RetryRequiresDefeat");
            var original = InitialSnapshot;
            // 先使会话失效，防止同步或延迟完成回调消费下一场批次。
            SessionId = NextSessionId();
            PendingBatch = null;
            runtime = null;
            cachedSnapshot = null;
            pendingAiPlan = null;
            Record("PlaybackCancel reason=Retry");
            var binding = BindingId;
            accepting = true;
            try { playback.Cancel(); }
            catch (Exception error)
            {
                if (binding != BindingId) return Reject("StaleBinding");
                Fail("Cancel failed: " + error.Message); return Reject(Diagnostic);
            }
            finally { accepting = false; }
            if (binding != BindingId) return Reject("StaleBinding");
            Phase = BattleSessionPhase.Ready;
            return Begin(original);
        }

        public bool End(long expectedSessionId)
        {
            if (expectedSessionId != SessionId || runtime == null || accepting || notificationDepth > 0) return false;
            Unbind();
            return true;
        }

        public void Unbind()
        {
            SessionId = NextSessionId();
            BindingId = checked(BindingId + 1);
            var binding = BindingId;
            var previous = playback;
            space = null;
            playback = null;
            runtime = null;
            decisionPlanner = null;
            effects = null;
            cachedSnapshot = null;
            InitialSnapshot = null;
            pendingAiPlan = null;
            PendingBatch = null;
            accepting = false;
            IsPaused = false;
            Phase = BattleSessionPhase.Unbound;
            if (previous != null) Record("PlaybackCancel reason=Unbind");
            try { previous?.Cancel(); }
            catch (Exception error)
            {
                if (binding != BindingId) return;
                Diagnostic = "Unbind cancellation: " + error.Message;
                Record("Fault " + Diagnostic);
            }
            if (binding == BindingId) Notify();
        }

        public bool SetPaused(long expectedBindingId, bool paused)
        {
            if (expectedBindingId != BindingId || playback == null) return false;
            if (IsPaused == paused) return true;
            try { playback.SetPaused(paused); }
            catch (Exception error) { if (expectedBindingId == BindingId) Fail("Pause synchronization failed: " + error.Message); return false; }
            if (expectedBindingId != BindingId) return false;
            IsPaused = paused;
            Notify();
            return true;
        }

        private string Guard(long expectedSessionId)
        {
            if (expectedSessionId != SessionId) return "StaleSession";
            if (space == null || playback == null || runtime == null) return "NotReady";
            if (IsPaused) return "Paused";
            if (accepting || notificationDepth > 0 || PendingBatch != null) return "Busy";
            if (Phase == BattleSessionPhase.Faulted) return "Faulted";
            return null;
        }

        private bool IsCurrent(long session, long binding, BattleRuntime active) =>
            session == SessionId && binding == BindingId && ReferenceEquals(active, runtime);

        private void Present(BattleStep step, BattlePresentedMovement presented = null)
        {
            CacheSnapshot(step.Snapshot);
            if (step.Batch == null) { RefreshPhase(); Notify(); return; }
            if (step.Batch.BatchId <= lastPresentedBatchId) return;
            var session = SessionId;
            var binding = BindingId;
            var batch = step.Batch;
            lastPresentedBatchId = batch.BatchId;
            Record("Batch " + batch.BatchId + " action=" + batch.ActionId + " at=" + batch.At);
            foreach (var fact in batch.Events)
                Record("Event " + fact.Sequence + " " + fact.Kind + " actor=" + fact.ActorId + " target=" + fact.TargetActorId +
                    " amount=" + fact.Amount + " hp=" + fact.Before?.Hp + "->" + fact.After?.Hp + " " + fact.Diagnostic);
            PendingBatch = batch;
            RefreshPhase();
            Notify();
            // 观察者允许主动解绑；不得把这一代的批次交给观察过程中换入的播放器。
            if (session != SessionId || binding != BindingId || PendingBatch != batch || playback == null) return;
            try
            {
                var player = playback;
                if (player is IBattlePresentedMovementPlayback positioned)
                    positioned.BindPresentedMovement(BattleMovementReceipt.Bind(session, presented, batch));
                if (session != SessionId || binding != BindingId || PendingBatch != batch) return;
                player.Play(session, batch, status => Complete(session, binding, batch.BatchId, status));
            }
            catch (Exception error) { if (session == SessionId && binding == BindingId) Fail("Playback failed: " + error.Message); }
        }

        private void Complete(long session, long binding, long batchId, BattlePlaybackStatus status)
        {
            if (session != SessionId || binding != BindingId || PendingBatch == null || PendingBatch.BatchId != batchId) return;
            PendingBatch = null;
            Record("PlaybackComplete batch=" + batchId + " status=" + status);
            if (status == BattlePlaybackStatus.Faulted)
            {
                Fail("Presentation Faulted: batch " + batchId);
                return;
            }
            if (status != BattlePlaybackStatus.Completed) Diagnostic = "Presentation " + status + ": batch " + batchId;
            RefreshPhase();
            Notify();
            // 完成回调只解除门禁；即使同步完成也不能递归推进到下一阶段。
        }

        private void CacheSnapshot(BattleViewSnapshot snapshot)
        {
            // 核心快照不可变；相同修订保留同一对象，UI 每帧读取不再分配集合。
            if (cachedSnapshot != null && cachedSnapshot.StateRevision == snapshot.StateRevision && cachedSnapshot.Phase == snapshot.Phase) return;
            cachedSnapshot = snapshot;
            if (snapshot.Phase == BattlePhase.Faulted) Record("CoreFault " + snapshot.Fault);
        }

        private void RefreshPhase()
        {
            if (runtime == null) { Phase = space == null ? BattleSessionPhase.Unbound : BattleSessionPhase.Ready; return; }
            var snapshot = cachedSnapshot;
            if (snapshot.Phase == BattlePhase.Faulted) { Phase = BattleSessionPhase.Faulted; Diagnostic = snapshot.Fault; }
            else if (PendingBatch != null) Phase = BattleSessionPhase.Playing;
            else Phase = snapshot.Phase == BattlePhase.Ended ? BattleSessionPhase.Ended : BattleSessionPhase.Active;
        }

        private void Fail(string message)
        {
            var binding = BindingId;
            PendingBatch = null;
            pendingAiPlan = null;
            Diagnostic = cachedSnapshot?.Phase == BattlePhase.Faulted ? message + "; core: " + cachedSnapshot.Fault : message;
            Phase = BattleSessionPhase.Faulted;
            Record("Fault " + message);
            try { playback?.Cancel(); }
            catch (Exception error)
            {
                if (binding != BindingId) return;
                Diagnostic += "; cancellation failed: " + error.Message;
                Record("Fault cancellation failed: " + error.Message);
            }
            if (binding == BindingId) Notify();
        }
        private static long NextSessionId() => Interlocked.Increment(ref nextSessionId);
        private sealed class PlanningClock : IBattlePlanningClock
        {
            private readonly Stopwatch watch = Stopwatch.StartNew();
            public double ElapsedMilliseconds => watch.Elapsed.TotalMilliseconds;
        }
        private static BattleSessionReply Reject(string reason) => new BattleSessionReply(false, reason);
        private void Record(string message)
        {
            if (trace.Count == MaxTraceEntries)
            {
                trace.Dequeue();
                droppedTraceEntries++;
            }
            trace.Enqueue("session=" + SessionId + " binding=" + BindingId + " " + message);
        }
        public string ExportDiagnostics()
        {
            var text = new StringBuilder();
            text.AppendLine("ATFramework diagnostics v0.1; authority queries are diagnostic data, not deterministic replay.");
            text.AppendLine("TraceCapacity=" + MaxTraceEntries + " Retained=" + trace.Count + " Dropped=" + droppedTraceEntries);
            if (InitialSnapshot != null)
            {
                text.AppendLine("Initial " + InitialSnapshot.SnapshotId + " " + InitialSnapshot.Opening + " at=" + InitialSnapshot.At);
                foreach (var actor in InitialSnapshot.Actors)
                    text.AppendLine("Actor " + actor.ActorId + " pos=" + actor.Position + " facing=" + actor.Facing +
                        " hp=" + actor.Hp + " ep=" + actor.Ep + " ready=" + actor.ReadyAt);
            }
            foreach (var entry in trace) text.AppendLine(entry);
            text.AppendLine("Phase=" + Phase + " Diagnostic=" + Diagnostic);
            return text.ToString();
        }
        private void Notify()
        {
            var observers = Changed;
            if (observers == null) return;
            notificationDepth++;
            try
            {
                foreach (Action observer in observers.GetInvocationList())
                {
                    try { observer(); }
                    catch (Exception error)
                    {
                        var diagnostic = "Observer failed: " + error.Message;
                        if (Phase != BattleSessionPhase.Faulted) Diagnostic = diagnostic;
                        Record(diagnostic);
                    }
                }
            }
            finally { notificationDepth--; }
        }
    }
}
