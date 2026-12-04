using System.Collections.Immutable;

namespace ObjectWorld.Core.Schema;

/// <summary>
/// A named reference a type expects, e.g. a query's <c>connection</c>. References stay free-form at
/// runtime (scripts may set any name); declared slots let the inspector offer a picker of suitable targets.
/// </summary>
public sealed record ReferenceSlotDefinition(string Name)
{
    /// <summary>Help text shown in the inspector.</summary>
    public string? Description { get; init; }

    /// <summary>Type keys a target may have. Empty accepts any type (subject to <see cref="TargetCapability"/>).</summary>
    public ImmutableArray<string> TargetTypes { get; init; } = [];

    /// <summary>A capability the target's type must declare (see <see cref="ObjectTypeDefinition.Capabilities"/>), or null.</summary>
    public string? TargetCapability { get; init; }

    public bool Accepts(ObjectTypeDefinition target) =>
        !target.IsPlaceholder
        && (TargetTypes.IsDefaultOrEmpty || TargetTypes.Contains(target.Key))
        && (TargetCapability is null || target.Capabilities.Contains(TargetCapability));
}
