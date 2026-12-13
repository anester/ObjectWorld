using System.Collections.Immutable;

namespace ObjectWorld.Core.Runtime;

public enum WorldChangeKind
{
    Created,
    Deleted,
    PropertiesChanged,
    Renamed,
    Reparented,
    ChildrenChanged,
    ReferencesChanged,
    BehaviorsChanged,

    /// <summary>An App's app document was replaced (Spec 12).</summary>
    AppDocumentChanged,

    /// <summary>The world's shared code files changed (Spec 13).</summary>
    CodeChanged,

    /// <summary>A binding was set or removed (Spec 17); the keys are the targets.</summary>
    BindingsChanged,
}

/// <summary>Published after a command has been applied, in application order.</summary>
/// <param name="ChangedKeys">Property, reference or slot names affected; empty when not applicable.</param>
public sealed record WorldChange(
    WorldChangeKind Kind,
    ObjectId ObjectId,
    ImmutableArray<string> ChangedKeys,
    long ObjectRevision,
    long WorldRevision);
