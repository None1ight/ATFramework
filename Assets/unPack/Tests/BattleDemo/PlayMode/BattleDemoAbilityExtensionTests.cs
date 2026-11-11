#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ATFramework.Application;
using ATFramework.Battle;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ATFramework.Tests.BattleDemo
{
    public sealed class BattleDemoAbilityExtensionTests
    {
        private BattleDemoController controller;
        private BattleDemoConfiguration config;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return Until(() => (controller = UnityEngine.Object.FindAnyObjectByType<BattleDemoController>()) && controller.GameplayReady &&
                controller.Panel && controller.Panel.IsBoundTo(controller));
            controller.DebugSetPaused(false);
            config = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>("Assets/Load/Configs/Battle/ATBattleDemo.asset"));
            config.UseLubanContent = false;
            config.Actors[0].MaxEp = 60;
            config.Actors[0].AdditionalAbilityIds = new[] { "frost", "heal", "poison", "external.restore" };
            config.ConfigureDefinitions(new[]
            {
                new BattleAbilityDefinition("external.restore", "外部恢复", new BattleTargetingDefinition(BattleTargetKind.SingleActor,
                    BattleTargetRelation.Self | BattleTargetRelation.Ally, range: 6), new BattleTimingDefinition(50),
                    new[] { BattleEffectDefinition.Heal(7) }, presentationKey: "heal")
            });
            controller.Configure(config, controller.ViewCamera);
            controller.AutomaticExploration = false;
        }

        [TearDown]
        public void TearDown() { if (config) UnityEngine.Object.Destroy(config); }

        [UnityTest]
        public IEnumerator GrantedDefinitionsDriveRealButtonsAndFriendlyHealingFromLatestDraft()
        {
            Assert.That(controller.DebugSetPlayerResources(2, 70, 60), Is.True);
            Assert.That(controller.DebugStartBattle(true), Is.True);
            yield return Until(() => controller.IsBattleInputReady);
            controller.AutomaticEnemyTurns = controller.AutomaticPump = false;
            controller.MoveTacticalCursor(Vector2.down, 0.05f);
            controller.MoveTacticalCursor(Vector2.down, 0.05f);
            var position = controller.TurnDraft.Position;
            var movementCount = controller.PresentedMovementCount;
            Assert.That(controller.OpenMagicList(), Is.True);
            Assert.That(controller.AvailableAbilities.Select(ability => ability.AbilityId), Is.EquivalentTo(config.Actors[0].AdditionalAbilityIds));
            Assert.That(controller.Panel.AbilityButtonCount, Is.EqualTo(4));
            Assert.That(controller.Panel.GetAbilityButton("heal").GetComponentInChildren<Text>().text, Does.Contain("治疗术"));
            controller.Panel.GetAbilityButton("heal").onClick.Invoke();
            Assert.That(controller.SelectedAbilityId, Is.EqualTo("heal"));
            Assert.That(controller.InteractionState, Is.EqualTo(BattleDemoInteractionState.ActorAim));
            Assert.That(controller.SelectTarget(3), Is.False, "治疗规则必须拒绝敌人");
            Assert.That(controller.SelectTarget(2), Is.True);
            Assert.That(controller.MoveTacticalCursor(Vector2.up, 0.05f), Is.False);
            Assert.That(controller.TurnDraft.Position, Is.EqualTo(position));
            Assert.That(controller.ConfirmSelection(), Is.True);
            Assert.That(controller.Snapshot.GetActor(2).Hp, Is.EqualTo(105));
            Assert.That(controller.Snapshot.GetActor(1).Ep, Is.EqualTo(54));
            var revision = controller.Snapshot.StateRevision;
            yield return Until(() => controller.Session.Phase != BattleSessionPhase.Playing);
            Assert.That(controller.PresentedMovementCount, Is.EqualTo(movementCount + 1));
            Assert.That(controller.GetActor(1).Point, Is.EqualTo(new Vector2((float)position.X, (float)position.Z)));
            Assert.That(controller.GetActor(2).Hp, Is.EqualTo(105));
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(revision), "表现只能投影，不能再次写 HP");
            Assert.That(controller.Panel.GetComponentsInChildren<Text>().Any(text => text.text == "+35"), Is.True);
        }

        [UnityTest]
        public IEnumerator ArbitraryInjectedAbilityUsesSelectionApiAndGroundCancellationKeepsDraft()
        {
            Assert.That(controller.DebugStartBattle(true), Is.True);
            yield return Until(() => controller.IsBattleInputReady);
            controller.AutomaticEnemyTurns = controller.AutomaticPump = false;
            controller.MoveTacticalCursor(Vector2.down, 0.05f);
            var position = controller.TurnDraft.Position;
            var revision = controller.Snapshot.StateRevision;
            Assert.That(controller.OpenMagicList(), Is.True);
            Assert.That(controller.ChooseAbility("frost"), Is.True);
            Assert.That(controller.InteractionState, Is.EqualTo(BattleDemoInteractionState.GroundAim));
            controller.MoveTacticalCursor(Vector2.up, 0.05f);
            controller.CancelSelection();
            Assert.That(controller.TurnDraft.Position, Is.EqualTo(position));
            Assert.That(controller.ChooseAbility("external.restore"), Is.True);
            Assert.That(controller.SelectedAbility.DisplayName, Is.EqualTo("外部恢复"));
            Assert.That(controller.SelectTarget(2), Is.True);
            Assert.That(controller.ConfirmSelection(), Is.True);
            Assert.That(controller.Snapshot.StateRevision, Is.GreaterThan(revision));
            Assert.That(controller.Snapshot.GetActor(1).Position, Is.EqualTo(position));
        }

        [UnityTest]
        public IEnumerator ExplorationViewResourcesCannotBecomeBattleAuthority()
        {
            var saved = controller.PartySnapshot.GetActor(1);
            controller.GetActor(1).SetResources(saved.Definition, 1, 0);
            Assert.That(controller.DebugStartBattle(true), Is.True);
            Assert.That(controller.Session.InitialSnapshot.Actors.Single(actor => actor.ActorId == 1).Hp, Is.EqualTo(saved.Hp));
            Assert.That(controller.Session.InitialSnapshot.Actors.Single(actor => actor.ActorId == 1).Ep, Is.EqualTo(saved.Ep));
            yield return Until(() => controller.IsBattleInputReady);
        }

        private static IEnumerator Until(Func<bool> predicate)
        {
            var deadline = Time.realtimeSinceStartup + 20;
            while (!predicate()) { if (Time.realtimeSinceStartup >= deadline) Assert.Fail("等待扩展消费链就绪超时"); yield return null; }
        }
    }

    public sealed class BattleDemoExtensionPlaybackHost : MonoBehaviour { }

    public sealed class BattleDemoRegisteredPlaybackTests
    {
        private sealed class ExternalCue : BattleEventPayload
        {
            public ExternalCue(ActorViewSnapshot after = null) : base(BattleEventKind.ActionStarted, after?.ActorId, after: after) { }
        }
        private sealed class IteratorStep : BattleDemoPlaybackStep
        {
            private readonly Func<IEnumerator> create;
            internal IteratorStep(Func<IEnumerator> factory) : base(0) { create = factory; }
            public override IEnumerator Play(BattleDemoPlaybackContext context) => create();
        }
        private sealed class FaultingIterator : IEnumerator, IDisposable
        {
            private bool yielded;
            internal int DisposeCount;
            internal bool Started;
            public object Current => null;
            public bool MoveNext()
            {
                Started = true;
                if (!yielded) { yielded = true; return true; }
                throw new InvalidOperationException("original step fault");
            }
            public void Reset() => throw new NotSupportedException();
            public void Dispose() { DisposeCount++; throw new InvalidOperationException("cleanup fault"); }
        }

        [UnityTest]
        public IEnumerator CancelDrainsNestedFinallyOnceAndOldGenerationCannotDrainTheNextRun()
        {
            var root = new GameObject("CancelledNestedIteratorTest");
            var entered = new bool[2];
            var parentDisposed = new int[2];
            var childDisposed = new int[2];
            IEnumerator Child(int run)
            {
                try { entered[run] = true; while (true) yield return null; }
                finally { childDisposed[run]++; }
            }
            IEnumerator Parent(int run)
            {
                try { yield return Child(run); }
                finally { parentDisposed[run]++; }
            }
            var runIndex = 0;
            var registry = BattleDemoPresentationRegistry.CreateDefault();
            registry.Register<ExternalCue>((context, payload) =>
            {
                var run = runIndex++;
                return new[] { new IteratorStep(() => Parent(run)) };
            });
            var playback = new BattleDemoPlayback(root.AddComponent<BattleDemoExtensionPlaybackHost>(), new Dictionary<int, BattleDemoActor>(),
                1, null, presentationRegistry: registry);
            BattlePlaybackStatus? first = null, second = null;
            try
            {
                playback.Play(1, Batch(new ExternalCue()), status => first = status);
                yield return Until(() => entered[0]);
                playback.Cancel();
                Assert.That(first, Is.EqualTo(BattlePlaybackStatus.Cancelled));
                Assert.That(parentDisposed[0], Is.EqualTo(1));
                Assert.That(childDisposed[0], Is.EqualTo(1));
                playback.Play(2, Batch(new ExternalCue()), status => second = status);
                yield return Until(() => entered[1]);
                playback.DeliverOldCallback(1);
                yield return null;
                Assert.That(second, Is.Null);
                Assert.That(parentDisposed[1], Is.Zero);
                Assert.That(childDisposed[1], Is.Zero);
                playback.Cancel(); playback.Cancel();
                Assert.That(second, Is.EqualTo(BattlePlaybackStatus.Cancelled));
                Assert.That(parentDisposed, Is.EqualTo(new[] { 1, 1 }));
                Assert.That(childDisposed, Is.EqualTo(new[] { 1, 1 }));
            }
            finally { playback.Cancel(); UnityEngine.Object.Destroy(root); }
        }

        [UnityTest]
        public IEnumerator WatchdogDrainsNestedFinallyBeforeTheTimeoutCallback()
        {
            var root = new GameObject("TimedOutNestedIteratorTest");
            var entered = false;
            var parentDisposed = 0;
            var childDisposed = 0;
            IEnumerator Child()
            {
                try { entered = true; while (true) yield return null; }
                finally { childDisposed++; }
            }
            IEnumerator Parent()
            {
                try { yield return Child(); }
                finally { parentDisposed++; }
            }
            var registry = BattleDemoPresentationRegistry.CreateDefault();
            registry.Register<ExternalCue>((context, payload) => new[] { new IteratorStep(Parent) });
            var playback = new BattleDemoPlayback(root.AddComponent<BattleDemoExtensionPlaybackHost>(), new Dictionary<int, BattleDemoActor>(),
                1, null, presentationRegistry: registry);
            BattlePlaybackStatus? status = null;
            try
            {
                playback.Play(1, Batch(new ExternalCue()), result =>
                {
                    Assert.That(parentDisposed, Is.EqualTo(1));
                    Assert.That(childDisposed, Is.EqualTo(1));
                    status = result;
                });
                yield return Until(() => entered);
                yield return Until(() => status.HasValue);
                Assert.That(status, Is.EqualTo(BattlePlaybackStatus.TimedOut));
                playback.Cancel();
                Assert.That(parentDisposed, Is.EqualTo(1));
                Assert.That(childDisposed, Is.EqualTo(1));
            }
            finally { playback.Cancel(); UnityEngine.Object.Destroy(root); }
        }

        [UnityTest]
        public IEnumerator FaultPreservesPrimaryDiagnosticWhenNestedCleanupAlsoThrows()
        {
            var root = new GameObject("FaultedNestedIteratorTest");
            var child = new FaultingIterator();
            var parentDisposed = 0;
            IEnumerator Parent()
            {
                try { yield return child; }
                finally { parentDisposed++; }
            }
            var registry = BattleDemoPresentationRegistry.CreateDefault();
            registry.Register<ExternalCue>((context, payload) => new[] { new IteratorStep(Parent) });
            var playback = new BattleDemoPlayback(root.AddComponent<BattleDemoExtensionPlaybackHost>(), new Dictionary<int, BattleDemoActor>(),
                1, null, presentationRegistry: registry);
            BattlePlaybackStatus? status = null;
            try
            {
                LogAssert.Expect(LogType.Warning, "[ATBattle] 迭代器清理失败: InvalidOperationException: cleanup fault");
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("表现失败，已恢复权威终态: InvalidOperationException: original step fault.*cleanup fault"));
                playback.Play(1, Batch(new ExternalCue()), result => status = result);
                yield return Until(() => status.HasValue);
                Assert.That(child.Started, Is.True);
                Assert.That(status, Is.EqualTo(BattlePlaybackStatus.Faulted));
                Assert.That(playback.LastDiagnostic, Does.StartWith("InvalidOperationException: original step fault"));
                Assert.That(playback.LastDiagnostic, Does.Contain("cleanup fault"));
                Assert.That(child.DisposeCount, Is.EqualTo(1));
                Assert.That(parentDisposed, Is.EqualTo(1));
                playback.Cancel();
                Assert.That(child.DisposeCount, Is.EqualTo(1));
            }
            finally { playback.Cancel(); UnityEngine.Object.Destroy(root); }
        }

        [UnityTest]
        public IEnumerator ExternalRegisteredStepRunsWithItsDeclaredBudget()
        {
            var root = new GameObject("RegisteredPlaybackTest");
            var executed = 0;
            var registry = BattleDemoPresentationRegistry.CreateDefault();
            registry.Register<ExternalCue>((context, payload) => new[] { new BattleDemoPlaybackStep(0.2, playback => executed++) });
            var playback = new BattleDemoPlayback(root.AddComponent<BattleDemoExtensionPlaybackHost>(), new Dictionary<int, BattleDemoActor>(),
                1, null, presentationRegistry: registry);
            BattlePlaybackStatus? status = null;
            try
            {
                playback.Play(1, Batch(new ExternalCue()), result => status = result);
                Assert.That(playback.CurrentNormalDurationSeconds, Is.EqualTo(0.2 + 2 * BattleDemoPlaybackPolicy.MaximumFrameStepSeconds).Within(0.000001));
                yield return Until(() => status.HasValue);
                Assert.That(executed, Is.EqualTo(1));
                Assert.That(status, Is.EqualTo(BattlePlaybackStatus.Completed));
            }
            finally { playback.Cancel(); UnityEngine.Object.Destroy(root); }
        }

        [UnityTest]
        public IEnumerator UnknownCueStillProjectsAuthoritativeAfterAndInvalidProjectionFaults()
        {
            var root = new GameObject("UnknownCueProjectionTest");
            var config = AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>("Assets/Load/Configs/Battle/ATBattleDemo.asset");
            var actor = new BattleDemoActor(1, config.ActorPrefabs[0], root.transform, null, config.MarkerMaterial);
            var definition = config.CaptureDefinition();
            var state = new BattleInitialSnapshot(definition, definition.Actors.Select(item => new ActorInitialState(item.ActorId,
                new BattlePoint(item.ActorId * 3, 0), item.ActorId == 1 ? 90 : item.MaxHp, item.MaxEp)));
            var runtime = BattleRuntime.Create(state, new OpenSpace());
            var after = runtime.ReadSnapshot().GetActor(1);
            actor.SetResources(after.Definition, after.Definition.MaxHp, after.Ep);
            var playback = new BattleDemoPlayback(root.AddComponent<BattleDemoExtensionPlaybackHost>(),
                new Dictionary<int, BattleDemoActor> { { 1, actor } }, 1, null);
            BattlePlaybackStatus? status = null;
            try
            {
                LogAssert.Expect(LogType.Warning, "[ATBattle] 跳过未注册的可选表现提示: ExternalCue");
                playback.Play(1, Batch(new ExternalCue(after)), result => status = result);
                yield return Until(() => status.HasValue);
                Assert.That(status, Is.EqualTo(BattlePlaybackStatus.Completed));
                Assert.That(actor.Hp, Is.EqualTo(90));
                Assert.That(actor.Point, Is.EqualTo(new Vector2((float)after.Position.X, (float)after.Position.Z)));
                status = null;
                LogAssert.Expect(LogType.Warning, "[ATBattle] 跳过未注册的可选表现提示: ExternalCue");
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("表现失败，已恢复权威终态"));
                playback.Play(2, Batch(new ExternalCue(runtime.ReadSnapshot().GetActor(2))), result => status = result);
                yield return Until(() => status.HasValue);
                Assert.That(status, Is.EqualTo(BattlePlaybackStatus.Faulted));
                Assert.That(playback.LastDiagnostic, Does.Contain("权威视图投影无效"));
            }
            finally { playback.Cancel(); UnityEngine.Object.Destroy(root); }
        }

        /// <summary>
        /// 构造表现测试事件批次；反射调用需显式提供第五个可选参数 combatFacts，传空值表示无附加战斗事实。
        /// </summary>
        private static BattleEventBatch Batch(BattleEventPayload payload)
        {
            var fact = (BattleEvent)Activator.CreateInstance(typeof(BattleEvent), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { 1L, payload }, null);
            return (BattleEventBatch)Activator.CreateInstance(
                typeof(BattleEventBatch), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { 1L, null, 0L, new[] { fact }, null }, null);
        }
        private static IEnumerator Until(Func<bool> predicate)
        {
            var deadline = Time.realtimeSinceStartup + 5;
            while (!predicate()) { if (Time.realtimeSinceStartup >= deadline) Assert.Fail("注册表现未完成"); yield return null; }
        }
        private sealed class OpenSpace : IBattleSpace
        {
            public long MapVersion => 1;
            public BattlePathResult FindPath(BattlePoint from, BattlePoint to, double radius) => new BattlePathResult(BattlePathStatus.Complete, new[] { from, to });
            public bool IsPointWalkable(BattlePoint point, double radius) => point.IsFinite;
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> path, double radius) => true;
            public bool HasLineOfSight(BattlePoint from, BattlePoint to) => true;
        }
    }
}
#endif
