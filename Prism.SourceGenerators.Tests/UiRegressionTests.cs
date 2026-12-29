using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Prism.SourceGenerators.Tests;

public sealed class UiRegressionTests
{
    [Fact]
    public void Navigation_and_dialog_parameters_distinguish_missing_and_explicit_empty_keys()
    {
        var output = GeneratorTestHarness.Run("""
            [NavigationAware, DialogAware] public partial class Model : Prism.Mvvm.BindableBase
            {
                [ObservableProperty, FromNavigationParameter(Key = " "), FromDialogParameter("valid", Key = "\t")]
                private int _id;
            }
            """);
        Assert.Equal(new[] { "PSG7008", "PSG7105" }, output.Diagnostics.Select(d => d.Id).Order());
        Assert.All(output.Diagnostics, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.DoesNotContain(output.GeneratedSources, s => s.HintName.EndsWith("Aware.g.cs"));
    }

    [Fact]
    public void Binding_skips_private_init_and_hidden_members_without_modifying_the_wrong_property()
    {
        var output = GeneratorTestHarness.Run("""
            public partial class Parent : Prism.Mvvm.BindableBase
            {
                [ObservableProperty(PropertyAccess.Private), FromDialogParameter] private int _id;
                [ObservableProperty, FromDialogParameter] private int _hidden;
                [ObservableProperty, FromDialogParameter] public partial int Initial { get; init; }
                [ObservableProperty, FromDialogParameter] public partial int PrivateSet { get; private set; }
                [ObservableProperty(PropertyAccess.Protected), FromDialogParameter] private int _visible;
            }
            [DialogAware] public partial class Derived : Parent
            {
                public new string Hidden { get; set; } = "";
            }
            """);
        Assert.Equal(4, output.Diagnostics.Count(d => d.Id == "PSG7011" && d.Severity == DiagnosticSeverity.Warning));
        var source = Assert.Single(output.GeneratedSources.Where(s => s.HintName.EndsWith(".DialogAware.g.cs"))).Source;
        Assert.Contains("this.Visible =", source);
        foreach (var name in new[] { "Id", "Hidden", "Initial", "PrivateSet" })
            Assert.DoesNotContain($"this.{name} =", source);
    }

    [Fact]
    public void Auto_properties_are_selected_and_invalid_or_inaccessible_services_are_diagnosed()
    {
        var output = GeneratorTestHarness.Run("""
            public class Parent
            {
                private Prism.Services.Dialogs.IDialogService Service { get; } = null!;
                private Prism.Navigation.Regions.IRegionManager Manager { get; } = null!;
            }
            public partial class Bad : Parent
            {
                [NavigateCommand(Region = "R", Target = "T")] void Go() { }
                [ShowDialogCommand(Name = "N")] void Show() { }
            }
            public partial class Good
            {
                private Prism.Services.Dialogs.IDialogService Service { get; } = null!;
                private Prism.Navigation.Regions.IRegionManager Manager { get; } = null!;
                [NavigateCommand(Region = "R", Target = "T", RegionManagerMember = "Missing")] void Broken() { }
                [ShowDialogCommand(Name = "N", DialogServiceMember = nameof(Manager))] void WrongType() { }
                [NavigateCommand(Region = "R", Target = "T")] void Go() { }
                [ShowDialogCommand(Name = "N")] void Show() { }
            }
            """);
        Assert.Equal(new[] { "PSG7001", "PSG7001", "PSG7101", "PSG7101" },
            output.Diagnostics.Select(d => d.Id).Order());
        Assert.Equal(2, output.GeneratedSources.Length);
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("this.Manager.RequestNavigate"));
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("this.Service.ShowDialog"));
    }

    [Fact]
    public void Service_receiver_determines_the_dialog_contract_even_in_a_mixed_compilation()
    {
        var output = GeneratorTestHarness.Run("""
            namespace Prism.Dialogs
            {
                public interface IDialogAware { }
                public interface IDialogService { }
                public interface IDialogResult { }
                public static class IDialogServiceExtensions
                {
                    public static void ShowDialog(IDialogService service, string name, object? parameters, Action<IDialogResult> callback) { }
                }
            }
            public partial class Mixed
            {
                private Prism.Services.Dialogs.IDialogService Old { get; } = null!;
                private Prism.Dialogs.IDialogService New { get; } = null!;
                [ShowDialogCommand(Name = "N", DialogServiceMember = nameof(Old))] void First() { }
                [ShowDialogCommand(Name = "N", DialogServiceMember = nameof(New))] void Second() { }
                partial void OnFirstDialogClosed(Prism.Services.Dialogs.IDialogResult result) { }
                partial void OnSecondDialogClosed(Prism.Dialogs.IDialogResult result) { }
            }
            """);
        Assert.Empty(output.Diagnostics);
        Assert.Equal(2, output.GeneratedSources.Length);
    }

    [Fact]
    public void Missing_platform_does_not_hide_required_input_diagnostics()
    {
        var compilation = Compile("CoreOnly", LanguageVersion.CSharp10, """
            using Prism.SourceGenerators;
            [DialogAware] public class Broken
            {
                [ShowDialogCommand] private void Show() { }
                [NavigateCommand] private void Go() { }
            }
            """);
        var driver = CSharpGeneratorDriver.Create(
            new ISourceGenerator[]
            {
                new DialogAwareGenerator().AsSourceGenerator(), new DialogServiceCommandGenerator().AsSourceGenerator(),
                new RegionNavigationGenerator().AsSourceGenerator()
            }, parseOptions: (CSharpParseOptions)compilation.SyntaxTrees.First().Options);
        var ct = TestContext.Current.CancellationToken;
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics, ct);
        Assert.Empty(updated.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(new[] { "PSG0008", "PSG7002", "PSG7003", "PSG7009", "PSG7102", "PSG7106", "PSG7106" },
            diagnostics.Select(d => d.Id).Order());
    }

    [Fact]
    public void Custom_and_default_hooks_compile_on_plain_classes_and_records()
    {
        var output = GeneratorTestHarness.Run("""
            [DialogAware, NavigationAware]
            public partial record RecordModel
            {
                private bool CanCloseDialogCore() => false;
                private bool IsNavigationTargetCore(Prism.Navigation.Regions.NavigationContext context) => false;
            }
            [DialogAware, NavigationAware]
            public partial class PageModel
            {
                private partial bool CanCloseDialogCore() => false;
                private partial bool IsNavigationTargetCore(Prism.Navigation.Regions.NavigationContext navigationContext) => false;
            }
            [DialogAware, NavigationAware]
            public partial record Defaults;
            """);
        Assert.Empty(output.Diagnostics);
        Assert.Equal(6, output.GeneratedSources.Count(s => s.HintName.EndsWith("Aware.g.cs")));
    }

    [Fact]
    public void Path_can_target_an_observable_member_generated_in_the_same_round()
    {
        var output = GeneratorTestHarness.Run("""
            public partial class Choice : Prism.Mvvm.BindableBase
            {
                [ObservableProperty] private string _key = "Page";
            }
            public partial class Page : Prism.Mvvm.BindableBase
            {
                private Prism.Navigation.Regions.IRegionManager Manager { get; } = null!;
                [ObservableProperty, NavigateOnChanged(Region = "R", TargetMember = nameof(Choice.Key))]
                private Choice? _selected;
            }
            """);
        Assert.Empty(output.Diagnostics);
        Assert.Contains(output.GeneratedSources, s => s.HintName.EndsWith(".Selected.NavigateOnChanged.g.cs"));
    }

    [Fact]
    public void Invalid_paths_and_command_names_do_not_cancel_other_types()
    {
        var output = GeneratorTestHarness.Run("""
            public partial class Invalid : Prism.Mvvm.BindableBase
            {
                public Prism.Navigation.Regions.IRegionManager Manager { get; } = null!;
                public Prism.Services.Dialogs.IDialogService Service { get; } = null!;
                [NavigateCommand(Region="R", Target="A")] void Go() { }
                [NavigateCommand(Region="R", Target="B")] void Go(int arg) { }
                [ShowDialogCommand(Name="A", CommandName="")] void Empty() { }
                [ShowDialogCommand(Name="B")] void Open() { }
                [ShowDialogCommand(Name="C")] void Open(int arg) { }
                [ObservableProperty, NavigateOnChanged(Region="R", TargetMember="Length")] private string _item = "";
                [ObservableProperty, NavigateOnChanged(Region="R", TargetMember="Value.Missing")] private string _other = "";
            }
            public partial class Valid
            {
                public Prism.Navigation.Regions.IRegionManager Manager { get; } = null!;
                public Prism.Services.Dialogs.IDialogService Service { get; } = null!;
                [NavigateCommand(Region="R", Target="A", CommandName="First")] void Go() { }
                [NavigateCommand(Region="R", Target="B", CommandName="Second")] void Go(int arg) { }
                [ShowDialogCommand(Name="A", CommandName="Third")] void Open() { }
            }
            """);
        Assert.Equal(5, output.Diagnostics.Count(d => d.Id == "PSG1003"));
        Assert.Equal(2, output.Diagnostics.Count(d => d.Id == "PSG7010"));
        foreach (var name in new[] { "First", "Second", "Third" })
            Assert.Contains(output.GeneratedSources, s => s.HintName.EndsWith($".{name}.g.cs"));
    }

    [Fact]
    public void Multi_file_registrations_are_emitted_once_per_attribute_in_stable_language_mode()
    {
        var inputs = new[]
        {
            """[Prism.SourceGenerators.Register(Name = "A")] public partial class Model { }""",
            """[Prism.SourceGenerators.Register(Name = "B")] public partial class Model { }"""
        };
        var compilation = Compile("Stable", LanguageVersion.CSharp7_3, inputs);
        var updated = GenerateRegistrations(compilation);
        string registration = updated.SyntaxTrees.Last().ToString();
        Assert.Equal(2, registration.Split("containerRegistry.Register(").Length - 1);
        Assert.Contains("\"A\"", registration);
        Assert.Contains("\"B\"", registration);
        Assert.DoesNotContain("#nullable", registration);
        var reversed = GenerateRegistrations(Compile("Stable", LanguageVersion.CSharp7_3, Enumerable.Reverse(inputs).ToArray()));
        Assert.Equal(registration, reversed.SyntaxTrees.Last().ToString());
    }

    [Fact]
    public void Two_referencing_modules_keep_a_local_extension_and_distinct_host_entry_points()
    {
        var first = GenerateRegistrations(Compile("ModuleA", LanguageVersion.CSharp12, """
            using Prism.SourceGenerators;
            [Register] public class A { }
            """));
        var second = GenerateRegistrations(Compile("ModuleB", LanguageVersion.CSharp12, """
            using Prism.SourceGenerators;
            [Register] public class B
            {
                public void Register(Prism.Ioc.IContainerRegistry registry) => registry.RegisterGeneratedTypes();
            }
            """).AddReferences(Reference(first)));
        var host = Compile("App", LanguageVersion.CSharp12, """
            using Prism.SourceGenerators;
            public class App
            {
                public void Register(Prism.Ioc.IContainerRegistry registry)
                {
                    Register_ModuleA.RegisterGeneratedTypes(registry);
                    Register_ModuleB.RegisterGeneratedTypes(registry);
                }
            }
            """).AddReferences(Reference(first), Reference(second));
        Assert.NotNull(Reference(host));
    }

    [Fact]
    public void Invalid_observable_properties_never_produce_dangling_bindings_or_change_hooks()
    {
        var output = GeneratorTestHarness.Run("""
            [DialogAware, NavigationAware] public partial class Model : Prism.Mvvm.BindableBase
            {
                [ObservableProperty, FromDialogParameter, FromNavigationParameter] int _1age;
                [ObservableProperty, NavigateOnChanged(Region="R",TargetMember="Name")] Item? _2value;
                [ObservableProperty, FromDialogParameter] int _valid;
                public Prism.Navigation.Regions.IRegionManager Manager { get; } = null!;
            }
            public class Item { public string Name => "Name"; }
            """);
        Assert.Equal(new[] { "PSG5005", "PSG5005" }, output.Diagnostics.Select(d => d.Id));
        Assert.DoesNotContain(output.GeneratedSources, s => s.HintName.EndsWith(".NavigateOnChanged.g.cs"));
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("this.Valid ="));
    }

    [Fact]
    public void Dialog_title_must_be_readable_and_string_but_private_base_members_do_not_block_generation()
    {
        var output = GeneratorTestHarness.Run("""
            [DialogAware] public partial class Bad : Prism.Mvvm.BindableBase
            {
                [ObservableProperty(PropertyAccess.Private)] private string _title = "";
            }
            [RegisterDialog<Bad>] public class BadView { }
            [DialogAware] public partial class WrongType { public int Title => 3; }
            public partial class Parent : Prism.Mvvm.BindableBase
            {
                [ObservableProperty(PropertyAccess.Private)] private string _title = "";
            }
            [DialogAware] public partial class Good : Parent { }
            [RegisterDialog<Good>] public class GoodView { }
            """);
        Assert.Equal(new[] { "PSG4006", "PSG7107", "PSG7107" }, output.Diagnostics.Select(d => d.Id).Order());
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("partial class Good") && s.Source.Contains("public string Title"));
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("RegisterDialog<global::GoodView"));
    }

    [Fact]
    public void Navigation_and_dialog_views_share_keys_but_windows_have_their_own_keys()
    {
        var output = GeneratorTestHarness.Run("""
            [DialogAware] public partial class Model { }
            [RegisterForNavigation<Model>(Name="shared")] public class Page { }
            [RegisterDialog<Model>(Name="shared")] public class Dialog { }
            [RegisterDialogWindow(Name="shared")] public class Window : Prism.Services.Dialogs.IDialogWindow { }
            [Register] file class Local { }
            [Register] public class Global { }
            """);
        Assert.Equal(new[] { "PSG4004", "PSG4004", "PSG4005" }, output.Diagnostics.Select(d => d.Id).Order());
        var code = Assert.Single(output.GeneratedSources.Where(s => s.HintName == "PrismRegistrationExtensions.g.cs")).Source;
        Assert.DoesNotContain("Local", code);
        Assert.DoesNotContain("RegisterDialog<", code);
        Assert.DoesNotContain("RegisterForNavigation<", code);
        Assert.Contains("RegisterDialogWindow<", code);
        Assert.Contains("Register<global::Global>", code);
    }

    [Fact]
    public void Private_execution_methods_do_not_conflict_with_public_commands()
    {
        var output = GeneratorTestHarness.Run("""
            partial class Model
            {
                public Prism.Navigation.Regions.IRegionManager Manager { get; } = null!;
                public Prism.Services.Dialogs.IDialogService Service { get; } = null!;
                [NavigateCommand(Region="R", Target="T")] void Go() { }
                [ShowDialogCommand(Name="D")] void Show() { }
                [DelegateCommand(CommandName="GoCommandNavigateExecute")] void First() { }
                [DelegateCommand(CommandName="ShowShowDialogExecute")] void Second() { }
                [DelegateCommand(CommandName="OnShowDialogClosedCore")] void Third() { }
            }
            """);
        Assert.Empty(output.Diagnostics);
        Assert.Equal(5, output.GeneratedSources.Length);
    }

    [Fact]
    public void Service_parameters_do_not_bind_to_the_hook_value_or_its_local()
    {
        var output = GeneratorTestHarness.Run("""
            partial class Model(Prism.Navigation.Regions.IRegionManager value) : Prism.Mvvm.BindableBase
            {
                [ObservableProperty, NavigateOnChanged(Region="R",TargetMember="Name")] Item? _item;
            }
            partial class Other(Prism.Navigation.Regions.IRegionManager __navigationTarget) : Prism.Mvvm.BindableBase
            {
                [ObservableProperty, NavigateOnChanged(Region="R",TargetMember="Name")] Item? _item;
            }
            public class Item { public string Name => "Target"; }
            """);
        Assert.Empty(output.Diagnostics);
        Assert.Equal(2, output.GeneratedSources.Count(s => s.HintName.EndsWith(".NavigateOnChanged.g.cs")));
    }

    [Fact]
    public void Command_cannot_reuse_a_required_dialog_callback_name()
    {
        var output = GeneratorTestHarness.Run("""
            partial class Dialog(Prism.Services.Dialogs.IDialogService service)
            {
                [ShowDialogCommand(Name="D", CommandName="OnOpenDialogClosed")] void Open() { }
                [ShowDialogCommand(Name="B")] void Good() { }
            }
            """);
        Assert.Equal("PSG1003", Assert.Single(output.Diagnostics).Id);
        Assert.EndsWith("GoodCommand.g.cs", Assert.Single(output.GeneratedSources).HintName);
    }

    private static CSharpCompilation Compile(string name, LanguageVersion language, params string[] inputs)
    {
        var ct = TestContext.Current.CancellationToken;
        return CSharpCompilation.Create(name, inputs.Select((s, i) =>
            CSharpSyntaxTree.ParseText(s, new CSharpParseOptions(language), $"file{i}.cs", cancellationToken: ct)),
            GeneratorTestHarness.GetMetadataReferences(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    private static Compilation GenerateRegistrations(CSharpCompilation compilation)
    {
        var ct = TestContext.Current.CancellationToken;
        var driver = CSharpGeneratorDriver.Create(
            new[] { new ContainerRegistryRegistrationGenerator().AsSourceGenerator() },
            parseOptions: (CSharpParseOptions)compilation.SyntaxTrees.First().Options);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var updated, out var diagnostics, ct);
        Assert.Empty(diagnostics);
        Assert.Empty(updated.GetDiagnostics(ct).Where(d => d.Severity == DiagnosticSeverity.Error));
        return updated;
    }

    private static MetadataReference Reference(Compilation compilation)
    {
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }
}
