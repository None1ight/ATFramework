#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using ATFramework.Application;
using ATFramework.Unity.Battle.Demo;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace ATFramework.Tests.BattleDemo
{
    /// <summary>保留正式场景的 LuBan 配置，通过现有技能按钮验证 Buff 投影和输入链路。</summary>
    public sealed class BattleDemoBuffSkillTests
    {
        private const float ReadyTimeoutSeconds = 15;
        /// <summary>每次加载正式场景后重新获取，避免跨测试保留旧绑定。</summary>
        private BattleDemoController controller;

        /// <summary>保留正式配表入场并等待前排行动权，不切换为硬编码夹具。</summary>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/BasePack/Scene/ATBattleDemo.unity", new LoadSceneParameters(LoadSceneMode.Single));
            yield return Until(() =>
                (controller = UnityEngine.Object.FindAnyObjectByType<BattleDemoController>()) &&
                controller.GameplayReady && controller.Panel && controller.Panel.IsBoundTo(controller));
            controller.DebugSetPaused(false);
            controller.AutomaticExploration = false;
            Assert.That(controller.DebugStartBattle(true), Is.True);
            yield return PlayerTurn(1);
        }

        /// <summary>经按钮施加战意，确认表现不重复结算，下一次回合显示临时重击。</summary>
        [UnityTest]
        public IEnumerator ActualLubanBattlecryAppliesAndUnlocksTemporarySkillButton()
        {
            Assert.That(controller.OpenMagicList(), Is.True);
            Assert.That(controller.Panel.AbilityButtonCount, Is.EqualTo(5));
            foreach (var abilityId in new[] { "demo.battlecry", "demo.guard", "demo.thorns", "demo.armorbreak", "demo.berserk" })
            {
                Assert.That(controller.Panel.GetAbilityButton(abilityId), Is.Not.Null, abilityId);
            }

            var before = controller.Snapshot.StateRevision;
            ClickAbility("demo.battlecry", "战意");
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(before), "瞄准预览不写入权威状态");
            Assert.That(controller.CanConfirm, Is.True);
            Assert.That(controller.ConfirmSelection(), Is.True);
            var applied = controller.Snapshot.GetActor(1);
            Assert.That(applied.Attributes.Attack, Is.EqualTo(39));
            Assert.That(applied.Buffs.Single().BuffId, Is.EqualTo("demo.battlecry"));
            Assert.That(applied.Abilities, Does.Contain("demo.empowered.strike"));
            var acceptedRevision = controller.Snapshot.StateRevision;
            yield return Until(() => controller.Session.Phase != BattleSessionPhase.Playing);
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(acceptedRevision), "动画不重复施加 Buff");
            Assert.That(controller.GetActor(1).Buffs.Single().BuffId, Is.EqualTo("demo.battlecry"));
            Assert.That(controller.Panel.GetComponentsInChildren<Text>(true)
                .Any(text => text.text.Contains("demo.battlecry")), Is.True, "HUD 显示实际 Buff");

            yield return PlayerTurn(1);
            Assert.That(controller.OpenMagicList(), Is.True);
            Assert.That(controller.Panel.AbilityButtonCount, Is.EqualTo(6));
            ClickAbility("demo.empowered.strike", "战意重击");
            Assert.That(controller.SelectedAbilityId, Is.EqualTo("demo.empowered.strike"));
        }

        /// <summary>法师按钮拒绝友军目标，对敌人降攻并只扣除一次 EP。</summary>
        [UnityTest]
        public IEnumerator ActualLubanMageDebuffButtonChangesEnemyAndKeepsFriendlyTargetInvalid()
        {
            Assert.That(controller.ExecuteCommand(BattleDemoSelection.Wait), Is.True);
            yield return PlayerTurn(2);
            Assert.That(controller.OpenMagicList(), Is.True);
            Assert.That(controller.Panel.AbilityButtonCount, Is.EqualTo(14));
            foreach (var abilityId in new[] { "demo.regeneration", "demo.weakness", "demo.slow", "demo.cleanse" })
            {
                Assert.That(controller.Panel.GetAbilityButton(abilityId), Is.Not.Null, abilityId);
            }

            var before = controller.Snapshot.StateRevision;
            ClickAbility("demo.weakness", "衰弱");
            Assert.That(controller.SelectTarget(1), Is.False);
            Assert.That(controller.SelectTarget(3), Is.True);
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(before));
            Assert.That(controller.CanConfirm, Is.True);
            Assert.That(controller.ConfirmSelection(), Is.True);
            var applied = controller.Snapshot.GetActor(3);
            Assert.That(applied.Attributes.Attack, Is.EqualTo(15));
            Assert.That(applied.Buffs.Select(buff => buff.BuffId), Does.Contain("demo.weakness"));
            Assert.That(controller.Snapshot.GetActor(2).Ep, Is.EqualTo(56));
            var acceptedRevision = controller.Snapshot.StateRevision;
            yield return Until(() => controller.Session.Phase != BattleSessionPhase.Playing);
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(acceptedRevision), "表现不再次扣 EP 或施加减益");
            Assert.That(controller.GetActor(3).Buffs.Select(buff => buff.BuffId), Does.Contain("demo.weakness"));
        }

        /// <summary>核对可操作按钮与显示文案，再通过实际监听进入角色瞄准。</summary>
        private void ClickAbility(string abilityId, string label)
        {
            var button = controller.Panel.GetAbilityButton(abilityId);
            Assert.That(button, Is.Not.Null, abilityId);
            Assert.That(button.interactable, Is.True, abilityId);
            Assert.That(button.GetComponentInChildren<Text>().text, Does.Contain(label));
            button.onClick.Invoke();
            Assert.That(controller.SelectedAbilityId, Is.EqualTo(abilityId));
            Assert.That(controller.InteractionState, Is.EqualTo(BattleDemoInteractionState.ActorAim));
        }

        /// <summary>实际操作狂暴和队友净化，核验负面代价解除且战意和临时重击仍保留。</summary>
        [UnityTest]
        public IEnumerator ActualLubanCleanseRemovesBerserkPenaltyAndKeepsAttackAndTemporarySkill()
        {
            Assert.That(controller.OpenMagicList(), Is.True);
            ClickAbility("demo.berserk", "狂暴");
            Assert.That(controller.ConfirmSelection(), Is.True);
            var berserk = controller.Snapshot.GetActor(1);
            Assert.That(berserk.Attributes.Attack, Is.EqualTo(39));
            Assert.That(berserk.Attributes.Defense, Is.EqualTo(4));
            Assert.That(berserk.Buffs.Select(buff => buff.BuffId),
                Is.EquivalentTo(new[] { "demo.battlecry", "demo.armorbreak" }));

            yield return PlayerTurn(2);
            Assert.That(controller.OpenMagicList(), Is.True);
            ClickAbility("demo.cleanse", "净化");
            Assert.That(controller.SelectTarget(3), Is.False);
            Assert.That(controller.SelectTarget(1), Is.True);
            Assert.That(controller.CanConfirm, Is.True);
            Assert.That(controller.ConfirmSelection(), Is.True);
            var cleansed = controller.Snapshot.GetActor(1);
            Assert.That(cleansed.Attributes.Defense, Is.EqualTo(8));
            Assert.That(cleansed.Attributes.Attack, Is.EqualTo(39));
            Assert.That(cleansed.Buffs.Select(buff => buff.BuffId), Is.EquivalentTo(new[] { "demo.battlecry" }));
            Assert.That(cleansed.Abilities, Does.Contain("demo.empowered.strike"));
            Assert.That(controller.Snapshot.GetActor(2).Ep, Is.EqualTo(57));
            var acceptedRevision = controller.Snapshot.StateRevision;
            yield return Until(() => controller.Session.Phase != BattleSessionPhase.Playing);
            Assert.That(controller.Snapshot.StateRevision, Is.EqualTo(acceptedRevision));
            Assert.That(controller.GetActor(1).Buffs.Select(buff => buff.BuffId),
                Is.EquivalentTo(new[] { "demo.battlecry" }));
        }

        /// <summary>通过正式自动推进和其他队员待机等待目标回合，到达后暂停自动决策便于断言。</summary>
        private IEnumerator PlayerTurn(int actorId)
        {
            controller.AutomaticEnemyTurns = true;
            controller.AutomaticPump = true;
            var deadline = Time.realtimeSinceStartup + ReadyTimeoutSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (controller.IsBattleInputReady)
                {
                    if (controller.Snapshot.DecisionActorId == actorId)
                    {
                        controller.AutomaticEnemyTurns = false;
                        controller.AutomaticPump = false;
                        yield break;
                    }

                    Assert.That(controller.ExecuteCommand(BattleDemoSelection.Wait), Is.True);
                }

                yield return null;
            }

            Assert.Fail("正式 Demo 未在超时前到达角色回合：" + actorId + "；" + controller.DebugExportDiagnostics());
        }

        /// <summary>按实际就绪条件等待，超时给出测试失败而非固定延时后继续。</summary>
        private static IEnumerator Until(Func<bool> predicate)
        {
            var deadline = Time.realtimeSinceStartup + ReadyTimeoutSeconds;
            while (!predicate() && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
            }

            Assert.That(predicate(), Is.True, "正式 Demo 未在超时前就绪");
        }
    }
}
#endif
