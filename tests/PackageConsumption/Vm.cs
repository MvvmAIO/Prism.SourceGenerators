using Prism.SourceGenerators;

[BindableValidator]
public partial class Vm
{
    [ObservableProperty] private int _age;
    [DelegateCommand] private void Increase() => Age++;
    [AsyncDelegateCommand] private System.Threading.Tasks.Task LoadAsync() => System.Threading.Tasks.Task.CompletedTask;
}
