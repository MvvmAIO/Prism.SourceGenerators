using System;

namespace Prism.SourceGenerators;

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterAttribute : Attribute
{
    public string? Name { get; set; } = null;

    public Type? ServiceType { get; set; } = null;

    /// <summary>
    /// Lifetime for this registration. Default is <see cref="PrismRegistrationLifetime.Transient"/>.
    /// </summary>
    public PrismRegistrationLifetime ServiceLifetime { get; set; } = PrismRegistrationLifetime.Transient;

    public bool IfNotRegistered { get; set; } = false;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterAttribute<T> : Attribute
{
    public string? Name { get; set; } = null;

    /// <summary>
    /// Lifetime for this registration. Default is <see cref="PrismRegistrationLifetime.Transient"/>.
    /// </summary>
    public PrismRegistrationLifetime ServiceLifetime { get; set; } = PrismRegistrationLifetime.Transient;

    public bool IfNotRegistered { get; set; } = false;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterSingletonAttribute : Attribute
{
    public string? Name { get; set; } = null;

    public Type? ServiceType { get; set; } = null;

    public bool IfNotRegistered { get; set; } = false;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterSingletonAttribute<T> : Attribute
{
    public string? Name { get; set; } = null;

    public bool IfNotRegistered { get; set; } = false;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterScopedAttribute : Attribute
{
    public string? Name { get; set; } = null;

    public Type? ServiceType { get; set; } = null;

    public bool IfNotRegistered { get; set; } = false;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterScopedAttribute<T> : Attribute
{
    public string? Name { get; set; } = null;

    public bool IfNotRegistered { get; set; } = false;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterTransientAttribute : Attribute
{
    public string? Name { get; set; } = null;

    public Type? ServiceType { get; set; } = null;

    public bool IfNotRegistered { get; set; } = false;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterTransientAttribute<T> : Attribute
{
    public string? Name { get; set; } = null;

    public bool IfNotRegistered { get; set; } = false;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterForNavigationAttribute : Attribute
{
    /// <summary>Required view model type. Omitting this argument produces PSG4008. Null or unresolved values produce PSG4002.</summary>
    public Type ViewModelType { get; init; } = null!;

    public string? Name { get; set; } = null;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterForNavigationAttribute<TViewModel> : Attribute
{
    public string? Name { get; set; } = null;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterDialogAttribute : Attribute
{
    /// <summary>Required view model type. Omitting this argument produces PSG4008. Null or unresolved values produce PSG4002.</summary>
    public Type ViewModelType { get; init; } = null!;

    public string? Name { get; set; } = null;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterDialogAttribute<TViewModel> : Attribute
{
    public string? Name { get; set; } = null;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public class RegisterDialogWindowAttribute : Attribute
{
    public string? Name { get; set; } = null;
}

/// <summary>
/// Registration lifetime for <see cref="RegisterAttribute"/> (distinct from Microsoft.Extensions.DependencyInjection.ServiceLifetime).
/// </summary>
public enum PrismRegistrationLifetime
{
    Transient,
    Scoped,
    Singleton,
}
