using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 在战斗准备阶段校验能力、Buff 与角色贡献之间的引用和效果配置。
    /// 只读取定义与效果注册表，按遍历顺序报告首个准备错误。
    /// </summary>
    internal static class BattleFeatureValidator
    {
        /// <summary>
        /// 依次校验能力效果、Buff 引用与周期、角色贡献和规则，检查来源句柄在角色内唯一。
        /// 周期总 AT 的乘法溢出统一转为包含内容路径的准备异常。
        /// </summary>
        internal static void Validate(BattleDefinition definition, BattleEffectRegistry registry)
        {
            var abilityIds = new HashSet<string>(StringComparer.Ordinal);
            var actorIds = new HashSet<int>();
            foreach (var ability in definition.Abilities)
            {
                abilityIds.Add(ability.AbilityId);
                ValidateEffects(ability.Effects, ability.Parameters, definition, registry, "Abilities[" + ability.AbilityId + "]", false);
            }

            foreach (var actor in definition.Actors)
            {
                actorIds.Add(actor.ActorId);
            }

            foreach (var buff in definition.Features.Buffs.Definitions)
            {
                var path = buff.Origin.Length > 0 ? buff.Origin : "Buffs[" + buff.BuffId + "]";
                ValidateNames(buff.GrantedAbilities, abilityIds, path + ".GrantedAbilities");
                ValidateEffects(buff.OnApplyEffects, buff.OnApplyParameters, definition, registry, path + ".OnApplyEffects", false);
                ValidateEffects(buff.TickEffects, buff.TickParameters, definition, registry, path + ".TickEffects", false, true);
                ValidateRules(buff.Reactions, buff.ContextRules, definition, registry, path);
                try
                {
                    _ = checked(buff.TickIntervalAt * buff.TickCount);
                }
                catch (OverflowException)
                {
                    throw new BattlePreparationException(path + ".TickIntervalAt: 总周期 AT 溢出");
                }
            }

            var sourceHandles = new HashSet<string>(StringComparer.Ordinal);
            foreach (var contribution in definition.Features.Contributions)
            {
                var path = "Contributions[" + contribution.ActorId + ":" + contribution.SourceHandle + "]";
                Require(actorIds.Contains(contribution.ActorId), path + ".ActorId: 角色不存在");
                Require(
                    sourceHandles.Add(contribution.ActorId + ":" + contribution.SourceHandle),
                    path + ".SourceHandle: 重复来源句柄");
                foreach (var modifier in contribution.Modifiers)
                {
                    Require(modifier != null, path + ".Modifiers: 空记录");
                }

                ValidateNames(contribution.Tags, null, path + ".Tags");
                ValidateNames(contribution.GrantedAbilities, abilityIds, path + ".GrantedAbilities");
                ValidateRules(contribution.Reactions, contribution.ContextRules, definition, registry, path);
            }
        }

        /// <summary>
        /// 检查反应绑定数量、反应与上下文规则各自的 ID 唯一性，以及效果和能力引用。
        /// 两类规则分别维护 ID 集合，按定义顺序完成校验。
        /// </summary>
        private static void ValidateRules(
            IReadOnlyList<BattleReactionRule> reactions,
            IReadOnlyList<BattleContextRule> contexts,
            BattleDefinition definition,
            BattleEffectRegistry registry,
            string path
        )
        {
            Require(reactions.Count <= BattleFeatureLimits.MaxBindingsPerActor, path + ".Reactions: 超过单角色绑定上限");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in reactions)
            {
                Require(rule != null && ids.Add(rule.RuleId), path + ".Reactions: 空记录或重复 RuleId");
                ValidateEffects(rule.Effects, rule.Parameters, definition, registry, path + ".Reactions[" + rule.RuleId + "]", true);
            }

            ids.Clear();
            foreach (var rule in contexts)
            {
                Require(rule != null && ids.Add(rule.RuleId), path + ".ContextRules: 空记录或重复 RuleId");
                if (rule.AbilityId.Length > 0)
                {
                    Require(
                        HasAbility(definition, rule.AbilityId),
                        path + ".ContextRules[" + rule.RuleId + "].AbilityId: 能力不存在");
                }
            }
        }

        /// <summary>
        /// 按效果索引检查数量、规格与引用；实际损血比例规格仅允许出现在反应中。
        /// 周期列表仅接受伤害或治疗规格，注册表与引用查找异常补充内容路径后作为准备错误抛出。
        /// </summary>
        /// <param name="effects">当前定义的有序效果列表。</param>
        /// <param name="definition">提供能力、Buff 与旧状态引用的战斗定义。</param>
        /// <param name="registry">负责校验各效果规格的处理器注册表。</param>
        /// <param name="path">当前内容节点的诊断路径。</param>
        /// <param name="reaction">当前列表是否属于反应规则。</param>
        /// <param name="tick">是否额外应用 Buff 周期效果的规格限制。</param>
        private static void ValidateEffects(
            IReadOnlyList<BattleEffectDefinition> effects,
            BattleEffectParameters hostParameters,
            BattleDefinition definition,
            BattleEffectRegistry registry,
            string path,
            bool reaction,
            bool tick = false
        )
        {
            Require(effects.Count <= 16, path + ": 单定义效果超过 16 项");
            for (var effectIndex = 0; effectIndex < effects.Count; effectIndex++)
            {
                var effect = effects[effectIndex];
                var field = path + ".Effects[" + effectIndex + "]";
                Require(effect != null, field + ": 空效果");
                if (effect.Spec is BattleEventAmountSpec eventAmount)
                {
                    var effective = BattleEffectAmounts.ResolveEffectiveParameters(effect, hostParameters);
                    var scaleBp = effective.ResolveScaleBp(eventAmount.ScaleKey);
                    Require(
                        reaction && effect.EffectId == BattleBuffEffectIds.EventAmount && scaleBp >= 0,
                        field + ": 实际损血比例效果仅供反应使用，万分比必须非负");
                }

                try
                {
                    registry.Validate(effect);
                    BattleEffectAmounts.ValidateHostParameters(effect, hostParameters, field);
                    if (effect.Spec is BattleApplyBuffSpec apply)
                    {
                        var buff = definition.Features.Buffs.Get(apply.BuffId);
                        var effective = BattleEffectAmounts.ResolveEffectiveParameters(effect, hostParameters);
                        var layers = effective.ResolveStacks(apply.StacksKey);
                        Require(layers > 0 && layers <= buff.MaxLayers, field + ".Layers: 超出 Buff 层数");
                    }
                    else if (effect.Spec is BattleRemoveBuffSpec remove && remove.BuffId.Length > 0)
                    {
                        definition.Features.Buffs.Get(remove.BuffId);
                    }
                    else if (effect.Spec is BattleApplyStatusSpec status)
                    {
                        definition.GetStatus(status.StatusId);
                    }
                }
                catch (Exception exception) when (!(exception is BattlePreparationException))
                {
                    throw new BattlePreparationException(field + ": " + exception.Message);
                }

                Require(
                    !tick || effect.Spec is BattlePhysicalDamageSpec || effect.Spec is BattleMagicDamageSpec
                        || effect.Spec is BattleDirectDamageSpec || effect.Spec is BattleHealSpec,
                    field + ": Buff 周期只支持伤害或治疗，其他效果应配置 OnApply 或反应");
            }
        }

        /// <summary>
        /// 按能力 ID 遍历静态定义，判断上下文规则引用的能力是否存在。
        /// </summary>
        private static bool HasAbility(BattleDefinition definition, string abilityId)
        {
            foreach (var ability in definition.Abilities)
            {
                if (ability.AbilityId == abilityId)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 拒绝空白或重复标识；提供允许集合时，同时要求每个标识都存在于该集合。
        /// </summary>
        private static void ValidateNames(IReadOnlyList<string> names, HashSet<string> allowed, string path)
        {
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in names)
            {
                Require(
                    !string.IsNullOrWhiteSpace(name) && unique.Add(name) && (allowed == null || allowed.Contains(name)),
                    path + ": 空标识、重复标识或缺少引用: " + name);
            }
        }

        /// <summary>
        /// 在条件不成立时使用调用方提供的完整诊断信息抛出准备异常。
        /// </summary>
        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new BattlePreparationException(message);
            }
        }
    }
}
