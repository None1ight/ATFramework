using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>
    /// 一层不可变修饰定义。SourceKey 由调用者从结构化来源身份生成；InstanceId 区分本场贡献。
    /// 来源移除由持有者过滤列表后重算，不在定义上执行反向加减。
    /// </summary>
    public sealed class BattleAttributeModifier
    {
        /// <summary>被修饰的属性。</summary>
        public BattleAttributeId Attribute { get; }
        /// <summary>修饰乘区。</summary>
        public BattleModifierOperation Operation { get; }
        /// <summary>整数平加、覆盖值或 BP 比率；米制平加和派生项使用专用字段。</summary>
        public long Value { get; }
        /// <summary>稳定定义 ID，不使用显示名称。</summary>
        public string DefinitionId { get; }
        /// <summary>来源身份的稳定字符串；比较固定使用 Ordinal。</summary>
        public string SourceKey { get; }
        /// <summary>本场贡献实例身份；不得使用对象 HashCode。</summary>
        public long InstanceId { get; }
        /// <summary>仅 Override 使用的胜出优先级，越大越优先。</summary>
        public int Priority { get; }
        /// <summary>原始字段坐标，用于全目录依赖诊断。</summary>
        public BattleAttributeCoordinate Coordinate { get; }
        /// <summary>是否为读取本角色有效整数属性的派生 Flat。</summary>
        public bool IsDerived { get; }
        /// <summary>派生项读取的本角色属性；非派生项不使用。</summary>
        public BattleAttributeId SourceAttribute { get; }
        /// <summary>派生项系数，单位 BP；允许负值且不会在此阶段取整。</summary>
        public long CoefficientBp { get; }
        /// <summary>是否携带米制平加或覆盖值。</summary>
        public bool IsMetresValue { get; }
        /// <summary>单位米的平加或覆盖值；无量纲倍率保存在 Value。</summary>
        public double MetresValue { get; }

        /// <summary>供快照、求值和诊断共同使用的稳定总排序。</summary>
        public static IComparer<BattleAttributeModifier> StableComparer { get; } = new ModifierComparer();

        /// <summary>
        /// 创建整数修饰或米制属性的显式 BP 倍率；MultiplyBp 不得为负。
        /// 米制 Flat、Override 必须改用 Metres 工厂，避免无意把整数当作米。
        /// </summary>
        public BattleAttributeModifier(
            BattleAttributeId attribute,
            BattleModifierOperation operation,
            long value,
            string definitionId,
            string sourceKey,
            long instanceId = 0,
            int priority = 0,
            BattleAttributeCoordinate coordinate = null)
            : this(attribute, operation, value, definitionId, sourceKey, instanceId, priority, coordinate,
                false, default, 0, false, 0)
        {
        }

        /// <summary>统一校验不可变负载，并显式保留整数、米制与派生三种贡献的单位。</summary>
        private BattleAttributeModifier(
            BattleAttributeId attribute,
            BattleModifierOperation operation,
            long value,
            string definitionId,
            string sourceKey,
            long instanceId,
            int priority,
            BattleAttributeCoordinate coordinate,
            bool isDerived,
            BattleAttributeId sourceAttribute,
            long coefficientBp,
            bool isMetresValue,
            double metresValue)
        {
            BattleAttributeSchema.Validate(attribute);
            if (!Enum.IsDefined(typeof(BattleModifierOperation), operation))
            {
                throw new ArgumentOutOfRangeException(nameof(operation));
            }

            if (string.IsNullOrEmpty(definitionId) || string.IsNullOrEmpty(sourceKey) || instanceId < 0)
            {
                throw new ArgumentException("定义与来源身份不能为空，实例身份不得为负");
            }

            if (operation == BattleModifierOperation.MultiplyBp && value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "独立倍率不得为负");
            }

            if (BattleAttributeSchema.IsMetres(attribute) && !isMetresValue
                && (operation == BattleModifierOperation.Flat || operation == BattleModifierOperation.Override))
            {
                throw new ArgumentException("米制 Flat 或 Override 必须显式携带米制单位", nameof(attribute));
            }

            Attribute = attribute;
            Operation = operation;
            Value = value;
            DefinitionId = definitionId;
            SourceKey = sourceKey;
            InstanceId = instanceId;
            Priority = priority;
            Coordinate = coordinate ?? new BattleAttributeCoordinate("", definitionId, "sourceAttribute");
            IsDerived = isDerived;
            SourceAttribute = sourceAttribute;
            CoefficientBp = coefficientBp;
            IsMetresValue = isMetresValue;
            MetresValue = metresValue;
        }

        /// <summary>创建本角色有效整数属性的派生 Flat，系数为 BP，保留分数至目标输出边界。</summary>
        public static BattleAttributeModifier DerivedFlat(
            BattleAttributeId targetAttribute,
            BattleAttributeId sourceAttribute,
            long coefficientBp,
            string definitionId,
            string sourceKey,
            long instanceId = 0,
            int priority = 0,
            BattleAttributeCoordinate coordinate = null)
        {
            if (BattleAttributeSchema.IsMetres(targetAttribute) || BattleAttributeSchema.IsMetres(sourceAttribute))
            {
                throw new ArgumentException("首版派生 Flat 只接受本角色整数属性，禁止隐式换算为米");
            }

            return new BattleAttributeModifier(
                targetAttribute, BattleModifierOperation.Flat, 0, definitionId, sourceKey, instanceId, priority,
                coordinate, true, sourceAttribute, coefficientBp, false, 0);
        }

        /// <summary>创建显式米制 Flat 或 Override；比率必须使用整数构造器并声明 BP 操作。</summary>
        public static BattleAttributeModifier Metres(
            BattleAttributeId attribute,
            BattleModifierOperation operation,
            double value,
            string definitionId,
            string sourceKey,
            long instanceId = 0,
            int priority = 0,
            BattleAttributeCoordinate coordinate = null)
        {
            if (!BattleAttributeSchema.IsMetres(attribute)
                || (operation != BattleModifierOperation.Flat && operation != BattleModifierOperation.Override))
            {
                throw new ArgumentException("米制工厂只接受米制属性的 Flat 或 Override");
            }

            BattleAttributeSchema.ValidateMetres(value, nameof(value), true);
            return new BattleAttributeModifier(
                attribute, operation, 0, definitionId, sourceKey, instanceId, priority, coordinate,
                false, default, 0, true, value);
        }

        /// <summary>重绑来源时返回新修饰，保留定义、原始字段、系数与数值，原实例保持不变。</summary>
        public BattleAttributeModifier WithSource(string sourceKey, long instanceId = 0)
        {
            return new BattleAttributeModifier(
                Attribute, Operation, Value, DefinitionId, sourceKey, instanceId, Priority, Coordinate,
                IsDerived, SourceAttribute, CoefficientBp, IsMetresValue, MetresValue);
        }

        /// <summary>比较 Override 胜出顺序；完整相同的身份再按负载排序，避免输入枚举决定结果。</summary>
        internal static int CompareOverride(BattleAttributeModifier left, BattleAttributeModifier right)
        {
            var comparison = right.Priority.CompareTo(left.Priority);
            return comparison != 0 ? comparison : StableComparer.Compare(left, right);
        }

        /// <summary>使用明确字段组成总排序，不调用 HashCode 或依赖集合插入顺序。</summary>
        private sealed class ModifierComparer : IComparer<BattleAttributeModifier>
        {
            /// <summary>先比较契约身份，再比较完全相同身份的负载作为确定性兜底。</summary>
            public int Compare(BattleAttributeModifier left, BattleAttributeModifier right)
            {
                if (ReferenceEquals(left, right))
                {
                    return 0;
                }

                if (left == null || right == null)
                {
                    return left == null ? -1 : 1;
                }

                var comparison = left.Attribute.CompareTo(right.Attribute);
                if (comparison == 0)
                {
                    comparison = StringComparer.Ordinal.Compare(left.DefinitionId, right.DefinitionId);
                }

                if (comparison == 0)
                {
                    comparison = StringComparer.Ordinal.Compare(left.SourceKey, right.SourceKey);
                }

                if (comparison == 0)
                {
                    comparison = left.InstanceId.CompareTo(right.InstanceId);
                }

                if (comparison == 0)
                {
                    comparison = left.Operation.CompareTo(right.Operation);
                }

                if (comparison == 0)
                {
                    comparison = right.Priority.CompareTo(left.Priority);
                }

                if (comparison == 0)
                {
                    comparison = left.IsDerived.CompareTo(right.IsDerived);
                }

                if (comparison == 0)
                {
                    comparison = left.SourceAttribute.CompareTo(right.SourceAttribute);
                }

                if (comparison == 0)
                {
                    comparison = left.CoefficientBp.CompareTo(right.CoefficientBp);
                }

                if (comparison == 0)
                {
                    comparison = left.Value.CompareTo(right.Value);
                }

                return comparison != 0 ? comparison : left.MetresValue.CompareTo(right.MetresValue);
            }
        }
    }
}
