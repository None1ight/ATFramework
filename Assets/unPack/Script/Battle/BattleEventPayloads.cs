using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>已提交事实的只读载荷；具体类型约束字段一致性，列表复制为只读容器，表现消费不回写核心。</summary>
    public abstract class BattleEventPayload
    {
        /// <summary>旧事件分类，具体事实类型可进一步约束允许的分类。</summary>
        public BattleEventKind Kind
        {
            get;
        }
        /// <summary>本场来源或主体角色 ID；全场事实可为空。</summary>
        public int? ActorId
        {
            get;
        }
        /// <summary>本场受影响目标 ID；伤害、治疗与状态事实的前后快照属于此目标。</summary>
        public int? TargetActorId
        {
            get;
        }
        /// <summary>本事实记录的变化前角色快照；具体类型允许不适用时为空。</summary>
        public ActorViewSnapshot Before
        {
            get;
        }
        /// <summary>本事实记录的变化后角色快照；非空时需要同步表现角色投影。</summary>
        public ActorViewSnapshot After
        {
            get;
        }
        /// <summary>移动事实的完整逻辑路径只读副本，坐标单位米；其他事实为空列表。</summary>
        public IReadOnlyList<BattlePoint> Path
        {
            get;
        }
        /// <summary>兼容数量字段；资源为有符号差值、伤害为请求量、治疗为实际恢复量。</summary>
        public int Amount
        {
            get;
        }
        /// <summary>触发此事实的稳定能力 ID；全场或状态周期事实允许为空。</summary>
        public string AbilityId
        {
            get;
        }
        /// <summary>接纳时保存的地面目标点，单位米；不随角色位置变化。</summary>
        public BattlePoint? GroundTarget
        {
            get;
        }
        /// <summary>终局事实的玩家视角结果；不适用时为空。</summary>
        public BattleOutcome? Outcome
        {
            get;
        }
        /// <summary>打开决策事实发布的本场令牌；不适用时为空。</summary>
        public long? DecisionToken
        {
            get;
        }
        /// <summary>故障或取消等事实的诊断文本；未提供时归一为空字符串。</summary>
        public string Diagnostic
        {
            get;
        }
        /// <summary>存在变化后角色快照时，消费者需要将该快照同步到角色表现投影。</summary>
        public bool RequiresProjection => After != null;

        /// <summary>
        /// 保存事实公共字段并复制路径容器；具体 schema 在派生构造器中校验，此处不写入战斗。
        /// </summary>
        protected BattleEventPayload(
            BattleEventKind kind,
            int? actorId = null,
            int? targetActorId = null,
            ActorViewSnapshot before = null,
            ActorViewSnapshot after = null,
            IEnumerable<BattlePoint> path = null,
            int amount = 0,
            string abilityId = null,
            BattlePoint? groundTarget = null,
            BattleOutcome? outcome = null,
            long? decisionToken = null,
            string diagnostic = null
        )
        {
            Kind = kind;
            ActorId = actorId;
            TargetActorId = targetActorId;
            Before = before;
            After = after;
            Path = Frozen.Copy(path);
            Amount = amount;
            AbilityId = abilityId;
            GroundTarget = groundTarget;
            Outcome = outcome;
            DecisionToken = decisionToken;
            Diagnostic = diagnostic ?? "";
        }
    }

    /// <summary>打开一次当前决策的事实；携带存活且未吟唱的角色快照与新的正令牌。</summary>
    public sealed class BattleDecisionOpenedPayload : BattleEventPayload
    {
        /// <summary>
        /// 校验角色身份、正令牌、存活且无吟唱后捕获决策事实；不会自行授予运行时行动权。
        /// </summary>
        public BattleDecisionOpenedPayload(
            int actorId,
            ActorViewSnapshot after,
            long token
        ) : base(
            BattleEventKind.DecisionOpened,
            actorId,
            after: after,
            decisionToken: token
        )
        {
            PayloadContracts.Actor(actorId, after);
            if (token <= 0 || !after.IsAlive || after.CastingActionId.HasValue)
            {
                throw new ArgumentException("决策事实缺少有效 token 或行动者");
            }
        }
    }

    /// <summary>逻辑移动已发生的事实；路径首尾必须与同一角色的前后位置一致。</summary>
    public sealed class BattleMovedPayload : BattleEventPayload
    {
        /// <summary>
        /// 捕获同一角色的移动前后态与路径；要求非空路径、有限坐标及首尾位置匹配。
        /// </summary>
        public BattleMovedPayload(
            int actorId,
            ActorViewSnapshot before,
            ActorViewSnapshot after,
            IEnumerable<BattlePoint> path,
            string abilityId = null
        ) : base(
            BattleEventKind.Moved,
            actorId,
            before: before,
            after: after,
            path: path,
            abilityId: abilityId
        )
        {
            PayloadContracts.Transition(actorId, before, after);
            PayloadContracts.OptionalAbility(abilityId);
            if (Path.Count == 0 || Path[0] != before.Position || Path[Path.Count - 1] != after.Position)
            {
                throw new ArgumentException("移动路径必须匹配前后位置");
            }

            foreach (var point in Path)
            {
                if (!point.IsFinite)
                {
                    throw new ArgumentException("移动事实路径必须有限");
                }
            }
        }
    }

    /// <summary>当前仅支持 EP 的资源变化事实；Amount 是变化后减变化前的有符号差值。</summary>
    public sealed class BattleResourceChangedPayload : BattleEventPayload
    {
        /// <summary>当前固定为 ep 的资源标识；其他资源须扩展明确的载荷契约。</summary>
        public string ResourceId
        {
            get;
        }

        /// <summary>
        /// 捕获 EP 变化并校验 amount 等于后态减前态；扣费为负数，不以绝对值表示。
        /// </summary>
        public BattleResourceChangedPayload(
            int actorId,
            ActorViewSnapshot before,
            ActorViewSnapshot after,
            int amount,
            string abilityId = null,
            string resourceId = "ep"
        ) : base(
            BattleEventKind.ResourceChanged,
            actorId,
            before: before,
            after: after,
            amount: amount,
            abilityId: abilityId
        )
        {
            PayloadContracts.Transition(actorId, before, after);
            PayloadContracts.OptionalAbility(abilityId);
            if (resourceId != "ep" || (long)after.Ep - before.Ep != amount)
            {
                throw new ArgumentException("资源事实必须声明 ep 并匹配变化量");
            }

            ResourceId = resourceId;
        }
    }

    /// <summary>行动生命周期事实；能力 ID 与目标共用，Kind 在本载荷族内区分开始、吟唱及取消阶段。</summary>
    public sealed class BattleActionPayload : BattleEventPayload
    {
        /// <summary>
        /// 校验生命周期分类、能力 ID 和互斥目标字段；吟唱开始须有待结算信息，完成或取消须清除原吟唱。
        /// </summary>
        public BattleActionPayload(
            BattleEventKind kind,
            int actorId,
            string abilityId,
            ActorViewSnapshot before,
            ActorViewSnapshot after,
            int? targetActorId = null,
            BattlePoint? groundTarget = null,
            string diagnostic = null
        ) : base(
            kind,
            actorId,
            targetActorId,
            before,
            after,
            abilityId: abilityId,
            groundTarget: groundTarget,
            diagnostic: diagnostic
        )
        {
            if (kind
                != BattleEventKind.ActionStarted
                && kind
                != BattleEventKind.CastStarted
                && kind
                != BattleEventKind.CastCompleted
                && kind
                != BattleEventKind.CastCancelled)
            {
                throw new ArgumentException("非行动生命周期事实", nameof(kind));
            }

            PayloadContracts.Actor(actorId, after);
            if (!BattleContentValidator.ValidId(abilityId))
            {
                throw new ArgumentException("行动事实缺少合法能力 ID");
            }

            if (before != null)
            {
                PayloadContracts.Actor(actorId, before);
            }

            if (targetActorId.HasValue
                && targetActorId.Value
                <= 0
                || groundTarget.HasValue
                && !groundTarget.Value.IsFinite
                || targetActorId.HasValue
                && groundTarget.HasValue)
            {
                throw new ArgumentException("行动事实目标 schema 非法");
            }

            if (kind != BattleEventKind.ActionStarted && before == null)
            {
                throw new ArgumentException("吟唱事实必须提供前后快照");
            }

            if (kind
                == BattleEventKind.CastStarted
                && (after.CastAbilityId
                != abilityId
                || !after.CastingActionId.HasValue
                || !after.CastResolveAt.HasValue))
            {
                throw new ArgumentException("吟唱开始事实缺少待结算能力");
            }

            if ((kind
                == BattleEventKind.CastCompleted
                || kind
                == BattleEventKind.CastCancelled)
                && (before.CastAbilityId
                != abilityId
                || !before.CastingActionId.HasValue
                || after.CastingActionId.HasValue))
            {
                throw new ArgumentException("吟唱结束事实必须清除相同能力的待结算行动");
            }
        }
    }

    /// <summary>伤害已结算的事实；Amount 为请求伤害，HP 变化允许被零下界裁剪。</summary>
    public sealed class BattleDamageAppliedPayload : BattleEventPayload
    {
        /// <summary>
        /// 捕获目标伤害前后态；校验正来源 ID、非负请求量和归零裁剪后的 HP，不将请求量误作实际减少量。
        /// </summary>
        public BattleDamageAppliedPayload(
            int sourceActorId,
            int targetActorId,
            ActorViewSnapshot before,
            ActorViewSnapshot after,
            int amount,
            string abilityId = null
        ) : base(
            BattleEventKind.DamageApplied,
            sourceActorId,
            targetActorId,
            before,
            after,
            amount: amount,
            abilityId: abilityId
        )
        {
            PayloadContracts.Transition(targetActorId, before, after);
            PayloadContracts.OptionalAbility(abilityId);
            if (sourceActorId <= 0 || amount < 0 || after.Hp != Math.Max(0, before.Hp - amount))
            {
                throw new ArgumentException("伤害事实与目标 HP 不匹配");
            }
        }
    }

    /// <summary>治疗已结算的事实；Amount 为实际恢复量，前态必须存活，当前不支持复活。</summary>
    public sealed class BattleHealedPayload : BattleEventPayload
    {
        /// <summary>
        /// 捕获存活目标的治疗前后态；amount 必须等于实际 HP 增量，因满血裁剪而未恢复的量不进入事实。
        /// </summary>
        public BattleHealedPayload(
            int sourceActorId,
            int targetActorId,
            ActorViewSnapshot before,
            ActorViewSnapshot after,
            int amount,
            string abilityId = null
        ) : base(
            BattleEventKind.Healed,
            sourceActorId,
            targetActorId,
            before,
            after,
            amount: amount,
            abilityId: abilityId
        )
        {
            PayloadContracts.Transition(targetActorId, before, after);
            PayloadContracts.OptionalAbility(abilityId);
            if (sourceActorId <= 0 || amount < 0 || (long)after.Hp - before.Hp != amount || !before.IsAlive)
            {
                throw new ArgumentException("治疗事实与实际恢复量不匹配，本版不支持复活");
            }
        }
    }

    /// <summary>防御姿态已写入的事实；前后快照属于同一角色，姿态由 After 表达。</summary>
    public sealed class BattleDefenseChangedPayload : BattleEventPayload
    {
        /// <summary>
        /// 捕获同一角色防御姿态写入前后态；具体姿态从 After 读取，不额外携带布尔副本。
        /// </summary>
        public BattleDefenseChangedPayload(
            int actorId,
            ActorViewSnapshot before,
            ActorViewSnapshot after,
            string abilityId = null
        ) : base(
            BattleEventKind.DefenseChanged,
            actorId,
            before: before,
            after: after,
            abilityId: abilityId
        )
        {
            PayloadContracts.Transition(actorId, before, after);
            PayloadContracts.OptionalAbility(abilityId);
        }
    }

    /// <summary>死亡清理已完成的事实；后态必须死亡且不再持有就绪、吟唱或状态实例。</summary>
    public sealed class BattleActorDiedPayload : BattleEventPayload
    {
        /// <summary>
        /// 捕获已完成死亡清理的角色后态；就绪、吟唱和有限状态必须已失效，清理由运行时完成。
        /// </summary>
        public BattleActorDiedPayload(
            int actorId,
            ActorViewSnapshot before,
            ActorViewSnapshot after
        ) : base(
            BattleEventKind.ActorDied,
            actorId,
            before: before,
            after: after
        )
        {
            PayloadContracts.Transition(actorId, before, after);
            if (after.IsAlive || after.ReadyAt.HasValue || after.CastingActionId.HasValue || after.Statuses.Count != 0)
            {
                throw new ArgumentException("死亡事实必须完成就绪、吟唱和状态失效");
            }
        }
    }

    /// <summary>有限状态生命周期事实；携带实例快照与目标前后态，区分施加、周期和到期。</summary>
    public sealed class BattleStatusChangedPayload : BattleEventPayload
    {
        /// <summary>本事实对应的单次状态实例快照；到期事实保留被移除实例的调度信息。</summary>
        public BattleStatusSnapshot Status
        {
            get;
        }

        /// <summary>
        /// 校验实例身份和有限 AT 范围，并确认施加或周期后实例仍在目标列表、到期后已移除。
        /// </summary>
        public BattleStatusChangedPayload(
            BattleEventKind kind,
            BattleStatusSnapshot status,
            ActorViewSnapshot before,
            ActorViewSnapshot after,
            string abilityId = null
        ) : base(
            kind,
            status?.SourceActorId,
            status?.TargetActorId,
            before,
            after,
            abilityId: abilityId
        )
        {
            if (status == null)
            {
                throw new ArgumentNullException(nameof(status));
            }

            if (kind != BattleEventKind.StatusApplied && kind != BattleEventKind.StatusTicked && kind != BattleEventKind.StatusExpired)
            {
                throw new ArgumentException("非状态生命周期事实", nameof(kind));
            }

            PayloadContracts.Transition(status.TargetActorId, before, after);
            PayloadContracts.OptionalAbility(abilityId);
            if (status.InstanceId <= 0 || status.SourceActorId <= 0 || !BattleContentValidator.ValidId(
                status.StatusId
            )
                || status.Stacks
                <= 0
                || status.RemainingTicks
                < 0
                || status.AppliedAt
                < 0
                || status.ExpiresAt
                <= status.AppliedAt
                || status.NextTickAt.HasValue
                && (status.NextTickAt.Value
                <= status.AppliedAt
                || status.NextTickAt.Value
                > status.ExpiresAt))
            {
                throw new ArgumentException("状态事实 schema 非法");
            }

            var presentAfter = false;
            foreach (var item in after.Statuses)
            {
                if (item.InstanceId == status.InstanceId)
                {
                    presentAfter = true;
                }
            }

            if (presentAfter == (kind == BattleEventKind.StatusExpired))
            {
                throw new ArgumentException("状态事实与目标状态列表不匹配");
            }

            Status = status;
        }
    }

    /// <summary>玩家视角胜负已提交的全场事实。</summary>
    public sealed class BattleEndedPayload : BattleEventPayload
    {
        /// <summary>
        /// 校验胜负枚举并记录全场终局事实，不从表现侧重新计算胜负。
        /// </summary>
        public BattleEndedPayload(BattleOutcome outcome) : base(BattleEventKind.BattleEnded, outcome: outcome)
        {
            if (!Enum.IsDefined(typeof(BattleOutcome), outcome))
            {
                throw new ArgumentException("未知胜负结果");
            }
        }
    }

    /// <summary>运行故障已提交的全场事实；必须保留非空诊断供外部展示和重建。</summary>
    public sealed class BattleFaultedPayload : BattleEventPayload
    {
        /// <summary>
        /// 记录非空运行故障诊断；空白文本无法作为可追溯故障事实。
        /// </summary>
        public BattleFaultedPayload(string diagnostic) : base(BattleEventKind.Faulted, diagnostic: diagnostic)
        {
            if (string.IsNullOrWhiteSpace(diagnostic))
            {
                throw new ArgumentException("故障事实必须提供诊断");
            }
        }
    }

    /// <summary>具体事件载荷共用的 schema 校验；检查快照身份与数值一致性，不执行规则或修改运行态。</summary>
    internal static class PayloadContracts
    {
        /// <summary>
        /// 检查正角色 ID、匹配快照、有限位置朝向与 HP/EP 区间；失败抛出参数异常。
        /// </summary>
        internal static void Actor(int actorId, ActorViewSnapshot snapshot)
        {
            if (actorId
                <= 0
                || snapshot
                == null
                || snapshot.ActorId
                != actorId
                || !snapshot.Position.IsFinite
                || !snapshot.Facing.IsFinite
                || snapshot.Hp
                < 0
                || snapshot.Hp
                > snapshot.Definition.MaxHp
                || snapshot.Ep
                < 0
                || snapshot.Ep
                > snapshot.Definition.MaxEp)
            {
                throw new ArgumentException("事实角色与必填权威快照不匹配");
            }
        }

        /// <summary>
        /// 分别确认前后快照均属于指定角色；不在此推断或执行具体变化规则。
        /// </summary>
        internal static void Transition(int actorId, ActorViewSnapshot before, ActorViewSnapshot after)
        {
            Actor(actorId, before);
            Actor(actorId, after);
        }

        /// <summary>
        /// 能力 ID 可以为空；非空时须满足统一的稳定内容 ID 格式。
        /// </summary>
        internal static void OptionalAbility(string abilityId)
        {
            if (abilityId != null && !BattleContentValidator.ValidId(abilityId))
            {
                throw new ArgumentException("事实能力 ID 非法");
            }
        }
    }

    // 保留旧内部构造器供历史事件夹具迁移，生产运行只构造上面的具体类型。
    /// <summary>旧内部事件夹具的迁移载荷；保留旧字段包装，生产发布使用上面的具体事实类型。</summary>
    internal sealed class LegacyBattleEventPayload : BattleEventPayload
    {
        /// <summary>
        /// 将旧字段直接包装为迁移载荷，并将旧指令投影成能力 ID；不补充具体事实类型的严格 schema。
        /// </summary>
        internal LegacyBattleEventPayload(
            BattleEventKind kind,
            int? actorId,
            int? targetActorId,
            ActorViewSnapshot before,
            ActorViewSnapshot after,
            IEnumerable<BattlePoint> path,
            int amount,
            BattleCommandKind? command,
            BattlePoint? ground,
            BattleOutcome? outcome,
            long? token,
            string diagnostic
        ) : base(
            kind,
            actorId,
            targetActorId,
            before,
            after,
            path,
            amount,
            command.HasValue ? BattleAbilityIds.FromLegacy(command.Value) : null,
            ground,
            outcome,
            token,
            diagnostic
        )
        {
        }
    }
}
