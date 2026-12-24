using System;

namespace ATFramework.Battle
{
    /// <summary>
    /// 广义有序时间轴的条目种类；同刻度下的业务顺序由 Priority 与 SortKey 共同决定，不依赖枚举值。
    /// </summary>
    public enum BattleTimelineEntryKind
    {
        /// <summary>紧急插队行动（如大招插队、追击、1 More）。</summary>
        Immediate,

        /// <summary>延迟技能吟唱落地。</summary>
        CastComplete,

        /// <summary>旧有限状态周期触发（待 Phase 4 收拢）。</summary>
        StatusTick,

        /// <summary>正式 Buff 周期触发。</summary>
        BuffTick,

        /// <summary>正式 Buff 到期移除。</summary>
        BuffExpire,

        /// <summary>角色或窗口就绪，准备开放决策。</summary>
        ActorReady,

        /// <summary>模式 C（CollectBatch）收集齐后按序执行的单条行动。</summary>
        BatchAction,

        /// <summary>回合或阵营阶段边界信号（如 RoundStart / RoundEnd / PhaseStart / PhaseEnd）。</summary>
        LifecycleSignal
    }

    /// <summary>
    /// 同主刻度下各条目种类的标准业务优先级，数值越小越先弹出。
    /// </summary>
    public static class BattleTimelinePriority
    {
        /// <summary>紧急插队最高优先。</summary>
        public const int Immediate = 0;

        /// <summary>延迟吟唱完成先于周期与就绪。</summary>
        public const int CastComplete = 10;

        /// <summary>周期触发（Buff / 旧状态）先于到期与就绪。</summary>
        public const int PeriodicTick = 20;

        /// <summary>Buff 到期先于角色就绪。</summary>
        public const int Expire = 30;

        /// <summary>普通角色决策就绪。</summary>
        public const int Decision = 40;

        /// <summary>批量收集后的单条执行行动。</summary>
        public const int BatchAction = 45;

        /// <summary>阶段边界信号默认在同刻普通条目之后或按策略指定优先级触发。</summary>
        public const int Signal = 50;

        /// <summary>返回条目种类的默认业务优先级。</summary>
        public static int DefaultFor(BattleTimelineEntryKind kind)
        {
            switch (kind)
            {
                case BattleTimelineEntryKind.Immediate:
                    return Immediate;
                case BattleTimelineEntryKind.CastComplete:
                    return CastComplete;
                case BattleTimelineEntryKind.StatusTick:
                case BattleTimelineEntryKind.BuffTick:
                    return PeriodicTick;
                case BattleTimelineEntryKind.BuffExpire:
                    return Expire;
                case BattleTimelineEntryKind.ActorReady:
                    return Decision;
                case BattleTimelineEntryKind.BatchAction:
                    return BatchAction;
                case BattleTimelineEntryKind.LifecycleSignal:
                    return Signal;
                default:
                    throw new InvalidOperationException("未知时间轴条目种类: " + kind);
            }
        }
    }

    /// <summary>
    /// 广义有序时间轴的不可变五元组条目。
    /// 稳定排序顺序：Tick 升序 → Priority 升序 → SortKey 升序 → OwnerId 升序 → CreationSequence 升序。
    /// 失效条目留在轴中直至过滤或弹出时惰性丢弃，通过 Generation / ActionId / InstanceId 核验有效性。
    /// </summary>
    public sealed class BattleTimelineEntry
    {
        /// <summary>严格单调递增的主刻度（AT 制为绝对 AT，大回合制为大回合或阶段步刻度）。</summary>
        public long Tick
        {
            get;
        }

        /// <summary>同主刻度下的业务阶段优先级，数值越小越先执行。</summary>
        public int Priority
        {
            get;
        }

        /// <summary>同刻度同优先级下的动态排序键（AT 制为 0；大回合制为 -Speed；先制制为 -MovePriority*100000 ± Speed）。</summary>
        public long SortKey
        {
            get;
        }

        /// <summary>本条目代表的调度工作种类。</summary>
        public BattleTimelineEntryKind Kind
        {
            get;
        }

        /// <summary>条目归属主体 ID（角色 ID，或阵营/全局边界编码）。</summary>
        public int OwnerId
        {
            get;
        }

        /// <summary>全场单调递增的条目创建序号，用于前四项均相同时保证确定性顺序。</summary>
        public long CreationSequence
        {
            get;
        }

        /// <summary>惰性失效代数，变速重排、刷新到期或死亡清理时递增以作废旧条目。</summary>
        public long Generation
        {
            get;
        }

        /// <summary>关联的行动 ID（吟唱完成或紧急插队时使用）。</summary>
        public long? ActionId
        {
            get;
        }

        /// <summary>关联的实例或批量意图 ID（Buff/状态周期、到期或 CollectBatch 行动使用）。</summary>
        public long? InstanceId
        {
            get;
        }

        /// <summary>阶段信号种类（仅 LifecycleSignal 条目使用）。</summary>
        public BattleLifecycleSignalKind SignalKind
        {
            get;
        }

        /// <summary>阶段信号关联的阵营（仅 PhaseStart / PhaseEnd 等阵营信号使用）。</summary>
        public BattleTeam? SignalTeam
        {
            get;
        }

        /// <summary>附加诊断或插队标签，供策略与日志识别来源。</summary>
        public string Tag
        {
            get;
        }

        /// <summary>
        /// 构造不可变的时间轴条目；合法性与归属由调度组件和策略在入队前保障。
        /// </summary>
        public BattleTimelineEntry(
            long tick,
            int priority,
            long sortKey,
            BattleTimelineEntryKind kind,
            int ownerId,
            long creationSequence,
            long generation = 0,
            long? actionId = null,
            long? instanceId = null,
            BattleLifecycleSignalKind signalKind = BattleLifecycleSignalKind.None,
            BattleTeam? signalTeam = null,
            string tag = ""
        )
        {
            Tick = tick;
            Priority = priority;
            SortKey = sortKey;
            Kind = kind;
            OwnerId = ownerId;
            CreationSequence = creationSequence;
            Generation = generation;
            ActionId = actionId;
            InstanceId = instanceId;
            SignalKind = signalKind;
            SignalTeam = signalTeam;
            Tag = tag ?? "";
        }

        /// <summary>
        /// 按五元组规则比较两条时间轴条目：Tick → Priority → SortKey → OwnerId → CreationSequence。
        /// </summary>
        public static int Compare(BattleTimelineEntry left, BattleTimelineEntry right)
        {
            if (ReferenceEquals(left, right))
            {
                return 0;
            }

            var comparison = left.Tick.CompareTo(right.Tick);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = left.Priority.CompareTo(right.Priority);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = left.SortKey.CompareTo(right.SortKey);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = left.OwnerId.CompareTo(right.OwnerId);
            if (comparison != 0)
            {
                return comparison;
            }

            return left.CreationSequence.CompareTo(right.CreationSequence);
        }

        /// <summary>
        /// 将通用条目投影为旧版 BattleTimelineItem 视图；非旧版五类条目返回 null。
        /// </summary>
        internal BattleTimelineItem ToLegacyItem()
        {
            BattleTimelineKind legacyKind;
            switch (Kind)
            {
                case BattleTimelineEntryKind.CastComplete:
                    legacyKind = BattleTimelineKind.CastComplete;
                    break;
                case BattleTimelineEntryKind.ActorReady:
                    legacyKind = BattleTimelineKind.ActorReady;
                    break;
                case BattleTimelineEntryKind.StatusTick:
                    legacyKind = BattleTimelineKind.StatusTick;
                    break;
                case BattleTimelineEntryKind.BuffTick:
                    legacyKind = BattleTimelineKind.BuffTick;
                    break;
                case BattleTimelineEntryKind.BuffExpire:
                    legacyKind = BattleTimelineKind.BuffExpire;
                    break;
                default:
                    return null;
            }

            return new BattleTimelineItem(
                Tick,
                legacyKind,
                OwnerId,
                CreationSequence,
                ActionId,
                Generation,
                InstanceId
            );
        }
    }

    /// <summary>
    /// 面向 UI 与外部观察者的通用行动顺序预览项，与具体排程算法解耦。
    /// </summary>
    public sealed class BattleTurnOrderEntry
    {
        /// <summary>对应角色或归属主体 ID。</summary>
        public int ActorId
        {
            get;
        }

        /// <summary>预览条目的调度工作种类。</summary>
        public BattleTimelineEntryKind Kind
        {
            get;
        }

        /// <summary>条目的逻辑主刻度。</summary>
        public long Tick
        {
            get;
        }

        /// <summary>条目的动态排序键。</summary>
        public long SortKey
        {
            get;
        }

        /// <summary>供 UI 直接展示的刻度或回合标签（例如 "AT 120"、"R2"）。</summary>
        public string DisplayLabel
        {
            get;
        }

        /// <summary>逻辑分组序号（如大回合号，AT 制可固定为 0）。</summary>
        public int GroupIndex
        {
            get;
        }

        /// <summary>关联行动 ID（吟唱或插队条目非空）。</summary>
        public long? ActionId
        {
            get;
        }

        /// <summary>关联实例 ID（周期或到期条目非空）。</summary>
        public long? InstanceId
        {
            get;
        }

        /// <summary>保存一条冻结的行动顺序预览信息。</summary>
        public BattleTurnOrderEntry(
            int actorId,
            BattleTimelineEntryKind kind,
            long tick,
            long sortKey,
            string displayLabel,
            int groupIndex = 0,
            long? actionId = null,
            long? instanceId = null
        )
        {
            ActorId = actorId;
            Kind = kind;
            Tick = tick;
            SortKey = sortKey;
            DisplayLabel = displayLabel ?? "";
            GroupIndex = groupIndex;
            ActionId = actionId;
            InstanceId = instanceId;
        }
    }
}
