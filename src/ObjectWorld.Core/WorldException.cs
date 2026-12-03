namespace ObjectWorld.Core;

public class WorldException(string message) : Exception(message);

/// <summary>A command was validated and rejected; the world graph is unchanged.</summary>
public sealed class WorldCommandException(string message) : WorldException(message);

public sealed class ObjectNotFoundException(string message) : WorldException(message);

public sealed class AmbiguousNameException(string name, IReadOnlyList<ObjectId> matches)
    : WorldException($"Name '{name}' is ambiguous: {matches.Count} objects share it ({string.Join(", ", matches)}).")
{
    public string Name { get; } = name;
    public IReadOnlyList<ObjectId> Matches { get; } = matches;
}

/// <summary>Thrown when a handle or API is used after its world instance was closed.</summary>
public sealed class WorldClosedException() : WorldException("This world instance has been closed; reacquire handles from the open world.");

public sealed class WorldValueException(string message) : WorldException(message);

/// <summary>Candidate behavior source failed validation; the previously bound behavior is unchanged.</summary>
public sealed class BehaviorCompilationException(ObjectId target, string slot, string diagnostics)
    : WorldException($"Behavior for {slot} on {target} was not applied:\n{diagnostics}")
{
    public ObjectId Target { get; } = target;
    public string Slot { get; } = slot;
    public string Diagnostics { get; } = diagnostics;
}
