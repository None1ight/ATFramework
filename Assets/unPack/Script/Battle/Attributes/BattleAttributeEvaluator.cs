using System;
using System.Collections.Generic;

namespace ATFramework.Battle
{
    /// <summary>单次纯属性重算的结果与路径诊断；统计信息不参与玩法值。</summary>
    public sealed class BattleAttributeEvaluation
    {
        /// <summary>不可变有效属性快照。</summary>
        public BattleAttributeValues Values { get; }
        /// <summary>本次使用过大整数精确回退的属性数。</summary>
        public int BigIntegerAttributeCount { get; }
        /// <summary>本次实际提供的修饰贡献数。</summary>
        public int ModifierCount { get; }

        /// <summary>冻结数值与诊断计数，不保留活动贡献或可写缓存。</summary>
        internal BattleAttributeEvaluation(BattleAttributeValues values, int bigIntegerAttributeCount, int modifierCount)
        {
            Values = values;
            BigIntegerAttributeCount = bigIntegerAttributeCount;
            ModifierCount = modifierCount;
        }
    }

    /// <summary>
    /// 无可写缓存的角色属性求值器。共享冻结目录，活动贡献每次复制并稳定排序；
    /// 来源移除、候选 Fork 或修订只需传入对应基础值和剩余贡献，不会污染其他角色或候选。
    /// </summary>
    public sealed class BattleAttributeEvaluator
    {
        /// <summary>可由各角色和候选安全共享的准备阶段目录。</summary>
        private readonly BattleAttributeCatalog catalog;

        /// <summary>绑定准备阶段校验过的目录；默认目录只允许不含派生依赖的贡献。</summary>
        public BattleAttributeEvaluator(BattleAttributeCatalog catalog = null)
        {
            this.catalog = catalog ?? BattleAttributeCatalog.Empty;
        }

        /// <summary>按固定 DAG 重算全部有效值；不改写基础、修饰、目录或外部状态。</summary>
        public BattleAttributeValues Evaluate(
            BattleAttributeValues basis,
            IEnumerable<BattleAttributeModifier> modifiers)
        {
            return EvaluateCore(basis, modifiers, out _, out _);
        }

        /// <summary>与 Evaluate 同一实现，另返回实际贡献量和精确回退次数用于性能测量。</summary>
        public BattleAttributeEvaluation EvaluateDetailed(
            BattleAttributeValues basis,
            IEnumerable<BattleAttributeModifier> modifiers)
        {
            var values = EvaluateCore(basis, modifiers, out var fallbackCount, out var modifierCount);
            return new BattleAttributeEvaluation(values, fallbackCount, modifierCount);
        }

        /// <summary>冻结活动贡献、校验目录身份，再沿准备时的拓扑顺序计算。</summary>
        private BattleAttributeValues EvaluateCore(
            BattleAttributeValues basis,
            IEnumerable<BattleAttributeModifier> modifiers,
            out int fallbackCount,
            out int modifierCount)
        {
            if (basis == null || modifiers == null)
            {
                throw new ArgumentNullException(basis == null ? nameof(basis) : nameof(modifiers));
            }

#if BATTLE_NUMERICS_DIAGNOSTICS
            BattleNumericsDiagnostics.RecordEvaluation();
#endif
            var ordered = new List<BattleAttributeModifier>();
            foreach (var modifier in modifiers)
            {
                if (modifier == null)
                {
                    throw new ArgumentException("活动贡献不能包含 null", nameof(modifiers));
                }

                if (modifier.IsDerived && !catalog.Contains(modifier))
                {
                    throw new ArgumentException("UndeclaredAttributeDependency: " + modifier.DefinitionId
                        + " / " + modifier.Coordinate, nameof(modifiers));
                }

                ordered.Add(modifier);
            }

            ordered.Sort(BattleAttributeModifier.StableComparer);
            modifierCount = ordered.Count;
            var starts = BuildStarts(ordered);
            var values = new int[BattleAttributeSchema.IntegerCount];
            fallbackCount = 0;
            foreach (var attribute in catalog.TopologicalOrder)
            {
                var index = (int)attribute;
                values[index] = EvaluateInteger(
                    attribute, basis[attribute], ordered, starts[index], starts[index + 1], values, out var usedBig);
                if (usedBig)
                {
                    fallbackCount++;
                }

#if BATTLE_NUMERICS_DIAGNOSTICS
                BattleNumericsDiagnostics.RecordAttribute(usedBig);
#endif
            }

            var movementBudget = EvaluateMetres(BattleAttributeId.MovementBudget, basis, ordered, starts);
            var attackRange = EvaluateMetres(BattleAttributeId.AttackRange, basis, ordered, starts);
            return new BattleAttributeValues(
                values[(int)BattleAttributeId.MaxHp],
                values[(int)BattleAttributeId.MaxEp],
                values[(int)BattleAttributeId.Attack],
                values[(int)BattleAttributeId.MagicAttack],
                values[(int)BattleAttributeId.Defense],
                values[(int)BattleAttributeId.MagicDefense],
                values[(int)BattleAttributeId.Speed],
                movementBudget,
                attackRange,
                values[(int)BattleAttributeId.CritRate],
                values[(int)BattleAttributeId.CritMultiplier]);
        }

        /// <summary>对排序后的属性段建立起止下标，不创建每个属性的临时贡献列表。</summary>
        private static int[] BuildStarts(IReadOnlyList<BattleAttributeModifier> ordered)
        {
            var starts = new int[BattleAttributeSchema.AttributeCount + 1];
            var cursor = 0;
            for (var attribute = 0; attribute < BattleAttributeSchema.AttributeCount; attribute++)
            {
                starts[attribute] = cursor;
                while (cursor < ordered.Count && (int)ordered[cursor].Attribute == attribute)
                {
                    cursor++;
                }
            }

            starts[BattleAttributeSchema.AttributeCount] = ordered.Count;
            return starts;
        }

        /// <summary>按优先级、定义、来源和实例稳定选取一个 Override。</summary>
        private static BattleAttributeModifier SelectOverride(
            IReadOnlyList<BattleAttributeModifier> ordered,
            int start,
            int end)
        {
            BattleAttributeModifier selected = null;
            for (var index = start; index < end; index++)
            {
                var modifier = ordered[index];
                if (modifier.Operation == BattleModifierOperation.Override
                    && (selected == null || BattleAttributeModifier.CompareOverride(modifier, selected) < 0))
                {
                    selected = modifier;
                }
            }

            return selected;
        }

        /// <summary>整数各乘区均保留有理数，只在 clamp 后的属性输出边界 Floor 一次。</summary>
        private int EvaluateInteger(
            BattleAttributeId attribute,
            int basis,
            IReadOnlyList<BattleAttributeModifier> ordered,
            int start,
            int end,
            int[] effective,
            out bool usedBigInteger)
        {
            var selectedOverride = SelectOverride(ordered, start, end);
            if (selectedOverride != null)
            {
                usedBigInteger = false;
                return BattleExactRational.Integer(selectedOverride.Value)
                    .ClampAndFloor(catalog.Minimum(attribute), catalog.Maximum(attribute));
            }

            var flat = BattleExactRational.Integer(basis);
            var addRate = BattleExactRational.Integer(BattleAttributeMath.BasisPoints);
            var multiply = BattleExactRational.Integer(1);
            for (var index = start; index < end; index++)
            {
                var modifier = ordered[index];
                switch (modifier.Operation)
                {
                    case BattleModifierOperation.Flat:
                        var contribution = modifier.IsDerived
                            ? BattleExactRational.Integer(effective[(int)modifier.SourceAttribute])
                                .Multiply(BattleExactRational.Ratio(
                                    modifier.CoefficientBp, BattleAttributeMath.BasisPoints))
                            : BattleExactRational.Integer(modifier.Value);
                        flat = flat.Add(contribution);
                        break;
                    case BattleModifierOperation.AddRateBp:
                        addRate = addRate.Add(BattleExactRational.Integer(modifier.Value));
                        break;
                    case BattleModifierOperation.MultiplyBp:
                        multiply = multiply.Multiply(
                            BattleExactRational.Ratio(modifier.Value, BattleAttributeMath.BasisPoints));
                        break;
                }
            }

            usedBigInteger = flat.UsesBigInteger || addRate.UsesBigInteger || multiply.UsesBigInteger;
            if (addRate.IsNegative)
            {
                addRate = BattleExactRational.Integer(0);
            }

            var result = flat.Multiply(addRate)
                .Multiply(BattleExactRational.Ratio(1, BattleAttributeMath.BasisPoints))
                .Multiply(multiply);
            usedBigInteger |= result.UsesBigInteger;
            return result.ClampAndFloor(catalog.Minimum(attribute), catalog.Maximum(attribute));
        }

        /// <summary>米制值独立走有限 double 计算，维持单位；不套用整数属性的 Floor。</summary>
        private static double EvaluateMetres(
            BattleAttributeId attribute,
            BattleAttributeValues basis,
            IReadOnlyList<BattleAttributeModifier> ordered,
            int[] starts)
        {
            var start = starts[(int)attribute];
            var end = starts[(int)attribute + 1];
            var selectedOverride = SelectOverride(ordered, start, end);
            if (selectedOverride != null)
            {
#if BATTLE_NUMERICS_DIAGNOSTICS
                BattleNumericsDiagnostics.RecordAttribute(false);
#endif
                return Math.Max(0, selectedOverride.MetresValue);
            }

            var flat = basis.GetMetres(attribute);
            var addRate = BattleExactRational.Integer(BattleAttributeMath.BasisPoints);
            var multiply = 1.0;
            for (var index = start; index < end; index++)
            {
                var modifier = ordered[index];
                switch (modifier.Operation)
                {
                    case BattleModifierOperation.Flat:
                        flat = RequireFinite(flat + modifier.MetresValue);
                        break;
                    case BattleModifierOperation.AddRateBp:
                        addRate = addRate.Add(BattleExactRational.Integer(modifier.Value));
                        break;
                    case BattleModifierOperation.MultiplyBp:
                        multiply = RequireFinite(multiply * ((double)modifier.Value / BattleAttributeMath.BasisPoints));
                        break;
                }
            }

            var rate = addRate.IsNegative ? 0 : addRate.ToDouble() / BattleAttributeMath.BasisPoints;
            var result = RequireFinite(RequireFinite(flat * rate) * multiply);
#if BATTLE_NUMERICS_DIAGNOSTICS
            BattleNumericsDiagnostics.RecordAttribute(addRate.UsesBigInteger);
#endif
            return Math.Max(0, result);
        }

        /// <summary>米制中间运算一旦非有限即拒绝，不能把 Infinity 夹成貌似合法的输出。</summary>
        private static double RequireFinite(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new OverflowException("米制属性运算产生非有限值");
            }

            return value;
        }
    }
}
