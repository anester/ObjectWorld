using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Docker.DockerExtension))]

namespace ObjectWorld.Extensions.Docker;

public sealed class DockerExtension : IObjectWorldExtension
{
    public const string EngineType = "docker.engine";

    private readonly Func<IDockerApi> _connect;

    public DockerExtension() : this(DockerApi.Open)
    {
    }

    /// <param name="connect">Opens the engine; tests pass a fake one.</param>
    public DockerExtension(Func<IDockerApi> connect) => _connect = connect;

    // Where the engine is comes from DOCKER_HOST only: a world from elsewhere can't point it anywhere.
    public static readonly ObjectTypeDefinition Engine = new(EngineType, "Docker", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("readOnly", ValueKind.Bool, WorldValue.Of(true))
            {
                Description = "While on, no container can be started, stopped or removed.",
            },
        ])
    {
        Category = "Docker",
        Icon = "Server",
        OnePerWorld = true,
    };

    public const string ContainersType = "docker.containers";

    public static readonly ObjectTypeDefinition Containers = new(ContainersType, "Containers", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("kind", ValueKind.String, WorldValue.Of(DockerTables.Containers), validator: PropertyDefinition.MaxLength(20))
            {
                Description = "containers (with their Compose project), images or volumes.",
            },
            new PropertyDefinition("labels", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(500))
            {
                Description = "Only what has these labels, such as app=shop; several are separated by commas.",
            },
            .. DataSources.LiveProperties,
        ])
    {
        Category = "Docker",
        Icon = "Table",
        Capabilities = [DataSources.Capability],
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Containers)
            .WithHandle((world, id) => new ContainersObject(world, id))
            .WithRuntime(context => new ContainersRuntime(context));
        builder.AddType(Engine)
            .WithHandle((world, id) => new DockerObject(world, id))
            .WithRuntime(context => new EngineRuntime(context, _connect))
            .WithAction<DockerObject>("test", "Test connection", async (docker, ct) => await docker.VersionAsync(ct));
        builder.AddScriptImport("ObjectWorld.Extensions.Docker");
        builder.AddHelpResources(typeof(DockerExtension).Assembly);
    }
}

/// <summary>Holds the world's one connection; nothing is opened while the world isn't trusted.</summary>
public sealed class EngineRuntime : ObjectRuntime
{
    private readonly Func<IDockerApi> _connect;
    private readonly object _gate = new();
    private IDockerApi? _api;
    private bool _disposed;

    public EngineRuntime(ObjectRuntimeContext context, Func<IDockerApi> connect) : base(context)
    {
        _connect = connect;
        context.Services.TrustChanged += OnTrustChanged;
    }

    /// <summary>Raised when trust changed: what followed the engine starts again, or stops.</summary>
    public event Action? Reset;

    /// <summary>The world's one engine.</summary>
    public static EngineRuntime Of(WorldRuntime world) =>
        world.CaptureSnapshot().Objects.Values.FirstOrDefault(o => o.TypeKey == DockerExtension.EngineType) is { } engine
            ? world.GetRuntime<EngineRuntime>(engine.Id)
            : throw new InvalidOperationException("Add a Docker object first.");

    public IDockerApi Api
    {
        get
        {
            if (!Context.Services.IsTrusted)
                throw new InvalidOperationException("The world isn't trusted, so it doesn't connect to Docker.");
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _api ??= _connect();
            }
        }
    }

    private void OnTrustChanged(object? sender, EventArgs e)
    {
        if (!Context.Services.IsTrusted)
        {
            lock (_gate)
            {
                _api?.Dispose();
                _api = null;
            }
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

/// <summary>The local Docker engine. It changes nothing while <see cref="ReadOnly"/>, and asks before every change.</summary>
public sealed partial class DockerObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>While on, no container can be changed.</summary>
    public bool ReadOnly
    {
        get => GetBool("readOnly");
        set => Set("readOnly", WorldValue.Of(value));
    }

    /// <summary>The engine's version, e.g. to check that it answers.</summary>
    public async Task<string> VersionAsync(CancellationToken cancellationToken = default)
    {
        using var json = await Api.GetAsync("/version", cancellationToken).ConfigureAwait(false);
        return json.RootElement.TryGetProperty("Version", out var version) ? version.GetString() ?? "" : "";
    }

    private IDockerApi Api => World.GetRuntime<EngineRuntime>(Id).Api;
}
