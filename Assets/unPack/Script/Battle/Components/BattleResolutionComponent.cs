using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>协调受控结果落地与死亡/胜负；公式归效果处理器，角色和状态写入归各自组件。</summary>
    internal sealed class BattleResolutionComponent : IBattleWorldComponent
    {
        internal List<BattleDamagePreview> DamagePreviews(BattleReadContext context, List<BattleEffectOutcome> outcomes)
        {
            var previews = new List<BattleDamagePreview>();
            var hp = new Dictionary<int, int>();
            foreach (var outcome in outcomes)
            {
                var target = context.Actor(outcome.TargetActorId);
                if (!hp.TryGetValue(outcome.TargetActorId, out var before))
                {
                    before = target.Hp;
                }

                // 与落地一致：前序伤害致死后，本批后续伤害和治疗都跳过该目标。
                if (before <= 0)
                {
                    continue;
                }

                if (outcome is BattleDamageOutcome damage)
                {
                    var after = Math.Max(0, before - damage.Amount);
                    previews.Add(new BattleDamagePreview(outcome.TargetActorId, damage.Amount, before, after));
                    hp[outcome.TargetActorId] = after;
                }
                else if (outcome is BattleHealOutcome heal)
                {
                    hp[outcome.TargetActorId] = (int)Math.Min(target.Definition.MaxHp, (long)before + heal.Amount);
                }
            }

            return previews;
        }

        internal void ApplyOutcomes(
            BattleExecutionContext context,
            int sourceId,
            string abilityId,
            List<BattleEffectOutcome> outcomes,
            List<BattleEvent> events
        )
        {
            var aliveBefore = new List<int>();
            foreach (var actor in context.Actors())
            {
                if (actor.IsAlive)
                {
                    aliveBefore.Add(actor.ActorId);
                }
            }

            var actors = context.Get<BattleActorComponent>();
            var statuses = context.Get<BattleStatusComponent>();
            foreach (var outcome in outcomes)
            {
                var targetId = outcome.TargetActorId;
                if (!context.Actor(targetId).IsAlive)
                {
                    continue;
                }

                if (outcome is BattleDamageOutcome damage)
                {
                    actors.Damage(context, sourceId, targetId, damage.Amount, abilityId, events);
                }
                else if (outcome is BattleHealOutcome heal)
                {
                    actors.Heal(context, sourceId, targetId, heal.Amount, abilityId, events);
                }
                else if (outcome is BattleDefenseOutcome defense)
                {
                    actors.SetDefense(context, targetId, defense.Defending, abilityId, events);
                }
                else if (outcome is BattleApplyStatusOutcome status)
                {
                    statuses.Apply(context, sourceId, targetId, status, abilityId, events);
                }
            }

            // 整批结束后才清理死亡；ActorId 顺序及各项 Before/After 的捕获时机保持稳定。
            foreach (var targetId in aliveBefore)
            {
                var before = context.Actor(targetId);
                if (before.IsAlive)
                {
                    continue;
                }

                actors.ClearOnDeath(context, targetId, events);
                statuses.RemoveAll(context, targetId, events);
                events.Add(context.Event(new BattleActorDiedPayload(targetId, before, context.Actor(targetId))));
            }
        }

        internal bool CheckVictory(BattleExecutionContext context, List<BattleEvent> events)
        {
            var playerAlive = false;
            var enemyAlive = false;
            foreach (var actor in context.Actors())
            {
                if (actor.IsAlive)
                {
                    if (actor.Team == BattleTeam.Player)
                    {
                        playerAlive = true;
                    }
                    else
                    {
                        enemyAlive = true;
                    }
                }
            }

            if (playerAlive && enemyAlive)
            {
                return false;
            }

            var outcome = playerAlive ? BattleOutcome.Victory : BattleOutcome.Defeat;
            context.Data.Phase = BattlePhase.Ended;
            context.Data.DecisionActorId = null;
            context.Data.DecisionToken = null;
            context.Data.Result = new BattleResult(outcome, context.At, context.Actors());
            events.Add(context.Event(new BattleEndedPayload(outcome)));
            return true;
        }
    }
}
