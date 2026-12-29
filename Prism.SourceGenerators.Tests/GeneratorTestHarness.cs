using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Prism.SourceGenerators;

namespace Prism.SourceGenerators.Tests;

internal static class GeneratorTestHarness
{
    internal enum HarnessRegionsApi
    {
        Both,
        Prism8Only,
        Prism9Only,
    }

    internal static string BuildStubs(
        bool hasAsyncDelegateCommand = true,
        HarnessRegionsApi regionsApi = HarnessRegionsApi.Both)
    {
        string asyncDelegateCommandStubs = hasAsyncDelegateCommand
            ? """
                public class AsyncDelegateCommand
                {
                    public void RaiseCanExecuteChanged() { }
                    public AsyncDelegateCommand(Func<Task> execute) { }
                    public AsyncDelegateCommand(Func<CancellationToken, Task> execute) { }
                    public AsyncDelegateCommand(Func<CancellationToken, Task> execute, Func<bool> canExecute) { }
                    public AsyncDelegateCommand(Func<Task> execute, Func<bool> canExecute) { }
                    public AsyncDelegateCommand EnableParallelExecution() => this;
                    public AsyncDelegateCommand CancelAfter(TimeSpan timeout) => this;
                    public AsyncDelegateCommand CancellationTokenSourceFactory(Func<CancellationToken> factory) => this;
                    public AsyncDelegateCommand Catch(Action<Exception> handler) => this;
                    public AsyncDelegateCommand Catch<TException>(Action<TException> handler) where TException : Exception => this;
                    public AsyncDelegateCommand ObservesProperty<T>(Func<T> propertyExpression) => this;
                }

                public class AsyncDelegateCommand<T>
                {
                    public void RaiseCanExecuteChanged() { }
                    public AsyncDelegateCommand(Func<T, Task> execute) { }
                    public AsyncDelegateCommand(Func<T, CancellationToken, Task> execute) { }
                    public AsyncDelegateCommand(Func<T, CancellationToken, Task> execute, Func<T, bool> canExecute) { }
                    public AsyncDelegateCommand(Func<T, Task> execute, Func<T, bool> canExecute) { }
                    public AsyncDelegateCommand<T> EnableParallelExecution() => this;
                    public AsyncDelegateCommand<T> CancelAfter(TimeSpan timeout) => this;
                    public AsyncDelegateCommand<T> CancellationTokenSourceFactory(Func<CancellationToken> factory) => this;
                    public AsyncDelegateCommand<T> Catch(Action<Exception> handler) => this;
                    public AsyncDelegateCommand<T> Catch<TException>(Action<TException> handler) where TException : Exception => this;
                    public AsyncDelegateCommand<T> ObservesProperty<TProperty>(Func<TProperty> propertyExpression) => this;
                }
                """
            : string.Empty;

        string prism9Regions = regionsApi is HarnessRegionsApi.Prism8Only
            ? string.Empty
            : """
            namespace Prism.Navigation.Regions
            {
                public sealed class NavigationContext
                {
                    public INavigationParameters Parameters { get; } = new NavigationParameters();
                }

                public interface INavigationParameters
                {
                    bool TryGetValue<T>(string key, out T value);
                }

                public sealed class NavigationParameters : INavigationParameters
                {
                    public bool TryGetValue<T>(string key, out T value) { value = default!; return false; }
                }

                public interface INavigationAware
                {
                    void OnNavigatedTo(NavigationContext navigationContext);
                    bool IsNavigationTarget(NavigationContext navigationContext);
                    void OnNavigatedFrom(NavigationContext navigationContext);
                }

                public interface IRegionManager
                {
                    void RequestNavigate(string regionName, string target);
                }
            }
            """;

        string prism8Regions = regionsApi is HarnessRegionsApi.Prism9Only
            ? string.Empty
            : """
            namespace Prism.Regions
            {
                public sealed class NavigationContext
                {
                    public INavigationParameters Parameters { get; } = new NavigationParameters();
                }

                public interface INavigationParameters
                {
                    bool TryGetValue<T>(string key, out T value);
                }

                public sealed class NavigationParameters : INavigationParameters
                {
                    public bool TryGetValue<T>(string key, out T value) { value = default!; return false; }
                }

                public interface INavigationAware
                {
                    void OnNavigatedTo(NavigationContext navigationContext);
                    bool IsNavigationTarget(NavigationContext navigationContext);
                    void OnNavigatedFrom(NavigationContext navigationContext);
                }

                public interface IRegionManager
                {
                    void RequestNavigate(string regionName, string target);
                }
            }
            """;

        return $$"""
            #nullable enable
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Prism.SourceGenerators;

            namespace Prism.Commands
            {
                public class DelegateCommand
                {
                    public void RaiseCanExecuteChanged() { }
                    public DelegateCommand(Action execute) { }
                    public DelegateCommand(Action execute, Func<bool> canExecute) { }
                    public DelegateCommand ObservesProperty<T>(Func<T> propertyExpression) => this;
                }

                public class DelegateCommand<T>
                {
                    public void RaiseCanExecuteChanged() { }
                    public DelegateCommand(Action<T> execute) { }
                    public DelegateCommand(Action<T> execute, Func<T, bool> canExecute) { }
                    public DelegateCommand<T> ObservesProperty<TProperty>(Func<TProperty> propertyExpression) => this;
                }
                {{asyncDelegateCommandStubs}}
            }

            namespace Prism.Mvvm
            {
                public abstract class BindableBase : System.ComponentModel.INotifyPropertyChanged
                {
                    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

                    protected bool SetProperty<T>(ref T storage, T value, string? propertyName = null)
                    {
                        if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(storage, value))
                        {
                            return false;
                        }

                        storage = value;
                        RaisePropertyChanged(propertyName);
                        return true;
                    }

                    protected bool SetProperty<T>(ref T storage, T value, Action? onChanged, string? propertyName = null)
                    {
                        if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(storage, value))
                        {
                            return false;
                        }

                        storage = value;
                        onChanged?.Invoke();
                        RaisePropertyChanged(propertyName);
                        return true;
                    }

                    protected void RaisePropertyChanged(string? propertyName = null) { }
                }
            }

            {{prism9Regions}}

            {{prism8Regions}}

            namespace Prism.Services.Dialogs
            {
                public interface IDialogParameters
                {
                    bool TryGetValue<T>(string key, out T value);
                }
                public interface IDialogResult { }

                public interface IDialogAware
                {
                    string Title { get; }
                    event System.Action<IDialogResult>? RequestClose;
                    bool CanCloseDialog();
                    void OnDialogClosed();
                    void OnDialogOpened(IDialogParameters parameters);
                }

                public interface IDialogService
                {
                    void ShowDialog(string name, IDialogParameters? parameters, System.Action<IDialogResult>? callback);
                }
            }

            namespace Prism.Services.Dialogs
            {
                public interface IDialogWindow { }
            }

            namespace Prism.Ioc
            {
                public static class RegistrationExtensions
                {
                    public static void RegisterForNavigation<TView, TViewModel>(this IContainerRegistry registry, string name) { }
                    public static void RegisterDialog<TView, TViewModel>(this IContainerRegistry registry, string name)
                        where TViewModel : Prism.Services.Dialogs.IDialogAware { }
                    public static void RegisterDialogWindow<TWindow>(this IContainerRegistry registry, string? name = null)
                        where TWindow : Prism.Services.Dialogs.IDialogWindow { }
                }
            }
            """;
    }

    internal static (CSharpCompilation Compilation, SyntaxTree Tree) CreateHarnessCompilation(
        string userSource,
        LanguageVersion languageVersion = LanguageVersion.Preview,
        bool hasAsyncDelegateCommand = true,
        HarnessRegionsApi regionsApi = HarnessRegionsApi.Both)
    {
        string stubs = BuildStubs(hasAsyncDelegateCommand, regionsApi);
        string source = "#nullable enable\nusing System; using System.Threading; using System.Threading.Tasks; using Prism.SourceGenerators;\n" + userSource;
        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(languageVersion);
        SyntaxTree syntaxTree = CSharpSyntaxTree.ParseText(source, parseOptions);

        CSharpCompilation compilation = CSharpCompilation.Create(
            assemblyName: "GeneratorTests",
            syntaxTrees: new[] { syntaxTree, CSharpSyntaxTree.ParseText(stubs, parseOptions, "PrismStubs.cs") },
            references: GetMetadataReferences(),
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        return (compilation, syntaxTree);
    }

    public static GeneratorRunOutput Run(
        string userSource,
        LanguageVersion languageVersion = LanguageVersion.Preview,
        bool hasAsyncDelegateCommand = true,
        HarnessRegionsApi regionsApi = HarnessRegionsApi.Both,
        string[]? expectedCompilerErrors = null)
    {
        (CSharpCompilation compilation, _) =
            CreateHarnessCompilation(userSource, languageVersion, hasAsyncDelegateCommand, regionsApi);

        CSharpParseOptions parseOptions = CSharpParseOptions.Default.WithLanguageVersion(languageVersion);

        IIncrementalGenerator[] generators =
        {
            new BindableValidatorGenerator(),
            new ObservablePropertyGenerator(),
            new PropertyChangingGenerator(),
            new DelegateCommandGenerator(),
            new BindableBaseGenerator(),
            new ContainerRegistryRegistrationGenerator(),
            new NavigationAwareGenerator(),
            new DialogAwareGenerator(),
            new RegionNavigationGenerator(),
            new DialogServiceCommandGenerator(),
        };

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: generators.Select(g => g.AsSourceGenerator()),
            parseOptions: parseOptions);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation outputCompilation, out _);

        ImmutableArray<Diagnostic> compilationErrors = outputCompilation
            .GetDiagnostics()
            .Where(static d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();

        GeneratorDriverRunResult runResult = driver.GetRunResult();
        foreach (GeneratorRunResult gr in runResult.Results)
        {
            if (gr.Exception is not null)
            {
                throw gr.Exception;
            }
        }

        string[] expected = expectedCompilerErrors ?? Array.Empty<string>();
        Xunit.Assert.True(
            compilationErrors.Select(d => d.Id).Order().SequenceEqual(expected.Order()),
            $"Expected compiler errors [{string.Join(", ", expected)}] but got:\n" +
            string.Join(Environment.NewLine, compilationErrors));

        var generatedSources = runResult.Results
            .SelectMany(static result => result.GeneratedSources)
            .OrderBy(static item => item.HintName, StringComparer.Ordinal)
            .Select(static item => new GeneratedSource(item.HintName, item.SourceText.ToString()))
            .ToImmutableArray();

        return new GeneratorRunOutput(
            generatedSources,
            runResult.Diagnostics.AddRange(compilationErrors));
    }

    public static string ToSnapshot(GeneratorRunOutput output)
    {
        StringBuilder sb = new();

        ImmutableArray<Diagnostic> diagnostics = output.Diagnostics
            .OrderBy(static d => d.Id, StringComparer.Ordinal)
            .ThenBy(static d => d.GetMessage(), StringComparer.Ordinal)
            .ToImmutableArray();

        sb.AppendLine("Diagnostics:");
        if (diagnostics.IsDefaultOrEmpty)
        {
            sb.AppendLine("  <none>");
        }
        else
        {
            foreach (Diagnostic diagnostic in diagnostics)
            {
                sb.AppendLine($"  {diagnostic.Id}: {diagnostic.GetMessage()}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("Generated Sources:");

        foreach (GeneratedSource source in output.GeneratedSources)
        {
            sb.AppendLine($"--- {source.HintName} ---");
            sb.AppendLine(source.Source.TrimEnd());
            sb.AppendLine();
        }

        return sb.ToString().TrimEnd();
    }

    internal static IEnumerable<MetadataReference> GetMetadataReferences()
    {
        string? trustedPlatformAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        if (string.IsNullOrWhiteSpace(trustedPlatformAssemblies))
        {
            throw new InvalidOperationException("TRUSTED_PLATFORM_ASSEMBLIES is unavailable.");
        }

        IEnumerable<MetadataReference> platform = trustedPlatformAssemblies
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(static path => Path.GetDirectoryName(path) == Path.GetDirectoryName(typeof(object).Assembly.Location))
            .Append(typeof(global::Prism.Ioc.IContainerRegistry).Assembly.Location)
            .Select(static path => MetadataReference.CreateFromFile(path));

        string mvvmCore = Path.Combine(AppContext.BaseDirectory, "MvvmAIO.Prism.Core.dll");
        if (!File.Exists(mvvmCore))
        {
            throw new InvalidOperationException($"Required test reference not found: {mvvmCore}");
        }

        return platform
            .Append(MetadataReference.CreateFromFile(mvvmCore));
    }
}

internal sealed record GeneratorRunOutput(
    ImmutableArray<GeneratedSource> GeneratedSources,
    ImmutableArray<Diagnostic> Diagnostics);

internal sealed record GeneratedSource(string HintName, string Source);
