using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>角色事实写入边界；每次按 ID 取得当前事务对象，不持有上一笔事务的角色引用。</summary>
    internal sealed class BattleActorComponent : IBattleWorldComponent
    {
        internal void Initialize(BattleExecutionContext context)
        {
            foreach (var definition in context.Initial.Definition.Actors)
            {
                ActorInitialState source = null;
                foreach (var candidate in context.Initial.Actors)
                {
                    if (candidate.ActorId == definition.ActorId)
                    {
                        source = candidate;
                        break;
                    }
                }

                var actor = new BattleActorState
                {
                    Definition = definition,
                    Position = source.Position,
                    Facing = source.Facing,
                    Hp = source.Hp,
                    Ep = source.Ep
                };
                context.Data.Actors.Add(actor);
                context.Data.ActorsById.Add(definition.ActorId, actor);
            }

            context.Data.Actors.Sort((a, b) => a.Definition.ActorId.CompareTo(b.Definition.ActorId));
            var actors = context.Actors();
            foreach (var actor in actors)
            {
                if (!actor.IsAlive)
                {
                    continue;
                }

                if (!context.Space.IsPointWalkable(actor.Position, actor.Definition.Radius))
                {
                    throw new BattlePreparationException("角色 " + actor.ActorId + " 初始位置不可走");
                }

                foreach (var other in actors)
                {
                    if (other.IsAlive && other.ActorId < actor.ActorId && BattleTargetingComponent.IsOccupied(
                        actor.Position,
                        actor.Definition.Radius,
                        other
                    ))
                    {
                        throw new BattlePreparationException("初始站位重叠: " + other.ActorId + "/" + actor.ActorId);
                    }
                }
            }
        }

        internal ActorViewSnapshot View(BattleActorState actor)
        {
            var statuses = new List<BattleStatusSnapshot>();
            foreach (var status in actor.Statuses)
            {
                statuses.Add(status.View());
            }

            return new ActorViewSnapshot(
                actor.Definition,
                actor.Position,
                actor.Facing,
                actor.Hp,
                actor.Ep,
                actor.Defending,
                actor.Alive ? actor.ReadyAt : null,
                actor.Cast?.ActionId,
                actor.Cast?.ResolveAt,
                actor.Cast?.GroundTarget,
                actor.Cast?.Ability.AbilityId,
                statuses
            );
        }

        internal ActorViewSnapshot Project(ActorViewSnapshot actor, BattlePoint position, int ep, BattlePoint facing)
        {
            return new ActorViewSnapshot(
                actor.Definition,
                position,
                facing,
                actor.Hp,
                ep,
                actor.IsDefending,
                actor.ReadyAt,
                actor.CastingActionId,
                actor.CastResolveAt,
                actor.CastGroundTarget,
                actor.CastAbilityId,
                actor.Statuses
            );
        }

        internal void Move(
            BattleExecutionContext context,
            int actorId,
            BattlePreview preview,
            string abilityId,
            List<BattleEvent> events
        )
        {
            var actor = context.Data.ActorsById[actorId];
            if (actor.Position == preview.Destination)
            {
                return;
            }

            var before = View(actor);
            var previous = actor.Position;
            actor.Position = preview.Destination;
            actor.Facing = BattleMath.Direction(previous, actor.Position, actor.Facing);
            events.Add(context.Event(new BattleMovedPayload(actorId, before, View(actor), preview.Path, abilityId)));
        }

        internal void SpendEp(
            BattleExecutionContext context,
            int actorId,
            int cost,
            string abilityId,
            List<BattleEvent> events
        )
        {
            if (cost == 0)
            {
                return;
            }

            var actor = context.Data.ActorsById[actorId];
            var before = View(actor);
            actor.Ep = checked(actor.Ep - cost);
            events.Add(context.Event(new BattleResourceChangedPayload(actorId, before, View(actor), -cost, abilityId)));
        }

        internal void FaceInput(BattleExecutionContext context, int actorId, int? targetActorId, BattlePoint? ground)
        {
            var actor = context.Data.ActorsById[actorId];
            if (targetActorId.HasValue)
            {
                actor.Facing = BattleMath.Direction(
                    actor.Position,
                    context.Actor(targetActorId.Value).Position,
                    actor.Facing
                );
            }
            else if (ground.HasValue)
            {
                actor.Facing = BattleMath.Direction(actor.Position, ground.Value, actor.Facing);
            }
        }

        internal void StartCast(
            BattleExecutionContext context,
            int actorId,
            long actionId,
            BattleAbilityDefinition ability,
            BattleActionIntent intent,
            long resolveAt,
            List<BattleEvent> events
        )
        {
            var actor = context.Data.ActorsById[actorId];
            var before = View(actor);
            actor.Cast = new BattlePendingCast
            {
                ActionId = actionId,
                ResolveAt = resolveAt,
                Ability = ability,
                TargetActorId = intent.TargetActorId,
                GroundTarget = intent.GroundTarget
            };
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.CastStarted,
                        actorId,
                        ability.AbilityId,
                        before,
                        View(actor),
                        intent.TargetActorId,
                        intent.GroundTarget
                    )
                )
            );
        }

        internal BattlePendingCast PendingCast(BattleExecutionContext context, int actorId)
        {
            return context.Data.ActorsById[actorId].Cast;
        }

        internal void CompleteCast(BattleExecutionContext context, int actorId, List<BattleEvent> events)
        {
            var actor = context.Data.ActorsById[actorId];
            var pending = actor.Cast;
            var before = View(actor);
            actor.Cast = null;
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.CastCompleted,
                        actorId,
                        pending.Ability.AbilityId,
                        before,
                        View(actor),
                        pending.TargetActorId,
                        pending.GroundTarget
                    )
                )
            );
        }

        internal long SetReady(BattleExecutionContext context, int actorId, long at)
        {
            var actor = context.Data.ActorsById[actorId];
            actor.ReadyGeneration = checked(actor.ReadyGeneration + 1);
            actor.ReadyAt = at;
            return actor.ReadyGeneration;
        }

        internal void OpenDecision(BattleExecutionContext context, int actorId, List<BattleEvent> events)
        {
            var actor = context.Data.ActorsById[actorId];
            if (actor.Cast != null)
            {
                throw new InvalidOperationException("角色仍吟唱时获得就绪权");
            }

            if (actor.Defending)
            {
                SetDefense(context, actorId, false, null, events);
            }

            actor.ReadyAt = null;
            context.Data.DecisionActorId = actorId;
            context.Data.DecisionSequence = checked(context.Data.DecisionSequence + 1);
            context.Data.DecisionToken = context.Data.DecisionSequence;
            context.Data.Phase = BattlePhase.AwaitDecision;
            events.Add(
                context.Event(new BattleDecisionOpenedPayload(actorId, View(actor), context.Data.DecisionToken.Value))
            );
        }

        internal void Damage(
            BattleExecutionContext context,
            int sourceId,
            int targetId,
            int amount,
            string abilityId,
            List<BattleEvent> events
        )
        {
            var actor = context.Data.ActorsById[targetId];
            var before = View(actor);
            actor.Hp = Math.Max(0, actor.Hp - amount);
            events.Add(
                context.Event(
                    new BattleDamageAppliedPayload(sourceId, targetId, before, View(actor), amount, abilityId)
                )
            );
        }

        internal void Heal(
            BattleExecutionContext context,
            int sourceId,
            int targetId,
            int amount,
            string abilityId,
            List<BattleEvent> events
        )
        {
            var actor = context.Data.ActorsById[targetId];
            var before = View(actor);
            var actual = (int)Math.Min((long)actor.Definition.MaxHp - actor.Hp, amount);
            actor.Hp += actual;
            events.Add(
                context.Event(new BattleHealedPayload(sourceId, targetId, before, View(actor), actual, abilityId))
            );
        }

        internal void SetDefense(
            BattleExecutionContext context,
            int actorId,
            bool defending,
            string abilityId,
            List<BattleEvent> events
        )
        {
            var actor = context.Data.ActorsById[actorId];
            var before = View(actor);
            actor.Defending = defending;
            events.Add(context.Event(new BattleDefenseChangedPayload(actorId, before, View(actor), abilityId)));
        }

        internal void ClearOnDeath(BattleExecutionContext context, int actorId, List<BattleEvent> events)
        {
            var actor = context.Data.ActorsById[actorId];
            actor.ReadyGeneration = checked(actor.ReadyGeneration + 1);
            actor.ReadyAt = null;
            if (actor.Defending)
            {
                SetDefense(context, actorId, false, null, events);
            }

            if (actor.Cast == null)
            {
                return;
            }

            var before = View(actor);
            var pending = actor.Cast;
            actor.Cast = null;
            events.Add(
                context.Event(
                    new BattleActionPayload(
                        BattleEventKind.CastCancelled,
                        actorId,
                        pending.Ability.AbilityId,
                        before,
                        View(actor),
                        pending.TargetActorId,
                        pending.GroundTarget,
                        "施法者死亡，已扣EP不返还"
                    )
                )
            );
        }
    }
}
