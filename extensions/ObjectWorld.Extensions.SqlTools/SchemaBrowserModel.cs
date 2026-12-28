using System.ComponentModel;
using System.Runtime.CompilerServices;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

public sealed record ConnectionChoice(ObjectId Id, string Name)
{
    public override string ToString() => Name;
}

public enum SchemaState
{
    NoConnection,
    NotLoaded,
    Loading,
    Loaded,
    Failed,
}

/// <summary>
/// The schema browser's state, separate from its view. Follows the selection: selecting a SQL
/// connection, or a query bound to one, shows that connection. Loading only happens on request,
/// and loaded schemas are kept per connection for as long as the panel is open.
/// </summary>
public sealed class SchemaBrowserModel : INotifyPropertyChanged, IDisposable
{
    /// <summary>Rows fetched by a query created from a table.</summary>
    public const int SampleRows = 100;

    /// <summary>Tables listed at once; filtering narrows larger schemas.</summary>
    public const int MaxVisibleTables = 1000;

    private readonly IToolContext _context;
    private readonly Func<SqlConnectionRuntime, CancellationToken, Task<SqlSchema>> _loadSchema;
    private readonly Dictionary<ObjectId, SqlSchema> _loaded = [];
    private CancellationTokenSource? _loading;
    private IReadOnlyList<ConnectionChoice> _connections = [];
    private ObjectId? _connectionId;
    private SchemaState _state = SchemaState.NoConnection;
    private string _status = "";
    private string _filter = "";
    private IReadOnlyList<SqlTableInfo> _visibleTables = [];
    private bool _disposed;

    /// <param name="loadSchema">How a schema is read; by default <see cref="SqlConnectionRuntime.GetSchemaAsync"/> on the thread pool.</param>
    public SchemaBrowserModel(IToolContext context, Func<SqlConnectionRuntime, CancellationToken, Task<SqlSchema>>? loadSchema = null)
    {
        _context = context;
        _loadSchema = loadSchema ?? ((runtime, ct) => Task.Run(() => runtime.GetSchemaAsync(ct), ct));
        _context.World.Changed += OnWorldChanged;
        _context.PropertyChanged += OnContextChanged;
        RefreshConnections();
        FollowSelection();
        if (_connectionId is null && _connections.Count == 1)
            ConnectionId = _connections[0].Id;
        UpdateStatus();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IToolContext Context => _context;

    public IReadOnlyList<ConnectionChoice> Connections
    {
        get => _connections;
        private set => Set(ref _connections, value);
    }

    public ObjectId? ConnectionId
    {
        get => _connectionId;
        set
        {
            if (value is { } id && !_connections.Any(c => c.Id == id))
                value = null;
            if (!Set(ref _connectionId, value))
                return;
            _loading?.Cancel();
            UpdateTables();
            State = value is null ? SchemaState.NoConnection : _loaded.ContainsKey(value.Value) ? SchemaState.Loaded : SchemaState.NotLoaded;
            UpdateStatus();
        }
    }

    public SchemaState State
    {
        get => _state;
        private set
        {
            if (Set(ref _state, value))
                UpdateStatus();
        }
    }

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    /// <summary>Case-insensitive text matched against <c>schema.table</c>.</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            if (!Set(ref _filter, value ?? ""))
                return;
            UpdateTables();
            if (_state == SchemaState.Loaded)
                UpdateStatus();
        }
    }

    public IReadOnlyList<SqlTableInfo> VisibleTables
    {
        get => _visibleTables;
        private set => Set(ref _visibleTables, value);
    }

    public SqlSchema? Schema => _connectionId is { } id ? _loaded.GetValueOrDefault(id) : null;

    /// <summary>Every object in the world whose type is a SQL connection, by name.</summary>
    public static IReadOnlyList<ConnectionChoice> FindConnections(WorldRuntime world) =>
        [.. world.CaptureSnapshot().Objects.Values
            .Where(o => world.Types.TryGet(o.TypeKey, out var type) && type.Capabilities.Contains(SqlTypes.ConnectionCapability))
            .Select(o => new ConnectionChoice(o.Id, o.Name ?? o.TypeKey))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];

    public async Task LoadAsync()
    {
        if (_connectionId is not { } id || _disposed)
            return;
        _loading?.Cancel();
        using var loading = _loading = CancellationTokenSource.CreateLinkedTokenSource(_context.WorldClosing);
        State = SchemaState.Loading;
        try
        {
            var schema = await _loadSchema(_context.World.GetRuntime<SqlConnectionRuntime>(id), loading.Token);
            if (loading.IsCancellationRequested || _disposed || _connectionId != id)
                return;
            _loaded[id] = schema;
            UpdateTables();
            State = SchemaState.Loaded;
            UpdateStatus();
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested)
        {
            // Replaced by another load, another connection, or the world closing.
        }
        catch (Exception ex)
        {
            if (_disposed || _connectionId != id)
                return;
            State = SchemaState.Failed;
            Status = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_loading, loading))
                _loading = null;
        }
    }

    /// <summary>
    /// Creates a query on the current connection that selects the first <see cref="SampleRows"/> rows
    /// of <paramref name="table"/>, and selects it so the inspector shows it.
    /// </summary>
    public CommandResult CreateQuery(SqlTableInfo table)
    {
        if (_connectionId is not { } connectionId)
            return CommandResult.Failure("Choose a connection first.");
        var runtime = _context.World.GetRuntime<SqlConnectionRuntime>(connectionId);
        var created = _context.Run(new CreateObjectCommand(runtime.QueryTypeKey, Name: $"{table.Name} query",
            InitialProperties: new Dictionary<string, WorldValue>
            {
                ["sql"] = WorldValue.Of(runtime.Dialect.SampleQuery(table.Schema, table.Name, SampleRows)),
            }));
        if (!created.Succeeded)
            return created;
        var queryId = created.ObjectId!.Value;
        var bound = _context.Run(new SetReferenceCommand(queryId, "connection", connectionId));
        if (!bound.Succeeded)
            return bound;
        _context.SelectedId = queryId;
        _context.ShowStatus($"Created a query for {table.DisplayName}. Run it from the inspector, or bind a data grid to it.");
        return created;
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind is WorldChangeKind.Created or WorldChangeKind.Deleted or WorldChangeKind.Renamed)
            RefreshConnections();
        if (change.Kind == WorldChangeKind.Deleted)
            _loaded.Remove(change.ObjectId);
    }

    private void OnContextChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IToolContext.SelectedId))
            FollowSelection();
    }

    private void RefreshConnections()
    {
        var found = FindConnections(_context.World);
        if (!found.SequenceEqual(_connections))
            Connections = found;
        if (_connectionId is { } id && !found.Any(c => c.Id == id))
            ConnectionId = null;
    }

    /// <summary>Switches to the selected connection, or to the connection of a selected query.</summary>
    private void FollowSelection()
    {
        if (_context.SelectedId is not { } selected || _context.World.TryGetSnapshot(selected) is not { } snapshot)
            return;
        if (_connections.Any(c => c.Id == selected))
            ConnectionId = selected;
        else if (snapshot.References.TryGetValue("connection", out var target) && _connections.Any(c => c.Id == target))
            ConnectionId = target;
    }

    private void UpdateTables()
    {
        var tables = Schema?.Tables ?? [];
        var filter = _filter.Trim();
        VisibleTables = [.. tables
            .Where(t => filter.Length == 0 || t.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Take(MaxVisibleTables)];
    }

    private void UpdateStatus()
    {
        Status = _state switch
        {
            SchemaState.NoConnection => _connections.Count == 0
                ? "This world has no SQL connections. Add a SQL Server or PostgreSQL connection first."
                : "Choose a connection, or select one in the explorer.",
            SchemaState.NotLoaded => "Press Load to read the tables from the server.",
            SchemaState.Loading => "Loading…",
            SchemaState.Loaded when Schema is { } schema => Describe(schema),
            _ => _status,
        };
    }

    /// <summary>A table's keys, indexes and links in both directions, one line each.</summary>
    public static IEnumerable<string> DescribeKeys(SqlSchema? schema, SqlTableInfo table)
    {
        if (table.PrimaryKey is { } key)
            yield return $"Primary key: {string.Join(", ", key.Columns)}";
        foreach (var index in table.Indexes)
            yield return $"{(index.IsUnique ? "Unique" : "Index")}: {string.Join(", ", index.Columns)}";
        foreach (var link in schema?.ForeignKeys ?? [])
        {
            if (link.Schema == table.Schema && link.Table == table.Name)
                yield return $"{string.Join(", ", link.Columns)} → {link.TargetSchema}.{link.TargetTable} ({string.Join(", ", link.TargetColumns)})";
            if (link.TargetSchema == table.Schema && link.TargetTable == table.Name)
                yield return $"{string.Join(", ", link.TargetColumns)} ← {link.Schema}.{link.Table} ({string.Join(", ", link.Columns)})";
        }
    }

    private string Describe(SqlSchema schema)
    {
        var tables = schema.Tables.Count(t => !t.IsView);
        var views = schema.Tables.Count - tables;
        var text = $"{tables} table{(tables == 1 ? "" : "s")}, {views} view{(views == 1 ? "" : "s")}";
        if (schema.Truncated)
            text += $" (only the first {SqlConnectionRuntime.MaxSchemaColumns:N0} columns were read)";
        if (_visibleTables.Count == MaxVisibleTables)
            text += $"; showing the first {MaxVisibleTables}, filter to find others";
        return string.Join(" ", schema.Notes.Prepend(text + "."));
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _loading?.Cancel();
        _context.World.Changed -= OnWorldChanged;
        _context.PropertyChanged -= OnContextChanged;
    }
}
