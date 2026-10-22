using System;
using System.Collections;
using System.Collections.Generic;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Presentation;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>Ordered, cancellable observation of already-settled events. No animation callback mutates rules.</summary>
    public sealed class BattleDemoPlayback : IBattlePlayback
    {
        private readonly MonoBehaviour host;
        private readonly IDictionary<int, BattleDemoActor> actors;
        private readonly Action<BattleEvent> observed;
        private readonly float movementSpeed;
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

        public BattleDemoPlayback(MonoBehaviour owner, IDictionary<int, BattleDemoActor> views,
            float speed, Action<BattleEvent> onObserved, BattleDemoFeedback eventFeedback = null)
        { host = owner; actors = views; movementSpeed = Mathf.Max(0.1f, speed); observed = onObserved; feedback = eventFeedback; }

        public void Play(long sessionId, BattleEventBatch batch, Action<BattlePlaybackStatus> completed)
        {
            Cancel();
            if (CurrentSessionId != sessionId) feedback?.Clear();
            CurrentSessionId = sessionId;
            completion = completed;
            var version = ++generation;
            routine = host.StartCoroutine(PlayBatch(batch, version));
            watchdog = host.StartCoroutine(Watchdog(batch, version));
        }

        public void Cancel()
        {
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

        /// <summary>Deliberately re-delivers an old callback so session-generation guards can be tested.</summary>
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

        private IEnumerator PlayBatch(BattleEventBatch batch, int version)
        {
            // Always yield once: an empty/immediate batch still observes the same asynchronous gate.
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
                            actor.Play(CharacterMotion.Walk);
                            foreach (var point in item.Path)
                            {
                                var destination = new Vector2((float)point.X, (float)point.Z);
                                actor.Face(destination);
                                while (Vector2.Distance(actor.Point, destination) > 0.001f)
                                {
                                    if (version != generation) yield break;
                                    if (!paused) actor.SetPosition(Vector2.MoveTowards(actor.Point, destination,
                                        movementSpeed * Mathf.Min(Time.unscaledDeltaTime, 0.05f)));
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
                            yield return Delay(item.Command == BattleCommandKind.Attack ? 0.28f : 0.12f, version);
                        }
                        break;
                    case BattleEventKind.CastStarted:
                    case BattleEventKind.CastCompleted:
                        if (actor != null) actor.Play(CharacterMotion.Skill, true);
                        feedback?.Present(item);
                        yield return Delay(0.3f, version);
                        break;
                    case BattleEventKind.DamageApplied:
                        if (item.After != null && actors.TryGetValue(item.After.ActorId, out var damaged))
                        {
                            damaged.Apply(item.After, false);
                            damaged.Play(damaged.IsAlive ? CharacterMotion.Hurt : CharacterMotion.Down, true);
                        }
                        feedback?.Present(item);
                        yield return Delay(0.22f, version);
                        break;
                    case BattleEventKind.ActorDied:
                        if (item.After != null && actors.TryGetValue(item.After.ActorId, out var dead))
                        { dead.Apply(item.After, false); dead.Play(CharacterMotion.Down, true); }
                        yield return Delay(0.28f, version);
                        break;
                    case BattleEventKind.BattleEnded:
                        feedback?.Present(item);
                        if (item.Outcome == BattleOutcome.Victory)
                            foreach (var view in actors.Values)
                                if (view.ActorId <= 2 && view.IsAlive) view.Play(CharacterMotion.Victory, true);
                        yield return Delay(0.45f, version);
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
                // Leave the independent watchdog armed, exactly as for a lost renderer callback.
                yield break;
            }
            Finish(version, BattlePlaybackStatus.Completed);
        }

        private IEnumerator Watchdog(BattleEventBatch batch, int version)
        {
            var elapsed = 0f;
            var timeout = 3f;
            foreach (var item in batch.Events)
                if (item.Command == BattleCommandKind.Fireball || item.Kind == BattleEventKind.CastStarted || item.Kind == BattleEventKind.CastCompleted)
                { timeout = 5f; break; }
            while (elapsed < timeout && version == generation && completion != null)
            {
                if (!paused) elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                yield return null;
            }
            if (version != generation || completion == null) yield break;
            if (routine != null) host.StopCoroutine(routine);
            routine = null;
            watchdog = null;
            // Snap views to the already-settled batch facts; this changes no HP, AT or target in the core.
            try
            {
                foreach (var item in batch.Events)
                    if (item.After != null && actors.TryGetValue(item.After.ActorId, out var actor)) actor.Apply(item.After, true);
                foreach (var actor in actors.Values) actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
            }
            catch (Exception error) { Debug.LogWarning("[ATBattle] Playback timeout visual recovery: " + error.Message); }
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
            var elapsed = 0f;
            while (elapsed < seconds && version == generation)
            {
                if (!paused) elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                yield return null;
            }
        }
    }
}
