using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;

namespace Prism.SourceGenerators.__Internals;

/// <summary>Preserve the public properties of every concrete validator, including derived types.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
public interface IValidationTarget { }

/// <summary>DataAnnotations entry points shared by generated and inherited validators.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ValidationSupport
{
    // Validator accepts object, so its annotations cannot express the closed contract here.
    // Keep this boundary small. Custom validation rules own their additional reflection needs.
    private const string PropertyContract =
        "IValidationTarget.GetType roots public properties on the runtime type, including their validation and display attributes.";

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = PropertyContract)]
    public static ValidationContext CreateContext(IValidationTarget target, IServiceProvider? services = null,
        IDictionary<object, object?>? items = null)
    {
        return new ValidationContext(target, services, items);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = PropertyContract)]
    public static bool ValidateProperty(IValidationTarget target, object? value, string propertyName,
        ValidationContext context, List<ValidationResult> results)
    {
        var property = target.GetType().GetProperty(propertyName);
        var display = property is null ? null : Attribute.GetCustomAttribute(property, typeof(DisplayAttribute)) as DisplayAttribute;
        context.MemberName = propertyName;
        context.DisplayName = display?.GetName() ?? propertyName;
        return Validator.TryValidateProperty(value, context, results);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = PropertyContract)]
    public static void ValidateObject(IValidationTarget target, ValidationContext context, List<ValidationResult> results)
    {
        // The linker propagates the interface contract through this GetType call.
        PreserveProperties(target.GetType());
        Validator.TryValidateObject(target, context, results, validateAllProperties: true);
    }

    private static void PreserveProperties(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type) { }
}
