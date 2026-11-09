using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ATFramework.CodeStyle
{
    /// <summary>共享声明的语法信息；可见性不依赖 Unity 或业务程序集引用。</summary>
    internal static class Declarations
    {
        /// <summary>返回常见声明的修饰符，未覆盖节点没有修饰符。</summary>
        internal static SyntaxTokenList Modifiers(SyntaxNode node)
        {
            return node switch
            {
                BaseTypeDeclarationSyntax type => type.Modifiers,
                DelegateDeclarationSyntax declaration => declaration.Modifiers,
                BaseMethodDeclarationSyntax method => method.Modifiers,
                BasePropertyDeclarationSyntax property => property.Modifiers,
                BaseFieldDeclarationSyntax field => field.Modifiers,
                LocalFunctionStatementSyntax function => function.Modifiers,
                _ => default
            };
        }

        /// <summary>排除私有成员及私有外层类型；没有访问修饰符的顶层类型按 internal 处理。</summary>
        internal static bool IsApiVisible(SyntaxNode node)
        {
            if (node.Ancestors().OfType<TypeDeclarationSyntax>().Any(type => !IsDirectlyVisible(type)))
            {
                return false;
            }

            return IsDirectlyVisible(node);
        }

        /// <summary>按 C# 默认访问级别处理接口成员、枚举成员和顶层类型。</summary>
        private static bool IsDirectlyVisible(SyntaxNode node)
        {
            SyntaxTokenList modifiers = Modifiers(node);
            if (modifiers.Any(SyntaxKind.PublicKeyword) || modifiers.Any(SyntaxKind.ProtectedKeyword) ||
                modifiers.Any(SyntaxKind.InternalKeyword))
            {
                return true;
            }

            if (modifiers.Any(SyntaxKind.PrivateKeyword))
            {
                return false;
            }

            return node.Parent is InterfaceDeclarationSyntax or EnumDeclarationSyntax ||
                (node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax &&
                    node.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax);
        }

        /// <summary>取当前声明本身的参数名，不借用父级方法参数。</summary>
        internal static IReadOnlyList<string> Parameters(SyntaxNode node)
        {
            BaseParameterListSyntax? parameters = node switch
            {
                BaseMethodDeclarationSyntax method => method.ParameterList,
                DelegateDeclarationSyntax declaration => declaration.ParameterList,
                LocalFunctionStatementSyntax function => function.ParameterList,
                IndexerDeclarationSyntax indexer => indexer.ParameterList,
                RecordDeclarationSyntax record => record.ParameterList,
                ClassDeclarationSyntax type => type.ParameterList,
                StructDeclarationSyntax type => type.ParameterList,
                _ => null
            };
            return parameters?.Parameters.Select(parameter => parameter.Identifier.ValueText).ToArray() ?? Array.Empty<string>();
        }

        /// <summary>取声明直接定义的泛型参数名。</summary>
        internal static IReadOnlyList<string> TypeParameters(SyntaxNode node)
        {
            TypeParameterListSyntax? parameters = node switch
            {
                TypeDeclarationSyntax type => type.TypeParameterList,
                DelegateDeclarationSyntax declaration => declaration.TypeParameterList,
                MethodDeclarationSyntax method => method.TypeParameterList,
                LocalFunctionStatementSyntax function => function.TypeParameterList,
                _ => null
            };
            return parameters?.Parameters.Select(parameter => parameter.Identifier.ValueText).ToArray() ?? Array.Empty<string>();
        }

        /// <summary>判断 returns 标签是否适用于声明；不推断运行时是否一定返回。</summary>
        internal static bool CanReturnValue(SyntaxNode node)
        {
            TypeSyntax? returnType = node switch
            {
                MethodDeclarationSyntax method => method.ReturnType,
                OperatorDeclarationSyntax declaration => declaration.ReturnType,
                ConversionOperatorDeclarationSyntax declaration => declaration.Type,
                DelegateDeclarationSyntax declaration => declaration.ReturnType,
                LocalFunctionStatementSyntax function => function.ReturnType,
                _ => null
            };
            return returnType != null && returnType is not PredefinedTypeSyntax
            {
                Keyword.RawKind: (int)SyntaxKind.VoidKeyword
            };
        }

        /// <summary>构造不含文件路径的命名空间和外层类型坐标。</summary>
        internal static string Container(SyntaxNode node)
        {
            return string.Join(".", node.Ancestors().Reverse().Select(ancestor => ancestor switch
            {
                BaseNamespaceDeclarationSyntax declaration => declaration.Name.ToString(),
                TypeDeclarationSyntax type => type.Identifier.ValueText + type.TypeParameterList?.WithoutTrivia().ToString(),
                EnumDeclarationSyntax declaration => declaration.Identifier.ValueText,
                _ => null
            }).OfType<string>());
        }
    }
}
