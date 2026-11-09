using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ATFramework.CodeStyle
{
    /// <summary>检查 XML 结构、中文覆盖与参数引用；业务准确性仍由人工审查。</summary>
    internal sealed partial class StyleChecker
    {
        /// <summary>逐条解析文档后检查声明覆盖；所有范围内 XML 注释都参与结构检查。</summary>
        private static IEnumerable<StyleDiagnostic> CheckDocumentation(SourceFile file)
        {
            Dictionary<int, XDocument> documents = new Dictionary<int, XDocument>();
            foreach (DocumentationCommentTriviaSyntax trivia in file.Root.DescendantTrivia(descendIntoTrivia: true)
                .Where(trivia => trivia.HasStructure)
                .Select(trivia => trivia.GetStructure())
                .OfType<DocumentationCommentTriviaSyntax>())
            {
                XDocument? document = ParseDocumentation(trivia, out string? error);
                if (document == null)
                {
                    yield return StyleDiagnostic.At(file, trivia.SpanStart, "DOC004", $"XML 文档无效：{error}");
                    continue;
                }

                documents[trivia.SpanStart] = document;
                SyntaxNode? owner = trivia.ParentTrivia.Token.Parent?.AncestorsAndSelf()
                    .FirstOrDefault(node => node is MemberDeclarationSyntax or LocalFunctionStatementSyntax);
                if (owner != null)
                {
                    foreach (StyleDiagnostic diagnostic in CheckDocumentationTags(file, owner, document))
                    {
                        yield return diagnostic;
                    }
                }
            }

            foreach (SyntaxNode node in file.Root.DescendantNodes())
            {
                bool requiresSummary = node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or
                    BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax ||
                    node is BasePropertyDeclarationSyntax && Declarations.IsApiVisible(node);
                if (requiresSummary)
                {
                    DocumentationCommentTriviaSyntax? trivia = GetDocumentation(node);
                    XDocument? document = trivia == null ? null : documents.GetValueOrDefault(trivia.SpanStart);
                    bool inherited = document?.Descendants("inheritdoc").Any() == true && CanInheritDocumentation(node);
                    if (!inherited && !HasChineseSummary(document))
                    {
                        yield return StyleDiagnostic.At(file, node.SpanStart, "DOC001", "该声明需要含中文说明的 XML summary。");
                    }
                }

                if (node is FieldDeclarationSyntax field && !field.Modifiers.Any(SyntaxKind.ConstKeyword) &&
                    !HasChineseFieldComment(file, field))
                {
                    yield return StyleDiagnostic.At(file, field.SpanStart, "DOC002", "非 const 字段逐项添加中文 XML 或直接行注释。");
                }
            }
        }

        /// <summary>获取紧邻当前声明的 XML 文档，不向前借用其他成员的注释。</summary>
        private static DocumentationCommentTriviaSyntax? GetDocumentation(SyntaxNode node)
        {
            return node.GetLeadingTrivia().Select(trivia => trivia.GetStructure())
                .OfType<DocumentationCommentTriviaSyntax>().LastOrDefault();
        }

        /// <summary>剥离 C# 外围标记后按禁止 DTD 的 XML 解析器读取注释。</summary>
        private static XDocument? ParseDocumentation(DocumentationCommentTriviaSyntax trivia, out string? error)
        {
            string content = trivia.ToFullString();
            if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            {
                content = Regex.Replace(content, @"(?m)^\s*/// ?", "");
            }
            else
            {
                content = content.Trim();
                content = content.StartsWith("/**", StringComparison.Ordinal) ? content[3..] : content;
                content = content.EndsWith("*/", StringComparison.Ordinal) ? content[..^2] : content;
                content = Regex.Replace(content, @"(?m)^\s*\* ?", "");
            }

            try
            {
                using StringReader text = new StringReader("<documentation>" + content + "</documentation>");
                XmlReaderSettings settings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null
                };
                using XmlReader reader = XmlReader.Create(text, settings);
                error = null;
                return XDocument.Load(reader);
            }
            catch (XmlException exception)
            {
                error = exception.Message;
                return null;
            }
        }

        /// <summary>只验证存在中文和非空 summary，不对说明质量打分。</summary>
        private static bool HasChineseSummary(XDocument? document)
        {
            return document?.Root?.Elements("summary").Any(element => ContainsChinese(element.Value)) == true;
        }

        /// <summary>明确的 override 或显式接口实现允许继承文档。</summary>
        private static bool CanInheritDocumentation(SyntaxNode node)
        {
            return Declarations.Modifiers(node).Any(SyntaxKind.OverrideKeyword) || node switch
            {
                MethodDeclarationSyntax method => method.ExplicitInterfaceSpecifier != null,
                PropertyDeclarationSyntax property => property.ExplicitInterfaceSpecifier != null,
                IndexerDeclarationSyntax indexer => indexer.ExplicitInterfaceSpecifier != null,
                EventDeclarationSyntax declaration => declaration.ExplicitInterfaceSpecifier != null,
                _ => false
            };
        }

        /// <summary>字段接受前置 XML、紧邻的 // 注释或声明行尾注释。</summary>
        private static bool HasChineseFieldComment(SourceFile file, FieldDeclarationSyntax field)
        {
            DocumentationCommentTriviaSyntax? documentation = GetDocumentation(field);
            if (documentation != null && ContainsChinese(documentation.ToFullString()))
            {
                return true;
            }

            SyntaxTrivia? comment = field.GetLeadingTrivia()
                .Where(trivia => trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
                .Select(trivia => (SyntaxTrivia?)trivia)
                .LastOrDefault();
            if (comment.HasValue && ContainsChinese(comment.Value.ToString()) &&
                file.LineOf(field.SpanStart) - file.LineOf(comment.Value.Span.End) <= 1)
            {
                return true;
            }

            return field.GetTrailingTrivia().Any(trivia =>
                trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && ContainsChinese(trivia.ToString()) &&
                file.LineOf(trivia.SpanStart) == file.LineOf(field.Span.End));
        }

        /// <summary>验证参数/类型参数名称、重复标签、部分覆盖和非法 returns。</summary>
        private static IEnumerable<StyleDiagnostic> CheckDocumentationTags(
            SourceFile file,
            SyntaxNode owner,
            XDocument document)
        {
            IReadOnlyList<string> parameters = Declarations.Parameters(owner);
            IReadOnlyList<string> typeParameters = Declarations.TypeParameters(owner);
            HashSet<string> visibleTypeParameters = new HashSet<string>(typeParameters, StringComparer.Ordinal);
            foreach (TypeDeclarationSyntax type in owner.Ancestors().OfType<TypeDeclarationSyntax>())
            {
                visibleTypeParameters.UnionWith(Declarations.TypeParameters(type));
            }

            foreach (StyleDiagnostic diagnostic in CheckNamedTags(file, owner, document, "param", parameters, true))
            {
                yield return diagnostic;
            }

            foreach (StyleDiagnostic diagnostic in CheckNamedTags(file, owner, document, "paramref", parameters, false))
            {
                yield return diagnostic;
            }

            foreach (StyleDiagnostic diagnostic in CheckNamedTags(file, owner, document, "typeparam", typeParameters, true))
            {
                yield return diagnostic;
            }

            foreach (StyleDiagnostic diagnostic in CheckNamedTags(
                file,
                owner,
                document,
                "typeparamref",
                visibleTypeParameters.ToArray(),
                false))
            {
                yield return diagnostic;
            }

            if (document.Descendants("returns").Any() && !Declarations.CanReturnValue(owner))
            {
                yield return StyleDiagnostic.At(file, owner.SpanStart, "DOC005", "void、构造器或非可调用声明不使用 returns。");
            }
        }

        /// <summary>只有开始书写 param/typeparam 后才要求同组完整；文档是否需要这些标签由 CR 判断。</summary>
        private static IEnumerable<StyleDiagnostic> CheckNamedTags(
            SourceFile file,
            SyntaxNode owner,
            XDocument document,
            string tag,
            IReadOnlyCollection<string> names,
            bool requireCompleteGroup)
        {
            XElement[] elements = document.Descendants(tag).ToArray();
            HashSet<string> documented = new HashSet<string>(StringComparer.Ordinal);
            foreach (XElement element in elements)
            {
                string? name = element.Attribute("name")?.Value;
                if (name == null || !names.Contains(name, StringComparer.Ordinal))
                {
                    yield return StyleDiagnostic.At(file, owner.SpanStart, "DOC005", $"{tag} 引用了不存在的名称：{name ?? "缺少 name"}。");
                }
                else if (!documented.Add(name) && requireCompleteGroup)
                {
                    yield return StyleDiagnostic.At(file, owner.SpanStart, "DOC005", $"{tag} 重复说明 {name}。");
                }
            }

            if (requireCompleteGroup && elements.Length > 0)
            {
                foreach (string name in names.Except(documented, StringComparer.Ordinal))
                {
                    yield return StyleDiagnostic.At(file, owner.SpanStart, "DOC005", $"已有 {tag} 组缺少 {name} 的说明。");
                }
            }
        }

        /// <summary>检测常用及扩展 A 区汉字，不将英文标签误认为中文说明。</summary>
        private static bool ContainsChinese(string text)
        {
            return text.Any(character => character is >= '\u3400' and <= '\u9fff');
        }
    }
}
