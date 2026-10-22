#if UNITY_EDITOR
using System;
using System.Collections;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoSceneTests
    {
        private const string ScenePath = "Assets/BasePack/Scene/ATBattleDemo.unity";
        private BattleDemoController controller;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return Until(() => (controller = UnityEngine.Object.FindFirstObjectByType<BattleDemoController>()) && controller.GameplayReady, 20);
            controller.DebugSetPaused(false);
            controller.DebugResetDemo();
        }

        [UnityTest]
        public IEnumerator PreemptiveMenuKeepsDraftAndRejectsWallWithoutMovingActors()
        {
            Assert.That(controller.Panel.IsBound, Is.True);
            Assert.That(controller.DebugStartBattle(true), Is.True);
            yield return Until(() => controller.CanAcceptBattleInput, 8);
            Assert.That(controller.Snapshot.At, Is.Zero);
            Assert.That(controller.Snapshot.DecisionActorId, Is.EqualTo(1));
            var before = controller.GetActor(1).Point;
            var revision = controller.Snapshot.StateRevision;
            var move = new BattlePoint(4.1, -0.9);
            Assert.That(controller.ClickGround(move), Is.True);
            Assert.That(controller.SelectMenu(BattleDemoSelection.Attack), Is.True);
            Assert.That(controller.SelectTarget(3), Is.True);
            Assert.That(controller.CanConfirm, Is.True);
            controller.CancelSelection();
            Assert.That(controller.Selection, Is.EqualTo(BattleDemoSelection.Move));
            Assert.That(controller.DraftDestination, Is.EqualTo(move));
            Assert.That(controller.CanConfirm, Is.False);
            Assert.That(controller.ClickGround(new BattlePoint(0.5, 0)), Is.False);
            Assert.That(controller.DraftDestination, Is.EqualTo(move));
            Assert.That(controller.GetActor(1).Point, Is.EqualTo(before));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            controller.CancelSelection();
            Assert.That(controller.DraftDestination, Is.Null);
            Assert.That(controller.ConfirmSelection(), Is.False);
        }

        [UnityTest]
        public IEnumerator ExpansionFailureLeavesResourcesAndWorldReusable()
        {
            controller.DebugFailNextExpansion();
            Assert.That(controller.DebugStartBattle(), Is.False);
            Assert.That(controller.Mode, Is.EqualTo(BattleDemoMode.Exploration));
            Assert.That(controller.GetActor(1).Point.x, Is.EqualTo(4.2f).Within(0.0001));
            Assert.That(controller.GetActor(3).Point.x, Is.EqualTo(5).Within(0.0001));
            Assert.That(controller.GetActor(1).Hp, Is.EqualTo(160));
            Assert.That(controller.GetActor(2).Ep, Is.EqualTo(60));
            Assert.That(controller.Session.Phase, Is.EqualTo(BattleSessionPhase.Ready));
            Assert.That(controller.DebugStartBattle(), Is.True);
            yield return Until(() => controller.Mode == BattleDemoMode.Battle, 8);
        }

        [UnityTest]
        public IEnumerator LostPlaybackCompletionTimesOutWithoutApplyingAnyExtraDamage()
        {
            controller.DebugSuppressNextPlaybackCompletion();
            Assert.That(controller.DebugStartBattle(true), Is.True);
            yield return Until(() => controller.Session.Phase == BattleSessionPhase.Playing, 8);
            yield return Until(() => controller.CanAcceptBattleInput, 8);
            Assert.That(controller.Session.Diagnostic, Does.Contain("TimedOut"));
            Assert.That(controller.Snapshot.GetActor(1).Hp, Is.EqualTo(160));
            Assert.That(controller.Snapshot.GetActor(3).Hp, Is.EqualTo(100));
        }

        [UnityTest]
        public IEnumerator FixedFixtureUsesFreshSessionAndOldCallbackCannotChangeIt()
        {
            Assert.That(controller.DebugStartBattle(true), Is.True);
            yield return Until(() => controller.CanAcceptBattleInput, 8);
            var oldSession = controller.Session.SessionId;
            Assert.That(controller.DebugLoadFixture(BattleDemoFixture.F18B), Is.True);
            yield return Until(() => controller.CanAcceptBattleInput, 8);
            Assert.That(controller.AutomaticEnemyTurns, Is.False);
            Assert.That(controller.Session.SessionId, Is.Not.EqualTo(oldSession));
            var session = controller.Session.SessionId;
            var revision = controller.Snapshot.StateRevision;
            var token = controller.Snapshot.DecisionToken;
            Assert.That(controller.DebugDeliverLateCallback(oldSession), Is.True);
            Assert.That(controller.Session.SessionId, Is.EqualTo(session));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            Assert.That(controller.Snapshot.DecisionToken, Is.EqualTo(token));
            Assert.That(controller.Snapshot.GetActor(2).Ep, Is.EqualTo(60));
            Assert.That(controller.SelectMenu(BattleDemoSelection.Magic), Is.True);
            Assert.That(controller.ClickGround(new BattlePoint(5, 0)), Is.True);
            Assert.That(controller.CanConfirm, Is.True, "An empty fireball circle remains a legal fixed ground target.");
        }

        private static IEnumerator Until(Func<bool> predicate, float seconds)
        {
            var deadline = Time.realtimeSinceStartup + seconds;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(predicate(), Is.True, "Demo did not reach the required ready predicate before timeout.");
        }
    }
}
#endif
