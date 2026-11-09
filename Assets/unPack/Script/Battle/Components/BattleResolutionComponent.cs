using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 按效果展开顺序把受控结果落到当前事务，并在整批末尾统一处理新死亡角色。
    /// 公式计算归效果处理器，角色与状态写入归各自组件；本组件再根据双方存活事实确认胜负。
    /// </summary>
    internal sealed class BattleResolutionComponent : IBattleWorldComponent
    {
        /// <summary>
        /// 仅在局部 HP 表上顺序模拟伤害与治疗，把各次伤害的前后 HP 转换为预览。
        /// 前序结果致死后，同批后续伤害和治疗都跳过该目标，与真实落地规则一致；不修改当前角色。
        /// </summary>
        /// <returns>伤害项的有序预览；治疗只更新局部 HP，不单独生成伤害预览项。</returns>
        internal List<BattleDamagePreview> DamagePreviews(BattleReadContext context, List<BattleEffectOutcome> outcomes)
        {
            var previews = new List<BattleDamagePreview>();
            var projectedHpByActorId = new Dictionary<int, int>();
            foreach (var outcome in outcomes)
            {
                var target = context.Actor(outcome.TargetActorId);
                if (!projectedHpByActorId.TryGetValue(outcome.TargetActorId, out var hpBeforeOutcome))
                {
                    hpBeforeOutcome = target.Hp;
                }

                // 与落地一致：前序伤害致死后，本批后续伤害和治疗都跳过该目标。
                if (hpBeforeOutcome <= 0)
                {
                    continue;
                }

                if (outcome is BattleDamageOutcome damage)
                {
                    var hpAfterDamage = Math.Max(0, hpBeforeOutcome - damage.Amount);
                    previews.Add(new BattleDamagePreview(outcome.TargetActorId, damage.Amount, hpBeforeOutcome, hpAfterDamage));
                    projectedHpByActorId[outcome.TargetActorId] = hpAfterDamage;
                }
                else if (outcome is BattleHealOutcome heal)
                {
                    projectedHpByActorId[outcome.TargetActorId] = (int)Math.Min(
                        target.Definition.MaxHp,
                        (long)hpBeforeOutcome + heal.Amount
                    );
                }
            }

            return previews;
        }

        /// <summary>
        /// 按既有顺序应用已验证的受控结果，任何目标一旦 HP 归零，本批后续结果都跳过它。
        /// 所有结果处理完成后，再按原角色列表的 ActorId 顺序清理本批新死亡角色：
        /// 撤销就绪／防御／吟唱，移除全部状态，最后发布 ActorDied。此方法不独立决定胜负。
        /// </summary>
        /// <param name="context">当前提交、吟唱完成或状态周期事务。</param>
        /// <param name="sourceId">效果来源角色 ID，周期来源允许已经死亡。</param>
        /// <param name="abilityId">关联能力 ID，供角色、状态与伤害事实追溯。</param>
        /// <param name="outcomes">效果组件已校验的结果列表，顺序就是本批应用顺序。</param>
        /// <param name="events">当前步骤的有序事实列表。</param>
        internal void ApplyOutcomes(
            BattleExecutionContext context,
            int sourceId,
            string abilityId,
            List<BattleEffectOutcome> outcomes,
            List<BattleEvent> events
        )
        {
            var aliveActorIdsBeforeOutcomes = new List<int>();
            foreach (var actor in context.Actors())
            {
                if (actor.IsAlive)
                {
                    aliveActorIdsBeforeOutcomes.Add(actor.ActorId);
                }
            }

            var actors = context.Get<BattleActorComponent>();
            var statuses = context.Get<BattleStatusComponent>();

            // 这里只应用已经展开的结果；不因前一项改变防御或状态而重新计算后续伤害公式。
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
            foreach (var targetId in aliveActorIdsBeforeOutcomes)
            {
                var actorBeforeDeathCleanup = context.Actor(targetId);
                if (actorBeforeDeathCleanup.IsAlive)
                {
                    continue;
                }

                actors.ClearOnDeath(context, targetId, events);
                statuses.RemoveAll(context, targetId, events);
                events.Add(context.Event(new BattleActorDiedPayload(targetId, actorBeforeDeathCleanup, context.Actor(targetId))));
            }
        }

        /// <summary>
        /// 根据当前事务中双方是否仍有存活角色确认战斗是否结束；双方尚存活时不写入。
        /// 玩家仍存活且敌方全灭为胜利，其余单方或双方全灭均为失败。结束时清空决策、
        /// 冻结结果及全体角色快照并追加 BattleEnded，后续时间轴不会再推进。
        /// </summary>
        /// <param name="context">初始化或结果落地之后、尚未接纳的执行事务。</param>
        /// <param name="events">当前步骤的事实列表，结束事实追加到列表末尾。</param>
        /// <returns>已写入结束状态时为 true；双方仍有存活角色时为 false。</returns>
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

            // 当前规则不设平局：玩家也全灭时即使敌方同时全灭，仍归为 Defeat。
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
