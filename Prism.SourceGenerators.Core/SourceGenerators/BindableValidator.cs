using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Prism.SourceGenerators;

/// <summary>
/// A base class for objects implementing the <see cref="INotifyDataErrorInfo"/> interface.
/// This class also implements <see cref="INotifyPropertyChanged"/>, providing <c>SetProperty</c> and
/// <c>RaisePropertyChanged</c> helpers compatible with Prism's <c>BindableBase</c> pattern.
/// <para>
/// Properties annotated with <c>[ObservableProperty]</c> and <c>[NotifyDataErrorInfo]</c> will have their
/// generated setters automatically call <see cref="ValidateProperty(object?, string)"/> after setting the value.
/// </para>
/// </summary>
public abstract class BindableValidator : INotifyPropertyChanged, INotifyDataErrorInfo
{
    /// <summary>
    /// Provides the service source and initial items for a fresh context on each validation.
    /// </summary>
    private readonly ValidationContext validationContext;

    /// <summary>
    /// The <see cref="Dictionary{TKey,TValue}"/> instance used to store previous validation results.
    /// </summary>
    private Dictionary<string, List<ValidationResult>> errors = new();

    /// <summary>
    /// Suppresses stale HasErrors notifications after reentrant validation.
    /// </summary>
    private int revision;
    private HashSet<string>? pendingErrorNotifications;

    /// <inheritdoc cref="INotifyPropertyChanged.PropertyChanged"/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc cref="INotifyDataErrorInfo.ErrorsChanged"/>
    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    /// <summary>
    /// Initializes a new instance of the <see cref="BindableValidator"/> class.
    /// </summary>
    protected BindableValidator()
    {
        validationContext = new ValidationContext(this);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BindableValidator"/> class.
    /// </summary>
    /// <param name="items">A set of key/value pairs to make available to consumers.</param>
    protected BindableValidator(IDictionary<object, object?>? items)
    {
        validationContext = new ValidationContext(this, items);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BindableValidator"/> class.
    /// </summary>
    /// <param name="serviceProvider">An <see cref="IServiceProvider"/> instance to make available during validation.</param>
    /// <param name="items">A set of key/value pairs to make available to consumers.</param>
    protected BindableValidator(IServiceProvider? serviceProvider, IDictionary<object, object?>? items)
    {
        validationContext = new ValidationContext(this, serviceProvider, items);
    }

    /// <inheritdoc cref="INotifyDataErrorInfo.HasErrors"/>
    public bool HasErrors => errors.Count != 0;

    // --- INotifyPropertyChanged support (BindableBase-compatible API) ---

    /// <summary>
    /// Sets the property value and raises <see cref="PropertyChanged"/> if the value has changed.
    /// </summary>
    protected bool SetProperty<T>(ref T storage, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value))
        {
            return false;
        }

        storage = value;
        RaisePropertyChanged(propertyName);
        return true;
    }

    /// <summary>
    /// Sets the property value, invokes <paramref name="onChanged"/> after assignment, then raises <see cref="PropertyChanged"/>.
    /// </summary>
    protected bool SetProperty<T>(ref T storage, T value, Action? onChanged, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value))
        {
            return false;
        }

        storage = value;
        onChanged?.Invoke();
        RaisePropertyChanged(propertyName);
        return true;
    }

    /// <summary>
    /// Raises the <see cref="PropertyChanged"/> event for the specified property.
    /// </summary>
    protected void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
    {
        OnPropertyChanged(new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// Raises the <see cref="PropertyChanged"/> event.
    /// </summary>
    protected virtual void OnPropertyChanged(PropertyChangedEventArgs args)
    {
        PropertyChanged?.Invoke(this, args);
    }

    // --- INotifyDataErrorInfo support ---

    /// <inheritdoc cref="INotifyDataErrorInfo.GetErrors"/>
    public IEnumerable GetErrors(string? propertyName)
    {
        if (string.IsNullOrEmpty(propertyName))
        {
            return errors.Values.SelectMany(static list => list).ToList().AsReadOnly();
        }

        if (errors.TryGetValue(propertyName!, out List<ValidationResult>? propertyErrors))
        {
            return propertyErrors.AsReadOnly();
        }

        return Array.Empty<ValidationResult>();
    }

    /// <summary>
    /// Validates a property with a specified name and a given input value.
    /// If any changes are detected, the <see cref="ErrorsChanged"/> event will be raised.
    /// </summary>
    /// <param name="value">The value to test.</param>
    /// <param name="propertyName">The name of the property to validate.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="propertyName"/> is <see langword="null"/>.</exception>
    public void ValidateProperty(object? value, [CallerMemberName] string? propertyName = null)
    {
        if (propertyName is null)
        {
            throw new ArgumentNullException(nameof(propertyName));
        }

        ValidationContext context = new(this, validationContext, validationContext.Items)
        {
            MemberName = propertyName,
            DisplayName = GetDisplayNameForProperty(propertyName),
        };
        List<ValidationResult> propertyErrors = new();
        if (Validator.TryValidateProperty(value, context, propertyErrors))
        {
            ClearErrors(propertyName);
            return;
        }

        errors[propertyName] = propertyErrors;
        OnErrorsChanged(propertyName, ++revision);
    }

    /// <summary>
    /// Validates all properties on the current instance, updating the errors collection
    /// and raising <see cref="ErrorsChanged"/> as needed.
    /// </summary>
    public void ValidateAllProperties()
    {
        List<ValidationResult> validationResults = new();
        ValidationContext context = new(this, validationContext, validationContext.Items);
        Validator.TryValidateObject(this, context, validationResults, validateAllProperties: true);

        Dictionary<string, List<ValidationResult>> next = new();
        foreach (ValidationResult result in validationResults)
        {
            // Results with no members describe the object itself.
            foreach (string name in result.MemberNames.DefaultIfEmpty(string.Empty))
            {
                string key = name ?? string.Empty;
                if (!next.TryGetValue(key, out List<ValidationResult>? list))
                {
                    list = new();
                    next.Add(key, list);
                }
                list.Add(result);
            }
        }
        ReplaceErrors(next);
    }

    private void ReplaceErrors(Dictionary<string, List<ValidationResult>> next)
    {
        HashSet<string> changed = new(errors.Keys);
        changed.UnionWith(next.Keys);
        // A nested batch takes over undelivered names. A single-property edit
        // invalidates only that name, so unrelated notifications still run.
        if (pendingErrorNotifications != null)
            changed.UnionWith(pendingErrorNotifications);
        if (changed.Count == 0)
            return;
        errors = next;
        pendingErrorNotifications = changed;
        ++revision;
        var keys = new string[changed.Count];
        changed.CopyTo(keys);
        try
        {
            foreach (string key in keys)
            {
                if (!global::System.Object.ReferenceEquals(pendingErrorNotifications, changed))
                    break;
                if (changed.Contains(key))
                    OnErrorsChanged(key, revision);
            }
        }
        finally
        {
            if (global::System.Object.ReferenceEquals(pendingErrorNotifications, changed))
                pendingErrorNotifications = null;
        }
    }

    /// <summary>
    /// Clears all validation errors for all properties and raises the necessary events.
    /// </summary>
    public void ClearAllErrors()
    {
        if (HasErrors)
            ReplaceErrors(new());
    }

    /// <summary>
    /// Clears the validation errors for a given property and raises the necessary events.
    /// </summary>
    /// <param name="propertyName">The name of the property to clear errors for.</param>
    public void ClearErrors(string? propertyName = null)
    {
        if (propertyName is null)
        {
            ClearAllErrors();
            return;
        }

        if (errors.Remove(propertyName))
        {
            OnErrorsChanged(propertyName, ++revision);
        }
    }

    /// <summary>
    /// Raises the <see cref="ErrorsChanged"/> event for the specified property name and
    /// also raises <c>PropertyChanged</c> for <see cref="HasErrors"/>.
    /// </summary>
    private void OnErrorsChanged(string propertyName, int batch)
    {
        pendingErrorNotifications?.Remove(propertyName);
        ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
        if (revision == batch)
            RaisePropertyChanged(nameof(HasErrors));
    }

    /// <summary>
    /// Gets the display name for a property to use in the <see cref="ValidationContext"/>.
    /// </summary>
    private string GetDisplayNameForProperty(string propertyName)
    {
        Type type = GetType();

        System.Reflection.PropertyInfo? propertyInfo = type.GetProperty(propertyName);
        if (propertyInfo is not null)
        {
            DisplayAttribute? displayAttribute = (DisplayAttribute?)Attribute.GetCustomAttribute(propertyInfo, typeof(DisplayAttribute));
            if (displayAttribute is not null)
            {
                return displayAttribute.GetName() ?? propertyName;
            }
        }

        return propertyName;
    }
}
