using System.Reflection;
using System.Runtime.Versioning;
using System.Windows.Input;
using Prism.Commands;
using Prism.Common;

var asset = args.Single();
string target = typeof(IAsyncCommand).Assembly.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName;
Console.WriteLine($"{target} on {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
Check(target == (asset.StartsWith("netstandard", StringComparison.Ordinal)
    ? $".NETStandard,Version=v{asset[11..]}"
    : $".NETCoreApp,Version=v{asset[3..]}"), "Wrong asset");

var failures = new List<string>();
foreach (bool generic in new[] { false, true })
{
    foreach (var test in new Func<bool, Task>[]
    {
        Reentrancy, Parallel, CancellingWait, CooperativeCancellation,
        TimeoutAndFactory, ExplicitToken, TokenlessTimeout, UiCancellation, FactoryFailure, CatchFailure, TimerOwnership
    })
    {
        try
        {
            await test(generic).WaitAsync(TimeSpan.FromSeconds(10));
            Console.WriteLine($"Passed {test.Method.Name} generic={generic}");
        }
        catch (Exception ex)
        {
            string message = $"{test.Method.Name} generic={generic}: {ex}";
            Console.Error.WriteLine(message);
            failures.Add(message);
        }
    }
}
await Multicast().WaitAsync(TimeSpan.FromSeconds(10));
Check(!((ICommand)new AsyncDelegateCommand<int>(_ => Task.CompletedTask)).CanExecute(null), "null int parameter");
Console.WriteLine("Passed multicast task, value task and null parameter checks");
Check(failures.Count == 0, string.Join(Environment.NewLine, failures));

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static (IAsyncCommand Command, Func<bool> Busy) Create(
    bool generic, Func<CancellationToken, Task> work, bool parallel = false, TimeSpan? timeout = null,
    Func<CancellationToken>? factory = null, Action<Exception>? handler = null, bool tokenless = false)
{
    if (generic)
    {
        var command = tokenless
            ? new AsyncDelegateCommand<string>(_ => work(default))
            : new AsyncDelegateCommand<string>((_, token) => work(token));
        if (parallel) command.EnableParallelExecution();
        if (timeout.HasValue) command.CancelAfter(timeout.Value);
        if (factory is not null) command.CancellationTokenSourceFactory(factory);
        if (handler is not null) command.Catch(handler);
        return (command, () => command.IsExecuting);
    }
    else
    {
        var command = tokenless
            ? new AsyncDelegateCommand(() => work(default))
            : new AsyncDelegateCommand(work);
        if (parallel) command.EnableParallelExecution();
        if (timeout.HasValue) command.CancelAfter(timeout.Value);
        if (factory is not null) command.CancellationTokenSourceFactory(factory);
        if (handler is not null) command.Catch(handler);
        return (command, () => command.IsExecuting);
    }
}

static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

static async Task Reentrancy(bool generic)
{
    int calls = 0, tokens = 0;
    var end = Signal();
    var (command, busy) = Create(generic, _ =>
        Interlocked.Increment(ref calls) == 1 ? end.Task : Task.CompletedTask,
        factory: () => { Interlocked.Increment(ref tokens); return default; });
    var events = new List<bool>();
    command.CanExecuteChanged += (_, _) => events.Add(command.CanExecute("x"));
    Task first = command.ExecuteAsync("x");
    await command.ExecuteAsync("x");
    await command.ExecuteAsync("x");
    await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(() => command.ExecuteAsync("x"))));
    Check(calls == 1 && tokens == 1 && busy() && !command.CanExecute("x"), $"Rejected calls changed state ({calls}, {tokens})");
    end.SetResult();
    await first;
    Check(!busy() && command.CanExecute("x") && events.SequenceEqual(new[] { false, true }), "Busy transitions");
}

static async Task Parallel(bool generic)
{
    int calls = 0;
    var end = Signal();
    var (command, busy) = Create(generic, _ => ++calls == 1 ? end.Task : Task.CompletedTask, parallel: true);
    Task first = command.ExecuteAsync("x");
    await command.ExecuteAsync("x");
    Check(calls == 2 && busy() && command.CanExecute("x"), "Early parallel completion released busy state");
    end.SetResult();
    await first;
    Check(!busy(), "Parallel completion");
}

static async Task CancellingWait(bool generic)
{
    using var source = new CancellationTokenSource();
    var end = Signal();
    var (command, busy) = Create(generic, _ => end.Task, tokenless: true);
    Task first = command.ExecuteAsync("x", source.Token);
    source.Cancel();
    Check(!first.IsCompleted && busy() && !command.CanExecute("x"), "Cancellation ended the wait while work remained");
    end.SetResult();
    await first;
    Check(!busy(), "Tokenless completion");

    var cancelled = Signal();
    end = Signal();
    (command, busy) = Create(generic, token =>
    {
        token.Register(() => cancelled.TrySetResult());
        return end.Task;
    }, timeout: TimeSpan.FromMilliseconds(30));
    first = command.ExecuteAsync("x");
    await cancelled.Task;
    Check(!first.IsCompleted && busy() && !command.CanExecute("x"), "Ignored cancellation released state");
    end.SetResult();
    await first;
}

static async Task CooperativeCancellation(bool generic)
{
    using var source = new CancellationTokenSource();
    var (command, busy) = Create(generic, token => Task.Delay(Timeout.Infinite, token));
    Task first = command.ExecuteAsync("x", source.Token);
    source.Cancel();
    await ExpectCancellation(first);
    Check(!busy(), "Cooperative cancellation");
}

static async Task ExpectCancellation(Task work)
{
    try
    {
        await work;
        throw new InvalidOperationException("Expected cancellation");
    }
    catch (OperationCanceledException) when (work.IsCanceled) { }
}

static async Task TimeoutAndFactory(bool generic)
{
    // A factory returning a non-cancellable token must not erase the timeout.
    var (command, _) = Create(generic, token => Task.Delay(Timeout.Infinite, token),
        timeout: TimeSpan.FromMilliseconds(30), factory: () => default);
    await ExpectCancellation(command.ExecuteAsync("x")).WaitAsync(TimeSpan.FromSeconds(3));
    using var source = new CancellationTokenSource();
    (command, _) = Create(generic, token => Task.Delay(Timeout.Infinite, token),
        timeout: TimeSpan.FromMilliseconds(40), factory: () => source.Token);
    await ExpectCancellation(command.ExecuteAsync("x")).WaitAsync(TimeSpan.FromSeconds(3));
    Check(!source.IsCancellationRequested, "Timeout cancelled the caller");
    (command, _) = Create(generic, token => Task.Delay(Timeout.Infinite, token),
        timeout: TimeSpan.FromMinutes(1), factory: () => source.Token);
    Task work = command.ExecuteAsync("x");
    source.Cancel();
    await ExpectCancellation(work);
}

static async Task ExplicitToken(bool generic)
{
    using var source = new CancellationTokenSource();
    var (command, busy) = Create(generic, token => Task.Delay(Timeout.Infinite, token),
        timeout: TimeSpan.FromMinutes(1), factory: () => throw new InvalidOperationException("Unexpected factory call"));
    Task first = command.ExecuteAsync("x", source.Token);
    source.Cancel();
    await ExpectCancellation(first);
    Check(!busy(), "Linked explicit cancellation did not finish");
}

static async Task TokenlessTimeout(bool generic)
{
    var end = Signal();
    var (command, busy) = Create(generic, _ => end.Task, tokenless: true, timeout: TimeSpan.FromMilliseconds(30));
    Task first = command.ExecuteAsync("x");
    Check(await Task.WhenAny(first, Task.Delay(250)) != first && busy() && !command.CanExecute("x"),
        "Timeout ended a tokenless command while its task was still running");
    end.SetResult();
    await first;
    Check(!busy(), "Tokenless work finished but the command is still busy");
}

static async Task UiCancellation(bool generic)
{
    var (command, busy) = Create(generic, token => Task.Delay(Timeout.Infinite, token), timeout: TimeSpan.FromMilliseconds(40));
    var context = new RecordingContext();
    context.Run(() => command.Execute("x"));
    await context.Finished.Task;
    Check(!busy() && context.Error is null, $"UI cancellation escaped: {context.Error}");

    var end = Signal();
    context = new RecordingContext();
    (command, busy) = Create(generic, _ => end.Task, timeout: TimeSpan.FromMilliseconds(30), tokenless: true);
    context.Run(() => command.Execute("x"));
    Check(await Task.WhenAny(context.Finished.Task, Task.Delay(250)) != context.Finished.Task && busy(),
        "Tokenless UI work was released by timeout");
    end.SetResult();
    await context.Finished.Task;
    Check(!busy() && context.Error is null, $"Tokenless UI timeout escaped: {context.Error}");

    foreach (Exception failure in new Exception[] { new FormatException(), new OperationCanceledException() })
    {
        context = new RecordingContext();
        (command, _) = Create(generic, _ => Task.FromException(failure));
        context.Run(() => command.Execute("x"));
        await context.Finished.Task;
        Check(context.Error == failure, "UI lost an unrelated exception");
    }
}

static async Task FactoryFailure(bool generic)
{
    int count = 0;
    var (command, busy) = Create(generic, _ => throw new InvalidOperationException("Delegate should not run"),
        factory: () => throw new FormatException(), handler: ex => { if (ex is FormatException) ++count; });
    await command.ExecuteAsync("x");
    Check(count == 1 && !busy(), "Factory failure did not reach Catch exactly once");

    (command, busy) = Create(generic, _ => Task.CompletedTask, factory: () => throw new FormatException());
    Task failed = command.ExecuteAsync("x");
    try { await failed; }
    catch (FormatException) when (failed.IsFaulted && !busy()) { return; }
    throw new InvalidOperationException("Factory failure did not fault the task");
}

static async Task CatchFailure(bool generic)
{
    var failure = new FormatException("handler");
    int count = 0;
    var (command, busy) = Create(generic, _ => Task.FromException(new InvalidOperationException()),
        handler: _ => { ++count; throw failure; });
    var context = new RecordingContext();
    Task? task = null;
    context.Run(() => task = command.ExecuteAsync("x"));
    try { await task!; }
    catch (Exception ex) when (ex == failure && count == 1 && !busy() && context.Error is null) { return; }
    throw new InvalidOperationException("Catch failure detached from ExecuteAsync");
}

static async Task TimerOwnership(bool generic)
{
    var cancelled = Signal();
    var (command, _) = Create(generic, token =>
    {
        token.Register(() => cancelled.TrySetResult());
        return Task.CompletedTask;
    }, timeout: TimeSpan.FromMilliseconds(100));
    await command.ExecuteAsync("x");
    Check(await Task.WhenAny(cancelled.Task, Task.Delay(400)) != cancelled.Task, "Timer survived execution");

    using var source = new CancellationTokenSource();
    (command, _) = Create(generic, token =>
    {
        token.Register(() => cancelled.TrySetResult());
        return Task.CompletedTask;
    }, factory: () => source.Token);
    await command.ExecuteAsync("x");
    source.Cancel();
    await cancelled.Task;
}

static async Task Multicast()
{
    var pending = Signal();
    int calls = 0;
    var handler = new MulticastExceptionHandler();
    Func<Exception, Task> callbacks = _ => pending.Task;
    callbacks += _ => { ++calls; return Task.CompletedTask; };
    handler.Register<Exception>(callbacks);
    Task work = handler.HandleAsync(new FormatException());
    Check(!work.IsCompleted, "First callback was not awaited");
    pending.SetResult();
    await work;
    Check(calls == 1, "Second callback was not called");
    pending = Signal();
    handler = new MulticastExceptionHandler();
    Func<Exception, ValueTask> values = _ => new ValueTask(pending.Task);
    values += _ => { ++calls; return ValueTask.CompletedTask; };
    handler.Register<Exception>(values);
    work = handler.HandleAsync(new FormatException());
    Check(!work.IsCompleted && calls == 1, "First ValueTask callback was not awaited");
    pending.SetResult();
    await work;
    Check(calls == 2, "Second ValueTask callback was not called");

    var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    handler = new MulticastExceptionHandler();
    Func<Exception, ValueTask<int>> withResult = _ => new ValueTask<int>(gate.Task);
    withResult += _ => new ValueTask<int>(++calls);
    handler.Register<Exception>(withResult);
    work = handler.HandleAsync(new FormatException());
    Check(!work.IsCompleted && calls == 2, "First ValueTask<T> callback was not awaited");
    gate.SetResult(1);
    await work;
    Check(calls == 3, "Second ValueTask<T> callback was not called");

    var failure = new FormatException();
    handler = new MulticastExceptionHandler();
    callbacks = _ => Task.FromException(failure);
    callbacks += _ => { ++calls; return Task.CompletedTask; };
    handler.Register<Exception>(callbacks);
    try { await handler.HandleAsync(new Exception()); }
    catch (Exception ex) when (ex == failure && calls == 3) { return; }
    throw new InvalidOperationException("Multicast failure was lost or later handlers ran");
}

sealed class RecordingContext : SynchronizationContext
{
    public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Exception? Error { get; private set; }
    public override void OperationCompleted() => Finished.TrySetResult();

    public override void Post(SendOrPostCallback d, object? state)
    {
        try { d(state); }
        catch (Exception ex) { Error = ex; }
    }

    public void Run(Action action)
    {
        SynchronizationContext? previous = Current;
        SetSynchronizationContext(this);
        try { action(); }
        finally { SetSynchronizationContext(previous); }
    }
}
