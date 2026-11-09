using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 集中目标输入、阵营关系、目的地占位及实际命中筛选规则，仅读取当前事务快照。
    /// 行动规划先验证输入和瞄准；效果展开仍重新选择目标，延迟落地也使用同一筛选入口。
    /// </summary>
    internal sealed class BattleTargetingComponent : IBattleWorldComponent
    {
        /// <summary>
        /// 在寻路前检查能力要求的输入形态：单体只接受角色 ID，地面圆只接受地面点，自身不接受外部目标。
        /// 单体还要求角色存在、存活且关系允许；射程、地面可走性和视线留到移动目的地确定后检查。
        /// </summary>
        /// <returns>首个目标输入拒绝码；输入形态和单体关系有效时为 None。</returns>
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

        /// <summary>
        /// 检查移动目的地是否与另一存活角色的圆形占位相交，忽略行动者自身和已死亡角色。
        /// </summary>
        /// <param name="context">绑定当前修订的角色读取视角。</param>
        /// <param name="actorId">应从占位检查中排除的行动角色 ID。</param>
        /// <param name="destination">移动后的角色中心位置，单位米。</param>
        /// <param name="radius">行动角色的占位半径，单位米。</param>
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

        /// <summary>
        /// 比较两角色中心距离与半径之和，以米制占位容差允许接触边界附近的数值误差。
        /// 只判断几何重叠，不自行检查另一角色存活或排除自身，调用方负责筛选。
        /// </summary>
        /// <param name="point">待检测角色的中心，单位米。</param>
        /// <param name="radius">待检测角色的半径，单位米。</param>
        /// <param name="other">另一个角色的当前位置与定义半径。</param>
        internal static bool IsOccupied(BattlePoint point, double radius, ActorViewSnapshot other)
        {
            return point.DistanceTo(
                other.Position
            ) < radius + other.Definition.Radius - BattleRuleConstants.OccupancyToleranceMetres;
        }

        /// <summary>
        /// 从移动后的目的地依序检查地面点可走性、射程和必要视线，自身能力直接通过。
        /// 依赖 ValidateInput 已确认目标形态；选择自身为单体目标时使用移动后的自身位置。
        /// </summary>
        /// <param name="context">当前规划读取视角及空间查询端口。</param>
        /// <param name="actor">移动前角色快照，提供定义、身份与旧状态。</param>
        /// <param name="targeting">能力冻结的目标规则。</param>
        /// <param name="intent">已通过输入形态检查的目标输入。</param>
        /// <param name="destination">假定移动后的施法中心，单位米。</param>
        /// <returns>首个瞄准拒绝码；地面、射程和视线全部满足时为 None。</returns>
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

            var aimPoint = intent.GroundTarget ?? (intent.TargetActorId == actor.ActorId ? destination : context.Actor(
                intent.TargetActorId.Value
            ).Position);
            if (targeting.Kind == BattleTargetKind.GroundCircle && targeting.RequireWalkableGround && !context.Space.IsPointWalkable(
                aimPoint,
                0
            ))
            {
                return BattleRejectCode.UnwalkablePoint;
            }

            if (destination.DistanceTo(aimPoint) > targeting.RangeFor(actor.Definition))
            {
                return BattleRejectCode.OutOfRange;
            }

            if (targeting.RequiresLineOfSight && !context.Space.HasLineOfSight(destination, aimPoint))
            {
                return BattleRejectCode.LineOfSightBlocked;
            }

            return BattleRejectCode.None;
        }

        /// <summary>
        /// 依据当前快照选择本次效果实际展开的目标，单体重新核验存活、关系、射程和视线。
        /// 地面圆按当前角色位置、关系、半径和从圆心出发的必要视线筛选；自身按投影位置计算。
        /// 范围遍历沿 ActorId 顺序，返回 ID 列表供效果计算；不会向调用方泄露可变角色。
        /// </summary>
        /// <param name="context">当前预览或落地的读取视角。</param>
        /// <param name="sourceId">施法者 ID。</param>
        /// <param name="ability">提供冻结目标规则的能力定义。</param>
        /// <param name="sourcePosition">施法者在本次计算中的位置；预览可使用尚未写入的目的地。</param>
        /// <param name="targetActorId">输入锁定的单体 ID；落地时允许已经不能命中。</param>
        /// <param name="ground">已验证的地面圆心，单位米；地面能力要求有值。</param>
        /// <returns>按展开顺序排列的目标 ID；延迟单体失效时可为空。</returns>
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
                    var targetPosition = target.ActorId == sourceId ? sourcePosition : target.Position;
                    if (sourcePosition.DistanceTo(
                        targetPosition
                    ) <= targeting.RangeFor(
                        source.Definition
                    ) && (!targeting.RequiresLineOfSight || context.Space.HasLineOfSight(
                        sourcePosition,
                        targetPosition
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
                    var targetPosition = target.ActorId == sourceId ? sourcePosition : target.Position;
                    if (target.IsAlive && targeting.AllowsTarget(
                        source.Definition,
                        target.Definition
                    ) && ground.Value.DistanceTo(
                        targetPosition
                    ) <= targeting.Radius && (!targeting.RequiresLineOfSight || context.Space.HasLineOfSight(
                        ground.Value,
                        targetPosition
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
