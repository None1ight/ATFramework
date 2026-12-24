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
        /// 本场绑定的无状态排程策略；构造时按显式策略或 BattleRules.TimelineMode 固定解析。
        /// </summary>
        internal IBattleSchedulePolicy SchedulePolicy
        {
            get;
        }

        /// <summary>
        /// 绑定已校验的冻结依赖，建立空的可推进数据和固定组件集合。
        /// 角色事实及初始排程随后由 Create 通过同一执行上下文完成。
        /// </summary>
        private BattleWorld(
            BattleInitialSnapshot initial,
            IBattleSpace space,
            BattleEffectRegistry effects,
            IBattleSchedulePolicy schedulePolicy
        )
        {
            Initial = initial;
            Space = space;
            Effects = effects;
            SchedulePolicy = BattleSchedulePolicyRegistry.Resolve(
                initial.Definition.Rules.TimelineMode,
                schedulePolicy
            );
            _data = new BattleWorldData
            {
                At = initial.At,
                Phase = BattlePhase.CanAdvance,
                Random = BattleRandomStream.FromEncounter(initial.Definition.Features.RunSeed,
                    initial.Definition.Features.EncounterOrdinal, initial.Definition.Features.EncounterId),
                ScheduleState = SchedulePolicy.CreateInitialState(initial)
            };
            // 仅在组装阶段注册；构造完成后没有增删组件的入口，也不在 fork 时重建组件。
            Register(new BattleActorComponent());
            Register(new BattleTargetingComponent());
            Register(new BattleActionComponent());
            Register(new BattleTimelineComponent());
            Register(new BattleEffectComponent());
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
            BattleEffectRegistry effects,
            IBattleSchedulePolicy schedulePolicy = null
        )
        {
            effects = (effects ?? new BattleEffectRegistry()).Freeze();
            ValidateInitial(initial, space, effects);

            var world = new BattleWorld(initial, space, effects, schedulePolicy);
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

                world.SchedulePolicy.Initialize(new BattleScheduleExecutionContextAdapter(context, events));
                if (events.Count > 0)
                {
                    context.Data.Revision = 1;
                    context.Data.InitialBatch = context.Publish(null, events);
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

                var attributes = BattleFeatureAttributes.Calculate(definition, initial.Definition.Features.Contributions);
                if (actor.Hp < 0 || actor.Hp > attributes.MaxHp || actor.Ep < 0 || actor.Ep > attributes.MaxEp)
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
        /// 在独立副本执行完整候选；合法预览、普通拒绝及类型化预算失败不消耗当前决策。
        /// 内部异常仍记录故障，并把新故障批次放入待取槽位，由会话另行交付。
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
                return new BattlePreview(
                    BattleRejectCode.BattleFaulted,
                    _data.Revision,
                    diagnostic: _data.Fault,
                    failure: BattleCandidateFailure.FromException(exception)
                );
            }
        }

        /// <summary>
        /// 用指定空间端口 Fork 并运行同一完整候选内核，返回不可变预览或拒绝码。
        /// 此入口不捕获计算异常，供 AI 候选搜索在自身边界统一报告故障。
        /// </summary>
        /// <param name="queries">本次规划使用的查询服务，不替换 World 的默认空间依赖。</param>
        /// <param name="intent">基于当前决策构造的候选输入。</param>
        internal BattlePreview EvaluateForPlanning(BattleActionIntent intent, IBattleSpace queries)
        {
            var candidate = ExecuteCandidate(intent, queries);
            candidate.ThrowIfInternalFailure();
            return candidate.Preview;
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
                var candidate = ExecuteCandidate(intent, queries);
                candidate.ThrowIfInternalFailure();
                if (candidate.Status != BattleCandidateExecutionStatus.Succeeded)
                {
                    return new SubmitResult(false, candidate.Preview.RejectCode, candidate.Preview, Read().Step());
                }

                // 完成状态、序号和事实构造后才整体接纳；任何异常都丢弃整个候选数据。
                _data = candidate.Data;
                return candidate.Result;
            }
            catch (Exception exception)
            {
                var batch = ReportFault("提交内部错误", exception);
                return new SubmitResult(
                    false,
                    BattleRejectCode.BattleFaulted,
                    new BattlePreview(
                        BattleRejectCode.BattleFaulted,
                        _data.Revision,
                        diagnostic: _data.Fault,
                        failure: BattleCandidateFailure.FromException(exception)
                    ),
                    Read().Step(batch)
                );
            }
        }

        /// <summary>
        /// 统一规划、效果展开、真实结算及完整结果构造；不调用公开 Evaluate／Submit，也不接纳数据。
        /// 延迟直接投影与落地估计只使用额外副本，正式候选仅包含费用、吟唱及恢复排程。
        /// </summary>
        private BattleCandidateExecution ExecuteCandidate(BattleActionIntent intent, IBattleSpace queries)
        {
            var origin = _data;
            var observedRevision = origin.Revision;
            try
            {
                var staged = origin.Fork();
                staged.LastCombatFacts = Array.Empty<BattleCombatFact>();
                var context = new BattleExecutionContext(this, staged, queries);
                var actions = Get<BattleActionComponent>();

                // 模式 B 持续窗口下的显式 EndWindow 控制意图：不走能力/路径计算，直接交由策略关窗。
                if (intent != null && intent.Command == BattleCommandKind.EndWindow)
                {
                    var endResult = actions.CommitEndWindow(context, intent);
                    if (!endResult.Accepted)
                    {
                        return new BattleCandidateExecution(endResult.Preview, BattleCandidateExecutionStatus.CommandRejected);
                    }

                    if (!ReferenceEquals(_data, origin) || _data.Revision != observedRevision)
                    {
                        return new BattleCandidateExecution(
                            new BattlePreview(BattleRejectCode.StaleDecisionToken, _data.Revision),
                            BattleCandidateExecutionStatus.CommandRejected
                        );
                    }

                    var endExact = new BattleCandidatePreview(
                        BattleCandidateAccuracy.Exact,
                        observedRevision,
                        null,
                        endResult.Step,
                        combatFacts: staged.LastCombatFacts
                    );
                    var endPreview = new BattlePreview(
                        endResult.Preview,
                        endResult.Preview.PredictedHits,
                        endResult.Preview.PredictedEffects,
                        endExact
                    );
                    return new BattleCandidateExecution(
                        staged,
                        new SubmitResult(true, BattleRejectCode.None, endPreview, endResult.Step, endResult.ActionId)
                    );
                }

                var plan = actions.BuildPlan(context, intent);
                if (!plan.Preview.IsValid)
                {
                    return new BattleCandidateExecution(plan.Preview, BattleCandidateExecutionStatus.CommandRejected);
                }

                // 模式 C（CollectBatch）窗口：校验通过后仅暂存意图，不扣费也不执行效果，交由策略集齐后统一入轴。
                if (staged.DecisionWindow != null && staged.DecisionWindow.CommitMode == BattleWindowCommitMode.CollectBatch)
                {
                    var collectResult = actions.CommitBatchCollection(context, plan);
                    if (!ReferenceEquals(_data, origin) || _data.Revision != observedRevision)
                    {
                        return new BattleCandidateExecution(
                            new BattlePreview(BattleRejectCode.StaleDecisionToken, _data.Revision),
                            BattleCandidateExecutionStatus.CommandRejected
                        );
                    }

                    var collectExact = new BattleCandidatePreview(
                        BattleCandidateAccuracy.Exact,
                        observedRevision,
                        null,
                        collectResult.Step,
                        combatFacts: staged.LastCombatFacts
                    );
                    var collectPreview = new BattlePreview(
                        plan.Preview,
                        plan.Preview.PredictedHits,
                        plan.Preview.PredictedEffects,
                        collectExact
                    );
                    return new BattleCandidateExecution(
                        staged,
                        new SubmitResult(true, BattleRejectCode.None, collectPreview, collectResult.Step, collectResult.ActionId)
                    );
                }

                context.Random = staged.Random.ReserveContext();
                context.Work = new BattleWorkBudget(
                    "action:" + checked(staged.ActionId + 1), context.Initial.Definition.Version);

                BattleExecutionContext estimateContext = null;
                if (plan.Ability.Timing.IsDelayed)
                {
                    estimateContext = new BattleExecutionContext(this, staged.Fork(), queries);
                    estimateContext.Random = context.Random.Clone();
                    estimateContext.Work = new BattleWorkBudget(context.Work.RootId, context.Initial.Definition.Version);
                }

                // 保持旧直接字段的计算时机；延迟试算的随机与缓存写入不会进入起手候选。
                actions.ResolvePlannedEffects(estimateContext ?? context, plan);
                var result = actions.Commit(context, plan);
                var exact = new BattleCandidatePreview(
                    BattleCandidateAccuracy.Exact,
                    observedRevision,
                    plan.Preview.ResolveAt,
                    result.Step,
                    combatFacts: staged.LastCombatFacts
                );
                var estimate = estimateContext == null ? null : EstimateDelayedCandidate(estimateContext, plan);

                // 外部端口可同步重入；较新事务或故障已经成立时，不允许旧候选覆盖它。
                if (!ReferenceEquals(_data, origin) || _data.Revision != observedRevision)
                {
                    var code = BattleRejectCode.StaleDecisionToken;
                    if (_data.Phase == BattlePhase.Faulted)
                    {
                        code = BattleRejectCode.BattleFaulted;
                    }
                    else if (_data.Phase == BattlePhase.Ended)
                    {
                        code = BattleRejectCode.BattleEnded;
                    }
                    return new BattleCandidateExecution(
                        new BattlePreview(code, _data.Revision),
                        BattleCandidateExecutionStatus.CommandRejected
                    );
                }

                var preview = new BattlePreview(plan.Preview, plan.Preview.PredictedHits, plan.Effects, exact, estimate);
                return new BattleCandidateExecution(
                    staged,
                    new SubmitResult(true, BattleRejectCode.None, preview, result.Step, result.ActionId)
                );
            }
            catch (BattleBudgetExceededException exception)
            {
                return new BattleCandidateExecution(
                    new BattlePreview(
                        BattleRejectCode.ContentBudgetExceeded,
                        observedRevision,
                        diagnostic: exception.Message,
                        failure: BattleCandidateFailure.FromException(exception)
                    ),
                    BattleCandidateExecutionStatus.ExecutionBudgetExceeded
                );
            }
            catch (Exception exception)
            {
                return new BattleCandidateExecution(exception);
            }
        }

        /// <summary>
        /// 在额外副本复制同一起手后执行条件落地；不执行其间行动，不接纳此副本的任何序号或状态。
        /// 新增完整估计的失败只使估计不可用，保留原有合法起手以及正式落地时的故障契约。
        /// </summary>
        private BattleCandidatePreview EstimateDelayedCandidate(BattleExecutionContext context, BattleActionPlan plan)
        {
            try
            {
                var actions = Get<BattleActionComponent>();
                actions.Commit(context, plan);
                return new BattleCandidatePreview(
                    BattleCandidateAccuracy.ConditionalEstimate,
                    plan.Preview.StateRevision,
                    plan.Preview.ResolveAt,
                    actions.EstimateCast(context, plan),
                    combatFacts: context.Data.LastCombatFacts
                );
            }
            catch (Exception exception)
            {
                return new BattleCandidatePreview(
                    BattleCandidateAccuracy.ConditionalEstimate,
                    plan.Preview.StateRevision,
                    plan.Preview.ResolveAt,
                    null,
                    BattleCandidateFailure.FromException(exception)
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
        /// 在独立事务中请求排程策略插入紧急行动（如大招插队、1 More 或追击），成功则整体接纳。
        /// </summary>
        internal bool TryInsertImmediate(int actorId, long? actionId = null, string tag = "")
        {
            if (_data.Phase == BattlePhase.Ended || _data.Phase == BattlePhase.Faulted)
            {
                return false;
            }

            var staged = _data.Fork();
            var context = new BattleExecutionContext(this, staged, Space);
            var events = new List<BattleEvent>();
            if (!SchedulePolicy.TryInsertImmediate(
                new BattleScheduleExecutionContextAdapter(context, events),
                actorId,
                actionId,
                tag
            ))
            {
                return false;
            }

            staged.Revision = checked(staged.Revision + 1);
            _data = staged;
            return true;
        }

        /// <summary>
        /// 在独立事务中请求排程策略调整角色进度（拉条/推条/加速），成功则整体接纳。
        /// </summary>
        internal bool TryAdjustProgress(int actorId, long deltaOrBp)
        {
            if (_data.Phase == BattlePhase.Ended || _data.Phase == BattlePhase.Faulted)
            {
                return false;
            }

            var staged = _data.Fork();
            var context = new BattleExecutionContext(this, staged, Space);
            var events = new List<BattleEvent>();
            if (!SchedulePolicy.TryAdjustProgress(
                new BattleScheduleExecutionContextAdapter(context, events),
                actorId,
                deltaOrBp
            ))
            {
                return false;
            }

            staged.Revision = checked(staged.Revision + 1);
            _data = staged;
            return true;
        }

        /// <summary>
        /// 在当前已接纳数据上记录第一次故障，撤销当前决策并尽可能递增修订号。
        /// 事件与批次序号尚有空间时构造故障事实；序号耗尽仍保留故障状态，重复报告不再生成批次。
        /// 沿异常的 InnerException 链保留预算失败已冻结的结构化诊断，不解析文本或接纳失败候选。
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
            _data.LastCombatFacts = Array.Empty<BattleCombatFact>();
            _data.DecisionWindow = null;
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

            BattleBudgetDiagnostic budgetDiagnostic = null;
            for (var cause = exception; cause != null; cause = cause.InnerException)
            {
                if (cause is BattleBudgetExceededException budgetExceeded)
                {
                    budgetDiagnostic = budgetExceeded.Diagnostic;
                    break;
                }
            }

            var execution = new BattleExecutionContext(this, _data, Space);
            return execution.Publish(
                null,
                new List<BattleEvent>
                {
                    execution.Event(new BattleFaultedPayload(_data.Fault, budgetDiagnostic))
                }
            );
        }
    }
}
