using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Models;
using Prism.SourceGenerators.Helpers;

namespace Prism.SourceGenerators;

internal static class DialogServiceCommandMetadataExtractor
{
    internal const string ShowDialogCommandAttributeMetadataName = "Prism.SourceGenerators.ShowDialogCommandAttribute";

    internal static Result<ShowDialogCommandGenerationInfo> ExtractShowDialogCommand(
        GeneratorAttributeSyntaxContext context,
        CancellationToken token)
    {
        if (context.TargetSymbol is not IMethodSymbol methodSymbol
            || methodSymbol.ContainingType is null)
        {
            return new Result<ShowDialogCommandGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        }

        Compilation compilation = context.SemanticModel.Compilation;
        AttributeData? attribute = context.Attributes.FirstOrDefault(
            static a => a.AttributeClass?.ToDisplayString() == ShowDialogCommandAttributeMetadataName);
        if (attribute is null)
        {
            return new Result<ShowDialogCommandGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        }

        return Extract(methodSymbol, attribute, compilation,
            attribute.ApplicationSyntaxReference?.GetSyntax(token) ?? context.TargetNode, token);
    }

    internal static bool CanGenerateCommand(
        IMethodSymbol method, AttributeData attribute, Compilation compilation, CancellationToken token) =>
        attribute.ApplicationSyntaxReference is { } reference &&
        Extract(method, attribute, compilation, reference.GetSyntax(token), token).Value is not null;

    private static Result<ShowDialogCommandGenerationInfo> Extract(
        IMethodSymbol methodSymbol, AttributeData attribute, Compilation compilation,
        SyntaxNode origin, CancellationToken token)
    {
        var containingType = methodSymbol.ContainingType;
        string? dialogName = attribute.TryGetNamedString("Name");
        string commandName = DelegateCommandGenerator.GetCommandName(methodSymbol, attribute);
        var (dialogServiceMember, contract, _) = PrismServiceLookup.Find(compilation, containingType,
            attribute.GetNamedArgument<string>("DialogServiceMember"),
            PrismDialogsModel.Prism9DialogsNamespace + ".IDialogService",
            PrismDialogsModel.Prism8DialogsNamespace + ".IDialogService", token);

        ImmutableArray<DiagnosticInfo>.Builder diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        if (string.IsNullOrWhiteSpace(dialogName))
        {
            diagnostics.Add(DiagnosticInfo.Create(
                DiagnosticDescriptors.ShowDialogCommandNameRequired,
                origin,
                methodSymbol.Name));
        }

        if (DelegateCommandGenerator.HasCommandNameConflict(containingType, commandName, token: token) ||
            HasConflictingCallback(methodSymbol, token))
        {
            diagnostics.Add(DiagnosticInfo.Create(DelegateCommandGenerator.InvalidCommandName, origin, commandName));
        }
        if (contract is null)
        {
            diagnostics.Add(DiagnosticInfo.Create(PrismDialogsModel.MissingApi, origin, "IDialogService"));
        }
        else if (dialogServiceMember is null)
        {
            diagnostics.Add(DiagnosticInfo.Create(DiagnosticDescriptors.DialogServiceMemberNotFound, origin, containingType.Name));
        }

        if (diagnostics.Count > 0)
        {
            return new Result<ShowDialogCommandGenerationInfo>(default!, diagnostics.ToImmutable());
        }

        string dialogsNamespace = contract!.ContainingNamespace.ToDisplayString();
        bool usesExtensionShowDialog = string.Equals(
            dialogsNamespace,
            PrismDialogsModel.Prism9DialogsNamespace,
            StringComparison.Ordinal);

        return new Result<ShowDialogCommandGenerationInfo>(
            new ShowDialogCommandGenerationInfo(
                HierarchyInfo.From(containingType),
                methodSymbol.Name,
                commandName,
                dialogServiceMember!,
                dialogName!,
                dialogsNamespace,
                usesExtensionShowDialog),
            ImmutableArray<DiagnosticInfo>.Empty);
    }

    // The public close callback is based on the marked method, even when the
    // command property is renamed. Two marked overloads cannot share that hook.
    private static bool HasConflictingCallback(IMethodSymbol method, CancellationToken token)
    {
        string callback = $"On{method.Name}DialogClosed";
        foreach (var member in method.ContainingType.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member is not IMethodSymbol other)
            {
                if (member.Name == callback || member is IFieldSymbol field &&
                    field.HasAttributeWithFullyQualifiedMetadataName("Prism.SourceGenerators.ObservablePropertyAttribute") &&
                    NamingHelpers.GetPropertyNameFromField(field.Name) == callback)
                    return true;
                continue;
            }
            if (other.Name == method.Name && !SymbolEqualityComparer.Default.Equals(method, other) &&
                other.HasAttributeWithFullyQualifiedMetadataName(ShowDialogCommandAttributeMetadataName))
                return true;

            foreach (var attribute in other.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() is ShowDialogCommandAttributeMetadataName
                    or RegionNavigationMetadataExtractor.NavigateCommandAttributeMetadataName
                    or "Prism.SourceGenerators.DelegateCommandAttribute" or "Prism.SourceGenerators.AsyncDelegateCommandAttribute" &&
                    DelegateCommandGenerator.GetCommandName(other, attribute) == callback)
                    return true;
            }
        }
        return false;
    }
}
