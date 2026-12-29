using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis;
using Prism.SourceGenerators.Extensions;

namespace Prism.SourceGenerators;

/// <summary>Resolves Prism 8 vs Prism 9+ regions API namespaces for source generation.</summary>
internal static class PrismRegionsModel
{
    internal const string Prism9RegionsNamespace = "Prism.Navigation.Regions";

    internal const string Prism8RegionsNamespace = "Prism.Regions";

    internal static string? ResolveRegionsNamespace(Compilation compilation)
    {
        if (compilation.GetTypeByMetadataName($"{Prism9RegionsNamespace}.INavigationAware") is not null ||
            compilation.GetTypeByMetadataName($"{Prism9RegionsNamespace}.IRegionAware") is not null)
        {
            return Prism9RegionsNamespace;
        }

        if (compilation.GetTypeByMetadataName($"{Prism8RegionsNamespace}.INavigationAware") is not null)
        {
            return Prism8RegionsNamespace;
        }

        return null;
    }

    internal static readonly DiagnosticDescriptor MissingApi = new(
        "PSG7009", "Missing Prism navigation API",
        "Reference a Prism package providing '{0}' to generate region navigation",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);

    internal static bool HasStringOverload(INamedTypeSymbol type, bool extension)
    {
        int offset = extension ? 1 : 0;
        return type.GetMembers("RequestNavigate").OfType<IMethodSymbol>().Any(m =>
            m.IsExtensionMethod == extension && m.Parameters.Length == 2 + offset &&
            m.Parameters[offset].Type.SpecialType == SpecialType.System_String &&
            m.Parameters[1 + offset].Type.SpecialType == SpecialType.System_String);
    }
}

/// <summary>Resolves the receiver and Prism contract as a pair, never from independent probes.</summary>
internal static class PrismServiceLookup
{
    internal static (string? Receiver, INamedTypeSymbol? Contract, string? PrimaryParameter) Find(
        Compilation compilation, INamedTypeSymbol type, string? requested,
        string modernName, string legacyName, CancellationToken token)
    {
        var modern = compilation.GetTypeByMetadataName(modernName);
        var legacy = compilation.GetTypeByMetadataName(legacyName);
        if (modern is null && legacy is null)
        {
            return default;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in type.GetAllMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member.IsImplicitlyDeclared || !member.CanBeReferencedByName ||
                (requested is not null && requested != member.Name) || !seen.Add(member.Name))
            {
                continue;
            }

            var memberType = member switch
            {
                IFieldSymbol f when compilation.IsSymbolAccessibleWithin(f, type) => f.Type,
                IPropertySymbol { IsIndexer: false, GetMethod: { } get } p
                    when compilation.IsSymbolAccessibleWithin(get, type) => p.Type,
                _ => null
            };
            if (memberType is null)
            {
                continue;
            }

            string prefix = member.IsStatic ? member.ContainingType.GetFullyQualifiedName() + "." : "this.";
            var match = Match(memberType, prefix + ParameterBinding.Escape(member.Name));
            if (match.Contract is not null)
            {
                return (match.Receiver, match.Contract, null);
            }
        }

        foreach (var constructor in type.InstanceConstructors)
        {
            foreach (var parameter in constructor.Parameters)
            {
                token.ThrowIfCancellationRequested();
                if ((requested is not null && requested != parameter.Name) ||
                    !parameter.DeclaringSyntaxReferences.Any(r => r.GetSyntax(token).Parent?.Parent is TypeDeclarationSyntax))
                {
                    continue;
                }
                var match = Match(parameter.Type, ParameterBinding.Escape(parameter.Name));
                if (match.Contract is not null)
                {
                    return (match.Receiver, match.Contract, parameter.Name);
                }
            }
        }
        return (null, modern ?? legacy, null);

        (string? Receiver, INamedTypeSymbol? Contract) Match(ITypeSymbol candidate, string expression)
        {
            if (SymbolEqualityComparer.Default.Equals(candidate, modern)) return (expression, modern);
            if (SymbolEqualityComparer.Default.Equals(candidate, legacy)) return (expression, legacy);

            foreach (var implemented in candidate.AllInterfaces)
            {
                if (SymbolEqualityComparer.Default.Equals(implemented, modern) ||
                    SymbolEqualityComparer.Default.Equals(implemented, legacy))
                {
                    return ($"(({implemented.GetFullyQualifiedName()}){expression})", implemented);
                }
            }
            return default;
        }
    }
}
