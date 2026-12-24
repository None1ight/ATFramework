using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>反应规则监听的已落地战斗事实种类。</summary>
    public enum BattleReactionTrigger
    {
        /// <summary>持有者作为伤害来源造成伤害。</summary>
        DamageDealt,

        /// <summary>持有者作为伤害目标受到伤害。</summary>
        DamageTaken,

        /// <summary>持有者作为来源造成带暴击标记的伤害。</summary>
        CriticalDamageDealt,

        /// <summary>持有者被确定为本次死亡的击杀来源。</summary>
        Kill,

        /// <summary>持有者在本波被确认死亡，使用清理前捕获的反应资格。</summary>
        Death,

        /// <summary>持有者被成功施加、叠层、刷新或替换 Buff。</summary>
        BuffApplied
    }

    /// <summary>条件读取同一事实落地前或落地后的不可变角色视图。</summary>
    public enum BattleObservationMoment
    {
        /// <summary>读取该条事实落地前捕获的视图。</summary>
        Before,

        /// <summary>读取该条事实落地后捕获的视图。</summary>
        After
    }

    /// <summary>条件所观察的角色在当前事实及规则绑定中的角色关系。</summary>
    public enum BattleObservationActor
    {
        /// <summary>观察事实的施加来源角色。</summary>
        Source,

        /// <summary>观察事实的承受目标角色。</summary>
        Target,

        /// <summary>观察持有该规则绑定的角色。</summary>
        Owner
    }

    /// <summary>反应准入时构造效果目标集合的选择方式。</summary>
    public enum BattleReactionTarget
    {
        /// <summary>选择触发事实的来源角色。</summary>
        EventSource,

        /// <summary>选择触发事实的目标角色。</summary>
        EventTarget,

        /// <summary>选择规则绑定的持有者。</summary>
        Self,

        /// <summary>选择相对于持有者的全部合法敌方角色。</summary>
        AllEnemies,

        /// <summary>选择相对于持有者的全部合法友方角色。</summary>
        AllAllies,

        /// <summary>选择处于持有者配置米制半径内的合法敌方角色。</summary>
        EnemiesNearOwner
    }

    /// <summary>条件只声明观察事实的时刻；次数与冷却属于准入账本，不混在状态条件中。</summary>
    public sealed class BattleFactCondition
    {
        /// <summary>读取来源、目标或绑定持有者的角色视图。</summary>
        public BattleObservationActor Actor
        {
            get;
        }

        /// <summary>读取该事实落地前或落地后的快照。</summary>
        public BattleObservationMoment Moment
        {
            get;
        }

        /// <summary>角色视图必须具有的标签；空字符串表示不施加此条件。</summary>
        public string RequiredTag
        {
            get;
        }

        /// <summary>角色视图必须不具有的标签；空字符串表示不施加此条件。</summary>
        public string ForbiddenTag
        {
            get;
        }

        /// <summary>生命比例须严格小于的万分比阈值，范围为零至一万；空值表示不过滤。</summary>
        public int? HpBelowBp
        {
            get;
        }

        /// <summary>
        /// 校验观察对象、时刻和生命阈值，冻结一条事实状态条件。
        /// 条件本身不读取战斗状态，也不消费规则次数或启动冷却。
        /// </summary>
        public BattleFactCondition(
            BattleObservationActor actor = BattleObservationActor.Target,
            BattleObservationMoment moment = BattleObservationMoment.Before,
            string requiredTag = "",
            string forbiddenTag = "",
            int? hpBelowBp = null
        )
        {
            if (!Enum.IsDefined(typeof(BattleObservationActor), actor)
                || !Enum.IsDefined(typeof(BattleObservationMoment), moment)
                || (hpBelowBp.HasValue && (hpBelowBp < 0 || hpBelowBp > 10000)))
            {
                throw new BattlePreparationException("反应条件观察时刻或万分比非法");
            }

            Actor = actor;
            Moment = moment;
            RequiredTag = requiredTag ?? "";
            ForbiddenTag = forbiddenTag ?? "";
            HpBelowBp = hpBelowBp;
        }
    }

    /// <summary>
    /// 入场冻结的反应规则，运行时以独立绑定保存次数和冷却。
    /// 任务准入后保存必要配置与捕获值；绑定因次数耗尽被移除不撤回已准入任务。
    /// </summary>
    public sealed class BattleReactionRule
    {
        /// <summary>定义内用于稳定排序、来源编码和诊断的规则标识。</summary>
        public string RuleId
        {
            get;
        }

        /// <summary>规则的配置来源坐标，供内容错误及执行诊断定位。</summary>
        public string Origin
        {
            get;
        }

        /// <summary>规则监听的战斗事实种类。</summary>
        public BattleReactionTrigger Trigger
        {
            get;
        }

        /// <summary>准入时生成合法目标集合的选择方式。</summary>
        public BattleReactionTarget Target
        {
            get;
        }

        /// <summary>须全部匹配的不可变条件列表，按指定事实快照观察。</summary>
        public IReadOnlyList<BattleFactCondition> Conditions
        {
            get;
        }

        /// <summary>准入后交给后续波次执行的效果定义，至少包含一项。</summary>
        public IReadOnlyList<BattleEffectDefinition> Effects
        {
            get;
        }

        /// <summary>与持有者及来源坐标共同决定规则准入顺序的优先级。</summary>
        public int Priority
        {
            get;
        }

        /// <summary>规则准入概率，单位为万分比；零和一万两个端点不抽样。</summary>
        public int ProbabilityBp
        {
            get;
        }

        /// <summary>新绑定的准入次数；负一表示无限，零表示不具备准入资格。</summary>
        public int Charges
        {
            get;
        }

        /// <summary>双轨冷却描述（支持主刻度 AT 冷却或按生命周期信号冷却）。</summary>
        public BattleDuration Cooldown
        {
            get;
        }

        /// <summary>每次准入后从当前绝对 AT 起计算的冷却时长，单位为 AT（兼容属性）。</summary>
        public long CooldownAt
        {
            get;
        }

        /// <summary>为真时检查同一根工作内的已执行绑定标记，为假时不应用此门禁。</summary>
        public bool OncePerRoot
        {
            get;
        }

        /// <summary>生成的效果事实是否允许继续触发反应，默认关闭。</summary>
        public bool AllowChain
        {
            get;
        }

        /// <summary>近邻敌方选择器的正半径，单位为米；其他选择器不据此筛选。</summary>
        public double RadiusMetres
        {
            get;
        }

        /// <summary>本反应规则持有的不可变效果数值参数包。</summary>
        public BattleEffectParameters Parameters
        {
            get;
        }

        /// <summary>
        /// 校验规则身份、枚举、概率、次数、冷却及米制半径，并复制条件和效果列表。
        /// 构造不安装绑定、消费随机数或启动冷却；这些进度属于各候选运行态。
        /// </summary>
        public BattleReactionRule(
            string ruleId,
            BattleReactionTrigger trigger,
            BattleReactionTarget target,
            IEnumerable<BattleEffectDefinition> effects,
            IEnumerable<BattleFactCondition> conditions = null,
            int priority = 0,
            int probabilityBp = 10000,
            int charges = -1,
            long cooldownAt = 0,
            bool oncePerRoot = true,
            bool allowChain = false,
            double radiusMetres = 0,
            string origin = "",
            BattleDuration? cooldown = null,
            BattleEffectParameters parameters = null
        )
        {
            var resolvedCooldown = cooldown ?? BattleDuration.FromTicks(cooldownAt);
            var invalidCooldown = resolvedCooldown.Amount < 0
                || (resolvedCooldown.Mode == BattleDurationMode.LifecycleSignal
                    && resolvedCooldown.Amount > 0
                    && resolvedCooldown.SignalKind == BattleLifecycleSignalKind.None);
            if (string.IsNullOrWhiteSpace(ruleId)
                || !Enum.IsDefined(typeof(BattleReactionTrigger), trigger)
                || !Enum.IsDefined(typeof(BattleReactionTarget), target)
                || probabilityBp < 0 || probabilityBp > 10000 || charges < -1
                || cooldownAt < 0 || invalidCooldown || double.IsNaN(radiusMetres) || double.IsInfinity(radiusMetres)
                || radiusMetres < 0 || (target == BattleReactionTarget.EnemiesNearOwner && radiusMetres == 0))
            {
                throw new BattlePreparationException((origin ?? "") + ": 反应规则配置非法: " + ruleId);
            }

            RuleId = ruleId;
            Trigger = trigger;
            Target = target;
            Effects = Frozen.Copy(effects ?? Array.Empty<BattleEffectDefinition>());
            Conditions = Frozen.Copy(conditions ?? Array.Empty<BattleFactCondition>());
            if (Effects.Count == 0)
            {
                throw new BattlePreparationException((origin ?? "") + ": 反应效果不能为空: " + ruleId);
            }

            foreach (var effect in Effects)
            {
                if (effect == null)
                {
                    throw new BattlePreparationException((origin ?? "") + ": 反应效果包含空记录: " + ruleId);
                }
            }

            foreach (var condition in Conditions)
            {
                if (condition == null)
                {
                    throw new BattlePreparationException((origin ?? "") + ": 反应条件包含空记录: " + ruleId);
                }
            }

            Origin = origin ?? "";
            Priority = priority;
            ProbabilityBp = probabilityBp;
            Charges = charges;
            Cooldown = resolvedCooldown;
            CooldownAt = resolvedCooldown.Mode == BattleDurationMode.TimelineTicks ? resolvedCooldown.Amount : cooldownAt;
            OncePerRoot = oncePerRoot;
            AllowChain = allowChain;
            RadiusMetres = radiusMetres;
            Parameters = parameters ?? BattleEffectParameters.Empty;
        }
    }

    /// <summary>
    /// 冻结的伤害上下文倍率条件，所有匹配规则的倍率在同一阶段精确相乘后向下取整一次。
    /// 优先级只用于稳定枚举和诊断，不用来选出单个生效倍率；暴击阶段另行取整。
    /// </summary>
    public sealed class BattleContextRule
    {
        /// <summary>来源内用于稳定枚举和诊断的上下文规则标识。</summary>
        public string RuleId
        {
            get;
        }

        /// <summary>非负伤害倍率，单位为万分比，一万表示不缩放。</summary>
        public int MultiplierBp
        {
            get;
        }

        /// <summary>为真时从承受目标收集本规则，为假时从伤害来源收集。</summary>
        public bool Incoming
        {
            get;
        }

        /// <summary>只匹配指定技能的稳定标识；空字符串表示不限技能。</summary>
        public string AbilityId
        {
            get;
        }

        /// <summary>稳定枚举用的优先级，不改变所有匹配倍率均参与计算的规则。</summary>
        public int Priority
        {
            get;
        }

        /// <summary>须全部匹配的条件，均只能观察当前波次输入视图。</summary>
        public IReadOnlyList<BattleFactCondition> Conditions
        {
            get;
        }

        /// <summary>配置来源坐标，供非法公式和执行诊断定位。</summary>
        public string Origin
        {
            get;
        }

        /// <summary>
        /// 校验规则标识与非负倍率，复制条件并拒绝读取落地后视图的条件。
        /// 此处只建立不可变定义，实际匹配与精确缩放由效果执行阶段完成。
        /// </summary>
        public BattleContextRule(
            string ruleId,
            int multiplierBp,
            bool incoming = false,
            string abilityId = "",
            int priority = 0,
            IEnumerable<BattleFactCondition> conditions = null,
            string origin = ""
        )
        {
            if (string.IsNullOrWhiteSpace(ruleId) || multiplierBp < 0)
            {
                throw new BattlePreparationException((origin ?? "") + ": 上下文倍率配置非法: " + ruleId);
            }

            RuleId = ruleId;
            MultiplierBp = multiplierBp;
            Incoming = incoming;
            AbilityId = abilityId ?? "";
            Priority = priority;
            Origin = origin ?? "";
            Conditions = Frozen.Copy(conditions ?? Array.Empty<BattleFactCondition>());
            foreach (var condition in Conditions)
            {
                if (condition == null || condition.Moment != BattleObservationMoment.Before)
                {
                    throw new BattlePreparationException(Origin + ": 上下文公式只能观察本波输入: " + RuleId);
                }
            }
        }
    }
}
