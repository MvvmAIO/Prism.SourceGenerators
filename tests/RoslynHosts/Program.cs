using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Prism.SourceGenerators;

string band = args.Single();
Assembly compiler = typeof(CSharpCompilation).Assembly;
string compilerVersion = compiler.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
string expectedVersion = band switch
{
    "4001" => "4.0.1",
    "4031" => "4.3.1",
    "4120" => "4.12.0",
    "5000" => "5.0.0",
    _ => throw new ArgumentException(nameof(band))
};
Check(compilerVersion.StartsWith(expectedVersion, StringComparison.Ordinal), compilerVersion);
Console.WriteLine($"Compiler {compilerVersion}, runtime {Environment.Version}");

IIncrementalGenerator[] generators =
[
    new BindableBaseGenerator(), new BindableValidatorGenerator(), new PropertyChangingGenerator(),
    new ObservablePropertyGenerator(), new DelegateCommandGenerator(), new NavigationAwareGenerator(),
    new DialogAwareGenerator(), new RegionNavigationGenerator(), new DialogServiceCommandGenerator(),
    new ContainerRegistryRegistrationGenerator()
];

// Only framework and consumer references. The host also contains compiler and generator
// assemblies which must not influence symbol lookup in the consumer compilation.
var frameworkDir = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
    .Split(Path.PathSeparator)
    .Where(path => Path.GetDirectoryName(path) == frameworkDir)
    .Concat([
        typeof(ObservablePropertyAttribute).Assembly.Location,
        typeof(Prism.Mvvm.BindableBase).Assembly.Location,
        typeof(Prism.Commands.IAsyncCommand).Assembly.Location,
        typeof(Prism.Regions.IRegionManager).Assembly.Location,
        typeof(Avalonia.Controls.Window).Assembly.Location,
        typeof(Avalonia.AvaloniaObject).Assembly.Location
    ])
    .Distinct()
    .Select(path => MetadataReference.CreateFromFile(path))
    .ToArray();

Run("DynamicField", """
    [BindableBase] public partial class Vm
    {
        [ObservableProperty] private dynamic _item;
        private int changes;
        partial void OnItemChanged(dynamic value) => changes++;
        public static bool Run()
        {
            var vm = new Vm();
            vm.Item = 1;
            vm.Item = 1;
            vm.Item = 2;
            return vm.changes == 2 && object.Equals((object)vm.Item, 2);
        }
    }
    """, execute: true);

Run("ReservedNames", """
    [BindableBase] public partial class Vm
    {
        [ObservableProperty] private int _setProperty;
        [ObservableProperty] private int _count;
        [DelegateCommand(CommandName = "OnCountChanged")] private void Go() { }
    }
    """, expected: ["PSG5005", "PSG1003"]);

Run("RequiredOptions", """
    [RegisterForNavigation(ViewModelType = typeof(Vm))] public class View { }
    [RegisterDialog(ViewModelType = typeof(DialogVm))] public class Dialog { }
    [DialogAware] public partial class DialogVm : Prism.Mvvm.BindableBase { }
    public class Item { public string Key => "K"; }
    public partial class Vm : Prism.Mvvm.BindableBase
    {
        public Prism.Regions.IRegionManager RegionManager { get; }
        public Prism.Services.Dialogs.IDialogService DialogService { get; }
        [NavigateCommand(Region = "Main", Target = "View")] private void GoAsync() { }
        [ShowDialogCommand(Name = "Dialog")] private void OpenAsync() { }
        [NavigateOnChanged(Region = "Main", TargetMember = nameof(Item.Key))]
        [ObservableProperty] private Item _selected;
        public object[] Read() => new object[] { GoCommand, OpenCommand, Selected };
    }
    """);

Run("MissingOptions", """
    [RegisterForNavigation] public class View { }
    [RegisterDialog] public class Dialog { }
    public partial class Vm : Prism.Mvvm.BindableBase
    {
        public Prism.Regions.IRegionManager RegionManager { get; }
        public Prism.Services.Dialogs.IDialogService DialogService { get; }
        [NavigateCommand] private void Go() { }
        [ShowDialogCommand] private void Open() { }
        [NavigateOnChanged]
        [ObservableProperty] private string _selected;
    }
    """, expected: ["PSG4008", "PSG4008", "PSG7002", "PSG7002", "PSG7003", "PSG7005", "PSG7102"]);

Run("MultiNameof", """
    public partial class Vm : Prism.Mvvm.BindableBase
    {
        [ObservableProperty] private int _a;
        [ObservableProperty] private int _b;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(A), nameof(B))]
        [NotifyPropertyChangedFor(nameof(A))]
        [NotifyCanExecuteChangedFor(nameof(FirstCommand), nameof(SecondCommand))]
        [NotifyCanExecuteChangedFor(nameof(FirstCommand))]
        private int _input;
        [DelegateCommand] private void First() { }
        [DelegateCommand] private void Second() { }
        [DelegateCommand]
        [ObservesProperty(nameof(A), nameof(B))]
        [ObservesProperty(nameof(A))]
        private void Read() { }

        public static bool Run()
        {
            var vm = new Vm();
            var names = new System.Collections.Generic.List<string>();
            int first = 0, second = 0, observed = 0;
            vm.FirstCommand.CanExecuteChanged += (_, _) => first++;
            vm.SecondCommand.CanExecuteChanged += (_, _) => second++;
            vm.ReadCommand.CanExecuteChanged += (_, _) => observed++;
            vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);
            vm.Input = 1;
            return string.Join(",", names) == "Input,A,B" && first == 1 && second == 1 &&
                   observed == 2 && new Other().OkCommand.CanExecute();
        }
    }
    partial class Other { [DelegateCommand] public void Ok() { } }
    """, execute: true);

Run("SingleAndInvalid", """
    public partial class Vm : Prism.Mvvm.BindableBase
    {
        [ObservableProperty] private int _a;
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(A))]
        [NotifyPropertyChangedFor("not a property")]
        [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
        [NotifyCanExecuteChangedFor("not a command")]
        private int _input;
        [DelegateCommand] private void Save() { }
        [DelegateCommand]
        [ObservesProperty(nameof(A))]
        [ObservesProperty("not a property")]
        private void Read() { }
        public static bool Run()
        {
            var vm = new Vm();
            int refreshed = 0, observed = 0;
            vm.SaveCommand.CanExecuteChanged += (_, _) => refreshed++;
            vm.ReadCommand.CanExecuteChanged += (_, _) => observed++;
            vm.Input = 1;
            return refreshed == 1 && observed == 1 && new Other().OkCommand.CanExecute();
        }
    }
    partial class Other { [DelegateCommand] public void Ok() { } }
    """, expected: ["PSG2004", "PSG2005", "PSG5006"], execute: true);

Run("NullParams", """
    public partial class Vm : Prism.Mvvm.BindableBase
    {
        [ObservableProperty] private int _a;
        [ObservableProperty]
        [NotifyPropertyChangedFor("A", null)]
        [NotifyCanExecuteChangedFor("SaveCommand", null)]
        private int _input;
        [DelegateCommand] private void Save() { }
        [DelegateCommand]
        [ObservesProperty("A", null)]
        private void Read() { }
        public static bool Run()
        {
            var vm = new Vm();
            int refreshed = 0, observed = 0;
            vm.SaveCommand.CanExecuteChanged += (_, _) => refreshed++;
            vm.ReadCommand.CanExecuteChanged += (_, _) => observed++;
            vm.Input = 1;
            return refreshed == 1 && observed == 1;
        }
    }
    """, execute: true);

Run("DuplicateCommands", """
    public partial class Vm
    {
        [DelegateCommand] private void Save() { }
        [DelegateCommand] private void Save(string value) { }
        [DelegateCommand] private void Ok() { }
        public static bool Run() => new Vm().OkCommand.CanExecute() && new Other().SaveCommand.CanExecute();
    }
    partial class Other { [DelegateCommand] public void Save() { } }
    """, expected: ["PSG1003", "PSG1003"], execute: true);

Run("Split", """
    [BindableBase] public partial class Vm { [ObservableProperty] private int _age; }
    """, other: """
    public partial class Vm
    {
        public static bool Run() => new Vm { Age = 5 }.Age == 5;
    }
    """, execute: true);

Run("Hints", """
    [BindableBase] public partial class ABC { }
    [BindableBase] public partial class Abc { }
    [BindableBase] public partial class Model<T> { }
    [BindableBase] public partial class Model_1 { }
    public partial record struct Holder<T>
    {
        [BindableBase] public partial class Model { }
    }
    public partial record class Root
    {
        [BindableBase] public partial class Model { }
    }
    public class Vm
    {
        public static bool Run()
        {
            System.ComponentModel.INotifyPropertyChanged[] items = {
                new ABC(), new Abc(), new Model<int>(), new Model_1(),
                new Holder<int>.Model(), new Root.Model()
            };
            return items.Length == 6;
        }
    }
    """, execute: true);

Run("MemberHints", """
    public partial class Vm : Prism.Mvvm.BindableBase
    {
        [ObservableProperty] private int _URL;
        [ObservableProperty] private int _url;
        [DelegateCommand] private void ExportCSV() { URL++; }
        [DelegateCommand] private void ExportCsv() { Url += 2; }
        public static bool Run()
        {
            var vm = new Vm();
            vm.ExportCSVCommand.Execute();
            vm.ExportCsvCommand.Execute();
            return vm.URL == 1 && vm.Url == 2;
        }
    }
    """, execute: true);

Run("LegacyBackingFields", """
    public partial class Vm
    {
        [DelegateCommand] private void Read() { }
        [DelegateCommand] private void read() { }
        [DelegateCommand] private void Other() { }
        public static bool Run() => new Vm().OtherCommand.CanExecute();
    }
    """, expected: ["PSG1003", "PSG1003"], execute: true);

Run("Escaping", """
    namespace @namespace.@event
    {
        [BindableBase] public partial class @class
        {
            [ObservableProperty] private int _1age = 17;
            public int Seed => _1age;
            [ObservableProperty] private int _age;
            [DelegateCommand] private void @return() { }
        }
    }
    public class Vm
    {
        public static bool Run()
        {
            var v = new @namespace.@event.@class { Age = 1 };
            return v.Age == 1 && v.returnCommand.CanExecute();
        }
    }
    """, expected: ["PSG5005"], execute: true);

Run("Legacy", """
    [BindableBase] public partial class Vm
    {
        [ObservableProperty] private int _age;
        [DelegateCommand] private void Save() { Age = 2; }
        public static bool Run()
        {
            var vm = new Vm();
            vm.SaveCommand.Execute();
            return vm.Age == 2;
        }
    }
    """, language: LanguageVersion.CSharp7_3, execute: true);

Run("MethodGroups", """
    class Base : Prism.Mvvm.BindableBase
    {
        protected bool CanRun(object x) => true;
        protected void Handle(System.Exception ex) { }
    }
    partial class Vm : Base
    {
        [AsyncDelegateCommand(CanExecute = nameof(CanRun), Catch = nameof(Handle), CancelAfterMicroseconds = 200.5)]
        private System.Threading.Tasks.Task Save(string x) => System.Threading.Tasks.Task.CompletedTask;
        private System.Threading.Tasks.Task Save(string x, System.Threading.CancellationToken ct) => throw new System.Exception();
        public static bool Run()
        {
            var vm = new Vm();
            vm.SaveCommand.Execute("x").GetAwaiter().GetResult();
            return vm.SaveCommand.CanExecute("x");
        }
    }
    """, execute: true);

if (band is "4120" or "5000")
{
    Run("StablePartial", """
        public partial class Vm : Prism.Mvvm.BindableBase
        {
            [ObservableProperty] public partial int Age { get; set; }
            public static bool Run() => new Vm { Age = 3 }.Age == 3;
        }
        """, language: (LanguageVersion)1300, execute: true);
}

void Run(string test, string source, string? other = null, string[]? expected = null,
    LanguageVersion language = LanguageVersion.CSharp10, bool execute = false)
{
    CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(language);
    var trees = new List<SyntaxTree>
    {
        CSharpSyntaxTree.ParseText("using Prism.SourceGenerators;\n" + source, options, "Consumer.cs")
    };
    if (other is not null)
        trees.Add(CSharpSyntaxTree.ParseText(other, options, "Other.cs"));

    CSharpCompilation input = CSharpCompilation.Create(test, trees, references,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    GeneratorDriver driver = CSharpGeneratorDriver.Create(
        generators.Select(g => g.AsSourceGenerator()), parseOptions: options);
    driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
    var result = driver.GetRunResult();

    Check(diagnostics.Select(d => d.Id).Order().SequenceEqual((expected ?? []).Order()),
        test + ": unexpected diagnostics " + string.Join(Environment.NewLine, diagnostics));
    foreach (var diagnostic in diagnostics)
    {
        var expectedSeverity = diagnostic.Id is "PSG2004" or "PSG2005" or "PSG4002" or "PSG5006"
            ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error;
        Check(diagnostic.Location.IsInSource && diagnostic.Severity == expectedSeverity &&
            !string.IsNullOrWhiteSpace(diagnostic.GetMessage()), diagnostic.ToString());
    }
    Check(result.Results.All(r => r.Exception is null), test + ": generator exception");
    using var stream = new MemoryStream();
    var emitted = output.Emit(stream);
    Check(emitted.Success, test + ": " + string.Join(Environment.NewLine, emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
    var warnings = emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning).Select(d => d.Id).Distinct();
    if (execute)
    {
        stream.Position = 0;
        var assembly = AssemblyLoadContext.Default.LoadFromStream(stream);
        Check((bool)assembly.GetType("Vm")!.GetMethod("Run")!.Invoke(null, null)!, test + ": runtime failure");
    }

    Console.WriteLine($"{test} language={language} generated={result.GeneratedTrees.Length} diagnostics=[{string.Join(",", diagnostics.Select(d => d.Id))}] emit=true executed={execute} warnings=[{string.Join(",", warnings)}]");
}

static void Check(bool condition, string reason)
{
    if (!condition)
        throw new InvalidOperationException(reason);
}
