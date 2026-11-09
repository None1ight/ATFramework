using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 保存一次行动规划的输入、选定能力和计算结果，供预览返回或同修订事务立即提交。
    /// 只携带 ActorId、冻结定义及快照化结果，不保存 Fork 中的可变角色引用。
    /// </summary>
    internal sealed class BattleActionPlan
    {
        /// <summary>
        /// 通过决策校验后确定的行动角色 ID；Commit 再从当前事务索引读取角色。
        /// </summary>
        internal int ActorId;
        /// <summary>
        /// 本次规划的冻结输入；包括决策令牌、目的地及目标，拒绝结果也保留它。
        /// </summary>
        internal BattleActionIntent Intent;
        /// <summary>
        /// 从本场冻结能力表选定的定义；未通过能力查找的拒绝计划可能为空。
        /// </summary>
        internal BattleAbilityDefinition Ability;
        /// <summary>
        /// 当前修订上的合法计算或首个拒绝原因；Commit 仅接收合法且修订／令牌仍匹配的计划。
        /// </summary>
        internal BattlePreview Preview;
        /// <summary>
        /// 规划阶段展开的受控效果；立即行动直接落地，延迟行动只用它展示预览，落地时重新计算。
        /// </summary>
        internal List<BattleEffectOutcome> Effects = new List<BattleEffectOutcome>();
    }
}
