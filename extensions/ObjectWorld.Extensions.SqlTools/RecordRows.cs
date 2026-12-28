using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>Script handle of Record rows: one section of a Record explorer's open record, as a data source for grids, charts and alerts.</summary>
public sealed class RecordRowsObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The key of this type.</summary>
    public const string Type = "sqltools.rows";

    internal static ObjectTypeDefinition Definition { get; } = new(Type, "Record rows", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("section", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(200))
            {
                Description = "The name of a section of the explorer's record, such as OrderLines.",
            },
            new PropertyDefinition("rowCount", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "Rows in the last result; not saved." },
            new PropertyDefinition("lastError", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "Why the rows couldn't be read, or empty; not saved." },
        ],
        [SqlTypes.Completed, SqlTypes.Failed])
    {
        Category = "Data",
        Icon = "DatabaseSearch",
        Capabilities = [DataSources.Capability],
        ReferenceSlots = [new ReferenceSlotDefinition("explorer") { Description = "The Record explorer whose record it follows.", TargetTypes = [RecordExplorerObject.Type] }],
    };

    /// <summary>The section's name.</summary>
    public string Section
    {
        get => GetString("section");
        set => Set("section", WorldValue.Of(value));
    }

    /// <summary>The Record explorer it follows, or null.</summary>
    public ObjectId? Explorer => TryGetReference("explorer");

    /// <summary>Rows in the last result.</summary>
    public long RowCount => GetInt("rowCount");

    /// <summary>Why the rows couldn't be read, or empty.</summary>
    public string LastError => GetString("lastError");

    /// <summary>The rows, or null when no record is open.</summary>
    public DataResult? Result => World.GetRuntime<RecordRowsRuntime>(Id).Current;

    /// <summary>Reads the rows again.</summary>
    public Task RefreshAsync(CancellationToken cancellationToken = default) => World.GetRuntime<RecordRowsRuntime>(Id).RefreshAsync(cancellationToken);
}

/// <summary>
/// Follows a Record explorer: when a record opens there, its rows of one section are published here. The key goes from
/// one to the other in memory, exact and never saved, which a query object's <c>parameters</c> would be (Spec 44 §6).
/// </summary>
public sealed class RecordRowsRuntime(ObjectRuntimeContext context) : DataSourceRuntime(context), IRefreshable
{
    private CancellationTokenSource? _reading;

    /// <inheritdoc/>
    public Task RefreshAsync(CancellationToken cancellationToken) =>
        Context.World.GetSnapshot(Context.Id).References.TryGetValue("explorer", out var explorer)
            ? ShowAsync(Context.World.GetRuntime<RecordExplorerRuntime>(explorer))
            : throw new InvalidOperationException("Choose a Record explorer: the 'explorer' reference is empty.");

    internal async Task ShowAsync(RecordExplorerRuntime explorer)
    {
        using var reading = CancellationTokenSource.CreateLinkedTokenSource(Context.WorldClosing);
        Interlocked.Exchange(ref _reading, reading)?.Cancel();
        try
        {
            Publish(null);
            var section = Context.World.GetSnapshot(Context.Id).GetProperty("section").AsString();
            var read = await Task.Run(() => explorer.RowsOfAsync(section, reading.Token), reading.Token).ConfigureAwait(false);
            if (_reading != reading)
                return;
            var result = read is { } found ? ToResult(found.Dialect, found.Rows, Context.Services.Time) : null;
            Publish(result);
            Tell(result?.RowCount ?? 0, "");
            if (result is not null)
                Context.Events.Raise(Context.Id, SqlTypes.Completed, WorldValue.FromObject(new Dictionary<string, object?> { ["rows"] = result.RowCount }));
        }
        catch (Exception ex) when (_reading == reading && !reading.IsCancellationRequested)
        {
            var message = ex is ExplorerException ? ex.Message : RecordExplorerRuntime.WithoutValues(ex.Message);
            Tell(0, message);
            if (!Context.World.IsClosed)
                Context.Events.Raise(Context.Id, SqlTypes.Failed, WorldValue.FromObject(new Dictionary<string, object?> { ["message"] = message }));
        }
        catch (Exception)
        {
            // Another record was opened meanwhile, or the world closed.
        }
        finally
        {
            Interlocked.CompareExchange(ref _reading, null, reading);
        }
    }

    private void Tell(int rows, string error)
    {
        try
        {
            Context.World.Invoke(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue> { ["rowCount"] = WorldValue.Of((long)rows), ["lastError"] = WorldValue.Of(error) }));
        }
        catch (WorldException)
        {
            // The object went away while its rows were read.
        }
    }

    /// <summary>Rows for a grid or a chart: values as they are, and a column beside each link with the label of its row.</summary>
    internal static DataResult ToResult(SqlDialect dialect, RecordRows rows, TimeProvider time)
    {
        var columns = new List<(string Name, Func<RecordRow, WorldValue> Value)>();
        if (rows.Rows.Count > 0)
        {
            var first = rows.Rows[0];
            for (var i = 0; i < first.Way.Count; i++)
            {
                var at = i;
                columns.Add(($"{first.Way[i].Title}.{first.Way[i].Cell.Column.Name}", r => World(r.Way[at].Cell)));
            }
            for (var i = 0; i < first.Cells.Count; i++)
            {
                var at = i;
                columns.Add((first.Cells[i].Column.Name, r => World(r.Cells[at])));
                foreach (var link in rows.Rows.SelectMany(r => r.Cells[at].Links).Where(l => l.Label is not null).Select(l => l.Step.Name).Distinct())
                    columns.Add((link, r => r.Cells[at].Links.FirstOrDefault(l => l.Step.Name == link)?.Label is { } label ? WorldValue.Of(label) : WorldValue.Null));
            }
            if (rows.Rows.Any(r => r.Times > 1))
                columns.Add(("Times", r => WorldValue.Of((long)r.Times)));
        }
        var names = SqlExecutor.UniqueColumnNames(columns.Select(c => c.Name));
        var builder = new DataResultBuilder(names.Select(n => new DataColumn(n, ValueKind.Null)), Math.Max(1, rows.Rows.Count));
        foreach (var row in rows.Rows)
            builder.AddRow([.. columns.Select(c => c.Value(row))]);
        return builder.Build(time.GetUtcNow());

        WorldValue World(RecordCell cell) => cell.Value is null ? WorldValue.Null : dialect.ToWorldValue(cell.Value.Value);
    }

    /// <inheritdoc/>
    public override ValueTask DisposeAsync()
    {
        try { _reading?.Cancel(); }
        catch (ObjectDisposedException) { }
        return ValueTask.CompletedTask;
    }
}
