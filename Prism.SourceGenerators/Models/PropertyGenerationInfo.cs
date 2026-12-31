using System;
using Prism.SourceGenerators.Helpers;

namespace Prism.SourceGenerators.Models;

/// <summary>
/// Property emission data. BackingField is a complete storage expression. A non-null
/// GeneratedField declares explicit storage for a C# 13 partial implementation.
/// </summary>
internal sealed record PropertyGenerationInfo(
    HierarchyInfo Hierarchy,
    string BackingField,
    string? GeneratedField,
    string PropertyName,
    string FieldType,
    string Modifiers,
    string Getter,
    string Setter,
    EquatableArray<string> NotifyPropertyChangedFor,
    EquatableArray<string> NotifyCanExecuteChangedFor,
    EquatableArray<string> ForwardedAttributes,
    bool NotifyDataErrorInfo,
    bool IsDynamic) : IEquatable<PropertyGenerationInfo>;
