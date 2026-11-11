using System;
using System.Numerics;

namespace ATFramework.Battle
{
    /// <summary>
    /// 精确有理数：先约分并预检 Int64 运算，无法安全表示时在运算之前提升为 BigInteger。
    /// 提升后不退回快路，便于一次求值准确记录发生过的精确回退。
    /// </summary>
    internal readonly struct BattleExactRational
    {
        /// <summary>快路约分后的有符号分子。</summary>
        private readonly long numerator;
        /// <summary>快路严格为正的分母。</summary>
        private readonly long denominator;
        /// <summary>精确回退后使用的大整数分子。</summary>
        private readonly BigInteger largeNumerator;
        /// <summary>精确回退后使用的正分母。</summary>
        private readonly BigInteger largeDenominator;

        /// <summary>当前表达式是否已经使用大整数路径。</summary>
        internal bool UsesBigInteger { get; }

        /// <summary>保存已约分、分母为正的快路数值。</summary>
        private BattleExactRational(long numerator, long denominator)
        {
            this.numerator = numerator;
            this.denominator = denominator;
            largeNumerator = default;
            largeDenominator = default;
            UsesBigInteger = false;
#if BATTLE_NUMERICS_DIAGNOSTICS
            BattleNumericsDiagnostics.ObserveNumerator(numerator);
            BattleNumericsDiagnostics.ObserveDenominator(denominator);
#endif
        }

        /// <summary>接收运算阶段已经证明约分完成的分子与正分母，避免重复对两个大数求 GCD。</summary>
        private BattleExactRational(BigInteger numerator, BigInteger denominator)
        {
            largeNumerator = numerator;
            largeDenominator = denominator;
            this.numerator = 0;
            this.denominator = 1;
            UsesBigInteger = true;
#if BATTLE_NUMERICS_DIAGNOSTICS
            BattleNumericsDiagnostics.ObserveNumerator(numerator);
            BattleNumericsDiagnostics.ObserveDenominator(denominator);
#endif
        }

        /// <summary>构造一个没有精度损失的整数。</summary>
        internal static BattleExactRational Integer(long value)
        {
            return new BattleExactRational(value, 1);
        }

        /// <summary>构造分母为正的精确分数，包含 Int64.MinValue 的合法分子。</summary>
        internal static BattleExactRational Ratio(long numerator, long denominator)
        {
            if (denominator <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(denominator));
            }

#if BATTLE_NUMERICS_DIAGNOSTICS
            BattleNumericsDiagnostics.ObserveNumerator(numerator);
            BattleNumericsDiagnostics.ObserveDenominator(denominator);
#endif
            var divisor = (long)GreatestCommonDivisor(Magnitude(numerator), (ulong)denominator);
            return new BattleExactRational(numerator / divisor, denominator / divisor);
        }

        /// <summary>精确相加；先使用分母最大公因数减少中间位数。</summary>
        internal BattleExactRational Add(BattleExactRational other)
        {
#if BATTLE_NUMERICS_DIAGNOSTICS
            ObserveValue();
            other.ObserveValue();
#endif
            if (!UsesBigInteger && !other.UsesBigInteger)
            {
                var divisor = (long)GreatestCommonDivisor((ulong)denominator, (ulong)other.denominator);
                var leftFactor = other.denominator / divisor;
                var rightFactor = denominator / divisor;
                if (CanMultiply(numerator, leftFactor)
                    && CanMultiply(other.numerator, rightFactor)
                    && CanMultiply(denominator, leftFactor))
                {
                    var leftValue = checked(numerator * leftFactor);
                    var rightValue = checked(other.numerator * rightFactor);
#if BATTLE_NUMERICS_DIAGNOSTICS
                    BattleNumericsDiagnostics.ObserveNumerator(leftValue);
                    BattleNumericsDiagnostics.ObserveNumerator(rightValue);
#endif
                    if (CanAdd(leftValue, rightValue))
                    {
                        return Ratio(checked(leftValue + rightValue), checked(denominator * leftFactor));
                    }
                }
            }

#if BATTLE_NUMERICS_DIAGNOSTICS
            if (!UsesBigInteger && !other.UsesBigInteger)
            {
                BattleNumericsDiagnostics.RecordExactFallback();
            }
#endif
            var sharedDenominator = BigInteger.GreatestCommonDivisor(BigDenominator, other.BigDenominator);
            var leftScale = other.BigDenominator / sharedDenominator;
            var rightScale = BigDenominator / sharedDenominator;
#if BATTLE_NUMERICS_DIAGNOSTICS
            var leftProduct = BigNumerator * leftScale;
            var rightProduct = other.BigNumerator * rightScale;
            BattleNumericsDiagnostics.ObserveNumerator(leftProduct);
            BattleNumericsDiagnostics.ObserveNumerator(rightProduct);
            var sum = leftProduct + rightProduct;
            BattleNumericsDiagnostics.ObserveNumerator(sum);
#else
            var sum = BigNumerator * leftScale + other.BigNumerator * rightScale;
#endif
            var sumDivisor = BigInteger.GreatestCommonDivisor(BigInteger.Abs(sum), sharedDenominator);
            return new BattleExactRational(sum / sumDivisor,
                rightScale * (other.BigDenominator / sumDivisor));
        }

        /// <summary>交叉约分后精确连乘；乘法发生前检查可表示范围。</summary>
        internal BattleExactRational Multiply(BattleExactRational other)
        {
#if BATTLE_NUMERICS_DIAGNOSTICS
            ObserveValue();
            other.ObserveValue();
#endif
            if (!UsesBigInteger && !other.UsesBigInteger)
            {
                var leftDivisor = (long)GreatestCommonDivisor(Magnitude(numerator), (ulong)other.denominator);
                var rightDivisor = (long)GreatestCommonDivisor(Magnitude(other.numerator), (ulong)denominator);
                var leftNumerator = numerator / leftDivisor;
                var rightNumerator = other.numerator / rightDivisor;
                var leftDenominator = denominator / rightDivisor;
                var rightDenominator = other.denominator / leftDivisor;
                if (CanMultiply(leftNumerator, rightNumerator) && CanMultiply(leftDenominator, rightDenominator))
                {
                    return new BattleExactRational(
                        checked(leftNumerator * rightNumerator), checked(leftDenominator * rightDenominator));
                }
            }

#if BATTLE_NUMERICS_DIAGNOSTICS
            if (!UsesBigInteger && !other.UsesBigInteger)
            {
                BattleNumericsDiagnostics.RecordExactFallback();
            }
#endif
            var leftCancellation = BigInteger.GreatestCommonDivisor(BigInteger.Abs(BigNumerator), other.BigDenominator);
            var rightCancellation = BigInteger.GreatestCommonDivisor(BigInteger.Abs(other.BigNumerator), BigDenominator);
            return new BattleExactRational(
                (BigNumerator / leftCancellation) * (other.BigNumerator / rightCancellation),
                (BigDenominator / rightCancellation) * (other.BigDenominator / leftCancellation));
        }

        /// <summary>判断精确数值是否为负，不经过浮点转换。</summary>
        internal bool IsNegative => UsesBigInteger ? largeNumerator.Sign < 0 : numerator < 0;

        /// <summary>在整数合法边界夹取并向负无穷取整，两者只在最终输出边界执行。</summary>
        internal int ClampAndFloor(int minimum, int maximum)
        {
            if (minimum > maximum)
            {
                throw new ArgumentOutOfRangeException(nameof(minimum));
            }

            if (UsesBigInteger)
            {
                var result = FloorBigInteger();
                if (result < minimum)
                {
                    return minimum;
                }

                return result > maximum ? maximum : (int)result;
            }

            var result64 = FloorInt64();
            if (result64 < minimum)
            {
                return minimum;
            }

            return result64 > maximum ? maximum : checked((int)result64);
        }

        /// <summary>伤害阶段只 Floor 和 checked 转换；超界绝不静默夹成 int 最大值。</summary>
        internal int FloorToInt32Checked()
        {
            return UsesBigInteger ? checked((int)FloorBigInteger()) : checked((int)FloorInt64());
        }

        /// <summary>仅供明确米制计算的无量纲系数转换；整数属性不经过此入口。</summary>
        internal double ToDouble()
        {
#if BATTLE_NUMERICS_DIAGNOSTICS
            ObserveValue();
#endif
            return UsesBigInteger
                ? (double)largeNumerator / (double)largeDenominator
                : (double)numerator / denominator;
        }

        private BigInteger BigNumerator => UsesBigInteger ? largeNumerator : new BigInteger(numerator);
        private BigInteger BigDenominator => UsesBigInteger ? largeDenominator : new BigInteger(denominator);

#if BATTLE_NUMERICS_DIAGNOSTICS
        /// <summary>观测进入当前运算的完整操作数，包含在统计作用域外已经构造的值。</summary>
        private void ObserveValue()
        {
            if (UsesBigInteger)
            {
                BattleNumericsDiagnostics.ObserveNumerator(largeNumerator);
                BattleNumericsDiagnostics.ObserveDenominator(largeDenominator);
            }
            else
            {
                BattleNumericsDiagnostics.ObserveNumerator(numerator);
                BattleNumericsDiagnostics.ObserveDenominator(denominator);
            }
        }

#endif

        /// <summary>修正 C# 负数整数除法的向零行为。</summary>
        private long FloorInt64()
        {
#if BATTLE_NUMERICS_DIAGNOSTICS
            ObserveValue();
#endif
            var quotient = numerator / denominator;
            return numerator % denominator < 0 ? checked(quotient - 1) : quotient;
        }

        /// <summary>大整数分支使用相同的负 Floor 语义。</summary>
        private BigInteger FloorBigInteger()
        {
#if BATTLE_NUMERICS_DIAGNOSTICS
            ObserveValue();
#endif
            var quotient = BigInteger.DivRem(largeNumerator, largeDenominator, out var remainder);
            return remainder.Sign < 0 ? quotient - BigInteger.One : quotient;
        }

        /// <summary>通过无符号幅值处理 Int64.MinValue，不对该值直接取负。</summary>
        private static ulong Magnitude(long value)
        {
            return value < 0 ? unchecked((ulong)(-(value + 1))) + 1UL : (ulong)value;
        }

        /// <summary>分母与分子的精确欧几里得约分。</summary>
        private static ulong GreatestCommonDivisor(ulong left, ulong right)
        {
            while (right != 0)
            {
                var remainder = left % right;
                left = right;
                right = remainder;
            }

            return left;
        }

        /// <summary>预检有符号乘法；checked 运算仅在已经证明安全后发生。</summary>
        private static bool CanMultiply(long left, long right)
        {
            if (left == 0 || right == 0)
            {
                return true;
            }

            var limit = (left < 0) != (right < 0) ? 1UL << 63 : (ulong)long.MaxValue;
            return Magnitude(left) <= limit / Magnitude(right);
        }

        /// <summary>预检加法，避免先产生溢出再尝试修补。</summary>
        private static bool CanAdd(long left, long right)
        {
            if (right > 0)
            {
                return left <= long.MaxValue - right;
            }

            return right >= 0 || left >= long.MinValue - right;
        }
    }
}
