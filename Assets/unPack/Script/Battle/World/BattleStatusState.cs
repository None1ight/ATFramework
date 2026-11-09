namespace ATFramework.Battle
{
    /// <summary>
    /// 保存施加到角色上的一个有限周期状态实例；相同状态定义也通过 InstanceId 区分。
    /// 状态组件负责剩余跳数和下次 AT，结果组件负责在目标死亡后要求移除。
    /// </summary>
    internal sealed class BattleStatusState
    {
        /// <summary>
        /// 本场唯一状态实例 ID，由 StatusSequence 分配；移除后旧周期条目无法再找到它。
        /// </summary>
        internal long InstanceId;
        /// <summary>
        /// 施加状态时的绝对 AT；创建后保持不变，供快照与周期处理器读取。
        /// </summary>
        internal long AppliedAt;
        /// <summary>
        /// 按施加 AT 加间隔乘跳数计算的绝对到期 AT；末跳仍先结算，再移除状态。
        /// </summary>
        internal long ExpiresAt;
        /// <summary>
        /// 下一跳的绝对 AT；每跳结束更新，剩余跳数为零时清空。
        /// </summary>
        internal long? NextTickAt;
        /// <summary>
        /// 本场冻结的状态定义，提供周期、跳数与效果；不同事务可共享该引用。
        /// </summary>
        internal BattleStatusDefinition Definition;
        /// <summary>
        /// 最初施加者 ID；周期效果仍以该角色为来源，来源死亡不会自动移除目标身上的状态。
        /// </summary>
        internal int SourceActorId;
        /// <summary>
        /// 承载本实例的目标 ID；应与持有此实例的角色一致，周期结果只允许作用于当前选定目标。
        /// </summary>
        internal int TargetActorId;
        /// <summary>
        /// 本实例施加时确认的层数；用于周期计算，当前实现不会把同定义实例合并叠层。
        /// </summary>
        internal int Stacks;
        /// <summary>
        /// 包含下一跳在内的剩余次数；先用当前值计算效果，再递减，归零后完成末跳并移除。
        /// </summary>
        internal int RemainingTicks;
        /// <summary>
        /// 施加本实例的能力 ID；后续周期与到期事实沿用，用于追溯来源。
        /// </summary>
        internal string AbilityId;

        /// <summary>
        /// 复制状态的进度容器；成员只有值类型、字符串和冻结定义，浅复制即可隔离可变字段。
        /// </summary>
        internal BattleStatusState Copy()
        {
            return (BattleStatusState)MemberwiseClone();
        }

        /// <summary>
        /// 冻结当前实例的身份、层数与周期进度，供查询、事件和效果处理器读取。
        /// 每次调用创建新快照，不向外暴露可变状态实例。
        /// </summary>
        internal BattleStatusSnapshot View()
        {
            return new BattleStatusSnapshot(
                InstanceId,
                Definition.StatusId,
                SourceActorId,
                TargetActorId,
                Stacks,
                AppliedAt,
                NextTickAt,
                ExpiresAt,
                RemainingTicks
            );
        }
    }
}
