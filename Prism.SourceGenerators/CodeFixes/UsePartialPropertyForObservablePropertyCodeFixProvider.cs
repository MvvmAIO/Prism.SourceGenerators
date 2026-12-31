using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.FindSymbols;
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Helpers;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

namespace Prism.SourceGenerators.CodeFixes;

/// <summary>
/// Converts a private field with <c>[ObservableProperty]</c> into a partial property (C# 13+).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UsePartialPropertyForObservablePropertyCodeFixProvider))]
[Shared]
public sealed class UsePartialPropertyForObservablePropertyCodeFixProvider : CodeFixProvider
{
    private const string DiagnosticId = "PSG6001";

    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(DiagnosticId);

    private const string Key = "ConvertToPartialProperty";

    public override FixAllProvider GetFixAllProvider() => new ConvertAll();

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            var plan = await PlanAsync(context.Document, diagnostic, context.CancellationToken).ConfigureAwait(false);
            if (plan == null) continue;

            context.RegisterCodeFix(CodeAction.Create(
                $"Convert '{plan.Variable.Identifier.Text}' to partial property '{plan.Name}'",
                ct => ApplyAsync(context.Document.Project.Solution, new[] { plan }, ct), Key), diagnostic);
        }
    }

    private sealed record Plan(DocumentId Document, VariableDeclaratorSyntax Variable, string Name,
        Accessibility Access, List<(DocumentId Document, IdentifierNameSyntax Read)> Reads);

    private static async Task<Plan?> PlanAsync(Document document, Diagnostic diagnostic, CancellationToken token)
    {
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false);
        var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false);
        var variable = root?.FindToken(diagnostic.Location.SourceSpan.Start).Parent as VariableDeclaratorSyntax;
        if (variable == null || model?.GetDeclaredSymbol(variable, token) is not IFieldSymbol field ||
            !UsePartialPropertyForObservablePropertyAnalyzer.CanConvert(model.Compilation, variable, field, token) ||
            field.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "Prism.SourceGenerators.ObservablePropertyAttribute") is not { } attribute)
            return null;

        string name = NamingHelpers.GetPropertyNameFromField(field.Name);
        var reads = new List<(DocumentId, IdentifierNameSyntax)>();
        var solution = document.Project.Solution;

        // Inactive branches cannot be checked by the semantic model.
        foreach (var syntax in field.ContainingType.DeclaringSyntaxReferences)
        {
            if (syntax.GetSyntax(token).DescendantTrivia().Any(t => t.IsKind(SyntaxKind.DisabledTextTrivia)
                && t.ToString().Contains(field.Name))) return null;
        }

        var references = await SymbolFinder.FindReferencesAsync(field, solution, token).ConfigureAwait(false);
        foreach (var location in references.SelectMany(r => r.Locations))
        {
            var owner = solution.GetDocument(location.Document.Id);
            if (owner == null) continue; // Generated parts are rebuilt from the updated declaration.
            var tree = await owner.GetSyntaxRootAsync(token).ConfigureAwait(false);
            if (tree?.FindToken(location.Location.SourceSpan.Start).Parent is not IdentifierNameSyntax read ||
                location.IsImplicit || location.IsCandidateLocation || !SafeRead(read, field,
                    (await owner.GetSemanticModelAsync(token).ConfigureAwait(false))!, token)) return null;
            reads.Add((owner.Id, read));
        }

        return new Plan(document.Id, variable, name,
            ObservablePropertyGenerator.ReadPropertyAccessFromObservablePropertyAttribute(attribute), reads);
    }

    // Setter calls can execute user code. A field write, ref escape or nameof must never
    // silently become a property assignment, a different storage location or a new string.
    private static bool SafeRead(IdentifierNameSyntax read, IFieldSymbol field, SemanticModel model, CancellationToken token)
    {
        // A derived receiver may hide the generated property. Replacing a value-type
        // receiver with a property also makes mutating calls operate on a copy.
        ExpressionSyntax access = read;
        ExpressionSyntax? receiver = null;
        if (read.Parent is MemberAccessExpressionSyntax member && member.Name == read)
        {
            access = member;
            receiver = member.Expression;
        }
        else if (read.Parent is MemberBindingExpressionSyntax binding)
        {
            access = binding;
            receiver = binding.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault()?.Expression;
        }
        var receiverType = receiver == null ? model.GetEnclosingSymbol(read.SpanStart, token)?.ContainingType
            : model.GetTypeInfo(receiver, token).Type;
        if (!SymbolEqualityComparer.Default.Equals(receiverType?.OriginalDefinition, field.ContainingType.OriginalDefinition))
            return false;

        while (access.Parent is ParenthesizedExpressionSyntax parenthesized)
            access = parenthesized;
        if (!field.Type.IsReferenceType && access.Parent is MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or ConditionalAccessExpressionSyntax)
            return false;

        foreach (var parent in read.Ancestors())
        {
            if (parent is AssignmentExpressionSyntax assignment && assignment.Left.Span.Contains(read.Span) ||
                parent is RefExpressionSyntax or PostfixUnaryExpressionSyntax or PrefixUnaryExpressionSyntax ||
                parent is ArgumentSyntax arg && (arg.RefKindKeyword.RawKind != 0 ||
                    (arg.Parent is TupleExpressionSyntax && arg.NameColon == null)) ||
                parent is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } ||
                parent is AnonymousObjectMemberDeclaratorSyntax { NameEquals: null } ||
                parent is AttributeSyntax or NameColonSyntax or CrefSyntax)
                return false;
            if (parent is StatementSyntax) break;
        }
        return true;
    }

    private static async Task<Solution> ApplyAsync(Solution solution, IEnumerable<Plan> plans, CancellationToken token)
    {
        var conversions = plans.ToArray();
        var ids = conversions.Select(p => p.Document).Concat(conversions.SelectMany(p => p.Reads.Select(r => r.Document))).Distinct();
        foreach (var id in ids)
        {
            var document = solution.GetDocument(id)!;
            var root = (await document.GetSyntaxRootAsync(token).ConfigureAwait(false))!;
            var fields = conversions.Where(p => p.Document == id)
                .GroupBy(p => (FieldDeclarationSyntax)p.Variable.Parent!.Parent!).ToArray();
            var reads = conversions.SelectMany(p => p.Reads.Where(r => r.Document == id)
                .Select(r => (r.Read, p.Name))).ToDictionary(r => r.Read, r => r.Name);

            var tracked = root.TrackNodes(fields.Select(f => (SyntaxNode)f.Key).Concat(reads.Keys));
            foreach (var pair in reads)
            {
                token.ThrowIfCancellationRequested();
                var read = tracked.GetCurrentNode(pair.Key)!;
                ExpressionSyntax replacement = IdentifierName(pair.Value);
                if (read.Parent is not MemberAccessExpressionSyntax { Name: var member } || member != read)
                {
                    if (read.Parent is not MemberBindingExpressionSyntax)
                        replacement = MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression,
                            ThisExpression(), IdentifierName(pair.Value));
                }
                tracked = tracked.ReplaceNode(read, replacement.WithTriviaFrom(read));
            }
            foreach (var group in fields)
            {
                var field = tracked.GetCurrentNode(group.Key)!;
                var edits = group.ToDictionary(p => p.Variable.Identifier.ValueText);
                tracked = tracked.ReplaceNode(field, Split(field, edits));
            }
            solution = solution.WithDocumentSyntaxRoot(id, tracked);
        }
        return solution;
    }

    private static IEnumerable<MemberDeclarationSyntax> Split(FieldDeclarationSyntax field, Dictionary<string, Plan> edits)
    {
        // Keep declaration order, including the order of sibling initializer side effects.
        var variables = field.Declaration.Variables;
        for (int i = 0; i < variables.Count; i++)
        {
            var variable = variables[i];
            MemberDeclarationSyntax member = field.WithDeclaration(field.Declaration.WithVariables(SingletonSeparatedList(variable)));
            if (edits.TryGetValue(variable.Identifier.ValueText, out var plan))
            {
                member = PropertyDeclaration(field.Declaration.Type, plan.Name)
                    .WithAttributeLists(field.AttributeLists)
                    .WithModifiers(plan.Access.ToSyntaxTokenList().Add(Token(SyntaxKind.PartialKeyword)))
                    .WithAccessorList(AccessorList(List(new[]
                    {
                        AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithSemicolonToken(Token(SyntaxKind.SemicolonToken)),
                        AccessorDeclaration(SyntaxKind.SetAccessorDeclaration).WithSemicolonToken(Token(SyntaxKind.SemicolonToken))
                    })))
                    .WithInitializer(variable.Initializer)
                    .WithSemicolonToken(variable.Initializer == null ? default : Token(SyntaxKind.SemicolonToken));
            }
            yield return member.WithLeadingTrivia(i == 0 ? field.GetLeadingTrivia() : default(SyntaxTriviaList))
                .WithTrailingTrivia(i == variables.Count - 1 ? field.GetTrailingTrivia() : TriviaList(ElasticCarriageReturnLineFeed))
                .WithAdditionalAnnotations(Formatter.Annotation);
        }
    }

    // BatchFixer cannot merge two replacements for different variables in the same declaration.
    private sealed class ConvertAll : FixAllProvider
    {
        public override async Task<CodeAction?> GetFixAsync(FixAllContext context)
        {
            if (context.CodeActionEquivalenceKey != Key) return null;
            var documents = context.Scope switch
            {
                FixAllScope.Document => new[] { context.Document! }.AsEnumerable(),
                FixAllScope.Project => context.Project.Documents,
                FixAllScope.Solution => context.Solution.Projects.Where(p => p.Language == LanguageNames.CSharp).SelectMany(p => p.Documents),
                _ => Enumerable.Empty<Document>()
            };
            var plans = new List<Plan>();
            foreach (var document in documents)
            {
                foreach (var diagnostic in await context.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false))
                {
                    if (diagnostic.Id != DiagnosticId) continue;
                    var plan = await PlanAsync(document, diagnostic, context.CancellationToken).ConfigureAwait(false);
                    if (plan != null) plans.Add(plan);
                }
            }
            return plans.Count == 0 ? null : CodeAction.Create("Convert fields to partial properties",
                ct => ApplyAsync(context.Solution, plans, ct), Key);
        }
    }
}
