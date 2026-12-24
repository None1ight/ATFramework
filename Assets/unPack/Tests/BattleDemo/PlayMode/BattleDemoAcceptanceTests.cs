#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoAcceptanceTests
    {
        private BattleDemoController demo;
        private BattleDemoConfiguration config;

        [UnitySetUp]
        public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return Until(() => (demo = UnityEngine.Object.FindAnyObjectByType<BattleDemoController>()) && demo.GameplayReady, 20);
            demo.DebugSetPaused(false); demo.DebugResetDemo();
            config = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>("Assets/Load/Configs/Battle/ATBattleDemo.asset"));
            config.UseLubanContent = false;
            demo.Configure(config, demo.ViewCamera);
        }
        [UnityTearDown] public IEnumerator Cleanup() { if (config) UnityEngine.Object.Destroy(config); yield return null; }

        [UnityTest]
        public IEnumerator NormalVictoryWritesResourcesOnceAndRestartsWithFreshPorts()
        {
            Assert.That(demo.DebugStartBattle(false), Is.True);
            yield return Until(() => demo.Mode == BattleDemoMode.Battle, 8);
            Assert.That(demo.Snapshot.Timeline.First().ActorId, Is.EqualTo(3), "normal first ready E01");
            yield return DriveToResult(false);
            Assert.That(demo.Snapshot.Result.Outcome, Is.EqualTo(BattleOutcome.Victory));
            var hp = demo.Snapshot.GetActor(1).Hp; var ep = demo.Snapshot.GetActor(2).Ep;
            var oldSid = demo.Session.SessionId;
            Assert.That(demo.ContinueAfterVictory(), Is.True);
            Assert.That(demo.GetActor(1).Hp, Is.EqualTo(hp)); Assert.That(demo.GetActor(2).Ep, Is.EqualTo(ep));
            Assert.That(demo.GetActor(3).Root.activeSelf, Is.False); Assert.That(demo.GetActor(4).Root.activeSelf, Is.False);
            Assert.That(demo.ContinueAfterVictory(), Is.False);
            demo.DebugResetDemo();
            Assert.That(demo.DebugStartBattle(true), Is.True, "restart binds ports again");
            yield return Until(() => demo.CanAcceptBattleInput, 8);
            Assert.That(demo.Session.SessionId, Is.Not.EqualTo(oldSid));
            Assert.That(demo.Snapshot.At, Is.Zero);
            Assert.That(demo.Snapshot.GetActor(1).Hp, Is.EqualTo(160));
        }

        [UnityTest]
        public IEnumerator NormalAndPreemptiveDefeatRetryThreeTimesKeepInitialSnapshot()
        {
            foreach (var preemptive in new[] { false, true })
            {
                demo.DebugResetDemo();
                Assert.That(demo.DebugSetPlayerResources(1, 1, 0), Is.True);
                Assert.That(demo.DebugSetPlayerResources(2, 1, 60), Is.True);
                Assert.That(demo.DebugStartBattle(preemptive), Is.True);
                yield return Until(() => demo.Mode == BattleDemoMode.Battle, 8);
                var original = demo.Session.InitialSnapshot;
                var originalPositions = original.Actors.Select(a => a.Position).ToArray();
                for (var retry = 0; retry < 3; retry++)
                {
                    yield return DriveToResult(true);
                    Assert.That(demo.Snapshot.Result.Outcome, Is.EqualTo(BattleOutcome.Defeat));
                    var oldSid = demo.Session.SessionId;
                    Assert.That(demo.RetryBattle(), Is.True);
                    Assert.That(demo.RetryBattle(), Is.False, "repeat click cannot spawn another battle");
                    Assert.That(demo.Session.InitialSnapshot, Is.SameAs(original));
                    Assert.That(demo.Session.InitialSnapshot.Actors.Select(a => a.Position), Is.EqualTo(originalPositions));
                    Assert.That(demo.Snapshot.GetActor(1).Hp, Is.EqualTo(1));
                    Assert.That(demo.Snapshot.GetActor(2).Ep, Is.EqualTo(60));
                    Assert.That(demo.DebugDeliverLateCallback(oldSid), Is.True);
                    Assert.That(demo.Session.SessionId, Is.Not.EqualTo(oldSid));
                    yield return Until(() => demo.Mode == BattleDemoMode.Battle, 8);
                }
            }
        }

        [UnityTest]
        public IEnumerator ActualNavMeshFixedFireballFixturesMatchRuleNumbers()
        {
            foreach (var fixture in new[] { BattleDemoFixture.F18A, BattleDemoFixture.F18B, BattleDemoFixture.F19, BattleDemoFixture.F20, BattleDemoFixture.F21 })
            {
                Assert.That(demo.DebugLoadFixture(fixture), Is.True);
                yield return Until(() => demo.CanAcceptBattleInput, 8);
                demo.AutomaticPump = false;
                var sid = demo.Session.SessionId;
                var state = demo.Snapshot;
                var fireball = new BattleActionIntent(2, state.DecisionToken.Value, BattleCommandKind.Fireball,
                    groundTarget: BattleDemoDefinitions.FixtureFireballCenter(fixture));
                Assert.That(demo.Session.Submit(sid, fireball).Accepted, Is.True, fixture.ToString());
                yield return Until(() => demo.Session.PendingBatch == null, 8);
                Assert.That(demo.Snapshot.GetActor(2).Ep, Is.EqualTo(48));
                Assert.That(demo.Session.Pump(sid), Is.True);
                yield return Until(() => demo.Session.PendingBatch == null, 8);
                if (fixture == BattleDemoFixture.F18A || fixture == BattleDemoFixture.F18B || fixture == BattleDemoFixture.F20)
                {
                    Assert.That(demo.Snapshot.At, Is.EqualTo(120));
                    var action = fixture == BattleDemoFixture.F20
                        ? new BattleActionIntent(3, demo.Snapshot.DecisionToken.Value, BattleCommandKind.Attack, targetActorId: 2)
                        : new BattleActionIntent(3, demo.Snapshot.DecisionToken.Value, BattleCommandKind.Wait,
                            destination: fixture == BattleDemoFixture.F18A ? new BattlePoint(8, 0) : new BattlePoint(5, 0));
                    var submitted = demo.Session.Submit(sid, action);
                    Assert.That(submitted.Accepted, Is.True, submitted.Reason);
                    yield return Until(() => demo.Session.PendingBatch == null, 8);
                    Assert.That(demo.Session.Pump(sid), Is.True);
                    yield return Until(() => demo.Session.PendingBatch == null, 8);
                }
                Assert.That(demo.Snapshot.At, Is.EqualTo(fixture == BattleDemoFixture.F20 ? 200 : 156));
                var expectedE01 = fixture == BattleDemoFixture.F18B ? 59 : fixture == BattleDemoFixture.F21 ? 0 : 100;
                Assert.That(demo.Snapshot.GetActor(3).Hp, Is.EqualTo(expectedE01));
                Assert.That(demo.Snapshot.GetActor(4).Hp, Is.EqualTo(fixture == BattleDemoFixture.F19 ? 48 : 90));
                if (fixture == BattleDemoFixture.F20)
                    Assert.That(demo.Snapshot.Timeline.Any(e => e.ActorId == 2), Is.False);
                Assert.That(demo.Mode, Is.Not.EqualTo(BattleDemoMode.Fault));
            }
        }

        [UnityTest]
        public IEnumerator LastSurvivorBecomesLeaderWithoutRevivingOriginalLeader()
        {
            config.Actors[2].MaxHp = config.Actors[3].MaxHp = 1;
            config.Actors[2].Attack = config.Actors[3].Attack = 0;
            demo.DebugResetDemo(); demo.DebugSetPlayerResources(1, 0, 0);
            Assert.That(demo.DebugStartBattle(false), Is.True);
            yield return Until(() => demo.Mode == BattleDemoMode.Battle, 8);
            yield return DriveToResult(false);
            Assert.That(demo.Snapshot.Result.Outcome, Is.EqualTo(BattleOutcome.Victory));
            Assert.That(demo.ContinueAfterVictory(), Is.True);
            Assert.That(demo.LeaderActorId, Is.EqualTo(2));
            Assert.That(demo.GetActor(1).Hp, Is.Zero);
            Assert.That(demo.GetActor(1).Body.enabled, Is.False);
        }

        [UnityTest]
        public IEnumerator ContactFromDifferentUpdateStepsStopsAtTheSameThreshold()
        {
            foreach (var dt in new[] { 0.01f, 0.05f })
            {
                demo.DebugResetDemo();
                demo.DebugPlaceExplorationActor(1, new BattlePoint(3.8, -1));
                demo.DebugPlaceExplorationActor(2, new BattlePoint(2.6, -1));
                demo.DebugPlaceExplorationActor(3, new BattlePoint(5, -1));
                demo.DebugPlaceExplorationActor(4, new BattlePoint(7, 2));
                for (var step = 0; step < 100 && demo.Mode == BattleDemoMode.Exploration; step++)
                    demo.DebugMoveExploration(Vector2.right, false, dt);
                Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Entering));
                var a = demo.GetActor(1).Point; var b = demo.GetActor(3).Point;
                Assert.That(Vector2.Distance(a, b), Is.EqualTo(0.8f).Within(0.002f));
                yield return Until(() => demo.Mode == BattleDemoMode.Battle, 8);
                Assert.That(demo.GetActor(1).Point, Is.EqualTo(a)); Assert.That(demo.GetActor(3).Point, Is.EqualTo(b));
            }
        }

        [UnityTest]
        public IEnumerator FieldAttackWindowPreemptsWithoutDamageAndEarlyContactInterruptsIt()
        {
            foreach (var earlyContact in new[] { false, true })
            {
                demo.DebugResetDemo(); demo.AutomaticExploration = false;
                demo.DebugPlaceExplorationActor(1, new BattlePoint(earlyContact ? 4.1 : 3.4, -1));
                demo.DebugPlaceExplorationActor(2, new BattlePoint(2.2, -1));
                demo.DebugPlaceExplorationActor(3, new BattlePoint(5, -1));
                demo.DebugPlaceExplorationActor(4, new BattlePoint(7, 2));
                Assert.That(demo.DebugBeginFieldAttack(), Is.True);
                for (var step = 0; step < 15 && demo.Mode == BattleDemoMode.Exploration; step++)
                    demo.DebugMoveExploration(Vector2.zero, false, 0.05f);
                Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Entering));
                Assert.That(demo.Session.InitialSnapshot.Opening, Is.EqualTo(earlyContact ? BattleOpening.Normal : BattleOpening.Preemptive));
                Assert.That(demo.Snapshot.GetActor(3).Hp, Is.EqualTo(100), "field swing never causes damage");
                demo.AutomaticPump = false;
                yield return Until(() => demo.Mode == BattleDemoMode.Battle, 8);
                Assert.That(demo.Snapshot.Timeline.First().ActorId, Is.EqualTo(earlyContact ? 3 : 1));
            }
        }

        [UnityTest]
        public IEnumerator InvestigationPauseAndConfigurationChangesUseTheirCorrectLifetimes()
        {
            demo.AutomaticExploration = false;
            demo.DebugPlaceExplorationActor(1, new BattlePoint(-8, -4));
            Assert.That(demo.DebugInvestigate(), Is.True); Assert.That(demo.InvestigationRead, Is.True);
            Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Investigation));
            Assert.That(demo.DebugMoveExploration(Vector2.right, false, 0.05f), Is.False);
            demo.CloseModal(); Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Exploration));
            demo.DebugSetPlayerResources(1, 1, 0); demo.DebugSetPlayerResources(2, 1, 60);
            Assert.That(demo.DebugStartBattle(true), Is.True);
            yield return Until(() => demo.CanAcceptBattleInput, 8);
            var at = demo.Snapshot.At; demo.DebugSetPaused(true);
            for (var frame = 0; frame < 4; frame++) yield return null;
            Assert.That(demo.Snapshot.At, Is.EqualTo(at)); Assert.That(demo.CanAcceptBattleInput, Is.False);
            demo.DebugSetPaused(false);
            yield return DriveToResult(true);
            var initial = demo.Session.InitialSnapshot;
            config.FireballEp = 3; config.Actors[1].MovementBudget = 9;
            Assert.That(demo.RetryBattle(), Is.True);
            Assert.That(demo.InvestigationRead, Is.True);
            Assert.That(demo.Session.InitialSnapshot, Is.SameAs(initial));
            Assert.That(demo.Snapshot.Definition.GetAbility(BattleAbilityIds.Fireball).EpCost, Is.EqualTo(12));
            Assert.That(demo.Snapshot.GetActor(2).Definition.MovementBudget, Is.EqualTo(4));
            demo.DebugResetDemo(); Assert.That(demo.InvestigationRead, Is.False);
            Assert.That(demo.DebugStartBattle(true), Is.True);
            Assert.That(demo.Snapshot.Definition.GetAbility(BattleAbilityIds.Fireball).EpCost, Is.EqualTo(3));
            Assert.That(demo.Snapshot.GetActor(2).Definition.MovementBudget, Is.EqualTo(9));
        }

        [UnityTest]
        public IEnumerator MissingRequiredEntryViewRollsBackBeforeAndAfterCoreCreation()
        {
            demo.DebugMissingNextEntryView();
            Assert.That(demo.DebugStartBattle(false), Is.False);
            Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Exploration));
            Assert.That(demo.Session.Snapshot, Is.Null, "failed entry retains no partial core");
            Assert.That(demo.Session.Phase, Is.EqualTo(BattleSessionPhase.Ready));
            Assert.That(demo.GetActor(2).Root && demo.GetActor(2).View, Is.True, "missing view recreated from owned prefab");
            Assert.That(demo.GetActor(2).Hp, Is.EqualTo(110)); Assert.That(demo.GetActor(2).Ep, Is.EqualTo(60));
            Assert.That(demo.LastEntryFailure, Is.Not.Empty);

            Assert.That(demo.DebugStartBattle(true), Is.True);
            var oldId = demo.Session.SessionId;
            UnityEngine.Object.Destroy(demo.GetActor(2).Root);
            yield return Until(() => demo.Mode == BattleDemoMode.Exploration, 8);
            Assert.That(demo.GetActor(2).Root && demo.GetActor(2).View, Is.True);
            Assert.That(demo.Session.SessionId, Is.Not.EqualTo(oldId));
            Assert.That(demo.Session.Snapshot, Is.Null);
            Assert.That(demo.GetActor(1).Point.x, Is.EqualTo(4.2f).Within(0.0001));
            Assert.That(demo.GetActor(3).Point.x, Is.EqualTo(5).Within(0.0001));
            Assert.That(demo.DebugStartBattle(false), Is.True, "next entry can use the recreated presentation");
            yield return Until(() => demo.Mode == BattleDemoMode.Battle, 8);
        }

        private IEnumerator DriveToResult(bool waitOnly)
        {
            var deadline = Time.realtimeSinceStartup + 70;
            var submittedToken = -1L;
            while (demo.Mode != BattleDemoMode.Result && Time.realtimeSinceStartup < deadline)
            {
                Assert.That(demo.Mode, Is.Not.EqualTo(BattleDemoMode.Fault), demo.LastMessage);
                if (demo.CanAcceptBattleInput && demo.Snapshot.DecisionToken != submittedToken)
                {
                    submittedToken = demo.Snapshot.DecisionToken.Value;
                    var intent = waitOnly ? new BattleActionIntent(demo.Snapshot.DecisionActorId.Value, submittedToken, BattleCommandKind.Wait) : ChoosePlayerIntent();
                    var result = demo.Session.Submit(demo.Session.SessionId, intent);
                    Assert.That(result.Accepted, Is.True, result.Reason);
                }
                yield return null;
            }
            Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Result), demo.EventLogText + "\n" + demo.LastMessage);
        }

        private BattleActionIntent ChoosePlayerIntent()
        {
            var state = demo.Snapshot; var actor = state.GetActor(state.DecisionActorId.Value); var token = state.DecisionToken.Value;
            var targets = state.Actors.Where(a => a.IsAlive && a.Team != actor.Team).OrderBy(a => a.Hp).ThenBy(a => a.ActorId).ToArray();
            if (actor.Definition.CanUseFireball && actor.Ep >= state.Definition.GetAbility(BattleAbilityIds.Fireball).EpCost)
                foreach (var target in targets)
                {
                    var cast = new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Fireball, groundTarget: target.Position);
                    var preview = demo.Session.Evaluate(demo.Session.SessionId, cast).Preview;
                    if (preview != null && preview.IsValid && preview.PredictedHits.Count > 0) return cast;
                }
            BattleActionIntent best = null; double bestLength = double.MaxValue;
            foreach (var target in targets)
            {
                var candidates = new List<BattlePoint> { actor.Position };
                for (var ring = 1; ring <= 4; ring++) for (var direction = 0; direction < 8; direction++)
                {
                    var angle = direction * Math.PI / 4; var radius = actor.Definition.MovementBudget * ring / 4;
                    candidates.Add(new BattlePoint(actor.Position.X + radius * Math.Cos(angle), actor.Position.Z + radius * Math.Sin(angle)));
                }
                for (var direction = 0; direction < 8; direction++)
                {
                    var angle = direction * Math.PI / 4; var radius = actor.Definition.AttackRange - 0.01;
                    candidates.Add(new BattlePoint(target.Position.X + radius * Math.Cos(angle), target.Position.Z + radius * Math.Sin(angle)));
                }
                foreach (var candidate in candidates)
                {
                    var intent = new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Attack, candidate, target.ActorId);
                    var preview = demo.Session.Evaluate(demo.Session.SessionId, intent).Preview;
                    if (preview != null && preview.IsValid && preview.PathLength < bestLength) { best = intent; bestLength = preview.PathLength; }
                }
                if (best != null) return best;
            }
            return new BattleActionIntent(actor.ActorId, token, BattleCommandKind.Defend);
        }
        private static IEnumerator Until(Func<bool> ready, float seconds)
        {
            var deadline = Time.realtimeSinceStartup + seconds;
            while (!ready() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(ready(), Is.True, "required gameplay predicate timed out");
        }
    }
}
#endif
