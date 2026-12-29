using Microsoft.CodeAnalysis;

namespace Prism.SourceGenerators;

/// <summary>Resolves Prism 8 vs Prism 9+ dialog API namespaces for source generation.</summary>
internal static class PrismDialogsModel
{
    internal const string Prism9DialogsNamespace = "Prism.Dialogs";

    internal const string Prism8DialogsNamespace = "Prism.Services.Dialogs";

    internal static string? ResolveDialogsNamespace(Compilation compilation)
    {
        if (compilation.GetTypeByMetadataName($"{Prism9DialogsNamespace}.IDialogAware") is not null)
        {
            return Prism9DialogsNamespace;
        }

        if (compilation.GetTypeByMetadataName($"{Prism8DialogsNamespace}.IDialogAware") is not null)
        {
            return Prism8DialogsNamespace;
        }

        return null;
    }

    internal static bool UsesDialogCloseListener(Compilation compilation, string dialogsNamespace) =>
        compilation.GetTypeByMetadataName($"{dialogsNamespace}.DialogCloseListener") is not null;

    internal static bool DialogAwareHasTitle(Compilation compilation, string dialogsNamespace)
    {
        INamedTypeSymbol? dialogAware = compilation.GetTypeByMetadataName($"{dialogsNamespace}.IDialogAware");
        if (dialogAware is null)
        {
            return false;
        }

        foreach (ISymbol member in dialogAware.GetMembers("Title"))
        {
            if (member is IPropertySymbol)
            {
                return true;
            }
        }

        return false;
    }

    internal static readonly DiagnosticDescriptor MissingApi = new(
        "PSG7106", "Missing Prism dialog API",
        "Reference a Prism package providing '{0}' to generate dialogs",
        "Prism.SourceGenerators", DiagnosticSeverity.Error, true);
}
