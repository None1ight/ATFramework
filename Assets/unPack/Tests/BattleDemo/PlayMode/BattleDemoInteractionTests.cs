#if UNITY_EDITOR
using System;
using System.Collections;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoInteractionTests
    {
        private BattleDemoController controller;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return Until(() => (controller = UnityEngine.Object.FindFirstObjectByType<BattleDemoController>()) && controller.GameplayReady);
            controller.DebugSetPaused(false);
            Assert.That(controller.DebugStartBattle(true), Is.True);
            yield return Until(() => controller.CanAcceptBattleInput);
        }

        [UnityTest]
        public IEnumerator DefaultAttackAndTargetCycleOnlyChangeTheDraft()
        {
            var revision = controller.Snapshot.StateRevision;
            var at = controller.Snapshot.At;
            Assert.That(controller.Selection, Is.EqualTo(BattleDemoSelection.Attack));
            Assert.That(controller.DraftTargetActorId, Is.EqualTo(3));
            Assert.That(controller.CanConfirm, Is.True);
            Assert.That(controller.CycleAttackTarget(1), Is.True);
            Assert.That(controller.DraftTargetActorId, Is.EqualTo(4));
            Assert.That(controller.CanConfirm, Is.False, "远处目标仍受核心射程约束");
            Assert.That(controller.CycleAttackTarget(-1), Is.True);
            Assert.That(controller.DraftTargetActorId, Is.EqualTo(3));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            Assert.That(controller.Snapshot.At, Is.EqualTo(at));
            yield return null;
        }

        [UnityTest]
        public IEnumerator TacticalCursorKeepsAttackAndCancelPreservesThenClearsDestination()
        {
            var actorId = controller.Snapshot.DecisionActorId.Value;
            var position = controller.GetActor(actorId).Point;
            var revision = controller.Snapshot.StateRevision;
            Assert.That(controller.MoveTacticalCursor(Vector2.down, 0.05f), Is.True);
            Assert.That(controller.Selection, Is.EqualTo(BattleDemoSelection.Attack));
            Assert.That(controller.DraftTargetActorId, Is.EqualTo(3));
            Assert.That(controller.DraftDestination.HasValue, Is.True);
            Assert.That(controller.GetActor(actorId).Point, Is.EqualTo(position));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            var destination = controller.DraftDestination;
            Assert.That(controller.ClickGround(new BattlePoint(0.5, 0)), Is.False);
            Assert.That(controller.DraftDestination, Is.EqualTo(destination));
            controller.CancelSelection();
            Assert.That(controller.Selection, Is.EqualTo(BattleDemoSelection.Move));
            Assert.That(controller.DraftDestination, Is.EqualTo(destination));
            controller.CancelSelection();
            Assert.That(controller.DraftDestination, Is.Null);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ClickingVisibleEnemyFromMoveSelectsAttackWithoutSubmitting()
        {
            var revision = controller.Snapshot.StateRevision;
            controller.SelectMenu(BattleDemoSelection.Move);
            var renderer = controller.GetActor(3).Root.GetComponentInChildren<MeshRenderer>();
            var screen = controller.ViewCamera.WorldToScreenPoint(renderer.bounds.center);
            Assert.That(controller.PickTarget(screen), Is.EqualTo(3));
            Assert.That(controller.Selection, Is.EqualTo(BattleDemoSelection.Attack));
            Assert.That(controller.DraftTargetActorId, Is.EqualTo(3));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            Assert.That(controller.ConfirmSelection(), Is.True);
            Assert.That(controller.ConfirmSelection(), Is.False, "同一输入不能重复提交行动");
            yield return null;
        }

        [UnityTest]
        public IEnumerator CursorRejectsOverBudgetAndPausedInputWithoutChangingDraft()
        {
            Assert.That(controller.MoveTacticalCursor(Vector2.down, 0.05f), Is.True);
            var destination = controller.DraftDestination;
            var revision = controller.Snapshot.StateRevision;
            Assert.That(controller.ClickGround(new BattlePoint(-7, -4)), Is.False);
            Assert.That(controller.DraftDestination, Is.EqualTo(destination));
            Assert.That(controller.MoveTacticalCursor(new Vector2(float.NaN, 0), 0.05f), Is.False);
            controller.DebugSetPaused(true);
            try
            {
                Assert.That(controller.MoveTacticalCursor(Vector2.down, 0.05f), Is.False);
                Assert.That(controller.CycleAttackTarget(1), Is.False);
                Assert.That(controller.ConfirmSelection(), Is.False);
                Assert.That(controller.DraftDestination, Is.EqualTo(destination));
                Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            }
            finally { controller.DebugSetPaused(false); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator MagicCursorDefaultsToEnemyAndKeepsMovementDraftWhenCancelled()
        {
            Assert.That(controller.DebugLoadFixture(BattleDemoFixture.F18B), Is.True);
            yield return Until(() => controller.CanAcceptBattleInput);
            Assert.That(controller.MoveTacticalCursor(Vector2.down, 0.05f), Is.True);
            var destination = controller.DraftDestination;
            var revision = controller.Snapshot.StateRevision;
            Assert.That(controller.SelectMenu(BattleDemoSelection.Magic), Is.True);
            Assert.That(controller.DraftGroundTarget.HasValue, Is.True);
            var ground = controller.DraftGroundTarget;
            Assert.That(controller.MoveTacticalCursor(Vector2.down, 0.05f), Is.True);
            Assert.That(controller.DraftGroundTarget, Is.Not.EqualTo(ground));
            Assert.That(controller.DraftDestination, Is.EqualTo(destination));
            Assert.That(controller.Snapshot.GetActor(2).Ep, Is.EqualTo(60));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            controller.CancelSelection();
            Assert.That(controller.DraftGroundTarget, Is.Null);
            Assert.That(controller.DraftDestination, Is.EqualTo(destination));
        }

        [UnityTest]
        public IEnumerator NoLegalAttackKeepsTargetAndShowsCoreRangeFailure()
        {
            Assert.That(controller.DebugLoadFixture(BattleDemoFixture.F18B), Is.True);
            yield return Until(() => controller.CanAcceptBattleInput);
            Assert.That(controller.ClickGround(new BattlePoint(3, -2.5)), Is.True);
            Assert.That(controller.SelectMenu(BattleDemoSelection.Attack), Is.True);
            Assert.That(controller.DraftTargetActorId.HasValue, Is.True);
            Assert.That(controller.Preview.IsValid, Is.False);
            var revision = controller.Snapshot.StateRevision;
            Assert.That(controller.ConfirmSelection(), Is.False);
            Assert.That(controller.LastMessage, Is.EqualTo(controller.Preview.Message));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
        }

        private static IEnumerator Until(Func<bool> predicate)
        {
            var deadline = Time.realtimeSinceStartup + 20;
            while (!predicate())
            {
                if (Time.realtimeSinceStartup >= deadline) Assert.Fail("等待交互场景就绪超时");
                yield return null;
            }
        }
    }
}
#endif
