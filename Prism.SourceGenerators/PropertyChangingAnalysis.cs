using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Models;

namespace Prism.SourceGenerators;

/// <summary>
/// Resolves helpers in the input compilation as well as the public/protected members
/// the other generators will contribute to source types in this same pass.
/// </summary>
internal static class PropertyChangingAnalysis
{
    private const string BaseAttribute = BindableBaseMetadataExtractor.BindableBaseAttributeMetadataName;
    private const string ValidatorAttribute = BindableValidatorMetadataExtractor.BindableValidatorAttributeMetadataName;
    internal const string ObservableAttribute = "Prism.SourceGenerators.ObservablePropertyAttribute";

    private static bool Implements(INamedTypeSymbol? type, string name) =>
        type is not null && type.AllInterfaces.Any(i => i.HasFullyQualifiedMetadataName("System.ComponentModel." + name));

    internal static bool EmitsBindableBase(INamedTypeSymbol type)
    {
        if (!type.HasAttributeWithFullyQualifiedMetadataName(BaseAttribute)
            || type.HasAttributeWithFullyQualifiedMetadataName(ValidatorAttribute)
            || Implements(type.BaseType, "INotifyPropertyChanged"))
            return false;

        for (var parent = type.BaseType; parent is not null; parent = parent.BaseType)
        {
            if (parent.HasAttributeWithFullyQualifiedMetadataName(BaseAttribute)
                || parent.HasAttributeWithFullyQualifiedMetadataName(ValidatorAttribute))
                return false;
        }
        return true;
    }

    internal static bool WillGenerateValidator(INamedTypeSymbol type) =>
        type.DeclaringSyntaxReferences.Length != 0 && type.HasAttributeWithFullyQualifiedMetadataName(ValidatorAttribute)
            && !Implements(type, "INotifyDataErrorInfo");

    internal static bool WillGenerateChanged(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.DeclaringSyntaxReferences.Length != 0 && (EmitsBindableBase(current)
                || WillGenerateValidator(current) && !Implements(current.BaseType, "INotifyPropertyChanged")))
                return true;
        }
        return false;
    }

    // Elect exactly one target for the companion file without collecting unrelated types.
    internal static ISymbol? FirstObservable(INamedTypeSymbol type, CancellationToken token)
    {
        foreach (var member in type.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (!member.IsImplicitlyDeclared && member is IFieldSymbol or IPropertySymbol
                && member.HasAttributeWithFullyQualifiedMetadataName(ObservableAttribute))
                return member;
        }
        return null;
    }

    private static bool InheritsGeneratedChanging(INamedTypeSymbol type, CancellationToken token)
    {
        for (var parent = type.BaseType; parent is not null && !parent.DeclaringSyntaxReferences.IsEmpty; parent = parent.BaseType)
        {
            if (EmitsBindableBase(parent) || FirstObservable(parent, token) is not null)
                return true;
        }
        return false;
    }

    internal static bool HasHelper(INamedTypeSymbol type, string name, Compilation compilation, CancellationToken token, ITypeSymbol? valueType = null)
    {
        // For an actual call, ask the consumer's binder which overload wins. A
        // signature-only search can select a hidden base method or ignore generic
        // constraints. No backing storage is needed to bind the argument types.
        if (name != "SetProperty" || valueType is not null)
        {
            foreach (var reference in type.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax(token) is not TypeDeclarationSyntax declaration || declaration.OpenBraceToken.IsMissing
                    || declaration.OpenBraceToken.RawKind == 0)
                    continue;
                string? argumentType = valueType?.TypeKind == TypeKind.Dynamic ? "object" : valueType?.GetFullyQualifiedName();
                string argument = name switch
                {
                    "SetProperty" => $"ref default({argumentType}), default({argumentType}), () => {{ }}",
                    "ValidateProperty" => "default(object), default(string)",
                    _ => "default(string)",
                };
                var call = SyntaxFactory.ParseExpression($"this.{name}({argument})");
                var symbol = compilation.GetSemanticModel(reference.SyntaxTree).GetSpeculativeSymbolInfo(
                    declaration.OpenBraceToken.Span.End, call, SpeculativeBindingOption.BindAsExpression).Symbol;
                return symbol is IMethodSymbol { IsStatic: false } selected && HasSignature(selected.ConstructedFrom, valueType);
            }
        }

        // The companion template checks whether a generic callback overload
        // already exists before any concrete property type is considered.
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers(name))
            {
                if (member is IMethodSymbol method && !method.IsStatic
                    && compilation.IsSymbolAccessibleWithin(method, type) && HasSignature(method, valueType))
                    return true;
            }
        }
        return false;
    }

    // A same-pass base helper is not yet visible to Roslyn. Only a matching
    // hand-written candidate can hide it, not a method with unrelated arguments.
    internal static bool BlocksGeneratedHelper(
        INamedTypeSymbol type, string name, Compilation compilation, CancellationToken token, ITypeSymbol? valueType = null)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers(name))
            {
                if (member is IMethodSymbol method && compilation.IsSymbolAccessibleWithin(method, type)
                    && MatchesArguments(method, valueType))
                    return !HasHelper(type, name, compilation, token, valueType);
            }
        }
        return false;
    }

    private static bool HasSignature(IMethodSymbol method, ITypeSymbol? valueType) =>
        (method.Name != "SetProperty" || method.ReturnType.SpecialType == SpecialType.System_Boolean)
        && MatchesArguments(method, valueType);

    private static bool MatchesArguments(IMethodSymbol method, ITypeSymbol? valueType)
    {
        var args = method.Parameters;
        switch (method.Name)
        {
            case "SetProperty":
                if (args.Length is not (3 or 4) || args[0].RefKind != RefKind.Ref
                    || args[1].RefKind != RefKind.None || args[2].RefKind != RefKind.None
                    || !SymbolEqualityComparer.Default.Equals(args[0].Type, args[1].Type)
                    || !args[2].Type.HasFullyQualifiedMetadataName("System.Action")
                    || args.Length == 4 && !args[3].IsOptional)
                    return false;
                return method.Arity == 1 && SymbolEqualityComparer.Default.Equals(args[0].Type, method.TypeParameters[0])
                    || method.Arity == 0 && SymbolEqualityComparer.Default.Equals(args[0].Type, valueType);
            case "ValidateProperty":
                return method.Arity == 0 && args.Length == 2 && args[0].Type.SpecialType == SpecialType.System_Object
                    && args[1].Type.SpecialType == SpecialType.System_String
                    && args.All(static p => p.RefKind == RefKind.None);
            default:
                return method.Arity == 0 && args.Length == 1 && args[0].RefKind == RefKind.None
                    && args[0].Type.SpecialType == SpecialType.System_String;
        }
    }

    private static bool BlocksRaiseOrOn(INamedTypeSymbol type, string method, string argument) =>
        type.GetMembers(method).Any(m => m is not IMethodSymbol helper || helper.Arity == 0
            && helper.Parameters.Length == 1 && helper.Parameters[0].RefKind == RefKind.None
            && helper.Parameters[0].Type.HasFullyQualifiedMetadataName(argument));

    private static bool BlocksSetWithCallback(INamedTypeSymbol type) =>
        type.GetMembers("SetProperty").Any(m => m is not IMethodSymbol helper || helper.Arity == 1
            && helper.Parameters.Length == 4
            && helper.Parameters[0].RefKind != RefKind.None
            && SymbolEqualityComparer.Default.Equals(helper.Parameters[0].Type, helper.TypeParameters[0])
            && SymbolEqualityComparer.Default.Equals(helper.Parameters[1].Type, helper.TypeParameters[0])
            && helper.Parameters[2].Type.HasFullyQualifiedMetadataName("System.Action")
            && helper.Parameters[3].Type.SpecialType == SpecialType.System_String);

    internal static NotificationMembers Resolve(
        INamedTypeSymbol type, bool changing, Compilation compilation, CancellationToken token,
        out string? problem)
    {
        problem = null;
        string channel = changing ? "PropertyChanging" : "PropertyChanged";
        if (changing && InheritsGeneratedChanging(type, token))
        {
            if (BlocksGeneratedHelper(type, "RaisePropertyChanging", compilation, token))
                problem = "RaisePropertyChanging(string)";
            return NotificationMembers.None;
        }

        bool hasRaise = HasHelper(type, "Raise" + channel, compilation, token);
        if (changing && hasRaise && Implements(type, "INotifyPropertyChanging"))
            return NotificationMembers.None;

        if (changing && Implements(type.BaseType, "INotifyPropertyChanging"))
        {
            // An inherited event can only be invoked by its declaring class.
            problem = "RaisePropertyChanging(string)";
            return NotificationMembers.None;
        }

        NotificationMembers members = type.IsSealed ? NotificationMembers.Sealed : NotificationMembers.None;
        bool hasOn = type.GetMembers("On" + channel).OfType<IMethodSymbol>().Any(m =>
            !m.IsStatic && m.Arity == 0 && m.Parameters.Length == 1 && m.Parameters[0].RefKind == RefKind.None
            && m.Parameters[0].Type.HasFullyQualifiedMetadataName("System.ComponentModel." + channel + "EventArgs"));
        var declarations = type.GetMembers(channel);
        if (declarations.IsEmpty)
            members |= NotificationMembers.Event;
        else if (declarations[0] is not IEventSymbol { IsStatic: false, DeclaredAccessibility: Accessibility.Public } existing
            || !existing.Type.HasFullyQualifiedMetadataName("System.ComponentModel." + channel + "EventHandler")
            || !hasRaise && !hasOn && existing.DeclaringSyntaxReferences.Any(r => r.GetSyntax(token) is EventDeclarationSyntax))
        {
            problem = channel + " event";
            return NotificationMembers.None;
        }

        if (!hasRaise)
        {
            if (BlocksRaiseOrOn(type, "Raise" + channel, "System.String")
                || !hasOn && BlocksRaiseOrOn(type, "On" + channel, "System.ComponentModel." + channel + "EventArgs"))
            {
                problem = "instance Raise" + channel + "(string) and compatible On" + channel;
                return NotificationMembers.None;
            }
            members |= NotificationMembers.Raise;
            if (!hasOn)
                members |= NotificationMembers.On;
        }
        if (!changing)
        {
            if (!HasHelper(type, "SetProperty", compilation, token))
            {
                if (BlocksSetWithCallback(type))
                {
                    problem = "bool SetProperty<T>(ref T, T, Action, [string])";
                    return NotificationMembers.None;
                }
                members |= NotificationMembers.SetWithCallback;
            }
            if (!type.GetMembers("SetProperty").OfType<IMethodSymbol>().Any(static m => m.Arity == 1
                && m.Parameters.Length == 3 && m.Parameters[0].RefKind == RefKind.Ref
                && m.Parameters[2].Type.SpecialType == SpecialType.System_String))
                members |= NotificationMembers.Set;
        }
        return members;
    }
}
