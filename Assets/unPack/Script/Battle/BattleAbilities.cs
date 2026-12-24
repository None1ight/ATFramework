using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>旧四指令使用的稳定能力 ID；只负责兼容转换，是否授予角色由 ActorDefinition.Abilities 决定。</summary>
    public static class BattleAbilityIds
    {
        /// <summary>普通攻击的稳定能力 ID。</summary>
        public const string Attack = "attack";
        /// <summary>防御的稳定能力 ID。</summary>
        public const string Defend = "defend";
        /// <summary>待机的稳定能力 ID。</summary>
        public const string Wait = "wait";
        /// <summary>火球的稳定能力 ID。</summary>
        public const string Fireball = "fireball";

        /// <summary>
        /// 将旧四指令映射到稳定能力 ID；无法识别的指令返回空值，由后续意图校验拒绝。
        /// </summary>
        internal static string FromLegacy(BattleCommandKind command)
        {
            switch (command)
            {
                case BattleCommandKind.Attack:
                    return Attack;
                case BattleCommandKind.Defend:
                    return Defend;
                case BattleCommandKind.Wait:
                    return Wait;
                case BattleCommandKind.Fireball:
                    return Fireball;
                default:
                    return null;
            }
        }

        /// <summary>
        /// 将内置能力 ID 投影回旧指令；其他 ID 统一投影为 UseAbility，保留通用能力入口。
        /// </summary>
        internal static BattleCommandKind Legacy(string id)
        {
            switch (id)
            {
                case Attack:
                    return BattleCommandKind.Attack;
                case Defend:
                    return BattleCommandKind.Defend;
                case Wait:
                    return BattleCommandKind.Wait;
                case Fireball:
                    return BattleCommandKind.Fireball;
                default:
                    return BattleCommandKind.UseAbility;
            }
        }
    }

    /// <summary>能力接收的目标形状；角色目标和地面目标使用不同意图字段。</summary>
    public enum BattleTargetKind
    {
        /// <summary>不接收外部目标字段，目标固定为行动者自身。</summary>
        Self,
        /// <summary>通过 TargetActorId 指定一个角色。</summary>
        SingleActor,
        /// <summary>通过 GroundTarget 指定圆心，以定义半径筛选角色。</summary>
        GroundCircle
    }

    /// <summary>目标关系掩码；自身与同队其他角色分开授权，可按位组合。</summary>
    [Flags]
    public enum BattleTargetRelation
    {
        /// <summary>不允许任何关系；准备阶段拒绝此空掩码。</summary>
        None = 0,
        /// <summary>同一 ActorId 的自身目标。</summary>
        Self = 1,
        /// <summary>同队且 ActorId 不同的其他角色，不包含自身。</summary>
        Ally = 2,
        /// <summary>与来源阵营不同的角色。</summary>
        Enemy = 4
    }

    /// <summary>能力的冻结目标规则；关系判断集中在 AllowsTarget，空间和存活校验由目标组件继续完成。</summary>
    public sealed class BattleTargetingDefinition
    {
        /// <summary>本能力接收的目标形状。</summary>
        public BattleTargetKind Kind
        {
            get;
        }
        /// <summary>允许的自身、友方与敌方关系组合；存活和空间条件另行判断。</summary>
        public BattleTargetRelation Relations
        {
            get;
        }
        /// <summary>从行动者到目标或地面圆心的射程，单位米；启用角色射程时不使用此值。</summary>
        public double Range
        {
            get;
        }
        /// <summary>地面圆形效果半径，单位米；不替代射程或角色占位半径。</summary>
        public double Radius
        {
            get;
        }
        /// <summary>为真时读取角色 AttackRange；用于普通攻击随角色射程变化。</summary>
        public bool UseActorAttackRange
        {
            get;
        }
        /// <summary>为真时要求行动位置到目标或圆心的静态视线畅通。</summary>
        public bool RequiresLineOfSight
        {
            get;
        }
        /// <summary>为真时要求地面目标点可走；角色移动落点仍按移动规则单独校验。</summary>
        public bool RequireWalkableGround
        {
            get;
        }

        /// <summary>
        /// 保存一项能力的目标规则；构造阶段不查询空间，合法性在准备阶段统一检查。
        /// </summary>
        public BattleTargetingDefinition(
            BattleTargetKind kind,
            BattleTargetRelation relations = BattleTargetRelation.Enemy,
            double range = 0,
            double radius = 0,
            bool useActorAttackRange = false,
            bool requiresLineOfSight = true,
            bool requireWalkableGround = true
        )
        {
            Kind = kind;
            Relations = relations;
            Range = range;
            Radius = radius;
            UseActorAttackRange = useActorAttackRange;
            RequiresLineOfSight = requiresLineOfSight;
            RequireWalkableGround = requireWalkableGround;
        }

        /// <summary>
        /// 返回本能力对指定角色采用的射程，单位米；调用方须传入有效角色定义。
        /// </summary>
        public double RangeFor(ActorDefinition actor)
        {
            return UseActorAttackRange ? actor.AttackRange : Range;
        }

        /// <summary>从当前冻结视图读取有效射程；Buff 和持续贡献已经参与属性结算，单位米。</summary>
        public double RangeFor(ActorViewSnapshot actor)
        {
            return UseActorAttackRange ? actor.Attributes.AttackRange : Range;
        }

        /// <summary>
        /// 仅判断身份和阵营：同一 ActorId 为自身，同队其他角色为友方。
        /// 存活、目标形状、射程和视线由调用方继续校验，所有关系校验共用此规则。
        /// </summary>
        /// <exception cref="ArgumentNullException">来源或目标定义为空。</exception>
        public bool AllowsTarget(ActorDefinition source, ActorDefinition target)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }
            BattleTargetRelation relation;
            if (source.ActorId == target.ActorId)
            {
                relation = BattleTargetRelation.Self;
            }
            else if (source.Team == target.Team)
            {
                relation = BattleTargetRelation.Ally;
            }
            else
            {
                relation = BattleTargetRelation.Enemy;
            }
            return (Relations & relation) != 0;
        }
    }

    /// <summary>能力的时间与蓄力代价；支持轨道 A（AT 刻度）与轨道 B（生命周期信号）双轨表达。</summary>
    public sealed class BattleTimingDefinition
    {
        /// <summary>行动结束后的基础恢复代价（AT 制为恢复基础 AT；大回合制可为 0 或信号）。</summary>
        public BattleDuration Recovery
        {
            get;
        }

        /// <summary>延迟能力的吟唱或蓄力代价（AT 制为刻度，大回合制可为 TurnEnd / RoundEnd 信号次数）。</summary>
        public BattleDuration Cast
        {
            get;
        }

        /// <summary>行动结束后的基础恢复 AT（兼容属性；非刻度模式返回 0）。</summary>
        public long RecoveryAt => Recovery.Mode == BattleDurationMode.TimelineTicks ? Recovery.Amount : 0;

        /// <summary>延迟能力的基础吟唱 AT（兼容属性；非刻度模式返回 0）。</summary>
        public long CastAt => Cast.Mode == BattleDurationMode.TimelineTicks ? Cast.Amount : 0;

        /// <summary>为真时先安排吟唱或蓄力等待落地；正数 Cast 自动启用延迟，零时长也可显式延迟。</summary>
        public bool IsDelayed
        {
            get;
        }

        /// <summary>
        /// 记录基础 AT 时间代价；正吟唱时间自动标记为延迟能力，合法区间由准备阶段检查。
        /// </summary>
        public BattleTimingDefinition(long recoveryAt, long castAt = 0, bool delayed = false)
            : this(BattleDuration.FromTicks(recoveryAt), BattleDuration.FromTicks(castAt), delayed)
        {
        }

        /// <summary>
        /// 使用广义双轨寿命描述记录恢复与吟唱代价；非零 Cast 自动标记为延迟能力。
        /// </summary>
        public BattleTimingDefinition(BattleDuration recovery, BattleDuration cast, bool delayed = false)
        {
            Recovery = recovery;
            Cast = cast;
            IsDelayed = delayed || cast.Amount > 0;
        }
    }

    /// <summary>兼容旧标量入口的效果定义；内置输入规范化为类型化 Spec，自定义旧输入仍由 handler 校验和计算。</summary>
    public sealed class BattleEffectDefinition
    {
        /// <summary>本注册表内唯一的稳定效果 ID，用于选择处理器。</summary>
        public string EffectId
        {
            get;
        }
        /// <summary>未乘状态层数的固定数量；由对应效果类型决定伤害或治疗语义。</summary>
        public int Amount
        {
            get;
        }
        /// <summary>攻击属性倍率的非负分子；乘法使用长整数，除法按整数截断。</summary>
        public int Numerator
        {
            get;
        }
        /// <summary>攻击属性倍率的正分母；准备阶段拒绝零或负值。</summary>
        public int Denominator
        {
            get;
        }
        /// <summary>本场状态目录中的稳定定义 ID，与一次施加产生的实例编号不同。</summary>
        public string StatusId
        {
            get;
        }
        /// <summary>本次效果或状态实例的层数；必须为正，状态上限由对应定义约束。</summary>
        public int Stacks
        {
            get;
        }
        /// <summary>内置旧输入已转成 Spec；旧自定义标量输入为空，由 legacy handler 适配。</summary>
        public BattleEffectSpec Spec
        {
            get;
        }
        /// <summary>标记是否通过旧标量构造器创建；适配器据此保留旧字段校验，不表示内置效果。</summary>
        internal bool IsLegacyDefinition
        {
            get;
        }
        /// <summary>旧标量构造器提取的过渡参数包；新宿主参数化路径下为空，数值统一来自宿主 BattleEffectParameters。</summary>
        internal BattleEffectParameters InlineParameters
        {
            get;
        }
        /// <summary>标记旧标量构造时是否检测到非法负数量或非正分母，供准备阶段按既有路径拒绝。</summary>
        internal bool HasInvalidLegacyScale
        {
            get;
        }

        /// <summary>
        /// 保存旧标量配置，并为内置 ID 创建对应纯行为 Spec 与过渡参数包；此处不校验 schema，准备阶段负责拒绝非法内容。
        /// </summary>
        public BattleEffectDefinition(
            string effectId,
            int amount = 0,
            int numerator = 1,
            int denominator = 1,
            string statusId = null,
            int stacks = 1
        )
        {
            EffectId = effectId;
            Amount = amount;
            Numerator = numerator;
            Denominator = denominator;
            StatusId = statusId;
            Stacks = stacks;
            IsLegacyDefinition = true;
            Spec = BattleBuiltInEffectSpecs.FromLegacy(this);
            InlineParameters = BattleBuiltInEffectSpecs.LegacyParameters(
                effectId,
                amount,
                numerator,
                denominator,
                stacks,
                out var invalidScale
            );
            HasInvalidLegacyScale = invalidScale;
        }

        /// <summary>
        /// 保存类型化 Spec 并生成兼容标量投影；自定义 Spec 的专用字段仍仅保存在 Spec 中。
        /// </summary>
        private BattleEffectDefinition(BattleEffectSpec spec)
        {
            Spec = spec ?? throw new ArgumentNullException(nameof(spec));
            EffectId = spec.EffectId;
            BattleBuiltInEffectSpecs.Project(
                spec,
                out var amount,
                out var numerator,
                out var denominator,
                out var statusId,
                out var stacks
            );
            Amount = amount;
            Numerator = numerator;
            Denominator = denominator;
            StatusId = statusId;
            Stacks = stacks;
        }

        // 使用命名工厂，避免新增构造器重载导致旧 new BattleEffectDefinition(null) 调用歧义。
        /// <summary>
        /// 通过命名工厂接入类型化效果，避免改变旧空值构造调用的重载解析；Spec 必须非空且保持不可变。
        /// </summary>
        public static BattleEffectDefinition FromSpec(BattleEffectSpec spec)
        {
            return new BattleEffectDefinition(spec);
        }

        /// <summary>
        /// 创建内置物理伤害配置；固定值和攻击倍率交给同一类型化处理器计算。
        /// </summary>
        public static BattleEffectDefinition PhysicalDamage(int amount = 0, int numerator = 1, int denominator = 1)
        {
            return new BattleEffectDefinition(BattleEffectIds.PhysicalDamage, amount, numerator, denominator);
        }

        /// <summary>
        /// 创建内置魔法伤害配置；固定值和魔攻倍率交给同一类型化处理器计算。
        /// </summary>
        public static BattleEffectDefinition MagicDamage(int amount = 0, int numerator = 1, int denominator = 1)
        {
            return new BattleEffectDefinition(BattleEffectIds.MagicDamage, amount, numerator, denominator);
        }

        /// <summary>
        /// 创建忽略双防与防御姿态的固定伤害配置；允许零伤害。
        /// </summary>
        public static BattleEffectDefinition DirectDamage(int amount)
        {
            return new BattleEffectDefinition(BattleEffectIds.DirectDamage, amount);
        }

        /// <summary>
        /// 创建固定治疗量配置；实际恢复量由运行时限制到缺失 HP。
        /// </summary>
        public static BattleEffectDefinition Heal(int amount)
        {
            return new BattleEffectDefinition(BattleEffectIds.Heal, amount);
        }

        /// <summary>
        /// 创建进入防御姿态的配置，不立即写入角色状态。
        /// </summary>
        public static BattleEffectDefinition Defend()
        {
            return new BattleEffectDefinition(BattleEffectIds.Defend);
        }

        /// <summary>
        /// 创建状态施加配置；引用的状态 ID 与层数上限在准备阶段统一校验。
        /// </summary>
        public static BattleEffectDefinition ApplyStatus(string statusId, int stacks = 1)
        {
            return new BattleEffectDefinition(BattleEffectIds.ApplyStatus, statusId: statusId, stacks: stacks);
        }
    }

    /// <summary>一项能力的冻结配置；拥有目标、时间与有序效果列表，进入目录不代表已授予任何角色。</summary>
    public sealed class BattleAbilityDefinition
    {
        /// <summary>本场能力目录中的稳定 ID；须同时在角色授权列表中才可使用。</summary>
        public string AbilityId
        {
            get;
        }
        /// <summary>展示名称；不参与身份识别或规则分支。</summary>
        public string DisplayName
        {
            get;
        }
        /// <summary>能力的冻结目标规则，由目标组件校验关系与空间条件。</summary>
        public BattleTargetingDefinition Targeting
        {
            get;
        }
        /// <summary>能力的基础 AT 代价，由提交阶段结合移动和角色速度折算。</summary>
        public BattleTimingDefinition Timing
        {
            get;
        }
        /// <summary>按配置顺序执行的效果只读副本；列表中的自定义 Spec 仍须遵守不可变契约。</summary>
        public IReadOnlyList<BattleEffectDefinition> Effects
        {
            get;
        }
        /// <summary>接纳行动时扣除的非负 EP；预览只报告代价。</summary>
        public int EpCost
        {
            get;
        }
        /// <summary>供表现层选择动画或特效的键；缺省为 AbilityId，不决定战斗结果。</summary>
        public string PresentationKey
        {
            get;
        }
        /// <summary>本技能持有的不可变效果数值参数包；纯行为 Effect Spec 从此读取基础值、万分比倍率与层数。</summary>
        public BattleEffectParameters Parameters
        {
            get;
        }

        /// <summary>
        /// 保存能力配置并复制效果列表；构造不授予角色技能，跨目录引用和数值由准备校验确认。
        /// </summary>
        public BattleAbilityDefinition(
            string abilityId,
            string displayName,
            BattleTargetingDefinition targeting,
            BattleTimingDefinition timing,
            IEnumerable<BattleEffectDefinition> effects,
            int epCost = 0,
            string presentationKey = null,
            BattleEffectParameters parameters = null
        )
        {
            AbilityId = abilityId;
            DisplayName = displayName ?? "";
            Targeting = targeting;
            Timing = timing;
            Effects = Frozen.Copy(effects);
            EpCost = epCost;
            PresentationKey = presentationKey ?? abilityId;
            Parameters = parameters ?? BattleEffectParameters.Empty;
        }
    }

    /// <summary>按逻辑 AT 调度的有限周期状态定义；每次施加创建独立实例，不隐含刷新或合并规则。</summary>
    public sealed class BattleStatusDefinition
    {
        /// <summary>本场状态目录中的稳定定义 ID，与一次施加产生的实例编号不同。</summary>
        public string StatusId
        {
            get;
        }
        /// <summary>展示名称；不参与身份识别或规则分支。</summary>
        public string DisplayName
        {
            get;
        }
        /// <summary>相邻周期的逻辑 AT 间隔；状态调度使用此值，不再按角色速度折算。</summary>
        public long IntervalAt
        {
            get;
        }
        /// <summary>每个新状态实例的总周期次数，必须为有限正数。</summary>
        public int TickCount
        {
            get;
        }
        /// <summary>单个状态实例允许的最大层数；多次施加仍创建独立实例。</summary>
        public int MaxStacks
        {
            get;
        }
        /// <summary>每次周期按顺序执行的效果只读副本；禁止再次施加状态形成无界工作链。</summary>
        public IReadOnlyList<BattleEffectDefinition> TickEffects
        {
            get;
        }
        /// <summary>状态周期效果使用的不可变宿主数值参数包（将于 Phase 4 随旧状态体系一并收拢至 Buff）。</summary>
        public BattleEffectParameters TickParameters
        {
            get;
        }

        /// <summary>
        /// 保存有限周期定义并复制效果列表；间隔、次数、层数及引用由开战准备阶段校验。
        /// </summary>
        public BattleStatusDefinition(
            string statusId,
            string displayName,
            long intervalAt,
            int tickCount,
            IEnumerable<BattleEffectDefinition> tickEffects,
            int maxStacks = 1,
            BattleEffectParameters tickParameters = null
        )
        {
            StatusId = statusId;
            DisplayName = displayName ?? "";
            IntervalAt = intervalAt;
            TickCount = tickCount;
            MaxStacks = maxStacks;
            TickEffects = Frozen.Copy(tickEffects);
            TickParameters = tickParameters ?? BattleEffectParameters.Empty;
        }
    }

    /// <summary>一次状态实例的只读观察值；记录本场实例编号、目标和剩余周期，不作为可写运行态使用。</summary>
    public sealed class BattleStatusSnapshot
    {
        /// <summary>本场每次施加产生的状态实例编号；不同施加可共享 StatusId，但实例编号不同。</summary>
        public long InstanceId
        {
            get;
        }
        /// <summary>本场状态目录中的稳定定义 ID，与一次施加产生的实例编号不同。</summary>
        public string StatusId
        {
            get;
        }
        /// <summary>本场效果来源角色 ID；状态周期可在来源死亡后继续引用它。</summary>
        public int SourceActorId
        {
            get;
        }
        /// <summary>本场目标角色 ID，不是角色集合下标。</summary>
        public int TargetActorId
        {
            get;
        }
        /// <summary>本次效果或状态实例的层数；必须为正，状态上限由对应定义约束。</summary>
        public int Stacks
        {
            get;
        }
        /// <summary>本实例被施加的绝对逻辑 AT。</summary>
        public long AppliedAt
        {
            get;
        }
        /// <summary>下一跳的绝对逻辑 AT；为空表示没有待执行的下一跳。</summary>
        public long? NextTickAt
        {
            get;
        }
        /// <summary>本实例末跳对应的绝对逻辑 AT；末跳结算后才移除仍存在的实例。</summary>
        public long ExpiresAt
        {
            get;
        }
        /// <summary>快照时尚未执行的周期次数，不包含已完成的跳数。</summary>
        public int RemainingTicks
        {
            get;
        }

        /// <summary>
        /// 捕获单个状态实例的当前调度信息；字段由状态组件提供，不保留可写状态引用。
        /// </summary>
        internal BattleStatusSnapshot(
            long instanceId,
            string statusId,
            int sourceActorId,
            int targetActorId,
            int stacks,
            long appliedAt,
            long? nextTickAt,
            long expiresAt,
            int remainingTicks
        )
        {
            InstanceId = instanceId;
            StatusId = statusId;
            SourceActorId = sourceActorId;
            TargetActorId = targetActorId;
            Stacks = stacks;
            AppliedAt = appliedAt;
            NextTickAt = nextTickAt;
            ExpiresAt = expiresAt;
            RemainingTicks = remainingTicks;
        }
    }

    /// <summary>将旧四指令规则转换为通用能力目录；运行时统一通过效果处理器执行。</summary>
    public static class BattleBuiltInAbilities
    {
        /// <summary>
        /// 按给定本场规则生成旧四指令的通用能力定义；未传规则时使用默认规则，不授予任何角色。
        /// </summary>
        public static IReadOnlyList<BattleAbilityDefinition> Create(BattleRules rules = null)
        {
            rules = rules ?? new BattleRules();
            var self = new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self);
            return Frozen.Copy(
                new[]
                {
                    new BattleAbilityDefinition(
                    BattleAbilityIds.Attack,
                    "攻击",
                    new BattleTargetingDefinition(BattleTargetKind.SingleActor, useActorAttackRange: true),
                    new BattleTimingDefinition(rules.AttackRecovery),
                    new[] { BattleEffectDefinition.FromSpec(new BattlePhysicalDamageSpec()) }
                ),
                    new BattleAbilityDefinition(
                    BattleAbilityIds.Defend,
                    "防御",
                    self,
                    new BattleTimingDefinition(rules.DefendRecovery),
                    new[] { BattleEffectDefinition.FromSpec(new BattleDefendSpec()) }
                ),
                    new BattleAbilityDefinition(
                    BattleAbilityIds.Wait,
                    "待机",
                    self,
                    new BattleTimingDefinition(rules.WaitRecovery),
                    Array.Empty<BattleEffectDefinition>()
                ),
                    new BattleAbilityDefinition(
                    BattleAbilityIds.Fireball,
                    "火球",
                    new BattleTargetingDefinition(
                        BattleTargetKind.GroundCircle,
                        range: rules.FireballRange,
                        radius: rules.FireballRadius
                    ),
                    new BattleTimingDefinition(rules.FireballRecovery, rules.FireballCast, true),
                    new[] { BattleEffectDefinition.FromSpec(new BattleMagicDamageSpec()) },
                    rules.FireballEp,
                    parameters: new BattleEffectParameters(
                        baseValue: rules.FireballBaseDamage,
                        scaleBp: rules.FireballMagicDenominator > 0 && rules.FireballMagicNumerator >= 0
                            ? BattleEffectParameters.ToScaleBp(rules.FireballMagicNumerator, rules.FireballMagicDenominator)
                            : -1
                    )
                )
                }
            );
        }
    }

    /// <summary>内置效果的稳定注册 ID；与精确 Spec 类型配对，不作为能力授权 ID 使用。</summary>
    public static class BattleEffectIds
    {
        /// <summary>物理伤害处理器 ID。</summary>
        public const string PhysicalDamage = "physical-damage";
        /// <summary>魔法伤害处理器 ID。</summary>
        public const string MagicDamage = "magic-damage";
        /// <summary>固定直接伤害处理器 ID。</summary>
        public const string DirectDamage = "direct-damage";
        /// <summary>治疗处理器 ID。</summary>
        public const string Heal = "heal";
        /// <summary>防御姿态处理器 ID。</summary>
        public const string Defend = "defend";
        /// <summary>施加有限状态处理器 ID。</summary>
        public const string ApplyStatus = "apply-status";
    }

    /// <summary>交给效果处理器的只读本步输入；来源、目标和状态均为快照，状态写入与事件发布属于本场事务。</summary>
    public sealed class BattleEffectContext
    {
        /// <summary>本次公式计算的来源角色快照；状态周期可能读取已经死亡的来源。</summary>
        public ActorViewSnapshot Source
        {
            get;
        }
        /// <summary>本次公式计算的唯一允许目标快照；处理器不能跨目标返回写入请求。</summary>
        public ActorViewSnapshot Target
        {
            get;
        }
        /// <summary>本场冻结规则，供防御除数等公式读取。</summary>
        public BattleRules Rules
        {
            get;
        }
        /// <summary>触发效果的能力 ID；状态周期允许没有能力 ID。</summary>
        public string AbilityId
        {
            get;
        }
        /// <summary>当前逻辑时间轴上的绝对 AT，不是帧数或秒。</summary>
        public long At
        {
            get;
        }
        /// <summary>触发本次周期的状态实例快照；直接能力效果时为空。</summary>
        public BattleStatusSnapshot Status
        {
            get;
        }

        /// <summary>驱动当前反应的已落地只读事实；普通能力及周期调用为空。</summary>
        public BattleCombatFact Trigger { get; }

        /// <summary>当前宿主（技能、Buff 施加/周期、反应规则）注入的不可变数值参数包。</summary>
        public BattleEffectParameters Parameters { get; }

        /// <summary>
        /// 由效果组件组装一次公式调用的只读输入；处理器不得缓存这些快照或上下文。
        /// </summary>
        internal BattleEffectContext(
            ActorViewSnapshot source,
            ActorViewSnapshot target,
            BattleRules rules,
            string abilityId,
            long at,
            BattleStatusSnapshot status = null,
            BattleCombatFact trigger = null,
            BattleEffectParameters parameters = null
        )
        {
            Source = source;
            Target = target;
            Rules = rules;
            AbilityId = abilityId;
            At = at;
            Status = status;
            Trigger = trigger;
            Parameters = parameters ?? BattleEffectParameters.Empty;
        }
    }

    /// <summary>处理器返回的受控写入请求；运行时校验目标与数量后应用，构造结果本身不修改战斗。</summary>
    public abstract class BattleEffectOutcome
    {
        /// <summary>结算器填入的不可外部构造的因果上下文，跟随结果跨波次传递。</summary>
        internal BattleOutcomeOrigin Origin;
        /// <summary>本场目标角色 ID，不是角色集合下标。</summary>
        public int TargetActorId
        {
            get;
        }

        /// <summary>
        /// 只记录结果应作用的本场角色 ID；运行时在应用前确认它等于当前效果目标。
        /// </summary>
        protected BattleEffectOutcome(int targetActorId)
        {
            TargetActorId = targetActorId;
        }
    }

    /// <summary>对指定目标的伤害请求；最终 HP 下界由运行时裁剪，Amount 可大于目标剩余 HP。</summary>
    public sealed class BattleDamageOutcome : BattleEffectOutcome
    {
        /// <summary>处理器请求的非负伤害量；HP 实际减少量可因零下界裁剪而更小。</summary>
        public int Amount
        {
            get;
        }

        /// <summary>
        /// 记录伤害请求；数量和目标合法性由运行时应用前统一检查。
        /// </summary>
        public BattleDamageOutcome(int targetActorId, int amount) : base(targetActorId)
        {
            Amount = amount;
        }
    }

    /// <summary>对指定目标的治疗请求；运行时限制到缺失 HP，且当前版本不支持复活。</summary>
    public sealed class BattleHealOutcome : BattleEffectOutcome
    {
        /// <summary>处理器请求的非负治疗量，尚未裁剪到目标缺失 HP。</summary>
        public int Amount
        {
            get;
        }

        /// <summary>
        /// 记录治疗请求；不会立即改变 HP，也不表示支持复活。
        /// </summary>
        public BattleHealOutcome(int targetActorId, int amount) : base(targetActorId)
        {
            Amount = amount;
        }
    }

    /// <summary>对指定目标的防御姿态请求；姿态的实际写入与后续失效由运行时负责。</summary>
    public sealed class BattleDefenseOutcome : BattleEffectOutcome
    {
        /// <summary>请求写入的防御姿态；默认为进入防御。</summary>
        public bool Defending
        {
            get;
        }

        /// <summary>
        /// 记录防御姿态请求；运行时负责写入并发布事实。
        /// </summary>
        public BattleDefenseOutcome(int targetActorId, bool defending = true) : base(targetActorId)
        {
            Defending = defending;
        }
    }

    /// <summary>对指定目标施加有限状态的请求；引用本场状态目录，并由运行时创建独立实例。</summary>
    public sealed class BattleApplyStatusOutcome : BattleEffectOutcome
    {
        /// <summary>本场状态目录中的稳定定义 ID，与一次施加产生的实例编号不同。</summary>
        public string StatusId
        {
            get;
        }
        /// <summary>本次效果或状态实例的层数；必须为正，状态上限由对应定义约束。</summary>
        public int Stacks
        {
            get;
        }

        /// <summary>
        /// 记录对目录状态的一次施加请求；运行时按层数创建独立状态实例。
        /// </summary>
        public BattleApplyStatusOutcome(int targetActorId, string statusId, int stacks = 1) : base(targetActorId)
        {
            StatusId = statusId;
            Stacks = stacks;
        }
    }

    /// <summary>旧标量效果扩展端口；实现须无状态、无副作用，不得保留上下文，兼容适配后参与预览与提交。</summary>
    public interface IBattleEffectHandler
    {
        /// <summary>此旧处理器唯一负责的稳定效果 ID；由注册表按序号无关的字符串精确匹配。</summary>
        string EffectId
        {
            get;
        }

        /// <summary>
        /// 准备阶段校验旧标量 schema；非法配置须抛出 BattlePreparationException，不读取或修改战斗状态。
        /// </summary>
        void Validate(BattleEffectDefinition effect);

        /// <summary>
        /// 根据只读输入计算受控结果；必须无状态、无副作用，所有结果只能指向 context.Target。
        /// </summary>
        IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect);
    }

    /// <summary>构造时复制并固定效果 ID 与精确 Spec 类型映射；处理器实例仍由调用方提供，须遵守无状态契约。</summary>
    public sealed class BattleEffectRegistry
    {
        /// <summary>按序数比较固定的效果 ID 到适配处理器映射；仅构造期间添加，运行中不暴露写入口。</summary>
        private readonly Dictionary<string, IBattleEffectHandler> _handlers = new Dictionary<string, IBattleEffectHandler>(
            StringComparer.Ordinal
        );
        /// <summary>Spec 精确类型到效果 ID 的反向唯一性索引；不以基类或可赋值关系分派。</summary>
        private readonly Dictionary<Type, string> _specTypes = new Dictionary<Type, string>();

        /// <summary>按精确类型保存已排序的只读后处理列表；只在构造期装配。</summary>
        private readonly Dictionary<Type, IReadOnlyList<BattleEffectPostProcessorRegistration>> _postProcessors
            = new Dictionary<Type, IReadOnlyList<BattleEffectPostProcessorRegistration>>();

        /// <summary>
        /// 先注册可选内置处理器，再适配旧 handler；重复或非法 ID 会在构造时失败，实例本身不被复制。
        /// </summary>
        public BattleEffectRegistry(
            IEnumerable<IBattleEffectHandler> handlers = null,
            bool includeBuiltIns = true,
            IEnumerable<BattleEffectPostProcessorRegistration> postProcessors = null
        )
        {
            if (includeBuiltIns)
            {
                foreach (var registration in BattleBuiltInEffectProcessors.Create())
                {
                    Add(registration);
                }
            }

            if (handlers != null)
            {
                foreach (var handler in handlers)
                {
                    AddLegacy(handler);
                }
            }

            AddPostProcessors(postProcessors);
        }

        /// <summary>
        /// 在旧 handler 和内置注册完成后加入类型化处理器；ID 或 Spec 类型冲突时准备失败。
        /// </summary>
        public static BattleEffectRegistry CreateWithProcessors(
            IEnumerable<BattleEffectProcessorRegistration> processors,
            IEnumerable<IBattleEffectHandler> handlers = null,
            bool includeBuiltIns = true,
            IEnumerable<BattleEffectPostProcessorRegistration> postProcessors = null
        )
        {
            var registry = new BattleEffectRegistry(handlers, includeBuiltIns);
            if (processors != null)
            {
                foreach (var registration in processors)
                {
                    registry.Add(registration);
                }
            }

            registry.AddPostProcessors(postProcessors);
            return registry;
        }

        /// <summary>构造期间复制并排序全部后处理绑定；缺少默认公式或重复身份立即准备失败。</summary>
        private void AddPostProcessors(IEnumerable<BattleEffectPostProcessorRegistration> registrations)
        {
            if (registrations == null)
            {
                return;
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var groups = new Dictionary<Type, List<BattleEffectPostProcessorRegistration>>();
            foreach (var registration in registrations)
            {
                if (registration == null || !ids.Add(registration.ProcessorId))
                {
                    throw new BattlePreparationException("EffectRegistry: 后处理器为空或 ID 重复");
                }

                var typed = _specTypes.TryGetValue(registration.SpecType, out var effectId)
                    && effectId == registration.EffectId;
                var legacy = _handlers.ContainsKey(registration.EffectId)
                    && !_specTypes.ContainsValue(registration.EffectId)
                    && BattleBuiltInEffectSpecs.BuiltInType(registration.EffectId) == registration.SpecType;
                if (!typed && !legacy)
                {
                    throw new BattlePreparationException("EffectPostProcessor[" + registration.ProcessorId
                        + "]: 缺少 ID 与精确 Spec 类型匹配的默认处理器");
                }

                if (!groups.TryGetValue(registration.SpecType, out var group))
                {
                    group = new List<BattleEffectPostProcessorRegistration>();
                    groups.Add(registration.SpecType, group);
                }

                group.Add(registration);
            }

            foreach (var group in groups)
            {
                group.Value.Sort((left, right) =>
                {
                    var priority = right.Priority.CompareTo(left.Priority);
                    return priority != 0 ? priority : StringComparer.Ordinal.Compare(left.ProcessorId, right.ProcessorId);
                });
                _postProcessors.Add(group.Key, group.Value.AsReadOnly());
            }
        }

        /// <summary>先校验默认公式，再校验类型及 Key 匹配的后处理配置。</summary>
        internal void Validate(BattleEffectDefinition effect)
        {
            Get(effect.EffectId).Validate(effect);
            foreach (var registration in PostProcessorsFor(effect))
            {
                try
                {
                    if (registration.Matches(effect))
                    {
                        registration.Validate(effect);
                    }
                }
                catch (Exception exception)
                {
                    throw new BattlePreparationException("EffectPostProcessor[" + registration.ProcessorId + "]: " + exception.Message);
                }
            }
        }

        /// <summary>仅查询精确 Spec 类型；没有 Spec 的自定义旧标量输入继续使用原路径。</summary>
        internal IReadOnlyList<BattleEffectPostProcessorRegistration> PostProcessorsFor(BattleEffectDefinition effect)
        {
            return effect.Spec != null && _postProcessors.TryGetValue(effect.Spec.GetType(), out var registrations)
                ? registrations : Array.Empty<BattleEffectPostProcessorRegistration>();
        }

        /// <summary>
        /// 加入一条类型化绑定，并同时检查 ID 与精确 Spec 类型唯一性；仅构造期间调用。
        /// </summary>
        private void Add(BattleEffectProcessorRegistration registration)
        {
            if (registration == null || _handlers.ContainsKey(registration.EffectId) || _specTypes.ContainsKey(registration.SpecType))
            {
                throw new BattlePreparationException("EffectRegistry: Processor ID 或 Spec 类型重复/非法");
            }

            _handlers.Add(registration.EffectId, registration.Handler);
            _specTypes.Add(registration.SpecType, registration.EffectId);
        }

        /// <summary>
        /// 检查旧 handler 的稳定 ID 并套用兼容适配器；旧处理器实例仍须自行遵守无状态契约。
        /// </summary>
        private void AddLegacy(IBattleEffectHandler handler)
        {
            if (handler == null || !BattleContentValidator.ValidId(handler.EffectId) || _handlers.ContainsKey(handler.EffectId))
            {
                throw new BattlePreparationException("EffectRegistry: 处理器 ID 非法或重复");
            }

            _handlers.Add(handler.EffectId, new BattleLegacyEffectHandlerAdapter(handler));
        }

        /// <summary>
        /// 返回已经在构造阶段固定映射的当前注册表；不复制或冻结处理器对象的内部状态。
        /// </summary>
        public BattleEffectRegistry Freeze()
        {
            return this;
        }

        /// <summary>
        /// 按稳定 ID 检查注册映射是否存在；空 ID 返回假。
        /// </summary>
        public bool Contains(string effectId)
        {
            return effectId != null && _handlers.ContainsKey(effectId);
        }

        /// <summary>
        /// 返回指定 ID 的已注册处理器；空 ID 或缺失绑定抛出准备异常。
        /// </summary>
        internal IBattleEffectHandler Get(string effectId)
        {
            if (effectId == null || !_handlers.TryGetValue(effectId, out var handler))
            {
                throw new BattlePreparationException("Effects[" + effectId + "]: 缺少处理器");
            }

            return handler;
        }
    }

    /// <summary>开战前的内容校验入口；拒绝非法引用、无界状态链和 AT 或效果数量溢出，不修改战斗事实。</summary>
    internal static class BattleContentValidator
    {
        /// <summary>单个能力或状态定义可携带的效果数上限，用于限制一次配置展开规模。</summary>
        internal const int MaxEffectsPerDefinition = 32;
        /// <summary>一次结算可接受的受控效果结果数上限，用于阻止扩展产生无界结果。</summary>
        internal const int MaxOutcomesPerStep = 256;
        /// <summary>单个角色同时持有的状态实例数上限；相同 StatusId 的独立施加分别计数。</summary>
        internal const int MaxStatusesPerActor = 32;
        /// <summary>单个状态定义允许的周期次数上限，限制有限调度工作量。</summary>
        internal const int MaxStatusTicks = 10000;

        /// <summary>
        /// 检查稳定内容 ID：非空、最多 96 字符，且仅含字母、数字、点、连字符或下划线。
        /// </summary>
        internal static bool ValidId(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 96)
            {
                return false;
            }

            foreach (var c in id)
            {
                if (!(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_'))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// 开战前校验能力与状态目录、角色授权和数值组合上界；任何非法内容均在创建运行态前拒绝。
        /// </summary>
        internal static void Validate(BattleDefinition definition, BattleEffectRegistry registry)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var ability in definition.Abilities)
            {
                Check(
                    ability != null && ValidId(ability.AbilityId) && ids.Add(ability.AbilityId),
                    "Abilities: ID 非法或重复"
                );
                Check(
                    ability.Targeting != null && ability.Timing != null,
                    "Abilities[" + ability.AbilityId + "]: 缺少目标或时间定义"
                );
                var target = ability.Targeting;
                var timing = ability.Timing;
                Check(
                    Enum.IsDefined(typeof(BattleTargetKind), target.Kind)
                        && target.Relations != BattleTargetRelation.None
                        && (target.Relations
                        & ~(BattleTargetRelation.Self | BattleTargetRelation.Ally | BattleTargetRelation.Enemy))
                        == 0,
                    "Abilities[" + ability.AbilityId + "].Targeting: 非法目标类型或关系"
                );
                Check(
                    target.Kind != BattleTargetKind.Self || (target.Relations & BattleTargetRelation.Self) != 0,
                    "Abilities[" + ability.AbilityId + "].Targeting: Self 必须允许自身"
                );
                Check(
                    FiniteDistance(target.Range) && FiniteDistance(target.Radius),
                    "Abilities[" + ability.AbilityId + "].Targeting: 非法射程或半径"
                );
                Check(
                    timing.RecoveryAt >= 0 && timing.CastAt >= 0
                        && timing.RecoveryAt <= long.MaxValue / BattleRuleConstants.SpeedReference
                        && timing.CastAt <= long.MaxValue / BattleRuleConstants.SpeedReference
                        && ability.EpCost >= 0,
                    "Abilities[" + ability.AbilityId + "].Timing/EpCost: 非法代价"
                );
                ValidateEffects(ability.Effects, ability.Parameters, definition, registry, "Abilities[" + ability.AbilityId + "]");
            }

            var statusIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var status in definition.Statuses)
            {
                Check(
                    status != null && ValidId(status.StatusId) && statusIds.Add(status.StatusId),
                    "Statuses: ID 非法或重复"
                );
                Check(
                    status.IntervalAt > 0 && status.TickCount > 0 && status.TickCount <= MaxStatusTicks && status.MaxStacks > 0,
                    "Statuses[" + status.StatusId + "]: 周期、次数或层数非法"
                );
                try
                {
                    _ = checked(status.IntervalAt * status.TickCount);
                }
                catch (OverflowException)
                {
                    throw new BattlePreparationException("Statuses[" + status.StatusId + "]: 到期 AT 溢出");
                }

                ValidateEffects(status.TickEffects, status.TickParameters, definition, registry, "Statuses[" + status.StatusId + "]");
                for (var actorIndex = 0; actorIndex < definition.Actors.Count; actorIndex++)
                {
                    foreach (var effect in status.TickEffects)
                    {
                        ValidateMaximumAmount(
                            effect,
                            status.TickParameters,
                            definition.Actors[actorIndex],
                            status.MaxStacks,
                            "Statuses[" + status.StatusId + "].TickEffects[" + effect.EffectId + "]",
                            "Actors[" + actorIndex + "]"
                        );
                    }
                }
            }

            // 仅支持有限周期工作，不允许状态再次施加状态而形成无界工作链。
            foreach (var status in definition.Statuses)
            {
                foreach (var effect in status.TickEffects)
                {
                    Check(
                        effect.EffectId != BattleEffectIds.ApplyStatus,
                        "Statuses[" + status.StatusId + "]: 周期效果不能再次施加状态"
                    );
                }
            }

            for (var actorIndex = 0; actorIndex < definition.Actors.Count; actorIndex++)
            {
                var actor = definition.Actors[actorIndex];
                // 与基础属性校验保持相同的数组下标路径，ActorId 不是配置集合下标。
                var actorPath = "Actors[" + actorIndex + "]";
                var granted = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in actor.Abilities)
                {
                    Check(id != null && ids.Contains(id) && granted.Add(id), actorPath + ".Abilities: 技能缺失或重复");
                    var ability = definition.GetAbility(id);
                    var movement = (long)Math.Ceiling(actor.MovementBudget * definition.Rules.MovementAtPerMetre);
                    try
                    {
                        var recovery = BattleRuntime.SpeedAdjusted(
                            checked(ability.Timing.RecoveryAt + movement),
                            actor.Speed
                        );
                        var cast = ability.Timing.IsDelayed ? BattleRuntime.SpeedAdjusted(
                            ability.Timing.CastAt,
                            actor.Speed
                        ) : 0;
                        _ = checked(recovery + cast);
                        foreach (var effect in ability.Effects)
                        {
                            ValidateMaximumAmount(
                                effect,
                                ability.Parameters,
                                actor,
                                1,
                                "Abilities[" + ability.AbilityId + "].Effects[" + effect.EffectId + "]",
                                actorPath
                            );
                        }
                    }
                    catch (OverflowException)
                    {
                        throw new BattlePreparationException(
                            actorPath + ".Abilities[" + ability.AbilityId + "]: 组合 AT 溢出"
                        );
                    }
                }
            }
        }

        /// <summary>
        /// 按定义顺序校验效果 ID、处理器 schema 和状态引用；保留准备异常并为其他异常补充配置路径。
        /// </summary>
        private static void ValidateEffects(
            IReadOnlyList<BattleEffectDefinition> effects,
            BattleEffectParameters hostParameters,
            BattleDefinition definition,
            BattleEffectRegistry registry,
            string path
        )
        {
            Check(effects.Count <= MaxEffectsPerDefinition, path + ".Effects: 超出有界效果数量");
            foreach (var effect in effects)
            {
                Check(effect != null && ValidId(effect.EffectId), path + ".Effects: 非法效果 ID");
                try
                {
                    Check(!(effect.Spec is BattleEventAmountSpec), path + ".Effects: 实际损血比例效果仅供反应使用");
                    registry.Validate(effect);
                    BattleEffectAmounts.ValidateHostParameters(effect, hostParameters, path + ".Effects[" + effect.EffectId + "]");
                }
                catch (BattlePreparationException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    throw new BattlePreparationException(
                        path + ".Effects[" + effect.EffectId + "]: schema 校验失败: " + exception.Message
                    );
                }

                if (effect.EffectId == BattleEffectIds.ApplyStatus)
                {
                    BattleStatusDefinition found = null;
                    foreach (var status in definition.Statuses)
                    {
                        if (status != null && status.StatusId == effect.StatusId)
                        {
                            found = status;
                        }
                    }

                    Check(found != null && effect.Stacks <= found.MaxStacks, path + ".Effects: 状态缺失或层数超限");
                }
            }
        }

        /// <summary>
        /// 以零防御求内置数量上界，再乘最大状态层数检查 Int32 溢出；未知公式不在此估算，运行时仍校验结果。
        /// </summary>
        private static void ValidateMaximumAmount(
            BattleEffectDefinition effect,
            BattleEffectParameters hostParameters,
            ActorDefinition source,
            int stacks,
            string effectPath,
            string actorPath
        )
        {
            string path;
            if (effect.Spec is BattleMagicDamageSpec)
            {
                path = actorPath + ".MagicAttack / " + effectPath;
            }
            else if (effect.Spec is BattlePhysicalDamageSpec)
            {
                path = actorPath + ".Attack / " + effectPath;
            }
            else
            {
                path = effectPath;
            }
            try
            {
                if (!BattleEffectAmounts.TryMaximum(effect, hostParameters, source, out var maximum))
                {
                    return;
                }

                Check(checked(maximum * stacks) <= int.MaxValue, path + ": 效果数量乘层数后溢出");
            }
            catch (OverflowException)
            {
                throw new BattlePreparationException(path + ": 效果数量乘层数后溢出");
            }
        }

        /// <summary>
        /// 检查非负有限的米制距离，并确保转换毫米仍落在长整数范围内。
        /// </summary>
        private static bool FiniteDistance(double value)
        {
            return !double.IsNaN(value)
                && !double.IsInfinity(value)
                && value >= 0
                && value * BattleRuleConstants.MillimetresPerMetre < long.MaxValue;
        }

        /// <summary>
        /// 将失败条件转换为包含配置路径的准备异常；成功时不改变任何状态。
        /// </summary>
        private static void Check(bool condition, string diagnostic)
        {
            if (!condition)
            {
                throw new BattlePreparationException(diagnostic);
            }
        }
    }
}
