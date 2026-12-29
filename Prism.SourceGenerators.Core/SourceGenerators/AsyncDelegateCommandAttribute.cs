namespace Prism.SourceGenerators;

/// <summary>
/// An attribute that can be applied to an async method to generate an <c>AsyncDelegateCommand</c> property.
/// Supports Prism 9.0+ fluent configuration methods.
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class AsyncDelegateCommandAttribute : global::System.Attribute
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

    /// <summary>
    /// Gets or sets the timeout in microseconds. Fractions below 100 ns are truncated.
    /// Use -1000 for an infinite timeout. Do not combine with <see cref="CancellationTokenSourceFactory"/>.
    /// Only a delegate that cooperates with cancellation can stop its work early.
    /// </summary>
    public double CancelAfterMicroseconds { get; set; }

    /// <summary>
    /// Gets or sets the name of the error handler for <c>AsyncDelegateCommand.Catch</c>.
    /// Use a synchronous void method accepting an exception or a compatible Action&lt;TException&gt; field or property.
    /// </summary>
    public string? Catch { get; set; }

    /// <summary>
    /// Gets or sets the name of the CancellationToken factory for
    /// <c>AsyncDelegateCommand.CancellationTokenSourceFactory</c>. Do not combine with <see cref="CancelAfterMicroseconds"/>.
    /// </summary>
    public string? CancellationTokenSourceFactory { get; set; }

    /// <summary>
    /// Gets or sets whether to enable parallel execution via
    /// <c>AsyncDelegateCommand.EnableParallelExecution()</c>.
    /// </summary>
    public bool EnableParallelExecution { get; set; }
}