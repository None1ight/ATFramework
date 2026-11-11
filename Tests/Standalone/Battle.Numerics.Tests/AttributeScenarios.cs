using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.Json;
using ATFramework.Battle;

namespace ATFramework.Tests.BattleNumerics
{
    /// <summary>精确属性、目录与数学边界的独立契约测试。</summary>
    internal static class AttributeScenarios
    {
        internal const int DifferentialCases = 100000;
        internal const int DifferentialSeed = 20261110;

        /// <summary>先执行能直接定位数学与数据契约的固定例。</summary>
        internal static void RunFixed()
        {
            DefaultsAndImmutability();
            FormulaAndSources();
            OverrideAndLimits();
            DependenciesAndCoordinates();
            MetresAndValidation();
            ExactBoundaries();
            ContextAndCriticalStages();
        }

        /// <summary>固定种子生成十万组输入，属性、伤害阶段及负有理数分别与独立参照比较。</summary>
        internal static void RunDifferential(string artifactDirectory)
        {
            var random = new System.Random(DifferentialSeed);
            var catalog = CreatePotentialCatalog();
            var evaluator = new BattleAttributeEvaluator(catalog);
            for (var caseIndex = 0; caseIndex < DifferentialCases; caseIndex++)
            {
                var basis = CreateBasis(random);
                var modifiers = CreateModifiers(random, random.Next(25));
                try
                {
                    CompareValues(BigIntegerOracle.Evaluate(basis, modifiers), evaluator.Evaluate(basis, modifiers),
                        "N01 case " + caseIndex);
                    if (caseIndex % 97 == 0)
                    {
                        modifiers.Reverse();
                        CompareValues(BigIntegerOracle.Evaluate(basis, modifiers), evaluator.Evaluate(basis, modifiers),
                            "N01 shuffled case " + caseIndex);
                    }

                }
                catch (Exception)
                {
                    WriteFailure(artifactDirectory, caseIndex, basis, modifiers, evaluator);
                    throw;
                }

                CompareScaling(random, caseIndex, artifactDirectory);
                CompareSignedRational(random, caseIndex, artifactDirectory);
            }

            Console.WriteLine("PASS N01: 100000 attribute + 100000 scale + 100000 signed-rational cases; seed="
                + DifferentialSeed.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>生成合法且包含非整数米制值的标准基础属性。</summary>
        internal static BattleAttributeValues StandardBasis(int attack = 100)
        {
            return new BattleAttributeValues(100, 40, attack, 50, 10, 20, 100, 5.5, 2.25);
        }

        /// <summary>创建有明确身份的单份贡献，便于固定例和基准复用。</summary>
        internal static BattleAttributeModifier Modifier(
            BattleModifierOperation operation,
            long value,
            string definition = "default",
            string source = "source",
            long instance = 0,
            BattleAttributeId attribute = BattleAttributeId.Attack,
            int priority = 0)
        {
            return new BattleAttributeModifier(attribute, operation, value, definition, source, instance, priority);
        }

        /// <summary>逐项验证九个整数与两个米制值，不只比较被主要修改的攻击力。</summary>
        internal static void CompareValues(BattleAttributeValues expected, BattleAttributeValues actual, string message)
        {
            for (var attribute = 0; attribute < 9; attribute++)
            {
                NumericAssert.Equal(expected[(BattleAttributeId)attribute], actual[(BattleAttributeId)attribute],
                    message + " " + (BattleAttributeId)attribute);
            }

            NumericAssert.Equal(expected.MovementBudget, actual.MovementBudget, message + " movement");
            NumericAssert.Equal(expected.AttackRange, actual.AttackRange, message + " range");
        }

        /// <summary>验证既有定义适配、默认暴击和不可变来源重绑。</summary>
        private static void DefaultsAndImmutability()
        {
            var definition = new ActorDefinition(1, "test", BattleTeam.Player, 100, 40, 20, 30, 10, 15, 100, 5.5, 2.25);
            var values = BattleAttributeValues.FromDefinition(definition);
            NumericAssert.Equal(0, values.CritRate, "default critical probability");
            NumericAssert.Equal(15000, values.CritMultiplier, "default critical multiplier");
            NumericAssert.Equal(20, values.Attack, "definition adapter");
            CompareValues(values, BattleAttributeValues.FromActorDefinition(definition), "adapter aliases");
            CompareValues(values, new BattleAttributeEvaluator().Evaluate(values, Array.Empty<BattleAttributeModifier>()),
                "unchanged definition");
            var modifier = BattleAttributeModifier.DerivedFlat(
                BattleAttributeId.Defense, BattleAttributeId.Attack, 5000, "defense", "original", 1);
            var rebound = modifier.WithSource("relic/owner/instance", 27);
            NumericAssert.Equal("original", modifier.SourceKey, "original immutable source");
            NumericAssert.Equal("relic/owner/instance", rebound.SourceKey, "bound source key");
            NumericAssert.Equal(27L, rebound.InstanceId, "bound source instance");
            NumericAssert.Equal(5000L, rebound.CoefficientBp, "bound coefficient");
            NumericAssert.True(ReferenceEquals(modifier.Coordinate, rebound.Coordinate), "immutable coordinate share");
            foreach (var property in typeof(BattleAttributeValues).GetProperties())
            {
                NumericAssert.True(property.SetMethod == null, "values expose no setter " + property.Name);
            }

            foreach (var property in typeof(BattleAttributeModifier).GetProperties())
            {
                NumericAssert.True(property.SetMethod == null, "modifier exposes no setter " + property.Name);
            }
        }

        /// <summary>验证完整公式只在属性边界取整，并按剩余贡献重算。</summary>
        private static void FormulaAndSources()
        {
            var derived = BattleAttributeModifier.DerivedFlat(
                BattleAttributeId.Attack, BattleAttributeId.Defense, 10000, "derive", "self");
            var modifiers = new List<BattleAttributeModifier>
            {
                Modifier(BattleModifierOperation.Flat, 20, "flat"),
                derived,
                Modifier(BattleModifierOperation.AddRateBp, 3000, "add"),
                Modifier(BattleModifierOperation.MultiplyBp, 12000, "multi-a"),
                Modifier(BattleModifierOperation.MultiplyBp, 8000, "multi-b")
            };
            var evaluator = new BattleAttributeEvaluator(BattleAttributeCatalog.Create(modifiers));
            NumericAssert.Equal(162, evaluator.Evaluate(StandardBasis(), modifiers).Attack, "T-A01 round once 162.24");
            modifiers.Reverse();
            NumericAssert.Equal(162, evaluator.Evaluate(StandardBasis(), modifiers).Attack, "input order independent");
            modifiers.RemoveAll(modifier => modifier.DefinitionId == "flat");
            NumericAssert.Equal(137, evaluator.Evaluate(StandardBasis(), modifiers).Attack, "source removal recomputes");
            NumericAssert.Equal(100, StandardBasis().Attack, "base never mutated");

            var fractional = new[]
            {
                BattleAttributeModifier.DerivedFlat(BattleAttributeId.Attack, BattleAttributeId.Defense,
                    5000, "fraction-a", "self"),
                BattleAttributeModifier.DerivedFlat(BattleAttributeId.Attack, BattleAttributeId.Defense,
                    5000, "fraction-b", "self")
            };
            var fractionalBasis = new BattleAttributeValues(100, 0, 0, 0, 1, 0, 1, 0, 0);
            NumericAssert.Equal(1, new BattleAttributeEvaluator(BattleAttributeCatalog.Create(fractional))
                .Evaluate(fractionalBasis, fractional).Attack, "derived fractions added before flooring");
        }

        /// <summary>验证优先级、稳定身份同级选择与规则上下限。</summary>
        private static void OverrideAndLimits()
        {
            var modifiers = new List<BattleAttributeModifier>
            {
                Modifier(BattleModifierOperation.Override, 90, "z", "a", 1, priority: 5),
                Modifier(BattleModifierOperation.Override, 80, "a", "z", 1, priority: 5),
                Modifier(BattleModifierOperation.Override, 70, "a", "a", 9, priority: 5),
                Modifier(BattleModifierOperation.Override, 60, "a", "a", 2, priority: 5),
                Modifier(BattleModifierOperation.Flat, long.MaxValue, "ignored"),
                Modifier(BattleModifierOperation.Override, 1000, "first", "a", priority: 4)
            };
            var limits = new[] { new BattleAttributeLimit(BattleAttributeId.Attack, 2, 55) };
            var evaluator = new BattleAttributeEvaluator(BattleAttributeCatalog.Create(modifiers, limits));
            NumericAssert.Equal(55, evaluator.Evaluate(StandardBasis(), modifiers).Attack, "override stable tie then cap");
            modifiers.Reverse();
            NumericAssert.Equal(55, evaluator.Evaluate(StandardBasis(), modifiers).Attack, "override reverse order");
            modifiers.Add(Modifier(BattleModifierOperation.Override, -50, "last", "last", priority: 6));
            NumericAssert.Equal(2, evaluator.Evaluate(StandardBasis(), modifiers).Attack, "priority before identity");
            NumericAssert.Equal(0, new BattleAttributeEvaluator().Evaluate(StandardBasis(), new[]
            {
                Modifier(BattleModifierOperation.AddRateBp, -10001)
            }).Attack, "negative add-rate clamped at zero");
            NumericAssert.Equal(0, new BattleAttributeEvaluator().Evaluate(StandardBasis(), new[]
            {
                Modifier(BattleModifierOperation.Flat, long.MinValue)
            }).Attack, "negative flat lower clamp");
            NumericAssert.Throws<ArgumentOutOfRangeException>(
                () => new BattleAttributeLimit(BattleAttributeId.CritRate, 0, 10001), "crit cap cannot be enlarged");
        }

        /// <summary>验证固定目录 DAG、传递失效和包括互斥记录的完整环坐标。</summary>
        private static void DependenciesAndCoordinates()
        {
            var attackToDefense = BattleAttributeModifier.DerivedFlat(
                BattleAttributeId.Defense, BattleAttributeId.Attack, 5000, "buff-defense", "catalog", coordinate:
                new BattleAttributeCoordinate("Buff", "buff-defense", "modifiers[2].sourceAttribute",
                    "Battle.xlsx", "Buff", "H12"));
            var defenseToSpeed = BattleAttributeModifier.DerivedFlat(
                BattleAttributeId.Speed, BattleAttributeId.Defense, 10000, "relic-speed", "catalog");
            var potential = new[] { attackToDefense, defenseToSpeed };
            var catalog = BattleAttributeCatalog.Create(potential);
            var evaluator = new BattleAttributeEvaluator(catalog);
            var active = new[] { attackToDefense.WithSource("ability/1/attack", 8) };
            NumericAssert.Equal(60, evaluator.Evaluate(StandardBasis(100), active).Defense, "derived 100 to 60");
            NumericAssert.Equal(70, evaluator.Evaluate(StandardBasis(120), active).Defense, "derived 120 to 70");
            NumericAssert.Equal(60, evaluator.Evaluate(StandardBasis(100), active).Defense, "derived returns to 60");
            var affected = catalog.GetAffectedAttributes(BattleAttributeId.Attack);
            NumericAssert.Equal(3, affected.Count, "transitive invalidation includes self");
            NumericAssert.Equal(BattleAttributeId.Attack, affected[0], "invalidation source first");
            NumericAssert.Equal(BattleAttributeId.Speed, affected[2], "invalidation transitive target");
            NumericAssert.Equal(1, catalog.GetAffectedAttributes(BattleAttributeId.AttackRange).Count, "metres isolated");
            NumericAssert.Throws<ArgumentException>(() => new BattleAttributeEvaluator().Evaluate(StandardBasis(), active),
                "runtime cannot insert undeclared graph");

            var inverse = BattleAttributeModifier.DerivedFlat(
                BattleAttributeId.Attack, BattleAttributeId.Defense, 10000, "mutually-exclusive", "catalog", coordinate:
                new BattleAttributeCoordinate("Relic", "mutually-exclusive", "levels[1].modifiers[0].sourceAttribute",
                    "Relics.xlsx", "Relic", "D9"));
            var exception = NumericAssert.Throws<BattleAttributeDependencyException>(
                () => BattleAttributeCatalog.Create(new[] { inverse, attackToDefense }), "potential mutually exclusive cycle");
            NumericAssert.Equal("AttributeDependencyCycle", exception.Code, "cycle code");
            NumericAssert.Equal(2, exception.Cycle.Count, "complete cycle edge count");
            NumericAssert.True(exception.Message.Contains("H12", StringComparison.Ordinal), "cycle original cell");
            NumericAssert.True(exception.Message.Contains("levels[1].modifiers[0]", StringComparison.Ordinal),
                "cycle full nested path");
            NumericAssert.True(exception.Message.Contains("Attack", StringComparison.Ordinal)
                && exception.Message.Contains("Defense", StringComparison.Ordinal), "cycle endpoints");
            var self = BattleAttributeModifier.DerivedFlat(
                BattleAttributeId.MaxHp, BattleAttributeId.MaxHp, 1, "self-cycle", "self");
            NumericAssert.Equal(1, NumericAssert.Throws<BattleAttributeDependencyException>(
                () => BattleAttributeCatalog.Create(new[] { self }), "self dependency").Cycle.Count, "self loop edge");
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => BattleAttributeModifier.DerivedFlat(
                BattleAttributeId.MaxHp, (BattleAttributeId)100, 1, "current-hp", "self"), "no current HP dependency");
            NumericAssert.Throws<ArgumentException>(() => BattleAttributeModifier.DerivedFlat(
                BattleAttributeId.AttackRange, BattleAttributeId.Attack, 1, "unit", "self"), "no implicit metres conversion");
        }

        /// <summary>验证米制独立运算、单位拒绝与非有限值边界。</summary>
        private static void MetresAndValidation()
        {
            var modifiers = new[]
            {
                BattleAttributeModifier.Metres(BattleAttributeId.MovementBudget, BattleModifierOperation.Flat,
                    0.25, "flat", "self"),
                Modifier(BattleModifierOperation.AddRateBp, 1000, attribute: BattleAttributeId.MovementBudget),
                Modifier(BattleModifierOperation.MultiplyBp, 12000, attribute: BattleAttributeId.MovementBudget)
            };
            var result = new BattleAttributeEvaluator().Evaluate(StandardBasis(), modifiers);
            NumericAssert.Near(7.59, result.MovementBudget, "metres are not floored");
            NumericAssert.Equal(2.25, result.AttackRange, "independent range");
            NumericAssert.Throws<ArgumentException>(() => Modifier(
                BattleModifierOperation.Flat, 1, attribute: BattleAttributeId.AttackRange), "explicit metres required");
            NumericAssert.Throws<ArgumentException>(() =>
            {
                var invalidValue = StandardBasis()[BattleAttributeId.AttackRange];
                Console.WriteLine(invalidValue);
            },
                "integer getter rejects metres");
            NumericAssert.Throws<ArgumentException>(() => StandardBasis().GetMetres(BattleAttributeId.Attack),
                "metres getter rejects integer");
            foreach (var invalid in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                NumericAssert.Throws<ArgumentOutOfRangeException>(() => BattleAttributeModifier.Metres(
                    BattleAttributeId.AttackRange, BattleModifierOperation.Flat, invalid, "invalid", "self"),
                    "nonfinite metres rejected");
            }

            NumericAssert.Throws<OverflowException>(() => new BattleAttributeEvaluator().Evaluate(StandardBasis(), new[]
            {
                BattleAttributeModifier.Metres(BattleAttributeId.AttackRange, BattleModifierOperation.Flat,
                    double.MaxValue, "a", "self"),
                BattleAttributeModifier.Metres(BattleAttributeId.AttackRange, BattleModifierOperation.Flat,
                    double.MaxValue, "b", "self")
            }), "nonfinite metres arithmetic rejected");
            NumericAssert.Throws<ArgumentOutOfRangeException>(
                () => Modifier(BattleModifierOperation.MultiplyBp, -1), "negative independent multiplier");
            NumericAssert.Throws<ArgumentException>(
                () => Modifier(BattleModifierOperation.Flat, 1, source: ""), "empty identity");
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => new BattleAttributeValues(
                0, 0, 0, 0, 0, 0, 1, 0, 0), "max HP must stay positive");
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => new BattleAttributeValues(
                1, 0, 0, 0, 0, 0, 1, 0, 0, critMultiplier: 9999), "minimum critical multiplier");
        }

        /// <summary>验证负 Floor、极值抵消、交叉约分和溢出前精确回退。</summary>
        private static void ExactBoundaries()
        {
            NumericAssert.Equal(-1, BattleExactRational.Ratio(-1, 2).FloorToInt32Checked(), "negative half floor");
            NumericAssert.Equal(-2, BattleExactRational.Ratio(-3, 2).FloorToInt32Checked(), "negative 1.5 floor");
            NumericAssert.Equal(0, BattleExactRational.Integer(long.MinValue)
                .Add(BattleExactRational.Integer(long.MaxValue)).Add(BattleExactRational.Integer(1))
                .FloorToInt32Checked(), "minimum magnitude cancellation");
            var cancellation = new[]
            {
                Modifier(BattleModifierOperation.Flat, long.MaxValue, "a"),
                Modifier(BattleModifierOperation.Flat, long.MaxValue, "b"),
                Modifier(BattleModifierOperation.Flat, -long.MaxValue, "c"),
                Modifier(BattleModifierOperation.Flat, -long.MaxValue, "d")
            };
            var evaluation = new BattleAttributeEvaluator().EvaluateDetailed(StandardBasis(), cancellation);
            NumericAssert.Equal(100, evaluation.Values.Attack, "overflow then exact cancellation");
            NumericAssert.Equal(1, evaluation.BigIntegerAttributeCount, "fallback recorded");
            var crossCancel = BattleExactRational.Ratio(long.MaxValue, 10000)
                .Multiply(BattleExactRational.Ratio(10000, long.MaxValue));
            NumericAssert.Equal(1, crossCancel.FloorToInt32Checked(), "cross cancelled exact product");
            NumericAssert.True(!crossCancel.UsesBigInteger, "cross cancellation remains on Int64");
            NumericAssert.Equal(int.MaxValue, new BattleAttributeEvaluator().Evaluate(StandardBasis(), new[]
            {
                Modifier(BattleModifierOperation.Flat, long.MaxValue)
            }).Attack, "integer cap clamps before cast");
        }

        /// <summary>验证伤害整段连乘、上下文与暴击分阶段 Floor，以及超界拒绝。</summary>
        private static void ContextAndCriticalStages()
        {
            NumericAssert.Equal(225, BattleAttributeMath.ScaleBasisPoints(100, new[] { 15000, 15000 }), "context stacks");
            NumericAssert.Equal(1, BattleAttributeMath.ScaleBasisPoints(1, new[] { 5000, 20000 }), "no per factor floor");
            var context = BattleAttributeMath.ScaleBasisPoints(1, new[] { 15000 });
            NumericAssert.Equal(1, BattleAttributeMath.ScaleBasisPoints(context, new[] { 15000 }), "context crit stages");
            NumericAssert.Equal(2, BattleAttributeMath.ScaleBasisPoints(1, new[] { 15000, 15000 }), "combined is distinct");
            NumericAssert.Equal(0, BattleAttributeMath.ScaleBasisPoints(20, new[] { int.MaxValue, 0 }), "zero after huge");
            NumericAssert.Equal(123, BattleAttributeMath.ScaleBasisPoints(123, Array.Empty<int>()), "empty scale identity");
            NumericAssert.Throws<OverflowException>(() => BattleAttributeMath.ScaleBasisPoints(
                int.MaxValue, new[] { 10001 }), "request overflow refuses rather than clamps");
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => BattleAttributeMath.ScaleBasisPoints(
                0, new[] { 0, -1 }), "zero product still validates later factors");
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => BattleAttributeMath.ScaleBasisPoints(
                -1, new[] { 10000 }), "negative damage basis refused");
            NumericAssert.Throws<ArgumentOutOfRangeException>(() => BattleAttributeMath.ScaleBasisPoints(
                100, new[] { -10000, -10000 }), "negative multiplier pair must not cancel sign");
            NumericAssert.Throws<ArgumentNullException>(() => BattleAttributeMath.ScaleBasisPoints(
                100, null), "null factors refused");
            NumericAssert.Equal(int.MaxValue, BattleAttributeMath.ScaleBasisPoints(
                int.MaxValue, new[] { 10000 }), "checked output exact int boundary");
            NumericAssert.Equal(0, BattleAttributeMath.ScaleBasisPoints(
                int.MaxValue, new[] { int.MaxValue, int.MaxValue, int.MaxValue, 0 }), "late zero cancels huge product");
            NumericAssert.Equal(9903, BattleAttributeMath.ScaleBasisPoints(
                1, new[] { int.MaxValue, int.MaxValue, int.MaxValue, 1, 1, 1 }),
                "BigInteger recovery preserves fractional product until final floor");
        }

        /// <summary>准备覆盖所有前向整数属性边的保守无环目录。</summary>
        private static BattleAttributeCatalog CreatePotentialCatalog()
        {
            var potential = new List<BattleAttributeModifier>();
            for (var target = 1; target < 9; target++)
            {
                for (var source = 0; source < target; source++)
                {
                    potential.Add(BattleAttributeModifier.DerivedFlat((BattleAttributeId)target,
                        (BattleAttributeId)source, 1, DerivedDefinition(target, source), "catalog"));
                }
            }

            return BattleAttributeCatalog.Create(potential);
        }

        /// <summary>随机基础值遵守默认属性下限，保持差分关注表达式本身。</summary>
        private static BattleAttributeValues CreateBasis(System.Random random)
        {
            return new BattleAttributeValues(
                random.Next(1, int.MaxValue), random.Next(int.MaxValue), random.Next(int.MaxValue),
                random.Next(int.MaxValue), random.Next(int.MaxValue), random.Next(int.MaxValue),
                random.Next(1, int.MaxValue), 5.5, 2.25, random.Next(10001), random.Next(10000, int.MaxValue));
        }

        /// <summary>生成全部运算、极值、负系数和多来源贡献。</summary>
        private static List<BattleAttributeModifier> CreateModifiers(System.Random random, int count)
        {
            var modifiers = new List<BattleAttributeModifier>();
            for (var index = 0; index < count; index++)
            {
                var target = random.Next(9);
                var sourceKey = "source/" + random.Next(8);
                var operation = (BattleModifierOperation)random.Next(4);
                if (target > 0 && random.Next(5) == 0)
                {
                    var source = random.Next(target);
                    modifiers.Add(BattleAttributeModifier.DerivedFlat((BattleAttributeId)target,
                        (BattleAttributeId)source, RandomSignedValue(random), DerivedDefinition(target, source),
                        sourceKey, index));
                }
                else
                {
                    var value = operation == BattleModifierOperation.MultiplyBp
                        ? RandomMultiplier(random)
                        : RandomSignedValue(random);
                    modifiers.Add(Modifier(operation, value, "definition/" + random.Next(16), sourceKey, index,
                        (BattleAttributeId)target, random.Next(-5, 6)));
                }
            }

            return modifiers;
        }

        /// <summary>提高 Int64／Int32 边界及相互抵消输入的采样密度。</summary>
        private static long RandomSignedValue(System.Random random)
        {
            switch (random.Next(8))
            {
                case 0:
                    return long.MinValue;
                case 1:
                    return long.MaxValue;
                case 2:
                    return int.MaxValue;
                case 3:
                    return int.MinValue;
                default:
                    return random.NextInt64(-1000000, 1000001);
            }
        }

        /// <summary>独立倍率保持非负，包含零、恒等和非常大的精确分子。</summary>
        private static long RandomMultiplier(System.Random random)
        {
            switch (random.Next(8))
            {
                case 0:
                    return 0;
                case 1:
                    return long.MaxValue;
                case 2:
                    return 1;
                case 3:
                    return 10000;
                default:
                    return random.Next(1, 30001);
            }
        }

        /// <summary>活动贡献与准备目录采用相同的稳定边定义身份。</summary>
        private static string DerivedDefinition(int target, int source)
        {
            return "derived/" + target + "/" + source;
        }

        /// <summary>比较伤害值和异常类型；失败时保存最少仍能复现差异的倍率列表。</summary>
        private static void CompareScaling(System.Random random, int caseIndex, string directory)
        {
            var multipliers = new int[random.Next(9)];
            for (var index = 0; index < multipliers.Length; index++)
            {
                multipliers[index] = random.Next(10) == 0 ? int.MaxValue : random.Next(-1, 30001);
            }

            var basis = caseIndex % 503 == 0 ? -1 : random.Next(int.MaxValue);
            var expected = Observe(() => BigIntegerOracle.ScaleBasisPoints(basis, multipliers));
            var actual = Observe(() => BattleAttributeMath.ScaleBasisPoints(basis, multipliers));
            if (expected != actual)
            {
                var reduced = new List<int>(multipliers);
                for (var index = reduced.Count - 1; index >= 0; index--)
                {
                    var candidate = new List<int>(reduced);
                    candidate.RemoveAt(index);
                    if (Observe(() => BigIntegerOracle.ScaleBasisPoints(basis, candidate))
                        != Observe(() => BattleAttributeMath.ScaleBasisPoints(basis, candidate)))
                    {
                        reduced = candidate;
                    }
                }

                SaveFailure(directory, new
                {
                    Stage = "ScaleBasisPoints", Seed = DifferentialSeed, CaseIndex = caseIndex,
                    Basis = basis, Multipliers = multipliers, ReducedMultipliers = reduced, Expected = expected, Actual = actual
                });
            }

            NumericAssert.Equal(expected, actual, "N01 scale value/rejection " + caseIndex);
        }

        /// <summary>独立比较负数 Floor 与最终 checked int，保存失败时的完整标量输入。</summary>
        private static void CompareSignedRational(System.Random random, int caseIndex, string directory)
        {
            var numerator = RandomSignedValue(random);
            var denominator = random.NextInt64(1, long.MaxValue);
            var adjustment = RandomSignedValue(random);
            var expectedNumerator = new BigInteger(numerator) + new BigInteger(adjustment) * denominator;
            var expected = BigIntegerOracle.Floor(expectedNumerator, denominator);
            var result = BattleExactRational.Ratio(numerator, denominator).Add(BattleExactRational.Integer(adjustment));
            var expectedResult = Observe(() => checked((int)expected));
            var actual = Observe(() => result.FloorToInt32Checked());
            if (expectedResult != actual)
            {
                SaveFailure(directory, new
                {
                    Stage = "SignedRational", Seed = DifferentialSeed, CaseIndex = caseIndex,
                    Numerator = numerator, Denominator = denominator, Adjustment = adjustment,
                    Expected = expectedResult, Actual = actual
                });
            }

            NumericAssert.Equal(expectedResult, actual, "N01 signed floor/rejection " + caseIndex);
        }

        /// <summary>以输出值或精确异常类型比较合法和拒绝路径。</summary>
        private static string Observe(Func<int> calculation)
        {
            try
            {
                return "value:" + calculation().ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception exception)
            {
                return "exception:" + exception.GetType().FullName;
            }
        }

        /// <summary>差分失败时缩减活动贡献并保存输入，重跑支持按同种子定位原始 case。</summary>
        private static void WriteFailure(
            string directory,
            int caseIndex,
            BattleAttributeValues basis,
            List<BattleAttributeModifier> modifiers,
            BattleAttributeEvaluator evaluator)
        {
            var reduced = new List<BattleAttributeModifier>(modifiers);
            for (var index = reduced.Count - 1; index >= 0; index--)
            {
                var candidate = new List<BattleAttributeModifier>(reduced);
                candidate.RemoveAt(index);
                if (SnapshotSignature(BigIntegerOracle.Evaluate(basis, candidate))
                    != SnapshotSignature(evaluator.Evaluate(basis, candidate)))
                {
                    reduced = candidate;
                }
            }

            SaveFailure(directory, new
            {
                Stage = "Attributes",
                Seed = DifferentialSeed,
                CaseIndex = caseIndex,
                Basis = basis,
                Modifiers = modifiers,
                ReducedModifiers = reduced
            });
        }

        /// <summary>全部属性的稳定签名，用于缩减差分失败而不遗漏非攻击属性。</summary>
        private static string SnapshotSignature(BattleAttributeValues values)
        {
            var integers = new int[9];
            for (var index = 0; index < integers.Length; index++)
            {
                integers[index] = values[(BattleAttributeId)index];
            }

            return string.Join(",", integers) + "/" + values.MovementBudget.ToString("R", CultureInfo.InvariantCulture)
                + "/" + values.AttackRange.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>将失败阶段、种子、输入及缩减结果保存为可独立重建的证据。</summary>
        private static void SaveFailure(string directory, object reproduction)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true
            };
            File.WriteAllText(Path.Combine(directory, "n01-failure.json"), JsonSerializer.Serialize(reproduction, options));
        }
    }
}
