using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Prism.SourceGenerators;

static void Check(INotifyDataErrorInfo vm, Action validate)
{
    validate();
    if (!vm.HasErrors || !vm.GetErrors("Name").GetEnumerator().MoveNext())
        throw new InvalidOperationException("Required property was stripped: " + vm.GetType());
    Console.WriteLine("PASS " + vm.GetType());
}

// No static reads or writes of Name. Reflection is its only consumer.
var inline = new Inline();
Check(inline, inline.ValidateAllProperties);
var inherited = new Inherited();
Check(inherited, inherited.ValidateAllProperties);
var derived = new Derived();
Check(derived, derived.ValidateAllProperties);
var manual = new Manual();
Check(manual, manual.ValidateAllProperties);

var automatic = new Automatic();
automatic.Name = null;
if (!automatic.HasErrors)
    throw new InvalidOperationException("The generated setter lost validation.");
foreach (var error in automatic.GetErrors(nameof(Automatic.Name)))
{
    if (!error.ToString()!.Contains("Contact"))
        throw new InvalidOperationException("Display metadata was stripped.");
}
automatic.Name = "Ada";
if (automatic.HasErrors)
    throw new InvalidOperationException("A corrected value must clear the error.");
Console.WriteLine("PASS Automatic");

var full = new Child();
Check(full, full.ValidateAllProperties);

[BindableValidator] public partial class Automatic : Parent
{
    [ObservableProperty, NotifyDataErrorInfo, Required(ErrorMessage = "{0} required"), Display(Name = "Contact")]
    public partial string? Name { get; set; } = "initial";
}
[BindableValidator] public partial class Child : NotifyingParent
{
    [Required] public string? Name { get; set; }
}
public class NotifyingParent : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void RaisePropertyChanged(string? name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
public class Parent { }
[BindableValidator] public partial class Inline : Parent
{
    [Required] public string? Name { get; set; }
}
[BindableValidator] public partial class Inherited
{
    [Required] public string? Name { get; set; }
}
[BindableValidator] public partial class Root : Parent { }
public sealed class Derived : Root
{
    [Required] public string? Name { get; set; }
}
public class Manual : BindableValidator
{
    [Required] public string? Name { get; set; }
}
