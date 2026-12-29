using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Helpers;
using Prism.SourceGenerators.Models;

namespace Prism.SourceGenerators;

internal static class RegionNavigationMetadataExtractor
{
    private static readonly DiagnosticDescriptor InvalidPath = new(
        "PSG7010", "Invalid navigation target path",
        "The path '{0}' must resolve to a readable string or Uri member of '{1}'",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);

    internal const string NavigateCommandAttributeMetadataName = "Prism.SourceGenerators.NavigateCommandAttribute";
    internal const string NavigateOnChangedAttributeMetadataName = "Prism.SourceGenerators.NavigateOnChangedAttribute";
    internal const string ObservablePropertyAttributeMetadataName = "Prism.SourceGenerators.ObservablePropertyAttribute";

    internal static Result<NavigateCommandGenerationInfo> ExtractNavigateCommand(
        GeneratorAttributeSyntaxContext context,
        CancellationToken token)
    {
        if (context.TargetSymbol is not IMethodSymbol methodSymbol
            || methodSymbol.ContainingType is null)
        {
            return new Result<NavigateCommandGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        }

        Compilation compilation = context.SemanticModel.Compilation;
        AttributeData? attribute = context.Attributes.FirstOrDefault(
            static a => a.AttributeClass?.ToDisplayString() == NavigateCommandAttributeMetadataName);
        if (attribute is null)
        {
            return new Result<NavigateCommandGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        }

        return Extract(methodSymbol, attribute, compilation,
            attribute.ApplicationSyntaxReference?.GetSyntax(token) ?? context.TargetNode, token);
    }

    internal static bool CanGenerateCommand(
        IMethodSymbol method, AttributeData attribute, Compilation compilation, CancellationToken token) =>
        attribute.ApplicationSyntaxReference is { } reference &&
        Extract(method, attribute, compilation, reference.GetSyntax(token), token).Value is not null;

    private static Result<NavigateCommandGenerationInfo> Extract(
        IMethodSymbol methodSymbol, AttributeData attribute, Compilation compilation,
        SyntaxNode origin, CancellationToken token)
    {
        var containingType = methodSymbol.ContainingType;
        string? region = attribute.TryGetNamedString("Region");
        string? target = attribute.TryGetNamedString("Target");
        string commandName = DelegateCommandGenerator.GetCommandName(methodSymbol, attribute);

        ImmutableArray<DiagnosticInfo>.Builder diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        if (string.IsNullOrWhiteSpace(region))
        {
            diagnostics.Add(DiagnosticInfo.Create(
                DiagnosticDescriptors.NavigateCommandRegionRequired,
                origin,
                methodSymbol.Name));
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            diagnostics.Add(DiagnosticInfo.Create(
                DiagnosticDescriptors.NavigateCommandTargetRequired,
                origin,
                methodSymbol.Name));
        }

        if (DelegateCommandGenerator.HasCommandNameConflict(containingType, commandName, token: token))
        {
            diagnostics.Add(DiagnosticInfo.Create(DelegateCommandGenerator.InvalidCommandName, origin, commandName));
        }
        var (receiver, extension, _) = ResolveManager(compilation, containingType, attribute, origin, diagnostics, token);
        if (diagnostics.Count > 0)
        {
            return new Result<NavigateCommandGenerationInfo>(default!, diagnostics.ToImmutable());
        }

        return new Result<NavigateCommandGenerationInfo>(
            new NavigateCommandGenerationInfo(
                HierarchyInfo.From(containingType),
                commandName,
                receiver!,
                region!,
                target!,
                extension),
            ImmutableArray<DiagnosticInfo>.Empty);
    }

    internal static Result<NavigateOnChangedGenerationInfo> ExtractNavigateOnChanged(
        GeneratorAttributeSyntaxContext context,
        CancellationToken token)
    {
        ISymbol? targetSymbol = context.TargetSymbol;
        INamedTypeSymbol? containingType = targetSymbol?.ContainingType as INamedTypeSymbol;
        if (containingType is null)
        {
            return new Result<NavigateOnChangedGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        }

        Compilation compilation = context.SemanticModel.Compilation;
        AttributeData? attribute = context.Attributes.FirstOrDefault(
            static a => a.AttributeClass?.ToDisplayString() == NavigateOnChangedAttributeMetadataName);
        if (attribute is null)
        {
            return new Result<NavigateOnChangedGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        }

        if (targetSymbol is null)
        {
            return new Result<NavigateOnChangedGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        }

        if (!HasObservableProperty(targetSymbol))
        {
            return new Result<NavigateOnChangedGenerationInfo>(
                default!,
                ImmutableArray.Create(
                    DiagnosticInfo.Create(
                        DiagnosticDescriptors.NavigateOnChangedRequiresObservableProperty,
                        targetSymbol,
                        targetSymbol.Name)));
        }

        string? region = attribute.TryGetNamedString("Region");
        string? targetMember = attribute.TryGetNamedString("TargetMember");
        if (!ParameterBinding.CanGenerate(targetSymbol, compilation, token))
            return new Result<NavigateOnChangedGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        SyntaxNode origin = attribute.ApplicationSyntaxReference?.GetSyntax(token) ?? context.TargetNode;

        ImmutableArray<DiagnosticInfo>.Builder diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        if (string.IsNullOrWhiteSpace(region))
        {
            diagnostics.Add(DiagnosticInfo.Create(
                DiagnosticDescriptors.NavigateCommandRegionRequired,
                origin,
                targetSymbol.Name));
        }

        if (string.IsNullOrWhiteSpace(targetMember))
        {
            diagnostics.Add(DiagnosticInfo.Create(
                DiagnosticDescriptors.NavigateOnChangedTargetMemberRequired,
                origin,
                targetSymbol.Name));
        }

        (string propertyName, string fieldType) = GetPropertyInfo(targetSymbol);
        var (receiver, extension, alias) = ResolveManager(compilation, containingType, attribute, origin, diagnostics, token, propertyName);
        if (diagnostics.Count > 0)
        {
            return new Result<NavigateOnChangedGenerationInfo>(default!, diagnostics.ToImmutable());
        }

        var valueType = targetSymbol is IFieldSymbol f ? f.Type : ((IPropertySymbol)targetSymbol).Type;
        string? targetExpression = BuildTargetMemberExpression(compilation, containingType, valueType, targetMember!, token);
        if (targetExpression is null)
        {
            return new Result<NavigateOnChangedGenerationInfo>(default!, ImmutableArray.Create(
                DiagnosticInfo.Create(InvalidPath, origin, targetMember!, fieldType)));
        }

        return new Result<NavigateOnChangedGenerationInfo>(
            new NavigateOnChangedGenerationInfo(
                HierarchyInfo.From(containingType),
                propertyName,
                fieldType,
                receiver!,
                region!,
                targetExpression,
                extension,
                alias),
            ImmutableArray<DiagnosticInfo>.Empty);
    }

    private static bool HasObservableProperty(ISymbol symbol) =>
        symbol.GetAttributes().Any(static a =>
            a.AttributeClass?.ToDisplayString() == ObservablePropertyAttributeMetadataName);

    private static (string PropertyName, string FieldType) GetPropertyInfo(ISymbol symbol) =>
        symbol switch
        {
            IFieldSymbol field => (NamingHelpers.GetPropertyNameFromField(field.Name), field.Type.GetFullyQualifiedNameWithNullabilityAnnotations()),
            IPropertySymbol property => (property.Name, property.Type.GetFullyQualifiedNameWithNullabilityAnnotations()),
            _ => throw new InvalidOperationException("Unexpected symbol for NavigateOnChanged."),
        };

    private static (string? Receiver, string? Extension, string? Alias) ResolveManager(
        Compilation compilation, INamedTypeSymbol type, AttributeData attribute, SyntaxNode origin,
        ImmutableArray<DiagnosticInfo>.Builder diagnostics, CancellationToken token, string? propertyName = null)
    {
        var (receiver, contract, primaryParameter) = PrismServiceLookup.Find(compilation, type,
            attribute.GetNamedArgument<string>("RegionManagerMember"),
            PrismRegionsModel.Prism9RegionsNamespace + ".IRegionManager",
            PrismRegionsModel.Prism8RegionsNamespace + ".IRegionManager", token);
        string? alias = null;
        if (propertyName is not null && contract is not null && primaryParameter is "value" or "__navigationTarget")
        {
            // The partial hook must use the parameter name 'value' to match the
            // observable generator. Resolve a shadowed primary parameter outside it.
            string name = "__psgRegionManagerFor" + propertyName;
            while (!type.GetMembers(name).IsEmpty)
                name += "_";
            alias = $"private {contract.GetFullyQualifiedName()} {name} => {receiver};";
            receiver = "this." + name;
        }

        if (contract is null)
        {
            diagnostics.Add(DiagnosticInfo.Create(PrismRegionsModel.MissingApi, origin, "IRegionManager"));
        }
        else if (receiver is null)
        {
            diagnostics.Add(DiagnosticInfo.Create(DiagnosticDescriptors.RegionManagerMemberNotFound, origin, type.Name));
        }
        else if (!PrismRegionsModel.HasStringOverload(contract, extension: false))
        {
            var extensions = compilation.GetTypeByMetadataName(contract.ContainingNamespace + ".IRegionManagerExtensions");
            if (extensions is not null && PrismRegionsModel.HasStringOverload(extensions, extension: true))
            {
                return (receiver, extensions.GetFullyQualifiedName(), alias);
            }
            diagnostics.Add(DiagnosticInfo.Create(PrismRegionsModel.MissingApi, origin, "RequestNavigate(string, string)"));
        }
        return (receiver, null, alias);
    }

    private static string? BuildTargetMemberExpression(
        Compilation compilation, INamedTypeSymbol within, ITypeSymbol current, string targetMember, CancellationToken token)
    {
        string path = targetMember.Trim();
        if (path.StartsWith("nameof(", StringComparison.Ordinal) && path.EndsWith(")", StringComparison.Ordinal))
        {
            path = path.Substring(7, path.Length - 8);
        }
        var parts = path.Split('.');
        var expression = new StringBuilder("value");
        for (int i = 0; i < parts.Length; i++)
        {
            bool nullable = current.IsReferenceType;
            if (current is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } optional)
            {
                current = optional.TypeArguments[0];
                nullable = true;
            }
            string name = parts[i].Trim().TrimStart('@');
            if (current is not INamedTypeSymbol type || !SyntaxFacts.IsValidIdentifier(name))
            {
                return null;
            }
            ISymbol? member = type.GetAllMembers(name).FirstOrDefault();
            if (member is null && GeneratedPropertyType(type, name, within, compilation, token) is { } generated)
            {
                expression.Append(nullable ? "?." : ".").Append(ParameterBinding.Escape(name));
                current = generated;
                continue;
            }
            if (member is null && i == 0 && parts.Length > 1 && (name == "value" || name == current.Name))
            {
                continue;
            }
            if (member is null || member.IsStatic || !member.CanBeReferencedByName)
            {
                return null;
            }
            ITypeSymbol? next = member switch
            {
                IPropertySymbol { IsIndexer: false, GetMethod: { } get } p
                    when compilation.IsSymbolAccessibleWithin(get, within, type) => p.Type,
                IFieldSymbol f when compilation.IsSymbolAccessibleWithin(f, within, type) => f.Type,
                _ => null
            };
            if (next is null)
            {
                return null;
            }
            expression.Append(nullable ? "?." : ".").Append(ParameterBinding.Escape(name));
            current = next;
        }

        return current.SpecialType == SpecialType.System_String || SymbolEqualityComparer.Default.Equals(current, compilation.GetTypeByMetadataName("System.Uri"))
            ? expression.ToString() : null;
    }

    // Same-round observable properties are not present in the input compilation.
    private static ITypeSymbol? GeneratedPropertyType(INamedTypeSymbol type, string name, INamedTypeSymbol within, Compilation compilation, CancellationToken token)
    {
        foreach (var member in type.GetAllMembersFromSameAssembly().OfType<IFieldSymbol>())
        {
            if (member.IsImplicitlyDeclared || member.Name.Length == 0 ||
                NamingHelpers.GetPropertyNameFromField(member.Name) != name)
            {
                continue;
            }
            var attribute = member.GetAttributes().FirstOrDefault(static a =>
                a.AttributeClass?.ToDisplayString() == ObservablePropertyAttributeMetadataName);
            if (attribute is null || !ObservablePropertyGenerator.CanGenerateField(member, token, compilation)) continue;
            var access = ObservablePropertyGenerator.ReadPropertyAccessFromObservablePropertyAttribute(attribute);
            if (access is Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal ||
                SymbolEqualityComparer.Default.Equals(member.ContainingType, within))
            {
                return member.Type;
            }
        }
        return null;
    }
}
