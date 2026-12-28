namespace ObjectWorld.Core.Mounts;

/// <summary>
/// The mounts one world, or one app, declares, as its scripts reach them (Spec 42 §6). An app's never has the world's, nor the other way
/// round, and neither knows of the user's own folders. Members may be called on any thread.
/// </summary>
public interface IMountProvider
{
    /// <summary>The ID of the world or App object that declares them; references are tied to it.</summary>
    Guid Owner { get; }

    /// <summary>The names declared now.</summary>
    IReadOnlyList<string> Names { get; }

    /// <summary>A declared mount, whether it has a folder or not; null when there is none of this name. The same one each time.</summary>
    IMountSource? Find(string name);

    /// <summary>Asks the user for a file of a mount: its path, or null when cancelled.</summary>
    Task<string?> PickAsync(string name, CancellationToken cancellationToken);
}
