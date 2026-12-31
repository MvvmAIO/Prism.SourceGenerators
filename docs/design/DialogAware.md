# Design Doc: DialogAware

> **关联 ADR** [ADR-004](../adr/ADR-004-prism8-prism9-api-resolution.md)

## API 与契约

对 `partial class` 或 `partial record class` 使用 `[DialogAware]`，生成 `IDialogAware` 对应的生命周期成员。Prism 8 从平台包解析 `Prism.Services.Dialogs.IDialogAware`，`RequestClose` 是事件。已有或当前轮由 `[ObservableProperty]` 生成的 `Title` 必须是公开可读的 `string` 实例属性，满足要求时会被复用。仅基类存在私有标题时可在当前类生成公开标题。其余情况生成默认值为空字符串的 `Title`，有 `SetProperty` 时通过它更新。Prism 9 的 `Prism.Dialogs.IDialogAware` 没有 `Title`，改由视图或窗口负责标题，`RequestClose` 是 `DialogCloseListener` 属性。`OnDialogOpenedCore` 和 `OnDialogClosedCore` 是可选的 `partial void` 钩子。

判断钩子默认返回 `true`。可以在目标类型上写 `private partial bool CanCloseDialogCore() => false;`，生成器只补声明。也可提供同签名的普通方法。

## 参数绑定

`[FromDialogParameter]` 与 `[ObservableProperty]` 配合使用。`OnDialogOpened` 在调用 `OnDialogOpenedCore` 之前，对 `IDialogParameters` 调用 `TryGetValue<T>`，命中时通过 `this.` 限定的属性 setter 写入值，未命中时保留当前值。

未提供键时使用生成的属性名。命名参数 `Key` 优先于构造参数。显式空白键产生错误。静态成员、被隐藏的继承成员、不可访问的 setter 或仅允许 `init` 的属性会被跳过并发出警告。错误阻止该类型生成生命周期成员，警告只跳过对应绑定。

## 诊断

| ID | 说明 |
|----|------|
| PSG0008 | 类须为 partial |
| PSG7103–PSG7105 | `[FromDialogParameter]` 目标、ObservableProperty 要求和空白键 |
| PSG7106 | 缺少所需 Prism API |
| PSG7107 | Prism 8 所需的公开字符串标题与当前类的成员冲突 |
| PSG7011 | 绑定属性不可写或被隐藏 |

## 参考

- `NavigationDialogGeneratorTests.cs`、`UiRegressionTests.cs`
- `tests/PrismContracts/verify.ps1` 验证生命周期返回值、继承成员、特殊键与实际读回值。

## 分部声明与取消

不可重复的类特性由首个标注的分部声明负责输出。保留 CS0579，避免重复 hint 影响其他类型。分部检查和决策钩子解析将调用方取消令牌传给语法读取。
