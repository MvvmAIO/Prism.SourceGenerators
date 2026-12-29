using System;
using System.Threading;
using System.Threading.Tasks;
using Prism.SourceGenerators;

class Parent : Prism.Mvvm.BindableBase
{
    protected int Handled;
    protected void Handle(FormatException exception) => Handled++;
    protected bool CanWrite(object text) => text is string;
}

partial class WithReference<T> : Prism.Mvvm.BindableBase where T : class
{
    [ObservableProperty] private Func<bool> _ready = () => true;
    [DelegateCommand(CanExecute = nameof(Ready))] private void Check() { }
    [DelegateCommand] private void Run(T value) { }
}

partial class WithValue<T> where T : struct
{
    [DelegateCommand] private void Run(T? value) { }
}

partial class Program : Parent
{
    public int Value { get; private set; }

    [DelegateCommand(CanExecute = nameof(CanWrite))]
    [ObservesProperty(nameof(Value), nameof(Value))]
    [ObservesProperty(nameof(Value))]
    private void Write(string text) => Value = text.Length;

    [DelegateCommand]
    private void Set(int? optional) => Value = optional ?? -1;

    [AsyncDelegateCommand(Catch = nameof(Handle))]
    private Task Fail() => Task.FromException(new FormatException());

    [DelegateCommand]
    private Task Load() => Task.CompletedTask;

    private Task Load(CancellationToken token) => throw new InvalidOperationException("Wrong overload");

    [AsyncDelegateCommand(CancelAfterMicroseconds = 100000)]
    private async Task Wait(CancellationToken token)
    {
        if (!token.CanBeCanceled)
            throw new InvalidOperationException("Missing timeout");
        try
        {
            await Task.Delay(5000, token);
            throw new InvalidOperationException("Timeout did not fire");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Value = 42;
        }
    }

    private static async Task Main()
    {
        var safe = new WithReference<string>();
        safe.RunCommand.Execute("ok");
        if (!safe.CheckCommand.CanExecute())
            throw new InvalidOperationException("Same-build generated guard failed");
        new WithValue<int>().RunCommand.Execute(null);
        var vm = new Program();
        if (!vm.WriteCommand.CanExecute("ok"))
            throw new InvalidOperationException("Contravariant CanExecute failed");
        vm.WriteCommand.Execute("ok");
        if (vm.Value != 2)
            throw new InvalidOperationException("Execute failed");
        vm.SetCommand.Execute(null);
        if (vm.Value != -1)
            throw new InvalidOperationException("Nullable parameter failed");

#if !ALIAS_ONLY
        await vm.LoadCommand.Execute();
        await vm.FailCommand.Execute();
        await vm.WaitCommand.Execute();
        if (vm.Handled != 1 || vm.Value != 42)
            throw new InvalidOperationException("Inherited Catch or cooperative timeout failed");
        Console.WriteLine($"{typeof(Prism.Mvvm.BindableBase).Assembly.FullName} on {Environment.Version}: timeout/catch/overloads/observation/nullable/generic/guard passed");
#else
        await Task.Yield();
#endif
    }
}
