using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Helpers;
using Prism.SourceGenerators.Models;

namespace Prism.SourceGenerators;

/// <summary>
/// A source generator that generates <c>DelegateCommand</c> / <c>AsyncDelegateCommand</c> properties
/// from methods annotated with <c>[DelegateCommand]</c> or <c>[AsyncDelegateCommand]</c>.
/// <para>
/// For synchronous methods (<c>void</c>), generates <c>DelegateCommand</c> or <c>DelegateCommand&lt;T&gt;</c>.
/// For asynchronous methods (<c>Task</c>, <c>Task&lt;TResult&gt;</c>, <c>ValueTask</c>, or <c>ValueTask&lt;TResult&gt;</c>), generates <c>AsyncDelegateCommand</c> or <c>AsyncDelegateCommand&lt;T&gt;</c>.
/// For Prism versions prior to 9.0, use NuGet <c>MvvmAIO.Prism.SourceGenerators</c> and install <c>MvvmAIO.Prism.Bcl.Commands</c> manually for Prism.Core 8.1.97 (see diagnostic PSG3002).
/// </para>
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class DelegateCommandGenerator : IIncrementalGenerator
{
    private const string DelegateCommandAttributeName = "Prism.SourceGenerators.DelegateCommandAttribute";
    private const string AsyncDelegateCommandAttributeName = "Prism.SourceGenerators.AsyncDelegateCommandAttribute";
    private const string ObservesPropertyAttributeName = "Prism.SourceGenerators.ObservesPropertyAttribute";
    private const string ObservablePropertyAttributeName = "Prism.SourceGenerators.ObservablePropertyAttribute";

    private const string Category = "Prism.SourceGenerators";
    private const string HelpLink = "https://github.com/MvvmAIO/Prism.SourceGenerators/blob/master/README.md#diagnostics";

    internal static readonly DiagnosticDescriptor InvalidCommandName = new(
        "PSG1003", "Invalid or conflicting command name",
        "Command name '{0}' must be a valid, unique identifier with no conflicting generated or declared members",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLink);

    private static readonly DiagnosticDescriptor InvalidCancellation = new(
        "PSG1004", "Invalid command cancellation configuration",
        "Command '{0}' requires either a valid timeout (0 to {1} microseconds or -1000 for infinite) or an accessible Func<CancellationToken> factory, never both",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLink);

    private static readonly DiagnosticDescriptor NonNullableCommandArgument = new(
        "PSG1005", "DelegateCommand requires a nullable argument",
        "Command '{0}' cannot use non-nullable value type '{1}' with DelegateCommand<T>. Use a nullable parameter instead.",
        Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLink);

    private static readonly DiagnosticDescriptor UnknownCommandArgument = new(
        "PSG1006", "Command parameter might be a non-nullable value type",
        "Command '{0}' uses type parameter '{1}'. Use a class constraint or a nullable value type to allow null command parameters.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLink);

    internal static string GetCommandName(IMethodSymbol method, AttributeData attribute)
    {
        foreach (var arg in attribute.NamedArguments)
        {
            if (arg.Key == "CommandName" && arg.Value.Kind == TypedConstantKind.Primitive && arg.Value.Value is string name)
                return name;
        }

        return NamingHelpers.GetCommandName(method.Name);
    }

    // Check all command producers on the partial type, including legacy backing fields.
    internal static bool HasCommandNameConflict(INamedTypeSymbol type, string name, bool useFieldKeyword = false,
        System.Threading.CancellationToken token = default)
    {
        if (!SyntaxFacts.IsValidIdentifier(name) || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ||
            name == type.Name || !type.GetMembers(name).IsEmpty
            || ObservablePropertyGenerator.ConflictsWithGeneratedMember(type, name, token))
            return true;

        string? backingField = useFieldKeyword ? null : NamingHelpers.GetBackingFieldName(name);
        if (backingField is not null && !type.GetMembers(backingField).IsEmpty)
            return true;

        int matches = 0;
        foreach (ISymbol member in type.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member is IFieldSymbol field && HasAttribute(field, ObservablePropertyAttributeName)
                && NamingHelpers.GetPropertyNameFromField(field.Name) == name)
                return true;

            if (member is not IMethodSymbol method)
                continue;

            foreach (AttributeData attribute in method.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() is DelegateCommandAttributeName
                    or AsyncDelegateCommandAttributeName
                    or "Prism.SourceGenerators.NavigateCommandAttribute"
                    or "Prism.SourceGenerators.ShowDialogCommandAttribute")
                {
                    string candidate = GetCommandName(method, attribute);
                    bool sharesStorage = backingField is not null && candidate.Length > 0 &&
                        NamingHelpers.GetBackingFieldName(candidate) == backingField;
                    if (candidate == backingField || ((candidate == name || sharesStorage) && ++matches > 1))
                        return true;
                }
            }
        }

        return false;
    }

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // --- [DelegateCommand] pipeline ---
        IncrementalValuesProvider<Result<CommandGenerationInfo>> delegateCommandInfos =
            context.SyntaxProvider
                .ForAttributeWithMetadataName(
                    DelegateCommandAttributeName,
                    static (node, _) => node is MethodDeclarationSyntax
                    {
                        Parent: ClassDeclarationSyntax or RecordDeclarationSyntax
                    },
                    static (context, token) => ExtractCommandInfos(context, asyncAttribute: false, token))
                .SelectMany(static (results, _) => results)
                .Track("Prism.DelegateCommand.Sync");

        RegisterDiagnosticsAndCommands(context, delegateCommandInfos);

        // --- [AsyncDelegateCommand] pipeline (AllowMultiple=true, one command per attribute) ---
        IncrementalValuesProvider<Result<CommandGenerationInfo>> asyncCommandInfos =
            context.SyntaxProvider
                .ForAttributeWithMetadataName(
                    AsyncDelegateCommandAttributeName,
                    static (node, _) => node is MethodDeclarationSyntax
                    {
                        Parent: ClassDeclarationSyntax or RecordDeclarationSyntax
                    },
                    static (context, token) => ExtractCommandInfos(context, asyncAttribute: true, token))
                .SelectMany(static (results, _) => results)
                .Track("Prism.DelegateCommand.Async");

        RegisterDiagnosticsAndCommands(context, asyncCommandInfos);

        // Prior to Prism 9: AsyncDelegateCommand must come from MvvmAIO.Prism.Bcl.Commands (PSG3002).
        IncrementalValueProvider<bool> needsPolyfillFromDelegate = delegateCommandInfos
            .Where(static item => item.Value is not null && !item.HasBlockingDiagnostics)
            .Select(static (item, _) => item.Value!)
            .Where(static item => item.IsAsync && !item.HasAsyncDelegateCommand)
            .Collect()
            .Select(static (items, _) => items.Length > 0);

        IncrementalValueProvider<bool> needsPolyfillFromAsync = asyncCommandInfos
            .Where(static item => item.Value is not null && !item.HasBlockingDiagnostics)
            .Select(static (item, _) => item.Value!)
            .Where(static item => !item.HasAsyncDelegateCommand)
            .Collect()
            .Select(static (items, _) => items.Length > 0);

        IncrementalValueProvider<bool> needsAsyncDelegatePackage = needsPolyfillFromDelegate
            .Combine(needsPolyfillFromAsync)
            .Select(static (pair, _) => pair.Left || pair.Right);

        context.RegisterSourceOutput(needsAsyncDelegatePackage, static (context, needs) =>
        {
            if (needs)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    DiagnosticDescriptors.AsyncDelegateCommandPackageRequired,
                    Location.None,
                    "MvvmAIO.Prism.SourceGenerators"));
            }
        });
    }

    private static void RegisterDiagnosticsAndCommands(
        IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<Result<CommandGenerationInfo>> commandInfos)
    {
        // Report diagnostics
        context.RegisterSourceOutput(
            commandInfos.Where(static item => !item.Errors.IsEmpty),
            static (context, result) =>
            {
                foreach (DiagnosticInfo diagnostic in result.Errors.AsImmutableArray())
                {
                    context.ReportDiagnostic(diagnostic.ToDiagnostic());
                }
            });

        // Generate command properties
        context.RegisterSourceOutput(
            commandInfos
                .Where(static item => item.Value is not null && !item.HasBlockingDiagnostics
                    && (!item.Value.IsAsync || item.Value.HasAsyncDelegateCommand))
                .Select(static (item, _) => item.Value!),
            static (context, info) =>
            {
                CompilationUnitSyntax compilationUnit = DelegateCommandSyntax.CreateCompilationUnit(info);
                context.AddSource(
                    $"{info.Hierarchy.FilenameHint}.{info.CommandName}.g.cs",
                    compilationUnit);
            });
    }

    private static ImmutableArray<Result<CommandGenerationInfo>> ExtractCommandInfos(
        GeneratorAttributeSyntaxContext context, bool asyncAttribute, System.Threading.CancellationToken token)
    {
        var method = (IMethodSymbol)context.TargetSymbol;
        INamedTypeSymbol type = method.ContainingType;
        if (!IsPartialType(type, token))
            return ImmutableArray.Create(CreateNonPartialDiagnostic(type));

        Compilation compilation = context.SemanticModel.Compilation;
        bool isAsync = asyncAttribute || IsAsyncAwaitableReturnType(method.ReturnType, compilation);
        ITypeSymbol? argument = GetCommandArgumentTypeSymbol(method, isAsync);
        if (!IsValidSignature(method, isAsync, compilation) || !CanExpose(argument, type, compilation))
        {
            DiagnosticDescriptor descriptor = asyncAttribute
                ? DiagnosticDescriptors.InvalidAsyncDelegateCommandMethodSignature
                : DiagnosticDescriptors.InvalidDelegateCommandMethodSignature;
            return ImmutableArray.Create(new Result<CommandGenerationInfo>(
                default!, ImmutableArray.Create(DiagnosticInfo.Create(descriptor, method, method.Name))));
        }

        if (NonNullableValueType(isAsync, argument))
        {
            return ImmutableArray.Create(new Result<CommandGenerationInfo>(
                default!, ImmutableArray.Create(DiagnosticInfo.Create(
                    NonNullableCommandArgument, method.Parameters[0], method.Name, argument!.ToDisplayString()))));
        }

        string? parameterType = argument?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        bool useFieldKeyword = compilation.SupportsFieldKeyword();
        bool hasAsyncDelegateCommand = !isAsync || HasConsumerVisibleAsyncDelegateCommandTypes(compilation);
        bool asTask = isAsync && IsValueTaskReturnFamily(method.ReturnType, compilation);
        bool awaitResult = isAsync && IsTaskOfTReturnFamily(method.ReturnType, compilation);
        bool takesToken = isAsync && method.Parameters.Length > 0 && IsCancellationToken(method.Parameters.Last().Type);
        bool overloaded = isAsync && HasOverloads(method);
        HierarchyInfo hierarchy = HierarchyInfo.From(type);
        var results = ImmutableArray.CreateBuilder<Result<CommandGenerationInfo>>();
        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        if (!isAsync && argument is ITypeParameterSymbol { IsReferenceType: false })
            diagnostics.Add(DiagnosticInfo.Create(UnknownCommandArgument,
                method.Parameters[0], method.Name, argument.Name));
        ImmutableArray<string> observations = CollectObservesProperties(method, compilation, diagnostics, token);

        foreach (AttributeData attribute in context.Attributes)
        {
            token.ThrowIfCancellationRequested();
            string name = GetCommandName(method, attribute);
            SyntaxNode location = attribute.ApplicationSyntaxReference?.GetSyntax(token) ?? context.TargetNode;
            if (HasCommandNameConflict(type, name, useFieldKeyword, token))
                diagnostics.Add(DiagnosticInfo.Create(InvalidCommandName, location, name));

            string? canExecute = GetStringOption(attribute, "CanExecute");
            if (canExecute is not null && !CanBindGuard(method, compilation, canExecute, argument, token))
            {
                DiagnosticDescriptor descriptor = ResolveMemberNameCandidates(type, canExecute).IsEmpty
                    ? DiagnosticDescriptors.CanExecuteMemberNotFound
                    : DiagnosticDescriptors.CanExecuteMemberIncompatibleSignature;
                diagnostics.Add(DiagnosticInfo.Create(descriptor, location, canExecute, type.Name));
                // An invalid guard must never turn into an unconditional command.
                results.Add(new Result<CommandGenerationInfo>(default!, diagnostics.ToImmutable()));
                diagnostics.Clear();
                continue;
            }

            string? catchHandler = GetStringOption(attribute, "Catch");
            string? catchType = null;
            if (catchHandler is not null && !TryResolveCatch(context, catchHandler, token, out catchType))
            {
                DiagnosticDescriptor descriptor = ResolveMemberNameCandidates(type, catchHandler).IsEmpty
                    ? DiagnosticDescriptors.CatchHandlerNotFound
                    : DiagnosticDescriptors.CatchHandlerInvalidSignature;
                diagnostics.Add(DiagnosticInfo.Create(descriptor, location, catchHandler, type.Name));
                catchHandler = null;
            }

            string? factory = GetStringOption(attribute, "CancellationTokenSourceFactory");
            if (!TryResolveCancellation(method, compilation, attribute, factory, token, out var ticks))
                diagnostics.Add(DiagnosticInfo.Create(InvalidCancellation, location, name, TimeoutLimit(compilation)));

            results.Add(new Result<CommandGenerationInfo>(
                new CommandGenerationInfo(
                    hierarchy,
                    EscapeName(method.Name),
                    name,
                    parameterType,
                    isAsync,
                    canExecute is null ? null : EscapeName(canExecute),
                    hasAsyncDelegateCommand,
                    ticks,
                    catchHandler is null ? null : EscapeName(catchHandler),
                    catchType,
                    factory is null ? null : EscapeName(factory),
                    attribute.HasNamedArgument("EnableParallelExecution", true),
                    observations,
                    useFieldKeyword,
                    asTask,
                    awaitResult,
                    overloaded,
                    takesToken),
                diagnostics.ToImmutable()));
            diagnostics.Clear();
        }

        return results.ToImmutable();
    }

    // Used by NotifyCanExecuteChangedFor before the generated declaration exists.
    // Keep this path free of observation and notification traversal to avoid cycles.
    internal static bool CanGenerateCommand(IMethodSymbol method, AttributeData attribute,
        Compilation compilation, System.Threading.CancellationToken token)
    {
        bool isAsync = attribute.AttributeClass?.ToDisplayString() == AsyncDelegateCommandAttributeName ||
            IsAsyncAwaitableReturnType(method.ReturnType, compilation);
        ITypeSymbol? argument = GetCommandArgumentTypeSymbol(method, isAsync);
        var type = method.ContainingType;
        return IsPartialType(type, token) && IsValidSignature(method, isAsync, compilation)
            && !NonNullableValueType(isAsync, argument) && CanExpose(argument, type, compilation)
            && (!isAsync || HasConsumerVisibleAsyncDelegateCommandTypes(compilation))
            && !HasCommandNameConflict(type, GetCommandName(method, attribute), compilation.SupportsFieldKeyword(), token)
            && (GetStringOption(attribute, "CanExecute") is not { } guard ||
                CanBindGuard(method, compilation, guard, argument, token))
            && TryResolveCancellation(method, compilation, attribute,
                GetStringOption(attribute, "CancellationTokenSourceFactory"), token, out _);
    }

    private static bool NonNullableValueType(bool isAsync, ITypeSymbol? argument) =>
        !isAsync && argument is { IsValueType: true } &&
        argument.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T;

    // The generated property is public. Its parameter type (including type
    // arguments and array elements) must be visible to callers of the host.
    private static bool CanExpose(ITypeSymbol? argument, INamedTypeSymbol host, Compilation compilation)
    {
        if (argument is IArrayTypeSymbol array)
            return CanExpose(array.ElementType, host, compilation);
        if (argument is not INamedTypeSymbol named)
            return true;

        for (INamedTypeSymbol? current = named; current is not null; current = current.ContainingType)
        {
            if (current.TypeArguments.Any(t => !CanExpose(t, host, compilation)))
                return false;
            if (current.DeclaredAccessibility == Accessibility.Public)
                continue;
            bool accessible = false;
            for (INamedTypeSymbol? owner = host; owner is not null; owner = owner.ContainingType)
            {
                if (owner.DeclaredAccessibility is Accessibility.Private or Accessibility.Internal or Accessibility.ProtectedAndInternal
                    && compilation.IsSymbolAccessibleWithin(current, compilation.Assembly))
                {
                    accessible = true;
                    break;
                }
                if (owner.ContainingType is { } enclosing &&
                    (owner.DeclaredAccessibility == Accessibility.Private && compilation.IsSymbolAccessibleWithin(current, enclosing)
                     || owner.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedAndInternal or Accessibility.ProtectedOrInternal
                        && current.DeclaredAccessibility is Accessibility.Protected or Accessibility.ProtectedOrInternal
                        && SymbolEqualityComparer.Default.Equals(current.ContainingType, enclosing)))
                {
                    accessible = true;
                    break;
                }
            }
            if (!accessible)
                return false;
        }
        return true;
    }

    private static bool CanBindGuard(IMethodSymbol method, Compilation compilation,
        string name, ITypeSymbol? argument, System.Threading.CancellationToken token)
    {
        var boolean = compilation.GetSpecialType(SpecialType.System_Boolean);
        var target = argument is null
            ? compilation.GetTypeByMetadataName("System.Func`1")?.Construct(boolean)
            : compilation.GetTypeByMetadataName("System.Func`2")?.Construct(argument, boolean);
        return CanBindDelegate(method, compilation, name, target, token);
    }

    private static bool TryResolveCancellation(IMethodSymbol method, Compilation compilation, AttributeData attribute,
        string? factory, System.Threading.CancellationToken token, out long? ticks)
    {
        ticks = null;
        var delay = attribute.NamedArguments.FirstOrDefault(arg => arg.Key == "CancelAfterMicroseconds");
        if (delay.Key is null)
        {
            return factory is null ||
                compilation.GetTypeByMetadataName("System.Threading.CancellationToken") is { } tokenType &&
                CanBindDelegate(method, compilation, factory,
                    compilation.GetTypeByMetadataName("System.Func`1")?.Construct(tokenType), token);
        }

        // Keep the exact -1 ms Timeout.Infinite sentinel and truncate sub-tick fractions.
        if (factory is not null || delay.Value.Kind != TypedConstantKind.Primitive || delay.Value.Value is not double timeout ||
            !(timeout == -1000 || timeout >= 0 && timeout <= TimeoutLimit(compilation)))
            return false;

        ticks = (long)(timeout * 10d);
        return true;
    }

    private static long TimeoutLimit(Compilation compilation) =>
        compilation.GetTypeByMetadataName("System.TimeSpan")?.GetMembers("FromMicroseconds").Length > 0
            ? (uint.MaxValue - 1L) * 1000L
            : int.MaxValue * 1000L;

    private static string? GetStringOption(AttributeData attribute, string key)
    {
        foreach (var arg in attribute.NamedArguments)
        {
            if (arg.Key == key && arg.Value.Kind == TypedConstantKind.Primitive)
                return arg.Value.Value as string;
        }

        return null;
    }

    private static string EscapeName(string name) =>
        name == "field" || SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None ? "@" + name : name;

    private static bool HasOverloads(IMethodSymbol method)
    {
        for (INamedTypeSymbol? type = method.ContainingType; type is not null; type = type.BaseType)
        {
            if (type.GetMembers(method.Name).Any(m => m is IMethodSymbol && !SymbolEqualityComparer.Default.Equals(m, method)))
                return true;
        }

        return false;
    }

    private static ImmutableArray<string> CollectObservesProperties(
        IMethodSymbol method, Compilation compilation, ImmutableArray<DiagnosticInfo>.Builder diagnostics,
        System.Threading.CancellationToken token)
    {
        var result = ImmutableArray.CreateBuilder<string>();
        var seen = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
        INamedTypeSymbol type = method.ContainingType;
        foreach (AttributeData attr in method.GetAttributes())
        {
            if (attr.AttributeClass?.ToDisplayString() != ObservesPropertyAttributeName)
                continue;

            foreach (string name in attr.GetStringArguments(token))
            {
                if (!seen.Add(name))
                    continue;
                if (!SyntaxFacts.IsValidIdentifier(name) ||
                    (!HasReadableProperty(type, name, compilation) && GetGeneratedPropertyType(type, name, compilation, token) is null))
                {
                    diagnostics.Add(DiagnosticInfo.Create(
                        DiagnosticDescriptors.ObservesPropertyNotFound, method, name, type.Name));
                    continue;
                }

                result.Add(EscapeName(name));
            }
        }

        return result.ToImmutable();
    }

    private static bool IsPartialType(INamedTypeSymbol containingType, System.Threading.CancellationToken token)
    {
        return containingType.DeclaringSyntaxReferences
            .Select(r => r.GetSyntax(token))
            .OfType<TypeDeclarationSyntax>()
            .Any(static t => t.Modifiers.Any(SyntaxKind.PartialKeyword));
    }

    private static Result<CommandGenerationInfo> CreateNonPartialDiagnostic(INamedTypeSymbol containingType)
    {
        return new Result<CommandGenerationInfo>(
            default!,
            ImmutableArray.Create(
                DiagnosticInfo.Create(
                    DiagnosticDescriptors.NonPartialClassWithDelegateCommand,
                    containingType,
                    containingType.Name)));
    }

    private static bool IsCancellationToken(ITypeSymbol type)
    {
        return type.ToDisplayString() == "System.Threading.CancellationToken";
    }

    private static bool IsValidSignature(IMethodSymbol method, bool isAsync, Compilation compilation)
    {
        if (method.MethodKind != MethodKind.Ordinary || method.IsGenericMethod ||
            method.ReturnsByRef || method.ReturnsByRefReadonly ||
            method.Parameters.Any(static p => p.RefKind != RefKind.None || p.Type.IsRefLikeType ||
                p.Type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer))
            return false;

        if (!isAsync)
            return method.ReturnsVoid && method.Parameters.Length <= 1;

        return IsAsyncAwaitableReturnType(method.ReturnType, compilation)
            && !UsesUnsupportedAsyncReturnWithCancellationToken(method, compilation)
            && (method.Parameters.Length <= 1 ||
                method.Parameters.Length == 2 && IsCancellationToken(method.Parameters[1].Type));
    }

    /// <summary>
    /// Returns whether the return type is a recognized async/awaitable pattern for command methods
    /// (<c>Task</c>, <c>Task&lt;TResult&gt;</c>, <c>ValueTask</c>, or <c>ValueTask&lt;TResult&gt;</c>).
    /// </summary>
    private static bool IsAsyncAwaitableReturnType(ITypeSymbol returnType, Compilation compilation)
    {
        if (returnType is not INamedTypeSymbol named)
        {
            return false;
        }

        INamedTypeSymbol? task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
        if (task is not null && SymbolEqualityComparer.Default.Equals(returnType, task))
        {
            return true;
        }

        INamedTypeSymbol? taskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
        if (taskOfT is not null && named.IsGenericType && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, taskOfT))
        {
            return true;
        }

        INamedTypeSymbol? valueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask");
        if (valueTask is not null && !named.IsGenericType && SymbolEqualityComparer.Default.Equals(returnType, valueTask))
        {
            return true;
        }

        INamedTypeSymbol? valueTaskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
        return valueTaskOfT is not null
            && named.IsGenericType
            && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, valueTaskOfT);
    }

    private static bool IsTaskOfTReturnFamily(ITypeSymbol returnType, Compilation compilation)
    {
        if (returnType is not INamedTypeSymbol named || !named.IsGenericType)
        {
            return false;
        }

        INamedTypeSymbol? taskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
        return taskOfT is not null
            && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, taskOfT);
    }

    private static bool UsesUnsupportedAsyncReturnWithCancellationToken(IMethodSymbol methodSymbol, Compilation compilation)
    {
        if (!methodSymbol.Parameters.Any(static p => IsCancellationToken(p.Type)))
        {
            return false;
        }

        return IsValueTaskReturnFamily(methodSymbol.ReturnType, compilation)
            || IsTaskOfTReturnFamily(methodSymbol.ReturnType, compilation);
    }

    private static bool IsValueTaskReturnFamily(ITypeSymbol returnType, Compilation compilation)
    {
        if (returnType is not INamedTypeSymbol named)
        {
            return false;
        }

        INamedTypeSymbol? valueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask");
        if (valueTask is not null && !named.IsGenericType && SymbolEqualityComparer.Default.Equals(returnType, valueTask))
        {
            return true;
        }

        INamedTypeSymbol? valueTaskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
        return valueTaskOfT is not null
            && named.IsGenericType
            && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, valueTaskOfT);
    }

    private static ImmutableArray<ISymbol> ResolveMemberNameCandidates(INamedTypeSymbol containingType, string memberName)
    {
        for (INamedTypeSymbol? current = containingType; current is not null; current = current.BaseType)
        {
            ImmutableArray<ISymbol> members = current.GetMembers(memberName);
            if (!members.IsDefaultOrEmpty)
            {
                return members;
            }
        }

        return ImmutableArray<ISymbol>.Empty;
    }

    // Ask the consumer compiler to resolve method groups, overloads, variance and
    // concrete delegate types in the scope where the generated property will live.
    private static bool CanBindDelegate(IMethodSymbol method, Compilation compilation, string name,
        INamedTypeSymbol? target, System.Threading.CancellationToken token, bool catchHandler = false)
    {
        if (target is null || !SyntaxFacts.IsValidIdentifier(name))
            return false;

        INamedTypeSymbol type = method.ContainingType;
        if (GetGeneratedPropertyType(type, name, compilation, token) is { } generated)
            return compilation.ClassifyConversion(generated, target).IsImplicit;
        if (!ResolveMemberNameCandidates(type, name).Any(member => IsReadable(member, type, compilation)) ||
            method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(token) is not MethodDeclarationSyntax declaration)
            return false;

        var model = compilation.GetSemanticModel(declaration.SyntaxTree);
        var expression = SyntaxFactory.ParseExpression(EscapeName(name));
        var conversion = model.ClassifyConversion(declaration.Identifier.SpanStart, expression, target);
        // Overload resolution can select an async void method even when the
        // candidate that supplied the exception type was synchronous.
        return conversion.IsImplicit && (!catchHandler || !conversion.IsMethodGroup ||
            conversion.MethodSymbol is { IsAsync: false, ReturnsVoid: true, Parameters.Length: 1 } selected
                && selected.Parameters[0].RefKind == RefKind.None);
    }

    private static bool IsReadable(ISymbol member, INamedTypeSymbol type, Compilation compilation) =>
        member.CanBeReferencedByName && compilation.IsSymbolAccessibleWithin(member, type) &&
        (member is not IPropertySymbol property ||
            (property.GetMethod is not null && compilation.IsSymbolAccessibleWithin(property.GetMethod, type)));

    private static ITypeSymbol? GetCommandArgumentTypeSymbol(IMethodSymbol method, bool isAsync)
    {
        if (!isAsync)
        {
            return method.Parameters.Length == 1 ? method.Parameters[0].Type : null;
        }

        return method.Parameters.Length switch
        {
            0 => null,
            1 => IsCancellationToken(method.Parameters[0].Type) ? null : method.Parameters[0].Type,
            2 when IsCancellationToken(method.Parameters[1].Type) => method.Parameters[0].Type,
            _ => null
        };
    }

    private static bool HasReadableProperty(INamedTypeSymbol type, string name, Compilation compilation) =>
        ResolveMemberNameCandidates(type, name).Any(member =>
            member is IPropertySymbol { IsStatic: false, IsIndexer: false } && IsReadable(member, type, compilation));

    private static ITypeSymbol? GetGeneratedPropertyType(
        INamedTypeSymbol containingType, string propertyName, Compilation compilation,
        System.Threading.CancellationToken token)
    {
        for (INamedTypeSymbol? current = containingType; current is not null; current = current.BaseType)
        {
            // Declared properties (including partial ones) were already checked by
            // HasReadableProperty. Do not bypass an inaccessible or hidden getter.
            if (!current.GetMembers(propertyName).IsEmpty)
                return null;

            foreach (IFieldSymbol field in current.GetMembers().OfType<IFieldSymbol>())
            {
                if (field.IsImplicitlyDeclared || field.Name.Length == 0 ||
                    !SymbolEqualityComparer.Default.Equals(field.ContainingAssembly, compilation.Assembly) ||
                    NamingHelpers.GetPropertyNameFromField(field.Name) != propertyName)
                    continue;

                var attribute = field.GetAttributes().FirstOrDefault(a =>
                    a.AttributeClass?.ToDisplayString() == ObservablePropertyAttributeName);
                if (attribute is not null && ObservablePropertyGenerator.CanGenerateField(field, token, compilation) &&
                    (ObservablePropertyGenerator.ReadPropertyAccessFromObservablePropertyAttribute(attribute)
                        != Accessibility.Private || SymbolEqualityComparer.Default.Equals(current, containingType)))
                    return field.Type;
            }
        }

        return null;
    }

    private static bool HasAttribute(ISymbol symbol, string attributeName) =>
        symbol.GetAttributes().Any(attr => attr.AttributeClass?.ToDisplayString() == attributeName);

    private static bool TryResolveCatch(GeneratorAttributeSyntaxContext context, string name,
        System.Threading.CancellationToken token, out string? catchType)
    {
        catchType = null;
        Compilation compilation = context.SemanticModel.Compilation;
        INamedTypeSymbol containingType = context.TargetSymbol.ContainingType!;
        if (compilation.GetTypeByMetadataName("System.Exception") is not { } exception ||
            compilation.GetTypeByMetadataName("System.Action`1") is not { } action)
            return false;

        ITypeSymbol? selected = null;
        foreach (ISymbol member in ResolveMemberNameCandidates(containingType, name))
        {
            if (!IsReadable(member, containingType, compilation))
                continue;

            ITypeSymbol? candidate = member switch
            {
                IMethodSymbol { ReturnsVoid: true, IsAsync: false, Parameters.Length: 1 } method
                    when method.Parameters[0].RefKind == RefKind.None => method.Parameters[0].Type,
                IPropertySymbol property when TryGetActionArgumentType(property.Type, out var argument) => argument,
                IFieldSymbol field when TryGetActionArgumentType(field.Type, out var argument) => argument,
                _ => null
            };

            if (candidate is ITypeParameterSymbol parameter)
                candidate = parameter.ConstraintTypes.FirstOrDefault(t => IsExceptionTypeOrDerived(t, exception));

            if (candidate is null || !IsExceptionTypeOrDerived(candidate, exception)
                || !CanBindDelegate((IMethodSymbol)context.TargetSymbol, compilation, name, action.Construct(candidate), token, catchHandler: true))
                continue;

            // Two different exception filters have no unique meaning without a user choice.
            if (selected is not null && !SymbolEqualityComparer.Default.Equals(selected, candidate))
                return false;
            selected = candidate;
        }

        if (selected is null)
            return false;

        if (!SymbolEqualityComparer.Default.Equals(selected, exception))
            catchType = selected.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        return true;
    }

    private static bool TryGetActionArgumentType(ITypeSymbol type, out ITypeSymbol argumentType)
    {
        if (type is INamedTypeSymbol namedType
            && namedType.Name == "Action"
            && namedType.ContainingNamespace.ToDisplayString() == "System"
            && namedType.TypeArguments.Length == 1)
        {
            argumentType = namedType.TypeArguments[0];
            return true;
        }

        argumentType = null!;
        return false;
    }

    private static bool IsExceptionTypeOrDerived(ITypeSymbol type, INamedTypeSymbol exceptionType)
    {
        if (type is not INamedTypeSymbol namedType)
            return false;

        for (INamedTypeSymbol? current = namedType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, exceptionType))
            {
                return true;
            }
        }

        return false;
    }

    // Compilation.GetTypeByMetadataName follows the global alias. Scanning every
    // referenced assembly would also pick up extern-alias-only types.
    private static bool HasConsumerVisibleAsyncDelegateCommandTypes(Compilation compilation) =>
        compilation.GetTypeByMetadataName("Prism.Commands.AsyncDelegateCommand") is { } command &&
        compilation.GetTypeByMetadataName("Prism.Commands.AsyncDelegateCommand`1") is { } generic &&
        compilation.IsSymbolAccessibleWithin(command, compilation.Assembly) &&
        compilation.IsSymbolAccessibleWithin(generic, compilation.Assembly);
}
