using System;
using System.Collections.Generic;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity;
using NUnit.Framework;

namespace ATFramework.Tests.BattleSession
{
    /// <summary>Uses the real reflected business entry without a compile dependency on HotUpdate.</summary>
    public sealed class BattleSessionIntegrationTests
    {
        [SetUp] public void SetUp() => GameArchitecture.ShutdownIfInitialized();
        [TearDown] public void TearDown() => GameArchitecture.ShutdownIfInitialized();

        private static IBattleSessionSystem Start()
        {
            GameArchitecture.InitArchitecture();
            HotUpdateEntryPoint.Run();
            return GameArchitecture.Interface.GetSystem<IBattleSessionSystem>();
        }

        [Test]
        public void ReflectedEntryRegistersAndRepeatedEntryKeepsTheSameSession()
        {
            var session = Start();
            Assert.That(session, Is.Not.Null);
            Assert.That(session.Initialized, Is.True);
            Assert.That(session.Begin(BattleDemoDefinitions.CreateInitial()).Accepted, Is.False);
            HotUpdateEntryPoint.Run();
            Assert.That(GameArchitecture.Interface.GetSystem<IBattleSessionSystem>(), Is.SameAs(session));
            session.Bind(new OpenSpace(), new Playback());
            Assert.That(session.Begin(BattleDemoDefinitions.CreateInitial()).Accepted, Is.True);
        }

        [Test]
        public void PendingBatchBlocksSubmitAndAckCannotReenterPump()
        {
            var session = Start(); var play = new Playback();
            session.Bind(new OpenSpace(), play); session.Begin(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive));
            var id = session.SessionId;
            Assert.That(session.Pump(id), Is.True);
            var state = session.Snapshot;
            var intent = new BattleActionIntent(1, state.DecisionToken.Value, BattleCommandKind.Wait);
            Assert.That(session.Submit(id, intent).Reason, Is.EqualTo("Busy"));
            Assert.That(session.Pump(id), Is.False);
            play.Finish();
            Assert.That(session.Submit(id, intent).Accepted, Is.True);
            var revision = session.Snapshot.StateRevision;
            play.Finish(); play.Finish();
            Assert.That(session.Snapshot.StateRevision, Is.EqualTo(revision));
            Assert.That(session.Submit(id, intent).Accepted, Is.False);
        }

        [Test]
        public void PreviousBindingCannotCompletePauseOrSubmitIntoReplacement()
        {
            var session = Start(); var play = new Playback();
            session.Bind(new OpenSpace(), play); session.Begin(BattleDemoDefinitions.CreateInitial());
            var oldId = session.SessionId; var oldBinding = session.BindingId;
            session.Pump(oldId); var oldCompletion = play.Completion;
            session.Unbind(); session.Bind(new OpenSpace(), play); session.Begin(BattleDemoDefinitions.CreateInitial());
            session.Pump(session.SessionId); var batch = session.PendingBatch;
            oldCompletion(BattlePlaybackStatus.Completed);
            Assert.That(session.PendingBatch, Is.SameAs(batch));
            Assert.That(session.SetPaused(oldBinding, true), Is.False);
            Assert.That(session.IsPaused, Is.False);
            Assert.That(session.Submit(oldId, null).Reason, Is.EqualTo("StaleSession"));
        }

        private sealed class Playback : IBattlePlayback
        {
            public Action<BattlePlaybackStatus> Completion;
            public void Play(long sessionId, BattleEventBatch batch, Action<BattlePlaybackStatus> completed) => Completion = completed;
            public void Finish() => Completion?.Invoke(BattlePlaybackStatus.Completed);
            public void Cancel() { }
            public void SetPaused(bool paused) { }
        }
        private sealed class OpenSpace : IBattleSpace
        {
            public long MapVersion => 1;
            public BattlePathResult FindPath(BattlePoint a, BattlePoint b, double r) => new BattlePathResult(BattlePathStatus.Complete, new[] { a, b });
            public bool IsPointWalkable(BattlePoint p, double r) => p.IsFinite;
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double r) => true;
            public bool HasLineOfSight(BattlePoint a, BattlePoint b) => true;
        }
    }
}
