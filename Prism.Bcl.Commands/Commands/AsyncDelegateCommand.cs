using System;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

namespace Prism.Commands;

/// <summary>
/// Prism 9–aligned async delegate command for Prism.Core 8.1.97 (MIT reference implementation).
/// </summary>
public class AsyncDelegateCommand : DelegateCommandBase, IAsyncCommand
{
    private readonly CommandExecution<object?> _execution;
    private Func<bool> _canExecuteMethod;

    private const string DelegateNullMessage = "Delegate commands cannot contain null method references.";

    /// <summary>
    /// Creates a command that invokes <paramref name="executeMethod"/>.
    /// </summary>
    public AsyncDelegateCommand(Func<Task> executeMethod)
        : this(executeMethod, () => true)
    {
    }

    /// <summary>
    /// Creates a command that invokes <paramref name="executeMethod"/> with a cancellation token.
    /// </summary>
    public AsyncDelegateCommand(Func<CancellationToken, Task> executeMethod)
        : this(executeMethod, () => true)
    {
    }

    /// <summary>
    /// Creates a command with execute and can-execute delegates.
    /// </summary>
    public AsyncDelegateCommand(Func<Task> executeMethod, Func<bool> canExecuteMethod)
        : this(c => executeMethod(), canExecuteMethod)
    {
        if (executeMethod is null)
            throw new ArgumentNullException(nameof(executeMethod), DelegateNullMessage);
    }

    /// <summary>
    /// Creates a command with execute (token) and can-execute delegates.
    /// </summary>
    public AsyncDelegateCommand(Func<CancellationToken, Task> executeMethod, Func<bool> canExecuteMethod)
    {
        if (executeMethod is null || canExecuteMethod is null)
            throw new ArgumentNullException(nameof(executeMethod), DelegateNullMessage);

        _execution = new((_, token) => executeMethod(token), OnCanExecuteChanged);
        _canExecuteMethod = canExecuteMethod;
    }

    /// <summary>
    /// Gets whether an execution is in progress.
    /// </summary>
    public bool IsExecuting => _execution.IsExecuting;

    /// <summary>
    /// Executes the command.
    /// </summary>
    public Task Execute(CancellationToken? cancellationToken = null) =>
        _execution.Run(null, cancellationToken);

    /// <summary>
    /// Determines if the command can be executed.
    /// </summary>
    public bool CanExecute()
    {
        try
        {
            if (!_execution.Parallel && IsExecuting)
                return false;

            return _canExecuteMethod?.Invoke() ?? true;
        }
        catch (Exception ex)
        {
            if (!_execution.Errors.CanHandle(ex))
                throw;

            _execution.Errors.HandleAsync(ex).GetAwaiter().GetResult();

            return false;
        }
    }

    /// <inheritdoc/>
    protected override async void Execute(object? parameter) =>
        await _execution.Run(null, null, fromICommand: true).ConfigureAwait(false);

    /// <inheritdoc/>
    protected override bool CanExecute(object? parameter) => CanExecute();

    /// <summary>
    /// Enables parallel execution of async work.
    /// </summary>
    public AsyncDelegateCommand EnableParallelExecution()
    {
        _execution.Parallel = true;
        return this;
    }

    /// <summary>
    /// Requests cancellation after the timeout, linked to a supplied or factory token.
    /// The command waits for its delegate to finish even when it ignores cancellation.
    /// </summary>
    public AsyncDelegateCommand CancelAfter(TimeSpan timeout)
    {
        _execution.Timeout = timeout;
        return this;
    }

    /// <summary>
    /// Sets the factory used to obtain the cancellation token when the command runs.
    /// </summary>
    public AsyncDelegateCommand CancellationTokenSourceFactory(Func<CancellationToken> factory)
    {
        _execution.TokenFactory = factory ?? throw new ArgumentNullException(nameof(factory));
        return this;
    }

    /// <summary>
    /// Observes a property for CanExecute refresh notifications.
    /// </summary>
    public AsyncDelegateCommand ObservesProperty<T>(Expression<Func<T>> propertyExpression)
    {
        ObservesPropertyInternal(propertyExpression);
        return this;
    }

    /// <summary>
    /// Observes an expression used for can-execute evaluation.
    /// </summary>
    public AsyncDelegateCommand ObservesCanExecute(Expression<Func<bool>> canExecuteExpression)
    {
        _canExecuteMethod = canExecuteExpression.Compile();
        ObservesPropertyInternal(canExecuteExpression);
        return this;
    }

    /// <summary>
    /// Registers a strongly typed exception handler for execute/can-execute failures.
    /// </summary>
    public AsyncDelegateCommand Catch<TException>(Action<TException> @catch)
        where TException : Exception
    {
        _execution.Errors.Register<TException>(@catch);
        return this;
    }

    /// <summary>
    /// Registers a general exception handler for execute/can-execute failures.
    /// </summary>
    public AsyncDelegateCommand Catch(Action<Exception> @catch)
    {
        _execution.Errors.Register<Exception>(@catch);
        return this;
    }

    Task IAsyncCommand.ExecuteAsync(object? parameter) =>
        Execute();

    Task IAsyncCommand.ExecuteAsync(object? parameter, CancellationToken cancellationToken) =>
        Execute(cancellationToken);
}
