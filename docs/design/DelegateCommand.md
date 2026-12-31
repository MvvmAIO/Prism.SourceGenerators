# Design Doc: DelegateCommand

> **关联 ADR**：[ADR-003](../adr/ADR-003-bcl-commands-split-package.md)

## 概述

`DelegateCommandGenerator` 统一处理 `[DelegateCommand]` 与 `[AsyncDelegateCommand]`，解析 execute 签名、CanExecute、Catch、ObservesProperty。

## 实现概览

- 文件：`DelegateCommandGenerator.cs`
- Prism 版本探测决定 `AsyncDelegateCommand` 类型来源（框架 vs Bcl.Commands）
- C# 14+ 命令属性使用 `field ??=` 懒初始化
- C# 7.3：命令用 `_command ?? (_command = ...)` 延迟初始化，重复读取返回同一实例。

## 设计权衡

- `Task<TResult>` 经 async lambda 等待，结果不暴露到命令面。
- `ValueTask` 统一 `.AsTask()` 适配 Prism 构造函数。

## 已知局限

- `CancellationToken` + `Task<TResult>` / `ValueTask` 组合拒绝（PSG1001 或 PSG1002）。

## API 与契约

| 特性 | 说明 |
|------|------|
| `[DelegateCommand]` | `void` / `Task` / `ValueTask` / `Task<TResult>` 等生成 `DelegateCommand` / `AsyncDelegateCommand` |
| `[AsyncDelegateCommand]` | 支持 `EnableParallelExecution`、`CancelAfterMicroseconds`、`Catch` 等选项 |
| `[ObservesProperty]` | `CanExecute` 观察属性变化 |

生成 `{Method}Command` 属性（C# 14+ 使用 `field ??=`），使用 `[ObservesProperty]` 时按去重后的属性列表订阅，`[NotifyCanExecuteChangedFor]` 则在属性写入和验证完成后显式刷新命令。

命令属性名由共享 **Command Naming**（`NamingHelpers.GetCommandName`）派生：去掉末尾 `Async`，再一律追加 `Command`（与 `[NavigateCommand]` / `[ShowDialogCommand]` 相同）。可用特性上的 `CommandName` 覆盖。

### 诊断

| ID | 级别 | 触发条件 |
|----|------|----------|
| PSG0002 | Error | 含命令方法的类非 partial |
| PSG1001 | Error | `[DelegateCommand]` 签名无效 |
| PSG1002 | Error | `[AsyncDelegateCommand]` 签名无效 |
| PSG1003 | Error | 命令名无效或与已声明、待生成的成员冲突 |
| PSG1004 | Error | 取消工厂无效、超时越界或二者同时指定 |
| PSG1005 | Error | 同步命令使用不可为空的值类型参数 |
| PSG1006 | Warning | 同步命令使用可能为不可空值类型的类型参数 |
| PSG2001–2004 | Warning | Catch / CanExecute / Observes 未解析 |
| PSG2006 | Warning | CanExecute 签名不兼容 |
| PSG3002 | Error | 缺少 `AsyncDelegateCommand`（Prism 8 未装 Bcl.Commands） |

### 不变量

1. Prism 9+ 使用框架 `AsyncDelegateCommand`；Prism 8 使用 **Bcl.Commands**。
2. `CancellationToken` 与 `ValueTask` / `Task<TResult>` 组合受限（PSG1001）。
3. `ValueTask` 经 `.AsTask()` 接入 Prism 构造函数。

### 未发布的绑定规则

- 签名按标记方法的参数绑定。有重载时显式限定异步方法组的委托类型，避免把无令牌重载重新绑定到带令牌的构造函数。泛型方法及 `ref`、`out`、`in` 参数不适用。
- 参数类型及其数组元素、泛型实参的可访问性必须满足生成属性的公开范围。否则按对应特性报告 PSG1001 或 PSG1002。
- 同步命令请使用 `int?` 等允许 `null` 的参数。若泛型宿主的类型参数没有约束为引用类型，PSG1006 警告实际传入非可空值类型时可能在取命令时抛出异常，仍保留生成。使用 `where T : class`，或在 `where T : struct` 下改为 `T?` 参数。Prism 8 兼容包对异步值类型参数的 `ICommand.CanExecute(null)` 查询返回 `false`。
- `CanExecute` 委托转换由消费者编译器判断，无法绑定时不生成对应命令。`Catch` 支持可访问的继承成员，要求唯一可绑定的异常过滤器。同轮可见的 `ObservableProperty` 委托属性也可以用作保护条件。禁止使用 `async void` 方法作为异常处理程序，避免异常脱离命令任务。处理程序无效时保留命令并报告警告。
- 特性中 `CancelAfterMicroseconds` 与 `CancellationTokenSourceFactory` 互斥。时长以 100 纳秒为单位向零截断，生成区域无关的 `TimeSpan.FromTicks` 调用。-1000 微秒是无限等待，其余有效范围在旧目标上为 0 至 2,147,483,647,000 微秒。在提供 `TimeSpan.FromMicroseconds` 的目标上，上限为 4,294,967,294,000 微秒。计时器实际按毫秒调度。
- 在 Prism 8 兼容包中，执行权覆盖底层任务的完整生命周期。并发模式按活动次数计算忙碌状态。超时源随任务结束释放，调用方的令牌源由调用方持有。异常处理器自身的失败经可等待任务传播。Prism 9 运行时行为由框架实现决定。

### 不在范围内

- `ICommand` 以外的 UI 绑定框架。

## 参考

- `Prism.SourceGenerators.Integration.Tests` — PSG3002
- `tests/BclCommands/Test.ps1` — 四个 Prism 8 兼容产物的异步生命周期
- `tests/BclCommandConsumer/Test.ps1` — Prism 8 和 9 的编译、运行和别名检查
- [CancellationTokenSource.CancelAfter(TimeSpan)](https://learn.microsoft.com/dotnet/api/system.threading.cancellationtokensource.cancelafter)

## 与可观察属性共享名称空间

命令属性及其存储需要避开输入成员。命令名还要避开同轮生成的通知成员和 OnXChanging、OnXChanged 钩子，冲突使用 PSG1003。没有相应生成目标的普通类仍可使用这些名称。参数观察列表的语法回退路径使用当前取消令牌。
