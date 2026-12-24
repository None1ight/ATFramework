using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Battle
{
    /// <summary>本场角色阵营；当前规则以玩家方与敌方区分关系和胜负。</summary>
    public enum BattleTeam
    {
        /// <summary>玩家方，用作胜利与失败的视角。</summary>
        Player,
        /// <summary>敌方，与玩家方构成对立关系。</summary>
        Enemy
    }

    /// <summary>显式候选搜索策略；修改伤害或射程不会隐式改变所用策略。</summary>
    public enum BattleAiStrategy
    {
        /// <summary>枚举完整有限候选集，再比较合法普攻或接近移动。</summary>
        FullCandidates,
        /// <summary>先按目标 HP 和 ActorId 尝试原地普攻；均不合法再枚举候选。</summary>
        StationaryFirst
    }

    /// <summary>开战就绪时间的初始化方式；固定夹具模式直接使用角色初始 ReadyAt。</summary>
    public enum BattleOpening
    {
        /// <summary>优先采用显式 ReadyAt；未提供时按冻结基础就绪 AT 和各角色速度生成开局顺序。</summary>
        Normal,
        /// <summary>先制领队在初始 AT 立即就绪；其余角色仍优先使用显式 ReadyAt，否则按速度推导。</summary>
        Preemptive,
        /// <summary>使用输入中的绝对 ReadyAt，供固定局面和回归场景复现。</summary>
        FixedFixture
    }

    /// <summary>运行时推进门禁；只有等待决策阶段接受当前行动者的意图。</summary>
    public enum BattlePhase
    {
        /// <summary>当前无外部决策待处理，可推进至下一条有效时间轴工作。</summary>
        CanAdvance,
        /// <summary>当前角色等待携带对应决策令牌的行动意图。</summary>
        AwaitDecision,
        /// <summary>已提交胜负结果，不再接纳新行动或推进普通工作。</summary>
        Ended,
        /// <summary>运行中发生规则或端口故障；保持故障事实，等待外部重建战斗。</summary>
        Faulted
    }

    /// <summary>旧指令兼容枚举；通用能力以 UseAbility 和稳定 AbilityId 表达。</summary>
    public enum BattleCommandKind
    {
        /// <summary>旧普通攻击入口，映射到内置 attack 能力。</summary>
        Attack,
        /// <summary>旧防御入口，映射到内置 defend 能力。</summary>
        Defend,
        /// <summary>旧待机入口，映射到内置 wait 能力。</summary>
        Wait,
        /// <summary>旧火球入口，映射到内置 fireball 能力。</summary>
        Fireball,
        /// <summary>通用能力入口，实际规则由 AbilityId 对应定义决定。</summary>
        UseAbility,
        /// <summary>模式 B 持续窗口下显式结束当前回合或阵营阶段的控制意图。</summary>
        EndWindow
    }

    /// <summary>从玩家方视角描述的战斗结果。</summary>
    public enum BattleOutcome
    {
        /// <summary>敌方已全部死亡，玩家方获胜。</summary>
        Victory,
        /// <summary>玩家方已全部死亡，按玩家视角判负。</summary>
        Defeat
    }

    /// <summary>时间轴工作类型；同 AT 的优先级由时间轴组件显式排序，不依赖枚举数值。</summary>
    public enum BattleTimelineKind
    {
        /// <summary>吟唱完成工作；同 AT 时先于状态周期和角色就绪结算。</summary>
        CastComplete,
        /// <summary>角色就绪工作；同 AT 时等待吟唱完成和状态周期先处理。</summary>
        ActorReady,
        /// <summary>有限状态周期工作；同 AT 时晚于吟唱完成、早于角色就绪。</summary>
        StatusTick,
        BuffTick,
        BuffExpire
    }

    /// <summary>意图拒绝原因；具体校验优先级由运行时流程决定，不依赖枚举声明顺序。</summary>
    public enum BattleRejectCode
    {
        /// <summary>本次校验通过。</summary>
        None,
        /// <summary>当前阶段没有等待外部决策。</summary>
        NotAwaitingDecision,
        /// <summary>战斗已结束，无法接纳行动。</summary>
        BattleEnded,
        /// <summary>战斗处于故障状态，无法接纳行动。</summary>
        BattleFaulted,
        /// <summary>意图中的角色不是当前决策者。</summary>
        WrongActor,
        /// <summary>意图对应的决策令牌已过期或不匹配。</summary>
        StaleDecisionToken,
        /// <summary>意图坐标不是有限合法的逻辑点。</summary>
        InvalidPoint,
        /// <summary>所需角色或地面目标不满足目标规则。</summary>
        InvalidTarget,
        /// <summary>意图携带了该目标形状不接收的额外字段。</summary>
        UnexpectedTarget,
        /// <summary>能力缺失或未授予当前角色。</summary>
        SkillUnavailable,
        /// <summary>当前 EP 不足以支付能力代价。</summary>
        InsufficientEp,
        /// <summary>移动落点或要求可走的地面目标未通过静态查询。</summary>
        UnwalkablePoint,
        /// <summary>寻路未返回到目标落点的完整路径。</summary>
        IncompletePath,
        /// <summary>路径结构、端点或整段静态可走性不合法。</summary>
        InvalidPath,
        /// <summary>实际路径长度超出角色本次移动预算。</summary>
        MovementBudgetExceeded,
        /// <summary>落点与其他存活角色的占位范围冲突。</summary>
        DestinationOccupied,
        /// <summary>移动后行动位置到目标的距离超出能力射程。</summary>
        OutOfRange,
        /// <summary>能力所需静态视线被阻挡。</summary>
        LineOfSightBlocked,
        /// <summary>指令或对应能力入口无法识别。</summary>
        InvalidCommand,
        /// <summary>规则或扩展计算出现无法正常校验的内部错误。</summary>
        InternalError,
        ContentBudgetExceeded
    }

    /// <summary>已发生事实的兼容分类；新消费者优先按具体载荷类型处理。</summary>
    public enum BattleEventKind
    {
        /// <summary>为角色打开新决策并发布令牌。</summary>
        DecisionOpened,
        /// <summary>角色的逻辑位置已按路径改变。</summary>
        Moved,
        /// <summary>角色资源已改变，当前具体载荷仅支持 EP。</summary>
        ResourceChanged,
        /// <summary>一次接纳行动开始执行。</summary>
        ActionStarted,
        /// <summary>行动进入待结算吟唱状态。</summary>
        CastStarted,
        /// <summary>吟唱工作已结算并清除待结算状态。</summary>
        CastCompleted,
        /// <summary>目标 HP 已按伤害请求结算。</summary>
        DamageApplied,
        /// <summary>角色死亡且就绪、吟唱和状态均已失效。</summary>
        ActorDied,
        /// <summary>角色防御姿态已写入。</summary>
        DefenseChanged,
        /// <summary>待结算吟唱已取消并清除。</summary>
        CastCancelled,
        /// <summary>胜负结果已提交。</summary>
        BattleEnded,
        /// <summary>运行时故障已提交。</summary>
        Faulted,
        /// <summary>存活角色 HP 已按实际恢复量增加。</summary>
        Healed,
        /// <summary>一次有限状态实例已施加。</summary>
        StatusApplied,
        /// <summary>有限状态的一次周期已执行。</summary>
        StatusTicked,
        /// <summary>有限状态实例已从目标移除。</summary>
        StatusExpired,
        BuffChanged
    }

    /// <summary>集合快照复制工具；冻结集合容器，不深拷贝或冻结其中的对象。</summary>
    internal static class Frozen
    {
        /// <summary>
        /// 复制枚举内容并用只读容器包装；空输入成为空列表，元素对象本身不深拷贝。
        /// </summary>
        /// <returns>与输入集合后续增删隔离的只读列表。</returns>
        public static IReadOnlyList<T> Copy<T>(IEnumerable<T> source)
        {
            return new ReadOnlyCollection<T>(new List<T>(source ?? Array.Empty<T>()));
        }
    }

    /// <summary>固定单位换算和规则容差；可调玩法数值保存在本场 BattleRules。</summary>
    public static class BattleRuleConstants
    {
        /// <summary>基础 AT 速度折算的参考速度，角色速度为 100 时倍率为 1。</summary>
        public const int SpeedReference = 100;
        /// <summary>米到毫米的整数换算系数，供距离排序与数值范围校验共用。</summary>
        public const int MillimetresPerMetre = 1000;
        /// <summary>角色占位判定的米制容差，避免边界浮点误差造成重叠误判。</summary>
        public const double OccupancyToleranceMetres = 0.001;
    }

    /// <summary>本场冻结规则；未标单位的时间值均为尚未按角色速度折算的基础 AT。</summary>
    public sealed class BattleRules
    {
        /// <summary>普通开局生成角色首次就绪时间的基础 AT，按角色速度折算。</summary>
        public long InitialReadyBase
        {
            get;
        }
        /// <summary>旧普通攻击的基础恢复 AT。</summary>
        public long AttackRecovery
        {
            get;
        }
        /// <summary>旧防御的基础恢复 AT。</summary>
        public long DefendRecovery
        {
            get;
        }
        /// <summary>旧待机的基础恢复 AT。</summary>
        public long WaitRecovery
        {
            get;
        }
        /// <summary>旧火球的基础吟唱 AT，与恢复阶段分别折算速度。</summary>
        public long FireballCast
        {
            get;
        }
        /// <summary>旧火球的基础恢复 AT，与移动消耗相加后折算速度。</summary>
        public long FireballRecovery
        {
            get;
        }
        /// <summary>旧火球接纳时扣除的 EP。</summary>
        public int FireballEp
        {
            get;
        }
        /// <summary>旧火球圆心到行动位置的最大距离，单位米。</summary>
        public double FireballRange
        {
            get;
        }
        /// <summary>旧火球的地面圆形范围半径，单位米。</summary>
        public double FireballRadius
        {
            get;
        }
        /// <summary>移动每米消耗的基础 AT，路径总长乘此系数后向上取整。</summary>
        public double MovementAtPerMetre
        {
            get;
        }
        /// <summary>旧火球公式中不乘魔攻倍率的固定伤害部分。</summary>
        public int FireballBaseDamage
        {
            get;
        }
        /// <summary>旧火球魔攻倍率的非负分子。</summary>
        public int FireballMagicNumerator
        {
            get;
        }
        /// <summary>旧火球魔攻倍率的正分母，整数除法按截断计算。</summary>
        public int FireballMagicDenominator
        {
            get;
        }
        /// <summary>服从防御姿态的伤害除数；乘状态层数后再向上取整除法，伤害至少为 1。</summary>
        public int DefenseDamageDivisor
        {
            get;
        }

        /// <summary>
        /// 保存本场规则值；构造本身不校验，运行时准备阶段按使用的能力目录检查合法性。
        /// </summary>
        public BattleRules(
            long initialReadyBase = 100,
            long attackRecovery = 100,
            long defendRecovery = 60,
            long waitRecovery = 40,
            long fireballCast = 50,
            long fireballRecovery = 120,
            int fireballEp = 12,
            double fireballRange = 6,
            double fireballRadius = 2.5,
            double movementAtPerMetre = 10d,
            int fireballBaseDamage = 10,
            int fireballMagicNumerator = 12,
            int fireballMagicDenominator = 10,
            int defenseDamageDivisor = 2
        )
        {
            InitialReadyBase = initialReadyBase;
            AttackRecovery = attackRecovery;
            DefendRecovery = defendRecovery;
            WaitRecovery = waitRecovery;
            FireballCast = fireballCast;
            FireballRecovery = fireballRecovery;
            FireballEp = fireballEp;
            FireballRange = fireballRange;
            FireballRadius = fireballRadius;
            MovementAtPerMetre = movementAtPerMetre;
            FireballBaseDamage = fireballBaseDamage;
            FireballMagicNumerator = fireballMagicNumerator;
            FireballMagicDenominator = fireballMagicDenominator;
            DefenseDamageDivisor = defenseDamageDivisor;
        }
    }

    /// <summary>本场角色的冻结属性与能力授权；当前 HP、位置、吟唱和状态实例由运行态另行持有。</summary>
    public sealed class ActorDefinition
    {
        /// <summary>本场角色唯一 ID，不是配置集合下标。</summary>
        public int ActorId
        {
            get;
        }
        /// <summary>展示名称；不参与身份识别或规则分支。</summary>
        public string DisplayName
        {
            get;
        }
        /// <summary>角色的冻结阵营，用于敌我关系和胜负判断。</summary>
        public BattleTeam Team
        {
            get;
        }
        /// <summary>冻结 HP 上限；当前 HP 由角色初始输入和运行态分别保存。</summary>
        public int MaxHp
        {
            get;
        }
        /// <summary>冻结 EP 上限；不是当前可用 EP。</summary>
        public int MaxEp
        {
            get;
        }
        /// <summary>物理伤害公式读取的冻结物攻值。</summary>
        public int Attack
        {
            get;
        }
        /// <summary>魔法伤害公式读取的冻结魔攻值。</summary>
        public int MagicAttack
        {
            get;
        }
        /// <summary>物理伤害公式减去的冻结物防值。</summary>
        public int Defense
        {
            get;
        }
        /// <summary>魔法伤害公式减去的冻结魔防值。</summary>
        public int MagicDefense
        {
            get;
        }
        /// <summary>基础 AT 折算使用的正速度值；相对 SpeedReference 越大，等待越短。</summary>
        public int Speed
        {
            get;
        }
        /// <summary>一次行动允许的实际移动路径总长，单位米。</summary>
        public double MovementBudget
        {
            get;
        }
        /// <summary>普通攻击等显式启用角色射程的能力所用距离，单位米。</summary>
        public double AttackRange
        {
            get;
        }
        /// <summary>角色地面占位与静态路径内缩半径，单位米。</summary>
        public double Radius
        {
            get;
        }
        /// <summary>兼容投影：授权列表是否包含内置火球；不作为通用能力授权来源。</summary>
        public bool CanUseFireball
        {
            get;
        }
        /// <summary>角色明确持有的稳定能力 ID 只读副本；能力存在于目录还不足以允许使用。</summary>
        public IReadOnlyList<string> Abilities
        {
            get;
        }
        /// <summary>AI 显式采用的候选搜索策略，不根据射程等属性推断。</summary>
        public BattleAiStrategy AiStrategy
        {
            get;
        }

        /// <summary>
        /// 保存角色冻结属性并复制授权列表；显式列表优先，否则按旧火球开关生成默认四指令授权。
        /// </summary>
        /// <remarks>actorId 为本场正唯一 ID，不是下标；abilities 为空时使用旧默认集合，空集合则不授予能力。</remarks>
        public ActorDefinition(
            int actorId,
            string displayName,
            BattleTeam team,
            int maxHp,
            int maxEp,
            int attack,
            int magicAttack,
            int defense,
            int magicDefense,
            int speed,
            double movementBudget,
            double attackRange,
            bool canUseFireball = false,
            double radius = 0.35,
            BattleAiStrategy aiStrategy = BattleAiStrategy.FullCandidates,
            IEnumerable<string> abilities = null
        )
        {
            ActorId = actorId;
            DisplayName = displayName ?? "";
            Team = team;
            MaxHp = maxHp;
            MaxEp = maxEp;
            Attack = attack;
            MagicAttack = magicAttack;
            Defense = defense;
            MagicDefense = magicDefense;
            Speed = speed;
            MovementBudget = movementBudget;
            AttackRange = attackRange;
            Radius = radius;
            AiStrategy = aiStrategy;
            Abilities = Frozen.Copy(
                abilities
                    ?? (canUseFireball
                    ? new[]
                    {
                        BattleAbilityIds.Attack,
                        BattleAbilityIds.Defend,
                        BattleAbilityIds.Wait,
                        BattleAbilityIds.Fireball
                    }
                    : new[] { BattleAbilityIds.Attack, BattleAbilityIds.Defend, BattleAbilityIds.Wait })
            );
            foreach (var id in Abilities)
            {
                if (id == BattleAbilityIds.Fireball)
                {
                    CanUseFireball = true;
                }
            }
        }
    }

    /// <summary>本场冻结内容目录与角色定义；准备阶段统一检查引用和数值，重试继续使用同一组定义。</summary>
    public sealed class BattleDefinition
    {
        /// <summary>内容版本标签，用于诊断与快照追溯；不参与能力分派。</summary>
        public string Version
        {
            get;
        }
        /// <summary>本场角色定义的只读副本；ActorId 在本列表内唯一。</summary>
        public IReadOnlyList<ActorDefinition> Actors
        {
            get;
        }
        /// <summary>本场规则；未传入时创建默认规则实例。</summary>
        public BattleRules Rules
        {
            get;
        }
        /// <summary>本场可解析的能力目录；角色使用权限仍由各自授权列表决定。</summary>
        public IReadOnlyList<BattleAbilityDefinition> Abilities
        {
            get;
        }
        /// <summary>本场可引用的有限状态目录。</summary>
        public IReadOnlyList<BattleStatusDefinition> Statuses
        {
            get;
        }
        /// <summary>构造时未传显式能力目录的标记，用于保留旧四指令准备诊断。</summary>
        internal bool UsesLegacyAbilityCatalog
        {
            get;
        }

        /// <summary>
        /// 复制角色、能力和状态目录；缺省能力目录从本场规则生成，合法性由运行时创建前统一检查。
        /// </summary>
        public BattleDefinition(
            IEnumerable<ActorDefinition> actors,
            string version = "demo-v0.1",
            BattleRules rules = null,
            IEnumerable<BattleAbilityDefinition> abilities = null,
            IEnumerable<BattleStatusDefinition> statuses = null,
            BattleFeatureSet features = null
        )
        {
            Actors = Frozen.Copy(actors);
            Version = version ?? "";
            Rules = rules ?? new BattleRules();
            UsesLegacyAbilityCatalog = abilities == null;
            Abilities = Frozen.Copy(abilities ?? BattleBuiltInAbilities.Create(Rules));
            Statuses = Frozen.Copy(statuses);
            Features = features ?? BattleFeatureSet.Empty;
        }

        /// <summary>开战时冻结的属性目录、Buff 和持续来源；重试不重新读取外部配置。</summary>
        public BattleFeatureSet Features { get; }

        /// <summary>
        /// 按稳定 ID 线性查找能力定义；不检查角色授权或当前资源。
        /// </summary>
        /// <exception cref="KeyNotFoundException">本场目录中不存在该 ID。</exception>
        public BattleAbilityDefinition GetAbility(string abilityId)
        {
            foreach (var ability in Abilities)
            {
                if (ability != null && ability.AbilityId == abilityId)
                {
                    return ability;
                }
            }

            throw new KeyNotFoundException("Ability " + abilityId);
        }

        /// <summary>
        /// 按稳定 ID 查找有限状态定义；返回定义而非某个施加实例。
        /// </summary>
        /// <exception cref="KeyNotFoundException">本场目录中不存在该 ID。</exception>
        public BattleStatusDefinition GetStatus(string statusId)
        {
            foreach (var status in Statuses)
            {
                if (status != null && status.StatusId == statusId)
                {
                    return status;
                }
            }

            throw new KeyNotFoundException("Status " + statusId);
        }
    }

    /// <summary>单个角色的开战输入；与冻结属性分开保存位置、资源和可选就绪时间，不是运行态。</summary>
    public sealed class ActorInitialState
    {
        /// <summary>本场角色唯一 ID，不是配置集合下标。</summary>
        public int ActorId
        {
            get;
        }
        /// <summary>逻辑地面 X/Z 坐标，单位米。</summary>
        public BattlePoint Position
        {
            get;
        }
        /// <summary>逻辑地面朝向向量；它表示方向，不是目标位置。</summary>
        public BattlePoint Facing
        {
            get;
        }
        /// <summary>开战 HP 输入，由准备阶段检查是否处于对应角色上限内。</summary>
        public int Hp
        {
            get;
        }
        /// <summary>开战 EP 输入，由准备阶段检查是否处于对应角色上限内。</summary>
        public int Ep
        {
            get;
        }
        /// <summary>显式指定的绝对就绪 AT；为空时由运行时推导，先制领队始终在初始 AT 立即就绪。</summary>
        public long? ReadyAt
        {
            get;
        }

        /// <summary>
        /// 保存角色的开战资源、位置和可选调度时间；未传朝向时使用正 X 方向，准备阶段负责校验。
        /// </summary>
        public ActorInitialState(
            int actorId,
            BattlePoint position,
            int hp,
            int ep,
            long? readyAt = null,
            BattlePoint? facing = null
        )
        {
            ActorId = actorId;
            Position = position;
            Hp = hp;
            Ep = ep;
            ReadyAt = readyAt;
            Facing = facing ?? new BattlePoint(1, 0);
        }
    }

    /// <summary>开战输入快照；持有本场定义与角色初始值，用于创建世界或重试，运行时另建可写事实。</summary>
    public sealed class BattleInitialSnapshot
    {
        /// <summary>本次开战与重试使用的冻结角色、能力和规则定义。</summary>
        public BattleDefinition Definition
        {
            get;
        }
        /// <summary>开战角色状态的只读副本；按 ActorId 与定义对应，不要求 ID 等于数组下标。</summary>
        public IReadOnlyList<ActorInitialState> Actors
        {
            get;
        }
        /// <summary>当前逻辑时间轴上的绝对 AT，不是帧数或秒。</summary>
        public long At
        {
            get;
        }
        /// <summary>本次开战采用的就绪顺序初始化规则。</summary>
        public BattleOpening Opening
        {
            get;
        }
        /// <summary>本场队长 ID；先制开局会校验并使用该玩家角色。</summary>
        public int LeaderActorId
        {
            get;
        }
        /// <summary>初始快照的追溯标签；不是运行时状态修订号或决策令牌。</summary>
        public string SnapshotId
        {
            get;
        }

        /// <summary>
        /// 复制开战角色输入并保留冻结定义；输入完整性与空间合法性在运行时创建前检查。
        /// </summary>
        public BattleInitialSnapshot(
            BattleDefinition definition,
            IEnumerable<ActorInitialState> actors,
            BattleOpening opening = BattleOpening.Normal,
            int leaderActorId = 1,
            long at = 0,
            string snapshotId = ""
        )
        {
            Definition = definition;
            Actors = Frozen.Copy(actors);
            Opening = opening;
            LeaderActorId = leaderActorId;
            At = at;
            SnapshotId = snapshotId ?? "";
        }
    }

    /// <summary>外部提交的不可变行动意图；携带当前角色与决策令牌，预览通过也仍需提交阶段重新校验。</summary>
    public sealed class BattleActionIntent
    {
        /// <summary>本场角色唯一 ID，不是配置集合下标。</summary>
        public int ActorId
        {
            get;
        }
        /// <summary>本场某次决策的令牌；仅与当前行动者及当前决策一起使用，过期意图会被拒绝。</summary>
        public long DecisionToken
        {
            get;
        }
        /// <summary>可选移动落点，单位米；为空表示保持原位，实际路径由空间端口重新计算。</summary>
        public BattlePoint? Destination
        {
            get;
        }
        /// <summary>旧指令兼容投影；通用能力的权威身份保存在 AbilityId。</summary>
        public BattleCommandKind Command
        {
            get;
        }
        /// <summary>本场能力目录中的稳定 ID；须同时在角色授权列表中才可使用。</summary>
        public string AbilityId
        {
            get;
        }
        /// <summary>单角色能力指定的本场目标 ID；与 GroundTarget 不能同时存在。</summary>
        public int? TargetActorId
        {
            get;
        }
        /// <summary>地面圆形能力的圆心，单位米；与角色目标字段不能同时存在。</summary>
        public BattlePoint? GroundTarget
        {
            get;
        }

        /// <summary>
        /// 通过旧指令构造意图并映射能力 ID；仅记录请求，当前行动权与所有目标条件留给预览或提交校验。
        /// </summary>
        public BattleActionIntent(
            int actorId,
            long decisionToken,
            BattleCommandKind command,
            BattlePoint? destination = null,
            int? targetActorId = null,
            BattlePoint? groundTarget = null
        )
        {
            ActorId = actorId;
            DecisionToken = decisionToken;
            Command = command;
            AbilityId = BattleAbilityIds.FromLegacy(command);
            Destination = destination;
            TargetActorId = targetActorId;
            GroundTarget = groundTarget;
        }

        /// <summary>
        /// 通过稳定能力 ID 构造意图，并生成旧指令兼容投影；不执行任何行动。
        /// </summary>
        private BattleActionIntent(
            int actorId,
            long decisionToken,
            string abilityId,
            BattlePoint? destination,
            int? targetActorId,
            BattlePoint? groundTarget
        )
        {
            ActorId = actorId;
            DecisionToken = decisionToken;
            AbilityId = abilityId;
            Command = BattleAbilityIds.Legacy(abilityId);
            Destination = destination;
            TargetActorId = targetActorId;
            GroundTarget = groundTarget;
        }

        /// <summary>
        /// 创建通用能力意图；须携带当前决策者与令牌，角色目标或地面目标按能力形状提供。
        /// </summary>
        public static BattleActionIntent UseAbility(
            int actorId,
            long decisionToken,
            string abilityId,
            BattlePoint? destination = null,
            int? targetActorId = null,
            BattlePoint? groundTarget = null
        )
        {
            return new BattleActionIntent(actorId, decisionToken, abilityId, destination, targetActorId, groundTarget);
        }

        /// <summary>
        /// 创建显式结束当前持续决策窗口的控制意图；仅当窗口 AllowEndWindow 为真时合法。
        /// </summary>
        public static BattleActionIntent EndWindow(int actorId, long decisionToken)
        {
            return new BattleActionIntent(actorId, decisionToken, BattleCommandKind.EndWindow);
        }
    }

    /// <summary>
    /// 预览中的单个目标伤害与 HP 投影；投影计算不写入角色事实，提交时会重新计算。
    /// </summary>
    /// <remarks>
    /// 公开 Evaluate 的内部异常仍会把战斗转为 Faulted；故障事实由 TakeFaultStep 单次交付。
    /// 本数据对象的只读投影不表示整个公开预览入口在故障时无状态变化。
    /// </remarks>
    public sealed class BattleDamagePreview
    {
        /// <summary>本场目标角色 ID，不是角色集合下标。</summary>
        public int TargetActorId
        {
            get;
        }
        /// <summary>预测的伤害请求量；目标 HP 可能因零下界裁剪而减少更少。</summary>
        public int Damage
        {
            get;
        }
        /// <summary>本预览用于计算的目标 HP。</summary>
        public int HpBefore
        {
            get;
        }
        /// <summary>按预测伤害裁剪后的目标 HP。</summary>
        public int HpAfter
        {
            get;
        }

        /// <summary>
        /// 保存一个目标的预测伤害和前后 HP；不修改运行态或保证稍后提交结果。
        /// </summary>
        public BattleDamagePreview(int targetActorId, int damage, int hpBefore, int hpAfter)
        {
            TargetActorId = targetActorId;
            Damage = damage;
            HpBefore = hpBefore;
            HpAfter = hpAfter;
        }
    }

    /// <summary>针对某一状态修订的不可变候选结果；直接效果投影与完整执行结果分别保存，提交始终重新计算。</summary>
    public sealed class BattlePreview
    {
        /// <summary>拒绝码为 None 时本次预览校验通过；提交仍会重新检查当前决策和空间。</summary>
        public bool IsValid => RejectCode == BattleRejectCode.None;
        /// <summary>本次流程首先返回的拒绝原因。</summary>
        public BattleRejectCode RejectCode
        {
            get;
        }
        /// <summary>具体诊断优先，否则使用拒绝码默认中文消息。</summary>
        public string Message
        {
            get;
        }
        /// <summary>本场已提交状态的修订号；用来辨认预览或缓存对应的事实版本。</summary>
        public long StateRevision
        {
            get;
        }
        /// <summary>最终校验的移动落点，单位米；无移动时为角色当前位置。</summary>
        public BattlePoint Destination
        {
            get;
        }
        /// <summary>空间校验后的移动路径只读副本，点坐标单位米。</summary>
        public IReadOnlyList<BattlePoint> Path
        {
            get;
        }
        /// <summary>实际移动路径总长，单位米，不是起终点直线距离。</summary>
        public double PathLength
        {
            get;
        }
        /// <summary>路径长度乘每米代价并向上取整的基础移动 AT；恢复阶段再按角色速度折算。</summary>
        public long MovementAtCost
        {
            get;
        }
        /// <summary>调度策略计算的通用排程代价指标（AT 制为总 AT 耗时，大回合制为延迟或 0）。</summary>
        public long ScheduleCost
        {
            get;
        }
        /// <summary>若提交被接纳将扣除的能力 EP。</summary>
        public int EpCost
        {
            get;
        }
        /// <summary>若行动成立，对应效果预计结算的绝对 AT。</summary>
        public long? ResolveAt
        {
            get;
        }
        /// <summary>若行动成立，角色预计恢复就绪的绝对 AT。</summary>
        public long? NextReadyAt
        {
            get;
        }
        /// <summary>按本次预览状态计算的伤害投影只读列表。</summary>
        public IReadOnlyList<BattleDamagePreview> PredictedHits
        {
            get;
        }
        /// <summary>按本次预览状态计算的受控效果结果只读列表；没有写入运行态。</summary>
        public IReadOnlyList<BattleEffectOutcome> PredictedEffects
        {
            get;
        }
        /// <summary>本次精确候选的完整结束状态与有序事实；延迟行动只包含起手，拒绝或故障时为空。</summary>
        public BattleCandidatePreview Candidate
        {
            get;
        }
        /// <summary>延迟落地的独立条件估计；不推进其间工作，也不能作为正式候选接纳。</summary>
        public BattleCandidatePreview ConditionalEstimate
        {
            get;
        }
        /// <summary>可识别的执行失败诊断；内容预算失败使用 ContentBudgetExceeded，并保留执行器的结构化诊断。</summary>
        public BattleCandidateFailure Failure
        {
            get;
        }

        /// <summary>
        /// 捕获一次修订上的校验结果并复制路径与效果列表；拒绝时未填的预测字段保持默认值。
        /// </summary>
        internal BattlePreview(
            BattleRejectCode code,
            long revision,
            BattlePoint destination = default,
            IEnumerable<BattlePoint> path = null,
            double pathLength = 0,
            long movementAtCost = 0,
            int epCost = 0,
            long? resolveAt = null,
            long? nextReadyAt = null,
            IEnumerable<BattleDamagePreview> hits = null,
            string diagnostic = null,
            IEnumerable<BattleEffectOutcome> effects = null,
            BattleCandidatePreview candidate = null,
            BattleCandidatePreview conditionalEstimate = null,
            BattleCandidateFailure failure = null,
            long scheduleCost = 0
        )
        {
            RejectCode = code;
            Message = diagnostic ?? BattleRejectMessages.Get(code);
            StateRevision = revision;
            Destination = destination;
            Path = Frozen.Copy(path);
            PathLength = pathLength;
            MovementAtCost = movementAtCost;
            ScheduleCost = scheduleCost;
            EpCost = epCost;
            ResolveAt = resolveAt;
            NextReadyAt = nextReadyAt;
            PredictedHits = Frozen.Copy(hits);
            PredictedEffects = Frozen.Copy(effects);
            Candidate = candidate;
            ConditionalEstimate = conditionalEstimate;
            Failure = failure;
        }

        /// <summary>
        /// 保留合法性、位置、费用和排程，替换本次直接投影并附加独立候选结果。
        /// 所有输入容器仍通过主构造器复制，已返回的预览不会因后续阶段而改变。
        /// </summary>
        internal BattlePreview(
            BattlePreview plan,
            IEnumerable<BattleDamagePreview> hits,
            IEnumerable<BattleEffectOutcome> effects,
            BattleCandidatePreview candidate = null,
            BattleCandidatePreview conditionalEstimate = null
        ) : this(
            plan.RejectCode,
            plan.StateRevision,
            plan.Destination,
            plan.Path,
            plan.PathLength,
            plan.MovementAtCost,
            plan.EpCost,
            plan.ResolveAt,
            plan.NextReadyAt,
            hits,
            plan.Message,
            effects,
            candidate,
            conditionalEstimate,
            plan.Failure,
            plan.ScheduleCost
        )
        {
        }
    }

    /// <summary>运行时捕获的角色只读事实；引用冻结定义并复制状态列表，调用方无法借此写入角色状态。</summary>
    public sealed class ActorViewSnapshot
    {
        /// <summary>对应角色的冻结属性和能力授权，不包含可变运行状态。</summary>
        public ActorDefinition Definition
        {
            get;
        }
        /// <summary>本场角色唯一 ID，不是配置集合下标。</summary>
        public int ActorId => Definition.ActorId;
        /// <summary>角色的冻结阵营，用于敌我关系和胜负判断。</summary>
        public BattleTeam Team => Definition.Team;
        /// <summary>逻辑地面 X/Z 坐标，单位米。</summary>
        public BattlePoint Position
        {
            get;
        }
        /// <summary>逻辑地面朝向向量；它表示方向，不是目标位置。</summary>
        public BattlePoint Facing
        {
            get;
        }
        /// <summary>快照时的当前 HP，范围由角色 MaxHp 约束。</summary>
        public int Hp
        {
            get;
        }
        /// <summary>快照时的当前 EP，范围由角色 MaxEp 约束。</summary>
        public int Ep
        {
            get;
        }
        /// <summary>当前 HP 大于零时存活；本版本不以此属性之外的标记维持存活。</summary>
        public bool IsAlive => Hp > 0;
        /// <summary>快照时的防御姿态；实际更新与失效由行动及死亡流程负责。</summary>
        public bool IsDefending
        {
            get;
        }
        /// <summary>下一次就绪的绝对 AT；为空表示当前没有可用的就绪调度。</summary>
        public long? ReadyAt
        {
            get;
        }
        /// <summary>当前待结算吟唱关联的本场行动 ID；无吟唱时为空。</summary>
        public long? CastingActionId
        {
            get;
        }
        /// <summary>当前吟唱预计结算的绝对 AT；无吟唱时为空。</summary>
        public long? CastResolveAt
        {
            get;
        }
        /// <summary>吟唱接纳时保存的地面圆心，单位米；不会随目标角色移动。</summary>
        public BattlePoint? CastGroundTarget
        {
            get;
        }
        /// <summary>当前待结算吟唱的能力 ID；无吟唱时为空。</summary>
        public string CastAbilityId
        {
            get;
        }
        /// <summary>角色当前有限状态实例的只读快照列表。</summary>
        public IReadOnlyList<BattleStatusSnapshot> Statuses
        {
            get;
        }

        /// <summary>本视图修订的有效属性；伤害、移动、射程和资源上限使用同一结果。</summary>
        public BattleAttributeValues Attributes { get; }
        /// <summary>已深度冻结的活动 Buff 实例及逐层施加快照。</summary>
        public IReadOnlyList<BattleBuffSnapshot> Buffs { get; }
        /// <summary>基础及各来源贡献合并去重后的当前标签。</summary>
        public IReadOnlyList<string> Tags { get; }
        /// <summary>基础能力与活动来源授权合并后的能力目录。</summary>
        public IReadOnlyList<string> Abilities { get; }
        /// <summary>本角色贡献变更修订，用于属性缓存失效和来源快照追溯。</summary>
        public long AttributeRevision { get; }
        /// <summary>本波输入冻结的上下文倍率规则，执行中不回读后续移除的来源。</summary>
        public IReadOnlyList<BattleContextRule> ContextRules { get; }

        /// <summary>
        /// 捕获角色当前事实并复制状态列表；不向消费者暴露运行态的写接口。
        /// </summary>
        internal ActorViewSnapshot(
            ActorDefinition definition,
            BattlePoint position,
            BattlePoint facing,
            int hp,
            int ep,
            bool defending,
            long? readyAt,
            long? castingActionId,
            long? castResolveAt,
            BattlePoint? castGroundTarget,
            string castAbilityId = null,
            IEnumerable<BattleStatusSnapshot> statuses = null,
            BattleAttributeValues attributes = null,
            IEnumerable<BattleBuffSnapshot> buffs = null,
            IEnumerable<string> tags = null,
            IEnumerable<string> abilities = null,
            long attributeRevision = 0,
            IEnumerable<BattleContextRule> contextRules = null
        )
        {
            Definition = definition;
            Position = position;
            Facing = facing;
            Hp = hp;
            Ep = ep;
            IsDefending = defending;
            ReadyAt = readyAt;
            CastingActionId = castingActionId;
            CastResolveAt = castResolveAt;
            CastGroundTarget = castGroundTarget;
            CastAbilityId = castAbilityId;
            Statuses = Frozen.Copy(statuses);
            Attributes = attributes ?? BattleAttributeValues.FromDefinition(definition);
            Buffs = Frozen.Copy(buffs);
            Tags = Frozen.Copy(tags);
            Abilities = Frozen.Copy(abilities ?? definition.Abilities);
            AttributeRevision = attributeRevision;
            ContextRules = Frozen.Copy(contextRules);
        }
    }

    /// <summary>时间轴条目的只读投影；条目携带身份及代际以便运行时识别已失效的历史工作。</summary>
    public sealed class BattleTimelineItem
    {
        /// <summary>当前逻辑时间轴上的绝对 AT，不是帧数或秒。</summary>
        public long At
        {
            get;
        }
        /// <summary>待执行工作类型；同 AT 的执行顺序由时间轴显式比较器确定。</summary>
        public BattleTimelineKind Kind
        {
            get;
        }
        /// <summary>本场角色唯一 ID，不是配置集合下标。</summary>
        public int ActorId
        {
            get;
        }
        /// <summary>本场新增调度条目的递增序号；用于同 AT、类型和角色仍相同时保持创建顺序。</summary>
        public long CreationSequence
        {
            get;
        }
        /// <summary>吟唱完成条目关联的本场行动 ID；其他条目可为空。</summary>
        public long? ActionId
        {
            get;
        }
        /// <summary>角色就绪排程的代际；角色重新排程或失效后可据此丢弃旧条目。</summary>
        public long ReadyGeneration
        {
            get;
        }
        /// <summary>周期条目关联的本场状态实例编号；不等于状态定义 ID。</summary>
        public long? StatusInstanceId
        {
            get;
        }

        /// <summary>
        /// 捕获一条排程的身份、AT 与失效凭据；是否仍有效由运行时结合当前事实判断。
        /// </summary>
        internal BattleTimelineItem(
            long at,
            BattleTimelineKind kind,
            int actorId,
            long sequence,
            long? actionId,
            long readyGeneration,
            long? statusInstanceId = null
        )
        {
            At = at;
            Kind = kind;
            ActorId = actorId;
            CreationSequence = sequence;
            ActionId = actionId;
            ReadyGeneration = readyGeneration;
            StatusInstanceId = statusInstanceId;
        }
    }

    /// <summary>终局时捕获的玩家视角结果与角色快照；表现回调不能修改终局事实。</summary>
    public sealed class BattleResult
    {
        /// <summary>从玩家方视角判定的终局结果。</summary>
        public BattleOutcome Outcome
        {
            get;
        }
        /// <summary>当前逻辑时间轴上的绝对 AT，不是帧数或秒。</summary>
        public long At
        {
            get;
        }
        /// <summary>终局时各角色事实的只读副本。</summary>
        public IReadOnlyList<ActorViewSnapshot> Actors
        {
            get;
        }

        /// <summary>
        /// 保存终局 AT 与角色快照；后续表现只消费此结果，不反向决定胜负。
        /// </summary>
        internal BattleResult(BattleOutcome outcome, long at, IEnumerable<ActorViewSnapshot> actors)
        {
            Outcome = outcome;
            At = at;
            Actors = Frozen.Copy(actors);
        }
    }

    /// <summary>某次提交后的全场只读事实；集合均复制，修订号、决策令牌和各序号只在本场有意义。</summary>
    public sealed class BattleViewSnapshot
    {
        /// <summary>本场使用的冻结内容定义，与初始输入和角色运行态分开。</summary>
        public BattleDefinition Definition
        {
            get;
        }
        /// <summary>当前推进或决策门禁。</summary>
        public BattlePhase Phase
        {
            get;
        }
        /// <summary>当前逻辑时间轴上的绝对 AT，不是帧数或秒。</summary>
        public long At
        {
            get;
        }
        /// <summary>本场已提交状态的修订号；用来辨认预览或缓存对应的事实版本。</summary>
        public long StateRevision
        {
            get;
        }
        /// <summary>当前等待外部决策的本场角色 ID；没有决策时为空。</summary>
        public int? DecisionActorId
        {
            get;
        }
        /// <summary>当前决策令牌；与行动者 ID 一起匹配提交，非等待决策时为空。</summary>
        public long? DecisionToken
        {
            get;
        }
        /// <summary>捕获时的角色事实只读列表。</summary>
        public IReadOnlyList<ActorViewSnapshot> Actors
        {
            get;
        }
        /// <summary>当前开放的广义决策窗口（支持单人、持续多动与全员盲选）；非决策阶段为空。</summary>
        public BattleDecisionWindow DecisionWindow
        {
            get;
        }
        /// <summary>捕获时仍有效的广义五元组时间轴条目列表。</summary>
        public IReadOnlyList<BattleTimelineEntry> Entries
        {
            get;
        }
        /// <summary>由排程策略生成的通用 UI 行动顺序预览列表。</summary>
        public IReadOnlyList<BattleTurnOrderEntry> TurnOrder
        {
            get;
        }
        /// <summary>捕获时可观察的时间轴投影只读列表；其内容不授予调用方排程修改权。</summary>
        public IReadOnlyList<BattleTimelineItem> Timeline
        {
            get;
        }
        /// <summary>终局结果；尚未结束时为空。</summary>
        public BattleResult Result
        {
            get;
        }
        /// <summary>运行故障诊断；没有故障时为空字符串。</summary>
        public string Fault
        {
            get;
        }
        /// <summary>本场最后分配的行动 ID，用于追溯已接纳行动。</summary>
        public long LastActionId
        {
            get;
        }
        /// <summary>本场最后发布的事实批次 ID。</summary>
        public long LastBatchId
        {
            get;
        }
        /// <summary>本场最后发布的单条事件序号，跨批次递增。</summary>
        public long LastEventSequence
        {
            get;
        }
        /// <summary>本场最后分配的决策令牌序号；不是当前仍有效决策的证明。</summary>
        public long LastDecisionToken
        {
            get;
        }
        /// <summary>本场最后分配的时间轴条目创建序号；不是事件序号。</summary>
        public long LastCreationSequence
        {
            get;
        }

        /// <summary>
        /// 捕获全场事实与各编号高水位，并复制角色和时间轴列表；这些编号只在本场范围内关联。
        /// </summary>
        internal BattleViewSnapshot(
            BattleDefinition definition,
            BattlePhase phase,
            long at,
            long revision,
            int? decisionActorId,
            long? decisionToken,
            IEnumerable<ActorViewSnapshot> actors,
            IEnumerable<BattleTimelineItem> timeline,
            BattleResult result,
            string fault,
            long actionId,
            long batchId,
            long eventSequence,
            long decisionSequence,
            long creationSequence,
            IEnumerable<BattleCombatFact> combatFacts = null,
            ulong randomState = 0,
            ulong randomIncrement = 0,
            long randomWordsConsumed = 0,
            long randomContextsReserved = 0,
            BattleDecisionWindow decisionWindow = null,
            IEnumerable<BattleTimelineEntry> entries = null,
            IEnumerable<BattleTurnOrderEntry> turnOrder = null
        )
        {
            Definition = definition;
            Phase = phase;
            At = at;
            StateRevision = revision;
            DecisionWindow = decisionWindow;
            DecisionActorId = decisionWindow != null ? decisionWindow.PrimaryActorId : decisionActorId;
            DecisionToken = decisionWindow != null ? decisionWindow.DecisionToken : decisionToken;
            Actors = Frozen.Copy(actors);
            Timeline = Frozen.Copy(timeline);
            Entries = Frozen.Copy(entries);
            TurnOrder = Frozen.Copy(turnOrder);
            Result = result;
            Fault = fault ?? "";
            LastActionId = actionId;
            LastBatchId = batchId;
            LastEventSequence = eventSequence;
            LastDecisionToken = decisionSequence;
            LastCreationSequence = creationSequence;
            CombatFacts = Frozen.Copy(combatFacts);
            RandomState = randomState;
            RandomIncrement = randomIncrement;
            RandomWordsConsumed = randomWordsConsumed;
            RandomContextsReserved = randomContextsReserved;
        }

        /// <summary>最近一次接纳步骤中的完整有序战斗事实。</summary>
        public IReadOnlyList<BattleCombatFact> CombatFacts { get; }
        /// <summary>本视图主随机流的内部状态，只读用于重试和预览一致性核验。</summary>
        public ulong RandomState { get; }
        /// <summary>主随机流的固定流选择参数。</summary>
        public ulong RandomIncrement { get; }
        /// <summary>主随机流累计消费的字数；拒绝和预览不推进。</summary>
        public long RandomWordsConsumed { get; }
        /// <summary>累计接纳的局部随机上下文数，每次合法根行动预留一次。</summary>
        public long RandomContextsReserved { get; }

        /// <summary>
        /// 按本场角色 ID 查找已捕获的角色快照；不读取之后变化的运行状态。
        /// </summary>
        /// <exception cref="KeyNotFoundException">快照中不存在该角色。</exception>
        public ActorViewSnapshot GetActor(int actorId)
        {
            foreach (var actor in Actors)
            {
                if (actor.ActorId == actorId)
                {
                    return actor;
                }
            }

            throw new KeyNotFoundException("Actor " + actorId);
        }
    }

    /// <summary>事实信封；Sequence 标记本场事件顺序，强类型载荷为权威，旧字段为只读兼容投影。</summary>
    public sealed class BattleEvent
    {
        /// <summary>本场事件递增序号，用于跨批次追踪事实发布顺序。</summary>
        public long Sequence
        {
            get;
        }
        /// <summary>权威的强类型事实载荷；兼容字段均投影自它。</summary>
        public BattleEventPayload Payload
        {
            get;
        }
        /// <summary>本次落地效果的只读实际归属；未由效果产生的生命周期事件为空。</summary>
        public BattleEffectOrigin EffectOrigin
        {
            get;
        }
        /// <summary>载荷提供的旧事件分类；新表现可按具体载荷类型注册处理。</summary>
        public BattleEventKind Kind => Payload.Kind;
        /// <summary>载荷的本场行为来源或主体 ID，部分全场事实为空。</summary>
        public int? ActorId => Payload.ActorId;
        /// <summary>载荷的本场受影响目标 ID；是否存在由具体事实类型决定。</summary>
        public int? TargetActorId => Payload.TargetActorId;
        /// <summary>具体事实记录的变化前角色快照；不适用时为空。</summary>
        public ActorViewSnapshot Before => Payload.Before;
        /// <summary>具体事实记录的变化后角色快照；不适用时为空。</summary>
        public ActorViewSnapshot After => Payload.After;
        /// <summary>载荷保存的移动路径，只读，坐标单位米。</summary>
        public IReadOnlyList<BattlePoint> Path => Payload.Path;
        /// <summary>载荷的兼容数量；具体含义由事实类型解释，例如请求伤害或实际治疗量。</summary>
        public int Amount => Payload.Amount;
        /// <summary>本次结算的兼容根技能 ID；实际反应来源读取 EffectOrigin，全场事实可为空。</summary>
        public string AbilityId => Payload.AbilityId;
        /// <summary>
        /// 能力 ID 的旧四指令投影；自定义能力映射为 UseAbility，没有能力时为空。
        /// </summary>
        public BattleCommandKind? Command => AbilityId == null ? (BattleCommandKind?)null : BattleAbilityIds.Legacy(
            AbilityId
        );
        /// <summary>载荷保存的地面目标点，单位米；不适用时为空。</summary>
        public BattlePoint? GroundTarget => Payload.GroundTarget;
        /// <summary>终局事实中的玩家视角结果；其他事实为空。</summary>
        public BattleOutcome? Outcome => Payload.Outcome;
        /// <summary>打开决策事实携带的本场令牌；其他事实可为空。</summary>
        public long? DecisionToken => Payload.DecisionToken;
        /// <summary>载荷提供的诊断文本；没有诊断时为空字符串。</summary>
        public string Diagnostic => Payload.Diagnostic;

        /// <summary>
        /// 为非空强类型载荷添加本场序号，不重新解释具体载荷规则。
        /// </summary>
        internal BattleEvent(long sequence, BattleEventPayload payload) : this(sequence, payload, null)
        {
        }

        /// <summary>为强类型载荷附加已冻结的实际效果来源，保持原有构造入口可用。</summary>
        internal BattleEvent(long sequence, BattleEventPayload payload, BattleEffectOrigin effectOrigin)
        {
            Sequence = sequence;
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
            EffectOrigin = effectOrigin;
        }

        /// <summary>
        /// 兼容旧内部事件夹具，将旧字段包装成迁移载荷；生产路径使用具体载荷构造器。
        /// </summary>
        internal BattleEvent(
            long sequence,
            BattleEventKind kind,
            int? actorId = null,
            int? targetActorId = null,
            ActorViewSnapshot before = null,
            ActorViewSnapshot after = null,
            IEnumerable<BattlePoint> path = null,
            int amount = 0,
            BattleCommandKind? command = null,
            BattlePoint? groundTarget = null,
            BattleOutcome? outcome = null,
            long? decisionToken = null,
            string diagnostic = ""
        ) : this(
            sequence,
            new LegacyBattleEventPayload(
                kind,
                actorId,
                targetActorId,
                before,
                after,
                path,
                amount,
                command,
                groundTarget,
                outcome,
                decisionToken,
                diagnostic
            )
        )
        {
        }
    }

    /// <summary>一次事务发布的有序事实批次；ActionId 可空，表示该批次未关联某个接纳行动。</summary>
    public sealed class BattleEventBatch
    {
        /// <summary>本场递增的发布批次 ID；用于表现串行消费和追溯。</summary>
        public long BatchId
        {
            get;
        }
        /// <summary>关联的本场接纳行动 ID；时间轴或全场批次可为空。</summary>
        public long? ActionId
        {
            get;
        }
        /// <summary>当前逻辑时间轴上的绝对 AT，不是帧数或秒。</summary>
        public long At
        {
            get;
        }
        /// <summary>按事实发生顺序保存的只读事件副本。</summary>
        public IReadOnlyList<BattleEvent> Events
        {
            get;
        }

        /// <summary>
        /// 捕获一次发布的批次身份、AT 和有序事件；构造时复制事件容器。
        /// </summary>
        internal BattleEventBatch(long batchId, long? actionId, long at, IEnumerable<BattleEvent> events,
            IEnumerable<BattleCombatFact> combatFacts = null)
        {
            BatchId = batchId;
            ActionId = actionId;
            At = at;
            Events = Frozen.Copy(events);
            CombatFacts = Frozen.Copy(combatFacts);
        }

        /// <summary>本批落地、死亡捕获和后续反应形成的完整有序事实。</summary>
        public IReadOnlyList<BattleCombatFact> CombatFacts { get; }
    }

    /// <summary>运行时一步推进或提交后的返回值；快照表示当前事实，可选批次供表现顺序消费。</summary>
    public sealed class BattleStep
    {
        /// <summary>此次步骤结束后的完整只读事实。</summary>
        public BattleViewSnapshot Snapshot
        {
            get;
        }
        /// <summary>此次步骤快照中的推进门禁。</summary>
        public BattlePhase Phase => Snapshot.Phase;
        /// <summary>此次步骤快照中的绝对逻辑 AT。</summary>
        public long At => Snapshot.At;
        /// <summary>此次步骤快照中的本场状态修订号。</summary>
        public long StateRevision => Snapshot.StateRevision;
        /// <summary>此次步骤快照中等待决策的角色 ID。</summary>
        public int? DecisionActorId => Snapshot.DecisionActorId;
        /// <summary>此次步骤快照中的有效决策令牌；不等待决策时为空。</summary>
        public long? DecisionToken => Snapshot.DecisionToken;
        /// <summary>此次步骤快照中的终局结果，未结束时为空。</summary>
        public BattleResult Result => Snapshot.Result;
        /// <summary>本次步骤新发布的事实批次；没有新事实时可为空。</summary>
        public BattleEventBatch Batch
        {
            get;
        }

        /// <summary>
        /// 组合本次快照与可选新批次；不通过表现回调继续修改事实。
        /// </summary>
        internal BattleStep(BattleViewSnapshot snapshot, BattleEventBatch batch = null)
        {
            Snapshot = snapshot;
            Batch = batch;
        }
    }

    /// <summary>一次提交的接纳结果；接纳才分配行动 ID，拒绝结果仍携带当前快照与诊断。</summary>
    public sealed class SubmitResult
    {
        /// <summary>意图是否被本次事务接纳；为假时不分配新的行动 ID。</summary>
        public bool Accepted
        {
            get;
        }
        /// <summary>拒绝原因；接纳时为 None。</summary>
        public BattleRejectCode RejectCode
        {
            get;
        }
        /// <summary>优先保留预览诊断，否则使用拒绝码默认消息。</summary>
        public string Message
        {
            get;
        }
        /// <summary>本次接纳行动分配的本场 ID；拒绝时为空。</summary>
        public long? ActionId
        {
            get;
        }
        /// <summary>提交时依据当前事实重新生成的校验和预测结果。</summary>
        public BattlePreview Preview
        {
            get;
        }
        /// <summary>提交结束后的快照与本次新发布的事实批次。</summary>
        public BattleStep Step
        {
            get;
        }

        /// <summary>
        /// 保存接纳标记、校验结果和返回步骤；只对接纳行动保留行动 ID。
        /// </summary>
        internal SubmitResult(
            bool accepted,
            BattleRejectCode code,
            BattlePreview preview,
            BattleStep step,
            long? actionId = null
        )
        {
            Accepted = accepted;
            RejectCode = code;
            Message = preview?.Message ?? BattleRejectMessages.Get(code);
            Preview = preview;
            Step = step;
            ActionId = actionId;
        }
    }

    /// <summary>开战准备失败的配置异常；用于在运行态创建前报告非法内容或组合数值。</summary>
    public sealed class BattlePreparationException : ArgumentException
    {
        /// <summary>
        /// 将含字段路径的配置诊断包装为准备异常，供调用方在开战前报告。
        /// </summary>
        public BattlePreparationException(string message) : base(message)
        {
        }
    }

    /// <summary>拒绝码的默认中文诊断投影；具体校验可提供更详细的消息。</summary>
    public static class BattleRejectMessages
    {
        /// <summary>
        /// 返回拒绝码的默认中文消息；未识别码统一使用内部错误提示。
        /// </summary>
        public static string Get(BattleRejectCode code)
        {
            switch (code)
            {
                case BattleRejectCode.None:
                    return "可执行";
                case BattleRejectCode.NotAwaitingDecision:
                    return "当前没有等待决策的角色";
                case BattleRejectCode.BattleEnded:
                    return "战斗已经结束";
                case BattleRejectCode.BattleFaulted:
                    return "战斗发生运行错误，请重置";
                case BattleRejectCode.WrongActor:
                    return "尚未轮到该角色";
                case BattleRejectCode.StaleDecisionToken:
                    return "该次决策已经失效";
                case BattleRejectCode.InvalidPoint:
                    return "坐标不合法";
                case BattleRejectCode.InvalidTarget:
                    return "请选择存活敌人或有效地面点";
                case BattleRejectCode.UnexpectedTarget:
                    return "该指令不接受此目标字段";
                case BattleRejectCode.SkillUnavailable:
                    return "角色未持有该技能";
                case BattleRejectCode.InsufficientEp:
                    return "EP不足";
                case BattleRejectCode.UnwalkablePoint:
                    return "落点或地面点不可走";
                case BattleRejectCode.IncompletePath:
                    return "无法完整到达落点";
                case BattleRejectCode.InvalidPath:
                    return "完整路径越界或穿过障碍";
                case BattleRejectCode.MovementBudgetExceeded:
                    return "实际路径超出移动预算";
                case BattleRejectCode.DestinationOccupied:
                    return "落点被存活角色占用";
                case BattleRejectCode.OutOfRange:
                    return "目标超出射程";
                case BattleRejectCode.LineOfSightBlocked:
                    return "目标被墙体遮挡";
                case BattleRejectCode.InvalidCommand:
                    return "未知指令";
                default:
                    return "战斗内部错误，请重置";
            }
        }
    }
}
