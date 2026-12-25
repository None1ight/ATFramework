#if UNITY_EDITOR
using System;
using System.Collections;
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
    public sealed class CrDemoRegressionTests
    {
        private BattleDemoController demo;
        private BattleDemoConfiguration config;
        private BattleDemoConfiguration next;
        [UnitySetUp]
        public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return Until(() => (demo = UnityEngine.Object.FindAnyObjectByType<BattleDemoController>()) && demo.GameplayReady);
            demo.DebugSetPaused(false);
            config = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<BattleDemoConfiguration>("Assets/Load/Configs/Battle/ATBattleDemo.asset"));
            config.UseLubanContent = false;
            config.EntryDuration = 0.05f;
            demo.Configure(config, demo.ViewCamera);
            demo.AutomaticExploration = false;
        }
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (config) UnityEngine.Object.Destroy(config);
            if (next) UnityEngine.Object.Destroy(next);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReadyReconfigureRefreshesExplorationAndSourceMutationWaitsForReset()
        {
            config.WalkSpeed = 7;
            demo.Configure(config, demo.ViewCamera); demo.AutomaticExploration = false;
            var before = demo.GetActor(1).Point;
            demo.DebugMoveExploration(Vector2.right, false, 0.05f);
            Assert.That(Vector2.Distance(before, demo.GetActor(1).Point), Is.EqualTo(0.35f).Within(0.02f));
            config.WalkSpeed = 1;
            before = demo.GetActor(1).Point;
            demo.DebugMoveExploration(Vector2.right, false, 0.05f);
            Assert.That(Vector2.Distance(before, demo.GetActor(1).Point), Is.EqualTo(0.35f).Within(0.02f), "本开局使用独立调参副本");
            demo.DebugResetDemo(); demo.AutomaticExploration = false;
            before = demo.GetActor(1).Point;
            demo.DebugMoveExploration(Vector2.right, false, 0.05f);
            Assert.That(Vector2.Distance(before, demo.GetActor(1).Point), Is.EqualTo(0.05f).Within(0.02f));
            yield return null;
        }

        [UnityTest]
        public IEnumerator ActiveReconfigurePreservesThisEncounterAndAppliesAllRulesAtReset()
        {
            Assert.That(demo.DebugStartBattle(true), Is.True);
            yield return Until(() => demo.CanAcceptBattleInput);
            var definition = demo.Snapshot.Definition;
            next = UnityEngine.Object.Instantiate(config);
            next.FireballEp = 3; next.MovementAtPerMetre = 7; next.WalkSpeed = 1; next.PlaybackSpeed = 2;
            demo.Configure(next, demo.ViewCamera);
            Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Battle));
            Assert.That(demo.Snapshot.Definition, Is.SameAs(definition));
            Assert.That(demo.Snapshot.Definition.GetAbility(BattleAbilityIds.Fireball).EpCost, Is.EqualTo(12));
            demo.DebugResetDemo(); demo.AutomaticExploration = false;
            var before = demo.GetActor(1).Point;
            demo.DebugMoveExploration(Vector2.right, false, 0.05f);
            Assert.That(Vector2.Distance(before, demo.GetActor(1).Point), Is.EqualTo(0.05f).Within(0.02f));
            Assert.That(demo.DebugStartBattle(true), Is.True);
            Assert.That(demo.Snapshot.Definition.GetAbility(BattleAbilityIds.Fireball).EpCost, Is.EqualTo(3));
            Assert.That(demo.Snapshot.Definition.Rules.MovementAtPerMetre, Is.EqualTo(7));
        }

        [UnityTest]
        public IEnumerator BadReplacementDoesNotTerminateExistingExploration()
        {
            config.EntryDuration = float.PositiveInfinity;
            var error = Assert.Throws<ATFramework.Battle.BattlePreparationException>(() => demo.Configure(config, demo.ViewCamera));
            Assert.That(error.Message, Does.Contain(nameof(BattleDemoConfiguration.EntryDuration)));
            Assert.That(demo.GameplayReady, Is.True); Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Exploration));
            Assert.That(demo.DebugBeginFieldAttack(), Is.True);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ResetConfirmationFromExplorationDecisionAndPlaybackCanStartAnotherBattle()
        {
            foreach (var stage in new[] { "Exploration", "Decision", "Playback" })
            {
                if (stage != "Exploration")
                {
                    Assert.That(demo.DebugStartBattle(true), Is.True, demo.LastEntryFailure);
                    yield return Until(() => demo.CanAcceptBattleInput);
                    if (stage == "Playback")
                    {
                        Assert.That(demo.SelectMenu(BattleDemoSelection.Wait), Is.True);
                        Assert.That(demo.ConfirmSelection(), Is.True);
                        Assert.That(demo.Session.PendingBatch, Is.Not.Null);
                    }
                }
                // 复现 F5 分支产生的两个状态，再通过已绑定的 UI 按钮确认重开。
                // 不模拟系统按键，避免测试依赖焦点或改变用户输入设备。
                typeof(BattleDemoController).GetProperty(nameof(BattleDemoController.ResetConfirmation))
                    .SetValue(demo, true);
                Assert.That(demo.Session.SetPaused(demo.Session.BindingId, true), Is.True);
                demo.Panel.Refresh();
                Assert.That(demo.Paused && demo.Session.IsPaused, Is.True, stage);
                demo.Panel.RestartButton.onClick.Invoke();
                Assert.That(demo.ResetConfirmation || demo.Session.IsPaused, Is.False, stage);
                Assert.That(demo.Mode, Is.EqualTo(BattleDemoMode.Exploration));
                demo.AutomaticExploration = false;
                Assert.That(demo.DebugStartBattle(true), Is.True, demo.LastEntryFailure);
                yield return Until(() => demo.CanAcceptBattleInput);
                Assert.That(demo.Session.PendingBatch, Is.Null, "首批必须完成，不能停在 Playing：" + stage);
                Assert.That(demo.Session.Phase, Is.EqualTo(BattleSessionPhase.Active));
                demo.DebugResetDemo(); demo.AutomaticExploration = false;
            }
        }

        private static IEnumerator Until(Func<bool> predicate)
        {
            var deadline = Time.realtimeSinceStartup + 20;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(predicate(), Is.True, "Demo 回归等待超时");
        }
    }
}
#endif
