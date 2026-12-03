namespace ObjectWorld.Core.Runtime;

/// <summary>The fixed identities of a world and its two built-in objects.</summary>
public sealed record WorldIdentity(Guid WorldId, ObjectId RootId, ObjectId DesktopId);
