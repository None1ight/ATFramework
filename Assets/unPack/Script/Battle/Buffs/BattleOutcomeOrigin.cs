namespace ATFramework.Battle
{
    /// <summary>
    /// 随效果结果传递来源归属、因果链和执行期门禁，由效果计算器与反应结算器填写。
    /// 这些可变元数据只属于当前结果，结果落地后再复制到不可变战斗事实。
    /// </summary>
    internal sealed class BattleOutcomeOrigin
    {
        /// <summary>归属本结果的来源角色 ID；环境或无角色来源时为空。</summary>
        internal int? SourceActorId;

        /// <summary>产生本结果的规则持有者 ID；没有反应规则持有者时为空。</summary>
        internal int? RuleOwnerActorId;

        /// <summary>普通反应实际落地前仍须存活的持有者；死亡反应、DOT 和已施加 Buff 的附加效果为空。</summary>
        internal int? RequiredLivingOwnerActorId;

        /// <summary>计算本结果时使用的来源视图，供显式捕获来源或回读失败时使用。</summary>
        internal ActorViewSnapshot SourceView;

        /// <summary>贡献、Buff、能力或反应的来源身份，随结果保留归属。</summary>
        internal BattleSourceIdentity Source;

        /// <summary>本场装配或施加时分配的来源句柄，用于关联实例与释放来源。</summary>
        internal string SourceHandle;

        /// <summary>计算该结果使用的实际能力或反应规则 ID，独立于效果定位路径。</summary>
        internal string AbilityId;

        /// <summary>效果在能力、Buff 周期或反应链中的定位路径。</summary>
        internal string EffectPath;

        /// <summary>内容定义提供的来源说明，用于事实与预算诊断。</summary>
        internal string ContentOrigin;

        /// <summary>实际反应规则 ID；非规则结果为空，不用能力或效果路径冒充规则。</summary>
        internal string RuleId;

        /// <summary>产生本结果的本场反应绑定 ID，便于同名规则之间追溯。</summary>
        internal long? BindingId;

        /// <summary>已知的来源 Buff 实例 ID；永久贡献或未提供时为空。</summary>
        internal long? BuffInstanceId;

        /// <summary>产生本结果的成功准入因果路径；随结果传递，不关联其他根或旁支。</summary>
        internal BattleBudgetCausalPath CausalPath;

        /// <summary>本次结果是否已在效果计算阶段判定为暴击。</summary>
        internal bool Critical;

        /// <summary>结果落地后是否允许继续触发反应，默认允许。</summary>
        internal bool CanTrigger = true;

        /// <summary>本结果的反应深度，根效果默认从零开始。</summary>
        internal int Depth;

        /// <summary>直接触发本结果的父事实序号；根效果为空。</summary>
        internal long? ParentSequence;

        /// <summary>显式因果根标识；为空时由结算器根据工作根与事实序号分配。</summary>
        internal string RootId;
    }
}
