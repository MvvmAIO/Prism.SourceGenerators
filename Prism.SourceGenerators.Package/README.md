# MvvmAIO.Prism.SourceGenerators

Roslyn **source generators** for the [Prism](https://github.com/PrismLibrary/Prism) MVVM library — generate observable properties, delegate commands, and validation boilerplate at compile time.

[![CI](https://github.com/MvvmAIO/Prism.SourceGenerators/actions/workflows/dotnet.yml/badge.svg)](https://github.com/MvvmAIO/Prism.SourceGenerators/actions/workflows/dotnet.yml)

## Installation

The install example pins the published 0.8.2 release. Changes under [Unreleased](https://github.com/MvvmAIO/Prism.SourceGenerators/blob/master/CHANGELOG.md#unreleased) require a local build. When repacking a library with that build, keep the package as a dependency so Core reaches the application.

```xml
<PackageReference Include="MvvmAIO.Prism.SourceGenerators" Version="0.8.2" />
```

> **Prism.Core 8.1.97 + async commands?** Also install [`MvvmAIO.Prism.Bcl.Commands`](https://www.nuget.org/packages/MvvmAIO.Prism.Bcl.Commands) for `AsyncDelegateCommand`. Prism 9+ already ships these types.

## Features at a Glance

| Attribute | What it generates |
|-----------|-------------------|
| `[ObservableProperty]` | Property with `SetProperty` call, `OnChanging`/`OnChanged` hooks, `INotifyPropertyChanging` support |
| `[DelegateCommand]` | `DelegateCommand` / `DelegateCommand<T>` property |
| `[AsyncDelegateCommand]` | `AsyncDelegateCommand` / `AsyncDelegateCommand<T>` with fluent chaining |
| `[NotifyPropertyChangedFor]` | Extra `PropertyChanged` notifications for dependent properties |
| `[NotifyCanExecuteChangedFor]` | Auto `RaiseCanExecuteChanged()` on related commands |
| `[ObservesProperty]` | `.ObservesProperty(() => Prop)` on generated commands |
| `[NotifyDataErrorInfo]` | `ValidateProperty()` in setter via `INotifyDataErrorInfo` |
| `[BindableBase]` | Full `INotifyPropertyChanged` implementation on any class |

## Quick Start

### Observable Properties

> Stable C# 13 support for partial properties without initializers is **unreleased**. With NuGet 0.8.2 use fields or C# 14 for partial properties.

Stable C# 13 uses generated storage. For an initializer use C# 14 or a preview compiler with `field` support, or initialize in a constructor.

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    // Field target (C# 7.3+)
    [ObservableProperty]
    private string _title = "Hello";

    // Partial property target (C# 13+)
    [ObservableProperty]
    public partial int Count { get; set; }
}
```

### Commands

```csharp
using System.Threading;
using System.Threading.Tasks;
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    [DelegateCommand]
    private void Save() { /* ... */ }

    [AsyncDelegateCommand(CanExecute = nameof(CanLoad))]
    private Task LoadAsync(CancellationToken ct) => Task.CompletedTask;

    public bool IsBusy { get; set; }
    private bool CanLoad() => !IsBusy;
}
```

### Validation

Inherit `BindableValidator` or apply `[BindableValidator]`. With an existing base the generator keeps it and implements `INotifyDataErrorInfo` inline. Class-level `[NotifyDataErrorInfo]` applies only to properties declared here.

```csharp
using System.ComponentModel.DataAnnotations;
using Prism.SourceGenerators;

public partial class FormViewModel : BindableValidator
{
    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required, MinLength(2)]
    public partial string Username { get; set; }

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required, EmailAddress]
    public partial string Email { get; set; }
}
```

After a successful `SetProperty` and dependent notifications, the setter validates the stored value before explicitly refreshing commands.

### Property Change Notifications & Command Refresh

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class EditorViewModel : BindableBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullName))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _firstName = "";

    [DelegateCommand(CanExecute = nameof(CanSave))]
    [ObservesProperty(nameof(FirstName))]
    private void Save() { /* ... */ }

    private bool CanSave() => !string.IsNullOrEmpty(FirstName);
    public string FullName => $"{FirstName}";
}
```

### BindableBase Generation

```csharp
using Prism.SourceGenerators;

[BindableBase]
public partial class LightViewModel
{
    // INotifyPropertyChanged + INotifyPropertyChanging + SetProperty<T> + RaisePropertyChanged
    // all generated — no need to inherit from Prism.Mvvm.BindableBase
}
```

## Diagnostics & Code Fixes

| ID | Severity | Description |
|----|----------|-------------|
| PSG0001 | Error | Class with `[ObservableProperty]` must be `partial` |
| PSG0002 | Error | Class with `[DelegateCommand]`/`[AsyncDelegateCommand]` must be `partial` |
| PSG0003 | Error | Property with `[ObservableProperty]` must be `partial` |
| PSG0004 | Error | Class with `[BindableBase]` must be `partial` |
| PSG0005 | Error | Class with `[BindableValidator]` must be partial |
| PSG0006 | Error | `[BindableValidator]` is only supported on classes |
| PSG0007 | Error | Class with `[NavigationAware]` must be partial |
| PSG0008 | Error | Class with `[DialogAware]` must be partial |
| PSG0009 | Error | Containing type must be partial |
| PSG1001 | Error | Invalid `[DelegateCommand]` method signature |
| PSG1002 | Error | Invalid `[AsyncDelegateCommand]` method signature |
| PSG1003 | Error | Invalid or conflicting command name (including notification members and change hooks) |
| PSG1004 | Error | Invalid timeout or cancellation settings |
| PSG1005 | Error | Synchronous command parameter is a non-nullable value type |
| PSG1006 | Warning | An unconstrained synchronous command argument can be a non-nullable value type |
| PSG2001 | Warning | Catch handler not found |
| PSG2002 | Warning | Catch handler has incompatible signature |
| PSG2003 | Warning | CanExecute member not found |
| PSG2004 | Warning | Observed property not found |
| PSG2005 | Warning | `[NotifyCanExecuteChangedFor]` command not found |
| PSG2006 | Warning | CanExecute signature incompatible with command |
| PSG3002 | Error | `AsyncDelegateCommand` type not found (install `MvvmAIO.Prism.Bcl.Commands` for Prism 8) |
| PSG4001 | Warning | ServiceType not assignable from implementation |
| PSG4002 | Warning | ViewModelType could not be resolved |
| PSG4003 | Error | Named scoped registration unavailable |
| PSG4004 | Error | Duplicate navigation/dialog view key or duplicate window key |
| PSG4005 | Error | Open or inaccessible registration type |
| PSG4006 | Error | Dialog view model or window violates Prism constraints |
| PSG4007 | Error | Required Prism registration API missing |
| PSG4008 | Error | Missing required ViewModelType |
| PSG5001 | Warning | `[NotifyDataErrorInfo]` → `BindableValidator` / `[BindableValidator]` |
| PSG5002 | Error | Unsupported property shape or language version |
| PSG5003 | Warning | Validation requires a public getter |
| PSG5004 | Error | Incompatible notification or validation member |
| PSG5005 | Error | Invalid or conflicting property name (including notification members and change hooks) |
| PSG5006 | Warning | Invalid dependent property |
| PSG5007 | Warning | Attribute cannot be forwarded |
| PSG6001 | Info | `[ObservableProperty]` → `partial` (C# 13+) |
| PSG7001 | Error | IRegionManager member not found |
| PSG7002 | Error | Region is required for navigation |
| PSG7003 | Error | Target is required for `[NavigateCommand]` |
| PSG7004 | Error | `[NavigateOnChanged]` requires `[ObservableProperty]` |
| PSG7005 | Error | TargetMember is required for `[NavigateOnChanged]` |
| PSG7006 | Error | `[FromNavigationParameter]` can only be applied to fields or properties |
| PSG7007 | Warning | `[FromNavigationParameter]` requires `[ObservableProperty]` |
| PSG7008 | Error | `[FromNavigationParameter]` key cannot be empty |
| PSG7009 | Error | Required Prism navigation API missing |
| PSG7010 | Error | Invalid navigation target path |
| PSG7011 | Warning | Binding is inaccessible, hidden or unwritable |
| PSG7101 | Error | IDialogService member not found |
| PSG7102 | Error | Name is required for `[ShowDialogCommand]` |
| PSG7103 | Error | `[FromDialogParameter]` can only be applied to fields or properties |
| PSG7104 | Warning | `[FromDialogParameter]` requires `[ObservableProperty]` |
| PSG7105 | Error | `[FromDialogParameter]` key cannot be empty |
| PSG7106 | Error | Required Prism dialog API missing |
| PSG7107 | Error | Prism 8 dialog needs a compatible Title |

**PSG0001–PSG0005, PSG0007–PSG0009** have IDE quick fixes: **Ctrl+.** → add `partial` (supports "Fix all in document/project/solution").

## Compatibility

| | Supported |
|---|-----------|
| .NET | 6.0+ / .NET Standard 2.0 |
| Prism | 8.1.97, 9.0+ |
| C# | 7.3+ for fields, 13+ for partial properties |
| Roslyn | 4.0.1, 4.3.1, 4.12.0, 5.0.0 |
| IDE | Visual Studio 2022 17.13+, Rider, VS Code + C# Dev Kit |

## Package Contents

This NuGet package includes:

- **Roslyn analyzers** (multi-targeted: Roslyn 4.0 / 4.3 / 4.12 / 5.0)
- **MvvmAIO.Prism.Core** library (attributes: `[ObservableProperty]`, `[DelegateCommand]`, `[AsyncDelegateCommand]`, `[BindableBase]`, `[NotifyPropertyChangedFor]`, `[NotifyCanExecuteChangedFor]`, `[ObservesProperty]`, `[NotifyDataErrorInfo]`, `BindableValidator` base class)
- **MvvmAIO.Prism.Core.dll** is a runtime dependency. The analyzer runs at compile time.

## Resources

- 📖 [Full documentation (GitHub)](https://github.com/MvvmAIO/Prism.SourceGenerators)
- 📖 [Web docs (VitePress)](https://mvvmaio.github.io/Prism.SourceGenerators.Docs/)
- 🧪 [Samples (Avalonia)](https://github.com/MvvmAIO/Prism.SourceGenerators.Samples)
- 📋 [Changelog](https://github.com/MvvmAIO/Prism.SourceGenerators/blob/master/CHANGELOG.md)
- 🐛 [Issues](https://github.com/MvvmAIO/Prism.SourceGenerators/issues)

## License

MIT — see [LICENSE](https://github.com/MvvmAIO/Prism.SourceGenerators/blob/master/LICENSE.txt).
