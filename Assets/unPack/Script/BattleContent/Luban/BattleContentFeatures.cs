using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using ATFramework.Battle.Content.Generated;

namespace ATFramework.Battle.Content
{
    /// <summary>一档遗物的冻结数据，供 Run 在入场时创建带持久来源身份的角色贡献。</summary>
    public sealed class BattleContentRelicLevel
    {
        /// <summary>该等级在 Relic 表内的唯一记录 ID。</summary>
        public string RecordId { get; }
        /// <summary>跨等级保持不变的遗物 ID。</summary>
        public string RelicId { get; }
        /// <summary>从一开始的遗物等级。</summary>
        public int Level { get; }
        /// <summary>按表内顺序冻结的属性贡献（合并外部引用 Modifier 与内联 InlineMods），入场时绑定到具体遗物实例。</summary>
        public IReadOnlyList<BattleAttributeModifier> Modifiers { get; }
        /// <summary>遗物持有期间提供的标签快照。</summary>
        public IReadOnlyList<string> Tags { get; }
        /// <summary>遗物持有期间授予的稳定能力 ID。</summary>
        public IReadOnlyList<string> GrantedAbilities { get; }
        /// <summary>已经完成引用解析的反应规则。</summary>
        public IReadOnlyList<BattleReactionRule> Reactions { get; }
        /// <summary>已经完成条件转换的单次结算规则。</summary>
        public IReadOnlyList<BattleContextRule> ContextRules { get; }

        /// <summary>复制生成记录中的集合，只保留不可变领域定义。</summary>
        internal BattleContentRelicLevel(RelicRecord record, BattleContentFeatures features, BattleContentValidation validation)
        {
            RecordId = record.Id;
            RelicId = record.RelicId;
            Level = record.Level;
            var combined = new List<BattleAttributeModifier>(features.Select(record.Mods, features.Modifiers));
            combined.AddRange(BattleContentFeatures.ConvertInlineModifiers(record.InlineMods, "Relic", record.Id, validation));
            Modifiers = new ReadOnlyCollection<BattleAttributeModifier>(combined);
            Tags = new ReadOnlyCollection<string>(new List<string>(record.Tags));
            GrantedAbilities = new ReadOnlyCollection<string>(new List<string>(record.GrantAbilities));
            Reactions = features.Select(record.Reactions, features.Reactions);
            ContextRules = features.Select(record.ContextRules, features.ContextRules);
        }

        /// <summary>使用本场角色 ID 和 Run 内持久身份创建独立贡献，不反写目录内的属性来源。</summary>
        public BattleActorContribution CreateContribution(int actorId, string persistentActorId, string instanceId)
        {
            var source = BattleSourceIdentity.Relic(persistentActorId, instanceId);
            var modifiers = new List<BattleAttributeModifier>();
            foreach (var modifier in Modifiers)
            {
                modifiers.Add(modifier.WithSource(source.Key));
            }

            return new BattleActorContribution(actorId, source, source.Key, modifiers, Tags, GrantedAbilities, Reactions, ContextRules);
        }
    }

    /// <summary>在准备阶段按依赖顺序解析新内容，冻结后不再持有生成表对象。</summary>
    internal sealed class BattleContentFeatures
    {
        /// <summary>供 Buff 和遗物按稳定 ID 解析的属性定义。</summary>
        internal readonly Dictionary<string, BattleAttributeModifier> Modifiers =
            new Dictionary<string, BattleAttributeModifier>(StringComparer.Ordinal);
        /// <summary>供 Buff 和遗物共享的不可变反应规则。</summary>
        internal readonly Dictionary<string, BattleReactionRule> Reactions =
            new Dictionary<string, BattleReactionRule>(StringComparer.Ordinal);
        /// <summary>供 Buff 和遗物共享的不可变结算规则。</summary>
        internal readonly Dictionary<string, BattleContextRule> ContextRules =
            new Dictionary<string, BattleContextRule>(StringComparer.Ordinal);
        /// <summary>本次内容身份下可施加的 Buff 目录。</summary>
        internal readonly BattleBuffCatalog Buffs;
        /// <summary>所有已校验的遗物等级快照。</summary>
        internal readonly IReadOnlyList<BattleContentRelicLevel> Relics;

        /// <summary>依次转换 Modifier、Reaction、ContextRule、Buff 和 Relic，保留每项来源坐标。</summary>
        internal BattleContentFeatures(Tables tables, BattleContentValidation validation)
        {
            foreach (var record in tables.TbModifier.DataList)
            {
                var attribute = (BattleAttributeId)Enum.Parse(typeof(BattleAttributeId), record.Attribute);
                var operation = (BattleModifierOperation)Enum.Parse(typeof(BattleModifierOperation), record.Operation);
                var source = validation.Source("Modifier", record.Id, record.Unit == "Derived" ? "sourceAttribute" : "value");
                var coordinate = new BattleAttributeCoordinate(
                    source.Table, source.RecordId, source.FieldPath, source.Workbook, source.Worksheet, source.Cell
                );
                var sourceKey = "content:" + record.Id;
                BattleAttributeModifier modifier;
                if (record.Unit == "Derived")
                {
                    modifier = BattleAttributeModifier.DerivedFlat(attribute,
                        (BattleAttributeId)Enum.Parse(typeof(BattleAttributeId), record.SourceAttribute), record.CoefficientBp,
                        record.Id, sourceKey, priority: record.Priority, coordinate: coordinate);
                }
                else if (record.Unit == "Metres")
                {
                    modifier = BattleAttributeModifier.Metres(attribute, operation, record.MetresValue,
                        record.Id, sourceKey, priority: record.Priority, coordinate: coordinate);
                }
                else
                {
                    modifier = new BattleAttributeModifier(attribute, operation, record.Value, record.Id, sourceKey,
                        priority: record.Priority, coordinate: coordinate);
                }

                Modifiers.Add(record.Id, modifier);
            }

            foreach (var record in tables.TbReactionRule.DataList)
            {
                var reactionEffects = BattleContentLoader.ConvertEffects(record.Effects);
                var reactionParameters = new BattleEffectParameters(record.BaseValue, record.ScaleBp, record.Stacks);
                var cooldown = ResolveDuration(record.CooldownMode, record.CooldownSignal, record.CooldownAt, 0, BattleBuffDurationKind.FixedAt);
                Reactions.Add(record.Id, new BattleReactionRule(
                    record.Id, (BattleReactionTrigger)Enum.Parse(typeof(BattleReactionTrigger), record.EventKind),
                    (BattleReactionTarget)Enum.Parse(typeof(BattleReactionTarget), record.Target),
                    reactionEffects, Conditions(record.Condition), record.Priority,
                    record.ProbabilityBp, record.MaximumCount, record.CooldownAt, record.OncePerRoot,
                    record.AllowChain, record.RadiusMeters, Origin(validation.Source("ReactionRule", record.Id, "effects")),
                    cooldown: cooldown,
                    parameters: reactionParameters));
            }

            foreach (var record in tables.TbContextRule.DataList)
            {
                ContextRules.Add(record.Id, new BattleContextRule(record.Id, record.DamageBp, record.Incoming,
                    record.AbilityId, record.Priority, Conditions(record.Condition),
                    Origin(validation.Source("ContextRule", record.Id, "condition"))));
            }

            var buffs = new List<BattleBuffDefinition>();
            foreach (var record in tables.TbBuff.DataList)
            {
                var durationKind = (BattleBuffDurationKind)Enum.Parse(typeof(BattleBuffDurationKind), record.DurationKind);
                var duration = ResolveDuration(record.DurationMode, record.DurationSignal, record.DurationAt, record.EventUses, durationKind);
                var onApplyEffects = BattleContentLoader.ConvertEffects(record.OnApply);
                var tickEffects = BattleContentLoader.ConvertEffects(record.Tick);
                var onApplyParameters = new BattleEffectParameters(record.OnApplyBaseValue, record.OnApplyScaleBp, record.OnApplyStacks);
                var tickParameters = new BattleEffectParameters(record.TickBaseValue, record.TickScaleBp, 1);
                var combinedMods = new List<BattleAttributeModifier>(Select(record.Mods, Modifiers));
                combinedMods.AddRange(ConvertInlineModifiers(record.InlineMods, "Buff", record.Id, validation));
                buffs.Add(new BattleBuffDefinition(
                    record.Id, durationKind,
                    record.DurationAt, (BattleBuffStackPolicy)Enum.Parse(typeof(BattleBuffStackPolicy), record.StackPolicy),
                    record.MaxStacks, record.ExclusiveGroup, record.Priority,
                    (BattleBuffSourceRead)Enum.Parse(typeof(BattleBuffSourceRead), record.SourceRead), record.IntervalAt,
                    record.TickCount, record.EventUses, combinedMods, record.Tags, record.GrantAbilities,
                    record.BlockedByTags, onApplyEffects, tickEffects,
                    Select(record.Reactions, Reactions), Select(record.ContextRules, ContextRules),
                    Origin(validation.Source("Buff", record.Id, "id")),
                    duration: duration,
                    onApplyParameters: onApplyParameters,
                    tickParameters: tickParameters));
            }

            Buffs = new BattleBuffCatalog(buffs);
            var relics = new List<BattleContentRelicLevel>();
            foreach (var record in tables.TbRelic.DataList)
            {
                relics.Add(new BattleContentRelicLevel(record, this, validation));
            }

            Relics = new ReadOnlyCollection<BattleContentRelicLevel>(relics);
        }

        /// <summary>将内联简单属性修饰列表转换为领域修饰器，并保留 Excel 来源坐标。</summary>
        internal static List<BattleAttributeModifier> ConvertInlineModifiers(
            IReadOnlyList<InlineModifier> inlineMods,
            string table,
            string recordId,
            BattleContentValidation validation
        )
        {
            var result = new List<BattleAttributeModifier>(inlineMods.Count);
            for (var index = 0; index < inlineMods.Count; index++)
            {
                var item = inlineMods[index];
                var attribute = (BattleAttributeId)Enum.Parse(typeof(BattleAttributeId), item.Attribute);
                var operation = (BattleModifierOperation)Enum.Parse(typeof(BattleModifierOperation), item.Operation);
                var source = validation.Source(table, recordId, "inlineMods[" + index + "]");
                var coordinate = new BattleAttributeCoordinate(
                    source.Table, source.RecordId, source.FieldPath, source.Workbook, source.Worksheet, source.Cell
                );
                var id = recordId + ".inline." + index;
                result.Add(new BattleAttributeModifier(attribute, operation, item.Value, id, "content:" + id, coordinate: coordinate));
            }

            return result;
        }

        /// <summary>根据表内双轨寿命列构建 BattleDuration；未填或为默认模式时沿用传统 durationKind。</summary>
        private static BattleDuration ResolveDuration(
            string modeText,
            string signalText,
            long tickAmount,
            int eventUses,
            BattleBuffDurationKind fallbackKind
        )
        {
            if (string.IsNullOrWhiteSpace(modeText))
            {
                switch (fallbackKind)
                {
                    case BattleBuffDurationKind.FixedAt:
                        return BattleDuration.FromTicks(tickAmount);
                    case BattleBuffDurationKind.EventUses:
                        return BattleDuration.FromEventUses(eventUses);
                    case BattleBuffDurationKind.SourceHeld:
                        return BattleDuration.SourceHeld();
                    default:
                        return BattleDuration.Infinite();
                }
            }

            var mode = (BattleDurationMode)Enum.Parse(typeof(BattleDurationMode), modeText);
            switch (mode)
            {
                case BattleDurationMode.TimelineTicks:
                    return BattleDuration.FromTicks(tickAmount);
                case BattleDurationMode.LifecycleSignal:
                    var signal = (BattleLifecycleSignalKind)Enum.Parse(typeof(BattleLifecycleSignalKind), signalText);
                    return BattleDuration.FromSignal(signal, tickAmount);
                case BattleDurationMode.EventUses:
                    return BattleDuration.FromEventUses(eventUses);
                case BattleDurationMode.SourceHeld:
                    return BattleDuration.SourceHeld();
                default:
                    return BattleDuration.Infinite();
            }
        }

        /// <summary>按引用声明顺序复制已经校验存在的定义，避免共享生成列表。</summary>
        internal IReadOnlyList<T> Select<T>(IEnumerable<string> ids, IDictionary<string, T> definitions)
        {
            var result = new List<T>();
            foreach (var id in ids)
            {
                result.Add(definitions[id]);
            }

            return new ReadOnlyCollection<T>(result);
        }

        /// <summary>将核心已支持的条件转换为不可变的全满足条件序列。</summary>
        private static IReadOnlyList<BattleFactCondition> Conditions(Condition condition)
        {
            var result = new List<BattleFactCondition>();
            AddConditions(condition, result);
            return new ReadOnlyCollection<BattleFactCondition>(result);
        }

        /// <summary>展开 All 的子条件；Any 等不能等价表达的类型必须先在校验阶段拒绝。</summary>
        private static void AddConditions(Condition condition, List<BattleFactCondition> result)
        {
            switch (condition)
            {
                case Always unused:
                    break;
                case HasTag tag:
                    result.Add(new BattleFactCondition((BattleObservationActor)Enum.Parse(typeof(BattleObservationActor), tag.Actor),
                        (BattleObservationMoment)Enum.Parse(typeof(BattleObservationMoment), tag.Moment), requiredTag: tag.Tag));
                    break;
                case ResourceThreshold resource:
                    result.Add(new BattleFactCondition((BattleObservationActor)Enum.Parse(typeof(BattleObservationActor), resource.Actor),
                        (BattleObservationMoment)Enum.Parse(typeof(BattleObservationMoment), resource.Moment),
                        hpBelowBp: resource.ThresholdBp));
                    break;
                case All all:
                    foreach (var child in all.Children)
                    {
                        AddConditions(child, result);
                    }
                    break;
                default:
                    throw new InvalidOperationException("未通过校验的条件进入冻结阶段");
            }
        }

        /// <summary>为领域规则保留可显示的逻辑路径和工作簿坐标。</summary>
        private static string Origin(BattleContentSource source)
        {
            return source.Table + "/" + source.RecordId + "/" + source.FieldPath
                + " [" + source.Workbook + "/" + source.Worksheet + "/" + source.Cell + "]";
        }
    }
}
