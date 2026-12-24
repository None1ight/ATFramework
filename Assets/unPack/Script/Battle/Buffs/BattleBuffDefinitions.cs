using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>Buff 实例的持续方式；周期次数和反应次数另行记账。</summary>
    public enum BattleBuffDurationKind
    {
        /// <summary>在施加或刷新后的指定绝对 AT 到期。</summary>
        FixedAt,

        /// <summary>没有时间到期点，直到显式移除或持有者死亡清理。</summary>
        Infinite,

        /// <summary>由施加方来源句柄持有，显式释放该来源时移除。</summary>
        SourceHeld,

        /// <summary>所属反应每次准入消耗一次实例使用预算，耗尽时移除。</summary>
        EventUses
    }

    /// <summary>同一目标、Buff 定义和来源身份再次施加时的实例与层处理策略。</summary>
    public enum BattleBuffStackPolicy
    {
        /// <summary>每次申请创建独立实例，不与已有实例合并。</summary>
        Independent,

        /// <summary>保留原层和周期进度，只刷新公共到期时间。</summary>
        Refresh,

        /// <summary>在层数上限内追加本次来源快照，并刷新公共到期时间。</summary>
        StackAndRefresh,

        /// <summary>移除同来源旧实例，以本次申请创建并重新计数。</summary>
        Replace
    }

    /// <summary>周期效果读取来源属性的方式，不影响 Buff 的合并身份。</summary>
    public enum BattleBuffSourceRead
    {
        /// <summary>每层使用该层施加时冻结的来源属性。</summary>
        SnapshotOnApply,

        /// <summary>每次合法周期执行时读取来源角色的当前属性。</summary>
        LiveAtTick
    }

    /// <summary>
    /// 入场冻结的 Buff 配置，供目录校验与运行时实例化使用。
    /// 集合输入复制为只读列表；层快照、周期剩余次数和事件使用次数由各实例分别保存。
    /// </summary>
    public sealed class BattleBuffDefinition
    {
        /// <summary>目录内唯一的稳定 Buff 标识，用于引用和同来源合并。</summary>
        public string BuffId
        {
            get;
        }

        /// <summary>配置来源坐标，供准备失败和运行诊断定位。</summary>
        public string Origin
        {
            get;
        }

        /// <summary>双轨寿命描述（支持轴刻度、生命周期信号、事件次数、来源持有与永久）。</summary>
        public BattleDuration Duration
        {
            get;
        }

        /// <summary>双轨周期触发节奏描述（支持按主刻度间隔或按生命周期信号间隔）。</summary>
        public BattleDuration TickSchedule
        {
            get;
        }

        /// <summary>实例使用绝对 AT、显式释放或事件使用次数结束的方式。</summary>
        public BattleBuffDurationKind DurationKind
        {
            get;
        }

        /// <summary>固定持续方式的时长，单位为 AT；其他方式不据此安排到期。</summary>
        public long DurationAt
        {
            get;
        }

        /// <summary>同目标、同定义、同来源身份再次施加时的合并策略。</summary>
        public BattleBuffStackPolicy StackPolicy
        {
            get;
        }

        /// <summary>单个实例可保留的最大层数，超出部分不追加。</summary>
        public int MaxLayers
        {
            get;
        }

        /// <summary>目标内参与互斥替换的组标识；空字符串表示不参加互斥。</summary>
        public string ExclusiveGroup
        {
            get;
        }

        /// <summary>互斥组内的优先级；已有更高优先级实例会拒绝本次申请。</summary>
        public int Priority
        {
            get;
        }

        /// <summary>周期效果读取逐层冻结值或实时来源属性的方式。</summary>
        public BattleBuffSourceRead SourceRead
        {
            get;
        }

        /// <summary>周期首跳及相邻跳之间的正 AT 间隔；无周期时为零。</summary>
        public long TickIntervalAt
        {
            get;
        }

        /// <summary>新实例的周期执行总次数；刷新或追加层不会补回次数。</summary>
        public int TickCount
        {
            get;
        }

        /// <summary>事件持续方式的新实例使用预算，由任一所属反应准入消耗。</summary>
        public int EventUses
        {
            get;
        }

        /// <summary>每层提供的不可变属性修饰定义，来源坐标由运行时绑定。</summary>
        public IReadOnlyList<BattleAttributeModifier> Modifiers
        {
            get;
        }

        /// <summary>实例存续期间授予目标的标签，按来源汇总后去重。</summary>
        public IReadOnlyList<string> Tags
        {
            get;
        }

        /// <summary>实例存续期间授予目标的稳定技能标识。</summary>
        public IReadOnlyList<string> GrantedAbilities
        {
            get;
        }

        /// <summary>施加前目标已拥有任一指定标签时，申请被判为免疫。</summary>
        public IReadOnlyList<string> BlockedByTags
        {
            get;
        }

        /// <summary>施加成功后交给效果执行器调度的冻结效果定义。</summary>
        public IReadOnlyList<BattleEffectDefinition> OnApplyEffects
        {
            get;
        }

        /// <summary>每次合法周期逐层求值的效果定义，须与周期次数同时配置。</summary>
        public IReadOnlyList<BattleEffectDefinition> TickEffects
        {
            get;
        }

        /// <summary>施加效果使用的不可变宿主数值参数包。</summary>
        public BattleEffectParameters OnApplyParameters
        {
            get;
        }

        /// <summary>周期效果使用的不可变宿主数值参数包。</summary>
        public BattleEffectParameters TickParameters
        {
            get;
        }

        /// <summary>每个新实例安装一次的反应规则，绑定次数不按层数倍增。</summary>
        public IReadOnlyList<BattleReactionRule> Reactions
        {
            get;
        }

        /// <summary>实例存续期间参与伤害上下文匹配的冻结倍率规则。</summary>
        public IReadOnlyList<BattleContextRule> ContextRules
        {
            get;
        }

        /// <summary>
        /// 校验持续方式、容量及周期参数的关系，并复制所有可枚举输入。
        /// 构造只建立定义，不创建实例、排程或随机上下文；目录引用由后续准备流程校验。
        /// </summary>
        public BattleBuffDefinition(
            string buffId,
            BattleBuffDurationKind durationKind = BattleBuffDurationKind.Infinite,
            long durationAt = 0,
            BattleBuffStackPolicy stackPolicy = BattleBuffStackPolicy.Independent,
            int maxLayers = 1,
            string exclusiveGroup = "",
            int priority = 0,
            BattleBuffSourceRead sourceRead = BattleBuffSourceRead.SnapshotOnApply,
            long tickIntervalAt = 0,
            int tickCount = 0,
            int eventUses = 0,
            IEnumerable<BattleAttributeModifier> modifiers = null,
            IEnumerable<string> tags = null,
            IEnumerable<string> grantedAbilities = null,
            IEnumerable<string> blockedByTags = null,
            IEnumerable<BattleEffectDefinition> onApplyEffects = null,
            IEnumerable<BattleEffectDefinition> tickEffects = null,
            IEnumerable<BattleReactionRule> reactions = null,
            IEnumerable<BattleContextRule> contextRules = null,
            string origin = "",
            BattleDuration? duration = null,
            BattleDuration? tickSchedule = null,
            BattleEffectParameters onApplyParameters = null,
            BattleEffectParameters tickParameters = null
        )
        {
            if (string.IsNullOrWhiteSpace(buffId))
            {
                throw new ArgumentException("BuffId 不能为空", nameof(buffId));
            }

            var resolvedDuration = duration ?? ToDuration(durationKind, durationAt, eventUses);
            var resolvedTickSchedule = tickSchedule ?? BattleDuration.FromTicks(tickIntervalAt);
            var validDuration = resolvedDuration.Mode == BattleDurationMode.LifecycleSignal
                ? resolvedDuration.Amount > 0 && resolvedDuration.SignalKind != BattleLifecycleSignalKind.None
                : resolvedDuration.Mode == BattleDurationMode.TimelineTicks
                    ? resolvedDuration.Amount > 0
                    : resolvedDuration.Mode == BattleDurationMode.EventUses
                        ? resolvedDuration.Amount > 0
                        : true;
            var hasTickSchedule = resolvedTickSchedule.Mode == BattleDurationMode.LifecycleSignal
                ? resolvedTickSchedule.Amount > 0 && resolvedTickSchedule.SignalKind != BattleLifecycleSignalKind.None
                : resolvedTickSchedule.Amount > 0;
            var invalidTickSchedule = resolvedTickSchedule.Amount < 0
                || (resolvedTickSchedule.Mode == BattleDurationMode.LifecycleSignal
                    && resolvedTickSchedule.Amount > 0
                    && resolvedTickSchedule.SignalKind == BattleLifecycleSignalKind.None);

            if (!Enum.IsDefined(typeof(BattleBuffDurationKind), durationKind)
                || !Enum.IsDefined(typeof(BattleBuffStackPolicy), stackPolicy)
                || !Enum.IsDefined(typeof(BattleBuffSourceRead), sourceRead)
                || maxLayers < 1 || maxLayers > BattleFeatureLimits.MaxLayersPerBuff
                || durationAt < 0 || !validDuration
                || tickIntervalAt < 0 || tickCount < 0 || invalidTickSchedule
                || (hasTickSchedule != (tickCount > 0))
                || eventUses < 0 || (resolvedDuration.Mode == BattleDurationMode.EventUses && resolvedDuration.Amount == 0))
            {
                throw new BattlePreparationException(origin + ": Buff 持续、层数或周期配置非法: " + buffId);
            }

            BuffId = buffId;
            Origin = origin ?? "";
            Duration = resolvedDuration;
            TickSchedule = resolvedTickSchedule;
            DurationKind = durationKind;
            DurationAt = resolvedDuration.Mode == BattleDurationMode.TimelineTicks ? resolvedDuration.Amount : durationAt;
            StackPolicy = stackPolicy;
            MaxLayers = maxLayers;
            ExclusiveGroup = exclusiveGroup ?? "";
            Priority = priority;
            SourceRead = sourceRead;
            TickIntervalAt = resolvedTickSchedule.Mode == BattleDurationMode.TimelineTicks ? resolvedTickSchedule.Amount : tickIntervalAt;
            TickCount = tickCount;
            EventUses = resolvedDuration.Mode == BattleDurationMode.EventUses ? checked((int)resolvedDuration.Amount) : eventUses;
            Modifiers = Frozen.Copy(modifiers ?? Array.Empty<BattleAttributeModifier>());
            Tags = Frozen.Copy(tags ?? Array.Empty<string>());
            GrantedAbilities = Frozen.Copy(grantedAbilities ?? Array.Empty<string>());
            BlockedByTags = Frozen.Copy(blockedByTags ?? Array.Empty<string>());
            OnApplyEffects = Frozen.Copy(onApplyEffects ?? Array.Empty<BattleEffectDefinition>());
            TickEffects = Frozen.Copy(tickEffects ?? Array.Empty<BattleEffectDefinition>());
            OnApplyParameters = onApplyParameters ?? BattleEffectParameters.Empty;
            TickParameters = tickParameters ?? BattleEffectParameters.Empty;
            Reactions = Frozen.Copy(reactions ?? Array.Empty<BattleReactionRule>());
            ContextRules = Frozen.Copy(contextRules ?? Array.Empty<BattleContextRule>());
            RequireElements(Modifiers, "Modifiers");
            RequireElements(Reactions, "Reactions");
            RequireElements(ContextRules, "ContextRules");
            RequireElements(OnApplyEffects, "OnApplyEffects");
            RequireElements(TickEffects, "TickEffects");
            RequireNames(Tags, "Tags");
            RequireNames(GrantedAbilities, "GrantedAbilities");
            RequireNames(BlockedByTags, "BlockedByTags");
            if ((TickEffects.Count > 0) != (TickCount > 0))
            {
                throw new BattlePreparationException(Origin + ": 周期效果与周期次数必须同时声明: " + BuffId);
            }
        }

        /// <summary>将旧持续种类与标量转换为统一的 BattleDuration 描述。</summary>
        private static BattleDuration ToDuration(BattleBuffDurationKind kind, long durationAt, int eventUses)
        {
            switch (kind)
            {
                case BattleBuffDurationKind.FixedAt:
                    return BattleDuration.FromTicks(durationAt);
                case BattleBuffDurationKind.SourceHeld:
                    return BattleDuration.SourceHeld();
                case BattleBuffDurationKind.EventUses:
                    return BattleDuration.FromEventUses(eventUses);
                default:
                    return BattleDuration.Infinite();
            }
        }

        /// <summary>拒绝冻结集合中的空记录，并在错误中保留 Buff 及配置字段坐标。</summary>
        private void RequireElements<T>(IReadOnlyList<T> elements, string field)
            where T : class
        {
            foreach (var element in elements)
            {
                if (element == null)
                {
                    throw new BattlePreparationException(Origin + ": " + BuffId + "." + field + " 包含空记录");
                }
            }
        }

        /// <summary>按序号字符串比较拒绝空标识与重复标识，不合并不同来源字段。</summary>
        private void RequireNames(IReadOnlyList<string> names, string field)
        {
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in names)
            {
                if (string.IsNullOrWhiteSpace(name) || !unique.Add(name))
                {
                    throw new BattlePreparationException(Origin + ": " + BuffId + "." + field + " 包含空标识或重复标识");
                }
            }
        }
    }

    /// <summary>区分容量申请拒绝与整候选工作预算失败，预算集中声明以便复现。</summary>
    public static class BattleFeatureLimits
    {
        /// <summary>单角色同时活动的 Buff 实例上限。</summary>
        public const int MaxBuffsPerActor = 32;

        /// <summary>单个 Buff 实例可保存的层数上限。</summary>
        public const int MaxLayersPerBuff = 32;

        /// <summary>单角色全部活动 Buff 的层数总上限。</summary>
        public const int MaxLayersPerActor = 128;

        /// <summary>单角色永久贡献和逐层 Buff 展开后的属性修饰总上限。</summary>
        public const int MaxModifiersPerActor = 128;

        /// <summary>单角色全部来源安装的活动反应绑定总上限。</summary>
        public const int MaxBindingsPerActor = 64;

        /// <summary>单候选内反应链的最大深度。</summary>
        public const int MaxReactionDepth = 8;

        /// <summary>单候选内包含死亡反应在内的反应准入次数上限。</summary>
        public const int MaxReactionAdmissions = 64;

        /// <summary>单候选内效果展开为具体目标后的结果记录数上限。</summary>
        public const int MaxEffectResults = 256;

        /// <summary>单候选内反应规则和上下文规则考察次数的总上限。</summary>
        public const int MaxRuleInspections = 4096;
    }

    /// <summary>冻结 Buff 目录；查不到内容时明确失败，不以默认 Buff 掩盖配置错误。</summary>
    public sealed class BattleBuffCatalog
    {
        /// <summary>构造时建立的序号字符串索引，之后只按稳定标识查找。</summary>
        private readonly Dictionary<string, BattleBuffDefinition> _byId;

        /// <summary>保留输入顺序的只读定义目录，供引用校验与全目录依赖分析。</summary>
        public IReadOnlyList<BattleBuffDefinition> Definitions
        {
            get;
        }

        /// <summary>
        /// 复制目录并建立 BuffId 索引，拒绝空定义和重复标识。
        /// 空输入表示无 Buff 的目录，不创建默认内容。
        /// </summary>
        public BattleBuffCatalog(IEnumerable<BattleBuffDefinition> definitions = null)
        {
            Definitions = Frozen.Copy(definitions ?? Array.Empty<BattleBuffDefinition>());
            _byId = new Dictionary<string, BattleBuffDefinition>(StringComparer.Ordinal);
            foreach (var definition in Definitions)
            {
                if (definition == null || _byId.ContainsKey(definition.BuffId))
                {
                    throw new BattlePreparationException("Buff 表包含空记录或重复 BuffId");
                }

                _byId.Add(definition.BuffId, definition);
            }
        }

        /// <summary>按稳定标识查找冻结定义；缺失引用以准备异常报告。</summary>
        public BattleBuffDefinition Get(string buffId)
        {
            if (!_byId.TryGetValue(buffId ?? "", out var definition))
            {
                throw new BattlePreparationException("Buff 引用不存在: " + buffId);
            }

            return definition;
        }
    }
}
