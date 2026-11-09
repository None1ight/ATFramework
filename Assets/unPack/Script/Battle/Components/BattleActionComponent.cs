using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>一次规划只保存 ID、冻结输入与计算结果，不能携带 fork 里的可变 Actor。</summary>
    internal sealed class BattleActionPlan
    {
        internal int ActorId;
        internal BattleActionIntent Intent;
        internal BattleAbilityDefinition Ability;
        internal BattlePreview Preview;
        internal List<BattleEffectOutcome> Effects = new List<BattleEffectOutcome>();
    }

    /// <summary>行动验证、移动代价与施法恢复编排；具体角色、状态和结果写入交给所属组件。</summary>
    internal sealed class BattleActionComponent : IBattleWorldComponent
    {
        internal BattleActionPlan BuildPlan(BattleReadContext context, BattleActionIntent intent)
        {
            var plan = new BattleActionPlan
            {
                Intent = intent
            };
            BattleRejectCode rejection;
            if (context.Phase == BattlePhase.Ended)
            {
                rejection = BattleRejectCode.BattleEnded;
            }
            else if (context.Phase == BattlePhase.Faulted)
            {
                rejection = BattleRejectCode.BattleFaulted;
            }
            else if (context.Phase != BattlePhase.AwaitDecision)
            {
                rejection = BattleRejectCode.NotAwaitingDecision;
            }
            else if (intent == null || !Enum.IsDefined(
                typeof(BattleCommandKind),
                intent.Command
            ) || !BattleContentValidator.ValidId(
                intent.AbilityId
            ))
            {
                rejection = BattleRejectCode.InvalidCommand;
            }
            else if (intent.ActorId != context.DecisionActorId)
            {
                rejection = BattleRejectCode.WrongActor;
            }
            else if (intent.DecisionToken != context.DecisionToken)
            {
                rejection = BattleRejectCode.StaleDecisionToken;
            }
            else
            {
                rejection = BattleRejectCode.None;
            }

            if (rejection != BattleRejectCode.None)
            {
                return Rejected(context, plan, rejection);
            }

            var actor = context.Actor(intent.ActorId);
            plan.ActorId = actor.ActorId;
            if (!actor.IsAlive || actor.CastingActionId.HasValue)
            {
                throw new InvalidOperationException("决策角色状态损坏");
            }

            var destination = intent.Destination ?? actor.Position;
            if (!destination.IsFinite || (intent.GroundTarget.HasValue && !intent.GroundTarget.Value.IsFinite))
            {
                return Rejected(context, plan, BattleRejectCode.InvalidPoint);
            }

            BattleAbilityDefinition ability = null;
            foreach (var candidate in context.Initial.Definition.Abilities)
            {
                if (candidate.AbilityId == intent.AbilityId)
                {
                    ability = candidate;
                    break;
                }
            }

            if (ability == null)
            {
                return Rejected(context, plan, BattleRejectCode.SkillUnavailable);
            }

            plan.Ability = ability;
            var targeting = context.Get<BattleTargetingComponent>();
            rejection = targeting.ValidateInput(context, actor, ability.Targeting, intent);
            if (rejection != BattleRejectCode.None)
            {
                return Rejected(context, plan, rejection);
            }

            var granted = false;
            foreach (var id in actor.Definition.Abilities)
            {
                if (id == ability.AbilityId)
                {
                    granted = true;
                }
            }

            if (!granted)
            {
                return Rejected(context, plan, BattleRejectCode.SkillUnavailable);
            }

            if (actor.Ep < ability.EpCost)
            {
                return Rejected(context, plan, BattleRejectCode.InsufficientEp);
            }

            if (!context.Space.IsPointWalkable(destination, actor.Definition.Radius))
            {
                return Rejected(context, plan, BattleRejectCode.UnwalkablePoint);
            }

            IReadOnlyList<BattlePoint> path;
            if (destination == actor.Position)
            {
                path = Frozen.Copy(new[] { actor.Position });
            }
            else
            {
                var result = context.Space.FindPath(actor.Position, destination, actor.Definition.Radius);
                if (result == null)
                {
                    throw new InvalidOperationException("空间返回空路径对象");
                }

                if (result.Status != BattlePathStatus.Complete)
                {
                    return Rejected(context, plan, BattleRejectCode.IncompletePath);
                }

                path = result.Points;
            }

            if (path.Count == 0 || path[0] != actor.Position || path[path.Count - 1] != destination)
            {
                return Rejected(context, plan, BattleRejectCode.InvalidPath);
            }

            foreach (var point in path)
            {
                if (!point.IsFinite)
                {
                    throw new InvalidOperationException("空间返回非有限路径点");
                }
            }

            if (!context.Space.IsPathWalkable(path, actor.Definition.Radius))
            {
                return Rejected(context, plan, BattleRejectCode.InvalidPath);
            }

            var length = BattleMath.PathLength(path);
            if (length > actor.Definition.MovementBudget)
            {
                return Rejected(context, plan, BattleRejectCode.MovementBudgetExceeded);
            }

            if (targeting.DestinationOccupied(context, actor.ActorId, destination, actor.Definition.Radius))
            {
                return Rejected(context, plan, BattleRejectCode.DestinationOccupied);
            }

            rejection = targeting.ValidateAim(context, actor, ability.Targeting, intent, destination);
            if (rejection != BattleRejectCode.None)
            {
                return Rejected(context, plan, rejection);
            }

            var moveCost = BattleMath.CheckedCeiling(length * context.Rules.MovementAtPerMetre);
            long? resolve = ability.Timing.IsDelayed ? checked(context.At + BattleMath.SpeedAdjusted(
                ability.Timing.CastAt,
                actor.Definition.Speed
            )) : (long?)null;
            var nextReady = checked((resolve ?? context.At) + BattleMath.SpeedAdjusted(
                checked(ability.Timing.RecoveryAt + moveCost),
                actor.Definition.Speed
            ));
            plan.Effects = context.Get<BattleEffectComponent>().ResolveAbility(
                context,
                actor.ActorId,
                ability,
                destination,
                intent.TargetActorId,
                intent.GroundTarget,
                actor.Ep - ability.EpCost
            );
            var previews = context.Get<BattleResolutionComponent>().DamagePreviews(context, plan.Effects);
            plan.Preview = new BattlePreview(
                BattleRejectCode.None,
                context.Revision,
                destination,
                path,
                length,
                moveCost,
                ability.EpCost,
                resolve,
                nextReady,
                previews,
                effects: plan.Effects
            );
            return plan;
        }

        private static BattleActionPlan Rejected(
            BattleReadContext context,
            BattleActionPlan plan,
            BattleRejectCode code
        )
        {
            plan.Preview = new BattlePreview(code, context.Revision);
            return plan;
        }

        internal SubmitResult Commit(BattleExecutionContext context, BattleActionPlan plan)
        {
            if (plan.Preview.StateRevision != context.Revision || plan.Intent.DecisionToken != context.DecisionToken)
            {
                throw new InvalidOperationException("行动计划已离开所属事务修订");
            }

            context.Data.ActionId = checked(context.Data.ActionId + 1);
            var actionId = context.Data.ActionId;
            var actorId = plan.ActorId;
            var intent = plan.Intent;
            var ability = plan.Ability;
            var events = new List<BattleEvent>();
            context.Data.DecisionActorId = null;
            context.Data.DecisionToken = null;
            context.Data.Phase = BattlePhase.CanAdvance;
            var actors = context.Get<BattleActorComponent>();
            actors.Move(context, actorId, plan.Preview, ability.AbilityId, events);
            actors.SpendEp(context, actorId, ability.EpCost, ability.AbilityId, events);
            actors.FaceInput(context, actorId, intent.TargetActorId, intent.GroundTarget);
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.ActionStarted,
                        actorId,
                        ability.AbilityId,
                        null,
                        context.Actor(actorId),
                        intent.TargetActorId,
                        intent.GroundTarget
                    )
                )
            );
            var timeline = context.Get<BattleTimelineComponent>();
            if (ability.Timing.IsDelayed)
            {
                actors.StartCast(context, actorId, actionId, ability, intent, plan.Preview.ResolveAt.Value, events);
                timeline.AddEntry(
                    context,
                    plan.Preview.ResolveAt.Value,
                    BattleTimelineKind.CastComplete,
                    actorId,
                    actionId,
                    0
                );
            }
            else
            {
                context.Get<BattleResolutionComponent>().ApplyOutcomes(
                    context,
                    actorId,
                    ability.AbilityId,
                    plan.Effects,
                    events
                );
            }

            if (!context.Get<BattleResolutionComponent>().CheckVictory(
                context,
                events
            ) && context.Actor(
                actorId
            ).IsAlive)
            {
                timeline.ScheduleReady(context, actorId, plan.Preview.NextReadyAt.Value, actionId);
            }

            context.Data.Revision = checked(context.Data.Revision + 1);
            return new SubmitResult(
                true,
                BattleRejectCode.None,
                plan.Preview,
                context.Step(context.Publish(actionId, events)),
                actionId
            );
        }

        internal long CompleteCast(BattleExecutionContext context, int actorId, List<BattleEvent> events)
        {
            var actors = context.Get<BattleActorComponent>();
            var pending = actors.PendingCast(context, actorId);
            var actor = context.Actor(actorId);
            // 只锁定能力与输入 ID，落地时用当前事务重新选择目标和计算结果。
            var outcomes = context.Get<BattleEffectComponent>().ResolveAbility(
                context,
                actorId,
                pending.Ability,
                actor.Position,
                pending.TargetActorId,
                pending.GroundTarget,
                actor.Ep
            );
            actors.CompleteCast(context, actorId, events);
            context.Get<BattleResolutionComponent>().ApplyOutcomes(
                context,
                actorId,
                pending.Ability.AbilityId,
                outcomes,
                events
            );
            return pending.ActionId;
        }
    }
}
