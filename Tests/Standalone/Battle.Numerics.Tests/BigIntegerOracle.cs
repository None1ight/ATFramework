using System;
using System.Collections.Generic;
using System.Numerics;
using ATFramework.Battle;

namespace ATFramework.Tests.BattleNumerics
{
    /// <summary>
    /// 测试专用独立参照：直接构造 BigInteger 总分子、分母，不调用生产有理数、求值器、排序或目录。
    /// 派生来源通过独立递归和活动栈解析；数学从第一步起始终使用 BigInteger。
    /// </summary>
    internal static class BigIntegerOracle
    {
        /// <summary>从独立总分子／分母和递归依赖计算完整有效快照。</summary>
        internal static BattleAttributeValues Evaluate(
            BattleAttributeValues basis,
            IEnumerable<BattleAttributeModifier> modifiers,
            IEnumerable<BattleAttributeLimit> limits = null)
        {
            var ordered = new List<BattleAttributeModifier>(modifiers);
            ordered.Sort(CompareModifiers);
            var starts = new int[12];
            var cursor = 0;
            for (var attributeIndex = 0; attributeIndex < 11; attributeIndex++)
            {
                starts[attributeIndex] = cursor;
                while (cursor < ordered.Count && (int)ordered[cursor].Attribute == attributeIndex)
                {
                    cursor++;
                }
            }

            starts[11] = cursor;
            var states = new byte[9];
            var effective = new int[9];
            var minimums = new[] { 1, 0, 0, 0, 0, 0, 1, 0, 10000 };
            var maximums = new[]
            {
                int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue,
                int.MaxValue, int.MaxValue, 10000, int.MaxValue
            };
            if (limits != null)
            {
                foreach (var limit in limits)
                {
                    minimums[(int)limit.Attribute] = limit.Minimum;
                    maximums[(int)limit.Attribute] = limit.Maximum;
                }
            }

            for (var attributeIndex = 0; attributeIndex < 9; attributeIndex++)
            {
                Resolve(attributeIndex, basis, ordered, starts, states, effective, minimums, maximums);
            }

            return new BattleAttributeValues(
                effective[0], effective[1], effective[2], effective[3], effective[4], effective[5], effective[6],
                ResolveMetres(BattleAttributeId.MovementBudget, basis.MovementBudget, ordered, starts),
                ResolveMetres(BattleAttributeId.AttackRange, basis.AttackRange, ordered, starts),
                effective[7], effective[8]);
        }

        /// <summary>伤害参照不约分，直接连乘全部分子和分母后 Floor 一次。</summary>
        internal static int ScaleBasisPoints(int basis, IEnumerable<int> multiplierBp)
        {
            if (basis < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(basis));
            }

            if (multiplierBp == null)
            {
                throw new ArgumentNullException(nameof(multiplierBp));
            }

            var numerator = new BigInteger(basis);
            var denominator = BigInteger.One;
            foreach (var multiplier in multiplierBp)
            {
                if (multiplier < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(multiplierBp));
                }

                numerator *= multiplier;
                denominator *= 10000;
            }

            return checked((int)Floor(numerator, denominator));
        }

        /// <summary>独立修正负数除法的向零截断行为。</summary>
        internal static BigInteger Floor(BigInteger numerator, BigInteger denominator)
        {
            var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);
            return remainder < 0 ? quotient - 1 : quotient;
        }

        /// <summary>记录未经生产快路约分的参照中间最大位数，便于解释大贡献量的成本。</summary>
        internal static long EstimateIntermediateBits(
            BattleAttributeValues basis,
            IReadOnlyList<BattleAttributeModifier> modifiers)
        {
            var numerator = new BigInteger(Math.Max(1, basis.Attack)) * 10000;
            var denominator = new BigInteger(10000);
            foreach (var modifier in modifiers)
            {
                if (modifier.Operation == BattleModifierOperation.MultiplyBp)
                {
                    numerator *= modifier.Value;
                    denominator *= 10000;
                }
                else if (modifier.Operation == BattleModifierOperation.Flat)
                {
                    numerator += BigInteger.Abs(new BigInteger(modifier.Value)) * denominator;
                }
            }

            return Math.Max(BigInteger.Abs(numerator).GetBitLength(), denominator.GetBitLength());
        }

        /// <summary>通过活动递归栈解析来源有效值，在总有理式的最后执行夹取和 Floor。</summary>
        private static void Resolve(
            int attributeIndex,
            BattleAttributeValues basis,
            IReadOnlyList<BattleAttributeModifier> modifiers,
            int[] starts,
            byte[] states,
            int[] effective,
            int[] minimums,
            int[] maximums)
        {
            if (states[attributeIndex] == 2)
            {
                return;
            }

            if (states[attributeIndex] == 1)
            {
                throw new ArgumentException("Oracle active dependency cycle");
            }

            states[attributeIndex] = 1;
            var start = starts[attributeIndex];
            var end = starts[attributeIndex + 1];
            var selected = SelectOverride(modifiers, start, end);
            if (selected != null)
            {
                effective[attributeIndex] = (int)BigInteger.Min(maximums[attributeIndex],
                    BigInteger.Max(minimums[attributeIndex], selected.Value));
                states[attributeIndex] = 2;
                return;
            }

            var flatNumerator = new BigInteger(basis[(BattleAttributeId)attributeIndex]) * 10000;
            var addRate = new BigInteger(10000);
            var multiplierNumerator = BigInteger.One;
            var multiplierDenominator = BigInteger.One;
            for (var index = start; index < end; index++)
            {
                var modifier = modifiers[index];
                switch (modifier.Operation)
                {
                    case BattleModifierOperation.Flat:
                        if (modifier.IsDerived)
                        {
                            Resolve((int)modifier.SourceAttribute, basis, modifiers, starts,
                                states, effective, minimums, maximums);
                            flatNumerator += new BigInteger(effective[(int)modifier.SourceAttribute])
                                * modifier.CoefficientBp;
                        }
                        else
                        {
                            flatNumerator += new BigInteger(modifier.Value) * 10000;
                        }

                        break;
                    case BattleModifierOperation.AddRateBp:
                        addRate += modifier.Value;
                        break;
                    case BattleModifierOperation.MultiplyBp:
                        multiplierNumerator *= modifier.Value;
                        multiplierDenominator *= 10000;
                        break;
                }
            }

            var numerator = flatNumerator * BigInteger.Max(BigInteger.Zero, addRate) * multiplierNumerator;
            var denominator = new BigInteger(10000) * 10000 * multiplierDenominator;
            var lower = new BigInteger(minimums[attributeIndex]) * denominator;
            var upper = new BigInteger(maximums[attributeIndex]) * denominator;
            var clamped = BigInteger.Max(lower, BigInteger.Min(upper, numerator));
            effective[attributeIndex] = checked((int)Floor(clamped, denominator));
            states[attributeIndex] = 2;
        }

        /// <summary>独立应用优先级和稳定身份的 Override 选择规则。</summary>
        private static BattleAttributeModifier SelectOverride(
            IReadOnlyList<BattleAttributeModifier> modifiers,
            int start,
            int end)
        {
            BattleAttributeModifier selected = null;
            for (var index = start; index < end; index++)
            {
                var candidate = modifiers[index];
                if (candidate.Operation != BattleModifierOperation.Override)
                {
                    continue;
                }

                if (selected == null || candidate.Priority > selected.Priority
                    || (candidate.Priority == selected.Priority && CompareModifiers(candidate, selected) < 0))
                {
                    selected = candidate;
                }
            }

            return selected;
        }

        /// <summary>米制保持 double 的既有单位，独立核对显式倍率和同单位贡献。</summary>
        private static double ResolveMetres(
            BattleAttributeId attribute,
            double basis,
            IReadOnlyList<BattleAttributeModifier> modifiers,
            int[] starts)
        {
            var start = starts[(int)attribute];
            var end = starts[(int)attribute + 1];
            var selected = SelectOverride(modifiers, start, end);
            if (selected != null)
            {
                return Math.Max(0, selected.MetresValue);
            }

            var value = basis;
            var rate = new BigInteger(10000);
            var multiplier = 1.0;
            for (var index = start; index < end; index++)
            {
                var modifier = modifiers[index];
                if (modifier.Operation == BattleModifierOperation.Flat)
                {
                    value += modifier.MetresValue;
                }
                else if (modifier.Operation == BattleModifierOperation.AddRateBp)
                {
                    rate += modifier.Value;
                }
                else if (modifier.Operation == BattleModifierOperation.MultiplyBp)
                {
                    multiplier *= (double)modifier.Value / 10000;
                }
            }

            return Math.Max(0, value * Math.Max(0, (double)rate / 10000) * multiplier);
        }

        /// <summary>逐字段重写稳定排序，不调用生产比较器。</summary>
        private static int CompareModifiers(BattleAttributeModifier left, BattleAttributeModifier right)
        {
            var result = left.Attribute.CompareTo(right.Attribute);
            if (result == 0)
            {
                result = string.CompareOrdinal(left.DefinitionId, right.DefinitionId);
            }

            if (result == 0)
            {
                result = string.CompareOrdinal(left.SourceKey, right.SourceKey);
            }

            if (result == 0)
            {
                result = left.InstanceId.CompareTo(right.InstanceId);
            }

            if (result == 0)
            {
                result = left.Operation.CompareTo(right.Operation);
            }

            if (result == 0)
            {
                result = right.Priority.CompareTo(left.Priority);
            }

            if (result == 0)
            {
                result = left.IsDerived.CompareTo(right.IsDerived);
            }

            if (result == 0)
            {
                result = left.SourceAttribute.CompareTo(right.SourceAttribute);
            }

            if (result == 0)
            {
                result = left.CoefficientBp.CompareTo(right.CoefficientBp);
            }

            if (result == 0)
            {
                result = left.Value.CompareTo(right.Value);
            }

            return result == 0 ? left.MetresValue.CompareTo(right.MetresValue) : result;
        }
    }
}
