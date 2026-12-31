# Design Doc: ObservableProperty

> **关联 ADR**：[ADR-005](../adr/ADR-005-syntax-tree-emission.md)、[ADR-006](../adr/ADR-006-incremental-generators.md)

## 概述

`ObservablePropertyGenerator` 是核心生成器，兼管特性转发、`PropertyChangingGenerator` 协作与 partial property / field 双模式。

## 实现概览

| 组件 | 路径 |
|------|------|
| 主生成器 | `ObservablePropertyGenerator.cs` |
| 属性变更前 | `PropertyChangingGenerator.cs` |
| 特性过滤 | `IsGeneratorOwnedObservablePropertyAttribute`（含 From*Parameter 抑制） |

### 增量管线

1. `ForAttributeWithMetadataName` 收集 `[ObservableProperty]` 目标。
2. 区分 field vs partial property（语言版本探测）。
3. 构建 `PropertyDeclarationSyntax` + `SetProperty` 调用链。
4. 合并 `NotifyPropertyChangedFor` / `NotifyCanExecuteChangedFor` / 验证调用。

### 特性转发

- 字段模式会检查特性的 `AttributeUsage`。无目标或 `[property:]` 且适用于属性的特性，会按源文件中的常量、枚举、别名和 `typeof` 语义写到生成属性。`[field:]` 与仅适用于字段的特性留在字段。C# 编译器可能对字段上的 `[property:]` 发出 CS0657，生成器仍可读取该语法。
- partial 属性的定义与实现共享元数据。`JsonIgnore`、`NavigateOnChanged`、`ValidationAttribute` 等特性只保留在定义上。

## 设计权衡

- **对齐 CommunityToolkit.Mvvm** 的 `OnChanging` / `INotifyPropertyChanging` 行为，但 setter 走 Prism `SetProperty`。
- **PropertyAccess** 仅用于字段模式，命名值覆盖构造参数。partial 属性保留声明修饰符、访问器可见性与 `init` 或 `set`。

## 已知局限

- partial 属性需要可读写的实例声明。C# 13 稳定版仅支持无初始值的形式，允许在构造器中赋值。

## API 与契约

| 特性 | 目标 | 说明 |
|------|------|------|
| `[ObservableProperty]` | field 或 partial property | 生成 `SetProperty` 属性；field 模式可用 `PropertyAccess` |
| `[NotifyPropertyChangedFor]` | 同成员 | 额外 `RaisePropertyChanged` |
| `[NotifyCanExecuteChangedFor]` | 同成员 | 命令 `RaiseCanExecuteChanged` |
| `[NotifyDataErrorInfo]` | 成员或类 | 见 [BindableValidator](BindableValidator.md) |

命名空间为 `Prism.SourceGenerators`（**MvvmAIO.Prism.Core**）。生成 getter/setter、`On{Name}Changing` / `On{Name}Changed` 四个 partial 重载、按需的 `*.ObservablePropertyChanging.g.cs`，并转发用户特性。

### 诊断

| ID | 级别 | 触发条件 |
|----|------|----------|
| PSG0001 | Error | 含 `[ObservableProperty]` 的类非 partial |
| PSG0003 | Error | partial property 目标未声明 partial |
| PSG2005 | Warning | `[NotifyCanExecuteChangedFor]` 命令未解析（含 `Save` / `SaveAsync` → `SaveCommand`，以及显式 `CommandName`），或手写成员不可读、没有可调用的 `RaiseCanExecuteChanged()` 方法 |
| PSG5002 | Error | 无法生成该属性形态，或语言版本不支持初始值 |
| PSG5003 | Warning | 非公开 getter 会跳过 DataAnnotations 验证 |
| PSG5004 | Error | 现有通知或验证成员无法满足调用契约 |
| PSG5005 | Error | 字段派生的属性名无效或与其他成员冲突 |
| PSG5006 | Warning | 依赖属性名称无效或不可访问，忽略该项 |
| PSG5007 | Warning | 特性不可转发，需检查目标、重复声明或常量参数 |
| PSG6001 | Info | 安全且受支持时建议将字段转换为 partial 属性 |

### 不变量

1. Setter 经 `BindableBase.SetProperty`（或生成 BindableBase 路径）更新存储。
2. 相等性快速路径使用 `EqualityComparer<T>.Default`。
3. `OnChanging` 在写入前；`OnChanged` 在 `SetProperty` 回调内。
4. `SetProperty` 返回 false 时跳过依赖通知、校验和命令刷新。
5. 成功写入后，先通知依赖属性，再读取当前属性值进行校验，最后执行 `[NotifyCanExecuteChangedFor]` 的显式刷新。重入写入时以最新值为准。
6. 通知名称按首次出现的顺序去重。命令反查遍历当前类型与祖先方法的全部命令特性，并与正向命令生成共用命名规则。

### 兼容基线

- C# 12−：field 后备。
- C# 7.3：字段属性及其通知辅助成员不发出可空引用类型标注；可空值类型（如 `int?`）保持不变。
- C# 13 稳定版生成显式私有后备字段。定义处的属性初始值要求编译器提供后备字段，见 [C# 规范 §15.7.1](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/classes#1571-general)。此时报告 PSG5002，改用带初值的普通字段或在构造器中赋值。
- [C# 14](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-14) 及支持该功能的 Preview 使用 `field` 并支持初始值。
- C# 14+：命令侧 `field`（见 [DelegateCommand](DelegateCommand.md)）。

### 不在范围内

- 跨属性验证规则引擎（由 BindableValidator + DataAnnotations 负责）。

## 参考

- `Prism.SourceGenerators.Tests/MatrixTests.cs`
- `Prism.SourceGenerators.Integration.Tests/ObservableRegressionTests.cs`

## IDE 操作与安全边界

- PSG0001–0005、PSG0007–0009 的 MakePartial 同时处理外层类型。PSG0009 按外层声明定位一次。PSG0003 只对语言允许的自动属性提供操作，保留原条件编译指令和注释。
- PSG6001 是声明级建议。执行前先按符号查找所有分部文件中的引用。只读使用按原接收者重写。遇到写入、ref、nameof、推断元组名、派生类型遮蔽、可变值类型接收者或无法安全迁移的特性时不提供操作。已初始化字段需要 C# 14 或支持 field 的预览编译器。
- 转换复用生成器的名称和 PropertyAccess 规则。按原顺序拆分多个变量，保留未选中的兄弟字段。文档、项目和解决方案级 Fix All 共用同一个操作键。在同一声明中先合并编辑，再按文档一次应用。测试入口为 `WorkspaceRegressionTests`。

## 动态存储和合成名称

模型用 `IsDynamic` 区分顶层 dynamic。公开签名和 partial 回调参数保留 dynamic，setter 通过 object 的 ref 别名写回实际字段，并捕获静态类型的输入值。相等性比较、回调、SetProperty 和推测绑定使用同一对象类型，避免 lambda 进入动态调用。普通类型继续使用原有模板。

PSG5005 检查通知成员与其他可观察属性的 OnXChanging、OnXChanged 名称。现有非方法成员也可能占用钩子名。允许不同签名的方法及合法 partial 实现。PSG6001 迁移建议使用相同的名称检查。
