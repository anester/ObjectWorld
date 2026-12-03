using System.Runtime.Loader;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Extensions.Http.IntegrationTests;

/// <summary>
/// E7 "done when": REST calls against a local test server, with the extension loaded from a copied
/// folder into its own context and driven by scripts, as a user would.
/// </summary>
public sealed class HttpEndToEndTests(TestServer server) : IClassFixture<TestServer>, IDisposable
{
    private const string Token = "Bearer test-token-123456";

    private static readonly Lazy<ExtensionSource> Connector = new(() =>
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var repo = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        var build = Path.Combine(repo, "extensions", "ObjectWorld.Extensions.Http", "bin", output.Parent.Name, output.Name);
        var folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "http", Guid.NewGuid().ToString("N"), "objectworld.http");
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.EnumerateFiles(build))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    private readonly ManualDispatcher _dispatcher = new();
    private readonly InMemorySecretStore _secrets = new();
    private WorldRuntime? _world;
    private ScriptingSession? _session;
    private ObjectRuntimeManager? _runtimes;

    private WorldRuntime World => _world ??= Start();

    private WorldRuntime Start()
    {
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, Connector.Value]);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        _secrets.Set("api-token", Token);
        var world = WorldRuntime.CreateNew(_dispatcher, catalog.CreateTypeRegistry(), catalog.Handles);
        world.Diagnostics.Redactor = _secrets.CreateRedactor().Redact;
        _session = new ScriptingSession(world, new ScriptCompiler(catalog.ScriptAssemblies, catalog.ScriptImports), trusted: true, secrets: _secrets);
        _runtimes = new ObjectRuntimeManager(world, catalog, _session.Behaviors.Events, new ExtensionServices(world.Diagnostics, TimeProvider.System, _secrets));

        var api = world.Create("http.endpoint", "Api");
        api.SetProperty("baseUrl", server.BaseUrl);
        api.SetProperty("authSecret", "api-token");
        api.SetProperty("headers", WorldValue.FromObject(new Dictionary<string, object?> { ["X-Client"] = "objectworld-tests" }));
        var request = world.Create("http.request", "Req");
        request.SetReference("endpoint", api);
        return world;
    }

    private async Task<object?> Script(string code, CancellationToken cancellationToken = default)
    {
        var task = _session!.Workspace.RunAsync(code, null, _ => { }, cancellationToken);
        Assert.True(_dispatcher.RunUntil(() => task.IsCompleted, TimeSpan.FromMinutes(1)), "Timed out.");
        var result = await task;
        if (result.Outcome == WorkspaceOutcome.Threw)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(result.Exception!);
        Assert.True(result.Outcome == WorkspaceOutcome.Completed, $"{result.Outcome}: {result.Message} {string.Join("; ", result.Diagnostics)}");
        return result.ReturnValue;
    }

    private DataResult Published => World.GetRuntime<IDataSource>(World.Find("Req").Id).Current!;

    private void Configure(string method, string path, string itemsPath = "")
    {
        var request = World.Find("Req");
        request.SetProperty("method", method);
        request.SetProperty("path", path);
        request.SetProperty("itemsPath", itemsPath);
    }

    [Fact]
    public void Extension_LoadsInItsOwnContext()
    {
        Assert.IsType<ExtensionLoadContext>(AssemblyLoadContext.GetLoadContext(Connector.Value.Assembly!));
        Assert.Equal(ExtensionStatus.Registered, ExtensionCatalog.Build([BuiltInTypesExtension.Source, Connector.Value]).Extensions.Single(e => e.Id == "objectworld.http").Status);
    }

    [Fact]
    public async Task JsonArray_BecomesAPublishedTable()
    {
        _ = World;
        Configure("GET", "orders");

        var rows = await Script("""(await World.Find<HttpRequestObject>("Req").RunAsync(CancellationToken)).RowCount""");

        Assert.Equal(3, rows);
        var table = Published;
        Assert.Equal(["id", "customer", "total", "tags"], table.Columns.Select(c => c.Name));
        Assert.Equal([ValueKind.Int, ValueKind.String, ValueKind.Double, ValueKind.String], table.Columns.Select(c => c.Kind));
        Assert.Equal(WorldValue.Of("Ada"), table.GetValue(0, "customer"));
        Assert.True(table.GetValue(1, "total").IsNull);
        Assert.Equal(200L, World.Find("Req").GetProperty("lastStatus").AsInt());
    }

    [Fact]
    public async Task ItemsPath_FindsWrappedArrays_AndBodyKeepsEverything()
    {
        _ = World;
        Configure("GET", "wrapped", itemsPath: "data.items");

        var count = await Script("""
            var response = await World.Find<HttpRequestObject>("Req").SendAsync(CancellationToken);
            ((MapValue)response.Body).Entries["count"]
            """);

        Assert.Equal(WorldValue.Of(3L), count);
        Assert.Equal(3, Published.RowCount);
    }

    [Fact]
    public async Task PathParametersAndQuery_AreEncoded()
    {
        _ = World;
        var single = await Script("""
            var r = World.Find<HttpRequestObject>("Req");
            r.Path = "orders/{{id}}";
            r.SetParameter("id", 3);
            (await r.RunAsync(CancellationToken)).GetValue(0, "customer").AsString()
            """);
        Assert.Equal("Cleo", single);

        var echoed = await Script("""
            var r = World.Find<HttpRequestObject>("Req");
            r.Path = "search";
            r.SetQuery("q", "a&b=c");
            r.SetQuery("status", "{{s}}");
            r.SetParameter("s", "open");
            var body = (MapValue)(await r.SendAsync(CancellationToken)).Body;
            $"{body.Entries["q"]}|{body.Entries["status"]}"
            """);
        Assert.Equal("a&b=c|open", echoed);
    }

    [Fact]
    public async Task AuthSecret_IsSent_ButNeverLogged()
    {
        _ = World;
        var echoed = await Script("""((MapValue)await World.Find<HttpEndpointObject>("Api").GetJsonAsync("echo-auth")).Entries["auth"].AsString()""");
        Assert.Equal(Token, echoed);

        var extra = await Script("""((MapValue)await World.Find<HttpEndpointObject>("Api").GetJsonAsync("echo-auth")).Entries["extra"].AsString()""");
        Assert.Equal("objectworld-tests", extra);

        // A server that echoes the token into an error still can't put it in the logs.
        World.Diagnostics.Log(DiagnosticSeverity.Error, "test", $"server said {Token}");
        Assert.DoesNotContain(World.Diagnostics.Entries, e => e.Message.Contains("test-token-123456"));
    }

    [Fact]
    public async Task ReadOnly_RefusesPost_UntilAllowed_ThenBodyTemplateIsJsonEscaped()
    {
        _ = World;
        Configure("POST", "orders");
        World.Find("Req").SetProperty("body", """{"customer":"{{name}}"}""");
        World.Find("Req").SetProperty("parameters", WorldValue.FromObject(new Dictionary<string, object?> { ["name"] = "Dee \"quoted\"" }));

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => Script("""await World.Find<HttpRequestObject>("Req").SendAsync(CancellationToken)"""));
        Assert.Contains("read-only", refused.Message);

        World.Find("Api").SetProperty("readOnly", false);
        var received = await Script("""
            var response = await World.Find<HttpRequestObject>("Req").SendAsync(CancellationToken);
            $"{response.Status}|{((MapValue)response.Body).Entries["received"]}"
            """);
        Assert.Equal("201|{\"customer\":\"Dee \\u0022quoted\\u0022\"}", received);
    }

    [Fact]
    public async Task ErrorStatus_RaisesFailed_WithStatusAndExcerpt()
    {
        _ = World;
        Configure("GET", "missing");
        var label = World.Create<LabelObject>("Out");
        World.Find("Req").SetBehavior("Failed", """World.Find<LabelObject>("Out").Text = Event.Data!.ToString();""");

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => Script("""await World.Find<HttpRequestObject>("Req").RunAsync(CancellationToken)"""));

        Assert.Contains("HTTP 404", ex.Message);
        Assert.Contains("no such thing here", ex.Message);
        Assert.Equal(404L, World.Find("Req").GetProperty("lastStatus").AsInt());
        Assert.True(_dispatcher.RunUntil(() => label.Text.Contains("status: 404"), TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public async Task Cancellation_AndTimeout_StopSlowCalls()
    {
        _ = World;
        Configure("GET", "slow");
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var started = DateTime.UtcNow;
        var task = _session!.Workspace.RunAsync("""await World.Find<HttpRequestObject>("Req").RunAsync(CancellationToken)""", null, _ => { }, cts.Token);
        Assert.True(_dispatcher.RunUntil(() => task.IsCompleted, TimeSpan.FromSeconds(30)));
        Assert.Equal(WorkspaceOutcome.Canceled, (await task).Outcome);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10));

        World.Find("Api").SetProperty("timeoutSec", 1L);
        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => Script("""await World.Find<HttpRequestObject>("Req").RunAsync(CancellationToken)"""));
        Assert.Contains("did not respond within 1 s", timeout.Message);
    }

    [Fact]
    public async Task Redirects_AreNotFollowed_SoCredentialsStayOnTheHost()
    {
        _ = World;
        Configure("GET", "redirect");

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => Script("""await World.Find<HttpRequestObject>("Req").RunAsync(CancellationToken)"""));
        Assert.Contains("HTTP 302", ex.Message);
    }

    [Fact]
    public async Task AbsoluteUrlsInPaths_AreRefused()
    {
        _ = World;
        Configure("GET", "http://example.invalid/steal");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Script("""await World.Find<HttpRequestObject>("Req").RunAsync(CancellationToken)"""));
        Assert.Contains("must be relative", ex.Message);
    }

    [Fact]
    public async Task NonJson_And_ScalarArrays_HaveSensibleShapes()
    {
        _ = World;
        Configure("GET", "text");
        Assert.Equal("plain hello", await Script("""(await World.Find<HttpRequestObject>("Req").SendAsync(CancellationToken)).Body.AsString()"""));

        Configure("GET", "numbers");
        await Script("""await World.Find<HttpRequestObject>("Req").RunAsync(CancellationToken)""");
        Assert.Equal(["value"], Published.Columns.Select(c => c.Name));
        Assert.Equal(3, Published.RowCount);
    }

    [Fact]
    public void SendAction_RunsUntrusted()
    {
        _ = World;
        _session!.Trusted = false;
        Configure("GET", "orders");
        var action = ExtensionCatalog.Build([BuiltInTypesExtension.Source, Connector.Value]).ActionsFor("http.request").Single();

        object? result = null;
        var job = _session.Scheduler.TryEnqueue("action", async ct => result = await action.Run(World.Find("Req"), ct))!;
        Assert.True(_dispatcher.RunUntil(() => job.Completion.IsCompleted, TimeSpan.FromSeconds(30)));

        Assert.StartsWith("200 OK in", (string)result!);
        Assert.Contains("3 rows", (string)result!);
    }

    public void Dispose()
    {
        _world?.Close();
        _session?.Shutdown(TimeSpan.FromSeconds(5));
        _runtimes?.ShutdownAsync().GetAwaiter().GetResult();
    }
}
