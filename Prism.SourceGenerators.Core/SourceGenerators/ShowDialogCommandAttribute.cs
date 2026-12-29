using System;

namespace Prism.SourceGenerators;

/// <summary>
/// Generates a <c>DelegateCommand</c> that calls <c>IDialogService.ShowDialog</c> for the given dialog name.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class ShowDialogCommandAttribute : Attribute
{
    /// <summary>Required dialog name registered with <c>RegisterDialog</c>.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Optional generated command property name. By default, a trailing <c>Async</c> is removed before appending <c>Command</c>.
    /// </summary>
    public string? CommandName { get; set; }

    /// <summary>
    /// Optional <c>IDialogService</c> field or property name on the containing type.
    /// </summary>
    public string? DialogServiceMember { get; set; }
}
