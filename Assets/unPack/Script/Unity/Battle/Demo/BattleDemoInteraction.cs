using System;
using System.Collections.Generic;
using ATFramework.Battle;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ATFramework.Unity.Battle.Demo
{
    /// <summary>
    /// 为序列化面板及程序化调用保留控制器的交互外观，统一转发到当前回合交互器。
    /// 可变选择、Draft 和输入锁存归 BattleTurnInteraction 所有；本分部随控制器创建与销毁，不另存状态。
    /// </summary>
    public sealed partial class BattleDemoController
    {
        /// <summary>
        /// 交互器当前的走位、技能列表、瞄准或提交阶段；准备前返回自由走位。
        /// </summary>
        public BattleDemoInteractionState InteractionState => interaction?.InteractionState ?? BattleDemoInteractionState.FreePosition;

        /// <summary>
        /// 当前玩家 Draft 有效、短输入锁到期且终结按键已松开重置时为真。
        /// </summary>
        public bool IsBattleInputReady => interaction?.IsBattleInputReady ?? false;

        /// <summary>
        /// 借用当前仍匹配会话、令牌、状态和地图修订的试走草稿；失效时为空。
        /// </summary>
        public BattleDemoTurnDraft TurnDraft => interaction?.TurnDraft;

        /// <summary>
        /// 当前试走草稿的所有版本与活动决策一致时为真。
        /// </summary>
        public bool IsTurnDraftCurrent => interaction?.IsTurnDraftCurrent ?? false;

        /// <summary>
        /// 播放端因精确试走凭证而认作已经显示的移动段数量，供诊断观察。
        /// </summary>
        public int PresentedMovementCount => playback?.PresentedMovementCount ?? 0;

        /// <summary>
        /// 播放端实际执行过移动动画的段数量，供诊断重复移动表现。
        /// </summary>
        public int AnimatedMovementCount => playback?.AnimatedMovementCount ?? 0;

        /// <summary>
        /// 当前已选定的能力编号；交互器尚未建立时返回普攻。
        /// </summary>
        public string SelectedAbilityId => interaction?.SelectedAbilityId ?? BattleAbilityIds.Attack;

        /// <summary>
        /// 技能列表中仅高亮、尚未确认进入瞄准的能力编号。
        /// </summary>
        public string HighlightedAbilityId => interaction?.HighlightedAbilityId;

        /// <summary>
        /// 从当前战斗定义读取的已选能力，准备或失效阶段可能为空。
        /// </summary>
        public BattleAbilityDefinition SelectedAbility => interaction?.SelectedAbility;

        /// <summary>
        /// 当前角色被授予的技能列表，排除普攻、防御和待机；准备前返回空列表。
        /// </summary>
        public IReadOnlyList<BattleAbilityDefinition> AvailableAbilities => interaction?.AvailableAbilities
            ?? Array.Empty<BattleAbilityDefinition>();

        /// <summary>
        /// 当前交互阶段的简短标题，供 HUD 展示。
        /// </summary>
        public string SelectionLabel => interaction?.SelectionLabel ?? "自由走位 / 普攻";

        /// <summary>
        /// 战斗中展示交互摘要；其他场景阶段展示最近流程提示。
        /// </summary>
        public string SelectionSummary => Mode == BattleDemoMode.Battle ? interaction?.SelectionSummary ?? message : message;

        /// <summary>
        /// 按场景、会话门禁和交互阶段生成操作提示，调查前还会检查距离与视线。
        /// </summary>
        public string HelpText
        {
            get
            {
                if (Mode != BattleDemoMode.Battle)
                {
                    if (Mode == BattleDemoMode.Exploration)
                    {
                        return TravelHint + (CanInvestigate() ? "E " + InvestigationTitle + " · " : "")
                            + "WASD 移动 · Shift 跑步 · J 先制攻击 · F1 调试 · F5 重置";
                    }
                    else
                    {
                        return message;
                    }
                }
                else if (!CanAcceptBattleInput)
                {
                    return "行动播放中 · 等待下一角色回合";
                }
                else if (InteractionState == BattleDemoInteractionState.MagicList)
                {
                    return "W/S 选择技能 · J/Enter 进入瞄准 · Esc/右键 返回走位";
                }
                else if (InteractionState == BattleDemoInteractionState.GroundAim)
                {
                    return "WASD / 左键 移动圆心（角色不动）· J/Enter 施放 · Esc/右键 返回列表";
                }
                else if (InteractionState == BattleDemoInteractionState.ActorAim)
                {
                    return "左键 / Tab 选择目标 · J/Enter 施放 · Esc/右键 返回列表";
                }
                else
                {
                    return "WASD 走位 · 左键/Tab 选敌 · J/Enter 普攻 · G 魔法 · Q 防御 · R 待机";
                }
            }
        }

        /// <summary>
        /// 转发阶段切换通知，使交互器要求终结按键先松开再接受下一次确认。
        /// </summary>
        private void InvalidateInputLatch()
        {
            interaction?.InvalidateInputLatch();
        }

        /// <summary>
        /// 请求当前有效 Draft 的角色停止试走动画，不写回核心坐标。
        /// </summary>
        private void StopTrialAnimation()
        {
            interaction?.StopTrialAnimation();
        }

        /// <summary>
        /// 请求交互器复用或建立本次玩家决策的试走草稿；当前阶段不允许输入时返回假。
        /// </summary>
        private bool EnsureTurnDraft()
        {
            return interaction?.EnsureTurnDraft() ?? false;
        }

        /// <summary>
        /// 让交互器维护候选目标和节流预演，不推进战斗 AT。
        /// </summary>
        private void MaintainTargetAndPreview()
        {
            interaction?.MaintainTargetAndPreview();
        }

        /// <summary>
        /// 将本帧键鼠输入交给交互器，由其处理 UI 同帧消费、按键锁存和终结优先级。
        /// </summary>
        private void ReadBattleInput(Keyboard keys)
        {
            interaction?.ReadBattleInput(keys);
        }

        /// <summary>
        /// 请求释放当前草稿的显示所有权；接纳提交后的旧草稿不会把角色拉回起点。
        /// </summary>
        private void ClearDraft()
        {
            interaction?.ClearDraft();
        }

        /// <summary>
        /// 标记本帧已由 UI 消费，防止同一次点击继续驱动场景输入。
        /// </summary>
        public void NotifyUiInteraction()
        {
            interaction?.NotifyUiInteraction();
        }

        /// <summary>
        /// 按方向在当前目标顺序中循环选择，返回是否选中；由交互器验证阶段与候选资格。
        /// </summary>
        public bool CycleAttackTarget(int direction)
        {
            return interaction?.CycleAttackTarget(direction) ?? false;
        }

        /// <summary>
        /// 程序化选择指令分类并更新预演，返回是否接纳；技能分类会打开列表。
        /// </summary>
        public bool SelectMenu(BattleDemoSelection value)
        {
            return interaction?.SelectMenu(value) ?? false;
        }

        /// <summary>
        /// 尝试从自由走位进入授予技能列表；无可用技能或阶段不符时返回假。
        /// </summary>
        public bool OpenMagicList()
        {
            return interaction?.OpenMagicList() ?? false;
        }

        /// <summary>
        /// 按方向循环高亮技能列表项，返回是否改变了有效高亮。
        /// </summary>
        public bool CycleAbility(int direction)
        {
            return interaction?.CycleAbility(direction) ?? false;
        }

        /// <summary>
        /// 通过稳定能力编号选择火球术，仍须满足列表阶段与角色授予目录。
        /// </summary>
        public bool ChooseFireball()
        {
            return interaction?.ChooseFireball() ?? false;
        }

        /// <summary>
        /// 请求将列表中的授予技能设为已选，并按目标规则进入地面或角色瞄准。
        /// </summary>
        public bool ChooseAbility(string abilityId)
        {
            return interaction?.ChooseAbility(abilityId) ?? false;
        }

        /// <summary>
        /// 将有限 X/Z 坐标交给地面瞄准入口，返回是否接纳；自由走位点击空地不会移动角色。
        /// </summary>
        public bool ClickGround(BattlePoint point)
        {
            return interaction?.ClickGround(point) ?? false;
        }

        /// <summary>
        /// 按角色编号请求选择候选目标，返回是否接纳；选中不保证射程或视线成立。
        /// </summary>
        public bool SelectTarget(int actorId)
        {
            return interaction?.SelectTarget(actorId) ?? false;
        }

        /// <summary>
        /// 按屏幕像素坐标拾取并循环重叠目标，返回所选 ActorId，无候选时为零。
        /// </summary>
        public int PickTarget(Vector2 screenPoint)
        {
            return interaction?.PickTarget(screenPoint) ?? 0;
        }

        /// <summary>
        /// 退回技能列表或自由走位并保留有效试走位置，撤销本帧连带确认。
        /// </summary>
        public void CancelSelection()
        {
            interaction?.CancelSelection();
        }

        /// <summary>
        /// 从自由走位直接尝试终结普攻、防御或待机；返回会话是否接纳提交。
        /// </summary>
        public bool ExecuteCommand(BattleDemoSelection command)
        {
            return interaction?.ExecuteCommand(command) ?? false;
        }

        /// <summary>
        /// 列表阶段确认高亮技能进入瞄准，其他可提交阶段尝试终结行动，返回是否接纳。
        /// </summary>
        public bool ConfirmSelection()
        {
            return interaction?.ConfirmSelection() ?? false;
        }

        /// <summary>
        /// 按输入向量和秒制步长推进试走或地面圆心，返回是否产生有效移动。
        /// </summary>
        public bool MoveTacticalCursor(Vector2 input, float deltaTime)
        {
            return interaction?.MoveTacticalCursor(input, deltaTime) ?? false;
        }
    }
}
