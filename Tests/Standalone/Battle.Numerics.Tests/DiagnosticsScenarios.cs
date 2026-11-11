using System;
using ATFramework.Battle;
#if BATTLE_NUMERICS_DIAGNOSTICS
using System.Threading;
#endif

namespace ATFramework.Tests.BattleNumerics
{
    /// <summary>验证诊断编译边界、统计口径和作用域恢复，不执行性能测量。</summary>
    internal static class DiagnosticsScenarios
    {
        /// <summary>普通编译要求诊断类型完全不存在，诊断编译检查真实算术和线程隔离。</summary>
        internal static void Run()
        {
#if BATTLE_NUMERICS_DIAGNOSTICS
            RecalculationAndFallbackCounts();
            Int64IntermediateValues();
            BigIntegerIntermediateValues();
            ScaleAndFailureValues();
            NestedAndThreadScopes();
#if NUMERICS_CURRENT_CORE
            DiagnosticsCandidateScenarios.Run();
#endif
            Console.WriteLine("PASS NUM-DIAG: counters, intermediate bits, scopes and compile boundary");
#else
            var assembly = typeof(BattleAttributeEvaluator).Assembly;
            NumericAssert.True(assembly.GetType("ATFramework.Battle.BattleNumericsDiagnostics") == null,
                "ordinary build contains no diagnostic type, fields or scope");
            Console.WriteLine("PASS NUM-DIAG: diagnostic type absent in ordinary build");
#endif
        }

#if BATTLE_NUMERICS_DIAGNOSTICS
        /// <summary>让同一攻击属性的平加区和独立乘区各触发一次精确提升。</summary>
        internal static BattleAttributeModifier[] LargeModifiers()
        {
            return new[]
            {
                AttributeScenarios.Modifier(BattleModifierOperation.Flat, long.MaxValue, "diag.flat"),
                AttributeScenarios.Modifier(BattleModifierOperation.MultiplyBp, long.MaxValue, "diag.multiply-a"),
                AttributeScenarios.Modifier(BattleModifierOperation.MultiplyBp, long.MaxValue, "diag.multiply-b")
            };
        }

        /// <summary>区分完整重算次数、已完成属性数、提升运算次数和大整数属性数。</summary>
        private static void RecalculationAndFallbackCounts()
        {
            var evaluator = new BattleAttributeEvaluator();
            var basis = AttributeScenarios.StandardBasis();
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                evaluator.Evaluate(basis, Array.Empty<BattleAttributeModifier>());
                evaluator.EvaluateDetailed(basis, Array.Empty<BattleAttributeModifier>());
                var statistics = scope.Snapshot;
                NumericAssert.Equal(2L, statistics.AttributeEvaluationCount, "two actual evaluator entries");
                NumericAssert.Equal(22L, statistics.EvaluatedAttributeCount, "nine integers and two metres per entry");
                NumericAssert.Equal(0L, statistics.ExactFallbackCount, "empty modifiers stay in Int64");
                NumericAssert.Equal(0L, statistics.BigIntegerAttributeCount, "no large attributes");
            }

            var modifiers = LargeModifiers();
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                var detail = evaluator.EvaluateDetailed(basis, modifiers);
                var statistics = scope.Snapshot;
                AttributeScenarios.CompareValues(BigIntegerOracle.Evaluate(basis, modifiers), detail.Values,
                    "instrumented exact result");
                NumericAssert.Equal(1L, statistics.AttributeEvaluationCount, "one full-snapshot recomputation");
                NumericAssert.Equal(11L, statistics.EvaluatedAttributeCount, "complete attribute catalog");
                NumericAssert.Equal(2L, statistics.ExactFallbackCount, "flat and multiply promote independently");
                NumericAssert.Equal(1L, statistics.BigIntegerAttributeCount, "two promotions belong to one attribute");
                NumericAssert.Equal((long)detail.BigIntegerAttributeCount, statistics.BigIntegerAttributeCount,
                    "integer attribute usage agrees with existing detailed result");
                NumericAssert.Equal(190, statistics.MaximumNumeratorBits, "true final rational product before clamp");
            }

            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                var metres = new[]
                {
                    AttributeScenarios.Modifier(BattleModifierOperation.AddRateBp, long.MaxValue,
                        "diag.metres-rate", attribute: BattleAttributeId.MovementBudget)
                };
                evaluator.Evaluate(basis, metres);
                NumericAssert.Equal(1L, scope.Snapshot.ExactFallbackCount, "metres exact rate can promote");
                NumericAssert.Equal(1L, scope.Snapshot.BigIntegerAttributeCount, "metres rate counts as a large attribute");
                NumericAssert.Equal(11L, scope.Snapshot.EvaluatedAttributeCount, "metres count does not duplicate attribute");
            }

            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                NumericAssert.Throws<ArgumentException>(() => evaluator.Evaluate(basis,
                    new BattleAttributeModifier[] { null }), "failed recomputation retains entry count");
                NumericAssert.Equal(1L, scope.Snapshot.AttributeEvaluationCount, "failed valid-basis entry is attempted");
                NumericAssert.Equal(0L, scope.Snapshot.EvaluatedAttributeCount, "validation failure completes no attribute");
            }
        }

        /// <summary>构造相消后为小数的快路加法，峰值必须保留相消前的真实交叉乘积。</summary>
        private static void Int64IntermediateValues()
        {
            var left = BattleExactRational.Ratio(1L << 40, 3);
            var right = BattleExactRational.Ratio(-(1L << 41) + 1, 6);
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                NumericAssert.Equal(0, left.Add(right).FloorToInt32Checked(), "Int64 cancellation gives one sixth");
                var statistics = scope.Snapshot;
                NumericAssert.Equal(42, statistics.MaximumNumeratorBits, "cross product exceeds both input numerators");
                NumericAssert.Equal(3, statistics.MaximumDenominatorBits, "actual common denominator is six");
                NumericAssert.Equal(42, statistics.MaximumIntermediateBits, "maximum includes pre-cancellation value");
                NumericAssert.Equal(0L, statistics.ExactFallbackCount, "cancellation fits Int64");
            }

            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                BattleExactRational.Ratio(1L << 40, 1L << 39);
                NumericAssert.Equal(41, scope.Snapshot.MaximumNumeratorBits, "ratio observes numerator before gcd");
                NumericAssert.Equal(40, scope.Snapshot.MaximumDenominatorBits, "ratio observes denominator before gcd");
            }

            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                BattleExactRational.Integer(long.MinValue);
                NumericAssert.Equal(64, scope.Snapshot.MaximumNumeratorBits, "negative Int64 minimum magnitude");
            }

            var factor = BattleExactRational.Integer(1L << 30);
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                factor.Multiply(factor);
                NumericAssert.Equal(61, scope.Snapshot.MaximumNumeratorBits, "actual successful Int64 product");
                NumericAssert.Equal(0L, scope.Snapshot.ExactFallbackCount, "Int64 product needs no fallback");
            }

            var fraction = BattleExactRational.Ratio(-1, 1024);
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                NumericAssert.Equal(-1, fraction.FloorToInt32Checked(), "preconstructed value keeps signed Floor");
                NumericAssert.Equal(11, scope.Snapshot.MaximumDenominatorBits, "Floor observes preconstructed operand");
            }
        }

        /// <summary>分别观测大整数交叉乘积、分母乘积和提升次数，预先构造的操作数仍须被记录。</summary>
        private static void BigIntegerIntermediateValues()
        {
            var square = BattleExactRational.Integer(long.MaxValue).Multiply(BattleExactRational.Integer(long.MaxValue));
            var left = square.Multiply(BattleExactRational.Ratio(1, 3));
            var right = square.Multiply(BattleExactRational.Ratio(-1, 5));
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                NumericAssert.Equal(int.MaxValue, left.Add(right).ClampAndFloor(0, int.MaxValue),
                    "BigInteger sum clamps only at output");
                var statistics = scope.Snapshot;
                NumericAssert.Equal(129, statistics.MaximumNumeratorBits, "five times square before subtraction");
                NumericAssert.Equal(4, statistics.MaximumDenominatorBits, "actual sum denominator is fifteen");
                NumericAssert.Equal(0L, statistics.ExactFallbackCount, "existing BigInteger operands do not promote");
            }

            var fraction = BattleExactRational.Ratio(1, long.MaxValue);
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                fraction.Multiply(fraction);
                NumericAssert.Equal(126, scope.Snapshot.MaximumDenominatorBits, "large denominator product observed");
                NumericAssert.Equal(1L, scope.Snapshot.ExactFallbackCount, "denominator overflow promotes once");
            }

            var minimum = BattleExactRational.Integer(long.MinValue);
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                minimum.Add(BattleExactRational.Integer(-1));
                NumericAssert.Equal(64, scope.Snapshot.MaximumNumeratorBits, "large negative value excludes sign bit");
                NumericAssert.Equal(1L, scope.Snapshot.ExactFallbackCount, "addition overflow promotes once");
            }
        }

        /// <summary>倍率可先超过 Int64 再归零，异常恢复也必须保留已经发生的真实诊断。</summary>
        private static void ScaleAndFailureValues()
        {
            var multipliers = new[] { int.MaxValue, int.MaxValue, int.MaxValue, 0 };
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                NumericAssert.Equal(0, BattleAttributeMath.ScaleBasisPoints(1, multipliers), "large product then zero");
                var statistics = scope.Snapshot;
                NumericAssert.Equal(93, statistics.MaximumNumeratorBits, "three actual 31-bit numerator factors");
                NumericAssert.Equal(40, statistics.MaximumDenominatorBits, "actual trillion denominator");
                NumericAssert.Equal(1L, statistics.ExactFallbackCount, "scale promotes once");
                NumericAssert.Equal(0L, statistics.AttributeEvaluationCount, "scale is not an attribute recomputation");
                NumericAssert.Equal(0L, statistics.BigIntegerAttributeCount, "scale is not an attribute");
            }

            using (var outer = BattleNumericsDiagnostics.BeginScope())
            {
                BattleNumericsDiagnostics.Scope failed = null;
                NumericAssert.Throws<OverflowException>(() =>
                {
                    using (failed = BattleNumericsDiagnostics.BeginScope())
                    {
                        BattleAttributeMath.ScaleBasisPoints(1, new[] { int.MaxValue, int.MaxValue, int.MaxValue });
                    }
                }, "overflow is unchanged by diagnostics");
                NumericAssert.Equal(1L, failed.Snapshot.ExactFallbackCount, "failed scope retains promotion");
                BattleExactRational.Integer(1);
                NumericAssert.Equal(1, outer.Snapshot.MaximumNumeratorBits, "exception restores outer scope");
                NumericAssert.Equal(0L, outer.Snapshot.ExactFallbackCount, "inner failure does not leak statistics");
            }

            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                var value = BattleExactRational.Ratio(-1, 3).Add(BattleExactRational.Ratio(-1, 3));
                NumericAssert.Equal(-1, value.FloorToInt32Checked(), "signed Floor remains toward negative infinity");
                NumericAssert.Equal(2, scope.Snapshot.MaximumNumeratorBits, "negative product magnitude");
            }
        }

        /// <summary>验证独立嵌套、线程隔离、快照值复制、恢复顺序和重复释放。</summary>
        private static void NestedAndThreadScopes()
        {
            var evaluator = new BattleAttributeEvaluator();
            var basis = AttributeScenarios.StandardBasis();
            using (var outer = BattleNumericsDiagnostics.BeginScope())
            {
                evaluator.Evaluate(basis, Array.Empty<BattleAttributeModifier>());
                var frozen = outer.Snapshot;
                using (var inner = BattleNumericsDiagnostics.BeginScope())
                {
                    evaluator.Evaluate(basis, Array.Empty<BattleAttributeModifier>());
                    NumericAssert.Throws<InvalidOperationException>(() => outer.Dispose(), "reject non-LIFO disposal");
                    NumericAssert.Equal(1L, inner.Snapshot.AttributeEvaluationCount, "inner scope independent");
                }

                Exception workerFailure = null;
                var workerStatistics = default(BattleNumericsDiagnostics.Statistics);
                var worker = new Thread(() =>
                {
                    try
                    {
                        evaluator.Evaluate(basis, Array.Empty<BattleAttributeModifier>());
                        using (var workerScope = BattleNumericsDiagnostics.BeginScope())
                        {
                            evaluator.Evaluate(basis, Array.Empty<BattleAttributeModifier>());
                            try
                            {
                                outer.Dispose();
                                throw new InvalidOperationException("跨线程释放应当拒绝");
                            }
                            catch (InvalidOperationException exception)
                            {
                                if (!exception.Message.Contains("创建线程", StringComparison.Ordinal))
                                {
                                    throw;
                                }
                            }

                            workerStatistics = workerScope.Snapshot;
                        }
                    }
                    catch (Exception exception)
                    {
                        workerFailure = exception;
                    }
                });
                worker.Start();
                worker.Join();
                if (workerFailure != null)
                {
                    throw new InvalidOperationException("诊断线程隔离失败", workerFailure);
                }

                evaluator.Evaluate(basis, Array.Empty<BattleAttributeModifier>());
                NumericAssert.Equal(2L, outer.Snapshot.AttributeEvaluationCount, "thread and nested work excluded");
                NumericAssert.Equal(1L, workerStatistics.AttributeEvaluationCount, "worker scope records only its work");
                NumericAssert.Equal(1L, frozen.AttributeEvaluationCount, "snapshot remains an immutable value");
                outer.Dispose();
                outer.Dispose();
            }
        }
#endif
    }
}
