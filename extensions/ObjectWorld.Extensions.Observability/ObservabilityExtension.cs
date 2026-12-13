using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Help;
using ObjectWorld.Extensions.Observability;

[assembly: ObjectWorldExtension(typeof(ObservabilityExtension))]

namespace ObjectWorld.Extensions.Observability;

/// <summary>A source of the Observability extension: its latest rows.</summary>
public abstract class ObservabilityObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The latest result, or null before the first one.</summary>
    public DataResult? Result => World.GetRuntime<IDataSource>(Id).Current;
}

/// <summary>A PromQL query.</summary>
public sealed class PrometheusObject(WorldRuntime world, ObjectId id) : ObservabilityObject(world, id);

/// <summary>Prometheus's firing alerts.</summary>
public sealed class PrometheusAlertsObject(WorldRuntime world, ObjectId id) : ObservabilityObject(world, id);

/// <summary>A LogQL query.</summary>
public sealed class LokiObject(WorldRuntime world, ObjectId id) : ObservabilityObject(world, id);

/// <summary>RabbitMQ's queues.</summary>
public sealed class RabbitMqObject(WorldRuntime world, ObjectId id) : ObservabilityObject(world, id);

/// <summary>Spec 20: Prometheus, Loki and RabbitMQ, watching only.</summary>
public sealed class ObservabilityExtension(Func<HttpMessageHandler> handler) : IObjectWorldExtension
{
    public ObservabilityExtension() : this(() => new SocketsHttpHandler())
    {
    }

    public static readonly ObjectTypeDefinition Prometheus = Type("obs.prometheus", "Prometheus query", 15,
    [
        Text("query", "", "PromQL."),
        Text("mode", "instant", "instant (a table) or range (series for the time-series chart)."),
        Number("minutes", 60, "How far back a range query goes."),
        Text("threshold", "", "Such as '> 1000' or '< 1'; empty for none."),
        Number("forMinutes", 0, "How long the threshold must be crossed before it alerts."),
        Text("thresholdAlert", "list", "popup, list or off."),
    ]);

    public static readonly ObjectTypeDefinition PrometheusAlerts = Type("obs.promalerts", "Prometheus alerts", 15,
    [
        Text("critical", "popup", "Alerts with severity critical: popup, list or off."),
        Text("others", "list", "All other alerts: popup, list or off."),
    ]);

    public static readonly ObjectTypeDefinition Loki = Type("obs.loki", "Loki logs", 2,
    [
        Text("query", "", "LogQL, such as {app=\"shop\"}."),
        Number("minutes", 15, "How far back to start."),
        new("follow", ValueKind.Bool, WorldValue.Of(true)) { Description = "Keep asking for new lines." },
    ]);

    public static readonly ObjectTypeDefinition RabbitMq = Type("obs.rabbitmq", "RabbitMQ queues", 5,
    [
        Text("thresholds", "", "Lines such as 'orders > 1000 for 5' (minutes); * is every other queue."),
        Text("thresholdAlert", "list", "popup, list or off."),
    ]);

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Prometheus).WithHandle((world, id) => new PrometheusObject(world, id)).WithRuntime(c => new PrometheusRuntime(c, handler));
        builder.AddType(PrometheusAlerts).WithHandle((world, id) => new PrometheusAlertsObject(world, id)).WithRuntime(c => new PrometheusAlertsRuntime(c, handler));
        builder.AddType(Loki).WithHandle((world, id) => new LokiObject(world, id)).WithRuntime(c => new LokiRuntime(c, handler));
        builder.AddType(RabbitMq).WithHandle((world, id) => new RabbitMqObject(world, id)).WithRuntime(c => new RabbitMqRuntime(c, handler));
        builder.AddScriptImport("ObjectWorld.Extensions.Observability");
        builder.AddHelpResources(typeof(ObservabilityExtension).Assembly);
    }

    private static ObjectTypeDefinition Type(string key, string name, int interval, PropertyDefinition[] properties) =>
        new(key, name, isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Text("address", "", "The server's URL, such as http://127.0.0.1:9090."),
            Text("authSecret", "", "The name of a secret holding 'user:password' or a bearer token; empty for none."),
            .. properties,
            Number("intervalSeconds", interval, "How often to ask."),
            .. DataSources.LiveProperties,
        ])
        {
            Category = "Observability",
            Icon = "Table",
            Capabilities = [DataSources.Capability],
            StartsWithWorld = true,
        };

    private static PropertyDefinition Text(string name, string value, string description) =>
        new(name, ValueKind.String, WorldValue.Of(value), validator: PropertyDefinition.MaxLength(4_000)) { Description = description };

    private static PropertyDefinition Number(string name, int value, string description) =>
        new(name, ValueKind.Int, WorldValue.Of(value)) { Description = description };
}
