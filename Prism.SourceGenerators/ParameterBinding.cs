using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Helpers;
using Prism.SourceGenerators.Models;

namespace Prism.SourceGenerators;

/// <summary>
/// Which <c>From*</c> attribute and PSG diagnostic trio apply to a Parameter Binding extract.
/// </summary>
/// <param name="AttributeMetadataName">Fully qualified attribute metadata name.</param>
/// <param name="InvalidTarget">Diagnostic when the attribute is not on a field or property.</param>
/// <param name="RequiresObservableProperty">Warning when <c>[ObservableProperty]</c> is missing.</param>
/// <param name="EmptyKey">Error when an explicit key is empty or whitespace.</param>
internal readonly record struct ParameterBindingKind(
    string AttributeMetadataName,
    DiagnosticDescriptor InvalidTarget,
    DiagnosticDescriptor RequiresObservableProperty,
    DiagnosticDescriptor EmptyKey)
{
    internal const string FromNavigationParameterAttributeMetadataName = "Prism.SourceGenerators.FromNavigationParameterAttribute";
    internal const string FromDialogParameterAttributeMetadataName = "Prism.SourceGenerators.FromDialogParameterAttribute";

    /// <summary>
    /// <c>[FromNavigationParameter]</c> with PSG7006–PSG7008.
    /// </summary>
    public static ParameterBindingKind Navigation { get; } = new(
        FromNavigationParameterAttributeMetadataName,
        DiagnosticDescriptors.FromNavigationParameterOnInvalidTarget,
        DiagnosticDescriptors.FromNavigationParameterRequiresObservableProperty,
        DiagnosticDescriptors.FromNavigationParameterEmptyKey);

    /// <summary>
    /// <c>[FromDialogParameter]</c> with PSG7103–PSG7105.
    /// </summary>
    public static ParameterBindingKind Dialog { get; } = new(
        FromDialogParameterAttributeMetadataName,
        DiagnosticDescriptors.FromDialogParameterOnInvalidTarget,
        DiagnosticDescriptors.FromDialogParameterRequiresObservableProperty,
        DiagnosticDescriptors.FromDialogParameterEmptyKey);
}

/// <summary>
/// Parameter Binding extract and emit helpers shared by NavigationAware and DialogAware.
/// </summary>
internal static class ParameterBinding
{
    private const string ObservablePropertyAttributeMetadataName = "Prism.SourceGenerators.ObservablePropertyAttribute";

    private static readonly DiagnosticDescriptor Unwritable = new(
        "PSG7011", "Cannot write parameter binding",
        "The binding for '{0}' is hidden, inaccessible or unwritable from '{1}' and will be skipped",
        "Prism.SourceGenerators", DiagnosticSeverity.Warning, true);

    /// <summary>
    /// Extracts typed Parameter Bindings for members annotated with the Kind's <c>From*</c> attribute.
    /// Warnings omit only the offending binding; Errors are returned for the caller to treat as blocking.
    /// </summary>
    internal static (EquatableArray<ParameterBindingInfo> Bindings, ImmutableArray<DiagnosticInfo> Diagnostics)
        Extract(INamedTypeSymbol classSymbol, ParameterBindingKind kind, Compilation compilation, CancellationToken token)
    {
        var bindingBuilder = ImmutableArray.CreateBuilder<ParameterBindingInfo>();
        var diagnosticBuilder = ImmutableArray.CreateBuilder<DiagnosticInfo>();

        var owners = new Dictionary<string, INamedTypeSymbol>(StringComparer.Ordinal);
        foreach (ISymbol member in classSymbol.GetAllMembers())
        {
            token.ThrowIfCancellationRequested();
            // Walk from the most derived declaration outwards. Account for this
            // round's generated property names as well as existing declarations.
            var observable = member.GetAttributes().FirstOrDefault(static a =>
                a.AttributeClass?.ToDisplayString() == ObservablePropertyAttributeMetadataName);
            string propertyName = member is IFieldSymbol && observable is not null
                ? NamingHelpers.GetPropertyNameFromField(member.Name) : member.Name;
            if (!owners.TryGetValue(propertyName, out var owner))
            {
                owners.Add(propertyName, owner = member.ContainingType);
            }
            bool shadowed = !SymbolEqualityComparer.Default.Equals(owner, member.ContainingType);
            AttributeData? attr = null;
            foreach (AttributeData a in member.GetAttributes())
            {
                if (a.AttributeClass?.ToDisplayString() == kind.AttributeMetadataName)
                {
                    attr = a;
                    break;
                }
            }

            if (attr is null)
            {
                continue;
            }

            if (member is not IFieldSymbol and not IPropertySymbol)
            {
                diagnosticBuilder.Add(
                    DiagnosticInfo.Create(
                        kind.InvalidTarget,
                        member,
                        member.Name));
                continue;
            }

            if (observable is null)
            {
                diagnosticBuilder.Add(
                    DiagnosticInfo.Create(
                        kind.RequiresObservableProperty,
                        member,
                        member.Name));
                continue;
            }

            // The observable generator diagnoses invalid declarations. A second
            // generator must never reference a property that will not be emitted.
            if (!CanGenerate(member, compilation, token))
                continue;

            bool explicitName = attr.TryGetNamedArgument<string>("Key", out var explicitKey);
            if (!explicitName && !attr.ConstructorArguments.IsEmpty)
            {
                explicitName = true;
                attr.TryGetConstructorArgument<string>(0, out explicitKey);
            }

            if (member.IsStatic || shadowed || !IsWritable(member, observable, classSymbol, compilation))
            {
                diagnosticBuilder.Add(DiagnosticInfo.Create(Unwritable, member, propertyName, classSymbol.Name));
                continue;
            }

            string propertyType = (member is IFieldSymbol f ? f.Type : ((IPropertySymbol)member).Type)
                .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            if (explicitName && string.IsNullOrWhiteSpace(explicitKey))
            {
                diagnosticBuilder.Add(
                    DiagnosticInfo.Create(
                        kind.EmptyKey,
                        member,
                        member.Name));
                continue;
            }

            string parameterKey = explicitKey ?? propertyName;
            bindingBuilder.Add(new ParameterBindingInfo(propertyName, propertyType, parameterKey));
        }

        return (bindingBuilder.ToImmutable().AsEquatableArray(), diagnosticBuilder.ToImmutable());
    }

    /// <summary>
    /// Builds indented <c>TryGetValue</c> assignment statements for the given bindings.
    /// Does not include the Aware <c>*Core</c> call — callers append that.
    /// </summary>
    /// <param name="bindings">Clean Parameter Bindings to emit.</param>
    /// <param name="parametersAccessExpression">
    /// Expression that exposes <c>TryGetValue&lt;T&gt;</c>
    /// (e.g. <c>navigationContext.Parameters</c> or <c>parameters</c>).
    /// </param>
    internal static string BuildBindingStatements(
        ImmutableArray<ParameterBindingInfo> bindings,
        string parametersAccessExpression)
    {
        if (bindings.IsDefaultOrEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        for (int i = 0; i < bindings.Length; i++)
        {
            var binding = bindings[i];
            string key = SymbolDisplay.FormatLiteral(binding.ParameterKey, quote: true);
            string local = "__parameter" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string property = Escape(binding.PropertyName);
            sb.AppendLine($"    if ({parametersAccessExpression}.TryGetValue<{binding.PropertyType}>({key}, out var {local}))");
            sb.AppendLine($"        this.{property} = {local};");
        }

        return sb.ToString();
    }

    internal static string Escape(string name) => ObservablePropertyGenerator.Escape(name);

    internal static bool CanGenerate(ISymbol member, Compilation compilation, CancellationToken token) =>
        member switch
        {
            IFieldSymbol field => ObservablePropertyGenerator.CanGenerateField(field, token, compilation),
            IPropertySymbol property => property.DeclaringSyntaxReferences.IsEmpty ||
                ObservablePropertyGenerator.CanImplementProperty(property, compilation, token),
            _ => false
        };

    private static bool IsWritable(ISymbol member, AttributeData observable, INamedTypeSymbol within, Compilation compilation)
    {
        if (member is IPropertySymbol property)
        {
            return property.SetMethod is { IsInitOnly: false } setter &&
                compilation.IsSymbolAccessibleWithin(setter, within);
        }

        if (SymbolEqualityComparer.Default.Equals(member.ContainingType, within))
        {
            return true;
        }

        var access = ObservablePropertyGenerator.ReadPropertyAccessFromObservablePropertyAttribute(observable);
        return access switch
        {
            Accessibility.Private => false,
            Accessibility.Internal or Accessibility.ProtectedAndInternal =>
                SymbolEqualityComparer.Default.Equals(member.ContainingAssembly, within.ContainingAssembly) ||
                member.ContainingAssembly.GivesAccessTo(within.ContainingAssembly),
            _ => true
        };
    }
}
