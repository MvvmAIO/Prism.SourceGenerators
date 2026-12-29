using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Helpers;
using Prism.SourceGenerators.Models;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Prism.SourceGenerators;

internal static class RegionNavigationSyntax
{
    public static CompilationUnitSyntax CreateNavigateCommandCompilationUnit(NavigateCommandGenerationInfo info)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        string regionLiteral = SymbolDisplay.FormatLiteral(info.RegionLiteral, quote: true);
        string targetLiteral = SymbolDisplay.FormatLiteral(info.TargetLiteral, quote: true);
        string statement = Navigate(info.RegionManagerMember, info.ExtensionType, regionLiteral, targetLiteral);
        return info.Hierarchy.GetCompilationUnit(CommandMembers(info.CommandName, statement, info.Hierarchy.SupportsCSharp8, options));
    }

    // Keep the service call inside the command. Named helper methods would
    // otherwise reserve more user-visible names and collide with other producers.
    internal static ImmutableArray<MemberDeclarationSyntax> CommandMembers(
        string name, string statement, bool supportsCSharp8, CSharpParseOptions options)
    {
        const string command = "global::Prism.Commands.DelegateCommand";
        string field = NamingHelpers.GetBackingFieldName(name);
        string create = $"new {command}(() => {{ {statement} }})";
        string expression = supportsCSharp8 ? $"{field} ??= {create}" : $"{field} ?? ({field} = {create})";
        return ImmutableArray.Create(
            ParseMemberDeclaration($"private {command}{(supportsCSharp8 ? "?" : "")} {field};", options: options)
                ?? throw new InvalidOperationException("Failed to parse command field."),
            ParseMemberDeclaration($"public {command} {name} => {expression};", options: options)
                ?? throw new InvalidOperationException("Failed to parse command property."));
    }

    public static CompilationUnitSyntax CreateNavigateOnChangedCompilationUnit(NavigateOnChangedGenerationInfo info)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        string regionLiteral = SymbolDisplay.FormatLiteral(info.RegionLiteral, quote: true);

        string statement = Navigate(info.RegionManagerMember, info.ExtensionType, regionLiteral, "__navigationTarget");
        string pattern = info.Hierarchy.SupportsCSharp8 ? "{ }" : "var";
        string guard = info.Hierarchy.SupportsCSharp8 ? "" : " && __navigationTarget != null";
        MemberDeclarationSyntax member =
            ParseMemberDeclaration(
                    $$"""
                    partial void On{{info.PropertyName}}Changed({{info.FieldType}} value)
                    {
                        if ({{info.TargetMemberExpression}} is {{pattern}} __navigationTarget{{guard}})
                        {
                            {{statement}}
                        }
                    }
                    """,
                    options: options)
            ?? throw new InvalidOperationException("Failed to parse NavigateOnChanged hook.");

        var members = ImmutableArray.Create(member);
        if (info.RegionManagerAlias is { } alias)
        {
            members = members.Add(ParseMemberDeclaration(alias, options: options)
                ?? throw new InvalidOperationException("Failed to parse region manager alias."));
        }
        return info.Hierarchy.GetCompilationUnit(members);
    }

    private static string Navigate(string receiver, string? extensionType, string region, string target) =>
        extensionType is null
            ? $"{receiver}.RequestNavigate({region}, {target});"
            : $"{extensionType}.RequestNavigate({receiver}, {region}, {target});";
}
