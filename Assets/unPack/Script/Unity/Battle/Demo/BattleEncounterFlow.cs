using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Presentation;
using ATFramework.Unity.Battle.Space;
using UnityEngine;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>样例运行开关；与入场恢复快照一起保存，不参与核心规则。</summary>
    public sealed class BattleDemoAutomation
    {
        public bool EnemyTurns = true;
        public bool Pump = true;
        public bool Exploration = true;
    }

    /// <summary>场景仅提供协程调度与资源表现操作，不开放 Controller 的任意状态读写。</summary>
    public sealed class BattleEncounterPresentation
    {
        public readonly Func<IEnumerator, Coroutine> StartRoutine;
        public readonly Action<Coroutine> StopRoutine;
        public readonly Func<int, BattleDemoActor> RecreateActor;
        public readonly Action<int> FollowLeader;
        public readonly Action UpdateBattleCamera;
        public readonly Action ResetField;
        public readonly Action Refresh;
        public BattleEncounterPresentation(
            Func<IEnumerator, Coroutine> startRoutine,
            Action<Coroutine> stopRoutine,
            Func<int, BattleDemoActor> recreateActor,
            Action<int> followLeader,
            Action updateBattleCamera,
            Action resetField,
            Action refresh
        )
        {
            StartRoutine = startRoutine ?? throw new ArgumentNullException(nameof(startRoutine));
            StopRoutine = stopRoutine ?? throw new ArgumentNullException(nameof(stopRoutine));
            RecreateActor = recreateActor ?? throw new ArgumentNullException(nameof(recreateActor));
            FollowLeader = followLeader ?? throw new ArgumentNullException(nameof(followLeader));
            UpdateBattleCamera = updateBattleCamera ?? throw new ArgumentNullException(nameof(updateBattleCamera));
            ResetField = resetField ?? throw new ArgumentNullException(nameof(resetField));
            Refresh = refresh ?? throw new ArgumentNullException(nameof(refresh));
        }
    }

    /// <summary>拥有探索与战斗的交接、Party 绑定和入场恢复；会话仍是核心及播放门禁的唯一入口。</summary>
    public sealed class BattleEncounterFlow : IDisposable
    {
        private readonly IBattleSessionSystem session;
        private readonly IBattleSpace space;
        private readonly IDictionary<int, BattleDemoActor> actors;
        private readonly Camera viewCamera;
        private readonly UnityBattleSpaceConfiguration spatialConfiguration;
        private readonly BattleDemoPlayback playback;
        private readonly BattleDemoFeedback feedback;
        private readonly BattleTurnInteraction interaction;
        private readonly BattleDemoAutomation automation;
        private readonly BattleEncounterPresentation presentation;
        private readonly Func<bool> ready;
        private readonly Func<bool> paused;
        private readonly Action<string> report;
        private readonly Action<string> fault;
        private BattleDemoConfiguration activeConfiguration;
        private BattleDemoExploration exploration;
        private PartyState party;
        private long encounterPartyRevision;
        private long generation;
        private Coroutine entryRoutine;
        private IEnumerator entryExecution;
        private bool failNextExpansion;
        private bool missingNextEntryView;
        private bool disposed;
        private sealed class RecoveryActor
        {
            public ActorDefinition Definition;
            public Vector2 Position;
            public int Hp;
            public int Ep;
            public bool FacingLeft;
            public bool Active;
        }

        private sealed class ExplorationRecovery
        {
            public Dictionary<int, RecoveryActor> Actors;
            public int LeaderId;
            public bool EnemiesCleared;
            public bool AutomaticExploration;
            public bool AutomaticEnemyTurns;
            public bool AutomaticPump;
        }

        private ExplorationRecovery entryRecovery;
        public event Action BattlePrepared;
        public BattleDemoMode Mode { get; private set; } = BattleDemoMode.Preparing;
        public bool InvestigationRead
        {
            get; private set;
        }
        public string LastEntryFailure { get; private set; } = "";
        public long BindingId
        {
            get; private set;
        }
        public BattleDemoConfiguration Configuration => activeConfiguration;
        public BattleDemoExploration Exploration => exploration;
        public PartySnapshot PartySnapshot => party.ReadSnapshot();
        private BattleViewSnapshot Snapshot => session.Snapshot;
        private bool OwnsBinding => !disposed && session.BindingId == BindingId;
        private bool IsReady => OwnsBinding && ready();
        private bool IsPaused => paused();
        private bool AutomaticEnemyTurns
        {
            get => automation.EnemyTurns; set => automation.EnemyTurns = value;
        }
        private bool AutomaticPump
        {
            get => automation.Pump; set => automation.Pump = value;
        }
        private bool AutomaticExploration
        {
            get => automation.Exploration; set => automation.Exploration = value;
        }

        public BattleEncounterFlow(
            IBattleSessionSystem session,
            IBattleSpace space,
            IDictionary<int, BattleDemoActor> actors,
            Camera viewCamera,
            BattleDemoConfiguration configuration,
            UnityBattleSpaceConfiguration spatialConfiguration,
            PartyState party,
            BattleDemoPlayback playback,
            BattleDemoFeedback feedback,
            BattleTurnInteraction interaction,
            BattleDemoAutomation automation,
            BattleEncounterPresentation presentation,
            Func<bool> ready,
            Func<bool> paused,
            Action<string> report,
            Action<string> fault
        )
        {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.space = space ?? throw new ArgumentNullException(nameof(space));
            this.actors = actors ?? throw new ArgumentNullException(nameof(actors));
            this.viewCamera = viewCamera ? viewCamera : throw new ArgumentNullException(nameof(viewCamera));
            activeConfiguration = configuration ? configuration : throw new ArgumentNullException(
                nameof(configuration)
            );
            this.spatialConfiguration = spatialConfiguration ?? throw new ArgumentNullException(
                nameof(spatialConfiguration)
            );
            this.party = party ?? throw new ArgumentNullException(nameof(party));
            this.playback = playback ?? throw new ArgumentNullException(nameof(playback));
            this.feedback = feedback;
            this.interaction = interaction ?? throw new ArgumentNullException(nameof(interaction));
            this.automation = automation ?? throw new ArgumentNullException(nameof(automation));
            this.presentation = presentation ?? throw new ArgumentNullException(nameof(presentation));
            this.ready = ready ?? throw new ArgumentNullException(nameof(ready));
            this.paused = paused ?? throw new ArgumentNullException(nameof(paused));
            this.report = report;
            this.fault = fault;
            BindingId = session.BindingId;
            CreateExploration();
        }

        private void CreateExploration()
        {
            exploration = new BattleDemoExploration(
                activeConfiguration,
                actors,
                viewCamera,
                space,
                (actor, preemptive) => StartEncounter(actor, preemptive),
                SetMessage,
                spatialConfiguration
            );
            exploration.Reset();
        }

        public bool BindSession()
        {
            if (disposed)
            {
                return false;
            }

            var expectedBinding = checked(session.BindingId + 1);
            session.Bind(space, playback, new CatalogBattleDecisionPlanner());
            // Bind 的 Changed 观察者允许重新绑定，不能把别人换入的端口记成自己的所有权。
            if (disposed || session.BindingId != expectedBinding)
            {
                return false;
            }

            BindingId = expectedBinding;
            session.SetPaused(BindingId, IsPaused);
            if (!OwnsBinding)
            {
                return false;
            }

            interaction.BindCurrentSession();
            return OwnsBinding;
        }

        private bool RebindSession()
        {
            return BindSession();
        }

        private bool EndOwnedSession()
        {
            if (!OwnsBinding)
            {
                return false;
            }

            var binding = BindingId;
            var ended = session.End(session.SessionId);
            // End 的通知可以同步换入下一位场景；只认自己预期的一次解绑。
            return !disposed && session.BindingId == (ended ? checked(binding + 1) : binding);
        }

        public void MarkReady()
        {
            if (!disposed)
            {
                Mode = BattleDemoMode.Exploration;
            }
        }

        public bool CheckBattlePhase()
        {
            if (!IsReady)
            {
                return false;
            }

            if (session.Phase == BattleSessionPhase.Faulted || Snapshot?.Phase == BattlePhase.Faulted)
            {
                Fault(session.Diagnostic + " " + Snapshot?.Fault);
                return false;
            }

            if (session.Phase == BattleSessionPhase.Ended && Snapshot?.Result != null)
            {
                Mode = BattleDemoMode.Result;
                interaction.ClearDraft();
                return false;
            }

            return session.Phase == BattleSessionPhase.Active && Snapshot != null;
        }

        public bool CanInvestigate()
        {
            return !disposed && exploration != null && Vector2.Distance(
                exploration.Leader.Point,
                activeConfiguration.InvestigationPoint
            ) <= activeConfiguration.InvestigationRadius && space.HasLineOfSight(
                Point(exploration.Leader.Point),
                Point(activeConfiguration.InvestigationPoint)
            );
        }

        public bool Investigate()
        {
            if (!IsReady || Mode != BattleDemoMode.Exploration || !CanInvestigate())
            {
                return false;
            }

            InvestigationRead = true;
            Mode = BattleDemoMode.Investigation;
            exploration.Stop();
            Refresh();
            return true;
        }

        public void CloseInvestigation()
        {
            if (disposed || Mode != BattleDemoMode.Investigation)
            {
                return;
            }

            Mode = BattleDemoMode.Exploration;
            interaction.LockInputFor(0.1f);
        }

        public void FailNextExpansion()
        {
            if (!disposed)
            {
                failNextExpansion = true;
            }
        }

        public void MissNextEntryView()
        {
            if (!disposed)
            {
                missingNextEntryView = true;
            }
        }

        public bool Reset(BattleDemoConfiguration configuration)
        {
            if (!IsReady)
            {
                return false;
            }

            StopEntry();
            party.CancelBattle(session.SessionId);
            if (!EndOwnedSession())
            {
                return false;
            }

            var releasedBinding = session.BindingId;
            playback.Cancel();
            if (disposed || session.BindingId != releasedBinding)
            {
                return false;
            }

            feedback?.Clear();
            interaction.ClearDraft();
            if (disposed || session.BindingId != releasedBinding)
            {
                return false;
            }

            activeConfiguration = configuration;
            playback.UpdateSettings(configuration.PlaybackSpeed);
            interaction.UpdateSettings(configuration.TacticalMoveSpeed);
            CreateExploration();
            if (!RebindSession())
            {
                return false;
            }

            var definition = configuration.CaptureDefinition();
            party = new PartyState(definition);
            foreach (var actor in actors.Values)
            {
                actor.Root.SetActive(true);
                var stats = definition.Actors.First(item => item.ActorId == actor.ActorId);
                actor.SetResources(stats, stats.MaxHp, stats.MaxEp);
                actor.SetFacing(actor.ActorId > 2);
                actor.Play(CharacterMotion.Idle, true);
            }

            SyncPartyViews();
            presentation.ResetField();
            if (!OwnsBinding)
            {
                return false;
            }

            SetBodies(true);
            exploration.Reset();
            InvestigationRead = false;
            failNextExpansion = missingNextEntryView = false;
            entryRecovery = null;
            LastEntryFailure = "";
            Mode = BattleDemoMode.Exploration;
            presentation.FollowLeader(1);
            AutomaticEnemyTurns = AutomaticPump = AutomaticExploration = true;
            BattlePrepared?.Invoke();
            if (!OwnsBinding)
            {
                return false;
            }

            interaction.LockInputFor(0.15f);
            SetMessage("Demo 已重置。");
            Refresh();
            return true;
        }

        private void SetMessage(string text)
        {
            if (!disposed)
            {
                report?.Invoke(text);
            }
        }

        public void Fault(string text)
        {
            if (disposed)
            {
                return;
            }

            Mode = BattleDemoMode.Fault;
            if (IsReady)
            {
                session.SetPaused(BindingId, true);
            }

            fault?.Invoke(text);
        }

        private void Refresh()
        {
            if (!disposed)
            {
                presentation.Refresh();
            }
        }

        public bool StartEncounter(int enemyId, bool preemptive)
        {
            if (!IsReady || Mode != BattleDemoMode.Exploration || exploration.EnemiesCleared || IsPaused || session.IsPaused)
            {
                return false;
            }

            entryRecovery = CaptureExplorationRecovery();
            Mode = BattleDemoMode.Entering;
            try
            {
                if (missingNextEntryView)
                {
                    missingNextEntryView = false;
                    if (actors[2].View)
                    {
                        UnityEngine.Object.Destroy(actors[2].View);
                    }

                    RollbackEntry("展开表现对象缺失：H02 View", 2);
                    return false;
                }

                if (!EntryObjectsReady())
                {
                    RollbackEntry("展开表现对象缺失");
                    return false;
                }

                exploration.Stop();
                if (!TryDeploy(enemyId, out var positions))
                {
                    RollbackEntry("附近没有足够的战斗站位，请调整位置后重试。");
                    return false;
                }

                var definition = activeConfiguration.CaptureDefinition();
                var partyResources = party.ReadSnapshot();
                var initial = party.CaptureInitial(
                    new BattleInitialSnapshot(
                        definition,
                        actors.Values.OrderBy(
                            actor => actor.ActorId
                        ).Select(
                            actor => new ActorInitialState(
                                actor.ActorId,
                                positions[actor.ActorId],
                                actor.Definition.Team == BattleTeam.Player ? partyResources.GetActor(
                                    actor.ActorId
                                ).Hp : actor.Hp,
                                actor.Definition.Team == BattleTeam.Player ? partyResources.GetActor(
                                    actor.ActorId
                                ).Ep : actor.Ep,
                                facing: new BattlePoint(actor.FacingLeft ? -1 : 1, 0)
                            )
                        ),
                        preemptive ? BattleOpening.Preemptive : BattleOpening.Normal,
                        exploration.LeaderId,
                        snapshotId: "encounter-01"
                    )
                );
                if (!EntryObjectsReady())
                {
                    RollbackEntry("创建战斗前展开表现对象缺失");
                    return false;
                }

                var reply = session.Begin(initial);
                if (disposed || !OwnsBinding)
                {
                    return false;
                }

                if (!reply.Accepted)
                {
                    RollbackEntry("入场校验失败：" + reply.Reason);
                    return false;
                }

                if (!BindPartyBattle(partyResources.Revision))
                {
                    return false;
                }

                SetBodies(false);
                interaction.ClearDraft();
                if (!OwnsBinding)
                {
                    return false;
                }

                AutomaticEnemyTurns = AutomaticPump = true;
                BattlePrepared?.Invoke();
                if (!OwnsBinding)
                {
                    return false;
                }

                LastEntryFailure = "";
                SetMessage(preemptive ? "先制成功 · 领队首先行动" : "进入战斗 · 正常开局");
                StartEntry(positions);
                return true;
            }
            catch (Exception error)
            {
                RollbackEntry("入场准备失败：" + error.Message);
                return false;
            }
        }

        private bool TryDeploy(int enemyId, out Dictionary<int, BattlePoint> positions)
        {
            positions = new Dictionary<int, BattlePoint>();
            if (failNextExpansion)
            {
                failNextExpansion = false;
                return false;
            }

            var currentPositions = actors.Values.ToDictionary(actor => actor.ActorId, actor => actor.Point);
            return new BattleDemoDeployment(
                activeConfiguration,
                spatialConfiguration,
                space
            ).TryPlan(
                currentPositions,
                exploration.LeaderId,
                enemyId,
                out positions
            );
        }

        private IEnumerator AnimateEntry(
            Dictionary<int, BattlePoint> positions,
            long version,
            long sessionId,
            long binding
        )
        {
            if (!IsEntryCurrent(version, sessionId, binding) || !RunEntryPresentation(() =>
            {
            }))
            {
                yield break;
            }

            var before = actors.Values.ToDictionary(actor => actor.ActorId, actor => actor.Point);
            var duration = activeConfiguration.EntryDuration;
            var elapsed = 0f;
            if (!RunEntryPresentation(() =>
            {
                foreach (var actor in actors.Values)
                {
                    if (actor.IsAlive && Vector2.Distance(before[actor.ActorId], Vec(positions[actor.ActorId])) > 0.01f)
                    {
                        actor.Play(CharacterMotion.Walk, true);
                    }
                }
            }))
            {
                yield break;
            }

            while (elapsed < duration)
            {
                if (!IsEntryCurrent(version, sessionId, binding))
                {
                    yield break;
                }

                if (!IsPaused)
                {
                    elapsed += Mathf.Min(Time.unscaledDeltaTime, BattleDemoGeometry.MaximumTickSeconds);
                }

                if (!RunEntryPresentation(() =>
                {
                    foreach (var actor in actors.Values)
                    {
                        actor.SetPosition(
                            Vector2.Lerp(
                                before[actor.ActorId],
                                Vec(positions[actor.ActorId]),
                                Mathf.Clamp01(elapsed / duration)
                            )
                        );
                    }

                    presentation.UpdateBattleCamera();
                }))
                {
                    yield break;
                }

                yield return null;
            }

            if (!IsEntryCurrent(version, sessionId, binding))
            {
                yield break;
            }

            if (!RunEntryPresentation(() =>
            {
                SyncViews(true);
                foreach (var actor in actors.Values)
                {
                    actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
                }
            }))
            {
                yield break;
            }

            Mode = BattleDemoMode.Battle;
            entryRoutine = null;
            interaction.LockInputFor(0.1f);
            Refresh();
        }

        public bool EntryObjectsReady()
        {
            return !disposed && actors.Count == BattleDemoGeometry.ActorCount && actors.Values.All(
                actor => actor.PresentationReady
            );
        }

        private bool RunEntryPresentation(Action presentation)
        {
            if (!EntryObjectsReady())
            {
                RollbackEntry("展开动画中必需表现对象缺失");
                return false;
            }

            try
            {
                presentation();
                return true;
            }
            catch (Exception error)
            {
                RollbackEntry("展开动画失败：" + error.Message);
                return false;
            }
        }

        private ExplorationRecovery CaptureExplorationRecovery()
        {
            var resources = party.ReadSnapshot();
            return new ExplorationRecovery
            {
                Actors = actors.Values.ToDictionary(
                    actor => actor.ActorId,
                    actor => new RecoveryActor
                    {
                        Definition = actor.Definition,
                        Position = actor.Point,
                        Hp = actor.Definition.Team
                        == BattleTeam.Player
                        ? resources.GetActor(
                        actor.ActorId
                    ).Hp : actor.Hp,
                        Ep = actor.Definition.Team == BattleTeam.Player ? resources.GetActor(
                        actor.ActorId
                    ).Ep : actor.Ep,
                        FacingLeft = actor.FacingLeft,
                        Active = !actor.Root || actor.Root.activeSelf
                    }
                ),
                LeaderId = exploration.LeaderId,
                EnemiesCleared = exploration.EnemiesCleared,
                AutomaticExploration = AutomaticExploration,
                AutomaticEnemyTurns = AutomaticEnemyTurns,
                AutomaticPump = AutomaticPump
            };
        }

        public void RollbackEntry(string reason, int forceRebuildActorId = 0)
        {
            if (disposed || !OwnsBinding)
            {
                return;
            }

            StopEntry();
            // 先使旧会话失效，再重建视图或触发取消回调。
            party.CancelBattle(session.SessionId);
            if (!EndOwnedSession())
            {
                return;
            }

            var releasedBinding = session.BindingId;
            playback.Cancel();
            if (disposed || session.BindingId != releasedBinding)
            {
                return;
            }

            feedback?.Clear();
            LastEntryFailure = reason;
            try
            {
                if (entryRecovery == null)
                {
                    throw new InvalidOperationException("缺少入场前探索恢复快照");
                }

                foreach (var pair in entryRecovery.Actors)
                {
                    var actor = actors[pair.Key];
                    var saved = pair.Value;
                    if (pair.Key == forceRebuildActorId || !actor.PresentationReady)
                    {
                        actor = presentation.RecreateActor(pair.Key);
                        actors[pair.Key] = actor;
                    }

                    actor.SetResources(saved.Definition, saved.Hp, saved.Ep);
                    actor.SetPosition(saved.Position);
                    actor.SetFacing(saved.FacingLeft);
                    actor.Root.SetActive(saved.Active);
                    actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
                }

                SyncPartyViews();
                Mode = BattleDemoMode.Exploration;
                if (!RebindSession())
                {
                    return;
                }

                interaction.ClearDraft();
                if (!OwnsBinding)
                {
                    return;
                }

                SetBodies(true);
                exploration.EnemiesCleared = entryRecovery.EnemiesCleared;
                exploration.SetLeader(entryRecovery.LeaderId);
                exploration.SuppressFailedEncounter();
                AutomaticExploration = entryRecovery.AutomaticExploration;
                AutomaticEnemyTurns = entryRecovery.AutomaticEnemyTurns;
                AutomaticPump = entryRecovery.AutomaticPump;
                presentation.FollowLeader(entryRecovery.LeaderId);
                interaction.LockInputFor(0.15f);
                SetMessage(reason + "；已恢复探索，请调整位置后重试。");
                Refresh();
            }
            catch (Exception error)
            {
                if (disposed || (session.BindingId != releasedBinding && !OwnsBinding) || !RebindSession())
                {
                    return;
                }

                Fault("入场回滚失败：" + error.Message);
            }
        }

        public bool DebugStartBattle(bool preemptive = false)
        {
            if (!IsReady || Mode != BattleDemoMode.Exploration || IsPaused || session.IsPaused)
            {
                return false;
            }

            if (!EntryObjectsReady())
            {
                entryRecovery = CaptureExplorationRecovery();
                RollbackEntry("入场准备前必需表现对象缺失");
                return false;
            }

            // 调试入口先摆出可复现的合法遭遇，再走同一条正式入场链。
            actors[exploration.LeaderId].SetPosition(new Vector2(4.2f, -1));
            actors[3].SetPosition(new Vector2(5, -1));
            actors[exploration.LeaderId == 1 ? 2 : 1].SetPosition(new Vector2(3, -1));
            actors[4].SetPosition(new Vector2(7, 2));
            Physics.SyncTransforms();
            return StartEncounter(3, preemptive);
        }

        public bool DebugLoadFixture(BattleDemoFixture fixture)
        {
            if (!IsReady || IsPaused || session.IsPaused)
            {
                return false;
            }

            if (Mode == BattleDemoMode.Exploration || entryRecovery == null)
            {
                entryRecovery = CaptureExplorationRecovery();
            }

            if (!EntryObjectsReady())
            {
                RollbackEntry("固定局面准备前必需表现对象缺失");
                return false;
            }

            StopEntry();
            playback.Cancel();
            if (!OwnsBinding)
            {
                return false;
            }

            exploration.Stop();
            SetBodies(false);
            if (!RebindSession())
            {
                return false;
            }

            var partyRevision = party.ReadSnapshot().Revision;
            var reply = session.Begin(BattleDemoDefinitions.CreateFixture(fixture));
            if (disposed || !OwnsBinding)
            {
                return false;
            }

            if (!reply.Accepted)
            {
                SetMessage(reply.Reason);
                return false;
            }

            if (!BindPartyBattle(partyRevision))
            {
                return false;
            }

            SyncViews(false);
            Mode = BattleDemoMode.Entering;
            interaction.ClearDraft();
            if (!OwnsBinding)
            {
                return false;
            }

            AutomaticEnemyTurns = false;
            AutomaticPump = true;
            BattlePrepared?.Invoke();
            if (!OwnsBinding)
            {
                return false;
            }

            var positions = session.InitialSnapshot.Actors.ToDictionary(
                actor => actor.ActorId,
                actor => actor.Position
            );
            StartEntry(positions);
            SetMessage("固定局面 " + fixture + " · 通过公共指令入口验证");
            return true;
        }

        public bool DebugSetPlayerResources(int actorId, int hp, int ep)
        {
            if (!IsReady || Mode != BattleDemoMode.Exploration || actorId < 1 || actorId > 2)
            {
                return false;
            }

            var changed = party.SetResources(actorId, hp, ep);
            if (!changed.Accepted)
            {
                SetMessage(changed.Reason);
                return false;
            }

            SyncPartyViews();
            actors[actorId].Play(hp <= 0 ? CharacterMotion.Down : CharacterMotion.Idle, true);
            Refresh();
            return true;
        }

        public bool RetryBattle()
        {
            if (!IsReady
                || IsPaused
                || session.IsPaused
                || Mode
                != BattleDemoMode.Result
                || Snapshot?.Result?.Outcome
                != BattleOutcome.Defeat)
            {
                return false;
            }

            Mode = BattleDemoMode.Entering;
            var reply = session.Retry(session.SessionId);
            if (disposed || !OwnsBinding)
            {
                return false;
            }

            if (!reply.Accepted)
            {
                Fault("无法恢复本场战斗，请重新开始 Demo。" + reply.Reason);
                return false;
            }

            if (!BindPartyBattle(encounterPartyRevision))
            {
                return false;
            }

            SyncViews(false);
            interaction.ClearDraft();
            if (!OwnsBinding)
            {
                return false;
            }

            SetBodies(false);
            BattlePrepared?.Invoke();
            if (!OwnsBinding)
            {
                return false;
            }

            StartEntry(session.InitialSnapshot.Actors.ToDictionary(actor => actor.ActorId, actor => actor.Position));
            return true;
        }

        public bool ContinueAfterVictory()
        {
            if (!IsReady
                || IsPaused
                || session.IsPaused
                || Mode
                != BattleDemoMode.Result
                || Snapshot?.Result?.Outcome
                != BattleOutcome.Victory)
            {
                return false;
            }

            var handoff = party.ApplyVictory(session.SessionId, Snapshot.Result);
            if (!handoff.Accepted)
            {
                Fault("队伍结算交接失败：" + handoff.Reason);
                return false;
            }

            // 先投影同一终态，再释放会话；探索永远从 Party 读取保留资源。
            SyncViews(true);
            SyncPartyViews();
            var leader = Snapshot.Actors.Where(
                actor => actor.Team == BattleTeam.Player && actor.IsAlive
            ).OrderBy(
                actor => actor.ActorId
            ).FirstOrDefault();
            if (leader == null)
            {
                Fault("胜利结果中没有存活队员。");
                return false;
            }

            if (!EndOwnedSession() || !RebindSession())
            {
                return false;
            }

            exploration.EnemiesCleared = true;
            exploration.SetLeader(leader.ActorId);
            actors[3].Root.SetActive(false);
            actors[4].Root.SetActive(false);
            SetBodies(true);
            foreach (var actor in actors.Values)
            {
                if (actor.ActorId <= 2)
                {
                    actor.Play(actor.IsAlive ? CharacterMotion.Idle : CharacterMotion.Down, true);
                }
            }

            Mode = BattleDemoMode.Exploration;
            interaction.ClearDraft();
            if (!OwnsBinding)
            {
                return false;
            }

            presentation.FollowLeader(leader.ActorId);
            interaction.LockInputFor(0.15f);
            SetMessage("胜利 · 保留 HP / EP，恢复探索。");
            Refresh();
            return true;
        }

        private void SyncViews(bool position)
        {
            if (disposed || Snapshot == null)
            {
                return;
            }

            foreach (var snapshot in Snapshot.Actors)
            {
                actors[snapshot.ActorId].Apply(
                    snapshot,
                    position && !(interaction.IsTurnDraftCurrent && interaction.TurnDraft.ActorId == snapshot.ActorId)
                );
            }
        }

        private void SyncPartyViews()
        {
            foreach (var member in party.ReadSnapshot().Actors)
            {
                if (actors.TryGetValue(member.ActorId, out var view))
                {
                    view.SetResources(member.Definition, member.Hp, member.Ep);
                }
            }
        }

        private bool BindPartyBattle(long partyRevision)
        {
            var bound = party.BindBattle(session.SessionId, partyRevision);
            if (!bound.Accepted)
            {
                session.End(session.SessionId);
                Fault("队伍战斗资源绑定失败：" + bound.Reason);
                return false;
            }

            encounterPartyRevision = partyRevision;
            return true;
        }

        private void SetBodies(bool value)
        {
            foreach (var actor in actors.Values)
            {
                actor.Body.enabled = value && actor.IsAlive && actor.Root.activeSelf;
            }

            Physics.SyncTransforms();
        }

        private void StartEntry(Dictionary<int, BattlePoint> positions)
        {
            if (!OwnsBinding)
            {
                return;
            }

            StopEntry();
            var version = generation;
            var sessionId = session.SessionId;
            var binding = BindingId;
            entryExecution = AnimateEntry(positions, version, sessionId, binding);
            var started = presentation.StartRoutine(entryExecution);
            if (!IsEntryCurrent(version, sessionId, binding))
            {
                if (started != null)
                {
                    presentation.StopRoutine(started);
                }

                return;
            }

            entryRoutine = started;
        }

        private bool IsEntryCurrent(long version, long sessionId, long binding)
        {
            return !disposed
                && version
                == generation
                && OwnsBinding
                && BindingId
                == binding
                && session.SessionId
                == sessionId
                && Mode
                == BattleDemoMode.Entering;
        }

        private void StopEntry()
        {
            // 先撤销代际再调用宿主，StopRoutine 内同步触发的旧回调不能改变新场景。
            generation++;
            var previous = entryRoutine;
            entryRoutine = null;
            entryExecution = null;
            if (previous != null)
            {
                presentation.StopRoutine(previous);
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            var ownsBinding = OwnsBinding;
            var binding = BindingId;
            var sessionId = session.SessionId;
            disposed = true;
            BattlePrepared = null;
            StopEntry();
            if (ownsBinding && session.BindingId == binding)
            {
                party.CancelBattle(sessionId);
                session.Unbind();
            }
        }

        private static BattlePoint Point(Vector2 value)
        {
            return new BattlePoint(value.x, value.y);
        }

        private static Vector2 Vec(BattlePoint value)
        {
            return new Vector2((float)value.X, (float)value.Z);
        }
    }
}
