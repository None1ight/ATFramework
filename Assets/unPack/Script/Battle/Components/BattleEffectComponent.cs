using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 以只读快照调用冻结注册表中的效果处理器，并把输出限制为核心支持的受控结果。
    /// 计算不写入玩法事实；结果随后由结算组件在候选事务中应用，处理器也无法取得执行上下文。
    /// </summary>
    internal sealed class BattleEffectComponent : IBattleWorldComponent
    {
        /// <summary>
        /// 重新选择本次命中目标，构造移动后、扣费后及瞄准后的施法者投影视图，再按目标与效果顺序展开。
        /// 同一目标的多个效果使用同一份读取快照，不把前一项结果提前写入供后一项计算。
        /// 预览和延迟落地共用此入口，区别由传入的位置、EP 和当前事务事实决定。
        /// </summary>
        /// <param name="context">当前规划或落地读取视角。</param>
        /// <param name="sourceId">施法者 ID。</param>
        /// <param name="ability">本场冻结能力定义。</param>
        /// <param name="sourcePosition">本次计算假定的施法位置，单位米。</param>
        /// <param name="targetActorId">输入锁定的单体目标 ID；实际命中仍重新筛选。</param>
        /// <param name="ground">输入锁定的地面中心，单位米。</param>
        /// <param name="sourceEp">投影视图中的 EP；预览传扣费后值，延迟落地传当前已扣费事实。</param>
        /// <returns>按目标和效果顺序展开并校验的受控结果；无命中时为空列表。</returns>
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

            // 投影只替换本次计算需要的来源事实；不把移动、扣费或朝向写入角色。
            var sourceView = context.Get<BattleActorComponent>().Project(source, sourcePosition, sourceEp, facing);
            var targetViews = new List<ActorViewSnapshot>();
            foreach (var targetId in targets)
            {
                var targetView = targetId == sourceId ? sourceView : context.Actor(targetId);
                targetViews.Add(targetView);
            }

            return ResolveWave(context, sourceView, targetViews, ability.Effects, ability.AbilityId, null, true);
        }

        /// <summary>按效果优先、目标次序计算整波结果；先精确上下文倍率，再独立暴击，尚不写入角色。</summary>
        internal List<BattleEffectOutcome> ResolveWave(
            BattleReadContext context,
            ActorViewSnapshot source,
            IReadOnlyList<ActorViewSnapshot> targets,
            IReadOnlyList<BattleEffectDefinition> effects,
            string abilityId,
            BattleCombatFact trigger,
            bool allowCritical,
            string effectPath = null
        )
        {
            var results = new List<BattleEffectOutcome>();
            for (var effectIndex = 0; effectIndex < effects.Count; effectIndex++)
            {
                var effect = effects[effectIndex];
                foreach (var target in targets)
                {
                    var produced = new List<BattleEffectOutcome>();
                    if (effect.Spec is BattleEventAmountSpec eventAmount)
                    {
                        if (trigger == null)
                        {
                            throw new InvalidOperationException("实际损血比例效果只能由反应事实驱动");
                        }

                        var amount = checked((int)((long)trigger.ActualHpLoss * eventAmount.Numerator / eventAmount.Denominator));
                        produced.Add(eventAmount.Heal ? (BattleEffectOutcome)new BattleHealOutcome(target.ActorId, amount)
                            : new BattleDamageOutcome(target.ActorId, amount));
                    }
                    else
                    {
                        ResolveEffects(context, new BattleEffectContext(source, target, context.Rules, abilityId, context.At),
                            new[] { effect }, produced);
                    }

                    foreach (var outcome in produced)
                    {
                        var origin = new BattleOutcomeOrigin
                        {
                            SourceActorId = source.ActorId,
                            SourceView = source,
                            Source = BattleSourceIdentity.Ability(source.ActorId, abilityId),
                            SourceHandle = BattleSourceIdentity.Ability(source.ActorId, abilityId).Key,
                            AbilityId = abilityId,
                            EffectPath = (effectPath ?? abilityId) + "/effects[" + effectIndex + "]/target[" + target.ActorId + "]",
                            ContentOrigin = abilityId
                        };
                        var resolved = outcome;
                        if (outcome is BattleDamageOutcome damage)
                        {
                            var amount = ScaleContextDamage(context, source, target, abilityId, damage.Amount);
                            var canCrit = allowCritical
                                && (effect.Spec is BattlePhysicalDamageSpec || effect.Spec is BattleMagicDamageSpec);
                            if (canCrit && context is BattleExecutionContext execution)
                            {
                                origin.Critical = execution.Random.RollProbability(source.Attributes.CritRate);
                                if (origin.Critical)
                                {
                                    amount = BattleAttributeMath.ScaleBasisPoints(amount, new[] { source.Attributes.CritMultiplier });
                                }
                            }

                            resolved = new BattleDamageOutcome(target.ActorId, amount);
                        }

                        resolved.Origin = origin;
                        results.Add(resolved);
                    }
                }
            }

            return results;
        }

        /// <summary>
        /// 以本跳递减次数之前的状态快照展开周期效果，再应用公共伤害上下文倍率，不引入周期暴击。
        /// 来源按实例原 ID 读取，允许已死亡；此入口不推进跳数，也不移除状态。
        /// </summary>
        /// <param name="context">已移动到周期 AT 的读取视角。</param>
        /// <param name="status">本跳计算前的状态快照，包含层数与剩余次数。</param>
        /// <param name="definition">实例绑定的冻结状态定义。</param>
        /// <param name="abilityId">最初施加状态的能力 ID，供计算与事实追溯。</param>
        internal List<BattleEffectOutcome> ResolveStatus(
            BattleReadContext context,
            BattleStatusSnapshot status,
            BattleStatusDefinition definition,
            string abilityId
        )
        {
            var outcomes = new List<BattleEffectOutcome>();
            var source = context.Actor(status.SourceActorId);
            var target = context.Actor(status.TargetActorId);
            ResolveEffects(
                context,
                new BattleEffectContext(
                    source,
                    target,
                    context.Rules,
                    abilityId,
                    context.At,
                    status
                ),
                definition.TickEffects,
                outcomes
            );
            for (var index = 0; index < outcomes.Count; index++)
            {
                if (outcomes[index] is BattleDamageOutcome damage)
                {
                    var amount = ScaleContextDamage(context, source, target, abilityId, damage.Amount);
                    outcomes[index] = new BattleDamageOutcome(damage.TargetActorId, amount);
                }
            }

            return outcomes;
        }

        /// <summary>对处理器完成基础公式与叠层计算后的请求伤害统一应用上下文倍率，不判定暴击。</summary>
        private static int ScaleContextDamage(BattleReadContext context, ActorViewSnapshot source,
            ActorViewSnapshot target, string abilityId, int amount)
        {
            var multipliers = BattleReactionRuntime.ContextMultipliers(context, source, target, abilityId);
            return BattleAttributeMath.ScaleBasisPoints(amount, multipliers);
        }

        /// <summary>
        /// 按定义顺序调用处理器，校验输出数量、目标、受控类型、非负数值及状态层数后追加到同一结果表。
        /// 每个结果只能作用于当前选定目标；周期上下文禁止递归施加新状态，并预检新状态的时间区间。
        /// 任何处理器异常或契约违例继续抛出，由调用方事务边界统一处理。
        /// </summary>
        /// <param name="context">提供冻结注册表、定义及角色存在性检查的读取视角。</param>
        /// <param name="effectContext">仅包含当前来源、目标和规则快照的受限计算上下文。</param>
        /// <param name="effects">当前能力或状态的有序效果定义。</param>
        /// <param name="outcomes">本次完整展开的累积列表，上限按所有已展开目标共同计算。</param>
        /// <exception cref="InvalidOperationException">处理器输出为空或违反结果数量、目标、类型和状态约束。</exception>
        private void ResolveEffects(
            BattleReadContext context,
            BattleEffectContext effectContext,
            IReadOnlyList<BattleEffectDefinition> effects,
            List<BattleEffectOutcome> outcomes
        )
        {
            foreach (var effect in effects)
            {
                // 处理器只返回候选结果，逐项校验通过后才能进入稍后的真实落地阶段。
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

                    if (!(outcome is BattleDamageOutcome) && !(outcome is BattleHealOutcome)
                        && !(outcome is BattleDefenseOutcome)
                        && !(outcome is BattleApplyStatusOutcome)
                        && !(outcome is BattleApplyBuffOutcome)
                        && !(outcome is BattleRemoveBuffOutcome)
                        && !(outcome is BattleReleaseSourceOutcome))
                    {
                        throw new InvalidOperationException("未知受控效果类型");
                    }

                    if (outcome is BattleApplyBuffOutcome buff)
                    {
                        var definition = context.Initial.Definition.Features.Buffs.Get(buff.BuffId);
                        if (buff.Layers <= 0 || buff.Layers > definition.MaxLayers)
                        {
                            throw new InvalidOperationException("Buff 层数超限");
                        }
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
