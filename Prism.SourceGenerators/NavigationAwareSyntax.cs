using System;
using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Models;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Prism.SourceGenerators;

internal static class NavigationAwareSyntax
{
    public static CompilationUnitSyntax CreateCompilationUnit(NavigationAwareGenerationInfo info)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        string ns = info.RegionsNamespace;
        string navigationContext = $"global::{ns}.NavigationContext";
        string navigationAware = $"global::{ns}.{info.InterfaceName}";

        // Build the OnNavigatedTo body with parameter binding injection
        string onNavigatedToBody = BuildOnNavigatedToBody(info.ParameterBindings.AsImmutableArray());
        string onNavigatedTo = "public void OnNavigatedTo(" + navigationContext + " navigationContext)\n{\n" + onNavigatedToBody + "\n}";

        MemberDeclarationSyntax[] members =
        [
            ParseMemberDeclaration(onNavigatedTo, options: options)
                ?? throw new InvalidOperationException("Failed to parse OnNavigatedTo."),
            ParseMemberDeclaration(
                    $$"""
                    public bool IsNavigationTarget({{navigationContext}} navigationContext)
                    {
                        return IsNavigationTargetCore(navigationContext);
                    }
                    """,
                    options: options)
                ?? throw new InvalidOperationException("Failed to parse IsNavigationTarget."),
            ParseMemberDeclaration(
                    $$"""
                    public void OnNavigatedFrom({{navigationContext}} navigationContext)
                    {
                        OnNavigatedFromCore(navigationContext);
                    }
                    """,
                    options: options)
                ?? throw new InvalidOperationException("Failed to parse OnNavigatedFrom."),
            ParseMemberDeclaration(
                    $"partial void OnNavigatedToCore({navigationContext} navigationContext);",
                    options: options)
                ?? throw new InvalidOperationException("Failed to parse OnNavigatedToCore."),
            ParseMemberDeclaration(
                    $"partial void OnNavigatedFromCore({navigationContext} navigationContext);",
                    options: options)
                ?? throw new InvalidOperationException("Failed to parse OnNavigatedFromCore."),
        ];

        var declarations = ImmutableArray.Create(members);
        if (CreateDecision(info.Decision, $"IsNavigationTargetCore({navigationContext} navigationContext)", options) is { } decision)
        {
            declarations = declarations.Add(decision);
        }

        BaseListSyntax baseList = BaseList(
            SingletonSeparatedList<BaseTypeSyntax>(
                SimpleBaseType(ParseTypeName(navigationAware))));

        return info.Hierarchy.GetCompilationUnit(declarations, baseList);
    }

    internal static MemberDeclarationSyntax? CreateDecision(DecisionHook hook, string signature, CSharpParseOptions options)
    {
        string? source = hook switch
        {
            DecisionHook.Declare => $"private partial bool {signature};",
            DecisionHook.Implement => $"private partial bool {signature} => true;",
            DecisionHook.Default => $"private bool {signature} => true;",
            _ => null
        };
        return source is null ? null : ParseMemberDeclaration(source, options: options)
            ?? throw new InvalidOperationException("Failed to parse decision hook.");
    }

    /// <summary>
    /// Builds the body of <c>OnNavigatedTo</c> with parameter binding reads
    /// followed by the <c>OnNavigatedToCore</c> call.
    /// </summary>
    private static string BuildOnNavigatedToBody(ImmutableArray<ParameterBindingInfo> bindings)
    {
        var sb = new StringBuilder();
        sb.Append(ParameterBinding.BuildBindingStatements(bindings, "navigationContext.Parameters"));
        sb.Append("    OnNavigatedToCore(navigationContext);");
        return sb.ToString();
    }
}
