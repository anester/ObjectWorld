using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using static ObjectWorld.Core.Schema.PropertyDefinition;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Http.HttpExtension))]

namespace ObjectWorld.Extensions.Http;

public sealed class HttpExtension : IObjectWorldExtension
{
    public static ObjectTypeDefinition Endpoint { get; } = new("http.endpoint", "HTTP endpoint", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("baseUrl", ValueKind.String, WorldValue.Of("https://"), validator: MaxLength(2000))
            {
                Description = "Base URL; every request's path is resolved under it and may not leave its host.",
            },
            new PropertyDefinition("authHeader", ValueKind.String, WorldValue.Of("Authorization"), validator: MaxLength(100))
            {
                Description = "Header that carries the secret, e.g. Authorization or X-Api-Key.",
            },
            new PropertyDefinition("authSecret", ValueKind.String, WorldValue.Of(""), validator: MaxLength(SecretNames.MaxLength))
            {
                Secret = true,
                Description = "Secret whose value is sent in the auth header (e.g. 'Bearer …'). Leave empty for none.",
            },
            new PropertyDefinition("headers", ValueKind.Map, WorldValue.Map([]))
            {
                Description = "Extra headers sent with every request (name → value). Not for secrets.",
            },
            new PropertyDefinition("timeoutSec", ValueKind.Int, WorldValue.Of(30L), validator: Range(1, 600)) { Description = "Seconds to wait for a response, 1 to 600." },
            new PropertyDefinition("readOnly", ValueKind.Bool, WorldValue.Of(true))
            {
                Description = "Only send GET and HEAD. Other methods are refused before any request is made.",
            },
        ])
    {
        Category = "Web",
        Icon = "Globe",
        Capabilities = [DataSources.ConnectionCapability],
    };

    public static ObjectTypeDefinition Request { get; } = new("http.request", "HTTP request", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("method", ValueKind.String, WorldValue.Of("GET"), validator: MaxLength(16)) { Description = "HTTP method: GET, HEAD, or with readOnly off on the endpoint also POST, PUT, PATCH or DELETE." },
            new PropertyDefinition("path", ValueKind.String, WorldValue.Of(""), validator: MaxLength(4000))
            {
                Description = "Path under the endpoint's baseUrl, e.g. orders/{{id}} ({{name}} comes from 'parameters', URL-encoded).",
            },
            new PropertyDefinition("query", ValueKind.Map, WorldValue.Map([])) { Description = "Query string values (name → value)." },
            new PropertyDefinition("parameters", ValueKind.Map, WorldValue.Map([])) { Description = "Values for {{name}} placeholders in path, query and body." },
            new PropertyDefinition("body", ValueKind.String, WorldValue.Of(""), validator: MaxLength(1_000_000))
            {
                Multiline = true,
                Description = "Request body template; {{name}} placeholders are JSON-escaped.",
            },
            new PropertyDefinition("contentType", ValueKind.String, WorldValue.Of("application/json"), validator: MaxLength(200)) { Description = "Content type of the body, application/json by default." },
            new PropertyDefinition("itemsPath", ValueKind.String, WorldValue.Of(""), validator: MaxLength(500))
            {
                Description = "Where the rows are in the JSON response, e.g. data.items. Empty uses the whole response.",
            },
            new PropertyDefinition("maxRows", ValueKind.Int, WorldValue.Of(10_000L), validator: Range(1, 1_000_000)) { Description = "Rows of the response table are cut off after this many." },
            new PropertyDefinition("lastStatus", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "HTTP status code of the last response; not saved." },
            .. DataSources.AutoRefreshProperties,
            new PropertyDefinition("lastRunAt", ValueKind.DateTime, WorldValue.Null, allowNull: true, persisted: false) { Description = "When the request was last sent; not saved." },
            new PropertyDefinition("rowCount", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "Rows in the last response table; not saved." },
            new PropertyDefinition("elapsedMs", ValueKind.Int, WorldValue.Of(0L), persisted: false) { Description = "How long the last request took, in milliseconds; not saved." },
            new PropertyDefinition("lastError", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The last error, or empty after a success; not saved." },
        ],
        ["Completed", "Failed"])
    {
        Category = "Web",
        Icon = "Send",
        Capabilities = [DataSources.Capability],
        ReferenceSlots = [new("endpoint") { Description = "The endpoint whose base URL and credentials to use.", TargetTypes = ["http.endpoint"] }],
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Endpoint)
            .WithHandle((world, id) => new HttpEndpointObject(world, id))
            .WithRuntime(context => new HttpEndpointRuntime(context));
        builder.AddType(Request)
            .WithHandle((world, id) => new HttpRequestObject(world, id))
            .WithRuntime(context => new HttpRequestRuntime(context))
            .WithAction<HttpRequestObject>("send", "Send", async (request, ct) =>
            {
                var response = await request.SendAsync(ct);
                return $"{response.Status} {response.Reason} in {response.Elapsed.TotalMilliseconds:0} ms; {response.Table}";
            });
        builder.AddScriptImport("ObjectWorld.Extensions.Http");
        builder.AddHelpResources(typeof(HttpExtension).Assembly);
    }
}

/// <summary>The outcome of one request. <see cref="Body"/> is parsed JSON, or the text for other content types.</summary>
public sealed record HttpResult(int Status, string Reason, WorldValue Body, DataResult Table, TimeSpan Elapsed)
{
    public bool IsSuccess => Status is >= 200 and < 300;
}

public sealed class HttpEndpointObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>Every request's path is resolved under this URL.</summary>
    public string BaseUrl
    {
        get => GetString("baseUrl");
        set => Set("baseUrl", WorldValue.Of(value));
    }

    /// <summary>Only GET and HEAD are sent while this is on.</summary>
    public bool ReadOnly
    {
        get => GetBool("readOnly");
        set => Set("readOnly", WorldValue.Of(value));
    }

    /// <summary>The name of the secret sent in the auth header (not its value).</summary>
    public string AuthSecret
    {
        get => GetString("authSecret");
        set => Set("authSecret", WorldValue.Of(value));
    }

    /// <summary>GETs a path under the base URL and returns the parsed JSON.</summary>
    public async Task<WorldValue> GetJsonAsync(string path, CancellationToken cancellationToken = default) =>
        (await World.GetRuntime<HttpEndpointRuntime>(Id).SendAsync(new HttpCall("GET", path), cancellationToken)).Body;

    /// <summary>Sends any request under the base URL (subject to readOnly).</summary>
    public Task<HttpResult> SendAsync(string method, string path, string? jsonBody = null, CancellationToken cancellationToken = default) =>
        World.GetRuntime<HttpEndpointRuntime>(Id).SendAsync(new HttpCall(method, path, Body: jsonBody ?? ""), cancellationToken);
}

public sealed class HttpRequestObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>HTTP method, GET by default.</summary>
    public string Method
    {
        get => GetString("method");
        set => Set("method", WorldValue.Of(value));
    }

    /// <summary>Path under the endpoint's base URL; {{name}} placeholders come from the parameters.</summary>
    public string Path
    {
        get => GetString("path");
        set => Set("path", WorldValue.Of(value));
    }

    /// <summary>Request body template; {{name}} placeholders are JSON-escaped.</summary>
    public string Body
    {
        get => GetString("body");
        set => Set("body", WorldValue.Of(value));
    }

    /// <summary>Sets the value of a {{name}} placeholder.</summary>
    public void SetParameter(string name, object? value) => SetMapEntry("parameters", name, value);

    /// <summary>Sets a query-string value.</summary>
    public void SetQuery(string name, object? value) => SetMapEntry("query", name, value);

    private void SetMapEntry(string property, string name, object? value)
    {
        var entries = GetProperty(property) is MapValue map ? map.Entries.ToDictionary(StringComparer.Ordinal) : [];
        entries[name] = WorldValue.FromObject(value);
        Set(property, WorldValue.Map(entries));
    }

    /// <summary>HTTP status of the last response, or 0.</summary>
    public long LastStatus => GetInt("lastStatus");
    /// <summary>The last error, or empty after a success.</summary>
    public string LastError => GetString("lastError");
    /// <summary>The last response table, or null before the first send.</summary>
    public DataResult? Result => World.GetRuntime<HttpRequestRuntime>(Id).Current;

    /// <summary>Sends the request and returns the full response: status, parsed body and table.</summary>
    public Task<HttpResult> SendAsync(CancellationToken cancellationToken = default) =>
        World.GetRuntime<HttpRequestRuntime>(Id).SendAsync(cancellationToken);

    /// <summary>Sends and returns the response as a table (as shown in a bound grid).</summary>
    public async Task<DataResult> RunAsync(CancellationToken cancellationToken = default) => (await SendAsync(cancellationToken)).Table;
}
