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
        var combined = CreateAttributeProvider(context, AttributeMetadataNames[0]).Collect();
        for (int i = 1; i < AttributeMetadataNames.Length; i++)
        {
            combined = combined
                .Combine(CreateAttributeProvider(context, AttributeMetadataNames[i]).Collect())
                .Select(static (pair, _) => pair.Left.AddRange(pair.Right));
        }

        var module = context.CompilationProvider.Select(static (compilation, _) => (
            Name: EncodeModuleName(compilation.AssemblyName ?? "Assembly"),
            HasImportedRegistrations: compilation.SourceModule.ReferencedAssemblySymbols.Any(
                static a => a.GetTypeByMetadataName("Prism.SourceGenerators.PrismRegistrationExtensions") is not null)));

        context.RegisterSourceOutput(combined.Combine(module), static (spc, input) =>
        {
            if (!input.Left.IsDefaultOrEmpty)
            {
                Emit(spc, input.Left, input.Right.Name, input.Right.HasImportedRegistrations);
            }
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
            return new Registration(navigation ? SortNavigation : SortDialog, call,
                // Prism uses the same object/name mapping for navigation and dialog views.
                Key: (window ? "dialog window" : "view", key), Origin: origin.GetLocation());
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
        return new Registration(order, statement, check);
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

    private static void Emit(SourceProductionContext context, ImmutableArray<Registration> items,
        string moduleName, bool hasImportedRegistrations)
    {
        var keys = new HashSet<(string, string?)>();
        var duplicates = new HashSet<(string, string?)>();
        // An ordered collection provides cancellation points between individual insertions.
        var ordered = new SortedDictionary<string, List<Registration>>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (item.Error is not null)
            {
                context.ReportDiagnostic(item.Error.ToDiagnostic());
                continue;
            }
            if (item.Key is { } key && !keys.Add(key))
            {
                duplicates.Add(key);
            }
            string sortKey = (char)item.SortGroup + item.Text;
            if (!ordered.TryGetValue(sortKey, out var group))
            {
                ordered.Add(sortKey, group = new List<Registration>());
            }
            group.Add(item);
        }

        if (ordered.Count == 0)
        {
            return;
        }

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
        foreach (var group in ordered.Values)
        {
            foreach (var item in group)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (item.Key is { } key && duplicates.Contains(key))
                {
                    context.ReportDiagnostic(Diagnostic.Create(DuplicateKey, item.Origin, key.Method, key.Name ?? "<default>"));
                    continue;
                }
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

    private sealed record Registration(
        byte SortGroup = 0,
        string Text = "",
        string? Check = null,
        (string Method, string? Name)? Key = null,
        Location? Origin = null,
        DiagnosticInfo? Error = null);
}
