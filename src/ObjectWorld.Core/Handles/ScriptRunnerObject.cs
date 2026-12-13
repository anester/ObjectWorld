using ObjectWorld.Core.Logs;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Handles;

/// <summary>A parameter of a script, as its param block declares it.</summary>
public sealed record ScriptParameter(string Name, string Type, bool Mandatory)
{
    public bool IsSwitch => Type.Equals("switch", StringComparison.OrdinalIgnoreCase) || Type.Equals("SwitchParameter", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the name suggests a value that must not be shown or logged.</summary>
    public bool IsSecret => new[] { "password", "secret", "token", "apikey", "credential" }.Any(w => Name.Contains(w, StringComparison.OrdinalIgnoreCase));
}

/// <summary>What a script runner's runtime does (Spec 19 §5). Its output is its log.</summary>
public interface IScriptRunner : ILogSource
{
    IReadOnlyList<string> Scripts { get; }

    bool IsRunning { get; }

    Task<IReadOnlyList<ScriptParameter>> ParametersAsync(string script, CancellationToken cancellationToken = default);

    /// <summary>Asks first; the exit code, or null when the user said no.</summary>
    Task<int?> RunAsync(string script, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken = default);

    void Stop();
}

/// <summary>Runs the PowerShell scripts of a folder, in a trusted world.</summary>
public sealed class ScriptRunnerObject : VisualObject
{
    public ScriptRunnerObject(WorldRuntime world, ObjectId id) : base(world, id) { }

    /// <summary>The full path of the folder holding the scripts.</summary>
    public string Folder
    {
        get => GetString("folder");
        set => Set("folder", WorldValue.Of(value));
    }

    /// <summary>The file names of the scripts in the folder.</summary>
    public IReadOnlyList<string> Scripts => Runner.Scripts;

    /// <summary>Runs a script after asking; its exit code, or null when the user said no.</summary>
    public Task<int?> RunAsync(string script, IReadOnlyDictionary<string, string>? arguments = null, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(script, arguments ?? new Dictionary<string, string>(), cancellationToken);

    /// <summary>Ends the running script, and what it started.</summary>
    public void Stop() => Runner.Stop();

    private IScriptRunner Runner => World.GetRuntime<IScriptRunner>(Id);
}
