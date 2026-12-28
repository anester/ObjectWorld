using System.ComponentModel;
using System.Runtime.CompilerServices;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>A suggestion as the list shows it.</summary>
public sealed record SuggestionItem(DataMapLink Link, string Reason)
{
    public override string ToString() => $"{Link}\n{Reason}";
}

/// <summary>A map's item as a list shows it, with what is wrong with it here.</summary>
public sealed record MapItem<T>(T Item, string Text, string? Note) where T : notnull
{
    public override string ToString() => Note is null ? Text : $"{Text}\n{Note}";
}

/// <summary>
/// The state of an open data map, without its view. Every change is saved to the file at once, as one undo step. The database is
/// only used after <see cref="ReadTablesAsync"/>, or when its catalog was read before; without it the map can still be edited.
/// </summary>
public sealed class DataMapEditorModel : INotifyPropertyChanged, IDisposable
{
    private readonly IFileContext _file;
    private readonly CancellationTokenSource _closed = new();
    private IReadOnlyList<ConnectionChoice> _connections = [];
    private ObjectId? _connectionId;
    private DataMap? _map;
    private MappedDatabase? _database;
    private SqlSchema? _schema;
    private string? _problem;
    private string _status = "";
    private bool _isError;
    private bool _isBusy;
    private bool _disposed;
    private bool _saving;

    public DataMapEditorModel(IFileContext file)
    {
        _file = file;
        _file.Changed += OnFileChanged;
        if (World is not null)
            World.Changed += OnWorldChanged;
        ReadFile();
        RefreshConnections();
        if (_connections.Count == 1)
            ConnectionId = _connections[0].Id;
        SayHowToBegin();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private WorldRuntime? World => _file.World;

    public IReadOnlyList<ConnectionChoice> Connections { get => _connections; private set => Set(ref _connections, value); }

    /// <summary>The database the map is looked at with. It isn't saved: a map works with any that has the same tables.</summary>
    public ObjectId? ConnectionId
    {
        get => _connectionId;
        set
        {
            if (value is { } id && !_connections.Any(c => c.Id == id))
                value = null;
            if (!Set(ref _connectionId, value))
                return;
            Schema = null;
            // Already read by a panel or another map: nothing is asked of the server.
            if (Connection is { HasCachedSchema: true })
                _ = ReadTablesAsync(again: false);
            SayHowToBegin();
        }
    }

    private SqlConnectionRuntime? Connection => _connectionId is { } id && World is { IsClosed: false } world ? world.GetRuntime<SqlConnectionRuntime>(id) : null;

    /// <summary>The map; null when the file can't be read. Then <see cref="Problem"/> says why, and nothing can be changed.</summary>
    public DataMap? Map => _map;

    public string? Problem => _problem;

    /// <summary>The map laid over the chosen database; null until its tables were read.</summary>
    public MappedDatabase? Database => _database;

    public SqlSchema? Schema
    {
        get => _schema;
        private set
        {
            _schema = value;
            MapChanged();
        }
    }

    public bool IsReadOnly => _file.IsReadOnly || _map is null;
    public string Status { get => _status; private set => Set(ref _status, value); }
    public bool IsError { get => _isError; private set => Set(ref _isError, value); }
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }

    /// <summary>Changes the map and saves it. False when it was refused; the status says why.</summary>
    public bool Edit(Func<DataMap, DataMap> change)
    {
        if (_map is null || _file.IsReadOnly)
        {
            Say($"'{_file.Name}' can't be changed.", isError: true);
            return false;
        }
        var before = _map;
        var after = change(before);
        if (ReferenceEquals(after, before))
            return true;
        if (after.Check() is { } problem)
        {
            Say($"Not changed: {problem}.", isError: true);
            return false;
        }
        var bytes = after.Write();
        if (bytes.Length > DataMap.MaxBytes)
        {
            Say("Not changed: the map would be too large.", isError: true);
            return false;
        }
        _saving = true;
        try
        {
            if (!_file.Save(bytes, out var error))
            {
                Say(error ?? "The change was refused.", isError: true);
                return false;
            }
        }
        finally { _saving = false; }
        _map = after;
        MapChanged();
        if (IsError)
            Say("", isError: false);
        return true;
    }

    /// <summary>Reads the catalog of the chosen connection.</summary>
    public async Task ReadTablesAsync(bool again = true)
    {
        if (Connection is not { } connection || _disposed)
            return;
        var id = _connectionId;
        IsBusy = true;
        Say("Reading the tables…", isError: false);
        try
        {
            var schema = await Task.Run(() => again && connection.IsTrusted ? connection.GetSchemaAsync(_closed.Token) : connection.GetCachedSchemaAsync(_closed.Token), _closed.Token);
            if (_disposed || _connectionId != id)
                return;
            Schema = schema;
            var off = Database?.Problems.Count(p => p.IsOff) ?? 0;
            Say(string.Join(" ", schema.Notes.Prepend($"{schema.Tables.Count:N0} tables and views in this database."
                + (off == 0 ? "" : $" {off} thing{(off == 1 ? "" : "s")} of the map can't be used here; each says why."))), isError: false);
        }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_disposed && _connectionId == id)
                Say(ex.Message, isError: true);
        }
        finally
        {
            if (_connectionId == id)
                IsBusy = false;
        }
    }

    // Lists

    public IReadOnlyList<MapItem<DataMapTable>> Tables(string search) =>
        Items(_map?.Tables, t => t.Title is null ? t.Table.ToString() : $"{t.Title} ({t.Table})", search, t => _database?.Find(t.Table) is { Key.Count: 0 } ? "No key: rows can't be opened. Choose key columns." : null);

    /// <summary>The links of the map, and the foreign keys that are used without being in it.</summary>
    public IReadOnlyList<MapItem<DataMapLink>> Links(string search)
    {
        IEnumerable<DataMapLink>? links = _map?.Links;
        if (_database is not null)
            links = _map!.Links.Concat(_database.Links.Select(l => l.Map).Where(l => _map.FindLink(l.Id) is null));
        return Items(links, l => $"{l} · {OriginText(l.Origin)}", search, l => _database?.FindLink(l.Id)?.SlowReason);
    }

    public IReadOnlyList<MapItem<DataMapStart>> Starts(string search) => Items(_map?.Starts, s => $"{s.Name} ({s.Table.Name})", search, _ => null);

    public IReadOnlyList<MapItem<DataMapSection>> Sections(string search) =>
        Items(_map?.Sections, s => $"{s.Table.Name}: {(string.IsNullOrWhiteSpace(s.Tab) ? "" : s.Tab + " / ")}{s.Name}", search, _ => null);

    public static string OriginText(DataMapLinkOrigin origin) => origin switch
    {
        DataMapLinkOrigin.Declared => "declared by the database",
        DataMapLinkOrigin.Added => "added",
        _ => "suggested, accepted",
    };

    private IReadOnlyList<MapItem<T>> Items<T>(IEnumerable<T>? items, Func<T, string> text, string search, Func<T, string?> note) where T : class
    {
        var problems = _database?.Problems.Where(p => p.Item is T).ToLookup(p => p.Item, p => p.Text, ReferenceEqualityComparer.Instance);
        search = search.Trim();
        return [.. (items ?? []).Select(i => (Item: i, Text: text(i))).Where(i => search.Length == 0 || i.Text.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Select(i => new MapItem<T>(i.Item, i.Text, problems is not null && problems.Contains(i.Item) ? string.Join(" ", problems[i.Item]) : note(i.Item)))];
    }

    /// <summary>A table's columns: those the database has, and those the map names.</summary>
    public IReadOnlyList<string> ColumnsOf(DataMapTableRef table)
    {
        var info = _database?.Find(table)?.Info;
        var named = _map?.Find(table) is { } t ? t.First.Concat(t.Label).Concat(t.Key).Concat(t.Hidden).Distinct(StringComparer.Ordinal) : [];
        return info is null ? [.. named] : [.. info.Columns.Select(c => c.Name), .. named.Where(n => MappedDatabase.FindColumn(info, n) is null)];
    }

    // Tables

    /// <summary>Tables that can be added: by name, or those around one of them.</summary>
    public IReadOnlyList<RelatedTable> TablesToAdd(string search, SqlTableInfo? around = null, int steps = 1)
    {
        if (_schema is null || Connection is not { } connection)
            return [];
        if (around is not null)
            return DataMapEditing.Related(_schema, connection.Dialect, around, steps);
        search = search.Trim();
        return [.. _schema.Tables.Where(t => search.Length == 0 || t.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase)).Select(t => new RelatedTable(t, 0, null))];
    }

    public bool AddTables(IEnumerable<SqlTableInfo> tables) =>
        Connection is { } connection && Edit(m => DataMapEditing.AddTables(m, connection.Dialect, tables));

    public bool Change(DataMapTable old, DataMapTable changed) => Edit(m => m with { Tables = Replace(m.Tables, old, changed) });

    public bool Remove(DataMapTable table) => Edit(m => DataMapEditing.RemoveTable(m, table.Table));

    // Links

    public IReadOnlyList<SuggestionItem> Suggestions() =>
        _database is null ? [] : [.. DataMapEditing.Suggest(_database).Select(s => new SuggestionItem(s.Link, s.Reason))];

    public bool Accept(IEnumerable<SuggestionItem> suggestions) => Edit(m => DataMapEditing.AddLinks(m, suggestions.Select(s => s.Link)));

    public bool Dismiss(IEnumerable<SuggestionItem> suggestions) => Edit(m => DataMapEditing.Dismiss(m, suggestions.Select(s => s.Link)));

    public bool AddLink(DataMapTableRef from, IReadOnlyList<string> fromColumns, DataMapTableRef to, IReadOnlyList<string> toColumns, IReadOnlyList<DataMapCondition> conditions)
    {
        if (fromColumns.Count == 0 || fromColumns.Count != toColumns.Count || fromColumns.Concat(toColumns).Any(string.IsNullOrWhiteSpace))
        {
            Say("Choose a column on both sides.", isError: true);
            return false;
        }
        var used = Links("").Select(l => l.Item.Id).ToHashSet(StringComparer.Ordinal);
        var link = new DataMapLink(DataMap.FreeLinkId(used, from, fromColumns, to), from, fromColumns, to, toColumns) { Conditions = conditions };
        if (Links("").Any(l => l.Item.Signature == link.Signature))
        {
            Say("This link is there already.", isError: true);
            return false;
        }
        return Edit(m => DataMapEditing.AddLinks(m, [link]));
    }

    /// <summary>A foreign key that isn't in the map yet comes into it with its first change.</summary>
    public bool Change(DataMapLink old, DataMapLink changed) =>
        Edit(m => m.FindLink(old.Id) is null ? m with { Links = [.. m.Links, changed] } : m with { Links = Replace(m.Links, old, changed) });

    public bool Remove(DataMapLink link) => Edit(m => DataMapEditing.RemoveLink(m, link));

    /// <summary>Looks up a sample of the link's values, and says how many are found.</summary>
    public async Task<string> CheckAsync(DataMapLink link)
    {
        if (Connection is not { } connection || _database?.FindLink(link.Id) is not { } mapped)
            return "Read the tables of a connection first.";
        try
        {
            return DataMapEditing.DescribeCheck(await Task.Run(() => connection.SelectAsync(DataMapEditing.CheckQuery(mapped), _closed.Token), _closed.Token)) + ".";
        }
        catch (Exception ex)
        {
            return _closed.IsCancellationRequested ? "" : $"Couldn't check: {ex.Message}";
        }
    }

    // Starting points and sections

    public IReadOnlyList<DataMapStart> ReadyStarts(DataMapTableRef table) => _database?.Find(table) is { } mapped ? DataMapEditing.ReadyStarts(mapped) : [];

    public bool Add(DataMapStart start) => Edit(m => m with { Starts = [.. m.Starts, start] });

    public bool Change(DataMapStart old, DataMapStart changed) => Edit(m => m with { Starts = Replace(m.Starts, old, changed) });

    public bool Remove(DataMapStart start) => Edit(m => m with { Starts = [.. m.Starts.Where(s => !ReferenceEquals(s, start))] });

    public bool Change(DataMapSection old, DataMapSection changed) => Edit(m => m with { Sections = Replace(m.Sections, old, changed) });

    public bool Remove(DataMapSection section) => Edit(m => m with { Sections = [.. m.Sections.Where(s => !ReferenceEquals(s, section))] });

    /// <summary>Moves a section before or after its neighbour of the same table.</summary>
    public bool Move(DataMapSection section, int by) => Edit(m =>
    {
        var all = m.Sections.ToList();
        var at = all.FindIndex(s => ReferenceEquals(s, section));
        var to = at;
        do to += by; while (to >= 0 && to < all.Count && all[to].Table != section.Table);
        if (at < 0 || to < 0 || to >= all.Count)
            return m;
        (all[at], all[to]) = (all[to], all[at]);
        return m with { Sections = all };
    });

    /// <summary>The way a section goes, for people: "Orders › Order shipments › Shipments".</summary>
    public string Describe(DataMapSection section)
    {
        if (section.Sql is not null)
            return "Its own query.";
        var names = new List<string> { _map?.Find(section.Table)?.DisplayTitle ?? section.Table.Name };
        foreach (var step in section.Path)
            names.Add(Links("").FirstOrDefault(l => l.Item.Id == step.Link)?.Item is { } link ? TitleOf(step.Back ? link.From : link.To) : $"({step.Link})");
        return string.Join(" › ", names);

        string TitleOf(DataMapTableRef table) => _map?.Find(table)?.DisplayTitle ?? table.Name;
    }

    private static IReadOnlyList<T> Replace<T>(IReadOnlyList<T> all, T old, T changed) where T : class => [.. all.Select(x => ReferenceEquals(x, old) ? changed : x)];

    private void ReadFile()
    {
        var before = _map;
        try
        {
            if (_file.Size > DataMap.MaxBytes)
                (_map, _problem) = (null, $"'{_file.Name}' is too large for a data map.");
            else
            {
                using var stream = _file.OpenRead();
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                // The same as we have: our own change, or only the name or the read-only mark is another.
                if (before is null || !copy.ToArray().AsSpan().SequenceEqual(before.Write()))
                    (_map, _problem) = (DataMap.Read(copy.ToArray(), out var error), error);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            (_map, _problem) = (null, ex.Message);
        }
        MapChanged();
    }

    private void MapChanged()
    {
        _database = _map is not null && _schema is not null && Connection is { } connection ? new MappedDatabase(_map, _schema, connection.Dialect) : null;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Map)));
    }

    private void OnFileChanged(object? sender, EventArgs e)
    {
        if (!_saving)
            ReadFile();
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind is WorldChangeKind.Created or WorldChangeKind.Deleted or WorldChangeKind.Renamed)
            RefreshConnections();
    }

    private void RefreshConnections()
    {
        var found = World is null ? [] : SchemaBrowserModel.FindConnections(World);
        if (!found.SequenceEqual(_connections))
            Connections = found;
        if (_connectionId is { } id && !found.Any(c => c.Id == id))
            ConnectionId = null;
    }

    private void SayHowToBegin()
    {
        if (_problem is not null || _isBusy || _schema is not null)
            return;
        Say(_connections.Count == 0 ? "This world has no SQL connection. The map can be edited, but tables can only be added with one."
            : _connectionId is null ? "Choose a connection to see its tables."
            : "Press Read tables to compare the map with the database.", isError: false);
    }

    private void Say(string text, bool isError) => (IsError, Status) = (isError, text);

    private bool Set<T>(ref T field, T value, [CallerMemberName] string name = "")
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
        _closed.Cancel();
        _file.Changed -= OnFileChanged;
        if (World is not null)
            World.Changed -= OnWorldChanged;
    }
}
