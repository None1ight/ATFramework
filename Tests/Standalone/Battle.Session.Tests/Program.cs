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
        Test("持久队伍资源捕获及失败重试隔离", PartyCaptureAndRetry);
        Test("胜利交接原子校验及一次消费", PartyVictoryTransfer);
        Test("注入策略与外部效果通过公共提交", InjectedPlannerAndRegistry);
        Test("目录策略实际选择治疗与周期能力", CatalogPlanner);
        Test("预览和提交故障批次只交付一次", FaultBatches);
        Test("完成通知禁止重入推进且表现故障保留核心", CompletionIsolation);
        Test("不完整能力目录没有隐式待机或规则故障", PartialAbilityLoadout);
        Test("扩展资源不足时目录AI仍跨轮接近攻击", CatalogApproachesAcrossTurns);
        Test("首次迟到结果及旧遭遇资格不能覆盖新资源", PartyEncounterLifetime);
        Test("准备端口重入及换绑不能覆盖外层会话", PreparationReentrancy);
        Console.WriteLine("PASS " + passed + "/22 session tests (pure C#, actual QFramework source)");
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

    private static void PartyCaptureAndRetry()
    {
        var encounter = LosingInitial(); var party = new PartyState(encounter.Definition);
        var original = party.ReadSnapshot();
        Check(party.SetResources(1, 0, 0).Accepted && party.SetResources(2, 1, 17).Accepted, "exploration resources accepted");
        var captured = party.CaptureInitial(encounter);
        Check(captured.Actors[0].Hp == 0 && captured.Actors[1].Ep == 17 && original.GetActor(1).Hp == 1,
            "battle captures immutable party resources including downed members");
        var held = party.ReadSnapshot();
        Check(!party.SetResources(2, 1, 61).Accepted && !party.SetResources(99, 1, 0).Accepted && ReferenceEquals(held, party.ReadSnapshot()),
            "exploration invalid writes do not publish partial resources");
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p); s.Begin(captured);
        Check(party.SetResources(2, 0, 0).Accepted, "independent exploration fixture mutation");
        Lose(s, p);
        var failed = party.ReadSnapshot();
        Check(!party.ApplyVictory(s.SessionId, s.Snapshot.Result).Accepted && ReferenceEquals(failed, party.ReadSnapshot()), "defeat never writes back");
        Check(s.Retry(s.SessionId).Accepted && s.Snapshot.GetActor(1).Hp == 0 && s.Snapshot.GetActor(2).Ep == 17,
            "retry reads frozen battle entry resources, independent of party changes");
        party.Reset();
        Check(party.ReadSnapshot().GetActor(1).Hp == 1 && party.ReadSnapshot().GetActor(2).Ep == 60 &&
            captured.Actors[0].Hp == 0 && captured.Actors[1].Ep == 17, "reset uses frozen definition without changing captured entry");
    }

    private static void PartyVictoryTransfer()
    {
        var full = BattleDemoDefinitions.CreateInitial(); var party = new PartyState(full.Definition);
        var terminal = new List<ActorInitialState>();
        foreach (var actor in full.Actors)
            terminal.Add(new ActorInitialState(actor.ActorId, actor.Position, actor.ActorId == 2 ? 20 : 0, actor.ActorId == 2 ? 10 : 0));
        var result = BattleRuntime.Create(new BattleInitialSnapshot(full.Definition, terminal), new OpenSpace()).ReadSnapshot().Result;
        var held = party.ReadSnapshot();
        Check(party.BindBattle(10, held.Revision).Accepted, "victory binds to the captured party revision");
        var malformed = new List<ActorViewSnapshot>(result.Actors);
        var invalid = result.Actors[1];
        malformed[1] = new ActorViewSnapshot(invalid.Definition, invalid.Position, invalid.Facing, invalid.Hp,
            invalid.Definition.MaxEp + 1, false, null, null, null, null);
        Check(!party.ApplyVictory(10, new BattleResult(BattleOutcome.Victory, 0, malformed)).Accepted && ReferenceEquals(held, party.ReadSnapshot()),
            "late invalid actor cannot partially apply earlier downed member");
        var unknownDefinition = new ActorDefinition(99, "unknown", BattleTeam.Player, 50, 0, 1, 0, 0, 0, 100, 1, 1);
        malformed = new List<ActorViewSnapshot>(result.Actors)
        { new ActorViewSnapshot(unknownDefinition, default, new BattlePoint(1, 0), 1, 0, false, null, null, null, null) };
        Check(!party.ApplyVictory(10, new BattleResult(BattleOutcome.Victory, 0, malformed)).Accepted && ReferenceEquals(held, party.ReadSnapshot()),
            "unknown party actor rejects the whole transfer");
        malformed = new List<ActorViewSnapshot>(result.Actors) { result.Actors[0] };
        Check(!party.ApplyVictory(10, new BattleResult(BattleOutcome.Victory, 0, malformed)).Accepted && ReferenceEquals(held, party.ReadSnapshot()),
            "duplicate result actors cannot be partially transferred");
        var opponent = result.Actors[2]; malformed = new List<ActorViewSnapshot>(result.Actors);
        malformed[2] = new ActorViewSnapshot(opponent.Definition, opponent.Position, opponent.Facing, opponent.Hp,
            opponent.Definition.MaxEp + 1, false, null, null, null, null);
        Check(!party.ApplyVictory(10, new BattleResult(BattleOutcome.Victory, 0, malformed)).Accepted && ReferenceEquals(held, party.ReadSnapshot()),
            "ignored opponent resources are still range-validated before any party publication");
        var first = result.Actors[0]; var changedTeam = new ActorDefinition(1, "wrong team", BattleTeam.Enemy,
            first.Definition.MaxHp, first.Definition.MaxEp, 1, 0, 0, 0, 100, 1, 1);
        malformed = new List<ActorViewSnapshot>(result.Actors);
        malformed[0] = new ActorViewSnapshot(changedTeam, first.Position, first.Facing, first.Hp, first.Ep, false, null, null, null, null);
        var missing = party.ApplyVictory(10, new BattleResult(BattleOutcome.Victory, 0, malformed));
        Check(!missing.Accepted && missing.Reason == "MissingPartyActor" && ReferenceEquals(held, party.ReadSnapshot()),
            "a player relabelled as enemy cannot hide a missing persistent roster member");
        Check(party.ApplyVictory(10, result).Accepted && party.ReadSnapshot().GetActor(1).Hp == 0 && party.ReadSnapshot().GetActor(2).Ep == 10,
            "validated victory persists downed and surviving resources together");
        party.SetResources(2, 25, 11); var afterExploration = party.ReadSnapshot();
        Check(!party.ApplyVictory(10, result).Accepted && ReferenceEquals(afterExploration, party.ReadSnapshot()), "duplicate victory cannot overwrite later exploration");
        party.Reset(); var reset = party.ReadSnapshot();
        Check(!party.ApplyVictory(10, result).Accepted && ReferenceEquals(reset, party.ReadSnapshot()), "reset does not reopen a consumed battle result");
        Check(!party.ApplyVictory(11, result).Accepted && ReferenceEquals(reset, party.ReadSnapshot()), "a consumed result cannot be replayed under another session id");
        var nextBattle = BattleRuntime.Create(new BattleInitialSnapshot(full.Definition, terminal), new OpenSpace()).ReadSnapshot().Result;
        Check(party.BindBattle(11, reset.Revision).Accepted, "a new battle registers its current party lease");
        Check(party.ApplyVictory(11, nextBattle).Accepted, "a distinct battle result can settle");
        party.SetResources(2, 18, 7);
        var nextRoster = new List<ActorDefinition>(); var nextStates = new List<ActorInitialState>();
        foreach (var actor in full.Definition.Actors)
            nextRoster.Add(actor.Team == BattleTeam.Player ? actor : new ActorDefinition(actor.ActorId + 30, actor.DisplayName,
                BattleTeam.Enemy, actor.MaxHp, actor.MaxEp, actor.Attack, actor.MagicAttack, actor.Defense, actor.MagicDefense,
                actor.Speed, actor.MovementBudget, actor.AttackRange));
        foreach (var actor in terminal)
            nextStates.Add(new ActorInitialState(actor.ActorId > 2 ? actor.ActorId + 30 : actor.ActorId, actor.Position, actor.Hp, actor.Ep));
        var anotherEncounter = party.CaptureInitial(new BattleInitialSnapshot(new BattleDefinition(nextRoster), nextStates));
        var anotherResult = BattleRuntime.Create(anotherEncounter, new OpenSpace()).ReadSnapshot().Result;
        Check(party.BindBattle(12, party.ReadSnapshot().Revision).Accepted, "another encounter binds its captured resources");
        Check(party.ApplyVictory(12, anotherResult).Accepted && party.ReadSnapshot().GetActor(1).Hp == 0 && party.ReadSnapshot().GetActor(2).Ep == 7,
            "the next encounter may have different enemy ids while the persistent player roster stays complete");
    }

    private static void PartyEncounterLifetime()
    {
        var initial = BattleDemoDefinitions.CreateInitial(); var party = new PartyState(initial.Definition);
        BattleResult Victory(int hp)
        {
            var actors = new List<ActorInitialState>();
            foreach (var actor in initial.Actors)
                actors.Add(new ActorInitialState(actor.ActorId, actor.Position, actor.ActorId > 2 ? 0 : hp, actor.Ep));
            return BattleRuntime.Create(new BattleInitialSnapshot(initial.Definition, actors), new OpenSpace()).ReadSnapshot().Result;
        }
        var first = Victory(20); var second = Victory(40); var originalRevision = party.ReadSnapshot().Revision;
        Check(party.BindBattle(100, originalRevision).Accepted, "first encounter bound");
        party.SetResources(1, 50, 0); var changed = party.ReadSnapshot();
        Check(!party.ApplyVictory(100, first).Accepted && ReferenceEquals(changed, party.ReadSnapshot()), "unconsumed first result is stale after exploration writes");
        Check(!party.BindBattle(100, originalRevision).Accepted, "stale captured revision cannot be registered again");
        Check(party.BindBattle(101, changed.Revision).Accepted && !party.ApplyVictory(100, first).Accepted && ReferenceEquals(changed, party.ReadSnapshot()),
            "a replaced encounter invalidates a first delivery from the older session");
        Check(!party.CancelBattle(100) && party.ApplyVictory(101, second).Accepted && party.ReadSnapshot().GetActor(1).Hp == 40,
            "old cancellation cannot revoke the new encounter settlement");
        Check(party.BindBattle(102, party.ReadSnapshot().Revision).Accepted, "third encounter bound"); party.Reset(); var reset = party.ReadSnapshot();
        Check(!party.ApplyVictory(102, first).Accepted && ReferenceEquals(reset, party.ReadSnapshot()), "reset invalidates an unconsumed encounter");
        Check(party.BindBattle(103, reset.Revision).Accepted && party.CancelBattle(103) && !party.ApplyVictory(103, first).Accepted,
            "leaving an encounter explicitly revokes its first settlement");
    }

    private static void PreparationReentrancy()
    {
        var initial = BattleDemoDefinitions.CreateInitial(); var s = Registered(); var p = new Player(); var space = new OpenSpace();
        BattleSessionReply nested = null;
        space.OnPoint = () => nested = s.Begin(initial);
        s.Bind(space, p); var outer = s.Begin(initial);
        Check(outer.Accepted && nested != null && !nested.Accepted && nested.Reason == "Busy" && ReferenceEquals(initial, s.InitialSnapshot),
            "space preparation callback cannot begin a second session under the first");
        s.Unbind(); var replacement = new OpenSpace();
        space = new OpenSpace();
        space.OnPoint = () => { s.Unbind(); s.Bind(replacement, p); nested = s.Begin(initial); };
        s.Bind(space, p); outer = s.Begin(initial);
        Check(!outer.Accepted && outer.Reason == "StaleBinding" && nested.Accepted && s.Snapshot != null && ReferenceEquals(initial, s.InitialSnapshot),
            "old preparation cannot overwrite a successfully started replacement generation");
        s.Pump(s.SessionId); p.Finish(); var oldSession = s.SessionId; var before = s.Snapshot;
        var nextInitial = new BattleInitialSnapshot(initial.Definition, initial.Actors, snapshotId: "replacement-during-submit");
        replacement.OnPoint = () => { s.Unbind(); s.Bind(new OpenSpace(), p); nested = s.Begin(nextInitial); };
        var staleSubmit = s.Submit(oldSession, new BattleActionIntent(before.DecisionActorId.Value, before.DecisionToken.Value, BattleCommandKind.Wait));
        Check(!staleSubmit.Accepted && staleSubmit.Reason == "StaleSession" && nested.Accepted && s.SessionId != oldSession &&
            ReferenceEquals(nextInitial, s.InitialSnapshot) && s.Snapshot.Phase == BattlePhase.CanAdvance && s.PendingBatch == null,
            "a space callback replacing the binding cannot publish the old submission into the replacement session");
    }

    private static BattleInitialSnapshot ExtendedInitial(bool woundedAlly, bool externalEffect = false)
    {
        var abilities = new List<BattleAbilityDefinition>(BattleBuiltInAbilities.Create())
        {
            new BattleAbilityDefinition("mend", "恢复", new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Ally, 8),
                new BattleTimingDefinition(40), new[] { externalEffect ? new BattleEffectDefinition("test.restore", 35) : BattleEffectDefinition.Heal(35) }, 3),
            new BattleAbilityDefinition("venom", "周期侵蚀", new BattleTargetingDefinition(BattleTargetKind.SingleActor, BattleTargetRelation.Enemy, 8),
                new BattleTimingDefinition(40), new[] { BattleEffectDefinition.ApplyStatus("toxin") }, 2)
        };
        var actors = new[]
        {
            new ActorDefinition(1, "P1", BattleTeam.Player, 100, 0, 1, 0, 0, 0, 100, 3, 1),
            new ActorDefinition(2, "P2", BattleTeam.Player, 100, 0, 1, 0, 0, 0, 100, 3, 1),
            new ActorDefinition(3, "caster", BattleTeam.Enemy, 100, 30, 1, 0, 0, 0, 100, 3, 1, abilities: new[] { "wait", "mend", "venom" }),
            new ActorDefinition(4, "ally", BattleTeam.Enemy, 100, 0, 1, 0, 0, 0, 100, 3, 1)
        };
        var statuses = new[] { new BattleStatusDefinition("toxin", "侵蚀", 5, 3, new[] { BattleEffectDefinition.DirectDamage(4) }) };
        return new BattleInitialSnapshot(new BattleDefinition(actors, abilities: abilities, statuses: statuses), new[]
        {
            new ActorInitialState(1, new BattlePoint(0, 0), 100, 0, 100), new ActorInitialState(2, new BattlePoint(0, 2), 100, 0, 100),
            new ActorInitialState(3, new BattlePoint(2, 0), 100, 30, 0), new ActorInitialState(4, new BattlePoint(2, 2), woundedAlly ? 10 : 100, 0, 100)
        }, BattleOpening.FixedFixture);
    }

    private static void InjectedPlannerAndRegistry()
    {
        var planner = new InjectedHealPlanner(); var s = Registered(); var p = new Player();
        var registry = new BattleEffectRegistry(new[] { new RestoreHandler() });
        s.Bind(new OpenSpace(), p, planner, registry); Check(s.Begin(ExtendedInitial(true, true)).Accepted, "external handler prepares through binding registry");
        s.Pump(s.SessionId); p.Finish(); var before = s.Snapshot;
        var plan = s.PlanAi(s.SessionId, new ZeroClock());
        Check(plan.Accepted && plan.Intent.AbilityId == "mend" && planner.Calls == 1 && ReferenceEquals(before, s.Snapshot), "caller supplied planner selected content ability without session mutation");
        var invalidated = false;
        try { planner.HeldContext.Evaluate(plan.Intent); } catch (InvalidOperationException) { invalidated = true; }
        Check(invalidated, "retained planning context cannot bypass later session gates");
        Check(s.Submit(s.SessionId, plan.Intent).Accepted && s.Snapshot.GetActor(4).Hp == 45 && s.Snapshot.GetActor(3).Ep == 27,
            "external plan and effect use the normal atomic submit path");
    }

    private static void CatalogPlanner()
    {
        var s = Registered(); var p = new Player(); var scorer = new CheckingTargetScorer();
        s.Bind(new OpenSpace(), p, new CatalogBattleDecisionPlanner(scorer)); s.Begin(ExtendedInitial(true)); s.Pump(s.SessionId); p.Finish();
        var heal = s.PlanAi(s.SessionId, new ZeroClock());
        Check(heal.Accepted && heal.Intent.AbilityId == "mend" && heal.Intent.TargetActorId == 4, "definition-driven scorer selects wounded ally heal");
        Check(s.Submit(s.SessionId, heal.Intent).Accepted && s.Snapshot.GetActor(4).Hp == 45, "chosen heal reaches actual settlement");
        s.Unbind(); s.Bind(new OpenSpace(), p, new CatalogBattleDecisionPlanner(scorer)); s.Begin(ExtendedInitial(false)); s.Pump(s.SessionId); p.Finish();
        var status = s.PlanAi(s.SessionId, new ZeroClock());
        Check(status.Accepted && status.Intent.AbilityId == "venom", "full party makes finite periodic ability preferable");
        Check(s.Submit(s.SessionId, status.Intent).Accepted && s.Snapshot.GetActor(status.Intent.TargetActorId.Value).Statuses.Count == 1,
            "chosen periodic content creates actual scheduled state");
        Check(scorer.Seen.SetEquals(new[] { "wait", "mend", "venom" }), "scorer checked self, ally and enemy candidate targets");
    }

    private sealed class CheckingTargetScorer : IBattleAbilityScorer
    {
        internal readonly HashSet<string> Seen = new HashSet<string>();
        private readonly DefaultBattleAbilityScorer source = new DefaultBattleAbilityScorer();
        public double Score(BattleAbilityCandidate candidate)
        {
            // 此局由敌方 3 决策：自身是 3，盟友是 4，敌人是 1/2。
            var targets = new HashSet<int>();
            foreach (var target in candidate.Targets()) targets.Add(target.ActorId);
            if (candidate.Ability.AbilityId == "wait")
                Check(targets.SetEquals(new[] { 3 }), "self candidate must contain only the caster");
            else if (candidate.Ability.AbilityId == "mend")
                Check(targets.SetEquals(new[] { 4 }), "ally candidate excludes the caster and the other team");
            else if (candidate.Ability.AbilityId == "venom")
                Check(candidate.Intent.TargetActorId.HasValue &&
                    (candidate.Intent.TargetActorId.Value == 1 || candidate.Intent.TargetActorId.Value == 2) &&
                    targets.SetEquals(new[] { candidate.Intent.TargetActorId.Value }), "enemy candidate follows its selected target");
            else throw new Exception("unexpected candidate in relation fixture");
            Seen.Add(candidate.Ability.AbilityId);
            return source.Score(candidate);
        }
    }

    private static BattleInitialSnapshot OnlyHealInitial(int ep)
    {
        var source = ExtendedInitial(true); var actors = new List<ActorDefinition>(); var initial = new List<ActorInitialState>();
        foreach (var actor in source.Definition.Actors)
            actors.Add(actor.ActorId == 3 ? new ActorDefinition(3, "healer only", BattleTeam.Enemy, 100, 30, 1, 0, 0, 0, 100, 3, 1,
                abilities: new[] { "mend" }) : actor);
        foreach (var actor in source.Actors)
            initial.Add(actor.ActorId == 3 ? new ActorInitialState(3, actor.Position, actor.Hp, ep, actor.ReadyAt, actor.Facing) : actor);
        return new BattleInitialSnapshot(new BattleDefinition(actors, abilities: source.Definition.Abilities, statuses: source.Definition.Statuses),
            initial, source.Opening);
    }

    private static void PartialAbilityLoadout()
    {
        var s = Registered(); var p = new Player();
        s.Bind(new OpenSpace(), p); s.Begin(OnlyHealInitial(30)); s.Pump(s.SessionId); p.Finish();
        var heal = s.PlanAi(s.SessionId, new ZeroClock());
        Check(heal.Accepted && heal.Intent.AbilityId == "mend" && s.Submit(s.SessionId, heal.Intent).Accepted,
            "default adapter plans a heal-only actor without implicit attack, defend or wait");
        s.Unbind(); s.Bind(new OpenSpace(), p); s.Begin(OnlyHealInitial(0)); s.Pump(s.SessionId); p.Finish();
        var before = s.Snapshot; var none = s.PlanAi(s.SessionId, new ZeroClock());
        Check(!none.Accepted && none.Reason.Contains("NoLegalAction") && s.Phase == BattleSessionPhase.Faulted &&
            ReferenceEquals(before, s.Snapshot) && s.Snapshot.Phase == BattlePhase.AwaitDecision && s.PendingBatch == null,
            "missing legal content reports a session planning problem without inventing a core fault");
        s.Unbind(); s.Bind(new OpenSpace(), p, new BadFallbackPlanner()); s.Begin(OnlyHealInitial(30)); s.Pump(s.SessionId); p.Finish();
        var bad = s.PlanAi(s.SessionId, new ZeroClock());
        Check(bad.Accepted && !s.Submit(s.SessionId, bad.Intent).Accepted && s.Snapshot.Phase == BattlePhase.AwaitDecision,
            "invalid custom fallback is normally rejected instead of using legacy emergency-wait fault policy");
    }

    private static void CatalogApproachesAcrossTurns()
    {
        var abilities = new List<BattleAbilityDefinition>(BattleBuiltInAbilities.Create())
        {
            new BattleAbilityDefinition("costly", "需要EP的扩展", new BattleTargetingDefinition(BattleTargetKind.SingleActor, range: 10),
                new BattleTimingDefinition(100), new[] { BattleEffectDefinition.DirectDamage(30) }, epCost: 5)
        };
        var definition = new BattleDefinition(new[]
        {
            new ActorDefinition(1, "target", BattleTeam.Player, 100, 0, 1, 0, 0, 0, 100, 4.5, 1.2),
            new ActorDefinition(3, "approach", BattleTeam.Enemy, 100, 10, 10, 0, 0, 0, 100, 4.5, 1.2,
                abilities: new[] { BattleAbilityIds.Attack, BattleAbilityIds.Defend, BattleAbilityIds.Wait, "costly" })
        }, abilities: abilities);
        var initial = new BattleInitialSnapshot(definition, new[]
        {
            new ActorInitialState(1, new BattlePoint(0, 0), 100, 0, 10000),
            new ActorInitialState(3, new BattlePoint(8, 0), 100, 0, 0)
        }, BattleOpening.FixedFixture);
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p, new CatalogBattleDecisionPlanner()); s.Begin(initial);
        s.Pump(s.SessionId); p.Finish();
        var firstPlan = s.PlanAi(s.SessionId, new ZeroClock());
        Check(firstPlan.Accepted && firstPlan.Intent.Destination.HasValue && firstPlan.Intent.AbilityId != BattleAbilityIds.Defend,
            "an unaffordable extension must not make defend supersede the legacy approach choice");
        Check(s.Submit(s.SessionId, firstPlan.Intent).Accepted, "first approach settles");
        var first = s.Snapshot.GetActor(3).Position;
        Check(first.DistanceTo(new BattlePoint(0, 0)) < 8 && s.Snapshot.GetActor(1).Hp == 100, "first turn shortens range without a premature hit");
        p.Finish(); Check(s.Pump(s.SessionId), "next enemy decision advances explicitly"); p.Finish();
        var secondPlan = s.PlanAi(s.SessionId, new ZeroClock());
        Check(secondPlan.Accepted && s.Submit(s.SessionId, secondPlan.Intent).Accepted &&
            s.Snapshot.GetActor(3).Position.DistanceTo(new BattlePoint(0, 0)) < first.DistanceTo(new BattlePoint(0, 0)) &&
            s.Snapshot.GetActor(1).Hp < 100, "second turn continues approach and performs a real attack instead of defending forever");
    }

    private static void FaultBatches()
    {
        for (var previewFault = 0; previewFault < 2; previewFault++)
        {
            var s = Registered(); var p = new Player(); var space = new OpenSpace();
            s.Bind(space, p); s.Begin(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive)); s.Pump(s.SessionId); p.Finish();
            var before = s.Snapshot; space.ThrowOnPoint = true;
            var intent = new BattleActionIntent(1, before.DecisionToken.Value, BattleCommandKind.Wait);
            var reply = previewFault == 0 ? s.Evaluate(s.SessionId, intent) : s.Submit(s.SessionId, intent);
            Check(!reply.Accepted && s.Snapshot.Phase == BattlePhase.Faulted && s.PendingBatch != null && p.Plays == 2,
                "both fault boundaries deliver the typed diagnostic batch");
            Check(s.PendingBatch.Events.Count == 1 && s.PendingBatch.Events[0].Payload is BattleFaultedPayload &&
                s.PendingBatch.BatchId == s.Snapshot.LastBatchId && s.Snapshot.GetActor(1).Hp == before.GetActor(1).Hp,
                "diagnostic fact and fault snapshot share one revision without gameplay mutation");
            p.Finish(BattlePlaybackStatus.TimedOut); p.Finish();
            Check(!s.Pump(s.SessionId) && !s.Evaluate(s.SessionId, intent).Accepted && p.Plays == 2 &&
                s.Phase == BattleSessionPhase.Faulted && s.Snapshot.Phase == BattlePhase.Faulted, "fault fact is never redelivered or softened after completion");
            s.Unbind();
        }
        var planning = Registered(); var planningPlay = new Player(); var planningSpace = new OpenSpace();
        planning.Bind(planningSpace, planningPlay, new EvaluateThenThrowPlanner()); planning.Begin(LosingInitial());
        planning.Pump(planning.SessionId); planningPlay.Finish(); planningSpace.ThrowOnPoint = true;
        Check(!planning.PlanAi(planning.SessionId, new ZeroClock()).Accepted && planning.Snapshot.Phase == BattlePhase.Faulted &&
            planning.PendingBatch?.Events[0].Payload is BattleFaultedPayload && planningPlay.Plays == 2,
            "a strategy throwing after a faulted preview still publishes the authoritative fault exactly once");
    }

    private static void CompletionIsolation()
    {
        var s = Registered(); var p = new Player(); s.Bind(new OpenSpace(), p); s.Begin(BattleDemoDefinitions.CreateInitial(BattleOpening.Preemptive));
        s.Pump(s.SessionId); p.Finish();
        var intent = new BattleActionIntent(1, s.Snapshot.DecisionToken.Value, BattleCommandKind.Wait);
        Check(s.Submit(s.SessionId, intent).Accepted, "wait settles before asynchronous presentation");
        var committed = s.Snapshot; var attempted = 0; var reentered = false;
        Action observer = () => { attempted++; reentered |= s.Pump(s.SessionId); };
        s.Changed += observer; p.Finish(); s.Changed -= observer;
        Check(attempted == 1 && !reentered && ReferenceEquals(committed, s.Snapshot), "completion notification cannot recursively advance authority");
        Check(s.Pump(s.SessionId), "caller may explicitly advance after completion returns");
        var settled = s.Snapshot; var old = p.Completion; p.Finish(BattlePlaybackStatus.Faulted); old(BattlePlaybackStatus.Completed);
        s.SetPaused(s.BindingId, true); s.SetPaused(s.BindingId, false);
        Check(s.Phase == BattleSessionPhase.Faulted && ReferenceEquals(settled, s.Snapshot) && s.Snapshot.Phase != BattlePhase.Faulted &&
            !s.Pump(s.SessionId) && s.ExportDiagnostics().Contains("Presentation Faulted"), "presentation failure terminates only the session and preserves settled core facts");
    }

    private sealed class InjectedHealPlanner : IBattleDecisionPlanner
    {
        public int Calls; public IBattleDecisionContext HeldContext;
        public BattleAiPlan Plan(IBattleDecisionContext context, IBattlePlanningClock clock)
        {
            Calls++; HeldContext = context;
            var intent = BattleActionIntent.UseAbility(context.Snapshot.DecisionActorId.Value, context.Snapshot.DecisionToken.Value, "mend", targetActorId: 4);
            Check(context.Evaluate(intent).IsValid, "injected planner uses read only candidate validation");
            return new BattleAiPlan(intent, false, "injected restore", 1, 1, 0);
        }
    }
    private sealed class BadFallbackPlanner : IBattleDecisionPlanner
    {
        public BattleAiPlan Plan(IBattleDecisionContext context, IBattlePlanningClock clock) =>
            new BattleAiPlan(BattleActionIntent.UseAbility(context.Snapshot.DecisionActorId.Value, context.Snapshot.DecisionToken.Value,
                "mend", targetActorId: 99), true, "invalid custom fallback", 1, 0, 0);
    }
    private sealed class EvaluateThenThrowPlanner : IBattleDecisionPlanner
    {
        public BattleAiPlan Plan(IBattleDecisionContext context, IBattlePlanningClock clock)
        {
            context.Evaluate(BattleActionIntent.UseAbility(context.Snapshot.DecisionActorId.Value, context.Snapshot.DecisionToken.Value, "wait"));
            throw new InvalidOperationException("planner-after-preview");
        }
    }
    private sealed class RestoreHandler : IBattleEffectHandler
    {
        public string EffectId => "test.restore";
        public void Validate(BattleEffectDefinition effect) { if (effect.Amount <= 0) throw new BattlePreparationException("restore amount"); }
        public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect) =>
            new BattleEffectOutcome[] { new BattleHealOutcome(context.Target.ActorId, effect.Amount) };
    }
    private sealed class Player : IBattlePlayback
    {
        public Action<BattlePlaybackStatus> Completion; public bool Paused; public bool ThrowOnPause; public int Plays;
        public void Play(long sessionId,BattleEventBatch batch,Action<BattlePlaybackStatus> completed){Plays++;Completion=completed;}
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
        public Action OnPoint;
        public BattlePathResult FindPath(BattlePoint a,BattlePoint b,double r)=>new BattlePathResult(BattlePathStatus.Complete,new[]{a,b});
        public bool IsPointWalkable(BattlePoint p,double r)
        {var callback=OnPoint;OnPoint=null;callback?.Invoke();if(ThrowOnPoint)throw new InvalidOperationException("space-marker");return p.IsFinite;}
        public bool IsPathWalkable(IReadOnlyList<BattlePoint> path,double r)=>true;
        public bool HasLineOfSight(BattlePoint a,BattlePoint b)=>true;
    }
}
