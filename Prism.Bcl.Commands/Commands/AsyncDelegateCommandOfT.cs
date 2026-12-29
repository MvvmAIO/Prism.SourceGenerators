using System;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

namespace Prism.Commands;

/// <summary>
/// Prism 9–aligned generic async delegate command for Prism.Core 8.1.97 (MIT reference implementation).
/// </summary>
/// <typeparam name="T">Command parameter type.</typeparam>
public class AsyncDelegateCommand<T> : DelegateCommandBase, IAsyncCommand
{
    private readonly CommandExecution<T> _execution;
    private Func<T, bool> _canExecuteMethod;

    private const string DelegateNullMessage = "Delegate commands cannot contain null method references.";

    /// <summary>
    /// Creates a command that invokes <paramref name="executeMethod"/>.
    /// </summary>
    public AsyncDelegateCommand(Func<T, Task> executeMethod)
        : this(executeMethod, _ => true)
    {
    }

    /// <summary>
    /// Creates a command that invokes <paramref name="executeMethod"/> with parameter and cancellation token.
    /// </summary>
    public AsyncDelegateCommand(Func<T, CancellationToken, Task> executeMethod)
        : this(executeMethod, _ => true)
    {
    }

    /// <summary>
    /// Creates a command with execute and can-execute delegates.
    /// </summary>
    public AsyncDelegateCommand(Func<T, Task> executeMethod, Func<T, bool> canExecuteMethod)
        : this((p, c) => executeMethod(p), canExecuteMethod)
    {
        if (executeMethod is null)
            throw new ArgumentNullException(nameof(executeMethod), DelegateNullMessage);
    }

    /// <summary>
    /// Creates a command with execute (parameter + token) and can-execute delegates.
    /// </summary>
    public AsyncDelegateCommand(Func<T, CancellationToken, Task> executeMethod, Func<T, bool> canExecuteMethod)
    {
        if (executeMethod is null || canExecuteMethod is null)
            throw new ArgumentNullException(nameof(executeMethod), DelegateNullMessage);

        _execution = new(executeMethod, OnCanExecuteChanged);
        _canExecuteMethod = canExecuteMethod;
    }

    /// <summary>
    /// Gets whether an execution is in progress.
    /// </summary>
    public bool IsExecuting => _execution.IsExecuting;

    /// <summary>
    /// Executes the command with <paramref name="parameter"/>.
    /// </summary>
    public Task Execute(T parameter, CancellationToken? cancellationToken = null) =>
        _execution.Run(parameter, cancellationToken);

    /// <summary>
    /// Determines if the command can execute for <paramref name="parameter"/>.
    /// </summary>
    public bool CanExecute(T parameter)
    {
        try
        {
            if (!_execution.Parallel && IsExecuting)
                return false;

            return _canExecuteMethod?.Invoke(parameter) ?? true;
        }
        catch (Exception ex)
        {
            if (!_execution.Errors.CanHandle(ex))
                throw;

            _execution.Errors.HandleAsync(ex, parameter).GetAwaiter().GetResult();

            return false;
        }
    }

    /// <inheritdoc/>
    protected override async void Execute(object? parameter) =>
        await ExecuteObjectAsync(parameter, null, fromICommand: true).ConfigureAwait(false);

    private async Task ExecuteObjectAsync(object? parameter, CancellationToken? token, bool fromICommand)
    {
        T value;
        try
        {
            value = (T)parameter!;
        }
        catch (Exception ex) when (_execution.Errors.CanHandle(ex))
        {
            await _execution.Errors.HandleAsync(ex, parameter).ConfigureAwait(false);
            return;
        }

        await _execution.Run(value, token, fromICommand).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override bool CanExecute(object? parameter)
    {
        // Bindings commonly probe CanExecute(null) before supplying a value.
        if (parameter is null && default(T) is not null)
            return false;

        T value;
        try
        {
            value = (T)parameter!;
        }
        catch (Exception ex) when (_execution.Errors.CanHandle(ex))
        {
            _execution.Errors.HandleAsync(ex, parameter).GetAwaiter().GetResult();
            return false;
        }

        return CanExecute(value);
    }

    /// <summary>
    /// Enables parallel execution of async work.
    /// </summary>
    public AsyncDelegateCommand<T> EnableParallelExecution()
    {
        _execution.Parallel = true;
        return this;
    }

    /// <summary>
    /// Requests cancellation after the timeout, linked to a supplied or factory token.
    /// The command waits for its delegate to finish even when it ignores cancellation.
    /// </summary>
    public AsyncDelegateCommand<T> CancelAfter(TimeSpan timeout)
    {
        _execution.Timeout = timeout;
        return this;
    }

    /// <summary>
    /// Sets the factory used to obtain the cancellation token when the command runs.
    /// </summary>
    public AsyncDelegateCommand<T> CancellationTokenSourceFactory(Func<CancellationToken> factory)
    {
        _execution.TokenFactory = factory ?? throw new ArgumentNullException(nameof(factory));
        return this;
    }

    /// <summary>
    /// Observes a property for CanExecute refresh notifications.
    /// </summary>
    public AsyncDelegateCommand<T> ObservesProperty<TType>(Expression<Func<TType>> propertyExpression)
    {
        ObservesPropertyInternal(propertyExpression);
        return this;
    }

    /// <summary>
    /// Observes an expression used for can-execute evaluation.
    /// </summary>
    public AsyncDelegateCommand<T> ObservesCanExecute(Expression<Func<bool>> canExecuteExpression)
    {
        Expression<Func<T, bool>> expression = Expression.Lambda<Func<T, bool>>(canExecuteExpression.Body, Expression.Parameter(typeof(T), "o"));
        _canExecuteMethod = expression.Compile();
        ObservesPropertyInternal(canExecuteExpression);
        return this;
    }

    /// <summary>
    /// Registers a strongly typed exception handler for execute/can-execute failures.
    /// </summary>
    public AsyncDelegateCommand<T> Catch<TException>(Action<TException> @catch)
        where TException : Exception
    {
        _execution.Errors.Register<TException>(@catch);
        return this;
    }

    /// <summary>
    /// Registers a general exception handler for execute/can-execute failures.
    /// </summary>
    public AsyncDelegateCommand<T> Catch(Action<Exception> @catch)
    {
        _execution.Errors.Register<Exception>(@catch);
        return this;
    }

    Task IAsyncCommand.ExecuteAsync(object? parameter) =>
        ExecuteObjectAsync(parameter, null, fromICommand: false);

    Task IAsyncCommand.ExecuteAsync(object? parameter, CancellationToken cancellationToken) =>
        ExecuteObjectAsync(parameter, cancellationToken, fromICommand: false);
}
