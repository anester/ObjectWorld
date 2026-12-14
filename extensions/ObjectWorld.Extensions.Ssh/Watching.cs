using System.Globalization;
using System.Text.RegularExpressions;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Logs;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Extensions.Ssh;

/// <summary>
/// Runs one piece of work against the referred host, and starts it again when the settings or the host
/// change. Nothing runs in an untrusted world.
/// </summary>
public abstract class SshWatcherRuntime : ObjectRuntime
{
    private readonly CancellationTokenSource _closed;
    private readonly string[] _settings;

    protected SshWatcherRuntime(ObjectRuntimeContext context, params string[] settings) : base(context)
    {
        _settings = settings;
        _closed = CancellationTokenSource.CreateLinkedTokenSource(context.WorldClosing);
    }

    /// <summary>Call last in the constructor.</summary>
    protected void Start() => _ = Task.Run(() => WatchAsync(_closed.Token));

    /// <summary>Does the work until cancelled; returning or throwing means try again in a while.</summary>
    protected abstract Task RunAsync(SshHostRuntime host, ObjectSnapshot settings, CancellationToken cancellationToken);

    /// <summary>The work is about to start over with other settings.</summary>
    protected virtual void Changed()
    {
    }

    protected virtual void Failed(string problem)
    {
    }

    private async Task WatchAsync(CancellationToken closed)
    {
        string? key = null;
        CancellationTokenSource? work = null;
        Task running = Task.CompletedTask;
        try
        {
            while (!closed.IsCancellationRequested)
            {
                var (now, host, settings) = Look();
                if (now != key)
                {
                    work?.Cancel();
                    await running.ConfigureAwait(false);
                    work?.Dispose();
                    (key, work, running) = (now, null, Task.CompletedTask);
                    Changed();
                    if (host is not null && settings is not null)
                    {
                        work = CancellationTokenSource.CreateLinkedTokenSource(closed);
                        var token = work.Token;
                        running = Task.Run(() => RepeatAsync(host, settings, token), CancellationToken.None);
                    }
                }
                await Task.Delay(TimeSpan.FromSeconds(1), closed).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            work?.Cancel();
            await running.ConfigureAwait(false);
            work?.Dispose();
        }
    }

    // What the work depends on. Null while there is nothing to do.
    private (string? Key, SshHostRuntime? Host, ObjectSnapshot? Settings) Look()
    {
        try
        {
            if (Context.Services.IsTrusted && Context.World.TryGetSnapshot(Context.Id) is { } settings)
            {
                var host = SshHostRuntime.Of(Context.World, Context.Id);
                var key = string.Join('\u0001', _settings.Select(s => settings.GetProperty(s).ToString()).Prepend(host.Host).Prepend(host.HostId.ToString()));
                return (key, host, settings);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or KeyNotFoundException)
        {
            // No host set, or it is being removed.
        }
        return (null, null, null);
    }

    private async Task RepeatAsync(SshHostRuntime host, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        string? reported = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await RunAsync(host, settings, cancellationToken).ConfigureAwait(false);
                reported = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Once, not at every try while it lasts.
                if (!Context.WorldClosing.IsCancellationRequested && reported != ex.Message)
                {
                    Context.Services.Diagnostics.Log(DiagnosticSeverity.Warning, "ssh", ex.Message, Context.World.WorldId, Context.Id);
                    Failed(reported = ex.Message);
                }
            }
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), Context.Services.Time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public override ValueTask DisposeAsync()
    {
        _closed.Cancel();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Follows a service's journal, or a file, into a log buffer.</summary>
public sealed partial class HostLogRuntime : SshWatcherRuntime, ILogSource
{
    private bool _started;

    public HostLogRuntime(ObjectRuntimeContext context) : base(context, "service", "file", "tail") => Start();

    public LogBuffer Log { get; } = new();

    [GeneratedRegex(@"^[A-Za-z0-9_@:.\\][A-Za-z0-9_@:.\\\-]*$")]
    private static partial Regex Unit();

    /// <summary>The script that follows the log, or null when neither a service nor a file is named.</summary>
    public static string? Script(string service, string file, long tail)
    {
        service = service.Trim();
        file = file.Trim();
        var lines = tail.ToString(CultureInfo.InvariantCulture);
        if (service.Length > 0)
        {
            return Unit().IsMatch(service)
                ? $"exec journalctl --no-pager -f -n {lines} -u {OpenSsh.Quote(service)}"
                : throw new InvalidOperationException($"'{service}' isn't a service's name.");
        }
        if (file.Length == 0)
            return null;
        return file.StartsWith('/')
            ? $"exec tail -n {lines} -F -- {OpenSsh.Quote(file)}"
            : throw new InvalidOperationException("Give file a full path on the host, starting with /.");
    }

    protected override void Changed()
    {
        _started = false;
        Log.Clear();
    }

    protected override void Failed(string problem) => Log.Append($"({problem})");

    protected override async Task RunAsync(SshHostRuntime host, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        // After a lost connection only what is new is asked for.
        var script = Script(settings.GetProperty("service").AsString(), settings.GetProperty("file").AsString(),
            _started ? 0 : settings.GetProperty("tail").AsInt());
        if (script is null)
            return;
        await foreach (var line in host.LinesAsync(script, cancellationToken).ConfigureAwait(false))
        {
            _started = true;
            if (!cancellationToken.IsCancellationRequested)
                Log.Append(line);
        }
    }
}

/// <summary>Something wrong with a host now. There is one per <paramref name="Key"/>; some pop up.</summary>
public sealed record Finding(string Key, bool PopUp, string Title, string Detail);

/// <summary>What is asked for the health of a host, and what counts as wrong.</summary>
public static class HealthRules
{
    private const string Part = "=== part ===";

    public static string Script(IReadOnlyList<string> services)
    {
        var script = $"{StatusTables.DisksScript}\necho '{Part}'\n{StatusTables.MemoryScript}\necho '{Part}'\nnproc\necho '{Part}'\n" +
            $"{StatusTables.ServicesScript} --state=failed\necho '{Part}'\n";
        foreach (var service in services)
            script += $"echo \"$(systemctl is-active -- {OpenSsh.Quote(service)})\"\n";
        return script + "exit 0";
    }

    public static IReadOnlyList<Finding> Evaluate(string host, string output, IReadOnlyList<string> services, long diskPercent, long memoryPercent)
    {
        var parts = output.ReplaceLineEndings("\n").Split(Part + "\n");
        if (parts.Length < 5)
            throw new InvalidOperationException("The host's answer is incomplete. Is it a Linux with systemd?");
        var found = new List<Finding>();
        foreach (var disk in StatusTables.ParseDisks(parts[0]).Where(d => d.Percent >= diskPercent))
            found.Add(new($"disk:{disk.Mount}", true, $"{host}: {disk.Mount} is {disk.Percent}% full", $"{disk.FreeMb} MB free"));
        var memory = StatusTables.ParseMemory(parts[1]);
        if (memory.TotalMb > 0 && memory.UsedPercent >= memoryPercent)
            found.Add(new("memory", false, $"{host}: memory is {memory.UsedPercent.ToString(CultureInfo.InvariantCulture)}% used", $"{memory.AvailableMb} MB available"));
        if (int.TryParse(parts[2].Trim(), CultureInfo.InvariantCulture, out var processors) && memory.Load5 > processors * 2)
            found.Add(new("load", false, $"{host}: the load is high", string.Create(CultureInfo.InvariantCulture, $"{memory.Load5} over 5 minutes, {processors} processors")));
        foreach (var service in StatusTables.ParseServices(parts[3]))
            found.Add(new($"failed:{service.Unit}", true, $"{host}: {service.Unit} failed", service.Description));
        var states = parts[4].Split('\n');
        for (var i = 0; i < services.Count && i < states.Length; i++)
        {
            if (states[i].Trim() is not "active" and var state)
                found.Add(new($"inactive:{services[i]}", true, $"{host}: {services[i]} isn't running", state));
        }
        return found;
    }
}

/// <summary>Looks at a host now and then, raises and clears alerts, and keeps the colour.</summary>
public sealed class HostHealthRuntime : SshWatcherRuntime
{
    private readonly HashSet<string> _raised = [];

    public HostHealthRuntime(ObjectRuntimeContext context) : base(context, "services", "diskPercent", "memoryPercent") => Start();

    private string Prefix => $"ssh:{Context.Id}:";

    protected override void Changed() => Alert([]);

    protected override void Failed(string problem)
    {
        var findings = new[] { new Finding("unreachable", true, "A host can't be checked", problem) };
        Alert(findings);
        Show(findings);
    }

    protected override async Task RunAsync(SshHostRuntime host, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        var services = settings.GetProperty("services").AsString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        while (true)
        {
            var output = await host.ReadAsync(HealthRules.Script(services), cancellationToken).ConfigureAwait(false);
            var findings = HealthRules.Evaluate(host.Host, output, services,
                settings.GetProperty("diskPercent").AsInt(), settings.GetProperty("memoryPercent").AsInt());
            cancellationToken.ThrowIfCancellationRequested();
            Alert(findings);
            Show(findings);
            await Task.Delay(TimeSpan.FromSeconds(60), Context.Services.Time, cancellationToken).ConfigureAwait(false);
        }
    }

    private void Alert(IReadOnlyList<Finding> findings)
    {
        lock (_raised)
        {
            foreach (var key in _raised.Where(k => !findings.Any(f => Prefix + f.Key == k)).ToList())
            {
                Context.World.Alerts.Clear(key);
                _raised.Remove(key);
            }
            foreach (var finding in findings)
            {
                Context.World.Alerts.Raise(finding.PopUp ? AlertSeverity.Critical : AlertSeverity.Warning, finding.Title, finding.Detail, Prefix + finding.Key);
                _raised.Add(Prefix + finding.Key);
            }
        }
    }

    private void Show(IReadOnlyList<Finding> findings)
    {
        var color = findings.Any(f => f.PopUp) ? "red" : findings.Count > 0 ? "orange" : "green";
        var reasons = findings.Count == 0 ? "All well" : string.Join('\n', findings.Select(f => f.Title));
        if (!Context.World.IsClosed && Context.World.TryGetSnapshot(Context.Id) is { } now &&
            (now.GetProperty("color").AsString() != color || now.GetProperty("reasons").AsString() != reasons))
        {
            _ = Context.World.SubmitAsync(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue>
            {
                ["color"] = WorldValue.Of(color),
                ["reasons"] = WorldValue.Of(reasons),
            }));
        }
    }

    public override ValueTask DisposeAsync()
    {
        if (!Context.World.IsClosed)
            Alert([]);
        return base.DisposeAsync();
    }
}

/// <summary>A host's log, for a log viewer's <c>source</c>.</summary>
public sealed class HostLogObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>A systemd service whose journal to follow; or leave empty and name a file.</summary>
    public string Service
    {
        get => GetString("service");
        set => Set("service", WorldValue.Of(value));
    }

    /// <summary>A file on the host to follow, as a full path.</summary>
    public string File
    {
        get => GetString("file");
        set => Set("file", WorldValue.Of(value));
    }

    /// <summary>The latest lines.</summary>
    public IReadOnlyList<string> Lines => World.GetRuntime<ILogSource>(Id).Log.Read().Lines;
}

/// <summary>Green, orange or red, with the reasons.</summary>
public sealed class HostHealthObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>green, orange or red; gray before the first look.</summary>
    public string Color => GetString("color");

    /// <summary>One line per problem.</summary>
    public string Reasons => GetString("reasons");
}
