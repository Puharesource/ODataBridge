using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ODataBridge.Cli;

internal sealed class GeneratedClientModernizer
{
    public CompilationUnitSyntax Modernize(CompilationUnitSyntax compilationUnit)
    {
        var usingRewriter = new SystemUsingRewriter();
        var nullableRewriter = new NullableSyntaxRewriter();
        var rewrittenCompilationUnit = (CompilationUnitSyntax)nullableRewriter.Visit(compilationUnit)!;
        rewrittenCompilationUnit = usingRewriter.Modernize(rewrittenCompilationUnit);
        var members = rewrittenCompilationUnit.Members
            .Select(ModernizeMember)
            .ToArray();

        return rewrittenCompilationUnit.WithMembers(SyntaxFactory.List(members));
    }

    private static MemberDeclarationSyntax ModernizeMember(MemberDeclarationSyntax member)
    {
        return member switch
        {
            FileScopedNamespaceDeclarationSyntax fileScopedNamespace => ModernizeNamespace(fileScopedNamespace),
            NamespaceDeclarationSyntax namespaceDeclaration => ModernizeNamespace(namespaceDeclaration),
            TypeDeclarationSyntax typeDeclaration => ModernizeType(typeDeclaration),
            _ => member,
        };
    }

    private static FileScopedNamespaceDeclarationSyntax ModernizeNamespace(FileScopedNamespaceDeclarationSyntax namespaceDeclaration)
    {
        var members = namespaceDeclaration.Members
            .Select(ModernizeMember)
            .ToArray();

        return namespaceDeclaration.WithMembers(SyntaxFactory.List(members));
    }

    private static NamespaceDeclarationSyntax ModernizeNamespace(NamespaceDeclarationSyntax namespaceDeclaration)
    {
        var members = namespaceDeclaration.Members
            .Select(ModernizeMember)
            .ToArray();

        return namespaceDeclaration.WithMembers(SyntaxFactory.List(members));
    }

    private static TypeDeclarationSyntax ModernizeType(TypeDeclarationSyntax typeDeclaration)
    {
        var entitySetName = GetEntitySetName(typeDeclaration);
        var rewrittenTypeDeclaration = RewriteProperties(RewriteTypeAttributes(typeDeclaration));
        var fieldDeclarations = rewrittenTypeDeclaration.Members
            .OfType<FieldDeclarationSyntax>()
            .Where(fieldDeclaration => fieldDeclaration.Declaration.Variables.Count == 1)
            .ToDictionary(
                fieldDeclaration => fieldDeclaration.Declaration.Variables[0].Identifier.ValueText,
                fieldDeclaration => fieldDeclaration,
                StringComparer.Ordinal);
        var rewrittenProperties = new Dictionary<PropertyDeclarationSyntax, PropertyDeclarationSyntax>();
        var removedFields = new HashSet<FieldDeclarationSyntax>();

        foreach (var propertyDeclaration in rewrittenTypeDeclaration.Members.OfType<PropertyDeclarationSyntax>())
        {
            if (!TryModernizeProperty(rewrittenTypeDeclaration, propertyDeclaration, fieldDeclarations, out var rewrittenProperty, out var removedField))
            {
                continue;
            }

            rewrittenProperties[propertyDeclaration] = rewrittenProperty;
            removedFields.Add(removedField);
        }

        var rewrittenMembers = new List<MemberDeclarationSyntax>(typeDeclaration.Members.Count);

        foreach (var member in rewrittenTypeDeclaration.Members)
        {
            if (member is FieldDeclarationSyntax fieldDeclaration && removedFields.Contains(fieldDeclaration))
            {
                continue;
            }

            if (member is PropertyDeclarationSyntax propertyDeclaration
                && rewrittenProperties.TryGetValue(propertyDeclaration, out var rewrittenProperty))
            {
                rewrittenMembers.Add(rewrittenProperty);
                continue;
            }

            rewrittenMembers.Add(member switch
            {
                TypeDeclarationSyntax nestedTypeDeclaration => ModernizeType(nestedTypeDeclaration),
                _ => member,
            });
        }

        var entitySetNameField = CreateEntitySetNameField(rewrittenTypeDeclaration, entitySetName);
        if (entitySetNameField is not null)
        {
            rewrittenMembers.Insert(0, entitySetNameField);
        }

        return rewrittenTypeDeclaration.WithMembers(SyntaxFactory.List(rewrittenMembers));
    }

    private static TypeDeclarationSyntax RewriteProperties(TypeDeclarationSyntax typeDeclaration)
    {
        var rewrittenMembers = typeDeclaration.Members
            .Select(
                member => member is PropertyDeclarationSyntax propertyDeclaration
                    ? RewritePropertyNotifications(propertyDeclaration)
                    : member)
            .ToArray();

        return typeDeclaration.WithMembers(SyntaxFactory.List(rewrittenMembers));
    }

    private static bool TryModernizeProperty(
        TypeDeclarationSyntax containingType,
        PropertyDeclarationSyntax propertyDeclaration,
        IReadOnlyDictionary<string, FieldDeclarationSyntax> fieldDeclarations,
        out PropertyDeclarationSyntax rewrittenProperty,
        out FieldDeclarationSyntax removedField)
    {
        rewrittenProperty = propertyDeclaration;
        removedField = null!;

        if (propertyDeclaration.AccessorList is null)
        {
            return false;
        }

        var getAccessor = propertyDeclaration.AccessorList.Accessors.SingleOrDefault(
            accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration));
        var setAccessor = propertyDeclaration.AccessorList.Accessors.SingleOrDefault(
            accessor => accessor.IsKind(SyntaxKind.SetAccessorDeclaration));

        if (getAccessor?.Body is null || setAccessor?.Body is null)
        {
            return false;
        }

        if (!TryGetReturnedFieldName(getAccessor, out var fieldName))
        {
            return false;
        }

        if (!fieldDeclarations.TryGetValue(fieldName, out var fieldDeclaration))
        {
            return false;
        }

        var variableDeclarator = fieldDeclaration.Declaration.Variables[0];

        if (!SetterAssignsBackingField(setAccessor, fieldName))
        {
            return false;
        }

        if (HasFieldUsagesOutsideProperty(containingType, propertyDeclaration, fieldDeclaration, fieldName))
        {
            return false;
        }

        var rewrittenSetAccessor = RewriteSetAccessor(setAccessor, fieldName, propertyDeclaration.Identifier.ValueText);
        var rewrittenGetAccessor = SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
            .WithAttributeLists(getAccessor.AttributeLists)
            .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
        var accessors = propertyDeclaration.AccessorList.Accessors
            .Select(accessor => accessor.Kind() switch
            {
                SyntaxKind.GetAccessorDeclaration => rewrittenGetAccessor,
                SyntaxKind.SetAccessorDeclaration => rewrittenSetAccessor,
                _ => accessor,
            })
            .ToArray();

        rewrittenProperty = propertyDeclaration.WithAccessorList(
            propertyDeclaration.AccessorList.WithAccessors(SyntaxFactory.List(accessors)));

        if (variableDeclarator.Initializer is not null)
        {
            rewrittenProperty = rewrittenProperty
                .WithInitializer(variableDeclarator.Initializer)
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
        }

        removedField = fieldDeclaration;

        return true;
    }

    private static bool TryGetReturnedFieldName(AccessorDeclarationSyntax getAccessor, out string fieldName)
    {
        fieldName = string.Empty;

        if (getAccessor.Body?.Statements.Count != 1
            || getAccessor.Body.Statements[0] is not ReturnStatementSyntax returnStatement)
        {
            return false;
        }

        var fieldExpression = returnStatement.Expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
            IdentifierNameSyntax identifierName => identifierName.Identifier.ValueText,
            _ => string.Empty,
        };

        if (string.IsNullOrWhiteSpace(fieldExpression))
        {
            return false;
        }

        fieldName = fieldExpression;
        return true;
    }

    private static bool SetterAssignsBackingField(AccessorDeclarationSyntax setAccessor, string fieldName)
    {
        return setAccessor.Body?.Statements
            .OfType<ExpressionStatementSyntax>()
            .Select(statement => statement.Expression)
            .OfType<AssignmentExpressionSyntax>()
            .Any(assignment =>
                IsMatchingFieldExpression(assignment.Left, fieldName)
                && assignment.Right is IdentifierNameSyntax { Identifier.ValueText: "value" }) == true;
    }

    private static bool HasFieldUsagesOutsideProperty(
        TypeDeclarationSyntax containingType,
        PropertyDeclarationSyntax propertyDeclaration,
        FieldDeclarationSyntax fieldDeclaration,
        string fieldName)
    {
        foreach (var member in containingType.Members)
        {
            if (member == propertyDeclaration || member == fieldDeclaration)
            {
                continue;
            }

            if (member.DescendantNodes().OfType<IdentifierNameSyntax>().Any(identifier => identifier.Identifier.ValueText == fieldName))
            {
                return true;
            }

            if (member.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(variable => variable.Identifier.ValueText == fieldName))
            {
                return true;
            }
        }

        return false;
    }

    private static AccessorDeclarationSyntax RewriteSetAccessor(
        AccessorDeclarationSyntax setAccessor,
        string fieldName,
        string propertyName)
    {
        var rewriter = new PropertyAccessorRewriter(fieldName, propertyName);
        var rewrittenAccessor = (AccessorDeclarationSyntax)rewriter.Visit(setAccessor)!;

        return rewrittenAccessor;
    }

    private static PropertyDeclarationSyntax RewritePropertyNotifications(PropertyDeclarationSyntax propertyDeclaration)
    {
        var rewriter = new PropertyNotificationRewriter(propertyDeclaration.Identifier.ValueText);
        return (PropertyDeclarationSyntax)rewriter.Visit(propertyDeclaration)!;
    }

    private static bool IsMatchingFieldExpression(ExpressionSyntax expression, string fieldName)
    {
        return expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText == fieldName,
            IdentifierNameSyntax identifierName => identifierName.Identifier.ValueText == fieldName,
            _ => false,
        };
    }

    private static TypeDeclarationSyntax RewriteTypeAttributes(TypeDeclarationSyntax typeDeclaration)
    {
        var rewrittenAttributeLists = typeDeclaration.AttributeLists
            .Select(RewriteAttributeList)
            .ToArray();

        return typeDeclaration.WithAttributeLists(SyntaxFactory.List(rewrittenAttributeLists));
    }

    private static AttributeListSyntax RewriteAttributeList(AttributeListSyntax attributeList)
    {
        var rewrittenAttributes = attributeList.Attributes
            .Select(RewriteAttribute)
            .ToArray();

        return attributeList.WithAttributes(SyntaxFactory.SeparatedList(rewrittenAttributes));
    }

    private static AttributeSyntax RewriteAttribute(AttributeSyntax attribute)
    {
        var attributeName = attribute.Name.ToString();

        if (attribute.ArgumentList is null)
        {
            return attribute;
        }

        if (attributeName.Contains("EntitySetAttribute", StringComparison.Ordinal)
            && attribute.ArgumentList.Arguments.Count == 1
            && attribute.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax entitySetLiteral
            && entitySetLiteral.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return attribute.WithArgumentList(
                SyntaxFactory.AttributeArgumentList(
                    SyntaxFactory.SingletonSeparatedList(
                        SyntaxFactory.AttributeArgument(SyntaxFactory.IdentifierName("EntitySetName")))));
        }

        if (attributeName.Contains("DataServiceKeyAttribute", StringComparison.Ordinal))
        {
            var rewrittenArguments = attribute.ArgumentList.Arguments
                .Select(RewriteDataServiceKeyArgument)
                .ToArray();

            return attribute.WithArgumentList(
                attribute.ArgumentList.WithArguments(SyntaxFactory.SeparatedList(rewrittenArguments)));
        }

        return attribute;
    }

    private static AttributeArgumentSyntax RewriteDataServiceKeyArgument(AttributeArgumentSyntax argument)
    {
        if (argument.Expression is LiteralExpressionSyntax literalExpression
            && literalExpression.IsKind(SyntaxKind.StringLiteralExpression)
            && IsValidIdentifier(literalExpression.Token.ValueText))
        {
            return argument.WithExpression(
                SyntaxFactory.ParseExpression($"nameof({literalExpression.Token.ValueText})"));
        }

        return argument;
    }

    private static FieldDeclarationSyntax? CreateEntitySetNameField(TypeDeclarationSyntax typeDeclaration, string? entitySetName)
    {
        if (string.IsNullOrWhiteSpace(entitySetName))
        {
            return null;
        }

        if (typeDeclaration.Members
            .OfType<FieldDeclarationSyntax>()
            .SelectMany(fieldDeclaration => fieldDeclaration.Declaration.Variables)
            .Any(variable => string.Equals(variable.Identifier.ValueText, "EntitySetName", StringComparison.Ordinal)))
        {
            return null;
        }

        return SyntaxFactory.FieldDeclaration(
                SyntaxFactory.VariableDeclaration(
                    SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.StringKeyword)),
                    SyntaxFactory.SingletonSeparatedList(
                        SyntaxFactory.VariableDeclarator("EntitySetName")
                            .WithInitializer(
                                SyntaxFactory.EqualsValueClause(
                                    SyntaxFactory.LiteralExpression(
                                        SyntaxKind.StringLiteralExpression,
                                        SyntaxFactory.Literal(entitySetName)))))))
            .WithModifiers(
                SyntaxFactory.TokenList(
                    SyntaxFactory.Token(SyntaxKind.PrivateKeyword),
                    SyntaxFactory.Token(SyntaxKind.ConstKeyword)));
    }

    private static string? GetEntitySetName(TypeDeclarationSyntax typeDeclaration)
    {
        var entitySetAttribute = typeDeclaration.AttributeLists
            .SelectMany(attributeList => attributeList.Attributes)
            .FirstOrDefault(attribute => attribute.Name.ToString().Contains("EntitySetAttribute", StringComparison.Ordinal));

        if (entitySetAttribute?.ArgumentList?.Arguments.Count != 1
            || entitySetAttribute.ArgumentList.Arguments[0].Expression is not LiteralExpressionSyntax literalExpression
            || !literalExpression.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return null;
        }

        return literalExpression.Token.ValueText;
    }

    private static bool IsValidIdentifier(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        return SyntaxFacts.IsValidIdentifier(candidate);
    }

    private sealed class PropertyAccessorRewriter(string fieldName, string propertyName) : CSharpSyntaxRewriter
    {
        private readonly string _fieldName = fieldName;
        private readonly string _propertyName = propertyName;

        public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            if (node.Name.Identifier.ValueText == _fieldName)
            {
                return SyntaxFactory.IdentifierName("field")
                    .WithTriviaFrom(node);
            }

            return base.VisitMemberAccessExpression(node);
        }

        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (node.Identifier.ValueText == _fieldName)
            {
                return SyntaxFactory.IdentifierName("field")
                    .WithTriviaFrom(node);
            }

            return base.VisitIdentifierName(node);
        }

        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            if (node.Expression is MemberAccessExpressionSyntax memberAccess
                && memberAccess.Name.Identifier.ValueText == "OnPropertyChanged"
                && node.ArgumentList.Arguments.Count == 1
                && node.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax literalExpression
                && literalExpression.IsKind(SyntaxKind.StringLiteralExpression)
                && string.Equals(literalExpression.Token.ValueText, _propertyName, StringComparison.Ordinal))
            {
                var nameofArgument = SyntaxFactory.Argument(
                    SyntaxFactory.ParseExpression($"nameof({_propertyName})"));

                return node.WithArgumentList(
                    node.ArgumentList.WithArguments(SyntaxFactory.SingletonSeparatedList(nameofArgument)));
            }

            return base.VisitInvocationExpression(node);
        }
    }

    private sealed class PropertyNotificationRewriter(string propertyName) : CSharpSyntaxRewriter
    {
        private readonly string _propertyName = propertyName;

        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            if (node.Expression is MemberAccessExpressionSyntax memberAccess
                && memberAccess.Name.Identifier.ValueText == "OnPropertyChanged"
                && node.ArgumentList.Arguments.Count == 1
                && node.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax literalExpression
                && literalExpression.IsKind(SyntaxKind.StringLiteralExpression)
                && string.Equals(literalExpression.Token.ValueText, _propertyName, StringComparison.Ordinal))
            {
                var nameofArgument = SyntaxFactory.Argument(
                    SyntaxFactory.ParseExpression($"nameof({_propertyName})"));

                return node.WithArgumentList(
                    node.ArgumentList.WithArguments(SyntaxFactory.SingletonSeparatedList(nameofArgument)));
            }

            return base.VisitInvocationExpression(node);
        }
    }

    private sealed class NullableSyntaxRewriter : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitQualifiedName(QualifiedNameSyntax node)
        {
            if (TryRewriteNullable(node.Left.ToString(), node.Right, out var rewrittenNullable))
            {
                return rewrittenNullable;
            }

            return base.VisitQualifiedName(node);
        }

        public override SyntaxNode? VisitGenericName(GenericNameSyntax node)
        {
            if (TryRewriteNullable(prefix: null, node, out var rewrittenNullable))
            {
                return rewrittenNullable;
            }

            return base.VisitGenericName(node);
        }

        private static bool TryRewriteNullable(string? prefix, SimpleNameSyntax typeName, out TypeSyntax rewrittenNullable)
        {
            rewrittenNullable = null!;

            if (typeName is not GenericNameSyntax genericName
                || !string.Equals(genericName.Identifier.ValueText, "Nullable", StringComparison.Ordinal)
                || genericName.TypeArgumentList.Arguments.Count != 1)
            {
                return false;
            }

            if (prefix is not null
                && !string.Equals(prefix, "global::System", StringComparison.Ordinal)
                && !string.Equals(prefix, "System", StringComparison.Ordinal))
            {
                return false;
            }

            var innerType = genericName.TypeArgumentList.Arguments[0];
            rewrittenNullable = SyntaxFactory.NullableType(innerType);

            return true;
        }
    }

    private sealed class SystemUsingRewriter : CSharpSyntaxRewriter
    {
        private static readonly string[] s_namePrefixes =
        [
            "global::System.CodeDom.Compiler.",
            "global::System.ComponentModel.",
            "global::System.Data.Services.Client.",
            "global::System.Data.Services.Common.",
            "global::Microsoft.Data.Edm.",
            "global::System.",
            "System.CodeDom.Compiler.",
            "System.ComponentModel.",
            "System.Data.Services.Client.",
            "System.Data.Services.Common.",
            "Microsoft.Data.Edm.",
            "System.",
        ];

        private static readonly string[] s_candidateUsings =
        [
            "System",
            "System.CodeDom.Compiler",
            "System.ComponentModel",
            "System.Data.Services.Client",
            "System.Data.Services.Common",
            "Microsoft.Data.Edm",
        ];

        public CompilationUnitSyntax Modernize(CompilationUnitSyntax compilationUnit)
        {
            var rewrittenCompilationUnit = (CompilationUnitSyntax)Visit(compilationUnit)!;
            var existingUsings = rewrittenCompilationUnit.Usings
                .Select(@using => @using.Name?.ToString())
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToHashSet(StringComparer.Ordinal);
            var additionalUsings = s_candidateUsings
                .Where(candidate => !existingUsings.Contains(candidate))
                .Select(candidate => SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(candidate)))
                .ToArray();

            return rewrittenCompilationUnit.WithUsings(
                rewrittenCompilationUnit.Usings.InsertRange(0, additionalUsings));
        }

        public override SyntaxNode? VisitAliasQualifiedName(AliasQualifiedNameSyntax node)
        {
            if (node.Alias.Identifier.ValueText != "global")
            {
                return base.VisitAliasQualifiedName(node);
            }

            var fullName = node.ToString();

            if (TrySimplifyName(fullName, out var simplifiedName))
            {
                return simplifiedName.WithTriviaFrom(node);
            }

            return fullName switch
            {
                "global::System" => SyntaxFactory.IdentifierName("System").WithTriviaFrom(node),
                _ when fullName.StartsWith("global::System.", StringComparison.Ordinal) => RewriteQualifiedType(node, fullName, "global::"),
                _ when fullName.StartsWith("global::Microsoft.Data.Edm.", StringComparison.Ordinal) => RewriteQualifiedType(node, fullName, "global::"),
                _ => base.VisitAliasQualifiedName(node),
            };
        }

        public override SyntaxNode? VisitQualifiedName(QualifiedNameSyntax node)
        {
            return node.ToString() switch
            {
                var fullName when TrySimplifyName(fullName, out var simplifiedName) => Visit(simplifiedName.WithTriviaFrom(node)),
                _ => base.VisitQualifiedName(node),
            };
        }

        public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            return node.ToString() switch
            {
                var fullName when TrySimplifyExpression(fullName, out var simplifiedExpression) => Visit(simplifiedExpression.WithTriviaFrom(node)),
                _ => base.VisitMemberAccessExpression(node),
            };
        }

        private static NameSyntax RewriteQualifiedType(AliasQualifiedNameSyntax originalNode, string fullName, string prefix)
        {
            var remainingName = fullName[prefix.Length..];
            var rewrittenName = SyntaxFactory.ParseName(remainingName);

            return rewrittenName.WithTriviaFrom(originalNode);
        }

        private static bool TrySimplifyName(string fullName, out NameSyntax simplifiedName)
        {
            simplifiedName = null!;

            foreach (var prefix in s_namePrefixes)
            {
                if (!fullName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                var remainingName = fullName[prefix.Length..];
                simplifiedName = SyntaxFactory.ParseName(remainingName);
                return true;
            }

            return false;
        }

        private static bool TrySimplifyExpression(string fullName, out ExpressionSyntax simplifiedExpression)
        {
            simplifiedExpression = null!;

            foreach (var prefix in s_namePrefixes)
            {
                if (!fullName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                var remainingName = fullName[prefix.Length..];
                simplifiedExpression = SyntaxFactory.ParseExpression(remainingName);
                return true;
            }

            return false;
        }
    }
}
