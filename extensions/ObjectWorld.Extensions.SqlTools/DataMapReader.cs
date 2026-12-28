using ObjectWorld.Core;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>A data map laid over a connection's database.</summary>
/// <param name="Map">Says which file with which contents it is.</param>
internal sealed record DataMapSources(string Map, ObjectId ConnectionId, string ConnectionName, SqlConnectionRuntime Connection, SqlSchema Schema, RecordQueries Queries);

/// <summary>Reads what an object's <c>map</c> and <c>connection</c> say, and again when either becomes another.</summary>
/// <param name="what">What people call the object, for messages.</param>
internal sealed class DataMapReader(ObjectRuntimeContext context, string what)
{
    public DataMapSources? Current { get; private set; }

    private ObjectSnapshot Snapshot => context.World.GetSnapshot(context.Id);

    /// <summary>Whether the map or the connection is another than those read last.</summary>
    public bool IsOutdated
    {
        get
        {
            try { return Current is { } s && (s.Map != MapText(out _) || s.ConnectionId != Snapshot.References.GetValueOrDefault("connection")); }
            catch (Exception ex) when (ex is IOException or ExplorerException or WorldException or KeyNotFoundException) { return true; }
        }
    }

    public async Task<DataMapSources> GetAsync(CancellationToken cancellationToken)
    {
        var map = MapText(out var read);
        if (!Snapshot.References.TryGetValue("connection", out var connectionId))
            throw new ExplorerException($"Choose a connection: the {what}'s 'connection' reference is empty.");
        if (Current is { } known && known.Map == map && known.ConnectionId == connectionId)
            return known;
        var connection = context.World.GetRuntime<SqlConnectionRuntime>(connectionId);
        var schema = await connection.GetCachedSchemaAsync(cancellationToken).ConfigureAwait(false);
        return Current = new(map, connectionId, NameOf(connectionId), connection, schema, new RecordQueries(new MappedDatabase(read, schema, connection.Dialect)));
    }

    public string NameOf(ObjectId id) => context.World.TryGetSnapshot(id) is { } o ? o.Name ?? o.TypeKey : "?";

    /// <summary>The map's file. The text says whether it is still the same one.</summary>
    private string MapText(out DataMap map)
    {
        var text = Snapshot.GetProperty("map").AsString();
        if (!FileReference.TryParse(text, out var reference))
            throw new ExplorerException($"Choose a data map: the {what}'s 'map' is empty.");
        var (entry, content) = Find(context.World, reference);
        var key = $"{text} {content.Hash}";
        if (Current is { } known && known.Map == key)
        {
            map = known.Queries.Database.Map;
            return key;
        }
        map = Read(context.World, reference, entry, content);
        return key;
    }

    /// <summary>The map in a file of the world.</summary>
    /// <exception cref="ExplorerException">It is missing, or isn't a data map.</exception>
    public static DataMap Read(WorldRuntime world, FileReference reference)
    {
        var (entry, content) = Find(world, reference);
        return Read(world, reference, entry, content);
    }

    private static (string Name, ContentRef Content) Find(WorldRuntime world, FileReference reference)
    {
        var files = reference.OfWorld ? world.WorldFiles.Files : world.CaptureSnapshot().Files;
        return files.Find(reference.Id) is not { Content: { } content } entry || files.IsDeleted(reference.Id)
            ? throw new ExplorerException("The data map's file is missing.") : (entry.Name, content);
    }

    private static DataMap Read(WorldRuntime world, FileReference reference, string name, ContentRef content)
    {
        if (content.Size > DataMap.MaxBytes)
            throw new ExplorerException($"'{name}' is too large for a data map.");
        using var stream = reference.OfWorld ? world.WorldFiles.Open(content) : world.Contents.Open(content);
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return DataMap.Read(bytes.ToArray(), out var error) ?? throw new ExplorerException($"'{name}': {error}");
    }
}
