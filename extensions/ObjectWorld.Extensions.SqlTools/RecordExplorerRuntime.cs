using System.Text.RegularExpressions;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

public enum SectionState { NotLoaded, Loading, Loaded, Failed }

/// <summary>One section of an open record: it loads, fails and is cancelled by itself.</summary>
public sealed class ExplorerSection(DataMapSection definition, bool isSaved)
{
    internal CancellationTokenSource? Loading;

    public DataMapSection Definition { get; } = definition;

    /// <summary>In the map, and not only there because of a link.</summary>
    public bool IsSaved { get; } = isSaved;

    public SectionState State { get; internal set; }
    public RecordRows? Rows { get; internal set; }
    public string? Error { get; internal set; }

    /// <summary>"12", "1,000+" while it is counted, or "many" when counting took too long; null before it was loaded.</summary>
    public string? Count { get; internal set; }
}

/// <summary>A record as it is shown, with where it was read.</summary>
public sealed record ExplorerRecord(RecordRow Row, string Connection, IReadOnlyList<ExplorerSection> Sections)
{
    public RecordKey Key => Row.Key!;
    public string Title => $"{Row.Table!.Title} {Row.DisplayLabel}";
}

/// <param name="NotFound">Values of a pasted list that found nothing.</param>
public sealed record ExplorerFound(string Title, RecordRows Rows, IReadOnlyList<string> NotFound);

public sealed record RecentLookup(string Start, IReadOnlyDictionary<string, string> Values)
{
    public override string ToString() => $"{Start}: {string.Join(", ", Values.Values.Where(v => v.Length > 0).Select(v => v.ReplaceLineEndings(" ")))}";
}

/// <param name="Count">Null while it isn't known: it is looked up, was too slow or failed.</param>
public sealed record FoundPlace(ValuePlace Place, long? Count, string? Problem);

/// <summary>
/// What a Record explorer knows and does (Spec 44 §4). Everything about rows lives here, in memory: only <c>table</c>,
/// <c>key</c> and <c>row</c> are given to the world, as runtime-only properties that are never saved.
/// Methods may be called from any thread; <see cref="Changed"/> is raised on any thread.
/// </summary>
public sealed partial class RecordExplorerRuntime(ObjectRuntimeContext context) : ObjectRuntime(context)
{
    public const int MaxFound = 100;
    public const int SectionRows = RecordSnapshot.MaxRows;
    public const int MaxSnapshots = 20;
    private const int CountSeconds = 5;
    private const int MaxRecent = 20;

    private readonly Lock _gate = new();
    private readonly List<(RecordKey Key, string Title)> _trail = [];
    private readonly List<RecentLookup> _recent = [];
    private readonly List<RecordSnapshot> _snapshots = [];
    private int _at = -1;
    private readonly DataMapReader _reader = new(context, "explorer");
    private DataMapSources? _sources => _reader.Current;
    private CancellationTokenSource? _work;
    private CancellationTokenSource? _finding;

    public event Action? Changed;

    public MappedDatabase? Database => _sources?.Queries.Database;
    public RecordQueries? Queries => _sources?.Queries;
    public string ConnectionName => _sources?.ConnectionName ?? "";
    public bool IsBusy { get; private set; }
    public string Status { get; private set; } = "";
    public bool IsError { get; private set; }
    public ExplorerRecord? Record { get; private set; }

    /// <summary>A second record next to the first.</summary>
    public ExplorerRecord? Beside { get; private set; }

    /// <summary>Several rows to choose from.</summary>
    public ExplorerFound? Found { get; private set; }

    /// <summary>What finding a value has given until now; null when nothing was looked for.</summary>
    public IReadOnlyList<FoundPlace>? Places { get; private set; }
    public bool IsFinding { get; private set; }
    public RecordComparison? Comparison { get; private set; }

    public IReadOnlyList<(RecordKey Key, string Title)> Trail { get { lock (_gate) return [.. _trail]; } }
    public int TrailPosition => _at;
    public bool CanGoBack => _at > 0;
    public bool CanGoForward => _at < _trail.Count - 1;
    public IReadOnlyList<RecentLookup> Recent { get { lock (_gate) return [.. _recent]; } }
    public IReadOnlyList<RecordSnapshot> Snapshots { get { lock (_gate) return [.. _snapshots]; } }

    /// <summary>The last lookup, to do again on another connection.</summary>
    public RecentLookup? LastLookup { get; private set; }

    private ObjectSnapshot Snapshot => Context.World.GetSnapshot(Context.Id);

    // Sources

    /// <summary>Reads the map and the catalog, when they aren't there yet or are others now.</summary>
    public Task<bool> PrepareAsync() => WorkAsync("Reading the tables…", async ct =>
    {
        await SourcesAsync(ct).ConfigureAwait(false);
        Say("");
    });

    /// <summary>Whether the map or the connection is another than the one shown.</summary>
    public bool IsOutdated
    {
        get => _reader.IsOutdated;
    }

    private async Task<DataMapSources> SourcesAsync(CancellationToken cancellationToken)
    {
        var before = _sources;
        var sources = await _reader.GetAsync(cancellationToken).ConfigureAwait(false);
        if (before is not null && before.ConnectionId != sources.ConnectionId)
            Clear();
        return sources;
    }

    /// <summary>What a drop-down offers: the value's text and its label.</summary>
    public async Task<IReadOnlyList<(string Value, string Label)>> ChoicesAsync(DataMapChoices choices)
    {
        var sources = await SourcesAsync(Context.WorldClosing).ConfigureAwait(false);
        var rows = await sources.Connection.SelectAsync(sources.Queries.Choices(choices), Context.WorldClosing).ConfigureAwait(false);
        return [.. Enumerable.Range(0, rows.Rows.Count).Select(r => (rows.Exact(r, 0)?.Text ?? "", rows.Exact(r, 1)?.Text ?? "")).Where(c => c.Item1.Length > 0)];
    }

    // Looking up

    /// <summary>Begins an investigation. One row is opened; several are listed.</summary>
    /// <param name="start">A starting point's name; null or empty for the object's own, or the first.</param>
    /// <param name="values">The text of each box. In the only box of a starting point, each line is a value of its own.</param>
    /// <returns>Whether anything was found.</returns>
    public async Task<bool> OpenAsync(string? start, IReadOnlyDictionary<string, string> values)
    {
        var found = false;
        await WorkAsync("Looking up…", async ct =>
        {
            var sources = await SourcesAsync(ct).ConfigureAwait(false);
            var chosen = FindStart(sources, start);
            Remember(new RecentLookup(chosen.Name, values));
            var lists = values.ToDictionary(v => v.Key, v => (IReadOnlyList<string>)(chosen.Boxes.Count == 1 ? v.Value.ReplaceLineEndings("\n").Split('\n') : [v.Value]), StringComparer.Ordinal);
            var asked = lists.Values.SelectMany(v => v).Select(v => v.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            var isList = chosen.Boxes.Count == 1 && asked.Count > 1;
            if (isList && asked.Count > MaxFound)
                throw new ExplorerException($"A list can have {MaxFound} values at most, and this has {asked.Count}.");

            var (rows, missing) = chosen.Sql is null ? await ByColumnsAsync(sources, chosen, lists, asked, isList, ct).ConfigureAwait(false) : await ByQueryAsync(sources, chosen, lists, asked, isList, ct).ConfigureAwait(false);
            found = rows.Rows.Count > 0;
            var table = sources.Queries.Database.Find(chosen.Table)!;
            if (!found)
            {
                Found = null;
                var what = string.Join(", ", chosen.Boxes.Select(b => (b.DisplayLabel, Value: values.GetValueOrDefault(b.Name, "").Trim())).Where(b => b.Value.Length > 0).Select(b => $"{b.DisplayLabel} '{Short(b.Value)}'"));
                Say($"No {table.Title} with {what} in {sources.ConnectionName}.", isError: true);
                Raise(RecordExplorerObject.NotFound, ("startingPoint", chosen.Name));
            }
            else if (rows.Rows.Count == 1 && missing.Count == 0 && rows.Rows[0].Key is { } key)
            {
                Found = null;
                await ShowAsync(sources, key, isNew: true, ct).ConfigureAwait(false);
            }
            else
            {
                Found = new ExplorerFound(chosen.Name, rows, missing);
                Say((rows.Truncated ? $"More than {rows.Rows.Count} rows" : $"{rows.Rows.Count} row{(rows.Rows.Count == 1 ? "" : "s")}") + (missing.Count == 0 ? ". Choose one." : $"; not found: {string.Join(", ", missing.Select(Short))}."));
            }
        }).ConfigureAwait(false);
        return found;
    }

    private DataMapStart FindStart(DataMapSources sources, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            name = Snapshot.GetProperty("startingPoint").AsString();
        var starts = sources.Queries.Database.Starts;
        if (name.Length > 0)
            return starts.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new ExplorerException($"The map has no starting point '{name}' that works with this database.");
        return starts.FirstOrDefault() ?? throw new ExplorerException("The map has no starting point that works with this database. Add one in the map.");
    }

    private static async Task<(RecordRows, IReadOnlyList<string>)> ByColumnsAsync(
        DataMapSources sources, DataMapStart start, Dictionary<string, IReadOnlyList<string>> values, List<string> asked, bool isList, CancellationToken cancellationToken)
    {
        var query = sources.Queries.Lookup(start, values, isList ? MaxFound * 5 : MaxFound);
        var rows = query.Read(await sources.Connection.SelectAsync(query.Select, cancellationToken).ConfigureAwait(false));
        if (!isList)
            return (rows, []);
        // In the order of the list. The database may compare without regard to capitals or spaces at the end.
        var column = sources.Queries.Database.Find(start.Table)!.Column(start.Boxes[0].Name)!;
        var wanted = asked.Select(a => SqlExactValue.Parse(sources.Connection.Dialect, column, a).Text.TrimEnd()).ToList();
        int Place(RecordRow row)
        {
            var text = row.Cells.FirstOrDefault(c => c.Column == column)?.Text.TrimEnd() ?? "";
            var exact = wanted.IndexOf(text);
            return exact >= 0 ? exact : wanted.FindIndex(w => string.Equals(w, text, StringComparison.OrdinalIgnoreCase));
        }
        if (rows.Rows.All(r => r.Cells.All(c => c.Column != column)))
            return (rows, []); // the column is hidden
        var places = rows.Rows.Select(Place).ToHashSet();
        return (rows with { Rows = [.. rows.Rows.OrderBy(Place)] }, [.. asked.Where((_, i) => !places.Contains(i))]);
    }

    private static async Task<(RecordRows, IReadOnlyList<string>)> ByQueryAsync(
        DataMapSources sources, DataMapStart start, Dictionary<string, IReadOnlyList<string>> values, List<string> asked, bool isList, CancellationToken cancellationToken)
    {
        var keys = new List<RecordKey>();
        var missing = new List<string>();
        var truncated = false;
        foreach (var one in isList ? asked.Select(a => (string?)a) : [null])
        {
            var each = one is null ? values : new Dictionary<string, IReadOnlyList<string>> { [start.Boxes[0].Name] = [one] };
            var rows = await sources.Connection.ReadTextAsync(start.Sql!, sources.Queries.Parameters(start, each), MaxFound, cancellationToken).ConfigureAwait(false);
            var found = sources.Queries.KeysOf(start.Table, rows);
            truncated |= rows.Truncated;
            keys.AddRange(found);
            if (found.Count == 0 && one is not null)
                missing.Add(one);
        }
        keys = [.. keys.Distinct()];
        truncated |= keys.Count > MaxFound;
        keys = [.. keys.Take(MaxFound)];
        if (keys.Count == 0)
            return (new([], false), missing);

        var records = new List<RecordRow>();
        if (keys[0].Values.Count == 1)
        {
            var query = sources.Queries.Records(keys);
            records.AddRange(query.Read(await sources.Connection.SelectAsync(query.Select, cancellationToken).ConfigureAwait(false)).Rows);
        }
        else
        {
            foreach (var key in keys)
            {
                var query = sources.Queries.Record(key);
                records.AddRange(query.Read(await sources.Connection.SelectAsync(query.Select, cancellationToken).ConfigureAwait(false)).Rows);
            }
        }
        return (new(records, truncated), missing);
    }

    private void Remember(RecentLookup lookup)
    {
        lock (_gate)
        {
            LastLookup = lookup;
            _recent.RemoveAll(r => r.ToString() == lookup.ToString());
            _recent.Insert(0, lookup);
            if (_recent.Count > MaxRecent)
                _recent.RemoveAt(MaxRecent);
        }
    }

    // Records

    /// <summary>Opens a row by its key, given as texts.</summary>
    /// <param name="table">The table's name, with or without its schema, or its friendly name.</param>
    public async Task<bool> OpenRecordAsync(string table, IReadOnlyList<string> key)
    {
        var opened = false;
        await WorkAsync("Opening…", async ct =>
        {
            var sources = await SourcesAsync(ct).ConfigureAwait(false);
            var matches = sources.Queries.Database.Tables.Where(t => new[] { t.Map.Table.ToString(), t.Info.DisplayName, t.Map.Table.Name, t.Title }.Contains(table, StringComparer.OrdinalIgnoreCase)).ToList();
            if (matches.Count != 1)
                throw new ExplorerException(matches.Count == 0 ? $"The map has no table '{table}' that this database has." : $"Several tables are called '{table}': write it with its schema.");
            opened = await ShowAsync(sources, sources.Queries.ParseKey(matches[0].Map.Table, key), isNew: true, ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return opened;
    }

    public Task<bool> OpenRecordAsync(RecordKey key) => WorkAsync("Opening…", async ct => await ShowAsync(await SourcesAsync(ct).ConfigureAwait(false), key, isNew: true, ct).ConfigureAwait(false));

    public Task<bool> OpenBesideAsync(RecordKey key) => WorkAsync("Opening…", async ct =>
    {
        var sources = await SourcesAsync(ct).ConfigureAwait(false);
        if (await ReadAsync(sources, key, ct).ConfigureAwait(false) is { } record)
        {
            Beside = record;
            Say("");
            LoadAllIfWanted(record, sources);
        }
        else
            Say($"{key} isn't in {sources.ConnectionName}.", isError: true);
    });

    public void CloseBeside()
    {
        CancelSections(Beside);
        Beside = null;
        Changed?.Invoke();
    }

    public Task<bool> BackAsync() => GoAsync(_at - 1);
    public Task<bool> ForwardAsync() => GoAsync(_at + 1);

    /// <summary>Goes to a place on the trail.</summary>
    public Task<bool> GoAsync(int place)
    {
        RecordKey key;
        lock (_gate)
        {
            if (place < 0 || place >= _trail.Count)
                return Task.FromResult(false);
            key = _trail[place].Key;
        }
        return WorkAsync("Opening…", async ct =>
        {
            if (await ShowAsync(await SourcesAsync(ct).ConfigureAwait(false), key, isNew: false, ct).ConfigureAwait(false))
                _at = place;
        });
    }

    /// <summary>Reads the record again, and the sections that were open.</summary>
    public Task<bool> RefreshAsync()
    {
        if (Record is not { } record)
            return PrepareAsync();
        var open = record.Sections.Where(s => s.State != SectionState.NotLoaded).Select(s => s.Definition.Name).ToHashSet(StringComparer.Ordinal);
        return WorkAsync("Reading again…", async ct =>
        {
            var sources = await SourcesAsync(ct).ConfigureAwait(false);
            if (await ShowAsync(sources, record.Key, isNew: false, ct).ConfigureAwait(false))
                foreach (var section in Record!.Sections.Where(s => open.Contains(s.Definition.Name) && s.State == SectionState.NotLoaded))
                    _ = LoadAsync(section);
        });
    }

    private async Task<bool> ShowAsync(DataMapSources sources, RecordKey key, bool isNew, CancellationToken cancellationToken)
    {
        if (await ReadAsync(sources, key, cancellationToken).ConfigureAwait(false) is not { } record)
        {
            Say($"{key} isn't in {sources.ConnectionName}.", isError: true);
            Raise(RecordExplorerObject.NotFound, ("table", key.Table.ToString()));
            return false;
        }
        cancellationToken.ThrowIfCancellationRequested();
        CancelSections(Record);
        Record = record;
        Comparison = null;
        lock (_gate)
        {
            if (isNew && !(_at >= 0 && _trail[_at].Key.Equals(key)))
            {
                _trail.RemoveRange(_at + 1, _trail.Count - _at - 1);
                _trail.Add((key, record.Title));
                _at = _trail.Count - 1;
            }
        }
        Say("");
        Publish(record);
        TellFollowers();
        Raise(RecordExplorerObject.RecordOpened, ("table", key.Table.ToString()), ("key", key.Text));
        LoadAllIfWanted(record, sources);
        return true;
    }

    private async Task<ExplorerRecord?> ReadAsync(DataMapSources sources, RecordKey key, CancellationToken cancellationToken)
    {
        var query = sources.Queries.Record(key);
        var rows = query.Read(await sources.Connection.SelectAsync(query.Select, cancellationToken).ConfigureAwait(false));
        return rows.Rows.Count == 0 ? null : new ExplorerRecord(rows.Rows[0], sources.ConnectionName, SectionsOf(sources, key.Table));
    }

    /// <summary>The map's sections for a table, then one for each link they don't already show.</summary>
    private IReadOnlyList<ExplorerSection> SectionsOf(DataMapSources sources, DataMapTableRef table)
    {
        var all = AllSectionsOf(sources, table);
        var wanted = Snapshot.GetProperty("sections").AsString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return [.. wanted.Length == 0 ? all : wanted.SelectMany(w => all.Where(s => string.Equals(s.Definition.Name, w, StringComparison.OrdinalIgnoreCase))).Distinct()];
    }

    internal static IReadOnlyList<ExplorerSection> AllSectionsOf(DataMapSources sources, DataMapTableRef table)
    {
        var database = sources.Queries.Database;
        var saved = database.Sections.Where(s => s.Table == table).ToList();
        var paths = saved.Select(PathText).ToHashSet(StringComparer.Ordinal);
        return [.. saved.Select(s => new ExplorerSection(s, true)),
            .. sources.Queries.AutomaticSections(database.Find(table)!).Where(s => !paths.Contains(PathText(s))).Select(s => new ExplorerSection(s, false))];
        static string PathText(DataMapSection s) => s.Sql ?? string.Join('\n', s.Path.Select(p => $"{p.Link} {p.Back}"));
    }

    private void Publish(ExplorerRecord? record)
    {
        try
        {
            Context.World.Invoke(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue>
            {
                ["table"] = WorldValue.Of(record?.Key.Table.ToString() ?? ""),
                ["key"] = WorldValue.Of(record?.Key.Text ?? ""),
                ["row"] = record is null ? WorldValue.Null : WorldValue.Map(record.Row.Cells.GroupBy(c => c.Column.Name).Select(g => KeyValuePair.Create(g.Key, ToWorld(g.First())))),
            }));
        }
        catch (WorldException) when (Context.World.IsClosed || !Context.World.Contains(Context.Id))
        {
            // The object went away while the record was read.
        }

        WorldValue ToWorld(RecordCell cell) => cell.Value is null ? WorldValue.Null : _sources!.Connection.Dialect.ToWorldValue(cell.Value.Value);
    }

    // Sections

    private void LoadAllIfWanted(ExplorerRecord record, DataMapSources sources)
    {
        if (!Snapshot.GetProperty("loadAll").AsBool())
            return;
        if (sources.Connection.IsProduction && !_mayLoadAll.Contains(sources.ConnectionId))
        {
            Question = new($"{sources.ConnectionName} is marked production. Load all {record.Sections.Count} sections with every record?", "Load all", () =>
            {
                _mayLoadAll.Add(sources.ConnectionId);
                Load();
            });
            Changed?.Invoke();
            return;
        }
        Load();

        void Load()
        {
            foreach (var section in record.Sections.Where(s => s.State == SectionState.NotLoaded))
                _ = LoadAsync(section, sources, record);
        }
    }

    /// <summary>Loads a section of the record, or of the one beside it.</summary>
    public Task LoadAsync(ExplorerSection section) =>
        _sources is { } sources && RecordOf(section) is { } record ? LoadAsync(section, sources, record) : Task.CompletedTask;

    private ExplorerRecord? RecordOf(ExplorerSection section) =>
        Record?.Sections.Contains(section) == true ? Record : Beside?.Sections.Contains(section) == true ? Beside : null;

    private async Task LoadAsync(ExplorerSection section, DataMapSources sources, ExplorerRecord record)
    {
        section.Loading?.Cancel();
        using var loading = section.Loading = CancellationTokenSource.CreateLinkedTokenSource(Context.WorldClosing);
        (section.State, section.Error) = (SectionState.Loading, null);
        Changed?.Invoke();
        try
        {
            var rows = await Task.Run(() => SectionRowsAsync(sources, section.Definition, record.Key, loading.Token), loading.Token).ConfigureAwait(false);
            if (section.Loading != loading)
                return;
            (section.Rows, section.State) = (rows, SectionState.Loaded);
            section.Count = rows.Truncated ? $"{rows.Rows.Count:N0}+" : rows.Rows.Sum(r => r.Times).ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
            Changed?.Invoke();
            if (rows.Truncated && section.Definition.Sql is null)
            {
                section.Count = await CountAsync(sources, sources.Queries.Section(record.Key, section.Definition, 1).CountSelect, loading.Token).ConfigureAwait(false);
                Changed?.Invoke();
            }
        }
        catch (Exception ex) when (section.Loading == loading)
        {
            (section.State, section.Error) = (SectionState.Failed, loading.IsCancellationRequested ? "Cancelled." : ex.Message);
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // Another load has taken its place, and says how it went.
        }
        finally
        {
            if (section.Loading == loading)
                section.Loading = null;
        }
    }

    private static async Task<RecordRows> SectionRowsAsync(DataMapSources sources, DataMapSection section, RecordKey key, CancellationToken cancellationToken)
    {
        if (section.Sql is { } sql)
            return RecordQueries.ReadText(await sources.Connection.ReadTextAsync(sql, sources.Queries.Parameters(key), SectionRows, cancellationToken).ConfigureAwait(false));
        var query = sources.Queries.Section(key, section, SectionRows);
        return query.Read(await sources.Connection.SelectAsync(query.Select, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The number of rows, or "many" when the server needs too long to count them.</summary>
    private static async Task<string> CountAsync(DataMapSources sources, SqlSelect count, CancellationToken cancellationToken)
    {
        try
        {
            var rows = await sources.Connection.SelectAsync(count, cancellationToken, CountSeconds).ConfigureAwait(false);
            return ((long)rows.Rows[0][0]!).ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return "many";
        }
    }

    public static void Cancel(ExplorerSection section) => section.Loading?.Cancel();

    private static void CancelSections(ExplorerRecord? record)
    {
        foreach (var section in record?.Sections ?? [])
            section.Loading?.Cancel();
    }

    /// <summary>The statement of the record, with its values, to paste into a query tool.</summary>
    public string ScriptOf(ExplorerRecord record) => _sources is not { } s ? "" : s.Queries.Record(record.Key).Select.ToScript(s.Connection.Dialect);

    /// <summary>The statement of a section, with its values.</summary>
    public string ScriptOf(ExplorerSection section)
    {
        if (_sources is not { } s || RecordOf(section) is not { } record)
            return "";
        if (section.Definition.Sql is not { } sql)
            return s.Queries.Section(record.Key, section.Definition, SectionRows).Select.ToScript(s.Connection.Dialect);
        return string.Join("\n", s.Queries.Parameters(record.Key).Select(p => $"-- {s.Connection.Dialect.ParameterPrefix}{p.Name} = {s.Connection.Dialect.Literal(p.Column, p.Value!)}").Append(sql));
    }

    /// <summary>What a query object needs to show the record or a section: its text and the names of its parameters, without the values.</summary>
    public (ObjectId Connection, string TypeKey, string Name, string Sql, IReadOnlyList<string> Parameters)? QueryOf(ExplorerRecord record, ExplorerSection? section)
    {
        if (_sources is not { } s)
            return null;
        var name = section is null ? record.Row.Table!.Title : $"{record.Row.Table!.Title}: {section.Definition.Name}";
        var prefix = s.Connection.Dialect.ParameterPrefix;
        if (section?.Definition.Sql is { } own)
            return (s.ConnectionId, s.Connection.QueryTypeKey, name, own, [.. s.Queries.Parameters(record.Key).Select(p => p.Name)]);
        var (sql, parameters) = (section is null ? s.Queries.Record(record.Key) : s.Queries.Section(record.Key, section.Definition, SectionRows)).Select.ToQuery(s.Connection.Dialect);
        return (s.ConnectionId, s.Connection.QueryTypeKey, name, sql, [.. parameters.Select(p => p.Name[prefix.Length..])]);
    }

    // Finding a value

    /// <summary>
    /// Counts the rows with a value, a few places at a time, those with an index first. Places without an index are only listed
    /// unless they are asked for.
    /// </summary>
    public Task FindAsync(string text, IReadOnlyCollection<DataMapTableRef>? tables = null, bool withoutIndex = false)
    {
        if (!withoutIndex || _sources?.Connection.IsProduction == false)
            return FindNowAsync(text, tables, withoutIndex);
        return AskAndFindAsync();

        async Task AskAndFindAsync()
        {
            if (_sources is null && !await PrepareAsync().ConfigureAwait(false))
                return;
            if (_sources is { Connection.IsProduction: true } sources)
            {
                Question = new($"{sources.ConnectionName} is marked production. Search columns without an index too? The server reads whole tables for that.", "Search them", () => _ = FindNowAsync(text, tables, true));
                Changed?.Invoke();
            }
            else
                await FindNowAsync(text, tables, true).ConfigureAwait(false);
        }
    }

    private async Task FindNowAsync(string text, IReadOnlyCollection<DataMapTableRef>? tables, bool withoutIndex)
    {
        _finding?.Cancel();
        using var finding = _finding = CancellationTokenSource.CreateLinkedTokenSource(Context.WorldClosing);
        IsFinding = true;
        Places = [];
        Changed?.Invoke();
        try
        {
            var sources = await Task.Run(() => SourcesAsync(finding.Token), finding.Token).ConfigureAwait(false);
            var database = sources.Queries.Database;
            var places = sources.Queries.Places(text, tables is null ? null : database.Tables.Where(t => tables.Contains(t.Map.Table)));
            var results = places.Select(p => new FoundPlace(p, null, p.IsIndexed || withoutIndex ? "…" : "Not searched: no index.")).ToArray();
            Show();
            await Parallel.ForEachAsync(Enumerable.Range(0, results.Length).Where(i => places[i].IsIndexed || withoutIndex),
                new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = finding.Token }, async (i, ct) =>
                {
                    try
                    {
                        var rows = await sources.Connection.SelectAsync(sources.Queries.Rows(places[i], 1).CountSelect, ct).ConfigureAwait(false);
                        results[i] = results[i] with { Count = (long)rows.Rows[0][0]!, Problem = null };
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested) { results[i] = results[i] with { Problem = ex.Message }; }
                    Show();
                }).ConfigureAwait(false);

            void Show()
            {
                if (_finding != finding)
                    return;
                Places = [.. results];
                Changed?.Invoke();
            }
        }
        catch (Exception ex)
        {
            if (_finding == finding)
                Say(finding.IsCancellationRequested ? "Cancelled." : ex.Message, isError: !finding.IsCancellationRequested);
        }
        finally
        {
            if (_finding == finding)
            {
                IsFinding = false;
                _finding = null;
                Changed?.Invoke();
            }
        }
    }

    public void CancelFind() => _finding?.Cancel();

    public void CloseFind()
    {
        _finding?.Cancel();
        Places = null;
        Changed?.Invoke();
    }

    /// <summary>Lists the rows of a place, or opens the only one.</summary>
    public Task<bool> OpenAsync(ValuePlace place) => WorkAsync("Opening…", async ct =>
    {
        var sources = await SourcesAsync(ct).ConfigureAwait(false);
        var query = sources.Queries.Rows(place, MaxFound);
        var rows = query.Read(await sources.Connection.SelectAsync(query.Select, ct).ConfigureAwait(false));
        if (rows.Rows.Count == 1 && rows.Rows[0].Key is { } key)
            await ShowAsync(sources, key, isNew: true, ct).ConfigureAwait(false);
        else
        {
            Found = new ExplorerFound(place.ToString(), rows, []);
            Say($"{(rows.Truncated ? "More than " : "")}{rows.Rows.Count} rows. Choose one.");
        }
    });

    public void CloseFound()
    {
        Found = null;
        Changed?.Invoke();
    }

    // Before and after

    /// <summary>Keeps the record and its sections as they are now, in memory.</summary>
    public Task<bool> RememberAsync() => WorkAsync("Remembering…", async ct =>
    {
        if (Record is not { } record)
            throw new ExplorerException("Open a record first.");
        var snapshot = await SnapshotAsync(await SourcesAsync(ct).ConfigureAwait(false), record.Key, record.Sections, ct).ConfigureAwait(false);
        lock (_gate)
        {
            _snapshots.Insert(0, snapshot);
            if (_snapshots.Count > MaxSnapshots)
                _snapshots.RemoveAt(MaxSnapshots);
        }
        Say($"Remembered {snapshot.Title}. Compare shows what is different later.");
    });

    /// <summary>Reads the remembered record again and shows what is different.</summary>
    public Task<bool> CompareAsync(RecordSnapshot before, IReadOnlyCollection<string> leaveOut) => WorkAsync("Comparing…", async ct =>
    {
        var sources = await SourcesAsync(ct).ConfigureAwait(false);
        var after = await SnapshotAsync(sources, before.Key, SectionsOf(sources, before.Key.Table), ct).ConfigureAwait(false);
        Comparison = RecordComparison.Compare(before, after, leaveOut);
        Say("");
    });

    /// <summary>Reads the open record in another database too: both are shown side by side, with what is different.</summary>
    public Task<bool> CompareWithAsync(ObjectId connectionId, IReadOnlyCollection<string> leaveOut) => WorkAsync("Comparing…", async ct =>
    {
        if (Record is not { } record)
            throw new ExplorerException("Open a record first.");
        var sources = await SourcesAsync(ct).ConfigureAwait(false);
        var connection = Context.World.GetRuntime<SqlConnectionRuntime>(connectionId);
        var schema = await connection.GetCachedSchemaAsync(ct).ConfigureAwait(false);
        var other = new DataMapSources(sources.Map, connectionId, _reader.NameOf(connectionId), connection, schema, new RecordQueries(new MappedDatabase(sources.Queries.Database.Map, schema, connection.Dialect)));
        var key = other.Queries.ParseKey(record.Key.Table, [.. record.Key.Values.Select(v => v.Text)]);
        var there = await ReadAsync(other, key, ct).ConfigureAwait(false) ?? throw new ExplorerException($"{key} isn't in {other.ConnectionName}.");
        var first = await SnapshotAsync(sources, record.Key, record.Sections, ct).ConfigureAwait(false);
        var second = await SnapshotAsync(other, key, there.Sections, ct).ConfigureAwait(false);
        // Its links and sections belong to the other database, so only its values are shown.
        Beside = there with { Sections = [], Row = there.Row with { Cells = [.. there.Row.Cells.Select(c => c with { Links = [.. c.Links.Select(l => l with { Key = null })] })] } };
        Comparison = RecordComparison.Compare(first, second, leaveOut);
        Say("");
    });

    public void CloseComparison()
    {
        Comparison = null;
        Changed?.Invoke();
    }

    private async Task<RecordSnapshot> SnapshotAsync(DataMapSources sources, RecordKey key, IReadOnlyList<ExplorerSection> sections, CancellationToken cancellationToken)
    {
        var time = Context.Services.Time.GetUtcNow();
        var record = await ReadAsync(sources, key, cancellationToken).ConfigureAwait(false) ?? throw new ExplorerException($"{key} isn't in {sources.ConnectionName}.");
        var read = new List<SnapshotSection>();
        foreach (var section in sections)
        {
            try { read.Add(SnapshotSection.Of(section.Definition.Name, await SectionRowsAsync(sources, section.Definition, key, cancellationToken).ConfigureAwait(false))); }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // One that can't be read is left out; the comparison says so.
            }
        }
        return new(time, sources.ConnectionName, key, record.Title, SnapshotSection.Of(record.Row.Table!.Title, new([record.Row], false)), read);
    }

    // Everything else

    /// <summary>Forgets what is shown; the remembered snapshots stay, for they may be of another database.</summary>
    public void Clear()
    {
        CancelSections(Record);
        CancelSections(Beside);
        (Record, Beside, Found, Places, Comparison, Question) = (null, null, null, null, null, null);
        lock (_gate)
        {
            _trail.Clear();
            _at = -1;
        }
        Publish(null);
        TellFollowers();
    }

    /// <summary>Gives the record to the objects that show a section of it somewhere else (<c>sqltools.rows</c>).</summary>
    private void TellFollowers()
    {
        if (Context.World.IsClosed)
            return;
        foreach (var rows in Context.World.CaptureSnapshot().Objects.Values.Where(o => o.TypeKey == RecordRowsObject.Type && o.References.GetValueOrDefault("explorer") == Context.Id))
            _ = Context.World.GetRuntime<RecordRowsRuntime>(rows.Id).ShowAsync(this);
    }

    /// <summary>The rows of a section of the open record, by the section's name; null when no record is open.</summary>
    internal async Task<(SqlDialect Dialect, RecordRows Rows)?> RowsOfAsync(string section, CancellationToken cancellationToken)
    {
        if (Record is not { } record || _sources is not { } sources)
            return null;
        var found = AllSectionsOf(sources, record.Key.Table).FirstOrDefault(s => string.Equals(s.Definition.Name, section, StringComparison.OrdinalIgnoreCase));
        // A record of another table is open, which has other sections.
        return found is null ? null : (sources.Connection.Dialect, await SectionRowsAsync(sources, found.Definition, record.Key, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>After the connection was changed: forgets what the last one gave, and looks up the same starting values in the new one.</summary>
    public async Task SwitchAsync()
    {
        var again = LastLookup;
        Clear();
        if (again is null)
            await PrepareAsync().ConfigureAwait(false);
        else
            await OpenAsync(again.Start, again.Values).ConfigureAwait(false);
    }

    // Questions

    private readonly HashSet<ObjectId> _mayLoadAll = [];

    /// <summary>Something heavy that waits for a yes, because the connection is marked production.</summary>
    public ExplorerQuestion? Question { get; private set; }

    /// <summary>Answers <see cref="Question"/>.</summary>
    public void Answer(bool yes)
    {
        var asked = Question;
        Question = null;
        Changed?.Invoke();
        if (yes)
            asked?.OnYes();
    }

    /// <summary>One thing at a time: a new one replaces what is still running.</summary>
    /// <returns>False when it failed or was replaced; <see cref="Status"/> says why.</returns>
    private async Task<bool> WorkAsync(string what, Func<CancellationToken, Task> work)
    {
        CancellationTokenSource mine;
        lock (_gate)
        {
            _work?.Cancel();
            mine = _work = CancellationTokenSource.CreateLinkedTokenSource(Context.WorldClosing);
        }
        IsBusy = true;
        Say(what);
        try
        {
            await Task.Run(() => work(mine.Token), mine.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            if (_work == mine)
            {
                var cancelled = mine.IsCancellationRequested;
                Say(cancelled ? "Cancelled." : ex.Message, isError: !cancelled);
                if (!cancelled)
                    Raise(RecordExplorerObject.Failed, ("message", ex is ExplorerException ? ex.Message : WithoutValues(ex.Message)));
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

    /// <summary>Stops what is running, also on the server.</summary>
    public void Cancel()
    {
        lock (_gate)
            _work?.Cancel();
    }

    private void Say(string text, bool isError = false)
    {
        (Status, IsError) = (text, isError);
        Changed?.Invoke();
    }

    private void Raise(string slot, params (string Name, string Value)[] data)
    {
        if (!Context.World.IsClosed)
            Context.Events.Raise(Context.Id, slot, WorldValue.FromObject(data.ToDictionary(d => d.Name, d => (object?)d.Value)));
    }

    private static string Short(string text) => text.Length <= 60 ? text : text[..60] + "…";

    /// <summary>A database's message may quote a value, and events can end in the log: what is in quotes, or in a key, is left out.</summary>
    public static string WithoutValues(string message) => Quoted().Replace(message, m => m.Value[0] == '=' ? "=(…)" : $"{m.Value[0]}…{m.Value[0]}");

    [GeneratedRegex("""'[^']*'|"[^"]*"|=\([^)]*\)""")]
    private static partial Regex Quoted();

    public override ValueTask DisposeAsync()
    {
        Cancel();
        _finding?.Cancel();
        CancelSections(Record);
        CancelSections(Beside);
        return ValueTask.CompletedTask;
    }
}

/// <summary>A question before something heavy, and what a yes does.</summary>
public sealed record ExplorerQuestion(string Text, string Yes, Action OnYes);

/// <summary>Something the user can put right; its message has no values from the database.</summary>
public sealed class ExplorerException(string message) : Exception(message);
