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
        /// 尚未取出的 AT 条目；排程组件追加，推进时排序并惰性丢弃已失效条目。
        /// </summary>
        internal readonly List<BattleTimelineItem> Timeline = new List<BattleTimelineItem>();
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

            copy.Timeline.AddRange(Timeline); // 时间轴条目不可变，列表本身独立。
            return copy;
        }
    }

    /// <summary>
    /// 某一数据版本中的角色可变事实，由角色、状态及时间轴组件通过当前执行上下文访问。
    /// 跨事务只传 ActorId 或 ActorViewSnapshot；Fork 必须复制本对象及其可变子对象。
    /// </summary>
    internal sealed class BattleActorState
    {
        /// <summary>
        /// 本场冻结的角色定义；初始化时绑定，Fork 共享，角色状态写入不修改它。
        /// </summary>
        internal ActorDefinition Definition;
        /// <summary>
        /// 角色中心在战斗 XZ 平面的坐标，单位米；移动接纳时写入。
        /// </summary>
        internal BattlePoint Position;
        /// <summary>
        /// 角色在 XZ 平面的朝向；移动和瞄准输入更新，零距离转向保留旧值。
        /// </summary>
        internal BattlePoint Facing;
        /// <summary>
        /// 当前生命值；伤害和治疗组件写入，归零后在整批结果末尾执行死亡清理。
        /// </summary>
        internal int Hp;
        /// <summary>
        /// 当前技能资源；行动提交时扣除，吟唱被死亡取消也不返还已扣资源。
        /// </summary>
        internal int Ep;
        /// <summary>
        /// 防御是否生效；效果可修改，角色下次开放决策或死亡时解除。
        /// </summary>
        internal bool Defending;
        /// <summary>
        /// 就绪排程的代数；重新排程和死亡时递增，使旧 ActorReady 条目无需删除即可失效。
        /// </summary>
        internal long ReadyGeneration;
        /// <summary>
        /// 下一次预计就绪的绝对 AT；开放决策或死亡时清空，须与条目的 AT 和代数同时匹配。
        /// </summary>
        internal long? ReadyAt;
        /// <summary>
        /// 当前待落地的吟唱；行动开始时建立，完成或死亡取消时清空，Fork 独立复制。
        /// </summary>
        internal BattlePendingCast Cast;
        /// <summary>
        /// 当前状态实例列表；状态组件增删和推进，死亡时移除全部实例，Fork 深复制每个元素。
        /// </summary>
        internal readonly List<BattleStatusState> Statuses = new List<BattleStatusState>();
        /// <summary>
        /// 生命是否仍大于零；时间轴有效性和结果应用据此跳过已死亡角色。
        /// </summary>
        internal bool Alive => Hp > 0;

        /// <summary>
        /// 复制当前角色和可变子对象，保留冻结定义引用及所有数值事实。
        /// 返回对象尚未加入索引；调用方须让 Actors 与 ActorsById 指向同一份复制角色。
        /// </summary>
        internal BattleActorState Copy()
        {
            var copy = new BattleActorState
            {
                Definition = Definition,
                Position = Position,
                Facing = Facing,
                Hp = Hp,
                Ep = Ep,
                Defending = Defending,
                ReadyGeneration = ReadyGeneration,
                ReadyAt = ReadyAt,
                Cast = Cast?.Copy()
            };
            foreach (var status in Statuses)
            {
                copy.Statuses.Add(status.Copy());
            }

            return copy;
        }
    }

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
        /// 本次吟唱落地的绝对 AT；创建时冻结，并与时间轴条目的 AT 共同校验身份。
        /// </summary>
        internal long ResolveAt;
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

        /// <summary>
        /// 复制吟唱容器，使候选事务可独立清空或替换它；能力定义及值类型输入保持共享或按值复制。
        /// </summary>
        internal BattlePendingCast Copy()
        {
            return (BattlePendingCast)MemberwiseClone();
        }
    }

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
