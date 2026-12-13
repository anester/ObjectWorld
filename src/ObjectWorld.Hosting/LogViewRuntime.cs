using ObjectWorld.Core.Logs;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>The lines a log viewer's scripts have appended. Not saved with the world.</summary>
public sealed class LogViewRuntime(ObjectRuntimeContext context) : ObjectRuntime(context), ILogSource
{
    public LogBuffer Log { get; } = new();
}
