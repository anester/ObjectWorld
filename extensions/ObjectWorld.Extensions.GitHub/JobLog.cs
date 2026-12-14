using System.Net;
using System.Text.RegularExpressions;
using ObjectWorld.Core;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Logs;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Extensions.GitHub;

/// <summary>Fetches one job's log into a log buffer. GitHub has it only once the job has ended.</summary>
public sealed partial class JobLogRuntime : ObjectRuntime, ILogSource
{
    public static readonly string[] Settings = ["repository", "job"];
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private CancellationTokenSource? _work;
    private ConnectionRuntime? _connection;
    private bool _disposed;

    public JobLogRuntime(ObjectRuntimeContext context) : base(context)
    {
        context.Services.TrustChanged += OnTrustChanged;
        Restart();
    }

    public LogBuffer Log { get; } = new();

    [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]")]
    private static partial Regex Colours();

    private void Restart()
    {
        lock (_gate)
        {
            _work?.Cancel();
            _work = null;
            Log.Clear();
            if (_disposed || !Context.Services.IsTrusted || Context.WorldClosing.IsCancellationRequested)
                return;
            _work = CancellationTokenSource.CreateLinkedTokenSource(Context.WorldClosing);
            var token = _work.Token;
            _ = Task.Run(() => FetchAsync(token), token);
        }
    }

    // Lines of a fetch that has been replaced are dropped.
    private void Append(string line, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!cancellationToken.IsCancellationRequested)
                Log.Append(line);
        }
    }

    private async Task FetchAsync(CancellationToken cancellationToken)
    {
        string? said = null;
        while (!cancellationToken.IsCancellationRequested)
        {
            string problem;
            try
            {
                if (Context.World.TryGetSnapshot(Context.Id) is not { } settings)
                    return;
                var repository = settings.GetProperty("repository").AsString().Trim();
                var job = settings.GetProperty("job").AsString().Trim();
                if (repository.Length > 0 && job.Length > 0)
                {
                    var connection = Connection();
                    if (!connection.HasToken)
                        throw new InvalidOperationException("Reading logs needs a token: set the GitHub object's tokenSecret.");
                    var path = $"/repos/{GitHubJson.RepositoryName(repository)}/actions/jobs/{GitHubJson.Id(job, "job")}/logs";
                    using var response = await connection.Api.DownloadAsync(path, cancellationToken).ConfigureAwait(false);
                    using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false));
                    while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                        Append(Colours().Replace(line, ""), cancellationToken);
                    return;
                }
                problem = "";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                problem = "(no log yet; GitHub has it when the job ends)";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                problem = $"({ex.Message})";
                if (said != problem && !Context.WorldClosing.IsCancellationRequested)
                    Context.Services.Diagnostics.Log(DiagnosticSeverity.Warning, "github", ex.Message, Context.World.WorldId, Context.Id);
            }
            if (problem.Length > 0 && said != problem)
                Append(said = problem, cancellationToken);
            try
            {
                await Task.Delay(Retry, Context.Services.Time, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            // What was said about waiting makes way for the log.
            if (!cancellationToken.IsCancellationRequested)
            {
                lock (_gate)
                    Log.Clear();
                said = null;
            }
        }
    }

    private ConnectionRuntime Connection()
    {
        var connection = ConnectionRuntime.Of(Context.World);
        lock (_gate)
        {
            if (!ReferenceEquals(connection, _connection))
            {
                if (_connection is not null)
                    _connection.Reset -= Restart;
                (_connection = connection).Reset += Restart;
            }
        }
        return connection;
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Any(Settings.Contains))
            Restart();
    }

    private void OnTrustChanged(object? sender, EventArgs e) => Restart();

    public override ValueTask DisposeAsync()
    {
        Context.Services.TrustChanged -= OnTrustChanged;
        lock (_gate)
        {
            if (_connection is not null)
                _connection.Reset -= Restart;
            _disposed = true;
            _work?.Cancel();
            _work = null;
        }
        return ValueTask.CompletedTask;
    }
}

/// <summary>A job's log, for a log viewer's <c>source</c>.</summary>
public sealed class JobLogObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    public string Repository
    {
        get => GetString("repository");
        set => Set("repository", WorldValue.Of(value));
    }

    /// <summary>The job's number (a Jobs row's <c>jobId</c>); empty for none.</summary>
    public string Job
    {
        get => GetString("job");
        set => Set("job", WorldValue.Of(value));
    }

    /// <summary>The lines fetched.</summary>
    public IReadOnlyList<string> Lines => World.GetRuntime<ILogSource>(Id).Log.Read().Lines;
}
