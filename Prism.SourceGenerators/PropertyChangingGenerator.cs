using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Models;

namespace Prism.SourceGenerators;

/// <summary>
/// Emits <c>INotifyPropertyChanging</c> infrastructure in companion partial files:
/// <c>*.BindableBase.PropertyChanging.g.cs</c> for generated <c>[BindableBase]</c> when needed, and
/// <c>*.ObservablePropertyChanging.g.cs</c> for <c>[ObservableProperty]</c> when the type does not already get it from hierarchy or <c>[BindableBase]</c> output.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class PropertyChangingGenerator : IIncrementalGenerator
{
    private const string ObservablePropertyAttributeName = "Prism.SourceGenerators.ObservablePropertyAttribute";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<Result<BindableBaseGenerationInfo>> bindableInfos =
            context.SyntaxProvider
                .ForAttributeWithMetadataName(
                    BindableBaseMetadataExtractor.BindableBaseAttributeMetadataName,
                    static (node, _) => node is ClassDeclarationSyntax || node.IsKind(SyntaxKind.RecordDeclaration),
                    static (ctx, token) => BindableBaseMetadataExtractor.ExtractGenerationInfo(ctx, token))
                .Track("Prism.PropertyChanging.Bindable");

        context.RegisterSourceOutput(
            bindableInfos.Where(static item =>
                item.Value is not null
                && !item.HasBlockingDiagnostics
                && item.Value!.Changing != NotificationMembers.None),
            static (spc, item) =>
            {
                BindableBaseGenerationInfo info = item.Value!;
                CompilationUnitSyntax compilationUnit = PropertyChangingSyntax.CreateCompilationUnit(info.Hierarchy, info.Changing);
                spc.AddSource($"{info.Hierarchy.FilenameHint}.BindableBase.PropertyChanging.g.cs", compilationUnit);
            });

        var candidates = context.SyntaxProvider.ForAttributeWithMetadataName(
            ObservablePropertyAttributeName,
            static (node, _) => node is VariableDeclaratorSyntax or PropertyDeclarationSyntax,
            static (ctx, token) => ExtractObservableChanging(ctx, token))
                .Track("Prism.PropertyChanging.Observable");

        context.RegisterSourceOutput(candidates.Where(static item => item is not null),
            static (spc, candidate) =>
            {
                spc.CancellationToken.ThrowIfCancellationRequested();
                var info = candidate!;
                var unit = PropertyChangingSyntax.CreateCompilationUnit(info.Hierarchy, info.Members);
                spc.AddSource($"{info.Hierarchy.FilenameHint}.ObservablePropertyChanging.g.cs", unit);
            });
    }

    private static ObservablePropertyChangingCandidate? ExtractObservableChanging(
        GeneratorAttributeSyntaxContext context, System.Threading.CancellationToken token)
    {
        var type = context.TargetSymbol.ContainingType;
        if (type.TypeKind != TypeKind.Class || type.IsStatic || PropertyChangingAnalysis.EmitsBindableBase(type)
            || !SymbolEqualityComparer.Default.Equals(PropertyChangingAnalysis.FirstObservable(type, token), context.TargetSymbol)
            || !type.DeclaringSyntaxReferences.Any(r => r.GetSyntax(token) is TypeDeclarationSyntax t
                && t.Modifiers.Any(SyntaxKind.PartialKeyword)))
            return null;

        var members = PropertyChangingAnalysis.Resolve(type, true, context.SemanticModel.Compilation, token, out _);
        return members == NotificationMembers.None ? null : new(HierarchyInfo.From(type), members);
    }

    private sealed record ObservablePropertyChangingCandidate(HierarchyInfo Hierarchy, NotificationMembers Members);
}
