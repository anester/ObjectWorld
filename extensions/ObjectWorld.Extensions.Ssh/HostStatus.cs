using System.Globalization;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Ssh;

public sealed record DiskInfo(string FileSystem, long SizeMb, long UsedMb, long FreeMb, long Percent, string Mount);

public sealed record MemoryInfo(long TotalMb, long AvailableMb, double UsedPercent, double Load1, double Load5, double Load15);

public sealed record ServiceInfo(string Unit, string Load, string Active, string Sub, string Description);

/// <summary>What is asked of a host, and how the answers are read.</summary>
public static class StatusTables
{
    public const string Disks = "disks";
    public const string Memory = "memory";
    public const string Services = "services";

    public const string DisksScript = "LC_ALL=C df -P -k";
    public const string MemoryScript = "cat /proc/meminfo /proc/loadavg";
    public const string ServicesScript = "LC_ALL=C systemctl list-units --type=service --all --no-legend --plain --no-pager";

    private static string[] Words(string line, int count = 100) => line.Split((char[]?)null, count, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static long Long(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private static double Double(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;

    public static IReadOnlyList<DiskInfo> ParseDisks(string output) =>
    [
        .. output.Split('\n').Skip(1).Select(l => Words(l.TrimEnd('\r'), 6))
            .Where(w => w.Length == 6 && w[0] is not ("tmpfs" or "devtmpfs" or "overlay" or "shm" or "udev"))
            .Select(w => new DiskInfo(w[0], Long(w[1]) / 1024, Long(w[2]) / 1024, Long(w[3]) / 1024, Long(w[4].TrimEnd('%')), w[5])),
    ];

    public static MemoryInfo ParseMemory(string output)
    {
        var (total, available, load) = (0L, 0L, (string[])["0", "0", "0"]);
        foreach (var words in output.Split('\n').Select(l => Words(l)).Where(w => w.Length > 1))
        {
            if (words[0] == "MemTotal:")
                total = Long(words[1]);
            else if (words[0] == "MemAvailable:")
                available = Long(words[1]);
            else if (!words[0].EndsWith(':') && words.Length >= 5 && words[3].Contains('/'))
                load = words;
        }
        var used = total > 0 ? Math.Round((total - available) * 100.0 / total, 1) : 0;
        return new(total / 1024, available / 1024, used, Double(load[0]), Double(load[1]), Double(load[2]));
    }

    public static IReadOnlyList<ServiceInfo> ParseServices(string output) =>
    [
        .. output.Split('\n').Select(l => Words(l.Trim().TrimStart('●', '*'), 5))
            .Where(w => w.Length >= 4 && w[0].EndsWith(".service", StringComparison.Ordinal))
            .Select(w => new ServiceInfo(w[0], w[1], w[2], w[3], w.Length > 4 ? w[4] : "")),
    ];
}

/// <summary>A live table of a host's disks, memory or services.</summary>
public sealed class HostStatusRuntime(ObjectRuntimeContext context) : LiveDataSourceRuntime(context)
{
    protected override async Task StreamAsync(ILiveStream stream, CancellationToken cancellationToken)
    {
        while (true)
        {
            var settings = Context.World.TryGetSnapshot(Context.Id) ?? throw new InvalidOperationException("The object is gone.");
            var host = SshHostRuntime.Of(Context.World, Context.Id);
            stream.Publish(await ReadAsync(host, settings.GetProperty("kind").AsString().Trim().ToLowerInvariant(), cancellationToken).ConfigureAwait(false));
            var seconds = Math.Max(5, settings.GetProperty("intervalSeconds").AsInt());
            await Task.Delay(TimeSpan.FromSeconds(seconds), Context.Services.Time, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<DataResult> ReadAsync(SshHostRuntime host, string kind, CancellationToken cancellationToken)
    {
        static DataColumn Text(string name) => new(name, ValueKind.String);
        static DataColumn Number(string name) => new(name, ValueKind.Int);
        static WorldValue V(string text) => WorldValue.Of(text);
        static WorldValue N(long number) => WorldValue.Of(number);

        DataColumn[] columns;
        IEnumerable<WorldValue[]> rows;
        switch (kind)
        {
            case StatusTables.Disks or "":
                columns = [Text("mount"), Number("percent"), Number("usedMb"), Number("freeMb"), Number("sizeMb"), Text("fileSystem")];
                rows = StatusTables.ParseDisks(await host.ReadAsync(StatusTables.DisksScript, cancellationToken).ConfigureAwait(false))
                    .Select(d => new[] { V(d.Mount), N(d.Percent), N(d.UsedMb), N(d.FreeMb), N(d.SizeMb), V(d.FileSystem) });
                break;
            case StatusTables.Memory:
                columns = [Text("name"), new("value", ValueKind.Double)];
                var m = StatusTables.ParseMemory(await host.ReadAsync(StatusTables.MemoryScript, cancellationToken).ConfigureAwait(false));
                rows = new (string Name, double Value)[]
                {
                    ("memoryTotalMb", m.TotalMb), ("memoryAvailableMb", m.AvailableMb), ("memoryUsedPercent", m.UsedPercent),
                    ("load1", m.Load1), ("load5", m.Load5), ("load15", m.Load15),
                }.Select(r => new[] { V(r.Name), WorldValue.Of(r.Value) });
                break;
            case StatusTables.Services:
                columns = [Text("unit"), Text("active"), Text("sub"), Text("load"), Text("description")];
                rows = StatusTables.ParseServices(await host.ReadAsync(StatusTables.ServicesScript, cancellationToken).ConfigureAwait(false))
                    .Select(s => new[] { V(s.Unit), V(s.Active), V(s.Sub), V(s.Load), V(s.Description) });
                break;
            default:
                throw new InvalidOperationException($"kind is disks, memory or services, not {kind}.");
        }
        var builder = new DataResultBuilder(columns);
        foreach (var row in rows)
        {
            if (!builder.AddRow(row))
                break;
        }
        return builder.Build(Context.Services.Time.GetUtcNow());
    }
}

/// <summary>A live table about a host.</summary>
public sealed class HostStatusObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>disks, memory or services.</summary>
    public string Kind
    {
        get => GetString("kind");
        set => Set("kind", WorldValue.Of(value));
    }

    /// <summary>The rows now, or null before the first answer.</summary>
    public DataResult? Result => World.GetRuntime<HostStatusRuntime>(Id).Current;
}
