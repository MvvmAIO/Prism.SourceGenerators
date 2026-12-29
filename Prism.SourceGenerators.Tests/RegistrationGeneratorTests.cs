using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Extensions;
using Xunit;

namespace Prism.SourceGenerators.Tests;

public sealed class RegistrationGeneratorTests
{
    [Fact]
    public void Register_attribute_on_class_A_is_bound_in_full_harness_compilation()
    {
        const string userSource = """
            namespace Demo
            {
                public interface IA { }

                [Prism.SourceGenerators.RegisterAttribute(ServiceType = typeof(Demo.IA), ServiceLifetime = Prism.SourceGenerators.PrismRegistrationLifetime.Singleton)]
                public sealed partial class A : IA { }
            }
            """;

        (CSharpCompilation compilation, SyntaxTree tree) =
            GeneratorTestHarness.CreateHarnessCompilation(userSource, LanguageVersion.CSharp12);

        var ct = TestContext.Current.CancellationToken;
        Assert.Empty(compilation.GetDiagnostics(ct).Where(static d => d.Severity == DiagnosticSeverity.Error));

        SemanticModel model = compilation.GetSemanticModel(tree);
        ClassDeclarationSyntax classA = tree.GetRoot(ct).DescendantNodes().OfType<ClassDeclarationSyntax>()
            .First(c => c.Identifier.ValueText == "A");
        INamedTypeSymbol? sym = model.GetDeclaredSymbol(classA, ct) as INamedTypeSymbol;
        Assert.NotNull(sym);
        ImmutableArray<AttributeData> attrs = sym.GetAttributes();
        Assert.NotEmpty(attrs);
        string joined = string.Join(
            ", ",
            attrs.Select(a => a.AttributeClass?.GetFullyQualifiedMetadataName() ?? "<null>"));
        Assert.True(
            joined.Contains("RegisterAttribute", StringComparison.Ordinal),
            $"Expected RegisterAttribute metadata on Demo.A; got: {joined}");
    }

    [Fact]
    public void No_registration_attributes_does_not_emit_PrismRegistrationExtensions()
    {
        const string source = """
            namespace Demo
            {
                public sealed class Plain { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        Assert.DoesNotContain(
            output.GeneratedSources,
            static s => s.HintName == "PrismRegistrationExtensions.g.cs");
    }

    [Fact]
    public void RegisterGeneratedTypes_emits_singleton_and_try_transient()
    {
        const string source = """
            namespace Demo
            {
                public interface ISvc { }

                [Prism.SourceGenerators.RegisterSingleton(ServiceType = typeof(Demo.ISvc))]
                public sealed partial class Svc : ISvc { }

                [Prism.SourceGenerators.RegisterTransient(IfNotRegistered = true)]
                public sealed partial class Other { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("RegisterGeneratedTypes", reg.Source);
        Assert.Contains("containerRegistry.RegisterSingleton<global::Demo.ISvc, global::Demo.Svc>();", reg.Source);
        // IfNotRegistered now uses IsRegistered pattern instead of TryRegister
        Assert.Contains("if (!containerRegistry.IsRegistered(typeof(global::Demo.Other)))", reg.Source);
        Assert.Contains("containerRegistry.Register<global::Demo.Other>();", reg.Source);
    }

    [Fact]
    public void RegisterSingleton_generic_attribute_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                public interface ICounter { }

                [Prism.SourceGenerators.RegisterSingleton<Demo.ICounter>]
                public sealed partial class Counter : ICounter { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains(
            "containerRegistry.RegisterSingleton<global::Demo.ICounter, global::Demo.Counter>();",
            reg.Source);
    }

    [Fact]
    public void RegisterScoped_emits_scoped_pair_and_self()
    {
        const string source = """
            namespace Demo
            {
                public interface IUnit { }

                [Prism.SourceGenerators.RegisterScoped(ServiceType = typeof(Demo.IUnit))]
                public sealed partial class Unit : IUnit { }

                [Prism.SourceGenerators.RegisterScoped]
                public sealed partial class ScopeMarker { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("containerRegistry.RegisterScoped<global::Demo.IUnit, global::Demo.Unit>();", reg.Source);
        Assert.Contains("containerRegistry.RegisterScoped<global::Demo.ScopeMarker>();", reg.Source);
    }

    [Fact]
    public void RegisterScoped_generic_attribute_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                public interface IJob { }

                [Prism.SourceGenerators.RegisterScoped<Demo.IJob>]
                public sealed partial class Job : IJob { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("containerRegistry.RegisterScoped<global::Demo.IJob, global::Demo.Job>();", reg.Source);
    }

    [Fact]
    public void Register_attribute_singleton_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                public interface IA { }

                [Prism.SourceGenerators.RegisterAttribute(ServiceType = typeof(Demo.IA), ServiceLifetime = Prism.SourceGenerators.PrismRegistrationLifetime.Singleton)]
                public sealed partial class A : IA { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("containerRegistry.RegisterSingleton<global::Demo.IA, global::Demo.A>();", reg.Source);
    }

    [Fact]
    public void Register_attribute_scoped_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                public interface IB { }

                [Prism.SourceGenerators.RegisterAttribute(ServiceType = typeof(Demo.IB), ServiceLifetime = Prism.SourceGenerators.PrismRegistrationLifetime.Scoped)]
                public sealed partial class B : IB { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("containerRegistry.RegisterScoped<global::Demo.IB, global::Demo.B>();", reg.Source);
    }

    [Fact]
    public void Register_attribute_transient_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                public interface IC { }

                [Prism.SourceGenerators.RegisterAttribute(ServiceType = typeof(Demo.IC), ServiceLifetime = Prism.SourceGenerators.PrismRegistrationLifetime.Transient)]
                public sealed partial class C : IC { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("containerRegistry.Register<global::Demo.IC, global::Demo.C>();", reg.Source);
    }

    [Fact]
    public void Register_generic_attribute_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                public interface IStore { }

                [Prism.SourceGenerators.RegisterAttribute<Demo.IStore>(ServiceLifetime = Prism.SourceGenerators.PrismRegistrationLifetime.Singleton)]
                public sealed partial class Store : IStore { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("containerRegistry.RegisterSingleton<global::Demo.IStore, global::Demo.Store>();", reg.Source);
    }

    [Fact]
    public void RegisterForNavigation_non_generic_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                public sealed partial class MyVm { }

                [Prism.SourceGenerators.RegisterForNavigation(ViewModelType = typeof(Demo.MyVm), Name = "mine")]
                public sealed partial class MyView { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains(
            "containerRegistry.RegisterForNavigation<global::Demo.MyView, global::Demo.MyVm>(\"mine\");",
            reg.Source);
    }

    [Fact]
    public void RegisterForNavigation_generic_attribute_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                public sealed partial class PageVm { }

                [Prism.SourceGenerators.RegisterForNavigation<Demo.PageVm>(Name = "page")]
                public sealed partial class PageView { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains(
            "containerRegistry.RegisterForNavigation<global::Demo.PageView, global::Demo.PageVm>(\"page\");",
            reg.Source);
    }

    [Fact]
    public void RegisterDialog_non_generic_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                [Prism.SourceGenerators.DialogAware]
                public sealed partial class DlgVm : Prism.Mvvm.BindableBase { }

                [Prism.SourceGenerators.RegisterDialog(ViewModelType = typeof(Demo.DlgVm), Name = "dlg")]
                public sealed partial class DlgView { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains(
            "containerRegistry.RegisterDialog<global::Demo.DlgView, global::Demo.DlgVm>(\"dlg\");",
            reg.Source);
    }

    [Fact]
    public void RegisterDialog_generic_attribute_emits_pair()
    {
        const string source = """
            namespace Demo
            {
                [Prism.SourceGenerators.DialogAware]
                public sealed partial class AlertVm : Prism.Mvvm.BindableBase { }

                [Prism.SourceGenerators.RegisterDialog<Demo.AlertVm>(Name = "alert")]
                public sealed partial class AlertView { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains(
            "containerRegistry.RegisterDialog<global::Demo.AlertView, global::Demo.AlertVm>(\"alert\");",
            reg.Source);
    }

    [Fact]
    public void RegisterDialogWindow_emits_single_type()
    {
        const string source = """
            namespace Demo
            {
                [Prism.SourceGenerators.RegisterDialogWindow(Name = "host")]
                public sealed partial class HostWindow : Prism.Services.Dialogs.IDialogWindow { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains(
            "containerRegistry.RegisterDialogWindow<global::Demo.HostWindow>(\"host\");",
            reg.Source);
    }

    [Fact]
    public void AllowMultiple_registration_attributes_on_same_type()
    {
        const string source = """
            namespace Demo
            {
                public interface ILeft { }
                public interface IRight { }

                [Prism.SourceGenerators.RegisterTransient(ServiceType = typeof(Demo.ILeft))]
                [Prism.SourceGenerators.RegisterTransient(ServiceType = typeof(Demo.IRight))]
                public sealed partial class Both : ILeft, IRight { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("containerRegistry.Register<global::Demo.ILeft, global::Demo.Both>();", reg.Source);
        Assert.Contains("containerRegistry.Register<global::Demo.IRight, global::Demo.Both>();", reg.Source);
    }

    // --- New tests for IfNotRegistered / IsRegistered pattern ---

    [Fact]
    public void IfNotRegistered_singleton_emits_IsRegistered_guard()
    {
        const string source = """
            namespace Demo
            {
                public interface ICache { }

                [Prism.SourceGenerators.RegisterSingleton(ServiceType = typeof(Demo.ICache), IfNotRegistered = true)]
                public sealed partial class Cache : ICache { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("if (!containerRegistry.IsRegistered(typeof(global::Demo.ICache)))", reg.Source);
        Assert.Contains("containerRegistry.RegisterSingleton<global::Demo.ICache, global::Demo.Cache>();", reg.Source);
        // Should NOT contain TryRegister
        Assert.DoesNotContain("TryRegister", reg.Source);
    }

    [Fact]
    public void IfNotRegistered_self_registration_checks_impl_type()
    {
        const string source = """
            namespace Demo
            {
                [Prism.SourceGenerators.RegisterScoped(IfNotRegistered = true)]
                public sealed partial class Worker { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("if (!containerRegistry.IsRegistered(typeof(global::Demo.Worker)))", reg.Source);
        Assert.Contains("containerRegistry.RegisterScoped<global::Demo.Worker>();", reg.Source);
    }

    // --- New tests for Name property on service registrations ---

    [Fact]
    public void RegisterSingleton_with_Name_emits_named_registration()
    {
        const string source = """
            namespace Demo
            {
                public interface ILogger { }

                [Prism.SourceGenerators.RegisterSingleton(ServiceType = typeof(Demo.ILogger), Name = "file")]
                public sealed partial class FileLogger : ILogger { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains(
            "containerRegistry.RegisterSingleton(typeof(global::Demo.ILogger), typeof(global::Demo.FileLogger), \"file\");",
            reg.Source);
    }

    [Fact]
    public void RegisterTransient_with_Name_self_emits_named_registration()
    {
        const string source = """
            namespace Demo
            {
                [Prism.SourceGenerators.RegisterTransient(Name = "worker")]
                public sealed partial class BackgroundWorker { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains(
            "containerRegistry.Register(typeof(global::Demo.BackgroundWorker), typeof(global::Demo.BackgroundWorker), \"worker\");",
            reg.Source);
    }

    [Fact]
    public void Mixed_attribute_types_on_same_class_emits_each_once()
    {
        const string source = """
            namespace Demo
            {
                public interface ILeft { }
                public interface IRight { }

                [Prism.SourceGenerators.RegisterTransient(ServiceType = typeof(Demo.ILeft))]
                [Prism.SourceGenerators.RegisterSingleton(ServiceType = typeof(Demo.IRight))]
                public sealed partial class Multi : ILeft, IRight { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        string src = reg.Source;
        Assert.Contains("containerRegistry.Register<global::Demo.ILeft, global::Demo.Multi>();", src);
        Assert.Contains("containerRegistry.RegisterSingleton<global::Demo.IRight, global::Demo.Multi>();", src);
        // Each registration should appear exactly once (no duplicates)
        int transientCount = CountOccurrences(src, "containerRegistry.Register<global::Demo.ILeft, global::Demo.Multi>();");
        int singletonCount = CountOccurrences(src, "containerRegistry.RegisterSingleton<global::Demo.IRight, global::Demo.Multi>();");
        Assert.Equal(1, transientCount);
        Assert.Equal(1, singletonCount);
    }

    [Fact]
    public void RegisterSingleton_generic_with_IfNotRegistered_emits_IsRegistered_guard()
    {
        const string source = """
            namespace Demo
            {
                public interface IDateTimeProvider { }

                [Prism.SourceGenerators.RegisterSingleton<Demo.IDateTimeProvider>(IfNotRegistered = true)]
                public sealed partial class SystemDateTimeProvider : IDateTimeProvider { }
            }
            """;

        GeneratorRunOutput output = GeneratorTestHarness.Run(source, languageVersion: LanguageVersion.CSharp12);
        GeneratedSource reg = Assert.Single(
            output.GeneratedSources.Where(static s => s.HintName == "PrismRegistrationExtensions.g.cs"));

        Assert.Contains("if (!containerRegistry.IsRegistered(typeof(global::Demo.IDateTimeProvider)))", reg.Source);
        Assert.Contains("containerRegistry.RegisterSingleton<global::Demo.IDateTimeProvider, global::Demo.SystemDateTimeProvider>();", reg.Source);
        Assert.DoesNotContain("TryRegister", reg.Source);
    }

    [Fact]
    public void Invalid_registrations_are_reported_once_on_the_attribute_without_losing_valid_registrations()
    {
        const string source = """
            [RegisterScoped(Name = "blue")]
            [RegisterScoped<System.IDisposable>(Name = "alsoBlue")]
            public class Scoped : System.IDisposable { public void Dispose() { } }
            [Register(ServiceType = typeof(System.IDisposable), Name = "bad")]
            [RegisterSingleton<System.IDisposable>]
            [RegisterDialog(ViewModelType = null!)]
            [RegisterForNavigation]
            [RegisterDialog<Plain>]
            [RegisterDialogWindow]
            public class Plain { }
            [Register]
            public class Good { }
            """;
        var result = GeneratorTestHarness.Run(source);
        var diagnostics = result.Diagnostics.OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        Assert.Equal(new[] { "PSG4003", "PSG4003", "PSG4001", "PSG4001", "PSG4002", "PSG4008", "PSG4006", "PSG4006" },
            diagnostics.Select(d => d.Id));
        Assert.All(diagnostics, d =>
        {
            Assert.StartsWith("Register", d.Location.SourceTree!.GetText(TestContext.Current.CancellationToken).ToString(d.Location.SourceSpan));
            Assert.Equal(d.Id is "PSG4001" or "PSG4002" ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error, d.Severity);
        });
        var registration = Assert.Single(result.GeneratedSources).Source;
        Assert.Contains(".Register<global::Good>()", registration);
        Assert.DoesNotContain("Plain", registration);
        Assert.DoesNotContain("Scoped", registration);
    }

    [Fact]
    public void Unresolved_view_model_gets_a_single_warning_at_the_bad_attribute()
    {
        var result = GeneratorTestHarness.Run("""
            [RegisterForNavigation(ViewModelType = typeof(Unknown))]
            public class Page { }
            [Register] public class Good { }
            """, expectedCompilerErrors: ["CS0246"]);
        var warning = Assert.Single(result.Diagnostics.Where(d => d.Id == "PSG4002"));
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("Page", warning.GetMessage());
        Assert.DoesNotContain("Page", Assert.Single(result.GeneratedSources).Source);
    }

    [Fact]
    public void Duplicate_default_view_keys_report_both_sites_and_keep_distinct_explicit_keys()
    {
        var output = GeneratorTestHarness.Run("""
            public class Vm { }
            namespace A { [RegisterForNavigation<Vm>, RegisterForNavigation<Vm>(Name="a")] public class Page { } }
            namespace B { [RegisterForNavigation<Vm>, RegisterForNavigation<Vm>(Name="b")] public class Page { } }
            """);
        Assert.Equal(2, output.Diagnostics.Count(d => d.Id == "PSG4004"));
        Assert.Equal(2, output.Diagnostics.Select(d => d.Location.SourceSpan.Start).Distinct().Count());
        var registration = Assert.Single(output.GeneratedSources).Source;
        Assert.Equal(2, CountOccurrences(registration, ".RegisterForNavigation<"));
        Assert.Contains(">(\"a\");", registration);
        Assert.Contains(">(\"b\");", registration);
        Assert.DoesNotContain(">(\"Page\")", registration);
    }

    [Fact]
    public void Open_generic_and_nested_registrations_are_rejected_locally()
    {
        var output = GeneratorTestHarness.Run("""
            [Register] public class Outer<T> { [Register] public class Inner { } }
            [Register] public class Good { }
            """);
        Assert.Equal(2, output.Diagnostics.Count(d => d.Id == "PSG4005"));
        Assert.DoesNotContain("Outer", Assert.Single(output.GeneratedSources).Source);
    }

    [Fact]
    public void Conditional_named_registration_checks_the_same_escaped_name()
    {
        var output = GeneratorTestHarness.Run("""
            [Register(Name = "a\n\"b\\c", IfNotRegistered = true)]
            public class Service { }
            """);
        Assert.Empty(output.Diagnostics);
        var registration = Assert.Single(output.GeneratedSources).Source;
        Assert.Contains("""IsRegistered(typeof(global::Service), "a\n\"b\\c")""", registration);
        Assert.Equal(2, CountOccurrences(registration, """"a\n\"b\\c""""));
    }

    private static int CountOccurrences(string text, string pattern)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(pattern, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += pattern.Length;
        }

        return count;
    }
}
