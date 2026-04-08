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
                        .WithUsings(compilationUnit.Usings)
                        .WithMembers(SyntaxFactory.SingletonList(member))
                    : SyntaxFactory.NamespaceDeclaration(namespaceDeclaration.Name)
                        .WithUsings(compilationUnit.Usings)
                        .WithMembers(SyntaxFactory.SingletonList(member));
                var fileCompilationUnit = SyntaxFactory.CompilationUnit()
                    .WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(namespaceMember))
                    .NormalizeWhitespace();
                var outputCode = ApplyHeader(fileCompilationUnit.ToFullString(), headerText);
                outputCode = EnsureBlankLineAfterFileScopedNamespace(outputCode);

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
            .WithUsings(root.Usings)
            .WithMembers(namespaceDeclaration.Members);
        var rewrittenRoot = root.WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(fileScopedNamespace))
            .WithUsings(new SyntaxList<UsingDirectiveSyntax>())
            .WithoutLeadingTrivia()
            .NormalizeWhitespace();

        return EnsureBlankLineAfterFileScopedNamespace(ApplyHeader(rewrittenRoot.ToFullString(), headerText));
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

    private static string EnsureBlankLineAfterFileScopedNamespace(string code)
    {
        var newline = code.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var namespacePrefix = $"{newline}namespace ";
        var namespaceStart = code.IndexOf(namespacePrefix, StringComparison.Ordinal);
        if (namespaceStart < 0)
        {
            namespaceStart = code.StartsWith("namespace ", StringComparison.Ordinal) ? 0 : -1;
        }

        if (namespaceStart < 0)
        {
            return code;
        }

        var namespaceEnd = code.IndexOf($";{newline}using ", namespaceStart, StringComparison.Ordinal);
        if (namespaceEnd < 0)
        {
            return code;
        }

        var insertionIndex = namespaceEnd + 1 + newline.Length;
        return code.Insert(insertionIndex, newline);
    }
}
