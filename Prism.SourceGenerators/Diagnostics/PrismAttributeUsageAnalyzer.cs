using System.Collections.Immutable;
using System.Collections.Concurrent;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Prism.SourceGenerators.Diagnostics;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PrismAttributeUsageAnalyzer : DiagnosticAnalyzer
{
    private const string ObservablePropertyAttributeName = "Prism.SourceGenerators.ObservablePropertyAttribute";
    private const string DelegateCommandAttributeName = "Prism.SourceGenerators.DelegateCommandAttribute";
    private const string AsyncDelegateCommandAttributeName = "Prism.SourceGenerators.AsyncDelegateCommandAttribute";
    private const string BindableBaseAttributeName = "Prism.SourceGenerators.BindableBaseAttribute";
    private const string BindableValidatorAttributeName = "Prism.SourceGenerators.BindableValidatorAttribute";
    private const string NavigationAwareAttributeName = "Prism.SourceGenerators.NavigationAwareAttribute";
    private const string DialogAwareAttributeName = "Prism.SourceGenerators.DialogAwareAttribute";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            DiagnosticDescriptors.NonPartialClassWithObservableProperty,
            DiagnosticDescriptors.NonPartialClassWithDelegateCommand,
            DiagnosticDescriptors.NonPartialPropertyWithObservableProperty,
            DiagnosticDescriptors.NonPartialClassWithBindableBase,
            DiagnosticDescriptors.NonPartialClassWithBindableValidator,
            DiagnosticDescriptors.NonPartialClassWithNavigationAware,
            DiagnosticDescriptors.NonPartialClassWithDialogAware,
            DiagnosticDescriptors.NonPartialContainingType);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        context.RegisterCompilationStartAction(start =>
        {
            var reported = new ConcurrentDictionary<Location, byte>();
            start.RegisterSymbolAction(symbol => AnalyzeNamedType(symbol, reported), SymbolKind.NamedType);
        });
        context.RegisterSymbolAction(AnalyzeProperty, SymbolKind.Property);
    }

    private static void AnalyzeNamedType(SymbolAnalysisContext context, ConcurrentDictionary<Location, byte> reported)
    {
        if (context.Symbol is not INamedTypeSymbol type || type.TypeKind != TypeKind.Class)
            return;

        if (type.ContainingType != null && IsGenerationTarget(type))
        {
            for (var outer = type.ContainingType; outer != null; outer = outer.ContainingType)
            {
                foreach (var reference in outer.DeclaringSyntaxReferences)
                {
                    if (reference.GetSyntax(context.CancellationToken) is TypeDeclarationSyntax declaration &&
                        !declaration.Modifiers.Any(SyntaxKind.PartialKeyword) &&
                        reported.TryAdd(declaration.Identifier.GetLocation(), 0))
                        context.ReportDiagnostic(Diagnostic.Create(DiagnosticDescriptors.NonPartialContainingType,
                            declaration.Identifier.GetLocation(), outer.Name));
                }
            }
        }

        if (IsPartialType(type, context.CancellationToken))
            return;

        if (HasAttribute(type, BindableBaseAttributeName))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.NonPartialClassWithBindableBase,
                type.Locations.FirstOrDefault(),
                type.Name));
        }

        if (HasAttribute(type, BindableValidatorAttributeName))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.NonPartialClassWithBindableValidator,
                type.Locations.FirstOrDefault(),
                type.Name));
        }

        if (HasAttribute(type, NavigationAwareAttributeName))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.NonPartialClassWithNavigationAware,
                type.Locations.FirstOrDefault(),
                type.Name));
        }

        if (HasAttribute(type, DialogAwareAttributeName))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.NonPartialClassWithDialogAware,
                type.Locations.FirstOrDefault(),
                type.Name));
        }

        if (type.GetMembers().OfType<IFieldSymbol>().Any(field => HasAttribute(field, ObservablePropertyAttributeName))
            || type.GetMembers().OfType<IPropertySymbol>().Any(property => HasAttribute(property, ObservablePropertyAttributeName)))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.NonPartialClassWithObservableProperty,
                type.Locations.FirstOrDefault(),
                type.Name));
        }

        if (type.GetMembers().OfType<IMethodSymbol>().Any(method =>
            HasAttribute(method, DelegateCommandAttributeName) || HasAttribute(method, AsyncDelegateCommandAttributeName)))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.NonPartialClassWithDelegateCommand,
                type.Locations.FirstOrDefault(),
                type.Name));
        }
    }

    private static bool IsGenerationTarget(INamedTypeSymbol type) =>
        type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is
            BindableBaseAttributeName or BindableValidatorAttributeName or NavigationAwareAttributeName or DialogAwareAttributeName)
        || type.GetMembers().Any(m => m.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() is
            ObservablePropertyAttributeName or DelegateCommandAttributeName or AsyncDelegateCommandAttributeName
            or "Prism.SourceGenerators.NavigateCommandAttribute" or "Prism.SourceGenerators.ShowDialogCommandAttribute"));

    private static void AnalyzeProperty(SymbolAnalysisContext context)
    {
        if (context.Symbol is not IPropertySymbol property || !HasAttribute(property, ObservablePropertyAttributeName))
            return;

        if (!IsPartialType(property.ContainingType, context.CancellationToken))
            return;

        PropertyDeclarationSyntax? propertyDeclaration = property.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax(context.CancellationToken))
            .OfType<PropertyDeclarationSyntax>()
            .FirstOrDefault();

        bool isPartialProperty = propertyDeclaration?.Modifiers.Any(SyntaxKind.PartialKeyword) == true;
        if (!isPartialProperty)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.NonPartialPropertyWithObservableProperty,
                property.Locations.FirstOrDefault(),
                property.Name));
        }
    }

    private static bool HasAttribute(ISymbol symbol, string attributeName) =>
        symbol.GetAttributes().Any(attr => attr.AttributeClass?.ToDisplayString() == attributeName);

    private static bool IsPartialType(INamedTypeSymbol type, System.Threading.CancellationToken token)
    {
        return type.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax(token))
            .OfType<TypeDeclarationSyntax>()
            .Any(syntax => syntax.Modifiers.Any(SyntaxKind.PartialKeyword));
    }
}
