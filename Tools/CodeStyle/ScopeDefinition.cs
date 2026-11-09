using System.Text.Json;

namespace ATFramework.CodeStyle
{
    /// <summary>按显式目录和文件建立检查边界；排除项使用精确路径或目录，不接受通配符。</summary>
    internal sealed class ScopeDefinition
    {
        /// <summary>递归包含的仓库相对目录。</summary>
        public string[] Directories { get; init; } = Array.Empty<string>();

        /// <summary>逐项包含的仓库相对 C# 文件。</summary>
        public string[] Files { get; init; } = Array.Empty<string>();

        /// <summary>排除的精确文件或目录；范围审查仍须解释每个排除。</summary>
        public string[] Exclude { get; init; } = Array.Empty<string>();

        /// <summary>读取并验证配置；未知字段报错，避免无效配置悄悄生效。</summary>
        internal static ScopeDefinition Load(string repository, string scopePath)
        {
            JsonSerializerOptions options = new JsonSerializerOptions(Output.JsonOptions)
            {
                UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
            };
            ScopeDefinition scope = JsonSerializer.Deserialize<ScopeDefinition>(File.ReadAllText(scopePath), options)
                ?? throw new ArgumentException("scope.json 不能为空。");
            foreach (string path in scope.Directories.Concat(scope.Files).Concat(scope.Exclude))
            {
                ResolveInside(repository, path);
            }

            return scope;
        }

        /// <summary>稳定读取去重后的文件；缺失的显式输入直接失败。</summary>
        internal IReadOnlyList<SourceFile> ReadFiles(string repository, IReadOnlyList<string> defines)
        {
            HashSet<string> paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (string directory in Directories)
            {
                string absolute = ResolveInside(repository, directory);
                if (!Directory.Exists(absolute))
                {
                    throw new ArgumentException($"检查目录不存在：{directory}");
                }

                foreach (string path in Directory.EnumerateFiles(absolute, "*.cs", SearchOption.AllDirectories))
                {
                    paths.Add(Path.GetFullPath(path));
                }
            }

            foreach (string path in Files)
            {
                string absolute = ResolveInside(repository, path);
                if (!File.Exists(absolute) || Path.GetExtension(absolute) != ".cs")
                {
                    throw new ArgumentException($"显式输入不是现有 C# 文件：{path}");
                }

                paths.Add(absolute);
            }

            string[] exclusions = Exclude.Select(path => ResolveInside(repository, path)).ToArray();
            SourceFile[] files = paths
                .Where(path => !exclusions.Any(exclusion => IsInsideOrEqual(exclusion, path)))
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(path => new SourceFile(
                    Path.GetRelativePath(repository, path).Replace('\\', '/'),
                    File.ReadAllText(path),
                    defines))
                .ToArray();
            if (files.Length == 0)
            {
                throw new ArgumentException("检查范围为空；请核对 directories/files/exclude。");
            }

            return files;
        }

        /// <summary>阻止范围配置意外读取目标仓库之外的路径。</summary>
        private static string ResolveInside(string repository, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(['*', '?']) >= 0 || Path.IsPathRooted(path))
            {
                throw new ArgumentException($"范围必须是无通配符的仓库相对路径：{path}");
            }

            string absolute = Path.GetFullPath(path, repository);
            if (!IsInsideOrEqual(repository, absolute))
            {
                throw new ArgumentException($"范围路径越过仓库根目录：{path}");
            }

            return absolute;
        }

        /// <summary>按目录分隔符比较，避免把 BattleOther 当成 Battle 子目录。</summary>
        private static bool IsInsideOrEqual(string parent, string path)
        {
            return path == parent || path.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }
    }
}
