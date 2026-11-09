using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ATFramework.Battle
{
    public enum BattleTeam
    {
        Player,
        Enemy
    }

    /// <summary>显式选择候选搜索策略，修改射程不会隐式改变策略。</summary>
    public enum BattleAiStrategy
    {
        FullCandidates,
        StationaryFirst
    }

    public enum BattleOpening
    {
        Normal,
        Preemptive,
        FixedFixture
    }

    public enum BattlePhase
    {
        CanAdvance,
        AwaitDecision,
        Ended,
        Faulted
    }

    public enum BattleCommandKind
    {
        Attack,
        Defend,
        Wait,
        Fireball,
        UseAbility
    }

    public enum BattleOutcome
    {
        Victory,
        Defeat
    }

    public enum BattleTimelineKind
    {
        CastComplete,
        ActorReady,
        StatusTick
    }

    public enum BattleRejectCode
    {
        None,
        NotAwaitingDecision,
        BattleEnded,
        BattleFaulted,
        WrongActor,
        StaleDecisionToken,
        InvalidPoint,
        InvalidTarget,
        UnexpectedTarget,
        SkillUnavailable,
        InsufficientEp,
        UnwalkablePoint,
        IncompletePath,
        InvalidPath,
        MovementBudgetExceeded,
        DestinationOccupied,
        OutOfRange,
        LineOfSightBlocked,
        InvalidCommand,
        InternalError
    }

    public enum BattleEventKind
    {
        DecisionOpened,
        Moved,
        ResourceChanged,
        ActionStarted,
        CastStarted,
        CastCompleted,
        DamageApplied,
        ActorDied,
        DefenseChanged,
        CastCancelled,
        BattleEnded,
        Faulted,
        Healed,
        StatusApplied,
        StatusTicked,
        StatusExpired
    }

    internal static class Frozen
    {
        public static IReadOnlyList<T> Copy<T>(IEnumerable<T> source)
        {
            return new ReadOnlyCollection<T>(new List<T>(source ?? Array.Empty<T>()));
        }
    }

    /// <summary>固定单位和规则容差；可调玩法数值保存在本场 BattleRules 中。</summary>
    public static class BattleRuleConstants
    {
        public const int SpeedReference = 100;
        public const int MillimetresPerMetre = 1000;
        public const double OccupancyToleranceMetres = 0.001;
    }

    /// <summary>本场冻结规则；未标单位的时间值均为尚未按速度折算的 AT。</summary>
    public sealed class BattleRules
    {
        public long InitialReadyBase
        {
            get;
        }
        public long AttackRecovery
        {
            get;
        }
        public long DefendRecovery
        {
            get;
        }
        public long WaitRecovery
        {
            get;
        }
        public long FireballCast
        {
            get;
        }
        public long FireballRecovery
        {
            get;
        }
        public int FireballEp
        {
            get;
        }
        public double FireballRange
        {
            get;
        }
        public double FireballRadius
        {
            get;
        }
        /// <summary>移动每米消耗的基础 AT，路径总长乘此系数后向上取整。</summary>
        public double MovementAtPerMetre
        {
            get;
        }
        public int FireballBaseDamage
        {
            get;
        }
        public int FireballMagicNumerator
        {
            get;
        }
        public int FireballMagicDenominator
        {
            get;
        }
        /// <summary>防御中的伤害除数；除后向上取整，伤害至少为 1。</summary>
        public int DefenseDamageDivisor
        {
            get;
        }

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

    public sealed class ActorDefinition
    {
        public int ActorId
        {
            get;
        }
        public string DisplayName
        {
            get;
        }
        public BattleTeam Team
        {
            get;
        }
        public int MaxHp
        {
            get;
        }
        public int MaxEp
        {
            get;
        }
        public int Attack
        {
            get;
        }
        public int MagicAttack
        {
            get;
        }
        public int Defense
        {
            get;
        }
        public int MagicDefense
        {
            get;
        }
        public int Speed
        {
            get;
        }
        public double MovementBudget
        {
            get;
        }
        public double AttackRange
        {
            get;
        }
        public double Radius
        {
            get;
        }
        public bool CanUseFireball
        {
            get;
        }
        public IReadOnlyList<string> Abilities
        {
            get;
        }
        public BattleAiStrategy AiStrategy
        {
            get;
        }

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
                    ? new[] { BattleAbilityIds.Attack, BattleAbilityIds.Defend, BattleAbilityIds.Wait, BattleAbilityIds.Fireball }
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

    public sealed class BattleDefinition
    {
        public string Version
        {
            get;
        }
        public IReadOnlyList<ActorDefinition> Actors
        {
            get;
        }
        public BattleRules Rules
        {
            get;
        }
        public IReadOnlyList<BattleAbilityDefinition> Abilities
        {
            get;
        }
        public IReadOnlyList<BattleStatusDefinition> Statuses
        {
            get;
        }
        internal bool UsesLegacyAbilityCatalog
        {
            get;
        }

        public BattleDefinition(
            IEnumerable<ActorDefinition> actors,
            string version = "demo-v0.1",
            BattleRules rules = null,
            IEnumerable<BattleAbilityDefinition> abilities = null,
            IEnumerable<BattleStatusDefinition> statuses = null
        )
        {
            Actors = Frozen.Copy(actors);
            Version = version ?? "";
            Rules = rules ?? new BattleRules();
            UsesLegacyAbilityCatalog = abilities == null;
            Abilities = Frozen.Copy(abilities ?? BattleBuiltInAbilities.Create(Rules));
            Statuses = Frozen.Copy(statuses);
        }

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

    public sealed class ActorInitialState
    {
        public int ActorId
        {
            get;
        }
        public BattlePoint Position
        {
            get;
        }
        public BattlePoint Facing
        {
            get;
        }
        public int Hp
        {
            get;
        }
        public int Ep
        {
            get;
        }
        public long? ReadyAt
        {
            get;
        }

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

    public sealed class BattleInitialSnapshot
    {
        public BattleDefinition Definition
        {
            get;
        }
        public IReadOnlyList<ActorInitialState> Actors
        {
            get;
        }
        public long At
        {
            get;
        }
        public BattleOpening Opening
        {
            get;
        }
        public int LeaderActorId
        {
            get;
        }
        public string SnapshotId
        {
            get;
        }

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

    public sealed class BattleActionIntent
    {
        public int ActorId
        {
            get;
        }
        public long DecisionToken
        {
            get;
        }
        public BattlePoint? Destination
        {
            get;
        }
        public BattleCommandKind Command
        {
            get;
        }
        public string AbilityId
        {
            get;
        }
        public int? TargetActorId
        {
            get;
        }
        public BattlePoint? GroundTarget
        {
            get;
        }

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
    }

    public sealed class BattleDamagePreview
    {
        public int TargetActorId
        {
            get;
        }
        public int Damage
        {
            get;
        }
        public int HpBefore
        {
            get;
        }
        public int HpAfter
        {
            get;
        }

        public BattleDamagePreview(int targetActorId, int damage, int hpBefore, int hpAfter)
        {
            TargetActorId = targetActorId;
            Damage = damage;
            HpBefore = hpBefore;
            HpAfter = hpAfter;
        }
    }

    public sealed class BattlePreview
    {
        public bool IsValid => RejectCode == BattleRejectCode.None;
        public BattleRejectCode RejectCode
        {
            get;
        }
        public string Message
        {
            get;
        }
        public long StateRevision
        {
            get;
        }
        public BattlePoint Destination
        {
            get;
        }
        public IReadOnlyList<BattlePoint> Path
        {
            get;
        }
        public double PathLength
        {
            get;
        }
        public long MovementAtCost
        {
            get;
        }
        public int EpCost
        {
            get;
        }
        public long? ResolveAt
        {
            get;
        }
        public long? NextReadyAt
        {
            get;
        }
        public IReadOnlyList<BattleDamagePreview> PredictedHits
        {
            get;
        }
        public IReadOnlyList<BattleEffectOutcome> PredictedEffects
        {
            get;
        }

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
            IEnumerable<BattleEffectOutcome> effects = null
        )
        {
            RejectCode = code;
            Message = diagnostic ?? BattleRejectMessages.Get(code);
            StateRevision = revision;
            Destination = destination;
            Path = Frozen.Copy(path);
            PathLength = pathLength;
            MovementAtCost = movementAtCost;
            EpCost = epCost;
            ResolveAt = resolveAt;
            NextReadyAt = nextReadyAt;
            PredictedHits = Frozen.Copy(hits);
            PredictedEffects = Frozen.Copy(effects);
        }
    }

    public sealed class ActorViewSnapshot
    {
        public ActorDefinition Definition
        {
            get;
        }
        public int ActorId => Definition.ActorId;
        public BattleTeam Team => Definition.Team;
        public BattlePoint Position
        {
            get;
        }
        public BattlePoint Facing
        {
            get;
        }
        public int Hp
        {
            get;
        }
        public int Ep
        {
            get;
        }
        public bool IsAlive => Hp > 0;
        public bool IsDefending
        {
            get;
        }
        public long? ReadyAt
        {
            get;
        }
        public long? CastingActionId
        {
            get;
        }
        public long? CastResolveAt
        {
            get;
        }
        public BattlePoint? CastGroundTarget
        {
            get;
        }
        public string CastAbilityId
        {
            get;
        }
        public IReadOnlyList<BattleStatusSnapshot> Statuses
        {
            get;
        }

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
            IEnumerable<BattleStatusSnapshot> statuses = null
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
        }
    }

    public sealed class BattleTimelineItem
    {
        public long At
        {
            get;
        }
        public BattleTimelineKind Kind
        {
            get;
        }
        public int ActorId
        {
            get;
        }
        public long CreationSequence
        {
            get;
        }
        public long? ActionId
        {
            get;
        }
        public long ReadyGeneration
        {
            get;
        }
        public long? StatusInstanceId
        {
            get;
        }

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

    public sealed class BattleResult
    {
        public BattleOutcome Outcome
        {
            get;
        }
        public long At
        {
            get;
        }
        public IReadOnlyList<ActorViewSnapshot> Actors
        {
            get;
        }

        internal BattleResult(BattleOutcome outcome, long at, IEnumerable<ActorViewSnapshot> actors)
        {
            Outcome = outcome;
            At = at;
            Actors = Frozen.Copy(actors);
        }
    }

    public sealed class BattleViewSnapshot
    {
        public BattleDefinition Definition
        {
            get;
        }
        public BattlePhase Phase
        {
            get;
        }
        public long At
        {
            get;
        }
        public long StateRevision
        {
            get;
        }
        public int? DecisionActorId
        {
            get;
        }
        public long? DecisionToken
        {
            get;
        }
        public IReadOnlyList<ActorViewSnapshot> Actors
        {
            get;
        }
        public IReadOnlyList<BattleTimelineItem> Timeline
        {
            get;
        }
        public BattleResult Result
        {
            get;
        }
        public string Fault
        {
            get;
        }
        public long LastActionId
        {
            get;
        }
        public long LastBatchId
        {
            get;
        }
        public long LastEventSequence
        {
            get;
        }
        public long LastDecisionToken
        {
            get;
        }
        public long LastCreationSequence
        {
            get;
        }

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
            long creationSequence
        )
        {
            Definition = definition;
            Phase = phase;
            At = at;
            StateRevision = revision;
            DecisionActorId = decisionActorId;
            DecisionToken = decisionToken;
            Actors = Frozen.Copy(actors);
            Timeline = Frozen.Copy(timeline);
            Result = result;
            Fault = fault ?? "";
            LastActionId = actionId;
            LastBatchId = batchId;
            LastEventSequence = eventSequence;
            LastDecisionToken = decisionSequence;
            LastCreationSequence = creationSequence;
        }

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

    /// <summary>事实信封；强类型载荷为权威，旧字段是只读兼容投影。</summary>
    public sealed class BattleEvent
    {
        public long Sequence
        {
            get;
        }
        public BattleEventPayload Payload
        {
            get;
        }
        public BattleEventKind Kind => Payload.Kind;
        public int? ActorId => Payload.ActorId;
        public int? TargetActorId => Payload.TargetActorId;
        public ActorViewSnapshot Before => Payload.Before;
        public ActorViewSnapshot After => Payload.After;
        public IReadOnlyList<BattlePoint> Path => Payload.Path;
        public int Amount => Payload.Amount;
        public string AbilityId => Payload.AbilityId;
        public BattleCommandKind? Command => AbilityId == null ? (BattleCommandKind?)null : BattleAbilityIds.Legacy(
            AbilityId
        );
        public BattlePoint? GroundTarget => Payload.GroundTarget;
        public BattleOutcome? Outcome => Payload.Outcome;
        public long? DecisionToken => Payload.DecisionToken;
        public string Diagnostic => Payload.Diagnostic;

        internal BattleEvent(long sequence, BattleEventPayload payload)
        {
            Sequence = sequence;
            Payload = payload ?? throw new ArgumentNullException(nameof(payload));
        }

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

    public sealed class BattleEventBatch
    {
        public long BatchId
        {
            get;
        }
        public long? ActionId
        {
            get;
        }
        public long At
        {
            get;
        }
        public IReadOnlyList<BattleEvent> Events
        {
            get;
        }

        internal BattleEventBatch(long batchId, long? actionId, long at, IEnumerable<BattleEvent> events)
        {
            BatchId = batchId;
            ActionId = actionId;
            At = at;
            Events = Frozen.Copy(events);
        }
    }

    public sealed class BattleStep
    {
        public BattleViewSnapshot Snapshot
        {
            get;
        }
        public BattlePhase Phase => Snapshot.Phase;
        public long At => Snapshot.At;
        public long StateRevision => Snapshot.StateRevision;
        public int? DecisionActorId => Snapshot.DecisionActorId;
        public long? DecisionToken => Snapshot.DecisionToken;
        public BattleResult Result => Snapshot.Result;
        public BattleEventBatch Batch
        {
            get;
        }

        internal BattleStep(BattleViewSnapshot snapshot, BattleEventBatch batch = null)
        {
            Snapshot = snapshot;
            Batch = batch;
        }
    }

    public sealed class SubmitResult
    {
        public bool Accepted
        {
            get;
        }
        public BattleRejectCode RejectCode
        {
            get;
        }
        public string Message
        {
            get;
        }
        public long? ActionId
        {
            get;
        }
        public BattlePreview Preview
        {
            get;
        }
        public BattleStep Step
        {
            get;
        }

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

    public sealed class BattlePreparationException : ArgumentException
    {
        public BattlePreparationException(string message) : base(message)
        {
        }
    }

    public static class BattleRejectMessages
    {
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
