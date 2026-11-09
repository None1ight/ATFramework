using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>目标关系与空间命中的共同规则；普通预览和延迟落地使用同一只读算法。</summary>
    internal sealed class BattleTargetingComponent : IBattleWorldComponent
    {
        internal BattleRejectCode ValidateInput(
            BattleReadContext context,
            ActorViewSnapshot actor,
            BattleTargetingDefinition targeting,
            BattleActionIntent intent
        )
        {
            if (targeting.Kind == BattleTargetKind.SingleActor)
            {
                if (intent.GroundTarget.HasValue)
                {
                    return BattleRejectCode.UnexpectedTarget;
                }

                if (!intent.TargetActorId.HasValue || !context.TryActor(
                    intent.TargetActorId.Value,
                    out var target
                ) || !target.IsAlive || !targeting.AllowsTarget(
                    actor.Definition,
                    target.Definition
                ))
                {
                    return BattleRejectCode.InvalidTarget;
                }
            }
            else if (targeting.Kind == BattleTargetKind.GroundCircle)
            {
                if (intent.TargetActorId.HasValue)
                {
                    return BattleRejectCode.UnexpectedTarget;
                }

                if (!intent.GroundTarget.HasValue)
                {
                    return BattleRejectCode.InvalidTarget;
                }
            }
            else if (intent.TargetActorId.HasValue || intent.GroundTarget.HasValue)
            {
                return BattleRejectCode.UnexpectedTarget;
            }

            return BattleRejectCode.None;
        }

        internal bool DestinationOccupied(
            BattleReadContext context,
            int actorId,
            BattlePoint destination,
            double radius
        )
        {
            foreach (var other in context.Actors())
            {
                if (other.ActorId != actorId && other.IsAlive && IsOccupied(destination, radius, other))
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool IsOccupied(BattlePoint point, double radius, ActorViewSnapshot other)
        {
            return point.DistanceTo(
                other.Position
            ) < radius + other.Definition.Radius - BattleRuleConstants.OccupancyToleranceMetres;
        }

        internal BattleRejectCode ValidateAim(
            BattleReadContext context,
            ActorViewSnapshot actor,
            BattleTargetingDefinition targeting,
            BattleActionIntent intent,
            BattlePoint destination
        )
        {
            if (targeting.Kind == BattleTargetKind.Self)
            {
                return BattleRejectCode.None;
            }

            var point = intent.GroundTarget ?? (intent.TargetActorId == actor.ActorId ? destination : context.Actor(
                intent.TargetActorId.Value
            ).Position);
            if (targeting.Kind == BattleTargetKind.GroundCircle && targeting.RequireWalkableGround && !context.Space.IsPointWalkable(
                point,
                0
            ))
            {
                return BattleRejectCode.UnwalkablePoint;
            }

            if (destination.DistanceTo(point) > targeting.RangeFor(actor.Definition))
            {
                return BattleRejectCode.OutOfRange;
            }

            if (targeting.RequiresLineOfSight && !context.Space.HasLineOfSight(destination, point))
            {
                return BattleRejectCode.LineOfSightBlocked;
            }

            return BattleRejectCode.None;
        }

        internal List<int> SelectTargets(
            BattleReadContext context,
            int sourceId,
            BattleAbilityDefinition ability,
            BattlePoint sourcePosition,
            int? targetActorId,
            BattlePoint? ground
        )
        {
            var targets = new List<int>();
            var targeting = ability.Targeting;
            var source = context.Actor(sourceId);
            if (targeting.Kind == BattleTargetKind.Self)
            {
                targets.Add(sourceId);
            }
            else if (targeting.Kind == BattleTargetKind.SingleActor)
            {
                if (targetActorId.HasValue && context.TryActor(
                    targetActorId.Value,
                    out var target
                ) && target.IsAlive && targeting.AllowsTarget(
                    source.Definition,
                    target.Definition
                ))
                {
                    var position = target.ActorId == sourceId ? sourcePosition : target.Position;
                    if (sourcePosition.DistanceTo(
                        position
                    ) <= targeting.RangeFor(
                        source.Definition
                    ) && (!targeting.RequiresLineOfSight || context.Space.HasLineOfSight(
                        sourcePosition,
                        position
                    )))
                    {
                        targets.Add(target.ActorId);
                    }
                }
            }
            else
            {
                // Actors 按数值 ActorId 排序；同批目标顺序不依赖字典或注册顺序。
                foreach (var target in context.Actors())
                {
                    var position = target.ActorId == sourceId ? sourcePosition : target.Position;
                    if (target.IsAlive && targeting.AllowsTarget(
                        source.Definition,
                        target.Definition
                    ) && ground.Value.DistanceTo(
                        position
                    ) <= targeting.Radius && (!targeting.RequiresLineOfSight || context.Space.HasLineOfSight(
                        ground.Value,
                        position
                    )))
                    {
                        targets.Add(target.ActorId);
                    }
                }
            }

            return targets;
        }
    }
}
