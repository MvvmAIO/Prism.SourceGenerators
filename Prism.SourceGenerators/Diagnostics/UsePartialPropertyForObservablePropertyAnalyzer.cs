using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Helpers;

namespace Prism.SourceGenerators.Diagnostics;

/// <summary>
/// Suggests converting field-backed <c>[ObservableProperty]</c> members to partial properties when C# 13+ is enabled.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UsePartialPropertyForObservablePropertyAnalyzer : DiagnosticAnalyzer
{
    private const string ObservablePropertyAttributeName = "Prism.SourceGenerators.ObservablePropertyAttribute";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(DiagnosticDescriptors.UsePartialPropertyForObservableProperty);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeFieldDeclaration, SyntaxKind.FieldDeclaration);
    }

    private static void AnalyzeFieldDeclaration(SyntaxNodeAnalysisContext context)
    {
        if (context.Node is not FieldDeclarationSyntax fieldDeclaration)
        {
            return;
        }

        SemanticModel semanticModel = context.SemanticModel;
        if (!SupportsPartialPropertyObservableProperty(semanticModel.Compilation))
        {
            return;
        }

        foreach (VariableDeclaratorSyntax variable in fieldDeclaration.Declaration.Variables)
        {
            ISymbol? symbol = semanticModel.GetDeclaredSymbol(variable, context.CancellationToken);
            if (symbol is not IFieldSymbol field || !HasAttribute(field, ObservablePropertyAttributeName))
            {
                continue;
            }

            INamedTypeSymbol containingType = field.ContainingType;
            if (!IsPartialHierarchy(containingType, context.CancellationToken))
            {
                continue;
            }

            if (!CanConvert(semanticModel.Compilation, variable, field, context.CancellationToken))
            {
                continue;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                DiagnosticDescriptors.UsePartialPropertyForObservableProperty,
                variable.Identifier.GetLocation(),
                variable.Identifier.Text));
        }
    }

    private static bool HasAttribute(ISymbol symbol, string attributeName) =>
        symbol.GetAttributes().Any(attr => attr.AttributeClass?.ToDisplayString() == attributeName);

    private static bool IsPartialHierarchy(INamedTypeSymbol type, System.Threading.CancellationToken token)
    {
        for (var current = type; current != null; current = current.ContainingType)
        {
            foreach (var reference in current.DeclaringSyntaxReferences)
                if (reference.GetSyntax(token) is TypeDeclarationSyntax syntax && !syntax.Modifiers.Any(SyntaxKind.PartialKeyword))
                    return false;
        }
        return true;
    }

    internal static bool SupportsPartialPropertyObservableProperty(Compilation compilation)
    {
#if ROSLYN_4_12_0_OR_GREATER
        return (int)((CSharpCompilation)compilation).LanguageVersion >= 1300;
#else
        return false;
#endif
    }

    internal static bool CanConvert(Compilation compilation, VariableDeclaratorSyntax variable, IFieldSymbol field,
        System.Threading.CancellationToken token)
    {
        if (!SupportsPartialPropertyObservableProperty(compilation) ||
            field.DeclaredAccessibility != Accessibility.Private || field.IsStatic || field.IsVolatile ||
            field.IsReadOnly || field.IsFixedSizeBuffer || field.Name.Length == 0 ||
            (variable.Initializer != null && !compilation.SupportsFieldKeyword()) ||
            variable.Parent?.Parent is not FieldDeclarationSyntax declaration)
            return false;

        string name = NamingHelpers.GetPropertyNameFromField(field.Name);
        if (!SyntaxFacts.IsValidIdentifier(name) || field.Name == name || field.ContainingType.Name == name ||
            ObservablePropertyGenerator.ConflictsWithGeneratedMember(field.ContainingType, name, token) ||
            ObservablePropertyGenerator.BlocksHook(field.ContainingType, name) ||
            field.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(other =>
                !SymbolEqualityComparer.Default.Equals(field, other) && !other.IsImplicitlyDeclared &&
                other.Name.Length > 0 && NamingHelpers.GetPropertyNameFromField(other.Name) == name &&
                HasAttribute(other, ObservablePropertyAttributeName)) ||
            field.ContainingType.GetMembers(name).Any(m => m.DeclaringSyntaxReferences
                .Any(r => !r.SyntaxTree.FilePath.EndsWith(".g.cs", System.StringComparison.OrdinalIgnoreCase))))
            return false;

        // Explicit field targets and storage-only attributes need a manual migration.
        if (declaration.AttributeLists.Any(a => a.Target != null) ||
            declaration.DescendantTrivia().Any(t => declaration.Span.Contains(t.Span) &&
                !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia)))
            return false;

        foreach (var attribute in field.GetAttributes())
        {
            if (attribute.AttributeClass is not { TypeKind: TypeKind.Class } type) return false;
            for (var current = type; current != null; current = current.BaseType)
            {
                var usage = current.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "System.AttributeUsageAttribute");
                if (usage == null) continue;
                if (!usage.TryGetConstructorArgument(0, out int targets) || (targets & (int)System.AttributeTargets.Property) == 0)
                    return false;
                break;
            }
        }
        return true;
    }
}
