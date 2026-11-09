using System.Text.Json;

namespace ATFramework.CodeStyle
{
    /// <summary>逐行锁定不可拆内容的例外；过期或未命中的例外会使检查失败。</summary>
    internal sealed class LineLengthExceptions
    {
        /// <summary>明确批准的超长行，默认没有任何豁免。</summary>
        public LineLengthException[] LineLength { get; init; } = Array.Empty<LineLengthException>();

        /// <summary>读取例外；默认文件不存在时按零例外处理。</summary>
        internal static LineLengthExceptions Load(string path)
        {
            if (!File.Exists(path))
            {
                return new LineLengthExceptions();
            }

            JsonSerializerOptions options = new JsonSerializerOptions(Output.JsonOptions)
            {
                UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow
            };
            LineLengthExceptions exceptions =
                JsonSerializer.Deserialize<LineLengthExceptions>(File.ReadAllText(path), options)
                ?? throw new ArgumentException("例外配置不能为空。");
            foreach (LineLengthException exception in exceptions.LineLength)
            {
                if (string.IsNullOrWhiteSpace(exception.Path) || exception.Line <= 0 ||
                    string.IsNullOrWhiteSpace(exception.Text) || string.IsNullOrWhiteSpace(exception.Reason))
                {
                    throw new ArgumentException("每条例外都必须包含 path、正数 line、完整 text 和具体 reason。");
                }
            }

            return exceptions;
        }

        /// <summary>仅路径、行号和整行文本完全相同的行获得例外。</summary>
        internal bool Allows(SourceFile file, int line, string text)
        {
            return LineLength.Any(exception =>
                exception.Path == file.RelativePath && exception.Line == line && exception.Text == text);
        }

        /// <summary>检查例外是否仍存在且确实超长，防止例外逐渐成为无效白名单。</summary>
        internal IEnumerable<StyleDiagnostic> ValidateUsage(IReadOnlyList<SourceFile> files)
        {
            foreach (LineLengthException exception in LineLength)
            {
                SourceFile? file = files.FirstOrDefault(candidate => candidate.RelativePath == exception.Path);
                bool matches = file != null && exception.Line <= file.Text.Lines.Count &&
                    file.Text.Lines[exception.Line - 1].ToString() == exception.Text && exception.Text.Length > 140;
                if (!matches)
                {
                    yield return new StyleDiagnostic(
                        exception.Path,
                        exception.Line,
                        1,
                        "CFG001",
                        "长行例外未匹配本次范围中的超长原文，请更新或删除该例外。");
                }
            }
        }
    }

    /// <summary>用完整行文本使例外的内容变化可被审查。</summary>
    internal sealed record LineLengthException(string Path, int Line, string Text, string Reason);
}
