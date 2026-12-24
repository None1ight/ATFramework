using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 保存一场战斗的全部可变事实，由 BattleWorld 持有当前已接纳版本。
    /// Submit 和 Advance 在 Fork 产生的候选数据上执行，成功后由 World 整体替换当前引用；
    /// 定义、稳定组件及空间服务不属于这份数据。
    /// </summary>
    internal sealed class BattleWorldData
    {
        /// <summary>
        /// 角色状态的权威列表；初始化后按 ActorId 升序排列，供目标选择和死亡清理稳定遍历。
        /// </summary>
        internal readonly List<BattleActorState> Actors = new List<BattleActorState>();
        /// <summary>
        /// 当前数据版本的角色索引；值必须与 Actors 内对应元素为同一对象，组件每次按 ID 重新查找。
        /// </summary>
        internal readonly Dictionary<int, BattleActorState> ActorsById = new Dictionary<int, BattleActorState>();
        /// <summary>
        /// 尚未取出的广义有序时间轴条目；排程组件与策略追加，推进时按五元组排序并惰性丢弃已失效条目。
        /// </summary>
        internal readonly List<BattleTimelineEntry> Entries = new List<BattleTimelineEntry>();
        /// <summary>
        /// 排程策略私有的可变状态，随 Fork 深拷贝。
        /// </summary>
        internal IBattleScheduleState ScheduleState;
        /// <summary>
        /// 当前开放给外部的广义决策窗口；等待决策阶段非空，提交或关窗时更新。
        /// </summary>
        internal BattleDecisionWindow DecisionWindow;
        /// <summary>
        /// 模式 C（CollectBatch）暂存意图的自增序号。
        /// </summary>
        internal long BatchIntentSequence;
        /// <summary>
        /// 模式 C（CollectBatch）暂存但尚未执行的意图索引，随 Fork 深拷贝。
        /// </summary>
        internal readonly Dictionary<long, BattlePendingBatchIntent> PendingBatchIntents =
            new Dictionary<long, BattlePendingBatchIntent>();
        /// <summary>
        /// 战斗推进阶段；开战、决策、提交、胜负或故障处理修改，用于限制下一次核心调用。
        /// </summary>
        internal BattlePhase Phase;
        /// <summary>
        /// 当前逻辑 AT，单位为规则中的整数时间刻度；时间轴推进时更新，与表现秒数无关。
        /// </summary>
        internal long At;
        /// <summary>
        /// 状态步骤的修订号；提交、推进时 checked 递增，首次故障未达上限时递增，供预览关联事实版本。
        /// </summary>
        internal long Revision;
        /// <summary>
        /// 本场最后分配的行动 ID；接纳行动时递增，连接开始、吟唱完成及对应事实批次。
        /// </summary>
        internal long ActionId;
        /// <summary>
        /// 本场最后分配的事实批次 ID；Publish 时递增，空读取不会产生新批次。
        /// </summary>
        internal long BatchId;
        /// <summary>
        /// 本场最后分配的事件序号；构造事实时递增，保留同一批次内及跨批次的产生顺序。
        /// </summary>
        internal long EventSequence;
        /// <summary>
        /// 本场决策令牌的递增来源；每次开放决策递增，关闭决策只清空当前令牌而不回退序号。
        /// </summary>
        internal long DecisionSequence;
        /// <summary>
        /// 本场时间轴条目的递增创建序号；同 AT、同种类、同 ActorId 时用作最后排序键。
        /// </summary>
        internal long CreationSequence;
        /// <summary>
        /// 本场状态实例 ID 的递增来源；每次施加状态分配新 ID，移除后不复用旧实例身份。
        /// </summary>
        internal long StatusSequence;
        /// <summary>本场 Buff 实例单调序号；候选失败时随副本丢弃。</summary>
        internal long BuffSequence;
        /// <summary>本场反应绑定单调序号，与 Buff 身份分开分配。</summary>
        internal long BindingSequence;
        /// <summary>本场已接纳的战斗事实单调序号。</summary>
        internal long CombatFactSequence;
        /// <summary>最近接纳步骤的不可变事实集合，快照复用该只读结果。</summary>
        internal IReadOnlyList<BattleCombatFact> LastCombatFacts = System.Array.Empty<BattleCombatFact>();
        /// <summary>本数据版本独占的主随机流，Fork 时复制。</summary>
        internal BattleRandomStream Random;
        /// <summary>
        /// 当前获准提交行动的角色 ID；只在 AwaitDecision 有效，提交、结束或故障时清空。
        /// </summary>
        internal int? DecisionActorId;
        /// <summary>
        /// 当前决策的令牌，来自 DecisionSequence；旧输入即使角色相同也不能跨决策重复提交。
        /// </summary>
        internal long? DecisionToken;
        /// <summary>
        /// 结束时冻结的胜负与角色快照；由胜负组件生成，未结束时为空。
        /// </summary>
        internal BattleResult Result;
        /// <summary>
        /// 首次内部故障的诊断文本；ReportFault 写入，故障后不再继续提交或推进玩法事实。
        /// </summary>
        internal string Fault = "";
        /// <summary>
        /// 开战即满足结束条件时待交付的批次；首次 Advance 取走，Fork 只复制这个交付槽位。
        /// </summary>
        internal BattleEventBatch InitialBatch;
        /// <summary>
        /// Evaluate 首次故障后待会话取走的批次；TakeFaultStep 消费槽位，不再次推进时间轴。
        /// </summary>
        internal BattleEventBatch PendingFaultBatch;

        /// <summary>
        /// 创建候选事务数据，深复制角色、吟唱对象和状态实例，并重建指向复制角色的 ID 索引。
        /// 不可变定义、结果、事件批次和时间轴条目可共享；各列表、字典及待交付槽位独立，
        /// 因此候选事务的写入和槽位消费不会改动原数据。
        /// </summary>
        /// <returns>尚未被 World 接纳的独立可变数据；失败时可整份丢弃。</returns>
        internal BattleWorldData Fork()
        {
            var copy = new BattleWorldData
            {
                Phase = Phase,
                At = At,
                Revision = Revision,
                ActionId = ActionId,
                BatchId = BatchId,
                EventSequence = EventSequence,
                DecisionSequence = DecisionSequence,
                CreationSequence = CreationSequence,
                StatusSequence = StatusSequence,
                BuffSequence = BuffSequence,
                BindingSequence = BindingSequence,
                CombatFactSequence = CombatFactSequence,
                LastCombatFacts = LastCombatFacts,
                Random = Random?.Clone(),
                ScheduleState = ScheduleState?.Clone(),
                DecisionWindow = DecisionWindow,
                BatchIntentSequence = BatchIntentSequence,
                DecisionActorId = DecisionActorId,
                DecisionToken = DecisionToken,
                // 定义、结果及事实批次均为不可变对象；复制待交付槽位，消费槽位不会影响另一份数据。
                Result = Result,
                Fault = Fault,
                InitialBatch = InitialBatch,
                PendingFaultBatch = PendingFaultBatch
            };
            foreach (var actor in Actors)
            {
                var actorCopy = actor.Copy();
                copy.Actors.Add(actorCopy);
                // 索引必须引用列表里的同一份复制对象，不能独立复制第二份角色。
                copy.ActorsById.Add(actorCopy.Definition.ActorId, actorCopy);
            }

            copy.Entries.AddRange(Entries); // 时间轴条目不可变，列表本身独立。
            foreach (var pair in PendingBatchIntents)
            {
                copy.PendingBatchIntents.Add(pair.Key, pair.Value.Copy());
            }

            return copy;
        }
    }
}
