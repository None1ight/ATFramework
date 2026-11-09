using System;
using System.Collections.Generic;
using ATFramework.Battle;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ATFramework.Unity.Battle.Demo
{
    // 序列化面板和既有测试继续使用同一外观；交互可变状态只属于 BattleTurnInteraction。
    public sealed partial class BattleDemoController
    {
        public BattleDemoInteractionState InteractionState => interaction?.InteractionState ?? BattleDemoInteractionState.FreePosition;
        public bool IsBattleInputReady => interaction?.IsBattleInputReady ?? false;
        public BattleDemoTurnDraft TurnDraft => interaction?.TurnDraft;
        public bool IsTurnDraftCurrent => interaction?.IsTurnDraftCurrent ?? false;
        public int PresentedMovementCount => playback?.PresentedMovementCount ?? 0;
        public int AnimatedMovementCount => playback?.AnimatedMovementCount ?? 0;
        public string SelectedAbilityId => interaction?.SelectedAbilityId ?? BattleAbilityIds.Attack;
        public string HighlightedAbilityId => interaction?.HighlightedAbilityId;
        public BattleAbilityDefinition SelectedAbility => interaction?.SelectedAbility;
        public IReadOnlyList<BattleAbilityDefinition> AvailableAbilities => interaction?.AvailableAbilities
            ?? Array.Empty<BattleAbilityDefinition>();
        public string SelectionLabel => interaction?.SelectionLabel ?? "自由走位 / 普攻";
        public string SelectionSummary => Mode == BattleDemoMode.Battle ? interaction?.SelectionSummary ?? message : message;
        public string HelpText => Mode
            != BattleDemoMode.Battle
            ? Mode
            == BattleDemoMode.Exploration
            ? (CanInvestigate()
            ? "E 调查石碑 · "
            : "")
            + "WASD 移动 · Shift 跑步 · J 先制攻击 · F1 调试 · F5 重置"
            : message
            : !CanAcceptBattleInput
            ? "行动播放中 · 等待下一角色回合"
            : InteractionState
            == BattleDemoInteractionState.MagicList
            ? "W/S 选择技能 · J/Enter 进入瞄准 · Esc/右键 返回走位"
            : InteractionState
            == BattleDemoInteractionState.GroundAim
            ? "WASD / 左键 移动圆心（角色不动）· J/Enter 施放 · Esc/右键 返回列表"
            : InteractionState
            == BattleDemoInteractionState.ActorAim
            ? "左键 / Tab 选择目标 · J/Enter 施放 · Esc/右键 返回列表"
            : "WASD 走位 · 左键/Tab 选敌 · J/Enter 普攻 · G 魔法 · Q 防御 · R 待机";

        private void InvalidateInputLatch()
        {
            interaction?.InvalidateInputLatch();
        }

        private void StopTrialAnimation()
        {
            interaction?.StopTrialAnimation();
        }

        private bool EnsureTurnDraft()
        {
            return interaction?.EnsureTurnDraft() ?? false;
        }

        private void MaintainTargetAndPreview()
        {
            interaction?.MaintainTargetAndPreview();
        }

        private void ReadBattleInput(Keyboard keys)
        {
            interaction?.ReadBattleInput(keys);
        }

        private void ClearDraft()
        {
            interaction?.ClearDraft();
        }

        public void NotifyUiInteraction()
        {
            interaction?.NotifyUiInteraction();
        }

        public bool CycleAttackTarget(int direction)
        {
            return interaction?.CycleAttackTarget(direction) ?? false;
        }

        public bool SelectMenu(BattleDemoSelection value)
        {
            return interaction?.SelectMenu(value) ?? false;
        }

        public bool OpenMagicList()
        {
            return interaction?.OpenMagicList() ?? false;
        }

        public bool CycleAbility(int direction)
        {
            return interaction?.CycleAbility(direction) ?? false;
        }

        public bool ChooseFireball()
        {
            return interaction?.ChooseFireball() ?? false;
        }

        public bool ChooseAbility(string abilityId)
        {
            return interaction?.ChooseAbility(abilityId) ?? false;
        }

        public bool ClickGround(BattlePoint point)
        {
            return interaction?.ClickGround(point) ?? false;
        }

        public bool SelectTarget(int actorId)
        {
            return interaction?.SelectTarget(actorId) ?? false;
        }

        public int PickTarget(Vector2 screenPoint)
        {
            return interaction?.PickTarget(screenPoint) ?? 0;
        }

        public void CancelSelection()
        {
            interaction?.CancelSelection();
        }

        public bool ExecuteCommand(BattleDemoSelection command)
        {
            return interaction?.ExecuteCommand(command) ?? false;
        }

        public bool ConfirmSelection()
        {
            return interaction?.ConfirmSelection() ?? false;
        }

        public bool MoveTacticalCursor(Vector2 input, float deltaTime)
        {
            return interaction?.MoveTacticalCursor(input, deltaTime) ?? false;
        }
    }
}
