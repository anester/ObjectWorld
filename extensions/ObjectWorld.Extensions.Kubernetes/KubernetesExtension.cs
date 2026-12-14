using System.Text.Json;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Kubernetes.KubernetesExtension))]

namespace ObjectWorld.Extensions.Kubernetes;

public sealed class KubernetesExtension : IObjectWorldExtension
{
    public const string ClusterType = "k8s.cluster";

    private readonly Func<string, IKubeApi> _connect;

    public KubernetesExtension() : this(KubeApi.Open)
    {
    }

    /// <param name="connect">Opens a context; tests pass a fake cluster.</param>
    public KubernetesExtension(Func<string, IKubeApi> connect) => _connect = connect;

    public static readonly ObjectTypeDefinition Cluster = new(ClusterType, "Cluster", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("context", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(200))
            {
                Description = "The kubeconfig context to watch; empty for the file's current one.",
            },
            new PropertyDefinition("title", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(100))
            {
                Description = "Shown in the window's title, e.g. TEST or PRODUCTION; empty for the context's name.",
            },
            new PropertyDefinition("color", ValueKind.String, WorldValue.Of("#2F60C0"), validator: PropertyDefinition.MaxLength(30))
            {
                Description = "The colour of the band under the toolbar, so clusters don't look alike.",
            },
            new PropertyDefinition("readOnly", ValueKind.Bool, WorldValue.Of(true))
            {
                Description = "While on, nothing in the cluster can be changed.",
            },
            new PropertyDefinition("confirmByName", ValueKind.Bool, WorldValue.Of(false))
            {
                Description = "Also ask for the cluster's name to be typed before each change (for production).",
            },
        ])
    {
        Category = "Kubernetes",
        Icon = "Server",
        OnePerWorld = true,
        NamesWindow = true,
    };

    public const string ResourcesType = "k8s.resources";

    public static readonly ObjectTypeDefinition Resources = new(ResourcesType, "Resources", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("kind", ValueKind.String, WorldValue.Of("pods"), validator: PropertyDefinition.MaxLength(40))
            {
                Description = "pods, deployments, services, events, nodes, configmaps, secrets (key names only), statefulsets, daemonsets, jobs, ingresses or applications (Argo CD).",
            },
            new PropertyDefinition("namespace", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(100))
            {
                Description = "Empty for all namespaces.",
            },
            new PropertyDefinition("labels", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(500))
            {
                Description = "A label filter such as app=shop.",
            },
            .. DataSources.LiveProperties,
        ])
    {
        Category = "Kubernetes",
        Icon = "Table",
        Capabilities = [DataSources.Capability],
    };

    public const string LogsType = "k8s.logs";
    public const string DetailsType = "k8s.details";

    private static PropertyDefinition Setting(string name, string description, string initial = "") =>
        new(name, ValueKind.String, WorldValue.Of(initial), validator: PropertyDefinition.MaxLength(300)) { Description = description };

    public static readonly ObjectTypeDefinition Logs = new(LogsType, "Pod logs", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Setting("namespace", "The pod's namespace."),
            Setting("pod", "One pod; or leave empty and name a deployment."),
            Setting("deployment", "Follow every pod of this deployment."),
            Setting("container", "Which container's log; empty for the pod's default, else its first."),
            new PropertyDefinition("tail", ValueKind.Int, WorldValue.Of(200L), validator: v => v is IntValue { Value: >= 0 and <= 5000 } ? null : "Between 0 and 5000.")
            {
                Description = "How many earlier lines to start with.",
            },
        ])
    {
        StartsWithWorld = true,
        Category = "Kubernetes",
        Icon = "TextBulletList",
        Capabilities = [BuiltInTypes.LogSourceCapability],
    };

    public static readonly ObjectTypeDefinition Details = new(DetailsType, "Resource details", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Setting("kind", "pods, deployments, services, namespaces, …", "pods"),
            Setting("namespace", "The object's namespace."),
            Setting("objectName", "The object to show; bind it to a grid's row."),
            new PropertyDefinition("yaml", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The object as YAML; secret values are hidden." },
            new PropertyDefinition("events", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "Its events, newest first." },
        ])
    {
        StartsWithWorld = true,
        Category = "Kubernetes",
        Icon = "Document",
    };

    public const string HealthType = "k8s.health";

    public static readonly ObjectTypeDefinition Health = new(HealthType, "Cluster health", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Setting("namespace", "Only this namespace; empty for all."),
            Setting("ignoredNamespaces", "Namespaces to leave out, separated by commas."),
            new PropertyDefinition("pendingMinutes", ValueKind.Int, WorldValue.Of(5L), validator: v => v is IntValue { Value: >= 0 and <= 1440 } ? null : "Between 0 and 1440.")
            {
                Description = "A pod pending longer than this is a problem.",
            },
            .. HealthRules.All.Select(r => new PropertyDefinition(r.Property, ValueKind.String, WorldValue.Of(r.Default),
                validator: v => v is StringValue { Value: HealthRules.PopUp or HealthRules.List or HealthRules.Off } ? null : "popup, list or off.")
            {
                Description = $"{r.Label}: popup, list or off.",
            }),
            new PropertyDefinition("color", ValueKind.String, WorldValue.Of("gray"), persisted: false) { Description = "green, orange or red." },
            new PropertyDefinition("reasons", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "One line per problem." },
        ])
    {
        StartsWithWorld = true,
        Category = "Kubernetes",
        Icon = "ShieldCheckmark",
    };

    public const string PortForwardType = "k8s.portforward";

    private static PropertyDefinition PortSetting(string name, string description) =>
        new(name, ValueKind.Int, WorldValue.Of(0L), validator: v => v is IntValue { Value: >= 0 and <= 65535 } ? null : "A port number, 0 to 65535.") { Description = description };

    public static readonly ObjectTypeDefinition PortForward = new(PortForwardType, "Port-forward", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Setting("namespace", "The service's namespace."),
            Setting("service", "The service to reach; or leave empty and name a pod."),
            Setting("pod", "The pod to reach, if no service."),
            PortSetting("port", "The service's (or pod's) port."),
            PortSetting("localPort", "The local port; 0 picks a free one."),
            new PropertyDefinition("address", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The local address; bind an endpoint's baseUrl or a browser's url to it." },
        ])
    {
        StartsWithWorld = true,
        Category = "Kubernetes",
        Icon = "PlugConnected",
    };

    public const string SecretFormType = "k8s.secretform";

    public static readonly ObjectTypeDefinition SecretForm = new(SecretFormType, "Secret form", isVisual: true, isUserCreatable: true, ContainmentKind.None,
        [.. BuiltInTypes.GeometryProperties(420, 260)])
    {
        Category = "Kubernetes",
        Icon = "Key",
        StartsWithWorld = true,
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(SecretForm)
            .WithRuntime(context => new SecretFormRuntime(context));
        builder.AddRenderer(SecretFormType, (context, id) => new SecretFormView(context, id));
        builder.AddType(PortForward)
            .WithHandle((world, id) => new PortForwardObject(world, id))
            .WithRuntime(context => new PortForwardRuntime(context));
        builder.AddType(Health)
            .WithHandle((world, id) => new HealthObject(world, id))
            .WithRuntime(context => new HealthRuntime(context));
        builder.AddType(Logs)
            .WithHandle((world, id) => new PodLogsObject(world, id))
            .WithRuntime(context => new PodLogsRuntime(context));
        builder.AddType(Details)
            .WithHandle((world, id) => new DetailsObject(world, id))
            .WithRuntime(context => new DetailsRuntime(context));
        builder.AddType(Resources)
            .WithHandle((world, id) => new ResourcesObject(world, id))
            .WithRuntime(context => new ResourcesRuntime(context));
        builder.AddType(Cluster)
            .WithHandle((world, id) => new ClusterObject(world, id))
            .WithRuntime(context => new ClusterRuntime(context, _connect))
            .WithAction<ClusterObject>("test", "Test connection", async (cluster, ct) => await cluster.VersionAsync(ct));
        builder.AddScriptImport("ObjectWorld.Extensions.Kubernetes");
        builder.AddHelpResources(typeof(KubernetesExtension).Assembly);
    }
}

/// <summary>Holds the world's one connection; nothing is opened while the world isn't trusted.</summary>
public sealed class ClusterRuntime : ObjectRuntime
{
    private readonly Func<string, IKubeApi> _connect;
    private readonly object _gate = new();
    private IKubeApi? _api;
    private bool _disposed;

    public ClusterRuntime(ObjectRuntimeContext context, Func<string, IKubeApi> connect) : base(context)
    {
        _connect = connect;
        context.Services.TrustChanged += OnTrustChanged;
    }

    /// <summary>Raised when the connection was dropped: trust or the context changed.</summary>
    public event Action? Reset;

    public bool IsTrusted => Context.Services.IsTrusted;

    public ObjectId ClusterId => Context.Id;

    /// <summary>The world's one cluster.</summary>
    public static ClusterRuntime Of(WorldRuntime world) =>
        world.CaptureSnapshot().Objects.Values.FirstOrDefault(o => o.TypeKey == KubernetesExtension.ClusterType) is { } cluster
            ? world.GetRuntime<ClusterRuntime>(cluster.Id)
            : throw new InvalidOperationException("Add a Cluster object first.");

    public IKubeApi Api
    {
        get
        {
            if (!IsTrusted)
                throw new InvalidOperationException("The world isn't trusted, so it doesn't connect to a cluster.");
            var context = Context.World.GetSnapshot(Context.Id).GetProperty("context").AsString().Trim();
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _api ??= _connect(context);
            }
        }
    }

    public override void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        if (keys.Contains("context"))
            Drop();
    }

    private void OnTrustChanged(object? sender, EventArgs e)
    {
        if (!IsTrusted)
            Drop();
        else
            Reset?.Invoke();
    }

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

/// <summary>The world's cluster. It changes nothing while <see cref="ReadOnly"/>, and asks before every change.</summary>
public sealed partial class ClusterObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The kubeconfig context; empty for the file's current one.</summary>
    public string Context
    {
        get => GetString("context");
        set => Set("context", WorldValue.Of(value));
    }

    /// <summary>Shown in the window's title.</summary>
    public string Title
    {
        get => GetString("title");
        set => Set("title", WorldValue.Of(value));
    }

    /// <summary>The colour of the band under the toolbar.</summary>
    public string Color
    {
        get => GetString("color");
        set => Set("color", WorldValue.Of(value));
    }

    /// <summary>While on, nothing in the cluster can be changed.</summary>
    public bool ReadOnly
    {
        get => GetBool("readOnly");
        set => Set("readOnly", WorldValue.Of(value));
    }

    /// <summary>Also ask for the cluster's name before each change.</summary>
    public bool ConfirmByName
    {
        get => GetBool("confirmByName");
        set => Set("confirmByName", WorldValue.Of(value));
    }

    /// <summary>The server's version, e.g. to check that the cluster answers.</summary>
    public async Task<string> VersionAsync(CancellationToken cancellationToken = default)
    {
        using var json = await Api.GetAsync("/version", cancellationToken).ConfigureAwait(false);
        return KubeJson.Text(json.RootElement, "gitVersion");
    }

    /// <summary>The pods of a namespace (all when empty), optionally by labels such as <c>app=shop</c>.</summary>
    public Task<IReadOnlyList<PodInfo>> PodsAsync(string @namespace = "", string labels = "", CancellationToken cancellationToken = default) =>
        ListAsync("pods", @namespace, labels, KubeJson.Pod, cancellationToken);

    /// <summary>The deployments of a namespace (all when empty).</summary>
    public Task<IReadOnlyList<DeploymentInfo>> DeploymentsAsync(string @namespace = "", string labels = "", CancellationToken cancellationToken = default) =>
        ListAsync("deployments", @namespace, labels, KubeJson.Deployment, cancellationToken);

    /// <summary>The services of a namespace (all when empty).</summary>
    public Task<IReadOnlyList<ServiceInfo>> ServicesAsync(string @namespace = "", string labels = "", CancellationToken cancellationToken = default) =>
        ListAsync("services", @namespace, labels, KubeJson.Service, cancellationToken);

    /// <summary>The recent events of a namespace (all when empty).</summary>
    public Task<IReadOnlyList<EventInfo>> EventsAsync(string @namespace = "", CancellationToken cancellationToken = default) =>
        ListAsync("events", @namespace, "", KubeJson.Event, cancellationToken);

    /// <summary>The cluster's nodes.</summary>
    public Task<IReadOnlyList<NodeInfo>> NodesAsync(CancellationToken cancellationToken = default) =>
        ListAsync("nodes", "", "", KubeJson.Node, cancellationToken);

    private IKubeApi Api => World.GetRuntime<ClusterRuntime>(Id).Api;

    private async Task<IReadOnlyList<T>> ListAsync<T>(string kind, string @namespace, string labels, Func<JsonElement, T> read, CancellationToken cancellationToken)
    {
        using var json = await Api.GetAsync(KubePaths.List(kind, @namespace, labels), cancellationToken).ConfigureAwait(false);
        return [.. KubeJson.Array(json.RootElement, "items").Select(read)];
    }
}
