using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 检查开战定义的数值区间、角色身份和内容注册，不调用空间服务。
    /// Demo 准备流程与核心创建共用此入口；合法定义继续作为本场冻结规则使用。
    /// </summary>
    public static class BattleDefinitionValidator
    {
        /// <summary>
        /// 依序校验规则、角色和能力／状态内容，失败立即抛出带字段路径的准备异常。
        /// 距离还须能转换为 AI 使用的毫米整数键，基础 AT 和最大移动代价须保留速度折算的数值空间。
        /// 成功不改写定义，也不代表初始站位或外部空间查询已经通过。
        /// </summary>
        /// <param name="effects">用于检查效果 ID 的处理器表；为空时使用内置默认注册。</param>
        /// <exception cref="BattlePreparationException">定义缺项、区间非法或内容契约不成立。</exception>
        /// <param name="definition">准备在开战时冻结使用的完整战斗定义。</param>
        public static void Validate(BattleDefinition definition, BattleEffectRegistry effects = null)
        {
            Check(definition != null, "Definition", "不能为空");
            Check(!string.IsNullOrWhiteSpace(definition.Version), "Definition.Version", "不能为空");
            var rules = definition.Rules;
            Check(rules != null, "Rules", "不能为空");
            ValidateAt(rules.InitialReadyBase, "Rules.InitialReadyBase");
            Check(FiniteNonnegative(rules.MovementAtPerMetre), "Rules.MovementAtPerMetre", "必须为有限非负数");
            Check(rules.DefenseDamageDivisor > 0, "Rules.DefenseDamageDivisor", "必须大于零");
            if (definition.UsesLegacyAbilityCatalog)
            {
                BattleLegacyCompatibility.ValidateRules(rules);
            }

            var ids = new HashSet<int>();
            var teams = new HashSet<BattleTeam>();
            for (var index = 0; index < definition.Actors.Count; index++)
            {
                var actor = definition.Actors[index];
                var path = "Actors[" + index + "]";
                Check(actor != null, path, "不能为空");
                Check(actor.ActorId > 0 && ids.Add(actor.ActorId), path + ".ActorId", "必须为正且唯一");
                Check(Enum.IsDefined(typeof(BattleTeam), actor.Team), path + ".Team", "未知阵营");
                Check(Enum.IsDefined(typeof(BattleAiStrategy), actor.AiStrategy), path + ".AiStrategy", "未知策略");
                Check(actor.MaxHp > 0, path + ".MaxHp", "必须大于零");
                Check(actor.MaxEp >= 0, path + ".MaxEp", "必须非负");
                Check(actor.Attack >= 0, path + ".Attack", "必须非负");
                Check(actor.MagicAttack >= 0, path + ".MagicAttack", "必须非负");
                Check(actor.Defense >= 0, path + ".Defense", "必须非负");
                Check(actor.MagicDefense >= 0, path + ".MagicDefense", "必须非负");
                Check(actor.Speed > 0, path + ".Speed", "必须大于零");
                ValidateDistance(actor.MovementBudget, path + ".MovementBudget");
                ValidateDistance(actor.AttackRange, path + ".AttackRange");
                ValidateDistance(actor.Radius, path + ".Radius");
                Check(actor.Radius > 0, path + ".Radius", "必须大于零");
                var movementAt = Math.Ceiling(actor.MovementBudget * rules.MovementAtPerMetre);
                Check(
                    FiniteNonnegative(movementAt) && movementAt < (double)(long.MaxValue / BattleRuleConstants.SpeedReference),
                    path + ".MovementBudget",
                    "与 Rules.MovementAtPerMetre 组合后的移动 AT 超出可折算区间"
                );
                if (definition.UsesLegacyAbilityCatalog)
                {
                    BattleLegacyCompatibility.ValidateActor(actor, rules, movementAt, path);
                }

                teams.Add(actor.Team);
            }

            Check(teams.Contains(BattleTeam.Player) && teams.Contains(BattleTeam.Enemy), "Actors", "必须包含双方角色");
            BattleContentValidator.Validate(definition, effects ?? new BattleEffectRegistry());
            BattleFeatureValidator.Validate(definition, effects ?? new BattleEffectRegistry());
        }

        /// <summary>
        /// 校验非负基础 AT，限制乘速度基准后的中间值不超过 long 区间。
        /// </summary>
        /// <param name="path">异常诊断中定位该值的定义字段路径。</param>
        /// <param name="value">尚未按速度折算的基础 AT。</param>
        private static void ValidateAt(long value, string path)
        {
            Check(value >= 0 && value <= long.MaxValue / BattleRuleConstants.SpeedReference, path, "必须非负且乘速度基准后不溢出");
        }

        /// <summary>
        /// 校验以米表示的非负有限距离，并保证换算为毫米整数排序键时不溢出。
        /// </summary>
        /// <param name="path">异常诊断中定位该距离的定义字段路径。</param>
        /// <param name="value">待验证的米制距离。</param>
        private static void ValidateDistance(double value, string path)
        {
            // AI 以毫米排序，距离必须也能安全转换为其整数排序键。
            Check(
                FiniteNonnegative(value) && value * BattleRuleConstants.MillimetresPerMetre < (double)long.MaxValue,
                path,
                "必须为有限非负数且毫米换算不溢出"
            );
        }

        /// <summary>
        /// 判断定义中的浮点数是否有限且非负；NaN 和无穷值均不能作为玩法配置。
        /// </summary>
        private static bool FiniteNonnegative(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0;
        }

        /// <summary>
        /// 在第一处非法字段停止准备，使用字段路径与具体原因构造统一准备异常。
        /// </summary>
        private static void Check(bool valid, string path, string reason)
        {
            if (!valid)
            {
                throw new BattlePreparationException(path + ": " + reason);
            }
        }
    }

    /// <summary>
    /// 战斗核心的同步外观，由会话层持有并按决策、提交、推进顺序调用。
    /// 每个实例对应一场 World；成功事务才接纳候选数据，返回快照和事实供外层表现消费。
    /// 本类型不管理 Unity 生命周期、播放等待或重试实例的创建。
    /// </summary>
    public sealed class BattleRuntime
    {
        /// <summary>
        /// 本 Runtime 唯一所属的战斗 World；持有冻结依赖、稳定组件和当前已接纳数据。
        /// </summary>
        private readonly BattleWorld _world;

        /// <summary>
        /// 包装已完成开战准备的 World；实例创建统一经由 Create。
        /// </summary>
        private BattleRuntime(BattleWorld world)
        {
            _world = world;
        }

        /// <summary>
        /// 本场冻结的开战快照；会话可用它作为另建重试 Runtime 的输入。
        /// </summary>
        public BattleInitialSnapshot InitialSnapshot => _world.Initial;
        /// <summary>
        /// 本场空间查询端口；由创建者提供并管理其生命周期。
        /// </summary>
        internal IBattleSpace Space => _world.Space;

        /// <summary>本场绑定的排程策略标识（如 "AT"、"Round"）。</summary>
        public string SchedulePolicyId => _world.SchedulePolicy.PolicyId;

        /// <summary>
        /// 冻结效果注册表、校验初态并建立角色和初始排程，返回一场独立战斗。
        /// 开战即满足胜负时保留初始结束批次，交由首次 Advance 取出。
        /// </summary>
        /// <param name="space">本场空间查询依赖；Runtime 不负责释放它。</param>
        /// <param name="effects">外部扩展及内置效果注册；创建时冻结映射，之后注册变化不影响本场。</param>
        /// <param name="schedulePolicy">可选的排程策略；为空时默认使用 AtSchedulePolicy。</param>
        /// <exception cref="BattlePreparationException">定义、初态、空间站位或排程准备失败。</exception>
        /// <param name="initial">本场冻结定义及完整角色初态；重试应重用同一基准值。</param>
        public static BattleRuntime Create(
            BattleInitialSnapshot initial,
            IBattleSpace space,
            BattleEffectRegistry effects = null,
            IBattleSchedulePolicy schedulePolicy = null
        )
        {
            return new BattleRuntime(BattleWorld.Create(initial, space, effects, schedulePolicy));
        }

        /// <summary>请求当前排程策略在当前主刻度插入一条紧急行动（如大招插队、1 More）。</summary>
        public bool TryInsertImmediate(int actorId, long? actionId = null, string tag = "")
        {
            return _world.TryInsertImmediate(actorId, actionId, tag);
        }

        /// <summary>请求当前排程策略调整指定角色排程进度（如拉条/推条）。</summary>
        public bool TryAdjustProgress(int actorId, long deltaOrBp)
        {
            return _world.TryAdjustProgress(actorId, deltaOrBp);
        }

        /// <summary>
        /// 依据当前修订验证行动并计算移动、AT 和效果预览；普通拒绝不会消耗决策或推进时间。
        /// 内部计算异常会将本场标为 Faulted，并保留一次可由 TakeFaultStep 交付的故障事实。
        /// </summary>
        /// <returns>带当前修订号的合法预览或最先命中的拒绝原因；它不是可直接提交的承诺。</returns>
        public BattlePreview Evaluate(BattleActionIntent intent)
        {
            return _world.Evaluate(intent);
        }

        /// <summary>
        /// 取走 Evaluate 生成的待交付故障批次，并附带当前故障快照。
        /// 不推进时间轴；槽位被消费后后续调用返回 null，会话应只向表现交付所得批次一次。
        /// </summary>
        /// <returns>待交付故障步骤；没有待交付批次时为 null。</returns>
        public BattleStep TakeFaultStep()
        {
            return _world.TakeFaultStep();
        }

        /// <summary>
        /// 供 AI 用受限空间查询运行同一套行动规划规则；不在此处捕获异常或改变故障状态。
        /// 规划异常由 AI 调用方决定如何报告，避免候选搜索的中间异常被重复交付。
        /// </summary>
        /// <param name="queries">AI 传入的当前搜索查询端口或装饰器。</param>
        /// <param name="intent">AI 基于当前决策构造的候选行动。</param>
        internal BattlePreview EvaluateForPlanning(BattleActionIntent intent, IBattleSpace queries)
        {
            return _world.EvaluateForPlanning(intent, queries);
        }

        /// <summary>
        /// 在当前数据的副本中重新验证并提交行动，成功才整体接纳移动、资源、排程和事件。
        /// 普通拒绝保留原状态；内部异常丢弃候选数据并将原战斗标为 Faulted。
        /// </summary>
        public SubmitResult Submit(BattleActionIntent intent)
        {
            return _world.Submit(intent, Space);
        }

        /// <summary>
        /// 使用指定空间查询端口执行同样的提交事务，供受控规划或测试调用；依然在副本上重新验证。
        /// </summary>
        /// <param name="queries">仅本次提交使用的查询端口，不替换本场默认 Space。</param>
        /// <param name="intent">需要重新验证并尝试提交的当前决策输入。</param>
        internal SubmitResult SubmitWithSpace(BattleActionIntent intent, IBattleSpace queries)
        {
            return _world.Submit(intent, queries);
        }

        /// <summary>
        /// 交付待处理初始批次，或在 CanAdvance 阶段消费一个有效时间轴条目。
        /// 决策等待、结束或故障阶段仅返回当前视图；时间轴内部异常丢弃候选并返回故障步骤。
        /// </summary>
        public BattleStep Advance()
        {
            return _world.Advance();
        }

        /// <summary>
        /// 创建当前完整战斗快照，包括角色状态以及已过滤、排序的有效时间轴。
        /// 每次调用都会复制角色与状态视图并整理时间轴，界面刷新频率由调用方控制。
        /// </summary>
        public BattleViewSnapshot ReadSnapshot()
        {
            return _world.Read().Snapshot();
        }

        /// <summary>
        /// 将当前已接纳数据标为故障并生成至多一个故障批次；供会话或 AI 报告核心外层错误。
        /// </summary>
        /// <param name="context">描述失败业务阶段的诊断文本，不是事务上下文对象。</param>
        /// <returns>首次可分配序号时生成的故障批次；已故障或序号耗尽时为 null。</returns>
        /// <param name="exception">可选原始异常，类型和消息进入诊断文本。</param>
        internal BattleEventBatch ReportFault(string context, Exception exception = null)
        {
            return _world.ReportFault(context, exception);
        }

        /// <summary>
        /// 使用核心统一规则把基础 AT 按速度向上取整，结果至少为 1 AT。
        /// </summary>
        /// <param name="baseCost">尚未按速度折算的非负基础 AT。</param>
        /// <param name="speed">必须大于零的角色速度。</param>
        /// <exception cref="ArgumentOutOfRangeException">基础代价为负或速度不为正。</exception>
        /// <exception cref="OverflowException">速度折算的中间整数运算溢出。</exception>
        public static long SpeedAdjusted(long baseCost, int speed)
        {
            return BattleMath.SpeedAdjusted(baseCost, speed);
        }

        /// <summary>
        /// 累加路径相邻点间的 XZ 距离，返回米数；不校验端点和空间可走性。
        /// </summary>
        /// <returns>有限的折线路径长度；少于两个点时为零。</returns>
        /// <exception cref="OverflowException">距离累加结果不是有限数。</exception>
        public static double PathLength(IReadOnlyList<BattlePoint> path)
        {
            return BattleMath.PathLength(path);
        }
    }
}
