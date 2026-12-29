namespace Prism.SourceGenerators;

/// <summary>
/// An attribute that can be applied to a method to generate a <c>DelegateCommand</c>
/// or <c>AsyncDelegateCommand</c> property.
/// <para>
/// For synchronous methods (<c>void</c>), generates <c>DelegateCommand</c> or <c>DelegateCommand&lt;T&gt;</c>.
/// Synchronous command parameters must allow null. Constrain generic host type parameters
/// to reference types or accept nullable values when using a struct constraint.
/// A trailing CancellationToken is supported only with a non-generic Task return type.
/// For asynchronous Task, Task&lt;TResult&gt;, ValueTask and ValueTask&lt;TResult&gt; methods, generates <c>AsyncDelegateCommand</c> or <c>AsyncDelegateCommand&lt;T&gt;</c>.
/// </para>
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class DelegateCommandAttribute : global::System.Attribute
{
    /// <summary>
    /// Gets or sets the name of the generated command property.
    /// If not specified, the name is derived from the method name
    /// by removing a trailing <c>Async</c> and appending <c>Command</c>.
    /// </summary>
    public string? CommandName { get; set; }

    /// <summary>
    /// Gets or sets the name of the guard method or compatible Func field or property.
    /// </summary>
    public string? CanExecute { get; set; }
}