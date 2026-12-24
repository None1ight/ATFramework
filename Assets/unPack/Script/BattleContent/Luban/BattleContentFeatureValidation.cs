using System;
using System.Collections.Generic;
using ATFramework.Battle.Content.Generated;

namespace ATFramework.Battle.Content
{
    /// <summary>校验新内容的单位、依赖和核心支持范围，保证冻结阶段不忽略任何已填写行为。</summary>
    internal sealed partial class BattleContentValidation
    {
        /// <summary>聚合新表的准备错误，并以完整记录和字段坐标报告未实现能力。</summary>
        private void ValidateFeatures()
        {
            foreach (var modifier in _tables.TbModifier.DataList)
            {
                var path = new RecordPath("Modifier", modifier.Id);
                var hasAttribute = EnumValue<BattleAttributeId>(modifier.Attribute, path, "attribute");
                EnumValue<BattleModifierOperation>(modifier.Operation, path, "operation");
                References(modifier.Dependencies, _tables.TbModifier.DataMap, path, "dependencies", "Modifier");
                Require(modifier.Unit == "Integer" || modifier.Unit == "Metres" || modifier.Unit == "Bp" || modifier.Unit == "Derived",
                    "InvalidUnit", path, "unit", "必须显式声明 Integer / Metres / Bp / Derived");
                var metres = hasAttribute && (modifier.Attribute == "MovementBudget" || modifier.Attribute == "AttackRange");
                var rate = modifier.Operation == "AddRateBp" || modifier.Operation == "MultiplyBp";
                Require(!rate || modifier.Unit == "Bp", "InvalidUnit", path, "unit", "比率操作必须使用 BP 单位");
                Require(rate || modifier.Unit == (metres ? "Metres" : "Integer") || modifier.Unit == "Derived",
                    "InvalidUnit", path, "unit", "平加和覆盖必须匹配属性单位");
                Number(modifier.Operation != "MultiplyBp" || modifier.Value >= 0, path, "value");
                Require(Finite(modifier.MetresValue), "InvalidUnit", path, "metresValue", "米制贡献必须有限");
                if (modifier.Unit == "Derived")
                {
                    EnumValue<BattleAttributeId>(modifier.SourceAttribute, path, "sourceAttribute");
                    Require(!metres && modifier.SourceAttribute != "MovementBudget" && modifier.SourceAttribute != "AttackRange"
                        && modifier.Operation == "Flat", "UnsupportedModifier", path, "sourceAttribute", "派生只支持本角色整数属性 Flat");
                    Require(modifier.Value == 0 && modifier.MetresValue == 0, "InvalidUnit", path, "value", "派生使用 coefficientBp，禁止额外常量被忽略");
                }
                else
                {
                    Require(modifier.Dependencies.Count == 0 && modifier.SourceAttribute == "" && modifier.CoefficientBp == 0,
                        "UnsupportedDependency", path, "sourceAttribute", "只有 Derived 可以声明实时依赖");
                    Require(modifier.Unit == "Metres" || modifier.MetresValue == 0, "InvalidUnit", path, "metresValue", "非米制操作不能携带米制值");
                    Require(modifier.Unit != "Metres" || modifier.Value == 0, "InvalidUnit", path, "value", "米制操作只能使用 metresValue");
                }

                foreach (var dependency in modifier.Dependencies)
                {
                    var target = _tables.TbModifier.GetOrDefault(dependency);
                    Require(target == null || target.Attribute == modifier.SourceAttribute, "InvalidDependency", path,
                        "dependencies", "依赖记录的目标属性必须等于 sourceAttribute");
                }
            }

            var visited = new HashSet<string>(StringComparer.Ordinal);
            foreach (var modifier in _tables.TbModifier.DataList)
            {
                VisitModifier(modifier.Id, new HashSet<string>(StringComparer.Ordinal), visited, new List<string>());
            }

            foreach (var buff in _tables.TbBuff.DataList)
            {
                var path = new RecordPath("Buff", buff.Id);
                EnumValue<BattleBuffDurationKind>(buff.DurationKind, path, "durationKind");
                EnumValue<BattleBuffStackPolicy>(buff.StackPolicy, path, "stackPolicy");
                EnumValue<BattleBuffSourceRead>(buff.SourceRead, path, "sourceRead");
                Require(buff.MergeScope == "PerSource", "UnsupportedMergeScope", path, "mergeScope", "首版只支持每来源独立层池");
                At(buff.DurationAt, path, "durationAt");
                At(buff.IntervalAt, path, "intervalAt");
                Number(buff.DurationKind != "FixedAt" || buff.DurationAt > 0, path, "durationAt");
                Number(buff.MaxStacks > 0 && buff.MaxStacks <= BattleFeatureLimits.MaxLayersPerBuff, path, "maxStacks");
                Number(buff.TickCount >= 0 && ((buff.IntervalAt > 0) == (buff.TickCount > 0)), path, "tickCount");
                Number(buff.TickCount <= 0 || buff.IntervalAt <= MaximumAt / buff.TickCount, path, "intervalAt");
                Number(buff.EventUses >= 0 && (buff.DurationKind != "EventUses" || buff.EventUses > 0), path, "eventUses");
                References(buff.Mods, _tables.TbModifier.DataMap, path, "mods", "Modifier");
                ValidateInlineModifiers(buff.InlineMods, path, "inlineMods");
                References(buff.GrantAbilities, _tables.TbAbility.DataMap, path, "grantAbilities", "Ability");
                References(buff.Reactions, _tables.TbReactionRule.DataMap, path, "reactions", "ReactionRule");
                References(buff.ContextRules, _tables.TbContextRule.DataMap, path, "contextRules", "ContextRule");
                Effects(buff.OnApply, path, "onApply");
                Effects(buff.Tick, path, "tick");
                if (!string.IsNullOrWhiteSpace(buff.DurationMode))
                {
                    EnumValue<BattleDurationMode>(buff.DurationMode, path, "durationMode");
                }
                if (!string.IsNullOrWhiteSpace(buff.DurationSignal))
                {
                    EnumValue<BattleLifecycleSignalKind>(buff.DurationSignal, path, "durationSignal");
                }
                Number(buff.OnApplyBaseValue >= 0, path, "onApplyBaseValue");
                Number(buff.OnApplyScaleBp >= 0, path, "onApplyScaleBp");
                Number(buff.OnApplyStacks > 0 && buff.OnApplyStacks <= BattleFeatureLimits.MaxLayersPerBuff, path, "onApplyStacks");
                Number(buff.TickBaseValue >= 0, path, "tickBaseValue");
                Number(buff.TickScaleBp >= 0, path, "tickScaleBp");
                Number(buff.Mods.Count + buff.InlineMods.Count <= BattleFeatureLimits.MaxModifiersPerActor / Math.Max(1, buff.MaxStacks), path, "mods");
                Number(buff.Reactions.Count <= BattleFeatureLimits.MaxBindingsPerActor, path, "reactions");
            }

            foreach (var rule in _tables.TbReactionRule.DataList)
            {
                var path = new RecordPath("ReactionRule", rule.Id);
                EnumValue<BattleReactionTrigger>(rule.EventKind, path, "eventKind");
                EnumValue<BattleReactionTarget>(rule.Target, path, "target");
                Require(rule.ProbabilityBp >= 0 && rule.ProbabilityBp <= 10000,
                    "InvalidBasisPoints", path, "probabilityBp", "概率必须为 0..10000 BP");
                Number(rule.MaximumCount >= -1, path, "maximumCount");
                At(rule.CooldownAt, path, "cooldownAt");
                if (!string.IsNullOrWhiteSpace(rule.CooldownMode))
                {
                    EnumValue<BattleDurationMode>(rule.CooldownMode, path, "cooldownMode");
                }
                if (!string.IsNullOrWhiteSpace(rule.CooldownSignal))
                {
                    EnumValue<BattleLifecycleSignalKind>(rule.CooldownSignal, path, "cooldownSignal");
                }
                Number(rule.BaseValue >= 0, path, "baseValue");
                Number(rule.ScaleBp >= 0, path, "scaleBp");
                Number(rule.Stacks > 0 && rule.Stacks <= BattleFeatureLimits.MaxLayersPerBuff, path, "stacks");
                Distance(rule.RadiusMeters, path, "radiusMeters");
                Number(rule.Target != "EnemiesNearOwner" || rule.RadiusMeters > 0, path, "radiusMeters");
                Condition(rule.Condition, path, "condition", false);
                Effects(rule.Effects, path, "effects");
                Number(rule.Effects.Count > 0, path, "effects");
            }

            foreach (var rule in _tables.TbContextRule.DataList)
            {
                var path = new RecordPath("ContextRule", rule.Id);
                Number(rule.DamageBp >= 0, path, "damageBp");
                Require(rule.HealBp == 10000, "UnsupportedContextRule", path, "healBp", "当前核心上下文仅修饰伤害，治疗必须为 10000 BP");
                if (rule.AbilityId != "")
                {
                    Reference(rule.AbilityId, _tables.TbAbility.DataMap, path, "abilityId", "Ability");
                }

                Condition(rule.Condition, path, "condition", true);
            }

            var relicLevels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var relic in _tables.TbRelic.DataList)
            {
                var path = new RecordPath("Relic", relic.Id);
                Require(!string.IsNullOrWhiteSpace(relic.RelicId), "InvalidRelicId", path, "relicId", "遗物需要跨等级稳定 ID");
                Number(relic.Level > 0, path, "level");
                Require(relicLevels.Add(relic.RelicId + "/" + relic.Level), "DuplicateRelicLevel", path, "level", "遗物等级重复");
                References(relic.Mods, _tables.TbModifier.DataMap, path, "mods", "Modifier");
                ValidateInlineModifiers(relic.InlineMods, path, "inlineMods");
                References(relic.ContextRules, _tables.TbContextRule.DataMap, path, "contextRules", "ContextRule");
                References(relic.Reactions, _tables.TbReactionRule.DataMap, path, "reactions", "ReactionRule");
                References(relic.GrantAbilities, _tables.TbAbility.DataMap, path, "grantAbilities", "Ability");
                Effects(relic.OnEnter, path, "onEnter");
                Require(relic.OnEnter.Count == 0, "UnsupportedRelicOnEnter", path, "onEnter", "当前 Run/Core 没有入场效果执行入口，拒绝忽略");
            }
        }

        /// <summary>校验内联简单属性修饰列表的属性名、操作类型与单位一致性。</summary>
        private void ValidateInlineModifiers(IReadOnlyList<InlineModifier> inlineMods, RecordPath path, string field)
        {
            for (var index = 0; index < inlineMods.Count; index++)
            {
                var item = inlineMods[index];
                var prefix = field + "[" + index + "]";
                var hasAttribute = EnumValue<BattleAttributeId>(item.Attribute, path, prefix + ".attribute");
                EnumValue<BattleModifierOperation>(item.Operation, path, prefix + ".operation");
                Require(item.Unit == "Integer" || item.Unit == "Bp",
                    "InvalidUnit", path, prefix + ".unit", "内联修改器仅支持 Integer 或 Bp 单位");
                var metres = hasAttribute && (item.Attribute == "MovementBudget" || item.Attribute == "AttackRange");
                Require(!metres, "InvalidUnit", path, prefix + ".attribute", "米制属性修改请使用 Modifier 表");
                var rate = item.Operation == "AddRateBp" || item.Operation == "MultiplyBp";
                Require(!rate || item.Unit == "Bp", "InvalidUnit", path, prefix + ".unit", "比率操作必须使用 BP 单位");
                Require(rate || item.Unit == "Integer", "InvalidUnit", path, prefix + ".unit", "平加与覆盖必须使用 Integer 单位");
                Number(item.Operation != "MultiplyBp" || item.Value >= 0, path, prefix + ".value");
            }
        }

        /// <summary>只接受区分大小写的已命名枚举值，拒绝数字文本和未来未实现值。</summary>
        private bool EnumValue<T>(string value, RecordPath path, string field) where T : struct
        {
            var valid = Enum.TryParse<T>(value, false, out var parsed) && Enum.IsDefined(typeof(T), parsed)
                && Enum.GetName(typeof(T), parsed) == value;
            Require(valid, "UnsupportedValue", path, field, "未支持的 " + typeof(T).Name + "：" + value);
            return valid;
        }

        /// <summary>按派生属性的实际依赖遍历，报告包含全部中间记录的环路链。</summary>
        private void VisitModifier(string id, HashSet<string> visiting, HashSet<string> visited, List<string> chain)
        {
            if (visited.Contains(id) || !_tables.TbModifier.DataMap.TryGetValue(id, out var modifier))
            {
                return;
            }

            if (!visiting.Add(id))
            {
                var loop = new List<string>(chain) { "Modifier/" + id + "/sourceAttribute" };
                _errors.Add(Diagnostic("DependencyCycle", new RecordPath("Modifier", id), "sourceAttribute", "实时属性依赖环", loop));
                return;
            }

            chain.Add("Modifier/" + id + "/sourceAttribute");
            foreach (var candidate in _tables.TbModifier.DataList)
            {
                if (modifier.Unit == "Derived" && candidate.Attribute == modifier.SourceAttribute)
                {
                    VisitModifier(candidate.Id, visiting, visited, chain);
                }
            }

            chain.RemoveAt(chain.Count - 1);
            visiting.Remove(id);
            visited.Add(id);
        }

        /// <summary>递归检查条件及观察时机，只允许当前核心能够无损表达的组合。</summary>
        private void Condition(Condition condition, RecordPath path, string field, bool contextRule)
        {
            switch (condition)
            {
                case Always unused:
                    break;
                case HasTag tag:
                    Require(!string.IsNullOrWhiteSpace(tag.Tag), "InvalidTag", path, field + ".tag", "标签不能为空");
                    EnumValue<BattleObservationActor>(tag.Actor, path, field + ".actor");
                    EnumValue<BattleObservationMoment>(tag.Moment, path, field + ".moment");
                    Require(!contextRule || tag.Moment == "Before",
                        "UnsupportedObservation", path, field + ".moment", "上下文只能观察本波 Before");
                    break;
                case ResourceThreshold resource:
                    Require(resource.ThresholdBp >= 0 && resource.ThresholdBp <= 10000,
                        "InvalidBasisPoints", path, field + ".thresholdBp", "资源阈值必须为 0..10000 BP");
                    Require(resource.Resource == "Hp", "UnsupportedCondition", path, field + ".resource", "当前核心仅支持 Hp 低于阈值");
                    EnumValue<BattleObservationActor>(resource.Actor, path, field + ".actor");
                    EnumValue<BattleObservationMoment>(resource.Moment, path, field + ".moment");
                    Require(!contextRule || resource.Moment == "Before",
                        "UnsupportedObservation", path, field + ".moment", "上下文只能观察本波 Before");
                    break;
                case All all:
                    for (var index = 0; index < all.Children.Count; index++)
                    {
                        Condition(all.Children[index], path, field + ".children[" + index + "]", contextRule);
                    }
                    break;
                case AttributeThreshold attribute:
                case EventAmount amount:
                case Any any:
                case Not negation:
                    Require(false, "UnsupportedCondition", path, field + ".$type", "当前核心不能表达该条件，拒绝近似转换");
                    break;
                default:
                    Require(false, "UnknownBean", path, field + ".$type", "未知 Condition Bean");
                    break;
            }
        }
    }
}
