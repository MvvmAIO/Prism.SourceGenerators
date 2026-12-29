using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Prism.SourceGenerators.Integration.Tests;

public sealed class ObservableRegressionTests
{
    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(static path => MetadataReference.CreateFromFile(path)).ToArray();

    private static CSharpCompilation Compile(string source, LanguageVersion version = LanguageVersion.CSharp13)
        => CSharpCompilation.Create(
            "Observable" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText("using Prism.SourceGenerators;\n" + source, new CSharpParseOptions(version))],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static Compilation Generate(CSharpCompilation input, params string[] expectedDiagnostics)
        => Generate(input, false, expectedDiagnostics);

    private static Compilation Generate(CSharpCompilation input, bool includeServices, params string[] expectedDiagnostics)
    {
        IIncrementalGenerator[] generators =
        [
            new BindableBaseGenerator(), new BindableValidatorGenerator(), new PropertyChangingGenerator(),
            new ObservablePropertyGenerator(), new DelegateCommandGenerator(),
        ];
        if (includeServices)
            generators = [.. generators, new RegionNavigationGenerator(), new DialogServiceCommandGenerator()];
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators.Select(static g => g.AsSourceGenerator()),
            parseOptions: (CSharpParseOptions)input.SyntaxTrees[0].Options);
        driver.RunGeneratorsAndUpdateCompilation(input, out Compilation output, out ImmutableArray<Diagnostic> diagnostics);
        Assert.DoesNotContain(diagnostics, d => d.Id == "CS8785");
        Assert.Equal(expectedDiagnostics.OrderBy(id => id), diagnostics.Select(d => d.Id).OrderBy(id => id));
        Assert.All(diagnostics, d => Assert.True(d.Location.IsInSource));
        return output;
    }

    private static object Execute(Compilation output)
    {
        using var stream = new MemoryStream();
        var result = output.Emit(stream);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return Assembly.Load(stream.ToArray()).GetType("Vm")!.GetMethod("Run")!.Invoke(null, null)!;
    }

    [Theory]
    [InlineData(LanguageVersion.CSharp13)]
    [InlineData(LanguageVersion.Preview)]
    public void Partial_definition_keeps_attributes_and_accessor_contracts_once(LanguageVersion language)
    {
        var input = Compile("""
            using System.ComponentModel.DataAnnotations;
            using System.Text.Json.Serialization;
            [BindableBase] public partial class Vm
            {
                [ObservableProperty, Required, JsonIgnore, NavigateOnChanged(Region = "R", TargetMember = "Length")]
                public virtual required partial string Name { private get; init; }
                [ObservableProperty]
                public partial int Count { get; private set; }
                public static string Run()
                {
                    var vm = new Vm { Name = "one", Count = 2 };
                    var property = typeof(Vm).GetProperty(nameof(Name));
                    return $"{vm.Name}:{vm.Count}:{property.GetCustomAttributes(typeof(RequiredAttribute), false).Length}:{property.GetCustomAttributes(typeof(JsonIgnoreAttribute), false).Length}:{property.GetCustomAttributes(typeof(NavigateOnChangedAttribute), false).Length}";
                }
            }
            """, language);
        Assert.Equal("one:2:1:1:1", Execute(Generate(input)));
    }

    [Fact]
    public void CSharp13_initializer_is_diagnosed_at_definition()
    {
        var input = Compile("""
            [BindableBase] public partial class Vm
            {
                [ObservableProperty] public partial int Count { get; set; } = 42;
            }
            """);
        var output = Generate(input, "PSG5002");
        // The compiler rejects the defining declaration itself. The generator adds
        // a targeted diagnostic without introducing further C# errors.
        var token = TestContext.Current.CancellationToken;
        string[] Errors(Compilation compilation) => compilation.GetDiagnostics(token)
            .Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id).OrderBy(id => id).ToArray();
        Assert.Equal(["CS8050", "CS9248"], Errors(input));
        Assert.Equal(Errors(input), Errors(output));
    }

    [Fact]
    public void Field_metadata_round_trips_constants_typeof_and_enum_aliases()
    {
        var input = Compile("""
            using System;
            using System.ComponentModel;
            using X = System.DayOfWeek;
            using Text = MyConstants;
            public static class MyConstants { public const string Name = "from-alias"; }
            [BindableBase] public partial class Vm
            {
                [ObservableProperty, NonSerialized, Description(Text.Name), DefaultValue(X.Sunday)]
                [field: Obsolete]
                [property: TypeConverter(typeof(X))]
                private int _age;
                public static string Run()
                {
                    var p = typeof(Vm).GetProperty(nameof(Age));
                    var converter = (TypeConverterAttribute)Attribute.GetCustomAttribute(p, typeof(TypeConverterAttribute));
                    var description = (DescriptionAttribute)Attribute.GetCustomAttribute(p, typeof(DescriptionAttribute));
                    var value = (DefaultValueAttribute)Attribute.GetCustomAttribute(p, typeof(DefaultValueAttribute));
                    return $"{description.Description}:{value.Value}:{converter.ConverterTypeName == typeof(X).AssemblyQualifiedName}:{p.IsDefined(typeof(ObsoleteAttribute), false)}";
                }
            }
            """);
        Assert.Equal("from-alias:Sunday:True:False", Execute(Generate(input)));
    }

    [Fact]
    public void Field_storage_and_access_match_the_source_after_rebinding()
    {
        var input = Compile("""
            [BindableBase] public partial class Vm
            {
                [ObservableProperty] private int field = 1;
                [ObservableProperty] private int value = 2;
                [ObservableProperty] private int oldValue = 3;
                [ObservableProperty(PropertyAccess.Public, PropertyAccess = PropertyAccess.Private)] private int _age;
                public static string Run()
                {
                    var vm = new Vm { Field = 10, Value = 20, OldValue = 30, Age = 40 };
                    return $"{vm.field}:{vm.value}:{vm.oldValue}:{vm._age}:{typeof(Vm).GetProperty(nameof(Age)) == null}";
                }
            }
            """, LanguageVersion.Preview);
        Assert.Equal("10:20:30:40:True", Execute(Generate(input)));
    }

    [Fact]
    public void Own_alias_attribute_controls_access_even_with_global_core()
    {
        var other = CSharpCompilation.Create("Other", [
            CSharpSyntaxTree.ParseText("""
                namespace Prism.SourceGenerators
                {
                    public class ObservablePropertyAttribute : System.Attribute { public int PropertyAccess { get; set; } }
                }
                """, cancellationToken: TestContext.Current.CancellationToken)
        ], References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var input = Compile("""
            [BindableBase] public partial class Vm {}
            """).AddReferences(other.ToMetadataReference(aliases: ["other"])).AddSyntaxTrees(
                CSharpSyntaxTree.ParseText("""
                    extern alias other;
                    public partial class Vm
                    {
                        [other::Prism.SourceGenerators.ObservableProperty(PropertyAccess = 3)] int _age;
                    }
                    """, new CSharpParseOptions(LanguageVersion.CSharp13), cancellationToken: TestContext.Current.CancellationToken));
        var output = Generate(input);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(Accessibility.Private, Assert.Single(output.GetTypeByMetadataName("Vm")!.GetMembers("Age")).DeclaredAccessibility);
    }

    [Fact]
    public void Invalid_and_duplicate_names_do_not_discard_other_types()
    {
        var input = Compile("""
            [BindableBase] partial class Bad
            {
                [ObservableProperty] int _age, age;
                [ObservableProperty] int _1age;
            }
            [BindableBase] public partial class Vm
            {
                [ObservableProperty] int _score;
                public static int Run() => new Vm { Score = 1 }.Score;
            }
            """);
        Assert.Equal(1, Execute(Generate(input, "PSG5005", "PSG5005", "PSG5005")));
    }

    [Fact]
    public void Inherited_commands_and_repeated_names_are_resolved_once()
    {
        var input = Compile("""
            [BindableBase] public partial class Parent
            {
                [DelegateCommand(CommandName = "First")]
                private void A() { }
                [DelegateCommand(CommandName = "Second")]
                private void B() { }
            }
            public partial class Vm : Parent
            {
                [ObservableProperty, NotifyPropertyChangedFor(nameof(A), nameof(B), nameof(A))]
                [NotifyCanExecuteChangedFor(nameof(First), nameof(Second), nameof(First))]
                int _score;
                [ObservableProperty] int _a;
                [ObservableProperty] int _b;
                public static string Run()
                {
                    var vm = new Vm();
                    var events = "";
                    vm.First.CanExecuteChanged += (_, _) => events += "1";
                    vm.Second.CanExecuteChanged += (_, _) => events += "2";
                    vm.PropertyChanged += (_, e) => events += e.PropertyName;
                    vm.Score++;
                    return events;
                }
            }
            """);
        Assert.Equal("ScoreAB12", Execute(Generate(input)));
    }

    [Fact]
    public void Invalid_notify_target_does_not_produce_invalid_CSharp()
    {
        var input = Compile("""
            [BindableBase] public partial class Vm
            {
                [ObservableProperty, NotifyPropertyChangedFor("not a name"), NotifyCanExecuteChangedFor("Missing")]
                int _score;
                public static int Run() => new Vm { Score = 1 }.Score;
            }
            """);
        Assert.Equal(1, Execute(Generate(input, "PSG5006", "PSG2005")));
    }

    [Fact]
    public void Rejected_write_notifies_neither_dependencies_nor_commands()
    {
        var input = Compile("""
            public partial class Vm : Prism.Mvvm.BindableBase
            {
                [ObservableProperty, NotifyPropertyChangedFor(nameof(Other)), NotifyCanExecuteChangedFor(nameof(SaveCommand))]
                int _score;
                public int Other => Score;
                [DelegateCommand] void Save() {}
                protected override bool SetProperty<T>(ref T storage, T value, System.Action onChanged, string propertyName = null) => false;
                public static string Run()
                {
                    var vm = new Vm();
                    var events = "";
                    vm.PropertyChanged += (_, e) => events += e.PropertyName;
                    vm.SaveCommand.CanExecuteChanged += (_, _) => events += "refresh";
                    vm.Score = 7;
                    return events + vm.Score;
                }
            }
            """);
        Assert.Equal("0", Execute(Generate(input)));
    }

    [Fact]
    public void Reentrant_write_validates_final_storage_and_refreshes_commands_after_validation()
    {
        var input = Compile("""
            using System.ComponentModel.DataAnnotations;
            public partial class Vm : BindableValidator
            {
                [Required, ObservableProperty, NotifyDataErrorInfo, NotifyCanExecuteChangedFor(nameof(SaveCommand))]
                string _name = "start";
                bool repair;
                partial void OnNameChanged(string value)
                {
                    if (repair && value == "") Name = "valid";
                }
                [DelegateCommand(CanExecute = nameof(CanSave))] void Save() {}
                bool CanSave() => !HasErrors;
                public static string Run()
                {
                    var vm = new Vm();
                    var events = "";
                    vm.SaveCommand.CanExecuteChanged += (_, _) => events += vm.SaveCommand.CanExecute() ? "Y" : "N";
                    vm.Name = "";
                    vm.Name = "changed";
                    vm.repair = true;
                    vm.Name = "";
                    return $"{events}:{vm.Name}:{vm.HasErrors}";
                }
            }
            """);
        Assert.Equal("NYYY:valid:False", Execute(Generate(input)));
    }

    [Fact]
    public void Private_properties_skip_DataAnnotations_and_report_the_target()
    {
        var input = Compile("""
            using System.ComponentModel.DataAnnotations;
            public partial class Vm : BindableValidator
            {
                [ObservableProperty(PropertyAccess.Private), Required, NotifyDataErrorInfo] string _secret = "a";
                [ObservableProperty, Required, NotifyDataErrorInfo] internal partial string Secret2 { get; set; }
                public static string Run()
                {
                    var vm = new Vm { Secret = "", Secret2 = "" };
                    return vm.Secret + vm.Secret2 + vm.HasErrors;
                }
            }
            """);
        Assert.Equal("False", Execute(Generate(input, "PSG5003", "PSG5003")));
    }

    [Fact]
    public void Generated_parent_supplies_validation_but_does_not_propagate_the_class_marker()
    {
        var input = Compile("""
            using System.ComponentModel.DataAnnotations;
            [BindableValidator, NotifyDataErrorInfo] public partial class Parent
            {
                [ObservableProperty, Required] string _parentName = "ok";
            }
            public partial class Vm : Parent
            {
                [ObservableProperty, Required, NotifyDataErrorInfo] string _name = "ok";
                [ObservableProperty, Required] string _extra = "ok";
                public static string Run()
                {
                    var vm = new Vm { Extra = "" };
                    bool before = vm.HasErrors;
                    vm.Name = "";
                    return $"{before}:{vm.HasErrors}";
                }
            }
            """);
        Assert.Equal("False:True", Execute(Generate(input)));
    }

    [Theory]
    [InlineData(": BindableValidator", "")]
    [InlineData(": Prism.Mvvm.BindableBase", "[BindableValidator]")]
    [InlineData(": object", "[BindableValidator]")]
    [InlineData(": Unrelated", "[BindableValidator]")]
    public void Full_validation_commits_before_reentrant_clear_and_exposes_stable_snapshots(string baseType, string marker)
    {
        var input = Compile($$"""
            using System;
            using System.Collections;
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;
            public class Unrelated {}
            {{marker}} public partial class Vm {{baseType}}, IValidatableObject
            {
                [Required] public string A { get; set; } = "";
                [Required] public string B { get; set; } = "";
                public string LastMember { get; private set; }
                public IEnumerable<ValidationResult> Validate(ValidationContext context)
                {
                    LastMember = context.MemberName;
                    yield return new ValidationResult("entity");
                }
                static int Count(IEnumerable values)
                {
                    int count = 0;
                    foreach (var value in values) count++;
                    return count;
                }
                public static string Run()
                {
                    var vm = new Vm();
                    var events = "";
                    bool clear = true;
                    vm.ErrorsChanged += (_, e) =>
                    {
                        if (vm.HasErrors != (Count(vm.GetErrors(null)) != 0)) throw new Exception("Inconsistent state");
                        events += vm.HasErrors ? "+" : "-";
                        if (clear) { clear = false; vm.ClearAllErrors(); }
                    };
                    vm.ValidateAllProperties();
                    if (vm.HasErrors || Count(vm.GetErrors(null)) != 0) throw new Exception("Clear failed");
                    string first = events;
                    vm.ValidateAllProperties();
                    var all = vm.GetErrors(null);
                    var property = vm.GetErrors(nameof(A));
                    if (property is IList mutable && !mutable.IsReadOnly) mutable.Clear();
                    if (Count(vm.GetErrors(nameof(A))) != 1) throw new Exception("Caller mutated validation state");
                    vm.A = vm.B = "ok";
                    vm.ValidateProperty(vm.A, nameof(A));
                    vm.ValidateAllProperties();
                    vm.ValidateAllProperties();
                    var entity = Count(vm.GetErrors(null));
                    vm.ClearErrors("");
                    return $"{first}:{Count(all)}:{Count(property)}:{vm.LastMember ?? "none"}:{entity}:{vm.HasErrors}";
                }
            }
            """);
        Assert.Equal("+--:2:1:none:1:False", Execute(Generate(input)));
    }

    [Theory]
    [InlineData(": BindableValidator", "")]
    [InlineData(": Prism.Mvvm.BindableBase", "[BindableValidator]")]
    [InlineData(": object", "[BindableValidator]")]
    public void Reentrant_single_property_clear_preserves_notifications_for_other_properties(string baseType, string marker)
    {
        var input = Compile($$"""
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;
            {{marker}} public partial class Vm {{baseType}}
            {
                [Required] public string A { get; set; } = "";
                [Required] public string B { get; set; } = "";
                public static bool Run()
                {
                    var vm = new Vm();
                    var names = new HashSet<string>();
                    bool first = true;
                    vm.ErrorsChanged += (_, e) =>
                    {
                        names.Add(e.PropertyName);
                        if (first)
                        {
                            first = false;
                            vm.ClearErrors(e.PropertyName);
                        }
                    };
                    vm.ValidateAllProperties();
                    return vm.HasErrors && names.SetEquals(new[] { "A", "B" });
                }
            }
            """);
        Assert.Equal(true, Execute(Generate(input)));
    }

    [Theory]
    [InlineData(": BindableValidator", "")]
    [InlineData(": Prism.Mvvm.BindableBase", "[BindableValidator]")]
    [InlineData(": object", "[BindableValidator]")]
    public void Reentrant_successful_validation_keeps_pending_HasErrors_notification(string baseType, string marker)
    {
        var input = Compile($$"""
            using System.ComponentModel.DataAnnotations;
            {{marker}} public partial class Vm {{baseType}}
            {
                [Required] public string A { get; set; } = "";
                public static string Run()
                {
                    var vm = new Vm();
                    vm.ValidateAllProperties();
                    vm.A = "valid";
                    string changes = "";
                    vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(HasErrors)) changes += vm.HasErrors; };
                    vm.ErrorsChanged += (_, e) => vm.ValidateAllProperties();
                    vm.ClearAllErrors();
                    return changes;
                }
            }
            """);
        Assert.Equal("False", Execute(Generate(input)));
    }

    [Fact]
    public void Core_class_level_validator_receives_services_and_items_without_stale_member_names()
    {
        var input = Compile("""
            using System;
            using System.Collections;
            using System.Collections.Generic;
            using System.ComponentModel.DataAnnotations;
            public class RuleAttribute : ValidationAttribute
            {
                protected override ValidationResult IsValid(object value, ValidationContext context)
                {
                    var message = $"{context.MemberName ?? "none"}/{context.Items["key"]}/{context.GetService(typeof(string))}";
                    return new ValidationResult(message);
                }
            }
            [Rule] public class Vm : BindableValidator
            {
                private class Provider : IServiceProvider
                {
                    public object GetService(Type t) => t == typeof(string) ? "service" : null;
                }
                public Vm() : base(new Provider(), new Dictionary<object, object> { ["key"] = "item" }) {}
                public string A { get; set; }
                public static string Run()
                {
                    var vm = new Vm();
                    vm.ValidateProperty("pass", nameof(A));
                    vm.ValidateAllProperties();
                    foreach (ValidationResult result in vm.GetErrors(null)) return result.ErrorMessage;
                    return "missing";
                }
            }
            """);
        Assert.Equal("none/item/service", Execute(Generate(input)));
    }

    [Theory]
    [InlineData("[BindableBase]")]
    [InlineData("")]
    public void Parent_and_child_share_event_channels(string childMarker)
    {
        var input = Compile($$"""
            using System.ComponentModel;
            [BindableBase] public partial class Parent { [ObservableProperty] int _first; }
            {{childMarker}} public partial class Vm : Parent
            {
                [ObservableProperty] int _second;
                public static string Run()
                {
                    var vm = new Vm();
                    var events = "";
                    ((INotifyPropertyChanging)vm).PropertyChanging += (_, e) => events += "-" + e.PropertyName;
                    ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => events += "+" + e.PropertyName;
                    vm.First = 1;
                    vm.Second = 2;
                    return events;
                }
            }
            """);
        Assert.Equal("-First+First-Second+Second", Execute(Generate(input)));
    }

    [Theory]
    [InlineData("[BindableBase]", "", "class")]
    [InlineData("[BindableBase]", ": BindableValidator", "class")]
    [InlineData("[BindableValidator]", ": object", "class")]
    [InlineData("[BindableValidator]", "", "record class")]
    [InlineData("[BindableBase]", "", "record class")]
    [InlineData("", ": Prism.Mvvm.BindableBase", "class")]
    public void Sealed_types_have_working_event_helpers(string marker, string parent, string kind)
    {
        var input = Compile($$"""
            using System.ComponentModel;
            {{marker}} public sealed partial {{kind}} Vm {{parent}}
            {
                [ObservableProperty] int _value;
                public static string Run()
                {
                    var vm = new Vm();
                    var events = "";
                    ((INotifyPropertyChanging)vm).PropertyChanging += (_, e) => events += "-" + e.PropertyName;
                    ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => events += "+" + e.PropertyName;
                    vm.Value = 1;
                    return events;
                }
            }
            """);
        Assert.Equal("-Value+Value", Execute(Generate(input)));
    }

    [Fact]
    public void Handwritten_events_are_reused_when_the_helpers_are_absent()
    {
        var input = Compile("""
            using System.ComponentModel;
            [BindableBase] public partial class Vm : INotifyPropertyChanging
            {
                public event PropertyChangedEventHandler PropertyChanged;
                public event PropertyChangingEventHandler PropertyChanging;
                [ObservableProperty] int _count;
                public static string Run()
                {
                    var vm = new Vm();
                    string events = "";
                    vm.PropertyChanging += (_, e) => events += "-" + e.PropertyName;
                    vm.PropertyChanged += (_, e) => events += "+" + e.PropertyName;
                    vm.Count = 1;
                    return events;
                }
            }
            """);
        Assert.Equal("-Count+Count", Execute(Generate(input)));
    }

    [Fact]
    public void Implementing_an_interface_does_not_imply_SetProperty_or_ValidateProperty()
    {
        var input = Compile("""
            using System;
            using System.ComponentModel;
            public class Parent : INotifyPropertyChanged, INotifyDataErrorInfo
            {
                public event PropertyChangedEventHandler PropertyChanged;
                public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;
                public bool HasErrors => false;
                public System.Collections.IEnumerable GetErrors(string name) => Array.Empty<object>();
            }
            [BindableValidator] public partial class Vm : Parent
            {
                [ObservableProperty, NotifyDataErrorInfo] string _name;
                public static int Run() => 1;
            }
            """);
        Assert.Equal(1, Execute(Generate(input, "PSG5004")));
    }

    [Fact]
    public void Changing_output_is_local_to_the_edited_type()
    {
        var token = TestContext.Current.CancellationToken;
        var input = Compile("partial class Original : Prism.Mvvm.BindableBase { [ObservableProperty] int _a; }");
        var original = input.SyntaxTrees.Single();
        input = input.AddSyntaxTrees(Enumerable.Range(0, 24).Select(i =>
            CSharpSyntaxTree.ParseText($$"""
                using Prism.SourceGenerators;
                partial class Vm{{i}} : Prism.Mvvm.BindableBase { [ObservableProperty] int _a, _b; }
                """, (CSharpParseOptions)original.Options, cancellationToken: token)));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new PropertyChangingGenerator().AsSourceGenerator()],
            parseOptions: (CSharpParseOptions)original.Options,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        driver = driver.RunGenerators(input, token);
        Assert.Equal(25, driver.GetRunResult().GeneratedTrees.Length);
        var replacement = CSharpSyntaxTree.ParseText(original.ToString().Replace("Original", "Edited"),
            (CSharpParseOptions)original.Options, cancellationToken: token);
        driver = driver.RunGenerators(input.ReplaceSyntaxTree(original, replacement), token);
        var result = Assert.Single(driver.GetRunResult().Results);
        Assert.Empty(result.Diagnostics);
        var outputs = result.TrackedOutputSteps.Values.SelectMany(steps => steps).SelectMany(step => step.Outputs).ToArray();
        Assert.Equal(24, outputs.Count(o => o.Reason == IncrementalStepRunReason.Cached));
        Assert.Single(outputs, o => o.Reason == IncrementalStepRunReason.Modified);
        Assert.Equal(25, result.GeneratedSources.Length);
    }

    [Theory]
    [InlineData(": object")]
    [InlineData(": Prism.Mvvm.BindableBase")]
    public void Inline_validation_compiles_without_nullable_or_global_imports(string parent)
    {
        var input = Compile($$"""
            using System.ComponentModel.DataAnnotations;
            [BindableValidator] public partial class Vm {{parent}}
            {
                [ObservableProperty, Required, NotifyDataErrorInfo] string _name = "ok";
                public static bool Run() => new Vm { Name = "" }.HasErrors;
            }
            """, LanguageVersion.CSharp7_3);
        Assert.Equal(true, Execute(Generate(input)));
    }

    [Fact]
    public void Inherited_event_only_interfaces_need_concrete_helpers()
    {
        var input = Compile("""
            using System;
            using System.ComponentModel;
            public class Parent : Prism.Mvvm.BindableBase, INotifyPropertyChanging
            {
                public event PropertyChangingEventHandler PropertyChanging;
            }
            public partial class Vm : Parent
            {
                [ObservableProperty] string _name;
                public static int Run() => 1;
            }
            """);
        Assert.Equal(1, Execute(Generate(input, "PSG5004")));
    }

    [Fact]
    public void Data_error_interface_does_not_supply_a_validation_method()
    {
        var input = Compile("""
            using System;
            using System.ComponentModel;
            public class Parent : Prism.Mvvm.BindableBase, INotifyDataErrorInfo
            {
                public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;
                public bool HasErrors => false;
                public System.Collections.IEnumerable GetErrors(string name) => Array.Empty<object>();
            }
            [BindableValidator] public partial class Vm : Parent
            {
                [ObservableProperty, NotifyDataErrorInfo] string _name;
                public static int Run() => 1;
            }
            """);
        Assert.Equal(1, Execute(Generate(input, "PSG5004")));
    }

    [Fact]
    public void Inline_validation_cannot_raise_an_inherited_event_without_helpers()
    {
        var input = Compile("""
            using System.ComponentModel;
            public class Parent : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler PropertyChanged;
            }
            [BindableValidator] public partial class Vm : Parent
            {
                public static int Run() => 1;
            }
            """);
        Assert.Equal(1, Execute(Generate(input, "PSG5004")));
    }

    [Theory]
    [InlineData(LanguageVersion.CSharp13)]
    [InlineData(LanguageVersion.Preview)]
    public void Explicit_field_attribute_on_partial_property_targets_storage_only(LanguageVersion version)
    {
        var input = Compile("""
            using System;
            [BindableBase] public partial class Vm
            {
                [ObservableProperty]
                [field: NonSerialized]
                public partial int Score { get; set; }
                public static int Run()
                {
                    var type = typeof(Vm);
                    int count = 0;
                    foreach (var field in type.GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance))
                        if (field.IsDefined(typeof(NonSerializedAttribute), false)) count++;
                    if (type.GetProperty(nameof(Score)).IsDefined(typeof(NonSerializedAttribute), false)) return -1;
                    return count;
                }
            }
            """, version);
        Assert.Equal(1, Execute(Generate(input)));
    }

    [Fact]
    public void Forwarded_constants_keep_their_runtime_types()
    {
        var input = Compile("""
            using System;
            using System.ComponentModel;
            [BindableBase] public partial class Vm
            {
                [ObservableProperty, DefaultValue(double.NaN)] double _number;
                [ObservableProperty, DefaultValue((byte)1)] byte _index;
                public static string Run()
                {
                    object Read(string name) => ((DefaultValueAttribute)Attribute.GetCustomAttribute(
                        typeof(Vm).GetProperty(name), typeof(DefaultValueAttribute))).Value;
                    return $"{double.IsNaN((double)Read(nameof(Number)))}:{Read(nameof(Index)).GetType().Name}";
                }
            }
            """);
        Assert.Equal("True:Byte", Execute(Generate(input)));
    }

    [Fact]
    public void Partial_storage_names_are_unique_even_when_the_first_name_is_taken()
    {
        var input = Compile("""
            [BindableBase] public partial class Vm
            {
                private int __psg_Name = 42;
                [ObservableProperty] public partial int Name { get; set; }
                [ObservableProperty] public partial int Name_ { get; set; }
                public static string Run()
                {
                    var vm = new Vm { Name = 1, Name_ = 2 };
                    return $"{vm.__psg_Name}:{vm.Name}:{vm.Name_}";
                }
            }
            """);
        Assert.Equal("42:1:2", Execute(Generate(input)));
    }

    [Fact]
    public void Static_commands_are_qualified_and_incompatible_or_inaccessible_targets_are_skipped()
    {
        var input = Compile("""
            public class Parent : Prism.Mvvm.BindableBase
            {
                public static Prism.Commands.DelegateCommand Save { get; } = new(() => {});
                public Prism.Commands.DelegateCommand NoGetter { private get; set; }
            }
            public partial class Vm : Parent
            {
                public string Invalid => "";
                [ObservableProperty, NotifyCanExecuteChangedFor(nameof(Save), nameof(Invalid), nameof(NoGetter))]
                int _score;
                public static int Run()
                {
                    int count = 0;
                    Save.CanExecuteChanged += (_, _) => count++;
                    new Vm().Score = 1;
                    return count;
                }
            }
            """);
        Assert.Equal(1, Execute(Generate(input, "PSG2005", "PSG2005")));
    }

    [Fact]
    public void Inaccessible_generated_properties_are_not_used_in_nameof()
    {
        var input = Compile("""
            [BindableBase] public partial class Parent
            {
                [ObservableProperty(PropertyAccess.Private)] int _other;
            }
            public partial class Vm : Parent
            {
                [ObservableProperty, NotifyPropertyChangedFor("Other")] int _score;
                public static int Run() => new Vm { Score = 5 }.Score;
            }
            """);
        Assert.Equal(5, Execute(Generate(input, "PSG5006")));
    }

    [Theory]
    [InlineData("public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged { add {} remove {} }")]
    [InlineData("public void SetProperty<T>(ref T storage, T value, System.Action changed, string name = null) {}")]
    [InlineData("public static void RaisePropertyChanging(string name) {}")]
    public void Incompatible_user_declarations_block_dependent_output_without_secondary_CSharp_errors(string declaration)
    {
        var input = Compile($$"""
            [BindableBase] public partial class Vm
            {
                {{declaration}}
                [ObservableProperty] int _score;
                public static int Run() => 42;
            }
            """);
        Assert.Equal(42, Execute(Generate(input, "PSG5004")));
    }

    [Fact]
    public void A_rejected_command_cannot_be_used_as_a_generated_notification_target()
    {
        var input = Compile("""
            [BindableBase] public partial class Vm
            {
                [DelegateCommand(CanExecute = "Missing")] void Go() { }
                [ObservableProperty, NotifyCanExecuteChangedFor("GoCommand")] int _score;
                public static int Run() => new Vm { Score = 5 }.Score;
            }
            """);
        Assert.Equal(5, Execute(Generate(input, "PSG2003", "PSG2005")));
    }

    [Fact]
    public void Rejected_fields_do_not_leave_unresolved_dependent_notifications()
    {
        var input = Compile("""
            [BindableBase] public partial class Vm
            {
                [ObservableProperty] readonly int _disabled;
                [ObservableProperty] int _age, age;
                [ObservableProperty, NotifyPropertyChangedFor("Disabled", "Age")] int _score;
                public static int Run() => new Vm { Score = 5 }.Score;
            }
            """);
        Assert.Equal(5, Execute(Generate(input, "PSG5002", "PSG5005", "PSG5005", "PSG5006", "PSG5006")));
    }

    [Theory]
    [InlineData("NavigateCommand(Region = \"Main\", Target = \"Home\")", "PSG7001")]
    [InlineData("ShowDialogCommand(Name = \"Prompt\")", "PSG7101")]
    public void Missing_services_prevent_targeting_a_suppressed_service_command(string command, string expected)
    {
        var input = Compile($$"""
            [BindableBase] public partial class Vm
            {
                [{{command}}] void Go() {}
                [ObservableProperty, NotifyCanExecuteChangedFor("GoCommand")] int _score;
                public static int Run() => new Vm { Score = 5 }.Score;
            }
            """);
        Assert.Equal(5, Execute(Generate(input, true, "PSG2005", expected)));
    }

    [Fact]
    public void A_missing_validation_method_does_not_block_unrelated_generated_setters()
    {
        var input = Compile("""
            using System;
            using System.ComponentModel;
            public class Parent : Prism.Mvvm.BindableBase, INotifyDataErrorInfo
            {
                public event EventHandler<DataErrorsChangedEventArgs> ErrorsChanged;
                public bool HasErrors => false;
                public System.Collections.IEnumerable GetErrors(string name) => Array.Empty<object>();
            }
            [BindableValidator] public partial class Vm : Parent
            {
                [ObservableProperty, NotifyDataErrorInfo] string _name;
                [ObservableProperty, NotifyPropertyChangedFor("Name")] int _score;
                public static int Run() => new Vm { Score = 5 }.Score;
            }
            """);
        Assert.Equal(5, Execute(Generate(input, "PSG5004", "PSG5006")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[BindableBase]")]
    public void Constrained_SetProperty_must_bind_for_each_generated_member(string marker)
    {
        var input = Compile($$"""
            {{marker}} public partial class Vm
            {
                public bool SetProperty<T>(ref T storage, T value, System.Action callback, string name = null) where T : class
                {
                    storage = value;
                    callback();
                    return true;
                }
                [ObservableProperty] int _unsupported;
                [ObservableProperty] string _supported;
                public static string Run() => new Vm { Supported = "ok" }.Supported;
            }
            """);
        Assert.Equal("ok", Execute(Generate(input, "PSG5004")));
    }

    [Theory]
    [InlineData("new void SetProperty<T>(ref T storage, T value, System.Action callback, string name = null) {}")]
    [InlineData("new static bool SetProperty<T>(ref T storage, T value, System.Action callback, string name = null) => true;")]
    [InlineData("new static void RaisePropertyChanged(string name) {}")]
    public void Hidden_base_methods_must_remain_callable_through_this(string declaration)
    {
        var input = Compile($$"""
            public partial class Vm : Prism.Mvvm.BindableBase
            {
                {{declaration}}
                [ObservableProperty, NotifyPropertyChangedFor(nameof(Other))] int _score;
                public int Other => 1;
                public static int Run() => 42;
            }
            """);
        Assert.Equal(42, Execute(Generate(input, "PSG5004")));
    }

    [Fact]
    public void Unrelated_SetProperty_overloads_allow_a_callable_base_overload()
    {
        var input = Compile("""
            public partial class Vm : Prism.Mvvm.BindableBase
            {
                void SetProperty(int ignored) {}
                [ObservableProperty] int _score;
                public static int Run() => new Vm { Score = 5 }.Score;
            }
            """);
        Assert.Equal(5, Execute(Generate(input)));
    }

    [Theory]
    [InlineData("BindableBase", "new void SetProperty<T>(ref T storage, T value, System.Action changed, string name = null) {}")]
    [InlineData("BindableBase", "new static bool SetProperty<T>(ref T storage, T value, System.Action changed, string name = null) => true;")]
    [InlineData("BindableBase", "new static void RaisePropertyChanged(string name) {}")]
    [InlineData("BindableBase", "new static void RaisePropertyChanging(string name) {}")]
    [InlineData("BindableValidator", "new void SetProperty<T>(ref T storage, T value, System.Action changed, string name = null) {}")]
    [InlineData("BindableValidator", "new static bool SetProperty<T>(ref T storage, T value, System.Action changed, string name = null) => true;")]
    [InlineData("BindableValidator", "new static void RaisePropertyChanged(string name) {}")]
    [InlineData("BindableValidator", "new static void RaisePropertyChanging(string name) {}")]
    [InlineData("BindableValidator", "new static void ValidateProperty(object value, string name) {}")]
    public void Hidden_generated_parent_helpers_block_only_the_dependent_member(string marker, string helper)
    {
        var validation = marker == "BindableValidator" ? ", NotifyDataErrorInfo" : "";
        var input = Compile($$"""
            [{{marker}}] public partial class Parent { [ObservableProperty] int _first; }
            public partial class Vm : Parent
            {
                {{helper}}
                [ObservableProperty, NotifyPropertyChangedFor(nameof(Other)){{validation}}] int _score;
                public int Other => 1;
                public static int Run() => new Vm { First = 4 }.First;
            }
            """);
        Assert.Equal(4, Execute(Generate(input, "PSG5004")));
    }

    [Theory]
    [InlineData("static", "")]
    [InlineData("", "")]
    [InlineData("static", "[BindableValidator]")]
    [InlineData("", "[BindableValidator]")]
    public void Validation_uses_the_object_overload_even_when_a_string_overload_exists(string modifier, string marker)
    {
        var parent = marker == "" ? "public class Parent : BindableValidator {}" : marker + " public partial class Parent {}";
        var input = Compile($$"""
            using System.ComponentModel.DataAnnotations;
            {{parent}}
            public partial class Vm : Parent
            {
                private {{modifier}} void ValidateProperty(string value, string member) { }
                void SetProperty(short unrelated) { }
                [ObservableProperty, NotifyDataErrorInfo, Required] string _name = "ok";
                public static bool Run() => new Vm { Name = "" }.HasErrors;
            }
            """);
        Assert.Equal(true, Execute(Generate(input)));
    }

    [Fact]
    public void Partial_storage_avoids_generated_command_backing_fields()
    {
        var input = Compile("""
            [BindableBase] public partial class Vm
            {
                [ObservableProperty] public partial string Name { get; set; }
                [DelegateCommand(CommandName = "_psg_Name")] void Save() { Name += "!"; }
                public static string Run()
                {
                    var vm = new Vm { Name = "ok" };
                    vm._psg_Name.Execute();
                    return vm.Name;
                }
            }
            """);
        Assert.Equal("ok!", Execute(Generate(input)));
    }

    [Fact]
    public void Explicit_null_casts_select_the_original_attribute_constructor()
    {
        var input = Compile("""
            using System;
            [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
            public class AAttribute : Attribute
            {
                public string Selected;
                public AAttribute(string a) { Selected = "string"; }
                public AAttribute(int[] a) { Selected = "array"; }
            }
            [BindableBase] public partial class Vm
            {
                [ObservableProperty, A((string)null)] int _count;
                [ObservableProperty, A((int[])null)] int _size;
                public static string Run()
                {
                    string Read(string name) => ((AAttribute)Attribute.GetCustomAttribute(
                        typeof(Vm).GetProperty(name), typeof(AAttribute))).Selected;
                    return Read(nameof(Count)) + ":" + Read(nameof(Size));
                }
            }
            """);
        Assert.Equal("string:array", Execute(Generate(input)));
    }
}
