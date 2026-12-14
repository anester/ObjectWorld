using System.Globalization;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Git;

/// <summary>One repository's folder, as set on an object.</summary>
internal static class RepositoryFolder
{
    /// <summary>The folder, or "" when none is set; it must be a repository.</summary>
    public static string Of(ObjectSnapshot settings)
    {
        var folder = settings.GetProperty("repository").AsString().Trim();
        if (folder.Length == 0)
            return "";
        var git = Path.Combine(folder, ".git");
        return Path.IsPathFullyQualified(folder) && (Directory.Exists(git) || File.Exists(git))
            ? folder
            : throw new InvalidOperationException($"{folder} isn't a repository's folder.");
    }
}

/// <summary>A live table of one repository's commits.</summary>
public sealed class HistoryRuntime(ObjectRuntimeContext context) : GitPollingRuntime(context)
{
    private static readonly DataColumn[] Columns =
    [
        new("hash", ValueKind.String), new("date", ValueKind.DateTime), new("author", ValueKind.String),
        new("subject", ValueKind.String), new("refs", ValueKind.String),
    ];

    protected override async Task PollAsync(ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken)
    {
        var builder = new DataResultBuilder(Columns);
        if (RepositoryFolder.Of(settings) is { Length: > 0 } folder)
        {
            var result = await GitCommand.TryRunAsync(folder, TimeSpan.FromSeconds(60), cancellationToken,
                "log", "-z", "-n", settings.GetProperty("count").AsInt().ToString(CultureInfo.InvariantCulture),
                "--no-show-signature", "--pretty=format:%h%x1f%aI%x1f%an%x1f%s%x1f%D").ConfigureAwait(false);
            // A new repository has no commits, which is not a problem to report.
            if (result.ExitCode != 0 && !result.Error.Contains("does not have any commits", StringComparison.Ordinal))
                throw new InvalidOperationException(GitCommand.Problem(result));
            foreach (var commit in result.ExitCode == 0 ? result.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries) : [])
            {
                var fields = commit.Split('\u001f');
                if (fields.Length < 5 || !builder.AddRow(
                [
                    WorldValue.Of(fields[0]),
                    DateTimeOffset.TryParse(fields[1], CultureInfo.InvariantCulture, out var date) ? WorldValue.Of(date) : WorldValue.Null,
                    WorldValue.Of(fields[2]), WorldValue.Of(fields[3]), WorldValue.Of(fields[4]),
                ]))
                    break;
            }
        }
        stream.Publish(builder.Build(Now));
    }
}

/// <summary>A live table of one repository's changed files, and the chosen file's diff.</summary>
public sealed class ChangesRuntime(ObjectRuntimeContext context) : GitPollingRuntime(context)
{
    public const int MaxDiff = 100_000;

    private static readonly DataColumn[] Columns = [new("status", ValueKind.String), new("file", ValueKind.String)];

    private readonly SemaphoreSlim _diffing = new(1);

    protected override async Task PollAsync(ObjectSnapshot settings, ILiveStream stream, CancellationToken cancellationToken)
    {
        var builder = new DataResultBuilder(Columns);
        var folder = RepositoryFolder.Of(settings);
        var changes = folder.Length == 0 ? [] : (await RepositoryStatus.ReadAsync(folder, cancellationToken).ConfigureAwait(false)).Changes;
        foreach (var change in changes)
        {
            if (!builder.AddRow([WorldValue.Of(change.Status), WorldValue.Of(change.Path)]))
                break;
        }
        stream.Publish(builder.Build(Now));
        await ShowDiffAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        // Picking another file only needs its diff, not a new list.
        if (keys.Contains("file") && Context.Services.IsTrusted)
            _ = Task.Run(() => ShowDiffAsync(Context.WorldClosing));
        base.OnPropertiesChanged(snapshot, keys);
    }

    private async Task ShowDiffAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _diffing.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (Context.World.TryGetSnapshot(Context.Id) is not { } settings)
                    return;
                string diff;
                try
                {
                    var folder = RepositoryFolder.Of(settings);
                    var file = settings.GetProperty("file").AsString();
                    diff = folder.Length == 0 || file.Length == 0 ? "" : await DiffAsync(folder, file, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException)
                {
                    diff = ex.Message;
                }
                if (diff.Length > MaxDiff)
                    diff = diff[..MaxDiff] + "\n(cut off)";
                if (Context.World.TryGetSnapshot(Context.Id) is { } now && now.GetProperty("diff").AsString() != diff)
                    await Context.World.SubmitAsync(new SetPropertiesCommand(Context.Id, new Dictionary<string, WorldValue> { ["diff"] = WorldValue.Of(diff) })).ConfigureAwait(false);
            }
            finally
            {
                _diffing.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>The changes to one file that git lists as changed; "" for any other.</summary>
    public static async Task<string> DiffAsync(string folder, string file, CancellationToken cancellationToken)
    {
        var status = await RepositoryStatus.ReadAsync(folder, cancellationToken).ConfigureAwait(false);
        if (status.Changes.FirstOrDefault(c => c.Path == file) is not { } change)
            return "";
        if (change.Status == "??")
        {
            // Git has nothing to compare it with: all of it is new. A link's target may be anywhere.
            var path = new FileInfo(Path.Combine(folder, file));
            if (path.LinkTarget is not null)
                return "(a link)";
            var buffer = new char[MaxDiff + 1];
            using var reader = path.OpenText();
            var length = await reader.ReadBlockAsync(buffer, cancellationToken).ConfigureAwait(false);
            var text = new string(buffer, 0, length);
            return text.Contains('\0') ? "(a binary file)" : "(new file)\n" + string.Join('\n', text.TrimEnd('\n').Split('\n').Select(l => "+" + l.TrimEnd('\r')));
        }

        // No outside diff or conversion programs, whatever the repository's settings say.
        string[] diff = ["--literal-pathspecs", "diff", "--no-ext-diff", "--no-textconv", "--no-color"];
        var result = await GitCommand.TryRunAsync(folder, TimeSpan.FromSeconds(60), cancellationToken, [.. diff, "HEAD", "--", file]).ConfigureAwait(false);
        // Before the first commit there is no HEAD.
        return result.ExitCode == 0 ? result.Output : await GitCommand.RunAsync(folder, cancellationToken, [.. diff, "--cached", "--", file]).ConfigureAwait(false);
    }
}

/// <summary>A live table of commits.</summary>
public sealed class HistoryObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The repository's folder, as a full path.</summary>
    public string Repository
    {
        get => GetString("repository");
        set => Set("repository", WorldValue.Of(value));
    }

    /// <summary>The rows now, or null before the first look.</summary>
    public DataResult? Result => World.GetRuntime<HistoryRuntime>(Id).Current;
}

/// <summary>A live table of changed files.</summary>
public sealed class ChangesObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The repository's folder, as a full path.</summary>
    public string Repository
    {
        get => GetString("repository");
        set => Set("repository", WorldValue.Of(value));
    }

    /// <summary>The file whose diff is shown.</summary>
    public string File
    {
        get => GetString("file");
        set => Set("file", WorldValue.Of(value));
    }

    /// <summary>The chosen file's diff.</summary>
    public string Diff => GetString("diff");

    /// <summary>The rows now, or null before the first look.</summary>
    public DataResult? Result => World.GetRuntime<ChangesRuntime>(Id).Current;
}
