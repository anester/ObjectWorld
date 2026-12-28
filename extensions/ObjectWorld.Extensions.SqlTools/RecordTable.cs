using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>Script handle of a Table view: one table with filters that run in the database, a page at a time.</summary>
public sealed class RecordTableObject(WorldRuntime world, ObjectId id) : VisualObject(world, id)
{
    /// <summary>The key of this type.</summary>
    public const string Type = "sqltools.table";
    /// <summary>The event raised when a row was selected, with its key.</summary>
    public const string RowSelected = "RowSelected";
    /// <summary>The event raised when something went wrong, with a message that has no values from the database.</summary>
    public const string Failed = "Failed";

    internal static ObjectTypeDefinition Definition { get; } = new(Type, "Table view", isVisual: true, isUserCreatable: true, ContainmentKind.None,
        [
            .. BuiltInTypes.GeometryProperties(720, 420),
            new PropertyDefinition("map", ValueKind.String, WorldValue.Of(""))
            {
                WorldFile = true, WorldFileTypes = [DataMap.TypeId],
                Description = "The data map with the table, and the links whose labels are shown.",
            },
            new PropertyDefinition("table", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(300)) { Description = "The table or view, by its name in the map or in the database." },
            new PropertyDefinition("columns", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(20_000)) { Description = "Comma-separated columns to show, in order. Empty shows those of the map." },
            new PropertyDefinition("filters", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(20_000)) { Description = "Comma-separated columns that get a filter box. What is typed in them is never saved." },
            new PropertyDefinition("pageSize", ValueKind.Int, WorldValue.Of(50L), validator: PropertyDefinition.Range(1, 1000)) { Description = "Rows on a page, 1 to 1000." },
            new PropertyDefinition("key", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The key of the selected row as text; not saved." },
            new PropertyDefinition("row", ValueKind.Map, WorldValue.Null, allowNull: true, persisted: false) { Description = "The selected row, for bindings and scripts; not saved." },
        ],
        [RowSelected, Failed])
    {
        Category = "Data",
        Icon = "TableSearch",
        ReferenceSlots =
        [
            new ReferenceSlotDefinition("connection") { Description = "The database to read.", TargetCapability = SqlTypes.ConnectionCapability },
            new ReferenceSlotDefinition("detail") { Description = "A Record explorer that opens the selected row.", TargetTypes = [RecordExplorerObject.Type] },
        ],
    };

    private RecordTableRuntime View => World.GetRuntime<RecordTableRuntime>(Id);

    /// <summary>The connection, or null.</summary>
    public ObjectId? Connection => TryGetReference("connection");

    /// <summary>The table or view.</summary>
    public string Table
    {
        get => GetString("table");
        set => Set("table", WorldValue.Of(value));
    }

    /// <summary>The key of the selected row as text.</summary>
    public string Key => GetString("key");

    /// <summary>The selected row as column name → value, or null.</summary>
    public MapValue? Row => GetProperty("row") as MapValue;

    /// <summary>Reads the first page with these filters, written as in the filter boxes: column → text.</summary>
    public Task<bool> Search(IReadOnlyDictionary<string, string>? filters = null) => View.SearchAsync(filters ?? new Dictionary<string, string>());

    /// <summary>Reads the next page.</summary>
    public Task<bool> NextPage() => View.NextAsync();

    /// <summary>Reads the page before.</summary>
    public Task<bool> PreviousPage() => View.PreviousAsync();

    /// <summary>Reads the page again.</summary>
    public Task<bool> Refresh() => View.RefreshAsync();
}

/// <summary>What a Table view shows and does (Spec 44.13). Rows and filters are only in memory.</summary>
public sealed class RecordTableRuntime(ObjectRuntimeContext context) : ObjectRuntime(context)
{
    private readonly DataMapReader _reader = new(context, "table view");
    private readonly Lock _gate = new();
    private IReadOnlyList<RecordKey?> _starts = [null];
    private CancellationTokenSource? _work;

    /// <summary>Raised on any thread when something shown is another.</summary>
    public event Action? Changed;

    /// <summary>The page's rows; null before the first search.</summary>
    public RecordRows? Rows { get; private set; }

    /// <summary>The page shown, from 0.</summary>
    public int Page { get; private set; }

    /// <summary>The filters in use: column → text.</summary>
    public IReadOnlyDictionary<string, string> Filters { get; private set; } = new Dictionary<string, string>();

    /// <summary>What went on, for the user.</summary>
    public string Status { get; private set; } = "";

    /// <summary>Whether <see cref="Status"/> is a problem.</summary>
    public bool IsError { get; private set; }

    /// <summary>Whether it is reading.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Whether there is a page before.</summary>
    public bool HasPrevious => Page > 0;

    /// <summary>Whether there is a next page. A table without a key has only one: there is nothing to go on from.</summary>
    public bool HasNext => Rows is { Truncated: true } rows && rows.Rows[^1].Key is not null;

    /// <summary>The statement of the page, with its values, to paste into a query tool.</summary>
    public string Script { get; private set; } = "";

    private ObjectSnapshot Snapshot => Context.World.GetSnapshot(Context.Id);

    /// <summary>The names in a comma-separated property.</summary>
    public static string[] Names(ObjectSnapshot snapshot, string property) =>
        snapshot.GetProperty(property).AsString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Reads the first page.</summary>
    public Task<bool> SearchAsync(IReadOnlyDictionary<string, string> filters) => ReadAsync(filters, [null], 0);

    /// <summary>Reads the next page.</summary>
    public Task<bool> NextAsync() => HasNext ? ReadAsync(Filters, [.. _starts.Take(Page + 1), Rows!.Rows[^1].Key], Page + 1) : Task.FromResult(false);

    /// <summary>Reads the page before.</summary>
    public Task<bool> PreviousAsync() => HasPrevious ? ReadAsync(Filters, _starts, Page - 1) : Task.FromResult(false);

    /// <summary>Reads the page again.</summary>
    public Task<bool> RefreshAsync() => ReadAsync(Filters, _starts, Page);

    /// <summary>After the connection was changed: the same filters in the new database, from the first page.</summary>
    public Task<bool> SwitchAsync()
    {
        var had = Rows is not null;
        Rows = null;
        Publish(null);
        Say("");
        return had ? SearchAsync(Filters) : Task.FromResult(true);
    }

    private async Task<bool> ReadAsync(IReadOnlyDictionary<string, string> filters, IReadOnlyList<RecordKey?> starts, int page)
    {
        CancellationTokenSource mine;
        lock (_gate)
        {
            _work?.Cancel();
            mine = _work = CancellationTokenSource.CreateLinkedTokenSource(Context.WorldClosing);
        }
        IsBusy = true;
        Say("Reading…");
        try
        {
            await Task.Run(async () =>
            {
                var sources = await _reader.GetAsync(mine.Token).ConfigureAwait(false);
                var snapshot = Snapshot;
                var table = FindTable(sources.Queries.Database, snapshot.GetProperty("table").AsString());
                var conditions = new List<SqlCondition>();
                foreach (var (name, text) in filters)
                {
                    var column = table.Column(name) ?? throw new ExplorerException($"{table.Title} has no column {name}.");
                    if (sources.Queries.Filter(column, text) is { } condition)
                        conditions.Add(condition);
                }
                var query = sources.Queries.Page(table.Map.Table, Names(snapshot, "columns"), conditions, starts[page], (int)snapshot.GetProperty("pageSize").AsInt());
                var rows = query.Read(await sources.Connection.SelectAsync(query.Select, mine.Token).ConfigureAwait(false));
                mine.Token.ThrowIfCancellationRequested();
                (Rows, Filters, _starts, Page, Script) = (rows, filters, starts, page, query.Select.ToScript(sources.Connection.Dialect));
                Publish(null);
                Say(rows.Rows.Count == 0 ? $"No rows in {sources.ConnectionName}." : $"Page {page + 1}, {rows.Rows.Count} row{(rows.Rows.Count == 1 ? "" : "s")}"
                    + (rows.Truncated && table.Key.Count == 0 ? ". There are more, but without a key there is no next page: choose key columns in the map." : rows.Truncated ? "; there are more." : "."));
            }, mine.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            if (_work == mine)
            {
                var cancelled = mine.IsCancellationRequested;
                Say(cancelled ? "Cancelled." : ex.Message, isError: !cancelled);
                if (!cancelled && !Context.World.IsClosed)
                    Context.Events.Raise(Context.Id, RecordTableObject.Failed, WorldValue.FromObject(new Dictionary<string, object?> { ["message"] = ex is ExplorerException ? ex.Message : RecordExplorerRuntime.WithoutValues(ex.Message) }));
            }
            return false;
        }
        finally
        {
            lock (_gate)
            {
                if (_work == mine)
                {
                    _work = null;
                    IsBusy = false;
                }
            }
            mine.Dispose();
            Changed?.Invoke();
        }
    }

    internal static MappedTable FindTable(MappedDatabase database, string name)
    {
        if (name.Trim().Length == 0)
            throw new ExplorerException("Choose a table: the table view's 'table' is empty.");
        var matches = database.Tables.Where(t => new[] { t.Map.Table.ToString(), t.Info.DisplayName, t.Map.Table.Name, t.Title }.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase)).ToList();
        return matches.Count == 1 ? matches[0]
            : throw new ExplorerException(matches.Count == 0 ? $"The map has no table '{name}' that this database has." : $"Several tables are called '{name}': write it with its schema.");
    }

    /// <summary>Stops what is running, also on the server.</summary>
    public void Cancel()
    {
        lock (_gate)
            _work?.Cancel();
    }

    /// <summary>Selects a row: it is given to bindings, and opened in the explorer of <c>detail</c>.</summary>
    public Task SelectAsync(RecordRow row)
    {
        Publish(row);
        Context.Events.Raise(Context.Id, RecordTableObject.RowSelected, WorldValue.FromObject(new Dictionary<string, object?> { ["key"] = row.Key?.Text ?? "" }));
        return row.Key is { } key && Snapshot.References.TryGetValue("detail", out var detail)
            ? Context.World.GetRuntime<RecordExplorerRuntime>(detail).OpenRecordAsync(key) : Task.CompletedTask;
    }

    private void Publish(RecordRow? row)
    {
        try
        {
            Context.World.Invoke(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue>
            {
                ["key"] = WorldValue.Of(row?.Key?.Text ?? ""),
                ["row"] = row is null || _reader.Current is not { } sources ? WorldValue.Null
                    : WorldValue.Map(row.Cells.GroupBy(c => c.Column.Name).Select(g => KeyValuePair.Create(g.Key, g.First().Value is { } value ? sources.Connection.Dialect.ToWorldValue(value.Value) : WorldValue.Null))),
            }));
        }
        catch (WorldException) when (Context.World.IsClosed || !Context.World.Contains(Context.Id))
        {
            // The object went away meanwhile.
        }
    }

    private void Say(string text, bool isError = false)
    {
        (Status, IsError) = (text, isError);
        Changed?.Invoke();
    }

    /// <inheritdoc/>
    public override ValueTask DisposeAsync()
    {
        Cancel();
        return ValueTask.CompletedTask;
    }
}
