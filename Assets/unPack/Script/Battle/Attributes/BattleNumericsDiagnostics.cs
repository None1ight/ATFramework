#if BATTLE_NUMERICS_DIAGNOSTICS
using System;
using System.Numerics;
using System.Threading;

namespace ATFramework.Battle
{
    /// <summary>
    /// 仅在诊断编译中统计当前线程的真实属性重算和精确算术。
    /// 调用方用作用域包住完整候选；正式计时和分配采样须使用未定义诊断符号的同源构建。
    /// </summary>
    internal static class BattleNumericsDiagnostics
    {
        /// <summary>当前线程独占的统计接收者；嵌套作用域退出时恢复前一接收者。</summary>
        [ThreadStatic]
        private static Scope current;

        /// <summary>
        /// 创建从零开始的独立统计作用域，暂停同线程外层统计。
        /// 必须在创建线程按后进先出顺序 Dispose；不传播到任务、其他线程或异步续体。
        /// </summary>
        internal static Scope BeginScope()
        {
            var scope = new Scope(current);
            current = scope;
            return scope;
        }

        /// <summary>记录一次实际进入属性求值器的重算尝试，缓存命中不经过此入口。</summary>
        internal static void RecordEvaluation()
        {
            current?.RecordEvaluation();
        }

        /// <summary>记录一个已完成的整数或米制属性，其大整数标记与其他属性分别计数。</summary>
        internal static void RecordAttribute(bool usedBigInteger)
        {
            current?.RecordAttribute(usedBigInteger);
        }

        /// <summary>只记录两侧均为 Int64 时预检失败导致的精确提升，不重复计算后续大整数运算。</summary>
        internal static void RecordExactFallback()
        {
            current?.RecordExactFallback();
        }

        /// <summary>观测实际 Int64 分子幅值，包括相加前尚未抵消的交叉乘积。</summary>
        internal static void ObserveNumerator(long value)
        {
            var scope = current;
            if (scope != null)
            {
                var magnitude = value < 0 ? unchecked((ulong)(-(value + 1))) + 1UL : (ulong)value;
                scope.ObserveNumerator(BitLength(magnitude));
            }
        }

        /// <summary>观测实际正 Int64 分母，不把数值表示的符号位计入幅值位数。</summary>
        internal static void ObserveDenominator(long value)
        {
            var scope = current;
            if (scope != null)
            {
                scope.ObserveDenominator(BitLength((ulong)value));
            }
        }

        /// <summary>观测大整数分子，使用实际交叉乘积或和的幅值，不能以约分后的终值代替。</summary>
        internal static void ObserveNumerator(BigInteger value)
        {
            var scope = current;
            if (scope != null)
            {
                scope.ObserveNumerator(BitLength(value));
            }
        }

        /// <summary>观测大整数正分母，包含结果约分前实际形成的分母。</summary>
        internal static void ObserveDenominator(BigInteger value)
        {
            var scope = current;
            if (scope != null)
            {
                scope.ObserveDenominator(BitLength(value));
            }
        }

        /// <summary>计算无符号幅值位数，零为零位，避免为快路构造 BigInteger。</summary>
        private static int BitLength(ulong magnitude)
        {
            var bits = 0;
            while (magnitude != 0)
            {
                bits++;
                magnitude >>= 1;
            }

            return bits;
        }

        /// <summary>兼容 Unity 的大整数幅值位数计算；字节数组分配仅存在于诊断构建。</summary>
        private static int BitLength(BigInteger value)
        {
            if (value.IsZero)
            {
                return 0;
            }

            var bytes = BigInteger.Abs(value).ToByteArray();
            var last = bytes.Length - 1;
            while (bytes[last] == 0)
            {
                last--;
            }

            return checked(last * 8 + BitLength(bytes[last]));
        }

        /// <summary>
        /// 当前线程一段同步工作的可释放统计作用域，嵌套统计互不累加。
        /// Snapshot 是按读取时刻复制的值，退出后仍可读取；异常退出同样恢复外层接收者。
        /// </summary>
        internal sealed class Scope : IDisposable
        {
            /// <summary>创建时被暂停的线程内作用域，仅在合法释放时恢复。</summary>
            private readonly Scope previous;

            /// <summary>创建线程标识，用于拒绝跨线程释放 ThreadStatic 接收者。</summary>
            private readonly int ownerThreadId;

            /// <summary>是否已经完成合法释放，重复释放不再改变当前接收者。</summary>
            private bool disposed;

            /// <summary>实际重算尝试数，求值异常不会撤回已经记录的次数。</summary>
            private long attributeEvaluationCount;

            /// <summary>已经完成的属性数量，每次完整重算通常包括九个整数和两个米制属性。</summary>
            private long evaluatedAttributeCount;

            /// <summary>本作用域内实际 Int64 到 BigInteger 的提升运算次数，含上下文与暴击倍率算术。</summary>
            private long exactFallbackCount;

            /// <summary>已完成且实际使用过大整数的属性数量，同属性的多次提升只计一个属性。</summary>
            private long bigIntegerAttributeCount;

            /// <summary>观测到的实际中间分子最大幅值位数，不含符号位。</summary>
            private int maximumNumeratorBits;

            /// <summary>观测到的实际中间正分母最大幅值位数。</summary>
            private int maximumDenominatorBits;

            /// <summary>记录恢复链及创建线程，计数器由新对象的零值开始。</summary>
            internal Scope(Scope previous)
            {
                this.previous = previous;
                ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            }

            /// <summary>复制当前统计，不重置计数，不保留可写计数器引用。</summary>
            internal Statistics Snapshot
            {
                get
                {
                    return new Statistics(attributeEvaluationCount, evaluatedAttributeCount,
                        exactFallbackCount, bigIntegerAttributeCount, maximumNumeratorBits, maximumDenominatorBits);
                }
            }

            /// <summary>在当前作用域内累计一次属性重算尝试。</summary>
            internal void RecordEvaluation()
            {
                attributeEvaluationCount++;
            }

            /// <summary>累计已完成属性，并将大整数使用标记折叠为每属性一次。</summary>
            internal void RecordAttribute(bool usedBigInteger)
            {
                evaluatedAttributeCount++;
                if (usedBigInteger)
                {
                    bigIntegerAttributeCount++;
                }
            }

            /// <summary>累计一次在运算前预检后发生的精确提升。</summary>
            internal void RecordExactFallback()
            {
                exactFallbackCount++;
            }

            /// <summary>累计分子幅值上界，保留抵消或约分前的峰值。</summary>
            internal void ObserveNumerator(int bits)
            {
                maximumNumeratorBits = Math.Max(maximumNumeratorBits, bits);
            }

            /// <summary>累计正分母幅值上界，与分子峰值独立保存。</summary>
            internal void ObserveDenominator(int bits)
            {
                maximumDenominatorBits = Math.Max(maximumDenominatorBits, bits);
            }

            /// <summary>在创建线程按嵌套顺序恢复外层作用域，异常使用显式拒绝且不破坏恢复链。</summary>
            public void Dispose()
            {
                if (disposed)
                {
                    return;
                }

                if (Thread.CurrentThread.ManagedThreadId != ownerThreadId || !ReferenceEquals(current, this))
                {
                    throw new InvalidOperationException("数值诊断作用域必须在创建线程按后进先出顺序释放");
                }

                current = previous;
                disposed = true;
            }
        }

        /// <summary>一次诊断快照的不可变标量值，允许在作用域退出后保存或导出。</summary>
        internal readonly struct Statistics
        {
            /// <summary>实际进入 Evaluate 或 EvaluateDetailed 共用重算入口的次数，缓存命中为零。</summary>
            internal long AttributeEvaluationCount { get; }

            /// <summary>完成求值的属性总数，含两个米制属性；抛出异常的未完成属性不计入。</summary>
            internal long EvaluatedAttributeCount { get; }

            /// <summary>两侧 Int64 运算因预检失败提升为 BigInteger 的次数，后续大整数运算不重复计入。</summary>
            internal long ExactFallbackCount { get; }

            /// <summary>完成求值且用过 BigInteger 的属性数；ScaleBasisPoints 不属于属性求值，不增加此数。</summary>
            internal long BigIntegerAttributeCount { get; }

            /// <summary>实际中间分子的最大幅值位数，零为零位，Int64.MinValue 为六十四位。</summary>
            internal int MaximumNumeratorBits { get; }

            /// <summary>实际中间正分母的最大幅值位数。</summary>
            internal int MaximumDenominatorBits { get; }

            /// <summary>分子和分母峰值中的较大者。</summary>
            internal int MaximumIntermediateBits => Math.Max(MaximumNumeratorBits, MaximumDenominatorBits);

            /// <summary>冻结当前作用域的计数和峰值，不持有线程或作用域对象。</summary>
            internal Statistics(long attributeEvaluationCount, long evaluatedAttributeCount,
                long exactFallbackCount, long bigIntegerAttributeCount, int maximumNumeratorBits,
                int maximumDenominatorBits)
            {
                AttributeEvaluationCount = attributeEvaluationCount;
                EvaluatedAttributeCount = evaluatedAttributeCount;
                ExactFallbackCount = exactFallbackCount;
                BigIntegerAttributeCount = bigIntegerAttributeCount;
                MaximumNumeratorBits = maximumNumeratorBits;
                MaximumDenominatorBits = maximumDenominatorBits;
            }
        }
    }
}
#endif
