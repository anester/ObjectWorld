using System.Globalization;
using System.Text.RegularExpressions;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting;

/// <summary>
/// A data source showing one of the world's state tables (Spec 32 §2). Read only. It reads again, after a short
/// delay so a burst of writes makes one refresh, whenever the table is written. Without state (an app, or an
/// untrusted world) it shows nothing: state doesn't cross the island and untrusted worlds can't read it.
/// </summary>
public sealed partial class StateTableRuntime : DataSourceRuntime
{
    /// <summary>How long after a write the table is read again.</summary>
    public static readonly TimeSpan RefreshDelay = TimeSpan.FromMilliseconds(150);

    private readonly object _gate = new();
    private IWorldState? _state;
    private int _generation;
    private int _reads;
    private bool _disposed;

    public StateTableRuntime(ObjectRuntimeContext context) : base(context)
    {
        if (context.Services is ExtensionServices services)
        {
            _state = services.StateProvider?.Invoke();
            services.TrustChanged += OnTrustChanged;
            if (_state is not null)
                _state.TableChanged += OnTableChanged;
        }
        Refresh(TimeSpan.Zero);
    }

    /// <summary>How many times the table was read; for tests that check a burst of writes makes one refresh.</summary>
    public int Reads => Volatile.Read(ref _reads);

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Any(k => k is "table" or "where" or "parameters" or "orderBy" or "limit"))
            Refresh(TimeSpan.Zero);
    }

    private void OnTrustChanged(object? sender, EventArgs e) => Refresh(TimeSpan.Zero);

    private void OnTableChanged(string? table)
    {
        var mine = Context.World.TryGetSnapshot(Context.Id)?.GetProperty("table").AsString();
        if (table is null || string.Equals(table, mine, StringComparison.Ordinal))
            Refresh(RefreshDelay);
    }

    private void Refresh(TimeSpan delay)
    {
        int generation;
        lock (_gate)
        {
            if (_disposed)
                return;
            generation = ++_generation;
        }
        _ = Task.Run(async () =>
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, Context.Services.Time).ConfigureAwait(false);
            // A newer write or edit supersedes this one.
            lock (_gate)
            {
                if (_disposed || generation != _generation || Context.WorldClosing.IsCancellationRequested)
                    return;
            }
            Publish(ReadNow());
        });
    }

    private DataResult? ReadNow()
    {
        Interlocked.Increment(ref _reads);
        var snapshot = Context.World.TryGetSnapshot(Context.Id);
        if (snapshot is null || _state is null || !Context.Services.IsTrusted)
            return Empty();
        var table = snapshot.GetProperty("table").AsString();
        if (table.Length == 0)
            return Empty();
        try
        {
            var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (snapshot.GetProperty("parameters") is MapValue map)
            {
                foreach (var (name, value) in map.Entries)
                    parameters[name] = value switch { StringValue s => s.Value, IntValue i => i.Value, DoubleValue d => d.Value, BoolValue b => b.Value ? 1L : 0L, _ => null };
            }
            var rows = _state.Query(table, Tail(snapshot.GetProperty("where").AsString(), snapshot.GetProperty("orderBy").AsString(), snapshot.GetProperty("limit").AsInt()), parameters);
            return Build(rows, Context.Services.Time.GetUtcNow());
        }
        catch (WorldException ex)
        {
            Context.Services.Diagnostics.Log(Core.Diagnostics.DiagnosticSeverity.Warning, "state", $"A state table source couldn't read '{table}': {ex.Message}", Context.World.WorldId, Context.Id);
            return Empty();
        }
    }

    private DataResult Empty() => new DataResultBuilder([]).Build(Context.Services.Time.GetUtcNow());

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,63}(\s+(asc|desc))?$", RegexOptions.IgnoreCase)]
    private static partial Regex OrderPart();

    /// <summary>The clause after <c>SELECT * FROM table</c>; names are checked as plain identifiers, the where as in Spec 29.</summary>
    public static string Tail(string where, string orderBy, long limit)
    {
        var tail = "";
        if (!string.IsNullOrWhiteSpace(where))
        {
            SqliteWorldState.CheckTail(where);
            tail += $" where {where.Trim()}";
        }
        if (!string.IsNullOrWhiteSpace(orderBy))
        {
            foreach (var part in orderBy.Split(','))
            {
                if (!OrderPart().IsMatch(part.Trim()))
                    throw new WorldException($"An order by names columns (letters, digits and underscores), each optionally followed by asc or desc: '{part.Trim()}'.");
            }
            tail += $" order by {orderBy.Trim()}";
        }
        return tail + $" limit {Math.Clamp(limit, 1, 100_000).ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Rows from the state database as a table; a column is one kind when every value in it is, else text.</summary>
    public static DataResult Build(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, DateTimeOffset producedAt)
    {
        var names = rows.Count == 0 ? [] : rows[0].Keys.Take(DataResult.MaxColumns).ToList();
        var kinds = names.Select(n => Kind(rows.Select(r => r.GetValueOrDefault(n)))).ToList();
        var builder = new DataResultBuilder(names.Select((n, i) => new DataColumn(n, kinds[i])));
        foreach (var row in rows)
        {
            if (!builder.AddRow([.. names.Select((n, i) => Cell(row.GetValueOrDefault(n), kinds[i]))]))
                break;
        }
        return builder.Build(producedAt);
    }

    private static ValueKind Kind(IEnumerable<object?> values)
    {
        var kinds = values.Where(v => v is not null).Select(v => v switch { long => ValueKind.Int, double => ValueKind.Double, _ => ValueKind.String }).Distinct().ToList();
        return kinds.Count switch
        {
            0 => ValueKind.String,
            1 => kinds[0],
            _ => kinds.All(k => k is ValueKind.Int or ValueKind.Double) ? ValueKind.Double : ValueKind.String,
        };
    }

    private static WorldValue Cell(object? value, ValueKind kind) => value switch
    {
        null => WorldValue.Null,
        long l when kind == ValueKind.Int => WorldValue.Of(l),
        long l when kind == ValueKind.Double => WorldValue.Of((double)l),
        double d when kind == ValueKind.Double => WorldValue.Of(d),
        _ => WorldValue.Of(Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""),
    };

    public override ValueTask DisposeAsync()
    {
        lock (_gate)
            _disposed = true;
        if (_state is not null)
            _state.TableChanged -= OnTableChanged;
        if (Context.Services is ExtensionServices services)
            services.TrustChanged -= OnTrustChanged;
        return ValueTask.CompletedTask;
    }
}
