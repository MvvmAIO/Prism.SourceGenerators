using System;

namespace Prism.SourceGenerators.Models;

/// <summary>Only declarations missing from a particular notification channel are generated.</summary>
[Flags]
internal enum NotificationMembers
{
    None = 0,
    Event = 1,
    Raise = 2,
    On = 4,
    Set = 8,
    SetWithCallback = 16,
    Sealed = 32,
}

internal sealed record BindableBaseGenerationInfo(
    HierarchyInfo Hierarchy,
    NotificationMembers Changed,
    NotificationMembers Changing);
