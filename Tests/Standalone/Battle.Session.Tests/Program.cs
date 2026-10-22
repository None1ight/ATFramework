using System;
using System.Collections.Generic;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.HotUpdate.Battle;
using QFramework;

internal static class Program
{
    private static int passed;
    private static void Main()
    {
        Test("注册前NotReady及两种绑定时序", StartupOrdering);
        Test("播放门禁与重复确认", PlaybackGate);
        Test("新实例拒绝旧请求和旧回调", StaleSessions);
        Test("暂停不推进AT", Pause);
        Test("初态结束也交付一次批次", InitialEnded);
        Test("三次重试始终原快照", RetryOriginal);
        Test("AI经会话公共提交", Ai);
        Test("暂停重置复用播放器及同步异常", PausedRebind);
        Test("不可变快照缓存及预览故障刷新", SnapshotCache);
        Test("AI回退与播放降级历史保留", DiagnosticHistory);
        Test("诊断容量明确记录截断", BoundedDiagnostics);
        Test("反初始化旧端口无效", Shutdown);
        Console.WriteLine("PASS " + passed + "/12 session tests (pure C#, actual QFramework source)");
    }
    private static void Test(string name, Action action)
    {
        GameArchitecture.ShutdownIfInitialized();
        try { action(); passed++; Console.WriteLine("PASS " + name); }
        finally { GameArchitecture.ShutdownIfInitialized(); }
    }
    private static IBattleSessionSystem Registered()
    {
        var app = GameArchitecture.Interface;
        var system = new BattleSessionSystem();
        app.RegisterSystem<IBattleSessionSystem>(system);
        return system;
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void StartupOrdering()
    {
        var app = GameArchitecture.Interface;
        Check(!app.SendCommand(new SubmitBattleActionCommand(0, null)).Accepted, "unregistered command must reject");
        var first = Registered();
        Check(first.Initialized && first.Phase == BattleSessionPhase.Unbound, "late registration must initialize");
        Check(!first.Begin(BattleDemoDefinitions.CreateInitial()).Accepted, "unbound is not battle ready");
        var play = new Player(); first.Bind(new OpenSpace(), play);
        Check(first.Begin(BattleDemoDefinitions.CreateInitial()).Accepted, "late binding begins");
        first.Unbind();
        var second = new BattleSessionSystem(); second.Bind(new OpenSpace(), play);
        app.RegisterSystem<IBattleSessionSystem>(second);
        Check(second.Initialized && second.Begin(BattleDemoDefinitions.CreateInitial()).Accepted, "pre-registration binding begins");
    }
    private static void PlaybackGate()
    {
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p);
        s.Begin(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive));
        var id = s.SessionId; Check(s.Pump(id), "first advance");
        Check(s.PendingBatch != null && !s.Pump(id), "pending output blocks advancement");
        var state = s.Snapshot;
        var intent = new BattleActionIntent(state.DecisionActorId.Value, state.DecisionToken.Value, BattleCommandKind.Wait);
        Check(!s.Submit(id, intent).Accepted, "pending output blocks commands");
        p.Finish();
        Check(s.Submit(id, intent).Accepted, "accept one decision");
        var at = s.Snapshot.At; var batch = s.PendingBatch;
        Check(!s.Submit(id, intent).Accepted, "repeat command rejected");
        p.Finish(); p.Finish();
        Check(s.PendingBatch == null && s.Snapshot.At == at, "ACK never advances core, including duplicate ACK");
        Check(!s.Submit(id, intent).Accepted, "consumed decision still rejected after playback");
        Check(s.ExportDiagnostics().Contains("Submit actor=1"), "diagnostic records accepted intent");
    }
    private static void StaleSessions()
    {
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p);
        s.Begin(BattleDemoDefinitions.CreateInitial()); var old = s.SessionId; s.Pump(old);
        var oldAck = p.Completion;
        s.Unbind(); s.Bind(new OpenSpace(), p); s.Begin(BattleDemoDefinitions.CreateInitial());
        var current = s.SessionId; s.Pump(current); var pending = s.PendingBatch;
        oldAck(BattlePlaybackStatus.Completed);
        Check(ReferenceEquals(pending, s.PendingBatch), "late callback cannot consume new batch with reused batch id");
        Check(!s.Pump(old) && !s.Submit(old, null).Accepted, "stale input rejected before intent validation");
    }
    private static void Pause()
    {
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p); s.Begin(BattleDemoDefinitions.CreateInitial());
        var at = s.Snapshot.At; var binding = s.BindingId; s.SetPaused(binding, true);
        Check(p.Paused && !s.Pump(s.SessionId) && s.Snapshot.At == at, "pause freezes authority");
        s.SetPaused(binding, false); Check(s.Pump(s.SessionId), "resume one explicit step");
        s.Unbind(); s.Bind(new OpenSpace(), p);
        Check(!s.SetPaused(binding, true) && !s.IsPaused, "old scene cannot pause new binding");
    }
    private static void InitialEnded()
    {
        var full = BattleDemoDefinitions.CreateInitial(); var actors = new List<ActorInitialState>();
        foreach (var a in full.Actors) actors.Add(new ActorInitialState(a.ActorId, a.Position, a.ActorId > 2 ? 0 : a.Hp, a.Ep));
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p);
        Check(s.Begin(new BattleInitialSnapshot(full.Definition, actors)).Accepted, "valid terminal initial state");
        Check(s.Pump(s.SessionId) && s.PendingBatch != null, "initial end batch observable");
        p.Finish(); Check(!s.Pump(s.SessionId), "end output delivered once");
    }
    private static BattleInitialSnapshot LosingInitial()
    {
        var definitions = new[]
        {
            new ActorDefinition(1,"H01",BattleTeam.Player,1,0,1,0,0,0,100,5,1.2),
            new ActorDefinition(2,"H02",BattleTeam.Player,1,60,1,1,0,0,100,4,5.5,true),
            new ActorDefinition(3,"E01",BattleTeam.Enemy,100,0,100,0,0,0,100,5,10),
            new ActorDefinition(4,"E02",BattleTeam.Enemy,100,0,100,0,0,0,100,5,10)
        };
        return new BattleInitialSnapshot(new BattleDefinition(definitions),new[]{
            new ActorInitialState(1,new BattlePoint(0,0),1,0,10),new ActorInitialState(2,new BattlePoint(0,2),1,60,10),
            new ActorInitialState(3,new BattlePoint(2,0),100,0,1),new ActorInitialState(4,new BattlePoint(2,2),100,0,1)
        },BattleOpening.FixedFixture,snapshotId:"immutable-loss");
    }
    private static void Lose(IBattleSessionSystem s, Player p)
    {
        for(var i=0;i<100;i++)
        {
            if(s.PendingBatch!=null){p.Finish();continue;}
            var state=s.Snapshot;if(state.Phase==BattlePhase.Ended)return;
            if(state.Phase==BattlePhase.CanAdvance){s.Pump(s.SessionId);continue;}
            var actor=state.GetActor(state.DecisionActorId.Value);
            if(actor.Team==BattleTeam.Enemy)
            {
                var plan=s.PlanAi(s.SessionId,new ZeroClock());Check(plan.Accepted,"AI plan");
                Check(s.Submit(s.SessionId,plan.Intent).Accepted,"AI public submit");
            }
            else Check(s.Submit(s.SessionId,new BattleActionIntent(actor.ActorId,state.DecisionToken.Value,BattleCommandKind.Wait)).Accepted,"player wait");
        }
        throw new Exception("battle failed to terminate");
    }
    private static void RetryOriginal()
    {
        var s=Registered();var p=new Player();s.Bind(new OpenSpace(),p);var initial=LosingInitial();s.Begin(initial);
        for(var i=0;i<3;i++)
        {
            Lose(s,p);Check(s.Snapshot.Result.Outcome==BattleOutcome.Defeat,"loss fixture");
            var old=s.SessionId;var oldAck=p.Completion;Check(s.Retry(old).Accepted,"retry accepted");
            Check(s.SessionId!=old&&ReferenceEquals(s.InitialSnapshot,initial),"original immutable snapshot retained");
            Check(s.Snapshot.GetActor(1).Hp==1&&s.Snapshot.GetActor(2).Ep==60&&s.Snapshot.At==0,"initial resources restored");
            Check(!s.Retry(old).Accepted,"double click retry old id rejected");
            s.Pump(s.SessionId);var pending=s.PendingBatch;oldAck(BattlePlaybackStatus.Completed);
            Check(ReferenceEquals(s.PendingBatch,pending),"old ACK isolated across retry");p.Finish();
        }
    }
    private static void Ai()
    {
        var s=Registered();var p=new Player();s.Bind(new OpenSpace(),p);s.Begin(LosingInitial());s.Pump(s.SessionId);p.Finish();
        var before=s.Snapshot;var result=s.PlanAi(s.SessionId,new ZeroClock());
        Check(result.Accepted&&result.Intent!=null&&s.Snapshot.StateRevision==before.StateRevision,"planning is read only");
        Check(s.Submit(s.SessionId,result.Intent).Accepted,"AI authority submit");
    }
    private static void PausedRebind()
    {
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p);
        Check(s.Begin(BattleDemoDefinitions.CreateInitial()).Accepted, "first battle begins");
        Check(s.SetPaused(s.BindingId, true) && p.Paused, "player paused before reset");
        s.Unbind();
        Check(p.Paused, "test player Cancel deliberately retains pause");
        s.Bind(new OpenSpace(), p);
        Check(!s.IsPaused && !p.Paused, "binding explicitly resumes reused player");
        Check(s.Begin(BattleDemoDefinitions.CreateInitial()).Accepted && s.Pump(s.SessionId), "new battle presents first batch");
        p.Finish(); Check(s.PendingBatch == null && s.Phase == BattleSessionPhase.Active, "first batch completes after reset");
        p.ThrowOnPause = true;
        Check(!s.SetPaused(s.BindingId, true) && s.Phase == BattleSessionPhase.Faulted, "pause port exception faults session");
        Check(s.ExportDiagnostics().Contains("Fault Pause synchronization failed"), "pause fault recorded");
        s.Unbind(); s.Bind(new OpenSpace(), p);
        Check(s.Phase == BattleSessionPhase.Faulted, "binding pause exception faults session");
        Check(!s.Begin(BattleDemoDefinitions.CreateInitial()).Accepted, "failed binding cannot begin battle");
        Check(s.ExportDiagnostics().Contains("Fault Bind pause synchronization failed"), "binding fault recorded");
    }
    private static void SnapshotCache()
    {
        var s = Registered(); var p = new Player(); var space = new OpenSpace(); s.Bind(space, p);
        s.Begin(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive));
        var initial = s.Snapshot;
        Check(ReferenceEquals(initial, s.Snapshot), "unchanged getters reuse immutable snapshot");
        s.Pump(s.SessionId); var decision = s.Snapshot;
        Check(!ReferenceEquals(initial, decision) && initial.Phase == BattlePhase.CanAdvance, "advance replaces cache and preserves old view");
        p.Finish(); Check(ReferenceEquals(decision, s.Snapshot), "playback completion does not reread authority");
        var intent = new BattleActionIntent(decision.DecisionActorId.Value, decision.DecisionToken.Value, BattleCommandKind.Wait);
        Check(s.Evaluate(s.SessionId, intent).Accepted && ReferenceEquals(decision, s.Snapshot), "normal preview preserves cache identity");
        Check(!s.Submit(s.SessionId, new BattleActionIntent(1, decision.DecisionToken.Value + 1, BattleCommandKind.Wait)).Accepted &&
            ReferenceEquals(decision, s.Snapshot), "ordinary rejected submit preserves cached snapshot");
        Check(s.Submit(s.SessionId, intent).Accepted && !ReferenceEquals(decision, s.Snapshot), "accepted submit refreshes cache");
        var submitted = s.Snapshot; p.Finish();
        Check(ReferenceEquals(submitted, s.Snapshot), "submit playback completion preserves cache");
        s.Pump(s.SessionId); p.Finish();
        var beforeFault = s.Snapshot;
        space.ThrowOnPoint = true;
        var wait = new BattleActionIntent(beforeFault.DecisionActorId.Value, beforeFault.DecisionToken.Value, BattleCommandKind.Wait);
        Check(!s.Evaluate(s.SessionId, wait).Accepted && s.Phase == BattleSessionPhase.Faulted, "preview space exception faults session");
        Check(s.Snapshot.Phase == BattlePhase.Faulted && !ReferenceEquals(beforeFault, s.Snapshot), "preview fault refreshes cached domain view");
        Check(beforeFault.Phase == BattlePhase.AwaitDecision && ReferenceEquals(s.Snapshot, s.Snapshot), "held snapshots stay immutable after fault");
        Check(s.ExportDiagnostics().Contains("CoreFault"), "domain fault retained in trace");
        s.Unbind(); Check(s.Snapshot == null, "unbind invalidates cached view");
    }
    private static void DiagnosticHistory()
    {
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p); s.Begin(LosingInitial());
        s.Pump(s.SessionId); p.Finish();
        var fallback = s.PlanAi(s.SessionId, new ExpiringClock());
        Check(fallback.Accepted && s.ExportDiagnostics().Contains("AiPlan IsFallback=True"), "timeout fallback includes metrics");
        Check(s.Submit(s.SessionId, fallback.Intent).Accepted, "fallback wait submitted");
        p.Finish(BattlePlaybackStatus.TimedOut);
        s.Pump(s.SessionId); p.Finish(BattlePlaybackStatus.Cancelled);
        Check(s.PlanAi(s.SessionId, new ZeroClock()).Accepted, "next plan overwrites latest diagnostic");
        Action observer = () => throw new InvalidOperationException("observer-marker");
        s.Changed += observer; s.SetPaused(s.BindingId, true); s.Changed -= observer; s.SetPaused(s.BindingId, false);
        var history = s.ExportDiagnostics();
        Check(history.Contains("AiPlan IsFallback=True") && history.Contains("AiPlan IsFallback=False"), "earlier fallback survives next planning");
        Check(history.Contains("CandidateCount=") && history.Contains("QueryCount=") &&
            history.Contains("ElapsedMilliseconds=") && history.Contains("Diagnostic=AI"), "AI metrics and reason exported");
        Check(history.Contains("PlaybackComplete batch=") && history.Contains("status=TimedOut") && history.Contains("status=Cancelled"), "all completion statuses retained");
        Check(history.Contains("Observer failed: observer-marker"), "observer failures remain in history");
    }
    private static void BoundedDiagnostics()
    {
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p); s.Begin(LosingInitial()); s.Pump(s.SessionId); p.Finish();
        for (var index = 0; index < 2100; index++) Check(s.PlanAi(s.SessionId, new ExpiringClock()).Accepted, "repeat plan remains read only");
        var history = s.ExportDiagnostics();
        Check(history.Contains("TraceCapacity=2048 Retained=2048 Dropped=") && !history.Contains("Dropped=0"), "bounded queue reports dropped history");
        var records = 0;
        foreach (var line in history.Split('\n')) if (line.StartsWith("session=")) records++;
        Check(records == 2048, "export contains exactly retained queue capacity");
    }
    private static void Shutdown()
    {
        var s=Registered();var p=new Player();s.Bind(new OpenSpace(),p);s.Begin(BattleDemoDefinitions.CreateInitial());s.Pump(s.SessionId);
        var id=s.SessionId;var ack=p.Completion;GameArchitecture.ShutdownIfInitialized();ack(BattlePlaybackStatus.Completed);
        Check(s.Phase==BattleSessionPhase.Unbound&&s.PendingBatch==null&&!s.Pump(id),"deinit closes old ports");
    }
    private sealed class Player : IBattlePlayback
    {
        public Action<BattlePlaybackStatus> Completion; public bool Paused; public bool ThrowOnPause;
        public void Play(long sessionId,BattleEventBatch batch,Action<BattlePlaybackStatus> completed){Completion=completed;}
        public void Finish(BattlePlaybackStatus status = BattlePlaybackStatus.Completed){Completion?.Invoke(status);}
        public void Cancel(){} public void SetPaused(bool paused){if(ThrowOnPause)throw new InvalidOperationException("pause-marker");Paused=paused;}
    }
    private sealed class ZeroClock : IBattlePlanningClock{public double ElapsedMilliseconds=>0;}
    private sealed class ExpiringClock : IBattlePlanningClock
    {
        private double milliseconds;
        public double ElapsedMilliseconds { get { milliseconds += 101; return milliseconds; } }
    }
    private sealed class OpenSpace : IBattleSpace
    {
        public long MapVersion=>1;
        public bool ThrowOnPoint;
        public BattlePathResult FindPath(BattlePoint a,BattlePoint b,double r)=>new BattlePathResult(BattlePathStatus.Complete,new[]{a,b});
        public bool IsPointWalkable(BattlePoint p,double r)
        {if(ThrowOnPoint)throw new InvalidOperationException("space-marker");return p.IsFinite;}
        public bool IsPathWalkable(IReadOnlyList<BattlePoint> path,double r)=>true;
        public bool HasLineOfSight(BattlePoint a,BattlePoint b)=>true;
    }
}
