using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ODataBridge.Cli;

internal sealed class GeneratedClientLayoutTransformer
{
    private static readonly Encoding s_utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
    private readonly GeneratedClientModernizer _modernizer = new();

    public async Task<GeneratedClientLayoutResult> WriteOutputAsync(
        string generatedCode,
        DirectoryInfo outputDirectory,
        string singleFilePath,
        bool splitFiles,
        bool fileScopedNamespaces)
    {
        Directory.CreateDirectory(outputDirectory.FullName);

        if (!splitFiles)
        {
            var outputCode = fileScopedNamespaces
                ? RewriteWithFileScopedNamespace(generatedCode)
                : generatedCode;

            await File.WriteAllTextAsync(singleFilePath, outputCode, s_utf8WithBom);

            return new GeneratedClientLayoutResult(singleFilePath, 1);
        }

        var syntaxTree = CSharpSyntaxTree.ParseText(generatedCode);
        var root = await syntaxTree.GetRootAsync();
        var compilationUnit = _modernizer.Modernize((CompilationUnitSyntax)root);
        var headerText = compilationUnit.GetLeadingTrivia().ToFullString();
        var namespaceDeclarations = compilationUnit.Members.OfType<BaseNamespaceDeclarationSyntax>().ToList();

        if (namespaceDeclarations.Count == 0)
        {
            throw new InvalidOperationException("Expected at least one namespace declaration in the generated client code.");
        }

        var primaryOutputPath = string.Empty;
        var generatedFileCount = 0;

        foreach (var namespaceDeclaration in namespaceDeclarations)
        {
            if (namespaceDeclaration.Members.Count == 0)
            {
                continue;
            }

            foreach (var member in namespaceDeclaration.Members)
            {
                var fileName = $"{GetMemberFileName(member)}.cs";
                var filePath = Path.Combine(outputDirectory.FullName, fileName);
                MemberDeclarationSyntax namespaceMember = fileScopedNamespaces
                    ? SyntaxFactory.FileScopedNamespaceDeclaration(namespaceDeclaration.Name)
                        .WithMembers(SyntaxFactory.SingletonList(member))
                    : SyntaxFactory.NamespaceDeclaration(namespaceDeclaration.Name)
                        .WithMembers(SyntaxFactory.SingletonList(member));
                var fileCompilationUnit = SyntaxFactory.CompilationUnit()
                    .WithUsings(compilationUnit.Usings)
                    .WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(namespaceMember))
                    .NormalizeWhitespace();
                var outputCode = ApplyHeader(fileCompilationUnit.ToFullString(), headerText);

                await File.WriteAllTextAsync(filePath, outputCode, s_utf8WithBom);

                if (generatedFileCount == 0)
                {
                    primaryOutputPath = filePath;
                }

                generatedFileCount++;
            }
        }

        if (generatedFileCount == 0)
        {
            throw new InvalidOperationException("The generated client code did not contain any top-level types to split.");
        }

        return new GeneratedClientLayoutResult(primaryOutputPath, generatedFileCount);
    }

    private string RewriteWithFileScopedNamespace(string generatedCode)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(generatedCode);
        var root = _modernizer.Modernize(syntaxTree.GetCompilationUnitRoot());
        var headerText = root.GetLeadingTrivia().ToFullString();
        var namespaceDeclaration = root.Members.OfType<NamespaceDeclarationSyntax>().SingleOrDefault();

        if (namespaceDeclaration is null)
        {
            return generatedCode;
        }

        var fileScopedNamespace = SyntaxFactory.FileScopedNamespaceDeclaration(namespaceDeclaration.Name)
            .WithMembers(namespaceDeclaration.Members);
        var rewrittenRoot = root.WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(fileScopedNamespace))
            .WithoutLeadingTrivia()
            .NormalizeWhitespace();

        return ApplyHeader(rewrittenRoot.ToFullString(), headerText);
    }

    private static string GetMemberFileName(MemberDeclarationSyntax member)
    {
        return member switch
        {
            BaseTypeDeclarationSyntax typeDeclaration => typeDeclaration.Identifier.ValueText,
            DelegateDeclarationSyntax delegateDeclaration => delegateDeclaration.Identifier.ValueText,
            _ => $"GeneratedMember{member.SpanStart}",
        };
    }

    private static string ApplyHeader(string code, string headerText)
    {
        return string.IsNullOrWhiteSpace(headerText)
            ? code
            : $"{headerText}{code}";
    }
}
