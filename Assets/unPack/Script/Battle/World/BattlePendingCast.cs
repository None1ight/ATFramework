namespace ATFramework.Battle
{
    /// <summary>
    /// 保存已开始但尚未落地的延迟行动，只锁定能力定义和玩家输入。
    /// 目标快照与计算结果不保存在此处；落地时依据当前事务重新选择目标和计算效果。
    /// </summary>
    internal sealed class BattlePendingCast
    {
        /// <summary>
        /// 发起本次吟唱的行动 ID；CastComplete 条目以它辨认当前吟唱，取消后旧条目失效。
        /// </summary>
        internal long ActionId;
        /// <summary>
        /// 本次吟唱落地的绝对主刻度（轨道 A）；信号驱动蓄力时为起手时的主刻度。
        /// </summary>
        internal long ResolveAt;
        /// <summary>
        /// 轨道 B（信号驱动蓄力）等待的剩余生命周期信号次数；轨道 A 固定为空。
        /// </summary>
        internal long? RemainingCastSignals;
        /// <summary>
        /// 轨道 B 订阅的信号种类；轨道 A 为 None。
        /// </summary>
        internal BattleLifecycleSignalKind CastSignalKind;
        /// <summary>
        /// 本场冻结的能力定义；落地时重新展开其中效果，Fork 可共享该引用。
        /// </summary>
        internal BattleAbilityDefinition Ability;
        /// <summary>
        /// 输入锁定的单体目标 ID；落地时重查存活、关系、射程和视线，不保证仍能命中。
        /// </summary>
        internal int? TargetActorId;
        /// <summary>
        /// 输入锁定的地面中心，单位米；范围目标在落地时按该位置重新筛选。
        /// </summary>
        internal BattlePoint? GroundTarget;
        /// <summary>起手已预留的局部随机上下文；取消不退还主流，Fork 独立复制。</summary>
        internal BattleRandomContext Random;

        /// <summary>
        /// 复制吟唱容器，使候选事务可独立清空或替换它；能力定义及值类型输入保持共享或按值复制。
        /// </summary>
        internal BattlePendingCast Copy()
        {
            var copy = (BattlePendingCast)MemberwiseClone();
            copy.Random = Random?.Clone();
            return copy;
        }
    }
}
