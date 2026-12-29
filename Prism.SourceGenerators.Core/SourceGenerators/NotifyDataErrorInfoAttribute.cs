namespace Prism.SourceGenerators;

/// <summary>
/// An attribute that can be used to support <see cref="ObservablePropertyAttribute"/> in generated properties,
/// when applied to fields or partial properties contained in a type that inherits from
/// <see cref="Prism.SourceGenerators.BindableValidator"/> and uses validation attributes
/// (e.g. <c>[Required]</c>, <c>[MinLength]</c>).
/// <para>
/// When this attribute is used, the generated property setter will also call
/// <c>ValidateProperty((object?)this.Property, nameof(Property))</c> after a successful write and before explicit command refreshes.
/// </para>
/// <para>
/// This attribute can also be used on a class, which will enable the validation on generated properties with public getters
/// declared by that class. Derived classes opt in separately.
/// </para>
/// <para>
/// Alternatively, apply <see cref="BindableValidatorAttribute"/> to a partial class so the generator supplies
/// <see cref="BindableValidator"/> (when the type has no declared base) or <see cref="System.ComponentModel.INotifyDataErrorInfo"/>
/// support when the type already inherits another base class.
/// </para>
/// <para>
/// Example usage:
/// <code>
/// partial class MyViewModel : BindableValidator
/// {
///     [ObservableProperty]
///     [NotifyDataErrorInfo]
///     [Required]
///     [MinLength(2)]
///     public partial string Username { get; set; }
/// }
/// </code>
/// </para>
/// </summary>
[global::System.AttributeUsage(
    global::System.AttributeTargets.Field | global::System.AttributeTargets.Property | global::System.AttributeTargets.Class,
    AllowMultiple = false,
    Inherited = false)]
public sealed class NotifyDataErrorInfoAttribute : global::System.Attribute
{
}
