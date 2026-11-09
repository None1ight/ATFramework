namespace ATFramework.CodeStyle
{
    /// <summary>执行只读规范检查、声明清单、语法快照或工具自检。</summary>
    internal static class Program
    {
        /// <summary>把命令行错误与检查失败区分为不同退出码。</summary>
        internal static int Main(string[] arguments)
        {
            try
            {
                CliOptions options = CliOptions.Parse(arguments);
                if (options.Command == "help")
                {
                    Console.WriteLine(CliOptions.Help);
                    return 0;
                }

                if (options.Command == "self-test")
                {
                    return SelfTests.Run();
                }

                ScopeDefinition scope = ScopeDefinition.Load(options.Repository, options.ScopePath);
                IReadOnlyList<SourceFile> files = scope.ReadFiles(options.Repository, options.Defines);
                if (options.JsonPath == options.ScopePath || options.JsonPath == options.ExceptionsPath ||
                    files.Any(file => options.JsonPath == Path.Combine(options.Repository, file.RelativePath)))
                {
                    throw new ArgumentException("报告路径不能覆盖范围配置、例外配置或被检查的源文件。");
                }

                if (options.Command == "api-manifest")
                {
                    IReadOnlyList<string> manifest = Snapshots.CreateApiManifest(files);
                    Output.WriteJson(options.JsonPath, manifest);
                    foreach (string signature in manifest)
                    {
                        Console.WriteLine(signature);
                    }

                    return 0;
                }

                if (options.Command == "snapshot")
                {
                    SyntaxSnapshot snapshot = Snapshots.Create(files);
                    Output.WriteJsonOrConsole(options.JsonPath, snapshot);
                    return 0;
                }

                LineLengthExceptions exceptions = LineLengthExceptions.Load(options.ExceptionsPath);
                StyleChecker checker = new StyleChecker(options.LayoutOnly, exceptions);
                List<StyleDiagnostic> diagnostics = files.SelectMany(checker.Check).ToList();
                diagnostics.AddRange(exceptions.ValidateUsage(files));
                diagnostics.Sort(StyleDiagnostic.Compare);
                CheckReport report = new CheckReport(
                    options.Repository,
                    options.LayoutOnly,
                    files.Count,
                    diagnostics);
                Output.WriteJson(options.JsonPath, report);
                foreach (StyleDiagnostic diagnostic in diagnostics)
                {
                    Console.WriteLine(
                        $"{diagnostic.Path}({diagnostic.Line},{diagnostic.Column}): " +
                        $"error {diagnostic.Rule}: {diagnostic.Message}");
                }

                Console.WriteLine($"检查 {files.Count} 个文件，发现 {diagnostics.Count} 项问题。");
                return diagnostics.Count == 0 ? 0 : 1;
            }
            catch (Exception exception) when (
                exception is ArgumentException or IOException or UnauthorizedAccessException or
                System.Text.Json.JsonException)
            {
                Console.Error.WriteLine(exception.Message);
                return 2;
            }
        }
    }
}
