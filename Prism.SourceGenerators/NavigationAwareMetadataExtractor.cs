using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Helpers;
using Prism.SourceGenerators.Models;

namespace Prism.SourceGenerators;

internal static class NavigationAwareMetadataExtractor
{
    internal const string NavigationAwareAttributeMetadataName = "Prism.SourceGenerators.NavigationAwareAttribute";

    internal static Result<NavigationAwareGenerationInfo> ExtractGenerationInfo(
        GeneratorAttributeSyntaxContext context,
        System.Threading.CancellationToken token)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { TypeKind: TypeKind.Class } classSymbol)
        {
            return new Result<NavigationAwareGenerationInfo>(default!, ImmutableArray<DiagnosticInfo>.Empty);
        }

        Compilation compilation = context.SemanticModel.Compilation;
        string? regionsNamespace = PrismRegionsModel.ResolveRegionsNamespace(compilation);
        ImmutableArray<DiagnosticInfo> diagnostics = ValidatePartial(classSymbol);

        (EquatableArray<ParameterBindingInfo> bindings, ImmutableArray<DiagnosticInfo> bindingDiagnostics) =
            ParameterBinding.Extract(classSymbol, ParameterBindingKind.Navigation, compilation, token);

        ImmutableArray<DiagnosticInfo> allDiagnostics = diagnostics.AddRange(bindingDiagnostics);
        if (regionsNamespace is null)
        {
            return new Result<NavigationAwareGenerationInfo>(default!, allDiagnostics.Add(
                DiagnosticInfo.Create(PrismRegionsModel.MissingApi, classSymbol, "INavigationAware")));
        }

        return new Result<NavigationAwareGenerationInfo>(
            new NavigationAwareGenerationInfo(
                HierarchyInfo.From(classSymbol),
                regionsNamespace,
                compilation.GetTypeByMetadataName(regionsNamespace + ".INavigationAware") is not null
                    ? "INavigationAware" : "IRegionAware",
                ResolveHook(classSymbol, "IsNavigationTargetCore",
                    compilation.GetTypeByMetadataName(regionsNamespace + ".NavigationContext")),
                bindings),
            allDiagnostics);
    }

    internal static DecisionHook ResolveHook(INamedTypeSymbol type, string name, INamedTypeSymbol? argument)
    {
        foreach (var method in type.GetMembers(name).OfType<IMethodSymbol>())
        {
            if (method.Arity != 0 || method.ReturnType.SpecialType != SpecialType.System_Boolean ||
                (argument is null ? !method.Parameters.IsEmpty :
                    method.Parameters.Length != 1 || method.Parameters[0].RefKind != RefKind.None ||
                    !SymbolEqualityComparer.Default.Equals(argument, method.Parameters[0].Type)))
            {
                continue;
            }
            if (method.PartialImplementationPart is not null ||
                !method.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is MethodDeclarationSyntax syntax &&
                    syntax.Modifiers.Any(SyntaxKind.PartialKeyword)))
            {
                return DecisionHook.Existing;
            }
            return method.IsPartialDefinition ? DecisionHook.Implement : DecisionHook.Declare;
        }
        return DecisionHook.Default;
    }

    private static ImmutableArray<DiagnosticInfo> ValidatePartial(INamedTypeSymbol classSymbol)
    {
        bool isPartial = classSymbol.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax())
            .OfType<TypeDeclarationSyntax>()
            .Any(syntax => syntax.Modifiers.Any(Microsoft.CodeAnalysis.CSharp.SyntaxKind.PartialKeyword));

        if (isPartial)
        {
            return ImmutableArray<DiagnosticInfo>.Empty;
        }

        return ImmutableArray.Create(
            DiagnosticInfo.Create(
                DiagnosticDescriptors.NonPartialClassWithNavigationAware,
                classSymbol,
                classSymbol.Name));
    }
}
