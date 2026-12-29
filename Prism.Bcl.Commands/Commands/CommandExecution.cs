using System;
using System.Threading;
using System.Threading.Tasks;

using Prism.Common;

namespace Prism.Commands;

/// <summary>
/// Owns the lifetime of the actual operation, including its timer and exception routing.
/// Parallel calls share the busy count but never share an owned cancellation source.
/// </summary>
internal sealed class CommandExecution<T>(Func<T, CancellationToken, Task> execute, Action notify)
{
    private int _active;

    internal bool IsExecuting => Volatile.Read(ref _active) != 0;
    internal bool Parallel { get; set; }
    internal TimeSpan? Timeout { get; set; }
    internal Func<CancellationToken>? TokenFactory { get; set; }
    internal MulticastExceptionHandler Errors { get; } = new();

    internal async Task Run(T parameter, CancellationToken? supplied, bool fromICommand = false)
    {
        bool first;
        if (Parallel)
        {
            first = Interlocked.Increment(ref _active) == 1;
        }
        else
        {
            if (Interlocked.CompareExchange(ref _active, 1, 0) != 0)
                return;
            first = true;
        }

        CancellationToken token = default;
        try
        {
            if (first)
                notify();

            token = supplied ?? TokenFactory?.Invoke() ?? default;
            if (Timeout is { } timeout)
            {
                using var source = token.CanBeCanceled
                    ? CancellationTokenSource.CreateLinkedTokenSource(token, CancellationToken.None)
                    : new CancellationTokenSource();
                token = source.Token;
                source.CancelAfter(timeout);
                await execute(parameter, token).ConfigureAwait(false);
            }
            else
            {
                await execute(parameter, token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (Errors.CanHandle(ex))
        {
            await Errors.HandleAsync(ex, parameter).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (
            fromICommand && token.IsCancellationRequested && ex.CancellationToken == token)
        {
            // A button click has no task on which to observe cooperative cancellation.
        }
        finally
        {
            if (Interlocked.Decrement(ref _active) == 0)
                notify();
        }
    }
}
