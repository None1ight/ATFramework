#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoInteractionTests
    {
        private BattleDemoController controller;
        private BattleDemoConfiguration fixtureConfiguration;
        private Keyboard keyboard;
        private InputSettings.BackgroundBehavior previousBackgroundBehavior;
        private InputSettings.EditorInputBehaviorInPlayMode previousEditorInputBehavior;
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // 注入键盘测试不依赖 Editor 的 Game View 焦点；仅本夹具期间覆盖，结束后恢复。
            previousBackgroundBehavior = InputSystem.settings.backgroundBehavior;
            previousEditorInputBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return Until(() => (controller = UnityEngine.Object.FindAnyObjectByType<BattleDemoController>()) && controller.GameplayReady);
            controller.DebugSetPaused(false);
            // 本夹具验证固定 C# 局面，显式选择内容来源，避免生产场景切换为 LuBan 后拒绝调试重绑。
            fixtureConfiguration = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>("Assets/Load/Configs/Battle/ATBattleDemo.asset"));
            fixtureConfiguration.UseLubanContent = false;
            controller.Configure(fixtureConfiguration, controller.ViewCamera);
            Assert.That(controller.DebugStartBattle(true), Is.True);
            yield return Until(() => controller.IsBattleInputReady);
            controller.AutomaticEnemyTurns = false;
            keyboard = InputSystem.AddDevice<Keyboard>();
            yield return null;
        }
        [TearDown]
        public void TearDown()
        {
            if (fixtureConfiguration)
            {
                UnityEngine.Object.Destroy(fixtureConfiguration);
            }
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings.backgroundBehavior = previousBackgroundBehavior;
            InputSystem.settings.editorInputBehaviorInPlayMode = previousEditorInputBehavior;
        }
        private static void Keys(Keyboard device, params Key[] keys) => InputSystem.QueueStateEvent(device, new KeyboardState(keys));
        private void Walk(Vector2 direction, int steps) { for (var i = 0; i < steps; i++) controller.MoveTacticalCursor(direction, 0.05f); }

        [UnityTest]
        public IEnumerator J01ActualKeyboardMovesBodyAndReleaseStopsWithoutCoreMutation()
        {
            var origin = controller.TurnDraft.TurnOrigin;
            var revision = controller.Snapshot.StateRevision; var token = controller.Snapshot.DecisionToken;
            var hp = controller.Snapshot.Actors.Select(a => a.Hp).ToArray();
            Keys(keyboard, Key.S);
            // batchmode 可能以很高帧率运行；按实际移动就绪等待，不能把 20 帧当作固定时长。
            var deadline = Time.realtimeSinceStartup + 2;
            var start = new Vector2((float)origin.X, (float)origin.Z);
            while (Vector2.Distance(controller.GetActor(1).Point, start) <= 0.15f && Time.realtimeSinceStartup < deadline)
                yield return null;
            Keys(keyboard); yield return null; yield return null;
            var position = controller.GetActor(1).Point;
            Assert.That(Vector2.Distance(position, new Vector2((float)origin.X, (float)origin.Z)), Is.GreaterThan(0.1f));
            Assert.That(controller.Snapshot.GetActor(1).Position, Is.EqualTo(origin));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            Assert.That(controller.Snapshot.DecisionToken, Is.EqualTo(token));
            Assert.That(controller.Snapshot.At, Is.Zero);
            Assert.That(controller.Snapshot.Actors.Select(a => a.Hp), Is.EqualTo(hp));
            yield return null; yield return null;
            Assert.That(controller.GetActor(1).Point, Is.EqualTo(position));
        }
        [UnityTest]
        public IEnumerator J02J04FixedOriginBudgetBoundaryAndLongFrameCannotTunnel()
        {
            var origin = controller.TurnDraft.TurnOrigin;
            Walk(Vector2.down, 70);
            Assert.That(controller.TurnDraft.TurnOrigin, Is.EqualTo(origin));
            Assert.That(controller.TurnDraft.PathLength, Is.LessThanOrEqualTo(5));
            Assert.That(controller.TurnDraft.Position.DistanceTo(origin), Is.GreaterThan(3));
            Walk(Vector2.left, 160);
            Assert.That(controller.TurnDraft.PathLength, Is.LessThanOrEqualTo(5));
            Assert.That(controller.TurnDraft.TurnOrigin, Is.EqualTo(origin));
            var before = controller.GetActor(1).Point;
            controller.MoveTacticalCursor(Vector2.up, 20);
            Assert.That(Vector2.Distance(before, controller.GetActor(1).Point), Is.LessThanOrEqualTo(0.201f));
            // 从合法右侧向规则墙移动；半径内缩边界必须挡住每段短步。
            Walk(Vector2.up, 120); Walk(Vector2.left, 160);
            Assert.That(controller.TurnDraft.PathLength, Is.LessThanOrEqualTo(5));
            Assert.That(controller.TurnDraft.Position.X, Is.GreaterThan(1.34).Or.LessThan(-0.34).Or.EqualTo(origin.X));
            yield return null;
        }
        [UnityTest]
        public IEnumerator J03ReturnTripChargesFinalPathOnlyAndWaitEndsOnce()
        {
            var origin = controller.TurnDraft.TurnOrigin;
            Walk(Vector2.down, 10); Walk(Vector2.up, 10);
            Assert.That(controller.TurnDraft.Position.DistanceTo(origin), Is.LessThan(0.0001));
            Assert.That(controller.TurnDraft.PathLength, Is.LessThan(0.0001));
            Walk(Vector2.down, 15);
            var length = controller.TurnDraft.PathLength; Assert.That(length, Is.EqualTo(3).Within(0.001));
            Assert.That(controller.ExecuteCommand(BattleDemoSelection.Wait), Is.True);
            Assert.That(controller.Session.PendingBatch.Events.Count(e => e.Kind == BattleEventKind.Moved), Is.EqualTo(1));
            Assert.That(controller.Snapshot.GetActor(1).ReadyAt, Is.EqualTo(40 + (long)Math.Ceiling(length * 10)));
            Assert.That(controller.ExecuteCommand(BattleDemoSelection.Wait), Is.False);
            yield return null;
        }
        [UnityTest]
        public IEnumerator J05OccupiedTrialCanPassButCannotSubmitAnyCommand()
        {
            Walk(Vector2.right, 4);
            Assert.That(controller.TurnDraft.PositionOccupied, Is.True);
            var point = controller.GetActor(1).Point;
            var revision = controller.Snapshot.StateRevision;
            foreach (var command in new[] { BattleDemoSelection.Attack, BattleDemoSelection.Defend, BattleDemoSelection.Wait })
                Assert.That(controller.ExecuteCommand(command), Is.False);
            Assert.That(controller.GetActor(1).Point, Is.EqualTo(point));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            Walk(Vector2.right, 4);
            Assert.That(controller.TurnDraft.PositionOccupied, Is.False);
            Assert.That(controller.ExecuteCommand(BattleDemoSelection.Wait), Is.True);
            yield return null;
        }
        [UnityTest]
        public IEnumerator J06J07TargetPersistsWhileWalkingAndRejectedAttackKeepsTrial()
        {
            Assert.That(controller.SelectTarget(4), Is.True);
            Walk(Vector2.down, 3);
            Assert.That(controller.DraftTargetActorId, Is.EqualTo(4));
            var point = controller.GetActor(1).Point; var revision = controller.Snapshot.StateRevision;
            Assert.That(controller.ExecuteCommand(BattleDemoSelection.Attack), Is.False);
            Assert.That(controller.GetActor(1).Point, Is.EqualTo(point));
            Assert.That(controller.LastMessage, Is.EqualTo(controller.Preview.Message));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            controller.CycleAttackTarget(1); Assert.That(controller.DraftTargetActorId, Is.EqualTo(3));
            controller.CycleAttackTarget(-1); Assert.That(controller.DraftTargetActorId, Is.EqualTo(4));
            Assert.That(controller.ClickGround(new BattlePoint(3, -3)), Is.False);
            Assert.That(controller.GetActor(1).Point, Is.EqualTo(point));
            yield return null;
        }
        [UnityTest]
        public IEnumerator J08J09SingleButtonAttackStartsAtTrialAndConsumesMatchingMoveOnly()
        {
            Walk(Vector2.down, 2);
            var endpoint = controller.GetActor(1).Point;
            var count = controller.PresentedMovementCount;
            var revision = controller.Snapshot.StateRevision;
            controller.Panel.AttackButton.onClick.Invoke();
            Assert.That(controller.Snapshot.StateRevision, Is.GreaterThan(revision));
            Assert.That(controller.Session.PendingBatch.Events.Count(e => e.Kind == BattleEventKind.Moved), Is.EqualTo(1));
            while (controller.Session.Phase == BattleSessionPhase.Playing)
            {
                Assert.That(Vector2.Distance(controller.GetActor(1).Point, endpoint), Is.LessThan(0.001f), "不能先回起点重走");
                yield return null;
            }
            Assert.That(controller.PresentedMovementCount, Is.EqualTo(count + 1));
            Assert.That(controller.GetActor(3).Hp, Is.EqualTo(76));
        }
        [UnityTest]
        public IEnumerator J10J11MagicLayersFreezeBodyAndCancellationKeepsPositionAndEp()
        {
            Assert.That(controller.DebugLoadFixture(BattleDemoFixture.F18B), Is.True);
            yield return Until(() => controller.IsBattleInputReady);
            Walk(Vector2.down, 3); var point = controller.GetActor(2).Point;
            var revision = controller.Snapshot.StateRevision;
            controller.OpenMagicList();
            Assert.That(controller.InteractionState, Is.EqualTo(BattleDemoInteractionState.MagicList));
            Assert.That(controller.MoveTacticalCursor(Vector2.up, 0.05f), Is.False);
            Assert.That(controller.ExecuteCommand(BattleDemoSelection.Wait), Is.False);
            Assert.That(controller.ConfirmSelection(), Is.True);
            Assert.That(controller.InteractionState, Is.EqualTo(BattleDemoInteractionState.GroundAim));
            var center = controller.DraftGroundTarget;
            Assert.That(controller.MoveTacticalCursor(Vector2.up, 0.05f), Is.True);
            Assert.That(controller.DraftGroundTarget, Is.Not.EqualTo(center));
            Assert.That(controller.GetActor(2).Point, Is.EqualTo(point));
            controller.CancelSelection(); Assert.That(controller.InteractionState, Is.EqualTo(BattleDemoInteractionState.MagicList));
            controller.CancelSelection(); Assert.That(controller.InteractionState, Is.EqualTo(BattleDemoInteractionState.FreePosition));
            Assert.That(controller.GetActor(2).Point, Is.EqualTo(point));
            Assert.That(controller.Snapshot.GetActor(2).Ep, Is.EqualTo(60));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            Walk(Vector2.down, 10); controller.OpenMagicList(); controller.ChooseFireball();
            controller.ClickGround(new BattlePoint(30, 30));
            var before = controller.GetActor(2).Point;
            Assert.That(controller.ConfirmSelection(), Is.False);
            Assert.That(controller.GetActor(2).Point, Is.EqualTo(before));
        }
        [UnityTest]
        public IEnumerator J13DefendAndWaitButtonsSubmitWithoutGlobalConfirmation()
        {
            var action = controller.Snapshot.LastActionId;
            controller.Panel.DefendButton.onClick.Invoke();
            Assert.That(controller.Snapshot.LastActionId, Is.EqualTo(action + 1));
            Assert.That(controller.Snapshot.GetActor(1).ReadyAt, Is.EqualTo(60));
            Assert.That(controller.DebugLoadFixture(BattleDemoFixture.F18B), Is.True);
            yield return Until(() => controller.IsBattleInputReady);
            controller.Panel.WaitButton.onClick.Invoke();
            Assert.That(controller.Snapshot.GetActor(2).ReadyAt, Is.EqualTo(145));
        }
        [UnityTest]
        public IEnumerator J14KeyboardSameFrameConfirmWinsOverMovementAndHoldDoesNotRepeat()
        {
            var origin = controller.TurnDraft.Position;
            var action = controller.Snapshot.LastActionId;
            Keys(keyboard, Key.J, Key.Enter, Key.S); yield return null; yield return null;
            Assert.That(controller.Snapshot.LastActionId, Is.EqualTo(action + 1));
            Assert.That(controller.Snapshot.GetActor(1).Position, Is.EqualTo(origin));
            controller.AutomaticEnemyTurns = true;
            yield return Until(() => controller.CanAcceptBattleInput && controller.Snapshot.DecisionToken != 1);
            var next = controller.Snapshot.LastActionId;
            for (var i = 0; i < 8; i++) yield return null;
            Assert.That(controller.Snapshot.LastActionId, Is.EqualTo(next));
            Keys(keyboard); yield return null;
        }
        [UnityTest]
        public IEnumerator J14MenuOpenAndConfirmSameFrameCannotFallThroughOrRunBackgroundCommand()
        {
            Assert.That(controller.DebugLoadFixture(BattleDemoFixture.F18B), Is.True);
            yield return Until(() => controller.IsBattleInputReady);
            yield return null; yield return null;
            var revision = controller.Snapshot.StateRevision;
            Keys(keyboard, Key.G, Key.Enter); yield return null; yield return null;
            Assert.That(controller.InteractionState, Is.EqualTo(BattleDemoInteractionState.MagicList));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
            Keys(keyboard); yield return null; yield return null;
            Keys(keyboard, Key.Q, Key.R); yield return null; yield return null;
            Assert.That(controller.InteractionState, Is.EqualTo(BattleDemoInteractionState.MagicList));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision));
        }
        [UnityTest]
        public IEnumerator J17J18StaleDraftAndPauseCannotWriteNewDecision()
        {
            Walk(Vector2.down, 2); var draft = controller.TurnDraft; var point = controller.GetActor(1).Point;
            controller.DebugSetPaused(true);
            Assert.That(controller.MoveTacticalCursor(Vector2.down, 20), Is.False);
            Assert.That(controller.ExecuteCommand(BattleDemoSelection.Wait), Is.False);
            Assert.That(controller.GetActor(1).Point, Is.EqualTo(point));
            controller.DebugSetPaused(false);
            Assert.That(controller.TurnDraft, Is.SameAs(draft));
            Assert.That(controller.DebugLoadFixture(BattleDemoFixture.F18B), Is.True);
            yield return Until(() => controller.IsBattleInputReady);
            Assert.That(controller.TurnDraft.SessionId, Is.Not.EqualTo(draft.SessionId));
            Assert.That(draft.Matches(controller.Session.SessionId, controller.Snapshot, controller.TurnDraft.MapVersion), Is.False);
            Assert.That(controller.TurnDraft.ActorId, Is.EqualTo(2));
            Assert.That(controller.MoveTacticalCursor(new Vector2(float.NaN, 0), 0.05f), Is.False);
        }
        [UnityTest]
        public IEnumerator J08EnterAloneSubmitsOnceWithoutASecondConfirmation()
        {
            var action = controller.Snapshot.LastActionId;
            Keys(keyboard, Key.Enter); yield return null; yield return null;
            Assert.That(controller.Snapshot.LastActionId, Is.EqualTo(action + 1));
            Assert.That(controller.Session.PendingBatch, Is.Not.Null);
            Keys(keyboard); yield return null;
        }
        [UnityTest]
        public IEnumerator J19HeldEntryAttackCannotBecomeTheFirstTurnAttack()
        {
            Keys(keyboard, Key.J);
            controller.DebugResetDemo();
            Assert.That(controller.DebugStartBattle(true), Is.True);
            yield return Until(() => controller.CanAcceptBattleInput && controller.TurnDraft != null);
            for (var i = 0; i < 8; i++) yield return null;
            Assert.That(controller.Snapshot.LastActionId, Is.Zero);
            Assert.That(controller.Snapshot.GetActor(3).Hp, Is.EqualTo(100));
            Keys(keyboard); yield return Until(() => controller.IsBattleInputReady);
            Keys(keyboard, Key.J); yield return null; yield return null;
            Assert.That(controller.Snapshot.LastActionId, Is.EqualTo(1));
            Keys(keyboard); yield return null;
        }
        private static IEnumerator Until(Func<bool> predicate)
        {
            var deadline = Time.realtimeSinceStartup + 20;
            while (!predicate()) { if (Time.realtimeSinceStartup >= deadline) Assert.Fail("等待交互就绪超时"); yield return null; }
        }
    }
}
#endif
