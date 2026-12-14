using System.Text;
using System.Text.RegularExpressions;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Extensions.Ssh;

/// <summary>Spec 26 §3: every change goes through <see cref="ChangeAsync"/>.</summary>
public sealed partial class SshHostObject
{
    /// <summary>
    /// The only way to change a host: refused while read-only, confirmed by the user with the whole
    /// script shown, and recorded whether it works or not.
    /// </summary>
    /// <returns>Null if the user said no.</returns>
    internal async Task<SshResult?> ChangeAsync(string what, string script, CancellationToken cancellationToken)
    {
        if (ReadOnly)
            throw new InvalidOperationException($"The host is read-only; turn its readOnly off to {char.ToLowerInvariant(what[0])}{what[1..]}.");
        var runtime = Runtime;
        var host = OpenSsh.Host(Host);
        if (!await World.Alerts.ConfirmAsync($"{what} on {host}?\n\n{script}", $"Change {host}", cancellationToken).ConfigureAwait(false))
            return null;
        // Read-only, the host or trust may have changed while the question was open.
        if (ReadOnly || !runtime.IsTrusted || Host.Trim() != host)
            throw new InvalidOperationException("The SSH host changed while waiting; nothing was done.");
        SshResult result;
        try
        {
            result = await runtime.RunAsync(script, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            World.Activity.Record(what, host, false, ex.Message);
            throw;
        }
        World.Activity.Record(what, host, result.ExitCode == 0, result.ExitCode == 0 ? "" : OpenSsh.Problem(result));
        return result;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_@:.\\][A-Za-z0-9_@:.\\\-]*$")]
    private static partial Regex Unit();

    /// <summary>Restarts a systemd service; with <c>sudo -n</c> unless you sign in as root.</summary>
    /// <returns>False if the user said no.</returns>
    public async Task<bool> RestartServiceAsync(string service, CancellationToken cancellationToken = default)
    {
        service = service.Trim();
        if (!Unit().IsMatch(service))
            throw new InvalidOperationException($"'{service}' isn't a service's name.");
        var unit = OpenSsh.Quote(service);
        var result = await ChangeAsync($"Restart {service}",
            $"if [ \"$(id -u)\" = 0 ]; then systemctl restart -- {unit}; else sudo -n systemctl restart -- {unit}; fi",
            cancellationToken).ConfigureAwait(false);
        if (result is null)
            return false;
        return result.ExitCode == 0 ? true : throw new InvalidOperationException(OpenSsh.Problem(result));
    }
}

/// <summary>A saved command with fields. It runs only through its host's confirmed change.</summary>
public sealed class CommandRuntime(ObjectRuntimeContext context) : ObjectRuntime(context)
{
}

/// <summary>A saved command: shell text that reads its fields as variables, e.g. <c>du -sh "$folder"</c>.</summary>
public sealed partial class CommandObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    public const int MaxOutput = 100_000;

    public string Command
    {
        get => GetString("command");
        set => Set("command", WorldValue.Of(value));
    }

    /// <summary>What the last run printed.</summary>
    public string Output => GetString("output");

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Variable();

    // Names that change how the shell or the programs it starts behave.
    private static bool Reserved(string name) => name is "IFS" or "PATH" or "ENV" or "BASH_ENV" or "HOME" or "SHELL" ||
        name.StartsWith("LD_", StringComparison.Ordinal);

    /// <summary>
    /// The script a run sends: each field set as a quoted variable, then the command as written. A value
    /// is never put into the command's text.
    /// </summary>
    public static string Script(string command, IReadOnlyDictionary<string, string> values)
    {
        if (command.Trim().Length == 0)
            throw new InvalidOperationException("The command is empty.");
        var script = new StringBuilder();
        foreach (var (name, value) in values.OrderBy(v => v.Key, StringComparer.Ordinal))
        {
            if (!Variable().IsMatch(name) || Reserved(name))
                throw new InvalidOperationException($"'{name}' can't be a field's name.");
            script.Append(name).Append('=').Append(OpenSsh.Quote(value)).Append('\n');
        }
        return script.Append(command.ReplaceLineEndings("\n")).ToString();
    }

    /// <summary>
    /// Asks, then runs the command on its host. <paramref name="fields"/> replace the saved <c>values</c>
    /// of the same name.
    /// </summary>
    /// <returns>What it printed, or null if the user said no.</returns>
    public async Task<string?> RunAsync(IReadOnlyDictionary<string, string>? fields = null, CancellationToken cancellationToken = default)
    {
        var snapshot = World.GetSnapshot(Id);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (snapshot.GetProperty("values") is MapValue saved)
        {
            foreach (var (name, value) in saved.Entries)
                values[name] = value.ToString() ?? "";
        }
        foreach (var (name, value) in fields ?? new Dictionary<string, string>())
            values[name] = value;

        var host = SshHostRuntime.Of(World, Id);
        var result = await new SshHostObject(World, host.HostId)
            .ChangeAsync($"Run {snapshot.Name}", Script(Command, values), cancellationToken).ConfigureAwait(false);
        if (result is null)
            return null;
        var output = result.Output + (result.ExitCode == 0 ? "" : $"\n{OpenSsh.Problem(result)}");
        if (output.Length > MaxOutput)
            output = output[..MaxOutput];
        await World.SubmitAsync(new SetPropertiesCommand(Id, new Dictionary<string, WorldValue> { ["output"] = WorldValue.Of(output) })).ConfigureAwait(false);
        return result.ExitCode == 0 ? output : throw new InvalidOperationException(OpenSsh.Problem(result));
    }
}
