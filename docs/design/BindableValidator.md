# Design Doc: BindableValidator

## 概述

`BindableValidatorGenerator` 生成验证基类；`ObservablePropertyGenerator` 在 `[NotifyDataErrorInfo]` 路径注入 `ValidateProperty`。

## 实现概览

- `BindableValidatorGenerator.cs`
- 0.4.0 自 `ObservableValidator` 更名为 `BindableValidator`

## API 与契约

| 特性 | 说明 |
|------|------|
| `[BindableValidator]` | 按基类和类型形态选择继承或内联实现 `INotifyDataErrorInfo` |
| `[NotifyDataErrorInfo]` | 与 `[ObservableProperty]` 联用或类级；setter 内调用 `ValidateProperty` |

可以显式继承 `Prism.SourceGenerators.BindableValidator`，也可以标注 `[BindableValidator]`。

- 普通类没有显式基类时，生成分部声明继承 Core 中的 `BindableValidator`。
- 显式指定 `object`、已有其他基类或使用 record class 时，保留基类并内联验证。已有 Prism 通知基类时只需生成验证成员。
- 同轮生成的父类也能向子类提供验证能力。`[NotifyDataErrorInfo]` 的类级标记仅作用于当前类的公开可读属性，派生类可在自己的类型或单个成员上启用该特性。

### 诊断

| ID | 说明 |
|----|------|
| PSG0005 | `[BindableValidator]` 类非 partial |
| PSG0006 | `[BindableValidator]` 仅用于 class |
| PSG5001 | `[NotifyDataErrorInfo]` 缺少验证基类或生成标记 |
| PSG5003 | DataAnnotations 需要公开 getter |
| PSG5004 | 缺少兼容的通知或验证方法 |

### 不变量

- `ValidationAttribute` 在 partial property 模式保留于用户声明，不重复到生成 partial。

- 各次验证使用独立的 `ValidationContext`，保留 Core 构造器指定的服务和初始条目。对象级错误使用空字符串作键。`GetErrors(null)` 和 `GetErrors("")` 保持返回所有错误的只读快照，`ClearErrors("")` 仅清除对象级错误。
- 批量替换错误集合完成后才发送 `ErrorsChanged`。回调再次修改错误集合时，外层批次停止发送过期通知。`HasErrors` 直接取决于当前集合。
- 自动验证在 `SetProperty` 成功后读取属性的当前值，并先于显式命令刷新执行。

## 参考

- `ValidationTests.cs`
- `Prism.SourceGenerators.Integration.Tests/ObservableRegressionTests.cs`

## 重入和批量通知

全量验证先一次替换状态，再分发 ErrorsChanged。事件处理程序清除单项时，其余属性仍须收到通知。嵌套批次接收尚未分发的键，前一批不再发送过期通知。Core 与内联实现使用相同语义。GetErrors 返回只读集合。
