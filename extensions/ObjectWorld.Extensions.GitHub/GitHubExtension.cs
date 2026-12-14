using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.GitHub.GitHubExtension))]

namespace ObjectWorld.Extensions.GitHub;

public sealed class GitHubExtension : IObjectWorldExtension
{
    public const string ConnectionType = "github.connection";

    private readonly Func<string?> _address;

    public GitHubExtension() : this(() => Environment.GetEnvironmentVariable(GitHubApi.AddressVariable))
    {
    }

    /// <param name="address">Another API address on this computer, or null for GitHub; tests pass a fake server.</param>
    public GitHubExtension(Func<string?> address) => _address = address;

    public static readonly ObjectTypeDefinition Connection = new(ConnectionType, "GitHub", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("tokenSecret", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(SecretNames.MaxLength))
            {
                Secret = true,
                Description = "The secret holding your token. Empty: only public repositories, within GitHub's low limit.",
            },
            new PropertyDefinition("readOnly", ValueKind.Bool, WorldValue.Of(true))
            {
                Description = "While on, no run can be started again or cancelled.",
            },
        ])
    {
        Category = "GitHub",
        Icon = "Globe",
        OnePerWorld = true,
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Connection)
            .WithHandle((world, id) => new GitHubObject(world, id))
            .WithRuntime(context => new ConnectionRuntime(context, _address))
            .WithAction<GitHubObject>("test", "Test connection", async (github, ct) => await github.TestAsync(ct));
        builder.AddScriptImport("ObjectWorld.Extensions.GitHub");
        builder.AddHelpResources(typeof(GitHubExtension).Assembly);
    }
}

/// <summary>Holds the world's one connection; nothing is sent while the world isn't trusted.</summary>
public sealed class ConnectionRuntime : ObjectRuntime
{
    private readonly Func<string?> _address;
    private readonly object _gate = new();
    private GitHubApi? _api;
    private bool _disposed;

    public ConnectionRuntime(ObjectRuntimeContext context, Func<string?> address) : base(context)
    {
        _address = address;
        context.Services.TrustChanged += OnTrustChanged;
    }

    /// <summary>Raised when the token or trust changed: what reads GitHub starts again, or stops.</summary>
    public event Action? Reset;

    /// <summary>The world's one connection.</summary>
    public static ConnectionRuntime Of(WorldRuntime world) =>
        world.CaptureSnapshot().Objects.Values.FirstOrDefault(o => o.TypeKey == GitHubExtension.ConnectionType) is { } connection
            ? world.GetRuntime<ConnectionRuntime>(connection.Id)
            : throw new InvalidOperationException("Add a GitHub object first.");

    public GitHubApi Api
    {
        get
        {
            if (!Context.Services.IsTrusted)
                throw new InvalidOperationException("The world isn't trusted, so it doesn't connect to GitHub.");
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _api ??= new GitHubApi(GitHubApi.Address(_address()), Token);
            }
        }
    }

    public bool HasToken => Context.World.GetSnapshot(Context.Id).GetProperty("tokenSecret").AsString().Trim().Length > 0;

    private string? Token()
    {
        var name = Context.World.GetSnapshot(Context.Id).GetProperty("tokenSecret").AsString().Trim();
        return name.Length == 0 ? null : Context.Services.Secrets.GetRequired(name, "The GitHub object");
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Contains("tokenSecret"))
            Drop();
    }

    private void OnTrustChanged(object? sender, EventArgs e) => Drop();

    // A new client forgets what the old token was answered.
    private void Drop()
    {
        lock (_gate)
        {
            _api?.Dispose();
            _api = null;
        }
        Reset?.Invoke();
    }

    public override ValueTask DisposeAsync()
    {
        Context.Services.TrustChanged -= OnTrustChanged;
        lock (_gate)
        {
            _disposed = true;
            _api?.Dispose();
            _api = null;
        }
        return ValueTask.CompletedTask;
    }
}

/// <summary>The world's GitHub connection. It changes nothing while <see cref="ReadOnly"/>, and asks before every change.</summary>
public sealed partial class GitHubObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The name of the secret holding the token; empty for none.</summary>
    public string TokenSecret
    {
        get => GetString("tokenSecret");
        set => Set("tokenSecret", WorldValue.Of(value));
    }

    /// <summary>While on, no run can be started again or cancelled.</summary>
    public bool ReadOnly
    {
        get => GetBool("readOnly");
        set => Set("readOnly", WorldValue.Of(value));
    }

    /// <summary>Checks that GitHub answers, and says how many requests are left.</summary>
    public async Task<string> TestAsync(CancellationToken cancellationToken = default)
    {
        using var json = await Api.GetAsync("/rate_limit", cancellationToken).ConfigureAwait(false);
        return Api.RateLimit is { } rate ? $"{rate.Remaining} of {rate.Limit} requests left" : "GitHub answers";
    }

    private GitHubApi Api => World.GetRuntime<ConnectionRuntime>(Id).Api;
}
