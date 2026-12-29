using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Prism.SourceGenerators.Tests;

public sealed class CommandRegressionTests
{
    [Theory]
    [InlineData("fr-FR")]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void Timeouts_use_ticks_on_every_culture(string culture)
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            GeneratorRunOutput output = GeneratorTestHarness.Run("""
                public partial class Vm
                {
                    [AsyncDelegateCommand(CancelAfterMicroseconds = 200.5)]
                    private System.Threading.Tasks.Task SaveAsync() => System.Threading.Tasks.Task.CompletedTask;
                }
                """);
            Assert.Empty(output.Diagnostics);
            Assert.Contains("TimeSpan.FromTicks(2005L)", Assert.Single(output.GeneratedSources).Source);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(LanguageVersion.CSharp12)]
    [InlineData(LanguageVersion.Preview)]
    public void Duplicate_or_invalid_names_do_not_suppress_unrelated_commands(LanguageVersion version)
    {
        GeneratorRunOutput output = GeneratorTestHarness.Run("""
            partial class Bad
            {
                [DelegateCommand] void Save() { }
                [DelegateCommand] void Save(string arg) { }
                [DelegateCommand(CommandName = "")] void Empty() { }
                [DelegateCommand(CommandName = "a-b")] void Invalid() { }
            }
            partial class Good
            {
                [DelegateCommand] void Save() { }
                public object Read() => SaveCommand;
            }
            """, languageVersion: version);

        Assert.Equal(4, output.Diagnostics.Length);
        Assert.All(output.Diagnostics, d =>
        {
            Assert.Equal("PSG1003", d.Id);
            Assert.Equal(DiagnosticSeverity.Error, d.Severity);
            Assert.True(d.Location.IsInSource);
        });
        Assert.Contains("partial class Good", Assert.Single(output.GeneratedSources).Source);
    }

    [Fact]
    public void Invalid_options_are_diagnosed_per_attribute_and_timers_are_bounded()
    {
        GeneratorRunOutput output = GeneratorTestHarness.Run("""
            partial class Vm
            {
                [AsyncDelegateCommand(CommandName = "Zero", CancelAfterMicroseconds = 0)]
                [AsyncDelegateCommand(CommandName = "Max", CancelAfterMicroseconds = 4294967294000d)]
                [AsyncDelegateCommand(CommandName = "Forever", CancelAfterMicroseconds = -1000d)]
                [AsyncDelegateCommand(CommandName = "Overflow", CancelAfterMicroseconds = 4294967294001d)]
                [AsyncDelegateCommand(CommandName = "NaN", CancelAfterMicroseconds = double.NaN)]
                [AsyncDelegateCommand(CommandName = "Infinite", CancelAfterMicroseconds = double.PositiveInfinity)]
                [AsyncDelegateCommand(CommandName = "Negative", CancelAfterMicroseconds = -1)]
                [AsyncDelegateCommand(CommandName = "Factory", CancellationTokenSourceFactory = nameof(Make))]
                [AsyncDelegateCommand(CommandName = "Missing", CancellationTokenSourceFactory = "Unknown")]
                [AsyncDelegateCommand(CommandName = "Both", CancelAfterMicroseconds = 1, CancellationTokenSourceFactory = nameof(Make))]
                System.Threading.Tasks.Task Run(System.Threading.CancellationToken token) => System.Threading.Tasks.Task.CompletedTask;
                System.Threading.CancellationToken Make() => default;
            }
            """);

        Assert.Equal(6, output.Diagnostics.Length);
        Assert.All(output.Diagnostics, diagnostic =>
        {
            Assert.Equal("PSG1004", diagnostic.Id);
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        });
        Assert.Equal(6, output.Diagnostics.Select(d => d.Location.SourceSpan).Distinct().Count());
        Assert.Equal(4, output.GeneratedSources.Length);
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("FromTicks(42949672940000L)"));
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("FromTicks(-10000L)"));
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("FromTicks(0L)"));
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("CancellationTokenSourceFactory(Make)"));
    }

    [Fact]
    public void Signatures_reject_byref_generic_and_nonnullable_struct_parameters()
    {
        GeneratorRunOutput output = GeneratorTestHarness.Run("""
            partial class Vm
            {
                [DelegateCommand] void ByRef(ref string text) { }
                [DelegateCommand] void ByIn(in string text) { }
                [DelegateCommand] void ByOut(out string text) => text = "";
                [DelegateCommand] void Open<T>(T value) { }
                [AsyncDelegateCommand] System.Threading.Tasks.Task OtherAsync<T>(T value) => System.Threading.Tasks.Task.CompletedTask;
                [DelegateCommand] void Count(int number) { }
                [DelegateCommand] void CountSafe(int? number) { }
                [DelegateCommand] void Write(string text) { }
            }
            """);
        Assert.Equal(new[] { "PSG1001", "PSG1001", "PSG1001", "PSG1001", "PSG1002", "PSG1005" },
            output.Diagnostics.Select(d => d.Id).Order());
        Assert.Equal(2, output.GeneratedSources.Length);
        Assert.Contains(output.GeneratedSources, source => source.Source.Contains("CountSafeCommand"));
        Assert.Contains(output.GeneratedSources, source => source.Source.Contains("WriteCommand"));
    }

    [Fact]
    public void Value_constraints_and_unknown_constraints_are_distinguished()
    {
        var output = GeneratorTestHarness.Run("""
            public partial class Generic<T, U, V> where U : class where V : struct
            {
                [DelegateCommand] void Maybe(T arg) { }
                [DelegateCommand] void Known(U arg) { }
                [DelegateCommand] void Invalid(V arg) { }
                [DelegateCommand] void Safe(V? arg) { }
                public object[] Get() => new object[] { MaybeCommand, KnownCommand, SafeCommand };
            }
            """);
        Assert.Equal(new[] { "PSG1005", "PSG1006" }, output.Diagnostics.Select(d => d.Id).Order());
        Assert.Equal(DiagnosticSeverity.Warning, Assert.Single(output.Diagnostics, d => d.Id == "PSG1006").Severity);
        Assert.Equal(3, output.GeneratedSources.Length);
    }

    [Fact]
    public void Properties_do_not_expose_inaccessible_parameter_types()
    {
        var output = GeneratorTestHarness.Run("""
            public partial class Vm
            {
                private class Secret { }
                protected class Protected { }
                [DelegateCommand] void One(Secret arg) { }
                [DelegateCommand] void Two(Secret[] arg) { }
                [DelegateCommand] void Three(System.Collections.Generic.List<Secret> arg) { }
                [DelegateCommand] void Four(Protected arg) { }
                [AsyncDelegateCommand] Task Five(Secret arg) => Task.CompletedTask;
                [DelegateCommand] void Safe(string arg) { }
            }
            internal class Item { }
            internal partial class InternalVm
            {
                [DelegateCommand] void Visible(Item arg) { }
            }
            """);
        Assert.Equal(new[] { "PSG1001", "PSG1001", "PSG1001", "PSG1001", "PSG1002" },
            output.Diagnostics.Select(d => d.Id).Order());
        Assert.Equal(2, output.GeneratedSources.Length);
    }

    [Fact]
    public void Lambda_parameters_do_not_shadow_the_annotated_method()
    {
        var output = GeneratorTestHarness.Run("""
            partial class One { [DelegateCommand] Task<int> __p(string s) => Task.FromResult(1); }
            partial class Two { [AsyncDelegateCommand] static ValueTask __p(string s) => default; }
            """);
        Assert.Empty(output.Diagnostics);
        Assert.Equal(2, output.GeneratedSources.Length);
    }

    [Fact]
    public void Catch_rejects_async_void_handlers()
    {
        var output = GeneratorTestHarness.Run("""
            partial class Vm
            {
                [AsyncDelegateCommand(Catch = nameof(Handle))] Task Go() => Task.CompletedTask;
                async void Handle(Exception ex) { await Task.Yield(); throw ex; }
            }
            """);
        Assert.Equal("PSG2002", Assert.Single(output.Diagnostics).Id);
        Assert.DoesNotContain(".Catch", Assert.Single(output.GeneratedSources).Source);
    }

    [Fact]
    public void Catch_checks_the_selected_overload_even_when_a_generic_candidate_is_safe()
    {
        var output = GeneratorTestHarness.Run("""
            partial class Vm
            {
                [AsyncDelegateCommand(Catch = nameof(Unsafe))] Task Fail() => Task.FromException(new Exception());
                void Unsafe<T>(T error) where T : Exception { }
                async void Unsafe(Exception error) { await Task.Yield(); throw error; }

                [AsyncDelegateCommand(Catch = nameof(Safe))] Task Recover() => Task.FromException(new Exception());
                async void Safe<T>(T error) where T : Exception { await Task.Yield(); throw error; }
                void Safe(Exception error) { }
            }
            """);
        var diagnostic = Assert.Single(output.Diagnostics);
        Assert.Equal("PSG2002", diagnostic.Id);
        Assert.Contains("Unsafe", diagnostic.GetMessage());
        Assert.DoesNotContain(".Catch", Assert.Single(output.GeneratedSources, s => s.Source.Contains("FailCommand")).Source);
        Assert.Contains(".Catch(Safe)", Assert.Single(output.GeneratedSources, s => s.Source.Contains("RecoverCommand")).Source);
    }

    [Fact]
    public void Guard_can_be_an_observable_property_generated_in_the_same_round()
    {
        var output = GeneratorTestHarness.Run("""
            partial class Vm : Prism.Mvvm.BindableBase
            {
                [ObservableProperty] Func<bool> _check = () => true;
                [DelegateCommand(CanExecute = nameof(Check))] void Run() { }
                public object Read() => RunCommand;
            }
            """);
        Assert.Empty(output.Diagnostics);
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("Run, Check"));
    }

    [Fact]
    public void Generated_delegate_is_bound_to_the_annotated_overload()
    {
        GeneratorRunOutput output = GeneratorTestHarness.Run("""
            partial class Vm
            {
                [DelegateCommand] System.Threading.Tasks.Task Go() => System.Threading.Tasks.Task.CompletedTask;
                System.Threading.Tasks.Task Go(System.Threading.CancellationToken token) => throw new System.Exception();

                [AsyncDelegateCommand] System.Threading.Tasks.Task Save(string value, System.Threading.CancellationToken token) => System.Threading.Tasks.Task.CompletedTask;
                System.Threading.Tasks.Task Save(string value) => throw new System.Exception();
            }
            """);
        Assert.Empty(output.Diagnostics);
        Assert.Equal(2, output.GeneratedSources.Length);
    }

    [Fact]
    public void Catch_resolves_inherited_exception_and_rejects_hidden_or_nonvoid_members()
    {
        GeneratorRunOutput output = GeneratorTestHarness.Run("""
            class Parent
            {
                protected void Handle(System.InvalidOperationException ex) { }
                private void Hidden(System.Exception ex) { }
            }
            partial class Vm : Parent
            {
                [AsyncDelegateCommand(CommandName = "Good", Catch = nameof(Handle))]
                [AsyncDelegateCommand(CommandName = "Private", Catch = "Hidden")]
                [AsyncDelegateCommand(CommandName = "Bad", Catch = nameof(NonVoid))]
                [AsyncDelegateCommand(CommandName = "Ambiguous", Catch = nameof(Error))]
                System.Threading.Tasks.Task Save() => System.Threading.Tasks.Task.CompletedTask;
                System.Threading.Tasks.Task NonVoid(System.Exception ex) => System.Threading.Tasks.Task.CompletedTask;
                void Error(System.InvalidOperationException ex) { }
                void Error(System.FormatException ex) { }
            }
            """);
        Assert.Equal(3, output.Diagnostics.Length);
        Assert.All(output.Diagnostics, d => Assert.Equal("PSG2002", d.Id));
        Assert.Equal(4, output.GeneratedSources.Length);
        Assert.Contains("Catch<global::System.InvalidOperationException>(Handle)",
            Assert.Single(output.GeneratedSources, s => s.Source.Contains(".Catch")).Source);
    }

    [Fact]
    public void CanExecute_uses_actual_Func_conversion_and_rejects_Predicate()
    {
        GeneratorRunOutput output = GeneratorTestHarness.Run("""
            class Parent { protected bool Ok(object text) => true; }
            partial class Vm : Parent
            {
                [DelegateCommand(CanExecute = nameof(Ok))] void Save(string text) { }
                [DelegateCommand(CanExecute = nameof(Valid))] void Save2(string text) { }
                [DelegateCommand(CanExecute = nameof(Invalid))] void Save3(string text) { }
                [DelegateCommand(CanExecute = nameof(OnlySet))] void Save4(string text) { }
                [DelegateCommand(CanExecute = nameof(Ambiguous))] void Save5(string text) { }
                System.Func<object, bool> Valid => _ => true;
                System.Predicate<string> Invalid => _ => true;
                System.Func<string, bool> OnlySet { set { } }
                bool Ambiguous(System.IComparable value) => true;
                bool Ambiguous(System.ICloneable value) => true;
            }
            """);
        Assert.Equal(3, output.Diagnostics.Length);
        Assert.All(output.Diagnostics, d => Assert.Equal("PSG2006", d.Id));
        Assert.Equal(2, output.GeneratedSources.Length);
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("SaveCommand"));
        Assert.Contains(output.GeneratedSources, s => s.Source.Contains("Save2Command"));
    }

    [Fact]
    public void Observation_keeps_distinct_valid_members_once()
    {
        GeneratorRunOutput output = GeneratorTestHarness.Run("""
            partial class Vm : Prism.Mvvm.BindableBase
            {
                [ObservableProperty] string _one = "";
                [ObservableProperty] string _two = "";
                [DelegateCommand]
                [ObservesProperty(nameof(One), nameof(Two))]
                [ObservesProperty("One", "Two", "Missing", " ")]
                void Go() { }
            }
            """);
        Assert.Equal(2, output.Diagnostics.Length);
        Assert.All(output.Diagnostics, d => Assert.Equal("PSG2004", d.Id));
        string command = Assert.Single(output.GeneratedSources, s => s.Source.Contains("GoCommand")).Source;
        Assert.Equal(2, command.Split(".ObservesProperty(").Length - 1);
        Assert.Contains("() => One", command);
        Assert.Contains("() => Two", command);
    }

    [Fact]
    public void Observation_requires_an_accessible_getter_including_generated_base_properties()
    {
        GeneratorRunOutput output = GeneratorTestHarness.Run("""
            partial class Parent : Prism.Mvvm.BindableBase
            {
                [ObservableProperty(PropertyAccess.Private)] int _hidden;
                [ObservableProperty(PropertyAccess.Protected)] int _available;
                public int Secret { private get; set; }
            }
            partial class Child : Parent
            {
                [DelegateCommand]
                [ObservesProperty("Hidden", "Available", "Secret")]
                void Go() { }
            }
            """);
        Assert.Equal(2, output.Diagnostics.Length);
        Assert.All(output.Diagnostics, d => Assert.Equal("PSG2004", d.Id));
        string command = Assert.Single(output.GeneratedSources, s => s.Source.Contains("GoCommand")).Source;
        Assert.Equal(1, command.Split(".ObservesProperty(").Length - 1);
        Assert.Contains("() => Available", command);
    }

    [Fact]
    public void Malformed_timeout_does_not_disable_sibling_commands()
    {
        GeneratorRunOutput output = GeneratorTestHarness.Run("""
            partial class Vm
            {
                [AsyncDelegateCommand(CancelAfterMicroseconds = Unknown)]
                System.Threading.Tasks.Task SaveAsync() => System.Threading.Tasks.Task.CompletedTask;
                [DelegateCommand] void Other() { }
                object Read() => OtherCommand;
            }
            """, expectedCompilerErrors: ["CS0103"]);
        Assert.Equal(new[] { "CS0103", "PSG1004" }, output.Diagnostics.Select(d => d.Id).Order());
        Assert.Contains("OtherCommand", Assert.Single(output.GeneratedSources).Source);
    }

    [Theory]
    [InlineData("Task<int>", false, true)]
    [InlineData("Task<int>", true, false)]
    [InlineData("ValueTask", true, false)]
    [InlineData("ValueTask<int>", true, false)]
    [InlineData("Task", true, true)]
    public void Async_return_matrix(string returnType, bool token, bool valid)
    {
        string parameters = token ? "System.Threading.CancellationToken token" : "";
        GeneratorRunOutput output = GeneratorTestHarness.Run($$"""
            partial class Vm
            {
                [DelegateCommand]
                System.Threading.Tasks.{{returnType}} Go({{parameters}}) => throw new System.Exception();
                [AsyncDelegateCommand]
                System.Threading.Tasks.{{returnType}} Save({{parameters}}) => throw new System.Exception();
            }
            """);
        Assert.Equal(valid ? 2 : 0, output.GeneratedSources.Length);
        Assert.Equal(valid ? Array.Empty<string>() : new[] { "PSG1001", "PSG1002" },
            output.Diagnostics.Select(d => d.Id).Order());
    }
}
