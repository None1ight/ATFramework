using System;
using System.IO;
using System.Reflection;

namespace ATFramework.Tests.BattleNumerics
{
    /// <summary>无外部测试包的独立执行入口，返回非零表示至少一项精确契约失败。</summary>
    internal static class Program
    {
        /// <summary>按固定例、随机差分及原型测量顺序执行，失败时打印现场并返回非零。</summary>
        private static int Main(string[] arguments)
        {
            try
            {
                var coreMode = typeof(Program).Assembly.GetCustomAttribute<AssemblyMetadataAttribute>().Value;
                Console.WriteLine("NUM core-mode=" + coreMode);
                DiagnosticsScenarios.Run();
                if (Array.IndexOf(arguments, "--diagnostics-only") >= 0)
                {
                    Console.WriteLine("PASS assertions=" + NumericAssert.Assertions);
                    return 0;
                }

                var folder = coreMode == "Current" ? "current-core" : "frozen-core";
                var directoryIndex = Array.IndexOf(arguments, "--artifact-directory");
                var artifactDirectory = directoryIndex >= 0
                    ? Path.GetFullPath(arguments[directoryIndex + 1])
                    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../artifacts", folder));
                Directory.CreateDirectory(artifactDirectory);
                File.Copy(Path.Combine(AppContext.BaseDirectory, "numerics-build-inputs.txt"),
                    Path.Combine(artifactDirectory, "build-inputs.txt"), true);
                AttributeScenarios.RunFixed();
                Console.WriteLine("PASS fixed attribute and scale contracts");
                RandomScenarios.Run();
                if (Array.IndexOf(arguments, "--fixed-only") < 0)
                {
                    AttributeScenarios.RunDifferential(artifactDirectory);
                    if (Array.IndexOf(arguments, "--skip-benchmarks") < 0)
                    {
                        NumericsBenchmarks.Run(artifactDirectory, coreMode);
                    }
                }

                Console.WriteLine("PASS assertions=" + NumericAssert.Assertions);
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                return 1;
            }
        }
    }
}
