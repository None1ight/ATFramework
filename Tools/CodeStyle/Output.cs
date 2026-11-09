using System.Text.Json;

namespace ATFramework.CodeStyle
{
    /// <summary>统一输出稳定 JSON；不向源文件、范围配置或 Unity 资产写入。</summary>
    internal static class Output
    {
        /// <summary>供报告、快照和配置共享的大小写约定。</summary>
        internal static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };

        /// <summary>只有调用方提供导出路径时才创建报告文件。</summary>
        internal static void WriteJson<T>(string? path, T value)
        {
            if (path == null)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions) + "\n");
        }

        /// <summary>没有文件参数时直接向标准输出写快照。</summary>
        internal static void WriteJsonOrConsole<T>(string? path, T value)
        {
            if (path == null)
            {
                Console.WriteLine(JsonSerializer.Serialize(value, JsonOptions));
                return;
            }

            WriteJson(path, value);
            Console.WriteLine($"已导出 {path}");
        }
    }
}
