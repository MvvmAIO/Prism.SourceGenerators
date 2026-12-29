using System;
using Prism.SourceGenerators.Helpers;

namespace Prism.SourceGenerators.Models;

/// <summary>
/// A model representing the information needed to generate a command property.
/// </summary>
internal sealed record CommandGenerationInfo(
    HierarchyInfo Hierarchy,
    string MethodName,
    string CommandName,
    string? ParameterType,
    bool IsAsync,
    string? CanExecute,
    bool HasAsyncDelegateCommand,
    long? CancelAfterTicks,
    string? Catch,
    string? CatchType,
    string? CancellationTokenSourceFactory,
    bool EnableParallelExecution,
    EquatableArray<string> ObservesProperties,
    bool UseFieldKeyword,
    bool WrapAsyncExecuteWithAsTask,
    bool WrapAsyncExecuteWithAwaitLambda,
    bool IsOverloaded,
    bool TakesCancellationToken) : IEquatable<CommandGenerationInfo>;
