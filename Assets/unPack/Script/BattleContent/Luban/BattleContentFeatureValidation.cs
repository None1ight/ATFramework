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
            foreach (var buff in _tables.TbBuff.DataList)
            {
                var path = new RecordPath("Buff", buff.Id);
                EnumValue<BattleDurationMode>(buff.DurationMode, path, "durationMode");
                if (!string.IsNullOrWhiteSpace(buff.DurationSignal))
                {
                    EnumValue<BattleLifecycleSignalKind>(buff.DurationSignal, path, "durationSignal");
                }

                EnumValue<BattleBuffStackPolicy>(buff.StackPolicy, path, "stackPolicy");
                EnumValue<BattleBuffSourceRead>(buff.SourceRead, path, "sourceRead");
                Require(buff.MergeScope == "PerSource", "UnsupportedMergeScope", path, "mergeScope", "首版只支持每来源独立层池");
                At(buff.DurationAt, path, "durationAt");
                At(buff.IntervalAt, path, "intervalAt");
                var timed = buff.DurationMode == "TimelineTicks" || buff.DurationMode == "LifecycleSignal";
                Number(!timed || buff.DurationAt > 0, path, "durationAt");
                Require(buff.DurationMode != "LifecycleSignal"
                    || (!string.IsNullOrWhiteSpace(buff.DurationSignal) && buff.DurationSignal != "None"),
                    "UnsupportedValue", path, "durationSignal", "LifecycleSignal 必须指定非 None 到期信号");
                Number(buff.MaxStacks > 0 && buff.MaxStacks <= BattleFeatureLimits.MaxLayersPerBuff, path, "maxStacks");
                Number(buff.TickCount >= 0 && ((buff.IntervalAt > 0) == (buff.TickCount > 0)), path, "tickCount");
                Number(buff.TickCount <= 0 || buff.IntervalAt <= MaximumAt / buff.TickCount, path, "intervalAt");
                Number(buff.EventUses >= 0 && (buff.DurationMode != "EventUses" || buff.EventUses > 0), path, "eventUses");
                ValidateInlineModifiers(buff.InlineMods, path, "inlineMods");
                References(buff.GrantAbilities, _tables.TbAbility.DataMap, path, "grantAbilities", "Ability");
                References(buff.Reactions, BattleBuiltinRuleCatalog.ReactionRules, path, "reactions", "ReactionRule");
                References(buff.ContextRules, BattleBuiltinRuleCatalog.ContextRules, path, "contextRules", "ContextRule");
                Effects(buff.OnApply, path, "onApply");
                Effects(buff.Tick, path, "tick");
                Number(buff.OnApplyBaseValue >= 0, path, "onApplyBaseValue");
                Number(buff.OnApplyScaleBp >= 0, path, "onApplyScaleBp");
                Number(buff.OnApplyStacks > 0 && buff.OnApplyStacks <= BattleFeatureLimits.MaxLayersPerBuff, path, "onApplyStacks");
                Number(buff.TickBaseValue >= 0, path, "tickBaseValue");
                Number(buff.TickScaleBp >= 0, path, "tickScaleBp");
                Number(buff.InlineMods.Count <= BattleFeatureLimits.MaxModifiersPerActor / Math.Max(1, buff.MaxStacks), path, "inlineMods");
                Number(buff.Reactions.Count <= BattleFeatureLimits.MaxBindingsPerActor, path, "reactions");
            }

            var relicLevels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var relic in _tables.TbRelic.DataList)
            {
                var path = new RecordPath("Relic", relic.Id);
                Require(!string.IsNullOrWhiteSpace(relic.RelicId), "InvalidRelicId", path, "relicId", "遗物需要跨等级稳定 ID");
                Number(relic.Level > 0, path, "level");
                Require(relicLevels.Add(relic.RelicId + "/" + relic.Level), "DuplicateRelicLevel", path, "level", "遗物等级重复");
                ValidateInlineModifiers(relic.InlineMods, path, "inlineMods");
                References(relic.ContextRules, BattleBuiltinRuleCatalog.ContextRules, path, "contextRules", "ContextRule");
                References(relic.Reactions, BattleBuiltinRuleCatalog.ReactionRules, path, "reactions", "ReactionRule");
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
                Require(!metres, "InvalidUnit", path, prefix + ".attribute", "内联表暂不支持米制属性修改");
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
    }
}
