using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;

namespace ObjectWorld.TestExtension;

/// <summary>A nonvisual type whose runtime does real IO: reads a file and reports its length.</summary>
public static class FileReaderType
{
    public const string Key = "test.filereader";

    public static ObjectTypeDefinition Definition { get; } = new(Key, "File reader", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("path", ValueKind.String, WorldValue.Of("")) { Description = "File to read." },
            new PropertyDefinition("lastLength", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "Bytes read by the last read." },
        ],
        ["Completed", "Failed"])
    {
        Category = "Test",
    };

    public static void Register(IExtensionBuilder builder) =>
        builder.AddType(Definition)
            .WithHandle((world, id) => new FileReaderObject(world, id))
            .WithRuntime(context => new FileReaderRuntime(context))
            .WithAction<FileReaderObject>("read", "Read file", async (reader, ct) => $"{await reader.ReadAsync(ct)} bytes");
}

public sealed class FileReaderObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    public string Path
    {
        get => GetString("path");
        set => Set("path", WorldValue.Of(value));
    }

    public long LastLength => GetInt("lastLength");

    /// <summary>Reads the file through the runtime companion. Call from a script, not the UI thread.</summary>
    public Task<long> ReadAsync(CancellationToken cancellationToken = default) =>
        World.GetRuntime<FileReaderRuntime>(Id).ReadAsync(cancellationToken);
}

public sealed class FileReaderRuntime(ObjectRuntimeContext context) : ObjectRuntime(context)
{
    private static int s_disposed;

    /// <summary>Total disposals across all instances; lets tests observe lifecycle from outside this load context.</summary>
    public static int DisposedCount => Volatile.Read(ref s_disposed);

    public bool IsDisposed { get; private set; }
    public int PropertyChanges { get; private set; }

    public async Task<long> ReadAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing);
        var path = Self.GetProperty("path").AsString();
        try
        {
            var bytes = await File.ReadAllBytesAsync(path, linked.Token).ConfigureAwait(false);
            Self.SetProperty("lastLength", (long)bytes.Length);
            Context.Events.Raise(Context.Id, "Completed", WorldValue.FromObject(new Dictionary<string, object?> { ["length"] = bytes.Length }));
            return bytes.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Context.Events.Raise(Context.Id, "Failed", WorldValue.FromObject(new Dictionary<string, object?> { ["message"] = ex.Message }));
            throw;
        }
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys) => PropertyChanges++;

    public override ValueTask DisposeAsync()
    {
        IsDisposed = true;
        Interlocked.Increment(ref s_disposed);
        return ValueTask.CompletedTask;
    }
}
