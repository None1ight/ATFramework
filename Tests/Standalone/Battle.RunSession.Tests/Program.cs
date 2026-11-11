using System;
using System.Collections.Generic;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.HotUpdate.Battle;
using QFramework;

/// <summary>编译真实 Core、Application 与 HotUpdate，验证 Run 和会话共用事实来源及凭证生命周期。</summary>
internal static class Program
{
    /// <summary>已完整通过的场景数量；任意断言失败立即停止进程。</summary>
    private static int passed;

    /// <summary>运行本目录独占的接线场景，不使用 Unity 或外部导表夹具。</summary>
    private static void Main()
    {
        Test("RunRuntimeIsSessionAuthority", RunRuntimeIsSessionAuthority);
        Test("VictoryHandoffThenNextEncounter", VictoryHandoffThenNextEncounter);
        Test("RetryKeepsDeploymentOpeningSeedAndContent", RetryKeepsDeploymentOpeningSeedAndContent);
        Test("UnbindAbandonsActiveAndRetryableAttempts", UnbindAbandonsActiveAndRetryableAttempts);
        Test("RebindingDuringPreparationReleasesParty", RebindingDuringPreparationReleasesParty);
        Test("RunNotificationReentryReleasesPreparedAttempt", RunNotificationReentryReleasesPreparedAttempt);
        Test("RetryReentryCannotLeakNewCredential", RetryReentryCannotLeakNewCredential);
        Test("RetryNotificationFailureReleasesNewCredential", RetryNotificationFailureReleasesNewCredential);
        Test("AbandonNotificationCannotCancelNewBinding", AbandonNotificationCannotCancelNewBinding);
        Test("InvalidDeploymentDoesNotBindParty", InvalidDeploymentDoesNotBindParty);
        Test("TerminalPlaybackDoesNotWritePersistentState", TerminalPlaybackDoesNotWritePersistentState);
        Test("LatePlaybackCannotConsumeRetryBatch", LatePlaybackCannotConsumeRetryBatch);
        Console.WriteLine(passed + "/12 RunSession scenarios passed; actual QFramework/Core/Application/HotUpdate.");
    }

    /// <summary>逐场景释放真实 QFramework 架构，避免系统注册和绑定串入下一项。</summary>
    private static void Test(string name, Action scenario)
    {
        var architecture = TestArchitecture.Interface;
        try
        {
            scenario();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        finally
        {
            architecture.Deinit();
        }
    }

    /// <summary>向真实架构注册生产会话系统，再绑定可控的空间和播放端口。</summary>
    private static IBattleSessionSystem Session(Player playback, OpenSpace space = null)
    {
        var session = new BattleSessionSystem();
        TestArchitecture.Interface.RegisterSystem<IBattleSessionSystem>(session);
        session.Bind(space ?? new OpenSpace(), playback);
        return session;
    }

    /// <summary>创建最小两角色冻结目录；按 losing 选择能稳定胜利或失败的真实战斗数值。</summary>
    private static RunState CreateRun(bool losing = false)
    {
        var player = new ActorDefinition(1, "player", BattleTeam.Player,
            losing ? 1 : 100, 10, losing ? 1 : 200, 0, 0, 0, 100, 5, 3);
        var enemy = new ActorDefinition(2, "enemy", BattleTeam.Enemy,
            losing ? 100 : 1, 0, losing ? 200 : 1, 0, 0, 0, 100, 5, 3);
        var definition = new BattleDefinition(new[] { player, enemy });
        var initial = new BattleInitialSnapshot(definition, new[]
        {
            new ActorInitialState(1, new BattlePoint(0, 0), player.MaxHp, 10, losing ? 10 : 1),
            new ActorInitialState(2, new BattlePoint(1.5, 0), enemy.MaxHp, 0, losing ? 1 : 10)
        }, BattleOpening.FixedFixture, snapshotId: "session-fixture");
        var catalog = new RunContentCatalog("session-content", Array.Empty<RunRelicDefinition>(), new[]
        {
            new RunEncounterDefinition("encounter", initial, new[] { new RunPartyActorBinding("member", 1) })
        });
        return new RunState("run-session", 271828, catalog,
            PartyState.Create(new[] { new PartyActorIdentity("member", player) }));
    }

    /// <summary>使用目录原定义捕获现场偏移、朝向及 Opening，供首次入场与重试比较。</summary>
    private static BattleInitialSnapshot Deployment(RunState run, double origin = 7,
        BattleOpening opening = BattleOpening.Preemptive)
    {
        var template = run.Catalog.GetEncounter("encounter").Initial;
        var actors = new List<ActorInitialState>();
        foreach (var actor in template.Actors)
        {
            actors.Add(new ActorInitialState(actor.ActorId, new BattlePoint(origin + actor.Position.X, actor.Position.Z),
                actor.Hp, actor.Ep, opening == BattleOpening.FixedFixture ? actor.ReadyAt : null,
                new BattlePoint(-1, 0)));
        }

        return new BattleInitialSnapshot(template.Definition, actors, opening, 1, snapshotId: "actual-deployment");
    }

    /// <summary>验证 Session 推进的就是 Run 凭证内的 Runtime，终局结果按引用一致。</summary>
    private static void RunRuntimeIsSessionAuthority()
    {
        var run = CreateRun();
        var playback = new Player();
        var session = Session(playback);
        var deployed = Deployment(run);
        Check(session.Begin(run, "encounter", deployed).Accepted, "Run begin");
        var attempt = session.RunEncounter;
        Check(ReferenceEquals(attempt, run.CurrentEncounter), "same attempt");
        Check(ReferenceEquals(session.InitialSnapshot, attempt.Initial), "same frozen initial");
        Check(attempt.Initial.Actors[0].Position.X == 7, "actual deployment rather than table position");
        Check(attempt.Initial.Opening == BattleOpening.Preemptive, "actual opening");
        Drive(session, playback);
        var authority = attempt.Runtime.ReadSnapshot();
        Check(ReferenceEquals(session.Snapshot.Result, authority.Result), "same actual result instance");
        Check(session.Snapshot.StateRevision == authority.StateRevision, "session advances Run runtime");
        Check(authority.Result.Outcome == BattleOutcome.Victory, "real combat victory");
    }

    /// <summary>通过真实战斗完成两次胜利，验证只读 Prepare、双方 Adopt 与下场资源继承。</summary>
    private static void VictoryHandoffThenNextEncounter()
    {
        var run = CreateRun();
        Check(run.Party.SetResources("member", 75, 7, 0).Accepted, "exploration resource setup");
        var playback = new Player();
        var session = Session(playback);
        Check(session.Begin(run, "encounter", Deployment(run)).Accepted, "first entry");
        Drive(session, playback);
        var attempt = session.RunEncounter;
        var candidate = run.PrepareVictory(attempt, session.Snapshot.Result);
        var before = run.Party.ReadSnapshot();
        Check(candidate.Accepted && before.Revision == 1 && run.ReadSnapshot().Revision == 0, "prepare is read only");
        Check(run.AdoptVictory(candidate).Accepted, "atomic Run/Party handoff");
        Check(run.Party.ReadSnapshot().Revision == 2 && run.ReadSnapshot().EncounterOrdinal == 1, "both adopted once");
        Check(session.End(session.SessionId), "release completed session");
        Check(run.ReadSnapshot().Revision == 1, "End does not abandon consumed encounter");
        session.Bind(new OpenSpace(), playback);
        Check(session.Begin(run, "encounter", Deployment(run, 12, BattleOpening.Normal)).Accepted, "second entry");
        Check(session.RunEncounter.EncounterOrdinal == 1 && session.InitialSnapshot.Actors[0].Hp == 75,
            "next entry keeps progress and persistent resources");
        Check(session.InitialSnapshot.Actors[0].Position.X == 12 && session.InitialSnapshot.Opening == BattleOpening.Normal,
            "next encounter captures its own field deployment");
        Drive(session, playback);
        Check(run.ApplyVictory(session.RunEncounter, session.Snapshot.Result).Accepted, "second actual handoff");
        Check(run.ReadSnapshot().EncounterOrdinal == 2, "two real encounters complete");
    }

    /// <summary>连续三次真实败局重试，核对现场初态、种子、内容、遭遇序号与持久快照保持冻结。</summary>
    private static void RetryKeepsDeploymentOpeningSeedAndContent()
    {
        var run = CreateRun(true);
        var playback = new Player();
        var session = Session(playback);
        Check(session.Begin(run, "encounter", Deployment(run, 9, BattleOpening.FixedFixture)).Accepted, "losing entry");
        var initial = session.InitialSnapshot;
        var resources = run.Party.ReadSnapshot();
        var state = run.ReadSnapshot();
        for (var retryIndex = 0; retryIndex < 3; retryIndex++)
        {
            Drive(session, playback);
            Check(session.Snapshot.Result.Outcome == BattleOutcome.Defeat, "actual defeat");
            var old = session.RunEncounter;
            Check(run.ReportFailure(old, session.Snapshot.Result).Accepted, "flow reports defeat");
            var oldRuntime = old.Runtime;
            var oldSessionId = session.SessionId;
            Check(session.Retry(oldSessionId).Accepted, "Run retry");
            var current = session.RunEncounter;
            Check(current.SessionId != oldSessionId && !ReferenceEquals(oldRuntime, current.Runtime), "new attempt authority");
            Check(ReferenceEquals(initial, session.InitialSnapshot) && ReferenceEquals(initial, current.Initial),
                "same frozen field input");
            Check(current.Seed == state.Seed && current.ContentId == state.ContentId && current.EncounterOrdinal == 0,
                "same run RNG and content identity");
            Check(ReferenceEquals(state, run.ReadSnapshot()) && ReferenceEquals(resources, run.Party.ReadSnapshot()),
                "defeat/retry never writes persistent state");
        }
    }

    /// <summary>活动与失败可重试阶段的解绑都撤销凭证，使 Party 能重新入场。</summary>
    private static void UnbindAbandonsActiveAndRetryableAttempts()
    {
        foreach (var failed in new[] { false, true })
        {
            var run = CreateRun(failed);
            var playback = new Player();
            var session = Session(playback);
            Check(session.Begin(run, "encounter").Accepted, "entry before release");
            var attempt = session.RunEncounter;
            if (failed)
            {
                Drive(session, playback);
                Check(run.ReportFailure(attempt, session.Snapshot.Result).Accepted, "retain retry qualification");
            }

            var resources = run.Party.ReadSnapshot();
            session.Unbind();
            Check(run.CurrentEncounter == null && run.EncounterPhase == RunEncounterPhase.None, "explicitly abandoned");
            Check(session.RunEncounter == null && ReferenceEquals(resources, run.Party.ReadSnapshot()), "no resource rewrite");
            Check(!run.Retry(attempt, attempt.SessionId + 1000).Accepted, "old retry revoked");
            session.Bind(new OpenSpace(), playback);
            Check(session.Begin(run, "encounter").Accepted, "Party binding released");
            session.Unbind();
        }
    }

    /// <summary>空间准备期间同步重绑时，旧准备不可发布且必须回收已绑定的 Party 凭证。</summary>
    private static void RebindingDuringPreparationReleasesParty()
    {
        var run = CreateRun();
        var space = new OpenSpace();
        var playback = new Player();
        var session = Session(playback, space);
        space.OnQuery = () => session.Bind(new OpenSpace(), playback);
        var reply = session.Begin(run, "encounter");
        Check(!reply.Accepted && reply.Reason == "StaleBinding", "old preparation cannot publish");
        Check(run.CurrentEncounter == null, "prepared credential abandoned");
        Check(session.Begin(run, "encounter").Accepted, "new binding can reuse Party");
    }

    /// <summary>Run 发布通知中解绑，尚未被 Session 接纳的尝试也必须回收。</summary>
    private static void RunNotificationReentryReleasesPreparedAttempt()
    {
        var run = CreateRun();
        var playback = new Player();
        var session = Session(playback);
        var reentered = false;
        run.Changed += () =>
        {
            if (!reentered)
            {
                reentered = true;
                session.Unbind();
            }
        };
        Check(!session.Begin(run, "encounter").Accepted, "Run notification invalidated binding");
        Check(run.CurrentEncounter == null && session.RunEncounter == null, "unpublished attempt reclaimed");
        session.Bind(new OpenSpace(), playback);
        Check(session.Begin(run, "encounter").Accepted, "Party not leaked");
    }

    /// <summary>Retry 发布新凭证时同步解绑，旧会话不能遗留新尝试的 Party 绑定。</summary>
    private static void RetryReentryCannotLeakNewCredential()
    {
        var run = CreateRun(true);
        var playback = new Player();
        var session = Session(playback);
        Check(session.Begin(run, "encounter").Accepted, "entry");
        Drive(session, playback);
        Check(run.ReportFailure(session.RunEncounter, session.Snapshot.Result).Accepted, "failure");
        var reentered = false;
        run.Changed += () =>
        {
            if (!reentered && run.EncounterPhase == RunEncounterPhase.Active)
            {
                reentered = true;
                session.Unbind();
            }
        };
        Check(!session.Retry(session.SessionId).Accepted, "retry publication invalidated");
        Check(run.CurrentEncounter == null, "new retry credential reclaimed");
        session.Bind(new OpenSpace(), playback);
        Check(session.Begin(run, "encounter").Accepted, "subsequent fresh entry works");
    }

    /// <summary>Retry 通知抛异常后，按新会话编号精确回收已发布凭证。</summary>
    private static void RetryNotificationFailureReleasesNewCredential()
    {
        var run = CreateRun(true);
        var playback = new Player();
        var session = Session(playback);
        Check(session.Begin(run, "encounter").Accepted, "entry");
        Drive(session, playback);
        Check(run.ReportFailure(session.RunEncounter, session.Snapshot.Result).Accepted, "failure");
        Action failNotification = () => throw new InvalidOperationException("retry notification failure");
        run.Changed += failNotification;
        var reply = session.Retry(session.SessionId);
        run.Changed -= failNotification;
        Check(!reply.Accepted, "notification failure is reported");
        Check(run.CurrentEncounter == null && run.EncounterPhase == RunEncounterPhase.None,
            "new retry credential abandoned even when its notification throws");
        session.Unbind();
        session.Bind(new OpenSpace(), playback);
        Check(session.Begin(run, "encounter").Accepted, "Party can bind again after failed retry notification");
    }

    /// <summary>Abandon 通知同步建立新绑定后，旧解绑不能取消新播放器。</summary>
    private static void AbandonNotificationCannotCancelNewBinding()
    {
        var run = CreateRun();
        var playback = new Player();
        var session = Session(playback);
        Check(session.Begin(run, "encounter").Accepted, "entry");
        var cancelled = playback.CancelCount;
        run.Changed += () =>
        {
            if (run.CurrentEncounter == null)
            {
                session.Bind(new OpenSpace(), playback);
            }
        };
        session.Unbind();
        Check(session.Phase == BattleSessionPhase.Ready && playback.CancelCount == cancelled,
            "outer release cannot cancel reentrant binding");
    }

    /// <summary>外部 Definition 伪装的部署被拒绝后，不妨碍使用目录原定义重新准备。</summary>
    private static void InvalidDeploymentDoesNotBindParty()
    {
        var run = CreateRun();
        var playback = new Player();
        var session = Session(playback);
        var other = CreateRun(true).Catalog.GetEncounter("encounter").Initial;
        Check(!session.Begin(run, "encounter", other).Accepted, "foreign content definition rejected");
        Check(run.CurrentEncounter == null && session.RunEncounter == null, "failure is not published");
        Check(session.Begin(run, "encounter", Deployment(run)).Accepted, "valid deployment still opens");
    }

    /// <summary>终局播放与观察不能发布持久状态，旧 Party 写回也不能绕过 Run 凭证。</summary>
    private static void TerminalPlaybackDoesNotWritePersistentState()
    {
        var run = CreateRun();
        var playback = new Player();
        var session = Session(playback);
        var resources = run.Party.ReadSnapshot();
        var state = run.ReadSnapshot();
        Check(session.Begin(run, "encounter").Accepted, "entry");
        Drive(session, playback);
        Check(ReferenceEquals(resources, run.Party.ReadSnapshot()) && ReferenceEquals(state, run.ReadSnapshot()),
            "terminal observation is not a persistent handoff");
        Check(!run.Party.ApplyVictory(session.SessionId, session.Snapshot.Result).Accepted,
            "legacy handoff cannot bypass Run");
        Check(run.ApplyVictory(session.RunEncounter, session.Snapshot.Result).Accepted, "explicit Continue handoff");
    }

    /// <summary>上一场迟到的完成回调不能消费重试场次的待播批次。</summary>
    private static void LatePlaybackCannotConsumeRetryBatch()
    {
        var run = CreateRun(true);
        var playback = new Player();
        var session = Session(playback);
        Check(session.Begin(run, "encounter").Accepted, "entry");
        Drive(session, playback);
        var oldCompletion = playback.Completion;
        Check(session.Retry(session.SessionId).Accepted, "session can report failure itself before retry");
        Check(session.Pump(session.SessionId), "new batch");
        var batch = session.PendingBatch;
        oldCompletion(BattlePlaybackStatus.Completed);
        Check(ReferenceEquals(batch, session.PendingBatch), "old ACK cannot release retry playback");
    }

    /// <summary>经公开 Pump 与 Submit 驱动真实 Runtime 到终局，播放回执只解除门禁。</summary>
    private static void Drive(IBattleSessionSystem session, Player playback)
    {
        for (var step = 0; step < 200; step++)
        {
            if (session.PendingBatch != null)
            {
                playback.Finish();
                continue;
            }

            var snapshot = session.Snapshot;
            if (snapshot.Phase == BattlePhase.Ended)
            {
                return;
            }

            Check(snapshot.Phase != BattlePhase.Faulted, snapshot.Fault ?? "core fault");
            if (snapshot.Phase == BattlePhase.CanAdvance)
            {
                Check(session.Pump(session.SessionId), "pump");
                continue;
            }

            var actor = snapshot.GetActor(snapshot.DecisionActorId.Value);
            var enemy = actor.Team == BattleTeam.Player ? 2 : 1;
            var command = actor.Team == BattleTeam.Player && actor.Hp <= 1
                ? new BattleActionIntent(actor.ActorId, snapshot.DecisionToken.Value, BattleCommandKind.Wait)
                : new BattleActionIntent(actor.ActorId, snapshot.DecisionToken.Value, BattleCommandKind.Attack, targetActorId: enemy);
            var reply = session.Submit(session.SessionId, command);
            Check(reply.Accepted, "submit: " + reply.Reason);
        }

        throw new InvalidOperationException("Battle did not terminate");
    }

    /// <summary>失败立即抛出带契约描述的异常，使独立进程返回非零退出码。</summary>
    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>测试专用真实 QFramework 架构，系统由每个场景显式注册。</summary>
    private sealed class TestArchitecture : Architecture<TestArchitecture>
    {
        /// <summary>不隐式注册内容或会话，保留场景的端口控制权。</summary>
        protected override void Init()
        {
        }
    }

    /// <summary>可手动确认和保存迟到回调的播放端口，不计算战斗资源。</summary>
    private sealed class Player : IBattlePlayback
    {
        /// <summary>最近一次 Play 捕获的回调，可由场景保存后延迟调用。</summary>
        public Action<BattlePlaybackStatus> Completion;
        /// <summary>已观察到的取消次数，用于识别旧会话是否误取消新绑定。</summary>
        public int CancelCount;

        /// <summary>仅捕获完成回调，等待场景显式确认。</summary>
        public void Play(long sessionId, BattleEventBatch batch, Action<BattlePlaybackStatus> completed)
        {
            Completion = completed;
        }

        /// <summary>确认最近批次，Session 必须独立决定是否仍为当前回执。</summary>
        public void Finish()
        {
            Completion?.Invoke(BattlePlaybackStatus.Completed);
        }

        /// <summary>记录取消次数，保留旧回调以验证迟到通知隔离。</summary>
        public void Cancel()
        {
            CancelCount++;
        }

        /// <summary>本端口没有动画时钟，暂停无需额外表现状态。</summary>
        public void SetPaused(bool paused)
        {
        }
    }

    /// <summary>全通行的空间端口；允许在一次查询中触发同步重入以检验准备门禁。</summary>
    private sealed class OpenSpace : IBattleSpace
    {
        /// <summary>下次任意查询时只执行一次的回调。</summary>
        public Action OnQuery;
        /// <summary>本测试空间不变，地图版本固定。</summary>
        public long MapVersion => 1;

        /// <summary>按原起终点返回完整直线路径，距离仍由真实核心计算。</summary>
        public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
        {
            Query();
            return new BattlePathResult(BattlePathStatus.Complete, new[] { start, destination });
        }

        /// <summary>触发可选重入后确认站位可通行。</summary>
        public bool IsPointWalkable(BattlePoint point, double actorRadius)
        {
            Query();
            return true;
        }

        /// <summary>触发可选重入后确认路径可通行。</summary>
        public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double actorRadius)
        {
            Query();
            return true;
        }

        /// <summary>触发可选重入后确认无遮挡视线。</summary>
        public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
        {
            Query();
            return true;
        }

        /// <summary>先消费回调再执行，避免重入查询重复触发同一注入。</summary>
        private void Query()
        {
            var callback = OnQuery;
            OnQuery = null;
            callback?.Invoke();
        }
    }
}
