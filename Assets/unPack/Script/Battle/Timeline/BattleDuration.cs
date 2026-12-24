using System;

namespace ATFramework.Battle
{
    /// <summary>
    /// 广义时间线广播的标准生命周期信号，用于驱动轨道 B（按回合/阶段计数）的 Buff、吟唱与冷却。
    /// </summary>
    public enum BattleLifecycleSignalKind
    {
        /// <summary>无信号（轨道 A 或非信号驱动配置使用）。</summary>
        None,

        /// <summary>全场大回合开始。</summary>
        RoundStart,

        /// <summary>全场大回合结束。</summary>
        RoundEnd,

        /// <summary>指定阵营阶段开始（携带 Team）。</summary>
        PhaseStart,

        /// <summary>指定阵营阶段结束（携带 Team）。</summary>
        PhaseEnd,

        /// <summary>指定角色个人行动开始（携带 ActorId）。</summary>
        TurnStart,

        /// <summary>指定角色个人行动结束（携带 ActorId）。</summary>
        TurnEnd
    }

    /// <summary>
    /// 双轨生命周期的流逝方式：支持按主刻度、按标准信号、按反应次数、随来源释放或永久存续。
    /// </summary>
    public enum BattleDurationMode
    {
        /// <summary>轨道 A：按有序时间轴主刻度（AT / AV 刻度）流逝。</summary>
        TimelineTicks,

        /// <summary>轨道 B：订阅标准生命周期信号，每收到一次匹配信号计数减一。</summary>
        LifecycleSignal,

        /// <summary>由所属反应每次准入消耗一次使用预算。</summary>
        EventUses,

        /// <summary>随施加方来源句柄存续，显式释放时移除。</summary>
        SourceHeld,

        /// <summary>无时间到期点，直到显式移除或持有者死亡。</summary>
        Infinite
    }

    /// <summary>
    /// 不可变的寿命、周期或冷却描述，将 Buff、延迟吟唱与反应冷却从硬编码 AT 中解耦。
    /// </summary>
    public readonly struct BattleDuration : IEquatable<BattleDuration>
    {
        /// <summary>寿命或计时的驱动方式。</summary>
        public BattleDurationMode Mode
        {
            get;
        }

        /// <summary>刻度数、信号次数或事件使用次数；Infinite 与 SourceHeld 固定为 0。</summary>
        public long Amount
        {
            get;
        }

        /// <summary>轨道 B 订阅的生命周期信号种类；非 LifecycleSignal 固定为 None。</summary>
        public BattleLifecycleSignalKind SignalKind
        {
            get;
        }

        /// <summary>是否为零时长（表示无周期、无延迟或无冷却）。</summary>
        public bool IsZero => Amount == 0 && (Mode == BattleDurationMode.TimelineTicks || Mode == BattleDurationMode.LifecycleSignal);

        /// <summary>构造寿命或计时描述，具体业务边界由准备阶段与定义构造器校验。</summary>
        public BattleDuration(
            BattleDurationMode mode,
            long amount = 0,
            BattleLifecycleSignalKind signalKind = BattleLifecycleSignalKind.None
        )
        {
            Mode = mode;
            Amount = amount;
            SignalKind = mode == BattleDurationMode.LifecycleSignal ? signalKind : BattleLifecycleSignalKind.None;
        }

        /// <summary>创建按时间轴主刻度计时的寿命描述。</summary>
        public static BattleDuration FromTicks(long ticks)
        {
            return new BattleDuration(BattleDurationMode.TimelineTicks, ticks);
        }

        /// <summary>创建按生命周期信号计次的寿命描述。</summary>
        public static BattleDuration FromSignal(BattleLifecycleSignalKind signalKind, long count)
        {
            return new BattleDuration(BattleDurationMode.LifecycleSignal, count, signalKind);
        }

        /// <summary>创建按反应触发次数消耗的寿命描述。</summary>
        public static BattleDuration FromEventUses(int uses)
        {
            return new BattleDuration(BattleDurationMode.EventUses, uses);
        }

        /// <summary>创建随来源句柄存续的寿命描述。</summary>
        public static BattleDuration SourceHeld()
        {
            return new BattleDuration(BattleDurationMode.SourceHeld);
        }

        /// <summary>创建永久存续的寿命描述。</summary>
        public static BattleDuration Infinite()
        {
            return new BattleDuration(BattleDurationMode.Infinite);
        }

        /// <summary>判断两个寿命描述是否完全等价。</summary>
        public bool Equals(BattleDuration other)
        {
            return Mode == other.Mode && Amount == other.Amount && SignalKind == other.SignalKind;
        }

        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            return obj is BattleDuration other && Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Mode * 397;
                hash = (hash * 397) ^ Amount.GetHashCode();
                return (hash * 397) ^ (int)SignalKind;
            }
        }

        /// <summary>比较两个寿命描述相等性。</summary>
        public static bool operator ==(BattleDuration left, BattleDuration right)
        {
            return left.Equals(right);
        }

        /// <summary>比较两个寿命描述不等性。</summary>
        public static bool operator !=(BattleDuration left, BattleDuration right)
        {
            return !left.Equals(right);
        }
    }

    /// <summary>
    /// 时间轴或行动提交广播的一次不可变生命周期信号实例。
    /// </summary>
    public sealed class BattleLifecycleSignal
    {
        /// <summary>本次广播的信号种类。</summary>
        public BattleLifecycleSignalKind Kind
        {
            get;
        }

        /// <summary>角色级信号（TurnStart / TurnEnd）关联的角色 ID；全局或阵营信号为空。</summary>
        public int? ActorId
        {
            get;
        }

        /// <summary>阵营级信号（PhaseStart / PhaseEnd）关联的阵营；全局或角色信号为空。</summary>
        public BattleTeam? Team
        {
            get;
        }

        /// <summary>信号发生时的逻辑回合号（无大回合概念时为 0）。</summary>
        public int Round
        {
            get;
        }

        /// <summary>可选诊断标签。</summary>
        public string Tag
        {
            get;
        }

        /// <summary>构造一次不可变的生命周期信号。</summary>
        public BattleLifecycleSignal(
            BattleLifecycleSignalKind kind,
            int? actorId = null,
            BattleTeam? team = null,
            int round = 0,
            string tag = ""
        )
        {
            Kind = kind;
            ActorId = actorId;
            Team = team;
            Round = round;
            Tag = tag ?? "";
        }

        /// <summary>
        /// 判断本信号是否命中指定持有者的订阅条件：
        /// TurnStart/TurnEnd 仅匹配对应 ActorId；PhaseStart/PhaseEnd 仅匹配对应 Team；RoundStart/RoundEnd 匹配所有存活主体。
        /// </summary>
        public bool Matches(BattleLifecycleSignalKind expectedKind, int ownerActorId, BattleTeam ownerTeam)
        {
            if (Kind != expectedKind || expectedKind == BattleLifecycleSignalKind.None)
            {
                return false;
            }

            if (expectedKind == BattleLifecycleSignalKind.TurnStart || expectedKind == BattleLifecycleSignalKind.TurnEnd)
            {
                return ActorId.HasValue && ActorId.Value == ownerActorId;
            }

            if (expectedKind == BattleLifecycleSignalKind.PhaseStart || expectedKind == BattleLifecycleSignalKind.PhaseEnd)
            {
                return Team.HasValue && Team.Value == ownerTeam;
            }

            return true;
        }
    }
}
