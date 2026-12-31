// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// This file is ported and adapted from ComputeSharp (Sergio0694/ComputeSharp),
// more info in ThirdPartyNotices.txt in the root of the project.

using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Diagnostics.CodeAnalysis;

using Microsoft.CodeAnalysis;

namespace Prism.SourceGenerators.Extensions;

/// <summary>
/// Extension methods for the <see cref="AttributeData"/> type.
/// </summary>
internal static class AttributeDataExtensions
{
    // Only for non-repeatable class attributes. Roslyn reports CS0579 on the
    // other declarations. They must not submit the same source hint twice.
    public static bool OwnsDeclaration(GeneratorAttributeSyntaxContext context, System.Threading.CancellationToken token)
    {
        var attributeType = context.Attributes[0].AttributeClass;
        foreach (var attribute in context.TargetSymbol.GetAttributes())
        {
            token.ThrowIfCancellationRequested();
            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, attributeType)
                && attribute.ApplicationSyntaxReference is { } reference)
                return reference.SyntaxTree == context.TargetNode.SyntaxTree && context.TargetNode.Span.Contains(reference.Span);
        }
        return false;
    }

    // Older compilers may bind an expanded params argument to an error or a
    // primitive instead of an array while nameof refers to a generated member.
    public static ImmutableArray<string> GetStringArguments(this AttributeData attribute, System.Threading.CancellationToken token)
    {
        var names = ImmutableArray.CreateBuilder<string>();
        var syntax = (attribute.ApplicationSyntaxReference?.GetSyntax(token) as AttributeSyntax)?.ArgumentList;
        var args = attribute.ConstructorArguments;
        for (int i = 0; i < args.Length; i++)
        {
            var argument = args[i];
            if (argument.Kind == TypedConstantKind.Array)
            {
                if (argument.IsNull) continue;
                for (int j = 0; j < argument.Values.Length; j++)
                    Add(argument.Values[j], i + j);
            }
            else
            {
                Add(argument, i);
            }
        }

        // A failed params conversion may drop the trailing arguments altogether.
        if (syntax != null && (args.IsEmpty || args[args.Length - 1].Kind != TypedConstantKind.Array))
        {
            for (int i = args.Length; i < syntax.Arguments.Count; i++)
                Add(default, i);
        }

        return names.ToImmutable();

        void Add(TypedConstant constant, int position)
        {
            token.ThrowIfCancellationRequested();
            if (constant.Kind == TypedConstantKind.Primitive && constant.Value is string text)
            {
                names.Add(text);
                return;
            }

            if (syntax == null || position >= syntax.Arguments.Count) return;
            var arg = syntax.Arguments[position];
            if (arg.NameEquals != null) return;
            if (arg.Expression is InvocationExpressionSyntax
                {
                    Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" },
                    ArgumentList.Arguments.Count: 1
                } call)
            {
                var expression = call.ArgumentList.Arguments[0].Expression;
                if (expression is SimpleNameSyntax name) names.Add(name.Identifier.ValueText);
                else if (expression is MemberAccessExpressionSyntax member) names.Add(member.Name.Identifier.ValueText);
            }
            else if (arg.Expression is LiteralExpressionSyntax { Token.Value: string literal })
            {
                names.Add(literal);
            }
        }
    }

    /// <summary>
    /// Checks whether a given <see cref="AttributeData"/> instance contains a specified named argument.
    /// </summary>
    /// <typeparam name="T">The type of argument to check.</typeparam>
    /// <param name="attributeData">The target <see cref="AttributeData"/> instance to check.</param>
    /// <param name="name">The name of the argument to check.</param>
    /// <param name="value">The expected value for the target named argument.</param>
    /// <returns>Whether or not <paramref name="attributeData"/> contains an argument named <paramref name="name"/> with the expected value.</returns>
    public static bool HasNamedArgument<T>(this AttributeData attributeData, string name, T? value)
    {
        foreach (KeyValuePair<string, TypedConstant> properties in attributeData.NamedArguments)
        {
            if (properties.Key == name)
            {
                return
                    properties.Value.Value is T argumentValue &&
                    EqualityComparer<T?>.Default.Equals(argumentValue, value);
            }
        }

        return false;
    }

    /// <summary>
    /// Tries to get the location of the input <see cref="AttributeData"/> instance.
    /// </summary>
    /// <param name="attributeData">The input <see cref="AttributeData"/> instance to get the location for.</param>
    /// <returns>The resulting location for <paramref name="attributeData"/>, if a syntax reference is available.</returns>
    public static Location? GetLocation(this AttributeData attributeData)
    {
        if (attributeData.ApplicationSyntaxReference is { } syntaxReference)
        {
            return syntaxReference.SyntaxTree.GetLocation(syntaxReference.Span);
        }

        return null;
    }

    /// <summary>
    /// Tries to get a constructor argument at a given index from the input <see cref="AttributeData"/> instance.
    /// </summary>
    /// <typeparam name="T">The type of constructor argument to retrieve.</typeparam>
    /// <param name="attributeData">The target <see cref="AttributeData"/> instance to get the argument from.</param>
    /// <param name="index">The index of the argument to try to retrieve.</param>
    /// <param name="result">The resulting argument, if it was found.</param>
    /// <returns>Whether or not an argument of type <typeparamref name="T"/> at position <paramref name="index"/> was found.</returns>
    public static bool TryGetConstructorArgument<T>(this AttributeData attributeData, int index, [NotNullWhen(true)] out T? result)
    {
        if (attributeData.ConstructorArguments.Length > index &&
            attributeData.ConstructorArguments[index].Kind != TypedConstantKind.Array &&
            attributeData.ConstructorArguments[index].Value is T argument)
        {
            result = argument;

            return true;
        }

        result = default;

        return false;
    }

    /// <summary>
    /// Gets a given named argument value from an <see cref="AttributeData"/> instance, or a fallback value.
    /// </summary>
    /// <typeparam name="T">The type of argument to check.</typeparam>
    /// <param name="attributeData">The target <see cref="AttributeData"/> instance to check.</param>
    /// <param name="name">The name of the argument to check.</param>
    /// <param name="fallback">The fallback value to use if the named argument is not present.</param>
    /// <returns>The argument named <paramref name="name"/>, or a fallback value.</returns>
    public static T? GetNamedArgument<T>(this AttributeData attributeData, string name, T? fallback = default)
    {
        if (attributeData.TryGetNamedArgument(name, out T? value))
        {
            return value;
        }

        return fallback;
    }

    /// <summary>
    /// Tries to get a given named argument value from an <see cref="AttributeData"/> instance, if present.
    /// </summary>
    /// <typeparam name="T">The type of argument to check.</typeparam>
    /// <param name="attributeData">The target <see cref="AttributeData"/> instance to check.</param>
    /// <param name="name">The name of the argument to check.</param>
    /// <param name="value">The resulting argument value, if present.</param>
    /// <returns>Whether or not <paramref name="attributeData"/> contains an argument named <paramref name="name"/> with a valid value.</returns>
    public static bool TryGetNamedArgument<T>(this AttributeData attributeData, string name, out T? value)
    {
        foreach (KeyValuePair<string, TypedConstant> properties in attributeData.NamedArguments)
        {
            if (properties.Key == name)
            {
                value = (T?)properties.Value.Value;

                return true;
            }
        }

        value = default;

        return false;
    }

    /// <summary>
    /// Tries to get a non-blank string named argument from an <see cref="AttributeData"/> instance.
    /// </summary>
    /// <param name="attributeData">The target <see cref="AttributeData"/> instance to check.</param>
    /// <param name="name">The name of the argument to check.</param>
    /// <returns>The non-blank string value if present; otherwise <see langword="null"/>.</returns>
    public static string? TryGetNamedString(this AttributeData attributeData, string name)
    {
        foreach (KeyValuePair<string, TypedConstant> pair in attributeData.NamedArguments)
        {
            if (pair.Key == name && pair.Value.Value is string value && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>
    /// Enumerates all items in a flattened sequence of constructor arguments for a given <see cref="AttributeData"/> instance.
    /// </summary>
    /// <typeparam name="T">The type of constructor arguments to retrieve.</typeparam>
    /// <param name="attributeData">The target <see cref="AttributeData"/> instance to get the arguments from.</param>
    /// <returns>A sequence of all constructor arguments of the specified type from <paramref name="attributeData"/>.</returns>
    public static IEnumerable<T?> GetConstructorArguments<T>(this AttributeData attributeData)
        where T : class
    {
        static IEnumerable<T?> Enumerate(IEnumerable<TypedConstant> constants)
        {
            foreach (TypedConstant constant in constants)
            {
                if (constant.IsNull)
                {
                    yield return null;
                    continue;
                }

                if (constant.Kind == TypedConstantKind.Primitive &&
                    constant.Value is T value)
                {
                    yield return value;
                }
                else if (constant.Kind == TypedConstantKind.Array)
                {
                    foreach (T? item in Enumerate(constant.Values))
                    {
                        yield return item;
                    }
                }
            }
        }

        return Enumerate(attributeData.ConstructorArguments);
    }
}
