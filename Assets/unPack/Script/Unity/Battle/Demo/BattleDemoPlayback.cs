using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Presentation;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>按序观察已结算事件；取消使旧代协程失效，表现回调不能改写核心规则。</summary>
    public sealed class BattleDemoPlayback : IBattlePlayback, IBattlePresentedMovementPlayback
    {
        private readonly MonoBehaviour host;
        private readonly IDictionary<int, BattleDemoActor> actors;
        private readonly Action<BattleEvent> observed;
        private float movementSpeed;
        private readonly BattleDemoFeedback feedback;
        private readonly BattleDemoPresentationRegistry presentations;
        private readonly Func<BattleViewSnapshot> authoritativeSnapshot;
        public string LastDiagnostic { get; private set; } = "";
        private Coroutine routine;
        private Coroutine watchdog;
        private int generation;
        private bool paused;
        private Action<BattlePlaybackStatus> completion;
        private Action<BattlePlaybackStatus> oldCompletion;
        private sealed class EnumeratorReferenceComparer : IEqualityComparer<IEnumerator>
        {
            internal static readonly EnumeratorReferenceComparer Instance = new EnumeratorReferenceComparer();
            public bool Equals(IEnumerator left, IEnumerator right) => ReferenceEquals(left, right);
            public int GetHashCode(IEnumerator value) => RuntimeHelpers.GetHashCode(value);
        }
        private sealed class PlaybackExecution
        {
            internal readonly int Version;
            internal readonly Stack<IEnumerator> Iterators = new Stack<IEnumerator>();
            internal readonly HashSet<IEnumerator> Disposed = new HashSet<IEnumerator>(EnumeratorReferenceComparer.Instance);
            internal bool Draining, Completed;
            internal string PrimaryDiagnostic = "", CleanupDiagnostic = "";
            internal string Diagnostic => PrimaryDiagnostic +
                (string.IsNullOrEmpty(CleanupDiagnostic) ? "" : (string.IsNullOrEmpty(PrimaryDiagnostic) ? "" : "; ") + CleanupDiagnostic);
            internal PlaybackExecution(int version) { Version = version; }
        }
        private PlaybackExecution activeExecution;
        private readonly Dictionary<long, Action<BattlePlaybackStatus>> historicalCompletions = new Dictionary<long, Action<BattlePlaybackStatus>>();
        public bool SuppressNextCompletion { get; set; }
        public bool IsPlaying => routine != null;
        public long CurrentSessionId { get; private set; }
        public long OldCallbackSessionId { get; private set; }
        /// <summary>本批冻结的正常预算和异常等待余量，单位活动秒，供诊断和回归核对。</summary>
        public double CurrentNormalDurationSeconds { get; private set; }
        public double CurrentTimeoutSeconds { get; private set; }

        public BattleDemoPlayback(MonoBehaviour owner, IDictionary<int, BattleDemoActor> views,
            float speed, Action<BattleEvent> onObserved, BattleDemoFeedback eventFeedback = null,
            BattleDemoPresentationRegistry presentationRegistry = null, Func<BattleViewSnapshot> authoritativeSnapshot = null)
        {
            host = owner; actors = views; observed = onObserved; feedback = eventFeedback;
            presentations = presentationRegistry ?? BattleDemoPresentationRegistry.CreateDefault();
            this.authoritativeSnapshot = authoritativeSnapshot;
            UpdateSettings(speed);
        }

        /// <summary>只在取消或完成后更新下一批策略；已开始的批次始终使用开播时的速度。</summary>
        public void UpdateSettings(float speed)
        {
            if (routine != null || watchdog != null || completion != null)
                throw new InvalidOperationException("播放期间不能重配表现速度；请先 Cancel。");
            BattleDemoPlaybackPolicy.ValidateMovementSpeed(speed);
            movementSpeed = speed;
        }

        private BattleMovementReceipt pendingMovement;
        public int PresentedMovementCount { get; private set; }
        public int AnimatedMovementCount { get; private set; }
        public void BindPresentedMovement(BattleMovementReceipt receipt) => pendingMovement = receipt;

        public void Play(long sessionId, BattleEventBatch batch, Action<BattlePlaybackStatus> completed)
        {
            var receipt = pendingMovement;
            Cancel();
            if (receipt != null && (!actors.TryGetValue(receipt.ActorId, out var presentedActor) ||
                receipt.Endpoint.DistanceTo(new BattlePoint(presentedActor.Point.x, presentedActor.Point.y)) > BattleDemoPlaybackPolicy.MovementArrivalToleranceMetres || !receipt.TryClaim(sessionId, batch)))
            { Debug.LogWarning("[ATBattle] 已呈现移动终点不匹配，恢复权威路径播放。"); receipt = null; }
            if (CurrentSessionId != sessionId) feedback?.Clear();
            CurrentSessionId = sessionId;
            var positions = new Dictionary<int, BattlePoint>();
            foreach (var pair in actors)
                positions[pair.Key] = new BattlePoint(pair.Value.Point.x, pair.Value.Point.y);
            completion = completed;
            var version = ++generation;
            LastDiagnostic = "";
            BattleDemoPlaybackPlan plan = null;
            Exception failure = null;
            var definition = authoritativeSnapshot?.Invoke()?.Definition;
            try
            {
                plan = presentations.Build(batch, movementSpeed, positions, definition, receipt, sessionId,
                    validateRequiredProjection: true, diagnostic: message => Debug.LogWarning("[ATBattle] " + message));
                CurrentNormalDurationSeconds = plan.NormalDurationSeconds;
                CurrentTimeoutSeconds = CurrentNormalDurationSeconds + plan.ExtraWaitSeconds;
            }
            catch (Exception error)
            {
                failure = error;
                CurrentNormalDurationSeconds = CurrentTimeoutSeconds = 0;
            }
            var context = new BattleDemoPlaybackContext(actors, feedback, definition, movementSpeed,
                () => version == generation, () => paused,
                presented => { if (presented) PresentedMovementCount++; else AnimatedMovementCount++; });
            var execution = new PlaybackExecution(version);
            activeExecution = execution;
            routine = host.StartCoroutine(PlayBatch(batch, plan, context, execution, failure));
            if (plan != null) watchdog = host.StartCoroutine(Watchdog(batch, execution, CurrentTimeoutSeconds));
        }

        public void Cancel()
        {
            pendingMovement = null;
            var execution = activeExecution;
            var cancelledRoutine = routine;
            var cancelledWatchdog = watchdog;
            var cancelled = completion;
            var cancelledSession = CurrentSessionId;
            activeExecution = null;
            routine = null;
            watchdog = null;
            completion = null;
            var cancellationVersion = ++generation;
            if (execution != null) execution.Completed = true;
            if (cancelled != null) RememberCompletion(cancelledSession, cancelled);
            if (cancelledRoutine != null || cancelledWatchdog != null || cancelled != null)
                Cleanup(execution, () => feedback?.Clear());
            if (cancelledRoutine != null) Cleanup(execution, () => host.StopCoroutine(cancelledRoutine));
            if (cancelledWatchdog != null) Cleanup(execution, () => host.StopCoroutine(cancelledWatchdog));
            Drain(execution);
            // 清理回调可能同步开启新批次；旧代只释放自己的栈，不能覆盖新代诊断和完成端口。
            if (generation == cancellationVersion && execution != null) LastDiagnostic = execution.Diagnostic;
            cancelled?.Invoke(BattlePlaybackStatus.Cancelled);
        }

        public void SetPaused(bool value)
        {
            paused = value;
            feedback?.SetPaused(value);
            foreach (var actor in actors.Values)
                if (actor.View && actor.View.Animation) actor.View.Animation.timeScale = value ? 0 : 1;
        }

        /// <summary>只重送已保存的旧回调，用于验证会话代际门禁，不触碰当前播放器的完成状态。</summary>
        public bool DeliverOldCallback(long? sessionId = null)
        {
            if (sessionId.HasValue)
            {
                if (!historicalCompletions.TryGetValue(sessionId.Value, out var callback)) return false;
                callback(BattlePlaybackStatus.Completed); return true;
            }
            if (oldCompletion == null) return false;
            oldCompletion(BattlePlaybackStatus.Completed);
            return true;
        }

        private IEnumerator PlayBatch(BattleEventBatch batch, BattleDemoPlaybackPlan plan,
            BattleDemoPlaybackContext context, PlaybackExecution execution, Exception preparationFailure)
        {
            var version = execution.Version;
            try
            {
                // 空批次和准备失败都异步回调，先让会话记录本批播放代际。
                yield return null;
                if (version != generation) yield break;
                if (preparationFailure != null) { Fail(batch, execution, preparationFailure); yield break; }
                foreach (var item in plan.Events)
                {
                    if (version != generation) yield break;
                    while (paused && version == generation) yield return null;
                    if (version != generation) yield break;
                    foreach (var step in item.Steps)
                    {
                        IEnumerator iterator = null;
                        Exception failure = null;
                        try { iterator = step.Play(context); }
                        catch (Exception error) { failure = error; }
                        if (failure != null) { Fail(batch, execution, failure); yield break; }
                        var stack = execution.Iterators;
                        if (iterator != null)
                        {
                            if (execution.Disposed.Contains(iterator))
                            { Fail(batch, execution, new InvalidOperationException("表现步骤复用了已释放的迭代器。")); yield break; }
                            stack.Push(iterator);
                        }
                        var immediateSteps = 0;
                        while (stack.Count > 0)
                        {
                            while (paused && version == generation) yield return null;
                            if (version != generation) yield break;
                            bool moved = false;
                            object current = null;
                            try
                            {
                                moved = stack.Peek().MoveNext();
                                if (moved) current = stack.Peek().Current;
                                else failure = DisposeIterator(execution, stack.Pop());
                            }
                            catch (Exception error) { failure = error; }
                            if (failure != null) { Fail(batch, execution, failure); yield break; }
                            // 外部迭代器即使连续返回嵌套枚举，也需让出一帧，使独立看门狗有机会终止它。
                            if (++immediateSteps >= BattleDemoPresentationRegistry.MaximumStepsPerBatch)
                            { immediateSteps = 0; yield return null; }
                            if (!moved) continue;
                            if (current is IEnumerator nested)
                            {
                                if (stack.Count >= BattleDemoPresentationRegistry.MaximumStepsPerBatch)
                                { Fail(batch, execution, new InvalidOperationException("表现迭代器嵌套超过本批步骤上限。")); yield break; }
                                if (execution.Disposed.Contains(nested))
                                { Fail(batch, execution, new InvalidOperationException("表现步骤复用了已释放的嵌套迭代器。")); yield break; }
                                stack.Push(nested);
                            }
                            else yield return current;
                        }
                    }
                    if (version != generation) yield break;
                    Exception projectionFailure = null;
                    try
                    {
                        if (item.Fact.After != null && actors.TryGetValue(item.Fact.After.ActorId, out var changed)) changed.Apply(item.Fact.After, true);
                        observed?.Invoke(item.Fact);
                    }
                    catch (Exception error) { projectionFailure = error; }
                    if (projectionFailure != null) { Fail(batch, execution, projectionFailure); yield break; }
                }
                if (version != generation) yield break;
                Exception finishFailure = null;
                try { foreach (var actor in actors.Values) if (actor.IsAlive) actor.Play(CharacterMotion.Idle); }
                catch (Exception error) { finishFailure = error; }
                if (finishFailure != null) { Fail(batch, execution, finishFailure); yield break; }
                routine = null;
                if (SuppressNextCompletion) { SuppressNextCompletion = false; yield break; }
                Finish(execution, BattlePlaybackStatus.Completed);
            }
            finally
            {
                if (ReferenceEquals(activeExecution, execution)) activeExecution = null;
                Drain(execution);
            }
        }

        private void RestoreAuthority(BattleEventBatch batch)
        {
            // 只恢复已提交终态。未知提示、回调异常和看门狗都不能重新执行领域效果。
            var snapshot = authoritativeSnapshot?.Invoke();
            if (snapshot != null)
            {
                foreach (var actorSnapshot in snapshot.Actors)
                    if (actors.TryGetValue(actorSnapshot.ActorId, out var actor)) actor.Apply(actorSnapshot, true);
            }
            else
                foreach (var item in batch.Events)
                    if (item.After != null && actors.TryGetValue(item.After.ActorId, out var actor)) actor.Apply(item.After, true);
            foreach (var actor in actors.Values) actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
        }

        private void Fail(BattleEventBatch batch, PlaybackExecution execution, Exception error)
        {
            if (execution.Version != generation || execution.Completed || completion == null) return;
            execution.PrimaryDiagnostic = error.GetType().Name + ": " + error.Message;
            routine = null;
            Drain(execution);
            if (execution.Version != generation || execution.Completed) return;
            Cleanup(execution, () => feedback?.Clear());
            try { RestoreAuthority(batch); }
            catch (Exception restoreError) { execution.CleanupDiagnostic += "; 终态视图恢复失败: " + restoreError.Message; }
            LastDiagnostic = execution.Diagnostic;
            Debug.LogWarning("[ATBattle] 表现失败，已恢复权威终态: " + LastDiagnostic);
            Finish(execution, BattlePlaybackStatus.Faulted);
        }

        private IEnumerator Watchdog(BattleEventBatch batch, PlaybackExecution execution, double timeoutSeconds)
        {
            double elapsed = 0;
            while (elapsed < timeoutSeconds && execution.Version == generation && completion != null)
            {
                if (!paused) elapsed += BattleDemoPlaybackPolicy.FrameStepSeconds(Time.unscaledDeltaTime);
                yield return null;
            }
            if (execution.Version != generation || execution.Completed || completion == null) yield break;
            var timedOutRoutine = routine;
            routine = null;
            watchdog = null;
            if (timedOutRoutine != null) Cleanup(execution, () => host.StopCoroutine(timedOutRoutine));
            Drain(execution);
            if (execution.Version != generation || execution.Completed) yield break;
            // 只恢复核心已结算终态；清理异常需要诊断，但不能吞掉本批超时回调。
            Cleanup(execution, () => feedback?.Clear());
            try { RestoreAuthority(batch); }
            catch (Exception error) { RecordCleanupFailure(execution, error); }
            Finish(execution, BattlePlaybackStatus.TimedOut);
        }

        private void RememberCompletion(long sessionId, Action<BattlePlaybackStatus> completed)
        {
            oldCompletion = completed;
            OldCallbackSessionId = sessionId;
            historicalCompletions[sessionId] = completed;
        }

        private void Finish(PlaybackExecution execution, BattlePlaybackStatus status)
        {
            if (execution.Version != generation || execution.Completed || completion == null) return;
            execution.Completed = true;
            var completed = completion;
            var completedSession = CurrentSessionId;
            var completedWatchdog = watchdog;
            completion = null;
            watchdog = null;
            if (ReferenceEquals(activeExecution, execution)) activeExecution = null;
            RememberCompletion(completedSession, completed);
            if (completedWatchdog != null) Cleanup(execution, () => host.StopCoroutine(completedWatchdog));
            Drain(execution);
            if (execution.Version == generation) LastDiagnostic = execution.Diagnostic;
            completed(status);
        }

        private void Cleanup(PlaybackExecution execution, Action cleanup)
        {
            try { cleanup(); }
            catch (Exception error) { RecordCleanupFailure(execution, error); }
        }

        private Exception DisposeIterator(PlaybackExecution execution, IEnumerator iterator)
        {
            // 先登记再调用用户清理代码，嵌套或重入取消都不能重复释放同一个对象。
            if (iterator == null || !execution.Disposed.Add(iterator)) return null;
            try { (iterator as IDisposable)?.Dispose(); return null; }
            catch (Exception error) { RecordCleanupFailure(execution, error); return error; }
        }

        private void Drain(PlaybackExecution execution)
        {
            if (execution == null || execution.Draining) return;
            execution.Draining = true;
            try
            {
                while (execution.Iterators.Count > 0) DisposeIterator(execution, execution.Iterators.Pop());
            }
            finally { execution.Draining = false; }
        }

        private void RecordCleanupFailure(PlaybackExecution execution, Exception error)
        {
            var detail = "迭代器清理失败: " + error.GetType().Name + ": " + error.Message;
            if (execution != null)
                execution.CleanupDiagnostic += (string.IsNullOrEmpty(execution.CleanupDiagnostic) ? "" : "; ") + detail;
            Debug.LogWarning("[ATBattle] " + detail);
        }
    }
}
