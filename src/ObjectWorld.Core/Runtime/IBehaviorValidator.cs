namespace ObjectWorld.Core.Runtime;

/// <summary>Checks candidate behavior source before it is bound. Implemented by the scripting layer.</summary>
public interface IBehaviorValidator
{
    /// <returns>A human-readable error (e.g. formatted compiler diagnostics), or null when the source is acceptable.</returns>
    string? Validate(ObjectSnapshot target, string slot, string source);
}
