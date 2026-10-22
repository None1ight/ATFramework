using System;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text;
using ATFramework.Application;
using ATFramework.Battle;
using QFramework;

namespace ATFramework.HotUpdate.Battle
{
    /// <summary>Owns one battle and its presentation gate; domain time is advanced only by Pump.</summary>
    public sealed class BattleSessionSystem : AbstractSystem, IBattleSessionSystem
    {
        private static long nextSessionId;
        private IBattleSpace space;
        private IBattlePlayback playback;
        private BattleRuntime runtime;
        private bool accepting;
        private long lastPresentedBatchId;
        private readonly List<string> trace = new List<string>();
        private BattleAiPlan pendingAiPlan;

        public long SessionId { get; private set; }
        public long BindingId { get; private set; }
        public BattleSessionPhase Phase { get; private set; } = BattleSessionPhase.Unbound;
        public bool IsPaused { get; private set; }
        public string Diagnostic { get; private set; } = "";
        public BattleViewSnapshot Snapshot => runtime?.ReadSnapshot();
        public BattleEventBatch PendingBatch { get; private set; }
        public BattleInitialSnapshot InitialSnapshot { get; private set; }
        public event Action Changed;

        protected override void OnInit() { }
        protected override void OnDeinit() { Unbind(); Changed = null; }

        public void Bind(IBattleSpace value, IBattlePlayback player)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            if (player == null) throw new ArgumentNullException(nameof(player));
            Unbind();
            space = value;
            playback = player;
            Phase = BattleSessionPhase.Ready;
            Diagnostic = "";
            Notify();
        }

        public BattleSessionReply Begin(BattleInitialSnapshot initial)
        {
            if (space == null || playback == null) return Reject("NotReady");
            if (IsPaused) return Reject("Paused");
            if (accepting || runtime != null) return Reject("BattleAlreadyActive");
            BattleRuntime created;
            try { created = BattleRuntime.Create(initial, space); }
            catch (Exception error) { Diagnostic = error.Message; Notify(); return Reject("PreparationFailed: " + error.Message); }
            SessionId = NextSessionId();
            InitialSnapshot = initial;
            runtime = created;
            lastPresentedBatchId = 0;
            PendingBatch = null;
            Diagnostic = "";
            trace.Clear();
            Record("Begin " + initial.SnapshotId + " " + initial.Opening);
            RefreshPhase();
            Notify();
            return new BattleSessionReply(true);
        }

        public BattleSessionReply Evaluate(long expectedSessionId, BattleActionIntent intent)
        {
            var guard = Guard(expectedSessionId);
            if (guard != null) return Reject(guard);
            var preview = runtime.Evaluate(intent);
            RefreshPhase();
            return new BattleSessionReply(preview.IsValid, preview.Message, preview: preview);
        }

        public BattleSessionReply Submit(long expectedSessionId, BattleActionIntent intent)
        {
            var guard = Guard(expectedSessionId);
            if (guard != null) return Reject(guard);
            accepting = true;
            try
            {
                var aiPlan = pendingAiPlan;
                pendingAiPlan = null;
                var result = aiPlan != null && ReferenceEquals(aiPlan.Intent, intent)
                    ? BattleAiPlanner.Submit(runtime, aiPlan) : runtime.Submit(intent);
                if (result.Accepted)
                {
                    Record("Submit actor=" + intent.ActorId + " token=" + intent.DecisionToken + " command=" + intent.Command +
                        " destination=" + intent.Destination + " target=" + intent.TargetActorId + " ground=" + intent.GroundTarget);
                    Record("Path " + string.Join(" -> ", result.Preview.Path) + " length=" + result.Preview.PathLength +
                        " ep=" + result.Preview.EpCost + " resolve=" + result.Preview.ResolveAt + " ready=" + result.Preview.NextReadyAt);
                    Present(result.Step);
                }
                else { RefreshPhase(); Diagnostic = result.Message; Notify(); }
                return new BattleSessionReply(result.Accepted, result.Message, result);
            }
            catch (Exception error)
            {
                Fail("Submit failed: " + error.Message);
                return Reject(Diagnostic);
            }
            finally { accepting = false; }
        }

        public bool Pump(long expectedSessionId)
        {
            if (Guard(expectedSessionId) != null) return false;
            var state = runtime.ReadSnapshot();
            if (state.Phase != BattlePhase.CanAdvance &&
                !(state.Phase == BattlePhase.Ended && state.LastBatchId > lastPresentedBatchId)) return false;
            accepting = true;
            try { Present(runtime.Advance()); return true; }
            catch (Exception error) { Fail("Advance failed: " + error.Message); return false; }
            finally { accepting = false; }
        }

        public BattleSessionReply PlanAi(long expectedSessionId, IBattlePlanningClock clock = null)
        {
            var guard = Guard(expectedSessionId);
            if (guard != null) return Reject(guard);
            var snapshot = runtime.ReadSnapshot();
            if (snapshot.Phase != BattlePhase.AwaitDecision || !snapshot.DecisionActorId.HasValue ||
                snapshot.GetActor(snapshot.DecisionActorId.Value).Team != BattleTeam.Enemy) return Reject("NotEnemyDecision");
            accepting = true;
            try
            {
                var plan = BattleAiPlanner.Plan(runtime, clock ?? new PlanningClock());
                if (plan.Intent == null) { Fail("AI did not produce an intent: " + plan.Diagnostic); return Reject(Diagnostic); }
                pendingAiPlan = plan;
                Diagnostic = plan.Diagnostic;
                return new BattleSessionReply(true, plan.Diagnostic, intent: plan.Intent);
            }
            catch (Exception error) { Fail("AI failed: " + error.Message); return Reject(Diagnostic); }
            finally { accepting = false; }
        }

        public BattleSessionReply Retry(long expectedSessionId)
        {
            if (expectedSessionId != SessionId || runtime == null) return Reject("StaleSession");
            if (IsPaused || accepting || PendingBatch != null) return Reject("Busy");
            var state = runtime.ReadSnapshot();
            if (state.Phase != BattlePhase.Ended || state.Result == null || state.Result.Outcome != BattleOutcome.Defeat)
                return Reject("RetryRequiresDefeat");
            var original = InitialSnapshot;
            // Invalidate before cancellation: a synchronous/late completion must see the old session as stale.
            SessionId = NextSessionId();
            PendingBatch = null;
            runtime = null;
            try { playback.Cancel(); }
            catch (Exception error) { Fail("Cancel failed: " + error.Message); return Reject(Diagnostic); }
            Phase = BattleSessionPhase.Ready;
            return Begin(original);
        }

        public bool End(long expectedSessionId)
        {
            if (expectedSessionId != SessionId || runtime == null || accepting) return false;
            Unbind();
            return true;
        }

        public void Unbind()
        {
            SessionId = NextSessionId();
            BindingId = checked(BindingId + 1);
            var previous = playback;
            space = null;
            playback = null;
            runtime = null;
            InitialSnapshot = null;
            pendingAiPlan = null;
            PendingBatch = null;
            accepting = false;
            IsPaused = false;
            Phase = BattleSessionPhase.Unbound;
            try { previous?.Cancel(); }
            catch (Exception error) { Diagnostic = "Unbind cancellation: " + error.Message; }
            Notify();
        }

        public bool SetPaused(long expectedBindingId, bool paused)
        {
            if (expectedBindingId != BindingId || playback == null) return false;
            if (IsPaused == paused) return true;
            IsPaused = paused;
            playback?.SetPaused(paused);
            Notify();
            return true;
        }

        private string Guard(long expectedSessionId)
        {
            if (expectedSessionId != SessionId) return "StaleSession";
            if (space == null || playback == null || runtime == null) return "NotReady";
            if (IsPaused) return "Paused";
            if (accepting || PendingBatch != null) return "Busy";
            if (Phase == BattleSessionPhase.Faulted) return "Faulted";
            return null;
        }

        private void Present(BattleStep step)
        {
            if (step.Batch == null) { RefreshPhase(); Notify(); return; }
            var session = SessionId;
            var binding = BindingId;
            var batch = step.Batch;
            lastPresentedBatchId = batch.BatchId;
            Record("Batch " + batch.BatchId + " action=" + batch.ActionId + " at=" + batch.At);
            foreach (var fact in batch.Events)
                Record("Event " + fact.Sequence + " " + fact.Kind + " actor=" + fact.ActorId + " target=" + fact.TargetActorId +
                    " amount=" + fact.Amount + " hp=" + fact.Before?.Hp + "->" + fact.After?.Hp + " " + fact.Diagnostic);
            PendingBatch = batch;
            Phase = BattleSessionPhase.Playing;
            Notify();
            try
            {
                playback.Play(session, batch, status => Complete(session, binding, batch.BatchId, status));
            }
            catch (Exception error) { Fail("Playback failed: " + error.Message); }
        }

        private void Complete(long session, long binding, long batchId, BattlePlaybackStatus status)
        {
            if (session != SessionId || binding != BindingId || PendingBatch == null || PendingBatch.BatchId != batchId) return;
            PendingBatch = null;
            if (status != BattlePlaybackStatus.Completed) Diagnostic = "Presentation " + status + ": batch " + batchId;
            RefreshPhase();
            Notify();
            // Deliberately no Pump here. Even synchronous playback cannot recurse into another stage.
        }

        private void RefreshPhase()
        {
            if (runtime == null) { Phase = space == null ? BattleSessionPhase.Unbound : BattleSessionPhase.Ready; return; }
            var snapshot = runtime.ReadSnapshot();
            if (snapshot.Phase == BattlePhase.Faulted) { Phase = BattleSessionPhase.Faulted; Diagnostic = snapshot.Fault; }
            else if (PendingBatch != null) Phase = BattleSessionPhase.Playing;
            else Phase = snapshot.Phase == BattlePhase.Ended ? BattleSessionPhase.Ended : BattleSessionPhase.Active;
        }

        private void Fail(string message)
        {
            PendingBatch = null;
            pendingAiPlan = null;
            Diagnostic = message;
            Phase = BattleSessionPhase.Faulted;
            try { playback?.Cancel(); }
            catch (Exception error) { Diagnostic += "; cancellation failed: " + error.Message; }
            Notify();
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
            trace.Add("session=" + SessionId + " " + message);
            if (trace.Count > 2048) trace.RemoveAt(0);
        }
        public string ExportDiagnostics()
        {
            var text = new StringBuilder();
            text.AppendLine("ATFramework diagnostics v0.1; authority queries are diagnostic data, not deterministic replay.");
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
            foreach (Action observer in observers.GetInvocationList())
            {
                try { observer(); }
                catch (Exception error) { Diagnostic = "Observer failed: " + error.Message; }
            }
        }
    }
}
