using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ATFramework.Battle;

namespace ATFramework.Tests.BattleNumerics
{
    /// <summary>
    /// N02 原型微测量，保留每个正式样本；与独立全 BigInteger 求值器比较相同输入和输出。
    /// Oracle 采用递归与未约分总表达式，测得的是两种完整实现，不能把差异全部归因于数值表示。
    /// </summary>
    internal static class NumericsBenchmarks
    {
        internal const int WarmupCount = 1000;
        internal const int SampleCount = 10000;
        internal const int RoundCount = 3;
        /// <summary>计时外消费结果的指纹，不参与被测计算。</summary>
        private static int observedChecksum;

        /// <summary>测量全部贡献规模、连乘及依赖重算；目录构造和输入构造在计时外。</summary>
        internal static void Run(string artifactDirectory, string coreMode)
        {
            WriteEnvironment(artifactDirectory, coreMode);
            using var raw = CreateCsv(artifactDirectory, "n02-raw.csv",
                "workload,contributors,engine,round,sample,elapsed_ticks,elapsed_ns,allocated_bytes,checksum,"
                + "fallback_attributes,oracle_unreduced_bits_estimate,attributes_evaluated,basis_variant");
            using var summaries = CreateCsv(artifactDirectory, "n02-summary.csv",
                "workload,contributors,engine,round,samples,warmup,p50_ns,p95_ns,p99_ns,max_ns,mean_ns,"
                + "bytes_per_op,total_allocated_bytes,gc0,gc1,gc2,fallback_attributes_per_op,oracle_unreduced_bits_estimate");
            using var precision = CreateCsv(artifactDirectory, "n02-precision.csv",
                "workload,contributors,basis_variant,equal,max_hp,max_ep,attack,magic_attack,defense,magic_defense,"
                + "speed,crit_rate,crit_multiplier,movement_metres,range_metres,fallback_attributes,"
                + "oracle_unreduced_bits_estimate");
            foreach (var contributorCount in new[] { 1, 8, 32, 128 })
            {
                foreach (var workload in new[] { "mixed", "multiply", "dependency" })
                {
                    var input = new BenchmarkInput(workload, contributorCount);
                    WritePrecision(precision, input);
                    for (var round = 1; round <= RoundCount; round++)
                    {
                        if (round % 2 == 1)
                        {
                            Measure(input, "checked64-fallback", round, raw, summaries);
                            Measure(input, "all-bigint-oracle", round, raw, summaries);
                        }
                        else
                        {
                            Measure(input, "all-bigint-oracle", round, raw, summaries);
                            Measure(input, "checked64-fallback", round, raw, summaries);
                        }
                    }

                    Console.WriteLine("N02 measured " + workload + " contributors=" + contributorCount);
                }
            }

            Console.WriteLine("PASS N02 prototype: 720000 retained samples; checksum=" + observedChecksum);
        }

        /// <summary>单组预热和正式采样；CSV 写入在计时外，慢样本和发生 GC 的样本全部保留。</summary>
        private static void Measure(
            BenchmarkInput input,
            string engine,
            int round,
            StreamWriter raw,
            StreamWriter summaries)
        {
            Func<int, BattleAttributeValues> calculation = engine == "checked64-fallback"
                ? index => input.Evaluator.Evaluate(input.Bases[index], input.Modifiers)
                : index => BigIntegerOracle.Evaluate(input.Bases[index], input.Modifiers);
            for (var sample = 0; sample < WarmupCount; sample++)
            {
                observedChecksum ^= Checksum(calculation(sample % input.Bases.Length));
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var elapsedTicks = new long[SampleCount];
            var allocations = new long[SampleCount];
            var checksums = new int[SampleCount];
            var generation0 = GC.CollectionCount(0);
            var generation1 = GC.CollectionCount(1);
            var generation2 = GC.CollectionCount(2);
            for (var sample = 0; sample < SampleCount; sample++)
            {
                var variant = sample % input.Bases.Length;
                var allocationStart = GC.GetAllocatedBytesForCurrentThread();
                var timeStart = Stopwatch.GetTimestamp();
                var result = calculation(variant);
                elapsedTicks[sample] = Stopwatch.GetTimestamp() - timeStart;
                allocations[sample] = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
                checksums[sample] = Checksum(result);
                observedChecksum ^= checksums[sample];
            }

            var gc0 = GC.CollectionCount(0) - generation0;
            var gc1 = GC.CollectionCount(1) - generation1;
            var gc2 = GC.CollectionCount(2) - generation2;
            var nanosPerTick = 1000000000D / Stopwatch.Frequency;
            for (var sample = 0; sample < SampleCount; sample++)
            {
                var variant = sample % input.Bases.Length;
                raw.WriteLine(string.Join(",", input.Workload, input.Modifiers.Length, engine, round, sample,
                    elapsedTicks[sample], Format(elapsedTicks[sample] * nanosPerTick), allocations[sample],
                    checksums[sample], input.Fallbacks[variant], input.BitEstimates[variant], 9, variant));
            }

            var sorted = (long[])elapsedTicks.Clone();
            Array.Sort(sorted);
            summaries.WriteLine(string.Join(",", input.Workload, input.Modifiers.Length, engine, round,
                SampleCount, WarmupCount, Format(Percentile(sorted, 0.50) * nanosPerTick),
                Format(Percentile(sorted, 0.95) * nanosPerTick), Format(Percentile(sorted, 0.99) * nanosPerTick),
                Format(sorted[sorted.Length - 1] * nanosPerTick), Format(elapsedTicks.Average() * nanosPerTick),
                Format(allocations.Average()), allocations.Sum(), gc0, gc1, gc2,
                Format(input.Fallbacks.Average()), input.BitEstimates.Max()));
            raw.Flush();
            summaries.Flush();
        }

        /// <summary>在正式计时前逐项比较全部属性，记录精度和生产回退数量。</summary>
        private static void WritePrecision(StreamWriter writer, BenchmarkInput input)
        {
            for (var variant = 0; variant < input.Bases.Length; variant++)
            {
                var expected = BigIntegerOracle.Evaluate(input.Bases[variant], input.Modifiers);
                var detail = input.Evaluator.EvaluateDetailed(input.Bases[variant], input.Modifiers);
                AttributeScenarios.CompareValues(expected, detail.Values, "N02 exact precision");
                input.Fallbacks[variant] = detail.BigIntegerAttributeCount;
                input.BitEstimates[variant] = BigIntegerOracle.EstimateIntermediateBits(
                    input.Bases[variant], input.Modifiers);
                var actual = detail.Values;
                writer.WriteLine(string.Join(",", input.Workload, input.Modifiers.Length, variant, "true",
                    actual.MaxHp, actual.MaxEp, actual.Attack, actual.MagicAttack, actual.Defense, actual.MagicDefense,
                    actual.Speed, actual.CritRate, actual.CritMultiplier, Format(actual.MovementBudget),
                    Format(actual.AttackRange), detail.BigIntegerAttributeCount, input.BitEstimates[variant]));
            }

            writer.Flush();
        }

        /// <summary>记录同轮机器、运行时、计时器和实际源文件摘要，以便复现本次数据。</summary>
        private static void WriteEnvironment(string artifactDirectory, string coreMode)
        {
            var testDirectory = Directory.GetParent(artifactDirectory).Parent.FullName;
            var projectRoot = Path.GetFullPath(Path.Combine(testDirectory, "../../.."));
            var sourceDirectories = new[]
            {
                Path.Combine(projectRoot, "Assets/unPack/Script/Battle/Attributes"),
                Path.Combine(projectRoot, "Assets/unPack/Script/Battle/Random"),
                testDirectory
            };
            var digests = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var directory in sourceDirectories)
            {
                foreach (var path in Directory.EnumerateFiles(directory, "*.cs", SearchOption.TopDirectoryOnly))
                {
                    digests.Add(Path.GetRelativePath(projectRoot, path),
                        Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant());
                }
            }

            var environment = new
            {
                CapturedAtUtc = DateTimeOffset.UtcNow,
                Framework = RuntimeInformation.FrameworkDescription,
                OperatingSystem = RuntimeInformation.OSDescription,
                Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                LogicalProcessors = Environment.ProcessorCount,
                ServerGC = System.Runtime.GCSettings.IsServerGC,
                TimerFrequency = Stopwatch.Frequency,
                WarmupCount,
                SampleCount,
                RoundCount,
                DifferentialSeed = AttributeScenarios.DifferentialSeed,
                CoreMode = coreMode,
                BaselineCoreRevision = coreMode == "Frozen" ? "cad014f29aa9d52e4813d8f69b34a0a4d1cc46d9" : null,
                Comparison = "Pure full-snapshot evaluators; oracle uses recursive dependencies and unreduced BigInteger math",
                BitCount = "Oracle unreduced-size estimate, not measured production intermediate bit count",
                Coverage = "N01 and N02 prototype; Current mode compiles live Battle/**/*.cs. L0/L1, Unity and Player are separate",
                Sources = digests
            };
            var options = new JsonSerializerOptions
            {
                WriteIndented = true
            };
            File.WriteAllText(Path.Combine(artifactDirectory, "environment.json"),
                JsonSerializer.Serialize(environment, options));
        }

        /// <summary>创建 UTF8 CSV，所有小数显式使用不受本机语言影响的格式。</summary>
        private static StreamWriter CreateCsv(string directory, string name, string header)
        {
            var writer = new StreamWriter(Path.Combine(directory, name), false, new UTF8Encoding(false));
            writer.WriteLine(header);
            return writer;
        }

        /// <summary>按最近秩统计 P50／P95／P99，不丢弃慢样本。</summary>
        private static long Percentile(long[] sorted, double percentile)
        {
            return sorted[(int)Math.Ceiling(sorted.Length * percentile) - 1];
        }

        /// <summary>只读结果指纹在计时外消费，避免静默丢弃测量返回值。</summary>
        private static int Checksum(BattleAttributeValues values)
        {
            return values.MaxHp ^ values.Attack ^ values.Defense ^ values.Speed ^ values.CritMultiplier;
        }

        /// <summary>保留可重读的数值精度，CSV 不受区域小数分隔符影响。</summary>
        private static string Format(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        /// <summary>预先冻结的输入，64 个基础变体模拟修订后依赖重算。</summary>
        private sealed class BenchmarkInput
        {
            internal string Workload { get; }
            internal BattleAttributeModifier[] Modifiers { get; }
            internal BattleAttributeValues[] Bases { get; } = new BattleAttributeValues[64];
            internal int[] Fallbacks { get; } = new int[64];
            internal long[] BitEstimates { get; } = new long[64];
            internal BattleAttributeEvaluator Evaluator { get; }

            /// <summary>生成确定性贡献，依赖图仅在准备时构造，测量全部九个整数属性。</summary>
            internal BenchmarkInput(string workload, int count)
            {
                Workload = workload;
                Modifiers = new BattleAttributeModifier[count];
                var targets = new[]
                {
                    BattleAttributeId.Attack, BattleAttributeId.Defense,
                    BattleAttributeId.Speed, BattleAttributeId.MagicAttack
                };
                var sources = new[]
                {
                    BattleAttributeId.MaxHp, BattleAttributeId.Attack,
                    BattleAttributeId.Defense, BattleAttributeId.Speed
                };
                for (var index = 0; index < count; index++)
                {
                    var identity = "bench/" + index.ToString("D3", CultureInfo.InvariantCulture);
                    if (workload == "dependency")
                    {
                        Modifiers[index] = BattleAttributeModifier.DerivedFlat(
                            targets[index % 4], sources[index % 4], 127, identity, "same-source", index);
                    }
                    else
                    {
                        var operation = workload == "multiply" ? BattleModifierOperation.MultiplyBp
                            : (BattleModifierOperation)(index % 3);
                        int value;
                        if (operation == BattleModifierOperation.Flat)
                        {
                            value = index % 7 - 3;
                        }
                        else if (operation == BattleModifierOperation.AddRateBp)
                        {
                            value = index % 2 == 0 ? 173 : -107;
                        }
                        else
                        {
                            value = index % 2 == 0 ? 10003 : 9997;
                        }
                        Modifiers[index] = AttributeScenarios.Modifier(operation, value, identity, "same-source", index);
                    }
                }

                for (var variant = 0; variant < Bases.Length; variant++)
                {
                    Bases[variant] = new BattleAttributeValues(
                        10000 + variant, 40, 1000 + variant, 500, 100, 200, 100, 5.5, 2.25);
                }

                Evaluator = new BattleAttributeEvaluator(BattleAttributeCatalog.Create(Modifiers));
            }
        }
    }
}
