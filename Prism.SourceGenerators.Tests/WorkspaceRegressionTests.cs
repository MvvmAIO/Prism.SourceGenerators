using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Prism.SourceGenerators.CodeFixes;
using Prism.SourceGenerators.Diagnostics;
using Xunit;

namespace Prism.SourceGenerators.Tests;

public sealed class WorkspaceRegressionTests
{
    private const string Id = "PSG6001";
    private static Document Create(AdhocWorkspace ws, string text, LanguageVersion version)
    {
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetDirectoryName(p) == Path.GetDirectoryName(typeof(object).Assembly.Location))
            .Append(typeof(ObservablePropertyAttribute).Assembly.Location)
            .Select(p => MetadataReference.CreateFromFile(p));
        var project = ws.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), "Test",
            "Fix" + Guid.NewGuid().ToString("N"), LanguageNames.CSharp,
            parseOptions: new CSharpParseOptions(version),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary), metadataReferences: refs));
        return ws.AddDocument(project.Id, "Test.cs", SourceText.From("using Prism.SourceGenerators;\n" + text));
    }

    private static async Task<ImmutableArray<Diagnostic>> Diagnostics(Document document)
    {
        var compilation = (await document.Project.GetCompilationAsync())!;
        var diagnostics = await compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(
            new PrismAttributeUsageAnalyzer(), new UsePartialPropertyForObservablePropertyAnalyzer())).GetAnalyzerDiagnosticsAsync();
        return diagnostics.OrderBy(d => d.Location.SourceSpan.Start).ToImmutableArray();
    }

    private static async Task<ImmutableArray<CodeAction>> Actions(Document doc, Diagnostic d, CodeFixProvider provider)
    {
        var actions = ImmutableArray.CreateBuilder<CodeAction>();
        await provider.RegisterCodeFixesAsync(new CodeFixContext(doc, d, (a, _) => actions.Add(a), CancellationToken.None));
        return actions.ToImmutable();
    }

    private static async Task<Document> Apply(Document doc, CodeAction action)
    {
        var ops = await action.GetOperationsAsync(CancellationToken.None);
        var changed = Assert.Single(ops.OfType<ApplyChangesOperation>()).ChangedSolution.GetDocument(doc.Id)!;
        return changed.WithText(SourceText.From((await changed.GetTextAsync()).ToString()));
    }

    private static async Task<Assembly> Compile(Document doc)
    {
        var options = (CSharpParseOptions)doc.Project.ParseOptions!;
        var project = (await doc.Project.GetCompilationAsync())!;
        var compilation = project.RemoveAllSyntaxTrees().AddSyntaxTrees(project.SyntaxTrees.Select(
            tree => CSharpSyntaxTree.ParseText(tree.GetText().ToString(), options)));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { new ObservablePropertyGenerator().AsSourceGenerator(), new BindableBaseGenerator().AsSourceGenerator(),
                new PropertyChangingGenerator().AsSourceGenerator() }, parseOptions: options);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics);
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error || d.Id == "CS8785"));
        using var stream = new MemoryStream();
        var emit = updated.Emit(stream);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        return Assembly.Load(stream.ToArray());
    }

    [Theory]
    [InlineData(LanguageVersion.CSharp13, false)]
    [InlineData(LanguageVersion.Preview, true)]
#if TEST_ROSLYN_5000
    [InlineData(LanguageVersion.CSharp14, true)]
#endif
    public async Task Preserves_siblings_access_and_binding(LanguageVersion version, bool initialize)
    {
        using var ws = new AdhocWorkspace();
        var doc = Create(ws, $$"""
            public class Parent { protected int m_age = 7; }
            [BindableBase] public partial class Vm : Parent
            {
                // storage
                [ObservableProperty(PropertyAccess.Private)] private int m_age{{(initialize ? " = 2" : "")}}, _count = 3;
                public int Read() => m_age * 10 + _count;
            }
            """, version);
        var action = Assert.Single(await Actions(doc, (await Diagnostics(doc))[0], new UsePartialPropertyForObservablePropertyCodeFixProvider()));
        var fixedDoc = await Apply(doc, action);
        var text = (await fixedDoc.GetTextAsync(TestContext.Current.CancellationToken)).ToString();
        Assert.Contains("private partial int Age", text);
        Assert.Contains("_count = 3", text);
        Assert.Contains("// storage", text);
        var vm = (await Compile(fixedDoc)).GetType("Vm")!;
        var instance = Activator.CreateInstance(vm);
        Assert.Null(vm.GetProperty("Age"));
        Assert.Equal(initialize ? 23 : 3, vm.GetMethod("Read")!.Invoke(instance, null));
    }

    [Theory]
    [InlineData("private int _vm;")]
    [InlineData("private int _age, m_age;")]
    [InlineData("private static int _a;")]
    [InlineData("private readonly int _a;")]
    [InlineData("private int _a = 1;")]
    [InlineData("private int _a; void Write() => _a++;")]
    [InlineData("private int _a; ref int Read() => ref _a;")]
    public async Task Unsafe_or_unavailable_conversion_is_not_offered(string member)
    {
        using var ws = new AdhocWorkspace();
        var doc = Create(ws, "[BindableBase] partial class Vm { [ObservableProperty] " + member + " }", LanguageVersion.CSharp13);
        foreach (var d in await Diagnostics(doc))
            Assert.Empty(await Actions(doc, d, new UsePartialPropertyForObservablePropertyCodeFixProvider()));
    }

    [Theory]
    [InlineData("private int _age; int Read() => (_age, 1)._age;")]
    [InlineData("private MutableCounter _counter; void Bump() => _counter.Increment(); public struct MutableCounter { public void Increment() { } }")]
    [InlineData("private int _age; int Read(Child d) => d._age; class Child : Vm { public int Age => 7; }")]
    [InlineData("private int _age; int Read(Child d) => d?._age ?? 0; class Child : Vm { public int Age => 7; }")]
    public async Task Conversion_refuses_storage_and_inferred_name_changes(string member)
    {
        using var ws = new AdhocWorkspace();
        var doc = Create(ws, "[BindableBase] partial class Vm { [ObservableProperty] " + member + " }", LanguageVersion.CSharp13);
        var diagnostic = Assert.Single(await Diagnostics(doc));
        Assert.Equal(Id, diagnostic.Id);
        Assert.Empty(await Actions(doc, diagnostic, new UsePartialPropertyForObservablePropertyCodeFixProvider()));
    }

    [Theory]
    [InlineData(LanguageVersion.CSharp12, "public int Age { get; set; }")]
    [InlineData(LanguageVersion.CSharp13, "public int Age { get; set; } = 3;")]
    [InlineData(LanguageVersion.CSharp13, "public int Age { get => 3; set { } }")]
    public async Task Make_partial_does_not_offer_unimplementable_properties(LanguageVersion version, string member)
    {
        using var ws = new AdhocWorkspace();
        var doc = Create(ws, "[BindableBase] partial class Vm { [ObservableProperty] " + member + " }", version);
        var diagnostic = Assert.Single(await Diagnostics(doc));
        Assert.Equal("PSG0003", diagnostic.Id);
        Assert.Empty(await Actions(doc, diagnostic, new MakePartialCodeFixProvider()));
    }

    [Fact]
    public async Task Fix_all_preserves_multi_variable_reads_in_another_document()
    {
        using var ws = new AdhocWorkspace();
        var doc = Create(ws, "[BindableBase] public partial class Vm { [ObservableProperty] private int _age, m_count; }", LanguageVersion.CSharp13);
        var other = ws.AddDocument(doc.Project.Id, "Other.cs", SourceText.From(
            "partial class Vm { public int Read(Vm other) => _age + other.m_count; }"));
        doc = other.Project.GetDocument(doc.Id)!;
        var provider = new UsePartialPropertyForObservablePropertyCodeFixProvider();
        var diagnostics = await Diagnostics(doc);
        Assert.Equal(2, diagnostics.Length);
        var action = Assert.Single(await Actions(doc, diagnostics[0], provider));
        var context = new FixAllContext(doc, provider, FixAllScope.Document, action.EquivalenceKey, [Id],
            new TestDiagnostics(diagnostics), CancellationToken.None);
        var batch = await provider.GetFixAllProvider()!.GetFixAsync(context);
        var fixedDoc = await Apply(doc, Assert.IsAssignableFrom<CodeAction>(batch));
        var vm = (await Compile(fixedDoc)).GetType("Vm")!;
        object a = Activator.CreateInstance(vm)!;
        object b = Activator.CreateInstance(vm)!;
        vm.GetProperty("Age")!.SetValue(a, 3);
        vm.GetProperty("Count")!.SetValue(b, 4);
        Assert.Equal(7, vm.GetMethod("Read")!.Invoke(a, new[] { b }));
    }

    [Fact]
    public async Task Nested_partial_keeps_directives_balanced()
    {
        using var ws = new AdhocWorkspace();
        var doc = Create(ws, """
            #if true
            // outer
            class Outer { [BindableBase] partial class Inner { [ObservableProperty] private int _x; } [BindableBase] partial class Second { } }
            #endif
            """, LanguageVersion.Preview);
        var diagnostic = Assert.Single(await Diagnostics(doc));
        var fixedDoc = await Apply(doc, Assert.Single(await Actions(doc, diagnostic, new MakePartialCodeFixProvider())));
        var result = (await fixedDoc.GetTextAsync(TestContext.Current.CancellationToken)).ToString();
        Assert.Contains("partial class Outer", result);
        Assert.Equal(2, result.Split("#if").Length);
        Assert.Equal(2, result.Split("// outer").Length);
        await Compile(fixedDoc);
    }

    [Theory]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    public async Task Batch_converts_all_eligible_fields(FixAllScope scope)
    {
        using var ws = new AdhocWorkspace();
        var doc = Create(ws, """
            [BindableBase] partial class Vm
            {
                [ObservableProperty] private int _a;
                [ObservableProperty] private int count;
            }
            """, LanguageVersion.CSharp13);
        var provider = new UsePartialPropertyForObservablePropertyCodeFixProvider();
        var diagnostics = await Diagnostics(doc);
        Assert.Equal(2, diagnostics.Length);
        var action = Assert.Single(await Actions(doc, diagnostics[0], provider));
        var context = new FixAllContext(doc, provider, scope, action.EquivalenceKey, [Id],
            new TestDiagnostics(diagnostics), CancellationToken.None);
        var batch = await provider.GetFixAllProvider()!.GetFixAsync(context);
        var fixedDoc = await Apply(doc, Assert.IsAssignableFrom<CodeAction>(batch));
        Assert.Empty(await Diagnostics(fixedDoc));
        var vm = (await Compile(fixedDoc)).GetType("Vm")!;
        Assert.NotNull(vm.GetProperty("A"));
        Assert.NotNull(vm.GetProperty("Count"));
    }

    [Fact]
    public async Task Solution_fix_all_changes_the_correct_documents_in_both_projects()
    {
        using var ws = new AdhocWorkspace();
        var first = Create(ws, "[BindableBase] partial class Vm { [ObservableProperty] private int _age; }", LanguageVersion.CSharp13);
        var second = Create(ws, "[BindableBase] partial class Vm { [ObservableProperty] private int count; }", LanguageVersion.CSharp13);
        first = second.Project.Solution.GetDocument(first.Id)!;
        var diagnostics = (await Diagnostics(first)).AddRange(await Diagnostics(second));
        Assert.Equal(2, diagnostics.Length);
        var provider = new UsePartialPropertyForObservablePropertyCodeFixProvider();
        var action = Assert.Single(await Actions(first, diagnostics[0], provider));
        var context = new FixAllContext(first, provider, FixAllScope.Solution, action.EquivalenceKey, [Id],
            new TestDiagnostics(diagnostics), CancellationToken.None);
        var batch = await provider.GetFixAllProvider()!.GetFixAsync(context);
        var changedFirst = await Apply(first, Assert.IsAssignableFrom<CodeAction>(batch));
        var changedSecond = changedFirst.Project.Solution.GetDocument(second.Id)!;
        Assert.Empty(await Diagnostics(changedFirst));
        Assert.Empty(await Diagnostics(changedSecond));
        Assert.NotNull((await Compile(changedFirst)).GetType("Vm")!.GetProperty("Age"));
        Assert.NotNull((await Compile(changedSecond)).GetType("Vm")!.GetProperty("Count"));
    }

    [Theory]
    [InlineData(FixAllScope.Document)]
    [InlineData(FixAllScope.Project)]
    [InlineData(FixAllScope.Solution)]
    public async Task Make_partial_merges_overlapping_ancestors(FixAllScope scope)
    {
        using var ws = new AdhocWorkspace();
        var first = Create(ws, """
            // preserve this comment
            class Outer
            {
            #region Models
                [BindableBase] class Left { }
                [BindableBase] class Right { }
            #endregion
            }
            """, LanguageVersion.CSharp13);
        var peer = ws.AddDocument(first.Project.Id, "Peer.cs",
            SourceText.From("using Prism.SourceGenerators; [BindableBase] class Peer { }"));
        var other = Create(ws, "[BindableBase] class Other { }", LanguageVersion.CSharp13);
        first = ws.CurrentSolution.GetDocument(first.Id)!;
        var all = (await Diagnostics(first)).AddRange(await Diagnostics(other));
        var tree = await first.GetSyntaxTreeAsync(TestContext.Current.CancellationToken);
        var provider = new MakePartialCodeFixProvider();
        var target = all.First(d => d.Id == "PSG0004" && d.Location.SourceTree == tree);
        var action = Assert.Single(await Actions(first, target, provider));
        var context = new FixAllContext(first, provider, scope, action.EquivalenceKey, [target.Id],
            new TestDiagnostics(all), TestContext.Current.CancellationToken);
        var batch = await provider.GetFixAllProvider().GetFixAsync(context);
        var changed = await Apply(first, Assert.IsAssignableFrom<CodeAction>(batch));
        var text = (await changed.GetTextAsync(TestContext.Current.CancellationToken)).ToString();
        Assert.Contains("// preserve this comment", text);
        Assert.Contains("#region Models", text);
        Assert.Contains("#endregion", text);
        foreach (var name in new[] { "Outer", "Left", "Right" })
            Assert.Contains("partial class " + name, text);
        Assert.DoesNotContain("partial partial", text);
        var solution = changed.Project.Solution;
        Assert.Equal(scope != FixAllScope.Document,
            (await solution.GetDocument(peer.Id)!.GetTextAsync(TestContext.Current.CancellationToken)).ToString().Contains("partial class Peer"));
        Assert.Equal(scope == FixAllScope.Solution,
            (await solution.GetDocument(other.Id)!.GetTextAsync(TestContext.Current.CancellationToken)).ToString().Contains("partial class Other"));
    }

    private sealed class TestDiagnostics(ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken token)
        {
            var tree = await document.GetSyntaxTreeAsync(token);
            return diagnostics.Where(d => d.Location.SourceTree == tree);
        }
        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken token) =>
            Task.FromResult(Enumerable.Empty<Diagnostic>());
        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken token)
        {
            // Roslyn queries one project at a time, including for solution scope.
            var compilation = await project.GetCompilationAsync(token);
            return diagnostics.Where(d => d.Location.SourceTree is { } tree && compilation!.ContainsSyntaxTree(tree));
        }
    }
}
