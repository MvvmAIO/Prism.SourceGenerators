using System;

namespace Prism.SourceGenerators;

/// <summary>
/// Generates a <c>DelegateCommand</c> that calls <c>IRegionManager.RequestNavigate</c> for the given region and target.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class NavigateCommandAttribute : Attribute
{
    /// <summary>Required region name passed to <c>RequestNavigate</c>.</summary>
    public string Region { get; init; } = string.Empty;

    /// <summary>Required navigation target (view name) passed to <c>RequestNavigate</c>.</summary>
    public string Target { get; init; } = string.Empty;

    /// <summary>
    /// Optional generated command property name. By default, a trailing <c>Async</c> is removed before appending <c>Command</c>.
    /// </summary>
    public string? CommandName { get; set; }

    /// <summary>
    /// Optional <c>IRegionManager</c> field or property name on the containing type.
    /// When omitted, the generator looks for a member typed as <c>IRegionManager</c>.
    /// </summary>
    public string? RegionManagerMember { get; set; }
}
