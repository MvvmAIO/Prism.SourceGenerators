using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;
using static Prism.SourceGenerators.Tests.GeneratorTestHarness;

namespace Prism.SourceGenerators.Tests;

public sealed class PipelineRegressionTests
{
    private static GeneratorDriver Driver(SyntaxTree tree, params IIncrementalGenerator[] generators) =>
        CSharpGeneratorDriver.Create(generators.Select(g => g.AsSourceGenerator()),
            parseOptions: (CSharpParseOptions)tree.Options,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true));

    private const string View = "[RegisterForNavigation<Model>] public class Screen {} public class Model {}";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Trivia_stops_before_global_registration_work(bool sameFile)
    {
        var token = TestContext.Current.CancellationToken;
        var (compilation, tree) = CreateHarnessCompilation(View);
        var other = CSharpSyntaxTree.ParseText("class Other {}", (CSharpParseOptions)tree.Options,
            "Other.cs", cancellationToken: token);
        compilation = compilation.AddSyntaxTrees(other);
        var first = Driver(tree, new ContainerRegistryRegistrationGenerator()).RunGenerators(compilation, token);
        var edit = sameFile ? tree : other;
        var after = edit.WithChangedText(SourceText.From("// moved\n" + edit.GetText(token)));
        var second = first.RunGenerators(compilation.ReplaceSyntaxTree(edit, after), token);
        var result = Assert.Single(second.GetRunResult().Results);
        Assert.Empty(result.Diagnostics);
        Assert.Single(result.GeneratedSources);
        var calls = result.TrackedSteps["Prism.Registration.Call"].SelectMany(s => s.Outputs).ToArray();
        Assert.NotEmpty(calls);
        Assert.All(calls, o => Assert.True(o.Reason is IncrementalStepRunReason.Unchanged or IncrementalStepRunReason.Cached));
        foreach (string step in new[] { "Ordered", "DuplicateKeys", "Emit" })
        {
            var output = Assert.Single(result.TrackedSteps["Prism.Registration." + step].SelectMany(s => s.Outputs));
            Assert.Equal(IncrementalStepRunReason.Cached, output.Reason);
        }
        var emissions = result.TrackedOutputSteps.Values.SelectMany(s => s).SelectMany(s => s.Outputs).ToArray();
        Assert.NotEmpty(emissions);
        Assert.All(emissions, output => Assert.Equal(IncrementalStepRunReason.Cached, output.Reason));
    }

    [Fact]
    public void Key_changes_update_source_and_moving_duplicates_only_refreshes_diagnostics()
    {
        var token = TestContext.Current.CancellationToken;
        var (compilation, tree) = CreateHarnessCompilation(View);
        string source = tree.GetText(token).ToString();
        var driver = Driver(tree, new ContainerRegistryRegistrationGenerator()).RunGenerators(compilation, token);
        GeneratorRunResult Edit(string text)
        {
            var next = tree.WithChangedText(SourceText.From(text));
            compilation = compilation.ReplaceSyntaxTree(tree, next);
            tree = next;
            driver = driver.RunGenerators(compilation, token);
            return Assert.Single(driver.GetRunResult().Results);
        }

        const string extra = " [RegisterForNavigation<Model>(Name=\"Screen\")] public class Second {}";
        var duplicates = Edit(source + extra);
        Assert.Equal(2, duplicates.Diagnostics.Length);
        var moved = Edit("\n" + source + extra);
        Assert.Equal(duplicates.Diagnostics.Select(d => d.Location.SourceSpan.Start + 1),
            moved.Diagnostics.Select(d => d.Location.SourceSpan.Start));
        Assert.All(moved.Diagnostics, d =>
        {
            Assert.Equal("PSG4004", d.Id);
            Assert.Same(tree, d.Location.SourceTree);
        });
        Assert.Equal(IncrementalStepRunReason.Cached,
            Assert.Single(moved.TrackedSteps["Prism.Registration.Emit"].SelectMany(s => s.Outputs)).Reason);
        var renamed = Edit(source + extra.Replace("Screen", "Details"));
        Assert.Empty(renamed.Diagnostics);
        Assert.Contains("Details", Assert.Single(renamed.GeneratedSources).SourceText.ToString());
        Assert.Empty(Edit("public class Model {}").GeneratedSources);
    }

    [Theory]
    [InlineData("dynamic? _item;", LanguageVersion.CSharp13)]
    [InlineData("public partial dynamic? Item { get; set; }", LanguageVersion.CSharp13)]
    [InlineData("public partial dynamic? Item { get; set; }", LanguageVersion.Preview)]
    public void Dynamic_preserves_storage_and_callback_semantics(string declaration, LanguageVersion version)
    {
        var token = TestContext.Current.CancellationToken;
        var (compilation, tree) = CreateHarnessCompilation($$"""
            [BindableBase] public partial class Example
            {
                [ObservableProperty] {{declaration}}
                private int changes;
                partial void OnItemChanged(dynamic? oldValue, dynamic? newValue) => changes++;
                public int Probe()
                {
                    Item = "x";
                    Item = "x";
                    if (!object.Equals((object?)Item, "x")) return -1;
                    Item = null;
                    return changes;
                }
            }
            """, version);
        Driver(tree, new BindableBaseGenerator(), new ObservablePropertyGenerator(), new PropertyChangingGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var result, out var diagnostics, token);
        Assert.Empty(diagnostics);
        using var stream = new MemoryStream();
        var emit = result.Emit(stream, cancellationToken: token);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
        var type = Assembly.Load(stream.ToArray()).GetType("Example")!;
        Assert.Equal(2, type.GetMethod("Probe")!.Invoke(Activator.CreateInstance(type), null));
    }

    [Theory]
    [InlineData("int _setProperty;", "PSG5005")]
    [InlineData("int _raisePropertyChanged;", "PSG5005")]
    [InlineData("int _propertyChanged;", "PSG5005")]
    [InlineData("int _i; public int OnIChanged => 1;", "PSG5005")]
    [InlineData("int _i; [ObservableProperty] int _onIChanging;", "PSG5005")]
    [InlineData("int _i; [DelegateCommand(CommandName=\"OnIChanged\")] void Go() {}", "PSG1003")]
    [InlineData("int _i; [DelegateCommand(CommandName=\"PropertyChanging\")] void Go() {}", "PSG1003")]
    public void Notification_names_are_reserved(string members, string id)
    {
        var result = Run("[BindableBase] partial class Example { [ObservableProperty] " + members + " }");
        var problem = Assert.Single(result.Diagnostics);
        Assert.Equal(id, problem.Id);
        Assert.True(problem.Location.IsInSource);
    }

    [Theory]
    [InlineData("class Base {} [BindableValidator] partial class Example : Base { [ObservableProperty] bool _hasErrors; }", "PSG5005")]
    [InlineData("class Base {} [BindableValidator] partial class Example : Base { [ObservableProperty] int _validateAllProperties; }", "PSG5005")]
    [InlineData("class Base {} [BindableValidator] partial class Example : Base { [DelegateCommand(CommandName = \"ValidateAllProperties\")] void Run() {} }", "PSG1003")]
    [InlineData("class Base {} [BindableValidator] partial class Example : Base { [DelegateCommand(CommandName = \"ErrorsChanged\")] void Run() {} }", "PSG1003")]
    [InlineData("class Base {} [BindableValidator] partial class Example : Base { [DelegateCommand(CommandName = \"ClearErrors\")] void Run() {} }", "PSG1003")]
    [InlineData("[BindableValidator] partial class Example { [ObservableProperty] bool _hasErrors; }", "PSG5005")]
    public void Validator_member_names_are_reserved(string source, string id)
    {
        var result = Run(source);
        var problem = Assert.Single(result.Diagnostics);
        Assert.Equal(id, problem.Id);
        Assert.True(problem.Location.IsInSource);
    }

    [Fact]
    public void Validator_partial_property_name_is_reserved()
    {
        var result = Run(
            "class Base {} [BindableValidator] partial class Example : Base { [ObservableProperty] public partial bool HasErrors { get; set; } }",
            expectedCompilerErrors: ["CS9248", "CS0102", "CS0229", "CS0229"]);
        var problem = Assert.Single(result.Diagnostics, d => d.Id.StartsWith("PSG", StringComparison.Ordinal));
        Assert.Equal("PSG5005", problem.Id);
        Assert.True(problem.Location.IsInSource);
    }

    [Fact]
    public void Validator_member_names_are_legal_without_bindable_validator()
    {
        var result = Run("""
            partial class Independent { [DelegateCommand(CommandName = "HasErrors")] void Run() {} }
            [BindableBase] partial class Plain { [ObservableProperty] bool _hasErrors; }
            """);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Hook_overloads_and_unrelated_names_are_legal()
    {
        var result = Run("""
            [BindableBase] partial class Example
            {
                [ObservableProperty] int _i;
                void OnIChanged() { }
                partial void OnIChanging(int value) { }
            }
            partial class Independent { [DelegateCommand(CommandName="PropertyChanged")] void Go() {} }
            """);
        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData("BindableBase")]
    [InlineData("BindableValidator")]
    [InlineData("NavigationAware")]
    [InlineData("DialogAware")]
    public void Duplicate_attributes_keep_compiler_error_and_sibling_outputs(string attribute)
    {
        var token = TestContext.Current.CancellationToken;
        string repeated = $"[{attribute}] partial class Broken {{ }}";
        var (compilation, tree) = CreateHarnessCompilation(repeated + $" [{attribute}] partial class Sibling {{ }}");
        compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("using Prism.SourceGenerators; " + repeated,
            (CSharpParseOptions)tree.Options, "Other.cs", cancellationToken: token));
        var driver = Driver(tree, new BindableBaseGenerator(), new PropertyChangingGenerator(),
            new BindableValidatorGenerator(), new NavigationAwareGenerator(), new DialogAwareGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics, token);
        Assert.Contains(updated.GetDiagnostics(token), d => d.Id == "CS0579");
        Assert.DoesNotContain(diagnostics, d => d.Id == "CS8785");
        var results = driver.GetRunResult().Results;
        Assert.All(results, r => Assert.Null(r.Exception));
        Assert.Equal(attribute == "BindableBase" ? 2 : 1,
            results.SelectMany(r => r.GeneratedSources).Count(s => s.HintName.Contains("Sibling")));
    }
}
