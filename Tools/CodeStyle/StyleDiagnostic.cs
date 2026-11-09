using Microsoft.CodeAnalysis;

namespace ATFramework.CodeStyle
{
    /// <summary>保存一个可定位的问题；行列从 1 开始，路径相对仓库。</summary>
    internal sealed record StyleDiagnostic(string Path, int Line, int Column, string Rule, string Message)
    {
        /// <summary>从 Roslyn 源码位置构造诊断，避免手动计算 UTF-16 列偏移。</summary>
        internal static StyleDiagnostic At(SourceFile file, int position, string rule, string message)
        {
            FileLinePositionSpan span = file.Tree.GetLocation(new Microsoft.CodeAnalysis.Text.TextSpan(position, 0))
                .GetLineSpan();
            return new StyleDiagnostic(
                file.RelativePath,
                span.StartLinePosition.Line + 1,
                span.StartLinePosition.Character + 1,
                rule,
                message);
        }

        /// <summary>确保同一输入在终端和 JSON 中得到稳定顺序。</summary>
        internal static int Compare(StyleDiagnostic left, StyleDiagnostic right)
        {
            int result = string.CompareOrdinal(left.Path, right.Path);
            if (result == 0)
            {
                result = left.Line.CompareTo(right.Line);
            }

            if (result == 0)
            {
                result = left.Column.CompareTo(right.Column);
            }

            return result == 0 ? string.CompareOrdinal(left.Rule, right.Rule) : result;
        }
    }

    /// <summary>记录检查模式、文件数和本次全部问题；不宣称编译或运行验收。</summary>
    internal sealed record CheckReport(
        string Repository,
        bool LayoutOnly,
        int FileCount,
        IReadOnlyList<StyleDiagnostic> Diagnostics);
}
