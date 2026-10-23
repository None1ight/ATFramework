using System;
using System.Collections;
using System.Collections.Generic;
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
        private Coroutine routine;
        private Coroutine watchdog;
        private int generation;
        private bool paused;
        private Action<BattlePlaybackStatus> completion;
        private Action<BattlePlaybackStatus> oldCompletion;
        private readonly Dictionary<long, Action<BattlePlaybackStatus>> historicalCompletions = new Dictionary<long, Action<BattlePlaybackStatus>>();
        public bool SuppressNextCompletion { get; set; }
        public bool IsPlaying => routine != null;
        public long CurrentSessionId { get; private set; }
        public long OldCallbackSessionId { get; private set; }
        /// <summary>本批冻结的正常预算和异常等待余量，单位活动秒，供诊断和回归核对。</summary>
        public double CurrentNormalDurationSeconds { get; private set; }
        public double CurrentTimeoutSeconds { get; private set; }

        public BattleDemoPlayback(MonoBehaviour owner, IDictionary<int, BattleDemoActor> views,
            float speed, Action<BattleEvent> onObserved, BattleDemoFeedback eventFeedback = null)
        {
            host = owner; actors = views; observed = onObserved; feedback = eventFeedback;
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
            CurrentNormalDurationSeconds = BattleDemoPlaybackPolicy.NormalDurationSeconds(batch, movementSpeed, positions, receipt, sessionId);
            CurrentTimeoutSeconds = CurrentNormalDurationSeconds + BattleDemoPlaybackPolicy.ExtraWaitSeconds(batch);
            completion = completed;
            var version = ++generation;
            routine = host.StartCoroutine(PlayBatch(batch, version, receipt));
            watchdog = host.StartCoroutine(Watchdog(batch, version, CurrentTimeoutSeconds));
        }

        public void Cancel()
        {
            pendingMovement = null;
            if (routine != null || watchdog != null || completion != null) feedback?.Clear();
            ++generation;
            if (routine != null) host.StopCoroutine(routine);
            if (watchdog != null) host.StopCoroutine(watchdog);
            routine = null;
            watchdog = null;
            if (completion != null)
            {
                oldCompletion = completion;
                OldCallbackSessionId = CurrentSessionId;
                historicalCompletions[CurrentSessionId] = oldCompletion;
                completion = null;
                oldCompletion(BattlePlaybackStatus.Cancelled);
            }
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

        private IEnumerator PlayBatch(BattleEventBatch batch, int version, BattleMovementReceipt receipt)
        {
            // 空批次也异步完成，保证会话有机会先记录本次播放代际。
            yield return null;
            foreach (var item in batch.Events)
            {
                if (version != generation) yield break;
                while (paused) yield return null;
                BattleDemoActor actor = null;
                if (item.ActorId.HasValue) actors.TryGetValue(item.ActorId.Value, out actor);
                switch (item.Kind)
                {
                    case BattleEventKind.Moved:
                        if (actor != null)
                        {
                            var alreadyPresented = receipt != null && receipt.Matches(CurrentSessionId, batch, item);
                            if (alreadyPresented) { PresentedMovementCount++; receipt = null; }
                            else AnimatedMovementCount++;
                            if (!alreadyPresented) actor.Play(CharacterMotion.Walk);
                            foreach (var point in alreadyPresented ? System.Array.Empty<BattlePoint>() : item.Path)
                            {
                                var destination = new Vector2((float)point.X, (float)point.Z);
                                actor.Face(destination);
                                while (Vector2.Distance(actor.Point, destination) > BattleDemoPlaybackPolicy.MovementArrivalToleranceMetres)
                                {
                                    if (version != generation) yield break;
                                    if (!paused) actor.SetPosition(Vector2.MoveTowards(actor.Point, destination,
                                        movementSpeed * BattleDemoPlaybackPolicy.FrameStepSeconds(Time.unscaledDeltaTime)));
                                    yield return null;
                                }
                            }
                            if (item.After != null) actor.Apply(item.After, true);
                            actor.Play(CharacterMotion.Idle);
                        }
                        break;
                    case BattleEventKind.ActionStarted:
                        if (actor != null)
                        {
                            if (item.TargetActorId.HasValue && actors.TryGetValue(item.TargetActorId.Value, out var target)) actor.Face(target.Point);
                            if (item.GroundTarget.HasValue) actor.Face(new Vector2((float)item.GroundTarget.Value.X, (float)item.GroundTarget.Value.Z));
                            actor.Play(item.Command == BattleCommandKind.Attack ? CharacterMotion.Attack :
                                item.Command == BattleCommandKind.Fireball ? CharacterMotion.Skill : CharacterMotion.Idle, true);
                            feedback?.Present(item);
                            yield return Delay(BattleDemoPlaybackPolicy.ActionDurationSeconds(item.Command), version);
                        }
                        break;
                    case BattleEventKind.CastStarted:
                    case BattleEventKind.CastCompleted:
                        if (actor != null) actor.Play(CharacterMotion.Skill, true);
                        feedback?.Present(item);
                        yield return Delay(BattleDemoPlaybackPolicy.CastPresentationSeconds, version);
                        break;
                    case BattleEventKind.DamageApplied:
                        if (item.After != null && actors.TryGetValue(item.After.ActorId, out var damaged))
                        {
                            damaged.Apply(item.After, false);
                            damaged.Play(damaged.IsAlive ? CharacterMotion.Hurt : CharacterMotion.Down, true);
                        }
                        feedback?.Present(item);
                        yield return Delay(BattleDemoPlaybackPolicy.DamagePresentationSeconds, version);
                        break;
                    case BattleEventKind.ActorDied:
                        if (item.After != null && actors.TryGetValue(item.After.ActorId, out var dead))
                        { dead.Apply(item.After, false); dead.Play(CharacterMotion.Down, true); }
                        yield return Delay(BattleDemoPlaybackPolicy.DeathPresentationSeconds, version);
                        break;
                    case BattleEventKind.BattleEnded:
                        feedback?.Present(item);
                        if (item.Outcome == BattleOutcome.Victory)
                            foreach (var view in actors.Values)
                                if (view.ActorId <= 2 && view.IsAlive) view.Play(CharacterMotion.Victory, true);
                        yield return Delay(BattleDemoPlaybackPolicy.BattleEndPresentationSeconds, version);
                        break;
                }
                if (version != generation) yield break;
                if (item.After != null && actors.TryGetValue(item.After.ActorId, out var changed))
                    changed.Apply(item.After, item.Kind == BattleEventKind.Moved);
                observed?.Invoke(item);
            }
            if (version != generation) yield break;
            foreach (var actor in actors.Values)
                if (actor.IsAlive) actor.Play(CharacterMotion.Idle);
            routine = null;
            if (SuppressNextCompletion)
            {
                SuppressNextCompletion = false;
                // 模拟丢回调时仍保留独立看门狗，与表现协程异常退出使用相同兜底。
                yield break;
            }
            Finish(version, BattlePlaybackStatus.Completed);
        }

        private IEnumerator Watchdog(BattleEventBatch batch, int version, double timeoutSeconds)
        {
            double elapsed = 0;
            while (elapsed < timeoutSeconds && version == generation && completion != null)
            {
                if (!paused) elapsed += BattleDemoPlaybackPolicy.FrameStepSeconds(Time.unscaledDeltaTime);
                yield return null;
            }
            if (version != generation || completion == null) yield break;
            if (routine != null) host.StopCoroutine(routine);
            routine = null;
            watchdog = null;
            // 只将视图同步到核心已结算终态；不在兜底中重算 HP、AT、目标或伤害。
            try
            {
                foreach (var item in batch.Events)
                    if (item.After != null && actors.TryGetValue(item.After.ActorId, out var actor)) actor.Apply(item.After, true);
                foreach (var actor in actors.Values) actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
            }
            catch (Exception error) { Debug.LogWarning("[ATBattle] 播放超时后的视图恢复失败: " + error.Message); }
            finally { Finish(version, BattlePlaybackStatus.TimedOut); }
        }

        private void Finish(int version, BattlePlaybackStatus status)
        {
            if (version != generation || completion == null) return;
            if (watchdog != null) host.StopCoroutine(watchdog);
            watchdog = null;
            oldCompletion = completion; completion = null;
            OldCallbackSessionId = CurrentSessionId;
            historicalCompletions[CurrentSessionId] = oldCompletion;
            oldCompletion(status);
        }

        private IEnumerator Delay(float seconds, int version)
        {
            double elapsed = 0;
            while (elapsed < seconds && version == generation)
            {
                if (!paused) elapsed += BattleDemoPlaybackPolicy.FrameStepSeconds(Time.unscaledDeltaTime);
                yield return null;
            }
        }
    }
}
