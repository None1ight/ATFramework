using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 决策窗口在接收 Submit 后的提交语义，覆盖单人单动、持续多动/阵营自由选人与全员盲选批处理三类回合制。
    /// </summary>
    public enum BattleWindowCommitMode
    {
        /// <summary>模式 A：单人单动；Submit 立刻结算，行动结束后由策略关闭窗口并排程。</summary>
        ImmediateSingle,

        /// <summary>模式 B：持续多动或全阵营自由选人；Submit 立刻结算，可保持窗口开放直到显式 EndWindow。</summary>
        ImmediateContinuous,

        /// <summary>模式 C：全员同步盲选；Submit 仅校验并暂存意图，全员交齐后统一排序入轴执行。</summary>
        CollectBatch
    }

    /// <summary>
    /// 当前开放给外部玩家或 AI 的决策窗口快照；不可变，令牌每次开窗或刷新单调递增。
    /// </summary>
    public sealed class BattleDecisionWindow
    {
        /// <summary>本次决策窗口的唯一令牌，提交意图必须与该令牌精确匹配。</summary>
        public long DecisionToken
        {
            get;
        }

        /// <summary>本窗口的提交与关窗语义。</summary>
        public BattleWindowCommitMode CommitMode
        {
            get;
        }

        /// <summary>当前窗口内获准提交行动的角色 ID 列表；单人模式长度为 1。</summary>
        public IReadOnlyList<int> AllowedActorIds
        {
            get;
        }

        /// <summary>是否允许提交显式的 EndWindow 控制意图以主动结束当前窗口。</summary>
        public bool AllowEndWindow
        {
            get;
        }

        /// <summary>模式 C 下已提交暂存意图的角色 ID 列表；其他模式为空。</summary>
        public IReadOnlyList<int> SubmittedActorIds
        {
            get;
        }

        /// <summary>窗口附带的语义标签（如 "PlayerPhase"、"Round 2"），供 UI 显示。</summary>
        public string Label
        {
            get;
        }

        /// <summary>单人窗口下的唯一主决策角色 ID；多人窗口返回 null。</summary>
        public int? PrimaryActorId => AllowedActorIds.Count == 1 ? AllowedActorIds[0] : (int?)null;

        /// <summary>
        /// 构造不可变决策窗口；允许角色列表不能为空，集合输入在构造时冻结复制。
        /// </summary>
        public BattleDecisionWindow(
            long decisionToken,
            BattleWindowCommitMode commitMode,
            IEnumerable<int> allowedActorIds,
            bool allowEndWindow = false,
            IEnumerable<int> submittedActorIds = null,
            string label = ""
        )
        {
            if (decisionToken <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(decisionToken), "决策令牌必须为正");
            }

            var allowed = Frozen.Copy(allowedActorIds);
            if (allowed.Count == 0)
            {
                throw new ArgumentException("决策窗口至少允许一名角色", nameof(allowedActorIds));
            }

            DecisionToken = decisionToken;
            CommitMode = commitMode;
            AllowedActorIds = allowed;
            AllowEndWindow = allowEndWindow;
            SubmittedActorIds = Frozen.Copy(submittedActorIds);
            Label = label ?? "";
        }

        /// <summary>判断指定角色是否位于当前窗口的允许提交名单内。</summary>
        public bool AllowsActor(int actorId)
        {
            for (var index = 0; index < AllowedActorIds.Count; index++)
            {
                if (AllowedActorIds[index] == actorId)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>判断指定角色在 CollectBatch 窗口中是否已经锁定了本轮意图。</summary>
        public bool HasSubmitted(int actorId)
        {
            for (var index = 0; index < SubmittedActorIds.Count; index++)
            {
                if (SubmittedActorIds[index] == actorId)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
