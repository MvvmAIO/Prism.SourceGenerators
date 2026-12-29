// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Prism.SourceGenerators.Extensions;

/// <summary>
/// Extension methods for the <see cref="SourceProductionContext"/> type.
/// </summary>
internal static class SourceProductionContextExtensions
{
    /// <summary>
    /// Adds a new source file to a target <see cref="SourceProductionContext"/> instance.
    /// </summary>
    /// <param name="context">The input <see cref="SourceProductionContext"/> instance to use.</param>
    /// <param name="name">The name of the source file to add.</param>
    /// <param name="compilationUnit">The <see cref="CompilationUnitSyntax"/> instance representing the syntax tree to add.</param>
    public static void AddSource(this SourceProductionContext context, string name, CompilationUnitSyntax compilationUnit)
    {
        // Roslyn compares hints case-insensitively. Preserve the readable suffix
        // and encode uppercase positions, nesting, arity and Unicode separately.
        var prefix = new StringBuilder();
        var suffix = new StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '.')
            {
                if (c is >= 'A' and <= 'Z')
                    prefix.Append(i.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('_');
                suffix.Append(c);
            }
            else
            {
                prefix.Append(i.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .Append('x').Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)).Append('_');
                suffix.Append('_');
            }
        }

        context.AddSource(prefix.Append('.').Append(suffix).ToString(), compilationUnit.GetText(Encoding.UTF8));
    }
}
