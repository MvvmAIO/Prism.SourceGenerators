# Design Doc: DialogServiceCommand

> **关联 ADR** [ADR-004](../adr/ADR-004-prism8-prism9-api-resolution.md)

## API 与契约

```csharp
using Prism.Dialogs;
using Prism.SourceGenerators;

public partial class Shell(IDialogService dialogs)
{
    [ShowDialogCommand(Name = "Confirm")]
    private void OpenAsync() { }

    partial void OnOpenAsyncDialogClosed(IDialogResult result) { }
}
```

- 示例使用 Prism 9 和 C# 12。Prism 8 需引用平台包并改用 `Prism.Services.Dialogs`。
- 命令名默认去掉方法名末尾的 `Async` 后追加 `Command`。`OpenCommand` 是同步 `DelegateCommand`，传入名称 `"Confirm"`、空参数和关闭回调。不会调用标记方法体。
- 关闭回调为 `On{MethodName}DialogClosed`，保留 `Async`。`Name` 和 `CommandName` 均不改变回调名。展示调用和回调转发使用内联委托，不保留额外的辅助方法名称。两个同名重载不能同时标注。
- `PrismServiceLookup` 从可访问的字段、带可见 getter 的属性或主构造函数参数解析服务。可通过 `DialogServiceMember` 指定。混合引用时按服务的实际类型选择 Prism 8 的实例方法或 Prism 9 的扩展方法及对应的 `IDialogResult`。

## 诊断

| ID | 说明 |
|----|------|
| PSG1003 | 命令名称无效或命令、回调冲突 |
| PSG7101 | 找不到指定的或可用的 `IDialogService` |
| PSG7102 | 对话框 `Name` 必填 |
| PSG7106 | 缺少对话框 API |

## 参考

- `DialogServiceCommandGeneratorTests.cs`、`UiRegressionTests.cs`
- `tests/PrismContracts/verify.ps1` 用真实服务接口验证回调。视图注册见 [Register](Register.md)。
