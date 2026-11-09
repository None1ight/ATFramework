using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ATFramework.CodeStyle
{
    /// <summary>组合可机械验证的规则；不解释中文说明的业务含义。</summary>
    internal sealed partial class StyleChecker
    {
        /// <summary>排版阶段跳过文档覆盖和 XML 文档规则。</summary>
        private readonly bool layoutOnly;

        /// <summary>只作用于精确行文本的长行例外。</summary>
        private readonly LineLengthExceptions exceptions;

        /// <summary>建立一次检查的规则选项，不修改输入树。</summary>
        internal StyleChecker(bool layoutOnly, LineLengthExceptions? exceptions = null)
        {
            this.layoutOnly = layoutOnly;
            this.exceptions = exceptions ?? new LineLengthExceptions();
        }

        /// <summary>对同一次读取的文件执行语法、排版和可选文档检查。</summary>
        internal IEnumerable<StyleDiagnostic> Check(SourceFile file)
        {
            foreach (Diagnostic diagnostic in file.Tree.GetDiagnostics())
            {
                if (diagnostic.Severity == DiagnosticSeverity.Error)
                {
                    yield return StyleDiagnostic.At(
                        file,
                        diagnostic.Location.SourceSpan.Start,
                        "SYN001",
                        $"{diagnostic.Id}: {diagnostic.GetMessage()}");
                }
            }

            foreach (StyleDiagnostic diagnostic in CheckWhitespace(file))
            {
                yield return diagnostic;
            }

            foreach (StyleDiagnostic diagnostic in CheckLayout(file))
            {
                yield return diagnostic;
            }

            if (!layoutOnly)
            {
                foreach (StyleDiagnostic diagnostic in CheckDocumentation(file))
                {
                    yield return diagnostic;
                }
            }
        }

        /// <summary>检查行尾、缩进和长行；多行字符串内部不作空白改写建议。</summary>
        private IEnumerable<StyleDiagnostic> CheckWhitespace(SourceFile file)
        {
            foreach (Microsoft.CodeAnalysis.Text.TextLine line in file.Text.Lines)
            {
                string text = line.ToString();
                if (text.Length > 140 && !exceptions.Allows(file, line.LineNumber + 1, text))
                {
                    yield return StyleDiagnostic.At(file, line.Start, "LAY005", $"行长 {text.Length}，超过 140 字符。");
                }

                bool literalInterior = IsInsideMultilineToken(file, line.Start);
                if (!literalInterior)
                {
                    int indentation = text.TakeWhile(character => character is ' ' or '\t').Count();
                    if (text[..indentation].Contains('\t') || indentation % 4 != 0)
                    {
                        yield return StyleDiagnostic.At(file, line.Start, "LAY001", "缩进使用四个空格，不使用 Tab。");
                    }

                    if (text.Length > 0 && char.IsWhiteSpace(text[^1]))
                    {
                        yield return StyleDiagnostic.At(file, line.End - 1, "LAY001", "删除行尾空白。");
                    }
                }

                if (line.EndIncludingLineBreak > line.End && file.Text[line.End] == '\r')
                {
                    yield return StyleDiagnostic.At(file, line.End, "LAY001", "换行符使用 LF。");
                }
            }

            if (file.Text.Length > 0 && file.Text[^1] != '\n')
            {
                yield return StyleDiagnostic.At(file, file.Text.Length, "LAY001", "文件末尾保留换行。");
            }
        }

        /// <summary>判断行首是否位于跨行字面量内部，避免把有意义空白当成缩进。</summary>
        private static bool IsInsideMultilineToken(SourceFile file, int position)
        {
            if (position >= file.Root.FullSpan.End)
            {
                return false;
            }

            SyntaxToken token = file.Root.FindToken(position);
            return token.SpanStart < position && token.Span.End > position &&
                file.LineOf(token.SpanStart) != file.LineOf(token.Span.End);
        }

        /// <summary>检查声明、执行体、单行语句、括号布局和嵌套三元。</summary>
        private static IEnumerable<StyleDiagnostic> CheckLayout(SourceFile file)
        {
            SyntaxNode[] nodes = file.Root.DescendantNodes().ToArray();
            foreach (VariableDeclarationSyntax declaration in nodes.OfType<VariableDeclarationSyntax>())
            {
                if (declaration.Variables.Count > 1 &&
                    declaration.Parent is FieldDeclarationSyntax or EventFieldDeclarationSyntax or
                        LocalDeclarationStatementSyntax)
                {
                    yield return StyleDiagnostic.At(file, declaration.SpanStart, "LAY002", "字段或局部变量逐项独立声明。");
                }
            }

            foreach (StatementSyntax body in nodes.Select(GetEmbeddedBody).OfType<StatementSyntax>())
            {
                if (body is not BlockSyntax)
                {
                    yield return StyleDiagnostic.At(file, body.SpanStart, "LAY003", "控制流执行体使用完整大括号。");
                }
            }

            foreach (BaseMethodDeclarationSyntax method in nodes.OfType<BaseMethodDeclarationSyntax>())
            {
                if (method.ExpressionBody != null)
                {
                    yield return StyleDiagnostic.At(file, method.ExpressionBody.SpanStart, "LAY006", "方法执行体使用完整块。");
                }
            }

            foreach (LocalFunctionStatementSyntax method in nodes.OfType<LocalFunctionStatementSyntax>())
            {
                if (method.ExpressionBody != null)
                {
                    yield return StyleDiagnostic.At(file, method.ExpressionBody.SpanStart, "LAY006", "局部函数执行体使用完整块。");
                }
            }

            foreach (ConditionalExpressionSyntax conditional in nodes.OfType<ConditionalExpressionSyntax>())
            {
                if (conditional.Ancestors().OfType<ConditionalExpressionSyntax>().Any())
                {
                    yield return StyleDiagnostic.At(file, conditional.SpanStart, "LAY007", "展开嵌套三元表达式以明确业务分支。");
                }
            }

            foreach (IGrouping<int, StatementSyntax> group in nodes.OfType<StatementSyntax>()
                .Where(IsTerminatedStatement)
                .GroupBy(statement => file.LineOf(statement.GetLastToken().SpanStart)))
            {
                foreach (StatementSyntax statement in group.Skip(1))
                {
                    yield return StyleDiagnostic.At(file, statement.SpanStart, "LAY004", "一行只放一条执行语句。");
                }
            }

            foreach (StyleDiagnostic diagnostic in CheckBraceLines(file))
            {
                yield return diagnostic;
            }

            foreach (InitializerExpressionSyntax initializer in nodes.OfType<InitializerExpressionSyntax>())
            {
                if (!initializer.IsKind(SyntaxKind.ObjectInitializerExpression) &&
                    !initializer.IsKind(SyntaxKind.WithInitializerExpression))
                {
                    continue;
                }

                foreach (IGrouping<int, ExpressionSyntax> group in initializer.Expressions
                    .GroupBy(expression => file.LineOf(expression.SpanStart)))
                {
                    foreach (ExpressionSyntax expression in group.Skip(1))
                    {
                        yield return StyleDiagnostic.At(file, expression.SpanStart, "LAY008", "对象初始化器一项一行。");
                    }
                }
            }

            foreach (StyleDiagnostic diagnostic in CheckMemberSpacing(file, nodes))
            {
                yield return diagnostic;
            }
        }

        /// <summary>返回需要完整块的执行体；else if 作为连续分支链保留。</summary>
        private static StatementSyntax? GetEmbeddedBody(SyntaxNode node)
        {
            return node switch
            {
                IfStatementSyntax branch => branch.Statement,
                ElseClauseSyntax branch when branch.Statement is not IfStatementSyntax => branch.Statement,
                ForStatementSyntax loop => loop.Statement,
                CommonForEachStatementSyntax loop => loop.Statement,
                WhileStatementSyntax loop => loop.Statement,
                DoStatementSyntax loop => loop.Statement,
                UsingStatementSyntax statement => statement.Statement,
                LockStatementSyntax statement => statement.Statement,
                FixedStatementSyntax statement => statement.Statement,
                _ => null
            };
        }

        /// <summary>只统计执行语句自身的结束分号，for 头部和字符串内容不会进入集合。</summary>
        private static bool IsTerminatedStatement(StatementSyntax statement)
        {
            return statement is not (BlockSyntax or LocalFunctionStatementSyntax) &&
                statement.GetLastToken().IsKind(SyntaxKind.SemicolonToken) &&
                statement switch
                {
                    IfStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax or
                        WhileStatementSyntax or UsingStatementSyntax or LockStatementSyntax or
                        FixedStatementSyntax or LabeledStatementSyntax => false,
                    _ => true
                };
        }

        /// <summary>检查 Allman 括号；允许自动属性保持紧凑写法。</summary>
        private static IEnumerable<StyleDiagnostic> CheckBraceLines(SourceFile file)
        {
            foreach (SyntaxToken token in file.Root.DescendantTokens())
            {
                if (!token.IsKind(SyntaxKind.OpenBraceToken) && !token.IsKind(SyntaxKind.CloseBraceToken))
                {
                    continue;
                }

                bool blockBrace = token.Parent is BlockSyntax or BaseTypeDeclarationSyntax or
                    NamespaceDeclarationSyntax or SwitchStatementSyntax or AccessorListSyntax or
                    AnonymousObjectCreationExpressionSyntax || token.Parent is InitializerExpressionSyntax initializer &&
                    (initializer.IsKind(SyntaxKind.ObjectInitializerExpression) ||
                        initializer.IsKind(SyntaxKind.WithInitializerExpression));
                if (!blockBrace || token.Parent is AccessorListSyntax accessors && accessors.Accessors.All(
                    accessor => accessor.Body == null && accessor.ExpressionBody == null))
                {
                    continue;
                }

                Microsoft.CodeAnalysis.Text.TextLine line = file.Text.Lines.GetLineFromPosition(token.SpanStart);
                string prefix = file.Text.ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(line.Start, token.SpanStart));
                SyntaxToken next = token.GetNextToken();
                bool nextOnLine = next.RawKind != 0 && file.LineOf(next.SpanStart) == line.LineNumber;
                bool followsOpeningBrace = token.IsKind(SyntaxKind.OpenBraceToken) && nextOnLine;
                bool followsClosingBrace = token.IsKind(SyntaxKind.CloseBraceToken) && nextOnLine &&
                    next.Kind() is SyntaxKind.ElseKeyword or SyntaxKind.CatchKeyword or SyntaxKind.FinallyKeyword;
                if (!string.IsNullOrWhiteSpace(prefix) || followsOpeningBrace || followsClosingBrace)
                {
                    yield return StyleDiagnostic.At(file, token.SpanStart, "LAY009", "Allman 大括号独立起行。");
                }
            }
        }

        /// <summary>方法边界至少留一空行；说明注释属于它后面的声明。</summary>
        private static IEnumerable<StyleDiagnostic> CheckMemberSpacing(SourceFile file, IEnumerable<SyntaxNode> nodes)
        {
            foreach (TypeDeclarationSyntax type in nodes.OfType<TypeDeclarationSyntax>())
            {
                for (int index = 1; index < type.Members.Count; index++)
                {
                    MemberDeclarationSyntax previous = type.Members[index - 1];
                    MemberDeclarationSyntax current = type.Members[index];
                    if (previous is not BaseMethodDeclarationSyntax && current is not BaseMethodDeclarationSyntax)
                    {
                        continue;
                    }

                    int start = current.GetLeadingTrivia()
                        .Where(trivia => !trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia))
                        .Select(trivia => trivia.SpanStart)
                        .DefaultIfEmpty(current.SpanStart)
                        .First();
                    if (file.LineOf(start) - file.LineOf(previous.Span.End) < 2)
                    {
                        yield return StyleDiagnostic.At(file, current.SpanStart, "LAY010", "方法与相邻成员之间保留一个空行。");
                    }
                }
            }
        }
    }
}
