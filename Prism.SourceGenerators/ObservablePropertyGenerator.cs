using System;
using System.Collections.Generic;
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
/// A source generator that generates observable properties for classes inheriting from <c>Prism.Mvvm.BindableBase</c>
/// or using generated <c>[BindableBase]</c> MVVM helpers.
/// <para>
/// Attributes are supplied by the <c>MvvmAIO.Prism.Core</c> assembly (referenced by the <c>MvvmAIO.Prism.SourceGenerators</c> NuGet package).
/// Supports two usage modes:
/// <list type="bullet">
/// <item><b>Field target</b> (C# 7.3+): Apply <c>[ObservableProperty]</c> to a private field to generate
/// a property (default <c>public</c>; optional <c>PropertyAccess</c> on the attribute) that calls
/// <c>SetProperty</c> in the setter.</item>
/// <item><b>Partial property target</b> (C# 13+): Apply <c>[ObservableProperty]</c> to a <c>partial</c> property
/// to generate the implementing declaration using explicit storage on C# 13 and <c>field</c> where available.</item>
/// </list>
/// For any type with <c>[ObservableProperty]</c> members, setters always emit a guarded <c>RaisePropertyChanging</c> call.
/// If the type hierarchy does not already implement <c>INotifyPropertyChanging</c> (and the type is not covered by generated <c>[BindableBase]</c> companion output), <see cref="PropertyChangingGenerator"/> adds <c>*.ObservablePropertyChanging.g.cs</c> with the interface and helpers.
/// </para>
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ObservablePropertyGenerator : IIncrementalGenerator
{
    private const string AttributeName = "Prism.SourceGenerators.ObservablePropertyAttribute";
    private const string NotifyPropertyChangedForAttributeName = "Prism.SourceGenerators.NotifyPropertyChangedForAttribute";
    private const string NotifyCanExecuteChangedForAttributeName = "Prism.SourceGenerators.NotifyCanExecuteChangedForAttribute";
    private const string DelegateCommandAttributeName = "Prism.SourceGenerators.DelegateCommandAttribute";
    private const string AsyncDelegateCommandAttributeName = "Prism.SourceGenerators.AsyncDelegateCommandAttribute";
    private const string NotifyDataErrorInfoAttributeName = "Prism.SourceGenerators.NotifyDataErrorInfoAttribute";
    private const string FromNavigationParameterAttributeName = "Prism.SourceGenerators.FromNavigationParameterAttribute";
    private const string FromDialogParameterAttributeName = "Prism.SourceGenerators.FromDialogParameterAttribute";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // --- Pipeline 1: Field targets (traditional, C# 7.3+) ---
        IncrementalValuesProvider<Result<PropertyGenerationInfo>> fieldInfos =
            context.SyntaxProvider
                .ForAttributeWithMetadataName(
                    AttributeName,
                    static (node, _) => node is VariableDeclaratorSyntax
                    {
                        Parent: VariableDeclarationSyntax
                        {
                            Parent: FieldDeclarationSyntax
                            {
                                Parent: ClassDeclarationSyntax or RecordDeclarationSyntax
                            }
                        }
                    },
                    static (context, token) => ExtractFieldInfo(context, token))
                .Track("Prism.ObservableProperty.Field");

        RegisterDiagnosticsAndSource(context, fieldInfos);

        // --- Pipeline 2: Property targets (partial property, C# 13+) ---
        IncrementalValuesProvider<Result<PropertyGenerationInfo>> propertyInfos =
            context.SyntaxProvider
                .ForAttributeWithMetadataName(
                    AttributeName,
                    static (node, _) => node is PropertyDeclarationSyntax
                    {
                        Parent: ClassDeclarationSyntax or RecordDeclarationSyntax
                    },
                    static (context, token) => ExtractPropertyInfo(context, token))
                .Track("Prism.ObservableProperty.Partial");

        RegisterDiagnosticsAndSource(context, propertyInfos);
    }

    private static void RegisterDiagnosticsAndSource(
        IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<Result<PropertyGenerationInfo>> infos)
    {
        // Report diagnostics
        context.RegisterSourceOutput(
            infos.Where(static item => !item.Errors.IsEmpty),
            static (context, result) =>
            {
                foreach (DiagnosticInfo diagnostic in result.Errors.AsImmutableArray())
                {
                    context.ReportDiagnostic(diagnostic.ToDiagnostic());
                }
            });

        // Generate source for valid items
        context.RegisterSourceOutput(
            infos
                .Where(static item => item.Value is not null && !item.HasBlockingDiagnostics)
                .Select(static (item, _) => item.Value!),
            static (context, info) =>
            {
                CompilationUnitSyntax compilationUnit = ObservablePropertySyntax.CreateCompilationUnit(info);
                context.AddSource(
                    $"{info.Hierarchy.FilenameHint}.{info.PropertyName}.g.cs",
                    compilationUnit);
            });
    }

    private static Result<PropertyGenerationInfo> ExtractFieldInfo(
        GeneratorAttributeSyntaxContext context, System.Threading.CancellationToken token)
    {
        IFieldSymbol fieldSymbol = (IFieldSymbol)context.TargetSymbol;
        INamedTypeSymbol containingType = fieldSymbol.ContainingType;

        if (!IsPartial(containingType, token))
        {
            return new Result<PropertyGenerationInfo>(
                default!,
                ImmutableArray.Create(
                    DiagnosticInfo.Create(
                        DiagnosticDescriptors.NonPartialClassWithObservableProperty,
                        containingType,
                        containingType.Name)));
        }

        string fieldName = fieldSymbol.Name;
        if (!IsWritable(fieldSymbol))
            return InvalidProperty(context.TargetNode, "annotate a writable field on an instance type");

        string propertyName = NamingHelpers.GetPropertyNameFromField(fieldName);
        if (!HasValidName(fieldSymbol, propertyName, token))
        {
            return new(default!, ImmutableArray.Create(DiagnosticInfo.Create(
                ObservableDiagnostics.InvalidName, fieldSymbol, fieldName, propertyName)));
        }
        string storage = (fieldSymbol.IsStatic ? containingType.GetFullyQualifiedName() : "this") + "." + Escape(fieldName);
        string fieldType = fieldSymbol.Type.GetFullyQualifiedNameWithNullabilityAnnotations();
        HierarchyInfo hierarchy = HierarchyInfo.From(containingType);
        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        if (!ValidateHelpers(fieldSymbol, fieldSymbol.Type, context.SemanticModel.Compilation, diagnostics, token))
            return new(default!, ImmutableArray<DiagnosticInfo>.Empty);
        var notifyProps = CollectTargets(fieldSymbol, context.SemanticModel.Compilation, false, diagnostics, token);
        var notifyCommands = CollectTargets(fieldSymbol, context.SemanticModel.Compilation, true, diagnostics, token);
        var field = (FieldDeclarationSyntax)context.TargetNode.Parent!.Parent!;
        ImmutableArray<string> forwardedAttributes = CollectForwardedAttributes(
            field.AttributeLists, AttributeTargets.Property, context.SemanticModel, token, diagnostics);

        Accessibility generatedPropertyAccessibility = ReadPropertyAccessFromObservablePropertyAttribute(context.Attributes[0]);

        bool notifyDataErrorInfo = ShouldValidate(
            fieldSymbol, generatedPropertyAccessibility, context.SemanticModel.Compilation, diagnostics, token);

        return new Result<PropertyGenerationInfo>(
            new PropertyGenerationInfo(hierarchy, storage, null, propertyName, fieldType,
                GetAccessModifierString(generatedPropertyAccessibility), "get", "set", notifyProps, notifyCommands, forwardedAttributes, notifyDataErrorInfo,
                fieldSymbol.Type.TypeKind == TypeKind.Dynamic),
            diagnostics.ToImmutable());
    }

    private static Result<PropertyGenerationInfo> ExtractPropertyInfo(
        GeneratorAttributeSyntaxContext context, System.Threading.CancellationToken token)
    {
        IPropertySymbol propertySymbol = (IPropertySymbol)context.TargetSymbol;
        INamedTypeSymbol containingType = propertySymbol.ContainingType;

        // Check containing type is partial
        if (!IsPartial(containingType, token))
        {
            return new Result<PropertyGenerationInfo>(
                default!,
                ImmutableArray.Create(
                    DiagnosticInfo.Create(
                        DiagnosticDescriptors.NonPartialClassWithObservableProperty,
                        containingType,
                        containingType.Name)));
        }

        // Check property is partial
        PropertyDeclarationSyntax propertySyntax = (PropertyDeclarationSyntax)context.TargetNode;
        bool isPropertyPartial = propertySyntax.Modifiers.Any(SyntaxKind.PartialKeyword);

        if (!isPropertyPartial)
        {
            return new Result<PropertyGenerationInfo>(
                default!,
                ImmutableArray.Create(
                    DiagnosticInfo.Create(
                        DiagnosticDescriptors.NonPartialPropertyWithObservableProperty,
                        propertySymbol,
                        propertySymbol.Name)));
        }

        string propertyName = propertySymbol.Name;
        string fieldType = propertySymbol.Type.GetFullyQualifiedNameWithNullabilityAnnotations();
        HierarchyInfo hierarchy = HierarchyInfo.From(containingType);

        Compilation compilation = context.SemanticModel.Compilation;
        bool supportsField = compilation.SupportsFieldKeyword();
        if (UnsupportedShape(propertySymbol, propertySyntax, supportsField, out var location) is { } reason)
            return InvalidProperty(location, reason);
        if (BlocksHook(containingType, propertyName) || ConflictsWithGeneratedMember(containingType, propertyName, token))
            return new(default!, ImmutableArray.Create(DiagnosticInfo.Create(
                ObservableDiagnostics.InvalidName, propertySymbol, propertyName, propertyName)));
        var accessors = propertySyntax.AccessorList!;
        string modifiers = string.Join(" ", propertySyntax.Modifiers.Select(static m => m.Text));
        string getter = AccessorSignature(accessors.Accessors.First(static a => a.IsKind(SyntaxKind.GetAccessorDeclaration)));
        string setter = AccessorSignature(accessors.Accessors.First(static a => !a.IsKind(SyntaxKind.GetAccessorDeclaration)));
        string? generatedField = null;
        if (!supportsField)
        {
            generatedField = "__psg_" + propertyName;
            // Vary only the prefix. Appending a suffix could steal the storage of Name_.
            int index = 0;
            while (StorageNameTaken(containingType, generatedField, token))
                generatedField = "__psg" + (++index).ToString(System.Globalization.CultureInfo.InvariantCulture) + "_" + propertyName;
        }

        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        if (!ValidateHelpers(propertySymbol, propertySymbol.Type, compilation, diagnostics, token))
            return new(default!, ImmutableArray<DiagnosticInfo>.Empty);
        var notifyProps = CollectTargets(propertySymbol, compilation, false, diagnostics, token);
        var notifyCommands = CollectTargets(propertySymbol, compilation, true, diagnostics, token);
        // Property metadata is already shared. Only explicit field-targeted attributes
        // require forwarding when we supply storage ourselves instead of using field.
        var storageAttributes = supportsField ? ImmutableArray<string>.Empty : CollectForwardedAttributes(
            propertySyntax.AttributeLists, AttributeTargets.Field, context.SemanticModel, token, diagnostics);
        bool notifyDataErrorInfo = ShouldValidate(
            propertySymbol, propertySymbol.GetMethod!.DeclaredAccessibility, context.SemanticModel.Compilation, diagnostics, token);

        return new Result<PropertyGenerationInfo>(
            new PropertyGenerationInfo(hierarchy, supportsField ? "field" : "this." + generatedField,
                generatedField, propertyName, fieldType, modifiers, getter, setter, notifyProps, notifyCommands,
                storageAttributes, notifyDataErrorInfo,
                propertySymbol.Type.TypeKind == TypeKind.Dynamic),
            diagnostics.ToImmutable());
    }

    // Other generators resolve observable properties before their generated declarations
    // are visible. Share the exact storage and declaration checks with those lookups.
    internal static bool CanGenerateField(
        IFieldSymbol field, System.Threading.CancellationToken token, Compilation compilation)
    {
        if (field.ContainingType.TypeKind != TypeKind.Class || !IsWritable(field)
            || !IsPartial(field.ContainingType, token)
            || !HasValidName(field, NamingHelpers.GetPropertyNameFromField(field.Name), token)
            || field.GetAttributes().FirstOrDefault(static a => a.AttributeClass?.ToDisplayString() == AttributeName) is not { } attribute)
            return false;

        return HasRequiredHelpers(field, field.Type,
            ReadPropertyAccessFromObservablePropertyAttribute(attribute), compilation, token);
    }

    private static bool HasRequiredHelpers(ISymbol member, ITypeSymbol type, Accessibility getter,
        Compilation compilation, System.Threading.CancellationToken token)
    {
        // Looking up a sibling must never recurse through its own dependent notifications.
        var diagnostics = ImmutableArray.CreateBuilder<DiagnosticInfo>();
        if (!ValidateHelpers(member, type, compilation, diagnostics, token))
            return false;
        ShouldValidate(member, getter, compilation, diagnostics, token);
        return !diagnostics.Any(static d => d.Descriptor.DefaultSeverity == DiagnosticSeverity.Error);
    }

    private static bool IsPartial(INamedTypeSymbol type, System.Threading.CancellationToken token) =>
        type.DeclaringSyntaxReferences.Any(r => r.GetSyntax(token) is TypeDeclarationSyntax declaration
            && declaration.Modifiers.Any(SyntaxKind.PartialKeyword));

    private static bool IsWritable(IFieldSymbol field) =>
        field.Name.Length != 0 && !field.IsReadOnly && !field.IsConst && !field.ContainingType.IsStatic;

    private static bool HasValidName(IFieldSymbol field, string name, System.Threading.CancellationToken token) =>
        SyntaxFacts.IsValidIdentifier(name) && name != field.ContainingType.Name
        && field.ContainingType.GetMembers(name).IsEmpty && !ConflictsWithOtherField(field, name, token)
        && !ConflictsWithGeneratedMember(field.ContainingType, name, token)
        && !BlocksHook(field.ContainingType, name);

    internal static bool BlocksHook(INamedTypeSymbol type, string name) =>
        type.GetMembers("On" + name + "Changed").Any(static m => m is not IMethodSymbol)
        || type.GetMembers("On" + name + "Changing").Any(static m => m is not IMethodSymbol);

    // A method overload can coexist with a hook. A generated property cannot.
    internal static bool ConflictsWithGeneratedMember(INamedTypeSymbol type, string name,
        System.Threading.CancellationToken token)
    {
        if (name is "PropertyChanged" or "RaisePropertyChanged" or "OnPropertyChanged" or "SetProperty")
            return PropertyChangingAnalysis.WillGenerateChanged(type);
        if (name is "PropertyChanging" or "RaisePropertyChanging" or "OnPropertyChanging")
            return PropertyChangingAnalysis.EmitsBindableBase(type)
                || PropertyChangingAnalysis.FirstObservable(type, token) is not null;
        if (name is "ErrorsChanged" or "HasErrors" or "GetErrors" or "ValidateProperty"
            or "ValidateAllProperties" or "ClearAllErrors" or "ClearErrors")
            return PropertyChangingAnalysis.WillGenerateValidator(type);
        if (!name.StartsWith("On", StringComparison.Ordinal)
            || !(name.EndsWith("Changed", StringComparison.Ordinal) || name.EndsWith("Changing", StringComparison.Ordinal)))
            return false;

        foreach (var member in type.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member.IsImplicitlyDeclared || !member.HasAttributeWithFullyQualifiedMetadataName(PropertyChangingAnalysis.ObservableAttribute))
                continue;
            string? property = member switch
            {
                IFieldSymbol field when IsWritable(field) => NamingHelpers.GetPropertyNameFromField(field.Name),
                IPropertySymbol p when !p.IsStatic => p.Name,
                _ => null,
            };
            if (property is not null && (name == "On" + property + "Changed" || name == "On" + property + "Changing"))
                return true;
        }
        return false;
    }

    internal static bool CanImplementProperty(
        IPropertySymbol property, Compilation compilation, System.Threading.CancellationToken token) =>
        property.ContainingType.TypeKind == TypeKind.Class && IsPartial(property.ContainingType, token)
        && property.HasAttributeWithFullyQualifiedMetadataName(AttributeName)
        && !BlocksHook(property.ContainingType, property.Name)
        && !ConflictsWithGeneratedMember(property.ContainingType, property.Name, token)
        && property.DeclaringSyntaxReferences.Any(r => r.GetSyntax(token) is PropertyDeclarationSyntax syntax
            && syntax.Modifiers.Any(SyntaxKind.PartialKeyword)
            && UnsupportedShape(property, syntax, compilation.SupportsFieldKeyword(), out _) is null)
        && HasRequiredHelpers(property, property.Type, property.GetMethod!.DeclaredAccessibility, compilation, token);

    private static string? UnsupportedShape(
        IPropertySymbol propertySymbol, PropertyDeclarationSyntax propertySyntax, bool supportsField, out SyntaxNode location)
    {
        location = propertySyntax;
        var language = ((CSharpParseOptions)propertySyntax.SyntaxTree.Options).LanguageVersion;

        if ((int)language < 1300 || (language == LanguageVersion.Preview && !supportsField))
            return "use a C# 13 or newer compiler, or annotate a field";

        if (!supportsField && propertySyntax.Initializer is { } initializer)
        {
            location = initializer;
            return "an initializer requires C# 14 or a compiler supporting preview field-backed properties; use a field or initialize in the constructor";
        }

        if (propertySymbol.IsStatic || propertySymbol.IsAbstract || propertySymbol.IsExtern
            || propertySymbol.GetMethod is null || propertySymbol.SetMethod is null
            || propertySyntax.ExplicitInterfaceSpecifier is not null
            || propertySyntax.AccessorList is not { } accessors
            || accessors.Accessors.Count != 2
            || accessors.Accessors.Any(static a => a.Body is not null || a.ExpressionBody is not null))
            return "declare an instance partial property with get and set or init accessors";

        return null;
    }

    private static string AccessorSignature(AccessorDeclarationSyntax accessor) =>
        string.Join(" ", accessor.Modifiers.Select(static m => m.Text).Append(accessor.Keyword.Text));

    internal static string Escape(string identifier) =>
        identifier == "field" || SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None ? "@" + identifier : identifier;

    private static Result<PropertyGenerationInfo> InvalidProperty(SyntaxNode node, string reason) =>
        new(default!, ImmutableArray.Create(DiagnosticInfo.Create(ObservableDiagnostics.UnsupportedProperty, node, reason)));

    private static bool StorageNameTaken(
        INamedTypeSymbol type, string name, System.Threading.CancellationToken token)
    {
        if (!type.GetMembers(name).IsEmpty)
            return true;
        foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
        {
            token.ThrowIfCancellationRequested();
            foreach (var attr in method.GetAttributes())
            {
                if (attr.AttributeClass?.ToDisplayString() is not (DelegateCommandAttributeName
                    or AsyncDelegateCommandAttributeName or RegionNavigationMetadataExtractor.NavigateCommandAttributeMetadataName
                    or DialogServiceCommandMetadataExtractor.ShowDialogCommandAttributeMetadataName))
                    continue;
                string command = DelegateCommandGenerator.GetCommandName(method, attr);
                if (command == name || command.Length != 0 && NamingHelpers.GetBackingFieldName(command) == name)
                    return true;
            }
        }
        return false;
    }

    private static bool ConflictsWithOtherField(IFieldSymbol field, string propertyName, System.Threading.CancellationToken token)
    {
        foreach (ISymbol member in field.ContainingType.GetMembers())
        {
            token.ThrowIfCancellationRequested();
            if (member is IFieldSymbol { IsImplicitlyDeclared: false } other && other.Name.Length > 0
                && !SymbolEqualityComparer.Default.Equals(field, other)
                && NamingHelpers.GetPropertyNameFromField(other.Name) == propertyName
                && other.HasAttributeWithFullyQualifiedMetadataName(AttributeName))
                return true;
        }
        return false;
    }

    private static ImmutableArray<string> CollectTargets(
        ISymbol member,
        Compilation compilation,
        bool commands,
        ImmutableArray<DiagnosticInfo>.Builder diagnostics,
        System.Threading.CancellationToken token)
    {
        var attributeName = commands ? NotifyCanExecuteChangedForAttributeName : NotifyPropertyChangedForAttributeName;
        var targets = ImmutableArray.CreateBuilder<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (AttributeData attr in member.GetAttributes())
        {
            if (attr.AttributeClass?.ToDisplayString() != attributeName)
                continue;

            foreach (string name in attr.GetStringArguments(token))
            {
                if (!seen.Add(name))
                    continue;

                if (SyntaxFacts.IsValidIdentifier(name)
                    && TryGetTarget(member.ContainingType, name, commands, compilation, token, out string target))
                {
                    targets.Add(target);
                    continue;
                }

                diagnostics.Add(DiagnosticInfo.Create(
                    commands ? DiagnosticDescriptors.NotifyCanExecuteChangedForCommandNotFound : ObservableDiagnostics.InvalidTarget,
                    member, name, member.ContainingType.Name));
            }
        }
        return targets.ToImmutable();
    }

    private static bool TryGetTarget(
        INamedTypeSymbol type, string name, bool commands, Compilation compilation, System.Threading.CancellationToken token,
        out string target)
    {
        target = commands ? "this." + Escape(name) + "?" : Escape(name);
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            var declared = current.GetMembers(name);
            if (!declared.IsEmpty)
            {
                foreach (var symbol in declared)
                {
                    if (!compilation.IsSymbolAccessibleWithin(symbol, type))
                        continue;
                    if (!commands)
                        return symbol is IFieldSymbol || symbol is IPropertySymbol property
                            && (!property.HasAttributeWithFullyQualifiedMetadataName(AttributeName)
                                || property.DeclaringSyntaxReferences.IsEmpty
                                || CanImplementProperty(property, compilation, token));
                    ITypeSymbol? commandType = symbol switch
                    {
                        IPropertySymbol { GetMethod: { } getter } p when compilation.IsSymbolAccessibleWithin(getter, type) => p.Type,
                        IFieldSymbol field => field.Type,
                        _ => null,
                    };
                    if (commandType is null || !CanRefreshCommand(commandType, type, compilation))
                        continue;
                    string receiver = symbol.IsStatic ? type.GetFullyQualifiedName() : "this";
                    target = receiver + "." + Escape(name) + (commandType.IsValueType ? "" : "?");
                    return true;
                }
                return false;
            }

            foreach (ISymbol member in current.GetMembers())
            {
                token.ThrowIfCancellationRequested();
                if (commands && member is IMethodSymbol method)
                {
                    foreach (var attribute in method.GetAttributes())
                    {
                        if (DelegateCommandGenerator.GetCommandName(method, attribute) != name)
                            continue;

                        // A matching attribute may still be blocked by its producer's diagnostics.
                        bool generated = attribute.AttributeClass?.ToDisplayString() switch
                        {
                            DelegateCommandAttributeName or AsyncDelegateCommandAttributeName =>
                                DelegateCommandGenerator.CanGenerateCommand(method, attribute, compilation, token),
                            RegionNavigationMetadataExtractor.NavigateCommandAttributeMetadataName =>
                                RegionNavigationMetadataExtractor.CanGenerateCommand(method, attribute, compilation, token),
                            DialogServiceCommandMetadataExtractor.ShowDialogCommandAttributeMetadataName =>
                                DialogServiceCommandMetadataExtractor.CanGenerateCommand(method, attribute, compilation, token),
                            _ => false,
                        };
                        if (generated)
                            return true;
                    }
                }
                else if (!commands && member is IFieldSymbol { IsImplicitlyDeclared: false } field
                    && field.Name.Length > 0 && NamingHelpers.GetPropertyNameFromField(field.Name) == name
                    && field.GetAttributes().FirstOrDefault(static a => a.AttributeClass?.ToDisplayString() == AttributeName) is { } attribute)
                {
                    return CanGenerateField(field, token, compilation)
                        && (SymbolEqualityComparer.Default.Equals(current, type)
                            || ReadPropertyAccessFromObservablePropertyAttribute(attribute) != Accessibility.Private);
                }
            }
        }
        return false;
    }

    private static bool CanRefreshCommand(ITypeSymbol command, INamedTypeSymbol within, Compilation compilation)
    {
        if (command.TypeKind == TypeKind.Dynamic)
            return true;
        for (var current = command; current is not null; current = current.BaseType)
        {
            if (HasRefreshMethod(current))
                return true;
        }
        return command.TypeKind == TypeKind.Interface && command.AllInterfaces.Any(HasRefreshMethod);

        bool HasRefreshMethod(ITypeSymbol type) =>
            type.GetMembers("RaiseCanExecuteChanged").OfType<IMethodSymbol>().Any(m =>
                !m.IsStatic && m.Arity == 0 && m.Parameters.All(static p => p.IsOptional || p.IsParams)
                && compilation.IsSymbolAccessibleWithin(m, within, command));
    }

    private static ImmutableArray<string> CollectForwardedAttributes(
        SyntaxList<AttributeListSyntax> lists,
        AttributeTargets target,
        SemanticModel semanticModel,
        System.Threading.CancellationToken token,
        ImmutableArray<DiagnosticInfo>.Builder diagnostics)
    {
        var forwarded = ImmutableArray.CreateBuilder<string>();
        var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (AttributeListSyntax list in lists)
        {
            if (target == AttributeTargets.Field
                ? list.Target?.Identifier.IsKind(SyntaxKind.FieldKeyword) != true
                : list.Target is not null && !list.Target.Identifier.IsKind(SyntaxKind.PropertyKeyword))
                continue;

            foreach (AttributeSyntax attribute in list.Attributes)
            {
                token.ThrowIfCancellationRequested();
                INamedTypeSymbol? type = ResolveAttributeType(attribute, semanticModel, token);
                if (type is null)
                {
                    if (list.Target is not null)
                        diagnostics.Add(DiagnosticInfo.Create(ObservableDiagnostics.InvalidAttribute, attribute, attribute.Name.ToString()));
                    continue;
                }

                if (IsGeneratorOwnedObservablePropertyAttribute(type.GetFullyQualifiedName()))
                    continue;

                if (!SupportsTarget(type, target, out bool multiple))
                {
                    if (list.Target is not null)
                        diagnostics.Add(DiagnosticInfo.Create(ObservableDiagnostics.InvalidAttribute, attribute, type.Name));
                    continue;
                }

                if ((!multiple && !seen.Add(type)) ||
                    !TryRenderAttribute(attribute, type, semanticModel, token, out string rendered))
                {
                    diagnostics.Add(DiagnosticInfo.Create(ObservableDiagnostics.InvalidAttribute, attribute, type.Name));
                    continue;
                }
                forwarded.Add(rendered);
            }
        }

        return forwarded.ToImmutable();
    }

    private static bool SupportsTarget(INamedTypeSymbol type, AttributeTargets target, out bool multiple)
    {
        multiple = false;
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            foreach (AttributeData usage in current.GetAttributes())
            {
                if (usage.AttributeClass?.ToDisplayString() != "System.AttributeUsageAttribute")
                    continue;
                multiple = usage.NamedArguments.Any(static pair =>
                    pair.Key == "AllowMultiple" && pair.Value.Value is true);
                return usage.ConstructorArguments.Length == 1
                    && usage.ConstructorArguments[0].Value is int mask
                    && (mask & (int)target) != 0;
            }
        }
        return true;
    }

    private static bool IsGeneratorOwnedObservablePropertyAttribute(string fullyQualifiedMetadataName) =>
        fullyQualifiedMetadataName == "global::" + AttributeName
        || fullyQualifiedMetadataName == "global::" + NotifyPropertyChangedForAttributeName
        || fullyQualifiedMetadataName == "global::" + NotifyCanExecuteChangedForAttributeName
        || fullyQualifiedMetadataName == "global::" + NotifyDataErrorInfoAttributeName
        || fullyQualifiedMetadataName == "global::" + FromNavigationParameterAttributeName
        || fullyQualifiedMetadataName == "global::" + FromDialogParameterAttributeName
        || fullyQualifiedMetadataName == "global::Prism.SourceGenerators.NavigateOnChangedAttribute";

    private static bool TryRenderAttribute(
        AttributeSyntax attribute,
        INamedTypeSymbol attributeType,
        SemanticModel semanticModel,
        System.Threading.CancellationToken token,
        out string rendered)
    {
        rendered = string.Empty;
        var declaration = SyntaxFactory.Attribute(SyntaxFactory.ParseName(attributeType.GetFullyQualifiedName()));
        if (attribute.ArgumentList is { } list)
        {
            foreach (AttributeArgumentSyntax argument in list.Arguments)
            {
                // Bind at the original site. Replaying file-local names can silently select a
                // different constant from a base class when the generated file is compiled.
                if (semanticModel.GetOperation(argument.Expression, token) is not { } operation
                    || !TypedConstantInfo.TryCreate(operation, semanticModel, argument.Expression, token, out var constant))
                    return false;

                declaration = declaration.AddArgumentListArguments(
                    argument.WithExpression(constant.GetSyntax()).WithoutTrivia());
            }
        }
        rendered = SyntaxFactory.AttributeList().AddAttributes(declaration).NormalizeWhitespace().ToFullString();
        return true;
    }

    private static INamedTypeSymbol? ResolveAttributeType(
        AttributeSyntax attribute,
        SemanticModel semanticModel,
        System.Threading.CancellationToken token)
    {
        SymbolInfo info = semanticModel.GetSymbolInfo(attribute, token);
        return info.Symbol switch
        {
            IMethodSymbol ctor => ctor.ContainingType,
            INamedTypeSymbol type => type,
            _ => info.CandidateSymbols.OfType<IMethodSymbol>().Select(static m => m.ContainingType).FirstOrDefault(),
        };
    }

    internal static Accessibility ReadPropertyAccessFromObservablePropertyAttribute(AttributeData attr)
    {
        foreach (System.Collections.Generic.KeyValuePair<string, TypedConstant> named in attr.NamedArguments)
        {
            if (named.Key == "PropertyAccess" && named.Value.Kind is TypedConstantKind.Enum or TypedConstantKind.Primitive
                && named.Value.Value is int namedOrdinal)
                return MapPropertyAccessOrdinalToAccessibility(namedOrdinal);
        }

        return attr.ConstructorArguments.Length >= 1
            && attr.ConstructorArguments[0].Kind is TypedConstantKind.Enum or TypedConstantKind.Primitive
            && attr.ConstructorArguments[0].Value is int ordinal
            ? MapPropertyAccessOrdinalToAccessibility(ordinal) : Accessibility.Public;
    }

    private static Accessibility MapPropertyAccessOrdinalToAccessibility(int value) =>
        value switch
        {
            0 => Accessibility.Public,
            1 => Accessibility.Internal,
            2 => Accessibility.Protected,
            3 => Accessibility.Private,
            4 => Accessibility.ProtectedOrInternal,
            5 => Accessibility.ProtectedAndInternal,
            _ => Accessibility.Public,
        };

    private static string GetAccessModifierString(Accessibility accessibility)
    {
        return accessibility switch
        {
            Accessibility.Private => "private",
            Accessibility.ProtectedAndInternal => "private protected",
            Accessibility.Protected => "protected",
            Accessibility.Internal => "internal",
            Accessibility.ProtectedOrInternal => "protected internal",
            Accessibility.Public => "public",
            _ => "public"
        };
    }

    // Return false when a companion generator already reports a blocking class diagnostic.
    private static bool ValidateHelpers(
        ISymbol member, ITypeSymbol valueType, Compilation compilation, ImmutableArray<DiagnosticInfo>.Builder diagnostics,
        System.Threading.CancellationToken token)
    {
        var type = member.ContainingType;
        string? problem = null;
        if (PropertyChangingAnalysis.WillGenerateChanged(type))
        {
            for (var current = type; current is not null && !current.DeclaringSyntaxReferences.IsEmpty; current = current.BaseType)
            {
                bool bindable = PropertyChangingAnalysis.EmitsBindableBase(current);
                if (!bindable && !PropertyChangingAnalysis.WillGenerateValidator(current))
                    continue;
                PropertyChangingAnalysis.Resolve(current, false, compilation, token, out problem);
                if (problem is null && bindable)
                    PropertyChangingAnalysis.Resolve(current, true, compilation, token, out problem);
                if (problem is not null)
                    return false;
            }
            if (PropertyChangingAnalysis.BlocksGeneratedHelper(type, "SetProperty", compilation, token, valueType))
                problem = "bool SetProperty<T>(ref T, T, Action, [string])";
            else if (member.HasAttributeWithFullyQualifiedMetadataName(NotifyPropertyChangedForAttributeName)
                && PropertyChangingAnalysis.BlocksGeneratedHelper(type, "RaisePropertyChanged", compilation, token))
                problem = "RaisePropertyChanged(string)";
        }
        else
        {
            if (!PropertyChangingAnalysis.HasHelper(type, "SetProperty", compilation, token, valueType))
                problem = "bool SetProperty<T>(ref T, T, Action, [string])";
            else if (member.HasAttributeWithFullyQualifiedMetadataName(NotifyPropertyChangedForAttributeName)
                && !PropertyChangingAnalysis.HasHelper(type, "RaisePropertyChanged", compilation, token))
                problem = "RaisePropertyChanged(string)";
        }

        if (problem is null)
            PropertyChangingAnalysis.Resolve(type, true, compilation, token, out problem);

        if (problem is not null)
            diagnostics.Add(DiagnosticInfo.Create(ObservableDiagnostics.IncompatibleHelper, member, type.Name, problem));
        return true;
    }

    private static bool ShouldValidate(
        ISymbol member,
        Accessibility getterAccessibility,
        Compilation compilation,
        ImmutableArray<DiagnosticInfo>.Builder diagnostics,
        System.Threading.CancellationToken token)
    {
        INamedTypeSymbol type = member.ContainingType;
        // The class-level switch is local to the declaring type (AttributeUsage.Inherited = false).
        if (!member.HasAttributeWithFullyQualifiedMetadataName(NotifyDataErrorInfoAttributeName)
            && !type.HasAttributeWithFullyQualifiedMetadataName(NotifyDataErrorInfoAttributeName))
            return false;

        if (getterAccessibility != Accessibility.Public)
        {
            diagnostics.Add(DiagnosticInfo.Create(ObservableDiagnostics.NonPublicValidation, member, member.Name));
            return false;
        }

        if (diagnostics.Any(static d => d.Descriptor.DefaultSeverity == DiagnosticSeverity.Error))
            return false;
        for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
        {
            if (PropertyChangingAnalysis.WillGenerateValidator(current))
            {
                if (!PropertyChangingAnalysis.BlocksGeneratedHelper(type, "ValidateProperty", compilation, token))
                    return true;
                diagnostics.Add(DiagnosticInfo.Create(ObservableDiagnostics.IncompatibleHelper, member,
                    type.Name, "ValidateProperty(object, string)"));
                return false;
            }
            if (current.HasFullyQualifiedMetadataName("Prism.SourceGenerators.BindableValidator")
                || BindableValidatorMetadataExtractor.TypeHasBindableValidatorAttribute(current, compilation))
            {
                if (PropertyChangingAnalysis.HasHelper(type, "ValidateProperty", compilation, token))
                    return true;

                diagnostics.Add(DiagnosticInfo.Create(ObservableDiagnostics.IncompatibleHelper, member,
                    type.Name, "ValidateProperty(object, string)"));
                return false;
            }
        }

        diagnostics.Add(DiagnosticInfo.Create(DiagnosticDescriptors.NotifyDataErrorInfoOnNonValidator, member, type.Name));
        return false;
    }
}

internal static class ObservableDiagnostics
{
    private const string Category = "Prism.SourceGenerators";

    internal static readonly DiagnosticDescriptor UnsupportedProperty = new(
        "PSG5002", "Unsupported observable property declaration",
        "Cannot implement [ObservableProperty]: {0}", Category, DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor NonPublicValidation = new(
        "PSG5003", "Validation requires a public getter",
        "DataAnnotations cannot validate '{0}' without a public getter, so its setter will skip validation",
        Category, DiagnosticSeverity.Warning, true);

    internal static readonly DiagnosticDescriptor IncompatibleHelper = new(
        "PSG5004", "Incompatible notification or validation member",
        "Type '{0}' needs an accessible, compatible {1} to generate this member",
        Category, DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor InvalidName = new(
        "PSG5005", "Invalid or conflicting observable property name",
        "Field '{0}' must produce a valid, unique property name instead of '{1}'", Category, DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor InvalidTarget = new(
        "PSG5006", "Invalid dependent property",
        "Cannot notify '{0}' because it is not a valid accessible property on '{1}'", Category, DiagnosticSeverity.Warning, true);

    internal static readonly DiagnosticDescriptor InvalidAttribute = new(
        "PSG5007", "Attribute cannot be forwarded",
        "Cannot forward '{0}' to the generated member; check AttributeUsage, duplicates and constant arguments",
        Category, DiagnosticSeverity.Warning, true);
}
