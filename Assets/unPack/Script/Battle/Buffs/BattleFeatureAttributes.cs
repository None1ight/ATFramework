using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 为 Run 贡献装配和战斗运行态提供属性计算入口，始终以角色基础定义和当前来源重新求值。
    /// 运行态结果缓存在角色特性状态中，由来源或 Buff 变化负责使缓存失效。
    /// </summary>
    public static class BattleFeatureAttributes
    {
        /// <summary>
        /// 收集指定角色的贡献修饰器并计算有效属性，供运行态之外的装配流程使用。
        /// 按输入顺序收集贡献，每个修饰器记录其所属来源键，基础定义保持只读。
        /// </summary>
        /// <param name="definition">待计算角色的基础定义，角色 ID 用于筛选贡献。</param>
        /// <param name="contributions">候选贡献集合；为空时仅使用角色基础属性。</param>
        /// <returns>基础属性与匹配贡献求值后的属性集合。</returns>
        public static BattleAttributeValues Calculate(
            ActorDefinition definition,
            IEnumerable<BattleActorContribution> contributions
        )
        {
            var modifiers = new List<BattleAttributeModifier>();
            foreach (var contribution in contributions ?? Array.Empty<BattleActorContribution>())
            {
                if (contribution.ActorId != definition.ActorId)
                {
                    continue;
                }

                foreach (var modifier in contribution.Modifiers)
                {
                    modifiers.Add(modifier.WithSource(contribution.Source.Key));
                }
            }

            var evaluator = new BattleAttributeEvaluator(BattleAttributeCatalog.Create(modifiers));
            return evaluator.Evaluate(BattleAttributeValues.FromDefinition(definition), modifiers);
        }

        /// <summary>
        /// 返回角色缓存的有效属性，缓存失效时按贡献与 Buff 层重新计算并写入当前角色状态。
        /// Buff 层身份由实例 ID 和层索引组合，供属性求值器区分同一来源下的各层修饰器。
        /// </summary>
        internal static BattleAttributeValues Calculate(BattleActorState actor)
        {
            if (actor.Features.CachedAttributes != null)
            {
                return actor.Features.CachedAttributes;
            }

            var modifiers = new List<BattleAttributeModifier>();
            foreach (var contribution in actor.Features.Contributions)
            {
                foreach (var modifier in contribution.Modifiers)
                {
                    modifiers.Add(modifier.WithSource(contribution.Source.Key));
                }
            }

            foreach (var instance in actor.Features.Buffs)
            {
                for (var layerIndex = 0; layerIndex < instance.Layers.Count; layerIndex++)
                {
                    foreach (var modifier in instance.Definition.Modifiers)
                    {
                        var layerIdentity = checked(instance.InstanceId * BattleFeatureLimits.MaxLayersPerBuff + layerIndex);
                        modifiers.Add(modifier.WithSource(instance.Source.Key, layerIdentity));
                    }
                }
            }

            actor.Features.CachedAttributes = actor.AttributeEvaluator.Evaluate(
                BattleAttributeValues.FromDefinition(actor.Definition),
                modifiers);
            return actor.Features.CachedAttributes;
        }
    }
}
