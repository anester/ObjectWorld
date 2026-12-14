using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Git;

/// <summary>A source that asks git again every <c>intervalSeconds</c>, only while the world is trusted.</summary>
public abstract class GitPollingRuntime(ObjectRuntimeContext context) : LiveDataSourceRuntime(context)
{
    public const int MinInterval = 5;

    protected DateTimeOffset Now => Context.Services.Time.GetUtcNow();

    protected abstract Task PollAsync(ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken);

    protected override async Task StreamAsync(ILiveStream stream, CancellationToken cancellationToken)
    {
        while (true)
        {
            var settings = Context.World.TryGetSnapshot(Context.Id) ?? throw new InvalidOperationException("The object is gone.");
            await PollAsync(settings, stream, cancellationToken).ConfigureAwait(false);
            var seconds = Math.Max(MinInterval, settings.GetProperty("intervalSeconds").AsInt());
            await Task.Delay(TimeSpan.FromSeconds(seconds), Context.Services.Time, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>A live table of every repository under a folder.</summary>
public sealed class RepositoriesRuntime(ObjectRuntimeContext context) : GitPollingRuntime(context)
{
    public const int MaxRepositories = 100;
    public const int MaxDepth = 4;

    private static readonly DataColumn[] Columns =
    [
        new("name", ValueKind.String), new("branch", ValueKind.String), new("uncommitted", ValueKind.Int), new("ahead", ValueKind.Int),
        new("behind", ValueKind.Int), new("upstream", ValueKind.String), new("problem", ValueKind.String), new("path", ValueKind.String),
    ];

    public bool IsTrusted => Context.Services.IsTrusted;

    /// <summary>Looks again now, if the table is being kept.</summary>
    public void Refresh()
    {
        if (State != LiveState.Off)
            Connect();
    }

    /// <summary>What a repository is called in the table: its path from the folder.</summary>
    public static string Name(string folder, string path) =>
        (Path.GetRelativePath(folder, path) is var relative && relative != "." ? relative : Path.GetFileName(path)).Replace('\\', '/');

    /// <summary>
    /// The repositories under a folder, itself included. Links aren't followed, and nothing inside a
    /// repository is looked at.
    /// </summary>
    public static IReadOnlyList<string> Find(string folder, CancellationToken cancellationToken = default)
    {
        if (!Path.IsPathFullyQualified(folder))
            throw new InvalidOperationException("Give folder a full path.");
        if (!Directory.Exists(folder))
            throw new InvalidOperationException($"There is no folder {folder}.");
        var found = new List<string>();
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        void Look(string at, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (found.Count >= MaxRepositories)
                return;
            var git = Path.Combine(at, ".git");
            if (Directory.Exists(git) || File.Exists(git))
            {
                found.Add(at);
                return;
            }
            if (depth >= MaxDepth)
                return;
            foreach (var child in Directory.EnumerateDirectories(at, "*", options).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (Path.GetFileName(child) is not ("node_modules" or "bin" or "obj"))
                    Look(child, depth + 1);
            }
        }
        Look(Path.GetFullPath(folder), 0);
        return found;
    }

    protected override async Task PollAsync(ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken)
    {
        var folder = settings.GetProperty("folder").AsString().Trim();
        var builder = new DataResultBuilder(Columns);
        if (folder.Length > 0)
        {
            foreach (var path in Find(folder, cancellationToken))
            {
                RepositoryStatus? status = null;
                var problem = "";
                try
                {
                    status = await RepositoryStatus.ReadAsync(path, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
                {
                    problem = ex.Message;
                }
                if (!builder.AddRow(
                [
                    WorldValue.Of(Name(folder, path)), WorldValue.Of(status?.Branch ?? ""), WorldValue.Of((long)(status?.Changes.Count ?? 0)),
                    WorldValue.Of((long)(status?.Ahead ?? 0)), WorldValue.Of((long)(status?.Behind ?? 0)), WorldValue.Of(status?.Upstream ?? ""),
                    WorldValue.Of(problem), WorldValue.Of(path),
                ]))
                    break;
            }
        }
        stream.Publish(builder.Build(Now));
    }
}

/// <summary>A live table of the repositories under a folder.</summary>
public sealed partial class RepositoriesObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The folder looked in, as a full path.</summary>
    public string Folder
    {
        get => GetString("folder");
        set => Set("folder", WorldValue.Of(value));
    }

    /// <summary>The rows now, or null before the first look.</summary>
    public DataResult? Result => World.GetRuntime<RepositoriesRuntime>(Id).Current;
}
