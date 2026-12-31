using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Helpers;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Models;

namespace Prism.SourceGenerators;

internal static class DialogAwareMetadataExtractor
{
    private static readonly DiagnosticDescriptor InvalidTitle = new(
        "PSG7107", "Incompatible dialog title",
        "The member '{0}' must provide a publicly readable instance string property named Title for this dialog contract",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);

    internal const string DialogAwareAttributeMetadataName = "Prism.SourceGenerators.DialogAwareAttribute";

    internal static Result<DialogAwareGenerationInfo> ExtractGenerationInfo(
        GeneratorAttributeSyntaxContext context,
        System.Threading.CancellationToken token)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { TypeKind: TypeKind.Class } classSymbol)
        {
            return new Result<DialogAwareGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        }
        if (!AttributeDataExtensions.OwnsDeclaration(context, token))
            return new(default!, ImmutableArray<DiagnosticInfo>.Empty);

        Compilation compilation = context.SemanticModel.Compilation;
        string? dialogsNamespace = PrismDialogsModel.ResolveDialogsNamespace(compilation);
        ImmutableArray<DiagnosticInfo> diagnostics = ValidatePartial(classSymbol, token);

        (EquatableArray<ParameterBindingInfo> bindings, ImmutableArray<DiagnosticInfo> bindingDiagnostics) =
            ParameterBinding.Extract(classSymbol, ParameterBindingKind.Dialog, compilation, token);

        ImmutableArray<DiagnosticInfo> allDiagnostics = diagnostics.AddRange(bindingDiagnostics);
        if (dialogsNamespace is null)
        {
            return new Result<DialogAwareGenerationInfo>(default!, allDiagnostics.Add(
                DiagnosticInfo.Create(PrismDialogsModel.MissingApi, classSymbol, "IDialogAware")));
        }

        var (generate, hide, conflict) = ResolveTitle(classSymbol, compilation, dialogsNamespace, token);
        if (conflict is not null)
        {
            allDiagnostics = allDiagnostics.Add(DiagnosticInfo.Create(InvalidTitle, conflict, conflict.Name));
        }

        string title = GetTitleFromAttribute(context.Attributes);
        return new Result<DialogAwareGenerationInfo>(
            new DialogAwareGenerationInfo(
                HierarchyInfo.From(classSymbol),
                title,
                dialogsNamespace,
                PrismDialogsModel.UsesDialogCloseListener(compilation, dialogsNamespace),
                generate,
                hide,
                PropertyChangingAnalysis.WillGenerateChanged(classSymbol) ||
                    PropertyChangingAnalysis.HasHelper(classSymbol, "SetProperty", compilation, token, compilation.GetSpecialType(SpecialType.System_String)),
                NavigationAwareMetadataExtractor.ResolveHook(classSymbol, "CanCloseDialogCore", null, token),
                bindings),
            allDiagnostics);
    }

    // A registration cannot rely on a generated interface when a blocking
    // diagnostic will prevent its emission in this same compilation.
    internal static bool CanImplement(INamedTypeSymbol type, Compilation compilation, CancellationToken token)
    {
        if (PrismDialogsModel.ResolveDialogsNamespace(compilation) is not { } ns ||
            !ValidatePartial(type, token).IsEmpty || ResolveTitle(type, compilation, ns, token).Conflict is not null)
            return false;

        return !ParameterBinding.Extract(type, ParameterBindingKind.Dialog, compilation, token)
            .Diagnostics.Any(static d => d.Descriptor.DefaultSeverity == DiagnosticSeverity.Error);
    }

    private static (bool Generate, bool Hide, ISymbol? Conflict) ResolveTitle(
        INamedTypeSymbol type, Compilation compilation, string ns, CancellationToken token)
    {
        if (!PrismDialogsModel.DialogAwareHasTitle(compilation, ns))
            return default;

        for (var current = type; current is not null; current = current.BaseType)
        {
            token.ThrowIfCancellationRequested();
            bool own = SymbolEqualityComparer.Default.Equals(current, type);
            foreach (var member in current.GetMembers("Title"))
            {
                if (member is IPropertySymbol { IsStatic: false, IsIndexer: false } p &&
                    p.Type.SpecialType == SpecialType.System_String && p.GetMethod?.DeclaredAccessibility == Accessibility.Public)
                    return default;
                if (own) return (false, false, member);
                if (compilation.IsSymbolAccessibleWithin(member, type))
                    return (true, true, null);
            }

            foreach (var field in current.GetMembers().OfType<IFieldSymbol>())
            {
                if (field.IsImplicitlyDeclared || field.Name.Length == 0 ||
                    NamingHelpers.GetPropertyNameFromField(field.Name) != "Title" ||
                    !ObservablePropertyGenerator.CanGenerateField(field, token, compilation))
                    continue;

                var attribute = field.GetAttributes().First(static a =>
                    a.AttributeClass?.ToDisplayString() == "Prism.SourceGenerators.ObservablePropertyAttribute");
                var access = ObservablePropertyGenerator.ReadPropertyAccessFromObservablePropertyAttribute(attribute);
                if (access == Accessibility.Public && field.Type.SpecialType == SpecialType.System_String)
                    return default;
                if (own) return (false, false, field);
                if (access != Accessibility.Private) return (true, true, null);
            }
        }
        return (true, false, null);
    }

    private static string GetTitleFromAttribute(ImmutableArray<AttributeData> attributes)
    {
        foreach (AttributeData attribute in attributes)
        {
            if (attribute.AttributeClass?.ToDisplayString() != DialogAwareAttributeMetadataName)
            {
                continue;
            }

            foreach (KeyValuePair<string, TypedConstant> named in attribute.NamedArguments)
            {
                if (named.Key == "Title" && named.Value.Value is string title)
                {
                    return title;
                }
            }
        }

        return string.Empty;
    }

    private static ImmutableArray<DiagnosticInfo> ValidatePartial(INamedTypeSymbol classSymbol, System.Threading.CancellationToken token)
    {
        bool isPartial = classSymbol.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax(token))
            .OfType<TypeDeclarationSyntax>()
            .Any(syntax => syntax.Modifiers.Any(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PartialKeyword));

        if (isPartial)
        {
            return ImmutableArray<DiagnosticInfo>.Empty;
        }

        return ImmutableArray.Create(
            DiagnosticInfo.Create(
                DiagnosticDescriptors.NonPartialClassWithDialogAware,
                classSymbol,
                classSymbol.Name));
    }
}
