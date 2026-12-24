using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using ATFramework.Battle;
using TextFieldParser = Microsoft.VisualBasic.FileIO.TextFieldParser;
#if BATTLE_ALLOCATION_GENERATOR
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
#endif

/// <summary>
/// 仅用于共同候选的独立测量程序；直接编译当前 Battle 源码，保留全部预热、正式和失败样本。
/// 本程序不修改生产状态实现、数学实现或验收门槛。
/// </summary>
internal static class Program
{
    private const int Rounds = 3;
    private const int MicroWarmup = 1000;
    private const int MicroSamples = 10000;
    private const int AiWarmup = 100;
    private const int AiSamples = 1000;
    private const int RetentionWarmup = 1000;
    private const long BuffDurationAt = 1000000000000;
    private const ulong RunSeed = 20261110;
    private const string RefreshAbility = "perf.refresh";
    private const string ReplaceAbility = "perf.replace";
    private const string RemoveAbility = "perf.remove";
    private const string RestoreAbility = "perf.restore";
    private const string CleanupAbility = "perf.cleanup";
    /// <summary>CSV 数字固定使用句点和文化无关格式。</summary>
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    /// <summary>仅测试装配读取真实 Runtime 持有的 World，不创建替代实现。</summary>
    private static readonly FieldInfo RuntimeWorld = typeof(BattleRuntime).GetField(
        "_world", BindingFlags.Instance | BindingFlags.NonPublic);
    /// <summary>每次从真实 World 获取当前接纳数据，避免压力 Submit 后持有旧版本。</summary>
    private static readonly FieldInfo WorldData = typeof(BattleWorld).GetField(
        "_data", BindingFlags.Instance | BindingFlags.NonPublic);
    /// <summary>契约中的固定角色数及逐角色 Buff、层、修饰和绑定数。</summary>
    private static readonly Load[] Loads =
    {
        new Load("L0", 4, 0, 0, 0, 0),
        new Load("L1", 4, 8, 24, 32, 8),
        new Load("L2", 4, 16, 64, 96, 32),
        new Load("L3", 64, 32, 128, 128, 64)
    };
    /// <summary>当前实验已形成的门槛结论，全部写出后才决定退出码。</summary>
    private static readonly List<Gate> Gates = new List<Gate>();
    /// <summary>只保留标量汇总，不保留每轮候选或样本数组。</summary>
    private static readonly List<Summary> Summaries = new List<Summary>();
    /// <summary>环境记录写入器，由 Main 独占并释放。</summary>
    private static Csv environment;
    /// <summary>逐次延迟和工作量原始记录，包括失败与预热。</summary>
    private static Csv latency;
    /// <summary>逐轮汇总记录，不混合三轮分位数。</summary>
    private static Csv summaries;
    /// <summary>真实 fixture 数量与隔离审计记录。</summary>
    private static Csv workloads;
    /// <summary>完整 GC 后的保留字节和领域活动数量。</summary>
    private static Csv retention;
    /// <summary>刷新、替换、移除、恢复的逐根提交记录。</summary>
    private static Csv retentionWork;
    /// <summary>失败样本及异常原文，不删除慢样本或旧实验目录。</summary>
    private static Csv failures;
    /// <summary>形成门槛后立即落盘，长压力项中断不会丢失已完成的实验结论。</summary>
    private static Csv gateResults;
    /// <summary>编译时固定的 Core 输入摘要，和运行两端当前文件的摘要分别保存。</summary>
    private static string compiledCoreDigest;
    /// <summary>runner 和项目同样属于候选输入，数值诊断只连接完全相同的普通构建。</summary>
    private static string compiledProgramDigest;
    /// <summary>普通与诊断构建的项目输入摘要，防止编译选项之外的项目变化被拼接。</summary>
    private static string compiledProjectDigest;
    /// <summary>数值诊断可连接的一次已完成普通 L1 微测量；空值保持 N03 未闭合。</summary>
    private static string baselineDirectory = "";
    /// <summary>仅分组复跑使用的原规格负载选择；不接受角色数或贡献数覆盖。</summary>
    private static string selectedLoad = "all";
    /// <summary>只选择完整微测量项；固定预热、正式次数及轮数不对命令行开放。</summary>
    private static string selectedOperation = "all";
    /// <summary>仅选择原规格 AI16 或 AI64 整组；不允许覆盖采样次数或生产预算。</summary>
    private static string selectedAiCandidates = "all";
    /// <summary>由运行程序集向上查找的当前仓库根。</summary>
    private static string repository;
    /// <summary>当前实验唯一的新建 PERF 子目录。</summary>
    private static string output;
    /// <summary>消费少量标量结果，禁止通过忽略结果缩减生产工作。</summary>
    private static long consumer;

    /// <summary>运行指定实验组；默认规模固定，失败或缺少证明均返回非零退出码。</summary>
    private static int Main(string[] arguments)
    {
        repository = FindRepository();
        var project = Path.Combine(repository, "Tests/Standalone/Battle.Performance.Tests");
        var suite = "all";
        output = Path.Combine(project, "results", DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ", Invariant));
        for (var index = 0; index < arguments.Length; index++)
        {
            if (arguments[index] == "--suite" && index + 1 < arguments.Length)
            {
                suite = arguments[++index];
            }
            else if (arguments[index] == "--output" && index + 1 < arguments.Length)
            {
                output = Path.GetFullPath(arguments[++index]);
            }
            else if (arguments[index] == "--load" && index + 1 < arguments.Length)
            {
                selectedLoad = arguments[++index];
            }
            else if (arguments[index] == "--operation" && index + 1 < arguments.Length)
            {
                selectedOperation = arguments[++index];
            }
            else if (arguments[index] == "--ai-candidates" && index + 1 < arguments.Length)
            {
                selectedAiCandidates = arguments[++index];
            }
            else if (arguments[index] == "--baseline" && index + 1 < arguments.Length)
            {
                baselineDirectory = Path.GetFullPath(arguments[++index]);
            }
            else
            {
                Console.Error.WriteLine("参数: --suite all|fixtures|ai-fixtures|micro|ai|retention|diagnostics|allocations|numerics --output 新目录"
                    + "；micro 可选 --load L0|L1|L2|L3 和 --operation fork|recompute|snapshot|evaluate"
                    + "；ai／ai-fixtures 可选 --ai-candidates 16|64；numerics／allocations 可用 --baseline 连接同源普通结果");
                return 2;
            }
        }

        if (!new[] { "all", "fixtures", "ai-fixtures", "micro", "ai", "retention", "diagnostics", "allocations", "numerics" }
            .Contains(suite)
            || !new[] { "all", "L0", "L1", "L2", "L3" }.Contains(selectedLoad)
            || !new[] { "all", "fork", "recompute", "snapshot", "evaluate" }.Contains(selectedOperation)
            || !new[] { "all", "16", "64" }.Contains(selectedAiCandidates)
            || (selectedLoad != "all" && suite != "micro" && suite != "retention")
            || (selectedOperation != "all" && suite != "micro")
            || (selectedAiCandidates != "all" && suite != "ai" && suite != "ai-fixtures")
            || (suite == "retention" && selectedLoad != "all" && selectedLoad != "L2" && selectedLoad != "L3")
            || (baselineDirectory.Length > 0 && ((suite != "numerics" && suite != "allocations")
                || !Directory.Exists(baselineDirectory)
                || !baselineDirectory.StartsWith(project + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            || !Path.GetFullPath(output).StartsWith(project + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || Directory.Exists(output))
        {
            Console.Error.WriteLine("实验组必须有效，输出必须是 PERF 项目内尚不存在的目录。");
            return 2;
        }

        if ((IsNumericsBuild() && suite != "numerics" && suite != "fixtures")
            || (!IsNumericsBuild() && suite == "numerics")
            || (IsAllocationBuild() && suite != "allocations" && suite != "fixtures")
            || (!IsAllocationBuild() && suite == "allocations"))
        {
            Console.Error.WriteLine("诊断编译只允许各自的统计组或 fixtures；门槛测量只允许普通构建。");
            return 2;
        }

        Directory.CreateDirectory(output);
        using (environment = new Csv("environment.csv", "key", "value"))
        {
            using var latencyFile = latency = new Csv("latency.csv", "load", "operation", "round", "phase", "sample",
                "elapsed_ticks", "elapsed_ms", "allocated_bytes", "gc0", "gc1", "gc2", "success",
                "evaluate_calls", "movement_evaluations", "target_evaluations", "candidates", "fallback",
                "combat_facts", "diagnostic", "completed_effect_evaluations", "evaluation_count_exact",
                "planner_queries", "planner_elapsed_ms", "requested_points", "planning_bounded",
                "plan_submittable", "authority_unchanged");
            using var summaryFile = summaries = new Csv("summary.csv", "load", "operation", "round", "phase", "samples",
                "p50_ms", "p95_ms", "p99_ms", "worst_ms", "mean_allocated_bytes", "max_allocated_bytes",
                "total_allocated_bytes", "gc0", "gc1", "gc2", "process_cpu_ms", "failures", "fallbacks",
                "min_evaluations", "max_evaluations", "min_candidates", "max_candidates");
            using var workloadFile = workloads = new Csv("workloads.csv", "load", "actors", "buffs_per_actor",
                "layers_per_actor", "modifiers_per_actor", "bindings_per_actor", "permanent_modifiers_per_actor",
                "timeline_entries", "recompute_modifiers", "recompute_big_integer_attributes", "attack_facts",
                "attack_reactions", "full_candidate_recomputations", "full_candidate_numeric_fallbacks",
                "maximum_intermediate_bits", "authority_unchanged", "fork_isolated", "diagnostic");
            using var retentionFile = retention = new Csv("retention.csv", "load", "round", "stress_roots", "managed_bytes",
                "heap_bytes", "fragmented_bytes", "committed_bytes", "actors", "buffs", "layers", "modifiers",
                "bindings", "contributions", "cached_attributes", "timeline_total", "timeline_valid",
                "timeline_invalid", "statuses", "casts", "combat_facts", "retired_objects_alive",
                "cleanup_roots", "seed_applications", "refreshes", "replacements", "removals", "restores",
                "process_cpu_ms", "diagnostic");
            using var retentionWorkFile = retentionWork = new Csv("retention-work.csv", "load", "round", "phase", "root",
                "actor", "ability", "accepted", "reject_code", "timeline_entries", "action_id", "rng_contexts");
            using var failureFile = failures = new Csv("failures.csv", "load", "operation", "round", "phase", "sample", "detail");
            using var gateFile = gateResults = new Csv("gates.csv",
                "experiment", "load", "operation", "status", "observed", "limit");
            using var statusFile = new Csv("run-status.csv", "status", "utc", "suite", "exit_code", "diagnostic");
            statusFile.Row("started", DateTime.UtcNow.ToString("O", Invariant), suite, "",
                "Complete only when a completed row is present; retain partial samples on interruption.");
            statusFile.Flush();
            try
            {
                CaptureEnvironment(suite);
                foreach (var load in Loads)
                {
                    Guard(load.Name, "fixture", () => AuditFixture(load));
                }

                if (suite == "all" || suite == "micro")
                {
                    RunMicro();
                    if (selectedLoad == "all" || selectedLoad == "L1")
                    {
                        var normalFailure = Gates.Any(gate => gate.Experiment == "N04" && gate.Status == "FAIL");
                        AddGate("N03", "L1", "selected-hybrid-validation", normalFailure ? "FAIL" : "BLOCKED",
                            (normalFailure ? "普通构建已实测未过 N04；" : "普通构建统计已记录；")
                            + "完整重算、提升和中间位数须由同源 numerics 构建另行连接。",
                            "所选 hybrid 满足完整 L1 正常门槛；1.25x 仅在选择全 BigInteger 时适用");
                    }
                }

                if (suite == "all" || suite == "ai")
                {
                    RunAi();
                }

                if (suite == "ai-fixtures")
                {
                    RunAiFixtures();
                }

                if (suite == "all" || suite == "retention")
                {
                    RunRetention();
                }

                if (suite == "all" || suite == "diagnostics")
                {
                    RunDiagnostics();
                }

                if (suite == "numerics")
                {
                    Guard("L1", "numerics", RunNumerics);
                }

                if (suite == "allocations")
                {
                    Guard("L1", "allocations", RunAllocationDiagnostics);
                }

                CaptureSourceState("end");
                environment.Row("consumer", consumer);
            }
            catch (Exception exception)
            {
                failures.Row("runner", "unhandled", 0, "setup", 0, exception.ToString());
                AddGate("runner", "all", "completion", "BLOCKED", exception.ToString(), "complete");
            }

            var exitCode = 0;
            if (Gates.Any(gate => gate.Status == "BLOCKED"))
            {
                exitCode = 2;
            }
            else if (Gates.Any(gate => gate.Status == "FAIL"))
            {
                exitCode = 1;
            }

            statusFile.Row("completed", DateTime.UtcNow.ToString("O", Invariant), suite, exitCode,
                "Suite finished; FAIL/BLOCKED results remain non-passing.");
        }

        Console.WriteLine("CSV: " + output);
        if (Gates.Any(gate => gate.Status == "BLOCKED"))
        {
            return 2;
        }

        return Gates.Any(gate => gate.Status == "FAIL") ? 1 : 0;
    }

    /// <summary>使用 NUM 的编译期作用域统计真实完整候选，不输出可误认为生产性能的耗时或分配。</summary>
    private static void RunNumerics()
    {
#if BATTLE_NUMERICS_DIAGNOSTICS
        using var records = new Csv("numerics.csv", "load", "operation", "round", "phase", "sample",
            "core_sha256", "success", "evaluate_calls", "combat_facts", "attribute_evaluation_count",
            "evaluated_attribute_count", "exact_fallback_count", "big_integer_attribute_count",
            "maximum_numerator_bits", "maximum_denominator_bits", "maximum_intermediate_bits", "diagnostic");
        var fixture = new Fixture(Loads[1]);
        var authority = fixture.Fingerprint();
        environment.Row("numerics_fixture_sha256", Digest(Encoding.UTF8.GetBytes(authority)));
        environment.Flush();
        var complete = true;
        foreach (var operation in new[] { "evaluate", "evaluate-refresh" })
        {
            for (var round = 1; round <= Rounds; round++)
            {
                complete &= MeasureNumerics(fixture, records, operation, round, "warmup", MicroWarmup);
                complete &= MeasureNumerics(fixture, records, operation, round, "formal", MicroSamples);
            }
        }

        Require(authority == fixture.Fingerprint(), "数值诊断改变了权威世界、RNG 或序号");
        AddGate("diagnostics", "L1", "numerics-complete-candidates", complete ? "PASS" : "FAIL",
            "attack and refresh; each 3 rounds of 1000 warmup + 10000 formal; runtime Evaluate; NUM statistics",
            "完整 L1；攻击 1 伤害＋8 反应；真实刷新覆盖缓存失效；不使用诊断构建耗时／分配");
        if (!complete)
        {
            AddGate("N03", "L1", "selected-hybrid-validation", "FAIL",
                "完整候选诊断存在失败；保留 numerics.csv 和 failures.csv", "完整正常 L1 候选全部完成");
        }
        else if (baselineDirectory.Length == 0)
        {
            AddGate("N03", "L1", "selected-hybrid-validation", "BLOCKED",
                "hybrid 的完整重算、提升和中间位数已记录；缺同源普通 L1 三轮 CPU／分配结果",
                "--baseline 同源普通 micro 结果；全 BigInteger 未选，不要求双模式或 1.25x 比较");
        }
        else
        {
            Guard("L1", "numerics-baseline", BindNumericsBaseline);
        }
#else
        throw new InvalidOperationException("数值统计需要 NumericsDiagnostics=true 编译");
#endif
    }

#if BATTLE_NUMERICS_DIAGNOSTICS
    /// <summary>每个 scope 只覆盖一次真实 Evaluate；CSV、fixture 和预热准备均在统计区间外。</summary>
    private static bool MeasureNumerics(Fixture fixture, Csv records, string operation, int round, string phase, int count)
    {
        var complete = true;
        for (var index = 0; index < count; index++)
        {
            fixture.Counter.Reset();
            var work = new WorkResult();
            BattleNumericsDiagnostics.Statistics statistics;
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                try
                {
                    work = fixture.Execute(operation, 0);
                }
                catch (Exception exception)
                {
                    work.Diagnostic = exception.ToString();
                }

                statistics = scope.Snapshot;
            }

            var success = work.Success && (operation == "evaluate"
                ? fixture.Counter.Targets == 1 && work.Facts == 1 + fixture.Load.Bindings
                : statistics.AttributeEvaluationCount > 0 && statistics.EvaluatedAttributeCount >= 11);
            complete &= success;
            records.Row("L1", operation, round, phase, index + 1, compiledCoreDigest, success,
                1, work.Facts, statistics.AttributeEvaluationCount, statistics.EvaluatedAttributeCount,
                statistics.ExactFallbackCount, statistics.BigIntegerAttributeCount,
                statistics.MaximumNumeratorBits, statistics.MaximumDenominatorBits,
                statistics.MaximumIntermediateBits, work.Diagnostic);
            if (!success)
            {
                failures.Row("L1", "numerics", round, phase, index + 1,
                    "facts=" + work.Facts + ";target_effects=" + fixture.Counter.Targets + ";" + work.Diagnostic);
            }

            consumer ^= statistics.AttributeEvaluationCount + statistics.MaximumIntermediateBits;
            if ((index + 1) % 1000 == 0)
            {
                records.Flush();
                failures.Flush();
            }
        }

        records.Flush();
        failures.Flush();
        Console.WriteLine("L1 numerics " + operation + " round " + round + " " + phase + " " + count
            + "; complete=" + complete);
        return complete;
    }

#endif

    /// <summary>只连接同 Core、runner、csproj、环境的已完成普通样本，重算原门槛而不信任请求规模。</summary>
    private static void BindNumericsBaseline()
    {
        var inputs = ReadCsvRecords(Path.Combine(baselineDirectory, "candidate-inputs.csv"))
            .ToDictionary(record => record["kind"], record => record["sha256"], StringComparer.Ordinal);
        Require(inputs["core_sources"] == compiledCoreDigest && inputs["Program.cs"] == compiledProgramDigest
            && inputs["Battle.Performance.Tests.csproj"] == compiledProjectDigest,
            "普通／诊断构建输入不同；不能拼接不同候选的 N03 证据");
        var baselineEnvironment = ReadCsvRecords(Path.Combine(baselineDirectory, "environment.csv"))
            .ToDictionary(record => record["key"], record => record["value"], StringComparer.Ordinal);
        var currentEnvironment = ReadCsvRecords(Path.Combine(output, "environment.csv"))
            .ToDictionary(record => record["key"], record => record["value"], StringComparer.Ordinal);
        Require(baselineEnvironment["numerics_diagnostics"] == "False"
            && baselineEnvironment["build_configuration"] == "Release", "CPU／分配基线必须为普通 Release 构建");
        foreach (var key in new[] { "cpu_memory", "framework", "process_architecture", "gc_server", "gc_latency" })
        {
            Require(baselineEnvironment[key] == currentEnvironment[key], "普通／诊断环境不同: " + key);
        }

        Require(baselineEnvironment["start_core_matches_compiled"] == "True"
            && baselineEnvironment["end_core_matches_compiled"] == "True", "普通基线运行两端源码存在漂移");
        var statuses = ReadCsvRecords(Path.Combine(baselineDirectory, "run-status.csv"));
        var completed = statuses.Where(record => record["status"] == "completed"
            && (record["suite"] == "micro" || record["suite"] == "all")).ToArray();
        Require(completed.Length == 1, "普通基线须有唯一完整完成标记");
        var baselineSuite = completed[0]["suite"];
        var measurements = ReadCsvRecords(Path.Combine(baselineDirectory, "summary.csv"));
        var passed = true;
        foreach (var operation in new[] { "fork", "evaluate" })
        {
            foreach (var phase in new[] { "warmup", "formal" })
            {
                var selected = SelectBaselineSamples(measurements, baselineSuite, operation, phase);
                foreach (var row in selected)
                {
                    Require(int.Parse(row["samples"], Invariant) == (phase == "formal" ? MicroSamples : MicroWarmup),
                        "普通基线采样规模不符");
                    passed &= int.Parse(row["failures"], Invariant) == 0
                        && int.Parse(row["fallbacks"], Invariant) == 0;
                    if (phase == "formal")
                    {
                        var fork = operation == "fork";
                        passed &= double.Parse(row["p95_ms"], Invariant) <= (fork ? 0.5 : 2)
                            && double.Parse(row["p99_ms"], Invariant) <= (fork ? 1 : 4)
                            && long.Parse(row["max_allocated_bytes"], Invariant) <= (fork ? 128 * 1024 : 512 * 1024);
                    }
                }
            }
        }

        using var binding = new Csv("baseline-binding.csv", "baseline_directory", "file", "sha256");
        foreach (var file in new[] { "candidate-inputs.csv", "compiled-core-sources.csv", "environment.csv",
            "summary.csv", "latency.csv", "gates.csv", "run-status.csv" })
        {
            binding.Row(baselineDirectory, file, Digest(File.ReadAllBytes(Path.Combine(baselineDirectory, file))));
        }

        AddGate("N03", "L1", "selected-hybrid-validation", passed ? "PASS" : "FAIL",
            "同源普通 L1 三轮全部样本原门槛＋每场景33000次 NUM 完整候选统计；baseline=" + baselineDirectory,
            "hybrid；Fork 0.5/1ms 128KiB；Evaluate 2/4ms 512KiB；全 BigInteger 未选，1.25x 不适用");
    }

    /// <summary>all 含 micro 与分拆诊断两组 Evaluate；按完成的 suite 校验每轮组数，并保留全部样本逐行验门槛。</summary>
    private static Dictionary<string, string>[] SelectBaselineSamples(List<Dictionary<string, string>> measurements,
        string baselineSuite, string operation, string phase)
    {
        Require(baselineSuite == "micro" || baselineSuite == "all", "普通基线 suite 不支持");
        var expectedGroupsPerRound = baselineSuite == "all" && operation == "evaluate" ? 2 : 1;
        var selected = measurements.Where(record => record["load"] == "L1"
            && record["operation"] == operation && record["phase"] == phase).ToArray();
        var expectedRounds = Enumerable.Range(1, Rounds).SelectMany(round =>
            Enumerable.Repeat(round.ToString(Invariant), expectedGroupsPerRound));
        Require(selected.Length == Rounds * expectedGroupsPerRound && selected.Select(record => record["round"])
            .OrderBy(value => value, StringComparer.Ordinal).SequenceEqual(expectedRounds),
            "普通基线 L1 " + operation + "/" + phase + " 分组不完整；suite=" + baselineSuite
            + ";每轮应有" + expectedGroupsPerRound + "组；实际行数=" + selected.Length);
        return selected;
    }

    /// <summary>读取本入口的带引号 CSV，使用框架解析器保留环境字段中的逗号、引号和换行。</summary>
    private static List<Dictionary<string, string>> ReadCsvRecords(string path)
    {
        using var parser = new TextFieldParser(path, Encoding.UTF8);
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        parser.TrimWhiteSpace = false;
        var header = parser.ReadFields();
        Require(header != null && header.Distinct(StringComparer.Ordinal).Count() == header.Length,
            "CSV 缺表头或存在重复字段: " + path);
        var records = new List<Dictionary<string, string>>();
        while (!parser.EndOfData)
        {
            var values = parser.ReadFields();
            Require(values != null && values.Length == header.Length, "CSV 列数不符: " + path);
            var row = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 0; index < header.Length; index++)
            {
                row.Add(header[index], values[index]);
            }

            records.Add(row);
        }

        return records;
    }

    /// <summary>在同一 L1 输入上分拆生产快照路径，辅助定位分配；诊断不替代完整候选门槛。</summary>
    private static void RunDiagnostics()
    {
        foreach (var operation in new[] { "read-context", "actor-view", "try-actor", "actor-component-view",
            "buff-snapshot", "actors-views", "actors-foreach", "timeline-validity", "snapshot-context",
            "snapshot", "reaction-capture", "evaluate" })
        {
            Guard("L1", operation, () =>
            {
                var fixture = new Fixture(Loads[1]);
                var authority = fixture.Fingerprint();
                for (var round = 1; round <= Rounds; round++)
                {
                    Console.WriteLine("L1 " + operation + " round " + round);
                    Measure(fixture, operation, round, "warmup", MicroWarmup, 0);
                    Measure(fixture, operation, round, "formal", MicroSamples, 0);
                }

                Require(authority == fixture.Fingerprint(), "分拆诊断改变权威状态");
            });
        }
    }

    /// <summary>仅在独立诊断编译中逐个执行完整 L1 候选，保存无堆分配计数器的调用边归因。</summary>
    private static void RunAllocationDiagnostics()
    {
#if BATTLE_ALLOCATION_DIAGNOSTICS
        using var manifest = Assembly.GetExecutingAssembly().GetManifestResourceStream("Performance.AllocationMethods.csv");
        using var reader = new StreamReader(manifest);
        File.WriteAllText(Path.Combine(output, "allocation-method-map.csv"), reader.ReadToEnd(), new UTF8Encoding(false));
        var methods = ReadCsvRecords(Path.Combine(output, "allocation-method-map.csv"));
        PerformanceAllocationTrace.Initialize(methods.Count + 1);
        var fixture = new Fixture(Loads[1]);
        var authority = fixture.Fingerprint();
        using var samples = new Csv("allocation-samples.csv", "load", "round", "phase", "sample",
            "allocated_bytes", "attributed_exclusive_bytes", "scope_calls", "success", "combat_facts",
            "completed_attack_effects", "diagnostic");
        using var methodResults = new Csv("allocation-methods.csv", "load", "round", "phase", "samples",
            "method_id", "calls", "calls_per_candidate", "inclusive_bytes", "inclusive_bytes_per_candidate",
            "exclusive_bytes", "exclusive_bytes_per_candidate", "max_inclusive_bytes_per_call");
        using var edges = new Csv("allocation-edges.csv", "load", "round", "phase", "samples",
            "caller_id", "callee_id", "calls", "calls_per_candidate", "inclusive_bytes",
            "inclusive_bytes_per_candidate", "exclusive_bytes", "exclusive_bytes_per_candidate",
            "max_inclusive_bytes_per_call");
        using var checks = new Csv("allocation-parity.csv", "round", "normal_max_bytes", "diagnostic_max_bytes",
            "normal_total_bytes", "diagnostic_total_bytes", "maximum_equal", "totals_equal", "core_sha256");
        var baseline = new List<Dictionary<string, string>>();
        if (baselineDirectory.Length > 0)
        {
            var identities = ReadCsvRecords(Path.Combine(baselineDirectory, "candidate-inputs.csv"));
            var baselineEnvironment = ReadCsvRecords(Path.Combine(baselineDirectory, "environment.csv"));
            Require(identities.Single(row => row["kind"] == "core_sources")["sha256"] == compiledCoreDigest,
                "分配基线 Core 不同");
            Require(identities.Single(row => row["kind"] == "Program.cs")["sha256"] == compiledProgramDigest,
                "分配基线 Program 不同");
            Require(identities.Single(row => row["kind"] == "Battle.Performance.Tests.csproj")["sha256"] == compiledProjectDigest,
                "分配基线 csproj 不同");
            Require(baselineEnvironment.Single(row => row["key"] == "suite")["value"] == "diagnostics"
                && baselineEnvironment.Single(row => row["key"] == "allocation_diagnostics")["value"] == "False"
                && baselineEnvironment.Single(row => row["key"] == "start_core_matches_compiled")["value"] == "True"
                && baselineEnvironment.Single(row => row["key"] == "end_core_matches_compiled")["value"] == "True",
                "分配基线必须是源码两端匹配的普通 diagnostics");
            Require(ReadCsvRecords(Path.Combine(baselineDirectory, "run-status.csv"))
                .Any(row => row["status"] == "completed" && row["exit_code"] == "0"), "分配基线未完整成功结束");
            baseline = ReadCsvRecords(Path.Combine(baselineDirectory, "summary.csv"));
        }

        for (var round = 1; round <= Rounds; round++)
        {
            foreach (var phase in new[] { "warmup", "formal" })
            {
                var count = phase == "warmup" ? MicroWarmup : MicroSamples;
                var raw = new AllocationSample[count];
                PerformanceAllocationTrace.Reset();
                Console.WriteLine("L1 allocations round " + round + " " + phase + " " + count);
                for (var index = 0; index < count; index++)
                {
                    fixture.Counter.Reset();
                    var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                    PerformanceAllocationTrace.Begin();
                    var work = new WorkResult();
                    Exception failure = null;
                    try
                    {
                        work = fixture.Execute("evaluate", 0);
                    }
                    catch (Exception exception)
                    {
                        failure = exception;
                    }
                    finally
                    {
                        PerformanceAllocationTrace.End();
                    }

                    var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
                    raw[index] = new AllocationSample
                    {
                        Bytes = allocated,
                        AttributedBytes = PerformanceAllocationTrace.SampleExclusiveBytes,
                        Calls = PerformanceAllocationTrace.SampleCalls,
                        Success = work.Success,
                        Facts = work.Facts,
                        AttackEffects = fixture.Counter.Targets,
                        Diagnostic = failure == null ? work.Diagnostic : failure.ToString()
                    };
                }

                for (var index = 0; index < raw.Length; index++)
                {
                    var sample = raw[index];
                    samples.Row("L1", round, phase, index + 1, sample.Bytes, sample.AttributedBytes,
                        sample.Calls, sample.Success, sample.Facts, sample.AttackEffects, sample.Diagnostic);
                }

                samples.Flush();
                Require(raw.All(sample => sample.Success && sample.Facts == 9 && sample.AttackEffects == 1),
                    "分配诊断必须完成一次伤害与八次反应，不能以拒绝或少算候选替代");
                Require(raw.All(sample => sample.Bytes == sample.AttributedBytes),
                    "分配计数器未完全闭合，保留原始样本但不能将部分归因当全部");
                for (var method = 1; method < PerformanceAllocationTrace.Stride; method++)
                {
                    var counter = PerformanceAllocationTrace.Methods[method];
                    if (counter.Calls > 0)
                    {
                        methodResults.Row("L1", round, phase, count, method, counter.Calls,
                            (double)counter.Calls / count, counter.InclusiveBytes, (double)counter.InclusiveBytes / count,
                            counter.ExclusiveBytes, (double)counter.ExclusiveBytes / count, counter.MaximumBytes);
                    }
                }

                for (var edge = 0; edge < PerformanceAllocationTrace.Edges.Length; edge++)
                {
                    var counter = PerformanceAllocationTrace.Edges[edge];
                    if (counter.Calls > 0)
                    {
                        edges.Row("L1", round, phase, count, edge / PerformanceAllocationTrace.Stride,
                            edge % PerformanceAllocationTrace.Stride, counter.Calls, (double)counter.Calls / count,
                            counter.InclusiveBytes, (double)counter.InclusiveBytes / count, counter.ExclusiveBytes,
                            (double)counter.ExclusiveBytes / count, counter.MaximumBytes);
                    }
                }

                methodResults.Flush();
                edges.Flush();
                if (phase == "formal" && baseline.Count > 0)
                {
                    var normal = baseline.Single(row => row["load"] == "L1" && row["operation"] == "evaluate"
                        && row["round"] == round.ToString(Invariant) && row["phase"] == "formal");
                    Require(normal["samples"] == MicroSamples.ToString(Invariant) && normal["failures"] == "0",
                        "普通分配基线的完整 L1 样本不足或失败");
                    var maximumEqual = long.Parse(normal["max_allocated_bytes"], Invariant) == raw.Max(sample => sample.Bytes);
                    var totalsEqual = long.Parse(normal["total_allocated_bytes"], Invariant) == raw.Sum(sample => sample.Bytes);
                    checks.Row(round, normal["max_allocated_bytes"], raw.Max(sample => sample.Bytes),
                        normal["total_allocated_bytes"], raw.Sum(sample => sample.Bytes), maximumEqual, totalsEqual,
                        compiledCoreDigest);
                    checks.Flush();
                    AddGate("allocation-diagnostic", "L1", "ordinary-parity/round-" + round,
                        maximumEqual && totalsEqual ? "PASS" : "FAIL", "max_equal=" + maximumEqual + ";total_equal=" + totalsEqual,
                        "diagnostic byte counts agree with the same-source uninstrumented full candidate");
                }
            }
        }

        Require(authority == fixture.Fingerprint(), "分配诊断改变权威世界、RNG 或序号");
        AddGate("allocation-diagnostic", "L1", "full-work-and-byte-closure", "PASS",
            "1000+10000 x3;9 facts;1 attack;sum exclusive=whole Evaluate;authority unchanged",
            "diagnostic only; no N03-N06 acceptance or instrumented latency claims");
#else
        throw new InvalidOperationException("需要 AllocationDiagnostics=true 的独立编译");
#endif
    }

    /// <summary>按固定规模分别测实际 Fork、强制失效后的生产重算、完整快照及公开 Evaluate。</summary>
    private static void RunMicro()
    {
        foreach (var load in Loads.Where(item => selectedLoad == "all" || selectedLoad == item.Name))
        {
            foreach (var operation in new[] { "fork", "recompute", "snapshot", "evaluate" }
                .Where(item => selectedOperation == "all" || selectedOperation == item))
            {
                Guard(load.Name, operation, () =>
                {
                    var fixture = new Fixture(load);
                    var authority = fixture.Fingerprint();
                    for (var round = 1; round <= Rounds; round++)
                    {
                        Console.WriteLine(load.Name + " " + operation + " round " + round);
                        Measure(fixture, operation, round, "warmup", MicroWarmup, 0);
                        var summary = Measure(fixture, operation, round, "formal", MicroSamples, 0);
                        if (load.Name == "L1" && (operation == "fork" || operation == "evaluate"))
                        {
                            var isFork = operation == "fork";
                            var passed = summary.P95 <= (isFork ? 0.5 : 2)
                                && summary.P99 <= (isFork ? 1 : 4)
                                && summary.MaximumAllocation <= (isFork ? 128 * 1024 : 512 * 1024)
                                && summary.Failures == 0;
                            AddGate("N04", load.Name, operation + "/round-" + round, passed ? "PASS" : "FAIL",
                                summary.Describe(), isFork ? "P95<=0.5ms P99<=1ms max<=128KiB"
                                    : "P95<=2ms P99<=4ms max<=512KiB");
                        }
                    }

                    if (operation != "recompute")
                    {
                        Require(authority == fixture.Fingerprint(), "测量改变了权威世界、RNG 或序号");
                    }
                });
            }
        }
    }

    /// <summary>只审计整轮规划的实际工作量，单次结果不用于任何 N05 延迟或分配放行。</summary>
    private static void RunAiFixtures()
    {
        using var records = new Csv("ai-workloads.csv", "requested_points", "generated_candidates",
            "legal_movements", "valid_target_evaluations", "evaluate_calls", "evaluation_count_exact",
            "fallback", "observation_success", "planner_queries", "planner_elapsed_ms", "planning_bounded",
            "plan_submittable", "authority_unchanged", "core_sha256", "diagnostic");
        foreach (var candidates in new[] { 16, 64 }
            .Where(item => selectedAiCandidates == "all" || selectedAiCandidates == item.ToString(Invariant)))
        {
            Guard("L4", "ai-fixture-" + candidates, () =>
            {
                var fixture = new Fixture(Loads[1], candidates == 16);
                var authority = fixture.Fingerprint();
                fixture.Counter.Reset();
                var samples = new Sample[1];
                samples[0].Work = fixture.Execute("ai", candidates);
                AuditAiSamples(fixture, samples, candidates, authority);
                var work = samples[0].Work;
                records.Row(candidates, work.Candidates, fixture.Counter.Movements, fixture.Counter.Targets,
                    work.EvaluationCalls, work.EvaluationCountExact, work.Fallback, work.Success,
                    work.PlannerQueries, work.PlannerElapsedMilliseconds, work.PlanningBounded,
                    work.PlanSubmittable, work.AuthorityUnchanged, compiledCoreDigest, work.Diagnostic);
                records.Flush();
                Require(authority == fixture.Fingerprint(), "AI 工作量审计改变权威状态");
                AddGate("fixture", "L4", "ai-" + candidates + "-actual-work", work.Success ? "PASS" : "FAIL",
                    work.Diagnostic + "; generated=" + work.Candidates + "; legal=" + fixture.Counter.Movements
                    + "; valid_targets=" + fixture.Counter.Targets + "; Evaluate=" + work.EvaluationCalls
                    + "; exact=" + work.EvaluationCountExact + "; fallback=" + work.Fallback,
                    candidates == 16 ? "16 legal points; 32 valid targets; >=48 Evaluate; no fallback; not N05 timing"
                        : "request 64; default budgets; bounded and isolated; submittable; report actual counts");
            });
        }
    }

    /// <summary>调用实际 AI Plan，保留真实时钟、512 查询预算和默认 100ms 时间保护。</summary>
    private static void RunAi()
    {
        foreach (var candidates in new[] { 16, 64 }
            .Where(item => selectedAiCandidates == "all" || selectedAiCandidates == item.ToString(Invariant)))
        {
            Guard("L4", "ai-" + candidates, () =>
            {
                var fixture = new Fixture(Loads[1], candidates == 16);
                var authority = fixture.Fingerprint();
                for (var round = 1; round <= Rounds; round++)
                {
                    Console.WriteLine("L4 ai-" + candidates + " round " + round);
                    Measure(fixture, "ai", round, "warmup", AiWarmup, candidates);
                    var summary = Measure(fixture, "ai", round, "formal", AiSamples, candidates);
                    var workPassed = summary.Failures == 0 && summary.MaximumCandidates <= 64
                        && (candidates == 64 || (summary.Fallbacks == 0
                            && summary.MinimumEvaluations >= 48 && summary.MinimumCandidates >= 16));
                    var passed = workPassed && (candidates == 64
                        || (summary.P95 <= 50 && summary.P99 <= 100
                            && summary.MaximumAllocation <= 16 * 1024 * 1024));
                    AddGate("N05", "L4", "ai-" + candidates + "/round-" + round, passed ? "PASS" : "FAIL",
                        summary.Describe() + "; evaluations=" + summary.MinimumEvaluations + ".."
                        + summary.MaximumEvaluations + "; candidates=" + summary.MinimumCandidates + ".."
                        + summary.MaximumCandidates + "; fallback=" + summary.Fallbacks,
                        candidates == 16 ? "16 legal points, 32 valid targets, >=48 Evaluate; 50/100ms;16MiB;no fallback"
                            : "request 64; default budgets; bounded and isolated; submittable; report actual counts/fallback");
                }

                Require(authority == fixture.Fingerprint(), "AI 规划改变权威状态");
            });
        }
    }

    /// <summary>在计时区间外按选中意图去重，以同初态真实 Runtime 提交验证可用性，并检查规划权威隔离。</summary>
    private static void AuditAiSamples(Fixture fixture, Sample[] samples, int requestedPoints, string authority)
    {
        var unchanged = authority == fixture.Fingerprint();
        var submissions = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < samples.Length; index++)
        {
            var work = samples[index].Work;
            work.AuthorityUnchanged = unchanged;
            var diagnostic = "AI 计划缺少可提交意图";
            if (work.Plan?.Intent != null)
            {
                var key = System.Text.Json.JsonSerializer.Serialize(work.Plan.Intent);
                if (!submissions.TryGetValue(key, out diagnostic))
                {
                    try
                    {
                        var verifier = new Fixture(fixture.Load, requestedPoints == 16);
                        Require(authority == verifier.Fingerprint(), "AI 提交审计初态不一致");
                        var submitted = BattleAiPlanner.Submit(verifier.Runtime, work.Plan);
                        diagnostic = submitted.Accepted ? "" : "AI 提交审计拒绝: " + submitted.RejectCode;
                    }
                    catch (Exception exception)
                    {
                        diagnostic = "AI 提交审计异常: " + exception;
                    }

                    submissions.Add(key, diagnostic);
                }
            }

            work.PlanSubmittable = diagnostic.Length == 0;
            work.Success &= unchanged && work.PlanSubmittable;
            if (!work.PlanSubmittable)
            {
                work.Diagnostic += ";" + diagnostic;
            }

            if (!unchanged)
            {
                work.Diagnostic += ";AI 规划改变了权威状态";
            }

            samples[index].Work = work;
        }
    }

    /// <summary>计时区间只包含被测生产调用及轻量结果检查；CSV、汇总和完整 GC 均在区间外。</summary>
    private static Summary Measure(Fixture fixture, string operation, int round, string phase, int count, int candidates)
    {
        var samples = new Sample[count];
        var authority = operation == "ai" ? fixture.Fingerprint() : "";
        var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        for (var index = 0; index < count; index++)
        {
            fixture.Counter.Reset();
            var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            var gc0 = GC.CollectionCount(0);
            var gc1 = GC.CollectionCount(1);
            var gc2 = GC.CollectionCount(2);
            var started = Stopwatch.GetTimestamp();
            WorkResult work;
            try
            {
                work = fixture.Execute(operation, candidates);
            }
            catch (Exception exception)
            {
                work = new WorkResult
                {
                    Diagnostic = exception.GetType().Name + ": " + exception.Message,
                    EvaluationCalls = operation == "evaluate" ? 1 : 0,
                    EvaluationCountExact = operation != "ai"
                };
            }

            var elapsed = Stopwatch.GetTimestamp() - started;
            if (operation != "ai")
            {
                work.EvaluationCountExact = true;
            }

            samples[index] = new Sample
            {
                Ticks = elapsed,
                Allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore,
                Gc0 = GC.CollectionCount(0) - gc0,
                Gc1 = GC.CollectionCount(1) - gc1,
                Gc2 = GC.CollectionCount(2) - gc2,
                Work = work,
                Movements = fixture.Counter.Movements,
                Targets = fixture.Counter.Targets
            };
            consumer ^= work.Facts + work.Candidates + fixture.Counter.Targets;
            if (fixture.Load.Name == "L3" && (index + 1) % 1000 == 0)
            {
                Console.WriteLine(fixture.Load.Name + " " + operation + " round " + round + " " + phase
                    + " samples " + (index + 1) + "/" + count);
            }
        }

        var cpu = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds;
        if (operation == "ai")
        {
            AuditAiSamples(fixture, samples, candidates, authority);
        }

        var name = operation == "ai" ? "ai-" + candidates : operation;
        for (var index = 0; index < samples.Length; index++)
        {
            var sample = samples[index];
            latency.Row(fixture.Load.Name, name, round, phase, index + 1, sample.Ticks,
                Milliseconds(sample.Ticks), sample.Allocated, sample.Gc0, sample.Gc1, sample.Gc2,
                sample.Work.Success, sample.Work.EvaluationCalls, sample.Movements, sample.Targets,
                sample.Work.Candidates, sample.Work.Fallback, sample.Work.Facts, sample.Work.Diagnostic,
                sample.Movements + sample.Targets, sample.Work.EvaluationCountExact,
                sample.Work.PlannerQueries, sample.Work.PlannerElapsedMilliseconds,
                operation == "ai" ? candidates : 0, sample.Work.PlanningBounded,
                sample.Work.PlanSubmittable, sample.Work.AuthorityUnchanged);
            if (!sample.Work.Success)
            {
                failures.Row(fixture.Load.Name, name, round, phase, index + 1, sample.Work.Diagnostic);
            }
        }

        latency.Flush();
        failures.Flush();
        var summary = new Summary(fixture.Load.Name, name, round, phase, samples, cpu);
        Summaries.Add(summary);
        summaries.Row(summary.Load, summary.Operation, round, phase, count, summary.P50, summary.P95,
            summary.P99, summary.Worst, summary.MeanAllocation, summary.MaximumAllocation,
            summary.TotalAllocation, summary.Gc0, summary.Gc1, summary.Gc2, cpu, summary.Failures,
            summary.Fallbacks, summary.MinimumEvaluations, summary.MaximumEvaluations,
            summary.MinimumCandidates, summary.MaximumCandidates);
        summaries.Flush();
        return summary;
    }

    /// <summary>核对每个角色的实际活动数量、完整事实、Fork 隔离和详细重算回退，任何缩水均阻断。</summary>
    private static void AuditFixture(Load load)
    {
        var fixture = new Fixture(load);
        var data = fixture.Data;
        fixture.AssertCounts(true);
        var initialFingerprint = fixture.Fingerprint();
        var fork = data.Fork();
        var isolated = !ReferenceEquals(data, fork) && !ReferenceEquals(data.Actors, fork.Actors)
            && !ReferenceEquals(data.Entries, fork.Entries) && !ReferenceEquals(data.Random, fork.Random);
        for (var index = 0; index < data.Actors.Count; index++)
        {
            var original = data.Actors[index];
            var copy = fork.Actors[index];
            isolated &= !ReferenceEquals(original, copy) && !ReferenceEquals(original.Features, copy.Features)
                && ReferenceEquals(copy, fork.ActorsById[copy.Definition.ActorId]);
            if (copy.Features.Buffs.Count > 0)
            {
                isolated &= !ReferenceEquals(original.Features.Buffs[0], copy.Features.Buffs[0])
                    && !ReferenceEquals(original.Features.Buffs[0].Layers, copy.Features.Buffs[0].Layers);
                copy.Features.Buffs[0].Layers.Clear();
                copy.Features.Bindings[0].RemainingCharges = 0;
            }

            copy.Hp--;
            copy.Features.Invalidate();
        }

        fork.Random.ReserveContext();
        var unchanged = initialFingerprint == fixture.Fingerprint();
        Require(isolated && unchanged, "实际 Runtime Fork 没有隔离全部被检查的可变对象");
        var modifierCount = 0;
        var numericFallbacks = 0;
        foreach (var actor in data.Actors)
        {
            var detail = actor.AttributeEvaluator.EvaluateDetailed(
                BattleAttributeValues.FromDefinition(actor.Definition), ActiveModifiers(actor));
            modifierCount += detail.ModifierCount;
            numericFallbacks += detail.BigIntegerAttributeCount;
        }

        fixture.Counter.Reset();
        BattlePreview preview;
        var fullRecomputations = "unavailable";
        var fullNumericFallbacks = "unavailable";
        var maximumIntermediateBits = "unavailable";
#if BATTLE_NUMERICS_DIAGNOSTICS
        using (var scope = BattleNumericsDiagnostics.BeginScope())
        {
            preview = fixture.Runtime.Evaluate(fixture.AttackIntent);
            var statistics = scope.Snapshot;
            fullRecomputations = statistics.AttributeEvaluationCount.ToString(Invariant);
            fullNumericFallbacks = statistics.ExactFallbackCount.ToString(Invariant);
            maximumIntermediateBits = statistics.MaximumIntermediateBits.ToString(Invariant);
        }
#else
        preview = fixture.Runtime.Evaluate(fixture.AttackIntent);
#endif
        Require(preview.IsValid && preview.Candidate != null && preview.Candidate.IsAvailable,
            "完整候选不可用: " + preview.RejectCode + " " + preview.Message);
        Require(fixture.Counter.Targets == 1, "根攻击效果必须与完整 Evaluate 一一对应");
        var reactions = preview.Candidate.CombatFacts.Count(fact => fact.Kind == BattleCombatFactKind.Heal);
        Require(reactions == load.Bindings, "完整攻击没有执行预期绑定: " + reactions + "/" + load.Bindings);
        fixture.Counter.Reset();
        var wait = fixture.Runtime.Evaluate(new BattleActionIntent(1, data.DecisionToken.Value, BattleCommandKind.Wait));
        Require(wait.IsValid && wait.Candidate.IsAvailable && fixture.Counter.Movements == 1,
            "移动 Evaluate 的零治疗计数标记必须恰好执行一次");
        Require(initialFingerprint == fixture.Fingerprint(), "候选审计改变了权威状态");
        workloads.Row(load.Name, load.Actors, load.Buffs, load.Layers, load.Modifiers, load.Bindings,
            load.PermanentModifiers, data.Entries.Count, modifierCount, numericFallbacks,
            preview.Candidate.CombatFacts.Count, reactions, fullRecomputations, fullNumericFallbacks,
            maximumIntermediateBits,
            unchanged, isolated, "recompute_detail 为独立审计；完整候选数值统计见独立 numerics 构建；Wait 含零治疗计数效果");
        workloads.Flush();
#if BATTLE_NUMERICS_DIAGNOSTICS
        if (load.Name == "L1")
        {
            using var proof = new Csv("numerics-fixture.csv", "core_sha256", "operation", "success",
                "attribute_evaluation_count", "evaluated_attribute_count", "exact_fallback_count",
                "big_integer_attribute_count", "maximum_numerator_bits", "maximum_denominator_bits",
                "maximum_intermediate_bits");
            WorkResult refresh;
            BattleNumericsDiagnostics.Statistics statistics;
            using (var scope = BattleNumericsDiagnostics.BeginScope())
            {
                refresh = fixture.Execute("evaluate-refresh", 0);
                statistics = scope.Snapshot;
            }

            proof.Row(compiledCoreDigest, "evaluate-refresh", refresh.Success,
                statistics.AttributeEvaluationCount, statistics.EvaluatedAttributeCount,
                statistics.ExactFallbackCount, statistics.BigIntegerAttributeCount,
                statistics.MaximumNumeratorBits, statistics.MaximumDenominatorBits,
                statistics.MaximumIntermediateBits);
            proof.Flush();
            Require(refresh.Success && statistics.AttributeEvaluationCount > 0
                && statistics.EvaluatedAttributeCount >= 11, "真实 L1 刷新候选没有覆盖重算路径");
            Require(initialFingerprint == fixture.Fingerprint(), "刷新候选诊断改变了权威状态");
        }
#endif
        AddGate("fixture", load.Name, "exact-counts-and-isolation", "PASS",
            load.Actors + " actors; each " + load.Buffs + "/" + load.Layers + "/" + load.Modifiers + "/"
            + load.Bindings + "; attack reactions=" + reactions, "exact counts; actual Runtime Fork/Evaluate");
    }

    /// <summary>仅整理生产运行态已存在的贡献，交给生产详细求值器；不实现另一套属性数学。</summary>
    private static List<BattleAttributeModifier> ActiveModifiers(BattleActorState actor)
    {
        var modifiers = new List<BattleAttributeModifier>();
        foreach (var contribution in actor.Features.Contributions)
        {
            foreach (var modifier in contribution.Modifiers)
            {
                modifiers.Add(modifier.WithSource(contribution.Source.Key));
            }
        }

        foreach (var buff in actor.Features.Buffs)
        {
            for (var layer = 0; layer < buff.Layers.Count; layer++)
            {
                foreach (var modifier in buff.Definition.Modifiers)
                {
                    modifiers.Add(modifier.WithSource(buff.Source.Key,
                        checked(buff.InstanceId * BattleFeatureLimits.MaxLayersPerBuff + layer)));
                }
            }
        }

        return modifiers;
    }

    /// <summary>从真实 Submit 形成刷新、替换、移除及恢复根工作，并在同构清理状态测三处保留内存。</summary>
    private static void RunRetention()
    {
        foreach (var load in Loads.Where(item => (item.Name == "L2" || item.Name == "L3")
            && (selectedLoad == "all" || selectedLoad == item.Name)))
        {
            for (var round = 1; round <= Rounds; round++)
            {
                var currentRound = round;
                Guard(load.Name, "retention/round-" + round, () => RetentionRound(load, currentRound));
            }
        }
    }

    /// <summary>检查点前先退出持有候选结果的调用栈；完整 GC 不进入任何延迟样本。</summary>
    private static void RetentionRound(Load load, int round)
    {
        var fixture = new Fixture(load);
        var progress = new RetentionProgress(load.Actors);
        var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        var retired = new List<WeakReference>();
        for (var root = 1; root <= RetentionWarmup; root++)
        {
            StressRoot(fixture, progress, round, "warmup", root);
        }

        Cleanup(fixture, progress, retired);
        var baseline = RetentionCheckpoint(fixture, progress, retired, round, 0, cpuBefore);
        var checkpoints = new List<Retained> { baseline };
        fixture.SeedBuffs();
        for (var root = 1; root <= 30000; root++)
        {
            StressRoot(fixture, progress, round, "formal", root);
            if (root % 1000 == 0)
            {
                Console.WriteLine(load.Name + " retention round " + round + " roots " + root);
                retentionWork.Flush();
            }

            if (root % 10000 == 0)
            {
                Cleanup(fixture, progress, retired);
                checkpoints.Add(RetentionCheckpoint(fixture, progress, retired, round, root, cpuBefore));
                if (root < 30000)
                {
                    fixture.SeedBuffs();
                }
            }
        }

        var previous = checkpoints[2];
        var last = checkpoints[3];
        var ratio = Math.Abs((double)last.Bytes - previous.Bytes) / Math.Max(1, previous.Bytes);
        var stable = checkpoints.All(item => item.DomainCounts == baseline.DomainCounts
            && item.RetiredAlive == 0 && item.InvalidTimeline <= load.Actors * 8 + 64);
        AddGate("N06", load.Name, "retention/round-" + round, ratio <= 0.05 && stable ? "PASS" : "FAIL",
            "bytes=" + string.Join("/", checkpoints.Select(item => item.Bytes))
            + "; delta20k30k=" + ratio.ToString("P4", Invariant) + "; activity-restored=" + stable,
            "abs(retained30k-retained20k)/retained20k<=5%; active graph restored; retired collected");
        GC.KeepAlive(fixture);
    }

    /// <summary>按每个角色独立的四步周期执行实际根行动；不重置世界、身份、RNG 或根序号。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StressRoot(Fixture fixture, RetentionProgress progress, int round, string phase, int root)
    {
        fixture.EnsureDecision();
        var data = fixture.Data;
        var actor = data.DecisionActorId.Value;
        var ordinal = progress.ActorRoots[actor - 1]++ % 4;
        var ability = new[] { RefreshAbility, ReplaceAbility, RemoveAbility, RestoreAbility }[ordinal];
        var result = fixture.Runtime.Submit(BattleActionIntent.UseAbility(actor, data.DecisionToken.Value, ability));
        retentionWork.Row(fixture.Load.Name, round, phase, root, actor, ability, result.Accepted,
            result.RejectCode, fixture.Data.Entries.Count, fixture.Data.ActionId, fixture.Data.Random.ReservedContexts);
        Require(result.Accepted, "压力根失败: " + ability + " " + result.RejectCode + " " + result.Preview.Message);
        progress.Operations[ordinal]++;
    }

    /// <summary>用公开提交清理所有角色 Buff；返回后不保留结果、事实、事件或旧状态的强引用。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Cleanup(Fixture fixture, RetentionProgress progress, List<WeakReference> retired)
    {
        retired.Clear();
        foreach (var actor in fixture.Data.Actors)
        {
            if (actor.Features.Buffs.Count > 0 && retired.Count < 16)
            {
                retired.Add(new WeakReference(actor.Features.Buffs[0]));
            }
        }

        var attempts = 0;
        while (fixture.Data.Actors.Any(actor => actor.Features.Buffs.Count > 0))
        {
            Require(++attempts <= fixture.Load.Actors * 3, "清理没有遍历到全部角色");
            fixture.EnsureDecision();
            var data = fixture.Data;
            var result = fixture.Runtime.Submit(BattleActionIntent.UseAbility(
                data.DecisionActorId.Value, data.DecisionToken.Value, CleanupAbility));
            Require(result.Accepted, "清理根失败: " + result.RejectCode);
            progress.CleanupRoots++;
        }

        fixture.EnsureDecision();
        fixture.AssertCounts(false);
        retentionWork.Flush();
        failures.Flush();
    }

    /// <summary>完整 GC 后只数当前世界可达活动图；弱引用另证实抽查的退役实例已回收。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Retained RetentionCheckpoint(Fixture fixture, RetentionProgress progress,
        List<WeakReference> retired, int round, int roots, TimeSpan cpuBefore)
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
        var bytes = GC.GetTotalMemory(false);
        var memory = GC.GetGCMemoryInfo();
        var data = fixture.Data;
        var actors = data.Actors;
        var buffs = actors.Sum(actor => actor.Features.Buffs.Count);
        var layers = actors.Sum(actor => actor.Features.Buffs.Sum(buff => buff.Layers.Count));
        var modifiers = actors.Sum(actor => ActiveModifiers(actor).Count);
        var bindings = actors.Sum(actor => actor.Features.Bindings.Count);
        var contributions = actors.Sum(actor => actor.Features.Contributions.Count);
        var cached = actors.Count(actor => actor.Features.CachedAttributes != null);
        var statuses = actors.Sum(actor => actor.Statuses.Count);
        var casts = actors.Count(actor => actor.Cast != null);
        var valid = data.Entries.Count(item => fixture.World.Get<BattleTimelineComponent>().IsValid(
            fixture.World.Read(), item));
        var alive = retired.Count(item => item.IsAlive);
        var counts = string.Join("/", actors.Count, buffs, layers, modifiers, bindings, contributions,
            cached, valid, statuses, casts, data.LastCombatFacts.Count);
        var result = new Retained(bytes, counts, alive, data.Entries.Count - valid);
        retention.Row(fixture.Load.Name, round, roots, bytes, memory.HeapSizeBytes, memory.FragmentedBytes,
            memory.TotalCommittedBytes, actors.Count, buffs, layers, modifiers, bindings, contributions,
            cached, data.Entries.Count, valid, data.Entries.Count - valid, statuses, casts,
            data.LastCombatFacts.Count, alive, progress.CleanupRoots, fixture.SeedApplications,
            progress.Operations[0], progress.Operations[1], progress.Operations[2], progress.Operations[3],
            (Process.GetCurrentProcess().TotalProcessorTime - cpuBefore).TotalMilliseconds,
            "领域活动图数量，不声称 CLR 全堆对象普查；清理外的永久贡献保留；无手工清除生产缓存/时间轴");
        retention.Flush();
        GC.KeepAlive(fixture);
        return result;
    }

    /// <summary>保存系统、工具链、GC、契约和编译源码身份；并行写入后的结果只作为初测证据。</summary>
    private static void CaptureEnvironment(string suite)
    {
        environment.Row("started_utc", DateTime.UtcNow.ToString("O", Invariant));
        environment.Row("suite", suite);
        environment.Row("selected_load", selectedLoad);
        environment.Row("selected_operation", selectedOperation);
        environment.Row("selected_ai_candidates", selectedAiCandidates);
        environment.Row("command_line", Environment.CommandLine);
        environment.Row("rounds", Rounds);
        environment.Row("micro_warmup_per_round", MicroWarmup);
        environment.Row("micro_formal_per_round", MicroSamples);
        environment.Row("ai_warmup_per_round", AiWarmup);
        environment.Row("ai_formal_per_round", AiSamples);
        environment.Row("retention_warmup_per_round", RetentionWarmup);
        environment.Row("framework", RuntimeInformation.FrameworkDescription);
        environment.Row("backend", "CoreCLR Standalone; not Unity/Player/IL2CPP");
        environment.Row("process_architecture", RuntimeInformation.ProcessArchitecture);
        environment.Row("os_architecture", RuntimeInformation.OSArchitecture);
        environment.Row("os", RuntimeInformation.OSDescription);
        environment.Row("processor_count", Environment.ProcessorCount);
        environment.Row("gc_server", GCSettings.IsServerGC);
        environment.Row("gc_latency", GCSettings.LatencyMode);
        environment.Row("gc_available_memory_bytes", GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        environment.Row("stopwatch_frequency", Stopwatch.Frequency);
        environment.Row("build_configuration", IsDebug() ? "Debug" : "Release");
        environment.Row("numerics_diagnostics", IsNumericsBuild());
        environment.Row("allocation_diagnostics", IsAllocationBuild());
        environment.Row("allocation_scope", "Diagnostics count method bodies and synchronous call edges; inclusive overlaps; exclusive sums.");
        environment.Row("numerics_baseline", baselineDirectory);
        environment.Row("cpu_memory", Command("/usr/sbin/sysctl", "-n", "machdep.cpu.brand_string",
            "hw.memsize", "hw.ncpu", "hw.physicalcpu"));
        environment.Row("load_average", Command("/usr/sbin/sysctl", "-n", "vm.loadavg"));
        environment.Row("sdk", Command("dotnet", "--version"));
        environment.Row("dotnet_info", Command("dotnet", "--info"));
        environment.Row("unity_project_version", File.ReadAllText(Path.Combine(repository, "ProjectSettings/ProjectVersion.txt")));
        environment.Row("run_seed", RunSeed);
        environment.Row("ai_timeout_ms", 100);
        environment.Row("ai_max_queries", 512);
        environment.Row("instrumentation", "Built-in physical/heal handlers delegated unchanged; Wait adds zero heal marker.");
        environment.Row("scope", "Battle/**/*.cs only; LuBan, application, Unity and existing test projects excluded.");
        environment.Row("allocation_gate", "max per formal operation; mean and total also retained");
        environment.Row("percentile", "nearest rank ceil(p*N), all formal samples retained, separate rounds");
        environment.Row("tiered_compilation_env", Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ?? "default");
        environment.Row("tiered_pgo_env", Environment.GetEnvironmentVariable("DOTNET_TieredPGO") ?? "default");
        var contractDirectory = "/Users/wepie/Documents/ChatGPT/framework/work/buff-attribute-roguelike-v0.2";
        foreach (var name in new[] { "CONTRACTS.md", "VALIDATION.md" })
        {
            environment.Row(name + "_sha256", Digest(File.ReadAllBytes(Path.Combine(contractDirectory, name))));
        }

        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Performance.Sources.csv"))
        {
            using var reader = new StreamReader(stream);
            var manifest = reader.ReadToEnd();
            File.WriteAllText(Path.Combine(output, "compiled-sources.csv"), "path,sha256\n" + manifest, new UTF8Encoding(false));
            environment.Row("compiled_sources_manifest_sha256", Digest(Encoding.UTF8.GetBytes(manifest)));
            CaptureInputIdentity(manifest);
        }

        environment.Row("assembly_sha256", Digest(File.ReadAllBytes(Assembly.GetExecutingAssembly().Location)));
        CaptureSourceState("start");
    }

    /// <summary>从编译时嵌入的清单生成共同 Core 摘要，独立于 runner；不读取并行 writer 的新源码。</summary>
    private static void CaptureInputIdentity(string manifest)
    {
        var entries = manifest.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var battlePrefix = Path.Combine(repository, "Assets/unPack/Script/Battle") + Path.DirectorySeparatorChar;
        var core = new List<string>();
        using (var identities = new Csv("candidate-inputs.csv", "kind", "sha256", "details"))
        {
            foreach (var entry in entries)
            {
                var separator = entry.LastIndexOf(',');
                var path = entry.Substring(0, separator).TrimStart('\uFEFF');
                var hash = entry.Substring(separator + 1).ToUpperInvariant();
                if (path.StartsWith(battlePrefix, StringComparison.Ordinal))
                {
                    core.Add(Path.GetRelativePath(repository, path) + "," + hash);
                }
                else if (path.EndsWith("/Program.cs", StringComparison.Ordinal)
                    || path.EndsWith("/Battle.Performance.Tests.csproj", StringComparison.Ordinal))
                {
                    identities.Row(Path.GetFileName(path), hash, "build-time embedded input");
                    if (Path.GetFileName(path) == "Program.cs")
                    {
                        compiledProgramDigest = hash;
                    }
                    else
                    {
                        compiledProjectDigest = hash;
                    }
                }
            }

            core.Sort(StringComparer.Ordinal);
            var canonical = "path,sha256\n" + string.Join("\n", core) + "\n";
            File.WriteAllText(Path.Combine(output, "compiled-core-sources.csv"), canonical, new UTF8Encoding(false));
            var digest = Digest(Encoding.UTF8.GetBytes(canonical));
            compiledCoreDigest = digest;
            identities.Row("core_sources", digest, core.Count + " Battle C# files; ordinal paths; UTF8 LF header+rows");
            environment.Row("compiled_core_sources_sha256", digest);
            environment.Row("compiled_core_file_count", core.Count);
        }
    }

    /// <summary>在运行两端记录当前源码摘要，既不暂存也不回退其他 writer 的文件。</summary>
    private static void CaptureSourceState(string phase)
    {
        environment.Row(phase + "_utc", DateTime.UtcNow.ToString("O", Invariant));
        environment.Row(phase + "_git_head", Command("git", "-C", repository, "rev-parse", "HEAD"));
        environment.Row(phase + "_git_status", Command("git", "-C", repository, "status", "--short"));
        environment.Row(phase + "_tracked_diff_sha256", Digest(Encoding.UTF8.GetBytes(
            Command("git", "-C", repository, "diff", "--binary", "HEAD"))));
        using (var current = new Csv(phase + "-sources.csv", "path", "sha256"))
        {
            var core = new List<string>();
            foreach (var file in Directory.GetFiles(Path.Combine(repository, "Assets/unPack/Script/Battle"),
                "*.cs", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal))
            {
                var digest = Digest(File.ReadAllBytes(file));
                current.Row(file, digest);
                core.Add(Path.GetRelativePath(repository, file) + "," + digest);
            }

            core.Sort(StringComparer.Ordinal);
            var currentDigest = Digest(Encoding.UTF8.GetBytes("path,sha256\n" + string.Join("\n", core) + "\n"));
            environment.Row(phase + "_core_sources_sha256", currentDigest);
            environment.Row(phase + "_core_matches_compiled", currentDigest == compiledCoreDigest);
        }

        environment.Flush();
    }

    /// <summary>执行只读环境命令；不可用时把原因记入环境 CSV，不虚构硬件或版本。</summary>
    private static string Command(string executable, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo(executable)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using (var process = Process.Start(start))
            {
                var standard = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                process.WaitForExit();
                return standard.GetAwaiter().GetResult().Trim() + error.GetAwaiter().GetResult().Trim();
            }
        }
        catch (Exception exception)
        {
            return "unavailable: " + exception.Message;
        }
    }

    /// <summary>允许从仓库或项目输出目录启动，同一入口始终定位当前 ATFramework checkout。</summary>
    private static string FindRepository()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "Assets/unPack/Script/Battle")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("无法从当前程序集定位 Battle 源码");
    }

    /// <summary>记录当前程序集实际采用的编译配置。</summary>
    private static bool IsDebug()
    {
#if DEBUG
        return true;
#else
        return false;
#endif
    }

    /// <summary>诊断构建只允许统计，绝不把编译期 hook 的成本计作正式生产耗时或分配。</summary>
    private static bool IsNumericsBuild()
    {
#if BATTLE_NUMERICS_DIAGNOSTICS
        return true;
#else
        return false;
#endif
    }

    /// <summary>独立分配归因编译只用于定位，不用于普通门槛及保留内存结论。</summary>
    private static bool IsAllocationBuild()
    {
#if BATTLE_ALLOCATION_DIAGNOSTICS
        return true;
#else
        return false;
#endif
    }

    /// <summary>用大写 SHA256 摘要绑定输入原字节。</summary>
    private static string Digest(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>按当前 Stopwatch 频率把原始刻度投影为毫秒。</summary>
    private static double Milliseconds(long ticks)
    {
        return (double)ticks * 1000 / Stopwatch.Frequency;
    }

    /// <summary>审计失败立刻保留诊断；不能继续把缩水负载判为通过。</summary>
    private static void Require(bool condition, string diagnostic)
    {
        if (!condition)
        {
            throw new InvalidOperationException(diagnostic);
        }
    }

    /// <summary>单项设置失败仍继续其他负载，原失败和阻断门槛一并留存。</summary>
    private static void Guard(string load, string operation, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            failures.Row(load, operation, 0, "setup-or-validation", 0, exception.ToString());
            failures.Flush();
            AddGate(operation.StartsWith("retention", StringComparison.Ordinal) ? "N06" : "runner",
                load, operation, "BLOCKED", exception.ToString(), "fixture and complete workload required");
            Console.Error.WriteLine("BLOCKED " + load + " " + operation + " " + exception.Message);
        }
    }

    /// <summary>保存真实观测和原门槛，不在失败后改变比较条件。</summary>
    private static void AddGate(string experiment, string load, string operation,
        string status, string observed, string limit)
    {
        Gates.Add(new Gate(experiment, load, operation, status, observed, limit));
        gateResults.Row(experiment, load, operation, status, observed, limit);
        gateResults.Flush();
        Console.WriteLine(status + " " + experiment + " " + load + " " + operation + " " + observed);
    }

    /// <summary>固定负载规格；修饰总量包含永久贡献与逐层贡献，绑定来自真实 Buff 实例。</summary>
    private sealed class Load
    {
        /// <summary>契约中的负载编号。</summary>
        internal readonly string Name;
        /// <summary>世界角色总数。</summary>
        internal readonly int Actors;
        /// <summary>每个角色的活动 Buff 实例数。</summary>
        internal readonly int Buffs;
        /// <summary>每个角色的活动层总数。</summary>
        internal readonly int Layers;
        /// <summary>每个角色包含永久来源与逐层来源的修饰数。</summary>
        internal readonly int Modifiers;
        /// <summary>每个角色由真实 Buff 安装的活动反应绑定数。</summary>
        internal readonly int Bindings;
        internal int PermanentModifiers => Modifiers - Layers;
        internal int LayersPerBuff => Buffs == 0 ? 0 : Layers / Buffs;

        /// <summary>冻结未经缩减的负载规格。</summary>
        internal Load(string name, int actors, int buffs, int layers, int modifiers, int bindings)
        {
            Name = name;
            Actors = actors;
            Buffs = buffs;
            Layers = layers;
            Modifiers = modifiers;
            Bindings = bindings;
        }
    }

    /// <summary>实际运行时、冻结定义及测量端口；不复制或实现另一套 World。</summary>
    private sealed class Fixture
    {
        /// <summary>本 fixture 必须满足的逐角色活动规格。</summary>
        internal readonly Load Load;
        /// <summary>执行公开 Evaluate、Submit、Advance 和快照的实际运行时。</summary>
        internal readonly BattleRuntime Runtime;
        /// <summary>与 Runtime 相同的真实 World，仅用于内部 Fork 和活动数量审计。</summary>
        internal readonly BattleWorld World;
        /// <summary>确定性的开放静态平面端口。</summary>
        internal readonly OpenSpace Space;
        /// <summary>只记录根效果调用的委托包装，不实现结算。</summary>
        internal readonly EffectCounter Counter = new EffectCounter();
        /// <summary>固定角色一攻击首个敌人的候选输入。</summary>
        internal readonly BattleActionIntent AttackIntent;
        /// <summary>累计通过生产 Apply 安装负载的次数，区别于压力根。</summary>
        internal int SeedApplications;
        internal BattleWorldData Data => (BattleWorldData)WorldData.GetValue(World);

        /// <summary>用公开定义和实际 Runtime 创建世界，再经生产 Buff 申请入口安装精确负载。</summary>
        internal Fixture(Load load, bool ai16 = false)
        {
            Load = load;
            Space = new OpenSpace(ai16);
            var buffs = new List<BattleBuffDefinition>();
            for (var index = 0; index < load.Buffs; index++)
            {
                var reactions = new List<BattleReactionRule>();
                for (var binding = 0; binding < load.Bindings / load.Buffs; binding++)
                {
                    reactions.Add(new BattleReactionRule("perf.rule." + index + "." + binding,
                        BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                        new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) },
                        parameters: new BattleEffectParameters(baseValue: 1)));
                }

                buffs.Add(new BattleBuffDefinition("perf.buff." + index,
                    BattleBuffDurationKind.FixedAt, BuffDurationAt,
                    index == load.Buffs - 1 ? BattleBuffStackPolicy.Replace : BattleBuffStackPolicy.StackAndRefresh,
                    load.LayersPerBuff, tickIntervalAt: BuffDurationAt / 2, tickCount: 2,
                    modifiers: new[] { Modifier(index, "perf.buff." + index) },
                    tags: new[] { "perf.active" },
                    tickEffects: new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) }, reactions: reactions,
                    tickParameters: new BattleEffectParameters(baseValue: 1)));
            }

            var abilities = new List<BattleAbilityDefinition>(BattleBuiltInAbilities.Create());
            var waitIndex = abilities.FindIndex(ability => ability.AbilityId == BattleAbilityIds.Wait);
            var wait = abilities[waitIndex];
            abilities[waitIndex] = new BattleAbilityDefinition(wait.AbilityId, wait.DisplayName,
                wait.Targeting, wait.Timing, new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) }, wait.EpCost,
                parameters: new BattleEffectParameters(baseValue: 0));
            if (load.Buffs > 0)
            {
                abilities.Add(Maintenance(RefreshAbility, new BattleApplyBuffSpec("perf.buff.1"), load.LayersPerBuff));
                abilities.Add(Maintenance(ReplaceAbility,
                    new BattleApplyBuffSpec("perf.buff." + (load.Buffs - 1)), load.LayersPerBuff));
                abilities.Add(Maintenance(RemoveAbility, new BattleRemoveBuffSpec("perf.buff.0")));
                abilities.Add(Maintenance(RestoreAbility, new BattleApplyBuffSpec("perf.buff.0"), load.LayersPerBuff));
                abilities.Add(Maintenance(CleanupAbility, new BattleRemoveBuffSpec(requiredTag: "perf.active")));
            }

            var actors = new List<ActorDefinition>();
            var initial = new List<ActorInitialState>();
            var contributions = new List<BattleActorContribution>();
            for (var index = 0; index < load.Actors; index++)
            {
                var actorId = index + 1;
                var actor = new ActorDefinition(actorId, "性能角色" + actorId,
                    index < load.Actors / 2 ? BattleTeam.Player : BattleTeam.Enemy,
                    1000000, 100, 100, 60, 20, 20, 100, 8, 100, radius: 0.1,
                    aiStrategy: BattleAiStrategy.FullCandidates, abilities: abilities.Select(ability => ability.AbilityId));
                actors.Add(actor);
                var position = new BattlePoint(index % 8 * 20, index / 8 * 20);
                if (load.Actors == 4)
                {
                    position = new[] { new BattlePoint(0, 0), new BattlePoint(-20, -20),
                        new BattlePoint(15, 9), new BattlePoint(20, -9) }[index];
                }

                initial.Add(new ActorInitialState(actorId, position, 900000, 100, 0));
                if (load.PermanentModifiers > 0)
                {
                    contributions.Add(new BattleActorContribution(actorId,
                        BattleSourceIdentity.Relic("actor-" + actorId, "perf.permanent"), "perf.permanent." + actorId,
                        Enumerable.Range(0, load.PermanentModifiers)
                            .Select(modifier => Modifier(modifier, "perf.permanent." + modifier))));
                }
            }

            var features = new BattleFeatureSet(new BattleBuffCatalog(buffs), contributions, RunSeed, 0, "perf-common-v02");
            var definition = new BattleDefinition(actors, "perf-common-v02", abilities: abilities, features: features);
            Runtime = BattleRuntime.Create(new BattleInitialSnapshot(definition, initial), Space, Counter.Registry());
            World = (BattleWorld)RuntimeWorld.GetValue(Runtime);
            SeedBuffs();
            EnsureDecision();
            AttackIntent = new BattleActionIntent(1, Data.DecisionToken.Value, BattleCommandKind.Attack,
                targetActorId: load.Actors / 2 + 1);
            AssertCounts(true);
        }

        /// <summary>创建使用生产类型化效果的自身维护能力，保留正常决策及恢复排程。</summary>
        private static BattleAbilityDefinition Maintenance(string id, BattleEffectSpec effect, int stacks = 1)
        {
            return new BattleAbilityDefinition(id, id,
                new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                new BattleTimingDefinition(100), new[] { BattleEffectDefinition.FromSpec(effect) },
                parameters: new BattleEffectParameters(stacks: stacks));
        }

        /// <summary>覆盖平加、加算率、独立倍率和显式派生边；不自行计算或舍入任何数学结果。</summary>
        private static BattleAttributeModifier Modifier(int index, string id)
        {
            switch (index % 4)
            {
                case 0:
                    return new BattleAttributeModifier(BattleAttributeId.Attack, BattleModifierOperation.Flat, 2, id, "perf");
                case 1:
                    return new BattleAttributeModifier(BattleAttributeId.Attack, BattleModifierOperation.AddRateBp, 25, id, "perf");
                case 2:
                    return new BattleAttributeModifier(BattleAttributeId.Attack, BattleModifierOperation.MultiplyBp, 10001, id, "perf");
                default:
                    return BattleAttributeModifier.DerivedFlat(BattleAttributeId.Defense, BattleAttributeId.Attack,
                        100, id, "perf");
            }
        }

        /// <summary>测试初态经实际 Apply 安装层、绑定和时间轴；与正式效果使用同一个生产入口。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void SeedBuffs()
        {
            var context = new BattleExecutionContext(World, Data, Space);
            var events = new List<BattleEvent>();
            foreach (var actor in Data.Actors)
            {
                Require(actor.Features.Buffs.Count == 0, "只能给已清理的 fixture 安装负载");
                for (var index = 0; index < Load.Buffs; index++)
                {
                    var ability = index == 1 ? RefreshAbility : RestoreAbility;
                    if (index == Load.Buffs - 1)
                    {
                        ability = ReplaceAbility;
                    }

                    var source = context.Actor(actor.Definition.ActorId);
                    var origin = new BattleOutcomeOrigin
                    {
                        SourceActorId = actor.Definition.ActorId,
                        SourceView = source,
                        Source = BattleSourceIdentity.Ability(actor.Definition.ActorId, ability),
                        SourceHandle = ability,
                        AbilityId = ability,
                        EffectPath = ability,
                        ContentOrigin = "performance fixture"
                    };
                    var result = BattleFeatureRuntime.Apply(context, actor.Definition.ActorId,
                        new BattleApplyBuffOutcome(actor.Definition.ActorId, "perf.buff." + index, Load.LayersPerBuff),
                        origin, events);
                    Require(result.Succeeded, "初始 Buff 被拒绝: " + result.Kind);
                    SeedApplications++;
                    events.Clear();
                }
            }
        }

        /// <summary>对当前实际活动状态逐角色核对规格；清理阶段只保留永久修饰。</summary>
        internal void AssertCounts(bool populated)
        {
            Require(Data.Actors.Count == Load.Actors, "角色数不足");
            foreach (var actor in Data.Actors)
            {
                Require(actor.Features.Buffs.Count == (populated ? Load.Buffs : 0), "Buff 数量不符合规格");
                Require(actor.Features.Buffs.Sum(buff => buff.Layers.Count) == (populated ? Load.Layers : 0),
                    "层数不符合规格");
                Require(ActiveModifiers(actor).Count == (populated ? Load.Modifiers : Load.PermanentModifiers),
                    "Modifier 数量不符合规格");
                Require(actor.Features.Bindings.Count == (populated ? Load.Bindings : 0), "绑定数量不符合规格");
            }
        }

        /// <summary>仅通过生产 Advance 推进到下一决策，禁止手工更换决策者或身份序号。</summary>
        internal void EnsureDecision()
        {
            var advances = 0;
            while (Data.Phase == BattlePhase.CanAdvance)
            {
                Require(++advances < Load.Actors * 4 + 32, "Advance 无法到达决策");
                Runtime.Advance();
            }

            Require(Data.Phase == BattlePhase.AwaitDecision, "运行时无法继续: " + Data.Phase + " " + Data.Fault);
        }

        /// <summary>计时分支只调用真实生产入口；重算明确包括全体角色缓存失效，Fork 不使用模拟复制。</summary>
        internal WorkResult Execute(string operation, int candidates)
        {
            switch (operation)
            {
                case "fork":
                    var fork = Data.Fork();
                    GC.KeepAlive(fork);
                    return new WorkResult
                    {
                        Success = true
                    };
                case "recompute":
                    foreach (var actor in Data.Actors)
                    {
                        actor.Features.Invalidate();
                        GC.KeepAlive(BattleFeatureAttributes.Calculate(actor));
                    }

                    return new WorkResult
                    {
                        Success = true
                    };
                case "snapshot":
                    var snapshot = Runtime.ReadSnapshot();
                    GC.KeepAlive(snapshot);
                    return new WorkResult
                    {
                        Success = true
                    };
                case "read-context":
                    GC.KeepAlive(World.Read());
                    return new WorkResult
                    {
                        Success = true
                    };
                case "actor-view":
                    var actorView = World.Read().Actor(1);
                    GC.KeepAlive(actorView);
                    return new WorkResult
                    {
                        Success = actorView.Buffs.Count == Load.Buffs,
                        Facts = 1
                    };
                case "try-actor":
                    var found = World.Read().TryActor(1, out var foundView);
                    GC.KeepAlive(foundView);
                    return new WorkResult
                    {
                        Success = found && foundView.Buffs.Count == Load.Buffs,
                        Facts = 1
                    };
                case "actor-component-view":
                    var componentView = World.Get<BattleActorComponent>().View(Data.Actors[0]);
                    GC.KeepAlive(componentView);
                    return new WorkResult
                    {
                        Success = componentView.Buffs.Count == Load.Buffs,
                        Facts = 1
                    };
                case "buff-snapshot":
                    var buffView = new BattleBuffSnapshot(Data.Actors[0].Features.Buffs[0]);
                    GC.KeepAlive(buffView);
                    return new WorkResult
                    {
                        Success = buffView.Layers.Count == Load.LayersPerBuff,
                        Facts = buffView.Layers.Count
                    };
                case "snapshot-context":
                    GC.KeepAlive(World.Read().Snapshot());
                    return new WorkResult
                    {
                        Success = true
                    };
                case "actors-foreach":
                    var livingActors = 0;
                    foreach (var view in World.Read().Actors())
                    {
                        if (view.IsAlive)
                        {
                            livingActors++;
                        }
                    }

                    return new WorkResult
                    {
                        Success = livingActors == Load.Actors,
                        Facts = livingActors
                    };
                case "timeline-validity":
                    var validEntries = 0;
                    var timeline = World.Get<BattleTimelineComponent>();
                    var read = World.Read();
                    foreach (var entry in Data.Entries)
                    {
                        if (timeline.IsValid(read, entry))
                        {
                            validEntries++;
                        }
                    }

                    return new WorkResult
                    {
                        Success = true,
                        Facts = validEntries
                    };
                case "actors-views":
                    var actors = World.Read().Actors();
                    GC.KeepAlive(actors);
                    return new WorkResult
                    {
                        Success = true,
                        Facts = actors.Count
                    };
                case "reaction-capture":
                    var before = BattleReactionRuntime.CaptureBefore(new BattleExecutionContext(World, Data, Space));
                    GC.KeepAlive(before);
                    return new WorkResult
                    {
                        Success = true,
                        Facts = before.Count
                    };
                case "evaluate":
                    var preview = Runtime.Evaluate(AttackIntent);
                    return new WorkResult
                    {
                        Success = preview.IsValid && preview.Candidate != null && preview.Candidate.IsAvailable,
                        EvaluationCalls = 1,
                        EvaluationCountExact = true,
                        Candidates = 1,
                        Facts = preview.Candidate?.CombatFacts.Count ?? 0,
                        Diagnostic = preview.IsValid ? "" : preview.RejectCode + ": " + preview.Message
                    };
                case "evaluate-refresh":
                    var refresh = Runtime.Evaluate(BattleActionIntent.UseAbility(
                        1, Data.DecisionToken.Value, RefreshAbility));
                    return new WorkResult
                    {
                        Success = refresh.IsValid && refresh.Candidate != null && refresh.Candidate.IsAvailable,
                        EvaluationCalls = 1,
                        EvaluationCountExact = true,
                        Candidates = 1,
                        Facts = refresh.Candidate?.CombatFacts.Count ?? 0,
                        Diagnostic = refresh.IsValid ? "" : refresh.RejectCode + ": " + refresh.Message
                    };
                case "ai":
                    var options = new BattleAiOptions();
                    var plan = BattleAiPlanner.Plan(Runtime, new BattleStopwatchClock(), options);
                    var budgetFallback = plan.IsFallback && (plan.Diagnostic.Contains("时间保护:", StringComparison.Ordinal)
                        || plan.Diagnostic.Contains("空间查询预算耗尽", StringComparison.Ordinal)
                        || plan.Diagnostic.Contains("候选点预算耗尽", StringComparison.Ordinal));
                    var bounded = plan.CandidateCount >= 0 && plan.CandidateCount <= options.MaxCandidates
                        && plan.QueryCount >= 0 && plan.QueryCount <= options.MaxQueries - BattleAiPlanner.ReservedSubmitQueryCount
                        && double.IsFinite(plan.ElapsedMilliseconds) && plan.ElapsedMilliseconds >= 0
                        && (budgetFallback || (!plan.IsFallback && plan.ElapsedMilliseconds < options.TimeoutMilliseconds));
                    var complete = bounded && plan.Intent != null && (candidates == 64
                        || (!plan.IsFallback && plan.CandidateCount >= 16 && Counter.Movements == 16 && Counter.Targets == 32));
                    var exact = !plan.IsFallback && Counter.Targets > 0;
                    var evaluations = exact ? plan.CandidateCount + Counter.Movements * 2
                        : Counter.Movements + Counter.Targets;
                    var diagnostic = complete ? plan.Diagnostic : "incomplete workload: generated=" + plan.CandidateCount
                        + "/" + candidates + ";legal_movement=" + Counter.Movements + "/" + candidates
                        + ";valid_targets=" + Counter.Targets + "/" + candidates * 2 + ";" + plan.Diagnostic;
                    return new WorkResult
                    {
                        Success = complete,
                        Fallback = plan.IsFallback,
                        Candidates = plan.CandidateCount,
                        EvaluationCalls = evaluations,
                        EvaluationCountExact = exact,
                        PlannerQueries = plan.QueryCount,
                        PlannerElapsedMilliseconds = plan.ElapsedMilliseconds,
                        PlanningBounded = bounded,
                        Plan = plan,
                        Diagnostic = diagnostic
                    };
                default:
                    throw new InvalidOperationException("未知测量操作: " + operation);
            }
        }

        /// <summary>对公开快照与生产数据序号序列化摘要；只在计时和 GC 检查点外进行。</summary>
        internal string Fingerprint()
        {
            return System.Text.Json.JsonSerializer.Serialize(Runtime.ReadSnapshot()) + "|"
                + Data.CreationSequence + "|" + Data.BuffSequence + "|" + Data.BindingSequence + "|"
                + Data.CombatFactSequence + "|" + Data.Random.State + "|" + Data.Random.WordsConsumed;
        }
    }

    /// <summary>静态平面或 AI16 固定地形；点数只由真实规划器生成，合法移动由地形和生产规则共同决定。</summary>
    private sealed class OpenSpace : IBattleSpace
    {
        /// <summary>AI16 地表内片的半径，扣除角色半径后仍容纳三圈 2／4／6 米候选。</summary>
        private const double InnerRadiusMetres = 6.25;
        /// <summary>外片起始半径；中间无地表区域阻止第四圈与通往敌人的直线路径。</summary>
        private const double OuterRadiusMetres = 8.5;
        /// <summary>内片左边界，扣除占位后保留南北向候选及原点。</summary>
        private const double InnerLeftMetres = -0.25;
        /// <summary>仅 L4 AI16 使用固定地形；普通 micro 与压力负载继续使用开放平面。</summary>
        private readonly bool ai16;

        public long MapVersion => ai16 ? 2 : 1;

        /// <summary>冻结本 fixture 地形，创建后不根据调用次数或候选序号改变地图。</summary>
        internal OpenSpace(bool ai16)
        {
            this.ai16 = ai16;
        }

        /// <summary>返回真实端点组成的直线路径；生产核心继续验证米数和动态占位。</summary>
        public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
        {
            var points = new[] { start, destination };
            if (!ai16)
            {
                return new BattlePathResult(BattlePathStatus.Complete, points);
            }

            return IsPathWalkable(points, actorRadius)
                ? new BattlePathResult(BattlePathStatus.Complete, points)
                : new BattlePathResult(BattlePathStatus.Invalid, Array.Empty<BattlePoint>());
        }

        /// <summary>开放平面允许有限点；AI16 内片为半圆，外片隔着不可行走地表并容纳其余三个角色。</summary>
        public bool IsPointWalkable(BattlePoint point, double actorRadius)
        {
            return point.IsFinite && (!ai16 || IsInner(point, actorRadius)
                || Radius(point) >= OuterRadiusMetres + actorRadius);
        }

        /// <summary>内片为凸集；外片逐线段计算到原点的最近距离，禁止仅检查端点而跨越无地表区域。</summary>
        public bool IsPathWalkable(IReadOnlyList<BattlePoint> points, double actorRadius)
        {
            if (!ai16)
            {
                return points.All(point => point.IsFinite);
            }

            if (points.Count == 0)
            {
                return false;
            }

            foreach (var point in points)
            {
                if (!IsPointWalkable(point, actorRadius))
                {
                    return false;
                }
            }

            for (var index = 1; index < points.Count; index++)
            {
                var start = points[index - 1];
                var end = points[index];
                if (IsInner(start, actorRadius) && IsInner(end, actorRadius))
                {
                    continue;
                }

                var deltaX = end.X - start.X;
                var deltaZ = end.Z - start.Z;
                var lengthSquared = deltaX * deltaX + deltaZ * deltaZ;
                var along = lengthSquared == 0 ? 0
                    : Math.Max(0, Math.Min(1, -(start.X * deltaX + start.Z * deltaZ) / lengthSquared));
                var closest = new BattlePoint(start.X + along * deltaX, start.Z + along * deltaZ);
                if (Radius(closest) < OuterRadiusMetres + actorRadius)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>对角色中心执行内片半径和直边内缩，地图形状不依赖任何规划器内部编号。</summary>
        private static bool IsInner(BattlePoint point, double actorRadius)
        {
            return point.X >= InnerLeftMetres + actorRadius && Radius(point) <= InnerRadiusMetres - actorRadius;
        }

        /// <summary>米制地表到原点的几何距离；只用于空间端口，不实现属性数学。</summary>
        private static double Radius(BattlePoint point)
        {
            return Math.Sqrt(point.X * point.X + point.Z * point.Z);
        }

        /// <summary>开放平面中两个有限点之间视线畅通。</summary>
        public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
        {
            return start.IsFinite && destination.IsFinite;
        }
    }

    /// <summary>测量专用诊断端口；保留原内置公式，记录每次完整合法根候选的攻击或零治疗标记。</summary>
    private sealed class EffectCounter
    {
        /// <summary>完成根 Wait 零治疗标记的合法移动候选数。</summary>
        internal int Movements;
        /// <summary>完成根 Attack 物伤处理的有效目标候选数。</summary>
        internal int Targets;

        /// <summary>开始单个采样前归零，不影响运行时身份或随机。</summary>
        internal void Reset()
        {
            Movements = 0;
            Targets = 0;
        }

        /// <summary>只包装两项可精确投影的内置处理器，Buff 等类型化注册原样使用。</summary>
        internal BattleEffectRegistry Registry()
        {
            var registrations = new List<BattleEffectProcessorRegistration>();
            var handlers = new List<IBattleEffectHandler>();
            foreach (var registration in BattleBuiltInEffectProcessors.Create())
            {
                if (registration.EffectId == BattleEffectIds.PhysicalDamage || registration.EffectId == BattleEffectIds.Heal)
                {
                    handlers.Add(new CountingHandler(registration.Handler, this));
                }
                else
                {
                    registrations.Add(registration);
                }
            }

            return BattleEffectRegistry.CreateWithProcessors(registrations, handlers, false);
        }
    }

    /// <summary>测试诊断包装；仅计数，验证与结果由原生产 Handler 完成，不保留上下文或候选。</summary>
    private sealed class CountingHandler : IBattleEffectHandler
    {
        /// <summary>生产注册提供的原处理器，所有验证与数值结果仍委托给它。</summary>
        private readonly IBattleEffectHandler inner;
        /// <summary>当前 fixture 独占的标量计数器。</summary>
        private readonly EffectCounter counter;
        public string EffectId => inner.EffectId;

        /// <summary>借用原处理器和计数器；不持有候选上下文。</summary>
        internal CountingHandler(IBattleEffectHandler inner, EffectCounter counter)
        {
            this.inner = inner;
            this.counter = counter;
        }

        /// <summary>完整保留生产内容验证。</summary>
        public void Validate(BattleEffectDefinition effect)
        {
            inner.Validate(effect);
        }

        /// <summary>记录可识别的根效果，随后返回原生产处理器的全部结果。</summary>
        public IReadOnlyList<BattleEffectOutcome> Resolve(BattleEffectContext context, BattleEffectDefinition effect)
        {
            if (context.AbilityId == BattleAbilityIds.Wait)
            {
                counter.Movements++;
            }
            else if (context.AbilityId == BattleAbilityIds.Attack && EffectId == BattleEffectIds.PhysicalDamage)
            {
                counter.Targets++;
            }

            return inner.Resolve(context, effect);
        }
    }

    /// <summary>单次生产调用的完成状态；AI16 工作量、AI64 有界观测及延迟门槛分别判定。</summary>
    private struct WorkResult
    {
        /// <summary>生产调用满足对应实验条件；AI64 不要求生成全部请求点。</summary>
        internal bool Success;
        /// <summary>真实 AI 规划是否触发应急待机。</summary>
        internal bool Fallback;
        /// <summary>生产规划实际生成并去重的候选数。</summary>
        internal int Candidates;
        /// <summary>完整候选的事实数，或分拆诊断的结果数量。</summary>
        internal int Facts;
        /// <summary>直接入口调用数；AI 完整攻击循环由循环计数精确恢复，中止时仅为已完成下界。</summary>
        internal int EvaluationCalls;
        /// <summary>为假时 Evaluate 数仅是已完成根效果的下界，绝不用于通过工作量门槛。</summary>
        internal bool EvaluationCountExact;
        /// <summary>生产 AI 返回的真实空间查询次数。</summary>
        internal int PlannerQueries;
        /// <summary>生产 AI 返回的活动毫秒数；外部样本另测整个调用。</summary>
        internal double PlannerElapsedMilliseconds;
        /// <summary>实际规划遵守默认生成点、查询与时间保护；正常预算回退单独保留。</summary>
        internal bool PlanningBounded;
        /// <summary>计时结束后在同初态真实 Runtime 上提交该意图成功。</summary>
        internal bool PlanSubmittable;
        /// <summary>计时区间外核对的权威世界、RNG 与递增序号隔离结果。</summary>
        internal bool AuthorityUnchanged;
        /// <summary>生产返回的原始计划，只保留引用以便计时区间外验证选中意图。</summary>
        internal BattleAiPlan Plan;
        /// <summary>拒绝、回退或不足工作量的原始诊断。</summary>
        internal string Diagnostic;
    }

#if BATTLE_ALLOCATION_DIAGNOSTICS
    /// <summary>独立诊断中的逐候选原始字节、归因闭合和完整实际工作量。</summary>
    private struct AllocationSample
    {
        /// <summary>整个真实 Evaluate 在当前线程上的新增托管字节。</summary>
        internal long Bytes;
        /// <summary>全部方法排除子调用后的字节之和，必须等于整次新增字节。</summary>
        internal long AttributedBytes;
        /// <summary>本次候选实际进入的同步方法体数量，包含无分配调用。</summary>
        internal long Calls;
        /// <summary>候选可用并完成真实生产评估。</summary>
        internal bool Success;
        /// <summary>伤害及八条反应产生的完整事实数量。</summary>
        internal int Facts;
        /// <summary>真实伤害处理器已完成的根攻击次数。</summary>
        internal int AttackEffects;
        /// <summary>失败原文在关闭计数器后生成，避免污染生产分配。</summary>
        internal string Diagnostic;
    }
#endif

    /// <summary>预先分配的原始样本槽，不在计时区间写 CSV 或强制 GC。</summary>
    private struct Sample
    {
        /// <summary>单次调用的原始 Stopwatch 刻度。</summary>
        internal long Ticks;
        /// <summary>单次当前线程的新增托管分配字节。</summary>
        internal long Allocated;
        /// <summary>调用期间第零代收集次数。</summary>
        internal int Gc0;
        /// <summary>调用期间第一代收集次数。</summary>
        internal int Gc1;
        /// <summary>调用期间第二代收集次数。</summary>
        internal int Gc2;
        /// <summary>真实根 Wait 处理器完成次数。</summary>
        internal int Movements;
        /// <summary>真实根 Attack 处理器完成次数。</summary>
        internal int Targets;
        /// <summary>本次调用结果，含生产计划引用以便计时结束后校验。</summary>
        internal WorkResult Work;
    }

    /// <summary>每轮独立汇总，使用全部样本的最近秩分位数，门槛不跨轮平均。</summary>
    private sealed class Summary
    {
        /// <summary>固定负载名称。</summary>
        internal readonly string Load;
        /// <summary>生产入口或诊断操作名称。</summary>
        internal readonly string Operation;
        /// <summary>本轮最近秩中位毫秒数。</summary>
        internal readonly double P50;
        /// <summary>本轮最近秩第九十五百分位毫秒数。</summary>
        internal readonly double P95;
        /// <summary>本轮最近秩第九十九百分位毫秒数。</summary>
        internal readonly double P99;
        /// <summary>保留全部样本后的最大毫秒数。</summary>
        internal readonly double Worst;
        /// <summary>本轮每操作平均新增分配字节。</summary>
        internal readonly double MeanAllocation;
        /// <summary>本轮单次最大分配字节，用于分配门槛。</summary>
        internal readonly long MaximumAllocation;
        /// <summary>本轮全部调用的分配字节总和。</summary>
        internal readonly long TotalAllocation;
        /// <summary>本轮调用区间内第零代收集总数。</summary>
        internal readonly int Gc0;
        /// <summary>本轮调用区间内第一代收集总数。</summary>
        internal readonly int Gc1;
        /// <summary>本轮调用区间内第二代收集总数。</summary>
        internal readonly int Gc2;
        /// <summary>本轮拒绝、异常或不足声明工作量的样本数。</summary>
        internal readonly int Failures;
        /// <summary>本轮真实 AI 回退次数。</summary>
        internal readonly int Fallbacks;
        /// <summary>本轮单次 Evaluate 次数最小值；中止时结合精确标记解读。</summary>
        internal readonly int MinimumEvaluations;
        /// <summary>本轮单次 Evaluate 次数最大值。</summary>
        internal readonly int MaximumEvaluations;
        /// <summary>本轮实际生成候选数最小值。</summary>
        internal readonly int MinimumCandidates;
        /// <summary>本轮实际生成候选数最大值。</summary>
        internal readonly int MaximumCandidates;

        /// <summary>只从当前轮全部样本计算汇总，既不裁剪也不跨轮混算。</summary>
        internal Summary(string load, string operation, int round, string phase, Sample[] samples, double cpu)
        {
            Load = load;
            Operation = operation;
            var times = samples.Select(sample => sample.Ticks).OrderBy(ticks => ticks).ToArray();
            P50 = Percentile(times, 0.5);
            P95 = Percentile(times, 0.95);
            P99 = Percentile(times, 0.99);
            Worst = Milliseconds(times[times.Length - 1]);
            TotalAllocation = samples.Sum(sample => sample.Allocated);
            MeanAllocation = (double)TotalAllocation / samples.Length;
            MaximumAllocation = samples.Max(sample => sample.Allocated);
            Gc0 = samples.Sum(sample => sample.Gc0);
            Gc1 = samples.Sum(sample => sample.Gc1);
            Gc2 = samples.Sum(sample => sample.Gc2);
            Failures = samples.Count(sample => !sample.Work.Success);
            Fallbacks = samples.Count(sample => sample.Work.Fallback);
            MinimumEvaluations = samples.Min(sample => sample.Work.EvaluationCalls);
            MaximumEvaluations = samples.Max(sample => sample.Work.EvaluationCalls);
            MinimumCandidates = samples.Min(sample => sample.Work.Candidates);
            MaximumCandidates = samples.Max(sample => sample.Work.Candidates);
        }

        /// <summary>按向上取整的最近秩选取实际样本，再换算为毫秒。</summary>
        private static double Percentile(long[] sorted, double percentile)
        {
            return Milliseconds(sorted[Math.Max(0, (int)Math.Ceiling(percentile * sorted.Length) - 1)]);
        }

        /// <summary>生成与门槛有关的标量诊断，原始样本仍保存在 CSV。</summary>
        internal string Describe()
        {
            return "P95=" + P95.ToString("F6", Invariant) + "ms;P99=" + P99.ToString("F6", Invariant)
                + "ms;max_alloc=" + MaximumAllocation + ";failed=" + Failures;
        }
    }

    /// <summary>门槛判定原文；缺少工作量或数学对照时保留失败或阻断，不修改标准。</summary>
    private sealed class Gate
    {
        /// <summary>契约实验编号或 fixture 审计分组。</summary>
        internal readonly string Experiment;
        /// <summary>实际运行的负载规格。</summary>
        internal readonly string Load;
        /// <summary>操作、轮次和门槛所属对象。</summary>
        internal readonly string Operation;
        /// <summary>通过、失败或因缺少完整证明而阻断。</summary>
        internal readonly string Status;
        /// <summary>真实数值或原始阻断原因。</summary>
        internal readonly string Observed;
        /// <summary>运行前已经确定的门槛。</summary>
        internal readonly string Limit;

        /// <summary>冻结当前判断，不随之后输入或并行写入改变。</summary>
        internal Gate(string experiment, string load, string operation, string status, string observed, string limit)
        {
            Experiment = experiment;
            Load = load;
            Operation = operation;
            Status = status;
            Observed = observed;
            Limit = limit;
        }
    }

    /// <summary>跨检查点保留少量计数，永远不保存压力候选、事件批次或退役实例的强引用。</summary>
    private sealed class RetentionProgress
    {
        /// <summary>各角色已经提交的压力根数，维持独立四步维护周期。</summary>
        internal readonly int[] ActorRoots;
        /// <summary>累计刷新、替换、移除、恢复次数，含独立标记的预热。</summary>
        internal readonly long[] Operations = new long[4];
        /// <summary>检查点清理使用的额外生产 Submit 根数。</summary>
        internal int CleanupRoots;

        /// <summary>仅分配标量计数，不缓存任何活动或退役领域对象。</summary>
        internal RetentionProgress(int actors)
        {
            ActorRoots = new int[actors];
        }
    }

    /// <summary>清理后检查点的少量标量，不把被观察的世界图带入下一检查点。</summary>
    private sealed class Retained
    {
        /// <summary>完整 GC 后、审计分配之前观测的托管存活字节。</summary>
        internal readonly long Bytes;
        /// <summary>清理后当前世界活动图的数量指纹。</summary>
        internal readonly string DomainCounts;
        /// <summary>退役 Buff 弱引用抽查仍存活的个数。</summary>
        internal readonly int RetiredAlive;
        /// <summary>当前时间轴中尚未清除的失效条目数。</summary>
        internal readonly int InvalidTimeline;

        /// <summary>仅保存字节和数量指纹，允许旧世界和候选被收集。</summary>
        internal Retained(long bytes, string domainCounts, int retiredAlive, int invalidTimeline)
        {
            Bytes = bytes;
            DomainCounts = domainCounts;
            RetiredAlive = retiredAlive;
            InvalidTimeline = invalidTimeline;
        }
    }

    /// <summary>UTF8 原始 CSV 写入器；覆盖已有输出由 Main 禁止，所有文本字段正确保留换行和引号。</summary>
    private sealed class Csv : IDisposable
    {
        /// <summary>本实验独占的 UTF8 文件流，缓冲区有界且按阶段显式刷新。</summary>
        private readonly StreamWriter writer;

        /// <summary>在新的实验目录创建带列名的 CSV。</summary>
        internal Csv(string name, params string[] columns)
        {
            writer = new StreamWriter(Path.Combine(output, name), false, new UTF8Encoding(false), 65536);
            Row(columns.Cast<object>().ToArray());
        }

        /// <summary>按文化无关格式和 CSV 引号规则保存一行，文本允许保留换行。</summary>
        internal void Row(params object[] cells)
        {
            writer.WriteLine(string.Join(",", cells.Select(cell => "\""
                + Convert.ToString(cell, Invariant)?.Replace("\"", "\"\"") + "\"")));
        }

        /// <summary>在每轮或检查点完成后落盘，保留中途失败前的原始记录。</summary>
        internal void Flush()
        {
            writer.Flush();
        }

        /// <summary>由拥有当前实验的 Main 或局部 using 关闭文件流。</summary>
        public void Dispose()
        {
            writer.Dispose();
        }
    }
}

#if BATTLE_ALLOCATION_DIAGNOSTICS
/// <summary>
/// 仅在 PERF 生成的诊断编译中使用的同步方法体分配计数器。
/// 所有数组在采样前分配；活动区间不创建对象，不记录耗时，也不进入普通生产编译。
/// </summary>
internal static class PerformanceAllocationTrace
{
    /// <summary>同步核心调用栈的诊断容量；超过容量即失败，不静默丢弃调用。</summary>
    private const int StackCapacity = 1024;
    /// <summary>预先分配的调用帧，保存该层进入字节及已闭合的子调用字节。</summary>
    private static Frame[] frames;
    /// <summary>当前活动帧数，End 时必须回到零。</summary>
    private static int depth;
    /// <summary>只允许已明确绑定的同步线程计数，避免异步混入后伪造完整归因。</summary>
    private static int threadId;
    /// <summary>安装计数器后仍只在单次真实 Evaluate 内启用。</summary>
    private static bool active;
    /// <summary>方法 ID 加一后的矩阵边长；零号表示诊断外层调用者。</summary>
    internal static int Stride
    {
        get;
        private set;
    }
    /// <summary>各方法聚合的实际调用次数与包含／排除子调用的字节。</summary>
    internal static Counter[] Methods
    {
        get;
        private set;
    }
    /// <summary>以 caller*Stride+callee 索引的调用边聚合，预先分配以避免热区字典增长。</summary>
    internal static Counter[] Edges
    {
        get;
        private set;
    }
    /// <summary>当前单次候选的全部排除子调用字节之和。</summary>
    internal static long SampleExclusiveBytes
    {
        get;
        private set;
    }
    /// <summary>当前单次候选已退出的方法体数量。</summary>
    internal static long SampleCalls
    {
        get;
        private set;
    }

    /// <summary>在候选外一次性准备全部槽位，避免首次出现的调用边给生产样本增加分配。</summary>
    internal static void Initialize(int stride)
    {
        Stride = stride;
        Methods = new Counter[stride];
        Edges = new Counter[checked(stride * stride)];
        frames = new Frame[StackCapacity];
        threadId = Environment.CurrentManagedThreadId;
    }

    /// <summary>每个预热／正式阶段在热区外清空累计；保留全部预分配对象。</summary>
    internal static void Reset()
    {
        Array.Clear(Methods);
        Array.Clear(Edges);
    }

    /// <summary>在计量前打开一个同步候选窗口，本方法自身不创建对象。</summary>
    internal static void Begin()
    {
        if (active || depth != 0 || Environment.CurrentManagedThreadId != threadId)
        {
            throw new InvalidOperationException("分配诊断窗口或同步线程不匹配");
        }

        SampleExclusiveBytes = 0;
        SampleCalls = 0;
        active = true;
    }

    /// <summary>候选返回或抛错后关闭窗口，检查所有 using 作用域已经按栈顺序退出。</summary>
    internal static void End()
    {
        active = false;
        if (depth != 0)
        {
            throw new InvalidOperationException("分配诊断调用栈未闭合");
        }
    }

    /// <summary>由 PERF 的 Roslyn 生成步骤在原方法体外插入，非采样调用返回零成本空值域。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static Scope Enter(int methodId)
    {
        if (!active)
        {
            return default;
        }

        if (depth == frames.Length || Environment.CurrentManagedThreadId != threadId)
        {
            throw new InvalidOperationException("分配诊断栈容量或线程限制被突破");
        }

        frames[depth] = new Frame
        {
            MethodId = methodId,
            AllocatedBefore = GC.GetAllocatedBytesForCurrentThread()
        };
        depth++;
        return new Scope(methodId);
    }

    /// <summary>退出时精确扣除已闭合子调用，分配只记到一个最内层被覆盖的方法体。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Exit(int methodId)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        depth--;
        var frame = frames[depth];
        if (frame.MethodId != methodId)
        {
            throw new InvalidOperationException("分配诊断作用域退出顺序错误");
        }

        var inclusive = allocated - frame.AllocatedBefore;
        var exclusive = inclusive - frame.ChildrenBytes;
        var parentId = depth > 0 ? frames[depth - 1].MethodId : 0;
        Methods[methodId].Add(inclusive, exclusive);
        Edges[checked(parentId * Stride + methodId)].Add(inclusive, exclusive);
        if (depth > 0)
        {
            frames[depth - 1].ChildrenBytes += inclusive;
        }

        SampleExclusiveBytes += exclusive;
        SampleCalls++;
    }

    /// <summary>值类型 using 作用域；具体类型 Dispose 调用不装箱，不分配委托。</summary>
    internal readonly struct Scope : IDisposable
    {
        /// <summary>零表示计数窗口外的空作用域；正数为编译映射中的方法 ID。</summary>
        private readonly int methodId;

        /// <summary>仅保存标量身份，创建作用域不产生堆对象。</summary>
        internal Scope(int identifier)
        {
            methodId = identifier;
        }

        /// <summary>原生产方法体按正常返回或异常路径退出时统一闭合该层字节。</summary>
        public void Dispose()
        {
            if (methodId > 0)
            {
                Exit(methodId);
            }
        }
    }

    /// <summary>单个方法或调用边在一个采样阶段内累计的纯标量槽。</summary>
    internal struct Counter
    {
        /// <summary>该方法体或该直接调用边的真实进入次数。</summary>
        internal long Calls;
        /// <summary>包含其全部子调用的总分配，不能跨父子方法直接相加。</summary>
        internal long InclusiveBytes;
        /// <summary>扣除已覆盖子调用后的总分配，全部方法的该列可相加。</summary>
        internal long ExclusiveBytes;
        /// <summary>单次调用所观察到的最大包含子调用字节。</summary>
        internal long MaximumBytes;

        /// <summary>按已退出的一次方法体累加，热区仅更新当前数组中的值类型字段。</summary>
        internal void Add(long inclusive, long exclusive)
        {
            Calls++;
            InclusiveBytes += inclusive;
            ExclusiveBytes += exclusive;
            MaximumBytes = Math.Max(MaximumBytes, inclusive);
        }
    }

    /// <summary>一个尚未退出的方法体的进入字节与直接子调用累计。</summary>
    private struct Frame
    {
        /// <summary>该帧对应的编译时方法标识。</summary>
        internal int MethodId;
        /// <summary>生产方法体执行前的当前线程累计字节。</summary>
        internal long AllocatedBefore;
        /// <summary>已退出的直接子方法包含字节之和。</summary>
        internal long ChildrenBytes;
    }
}
#endif

#if BATTLE_ALLOCATION_GENERATOR
/// <summary>
/// 仅在 PERF 的 obj 中生成同步方法体计数版本；原始 Core 文件始终只读。
/// 使用已安装 SDK 的 Roslyn 解析，不替换任何业务表达式、绑定遍历或事件捕获。
/// </summary>
internal static class PerformanceAllocationSourceGenerator
{
    /// <summary>参数依次为本项目生成目录、方法映射 CSV 和编译时的全部原始 Core 路径。</summary>
    private static int Main(string[] arguments)
    {
        if (arguments.Length < 3)
        {
            throw new ArgumentException("需要生成目录、方法映射和原始 Core 文件");
        }

        var directory = Path.GetFullPath(arguments[0]);
        var manifest = Path.GetFullPath(arguments[1]);
        Directory.CreateDirectory(directory);
        foreach (var previous in Directory.EnumerateFiles(directory, "*.cs"))
        {
            File.Delete(previous);
        }

        var rows = new StringBuilder("id,path,line,type,member,status\n");
        var methodId = 0;
        var fileIndex = 0;
        foreach (var path in arguments.Skip(2).OrderBy(item => item, StringComparer.Ordinal))
        {
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path),
                new CSharpParseOptions(LanguageVersion.CSharp9), path);
            var root = tree.GetRoot();
            var identifiers = new Dictionary<BlockSyntax, int>();
            foreach (var body in root.DescendantNodes().OfType<BlockSyntax>())
            {
                if (!(body.Parent is BaseMethodDeclarationSyntax) && !(body.Parent is AccessorDeclarationSyntax))
                {
                    continue;
                }

                var declaration = body.Parent;
                var type = string.Join(".", declaration.Ancestors().OfType<TypeDeclarationSyntax>()
                    .Reverse().Select(item => item.Identifier.ValueText));
                var member = declaration switch
                {
                    MethodDeclarationSyntax method => method.Identifier.ValueText,
                    ConstructorDeclarationSyntax constructor => constructor.Identifier.ValueText + ".ctor",
                    DestructorDeclarationSyntax destructor => destructor.Identifier.ValueText + ".finalize",
                    OperatorDeclarationSyntax operation => "operator " + operation.OperatorToken.ValueText,
                    ConversionOperatorDeclarationSyntax conversion => "operator " + conversion.Type,
                    AccessorDeclarationSyntax accessor => accessor.Parent.Parent is PropertyDeclarationSyntax property
                        ? property.Identifier.ValueText + "." + accessor.Keyword.ValueText
                        : "accessor." + accessor.Keyword.ValueText,
                    _ => declaration.Kind().ToString()
                };
                var asynchronous = declaration is MethodDeclarationSyntax asyncMethod
                    && asyncMethod.Modifiers.Any(SyntaxKind.AsyncKeyword);
                var iterator = body.DescendantNodes().OfType<YieldStatementSyntax>().Any();
                var status = asynchronous ? "skipped-async" : iterator ? "skipped-iterator" : "instrumented";
                methodId++;
                rows.Append(methodId).Append(',').Append(Escape(Path.GetFullPath(path))).Append(',')
                    .Append(tree.GetLineSpan(declaration.Span).StartLinePosition.Line + 1).Append(',')
                    .Append(Escape(type)).Append(',').Append(Escape(member)).Append(',').Append(status).Append('\n');
                if (!asynchronous && !iterator)
                {
                    identifiers.Add(body, methodId);
                }
            }

            var generated = root.ReplaceNodes(identifiers.Keys, (original, rewritten) =>
            {
                var scope = (UsingStatementSyntax)SyntaxFactory.ParseStatement(
                    "using (var __performanceAllocation = global::PerformanceAllocationTrace.Enter("
                    + identifiers[original].ToString(CultureInfo.InvariantCulture) + ")) {}");
                return SyntaxFactory.Block(scope.WithStatement(rewritten)).WithTriviaFrom(original);
            });
            var filename = (++fileIndex).ToString("D3", CultureInfo.InvariantCulture) + "-" + Path.GetFileName(path);
            File.WriteAllText(Path.Combine(directory, filename), generated.ToFullString(), new UTF8Encoding(false));
        }

        File.WriteAllText(manifest, rows.ToString(), new UTF8Encoding(false));
        Console.WriteLine("PERF allocation source map: " + fileIndex + " Core files, " + methodId + " method bodies");
        return 0;
    }

    /// <summary>保留完整原路径和方法名，使用标准 CSV 引号处理逗号、换行及双引号。</summary>
    private static string Escape(string value)
    {
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
#endif
