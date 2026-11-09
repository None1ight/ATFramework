namespace ATFramework.CodeStyle
{
    /// <summary>保存本次运行的输入路径和模式，所有相对路径都以目标仓库为基准。</summary>
    internal sealed record CliOptions(
        string Command,
        string Repository,
        string ScopePath,
        string ExceptionsPath,
        bool LayoutOnly,
        string? JsonPath,
        IReadOnlyList<string> Defines)
    {
        /// <summary>供终端直接查阅的命令约定。</summary>
        internal const string Help = """
            CodeStyle check [repo] [--scope path] [--layout-only] [--json path]
            CodeStyle api-manifest [repo] [--scope path] [--json path]
            CodeStyle snapshot [repo] [--scope path] [--json path]
            CodeStyle self-test

            可选：--exceptions path 指定逐行长行例外；--define SYMBOL 可重复。
            默认从当前目录向上寻找 Tools/CodeStyle/scope.json。
            退出码：0 通过；1 检查或自检失败；2 参数、配置或读写错误。
            """;

        /// <summary>解析参数并拒绝无法识别的选项，避免拼写错误造成静默放宽范围。</summary>
        internal static CliOptions Parse(IReadOnlyList<string> arguments)
        {
            string command = arguments.Count == 0 ? "help" : arguments[0];
            if (command is "--help" or "-h")
            {
                command = "help";
            }

            if (command is not ("help" or "self-test" or "check" or "api-manifest" or "snapshot"))
            {
                throw new ArgumentException($"未知命令：{command}。使用 --help 查看用法。");
            }

            string? repository = null;
            string scope = "Tools/CodeStyle/scope.json";
            string exceptions = "Tools/CodeStyle/exceptions.json";
            string? json = null;
            bool layoutOnly = false;
            List<string> defines = new List<string>();
            for (int index = 1; index < arguments.Count; index++)
            {
                string argument = arguments[index];
                switch (argument)
                {
                    case "--scope":
                        scope = ReadValue(arguments, ref index);
                        break;
                    case "--exceptions":
                        exceptions = ReadValue(arguments, ref index);
                        break;
                    case "--json":
                        json = ReadValue(arguments, ref index);
                        break;
                    case "--define":
                        defines.Add(ReadValue(arguments, ref index));
                        break;
                    case "--layout-only":
                        layoutOnly = true;
                        break;
                    default:
                        if (argument.StartsWith('-') || repository != null)
                        {
                            throw new ArgumentException($"无法识别参数：{argument}。");
                        }

                        repository = argument;
                        break;
                }
            }

            repository = Path.GetFullPath(repository ?? FindRepository());
            if (layoutOnly && command != "check")
            {
                throw new ArgumentException("--layout-only 仅用于 check。");
            }

            return new CliOptions(
                command,
                repository,
                Resolve(repository, scope),
                Resolve(repository, exceptions),
                layoutOnly,
                json == null ? null : Resolve(repository, json),
                defines);
        }

        /// <summary>读取选项值，同时防止把下一个选项误当成文件名。</summary>
        private static string ReadValue(IReadOnlyList<string> arguments, ref int index)
        {
            string option = arguments[index];
            index++;
            if (index >= arguments.Count || arguments[index].StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"{option} 缺少值。");
            }

            return arguments[index];
        }

        /// <summary>从当前目录寻找范围配置；帮助和自检允许在仓库外运行。</summary>
        private static string FindRepository()
        {
            DirectoryInfo? directory = new DirectoryInfo(Environment.CurrentDirectory);
            while (directory != null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "Tools/CodeStyle/scope.json")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            return Environment.CurrentDirectory;
        }

        /// <summary>规范化输入路径；导出文件仅在明确指定 --json 时写入。</summary>
        private static string Resolve(string repository, string path)
        {
            return Path.GetFullPath(path, repository);
        }
    }
}
