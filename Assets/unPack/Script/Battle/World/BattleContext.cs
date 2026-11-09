using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 为一次同步核心调用提供绑定到指定 WorldData 版本的只读视角。
    /// 组件从此处读取冻结定义、空间查询和角色快照；角色与集合查询会创建独立快照，
    /// 上下文自身不跨事务保存，也不向调用者暴露可写 Actor。
    /// </summary>
    internal class BattleReadContext
    {
        /// <summary>
        /// 所属战斗的稳定组装对象；用于访问冻结定义和无状态组件，不随本次数据分叉重建。
        /// </summary>
        private readonly BattleWorld _world;
        /// <summary>
        /// 本次调用绑定的数据版本；即使 World 之后接纳其他版本，此引用仍指向原版本。
        /// </summary>
        private readonly BattleWorldData _data;

        /// <summary>
        /// 绑定本次读取的数据版本及空间查询入口；调用方负责在当前同步流程内使用。
        /// </summary>
        /// <param name="queries">普通调用使用本场空间；AI 可传入受限查询装饰器。</param>
        /// <param name="world">本场稳定组装对象，提供冻结依赖和组件。</param>
        /// <param name="data">本次读取绑定的已接纳或候选数据版本。</param>
        internal BattleReadContext(BattleWorld world, BattleWorldData data, IBattleSpace queries)
        {
            _world = world;
            _data = data;
            Space = queries;
        }

        /// <summary>
        /// 本场开战时冻结的定义与初态，供规则读取及重试基准使用。
        /// </summary>
        internal BattleInitialSnapshot Initial => _world.Initial;
        /// <summary>
        /// 本场冻结规则；逻辑时间、移动代价和效果计算均读取同一份值。
        /// </summary>
        internal BattleRules Rules => Initial.Definition.Rules;
        /// <summary>
        /// 开战时冻结的效果处理器映射；组件只据此分发计算，不在运行中增删注册。
        /// </summary>
        internal BattleEffectRegistry Effects => _world.Effects;
        /// <summary>
        /// 当前调用使用的空间查询服务；只作为查询端口，不由上下文释放。
        /// </summary>
        internal IBattleSpace Space
        {
            get;
        }
        /// <summary>
        /// 绑定数据版本的推进阶段，用于行动和时间轴门禁。
        /// </summary>
        internal BattlePhase Phase => _data.Phase;
        /// <summary>
        /// 绑定版本的当前绝对 AT，不表示经过的表现秒数。
        /// </summary>
        internal long At => _data.At;
        /// <summary>
        /// 绑定版本的状态修订号，预览与提交检查以它关联事实。
        /// </summary>
        internal long Revision => _data.Revision;
        /// <summary>
        /// 当前决策角色 ID；非决策阶段通常为空。
        /// </summary>
        internal int? DecisionActorId => _data.DecisionActorId;
        /// <summary>
        /// 当前决策令牌；提交必须同时匹配角色和令牌。
        /// </summary>
        internal long? DecisionToken => _data.DecisionToken;

        /// <summary>
        /// 读取绑定版本中角色的就绪排程代数，用于识别旧 ActorReady 条目。
        /// </summary>
        /// <param name="actorId">必须存在于本场索引中的角色 ID。</param>
        internal long ReadyGeneration(int actorId)
        {
            return _data.ActorsById[actorId].ReadyGeneration;
        }

        /// <summary>
        /// 读取本场预先注册的领域组件；组件实例在事务之间复用，可变事实仍须通过本次上下文访问。
        /// </summary>
        internal T Get<T>()
            where T : class, IBattleWorldComponent
        {
            return _world.Get<T>();
        }

        /// <summary>
        /// 按 ID 将绑定版本的角色转换成新快照，连同其当前状态列表一起冻结。
        /// </summary>
        /// <param name="actorId">必须存在于本场索引中的角色 ID。</param>
        /// <remarks>此查询有对象和列表复制成本，适合调用内读取，不是可写角色句柄。</remarks>
        internal ActorViewSnapshot Actor(int actorId)
        {
            return Get<BattleActorComponent>().View(_data.ActorsById[actorId]);
        }

        /// <summary>
        /// 尝试创建指定角色的快照；不存在时不构造角色快照并返回 false。
        /// </summary>
        /// <param name="snapshot">成功时为新建只读快照；失败时为 null。</param>
        /// <param name="actorId">待查角色 ID，允许不存在于当前战斗。</param>
        internal bool TryActor(int actorId, out ActorViewSnapshot snapshot)
        {
            var found = _data.ActorsById.TryGetValue(actorId, out var actor);
            snapshot = found ? Get<BattleActorComponent>().View(actor) : null;
            return found;
        }

        /// <summary>
        /// 按权威 Actors 列表的 ActorId 顺序生成所有角色快照，包括已死亡角色。
        /// </summary>
        /// <returns>本次调用新建的列表和角色快照；修改列表不改动核心状态。</returns>
        /// <remarks>每次都会遍历全部角色并复制各角色的状态列表，不提供缓存。</remarks>
        internal List<ActorViewSnapshot> Actors()
        {
            var result = new List<ActorViewSnapshot>(_data.Actors.Count);
            foreach (var actor in _data.Actors)
            {
                result.Add(Get<BattleActorComponent>().View(actor));
            }

            return result;
        }

        /// <summary>
        /// 冻结当前完整战斗视图，并过滤失效时间轴条目后按核心规则排序。
        /// 已结束战斗不对外暴露后续时间轴；过滤只影响视图，不清理绑定数据中的原列表。
        /// </summary>
        /// <remarks>
        /// 每条原始时间轴项的有效性检查会经 IsValid、TryActor、View 创建角色和状态视图；
        /// 随后的 Actors 又为全部角色创建视图，BattleViewSnapshot 构造器还会复制角色及时间轴列表。
        /// 本查询不清理失效条目，因此分配与遍历成本也受原始时间轴长度影响；界面刷新需控制读取频率。
        /// </remarks>
        internal BattleViewSnapshot Snapshot()
        {
            var timeline = new List<BattleTimelineItem>();
            if (Phase != BattlePhase.Ended)
            {
                foreach (var entry in _data.Timeline)
                {
                    if (Get<BattleTimelineComponent>().IsValid(this, entry))
                    {
                        timeline.Add(entry);
                    }
                }
            }

            timeline.Sort(BattleTimelineComponent.CompareEntries);
            return new BattleViewSnapshot(
                Initial.Definition,
                Phase,
                At,
                Revision,
                DecisionActorId,
                DecisionToken,
                Actors(),
                timeline,
                _data.Result,
                _data.Fault,
                _data.ActionId,
                _data.BatchId,
                _data.EventSequence,
                _data.DecisionSequence,
                _data.CreationSequence
            );
        }

        /// <summary>
        /// 以当前完整快照包装本步事实批次；此操作不推进逻辑时间，也不分配新的批次 ID。
        /// </summary>
        /// <param name="batch">本次已生成的事实；纯查询或没有新事实时可为空。</param>
        internal BattleStep Step(BattleEventBatch batch = null)
        {
            return new BattleStep(Snapshot(), batch);
        }
    }

    /// <summary>
    /// 在当前执行栈内向领域组件开放候选数据的写权限，并集中分配事件与批次序号。
    /// Submit／Advance 通常绑定 Fork 数据；初始化和故障处理也可绑定当前数据。
    /// 组件不得保存上下文，外部效果处理器仅取得快照构成的 BattleEffectContext。
    /// </summary>
    internal sealed class BattleExecutionContext : BattleReadContext
    {
        /// <summary>
        /// 为当前事务绑定可变数据和查询端口；构造本身不复制数据，也不决定事务何时被接纳。
        /// </summary>
        internal BattleExecutionContext(
            BattleWorld world,
            BattleWorldData data,
            IBattleSpace queries
        ) : base(
            world,
            data,
            queries
        )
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
        /// 为已确定的事实载荷分配本场连续事件序号并构造事件。
        /// 序号以 checked 递增，溢出异常由外层事务边界处理。
        /// </summary>
        internal BattleEvent Event(BattleEventPayload payload)
        {
            Data.EventSequence = checked(Data.EventSequence + 1);
            return new BattleEvent(Data.EventSequence, payload);
        }

        /// <summary>
        /// 为当前 AT 的事实列表分配批次 ID，并冻结列表形成可交付批次。
        /// 此方法只构造批次，不调用表现层；数据是否接纳仍由 World 决定。
        /// </summary>
        /// <param name="actionId">行动相关批次的 ID；就绪、周期、初始化或故障批次可为空。</param>
        /// <param name="events">已按产生顺序收集的事实；批次构造会冻结此列表。</param>
        internal BattleEventBatch Publish(long? actionId, List<BattleEvent> events)
        {
            Data.BatchId = checked(Data.BatchId + 1);
            return new BattleEventBatch(Data.BatchId, actionId, At, events);
        }
    }
}
