# Design Doc: NavigationAware

> **关联 ADR** [ADR-004](../adr/ADR-004-prism8-prism9-api-resolution.md)

## API 与契约

对 `partial class` 或 `partial record class` 使用 `[NavigationAware]`，生成 `INavigationAware` 对应的生命周期成员。Prism 8 从平台包解析 `Prism.Regions.INavigationAware`。Prism 9 使用 `Prism.Navigation.Regions` 中的 `INavigationAware`，仅引用 Core 9 时实现 `IRegionAware`。`OnNavigatedToCore` 和 `OnNavigatedFromCore` 是可选的 `partial void` 钩子。

判断钩子默认返回 `true`。可以在目标类型上写 `private partial bool IsNavigationTargetCore(NavigationContext navigationContext) => false;`，生成器只补声明。也可提供同签名的普通方法。

## 参数绑定

`[FromNavigationParameter]` 与 `[ObservableProperty]` 配合使用。`OnNavigatedTo` 在调用 `OnNavigatedToCore` 之前，对 `NavigationContext.Parameters` 调用 `TryGetValue<T>`，命中时通过 `this.` 限定的属性 setter 写入值，未命中时保留当前值。

未提供键时使用生成的属性名。命名参数 `Key` 优先于构造参数。显式空白键产生错误。静态成员、被隐藏的继承成员、不可访问的 setter 或仅允许 `init` 的属性会被跳过并发出警告。错误阻止该类型生成生命周期成员，警告只跳过对应绑定。

## 诊断

| ID | 说明 |
|----|------|
| PSG0007 | 类须为 partial |
| PSG7006–PSG7008 | `[FromNavigationParameter]` 目标、ObservableProperty 要求和空白键 |
| PSG7009 | 缺少所需 Prism API |
| PSG7011 | 绑定属性不可写或被隐藏 |

## 参考

- `NavigationDialogGeneratorTests.cs`、`UiRegressionTests.cs`
- `tests/PrismContracts/verify.ps1` 验证生命周期返回值、继承成员、特殊键与实际读回值。

## 分部声明与取消

不可重复的类特性由首个标注的分部声明负责输出。保留 CS0579，避免重复 hint 影响其他类型。分部检查和决策钩子解析将调用方取消令牌传给语法读取。
