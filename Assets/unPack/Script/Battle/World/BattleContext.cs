using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 为一次同步核心调用提供绑定到指定 WorldData 版本的只读视角。
    /// 组件从此处读取冻结定义、空间查询和角色快照；角色事实未变化时可复用不可变快照，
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
        /// 本场绑定的无状态排程策略（默认为 AtSchedulePolicy）。
        /// </summary>
        internal IBattleSchedulePolicy SchedulePolicy => _world.SchedulePolicy;
        /// <summary>
        /// 当前数据版本的排程策略私有状态。
        /// </summary>
        internal IBattleScheduleState ScheduleState => _data.ScheduleState;
        /// <summary>
        /// 当前数据版本开放的广义决策窗口；非等待决策阶段为空。
        /// </summary>
        internal BattleDecisionWindow DecisionWindow => _data.DecisionWindow;

        /// <summary>读取指定角色当前候选内的来源贡献，只由属性与上下文结算使用。</summary>
        internal IReadOnlyList<BattleActorContribution> Contributions(int actorId)
        {
            return _data.ActorsById[actorId].Features.Contributions;
        }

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
        /// 按 ID 读取绑定版本的冻结角色视图，事实变化后才重新捕获状态列表。
        /// </summary>
        /// <param name="actorId">必须存在于本场索引中的角色 ID。</param>
        /// <remarks>变化时存在对象和列表复制成本；返回值始终是不可变视图。</remarks>
        internal ActorViewSnapshot Actor(int actorId)
        {
            return Get<BattleActorComponent>().View(_data.ActorsById[actorId]);
        }

        /// <summary>
        /// 尝试读取指定角色的冻结视图；不存在时不构造角色快照并返回 false。
        /// </summary>
        /// <param name="snapshot">成功时为当前事实的只读快照；失败时为 null。</param>
        /// <param name="actorId">待查角色 ID，允许不存在于当前战斗。</param>
        internal bool TryActor(int actorId, out ActorViewSnapshot snapshot)
        {
            var found = _data.ActorsById.TryGetValue(actorId, out var actor);
            snapshot = found ? Get<BattleActorComponent>().View(actor) : null;
            return found;
        }

        /// <summary>
        /// 直接核对本数据版本的广义排程条目有效性，不构造角色快照，也不向调用者暴露可写状态。
        /// 就绪、吟唱、旧状态周期、Buff 周期/到期、紧急插队、批量行动与信号各自走精确门禁。
        /// </summary>
        internal bool IsTimelineEntryValid(BattleTimelineEntry entry)
        {
            if (entry.Kind == BattleTimelineEntryKind.LifecycleSignal)
            {
                return true;
            }

            if (!_data.ActorsById.TryGetValue(entry.OwnerId, out var actor) || !actor.Alive)
            {
                return false;
            }

            if (entry.Kind == BattleTimelineEntryKind.Immediate)
            {
                return true;
            }

            if (entry.Kind == BattleTimelineEntryKind.BatchAction)
            {
                return entry.InstanceId.HasValue
                    && _data.PendingBatchIntents.TryGetValue(entry.InstanceId.Value, out var batch)
                    && batch.ActorId == entry.OwnerId;
            }

            if (entry.Kind == BattleTimelineEntryKind.ActorReady)
            {
                return actor.ReadyGeneration == entry.Generation && actor.ReadyAt == entry.Tick;
            }

            if (entry.Kind == BattleTimelineEntryKind.CastComplete)
            {
                return actor.Cast != null && actor.Cast.ActionId == entry.ActionId
                    && actor.Cast.ResolveAt == entry.Tick;
            }

            if (!entry.InstanceId.HasValue)
            {
                return false;
            }

            if (entry.Kind == BattleTimelineEntryKind.StatusTick)
            {
                foreach (var status in actor.Statuses)
                {
                    if (status.InstanceId == entry.InstanceId.Value)
                    {
                        return status.RemainingTicks > 0 && status.NextTickAt == entry.Tick;
                    }
                }

                return false;
            }

            foreach (var instance in actor.Features.Buffs)
            {
                if (instance.InstanceId != entry.InstanceId.Value)
                {
                    continue;
                }

                if (entry.Kind == BattleTimelineEntryKind.BuffTick)
                {
                    return instance.RemainingTicks > 0 && instance.NextTickAt == entry.Tick
                        && (!instance.ExpiresAt.HasValue || entry.Tick <= instance.ExpiresAt.Value);
                }

                return entry.Kind == BattleTimelineEntryKind.BuffExpire && instance.ExpiresAt == entry.Tick
                    && instance.ExpiryGeneration == entry.Generation;
            }

            return false;
        }

        /// <summary>返回当前数据版本中全部仍有效且已按五元组排序的时间轴条目。</summary>
        internal List<BattleTimelineEntry> ValidEntries()
        {
            var valid = new List<BattleTimelineEntry>();
            if (Phase != BattlePhase.Ended)
            {
                foreach (var entry in _data.Entries)
                {
                    if (IsTimelineEntryValid(entry))
                    {
                        valid.Add(entry);
                    }
                }
            }

            valid.Sort(BattleTimelineEntry.Compare);
            return valid;
        }

        /// <summary>
        /// 按权威 Actors 列表的 ActorId 顺序生成所有角色快照，包括已死亡角色。
        /// </summary>
        /// <returns>本次调用新建的列表；其中未变化的角色可共享不可变视图。</returns>
        /// <remarks>每次遍历全部角色核对事实；修改返回列表不改动核心状态。</remarks>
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
        /// 时间轴有效性直接读取绑定版本的排程身份，不复制角色或 Buff 视图。
        /// Actors 为全部角色创建视图，BattleViewSnapshot 构造器还会复制角色及时间轴列表。
        /// 本查询不清理失效条目，因此分配与遍历成本也受原始时间轴长度影响；界面刷新需控制读取频率。
        /// </remarks>
        internal BattleViewSnapshot Snapshot()
        {
            var entries = ValidEntries();
            var legacyTimeline = new List<BattleTimelineItem>(entries.Count);
            foreach (var entry in entries)
            {
                var legacy = entry.ToLegacyItem();
                if (legacy != null)
                {
                    legacyTimeline.Add(legacy);
                }
            }

            var turnOrder = SchedulePolicy.BuildTurnOrderPreview(new BattleScheduleReadContextAdapter(this));
            return new BattleViewSnapshot(
                Initial.Definition,
                Phase,
                At,
                Revision,
                DecisionActorId,
                DecisionToken,
                Actors(),
                legacyTimeline,
                _data.Result,
                _data.Fault,
                _data.ActionId,
                _data.BatchId,
                _data.EventSequence,
                _data.DecisionSequence,
                _data.CreationSequence,
                _data.LastCombatFacts,
                _data.Random.State,
                _data.Random.Increment,
                checked((long)_data.Random.WordsConsumed),
                checked((long)_data.Random.ReservedContexts),
                _data.DecisionWindow,
                entries,
                turnOrder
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
}
