using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Prism.SourceGenerators;
using Prism.Ioc;
#if PRISM8
using Prism.Regions;
using Prism.Services.Dialogs;
using DryIoc;
#else
using Prism.Navigation.Regions;
using Prism.Dialogs;
using Prism.Navigation;
#if !WINDOWS
using INavigationAware = Prism.Navigation.Regions.IRegionAware;
#endif
#endif

namespace PrismContracts;

internal static class Program
{
    public static void Main()
    {
        var regions = DispatchProxy.Create<IRegionManager, RecordingProxy>();
        var dialogs = DispatchProxy.Create<IDialogService, RecordingProxy>();
        var vm = new ViewModel(regions, dialogs);
        var calls = ((RecordingProxy)(object)regions).Calls;
        vm.GoCommand.Execute();
        Check(calls.Single() == "Content:Dashboard", "primary constructor command");
        vm.OpenCommand.Execute();
        Check(vm.Closed, "dialog callback");
#if MIXED
        var oldDialogs = DispatchProxy.Create<Prism.Services.Dialogs.IDialogService, RecordingProxy>();
        var legacy = new LegacyDialog(oldDialogs);
        legacy.OpenCommand.Execute();
        Check(legacy.Closed, "legacy callback in a mixed compilation");
#endif

        vm.PropertyChanged += (_, args) => calls.Add(args.PropertyName!);
        vm.Selected = new Selection("outer", new PageItem("inner"));
        vm.Selected = null;
        vm.Selected = new Selection("outer", null);
        Check(calls.SequenceEqual(new[] { "Content:Dashboard", "Content:inner", "Selected", "Selected", "Selected" }),
            "nested path, clearing and event order");
        vm.UriSelection = new UriLink(new Uri("uri-target", UriKind.Relative));
        vm.UriSelection = new UriLink(null);
        Check(calls.Count(c => c == "Content:uri-target") == 1, "nullable Uri target");
        Check(!((IDialogAware)vm).CanCloseDialog() && ((IDialogAware)new Defaults()).CanCloseDialog(),
            "dialog hook and fallback");

        var parameters = new DialogParameters
        {
            { "Id", 11 }, { "IdValue", 23 }, { "a\n\"b\\c", 29 }, { "Title", "received" },
            { "Inherited", 41 }
        };
        vm.OnDialogOpened(parameters);
        Check(vm.Id == 11 && vm.IdValue == 23 && vm.Exact == 29 && vm.Title == "received", "dialog binding");
        Check(vm.ReadInherited == 41, "protected parameter binding");
#if PRISM8
        Check(new Defaults().Title == string.Empty, "default title");
#endif
        var context = new NavigationContext(null!, new Uri("page", UriKind.Relative));
        context.Parameters.Add("Id", 12);
        context.Parameters.Add("IdValue", 24);
        context.Parameters.Add("a\n\"b\\c", 30);
        Check(!((INavigationAware)vm).IsNavigationTarget(context) &&
              ((INavigationAware)new Defaults()).IsNavigationTarget(context), "navigation hook and fallback");
        vm.OnNavigatedTo(context);
        Check(vm.Id == 12 && vm.IdValue == 24 && vm.Exact == 30, "navigation binding");
#if PRISM8
        var container = new Prism.DryIoc.DryIocContainerExtension();
        IContainerRegistry registry = container;
        registry.Register<IService, DefaultService>();
        registry.RegisterDialogWindow<DialogWindow>();
        registry.RegisterGeneratedTypes();
        var first = container.Resolve(typeof(IService), "blue");
        registry.RegisterGeneratedTypes();
        Check(first is Blue && ReferenceEquals(first, container.Resolve(typeof(IService), "blue")), "conditional singleton");
        Check(container.Resolve(typeof(IService)) is DefaultService &&
              container.Resolve(typeof(IService), "red") is Red &&
              container.Resolve(typeof(IService), "a\n\"b\\c") is Red, "named mappings and escaping");
        Check(container.Resolve(typeof(object), "pageA") is First.Page &&
              container.Resolve(typeof(object), "pageB") is Second.Page, "distinct view keys");
        var windows = container.Instance.GetServiceRegistrations().Where(x => x.ServiceType == typeof(IDialogWindow)).ToArray();
        Console.WriteLine(string.Join(", ", windows.Select(w => $"{w.ImplementationType?.Name}={w.OptionalServiceKey}")));
        Check(container.Resolve(typeof(IDialogWindow)) is DefaultWindow &&
              container.Resolve(typeof(IDialogWindow), "other") is OtherWindow, "resolved windows");
        Check(windows.Any(x => x.ImplementationType == typeof(DefaultWindow) && x.OptionalServiceKey is DefaultKey) &&
              windows.Any(x => x.ImplementationType == typeof(OtherWindow) && Equals(x.OptionalServiceKey, "other")),
              "default and named windows");
#endif
        Console.WriteLine($"PASS {typeof(IRegionManager).Assembly.FullName} {string.Join(", ", calls)}");
    }

    private static void Check(bool value, string name)
    {
        if (!value) throw new InvalidOperationException(name);
    }
}

public class RecordingProxy : DispatchProxy
{
    public List<string> Calls { get; } = new();

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == "RequestNavigate")
        {
            Calls.Add($"{args![0]}:{args[1]}");
        }
        else if (method.Name == "ShowDialog" && Equals(args![0], "Confirm"))
        {
#if PRISM8
            ((Action<IDialogResult>)args[2]!)(new DialogResult());
#else
#if MIXED
            if (args[2] is Action<Prism.Services.Dialogs.IDialogResult> legacy)
            {
                legacy(new Prism.Services.Dialogs.DialogResult());
                return null;
            }
#endif
            ((DialogCallback)args[2]!).Invoke(new DialogResult()).GetAwaiter().GetResult();
#endif
        }
        else throw new InvalidOperationException(method.Name);
        return null;
    }
}

public record UriLink(Uri? Target);
public record PageItem(string Key);
public record Selection(string Key, PageItem? Child);

public partial class Base : Prism.Mvvm.BindableBase
{
    [FromDialogParameter, ObservableProperty(PropertyAccess.Protected)] private int _inherited;
    public int ReadInherited => Inherited;
}

[DialogAware]
[NavigationAware]
// The primary parameter intentionally shares the name used in OnSelectedChanged.
public partial class ViewModel(IRegionManager value, IDialogService ds) : Base
{
    [FromNavigationParameter, FromDialogParameter, ObservableProperty] private int _id;
    [FromNavigationParameter, FromDialogParameter, ObservableProperty] private int _idValue;
    [FromNavigationParameter(Key = "a\n\"b\\c"), FromDialogParameter("a\n\"b\\c"), ObservableProperty] private int _exact;
    [FromDialogParameter, ObservableProperty] private string _title = "";
    [ObservableProperty, NavigateOnChanged(Region = "Content", TargetMember = "Child.Key")]
    private Selection? _selected;

    [ObservableProperty, NavigateOnChanged(Region = "Content", TargetMember = nameof(UriLink.Target))]
    private UriLink? _uriSelection;

    [NavigateCommand(Region = "Content", Target = "Dashboard")]
    private void GoAsync() { }

    [ShowDialogCommand(Name = "Confirm")]
    private void OpenAsync() { }
    public bool Closed { get; private set; }
    partial void OnOpenAsyncDialogClosed(IDialogResult result) => Closed = true;
#if PRISM8
    public void Close() => RequestClose?.Invoke(new DialogResult());
#endif
    private partial bool CanCloseDialogCore() => false;
    private partial bool IsNavigationTargetCore(NavigationContext navigationContext) => false;
}

[DialogAware]
[NavigationAware]
public partial class Defaults : Prism.Mvvm.BindableBase
{
#if PRISM8
    public void Close() => RequestClose?.Invoke(new DialogResult());
#endif
}

public interface IService { }
public class DefaultService : IService { }
[RegisterSingleton<IService>(Name = "blue", IfNotRegistered = true)]
public class Blue : IService { }
[RegisterTransient<IService>(Name = "a\n\"b\\c", IfNotRegistered = true)]
public partial class Red : IService { }
[RegisterScoped] public class Scoped { }

#if PRISM8 || WINDOWS
[RegisterDialog(ViewModelType = typeof(ViewModel), Name = "Confirm")]
public class DialogView { }
#if PRISM8
// Resolve the actual Avalonia IDialogWindow contract without creating a native window.
public class HeadlessWindow : IDialogWindow
{
    public object Content { get; set; } = null!;
    public object DataContext { get; set; } = null!;
    public IDialogResult Result { get; set; } = null!;
    public Avalonia.Controls.WindowBase Owner => throw new NotSupportedException();
    public void Show() => throw new NotSupportedException();
    public void Close() => throw new NotSupportedException();
    public System.Threading.Tasks.Task ShowDialog(Avalonia.Controls.Window owner) => throw new NotSupportedException();
    public event EventHandler Opened { add { } remove { } }
    public event EventHandler Closed { add { } remove { } }
    public event EventHandler<Avalonia.Controls.WindowClosingEventArgs>? Closing { add { } remove { } }
}
[RegisterDialogWindow] public class DefaultWindow : HeadlessWindow { }
[RegisterDialogWindow(Name = "other")] public class OtherWindow : HeadlessWindow { }
#else
[RegisterDialogWindow] public class DefaultWindow : DialogWindow { }
[RegisterDialogWindow(Name = "other")] public class OtherWindow : DialogWindow { }
#endif
public class First { [RegisterForNavigation<ViewModel>(Name = "pageA")] public class Page { } }
public class Second { [RegisterForNavigation<ViewModel>(Name = "pageB")] public class Page { } }
#endif

#if MIXED
public partial class LegacyDialog(Prism.Services.Dialogs.IDialogService service)
{
    public bool Closed { get; private set; }
    [ShowDialogCommand(Name = "Confirm")]
    private void OpenAsync() { }
    partial void OnOpenAsyncDialogClosed(Prism.Services.Dialogs.IDialogResult result) => Closed = true;
}
#endif

#if INVALID_REGISTRATIONS
[RegisterForNavigation<ViewModel>(Name = "Shared")] public class NavigationView { }
[RegisterDialog<ViewModel>(Name = "Shared")] public class SharedDialog { }

[RegisterScoped(Name = "blue")]
[RegisterScoped<IService>(Name = "green")]
public class BadScoped : IService { }

[RegisterSingleton<IService>]
[RegisterDialog(ViewModelType = null!)]
[RegisterDialog<DefaultService>]
[RegisterDialogWindow]
public class BadView { }
#endif
