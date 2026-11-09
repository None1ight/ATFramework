using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>向冻结处理器分发只读快照并校验受控结果；计算阶段从不写入玩法事实。</summary>
    internal sealed class BattleEffectComponent : IBattleWorldComponent
    {
        internal List<BattleEffectOutcome> ResolveAbility(
            BattleReadContext context,
            int sourceId,
            BattleAbilityDefinition ability,
            BattlePoint sourcePosition,
            int? targetActorId,
            BattlePoint? ground,
            int sourceEp
        )
        {
            var targets = context.Get<BattleTargetingComponent>().SelectTargets(
                context,
                sourceId,
                ability,
                sourcePosition,
                targetActorId,
                ground
            );
            var source = context.Actor(sourceId);
            var outcomes = new List<BattleEffectOutcome>();
            var facing = BattleMath.Direction(source.Position, sourcePosition, source.Facing);
            if (targetActorId.HasValue)
            {
                var target = context.Actor(targetActorId.Value);
                facing = BattleMath.Direction(
                    sourcePosition,
                    target.ActorId == sourceId ? sourcePosition : target.Position,
                    facing
                );
            }
            else if (ground.HasValue)
            {
                facing = BattleMath.Direction(sourcePosition, ground.Value, facing);
            }

            var sourceView = context.Get<BattleActorComponent>().Project(source, sourcePosition, sourceEp, facing);
            foreach (var targetId in targets)
            {
                var targetView = targetId == sourceId ? sourceView : context.Actor(targetId);
                ResolveEffects(
                    context,
                    new BattleEffectContext(sourceView, targetView, context.Rules, ability.AbilityId, context.At),
                    ability.Effects,
                    outcomes
                );
            }

            return outcomes;
        }

        internal List<BattleEffectOutcome> ResolveStatus(
            BattleReadContext context,
            BattleStatusSnapshot status,
            BattleStatusDefinition definition,
            string abilityId
        )
        {
            var outcomes = new List<BattleEffectOutcome>();
            ResolveEffects(
                context,
                new BattleEffectContext(
                    context.Actor(status.SourceActorId),
                    context.Actor(status.TargetActorId),
                    context.Rules,
                    abilityId,
                    context.At,
                    status
                ),
                definition.TickEffects,
                outcomes
            );
            return outcomes;
        }

        private void ResolveEffects(
            BattleReadContext context,
            BattleEffectContext effectContext,
            IReadOnlyList<BattleEffectDefinition> effects,
            List<BattleEffectOutcome> outcomes
        )
        {
            foreach (var effect in effects)
            {
                var produced = context.Effects.Get(effect.EffectId).Resolve(effectContext, effect);
                if (produced == null)
                {
                    throw new InvalidOperationException("效果处理器返回空集合: " + effect.EffectId);
                }

                if (produced.Count > BattleContentValidator.MaxOutcomesPerStep - outcomes.Count)
                {
                    throw new InvalidOperationException("效果展开超过本步上限");
                }

                foreach (var outcome in produced)
                {
                    if (outcomes.Count >= BattleContentValidator.MaxOutcomesPerStep)
                    {
                        throw new InvalidOperationException("效果展开超过本步上限");
                    }

                    if (outcome == null || outcome.TargetActorId != effectContext.Target.ActorId || !context.TryActor(
                        outcome.TargetActorId,
                        out _
                    ))
                    {
                        throw new InvalidOperationException("效果必须指向经过目标规则选择的当前目标");
                    }

                    if (outcome is BattleDamageOutcome damage && damage.Amount < 0 || outcome is BattleHealOutcome heal && heal.Amount < 0)
                    {
                        throw new InvalidOperationException("效果数量必须非负");
                    }

                    if (!(outcome
                        is BattleDamageOutcome)
                        && !(outcome
                        is BattleHealOutcome)
                        && !(outcome
                        is BattleDefenseOutcome)
                        && !(outcome
                        is BattleApplyStatusOutcome))
                    {
                        throw new InvalidOperationException("未知受控效果类型");
                    }

                    if (outcome is BattleApplyStatusOutcome status)
                    {
                        var definition = context.Initial.Definition.GetStatus(status.StatusId);
                        if (status.Stacks <= 0 || status.Stacks > definition.MaxStacks)
                        {
                            throw new InvalidOperationException("状态层数超限");
                        }

                        if (effectContext.Status != null)
                        {
                            throw new InvalidOperationException("周期效果不能递归施加状态");
                        }

                        _ = checked(context.At + checked(definition.IntervalAt * definition.TickCount));
                    }

                    outcomes.Add(outcome);
                }
            }
        }
    }
}
