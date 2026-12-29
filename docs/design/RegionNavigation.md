# Design Doc: RegionNavigation

## 概述

`RegionNavigationGenerator` 处理 `[NavigateCommand]` 和 `[NavigateOnChanged]`。它调用区域管理器，不使用 MAUI 的 `INavigationService`。

## API 与契约

```csharp
using Prism.Mvvm;
using Prism.Navigation.Regions;
using Prism.SourceGenerators;

public record Page(string Key);
public record Choice(Page? Child);

public partial class Shell(IRegionManager manager) : BindableBase
{
    [NavigateCommand(Region = "R", Target = "T")]
    private void GoAsync() { }

    [ObservableProperty]
    [NavigateOnChanged(Region = "R", TargetMember = "Child.Key")]
    private Choice? _selected;
}
```

- 上例使用 Prism 9 和 C# 12。Prism 8 需引用平台包并改用 `Prism.Regions`。`GoCommand` 为同步 `DelegateCommand`，直接调用导航服务，标记方法体不会执行。默认名称去掉末尾的 `Async` 再追加 `Command`，支持显式 `CommandName`。
- `PrismServiceLookup` 从可访问的字段、带可见 getter 的属性和主构造函数参数解析 `IRegionManager`，支持 `RegionManagerMember`。Prism 9 的双参数导航扩展使用完全限定名。命令生成不依赖 `INavigationAware`。
- `TargetMember` 相对于新值求值。单成员可写 `nameof(Page.Key)`，多段使用 `"Child.Key"`。生成前检查各段可读性，目标应为 `string` 或 `System.Uri`。新值、中间成员或最终目标为 null 时跳过导航。
- `NavigateOnChanged` 与 `ObservableProperty` 作用于同一字段或分部属性。`OnSelectedChanged` 在 `SetProperty` 更新值后执行，随后仍可能发生属性通知、依赖属性通知和命令刷新。此特性占用单参数 `OnSelectedChanged` 的实现。

## 诊断

| ID | 范围 |
|----|------|
| PSG1003 | 命令名称无效或冲突 |
| PSG7001 | 找不到指定的或可用的区域管理器 |
| PSG7002–7005 | Region、Target、ObservableProperty、TargetMember 要求 |
| PSG7009 | 缺少所需区域 API |
| PSG7010 | 目标路径不可读或结果类型无效 |

## 参考

- `RegionNavigationGeneratorTests.cs`、`UiRegressionTests.cs`
- `tests/PrismContracts/verify.ps1` 检查真实 Prism 接口的参数、清空选择和通知顺序。
