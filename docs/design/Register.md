# Design Doc: Register

## 概述

`ContainerRegistryRegistrationGenerator` 从注册特性生成 `IContainerRegistry` 扩展。生成文件自行导入 `Prism.Ioc`，无需全局 using。非泛型注册特性可用于 C# 7.3，泛型特性需要 C# 11。

## API 与契约

```csharp
using Prism.SourceGenerators;

public interface IClock { }

[Register(ServiceType = typeof(IClock), Name = "local",
    ServiceLifetime = PrismRegistrationLifetime.Singleton, IfNotRegistered = true)]
public sealed class Clock : IClock { }

[RegisterScoped]
public sealed class ScopeState { }
```

- 未指定 `ServiceType` 时注册实现本身。生命周期默认是 Transient。`IfNotRegistered` 在指定名称时同时检查类型和名称。Prism 8 和 9 均不提供具名 Scoped 重载，需省略名称或手工注册。
- `RegisterForNavigation` 和 `RegisterDialog` 的非泛型形式必须写 `ViewModelType = typeof(...)`。默认键为视图短名。不同命名空间的同名视图应指定不同的 `Name`。Prism 用 `object` 与名称查找视图，因此对话框和区域导航视图也应使用不同的键。对话框模型必须符合所引用 UI 包的 `IDialogAware` 约束。
- `RegisterDialogWindow` 要求 `IDialogWindow`。省略名称时生成无参默认窗口注册。具名窗口必须在展示时显式选择，`ShowDialogCommand` 使用默认窗口。
- 普通调用保留 `registry.RegisterGeneratedTypes()`。多程序集宿主应显式调用 `Prism.SourceGenerators.Register_ModuleA.RegisterGeneratedTypes(registry)`、`Prism.SourceGenerators.Register_ModuleB.RegisterGeneratedTypes(registry)` 等。类名前缀为 `Register_`，程序集简单名中的非字母数字字符编码为下划线加四位大写十六进制，例如 `Sales.UI` 变为 `Register_Sales_002EUI`。本程序集有注册且引用其他注册模块时，文件顶层导入 `using Prism.SourceGenerators;` 可用本地扩展；命名空间内嵌导入可能改变 C# 扩展查找顺序，建议使用显式入口。

### 诊断

| ID | 说明 |
|----|------|
| PSG4001 | 警告，服务与实现不兼容 |
| PSG4002 | 警告，显式指定的 ViewModelType 为空或无法解析 |
| PSG4003 | 错误，具名 Scoped 不受支持 |
| PSG4004 | 错误，导航和对话框共用一组视图键，窗口使用独立的键，组内键不能重复 |
| PSG4005 | 错误，开放泛型、文件局部类型或不可访问的类型 |
| PSG4006 | 错误，对话模型或窗口未满足 UI 约束 |
| PSG4007 | 错误，缺少注册所需的 Prism API |
| PSG4008 | 错误，未提供必填的 ViewModelType |

### 不变量

- 每个 partial 声明只提取自身的特性，单个错误不取消其他注册。
- 按导航、对话框、Singleton、Scoped、Transient 的次序生成。组内按语句的序数顺序排序，在收集、排序和发射期间响应取消。

## 参考

- `RegistrationGeneratorTests.cs`、`UiRegressionTests.cs`
- `tests/PrismContracts/verify.ps1` 用真实 Prism.Avalonia 8、DryIoc 和 Windows 上的 Prism.Wpf 9 验证注册与约束。

## 位置、等值和失效范围

每条注册先分为带位置的诊断输入和只含排序组、调用文本、检查文本、键的不可变 RegistrationCall。只有 Call 分支进入各自的 Collect。归并后以组、序号字符串稳定排序，用 EquatableArray 比较有序结果。重复键索引使用不可变集合和集合等值比较，哈希与枚举顺序无关。冲突诊断在原输入上关联这个索引。模块只投影程序集名称和是否存在导入注册。

| 编辑 | 必须保持 | 必须更新 |
| --- | --- | --- |
| 同树加注释或无关树编辑 | Ordered、DuplicateKeys、Emit 为 Cached | 重复键位置随新树移动 |
| 重命名或删除 | 仍有效的独立注册 | 模块文本，最后一项删除后消失 |
| 出现重复键 | 仍提供空模块入口 | 每个冲突位置上的 PSG4004 |

回归测试复用同一个 GeneratorDriver。源文本相等不足以证明缓存命中，需同时检查命名步骤和最终输出原因。
