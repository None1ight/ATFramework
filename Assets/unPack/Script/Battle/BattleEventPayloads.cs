using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>已经提交的不可变事实。表现以具体载荷类型注册；旧 Kind/字段仅作迁移投影。</summary>
    public abstract class BattleEventPayload
    {
        public BattleEventKind Kind
        {
            get;
        }
        public int? ActorId
        {
            get;
        }
        public int? TargetActorId
        {
            get;
        }
        public ActorViewSnapshot Before
        {
            get;
        }
        public ActorViewSnapshot After
        {
            get;
        }
        public IReadOnlyList<BattlePoint> Path
        {
            get;
        }
        public int Amount
        {
            get;
        }
        public string AbilityId
        {
            get;
        }
        public BattlePoint? GroundTarget
        {
            get;
        }
        public BattleOutcome? Outcome
        {
            get;
        }
        public long? DecisionToken
        {
            get;
        }
        public string Diagnostic
        {
            get;
        }
        public bool RequiresProjection => After != null;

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

    public sealed class BattleDecisionOpenedPayload : BattleEventPayload
    {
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

    public sealed class BattleMovedPayload : BattleEventPayload
    {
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

    public sealed class BattleResourceChangedPayload : BattleEventPayload
    {
        public string ResourceId
        {
            get;
        }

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

    /// <summary>行动生命周期共用能力 ID 和目标；Kind 只在本载荷族内区分阶段。</summary>
    public sealed class BattleActionPayload : BattleEventPayload
    {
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

    public sealed class BattleDamageAppliedPayload : BattleEventPayload
    {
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

    public sealed class BattleHealedPayload : BattleEventPayload
    {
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

    public sealed class BattleDefenseChangedPayload : BattleEventPayload
    {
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

    public sealed class BattleActorDiedPayload : BattleEventPayload
    {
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

    public sealed class BattleStatusChangedPayload : BattleEventPayload
    {
        public BattleStatusSnapshot Status
        {
            get;
        }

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

    public sealed class BattleEndedPayload : BattleEventPayload
    {
        public BattleEndedPayload(BattleOutcome outcome) : base(BattleEventKind.BattleEnded, outcome: outcome)
        {
            if (!Enum.IsDefined(typeof(BattleOutcome), outcome))
            {
                throw new ArgumentException("未知胜负结果");
            }
        }
    }

    public sealed class BattleFaultedPayload : BattleEventPayload
    {
        public BattleFaultedPayload(string diagnostic) : base(BattleEventKind.Faulted, diagnostic: diagnostic)
        {
            if (string.IsNullOrWhiteSpace(diagnostic))
            {
                throw new ArgumentException("故障事实必须提供诊断");
            }
        }
    }

    internal static class PayloadContracts
    {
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

        internal static void Transition(int actorId, ActorViewSnapshot before, ActorViewSnapshot after)
        {
            Actor(actorId, before);
            Actor(actorId, after);
        }

        internal static void OptionalAbility(string abilityId)
        {
            if (abilityId != null && !BattleContentValidator.ValidId(abilityId))
            {
                throw new ArgumentException("事实能力 ID 非法");
            }
        }
    }

    // 保留旧内部构造器供历史事件夹具迁移，生产运行只构造上面的具体类型。
    internal sealed class LegacyBattleEventPayload : BattleEventPayload
    {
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
