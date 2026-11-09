using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>本场全部可变事实的唯一所有者；事务只复制数据，不重建 World 或组件。</summary>
    internal sealed class BattleWorldData
    {
        internal readonly List<BattleActorState> Actors = new List<BattleActorState>();
        internal readonly Dictionary<int, BattleActorState> ActorsById = new Dictionary<int, BattleActorState>();
        internal readonly List<BattleTimelineItem> Timeline = new List<BattleTimelineItem>();
        internal BattlePhase Phase;
        internal long At;
        internal long Revision;
        internal long ActionId;
        internal long BatchId;
        internal long EventSequence;
        internal long DecisionSequence;
        internal long CreationSequence;
        internal long StatusSequence;
        internal int? DecisionActorId;
        internal long? DecisionToken;
        internal BattleResult Result;
        internal string Fault = "";
        internal BattleEventBatch InitialBatch;
        internal BattleEventBatch PendingFaultBatch;
        internal BattleWorldData Fork()
        {
            var copy = new BattleWorldData
            {
                Phase = Phase,
                At = At,
                Revision = Revision,
                ActionId = ActionId,
                BatchId = BatchId,
                EventSequence = EventSequence,
                DecisionSequence = DecisionSequence,
                CreationSequence = CreationSequence,
                StatusSequence = StatusSequence,
                DecisionActorId = DecisionActorId,
                DecisionToken = DecisionToken,
                // 定义、结果及事实批次均为不可变对象；复制待交付槽位，消费槽位不会影响另一份数据。
                Result = Result,
                Fault = Fault,
                InitialBatch = InitialBatch,
                PendingFaultBatch = PendingFaultBatch
            };
            foreach (var actor in Actors)
            {
                var actorCopy = actor.Copy();
                copy.Actors.Add(actorCopy);
                // 索引必须引用列表里的同一份复制对象，不能独立复制第二份角色。
                copy.ActorsById.Add(actorCopy.Definition.ActorId, actorCopy);
            }

            copy.Timeline.AddRange(Timeline); // 时间轴条目不可变，列表本身独立。
            return copy;
        }
    }

    internal sealed class BattleActorState
    {
        internal ActorDefinition Definition;
        internal BattlePoint Position;
        internal BattlePoint Facing;
        internal int Hp;
        internal int Ep;
        internal bool Defending;
        internal long ReadyGeneration;
        internal long? ReadyAt;
        internal BattlePendingCast Cast;
        internal readonly List<BattleStatusState> Statuses = new List<BattleStatusState>();
        internal bool Alive => Hp > 0;

        internal BattleActorState Copy()
        {
            var copy = new BattleActorState
            {
                Definition = Definition,
                Position = Position,
                Facing = Facing,
                Hp = Hp,
                Ep = Ep,
                Defending = Defending,
                ReadyGeneration = ReadyGeneration,
                ReadyAt = ReadyAt,
                Cast = Cast?.Copy()
            };
            foreach (var status in Statuses)
            {
                copy.Statuses.Add(status.Copy());
            }

            return copy;
        }
    }

    internal sealed class BattlePendingCast
    {
        internal long ActionId;
        internal long ResolveAt;
        internal BattleAbilityDefinition Ability;
        internal int? TargetActorId;
        internal BattlePoint? GroundTarget;
        internal BattlePendingCast Copy()
        {
            return (BattlePendingCast)MemberwiseClone();
        }
    }

    internal sealed class BattleStatusState
    {
        internal long InstanceId;
        internal long AppliedAt;
        internal long ExpiresAt;
        internal long? NextTickAt;
        internal BattleStatusDefinition Definition;
        internal int SourceActorId;
        internal int TargetActorId;
        internal int Stacks;
        internal int RemainingTicks;
        internal string AbilityId;
        internal BattleStatusState Copy()
        {
            return (BattleStatusState)MemberwiseClone();
        }

        internal BattleStatusSnapshot View()
        {
            return new BattleStatusSnapshot(
                InstanceId,
                Definition.StatusId,
                SourceActorId,
                TargetActorId,
                Stacks,
                AppliedAt,
                NextTickAt,
                ExpiresAt,
                RemainingTicks
            );
        }
    }
}
