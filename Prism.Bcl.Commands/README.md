# MvvmAIO.Prism.Bcl.Commands

**Prism 8** companion library that provides **`AsyncDelegateCommand`**, **`AsyncDelegateCommand<T>`**, and **`IAsyncCommand`** for apps using **Prism.Core 8.1.97** together with [MvvmAIO.Prism.SourceGenerators](https://www.nuget.org/packages/MvvmAIO.Prism.SourceGenerators).

> **Prism 9+** already ships these types — you do **not** need this package if you're on Prism 9 or later.

## When Do You Need This?

| Scenario | Need this package? |
|----------|-------------------|
| Prism.Core **8.1.97** + `[AsyncDelegateCommand]` source generator | **Yes** |
| Prism.Core **8.1.97** + hand-written `AsyncDelegateCommand` | **Yes** |
| Prism **9.0+** (any usage) | **No** — types already included |
| Only using synchronous `[DelegateCommand]` on Prism 8 | **No** |

Without this package on Prism 8, the analyzer reports **PSG3002** — `AsyncDelegateCommand` type not found.

## Installation

```xml
<PackageReference Include="MvvmAIO.Prism.Bcl.Commands" Version="0.8.3" />
```

Or:

```bash
dotnet add package MvvmAIO.Prism.Bcl.Commands
```

> You also need [`MvvmAIO.Prism.SourceGenerators`](https://www.nuget.org/packages/MvvmAIO.Prism.SourceGenerators) for the Roslyn generators and attribute definitions.

## What's Included

| Type | Description |
|------|-------------|
| `AsyncDelegateCommand` | Non-generic async command with `Func<Task>` / `Func<CancellationToken, Task>` |
| `AsyncDelegateCommand<T>` | Generic async command with `Func<T, Task>` / `Func<T, CancellationToken, Task>` |
| `IAsyncCommand` | Async command abstraction (`ExecuteAsync` with optional `CancellationToken`) |

### Fluent API

Both `AsyncDelegateCommand` and `AsyncDelegateCommand<T>` support Prism 9–style fluent chaining:

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using Prism.SourceGenerators;

public partial class EditorViewModel
{
    public string LastError { get; private set; } = string.Empty;

    [AsyncDelegateCommand(
        CanExecute = nameof(CanSave),
        CancelAfterMicroseconds = 2_000_000,
        Catch = nameof(HandleError))]
    private Task SaveAsync(CancellationToken ct) => Task.Delay(100, ct);

    private bool CanSave() => LastError.Length == 0;
    private void HandleError(InvalidOperationException ex) => LastError = ex.Message;
}
```

Available fluent methods:
- `.EnableParallelExecution()` — allow concurrent executions
- `.CancelAfter(TimeSpan)` — request cooperative cancellation after a timeout
- `.CancellationTokenSourceFactory(Func<CancellationToken>)` — custom token source
- `.Catch(Action<Exception>)` / `.Catch<TException>(Action<TException>)` — error handling
- `.ObservesProperty(() => Property)` — re-evaluate `CanExecute` on property change
- `.ObservesCanExecute(() => BoolProperty)` — bind `CanExecute` to a boolean property

## Execution and cancellation (unreleased)

By default only one execution can run at a time. A rejected call does not create a token, invoke the delegate, or release the active call. With parallel execution enabled, `IsExecuting` stays true until the last operation finishes.

- Pass a `CancellationToken` to the method and forward it to cancellable operations. A tokenless delegate runs to completion. Cancellation never releases the busy state while the underlying task is still running.
- The generator accepts either `CancelAfterMicroseconds` or `CancellationTokenSourceFactory` per attribute (**PSG1004**). With hand-written Prism 8 commands, combining `.CancelAfter(...)` and `.CancellationTokenSourceFactory(...)` links the two cancellation requests. An explicit execution token replaces the factory token. The command disposes its own timer and linked source when the work ends. Callers own their cancellation sources.
- Await `IAsyncCommand.ExecuteAsync` to observe unhandled exceptions and cancellation. For `ICommand.Execute`, cooperative cancellation from the active token is handled locally. Other unhandled exceptions are posted to the calling synchronization context.
- A registered `Catch` handler runs inside the execution task. If it throws, the task faults with the handler exception. `MulticastExceptionHandler.HandleAsync` waits for each callback returning a `Task`, `ValueTask`, or `ValueTask<T>` in registration order and stops at the first failure.

## Compatibility

| | Supported |
|---|-----------|
| Target frameworks | .NET Standard 2.0 and 2.1, .NET 8.0 and 10.0 |
| Prism.Core | 8.1.97 |
| Dependencies | `Prism.Core` 8.1.97, `System.Threading.Tasks.Extensions` 4.6.3 (netstandard2.0 only) |

## Typical Project Setup (Prism 8)

```xml
<ItemGroup>
    <!-- Source generators + attributes -->
    <PackageReference Include="MvvmAIO.Prism.SourceGenerators" Version="0.8.3" />
    <!-- Async command types for Prism 8 -->
    <PackageReference Include="MvvmAIO.Prism.Bcl.Commands" Version="0.8.3" />
    <!-- Prism framework -->
    <PackageReference Include="Prism.Core" Version="8.1.97" />
</ItemGroup>
```

## Resources

- 📖 [Full documentation (GitHub)](https://github.com/MvvmAIO/Prism.SourceGenerators)
- 📖 [Web docs (VitePress)](https://mvvmaio.github.io/Prism.SourceGenerators.Docs/)
- 🧪 [Samples (Avalonia)](https://github.com/MvvmAIO/Prism.SourceGenerators.Samples)
- 📋 [Changelog](https://github.com/MvvmAIO/Prism.SourceGenerators/blob/master/CHANGELOG.md)
- 🐛 [Issues](https://github.com/MvvmAIO/Prism.SourceGenerators/issues)

## License

MIT — see [LICENSE](https://github.com/MvvmAIO/Prism.SourceGenerators/blob/master/LICENSE.txt).
