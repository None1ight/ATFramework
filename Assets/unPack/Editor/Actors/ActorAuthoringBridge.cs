using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;

namespace ATFramework.Editor.Actors
{
    /// <summary>进程结果保留原始 stdout/stderr，异构 diagnostics 无需猜测字段即可完整呈现。</summary>
    internal sealed class ActorAuthoringProcessResult
    {
        // 当前或本次结果对应的后台协议命令。
        public string Command;
        // 进程真实退出码，启动失败时为负值。
        public int ExitCode;
        // 完整标准输出，仅在进程结束后读取为协议快照。
        public string StandardOutput = "";
        // 完整标准错误，保留工具诊断而不混入 JSON。
        public string StandardError = "";
        // 进程启动或管道交换失败的说明。
        public string Failure = "";
        // 等待超出预期时长的提示，不将最终成功的写入误报为失败。
        public string Warning = "";
    }

    /// <summary>
    /// 同一 Editor 内只允许一个 Actor bridge 作业。管道读写、等待与超时均在后台进行；
    /// Unity 状态与完成回调只在 EditorApplication.update 中访问。
    /// </summary>
    [InitializeOnLoad]
    internal static class ActorAuthoringBridge
    {
        private const string RelativeScriptPath = "Tools/BattleContent/actor_authoring.py";
        private const int ReadWriteTimeoutMilliseconds = 120000;
        private const int PipelineTimeoutMilliseconds = 900000;
        // 当前后台作业，主线程收齐结果前持续占有单写入门禁。
        private static Task<ActorAuthoringProcessResult> pending;
        // 当前作业启动时的编辑器时间，单位为秒。
        private static double startedAt;

        // 后台进程结束后，仅在编辑器主线程派发结果。
        public static event Action<ActorAuthoringProcessResult> Completed;
        /// <summary>是否仍有尚未由主线程接纳结果的后台作业。</summary>
        public static bool IsBusy => pending != null;
        /// <summary>当前或本次结果对应的后台协议命令。</summary>
        public static string Command { get; private set; } = "";
        /// <summary>当前作业已运行的秒数，仅在编辑器主线程查询。</summary>
        public static double ElapsedSeconds => IsBusy ? EditorApplication.timeSinceStartup - startedAt : 0;

        /// <summary>注册退出门禁，防止仍在写表或导表时关闭编辑器。</summary>
        static ActorAuthoringBridge()
        {
            EditorApplication.wantsToQuit += CanQuit;
        }

        /// <summary>
        /// 主线程启动并锁定程序集重载，避免写表或发布过程中丢失进程所有权。
        /// 编辑器退出须等作业结束；不提供可能中断正式发布的强杀按钮。
        /// </summary>
        public static void Start(string projectRoot, string command, string input = null)
        {
            if (IsBusy)
            {
                throw new InvalidOperationException("已有 Actor bridge 作业正在运行。");
            }

            if (command != "read" && command != "save" && command != "validate" && command != "export")
            {
                throw new ArgumentException("未知 Actor bridge 命令。", nameof(command));
            }

            var scriptPath = Path.Combine(projectRoot, RelativeScriptPath);
            if (!File.Exists(scriptPath))
            {
                throw new FileNotFoundException("主会话尚未提供 Actor authoring bridge。", scriptPath);
            }

            EditorApplication.LockReloadAssemblies();
            try
            {
                Command = command;
                startedAt = EditorApplication.timeSinceStartup;
                pending = Task.Run(() => Run(projectRoot, scriptPath, command, input));
                EditorApplication.update += Poll;
            }
            catch
            {
                EditorApplication.UnlockReloadAssemblies();
                throw;
            }
        }

        /// <summary>在后台启动工具、并发排空输出管道并等待真实退出，不访问 Unity 对象。</summary>
        private static async Task<ActorAuthoringProcessResult> Run(
            string projectRoot, string scriptPath, string command, string input)
        {
            var result = new ActorAuthoringProcessResult
            {
                Command = command,
                ExitCode = -1
            };

            try
            {
                var python = ResolvePythonExecutable(out var pythonPrefixArguments);
                var scriptArguments = "\"" + scriptPath.Replace("\"", "\\\"") + "\" " + command;
                var startInfo = new ProcessStartInfo
                {
                    FileName = python,
                    Arguments = string.IsNullOrEmpty(pythonPrefixArguments)
                        ? scriptArguments
                        : pythonPrefixArguments + " " + scriptArguments,
                    WorkingDirectory = projectRoot,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    StandardInputEncoding = new UTF8Encoding(false)
                };
                startInfo.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                startInfo.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
                if (command == "validate" || command == "export")
                {
                    startInfo.EnvironmentVariables["BATTLE_CONTENT_DOTNET"] = ResolveDotnetExecutable();
                }

                using (var process = new Process
                {
                    StartInfo = startInfo
                })
                {
                    process.Start();
                    var output = process.StandardOutput.ReadToEndAsync();
                    var error = process.StandardError.ReadToEndAsync();
                    var timeout = command == "validate" || command == "export"
                        ? PipelineTimeoutMilliseconds : ReadWriteTimeoutMilliseconds;
                    var completion = Exchange(process, input, output, error, result);
                    if (await Task.WhenAny(completion, Task.Delay(timeout)).ConfigureAwait(false) != completion)
                    {
                        // 超时后不强杀 writer；继续持有门禁与管道，直到真实退出，避免并发导出。
                        result.Warning = "作业超过预期时长，已等待真实退出；结果以最终退出码和协议响应为准。";
                    }

                    await completion.ConfigureAwait(false);
                }
            }
            catch (Exception exception)
            {
                result.Failure = exception.GetType().Name + ": " + exception.Message;
            }

            return result;
        }

        /// <summary>按显式环境变量、PATH 与平台习惯查找 Python 3 解释器，避开 Windows Store 占位桩。</summary>
        private static string ResolvePythonExecutable(out string prefixArguments)
        {
            prefixArguments = "";
            var configured = Environment.GetEnvironmentVariable("BATTLE_CONTENT_PYTHON");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured;
            }

            var isWindows = Path.DirectorySeparatorChar == '\\';
            if (!isWindows)
            {
                return "python3";
            }

            var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
            foreach (var executableName in new[] { "python.exe", "python3.exe" })
            {
                foreach (var directory in directories)
                {
                    if (string.IsNullOrWhiteSpace(directory)
                        || directory.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    var candidate = Path.Combine(directory.Trim('"'), executableName);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            foreach (var directory in directories)
            {
                if (string.IsNullOrWhiteSpace(directory))
                {
                    continue;
                }

                var launcher = Path.Combine(directory.Trim('"'), "py.exe");
                if (File.Exists(launcher))
                {
                    prefixArguments = "-3";
                    return launcher;
                }
            }

            throw new FileNotFoundException("找不到 Python 3；请安装 Python 3.9+，或在启动 Unity 前配置 BATTLE_CONTENT_PYTHON 绝对路径。");
        }

        /// <summary>GUI 启动的 Unity 不一定继承终端 PATH；沿显式配置、PATH 和标准安装目录查找现有 SDK。</summary>
        private static string ResolveDotnetExecutable()
        {
            var configured = Environment.GetEnvironmentVariable("BATTLE_CONTENT_DOTNET");
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured;
            }

            var isWindows = Path.DirectorySeparatorChar == '\\';
            var executableName = isWindows ? "dotnet.exe" : "dotnet";
            var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
            foreach (var directory in directories)
            {
                if (string.IsNullOrWhiteSpace(directory))
                {
                    continue;
                }

                var candidate = Path.Combine(directory.Trim('"'), executableName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            var standardDirectories = isWindows
                ? new[]
                {
                    Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "",
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet")
                }
                : new[]
                {
                    Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "",
                    "/usr/local/share/dotnet",
                    "/usr/share/dotnet",
                    "/opt/homebrew/bin",
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet")
                };
            foreach (var directory in standardDirectories)
            {
                if (string.IsNullOrWhiteSpace(directory))
                {
                    continue;
                }

                var candidate = Path.Combine(directory, executableName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            throw new FileNotFoundException("找不到 .NET SDK；请安装工程所需 SDK，或在启动 Unity 前配置 BATTLE_CONTENT_DOTNET 绝对路径。");
        }

        /// <summary>异步写入保存载荷并收齐双输出管道，最后记录真实退出码。</summary>
        private static async Task Exchange(Process process, string input, Task<string> output,
            Task<string> error, ActorAuthoringProcessResult result)
        {
            try
            {
                if (input != null)
                {
                    await process.StandardInput.WriteAsync(input).ConfigureAwait(false);
                }
            }
            catch (IOException exception)
            {
                result.Failure = "bridge 提前关闭 stdin：" + exception.Message;
            }
            finally
            {
                process.StandardInput.Close();
            }

            await Task.WhenAll(output, error).ConfigureAwait(false);
            process.WaitForExit();
            result.StandardOutput = await output.ConfigureAwait(false);
            result.StandardError = await error.ConfigureAwait(false);
            result.ExitCode = process.ExitCode;
        }

        /// <summary>在编辑器主线程收取已完成结果并释放重载锁，再通知窗口。</summary>
        private static void Poll()
        {
            if (pending == null || !pending.IsCompleted)
            {
                return;
            }

            var finished = pending;
            pending = null;
            EditorApplication.update -= Poll;
            EditorApplication.UnlockReloadAssemblies();
            var result = finished.IsFaulted
                ? new ActorAuthoringProcessResult
                {
                    Command = Command,
                    ExitCode = -1,
                    Failure = finished.Exception.Message
                }
                : finished.Result;
            Completed?.Invoke(result);
        }

        /// <summary>后台作业未结束时阻止编辑器退出，避免遗失 writer 所有权。</summary>
        private static bool CanQuit()
        {
            if (!IsBusy)
            {
                return true;
            }

            EditorUtility.DisplayDialog("Actor 作业仍在运行", "请等待当前写表或导表作业退出后再关闭 Unity。", "返回");
            return false;
        }
    }
}
