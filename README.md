# Prism.SourceGenerators

**English** | [简体中文](README.zh-CN.md) | [繁體中文](README.zh-TW.md) | [日本語](README.ja.md)

Roslyn source generators for the [Prism](https://github.com/PrismLibrary/Prism) MVVM library.

See [CONTRIBUTING.md](CONTRIBUTING.md) for contribution guidelines and [AGENTS.md](AGENTS.md) for repository conventions.

[![.NET](https://github.com/MvvmAIO/Prism.SourceGenerators/actions/workflows/dotnet.yml/badge.svg?branch=master)](https://github.com/MvvmAIO/Prism.SourceGenerators/actions/workflows/dotnet.yml)
[![Tests](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/MvvmAIO/Prism.SourceGenerators/master/.github/badges/tests.json)](https://github.com/MvvmAIO/Prism.SourceGenerators/actions/workflows/dotnet.yml)
[![NuGet](https://img.shields.io/nuget/v/MvvmAIO.Prism.SourceGenerators.svg?label=NuGet&logo=nuget)](https://www.nuget.org/packages/MvvmAIO.Prism.SourceGenerators)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE.txt)

## CI Status

- Open the workflow badge above to see the latest pipeline status.
- The `Tests` badge shows the last successful master run.
- The run also uploads a `test-results` artifact (`.trx`) for detailed test reports.

## Documentation (README, Wiki, and the Docs site)

| Surface | Role |
|---------|------|
| **[Documentation site](https://mvvmaio.github.io/Prism.SourceGenerators.Docs/)** ([source](https://github.com/MvvmAIO/Prism.SourceGenerators.Docs)) | **Canonical manual** — English / 简体中文 / 日本語, full generator topics, **PSG** tables, architecture, build/CI, and cross-links. Prefer this for depth and accuracy. |
| **This README** (and [README.zh-CN.md](README.zh-CN.md) / [README.zh-TW.md](README.zh-TW.md) / [README.ja.md](README.ja.md)) | Short product overview and copy-paste snippets for the repo landing page. |
| **[GitHub Wiki](https://github.com/MvvmAIO/Prism.SourceGenerators/wiki)** (tracked under [`wiki/`](https://github.com/MvvmAIO/Prism.SourceGenerators/tree/master/wiki) for PRs) | Short, topic-oriented notes (Chinese-first). **Not** a contract for diagnostics text or API guarantees. |

The static site is built with **[VitePress](https://vitepress.dev/)** and published with **GitHub Actions** from **Prism.SourceGenerators.Docs**; use that repo’s **Settings → Pages** with **GitHub Actions** as the source if you fork it.

## Project Structure

```
Prism.SourceGenerators/                        # Shared project (.shproj/.projitems/.props + source code)
Prism.SourceGenerators.Roslyn4001/             # Roslyn 4.0.1
Prism.SourceGenerators.Roslyn4031/             # Roslyn 4.3.1
Prism.SourceGenerators.Roslyn4120/             # Roslyn 4.12.0
Prism.SourceGenerators.Roslyn5000/             # Roslyn 5.0.0
Prism.SourceGenerators.Core/                   # MvvmAIO.Prism.Core (attributes), bundled in MvvmAIO.Prism.SourceGenerators
Prism.Bcl.Commands/                            # MvvmAIO.Prism.Bcl.Commands (Prism 8 AsyncDelegateCommand package, install manually)
```

Samples (Avalonia, WPF, MAUI, Uno): [Prism.SourceGenerators.Samples](https://github.com/MvvmAIO/Prism.SourceGenerators.Samples) — Prism 8 / Prism 9 sample apps and ViewModel libraries consuming **`MvvmAIO.Prism.SourceGenerators`** from NuGet.

## Generators

### `[ObservableProperty]`

Generates observable properties for classes inheriting from `BindableBase`. Supports two usage modes depending on the C# language version.

#### Field target (C# 7.3+)

Annotate a private field with `[ObservableProperty]` to generate a property that calls `SetProperty` in the setter. By default the generated property is **`public`**. Pass **`PropertyAccess`** (positional or named `PropertyAccess = …`) to choose another accessibility (`internal`, `protected`, `private`, `protected internal`, `private protected`).

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

// C# 7.3+

public partial class MainViewModel : BindableBase
{
    [ObservableProperty]
    private string _title = "Hello";

    [ObservableProperty(PropertyAccess.Internal)]
    // or: [ObservableProperty(PropertyAccess = PropertyAccess.Internal)]
    private int _count;

    // Generated: setter calls OnTitleChanging*, then BindableBase.SetProperty(ref _title, value, () => { OnTitleChanged*; }),
    // then optional RaisePropertyChanged for [NotifyPropertyChangedFor] / command refresh attributes.
}
```

For **partial property** targets, the accessibility on the property declaration is used; `PropertyAccess` is ignored.

#### Partial property target (C# 13+)

> Stable C# 13 support for partial properties without initializers is **unreleased**. With NuGet 0.8.2 use fields or C# 14 for partial properties.

Stable C# 13 uses generated storage. For an initializer use C# 14 or a preview compiler with `field` support, or initialize in a constructor.

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

// C# 14

public partial class MainViewModel : BindableBase
{
    [ObservableProperty]
    public partial string Title { get; set; } = "Hello";

    // Generated: same SetProperty(ref field, value, onChanged) pattern with OnChanging/OnChanged hooks.
}
```

The partial property approach eliminates the need for a separate backing field and provides a cleaner API surface. Both modes can coexist in the same project.

#### OnChanging / OnChanged partial methods

For every `[ObservableProperty]`, the generator emits four `partial` method declarations that you can optionally implement to react to changes. `OnXxxChanging` hooks run **before** the backing field is updated; `OnXxxChanged` hooks run **after**:

```csharp
using System.Diagnostics;
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    [ObservableProperty]
    public partial int Age { get; set; }

    // Generated declarations (implement any subset):
    // partial void OnAgeChanging(int value);
    // partial void OnAgeChanging(int oldValue, int newValue);
    // partial void OnAgeChanged(int value);
    // partial void OnAgeChanged(int oldValue, int newValue);

    partial void OnAgeChanging(int oldValue, int newValue)
    {
        Debug.WriteLine($"Age about to change from {oldValue} to {newValue}");
    }

    partial void OnAgeChanged(int oldValue, int newValue)
    {
        Debug.WriteLine($"Age changed from {oldValue} to {newValue}");
    }
}
```

The generated setter uses `EqualityComparer<T>.Default.Equals` for an early-out. When the value differs, it calls both `OnChanging` overloads, then `SetProperty(ref storage, value, onChanged)` so overrides of `SetProperty` run on the same path as hand-written Prism properties. The `onChanged` callback invokes both `OnChanged` overloads, then `SetProperty` raises `PropertyChanged` for the generated property. Any `[NotifyPropertyChangedFor]` names and `[NotifyCanExecuteChangedFor]` command refreshes are emitted after that call.

### `[NotifyPropertyChangedFor]`

Apply to a field or partial property alongside `[ObservableProperty]` to automatically raise `PropertyChanged` for additional dependent properties when the annotated property changes.

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullName))]
    private string _firstName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullName))]
    private string _lastName = "";

    public string FullName => $"{FirstName} {LastName}";
}
```

Supports multiple property names via `[NotifyPropertyChangedFor(nameof(A), nameof(B))]` or multiple attribute instances.

### `[NotifyCanExecuteChangedFor]`

Apply to a field or partial property alongside `[ObservableProperty]` to automatically invoke `RaiseCanExecuteChanged()` on the named commands when the property value changes.

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class EditorViewModel : BindableBase
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _name = "";

    [DelegateCommand(CanExecute = nameof(CanSave))]
    private void Save() { /* ... */ }

    private bool CanSave() => !string.IsNullOrEmpty(Name);
}
```

The generated setter calls `SaveCommand?.RaiseCanExecuteChanged()` after `RaisePropertyChanged`. Multiple commands are supported via `[NotifyCanExecuteChangedFor(nameof(A), nameof(B))]` or repeated attributes. Names may reference either an existing member on the type or the generated command of a method annotated with `[DelegateCommand]` / `[AsyncDelegateCommand]` (e.g. method `Save` or `SaveAsync` yields `SaveCommand`; an explicit `CommandName` on the attribute is also honored). Unresolved names are reported as **PSG2005** (warning) and the setter is still emitted.

### Forwarding attributes to the generated property

For **field** targets, attributes on the **field declaration** (no target, or `[property: …]`) are forwarded onto the generated property, except generator-owned attributes (`[ObservableProperty]`, `[NotifyPropertyChangedFor]`, `[NotifyCanExecuteChangedFor]`, `[NotifyDataErrorInfo]`). Lists explicitly targeting **`[field: …]`** stay on your backing field only.

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class Vm : BindableBase
{
    [ObservableProperty]
    [System.ComponentModel.DataAnnotations.Required] // forwarded (DataAnnotations / validation)
    [System.Text.Json.Serialization.JsonIgnore] // forwarded
    private string _password = "";
}
```

becomes

```csharp
[global::System.ComponentModel.DataAnnotations.RequiredAttribute]
[global::System.Text.Json.Serialization.JsonIgnoreAttribute]
public string Password { get { ... } set { ... } }
```

Attributes on a partial property, including `[Required]` and `[JsonIgnore]`, stay on the defining declaration. Each is emitted once. Field attributes are forwarded only if valid on properties. Use `[field: …]` for storage metadata.

### `[DelegateCommand]`

Generates `DelegateCommand` or `AsyncDelegateCommand` properties from methods.

- **Synchronous methods** (`void`) generate `DelegateCommand` / `DelegateCommand<T>`
- **Async methods** returning **`Task`**, **`Task<TResult>`**, **`ValueTask`**, or **`ValueTask<TResult>`** generate `AsyncDelegateCommand` / `AsyncDelegateCommand<T>`. `ValueTask` / `ValueTask<TResult>` are wired via `.AsTask()`; **`Task<TResult>`** uses an `async` lambda that awaits the execute method so Prism’s `Func<Task>` / `Func<T, Task>` constructors are used. Execute methods that take a **`CancellationToken`** cannot return `ValueTask`, `ValueTask<TResult>`, or **`Task<TResult>`** with the current emission shape (**PSG1001**).
- For Prism &lt; 9.0, use NuGet **`MvvmAIO.Prism.SourceGenerators`**, which adds **`MvvmAIO.Prism.Core`** for source-generator attributes. For Prism.Core 8.1.97 async commands, install **`MvvmAIO.Prism.Bcl.Commands`** manually so `AsyncDelegateCommand` exists. If those assemblies are missing while async commands are used, **PSG3002** is reported.
- **C# 14+**: Command properties use the `field` keyword (no separate backing field)
- **C# 13 and earlier**: Command properties use a traditional backing field

```csharp
using System.Threading.Tasks;
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    // Generates: DelegateCommand IncrementCommand
    [DelegateCommand]
    private void Increment() { /* ... */ }

    // Generates: AsyncDelegateCommand LoadDataCommand
    [DelegateCommand]
    private Task LoadDataAsync() => Task.CompletedTask;

    // With CanExecute support
    [DelegateCommand(CanExecute = nameof(CanSubmit))]
    private void Submit() { /* ... */ }
    private bool CanSubmit() => true;
}
```

#### Generated output comparison

**C# 14+ (LangVersion >= 14)** — uses `field` keyword:
```csharp
// No backing field needed
public DelegateCommand IncrementCommand => field ??= new DelegateCommand(Increment);
```

**C# 13 and earlier** — traditional backing field:
```csharp
private DelegateCommand? _incrementCommand;
public DelegateCommand IncrementCommand => _incrementCommand ??= new DelegateCommand(Increment);
```

### `[AsyncDelegateCommand]`

Dedicated attribute for async methods with advanced Prism-style features.
On Prism 9+, uses the framework types; on Prism 8.1.97, install **`MvvmAIO.Prism.Bcl.Commands`** for the same fluent surface: `EnableParallelExecution`, `CancelAfter`, `Catch`, `CancellationTokenSourceFactory`, and `ObservesCanExecute`.

```csharp
using System;
using System.Threading.Tasks;
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    // Parallel execution enabled
    [AsyncDelegateCommand(EnableParallelExecution = true)]
    private Task FetchDataAsync() => Task.CompletedTask;

    // With error handling and CanExecute
    [AsyncDelegateCommand(CanExecute = nameof(CanSave), Catch = nameof(HandleError))]
    private Task SaveAsync() => Task.CompletedTask;

    private bool CanSave() => true;
    private void HandleError(Exception ex) { /* ... */ }
}
```

### `[ObservesProperty]`

Automatically re-evaluates `CanExecute` when the specified properties change.
Works with both `[DelegateCommand]` and `[AsyncDelegateCommand]`.

```csharp
using System.Threading.Tasks;
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    [ObservableProperty]
    private bool _isValid;

    [DelegateCommand(CanExecute = nameof(CanSubmit))]
    [ObservesProperty(nameof(IsValid))]
    private void Submit() { /* ... */ }

    // Multiple properties
    [AsyncDelegateCommand(CanExecute = nameof(CanSave))]
    [ObservesProperty(nameof(Counter), nameof(IsActive))]
    private Task SaveAsync() => Task.CompletedTask;

    [ObservableProperty] private int _counter;
    [ObservableProperty] private bool _isActive;
    private bool CanSubmit() => IsValid;
    private bool CanSave() => IsActive && Counter > 0;
}
```

### `[BindableBase]`

Apply to a class that does **not** inherit from `Prism.Mvvm.BindableBase` to automatically generate an `INotifyPropertyChanged` implementation. The generated code includes `PropertyChanged` event, `SetProperty<T>`, `RaisePropertyChanged`, and `OnPropertyChanged` methods.

```csharp
using Prism.SourceGenerators;

[BindableBase]
public partial class SimpleViewModel
{
    private string _message = "Hello!";

    public string Message
    {
        get => _message;
        set => SetProperty(ref _message, value);
    }
}
```

If the class already inherits from `BindableBase` or a base class that implements `INotifyPropertyChanged`, no code is generated.

### `[NotifyDataErrorInfo]` (Validation)

Enables property validation support via `INotifyDataErrorInfo`. Apply `[NotifyDataErrorInfo]` to individual fields/properties (alongside `[ObservableProperty]`) or to the class itself to enable validation for all generated properties.

Inherit `BindableValidator` or apply `[BindableValidator]`. With an existing base the generator keeps it and implements `INotifyDataErrorInfo` inline. Class-level `[NotifyDataErrorInfo]` applies only to properties declared here.

```csharp
using System.ComponentModel.DataAnnotations;
using Prism.SourceGenerators;

public partial class RegistrationViewModel : BindableValidator
{
    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required]
    [MinLength(2)]
    public partial string Username { get; set; }

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required]
    [EmailAddress]
    public partial string Email { get; set; }
}
```

After a successful `SetProperty` and dependent notifications, the setter validates the stored value before explicitly refreshing commands.

Class-level usage applies validation to all `[ObservableProperty]` members:

```csharp
using System.ComponentModel.DataAnnotations;
using Prism.SourceGenerators;

[NotifyDataErrorInfo]
public partial class FormViewModel : BindableValidator
{
    [ObservableProperty]
    [Required]
    public partial string FirstName { get; set; }

    [ObservableProperty]
    [Required]
    public partial string LastName { get; set; }
}
```

## Diagnostics

| ID | Description |
|----|-------------|
| PSG0001 | Class with `[ObservableProperty]` members must be `partial` |
| PSG0002 | Class with `[DelegateCommand]` / `[AsyncDelegateCommand]` method must be `partial` |
| PSG0003 | Property with `[ObservableProperty]` must be declared as `partial` |
| PSG0004 | Class with `[BindableBase]` must be `partial` |
| PSG0005 | Class with `[BindableValidator]` must be `partial` |
| PSG0006 | `[BindableValidator]` is only supported on classes |
| PSG0007 | Class with `[NavigationAware]` must be `partial` |
| PSG0008 | Class with `[DialogAware]` must be `partial` |
| PSG0009 | Containing type must be partial |
| PSG1001 | Method signature is invalid for `[DelegateCommand]` |
| PSG1002 | Method signature is invalid for `[AsyncDelegateCommand]` |
| PSG1003 | Invalid or conflicting command name (including notification members and change hooks) |
| PSG1004 | Invalid timeout or cancellation settings |
| PSG1005 | Synchronous command parameter is a non-nullable value type |
| PSG1006 | An unconstrained synchronous command argument can be a non-nullable value type |
| PSG2001 | Catch handler member was not found |
| PSG2002 | Catch handler signature is not compatible |
| PSG2003 | CanExecute member was not found |
| PSG2004 | Observed property was not found |
| PSG2005 | `[NotifyCanExecuteChangedFor]` references a command that was not found |
| PSG2006 | `CanExecute` names a member whose signature is not compatible with the command |
| PSG3002 | `AsyncDelegateCommand` not found; install **`MvvmAIO.Prism.Bcl.Commands`** on Prism.Core 8.1.97, or upgrade to Prism 9+ |
| PSG4001 | Service type is not assignable from the implementation type |
| PSG4002 | ViewModelType could not be resolved |
| PSG4003 | Named scoped registration unavailable |
| PSG4004 | Duplicate navigation/dialog view key or duplicate window key |
| PSG4005 | Open or inaccessible registration type |
| PSG4006 | Dialog view model or window violates Prism constraints |
| PSG4007 | Required Prism registration API missing |
| PSG4008 | Missing required ViewModelType |
| PSG5001 | `[NotifyDataErrorInfo]` → `BindableValidator` / `[BindableValidator]` |
| PSG5002 | Unsupported property shape or language version |
| PSG5003 | Validation requires a public getter |
| PSG5004 | Incompatible notification or validation member |
| PSG5005 | Invalid or conflicting property name (including notification members and change hooks) |
| PSG5006 | Invalid dependent property |
| PSG5007 | Attribute cannot be forwarded |
| PSG6001 | `[ObservableProperty]` → `partial` (C# 13+) |
| PSG7001 | No accessible `IRegionManager` for `[NavigateCommand]` / `[NavigateOnChanged]` |
| PSG7002–PSG7005 | `[NavigateCommand]` / `[NavigateOnChanged]` attribute validation |
| PSG7006–PSG7008 | `[FromNavigationParameter]` — invalid target, missing `[ObservableProperty]`, empty key |
| PSG7009 | Required Prism navigation API missing |
| PSG7010 | Invalid navigation target path |
| PSG7011 | Binding is inaccessible, hidden or unwritable |
| PSG7101–PSG7102 | `[ShowDialogCommand]` — missing `IDialogService` or dialog `Name` |
| PSG7103–PSG7105 | `[FromDialogParameter]` — invalid target, missing `[ObservableProperty]`, empty key |
| PSG7106 | Required Prism dialog API missing |
| PSG7107 | Prism 8 dialog needs a compatible Title |

> **Quick fix:** PSG0001–PSG0005 and PSG0007–PSG0009 have an IDE code fix that inserts the missing `partial` modifier (Ctrl+. / Alt+Enter on the squiggle, or "Fix all in document/project/solution" to apply across the whole codebase).

## Installation

The install example pins the published 0.8.2 release. Changes under [Unreleased](https://github.com/MvvmAIO/Prism.SourceGenerators/blob/master/CHANGELOG.md#unreleased) require a local build. When repacking a library with that build, keep the package as a dependency so Core reaches the application.

```xml
<PackageReference Include="MvvmAIO.Prism.SourceGenerators" Version="0.8.2" />
```

Or:

```bash
dotnet add package MvvmAIO.Prism.SourceGenerators
```

## Building

```bash
dotnet build Prism.SourceGenerators.slnx
```

## Nuke Build

This repository uses [Nuke](https://nuke.build/) as the build orchestration layer for local automation and CI.

- Main source solution: `Prism.SourceGenerators.slnx`
- Full solution (all product projects and Nuke; docs site is in **Prism.SourceGenerators.Docs**): `Prism.SourceGenerators.Full.slnx`
- Build automation solution: `build.slnx` (contains only `build/_build.csproj`)

Common commands:

```bash
# CI pipeline locally (clean + restore + compile + test)
dotnet run --project build/_build.csproj -- --target Ci --configuration Release

# Pack NuGet package (optionally override version)
dotnet run --project build/_build.csproj -- --target Pack --configuration Release
```

For NuGet releases, see [Trusted Publishing](docs/PUBLISHING.md).

## Requirements

- .NET 8 SDK + .NET 10 SDK
- Visual Studio 2022 17.13+ / Rider / VS Code with C# Dev Kit (for `.slnx` support)
