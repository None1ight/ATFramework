using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ATFramework.CodeStyle
{
    /// <summary>输出可复查的语法证据；不把语法一致当成运行时等价证明。</summary>
    internal static class Snapshots
    {
        /// <summary>导出无文件位置的声明签名，保留 public、protected、internal 的显式语法契约。</summary>
        internal static IReadOnlyList<string> CreateApiManifest(IReadOnlyList<SourceFile> files)
        {
            EnsureValidSyntax(files);
            List<string> signatures = new List<string>();
            foreach (SourceFile file in files)
            {
                foreach (MemberDeclarationSyntax member in file.Root.DescendantNodes().OfType<MemberDeclarationSyntax>())
                {
                    if (!Declarations.IsApiVisible(member) || member is EnumMemberDeclarationSyntax)
                    {
                        continue;
                    }

                    IEnumerable<MemberDeclarationSyntax> declarations = member is BaseFieldDeclarationSyntax field
                        ? SplitFields(field)
                        : [member];
                    foreach (MemberDeclarationSyntax declaration in declarations)
                    {
                        SyntaxNode? signature = Signature(declaration);
                        if (signature != null)
                        {
                            signatures.Add(Declarations.Container(member) + " :: " + TokenText(signature));
                        }
                    }
                }
            }

            return signatures.OrderBy(signature => signature, StringComparer.Ordinal).ToArray();
        }

        /// <summary>导出 API 与每文件规范化语法；仅消除排版、注释和本轮允许的机械写法差异。</summary>
        internal static SyntaxSnapshot Create(IReadOnlyList<SourceFile> files)
        {
            IReadOnlyList<string> manifest = CreateApiManifest(files);
            CanonicalRewriter rewriter = new CanonicalRewriter();
            SyntaxSnapshotEntry[] entries = files.Select(file =>
            {
                string syntax = TokenText(rewriter.Visit(file.Root)!);
                string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(syntax))).ToLowerInvariant();
                return new SyntaxSnapshotEntry(file.RelativePath, hash, syntax);
            }).ToArray();
            return new SyntaxSnapshot(1, manifest, entries);
        }

        /// <summary>用词法 token 保留标识符和字面量的原文，剥离所有格式和注释。</summary>
        internal static string TokenText(SyntaxNode node)
        {
            return string.Join(" ", node.DescendantTokens().Select(token => token.Text));
        }

        /// <summary>拒绝对有语法错误的输入生成可能误导的比较清单。</summary>
        private static void EnsureValidSyntax(IEnumerable<SourceFile> files)
        {
            foreach (SourceFile file in files)
            {
                Diagnostic? error = file.Tree.GetDiagnostics().FirstOrDefault(
                    diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
                if (error != null)
                {
                    throw new ArgumentException($"无法为有语法错误的文件生成快照：{file.RelativePath} {error}");
                }
            }
        }

        /// <summary>将字段多变量展开为独立契约，避免机械展开被误判成 API 变化。</summary>
        private static IEnumerable<MemberDeclarationSyntax> SplitFields(BaseFieldDeclarationSyntax field)
        {
            foreach (VariableDeclaratorSyntax variable in field.Declaration.Variables)
            {
                VariableDeclarationSyntax declaration = field.Declaration.WithVariables(
                    SyntaxFactory.SingletonSeparatedList(variable));
                yield return field switch
                {
                    FieldDeclarationSyntax value => value.WithDeclaration(declaration),
                    EventFieldDeclarationSyntax value => value.WithDeclaration(declaration),
                    _ => field
                };
            }
        }

        /// <summary>移除执行体、初始状态和无关位置；常量值、默认参数和访问器访问级别保留。</summary>
        private static SyntaxNode? Signature(MemberDeclarationSyntax declaration)
        {
            SyntaxToken semicolon = SyntaxFactory.Token(SyntaxKind.SemicolonToken);
            return declaration switch
            {
                ClassDeclarationSyntax type => type.WithMembers(default).WithOpenBraceToken(default).WithCloseBraceToken(default),
                StructDeclarationSyntax type => type.WithMembers(default).WithOpenBraceToken(default).WithCloseBraceToken(default),
                InterfaceDeclarationSyntax type => type.WithMembers(default).WithOpenBraceToken(default).WithCloseBraceToken(default),
                RecordDeclarationSyntax type => type.WithMembers(default).WithOpenBraceToken(default).WithCloseBraceToken(default),
                EnumDeclarationSyntax type => type,
                DelegateDeclarationSyntax type => type,
                MethodDeclarationSyntax method => method.WithBody(null).WithExpressionBody(null).WithSemicolonToken(semicolon),
                ConstructorDeclarationSyntax method => method.WithInitializer(null).WithBody(null)
                    .WithExpressionBody(null).WithSemicolonToken(semicolon),
                OperatorDeclarationSyntax method => method.WithBody(null).WithExpressionBody(null).WithSemicolonToken(semicolon),
                ConversionOperatorDeclarationSyntax method => method.WithBody(null).WithExpressionBody(null)
                    .WithSemicolonToken(semicolon),
                FieldDeclarationSyntax field => field.Modifiers.Any(SyntaxKind.ConstKeyword)
                    ? field
                    : field.WithDeclaration(RemoveInitializers(field.Declaration)),
                EventFieldDeclarationSyntax field => field.WithDeclaration(RemoveInitializers(field.Declaration)),
                PropertyDeclarationSyntax property => property.WithExpressionBody(null).WithInitializer(null)
                    .WithSemicolonToken(default).WithAccessorList(SignatureAccessors(property.AccessorList)),
                IndexerDeclarationSyntax property => property.WithExpressionBody(null).WithSemicolonToken(default)
                    .WithAccessorList(SignatureAccessors(property.AccessorList)),
                EventDeclarationSyntax property => property.WithAccessorList(SignatureAccessors(property.AccessorList)),
                _ => null
            };
        }

        /// <summary>保留字段类型和名称，去掉非 const 初始值。</summary>
        private static VariableDeclarationSyntax RemoveInitializers(VariableDeclarationSyntax declaration)
        {
            return declaration.WithVariables(SyntaxFactory.SeparatedList(
                declaration.Variables.Select(variable => variable.WithInitializer(null))));
        }

        /// <summary>把 getter 表达式与显式 getter 块归为同一访问契约。</summary>
        private static AccessorListSyntax SignatureAccessors(AccessorListSyntax? accessors)
        {
            if (accessors == null)
            {
                accessors = SyntaxFactory.AccessorList(SyntaxFactory.SingletonList(
                    SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)));
            }

            return accessors.WithAccessors(SyntaxFactory.List(accessors.Accessors.Select(accessor =>
                accessor.WithBody(null).WithExpressionBody(null)
                    .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)))));
        }
    }

    /// <summary>稳定的快照格式版本、API 和每文件语法清单。</summary>
    internal sealed record SyntaxSnapshot(
        int SchemaVersion,
        IReadOnlyList<string> ApiManifest,
        IReadOnlyList<SyntaxSnapshotEntry> Syntax);

    /// <summary>保留规范化文本以便解释哈希变化，而非只交付不可复查的摘要。</summary>
    internal sealed record SyntaxSnapshotEntry(string Path, string Sha256, string Tokens);

    /// <summary>仅统一完整括号、独立变量和完整方法体；不改变求值顺序或化简表达式。</summary>
    internal sealed class CanonicalRewriter : CSharpSyntaxRewriter
    {
        /// <summary>展开字段并将控制流主体包成块，使排版前后得到同一 token 序列。</summary>
        public override SyntaxNode? Visit(SyntaxNode? node)
        {
            SyntaxNode? visited = base.Visit(node);
            if (visited is TypeDeclarationSyntax type)
            {
                List<MemberDeclarationSyntax> members = new List<MemberDeclarationSyntax>();
                foreach (MemberDeclarationSyntax member in type.Members)
                {
                    if (member is BaseFieldDeclarationSyntax field)
                    {
                        foreach (VariableDeclaratorSyntax variable in field.Declaration.Variables)
                        {
                            VariableDeclarationSyntax declaration = field.Declaration.WithVariables(
                                SyntaxFactory.SingletonSeparatedList(variable));
                            members.Add(field is FieldDeclarationSyntax value
                                ? value.WithDeclaration(declaration)
                                : ((EventFieldDeclarationSyntax)field).WithDeclaration(declaration));
                        }
                    }
                    else
                    {
                        members.Add(member);
                    }
                }

                return type.WithMembers(SyntaxFactory.List(members));
            }

            return visited switch
            {
                IfStatementSyntax branch => branch.WithStatement(Block(branch.Statement)),
                ElseClauseSyntax branch when branch.Statement is not IfStatementSyntax => branch.WithStatement(Block(branch.Statement)),
                ForStatementSyntax loop => loop.WithStatement(Block(loop.Statement)),
                ForEachStatementSyntax loop => loop.WithStatement(Block(loop.Statement)),
                ForEachVariableStatementSyntax loop => loop.WithStatement(Block(loop.Statement)),
                WhileStatementSyntax loop => loop.WithStatement(Block(loop.Statement)),
                DoStatementSyntax loop => loop.WithStatement(Block(loop.Statement)),
                UsingStatementSyntax statement => statement.WithStatement(Block(statement.Statement)),
                LockStatementSyntax statement => statement.WithStatement(Block(statement.Statement)),
                FixedStatementSyntax statement => statement.WithStatement(Block(statement.Statement)),
                _ => visited
            };
        }

        /// <summary>展开同一语句中的多个局部变量，保留原始声明和初始化顺序。</summary>
        public override SyntaxNode? VisitBlock(BlockSyntax node)
        {
            BlockSyntax visited = (BlockSyntax)base.VisitBlock(node)!;
            List<StatementSyntax> statements = new List<StatementSyntax>();
            foreach (StatementSyntax statement in visited.Statements)
            {
                if (statement is LocalDeclarationStatementSyntax local)
                {
                    foreach (VariableDeclaratorSyntax variable in local.Declaration.Variables)
                    {
                        statements.Add(local.WithDeclaration(local.Declaration.WithVariables(
                            SyntaxFactory.SingletonSeparatedList(variable))));
                    }
                }
                else
                {
                    statements.Add(statement);
                }
            }

            return visited.WithStatements(SyntaxFactory.List(statements));
        }

        /// <summary>将方法表达式体归一为 return、throw 或 void 调用块。</summary>
        public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            MethodDeclarationSyntax visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            return visited.ExpressionBody == null
                ? visited
                : visited.WithBody(ExpressionBlock(visited.ExpressionBody.Expression, Declarations.CanReturnValue(visited)))
                    .WithExpressionBody(null).WithSemicolonToken(default);
        }

        /// <summary>构造器表达式体只承载执行语句。</summary>
        public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
        {
            ConstructorDeclarationSyntax visited = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node)!;
            return visited.ExpressionBody == null
                ? visited
                : visited.WithBody(ExpressionBlock(visited.ExpressionBody.Expression, false))
                    .WithExpressionBody(null).WithSemicolonToken(default);
        }

        /// <summary>运算符表达式体产生返回值。</summary>
        public override SyntaxNode? VisitOperatorDeclaration(OperatorDeclarationSyntax node)
        {
            OperatorDeclarationSyntax visited = (OperatorDeclarationSyntax)base.VisitOperatorDeclaration(node)!;
            return visited.ExpressionBody == null
                ? visited
                : visited.WithBody(ExpressionBlock(visited.ExpressionBody.Expression, true))
                    .WithExpressionBody(null).WithSemicolonToken(default);
        }

        /// <summary>转换运算符表达式体产生返回值。</summary>
        public override SyntaxNode? VisitConversionOperatorDeclaration(ConversionOperatorDeclarationSyntax node)
        {
            ConversionOperatorDeclarationSyntax visited =
                (ConversionOperatorDeclarationSyntax)base.VisitConversionOperatorDeclaration(node)!;
            return visited.ExpressionBody == null
                ? visited
                : visited.WithBody(ExpressionBlock(visited.ExpressionBody.Expression, true))
                    .WithExpressionBody(null).WithSemicolonToken(default);
        }

        /// <summary>已有块保持原作用域，单语句仅增加外围块。</summary>
        private static BlockSyntax Block(StatementSyntax statement)
        {
            return statement as BlockSyntax ?? SyntaxFactory.Block(statement);
        }

        /// <summary>显式保留 throw 表达式与返回语义。</summary>
        private static BlockSyntax ExpressionBlock(ExpressionSyntax expression, bool returnsValue)
        {
            if (expression is ThrowExpressionSyntax thrown)
            {
                return SyntaxFactory.Block(SyntaxFactory.ThrowStatement(thrown.Expression));
            }

            StatementSyntax statement = returnsValue
                ? SyntaxFactory.ReturnStatement(expression)
                : SyntaxFactory.ExpressionStatement(expression);
            return SyntaxFactory.Block(statement);
        }
    }
}
