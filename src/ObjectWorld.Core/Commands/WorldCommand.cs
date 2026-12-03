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

public sealed record SetBehaviorEnabledCommand(ObjectId Target, string Slot, bool Enabled) : WorldCommand;

public sealed record CommandResult(bool Succeeded, string? Error = null, ObjectId? ObjectId = null)
{
    public static CommandResult Success(ObjectId? objectId = null) => new(true, null, objectId);
    public static CommandResult Failure(string error) => new(false, error);

    public void ThrowIfFailed()
    {
        if (!Succeeded)
            throw new WorldCommandException(Error ?? "Command failed.");
    }
}
