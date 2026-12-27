using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Commands;

/// <summary>
/// All world mutation goes through commands. Each command is validated and applied atomically:
/// it either fully succeeds or leaves the graph unchanged.
/// </summary>
public abstract record WorldCommand;

/// <param name="ParentId">Defaults to the desktop for visual types and the world root otherwise.</param>
/// <param name="Id">Explicit identity; a new GUID is generated when omitted.</param>
public sealed record CreateObjectCommand(
    string TypeKey,
    string? Name = null,
    ObjectId? ParentId = null,
    ObjectId? Id = null,
    IReadOnlyDictionary<string, WorldValue>? InitialProperties = null) : WorldCommand;

public sealed record SetPropertyCommand(ObjectId Target, string Key, WorldValue Value) : WorldCommand;

/// <summary>Sets several properties atomically, e.g. x and y together during a drag.</summary>
public sealed record SetPropertiesCommand(ObjectId Target, IReadOnlyDictionary<string, WorldValue> Values) : WorldCommand;

public sealed record RenameCommand(ObjectId Target, string? NewName) : WorldCommand;

/// <param name="Index">Position among the new parent's children (z-order); appended when omitted.</param>
public sealed record ReparentCommand(ObjectId Target, ObjectId NewParentId, int? Index = null) : WorldCommand;

/// <param name="Subtree">When false, deleting a container with children is rejected.</param>
public sealed record DeleteCommand(ObjectId Target, bool Subtree = false) : WorldCommand;

/// <summary>Sets or (with a null value) clears a named reference slot.</summary>
public sealed record SetReferenceCommand(ObjectId Target, string Name, ObjectId? Value) : WorldCommand;

public sealed record BindBehaviorCommand(ObjectId Target, string Slot, string Source, bool Enabled = true) : WorldCommand;

public sealed record UnbindBehaviorCommand(ObjectId Target, string Slot) : WorldCommand;

/// <summary>
/// Binds a property, or a map entry written <c>property.entry</c>, to a template (Spec 17 §1).
/// A null <paramref name="Text"/> removes the binding. A binding that would make a cycle is refused.
/// </summary>
public sealed record SetBindingCommand(ObjectId Target, string Key, string? Text, bool Enabled = true) : WorldCommand;

/// <summary>
/// Sets properties to values computed from bindings. Like <see cref="SetPropertiesCommand"/>, but the
/// change never marks the world as having unsaved changes: the values follow from saved state.
/// </summary>
public sealed record SetBoundValuesCommand(ObjectId Target, IReadOnlyDictionary<string, WorldValue> Values) : WorldCommand;

/// <summary>Replaces an App's app document (Spec 12), e.g. after editing it in the app editor.</summary>
public sealed record SetAppDocumentCommand(ObjectId Target, AppDocument Document) : WorldCommand;

/// <summary>Replaces the world's shared code files (Spec 13).</summary>
public sealed record SetCodeFilesCommand(IReadOnlyList<CodeFile> Files) : WorldCommand;

public sealed record SetBehaviorEnabledCommand(ObjectId Target, string Slot, bool Enabled) : WorldCommand;

/// <summary>
/// Re-creates objects exactly as captured: same IDs, types, names, properties, references, behaviors
/// and child order. <paramref name="Objects"/> is one subtree in pre-order: the first is its root, whose
/// <see cref="Runtime.ObjectSnapshot.ParentId"/> must exist; it is inserted at <paramref name="Index"/>
/// among that parent's children (clamped). Used to undo a delete and to redo a create.
/// </summary>
public sealed record RestoreObjectsCommand(IReadOnlyList<Runtime.ObjectSnapshot> Objects, int Index) : WorldCommand;

public sealed record CommandResult(bool Succeeded, string? Error = null, ObjectId? ObjectId = null)
{
    /// <summary>The file or folder a file command created or changed (Spec 41 §2).</summary>
    public Files.FileId? FileId { get; init; }

    public static CommandResult Success(ObjectId? objectId = null) => new(true, null, objectId);
    public static CommandResult Failure(string error) => new(false, error);

    public void ThrowIfFailed()
    {
        if (!Succeeded)
            throw new WorldCommandException(Error ?? "Command failed.");
    }
}
