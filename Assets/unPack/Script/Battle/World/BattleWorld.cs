using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 标记可注册到单场 World 的领域组件；组件实例跨事务复用，只通过当前上下文读写数据。
    /// 接口不提供全局 World，也不授权组件保留角色、候选集合或执行上下文。
    /// </summary>
    internal interface IBattleWorldComponent
    {
    }

    /// <summary>
    /// 组装并持有一场战斗的稳定依赖、领域组件和当前已接纳数据，形成同步事务边界。
    /// 提交与推进先 Fork 数据，完整构造结果后才接纳；失败候选被丢弃，再在原数据上记录故障。
    /// 领域组件不随 Fork 重建，因此每次调用都必须使用传入上下文中的角色和集合。
    /// </summary>
    internal sealed class BattleWorld
    {
        /// <summary>
        /// 按具体组件类型登记的本场组件；仅构造时注册，之后供所有数据版本共用。
        /// </summary>
        private readonly Dictionary<Type, IBattleWorldComponent> _components = new Dictionary<Type, IBattleWorldComponent>();
        /// <summary>
        /// 当前已接纳的战斗事实；成功事务整体替换此引用，普通拒绝保留原引用。
        /// </summary>
        private BattleWorldData _data;
        /// <summary>
        /// 本场冻结的初始定义与初态；运行中的可变事实另外存放于 _data。
        /// </summary>
        internal BattleInitialSnapshot Initial
        {
            get;
        }
        /// <summary>
        /// 由创建者提供的默认空间查询服务；World 保留引用，但不负责释放外部资源。
        /// </summary>
        internal IBattleSpace Space
        {
            get;
        }
        /// <summary>
        /// 开战时冻结的效果处理器映射；运行中的预览与落地使用相同注册表。
        /// </summary>
        internal BattleEffectRegistry Effects
        {
            get;
        }

        /// <summary>
        /// 绑定已校验的冻结依赖，建立空的可推进数据和固定组件集合。
        /// 角色事实及初始排程随后由 Create 通过同一执行上下文完成。
        /// </summary>
        private BattleWorld(BattleInitialSnapshot initial, IBattleSpace space, BattleEffectRegistry effects)
        {
            Initial = initial;
            Space = space;
            Effects = effects;
            _data = new BattleWorldData
            {
                At = initial.At,
                Phase = BattlePhase.CanAdvance
            };
            // 仅在组装阶段注册；构造完成后没有增删组件的入口，也不在 fork 时重建组件。
            Register(new BattleActorComponent());
            Register(new BattleTargetingComponent());
            Register(new BattleActionComponent());
            Register(new BattleTimelineComponent());
            Register(new BattleEffectComponent());
            Register(new BattleStatusComponent());
            Register(new BattleResolutionComponent());
        }

        /// <summary>
        /// 在组装阶段按具体类型登记唯一组件；重复类型由字典拒绝，事务中不再修改注册集合。
        /// </summary>
        private void Register<T>(T component)
            where T : class, IBattleWorldComponent
        {
            _components.Add(typeof(T), component);
        }

        /// <summary>
        /// 按注册类型返回本场稳定组件；调用者仍须传入当前数据版本的上下文。
        /// </summary>
        internal T Get<T>()
            where T : class, IBattleWorldComponent
        {
            return (T)_components[typeof(T)];
        }

        /// <summary>
        /// 建立绑定当前已接纳数据的轻量读取上下文；此处不复制角色，也不创建完整战斗快照。
        /// </summary>
        internal BattleReadContext Read()
        {
            return new BattleReadContext(this, _data, Space);
        }

        /// <summary>
        /// 冻结效果注册表并校验定义与初态，然后建立角色、检查初始站位和双方存活情况。
        /// 尚未结束时为存活角色排程：先制领队立即就绪，其余优先使用明确 ReadyAt，
        /// 没有指定值的角色使用初始基础 AT 按速度折算。准备成功前不会向外暴露 World。
        /// </summary>
        /// <param name="effects">可为空；创建后的本场只使用冻结注册表。</param>
        /// <exception cref="BattlePreparationException">初态、站位或初始化排程不合法；内部准备异常也包装为此类型。</exception>
        /// <param name="initial">包含完整角色初态及冻结定义的开战快照。</param>
        /// <param name="space">本场默认空间查询服务，由创建者管理生命周期。</param>
        internal static BattleWorld Create(
            BattleInitialSnapshot initial,
            IBattleSpace space,
            BattleEffectRegistry effects
        )
        {
            effects = (effects ?? new BattleEffectRegistry()).Freeze();
            ValidateInitial(initial, space, effects);

            var world = new BattleWorld(initial, space, effects);
            try
            {
                var context = new BattleExecutionContext(world, world._data, space);
                world.Get<BattleActorComponent>().Initialize(context);

                // 开战双方存活检查先于初始排程；直接结束的批次留到首次 Advance 交付。
                var events = new List<BattleEvent>();
                if (world.Get<BattleResolutionComponent>().CheckVictory(context, events))
                {
                    context.Data.Revision = 1;
                    context.Data.InitialBatch = context.Publish(null, events);
                    return world;
                }

                foreach (var source in initial.Actors)
                {
                    var actor = context.Actor(source.ActorId);
                    if (!actor.IsAlive)
                    {
                        continue;
                    }

                    // 先制领队优先；其余角色先采用显式绝对 AT，再按冻结规则折算基础就绪代价。
                    long readyAt;
                    if (initial.Opening == BattleOpening.Preemptive && source.ActorId == initial.LeaderActorId)
                    {
                        readyAt = initial.At;
                    }
                    else if (source.ReadyAt.HasValue)
                    {
                        readyAt = source.ReadyAt.Value;
                    }
                    else
                    {
                        var initialReadyCostAt = BattleMath.SpeedAdjusted(
                            context.Rules.InitialReadyBase,
                            actor.Definition.Speed
                        );
                        readyAt = checked(initial.At + initialReadyCostAt);
                    }

                    world.Get<BattleTimelineComponent>().ScheduleReady(context, actor.ActorId, readyAt, null);
                }

                return world;
            }
            catch (BattlePreparationException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new BattlePreparationException("开战准备失败: " + exception.GetType().Name + ": " + exception.Message);
            }
        }

        /// <summary>
        /// 检查开战依赖、逻辑时间、定义与角色初态的一一对应关系，以及资源和朝向区间。
        /// 先制开局还要求领队属于玩家；空间可走性与角色重叠由初始化组件继续检查。
        /// </summary>
        /// <exception cref="BattlePreparationException">任一依赖或初始字段不满足开战约束。</exception>
        private static void ValidateInitial(
            BattleInitialSnapshot initial,
            IBattleSpace space,
            BattleEffectRegistry effects
        )
        {
            if (initial == null || initial.Definition == null || space == null)
            {
                throw new BattlePreparationException("缺少初始快照、定义或空间服务");
            }

            if (initial.At < 0 || !Enum.IsDefined(typeof(BattleOpening), initial.Opening))
            {
                throw new BattlePreparationException("非法开局时间或方式");
            }

            BattleDefinitionValidator.Validate(initial.Definition, effects);
            var ids = new HashSet<int>();
            foreach (var actor in initial.Definition.Actors)
            {
                ids.Add(actor.ActorId);
            }

            var initialIds = new HashSet<int>();
            foreach (var actor in initial.Actors)
            {
                if (actor == null
                    || !ids.Contains(actor.ActorId)
                    || !initialIds.Add(actor.ActorId)
                    || !actor.Position.IsFinite
                    || !actor.Facing.IsFinite
                    || actor.Facing.DistanceTo(default) == 0
                    || (actor.ReadyAt.HasValue
                    && actor.ReadyAt.Value < initial.At))
                {
                    throw new BattlePreparationException("非法或重复角色初态");
                }

                ActorDefinition definition = null;
                foreach (var candidate in initial.Definition.Actors)
                {
                    if (candidate.ActorId == actor.ActorId)
                    {
                        definition = candidate;
                        break;
                    }
                }

                if (actor.Hp < 0 || actor.Hp > definition.MaxHp || actor.Ep < 0 || actor.Ep > definition.MaxEp)
                {
                    throw new BattlePreparationException("角色资源超出定义区间: " + actor.ActorId);
                }
            }

            if (initialIds.Count != ids.Count)
            {
                throw new BattlePreparationException("角色初态与定义不完整匹配");
            }

            if (!ids.Contains(initial.LeaderActorId))
            {
                throw new BattlePreparationException("领队不存在");
            }

            if (initial.Opening == BattleOpening.Preemptive)
            {
                foreach (var actor in initial.Definition.Actors)
                {
                    if (actor.ActorId == initial.LeaderActorId && actor.Team != BattleTeam.Player)
                    {
                        throw new BattlePreparationException("先制领队必须属于玩家");
                    }
                }
            }
        }

        /// <summary>
        /// 在当前已接纳数据上运行只读规划，普通拒绝仅返回预览，不消耗当前决策。
        /// 规划抛出异常时记录故障，并把新故障批次放入待取槽位，由会话另行交付。
        /// </summary>
        internal BattlePreview Evaluate(BattleActionIntent intent)
        {
            try
            {
                return EvaluateForPlanning(intent, Space);
            }
            catch (Exception exception)
            {
                _data.PendingFaultBatch = ReportFault("预览内部错误", exception);
                return new BattlePreview(BattleRejectCode.BattleFaulted, _data.Revision, diagnostic: _data.Fault);
            }
        }

        /// <summary>
        /// 用指定空间端口运行同一行动规划器，返回合法预览或拒绝码。
        /// 此入口不捕获计算异常，供 AI 候选搜索在自身边界统一报告故障。
        /// </summary>
        /// <param name="queries">本次规划使用的查询服务，不替换 World 的默认空间依赖。</param>
        /// <param name="intent">基于当前决策构造的候选输入。</param>
        internal BattlePreview EvaluateForPlanning(BattleActionIntent intent, IBattleSpace queries)
        {
            return Get<BattleActionComponent>().BuildPlan(new BattleReadContext(this, _data, queries), intent).Preview;
        }

        /// <summary>
        /// Fork 当前数据，在候选事务中重新规划并提交行动，返回带候选最终快照的提交结果。
        /// 普通拒绝直接丢弃副本并返回原状态；任何计算、写入或结果构造异常都不接纳候选，
        /// 而是在原状态上进入故障并构造失败结果。
        /// </summary>
        /// <remarks>调用不接受旧预览对象，提交时总会依据当前决策和空间重新计算。</remarks>
        internal SubmitResult Submit(BattleActionIntent intent, IBattleSpace queries)
        {
            try
            {
                // 规划可能调用外部空间／效果服务，后续写入与事件构造都留在独立候选中。
                var staged = _data.Fork();
                var context = new BattleExecutionContext(this, staged, queries);
                var plan = Get<BattleActionComponent>().BuildPlan(context, intent);
                if (!plan.Preview.IsValid)
                {
                    return new SubmitResult(false, plan.Preview.RejectCode, plan.Preview, Read().Step());
                }

                var result = Get<BattleActionComponent>().Commit(context, plan);

                // 完成状态、序号和事实构造后才整体接纳；任何异常都丢弃整个候选数据。
                _data = staged;
                return result;
            }
            catch (Exception exception)
            {
                var batch = ReportFault("提交内部错误", exception);
                return new SubmitResult(
                    false,
                    BattleRejectCode.BattleFaulted,
                    new BattlePreview(BattleRejectCode.BattleFaulted, _data.Revision, diagnostic: _data.Fault),
                    Read().Step(batch)
                );
            }
        }

        /// <summary>
        /// 先取走尚未交付的开战结束批次；否则只在 CanAdvance 阶段推进一个有效时间轴条目。
        /// 正常推进在副本上修改 AT、角色、状态和序号，构造步骤后才接纳；异常转为原状态的故障。
        /// 等待决策、已结束或已故障时仅返回当前快照，不创建新的事实批次。
        /// </summary>
        internal BattleStep Advance()
        {
            if (_data.InitialBatch != null)
            {
                var batch = _data.InitialBatch;
                _data.InitialBatch = null;
                return Read().Step(batch);
            }

            if (_data.Phase != BattlePhase.CanAdvance)
            {
                return Read().Step();
            }

            try
            {
                var staged = _data.Fork();
                var result = Get<BattleTimelineComponent>().Advance(new BattleExecutionContext(this, staged, Space));
                _data = staged;
                return result;
            }
            catch (Exception exception)
            {
                return Read().Step(ReportFault("推进内部错误", exception));
            }
        }

        /// <summary>
        /// 消费预览故障的待交付槽位，并以当前状态包装已有批次，不分配新序号或推进 AT。
        /// </summary>
        /// <returns>可交付一次的故障步骤；槽位为空时为 null。</returns>
        internal BattleStep TakeFaultStep()
        {
            if (_data.PendingFaultBatch == null)
            {
                return null;
            }

            var batch = _data.PendingFaultBatch;
            _data.PendingFaultBatch = null;
            return Read().Step(batch);
        }

        /// <summary>
        /// 在当前已接纳数据上记录第一次故障，撤销当前决策并尽可能递增修订号。
        /// 事件与批次序号尚有空间时构造故障事实；序号耗尽仍保留故障状态，重复报告不再生成批次。
        /// </summary>
        /// <param name="context">供诊断读取的失败阶段描述。</param>
        /// <returns>首次故障生成的批次；已故障或无法分配事件／批次序号时为 null。</returns>
        /// <param name="exception">可选的原始异常；类型和消息追加到诊断文本。</param>
        internal BattleEventBatch ReportFault(string context, Exception exception)
        {
            if (_data.Phase == BattlePhase.Faulted)
            {
                return null;
            }

            // 故障属于当前已接纳状态；失败候选中的序号、EP、HP 或移动均未带入这里。
            _data.Fault = context + (exception == null ? "" : ": " + exception.GetType().Name + ": " + exception.Message);
            _data.Phase = BattlePhase.Faulted;
            _data.DecisionActorId = null;
            _data.DecisionToken = null;
            if (_data.Revision < long.MaxValue)
            {
                _data.Revision++;
            }

            if (_data.EventSequence == long.MaxValue || _data.BatchId == long.MaxValue)
            {
                return null;
            }

            var execution = new BattleExecutionContext(this, _data, Space);
            return execution.Publish(
                null,
                new List<BattleEvent> { execution.Event(new BattleFaultedPayload(_data.Fault)) }
            );
        }
    }
}
