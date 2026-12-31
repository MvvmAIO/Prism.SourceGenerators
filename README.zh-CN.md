# Prism.SourceGenerators

[English](README.md) | **简体中文** | [繁體中文](README.zh-TW.md) | [日本語](README.ja.md)

为 [Prism](https://github.com/PrismLibrary/Prism) MVVM 库提供的 Roslyn 源生成器。

参与贡献见 [CONTRIBUTING.md](CONTRIBUTING.md)，仓库工程与协作约束见 [AGENTS.md](AGENTS.md)。

[![.NET](https://github.com/MvvmAIO/Prism.SourceGenerators/actions/workflows/dotnet.yml/badge.svg?branch=master)](https://github.com/MvvmAIO/Prism.SourceGenerators/actions/workflows/dotnet.yml)
[![Tests](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/MvvmAIO/Prism.SourceGenerators/master/.github/badges/tests.json)](https://github.com/MvvmAIO/Prism.SourceGenerators/actions/workflows/dotnet.yml)
[![NuGet](https://img.shields.io/nuget/v/MvvmAIO.Prism.SourceGenerators.svg?label=NuGet&logo=nuget)](https://www.nuget.org/packages/MvvmAIO.Prism.SourceGenerators)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE.txt)

## CI 状态

- 点击上方工作流可查看最新构建状态。
- `Tests` 徽章显示 master 最近一次成功运行的统计。
- 运行还会上传 `test-results`（`.trx`）制品，可用于查看详细测试报告。

## 文档说明（README、Wiki、文档站点）

| 渠道 | 说明 |
|------|------|
| **[文档站点](https://mvvmaio.github.io/Prism.SourceGenerators.Docs/)**（[源码仓库](https://github.com/MvvmAIO/Prism.SourceGenerators.Docs)） | **权威**：多语言、完整生成器参考、**PSG** 诊断表、架构与 CI 等。深读与交叉链接请以本站为准。 |
| **本 README** / [English](README.md) / [繁體中文](README.zh-TW.md) / [日本語](README.ja.md) | 仓库首屏简介与常用代码片段，**不作**完整手册。 |
| **[GitHub Wiki](https://github.com/MvvmAIO/Prism.SourceGenerators/wiki)**（主仓库 [`wiki/`](https://github.com/MvvmAIO/Prism.SourceGenerators/tree/master/wiki) 目录同步，便于 PR） | 中文导读与条目化笔记，**不是**编译器诊断或 API 的合同文本。 |

## 项目结构

```
Prism.SourceGenerators/                        # 共享项目（.shproj/.projitems/.props + 源代码）
Prism.SourceGenerators.Roslyn4001/             # Roslyn 4.0.1
Prism.SourceGenerators.Roslyn4031/             # Roslyn 4.3.1
Prism.SourceGenerators.Roslyn4120/             # Roslyn 4.12.0
Prism.SourceGenerators.Roslyn5000/             # Roslyn 5.0.0
Prism.SourceGenerators.Core/                   # MvvmAIO.Prism.Core（特性），随 MvvmAIO.Prism.SourceGenerators 打包
Prism.Bcl.Commands/                            # MvvmAIO.Prism.Bcl.Commands（Prism 8 AsyncDelegateCommand 包，需手动安装）
```

示例（Avalonia、WPF、MAUI、Uno）：独立仓库 [Prism.SourceGenerators.Samples](https://github.com/MvvmAIO/Prism.SourceGenerators.Samples) — Prism 8 / Prism 9 示例应用与 ViewModel 类库，通过 NuGet 引用 **`MvvmAIO.Prism.SourceGenerators`**。

## 生成器

### `[ObservableProperty]`

为继承自 `BindableBase` 的类生成可观察属性。根据 C# 语言版本支持两种使用模式。

#### 字段目标 (C# 7.3+)

在私有字段上标注 `[ObservableProperty]`，生成调用 `SetProperty` 的属性；**默认**生成 **`public`**。可通过 **`PropertyAccess`** 的位置参数或命名参数 `PropertyAccess = …` 指定为 `internal`、`protected`、`private`、`protected internal`、`private protected` 等。

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

// C# 7.3+

public partial class MainViewModel : BindableBase
{
    [ObservableProperty]
    private string _title = "Hello";

    [ObservableProperty(PropertyAccess.Internal)]
    // 或: [ObservableProperty(PropertyAccess = PropertyAccess.Internal)]
    private int _count;

    // 生成：setter 中 OnTitleChanging*、BindableBase.SetProperty(ref _title, value, () => { OnTitleChanged*; })，
    // 以及可选的 [NotifyPropertyChangedFor] / 命令刷新等。
}
```

**部分属性**目标以属性声明上的访问修饰符为准；`PropertyAccess` 会被忽略。

#### 部分属性目标 (C# 13+)

> 稳定 C# 13 下无初始化器的部分属性支持尚未发布。使用 NuGet 0.8.2 时请选择字段模式，或用 C# 14 编译部分属性。

稳定版 C# 13 使用生成的后备字段。有初始化器时请用 C# 14 或支持 `field` 的预览编译器，也可改在构造器赋值。

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

// C# 14

public partial class MainViewModel : BindableBase
{
    [ObservableProperty]
    public partial string Title { get; set; } = "Hello";

    // 生成：public partial string Title { get => field; set => SetProperty(ref field, value); }
}
```

部分属性方式无需单独的后备字段，提供更简洁的 API 接口。两种模式可以在同一项目中共存。

#### OnChanging / OnChanged 部分方法

每个 `[ObservableProperty]` 都会生成四个 `partial` 方法声明，可选择性实现以响应变化。`OnXxxChanging` 钩子在写入字段**之前**触发，`OnXxxChanged` 钩子在写入**之后**触发：

```csharp
using System.Diagnostics;
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    [ObservableProperty]
    public partial int Age { get; set; }

    // 生成的声明（可实现任意子集）：
    // partial void OnAgeChanging(int value);
    // partial void OnAgeChanging(int oldValue, int newValue);
    // partial void OnAgeChanged(int value);
    // partial void OnAgeChanged(int oldValue, int newValue);

    partial void OnAgeChanging(int oldValue, int newValue)
    {
        Debug.WriteLine($"Age 即将从 {oldValue} 变为 {newValue}");
    }

    partial void OnAgeChanged(int oldValue, int newValue)
    {
        Debug.WriteLine($"Age 从 {oldValue} 变为 {newValue}");
    }
}
```

生成的 setter 先用 `EqualityComparer<T>.Default.Equals` 做快速相等判断。值确实变化时，先调用两个 `OnChanging` 重载，再通过 `SetProperty(ref storage, value, onChanged)` 更新存储并走与手写 Prism 属性一致的 `BindableBase` 路径（可覆写 `SetProperty`）。`onChanged` 回调内调用两个 `OnChanged` 重载，随后由 `SetProperty` 触发主属性的 `PropertyChanged`。`[NotifyPropertyChangedFor]` 与 `[NotifyCanExecuteChangedFor]` 的额外通知在该调用之后发出。

### `[NotifyPropertyChangedFor]`

与 `[ObservableProperty]` 一起使用，在被标注的属性变化时自动为其他依赖属性触发 `PropertyChanged`。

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

支持通过 `[NotifyPropertyChangedFor(nameof(A), nameof(B))]` 指定多个属性名，也支持多次标注。

### `[NotifyCanExecuteChangedFor]`

与 `[ObservableProperty]` 一起使用，当被标注的属性变化时自动调用指定命令的 `RaiseCanExecuteChanged()`。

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

生成的 setter 会在 `RaisePropertyChanged` 之后调用 `SaveCommand?.RaiseCanExecuteChanged()`。可以使用 `[NotifyCanExecuteChangedFor(nameof(A), nameof(B))]` 一次指定多个命令，或多次标注。命名既可以是类型上已有的成员，也可以是 `[DelegateCommand]` / `[AsyncDelegateCommand]` 方法生成的命令属性（例如方法 `Save` 或 `SaveAsync` 生成 `SaveCommand`；也尊重特性上的显式 `CommandName`）。如果名称无法解析，会报告 **PSG2005**（警告），但 setter 仍会生成。

### 转发属性到生成的属性

对于**字段**目标，与字段写在同一特性列表中、**无目标**或 **`[property: …]`** 的属性会转发到生成的属性上（生成器自有属性 `[ObservableProperty]`、`[NotifyPropertyChangedFor]`、`[NotifyCanExecuteChangedFor]`、`[NotifyDataErrorInfo]` 会被过滤）。显式 **`[field: …]`** 目标的列表仅保留在后备字段上。

```csharp
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class Vm : BindableBase
{
    [ObservableProperty]
    [System.ComponentModel.DataAnnotations.Required] // 转发（校验 / DataAnnotations）
    [System.Text.Json.Serialization.JsonIgnore] // 转发
    private string _password = "";
}
```

会生成

```csharp
[global::System.ComponentModel.DataAnnotations.RequiredAttribute]
[global::System.Text.Json.Serialization.JsonIgnoreAttribute]
public string Password { get { ... } set { ... } }
```

部分属性上的 `[Required]`、`[JsonIgnore]` 等特性保留在定义端，只出现一次。字段特性仅在适用于属性时转发。存储元数据用 `[field: …]`。

### `[DelegateCommand]`

从方法生成 `DelegateCommand` 或 `AsyncDelegateCommand` 属性。

- **同步方法**（`void`）生成 `DelegateCommand` / `DelegateCommand<T>`
- **异步方法**若返回 **`Task`**、**`Task<TResult>`**、**`ValueTask`** 或 **`ValueTask<TResult>`**，则生成 `AsyncDelegateCommand` / `AsyncDelegateCommand<T>`。`ValueTask` / `ValueTask<TResult>` 在生成代码中通过 `.AsTask()` 接到 Prism 的 `Func<Task>` / `Func<T, Task>` 构造函数；**`Task<TResult>`** 通过 `async` lambda 等待 execute 方法。若 execute 方法带有 **`CancellationToken`** 参数，则不能返回 `ValueTask`、`ValueTask<TResult>` 或 **`Task<TResult>`**（**PSG1001**）。
- 对于 Prism &lt; 9.0，请使用 NuGet **`MvvmAIO.Prism.SourceGenerators`**：它会添加 **`MvvmAIO.Prism.Core`**，用于提供生成器特性定义。若使用 Prism.Core 8.1.97 的异步命令，请手动安装 **`MvvmAIO.Prism.Bcl.Commands`**，以便存在 `AsyncDelegateCommand`。若使用异步命令却缺少上述程序集，将报告 **PSG3002**。
- **C# 14+**：Command 属性使用 `field` 关键字（无需单独后备字段）
- **C# 13 及更早版本**：Command 属性使用传统后备字段

```csharp
using System.Threading.Tasks;
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    // 生成：DelegateCommand IncrementCommand
    [DelegateCommand]
    private void Increment() { /* ... */ }

    // 生成：AsyncDelegateCommand LoadDataCommand
    [DelegateCommand]
    private Task LoadDataAsync() => Task.CompletedTask;

    // 支持 CanExecute
    [DelegateCommand(CanExecute = nameof(CanSubmit))]
    private void Submit() { /* ... */ }
    private bool CanSubmit() => true;
}
```

#### 生成代码对比

**C# 14+（LangVersion >= 14）**— 使用 `field` 关键字：
```csharp
// 无需后备字段
public DelegateCommand IncrementCommand => field ??= new DelegateCommand(Increment);
```

**C# 13 及更早版本** — 传统后备字段：
```csharp
private DelegateCommand? _incrementCommand;
public DelegateCommand IncrementCommand => _incrementCommand ??= new DelegateCommand(Increment);
```

### `[AsyncDelegateCommand]`

专用于异步方法的特性，提供与 Prism 一致的进阶能力。
在 Prism 9+ 上使用框架内置类型；在 Prism 8.1.97 上，请安装 **`MvvmAIO.Prism.Bcl.Commands`** 以获得相同的链式配置：`EnableParallelExecution`、`CancelAfter`、`Catch`、`CancellationTokenSourceFactory`、`ObservesCanExecute`。

```csharp
using System;
using System.Threading.Tasks;
using Prism.Mvvm;
using Prism.SourceGenerators;

public partial class MainViewModel : BindableBase
{
    // 启用并行执行
    [AsyncDelegateCommand(EnableParallelExecution = true)]
    private Task FetchDataAsync() => Task.CompletedTask;

    // 错误处理 + CanExecute
    [AsyncDelegateCommand(CanExecute = nameof(CanSave), Catch = nameof(HandleError))]
    private Task SaveAsync() => Task.CompletedTask;

    private bool CanSave() => true;
    private void HandleError(Exception ex) { /* ... */ }
}
```

### `[ObservesProperty]`

当指定属性变化时自动重新计算 `CanExecute`。
同时支持 `[DelegateCommand]` 和 `[AsyncDelegateCommand]`。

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

    // 多个属性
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

应用于**未**继承 `Prism.Mvvm.BindableBase` 的类，自动生成 `INotifyPropertyChanged` 实现。生成的代码包含 `PropertyChanged` 事件、`SetProperty<T>`、`RaisePropertyChanged` 和 `OnPropertyChanged` 方法。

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

如果类已经继承了 `BindableBase` 或其基类已实现 `INotifyPropertyChanged`，则不会生成任何代码。

### `[NotifyDataErrorInfo]`（验证）

通过 `INotifyDataErrorInfo` 启用属性验证支持。将 `[NotifyDataErrorInfo]` 应用于单个字段/属性（与 `[ObservableProperty]` 一起使用），或应用于类本身以启用所有生成属性的验证。

继承 `BindableValidator` 或标注 `[BindableValidator]`。已有基类时，生成器保留它并在当前类内联实现 `INotifyDataErrorInfo`。类级 `[NotifyDataErrorInfo]` 只作用于本类声明的属性。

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

`SetProperty` 成功并通知依赖属性后，setter 读取实际存储值验证，再显式刷新命令。

类级别用法会对所有 `[ObservableProperty]` 成员启用验证：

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

## 诊断

| ID | 描述 |
|----|------|
| PSG0001 | 包含 `[ObservableProperty]` 成员的类必须声明为 `partial` |
| PSG0002 | 包含 `[DelegateCommand]` / `[AsyncDelegateCommand]` 方法的类必须声明为 `partial` |
| PSG0003 | 标注 `[ObservableProperty]` 的属性必须声明为 `partial` |
| PSG0004 | 标注 `[BindableBase]` 的类必须声明为 `partial` |
| PSG0005 | 标注 `[BindableValidator]` 的类必须声明为 `partial` |
| PSG0006 | `[BindableValidator]` 仅支持 class，不支持 struct / interface |
| PSG0007 | 标注 `[NavigationAware]` 的类必须声明为 `partial` |
| PSG0008 | 标注 `[DialogAware]` 的类必须声明为 `partial` |
| PSG0009 | 外层类型必须为 partial |
| PSG1001 | `[DelegateCommand]` 方法签名无效 |
| PSG1002 | `[AsyncDelegateCommand]` 方法签名无效 |
| PSG1003 | 命令名无效或冲突（包括通知成员和属性变更钩子） |
| PSG1004 | 超时或取消设置无效 |
| PSG1005 | 同步命令参数不能用非可空值类型 |
| PSG1006 | 同步命令的无约束泛型参数可能是非可空值类型 |
| PSG2001 | 未找到 Catch 处理程序成员 |
| PSG2002 | Catch 处理程序签名不兼容 |
| PSG2003 | 未找到 CanExecute 成员 |
| PSG2004 | 未找到被观察的属性 |
| PSG2005 | `[NotifyCanExecuteChangedFor]` 引用的命令未找到 |
| PSG2006 | `CanExecute` 所指向的成员签名与命令不兼容 |
| PSG3002 | 未找到 `AsyncDelegateCommand`；请安装 **`MvvmAIO.Prism.Bcl.Commands`**（Prism.Core 8.1.97），或升级到 Prism 9+ |
| PSG4001 | ServiceType 与实现类型不兼容 |
| PSG4002 | ViewModelType 无法解析 |
| PSG4003 | 不支持具名 Scoped 注册 |
| PSG4004 | 导航和对话视图共用键冲突，或窗口键冲突 |
| PSG4005 | 注册类型未封闭或不可访问 |
| PSG4006 | 对话框模型或窗口不满足 Prism 约束 |
| PSG4007 | 缺少 Prism 注册 API |
| PSG4008 | 缺少必填的 ViewModelType |
| PSG5001 | `[NotifyDataErrorInfo]` → `BindableValidator` / `[BindableValidator]` |
| PSG5002 | 属性声明或语言版本不受支持 |
| PSG5003 | 验证要求公开 getter |
| PSG5004 | 通知或验证成员不兼容 |
| PSG5005 | 属性名无效或冲突（包括通知成员和属性变更钩子） |
| PSG5006 | 依赖属性名无效 |
| PSG5007 | 特性无法转发 |
| PSG6001 | 建议将字段标注的 `[ObservableProperty]` 转为 partial property（C# 13+，Info） |
| PSG7001 | 未找到可访问的 `IRegionManager`（`[NavigateCommand]` / `[NavigateOnChanged]`） |
| PSG7002–PSG7005 | `[NavigateCommand]` / `[NavigateOnChanged]` 属性验证 |
| PSG7006–PSG7008 | `[FromNavigationParameter]` — 目标无效、缺少 `[ObservableProperty]`、空 Key |
| PSG7009 | 缺少 Prism 导航 API |
| PSG7010 | 导航目标路径无效 |
| PSG7011 | 参数绑定不可见、被遮蔽或不可写 |
| PSG7101–PSG7102 | `[ShowDialogCommand]` — 缺少 `IDialogService` 或对话框 `Name` |
| PSG7103–PSG7105 | `[FromDialogParameter]` — 目标无效、缺少 `[ObservableProperty]`、空 Key |
| PSG7106 | 缺少 Prism 对话框 API |
| PSG7107 | Prism 8 对话框的 Title 不兼容 |

> **快速修复：** PSG0001–PSG0005, PSG0007–PSG0009 都提供 IDE 代码修复，会自动插入缺失的 `partial` 修饰符（在波浪线处按 Ctrl+. / Alt+Enter，或使用"修复文档/项目/解决方案中的所有问题"在整个代码库中批量应用）。

## 安装

安装示例指向已发布的 0.8.2。[未发布改动](CHANGELOG.md#unreleased) 需本地构建。用新构建二次打包类库时保留主包依赖，使应用获得 Core。

```xml
<PackageReference Include="MvvmAIO.Prism.SourceGenerators" Version="0.8.2" />
```

或：

```bash
dotnet add package MvvmAIO.Prism.SourceGenerators
```

## 构建

```bash
dotnet build Prism.SourceGenerators.slnx
```

## Nuke 构建

本仓库使用 [Nuke](https://nuke.build/) 作为本地自动化与 CI 的构建编排层。

- 主源码解决方案：`Prism.SourceGenerators.slnx`
- 构建自动化解决方案：`build.slnx`（仅包含 `build/_build.csproj`）

常用命令：

```bash
# 本地执行 CI 流程（clean + restore + compile + test）
dotnet run --project build/_build.csproj -- --target Ci --configuration Release

# 打包 NuGet（可选覆盖版本号）
dotnet run --project build/_build.csproj -- --target Pack --configuration Release
```

NuGet 发布说明见 [Trusted Publishing](docs/PUBLISHING.md)。

## 要求

- .NET 8 SDK + .NET 10 SDK
- Visual Studio 2022 17.13+ / Rider / VS Code with C# Dev Kit（支持 `.slnx`）
