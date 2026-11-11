using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 在当前执行栈内向领域组件开放候选数据的写权限，并集中分配事件与批次序号。
    /// Submit／Advance 通常绑定 Fork 数据；初始化和故障处理也可绑定当前数据。
    /// 组件不得保存上下文，外部效果处理器仅取得快照构成的 BattleEffectContext。
    /// </summary>
    internal sealed class BattleExecutionContext : BattleReadContext
    {
        /// <summary>本次根行动的局部随机流，延迟落地恢复起手时保存的副本。</summary>
        internal BattleRandomContext Random;
        /// <summary>候选内共享的有界工作与因果事实计数器，不写回权威 World。</summary>
        internal BattleWorkBudget Work;

        /// <summary>
        /// 为当前事务绑定可变数据和查询端口；构造本身不复制数据，也不决定事务何时被接纳。
        /// </summary>
        internal BattleExecutionContext(BattleWorld world, BattleWorldData data, IBattleSpace queries) : base(world, data, queries)
        {
            Data = data;
        }

        /// <summary>
        /// 本次操作的可写事实容器；仅所属事务存活期间有效，不得让字段或回调长期持有。
        /// </summary>
        internal BattleWorldData Data
        {
            get;
        }

        /// <summary>
        /// 为已确定的事实载荷分配本场连续事件序号，复制可选效果来源并构造只读事件。
        /// 序号以 checked 递增，溢出异常由外层事务边界处理。
        /// </summary>
        internal BattleEvent Event(BattleEventPayload payload, BattleOutcomeOrigin origin = null)
        {
            Data.EventSequence = checked(Data.EventSequence + 1);
            return new BattleEvent(Data.EventSequence, payload, origin == null ? null : new BattleEffectOrigin(origin));
        }

        /// <summary>
        /// 为当前 AT 的事实列表分配批次 ID，并冻结列表形成可交付批次。
        /// 此方法只构造批次，不调用表现层；数据是否接纳仍由 World 决定。
        /// </summary>
        /// <param name = "actionId">行动相关批次的 ID；就绪、周期、初始化或故障批次可为空。</param>
        /// <param name = "events">已按产生顺序收集的事实；批次构造会冻结此列表。</param>
        internal BattleEventBatch Publish(long? actionId, List<BattleEvent> events)
        {
            Data.BatchId = checked(Data.BatchId + 1);
            return new BattleEventBatch(Data.BatchId, actionId, At, events, Data.LastCombatFacts);
        }
    }
}
