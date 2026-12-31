// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Immutable;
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
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Extensions;

namespace Prism.SourceGenerators.CodeFixes;

/// <summary>
/// Provides a code fix for PSG0001–PSG0005 and PSG0007–PSG0009. insert the <c>partial</c> modifier on the offending type
/// or property declaration.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(MakePartialCodeFixProvider))]
[Shared]
public sealed class MakePartialCodeFixProvider : CodeFixProvider
{
    private const string PSG0001 = "PSG0001";
    private const string PSG0002 = "PSG0002";
    private const string PSG0003 = "PSG0003";
    private const string PSG0004 = "PSG0004";
    private const string PSG0005 = "PSG0005";
    private const string PSG0007 = "PSG0007";
    private const string PSG0008 = "PSG0008";

    public override ImmutableArray<string> FixableDiagnosticIds { get; } =
        ImmutableArray.Create(PSG0001, PSG0002, PSG0003, PSG0004, PSG0005, PSG0007, PSG0008, "PSG0009");

    private const string TypeKey = "AddPartial:Type";

    public override FixAllProvider GetFixAllProvider() => PartialFixAll.Instance;

    private sealed class PartialFixAll : FixAllProvider
    {
        internal static readonly PartialFixAll Instance = new();

        public override Task<CodeAction?> GetFixAsync(FixAllContext context)
        {
            if (context.CodeActionEquivalenceKey != TypeKey)
                return WellKnownFixAllProviders.BatchFixer.GetFixAsync(context);

            return Task.FromResult<CodeAction?>(CodeAction.Create("Add 'partial' to types",
                token => ApplyAsync(context.WithCancellationToken(token)), TypeKey));
        }

        private static async Task<Solution> ApplyAsync(FixAllContext context)
        {
            var solution = context.Solution;
            if (context.Scope == FixAllScope.Document && context.Document is { } document)
            {
                var diagnostics = await context.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false);
                return await FixTypesAsync(solution, document, diagnostics, context.CancellationToken).ConfigureAwait(false);
            }

            // Group against the original snapshot. A tree from another project
            // must never be passed to ReplaceSyntaxTree in this project.
            foreach (var project in context.Solution.Projects)
            {
                if (project.Language != LanguageNames.CSharp ||
                    (context.Scope != FixAllScope.Solution && project.Id != context.Project.Id))
                    continue;

                var diagnostics = await context.GetAllDiagnosticsAsync(project).ConfigureAwait(false);
                foreach (var group in diagnostics.GroupBy(d => d.Location.SourceTree))
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (group.Key is { } tree && project.GetDocument(tree) is { } target)
                        solution = await FixTypesAsync(solution, target, group, context.CancellationToken).ConfigureAwait(false);
                }
            }
            return solution;
        }

        private static async Task<Solution> FixTypesAsync(Solution solution, Document document,
            System.Collections.Generic.IEnumerable<Diagnostic> diagnostics, CancellationToken token)
        {
            var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false);
            if (root is null)
                return solution;

            // Resolve every target on one snapshot before rewriting shared ancestors.
            var types = new System.Collections.Generic.HashSet<TypeDeclarationSyntax>();
            foreach (var diagnostic in diagnostics)
            {
                token.ThrowIfCancellationRequested();
                if (diagnostic.Id is not (PSG0001 or PSG0002 or PSG0004 or PSG0005 or PSG0007 or PSG0008 or "PSG0009")
                    || diagnostic.Location.SourceTree != root.SyntaxTree)
                    continue;
                var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
                types.UnionWith(node.AncestorsAndSelf().OfType<TypeDeclarationSyntax>());
            }
            return types.Count == 0 ? solution : solution.WithDocumentSyntaxRoot(document.Id, RewriteTypes(root, types));
        }
    }

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return;
        }

        foreach (Diagnostic diagnostic in context.Diagnostics)
        {
            SyntaxNode? node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
            if (node is null)
            {
                continue;
            }

            switch (diagnostic.Id)
            {
                case PSG0001:
                case PSG0002:
                case PSG0004:
                case PSG0005:
                case PSG0007:
                case "PSG0009":
                case PSG0008:
                {
                    TypeDeclarationSyntax? type = FindEnclosingTypeDeclaration(node);
                    if (type is null || HasPartialModifier(type.Modifiers))
                    {
                        continue;
                    }

                    context.RegisterCodeFix(
                        CodeAction.Create(
                            title: $"Add 'partial' modifier to '{type.Identifier.Text}'",
                            createChangedDocument: ct => AddPartialToTypeAsync(context.Document, type, ct),
                            equivalenceKey: TypeKey),
                        diagnostic);
                    break;
                }

                case PSG0003:
                {
                    PropertyDeclarationSyntax? property = FindEnclosingPropertyDeclaration(node);
                    if (property is null || HasPartialModifier(property.Modifiers) ||
                        property.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword) ||
                            m.IsKind(SyntaxKind.AbstractKeyword) || m.IsKind(SyntaxKind.ExternKeyword)) ||
                        property.ExplicitInterfaceSpecifier != null ||
                        property.AccessorList is not { } accessors || accessors.Accessors.Count != 2 ||
                        !accessors.Accessors.Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)) ||
                        accessors.Accessors.Any(a => a.Body != null || a.ExpressionBody != null) ||
                        (await context.Document.Project.GetCompilationAsync(context.CancellationToken).ConfigureAwait(false)) is not { } compilation ||
                        !UsePartialPropertyForObservablePropertyAnalyzer.SupportsPartialPropertyObservableProperty(compilation) ||
                        (property.Initializer != null && !compilation.SupportsFieldKeyword()))
                    {
                        continue;
                    }

                    context.RegisterCodeFix(
                        CodeAction.Create(
                            title: $"Add 'partial' modifier to property '{property.Identifier.Text}'",
                            createChangedDocument: ct => AddPartialToPropertyAsync(context.Document, property, ct),
                            equivalenceKey: $"AddPartial:Property:{diagnostic.Id}"),
                        diagnostic);
                    break;
                }
            }
        }
    }

    private static TypeDeclarationSyntax? FindEnclosingTypeDeclaration(SyntaxNode start)
    {
        for (SyntaxNode? current = start; current is not null; current = current.Parent)
        {
            if (current is TypeDeclarationSyntax type)
            {
                return type;
            }
        }
        return null;
    }

    private static PropertyDeclarationSyntax? FindEnclosingPropertyDeclaration(SyntaxNode start)
    {
        for (SyntaxNode? current = start; current is not null; current = current.Parent)
        {
            if (current is PropertyDeclarationSyntax property)
            {
                return property;
            }
        }
        return null;
    }

    private static bool HasPartialModifier(SyntaxTokenList modifiers) =>
        modifiers.Any(static m => m.IsKind(SyntaxKind.PartialKeyword));

    private static async Task<Document> AddPartialToTypeAsync(
        Document document,
        TypeDeclarationSyntax type,
        CancellationToken cancellationToken)
    {
        SyntaxNode? root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return document;
        }

        return document.WithSyntaxRoot(RewriteTypes(root, type.AncestorsAndSelf().OfType<TypeDeclarationSyntax>()));
    }

    private static SyntaxNode RewriteTypes(SyntaxNode root,
        System.Collections.Generic.IEnumerable<TypeDeclarationSyntax> types)
    {
        var missing = types.Where(t => !HasPartialModifier(t.Modifiers));
        return root.ReplaceNodes(missing, static (_, current) =>
        {
            var modifiers = InsertPartialModifier(current.Modifiers, current.Keyword);
            if (current.Modifiers.Count == 0)
                current = current.WithKeyword(current.Keyword.WithLeadingTrivia(default(SyntaxTriviaList)));
            return current.WithModifiers(modifiers).WithAdditionalAnnotations(Formatter.Annotation);
        });
    }

    private static async Task<Document> AddPartialToPropertyAsync(
        Document document,
        PropertyDeclarationSyntax property,
        CancellationToken cancellationToken)
    {
        SyntaxNode? root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
        if (root is null)
        {
            return document;
        }

        // For a property like 'public string Name { get; set; }', insert 'partial' immediately before the type.
        SyntaxToken partialToken = SyntaxFactory.Token(SyntaxKind.PartialKeyword)
            .WithTrailingTrivia(SyntaxFactory.Space);

        PropertyDeclarationSyntax updated;
        if (property.Modifiers.Count == 0)
        {
            // No modifiers (rare): attach the leading trivia of the type to the new modifier list.
            TypeSyntax originalType = property.Type;
            partialToken = partialToken.WithLeadingTrivia(originalType.GetLeadingTrivia());
            TypeSyntax newType = originalType.WithLeadingTrivia();
            updated = property
                .WithModifiers(SyntaxFactory.TokenList(partialToken))
                .WithType(newType);
        }
        else
        {
            updated = property.WithModifiers(property.Modifiers.Add(partialToken.WithLeadingTrivia()));
        }

        SyntaxNode newRoot = root.ReplaceNode(property, updated.WithAdditionalAnnotations(Formatter.Annotation));
        return document.WithSyntaxRoot(newRoot);
    }

    private static SyntaxTokenList InsertPartialModifier(SyntaxTokenList existing, SyntaxToken keyword)
    {
        SyntaxToken partialToken = SyntaxFactory.Token(SyntaxKind.PartialKeyword)
            .WithTrailingTrivia(SyntaxFactory.Space);

        if (existing.Count == 0)
        {
            // No modifiers (e.g. `class Foo` without 'public'/'internal'): attach leading trivia of the
            // type keyword onto the new partial token.
            return SyntaxFactory.TokenList(partialToken.WithLeadingTrivia(keyword.LeadingTrivia));
        }

        // Standard: insert just before the type keyword (i.e. at the end of the modifier list).
        return existing.Add(partialToken.WithLeadingTrivia());
    }
}
