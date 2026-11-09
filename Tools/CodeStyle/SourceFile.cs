using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace ATFramework.CodeStyle
{
    /// <summary>保留同一次读取的文本和语法树，使规则共享一致的文件版本。</summary>
    internal sealed class SourceFile
    {
        /// <summary>建立启用 XML 诊断的语法树；定义符号仅影响本次预处理分支。</summary>
        internal SourceFile(string relativePath, string content, IEnumerable<string>? defines = null)
        {
            RelativePath = relativePath;
            Text = SourceText.From(content);
            CSharpParseOptions options = new CSharpParseOptions(
                LanguageVersion.Latest,
                DocumentationMode.Diagnose,
                preprocessorSymbols: defines ?? Array.Empty<string>());
            Tree = CSharpSyntaxTree.ParseText(Text, options, relativePath);
            Root = Tree.GetRoot();
        }

        /// <summary>稳定的仓库相对路径，用于报告和逐行例外。</summary>
        internal string RelativePath { get; }

        /// <summary>本次读取的 UTF-16 文本。</summary>
        internal SourceText Text { get; }

        /// <summary>提供语法诊断和位置映射的 Roslyn 树。</summary>
        internal SyntaxTree Tree { get; }

        /// <summary>当前已激活预处理分支的根节点。</summary>
        internal SyntaxNode Root { get; }

        /// <summary>返回源码位置对应的零起始行号。</summary>
        internal int LineOf(int position)
        {
            return Text.Lines.GetLineFromPosition(position).LineNumber;
        }
    }
}
