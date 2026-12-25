using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using ATFramework.Battle;
using UnityEngine;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;
using RuntimeApplication = UnityEngine.Application;

namespace ATFramework.Unity.Battle.Verification
{
    /// <summary>按需复验 Player Mono 的固定 L1 与完整 AI；普通游玩不会创建或运行本入口。</summary>
    public sealed class BattleBuffPlayerPerformance : MonoBehaviour
    {
        private const int Rounds = 3;
        private const int MicroWarmup = 1000;
        private const int MicroSamples = 10000;
        private const int AiWarmup = 100;
        private const int AiSamples = 1000;
        /// <summary>与生产AI为最终提交保留的空间查询次数一致，Unity程序集不直接访问Core内部常量。</summary>
        private const int ReservedSubmitQueries = 4;
        private const long BuffDurationAt = 1000000000000;
        private const string SeedAbility = "perf.player.seed";
        /// <summary>原始 CSV 始终使用句点表示小数。</summary>
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        /// <summary>保留所有失败轮次，最终退出码不能掩盖前面失败。</summary>
        private readonly List<string> failures = new List<string>();
        /// <summary>本次独占输出目录，由显式启动参数提供。</summary>
        private string output;
        /// <summary>所有轮次共用的只读权威世界，候选调用不得修改它。</summary>
        private Fixture fixture;
        /// <summary>与独立 AI16 测量相同的固定地形，完整保留默认生成与查询预算。</summary>
        private Fixture ai16Fixture;
        /// <summary>Player 实际线程累计分配读数，无模拟或堆大小替代。</summary>
        private Func<long> allocatedBytes;
        /// <summary>Mono线程累计API不可用时，由Development Player官方Profiler原生元数据独立测量字节。</summary>
        private bool useNativeAllocation;
        /// <summary>恢复本入口启动前的Profiler状态，不把分配诊断开销混入正式延迟。</summary>
        private bool profilerEnabledBefore;
        /// <summary>仅在已捕获原状态后允许恢复，避免未启动的组件销毁时关闭外部 Profiler。</summary>
        private bool profilerStateCaptured;
        /// <summary>恢复后禁止轮次清理再次覆盖原状态。</summary>
        private bool profilerStateRestored;
        /// <summary>生命周期取消后不再启动后续样本或分配后端。</summary>
        private bool cancellationRequested;
        /// <summary>正常结尾写完结果后，销毁不再追加取消失败。</summary>
        private bool measurementFinished;
        /// <summary>同步样本结束前延后恢复，先让当前线程关闭已开启的分配 scope。</summary>
        private bool sampleInProgress;
        /// <summary>记录实际启用且经过正向校准的计量来源。</summary>
        private string allocationMethod;

        /// <summary>仅接受显式 Development Player 参数，单独进程复验以免与交互烟测争用 CPU。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Activate()
        {
            if (Debug.isDebugBuild && Environment.GetCommandLineArgs().Contains("-battle-buff-performance"))
            {
                new GameObject("BattleBuff.PlayerPerformance").AddComponent<BattleBuffPlayerPerformance>();
            }
        }

        /// <summary>
        /// 先完成全部无 native 订阅的延迟轮，再校准并独立测量完整分配轮。
        /// 各轮之间让出一帧；整体退出始终恢复入口前的 Profiler 状态。
        /// </summary>
        private IEnumerator Start()
        {
            profilerEnabledBefore = Profiler.enabled;
            profilerStateCaptured = true;
            try
            {
                RuntimeApplication.runInBackground = true;
                Time.timeScale = 0;
                var arguments = Environment.GetCommandLineArgs();
                if (Prepare(arguments))
                {
                    var measurements = new List<RoundMeasurement>();
                    foreach (var operation in new[] { "fork", "evaluate", "ai16", "ai64" })
                    {
                        for (var round = 1; round <= Rounds; round++)
                        {
                            measurements.Add(new RoundMeasurement(operation, round));
                        }
                    }

                    foreach (var measurement in measurements)
                    {
                        if (cancellationRequested)
                        {
                            break;
                        }

                        MeasurePass(measurement, false);
                        yield return null;
                    }

                    var allocationReady = !cancellationRequested && PrepareAllocationMeasurement();
                    foreach (var measurement in measurements)
                    {
                        if (cancellationRequested)
                        {
                            break;
                        }

                        if (allocationReady)
                        {
                            MeasurePass(measurement, true);
                        }

                        Summarize(measurement);
                        yield return null;
                    }
                }

                var status = failures.Count == 0 ? "PASS" : "FAIL";
                File.WriteAllLines(Path.Combine(output, "result.txt"),
                    new[] { status, "L1=4 actors; each 8 buffs,24 layers,32 modifiers,8 bindings" }.Concat(failures));
                UnityEngine.Debug.Log("[BattleBuffPerformance] " + status + " output=" + output);
                measurementFinished = true;
            }
            finally
            {
                RestoreProfilerState();
            }

            if (!cancellationRequested)
            {
                RuntimeApplication.Quit(failures.Count == 0 ? 0 : 1);
            }
        }

        /// <summary>组件禁用时取消后续轮次；不依赖 Unity 是否会释放协程枚举器。</summary>
        private void OnDisable()
        {
            CancelMeasurement();
        }

        /// <summary>销毁也走同一幂等恢复入口，未启动的组件不会修改 Profiler。</summary>
        private void OnDestroy()
        {
            CancelMeasurement();
        }

        /// <summary>外部退出请求同样保留入口前的 Profiler 状态。</summary>
        private void OnApplicationQuit()
        {
            CancelMeasurement();
        }

        /// <summary>只登记一次取消；同步 scope 若尚未结束，由样本 finally 完成恢复。</summary>
        private void CancelMeasurement()
        {
            if (profilerStateCaptured && !measurementFinished && !cancellationRequested)
            {
                cancellationRequested = true;
                failures.Add("cancelled: performance measurement interrupted");
            }

            RestoreProfilerState();
        }

        /// <summary>仅活动计量流程可以临时切换状态，已恢复或已取消后不再覆盖外部状态。</summary>
        private void SetMeasurementProfiler(bool enabled)
        {
            if (profilerStateCaptured && !profilerStateRestored && !cancellationRequested)
            {
                Profiler.enabled = enabled;
            }
        }

        /// <summary>捕获之前、重复调用及 scope 内调用均不写状态；结束 scope 后恢复原值一次。</summary>
        private void RestoreProfilerState()
        {
            if (!profilerStateCaptured || profilerStateRestored || sampleInProgress)
            {
                return;
            }

            Profiler.enabled = profilerEnabledBefore;
            profilerStateRestored = true;
        }

        /// <summary>固定环境和精确负载；此阶段不初始化、调用或订阅 native 分配计量器。</summary>
        private bool Prepare(string[] arguments)
        {
            try
            {
                var outputIndex = Array.IndexOf(arguments, "-battle-perf-output");
                output = outputIndex >= 0 && outputIndex + 1 < arguments.Length
                    ? arguments[outputIndex + 1]
                    : Path.Combine(RuntimeApplication.persistentDataPath, "BattleBuffPerformance");
                Directory.CreateDirectory(output);
                SetMeasurementProfiler(false);
                fixture = new Fixture();
                ai16Fixture = new Fixture(true);
                var identityIndex = Array.IndexOf(arguments, "-battle-perf-candidate");
                var identity = identityIndex >= 0 && identityIndex + 1 < arguments.Length ? arguments[identityIndex + 1] : "unspecified";
                Require(identity != "unspecified", "缺少构建候选指纹参数");
                File.WriteAllLines(Path.Combine(output, "environment.txt"), new[]
                {
                    "utc=" + DateTime.UtcNow.ToString("O", Invariant),
                    "candidate=" + identity,
                    "build_guid=" + RuntimeApplication.buildGUID,
                    "unity=" + RuntimeApplication.unityVersion,
                    "backend=" + ScriptingBackend(),
                    "operating_system=" + SystemInfo.operatingSystem,
                    "processor=" + SystemInfo.processorType,
                    "processor_count=" + SystemInfo.processorCount,
                    "memory_mib=" + SystemInfo.systemMemorySize,
                    "stopwatch_frequency=" + Stopwatch.Frequency,
                    "development=" + Debug.isDebugBuild,
                    "measurement_order=all latency rounds; allocation initialization/calibration; all allocation rounds",
                    "allocation_sampling=separate full-size pass for both managed and native counters",
                    "latency_profiler_enabled=false",
                    "setup=public Submit of self-targeted seed ability; all measured calls use production Runtime",
                    "coverage=L1 Fork/Evaluate and AI16/64; "
                        + "retention and numeric differential use Standalone evidence"
                });
                File.WriteAllText(Path.Combine(output, "summary.csv"),
                    "operation,round,samples,p95_ms,p99_ms,worst_ms,max_allocated_bytes,failures,"
                        + "min_evaluations,max_evaluations,status,allocation_samples,allocation_method,"
                        + "bounded_behavior_status,workload_comparability,workload_matches,workload_differences,"
                        + "workload_unproven,expected_samples,latency_attempted,allocation_attempted,"
                        + "allocation_min_evaluations,allocation_max_evaluations\n");
                return true;
            }
            catch (Exception exception)
            {
                failures.Add("prepare: " + exception);
                return false;
            }
        }

        /// <summary>仅在全部延迟轮结束后选择计量后端；校准失败保留延迟原始数据并使最终结果失败。</summary>
        private bool PrepareAllocationMeasurement()
        {
            try
            {
                var method = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", BindingFlags.Public | BindingFlags.Static);
                if (method != null)
                {
                    allocatedBytes = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), method);
                }

                PrepareAllocationCounter();
                File.AppendAllLines(Path.Combine(output, "environment.txt"), new[]
                {
                    "allocation_method=" + allocationMethod,
                    "allocation_profiler_enabled=" + useNativeAllocation,
                    "allocation_scope=current synchronous thread; work is paired by operation/round/sample"
                });
                return true;
            }
            catch (Exception exception)
            {
                failures.Add("allocation-prepare: " + exception);
                return false;
            }
        }

        /// <summary>以空区间和不同尺寸数组校准；存在API但返回0不算可用，禁止用存活堆大小替代。</summary>
        private void PrepareAllocationCounter()
        {
            File.WriteAllText(Path.Combine(output, "allocation-probes.csv"),
                "method,probe,payload_bytes,observed_bytes,events,invalid_metadata,failure_stage,error,cleanup_error\n");
            if (allocatedBytes != null)
            {
                var warmup = ProbeAllocation(false, 64);
                WriteProbe("managed-thread", "warmup", 64, warmup);
                var empty = ProbeAllocation(false, -1);
                var small = ProbeAllocation(false, 64);
                var large = ProbeAllocation(false, 8192);
                var repeated = ProbeAllocation(false, 64);
                WriteProbe("managed-thread", "empty", -1, empty);
                WriteProbe("managed-thread", "small", 64, small);
                WriteProbe("managed-thread", "large", 8192, large);
                WriteProbe("managed-thread", "repeated-small", 64, repeated);
                if (warmup.Success && ValidProbes(empty, small, large, repeated))
                {
                    allocationMethod = "GC.GetAllocatedBytesForCurrentThread";
                    return;
                }
            }

            Require(RuntimeApplication.platform == RuntimePlatform.OSXPlayer
                || RuntimeApplication.platform == RuntimePlatform.OSXEditor, "当前Player没有经过校准的分配字节计量后端");
            Require(NativeAllocation.Initialize() == 1, "原生GC.Alloc元数据接口不可用");
            useNativeAllocation = true;
            SetMeasurementProfiler(true);
            try
            {
                GC.KeepAlive(new byte[64]);
                var warmup = ProbeAllocation(true, 64);
                WriteProbe("native-GC.Alloc", "warmup", 64, warmup);
                Require(warmup.Success, "原生分配探针预热失败，详见 allocation-probes.csv");
                var empty = ProbeAllocation(true, -1);
                var small = ProbeAllocation(true, 64);
                var large = ProbeAllocation(true, 8192);
                var repeated = ProbeAllocation(true, 64);
                WriteProbe("native-GC.Alloc", "empty", -1, empty);
                WriteProbe("native-GC.Alloc", "small", 64, small);
                WriteProbe("native-GC.Alloc", "large", 8192, large);
                WriteProbe("native-GC.Alloc", "repeated-small", 64, repeated);
                Require(ValidProbes(empty, small, large, repeated)
                    && small.AllocationEvents > 0 && large.AllocationEvents > 0,
                    "原生GC.Alloc字节计量未通过正向校准或区间隔离");
                allocationMethod = "IUnityProfilerCallbacks.GC.Alloc.Int64Metadata";
            }
            finally
            {
                SetMeasurementProfiler(false);
            }
        }

        /// <summary>仅数组分配进入scope；引用保持到读数结束，避免优化删除正向探针。</summary>
        private Sample ProbeAllocation(bool native, int payloadBytes)
        {
            var sample = new Sample
            {
                Allocated = -1,
                AllocationEvents = -1,
                InvalidMetadata = -1
            };
            var before = 0L;
            var scopeStarted = false;
            var stage = "begin";
            byte[] payload = null;
            sampleInProgress = true;
            try
            {
                if (native)
                {
                    Require(NativeAllocation.Begin() == 1, "原生分配探针无法开始");
                    scopeStarted = true;
                }
                else
                {
                    before = allocatedBytes();
                }

                stage = "allocate";
                payload = payloadBytes < 0 ? null : new byte[payloadBytes];
                sample.Success = true;
            }
            catch (Exception exception)
            {
                sample.Failure = exception;
                sample.FailureStage = stage;
            }
            finally
            {
                try
                {
                    if (scopeStarted)
                    {
                        sample.Allocated = NativeAllocation.End(out sample.AllocationEvents, out sample.InvalidMetadata);
                    }
                    else if (!native && stage != "begin")
                    {
                        sample.Allocated = allocatedBytes() - before;
                        sample.InvalidMetadata = 0;
                    }
                }
                catch (Exception exception)
                {
                    sample.CleanupFailure = exception;
                    sample.Success = false;
                    if (sample.Failure == null)
                    {
                        sample.FailureStage = "end";
                    }
                }
                finally
                {
                    sampleInProgress = false;
                    GC.KeepAlive(payload);
                    if (cancellationRequested)
                    {
                        RestoreProfilerState();
                    }
                }
            }

            return sample;
        }

        /// <summary>空区间为0；大数组响应实际尺寸，重复小数组必须有相同字节且不混入前次scope。</summary>
        private static bool ValidProbes(Sample empty, Sample small, Sample large, Sample repeated)
        {
            return empty.Success && small.Success && large.Success && repeated.Success
                && empty.Allocated == 0 && empty.InvalidMetadata == 0
                && small.Allocated >= 64 && small.Allocated < 8192 && small.InvalidMetadata == 0
                && large.Allocated >= 8192 && large.Allocated > small.Allocated && large.InvalidMetadata == 0
                && repeated.Allocated == small.Allocated && repeated.InvalidMetadata == 0;
        }

        /// <summary>原始探针数据保留在正式测量之外，0返回值也必须可核对。</summary>
        private void WriteProbe(string method, string probe, int payloadBytes, Sample sample)
        {
            File.AppendAllText(Path.Combine(output, "allocation-probes.csv"), string.Join(",", method, probe,
                payloadBytes.ToString(Invariant), sample.Allocated.ToString(Invariant),
                sample.AllocationEvents.ToString(Invariant), sample.InvalidMetadata.ToString(Invariant),
                CsvValue(sample.FailureStage), CsvValue(sample.Failure), CsvValue(sample.CleanupFailure)) + "\n");
        }

        /// <summary>
        /// 同一 operation/round 分别写延迟与完整分配 pass，不在正式样本之间写盘。
        /// 异常时先结束样本 scope，再在 finally 落盘已完成前缀及失败位置，缺额不能成为完整轮次。
        /// </summary>
        private void MeasurePass(RoundMeasurement measurement, bool allocationPass)
        {
            var operation = measurement.Operation;
            var measuredFixture = operation == "ai16" ? ai16Fixture : fixture;
            var warmup = operation.StartsWith("ai", StringComparison.Ordinal) ? AiWarmup : MicroWarmup;
            var pass = measurement.Latency;
            if (allocationPass)
            {
                pass = new PassMeasurement(measurement.Latency.Samples.Length);
                measurement.Allocation = pass;
            }

            var phase = allocationPass ? "allocation-setup" : "latency-setup";
            var sampleIndex = -1;
            var formalPhase = allocationPass ? "allocation-measure" : "measure";
            try
            {
                using (var writer = new StreamWriter(
                    Path.Combine(output, operation + "-" + measurement.Round + ".csv"), allocationPass))
                {
                    if (!allocationPass)
                    {
                        writer.WriteLine("phase,sample,elapsed_ticks,elapsed_ms,allocated_bytes,success,evaluate_calls,"
                            + "evaluate_count_exact,requested_candidates,generated_candidates,legal_movements,"
                            + "valid_targets,planner_queries,fallback,diagnostic,allocation_events,invalid_metadata,"
                            + "bounded_behavior_success,workload_available,workload_comparability,failure_stage,error,cleanup_error");
                    }

                    Exception passFailure = null;
                    try
                    {
                        var before = measuredFixture.Fingerprint();
                        SetMeasurementProfiler(allocationPass && useNativeAllocation);
                        phase = allocationPass ? "allocation-warmup" : "warmup";
                        for (var index = 0; index < warmup; index++)
                        {
                            sampleIndex = index;
                            Require(!cancellationRequested, "计量已取消");
                            var sample = TakeSample(operation, measuredFixture, allocationPass);
                            WriteSample(writer, phase, index, sample);
                            Require(sample.Success, operation + " 预热失败，详见原始 CSV: " + index);
                        }

                        phase = allocationPass ? "allocation-gc" : "latency-gc";
                        sampleIndex = -1;
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                        phase = formalPhase;
                        for (var index = 0; index < pass.Samples.Length; index++)
                        {
                            sampleIndex = index;
                            Require(!cancellationRequested, "计量已取消");
                            var sample = TakeSample(operation, measuredFixture, allocationPass);
                            if (allocationPass)
                            {
                                sample.Comparability = CompareWorkload(operation, measurement.Latency.Samples[index], sample);
                            }

                            pass.Samples[index] = sample;
                            pass.Recorded++;
                            Require(sample.Failure == null && sample.CleanupFailure == null,
                                operation + " 样本异常，详见原始 CSV: " + index);
                            pass.Completed++;
                        }

                        phase = allocationPass ? "allocation-world-check" : "latency-world-check";
                        sampleIndex = -1;
                        Require(!cancellationRequested, "计量已取消");
                        Require(measuredFixture.Fingerprint() == before, "测量更改了权威世界");
                        pass.Finished = true;
                    }
                    catch (Exception exception)
                    {
                        passFailure = exception;
                        failures.Add(operation + "/round" + measurement.Round + "/" + phase
                            + "/sample" + sampleIndex + ": " + exception);
                    }
                    finally
                    {
                        SetMeasurementProfiler(false);
                        for (var index = 0; index < pass.Recorded; index++)
                        {
                            var sample = pass.Samples[index];
                            WriteSample(writer, formalPhase, index, sample);
                            sample.Diagnostic = null;
                            sample.Failure = null;
                            sample.CleanupFailure = null;
                            pass.Samples[index] = sample;
                        }

                        if (passFailure != null)
                        {
                            WriteSample(writer, phase + "-failure", sampleIndex, new Sample
                            {
                                Ticks = -1,
                                Allocated = -1,
                                AllocationEvents = -1,
                                InvalidMetadata = -1,
                                FailureStage = phase,
                                Failure = passFailure
                            });
                        }

                        writer.Flush();
                    }
                }
            }
            catch (Exception exception)
            {
                pass.Finished = false;
                failures.Add(operation + "/round" + measurement.Round + "/" + phase
                    + "/sample" + sampleIndex + "/output: " + exception);
            }
            finally
            {
                SetMeasurementProfiler(false);
            }
        }

        /// <summary>
        /// 仅真实调用进入计时及分配区间；Begin、执行、End 的异常保留为不同证据。
        /// 失败样本也返回标量和原异常，由调用方在 scope 外写盘，未知读数使用 -1。
        /// </summary>
        private Sample TakeSample(string operation, Fixture measuredFixture, bool allocationPass)
        {
            var sample = new Sample
            {
                Ticks = -1,
                Allocated = -1,
                AllocationEvents = -1,
                InvalidMetadata = -1
            };
            var allocation = 0L;
            var counterStarted = false;
            var scopeStarted = false;
            var executionCompleted = false;
            var stage = "begin";
            sampleInProgress = true;
            try
            {
                measuredFixture.Counter.Reset();
                if (allocationPass)
                {
                    if (useNativeAllocation)
                    {
                        Require(NativeAllocation.Begin() == 1, "原生分配scope无法开始");
                        scopeStarted = true;
                    }
                    else
                    {
                        allocation = allocatedBytes();
                    }

                    counterStarted = true;
                }

                stage = "execute";
                var start = Stopwatch.GetTimestamp();
                try
                {
                    sample = measuredFixture.Execute(operation);
                }
                finally
                {
                    sample.Ticks = Stopwatch.GetTimestamp() - start;
                }

                executionCompleted = true;
            }
            catch (Exception exception)
            {
                sample.Failure = exception;
                sample.FailureStage = stage;
            }
            finally
            {
                sample.Allocated = -1;
                sample.AllocationEvents = -1;
                sample.InvalidMetadata = -1;
                try
                {
                    if (scopeStarted)
                    {
                        sample.Allocated = NativeAllocation.End(out sample.AllocationEvents, out sample.InvalidMetadata);
                    }
                    else if (counterStarted)
                    {
                        sample.Allocated = allocatedBytes() - allocation;
                        sample.InvalidMetadata = 0;
                    }
                }
                catch (Exception exception)
                {
                    sample.CleanupFailure = exception;
                    if (sample.Failure == null)
                    {
                        sample.FailureStage = "end";
                    }
                }
                finally
                {
                    sampleInProgress = false;
                    if (cancellationRequested)
                    {
                        RestoreProfilerState();
                    }
                }
            }

            if (!executionCompleted)
            {
                sample.LegalMovements = measuredFixture.Counter.Movements;
                sample.ValidTargets = measuredFixture.Counter.Targets;
            }

            sample.WorkloadAvailable = executionCompleted;
            sample.BehaviorSuccess = sample.Success;
            sample.Success &= sample.Failure == null && sample.CleanupFailure == null;
            if (allocationPass)
            {
                if (useNativeAllocation)
                {
                    sample.Success &= sample.Allocated > 0 && sample.AllocationEvents > 0 && sample.InvalidMetadata == 0;
                }
                else
                {
                    sample.Success &= sample.Allocated >= 0;
                }
            }

            return sample;
        }

        /// <summary>
        /// 按同一序号比较可用工作量，不把匹配的下界当作精确同工。
        /// AI64 合法回退仍保留行为成功，但回退或计数不精确时不放行同工作量结论。
        /// </summary>
        private static WorkloadComparability CompareWorkload(string operation, Sample latency, Sample allocation)
        {
            if (!latency.WorkloadAvailable || !allocation.WorkloadAvailable)
            {
                return WorkloadComparability.Unproven;
            }

            if (latency.Evaluations != allocation.Evaluations
                || latency.ExactEvaluationCount != allocation.ExactEvaluationCount
                || latency.RequestedCandidates != allocation.RequestedCandidates
                || latency.GeneratedCandidates != allocation.GeneratedCandidates
                || latency.LegalMovements != allocation.LegalMovements
                || latency.ValidTargets != allocation.ValidTargets
                || latency.Queries != allocation.Queries
                || latency.Fallback != allocation.Fallback)
            {
                return WorkloadComparability.Different;
            }

            if (operation.StartsWith("ai", StringComparison.Ordinal)
                && (!latency.ExactEvaluationCount || !allocation.ExactEvaluationCount || latency.Fallback || allocation.Fallback))
            {
                return WorkloadComparability.Unproven;
            }

            return WorkloadComparability.Match;
        }

        /// <summary>
        /// 保留原门槛及最近秩口径；有界行为与同工作量证明分列，任一缺额或不可比都不能整体 PASS。
        /// 分配后端不可用时仍写出已完成的延迟轮，不把缺失分配数据伪装成零字节。
        /// </summary>
        private void Summarize(RoundMeasurement measurement)
        {
            try
            {
                var operation = measurement.Operation;
                var latency = measurement.Latency;
                var allocation = measurement.Allocation;
                var samples = latency.Samples.Take(latency.Recorded).ToArray();
                var allocations = new Sample[0];
                var allocationCompleted = 0;
                if (allocation != null)
                {
                    allocations = allocation.Samples.Take(allocation.Recorded).ToArray();
                    allocationCompleted = allocation.Completed;
                }

                var times = samples.Take(latency.Completed).Select(sample => sample.Ticks).OrderBy(value => value).ToArray();
                var p95 = -1.0;
                var p99 = -1.0;
                var worst = -1.0;
                if (times.Length > 0)
                {
                    p95 = Milliseconds(times[(int)Math.Ceiling(times.Length * 0.95) - 1]);
                    p99 = Milliseconds(times[(int)Math.Ceiling(times.Length * 0.99) - 1]);
                    worst = Milliseconds(times[times.Length - 1]);
                }

                var maximumAllocation = -1L;
                if (allocations.Length > 0)
                {
                    maximumAllocation = allocations.Max(sample => sample.Allocated);
                }

                var complete = latency.Finished && allocation != null && allocation.Finished;
                var failed = samples.Count(sample => !sample.Success) + allocations.Count(sample => !sample.Success);
                if (!complete)
                {
                    failed++;
                }

                var matches = allocations.Count(sample => sample.Comparability == WorkloadComparability.Match);
                var differences = allocations.Count(sample => sample.Comparability == WorkloadComparability.Different);
                var unproven = latency.Samples.Length - matches - differences;
                var comparable = complete && matches == latency.Samples.Length;
                var behaviorPassed = complete && samples.All(sample => sample.BehaviorSuccess)
                    && allocations.All(sample => sample.BehaviorSuccess);
                var passed = complete && failed == 0 && comparable;
                if (operation == "fork")
                {
                    passed &= p95 <= 0.5 && p99 <= 1 && maximumAllocation <= 128 * 1024;
                }
                else if (operation == "evaluate")
                {
                    passed &= p95 <= 2 && p99 <= 4 && maximumAllocation <= 512 * 1024;
                }
                else if (operation == "ai16")
                {
                    passed &= p95 <= 50 && p99 <= 100 && maximumAllocation <= 16 * 1024 * 1024;
                }

                var row = string.Join(",", operation, measurement.Round.ToString(Invariant),
                    latency.Completed.ToString(Invariant), p95.ToString("R", Invariant), p99.ToString("R", Invariant),
                    worst.ToString("R", Invariant), maximumAllocation.ToString(Invariant), failed.ToString(Invariant),
                    MinimumEvaluations(samples).ToString(Invariant), MaximumEvaluations(samples).ToString(Invariant),
                    passed ? "PASS" : "FAIL", allocationCompleted.ToString(Invariant), allocationMethod ?? "unavailable",
                    behaviorPassed ? "PASS" : "FAIL", comparable ? "COMPARABLE" : "INCOMPARABLE",
                    matches.ToString(Invariant), differences.ToString(Invariant), unproven.ToString(Invariant),
                    latency.Samples.Length.ToString(Invariant), latency.Recorded.ToString(Invariant),
                    allocations.Length.ToString(Invariant), MinimumEvaluations(allocations).ToString(Invariant),
                    MaximumEvaluations(allocations).ToString(Invariant));
                File.AppendAllText(Path.Combine(output, "summary.csv"), row + "\n");
                UnityEngine.Debug.Log("[BattleBuffPerformance] " + row);
                if (!passed)
                {
                    failures.Add(row);
                }

                measurement.Allocation = null;
            }
            catch (Exception exception)
            {
                failures.Add(measurement.Operation + "/round" + measurement.Round + "/summary: " + exception);
            }
        }

        /// <summary>只汇总实际取得工作量的样本，缺失数据保持 -1。</summary>
        private static int MinimumEvaluations(Sample[] samples)
        {
            var available = samples.Where(sample => sample.WorkloadAvailable).Select(sample => sample.Evaluations).ToArray();
            return available.Length == 0 ? -1 : available.Min();
        }

        /// <summary>最大值也不使用未执行样本的默认零值。</summary>
        private static int MaximumEvaluations(Sample[] samples)
        {
            var available = samples.Where(sample => sample.WorkloadAvailable).Select(sample => sample.Evaluations).ToArray();
            return available.Length == 0 ? -1 : available.Max();
        }

        /// <summary>在计时区间外写出一个未经筛选的原始样本。</summary>
        private static void WriteSample(StreamWriter writer, string phase, int index, Sample sample)
        {
            writer.WriteLine(string.Join(",", phase, index.ToString(Invariant), sample.Ticks.ToString(Invariant),
                Milliseconds(sample.Ticks).ToString("R", Invariant), sample.Allocated.ToString(Invariant),
                sample.Success ? "true" : "false", sample.Evaluations.ToString(Invariant),
                sample.ExactEvaluationCount ? "true" : "false", sample.RequestedCandidates.ToString(Invariant),
                sample.GeneratedCandidates.ToString(Invariant), sample.LegalMovements.ToString(Invariant),
                sample.ValidTargets.ToString(Invariant), sample.Queries.ToString(Invariant), sample.Fallback ? "true" : "false",
                CsvValue(sample.Diagnostic), sample.AllocationEvents.ToString(Invariant), sample.InvalidMetadata.ToString(Invariant),
                sample.BehaviorSuccess ? "true" : "false", sample.WorkloadAvailable ? "true" : "false",
                sample.Comparability.ToString(), CsvValue(sample.FailureStage), CsvValue(sample.Failure),
                CsvValue(sample.CleanupFailure)));
        }

        /// <summary>异常格式化也必须发生在计时和 scope 外，完整保留原始堆栈及 CSV 引号。</summary>
        private static string CsvValue(object value)
        {
            return "\"" + (value == null ? "" : value.ToString()).Replace("\"", "\"\"") + "\"";
        }

        /// <summary>用 Player 的真实计时器频率换算毫秒。</summary>
        private static double Milliseconds(long ticks)
        {
            return ticks * 1000.0 / Stopwatch.Frequency;
        }

        /// <summary>登记实际编译后端，避免将 Mono 结果算作 IL2CPP 证据。</summary>
        private static string ScriptingBackend()
        {
#if ENABLE_IL2CPP
            return "IL2CPP";
#else
            return "Mono";
#endif
        }

        /// <summary>任何工作量或运行条件不成立均使当前轮明确失败。</summary>
        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>按 operation/round 保留延迟标量，分配缓冲仅在对应 pass 使用。</summary>
        private sealed class RoundMeasurement
        {
            /// <summary>两 pass 共用的真实生产入口。</summary>
            internal readonly string Operation;
            /// <summary>原有三轮中的序号，从一开始。</summary>
            internal readonly int Round;
            /// <summary>全部延迟开始前预留；落盘后不跨 pass 持有诊断字符串或异常对象。</summary>
            internal readonly PassMeasurement Latency;
            /// <summary>后端可用后独立采集，汇总后释放。</summary>
            internal PassMeasurement Allocation;

            /// <summary>仅创建测量缓冲，不调用计量后端或改变生产负载。</summary>
            internal RoundMeasurement(string operation, int round)
            {
                Operation = operation;
                Round = round;
                var count = operation.StartsWith("ai", StringComparison.Ordinal) ? AiSamples : MicroSamples;
                Latency = new PassMeasurement(count);
            }
        }

        /// <summary>区分已尝试、完整结束和整轮完成，禁止把中断前缀当作缩小后的合格轮次。</summary>
        private sealed class PassMeasurement
        {
            /// <summary>预定规模的标量缓冲，仅 Recorded 前缀已经尝试。</summary>
            internal readonly Sample[] Samples;
            /// <summary>已取得的正式样本数，包含末尾发生异常的失败样本。</summary>
            internal int Recorded;
            /// <summary>真实调用及采集清理均正常返回的正式前缀长度；行为失败样本仍计入。</summary>
            internal int Completed;
            /// <summary>预热、完整正式循环和权威世界检查全部结束才为真。</summary>
            internal bool Finished;

            /// <summary>缓冲在任何单样本计时或 scope 开启之前分配。</summary>
            internal PassMeasurement(int count)
            {
                Samples = new Sample[count];
            }
        }

        /// <summary>配对只证明所记录的工作量口径；不精确的回退下界不能证明同工。</summary>
        private enum WorkloadComparability
        {
            NotCompared,
            Match,
            Different,
            Unproven
        }

        /// <summary>先保留标量和原异常供 scope 外落盘；之后清理引用，不保留候选或预览对象。</summary>
        private struct Sample
        {
            /// <summary>真实入口消耗的计时刻度。</summary>
            internal long Ticks;
            /// <summary>真实入口在当前线程新增的分配字节。</summary>
            internal long Allocated;
            /// <summary>实际完成的候选入口调用数。</summary>
            internal int Evaluations;
            /// <summary>无提前回退时由实际生成数与完成的移动根推导全部调用数。</summary>
            internal bool ExactEvaluationCount;
            /// <summary>本次请求的落点预算，AI64不要求每个生成点都可达。</summary>
            internal int RequestedCandidates;
            /// <summary>生产规划器实际生成且去重后的候选数。</summary>
            internal int GeneratedCandidates;
            /// <summary>完整通过生产校验的移动根数。</summary>
            internal int LegalMovements;
            /// <summary>完整通过生产校验的目标攻击根数。</summary>
            internal int ValidTargets;
            /// <summary>规划器实际消耗的空间查询数。</summary>
            internal int Queries;
            /// <summary>原行为要求与本 pass 的计量有效性均满足，不包含跨 pass 可比性。</summary>
            internal bool Success;
            /// <summary>AI 是否触发应急回退。</summary>
            internal bool Fallback;
            /// <summary>保留生产规划器的原始退化或选择原因，用于定位失败样本。</summary>
            internal string Diagnostic;
            /// <summary>原生scope实际观察到的分配事件数；普通计时pass不填作次数证明。</summary>
            internal long AllocationEvents;
            /// <summary>分配metadata缺失、类型不符或溢出的次数，非零必须拒绝放行。</summary>
            internal long InvalidMetadata;
            /// <summary>独立记录原生产入口的行为结果，不把 AI64 合法回退误称为业务失败。</summary>
            internal bool BehaviorSuccess;
            /// <summary>仅 Execute 正常返回后拥有完整工作量记录；异常样本的默认零值不能用来配对。</summary>
            internal bool WorkloadAvailable;
            /// <summary>分配样本与同 operation/round/index 延迟样本的工作量比较结果。</summary>
            internal WorkloadComparability Comparability;
            /// <summary>Begin、生产执行或采集结束的失败阶段，仅在区间外格式化输出。</summary>
            internal string FailureStage;
            /// <summary>保留原执行异常与堆栈至落盘结束，不被 End 异常覆盖。</summary>
            internal Exception Failure;
            /// <summary>独立保存关闭 scope 或读取累计计数时的异常。</summary>
            internal Exception CleanupFailure;
        }

        /// <summary>仅显式性能入口调用的macOS诊断插件；纯C#核心与正常玩法无此依赖。</summary>
        private static class NativeAllocation
        {
            /// <summary>显式接入官方Profiler接口；成功后才允许打开线程采集区间。</summary>
            [DllImport("BattleAllocationProbe", EntryPoint = "BattleAllocationProbeInitialize",
                CallingConvention = CallingConvention.Cdecl)]
            internal static extern int Initialize();

            /// <summary>复位并打开当前线程区间，拒绝嵌套或不可用的计量接口。</summary>
            [DllImport("BattleAllocationProbe", EntryPoint = "BattleAllocationProbeBegin", CallingConvention = CallingConvention.Cdecl)]
            internal static extern int Begin();

            /// <summary>关闭区间并返回实际字节、事件和错误数量；错误不能当成零分配。</summary>
            [DllImport("BattleAllocationProbe", EntryPoint = "BattleAllocationProbeEnd", CallingConvention = CallingConvention.Cdecl)]
            internal static extern long End(out long allocations, out long invalidMetadata);
        }

        /// <summary>负载与 Standalone L1 对齐；安装经公开能力入口，不自行实现结算或属性计算。</summary>
        private sealed class Fixture
        {
            /// <summary>不改变处理器行为的实际工作计数。</summary>
            internal readonly Counter Counter = new Counter();
            /// <summary>生产运行时，全部计时入口都委托它执行。</summary>
            private readonly BattleRuntime runtime;
            /// <summary>固定角色一攻击角色三的当前决策意图。</summary>
            private readonly BattleActionIntent attack;
            /// <summary>只在准备时通过反射绑定真实内部 Fork，计时期间不使用反射 Invoke。</summary>
            private readonly Func<object> fork;

            /// <summary>装配四角色固定负载并核对真实安装数量和伤害反应链。</summary>
            internal Fixture(bool ai16 = false)
            {
                var buffs = new List<BattleBuffDefinition>();
                var seedEffects = new List<BattleEffectDefinition>();
                for (var index = 0; index < 8; index++)
                {
                    var id = "perf.buff." + index;
                    buffs.Add(new BattleBuffDefinition(id, BattleBuffDurationKind.FixedAt, BuffDurationAt,
                        index == 7 ? BattleBuffStackPolicy.Replace : BattleBuffStackPolicy.StackAndRefresh,
                        3, tickIntervalAt: BuffDurationAt / 2, tickCount: 2,
                        modifiers: new[] { Modifier(index, id) }, tags: new[] { "perf.active" },
                        tickEffects: new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) },
                        reactions: new[] { new BattleReactionRule("perf.rule." + index + ".0",
                            BattleReactionTrigger.DamageDealt, BattleReactionTarget.Self,
                            new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) },
                            parameters: new BattleEffectParameters(baseValue: 1)) },
                        tickParameters: new BattleEffectParameters(baseValue: 1)));
                    seedEffects.Add(BattleEffectDefinition.FromSpec(new BattleApplyBuffSpec(id)));
                }

                var abilities = new List<BattleAbilityDefinition>(BattleBuiltInAbilities.Create());
                var waitIndex = abilities.FindIndex(ability => ability.AbilityId == BattleAbilityIds.Wait);
                var wait = abilities[waitIndex];
                abilities[waitIndex] = new BattleAbilityDefinition(wait.AbilityId, wait.DisplayName,
                    wait.Targeting, wait.Timing, new[] { BattleEffectDefinition.FromSpec(new BattleHealSpec()) }, wait.EpCost,
                    parameters: new BattleEffectParameters(baseValue: 0));
                abilities.Add(new BattleAbilityDefinition(SeedAbility, SeedAbility,
                    new BattleTargetingDefinition(BattleTargetKind.Self, BattleTargetRelation.Self),
                    new BattleTimingDefinition(100), seedEffects,
                    parameters: new BattleEffectParameters(stacks: 3)));
                var actors = new List<ActorDefinition>();
                var initial = new List<ActorInitialState>();
                var contributions = new List<BattleActorContribution>();
                var positions = new[] { new BattlePoint(0, 0), new BattlePoint(-20, -20),
                    new BattlePoint(15, 9), new BattlePoint(20, -9) };
                for (var index = 0; index < 4; index++)
                {
                    var actorId = index + 1;
                    actors.Add(new ActorDefinition(actorId, "性能角色" + actorId,
                        index < 2 ? BattleTeam.Player : BattleTeam.Enemy,
                        1000000, 100, 100, 60, 20, 20, 100, 8, 100, radius: 0.1,
                        aiStrategy: BattleAiStrategy.FullCandidates, abilities: abilities.Select(ability => ability.AbilityId)));
                    initial.Add(new ActorInitialState(actorId, positions[index], 900000, 100, 0));
                    contributions.Add(new BattleActorContribution(actorId,
                        BattleSourceIdentity.Relic("actor-" + actorId, "perf.permanent"), "perf.permanent." + actorId,
                        Enumerable.Range(0, 8).Select(modifier => Modifier(modifier, "perf.permanent." + modifier))));
                }

                var features = new BattleFeatureSet(new BattleBuffCatalog(buffs), contributions, 20261110, 0, "perf-common-v02");
                var definition = new BattleDefinition(actors, "perf-common-v02", abilities: abilities, features: features);
                runtime = BattleRuntime.Create(new BattleInitialSnapshot(definition, initial), new OpenSpace(ai16), Counter.Registry());
                var installed = new HashSet<int>();
                while (installed.Count < 4)
                {
                    var snapshot = Decision();
                    var actorId = snapshot.DecisionActorId.Value;
                    Require(installed.Add(actorId), "安装负载时重复获得行动权");
                    var submitted = runtime.Submit(BattleActionIntent.UseAbility(actorId, snapshot.DecisionToken.Value, SeedAbility));
                    Require(submitted.Accepted, submitted.Message);
                }

                var ready = Decision();
                Require(ready.DecisionActorId == 1, "L1 起手必须为角色1");
                foreach (var actor in ready.Actors)
                {
                    Require(actor.Buffs.Count == 8 && actor.Buffs.Sum(buff => buff.Layers.Count) == 24,
                        "L1 实际 Buff 或层数不匹配");
                    Require(actor.Buffs.Sum(buff => definition.Features.Buffs.Get(buff.BuffId).Reactions.Count) == 8,
                        "L1 反应绑定数不匹配");
                }

                attack = new BattleActionIntent(1, ready.DecisionToken.Value, BattleCommandKind.Attack, targetActorId: 3);
                var world = typeof(BattleRuntime).GetField("_world", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runtime);
                var data = world.GetType().GetField("_data", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(world);
                var forkMethod = data.GetType().GetMethod("Fork", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                fork = (Func<object>)Delegate.CreateDelegate(typeof(Func<object>), data, forkMethod);
                var proof = runtime.Evaluate(attack);
                Require(proof.IsValid && proof.Candidate.IsAvailable && proof.Candidate.CombatFacts.Count >= 9,
                    "L1 未经过完整伤害及八条实际反应");
            }

            /// <summary>有界推进到真实决策，不跳过时间轴或直接改写行动权。</summary>
            private BattleViewSnapshot Decision()
            {
                var snapshot = runtime.ReadSnapshot();
                var advances = 0;
                while (snapshot.Phase == BattlePhase.CanAdvance && advances++ < 64)
                {
                    runtime.Advance();
                    snapshot = runtime.ReadSnapshot();
                }

                Require(snapshot.Phase == BattlePhase.AwaitDecision, "Player fixture 无法进入决策: " + snapshot.Phase);
                return snapshot;
            }

            /// <summary>执行一个完整生产入口，返回真实成功及工作量。</summary>
            internal Sample Execute(string operation)
            {
                if (operation == "fork")
                {
                    GC.KeepAlive(fork());
                    return new Sample
                    {
                        Success = true
                    };
                }

                if (operation == "evaluate")
                {
                    var preview = runtime.Evaluate(attack);
                    return new Sample
                    {
                        Success = preview.IsValid && preview.Candidate != null && preview.Candidate.IsAvailable,
                        Evaluations = 1,
                        ExactEvaluationCount = true
                    };
                }

                var candidates = operation == "ai16" ? 16 : 64;
                var options = new BattleAiOptions();
                var plan = BattleAiPlanner.Plan(runtime, new BattleStopwatchClock(), options);
                var budgetFallback = plan.IsFallback && (plan.Diagnostic.Contains("时间保护:")
                    || plan.Diagnostic.Contains("空间查询预算耗尽") || plan.Diagnostic.Contains("候选点预算耗尽"));
                var bounded = plan.CandidateCount >= 0 && plan.CandidateCount <= options.MaxCandidates
                    && plan.QueryCount >= 0 && plan.QueryCount <= options.MaxQueries - ReservedSubmitQueries
                    && !double.IsNaN(plan.ElapsedMilliseconds) && !double.IsInfinity(plan.ElapsedMilliseconds)
                    && plan.ElapsedMilliseconds >= 0
                    && (budgetFallback || (!plan.IsFallback && plan.ElapsedMilliseconds < options.TimeoutMilliseconds));
                var complete = bounded && plan.Intent != null;
                if (candidates == 16)
                {
                    complete &= !plan.IsFallback && plan.CandidateCount >= candidates
                        && Counter.Movements == candidates && Counter.Targets == candidates * 2;
                }

                return new Sample
                {
                    Success = complete,
                    Fallback = plan.IsFallback,
                    Evaluations = plan.IsFallback ? Counter.Movements + Counter.Targets
                        : plan.CandidateCount + Counter.Movements * 2,
                    ExactEvaluationCount = !plan.IsFallback,
                    RequestedCandidates = candidates,
                    GeneratedCandidates = plan.CandidateCount,
                    LegalMovements = Counter.Movements,
                    ValidTargets = Counter.Targets,
                    Queries = plan.QueryCount,
                    Diagnostic = plan.Diagnostic
                };
            }

            /// <summary>核对测量前后修订、随机、资源和活动层未被预览写入。</summary>
            internal string Fingerprint()
            {
                var snapshot = runtime.ReadSnapshot();
                return snapshot.StateRevision + "|" + snapshot.DecisionToken + "|" + snapshot.RandomState + "|"
                    + snapshot.RandomWordsConsumed + "|" + string.Join(";", snapshot.Actors.Select(actor =>
                        actor.ActorId + ":" + actor.Hp + ":" + actor.Ep + ":" + actor.AttributeRevision + ":"
                        + string.Join("/", actor.Buffs.Select(buff => buff.InstanceId + ":" + buff.Layers.Count
                            + ":" + buff.RemainingTicks + ":" + buff.RemainingUses + ":" + buff.NextTickAt + ":" + buff.ExpiresAt))));
            }

            /// <summary>保持与 Standalone 相同的平加、加算率、独立倍率及派生依赖负载。</summary>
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
                        return BattleAttributeModifier.DerivedFlat(BattleAttributeId.Defense, BattleAttributeId.Attack, 100, id, "perf");
                }
            }
        }

        /// <summary>保留真实内置处理器，只统计实际完成的移动和攻击根候选。</summary>
        private sealed class Counter
        {
            /// <summary>完成待机根效果的合法移动候选数。</summary>
            internal int Movements;
            /// <summary>完成物理攻击根效果的目标候选数。</summary>
            internal int Targets;

            /// <summary>每次调用前清空标量计数，不更改运行时。</summary>
            internal void Reset()
            {
                Movements = 0;
                Targets = 0;
            }

            /// <summary>包装两个内置处理器，其余类型化注册保持原样。</summary>
            internal BattleEffectRegistry Registry()
            {
                var registrations = new List<BattleEffectProcessorRegistration>();
                var handlers = new List<IBattleEffectHandler>();
                var factory = typeof(BattleRuntime).Assembly.GetType("ATFramework.Battle.BattleBuiltInEffectProcessors");
                var create = factory.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic);
                var builtIns = (IEnumerable<BattleEffectProcessorRegistration>)create.Invoke(null, null);
                var handlerProperty = typeof(BattleEffectProcessorRegistration).GetProperty("Handler",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                foreach (var registration in builtIns)
                {
                    if (registration.EffectId == BattleEffectIds.PhysicalDamage || registration.EffectId == BattleEffectIds.Heal)
                    {
                        handlers.Add(new CountingHandler((IBattleEffectHandler)handlerProperty.GetValue(registration), this));
                    }
                    else
                    {
                        registrations.Add(registration);
                    }
                }

                return BattleEffectRegistry.CreateWithProcessors(registrations, handlers, false);
            }
        }

        /// <summary>只计数真实根调用，全部校验和结算仍使用原处理器。</summary>
        private sealed class CountingHandler : IBattleEffectHandler
        {
            /// <summary>原有内置处理器。</summary>
            private readonly IBattleEffectHandler inner;
            /// <summary>本负载独占的计数器。</summary>
            private readonly Counter counter;
            /// <summary>保持原处理器稳定标识。</summary>
            public string EffectId => inner.EffectId;

            /// <summary>借用原处理器和计数器，不持有候选状态。</summary>
            internal CountingHandler(IBattleEffectHandler inner, Counter counter)
            {
                this.inner = inner;
                this.counter = counter;
            }

            /// <summary>完整委托原内容校验。</summary>
            public void Validate(BattleEffectDefinition effect)
            {
                inner.Validate(effect);
            }

            /// <summary>计数后完整委托真实效果，不生成替代结果。</summary>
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

        /// <summary>与独立测量相同的固定地形；动态距离和占位继续由核心验证。</summary>
        private sealed class OpenSpace : IBattleSpace
        {
            /// <summary>AI16 内片半径、外片起始半径和左边界，单位米，扣除角色半径后容纳16合法点。</summary>
            private const double InnerRadiusMetres = 6.25;
            private const double OuterRadiusMetres = 8.5;
            private const double InnerLeftMetres = -0.25;
            /// <summary>冻结空间类型，不按候选编号或查询次数改变地图。</summary>
            private readonly bool ai16;

            /// <summary>固定静态地图版本。</summary>
            public long MapVersion => ai16 ? 2 : 1;

            /// <summary>仅AI16使用两片隔开的地表，其他负载保持开放平面。</summary>
            internal OpenSpace(bool ai16)
            {
                this.ai16 = ai16;
            }

            /// <summary>以真实端点建立完整直线路径。</summary>
            public BattlePathResult FindPath(BattlePoint start, BattlePoint destination, double actorRadius)
            {
                var points = new[] { start, destination };
                return IsPathWalkable(points, actorRadius)
                    ? new BattlePathResult(BattlePathStatus.Complete, points)
                    : new BattlePathResult(BattlePathStatus.Invalid, Array.Empty<BattlePoint>());
            }

            /// <summary>只允许有限坐标作为静态落点。</summary>
            public bool IsPointWalkable(BattlePoint point, double actorRadius)
            {
                return point.IsFinite && (!ai16 || IsInner(point, actorRadius)
                    || Radius(point) >= OuterRadiusMetres + actorRadius);
            }

            /// <summary>核对路径全部坐标有限，保持实际距离。</summary>
            public bool IsPathWalkable(IReadOnlyList<BattlePoint> points, double actorRadius)
            {
                if (!ai16)
                {
                    return points.All(point => point.IsFinite);
                }

                if (points.Count == 0 || points.Any(point => !IsPointWalkable(point, actorRadius)))
                {
                    return false;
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

            /// <summary>对角色中心执行内片半径与直边内缩，不截取生产候选。</summary>
            private static bool IsInner(BattlePoint point, double actorRadius)
            {
                return point.X >= InnerLeftMetres + actorRadius && Radius(point) <= InnerRadiusMetres - actorRadius;
            }

            /// <summary>空间几何使用米制距离，不替代任何属性计算。</summary>
            private static double Radius(BattlePoint point)
            {
                return Math.Sqrt(point.X * point.X + point.Z * point.Z);
            }

            /// <summary>开放平面允许有限端点间的视线。</summary>
            public bool HasLineOfSight(BattlePoint start, BattlePoint destination)
            {
                return start.IsFinite && destination.IsFinite;
            }
        }
    }
}
