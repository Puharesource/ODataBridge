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
        var finalizedCompilationUnit = rewrittenCompilationUnit.WithMembers(SyntaxFactory.List(members));
        var nullableReferenceRewriter = new NullableReferenceRewriter(finalizedCompilationUnit);

        return (CompilationUnitSyntax)nullableReferenceRewriter.Visit(finalizedCompilationUnit)!;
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
            && attribute.ArgumentList.Arguments is [{ Expression: LiteralExpressionSyntax entitySetLiteral }]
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
                    SyntaxFactory.Token(SyntaxKind.PublicKeyword),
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
            if (node is { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "OnPropertyChanged" }, ArgumentList.Arguments.Count: 1 }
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
            if (node is { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "OnPropertyChanged" }, ArgumentList.Arguments.Count: 1 }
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

    private sealed class NullableReferenceRewriter : CSharpSyntaxRewriter
    {
        private static readonly HashSet<string> s_knownValueTypes =
        [
            "bool",
            "byte",
            "sbyte",
            "char",
            "decimal",
            "double",
            "float",
            "int",
            "uint",
            "long",
            "ulong",
            "short",
            "ushort",
            "nint",
            "nuint",
            "System.Boolean",
            "System.Byte",
            "System.SByte",
            "System.Char",
            "System.Decimal",
            "System.Double",
            "System.Single",
            "System.Int16",
            "System.Int32",
            "System.Int64",
            "System.UInt16",
            "System.UInt32",
            "System.UInt64",
            "System.IntPtr",
            "System.UIntPtr",
            "System.Guid",
            "System.DateTime",
            "System.DateTimeOffset",
            "System.TimeSpan",
        ];

        private readonly Dictionary<string, SyntaxKind> _declaredTypeKinds;
        private readonly Dictionary<string, TypeSyntax> _nullablePropertyTypes;

        public NullableReferenceRewriter(CompilationUnitSyntax compilationUnit)
        {
            _declaredTypeKinds = BuildDeclaredTypeKinds(compilationUnit);
            _nullablePropertyTypes = BuildNullablePropertyTypes(compilationUnit, _declaredTypeKinds);
        }

        public override SyntaxNode? VisitPropertyDeclaration(PropertyDeclarationSyntax node)
        {
            if (_nullablePropertyTypes.TryGetValue(GetPropertyKey(node), out var nullableType))
            {
                node = node.WithType(nullableType);
            }

            return base.VisitPropertyDeclaration(node);
        }

        public override SyntaxNode? VisitFieldDeclaration(FieldDeclarationSyntax node)
        {
            if (CanAnnotateField(node, _declaredTypeKinds))
            {
                node = node.WithDeclaration(node.Declaration.WithType(MakeNullable(node.Declaration.Type)));
            }

            return base.VisitFieldDeclaration(node);
        }

        public override SyntaxNode? VisitEventFieldDeclaration(EventFieldDeclarationSyntax node)
        {
            if (CanAnnotateEvent(node, _declaredTypeKinds))
            {
                node = node.WithDeclaration(node.Declaration.WithType(MakeNullable(node.Declaration.Type)));
            }

            return base.VisitEventFieldDeclaration(node);
        }

        public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            if (node.Modifiers.Any(SyntaxKind.PartialKeyword)
                && node.ParameterList.Parameters.Count > 0
                && TryGetChangingPropertyName(node.Identifier.ValueText, out var propertyName)
                && _nullablePropertyTypes.TryGetValue(GetPropertyKey(node, propertyName), out var nullableType))
            {
                var firstParameter = node.ParameterList.Parameters[0];
                if (!firstParameter.Type?.IsKind(SyntaxKind.NullableType) == true)
                {
                    node = node.WithParameterList(
                        node.ParameterList.WithParameters(
                            node.ParameterList.Parameters.Replace(firstParameter, firstParameter.WithType(nullableType))));
                }
            }

            return base.VisitMethodDeclaration(node);
        }

        private static Dictionary<string, SyntaxKind> BuildDeclaredTypeKinds(CompilationUnitSyntax compilationUnit)
        {
            var declaredTypeKinds = new Dictionary<string, SyntaxKind>(StringComparer.Ordinal);

            foreach (var typeDeclaration in compilationUnit.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                declaredTypeKinds[typeDeclaration.Identifier.ValueText] = typeDeclaration.Kind();
            }

            foreach (var enumDeclaration in compilationUnit.DescendantNodes().OfType<EnumDeclarationSyntax>())
            {
                declaredTypeKinds[enumDeclaration.Identifier.ValueText] = enumDeclaration.Kind();
            }

            foreach (var delegateDeclaration in compilationUnit.DescendantNodes().OfType<DelegateDeclarationSyntax>())
            {
                declaredTypeKinds[delegateDeclaration.Identifier.ValueText] = delegateDeclaration.Kind();
            }

            return declaredTypeKinds;
        }

        private static Dictionary<string, TypeSyntax> BuildNullablePropertyTypes(
            CompilationUnitSyntax compilationUnit,
            IReadOnlyDictionary<string, SyntaxKind> declaredTypeKinds)
        {
            var propertyTypes = new Dictionary<string, TypeSyntax>(StringComparer.Ordinal);

            foreach (var propertyDeclaration in compilationUnit.DescendantNodes().OfType<PropertyDeclarationSyntax>())
            {
                if (!CanAnnotateProperty(propertyDeclaration, declaredTypeKinds))
                {
                    continue;
                }

                propertyTypes[GetPropertyKey(propertyDeclaration)] = MakeNullable(propertyDeclaration.Type);
            }

            return propertyTypes;
        }

        private static bool CanAnnotateProperty(
            PropertyDeclarationSyntax propertyDeclaration,
            IReadOnlyDictionary<string, SyntaxKind> declaredTypeKinds)
        {
            if (!IsReferenceType(propertyDeclaration.Type, declaredTypeKinds))
            {
                return false;
            }

            if (propertyDeclaration.Type.IsKind(SyntaxKind.NullableType))
            {
                return false;
            }

            if (propertyDeclaration.Initializer is not null)
            {
                return false;
            }

            if (IsGuaranteedNonNullProperty(propertyDeclaration))
            {
                return false;
            }

            return true;
        }

        private static bool CanAnnotateField(
            FieldDeclarationSyntax fieldDeclaration,
            IReadOnlyDictionary<string, SyntaxKind> declaredTypeKinds)
        {
            if (fieldDeclaration.Modifiers.Any(SyntaxKind.ConstKeyword))
            {
                return false;
            }

            return CanAnnotateDeclaration(fieldDeclaration.Declaration, declaredTypeKinds);
        }

        private static bool CanAnnotateEvent(
            EventFieldDeclarationSyntax eventDeclaration,
            IReadOnlyDictionary<string, SyntaxKind> declaredTypeKinds)
        {
            return CanAnnotateDeclaration(eventDeclaration.Declaration, declaredTypeKinds);
        }

        private static bool CanAnnotateDeclaration(
            VariableDeclarationSyntax declaration,
            IReadOnlyDictionary<string, SyntaxKind> declaredTypeKinds)
        {
            if (!IsReferenceType(declaration.Type, declaredTypeKinds)
                || declaration.Type.IsKind(SyntaxKind.NullableType))
            {
                return false;
            }

            foreach (var variable in declaration.Variables)
            {
                if (variable.Initializer is null || variable.Initializer.Value.IsKind(SyntaxKind.NullLiteralExpression))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsGuaranteedNonNullProperty(PropertyDeclarationSyntax propertyDeclaration)
        {
            if (propertyDeclaration.Type is GenericNameSyntax { Identifier.ValueText: "DataServiceQuery" }
                || propertyDeclaration.Type is QualifiedNameSyntax { Right.Identifier.ValueText: "DataServiceQuery" }
                || propertyDeclaration.Type is AliasQualifiedNameSyntax { Name.Identifier.ValueText: "DataServiceQuery" })
            {
                return true;
            }

            if (propertyDeclaration.AccessorList?.Accessors
                    .SingleOrDefault(accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration))?.Body
                is not BlockSyntax getBody)
            {
                return false;
            }

            if (getBody.Statements.LastOrDefault() is not ReturnStatementSyntax returnStatement)
            {
                return false;
            }

            var returnedFieldName = returnStatement.Expression switch
            {
                IdentifierNameSyntax identifierName => identifierName.Identifier.ValueText,
                MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
                _ => null,
            };

            if (string.IsNullOrWhiteSpace(returnedFieldName))
            {
                return false;
            }

            return getBody.Statements
                .OfType<IfStatementSyntax>()
                .Any(
                    ifStatement => ifStatement.Condition is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression } equalsExpression
                        && IsMatchingFieldExpression(equalsExpression.Left, returnedFieldName)
                        && equalsExpression.Right.IsKind(SyntaxKind.NullLiteralExpression)
                        && ifStatement.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(
                            assignment => IsMatchingFieldExpression(assignment.Left, returnedFieldName)
                                && !assignment.Right.IsKind(SyntaxKind.NullLiteralExpression)));
        }

        private static bool TryGetChangingPropertyName(string methodName, out string propertyName)
        {
            propertyName = string.Empty;
            const string suffix = "Changing";
            const string prefix = "On";

            if (!methodName.StartsWith(prefix, StringComparison.Ordinal)
                || !methodName.EndsWith(suffix, StringComparison.Ordinal)
                || methodName.Length <= prefix.Length + suffix.Length)
            {
                return false;
            }

            propertyName = methodName[prefix.Length..^suffix.Length];
            return true;
        }

        private static string GetPropertyKey(MemberDeclarationSyntax memberDeclaration, string? propertyName = null)
        {
            var containingTypes = memberDeclaration.Ancestors()
                .OfType<TypeDeclarationSyntax>()
                .Reverse()
                .Select(typeDeclaration => typeDeclaration.Identifier.ValueText);
            var typeKey = string.Join(".", containingTypes);
            var memberName = propertyName ?? ((PropertyDeclarationSyntax)memberDeclaration).Identifier.ValueText;

            return $"{typeKey}|{memberName}";
        }

        private static bool IsReferenceType(TypeSyntax typeSyntax, IReadOnlyDictionary<string, SyntaxKind> declaredTypeKinds)
        {
            return typeSyntax switch
            {
                NullableTypeSyntax => false,
                ArrayTypeSyntax => true,
                PredefinedTypeSyntax predefinedType => predefinedType.Keyword.IsKind(SyntaxKind.StringKeyword)
                    || predefinedType.Keyword.IsKind(SyntaxKind.ObjectKeyword),
                GenericNameSyntax genericName => !string.Equals(genericName.Identifier.ValueText, "Nullable", StringComparison.Ordinal),
                IdentifierNameSyntax identifierName => IsReferenceTypeName(identifierName.Identifier.ValueText, identifierName.Identifier.ValueText, declaredTypeKinds),
                QualifiedNameSyntax qualifiedName => IsReferenceTypeName(qualifiedName.Right.Identifier.ValueText, qualifiedName.ToString(), declaredTypeKinds),
                AliasQualifiedNameSyntax aliasQualifiedName => IsReferenceTypeName(aliasQualifiedName.Name.Identifier.ValueText, aliasQualifiedName.ToString(), declaredTypeKinds),
                _ => false,
            };
        }

        private static bool IsReferenceTypeName(
            string shortName,
            string fullName,
            IReadOnlyDictionary<string, SyntaxKind> declaredTypeKinds)
        {
            if (declaredTypeKinds.TryGetValue(shortName, out var syntaxKind))
            {
                return syntaxKind is SyntaxKind.ClassDeclaration
                    or SyntaxKind.InterfaceDeclaration
                    or SyntaxKind.RecordDeclaration
                    or SyntaxKind.DelegateDeclaration;
            }

            if (s_knownValueTypes.Contains(shortName) || s_knownValueTypes.Contains(fullName))
            {
                return false;
            }

            return true;
        }

        private static TypeSyntax MakeNullable(TypeSyntax typeSyntax)
        {
            if (typeSyntax.IsKind(SyntaxKind.NullableType))
            {
                return typeSyntax;
            }

            return SyntaxFactory.NullableType(typeSyntax.WithoutTrivia())
                .WithTriviaFrom(typeSyntax);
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
            "System.CodeDom.Compiler.",
            "System.ComponentModel.",
            "System.Data.Services.Client.",
            "System.Data.Services.Common.",
            "Microsoft.Data.Edm.",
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
            if (node.Parent is QualifiedNameSyntax parentQualifiedName
                && parentQualifiedName.Left == node)
            {
                return base.VisitQualifiedName(node);
            }

            return node.ToString() switch
            {
                var fullName when TrySimplifyName(fullName, out var simplifiedName) => Visit(simplifiedName.WithTriviaFrom(node)),
                _ => base.VisitQualifiedName(node),
            };
        }

        public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            if (node.Parent is MemberAccessExpressionSyntax parentMemberAccess
                && parentMemberAccess.Expression == node)
            {
                return base.VisitMemberAccessExpression(node);
            }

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
                if (remainingName.Contains('.', StringComparison.Ordinal))
                {
                    continue;
                }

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
                var dotCount = remainingName.Count(character => character == '.');
                if (dotCount > 1)
                {
                    continue;
                }

                simplifiedExpression = SyntaxFactory.ParseExpression(remainingName);
                return true;
            }

            return false;
        }
    }
}
