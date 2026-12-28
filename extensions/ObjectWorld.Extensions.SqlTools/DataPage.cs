using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

public enum DataPageTarget { Desktop, Window, App }

/// <summary>One object of a page that isn't made yet.</summary>
/// <param name="References">Slot → the name of another part, or null for the page's connection.</param>
public sealed record DataPagePart(string TypeKey, string Name, (double X, double Y, double Width, double Height)? Place,
    IReadOnlyDictionary<string, WorldValue> Properties, IReadOnlyList<(string Slot, string? Part)> References);

/// <summary>
/// What the New data page window asks, and makes (Spec 44 §5): ordinary objects that show an investigation or one table.
/// It holds names only, and reads nothing but the catalog.
/// </summary>
public sealed class DataPage(IToolContext context)
{
    private const string GridType = "grid.datagrid";
    private const double Width = 1000, ExplorerHeight = 520, GridHeight = 220, Gap = 8, BarHeight = 36;

    private SqlSchema? _schema;
    private SqlDialect? _dialect;

    public string Title { get; set; } = "Data page";
    public ObjectId? ConnectionId { get; private set; }

    /// <summary>The map's file; null to make one with <see cref="Table"/> and the tables around it.</summary>
    public FileReference? MapFile { get; private set; }
    public MappedDatabase? Database { get; private set; }
    public bool IsOneTable { get; set; }

    /// <summary>Only the Record explorer, without grids for its sections.</summary>
    public bool IsCompact { get; set; }
    public DataPageTarget Target { get; set; }
    public DataMapStart? Start { get; private set; }
    public MappedTable? Table { get; private set; }
    public IReadOnlyList<DataMapSection> AllSections { get; private set; } = [];
    public HashSet<string> Sections { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Columns { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Filters { get; } = new(StringComparer.Ordinal);
    public IReadOnlyList<SqlTableInfo> Tables => _schema?.Tables ?? [];
    public bool HasGrids => context.World.Types.TryGet(GridType, out _);

    /// <summary>Data maps in the world.</summary>
    public IReadOnlyList<FileEntry> Maps()
    {
        var files = context.World.Files;
        return [.. files.Entries.Values.Where(f => f.TypeId == DataMap.TypeId && !files.IsDeleted(f.Id)).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Reads the catalog of a connection.</summary>
    public async Task ConnectAsync(ObjectId connection, CancellationToken cancellationToken)
    {
        var runtime = context.World.GetRuntime<SqlConnectionRuntime>(connection);
        var schema = await Task.Run(() => runtime.GetCachedSchemaAsync(cancellationToken), cancellationToken);
        (ConnectionId, _schema, _dialect) = (connection, schema, runtime.Dialect);
        (MapFile, Database, Start, Table) = (null, null, null, null);
        AllSections = [];
    }

    /// <summary>Uses a map of the world.</summary>
    public void UseMap(FileId file)
    {
        if (_schema is null)
            throw new ExplorerException("Choose a connection first.");
        MapFile = new FileReference(file);
        Database = new MappedDatabase(DataMapReader.Read(context.World, MapFile.Value), _schema, _dialect!);
        ChooseTable((Database.Starts.FirstOrDefault() is { } start ? Database.Find(start.Table) : null) ?? Database.Tables.FirstOrDefault());
    }

    /// <summary>Makes a map now, with a table and those around it. It becomes a file with the page.</summary>
    public void MakeMap(SqlTableInfo table)
    {
        const int maxTables = 40;
        var around = DataMapEditing.Related(_schema!, _dialect!, table, 2).Take(maxTables).Select(r => r.Table);
        var map = DataMapEditing.AddTables(new DataMap(), _dialect!, around);
        MapFile = null;
        var root = new DataMapTableRef(table.Schema, table.Name);
        map = map with { Starts = DataMapEditing.ReadyStarts(new MappedDatabase(map, _schema!, _dialect!).Find(root)!) };
        Database = new MappedDatabase(map, _schema!, _dialect!);
        ChooseTable(Database.Find(root));
    }

    public void ChooseTable(MappedTable? table)
    {
        Table = table;
        Start = Database?.Starts.FirstOrDefault(s => s.Table == table?.Map.Table);
        AllSections = table is null ? [] : [.. RecordExplorerRuntime.AllSectionsOf(new("", default, "", null!, _schema!, new RecordQueries(Database!)), table.Map.Table).Select(s => s.Definition)];
        Sections.Clear();
        // Three to begin with; the explorer has all of them anyway.
        Sections.UnionWith(AllSections.Take(3).Select(s => s.Name));
        Columns.Clear();
        Filters.Clear();
        if (table is null)
            return;
        Columns.UnionWith(table.Columns.Where(c => _dialect!.KindOf(c) != SqlValueKind.Binary).Take(20).Select(c => c.Name));
        Filters.UnionWith(table.Key.Concat(table.Label).Select(c => c.Name));
        Title = table.Title;
    }

    public void ChooseStart(DataMapStart start)
    {
        if (start.Table != Table?.Map.Table)
            ChooseTable(Database!.Find(start.Table));
        Start = start;
    }

    /// <summary>What is still missing; null when the page can be made.</summary>
    public string? Problem()
    {
        if (ConnectionId is null || _schema is null)
            return "Choose a connection.";
        if (Database is null || Table is null)
            return "Choose a data map, or a table to make one for.";
        if (string.IsNullOrWhiteSpace(Title) || Title.Length > 200)
            return "Give the page a title of at most 200 characters.";
        if (IsOneTable)
            return Columns.Count == 0 ? "Choose at least one column."
                : Columns.Concat(Filters).Any(c => c.Contains(',', StringComparison.Ordinal)) ? "A column with a comma in its name can't be on this page. Leave it out." : null;
        return Start is null ? $"{Table.Title} has no starting point. Add one in the data map." : null;
    }

    /// <summary>The page's objects, the containers left out.</summary>
    public IReadOnlyList<DataPagePart> Parts()
    {
        var parts = new List<DataPagePart>();
        var y = Gap;
        void Add(string type, string name, double height, Dictionary<string, WorldValue> properties, params (string, string?)[] references)
        {
            parts.Add(new(type, name, (Gap, y, Width, height), properties, references));
            y += height + Gap;
        }
        var table = Table!.Map.Table.ToString();
        Add(ConnectionBarObject.Type, $"{Title} connection", BarHeight, [], ("connection", null));
        if (IsOneTable)
        {
            Add(RecordTableObject.Type, $"{Title} table", 380, new()
            {
                ["table"] = WorldValue.Of(table),
                ["columns"] = WorldValue.Of(string.Join(", ", Table.Info.Columns.Select(c => c.Name).Where(Columns.Contains))),
                ["filters"] = WorldValue.Of(string.Join(", ", Table.Info.Columns.Select(c => c.Name).Where(Filters.Contains))),
            }, ("connection", null), ("detail", $"{Title} record"));
            Add(RecordExplorerObject.Type, $"{Title} record", ExplorerHeight, [], ("connection", null));
            return parts;
        }
        Add(RecordExplorerObject.Type, $"{Title} record", ExplorerHeight, new() { ["startingPoint"] = WorldValue.Of(Start!.Name) }, ("connection", null));
        if (IsCompact)
            return parts;
        foreach (var section in AllSections.Where(s => Sections.Contains(s.Name)))
        {
            var rows = $"{Title}: {section.Name}";
            parts.Add(new(RecordRowsObject.Type, rows, null, new Dictionary<string, WorldValue> { ["section"] = WorldValue.Of(section.Name) }, [("explorer", $"{Title} record")]));
            if (!HasGrids)
                continue;
            parts.Add(new(TypeKeys.Label, $"{rows} title", (Gap, y, Width, 22), new Dictionary<string, WorldValue> { [PropertyKeys.Text] = WorldValue.Of(section.Name) }, []));
            y += 22;
            Add(GridType, $"{rows} grid", GridHeight, [], ("source", rows));
        }
        return parts;
    }

    /// <summary>The parts, then the statements they will run.</summary>
    public string Preview()
    {
        if (Problem() is { } problem)
            return problem;
        var lines = new List<string> { $"\"{Title}\", {Target switch { DataPageTarget.Window => "in a new window", DataPageTarget.App => "in a new app, with its own copy of the connection object", _ => "in a panel on the desktop" }}:" };
        if (MapFile is null)
            lines.Add($"  Data map: a new file with {Database!.Tables.Count} tables, {FreeMapName(context.World)}");
        lines.AddRange(Parts().Select(p => $"  {(context.World.Types.TryGet(p.TypeKey, out var type) ? type.DisplayName : p.TypeKey)}: {p.Name}"));
        if (!IsOneTable && !IsCompact && !HasGrids && Sections.Count > 0)
            lines.Add("  (The data grid extension isn't there, so the sections get no grids.)");
        lines.Add("");
        var queries = new RecordQueries(Database!);
        if (IsOneTable)
        {
            Add("A page of rows; each filter that is filled in adds a condition", queries.Page(Table!.Map.Table, [.. Table.Info.Columns.Select(c => c.Name).Where(Columns.Contains)], [], null, 50).Select);
            return string.Join("\n", lines);
        }
        if (Start!.Sql is { } own)
            lines.Add($"-- {Start.Name}\n{own}\n");
        if (Table!.Key.Count == 0)
            lines.Add($"-- {Table.Title} has no key, so its rows can't be opened. Choose its key columns in the map.");
        else
        {
            // Only the names of parameters are shown, so any value does.
            var key = new RecordKey(Table.Map.Table, [.. Table.Key.Select(c => new SqlExactValue(c, ""))]);
            Add("The record", queries.Record(key).Select);
            foreach (var section in AllSections.Where(s => !IsCompact && Sections.Contains(s.Name)))
                if (section.Sql is { } sql)
                    lines.Add($"-- {section.Name}\n{sql}\n");
                else
                    Add(section.Name, queries.Section(key, section, RecordExplorerRuntime.SectionRows).Select);
        }
        return string.Join("\n", lines);

        void Add(string what, SqlSelect select) => lines.Add($"-- {what}\n{select.ToQuery(_dialect!).Sql}\n");
    }

    /// <summary>Makes the page, as one undo step. It is always a new one.</summary>
    /// <returns>The panel, window or launcher.</returns>
    /// <exception cref="ExplorerException">Something is missing, or a part was refused; nothing of the page is left then.</exception>
    public ObjectId Create()
    {
        if (Problem() is { } problem)
            throw new ExplorerException(problem);
        using var edit = context.BeginUserEdit($"New data page {Title}");
        var made = new List<WorldCommand>();
        try
        {
            var page = Target == DataPageTarget.App ? CreateApp(made) : CreateHere(made);
            context.SelectedId = page;
            context.ShowStatus($"Made the data page {Title}.");
            return page;
        }
        catch
        {
            foreach (var undo in Enumerable.Reverse(made))
                context.Run(undo);
            throw;
        }
    }

    private ObjectId CreateHere(List<WorldCommand> made)
    {
        var world = context.World;
        var parts = Parts();
        var height = parts.Max(p => p.Place is { } at ? at.Y + at.Height : 0) + Gap;
        var isWindow = Target == DataPageTarget.Window;
        // Below what is there, so nothing is covered.
        var objects = world.CaptureSnapshot().Objects;
        var top = isWindow ? 40 : objects[world.DesktopId].Children.Select(c => objects[c]).Where(o => o.Properties.ContainsKey(PropertyKeys.Y) && o.Properties.ContainsKey(PropertyKeys.Height))
            .Select(o => o.GetProperty(PropertyKeys.Y).AsDouble() + o.GetProperty(PropertyKeys.Height).AsDouble()).DefaultIfEmpty(0).Max() + 24;
        var container = Made(context.Run(new CreateObjectCommand(isWindow ? TypeKeys.Window : TypeKeys.Panel, Title, InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of(Title), [PropertyKeys.X] = WorldValue.Of(24.0), [PropertyKeys.Y] = WorldValue.Of(top),
            [PropertyKeys.Width] = WorldValue.Of(Width + 4 * Gap), [PropertyKeys.Height] = WorldValue.Of(Math.Min(height + 44, isWindow ? 800 : double.MaxValue)),
        })));
        made.Add(new DeleteCommand(container, Subtree: true));
        var map = MapFile;
        if (map is null)
        {
            map = new FileReference(MakeFile(world, context.Run, FreeMapName(world), Database!.Map));
            made.Add(new SetFileEntriesCommand([], [map.Value.Id], DateTimeOffset.UtcNow));
        }
        AddParts(context.Run, parts, container, ConnectionId!.Value, map.Value, id => made.Add(new DeleteCommand(id)));
        return container;
    }

    private ObjectId CreateApp(List<WorldCommand> made)
    {
        // The app is put together as a world of its own, as the app editor does.
        var world = context.World;
        var parts = Parts();
        var height = Math.Min(parts.Max(p => p.Place is { } at ? at.Y + at.Height : 0) + 2 * Gap, 800);
        const double width = Width + 4 * Gap;
        var empty = AppDocument.CreateEmpty(world.Types, width, height, Title);
        var inner = WorldRuntime.Restore(empty.World, new ManualDispatcher(), world.Types);
        inner.Contents = world.Contents;
        CommandResult Inside(WorldCommand command) => inner.Execute(command);

        var original = world.GetSnapshot(ConnectionId!.Value);
        var type = world.Types.Get(original.TypeKey);
        // Its connection string is the name of a secret, never the secret.
        var connection = Made(Inside(new CreateObjectCommand(original.TypeKey, original.Name, InitialProperties:
            original.Properties.Where(p => type.Properties.TryGetValue(p.Key, out var property) && property.Persisted).ToDictionary(p => p.Key, p => p.Value))));
        var map = MapFile is { } file ? DataMapReader.Read(world, file) : Database!.Map;
        AddParts(Inside, parts, inner.DesktopId, connection, new FileReference(MakeFile(inner, Inside, FreeMapName(inner), map)), _ => { });

        var app = Made(context.Run(new CreateObjectCommand(TypeKeys.App, Title, InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.Title] = WorldValue.Of(Title), [PropertyKeys.Icon] = WorldValue.Of("DatabaseSearch"),
            [PropertyKeys.WindowWidth] = WorldValue.Of(width), [PropertyKeys.WindowHeight] = WorldValue.Of(height),
        })));
        made.Add(new DeleteCommand(app));
        Check(context.Run(new SetAppDocumentCommand(app, new AppDocument(inner.CaptureSnapshot()))));
        var launcher = Made(context.Run(new CreateObjectCommand(TypeKeys.AppLauncher, $"{Title} launcher")));
        made.Add(new DeleteCommand(launcher));
        Check(context.Run(new SetReferenceCommand(launcher, BuiltInTypes.LaunchedAppSlot.Name, app)));
        return launcher;
    }

    private static void AddParts(Func<WorldCommand, CommandResult> run, IReadOnlyList<DataPagePart> parts, ObjectId container, ObjectId connection, FileReference map, Action<ObjectId> madeOutside)
    {
        var ids = new Dictionary<string, ObjectId>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            var properties = part.Properties.ToDictionary(StringComparer.Ordinal);
            if (part.Place is { } at)
                foreach (var (key, value) in new[] { (PropertyKeys.X, at.X), (PropertyKeys.Y, at.Y), (PropertyKeys.Width, at.Width), (PropertyKeys.Height, at.Height) })
                    properties[key] = WorldValue.Of(value);
            if (part.TypeKey is RecordExplorerObject.Type or RecordTableObject.Type)
                properties["map"] = WorldValue.Of(map.ToString());
            ids[part.Name] = Made(run(new CreateObjectCommand(part.TypeKey, part.Name, part.Place is null ? null : container, InitialProperties: properties)));
            if (part.Place is null)
                madeOutside(ids[part.Name]);
        }
        foreach (var part in parts)
            foreach (var (slot, other) in part.References)
                Check(run(new SetReferenceCommand(ids[part.Name], slot, other is null ? connection : ids[other])));
    }

    private static FileId MakeFile(WorldRuntime world, Func<WorldCommand, CommandResult> run, string name, DataMap map)
    {
        var result = run(new CreateFileCommand(null, name, world.Contents.Add(map.Write()), DataMap.TypeId, DateTimeOffset.UtcNow));
        Check(result);
        return result.FileId!.Value;
    }

    private string FreeMapName(WorldRuntime world)
    {
        var name = string.Concat(Title.Trim().Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '-')).Trim();
        name = name.Length == 0 ? "Data map" : name[..Math.Min(name.Length, 80)].TrimEnd();
        for (var i = 1; ; i++)
        {
            var full = $"{name}{(i == 1 ? "" : $" ({i})")}.{DataMap.Extension}";
            if (world.Files.Child(null, full) is null)
                return full;
        }
    }

    private static ObjectId Made(CommandResult result)
    {
        Check(result);
        return result.ObjectId!.Value;
    }

    private static void Check(CommandResult result)
    {
        if (!result.Succeeded)
            throw new ExplorerException(result.Error ?? "The page couldn't be made.");
    }
}
