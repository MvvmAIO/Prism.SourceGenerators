using System;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Prism.SourceGenerators.Models;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Prism.SourceGenerators;

internal static class DialogServiceCommandSyntax
{
    public static CompilationUnitSyntax CreateCompilationUnit(ShowDialogCommandGenerationInfo info)
    {
        CSharpParseOptions options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        string dialogLiteral = SymbolDisplay.FormatLiteral(info.DialogNameLiteral, quote: true);
        string callback = $"result => On{info.MethodName}DialogClosed(result)";
        string dialogResult = $"global::{info.DialogsNamespace}.IDialogResult";
        string showDialogStatement = info.UsesExtensionShowDialog
            ? $"global::{info.DialogsNamespace}.IDialogServiceExtensions.ShowDialog({info.DialogServiceMember}, {dialogLiteral}, null, {callback});"
            : $"{info.DialogServiceMember}.ShowDialog({dialogLiteral}, null, {callback});";

        var members = RegionNavigationSyntax.CommandMembers(
            info.CommandName, showDialogStatement, info.Hierarchy.SupportsCSharp8, options);
        var hook = ParseMemberDeclaration($"partial void On{info.MethodName}DialogClosed({dialogResult} result);", options: options)
            ?? throw new InvalidOperationException("Failed to parse dialog closed hook.");
        return info.Hierarchy.GetCompilationUnit(members.Add(hook));
    }
}
