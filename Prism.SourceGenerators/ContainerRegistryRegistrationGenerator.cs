using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis.CSharp;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Diagnostics;
using Prism.SourceGenerators.Extensions;
using Prism.SourceGenerators.Models;
using Prism.SourceGenerators.Helpers;

namespace Prism.SourceGenerators;

/// <summary>
/// Ordinal alignment with <c>PrismRegistrationLifetime</c> in MvvmAIO.Prism.Core (generator assembly does not reference attribute enum type).
/// Int underlying type matches Roslyn <see cref="Microsoft.CodeAnalysis.TypedConstant"/> enum values passed to <see cref="Enum.IsDefined"/>.
/// </summary>
internal enum PrismRegistrationLifetimeOrdinal
{
    Transient = 0,
    Scoped = 1,
    Singleton = 2,
}

/// <summary>
/// Emits <c>PrismRegistrationExtensions.RegisterGeneratedTypes</c> from MvvmAIO.Prism.Core registration attributes,
/// using Prism <c>IContainerRegistry</c> APIs compatible with both Prism 8 and Prism 9+.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ContainerRegistryRegistrationGenerator : IIncrementalGenerator
{
    /// <summary>Deterministic emission order: navigation, dialogs, then lifetime-based registrations.</summary>
    private const byte SortNavigation = 0;

    private const byte SortDialog = 1;

    private const byte SortSingleton = 2;

    private const byte SortScoped = 3;

    private const byte SortTransient = 4;

    private static readonly string[] AttributeMetadataNames =
    {
        "Prism.SourceGenerators.RegisterTransientAttribute",
        "Prism.SourceGenerators.RegisterTransientAttribute`1",
        "Prism.SourceGenerators.RegisterScopedAttribute",
        "Prism.SourceGenerators.RegisterScopedAttribute`1",
        "Prism.SourceGenerators.RegisterSingletonAttribute",
        "Prism.SourceGenerators.RegisterSingletonAttribute`1",
        "Prism.SourceGenerators.RegisterAttribute",
        "Prism.SourceGenerators.RegisterAttribute`1",
        "Prism.SourceGenerators.RegisterForNavigationAttribute",
        "Prism.SourceGenerators.RegisterForNavigationAttribute`1",
        "Prism.SourceGenerators.RegisterDialogAttribute",
        "Prism.SourceGenerators.RegisterDialogAttribute`1",
        "Prism.SourceGenerators.RegisterDialogWindowAttribute",
    };

    private static readonly DiagnosticDescriptor NamedScoped = new(
        "PSG4003", "Named scoped registration is unavailable",
        "The Prism registry does not support scoped registration '{0}' by name. Omit Name or register it manually.",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor DuplicateKey = new(
        "PSG4004", "Duplicate registration key",
        "The {0} key '{1}' is used more than once. Use distinct names.",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnsupportedType = new(
        "PSG4005", "Unsupported registration type",
        "Registration type '{0}' must be a closed type accessible to the generated registration method",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor MissingConstraint = new(
        "PSG4006", "Incompatible dialog registration",
        "The type '{0}' must implement '{1}' for this registration",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor MissingRegistry = new(
        "PSG4007", "Prism registration API unavailable",
        "Reference a Prism package providing '{0}' to generate this registration",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor MissingViewModel = new(
        "PSG4008", "Required view model is missing",
        "Specify ViewModelType on '{0}' or use the generic registration attribute",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // A registration's location belongs to diagnostics only. Cross the value-equality
        // boundary before collecting, so trivia never invalidates the global key index.
        var inputs = AttributeMetadataNames.Select(name => CreateAttributeProvider(context, name)).ToArray();
        var batches = inputs.Select(static input => input
            .Where(static row => row.Call is not null)
            .Select(static (row, _) => row.Call!)
            .Track("Prism.Registration.Call")
            .Collect()).ToArray();
        var calls = batches[0];
        for (int i = 1; i < batches.Length; i++)
        {
            calls = calls.Combine(batches[i]).Select(static (pair, token) =>
            {
                token.ThrowIfCancellationRequested();
                return pair.Right.IsEmpty ? pair.Left : pair.Left.AddRange(pair.Right);
            });
        }

        var ordered = calls.Select(static (items, token) =>
        {
            token.ThrowIfCancellationRequested();
            return items.OrderBy(static item => item.SortGroup)
                .ThenBy(static item => item.Text, StringComparer.Ordinal).ToImmutableArray().AsEquatableArray();
        }).Track("Prism.Registration.Ordered");

        var duplicates = ordered.Select(static (items, token) =>
        {
            var keys = new HashSet<(string, string?)>();
            var repeated = ImmutableHashSet.CreateBuilder<(string, string?)>();
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                if (item.Key is { } key && !keys.Add(key))
                    repeated.Add(key);
            }
            return repeated.ToImmutable();
        }).WithComparer(new KeySetComparer()).Track("Prism.Registration.DuplicateKeys");

        foreach (var input in inputs)
        {
            context.RegisterSourceOutput(input.Where(static row => row.Error is not null),
                static (spc, row) => spc.ReportDiagnostic(row.Error!.ToDiagnostic()));
            var conflicts = input.Where(static row => row.Call?.Key is not null)
                .Combine(duplicates)
                .Where(static pair => pair.Right.Contains(pair.Left.Call!.Key!.Value))
                .Select(static (pair, _) => pair.Left)
                .Track("Prism.Registration.Conflict");
            context.RegisterSourceOutput(conflicts, static (spc, row) =>
            {
                var key = row.Call!.Key!.Value;
                spc.ReportDiagnostic(Diagnostic.Create(DuplicateKey, row.Origin, key.Method, key.Name ?? "<default>"));
            });
        }

        var module = context.CompilationProvider.Select(static (compilation, token) =>
        {
            bool imported = false;
            foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                token.ThrowIfCancellationRequested();
                if (assembly.GetTypeByMetadataName("Prism.SourceGenerators.PrismRegistrationExtensions") is not null)
                {
                    imported = true;
                    break;
                }
            }
            return (Name: EncodeModuleName(compilation.AssemblyName ?? "Assembly"), Imported: imported);
        }).Track("Prism.Registration.Module");

        // Even a duplicate-only module exposes an empty extension for callers.
        var output = ordered.Combine(duplicates).Combine(module).Track("Prism.Registration.Emit");
        context.RegisterSourceOutput(output, static (spc, input) =>
        {
            if (!input.Left.Left.IsEmpty)
                Emit(spc, input.Left.Left, input.Left.Right, input.Right.Name, input.Right.Imported);
        });
    }

    private static IncrementalValuesProvider<Registration> CreateAttributeProvider(
        IncrementalGeneratorInitializationContext context, string metadataName) =>
        context.SyntaxProvider.ForAttributeWithMetadataName(
            metadataName,
            static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax,
            (ctx, ct) => Extract(ctx, metadataName, ct))
            .SelectMany(static (items, _) => items);

    private static ImmutableArray<Registration> Extract(
        GeneratorAttributeSyntaxContext context, string metadataName, CancellationToken token)
    {
        if (context.TargetSymbol is not INamedTypeSymbol { TypeKind: TypeKind.Class } type)
        {
            return ImmutableArray<Registration>.Empty;
        }

        var builder = ImmutableArray.CreateBuilder<Registration>();
        foreach (var attribute in context.Attributes)
        {
            token.ThrowIfCancellationRequested();
            // A symbol includes attributes from every partial declaration, even in another tree.
            if (attribute.ApplicationSyntaxReference is not { } reference ||
                reference.SyntaxTree != context.TargetNode.SyntaxTree ||
                !context.TargetNode.Span.Contains(reference.Span) ||
                attribute.AttributeClass?.GetFullyQualifiedMetadataName() != metadataName)
            {
                continue;
            }

            builder.Add(CreateRegistration(context.SemanticModel.Compilation, type, attribute,
                reference.GetSyntax(token), token));
        }

        return builder.ToImmutable();
    }

    private static Registration CreateRegistration(
        Compilation compilation, INamedTypeSymbol implementation, AttributeData attribute,
        SyntaxNode origin, CancellationToken token)
    {
        Registration Invalid(DiagnosticDescriptor descriptor, params string[] args) =>
            new(Error: DiagnosticInfo.Create(descriptor, origin, args));

        string type = TypeFq(implementation);
        INamedTypeSymbol attributeClass = attribute.AttributeClass!;
        string kind = attributeClass.Name;
        string? name = NamedValue(attribute, "Name") as string;
        if (string.IsNullOrEmpty(name))
        {
            name = null;
        }

        if (!IsUsable(implementation, compilation, token) || implementation.IsStatic)
        {
            return Invalid(UnsupportedType, type);
        }

        bool window = kind == "RegisterDialogWindowAttribute";
        bool dialog = kind == "RegisterDialogAttribute";
        bool navigation = kind == "RegisterForNavigationAttribute";
        ITypeSymbol? other = attributeClass.TypeArguments.FirstOrDefault() ??
            NamedValue(attribute, dialog || navigation ? "ViewModelType" : "ServiceType") as ITypeSymbol;

        if ((dialog || navigation) && !attributeClass.IsGenericType &&
            !attribute.NamedArguments.Any(static arg => arg.Key == "ViewModelType"))
        {
            return Invalid(MissingViewModel, type);
        }
        if ((dialog || navigation) && (other is not INamedTypeSymbol || other.TypeKind == TypeKind.Error))
        {
            return Invalid(DiagnosticDescriptors.ViewModelTypeNotFound, type);
        }
        if (other is not null && !IsUsable(other, compilation, token))
        {
            return Invalid(UnsupportedType, TypeFq(other));
        }

        const string registryName = "Prism.Ioc.IContainerRegistry";
        if (compilation.GetTypeByMetadataName(registryName) is not { } registry)
        {
            return Invalid(MissingRegistry, registryName);
        }

        if (navigation || dialog || window)
        {
            string method = navigation ? "RegisterForNavigation" : dialog ? "RegisterDialog" : "RegisterDialogWindow";
            int arity = window ? 1 : 2;
            IMethodSymbol? api = FindRegistrationExtension(compilation, registry, method, arity, token);
            if (api is null)
            {
                return Invalid(MissingRegistry, method);
            }

            if (!navigation)
            {
                ITypeSymbol target = window ? implementation : other!;
                foreach (var constraint in api.TypeParameters[arity - 1].ConstraintTypes)
                {
                    if (!IsAssignable(compilation, target, constraint) &&
                        !(dialog && GeneratesDialogAware(compilation, target, constraint, token)))
                    {
                        return Invalid(MissingConstraint, TypeFq(target), TypeFq(constraint));
                    }
                }
            }

            string? key = window ? name : name ?? implementation.Name;
            string typeArguments = window ? type : $"{type}, {TypeFq(other!)}";
            string call = $"containerRegistry.{method}<{typeArguments}>({Literal(key)});";
            return new Registration(new RegistrationCall(navigation ? SortNavigation : SortDialog, call,
                // Prism uses the same object/name mapping for navigation and dialog views.
                Key: (window ? "dialog window" : "view", key)), origin.GetLocation());
        }

        if (other is not null && !IsAssignable(compilation, implementation, other))
        {
            return Invalid(DiagnosticDescriptors.ServiceTypeNotAssignable, type, TypeFq(other));
        }

        var lifetime = kind switch
        {
            "RegisterSingletonAttribute" => PrismRegistrationLifetimeOrdinal.Singleton,
            "RegisterScopedAttribute" => PrismRegistrationLifetimeOrdinal.Scoped,
            _ => (PrismRegistrationLifetimeOrdinal)(NamedValue(attribute, "ServiceLifetime") as int? ?? 0)
        };
        var (serviceMethod, order) = lifetime switch
        {
            PrismRegistrationLifetimeOrdinal.Singleton => ("RegisterSingleton", SortSingleton),
            PrismRegistrationLifetimeOrdinal.Scoped => ("RegisterScoped", SortScoped),
            _ => ("Register", SortTransient)
        };
        if (order == SortScoped && name is not null &&
            !registry.GetMembers(serviceMethod).OfType<IMethodSymbol>().Any(static m =>
                m.Parameters.Length == 3 && m.Parameters[0].Type.HasFullyQualifiedName("global::System.Type") &&
                m.Parameters[1].Type.HasFullyQualifiedName("global::System.Type") &&
                m.Parameters[2].Type.SpecialType == SpecialType.System_String))
        {
            return Invalid(NamedScoped, name);
        }

        string service = other is null ? type : TypeFq(other);
        string arguments = other is null ? type : $"{service}, {type}";
        string statement = name is null
            ? $"containerRegistry.{serviceMethod}<{arguments}>();"
            : $"containerRegistry.{serviceMethod}(typeof({service}), typeof({type}), {Literal(name)});";
        string? check = NamedValue(attribute, "IfNotRegistered") is true
            ? $"typeof({service})" + (name is null ? "" : $", {Literal(name)}")
            : null;
        return new Registration(new RegistrationCall(order, statement, check));
    }

    private static bool IsUsable(ITypeSymbol type, Compilation compilation, CancellationToken token)
    {
        if (type is not INamedTypeSymbol named || named.IsUnboundGenericType ||
            type.TypeKind == TypeKind.Error || type.SpecialType == SpecialType.System_Void ||
            !compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
        {
            return false;
        }

        for (; named is not null; named = named.ContainingType)
        {
            token.ThrowIfCancellationRequested();
            if (named.TypeArguments.Any(a => a.TypeKind is TypeKind.TypeParameter or TypeKind.Error ||
                    (a is INamedTypeSymbol && !IsUsable(a, compilation, token))) ||
                named.DeclaringSyntaxReferences.Any(r => r.GetSyntax(token) is BaseTypeDeclarationSyntax declaration &&
                    declaration.Modifiers.Any(static modifier => modifier.ValueText == "file")))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsAssignable(Compilation compilation, ITypeSymbol from, ITypeSymbol to)
    {
        var conversion = compilation.ClassifyConversion(from, to);
        return conversion.IsIdentity || (conversion.IsImplicit && conversion.IsReference);
    }

    private static bool GeneratesDialogAware(Compilation compilation, ITypeSymbol type, ITypeSymbol constraint, CancellationToken token)
    {
        if (constraint.ToDisplayString() != $"{PrismDialogsModel.ResolveDialogsNamespace(compilation)}.IDialogAware")
        {
            return false;
        }
        for (var current = type as INamedTypeSymbol; current is not null; current = current.BaseType)
        {
            if (current.HasAttributeWithFullyQualifiedMetadataName(DialogAwareMetadataExtractor.DialogAwareAttributeMetadataName))
            {
                return DialogAwareMetadataExtractor.CanImplement(current, compilation, token);
            }
        }
        return false;
    }

    private static IMethodSymbol? FindRegistrationExtension(
        Compilation compilation, INamedTypeSymbol registry, string name, int arity, CancellationToken token)
    {
        // Core and the UI package can each declare Prism.Ioc.IContainerRegistryExtensions.
        // Lookup in the merged namespace, rather than by the (ambiguous) metadata type name.
        foreach (var ns in compilation.GlobalNamespace.GetMembers("Prism").OfType<INamespaceSymbol>()
            .SelectMany(static n => n.GetMembers("Ioc")).OfType<INamespaceSymbol>())
        {
            foreach (var type in ns.GetTypeMembers())
            {
                token.ThrowIfCancellationRequested();
                if (!type.IsStatic)
                {
                    continue;
                }
                foreach (var method in type.GetMembers(name).OfType<IMethodSymbol>())
                {
                    if (method.IsExtensionMethod && method.Arity == arity &&
                        SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, registry) &&
                        compilation.IsSymbolAccessibleWithin(method, compilation.Assembly))
                    {
                        return method;
                    }
                }
            }
        }
        return null;
    }

    private static object? NamedValue(AttributeData attribute, string name)
    {
        foreach (var pair in attribute.NamedArguments)
        {
            if (pair.Key == name && pair.Value.Kind != TypedConstantKind.Array)
            {
                return pair.Value.Value;
            }
        }
        return null;
    }

    private static string TypeFq(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    private static string Literal(string? value) => value is null ? "" : SymbolDisplay.FormatLiteral(value, quote: true);

    private static string EncodeModuleName(string name)
    {
        var result = new StringBuilder("Register_");
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c))
            {
                result.Append(c);
            }
            else
            {
                result.Append('_').Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        return result.ToString();
    }

    private static void Emit(SourceProductionContext context, EquatableArray<RegistrationCall> items,
        ImmutableHashSet<(string, string?)> duplicates, string moduleName, bool hasImportedRegistrations)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("using global::Prism.Ioc;");
        sb.AppendLine("namespace Prism.SourceGenerators");
        sb.AppendLine("{");
        sb.AppendLine("    public static partial class PrismRegistrationExtensions");
        sb.AppendLine("    {");
        sb.AppendLine("        public static void RegisterGeneratedTypes(this global::Prism.Ioc.IContainerRegistry containerRegistry)");
        sb.AppendLine($"            => {moduleName}.RegisterGeneratedTypes(containerRegistry);");
        sb.AppendLine("    }");
        sb.AppendLine($"    public static class {moduleName}");
        sb.AppendLine("    {");
        sb.AppendLine("        public static void RegisterGeneratedTypes(global::Prism.Ioc.IContainerRegistry containerRegistry)");
        sb.AppendLine("        {");
        foreach (var item in items)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (item.Key is { } key && duplicates.Contains(key))
                continue;
            if (item.Check is not null)
            {
                sb.AppendLine($"            if (!containerRegistry.IsRegistered({item.Check}))");
                sb.AppendLine("            {");
                sb.AppendLine($"                {item.Text}");
                sb.AppendLine("            }");
            }
            else
            {
                sb.AppendLine($"            {item.Text}");
            }
        }
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        if (hasImportedRegistrations)
        {
            // At file scope local extensions take precedence over imported extensions.
            sb.AppendLine("internal static class PrismLocalRegistrationExtensions");
            sb.AppendLine("{");
            sb.AppendLine("    internal static void RegisterGeneratedTypes(this global::Prism.Ioc.IContainerRegistry containerRegistry)");
            sb.AppendLine($"        => global::Prism.SourceGenerators.{moduleName}.RegisterGeneratedTypes(containerRegistry);");
            sb.AppendLine("}");
        }
        context.AddSource("PrismRegistrationExtensions.g.cs", sb.ToString());
    }

    private sealed class KeySetComparer : IEqualityComparer<ImmutableHashSet<(string, string?)>>
    {
        public bool Equals(ImmutableHashSet<(string, string?)>? x, ImmutableHashSet<(string, string?)>? y) =>
            ReferenceEquals(x, y) || x is not null && y is not null && x.SetEquals(y);

        public int GetHashCode(ImmutableHashSet<(string, string?)> keys)
        {
            int hash = 0;
            foreach (var key in keys)
                hash ^= key.GetHashCode();
            return hash;
        }
    }

    private sealed record RegistrationCall(byte SortGroup, string Text, string? Check = null,
        (string Method, string? Name)? Key = null);

    private sealed record Registration(RegistrationCall? Call = null, Location? Origin = null, DiagnosticInfo? Error = null);
}
