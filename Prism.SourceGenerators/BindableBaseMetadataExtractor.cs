using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Models;

namespace Prism.SourceGenerators;

/// <summary>
/// Shared extraction for <c>[BindableBase]</c> (used by <see cref="BindableBaseGenerator"/> and <see cref="PropertyChangingGenerator"/>).
/// </summary>
internal static class BindableBaseMetadataExtractor
{
    public const string BindableBaseAttributeMetadataName = "Prism.SourceGenerators.BindableBaseAttribute";

    public static Result<BindableBaseGenerationInfo> ExtractGenerationInfo(
        GeneratorAttributeSyntaxContext context,
        CancellationToken token)
    {
        INamedTypeSymbol classSymbol = (INamedTypeSymbol)context.TargetSymbol;
        if (!AttributeDataExtensions.OwnsDeclaration(context, token))
            return new(default!, ImmutableArray<DiagnosticInfo>.Empty);

        bool isPartial = classSymbol.DeclaringSyntaxReferences
            .Select(r => r.GetSyntax(token))
            .OfType<TypeDeclarationSyntax>()
            .Any(static t => t.Modifiers.Any(SyntaxKind.PartialKeyword));

        if (!isPartial)
        {
            return new Result<BindableBaseGenerationInfo>(
                default!,
                ImmutableArray.Create(
                    DiagnosticInfo.Create(
                        DiagnosticDescriptors.NonPartialClassWithBindableBase,
                        classSymbol,
                        classSymbol.Name)));
        }

        Compilation compilation = context.SemanticModel.Compilation;

        if (!PropertyChangingAnalysis.EmitsBindableBase(classSymbol))
            return new(default!, ImmutableArray<DiagnosticInfo>.Empty);

        var changed = PropertyChangingAnalysis.Resolve(classSymbol, false, compilation, token, out var changedProblem);
        var changing = PropertyChangingAnalysis.Resolve(classSymbol, true, compilation, token, out var changingProblem);
        if ((changedProblem ?? changingProblem) is { } failure)
            return new(default!, ImmutableArray.Create(DiagnosticInfo.Create(
                ObservableDiagnostics.IncompatibleHelper, classSymbol, classSymbol.Name, failure)));

        return new(new BindableBaseGenerationInfo(HierarchyInfo.From(classSymbol), changed, changing),
            ImmutableArray<DiagnosticInfo>.Empty);
    }
}
