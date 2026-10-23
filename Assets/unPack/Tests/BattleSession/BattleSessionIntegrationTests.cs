using System;
using System.Collections.Generic;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity;
using NUnit.Framework;

namespace ATFramework.Tests.BattleSession
{
    /// <summary>通过真实反射业务入口验证会话，不增加测试程序集对 HotUpdate 的编译依赖。</summary>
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

        [Test]
        public void PausedRebindResumesReusedPlaybackAndKeepsCachedSnapshotDuringCompletion()
        {
            var session = Start(); var play = new Playback();
            session.Bind(new OpenSpace(), play); session.Begin(BattleDemoDefinitions.CreateInitial());
            session.SetPaused(session.BindingId, true);
            session.Unbind();
            Assert.That(play.Paused, Is.True, "测试端口取消后故意保留暂停状态");
            session.Bind(new OpenSpace(), play);
            Assert.That(play.Paused, Is.False);
            Assert.That(session.Begin(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive)).Accepted, Is.True);
            var initial = session.Snapshot;
            Assert.That(session.Snapshot, Is.SameAs(initial));
            session.Pump(session.SessionId);
            var decision = session.Snapshot;
            Assert.That(decision, Is.Not.SameAs(initial));
            play.Finish(BattlePlaybackStatus.TimedOut);
            Assert.That(session.Snapshot, Is.SameAs(decision), "表现完成不读取或改变核心快照");
            var intent = new BattleActionIntent(1, decision.DecisionToken.Value, BattleCommandKind.Wait);
            Assert.That(session.Evaluate(session.SessionId, intent).Accepted, Is.True);
            Assert.That(session.Snapshot, Is.SameAs(decision), "普通预览保留缓存身份");
            Assert.That(session.Submit(session.SessionId, intent).Accepted, Is.True);
            Assert.That(session.Snapshot, Is.Not.SameAs(decision));
            play.Finish(BattlePlaybackStatus.Cancelled);
            var diagnostics = session.ExportDiagnostics();
            Assert.That(diagnostics, Does.Contain("status=TimedOut"));
            Assert.That(diagnostics, Does.Contain("status=Cancelled"));
        }

        [Test]
        public void PreviewFaultRefreshesCachedSnapshotAndBindPauseFailureFaultsSession()
        {
            var session = Start(); var play = new Playback(); var space = new OpenSpace();
            session.Bind(space, play); session.Begin(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive));
            session.Pump(session.SessionId); play.Finish();
            var held = session.Snapshot;
            space.ThrowOnPoint = true;
            var intent = new BattleActionIntent(1, held.DecisionToken.Value, BattleCommandKind.Wait);
            Assert.That(session.Evaluate(session.SessionId, intent).Accepted, Is.False);
            Assert.That(session.Phase, Is.EqualTo(BattleSessionPhase.Faulted));
            Assert.That(session.Snapshot.Phase, Is.EqualTo(BattlePhase.Faulted));
            Assert.That(session.Snapshot, Is.Not.SameAs(held));
            Assert.That(held.Phase, Is.EqualTo(BattlePhase.AwaitDecision));
            Assert.That(session.ExportDiagnostics(), Does.Contain("CoreFault"));
            session.Unbind();
            Assert.That(session.Snapshot, Is.Null);
            play.ThrowOnPause = true;
            session.Bind(new OpenSpace(), play);
            Assert.That(session.Phase, Is.EqualTo(BattleSessionPhase.Faulted));
            Assert.That(session.Begin(BattleDemoDefinitions.CreateInitial()).Accepted, Is.False);
        }

        [Test]
        public void PresentedMovementBindsBeforePlayAndStaleRevisionCannotAuthenticate()
        {
            var session = Start(); var play = new Playback();
            session.Bind(new OpenSpace(), play);
            var initial = BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive);
            session.Begin(new BattleInitialSnapshot(initial.Definition, initial.Actors, initial.Opening, at: 100));
            var sid = session.SessionId; session.Pump(sid); play.Finish();
            var before = session.Snapshot; var endpoint = new BattlePoint(-1, -4);
            var intent = new BattleActionIntent(1, before.DecisionToken.Value, BattleCommandKind.Wait, endpoint);
            var request = new BattlePresentedMovement(sid, before.DecisionToken.Value, before.StateRevision, 1, before.GetActor(1).Position, endpoint);
            Assert.That(request.Matches(sid, before, intent), Is.True);
            Assert.That(session.Submit(sid, intent, request).Accepted, Is.True);
            Assert.That(session.Snapshot.GetActor(1).ReadyAt, Is.EqualTo(170), "AT100 + 待机40 + 最终路径3米×10");
            Assert.That(play.ReceiptAtPlay, Is.Not.Null, "Submit 返回前的 Play 已收到认证回执");
            Assert.That(play.ReceiptAtPlay.ActionId, Is.EqualTo(session.PendingBatch.ActionId));
            Assert.That(play.ReceiptAtPlay.BatchId, Is.EqualTo(session.PendingBatch.BatchId));
            Assert.That(request.Matches(sid, session.Snapshot, intent), Is.False);
            play.Finish();
            session.Unbind(); session.Bind(new OpenSpace(), play);
            session.Begin(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive));
            session.Pump(session.SessionId); play.Finish();
            var state = session.Snapshot;
            var next = new BattleActionIntent(1, state.DecisionToken.Value, BattleCommandKind.Wait, endpoint);
            Assert.That(session.Submit(session.SessionId, next, request).Accepted, Is.True);
            Assert.That(play.ReceiptAtPlay, Is.Null, "旧会话回执不认证新批次");
        }

        [Test]
        public void FaultFactIsPresentedOnceAndCompletionCannotAdvanceOrSoftenCoreFault()
        {
            var session = Start(); var play = new Playback(); var space = new OpenSpace();
            session.Bind(space, play); session.Begin(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive));
            session.Pump(session.SessionId); play.Finish();
            var before = session.Snapshot; space.ThrowOnPoint = true;
            var intent = new BattleActionIntent(1, before.DecisionToken.Value, BattleCommandKind.Wait);
            var reply = session.Submit(session.SessionId, intent);
            Assert.That(reply.Accepted, Is.False);
            Assert.That(session.PendingBatch, Is.Not.Null);
            Assert.That(session.PendingBatch.Events[0].Payload, Is.TypeOf<BattleFaultedPayload>());
            Assert.That(session.PendingBatch.BatchId, Is.EqualTo(session.Snapshot.LastBatchId));
            Assert.That(play.Plays, Is.EqualTo(2));
            var held = session.Snapshot;
            var recursiveAdvance = false;
            Action observer = () => recursiveAdvance |= session.Pump(session.SessionId);
            session.Changed += observer; play.Finish(BattlePlaybackStatus.TimedOut); session.Changed -= observer;
            play.Finish();
            Assert.That(recursiveAdvance, Is.False);
            Assert.That(session.Snapshot, Is.SameAs(held));
            Assert.That(session.Snapshot.Phase, Is.EqualTo(BattlePhase.Faulted));
            Assert.That(session.Phase, Is.EqualTo(BattleSessionPhase.Faulted));
            Assert.That(session.Evaluate(session.SessionId, intent).Accepted, Is.False);
            Assert.That(play.Plays, Is.EqualTo(2));
        }

        [Test]
        public void ExplicitPartyVictoryTransferKeepsDownedResourcesAndRejectsDuplicates()
        {
            var initial = BattleDemoDefinitions.CreateInitial();
            var party = new PartyState(initial.Definition);
            Assert.That(party.SetResources(1, 0, 0).Accepted, Is.True);
            Assert.That(party.SetResources(2, 20, 10).Accepted, Is.True);
            var resources = party.ReadSnapshot();
            var states = new List<ActorInitialState>();
            foreach (var actor in initial.Actors)
                states.Add(new ActorInitialState(actor.ActorId, actor.Position, actor.ActorId > 2 ? 0 : actor.Hp, actor.Ep));
            var captured = party.CaptureInitial(new BattleInitialSnapshot(initial.Definition, states));
            Assert.That(captured.Actors[0].Hp, Is.Zero);
            Assert.That(captured.Actors[1].Ep, Is.EqualTo(10));
            var session = Start(); var play = new Playback(); session.Bind(new OpenSpace(), play);
            Assert.That(session.Begin(captured).Accepted, Is.True);
            Assert.That(party.BindBattle(session.SessionId, resources.Revision).Accepted, Is.True);
            Assert.That(party.ReadSnapshot(), Is.SameAs(resources), "开始战斗只是读取队伍快照");
            var result = session.Snapshot.Result;
            Assert.That(party.ApplyVictory(session.SessionId, result).Accepted, Is.True);
            Assert.That(party.ReadSnapshot().GetActor(1).Hp, Is.Zero, "胜利不会复活倒地队员");
            party.SetResources(2, 25, 11); var explored = party.ReadSnapshot();
            Assert.That(party.ApplyVictory(session.SessionId, result).Accepted, Is.False);
            Assert.That(party.ApplyVictory(session.SessionId + 1, result).Accepted, Is.False, "旧结果不能换会话编号重复交接");
            Assert.That(party.ReadSnapshot(), Is.SameAs(explored));
        }

        [Test]
        public void InjectedDecisionPlannerUsesSameAuthorityAndExpiresItsReadPort()
        {
            var session = Start(); var play = new Playback(); var planner = new WaitPlanner();
            session.Bind(new OpenSpace(), play, planner);
            var initial = BattleDemoDefinitions.CreateInitial(); var states = new List<ActorInitialState>();
            foreach (var actor in initial.Actors)
                states.Add(new ActorInitialState(actor.ActorId, actor.Position, actor.Hp, actor.Ep, actor.ActorId == 3 ? 0 : 100));
            session.Begin(new BattleInitialSnapshot(initial.Definition, states, BattleOpening.FixedFixture));
            session.Pump(session.SessionId); play.Finish();
            var before = session.Snapshot; var plan = session.PlanAi(session.SessionId);
            Assert.That(plan.Accepted, Is.True);
            Assert.That(planner.Calls, Is.EqualTo(1));
            Assert.That(session.Snapshot, Is.SameAs(before));
            Assert.Throws<InvalidOperationException>(() => planner.Context.Evaluate(plan.Intent));
            Assert.That(session.Submit(session.SessionId, plan.Intent).Accepted, Is.True);
            var settled = session.Snapshot;
            play.Finish(BattlePlaybackStatus.Faulted);
            Assert.That(session.Phase, Is.EqualTo(BattleSessionPhase.Faulted));
            Assert.That(session.Snapshot, Is.SameAs(settled));
            Assert.That(session.Snapshot.Phase, Is.Not.EqualTo(BattlePhase.Faulted));
            Assert.That(session.Pump(session.SessionId), Is.False);
        }

        private sealed class WaitPlanner : IBattleDecisionPlanner
        {
            public int Calls;
            public IBattleDecisionContext Context;
            public BattleAiPlan Plan(IBattleDecisionContext context, IBattlePlanningClock clock)
            {
                Calls++; Context = context;
                var intent = BattleActionIntent.UseAbility(context.Snapshot.DecisionActorId.Value,
                    context.Snapshot.DecisionToken.Value, BattleAbilityIds.Wait);
                return new BattleAiPlan(intent, false, "测试策略", 1, 0, 0);
            }
        }

        private sealed class Playback : IBattlePlayback, IBattlePresentedMovementPlayback
        {
            public Action<BattlePlaybackStatus> Completion;
            private BattleMovementReceipt nextReceipt;
            public BattleMovementReceipt ReceiptAtPlay;
            public void BindPresentedMovement(BattleMovementReceipt receipt) => nextReceipt = receipt;
            public bool Paused;
            public bool ThrowOnPause;
            public int Plays;
            public void Play(long sessionId, BattleEventBatch batch, Action<BattlePlaybackStatus> completed)
            { Plays++; ReceiptAtPlay = nextReceipt; nextReceipt = null; Completion = completed; }
            public void Finish(BattlePlaybackStatus status = BattlePlaybackStatus.Completed) => Completion?.Invoke(status);
            public void Cancel() { }
            public void SetPaused(bool paused)
            {
                if (ThrowOnPause) throw new InvalidOperationException("测试暂停端口异常");
                Paused = paused;
            }
        }
        private sealed class OpenSpace : IBattleSpace
        {
            public long MapVersion => 1;
            public bool ThrowOnPoint;
            public BattlePathResult FindPath(BattlePoint a, BattlePoint b, double r) => new BattlePathResult(BattlePathStatus.Complete, new[] { a, b });
            public bool IsPointWalkable(BattlePoint p, double r)
            {
                if (ThrowOnPoint) throw new InvalidOperationException("测试空间查询异常");
                return p.IsFinite;
            }
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double r) => true;
            public bool HasLineOfSight(BattlePoint a, BattlePoint b) => true;
        }
    }
}
