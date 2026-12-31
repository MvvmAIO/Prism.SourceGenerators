using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Models;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Prism.SourceGenerators;

/// <summary>
/// Roslyn syntax for <c>[ObservableProperty]</c> generated members (replaces string-built source in
/// <see cref="ObservablePropertyGenerator"/>).
/// </summary>
internal static class ObservablePropertySyntax
{
    public static CompilationUnitSyntax CreateCompilationUnit(
        PropertyGenerationInfo info)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

        ImmutableArray<MemberDeclarationSyntax>.Builder members = ImmutableArray.CreateBuilder<MemberDeclarationSyntax>();

        members.Add(ParsePartialMethod($"partial void On{info.PropertyName}Changing({info.FieldType} value);", options));
        members.Add(ParsePartialMethod($"partial void On{info.PropertyName}Changing({info.FieldType} oldValue, {info.FieldType} newValue);", options));
        members.Add(ParsePartialMethod($"partial void On{info.PropertyName}Changed({info.FieldType} value);", options));
        members.Add(ParsePartialMethod($"partial void On{info.PropertyName}Changed({info.FieldType} oldValue, {info.FieldType} newValue);", options));

        string backingField = info.BackingField;
        string propertyName = ObservablePropertyGenerator.Escape(info.PropertyName);

        StringBuilder propertySource = new();
        foreach (string forwarded in info.ForwardedAttributes.AsImmutableArray())
            propertySource.AppendLine(forwarded);

        if (info.GeneratedField is not null)
        {
            propertySource.AppendLine($"private {info.FieldType} {info.GeneratedField};");
            members.Add(ParseMemberDeclaration(propertySource.ToString(), options: options)
                ?? throw new System.InvalidOperationException("Failed to parse generated backing field."));
            propertySource.Clear();
        }

        propertySource.AppendLine($"{info.Modifiers} {info.FieldType} {propertyName}");
        propertySource.AppendLine("{");
        propertySource.AppendLine($"    {info.Getter} => {backingField};");
        propertySource.AppendLine($"    {info.Setter}");
        propertySource.AppendLine("    {");
        // Dynamic is object at the CLR boundary. Bind callbacks and the ref argument
        // statically, while keeping the public signature and actual storage intact.
        string bindingType = info.FieldType;
        string incoming = "value";
        if (info.IsDynamic)
        {
            bindingType = info.FieldType.EndsWith("?", System.StringComparison.Ordinal) ? "object?" : "object";
            propertySource.AppendLine($"        ref {bindingType} __storage = ref {backingField};");
            propertySource.AppendLine($"        {bindingType} __incoming = value;");
            backingField = "__storage";
            incoming = "__incoming";
        }
        propertySource.AppendLine($"        if (!global::System.Collections.Generic.EqualityComparer<{bindingType}>.Default.Equals({backingField}, {incoming}))");
        propertySource.AppendLine("        {");
        propertySource.AppendLine($"            {bindingType} oldValue = {backingField};");
        propertySource.AppendLine("            if (global::Prism.SourceGenerators.__Internals.FeatureSwitches.EnableINotifyPropertyChangingSupport)");
        propertySource.AppendLine("            {");
        propertySource.AppendLine($"                this.RaisePropertyChanging(nameof({propertyName}));");
        propertySource.AppendLine("            }");
        propertySource.AppendLine();
        propertySource.AppendLine($"            On{info.PropertyName}Changing({incoming});");
        propertySource.AppendLine($"            On{info.PropertyName}Changing(oldValue, {incoming});");
        propertySource.AppendLine($"            if (!this.SetProperty(ref {backingField}, {incoming}, () =>");
        propertySource.AppendLine("            {");
        propertySource.AppendLine($"                On{info.PropertyName}Changed({incoming});");
        propertySource.AppendLine($"                On{info.PropertyName}Changed(oldValue, {incoming});");
        propertySource.AppendLine("            }))");
        propertySource.AppendLine("            {");
        propertySource.AppendLine("                return;");
        propertySource.AppendLine("            }");

        foreach (string notifyProp in info.NotifyPropertyChangedFor.AsImmutableArray())
        {
            propertySource.AppendLine($"            this.RaisePropertyChanged(nameof({notifyProp}));");
        }

        if (info.NotifyDataErrorInfo)
        {
            // Changed callbacks and synchronous event subscribers may have written a newer value.
            // Bind the same object overload that was checked in the input compilation.
            string validationType = info.Hierarchy.SupportsCSharp8 ? "object?" : "object";
            propertySource.AppendLine($"            this.ValidateProperty(({validationType})this.{propertyName}, nameof({propertyName}));");
        }

        foreach (string commandName in info.NotifyCanExecuteChangedFor.AsImmutableArray())
        {
            propertySource.AppendLine($"            {commandName}.RaiseCanExecuteChanged();");
        }

        propertySource.AppendLine("        }");
        propertySource.AppendLine("    }");
        propertySource.AppendLine("}");

        members.Add(
            ParseMemberDeclaration(propertySource.ToString(), options: options)
            ?? throw new System.InvalidOperationException("Failed to parse generated observable property."));

        return info.Hierarchy.GetCompilationUnit(members.ToImmutable());
    }

    private static MemberDeclarationSyntax ParsePartialMethod(string text, CSharpParseOptions options)
    {
        MemberDeclarationSyntax? member = ParseMemberDeclaration(text, options: options);
        return member ?? throw new System.InvalidOperationException($"Failed to parse: {text}");
    }
}
