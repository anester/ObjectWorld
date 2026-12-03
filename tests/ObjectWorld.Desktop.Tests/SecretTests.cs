using System.Text;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>E4 "done when": secret values never appear in world files, diagnostics or output.</summary>
public sealed class SecretTests : IDisposable
{
    private const string SecretValue = "Server=db;Password=Hunter2-Very-Secret";

    /// <summary>A careless connector: puts the resolved secret into logs and exceptions.</summary>
    private sealed class LeakyConnection(ObjectRuntimeContext context) : ObjectRuntime(context)
    {
        public string Connect()
        {
            var name = Self.GetProperty("connectionString").AsString();
            var value = Context.Services.Secrets.GetRequired(name, "this connection");
            Context.Services.Diagnostics.Log(DiagnosticSeverity.Info, "leaky", $"Connecting with {value}", Context.World.WorldId, Context.Id);
            throw new InvalidOperationException($"Login failed for '{value}'");
        }
    }

    private sealed class LeakyExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new ObjectTypeDefinition("leaky.connection", "Leaky", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                    [new PropertyDefinition("connectionString", ValueKind.String, WorldValue.Of("")) { Secret = true }]))
                .WithRuntime(ctx => new LeakyConnection(ctx))
                .WithAction(new ObjectActionDefinition("connect", "Connect", (handle, _) =>
                    Task.FromResult<object?>(handle.World.GetRuntime<LeakyConnection>(handle.Id).Connect())));
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "objectworld-tests", "secrets", Guid.NewGuid().ToString("N"));
    private readonly InMemorySecretStore _store = new();
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly WorldEnvironment _environment;

    public SecretTests()
    {
        Directory.CreateDirectory(_dir);
        _store.Set("orders-db", SecretValue);
        _environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("leaky", new LeakyExtension())]));
        _shell = new ShellViewModel(() => _environment.CreateWorld());
        _scripting = new ScriptingViewModel(_shell, _environment.CreateCompiler(), catalog: _environment.Catalog,
            secrets: _store, redact: _store.CreateRedactor().Redact);
    }

    public void Dispose()
    {
        _shell.World.Close();
        _scripting.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private T Pump<T>(Task<T> task)
    {
        _shell.PumpUntil(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void SecretValue_NeverReachesFilesDiagnosticsOrOutput()
    {
        var connection = _shell.World.Create("leaky.connection", "Orders DB");
        connection.SetProperty("connectionString", "orders-db");

        // Through the inspector action: the runtime logs and throws with the value in the text.
        _shell.SelectedId = connection.Id;
        Assert.False(Pump(Assert.Single(_shell.Inspector.Actions).RunAsync()));
        _shell.PumpUntil(() => _scripting.Output.Contains("Connect failed"));

        // A script that prints a secret it was allowed to read.
        _scripting.WorkspaceText = "Print(Secrets.Get(\"orders-db\")); Secrets.Get(\"orders-db\")";
        Pump(_scripting.RunAsync());

        var diagnostics = string.Join("\n", _shell.World.Diagnostics.Entries.Select(e => $"{e.Message} {e.ExceptionSummary}"));
        Assert.Contains("Connecting with ••••••", diagnostics);
        Assert.Contains("Login failed for '••••••'", diagnostics);
        Assert.DoesNotContain(SecretValue, diagnostics);
        Assert.DoesNotContain(SecretValue, _scripting.Output);
        Assert.Contains("=> ••••••", _scripting.Output);

        // The world file holds the secret's name only.
        var dialogs = new FakeDialogs();
        using var document = new DocumentViewModel(_shell, _scripting, _environment.CreateFileStore(), dialogs,
            new DocumentOptions { RecoveryDirectory = Path.Combine(_dir, "recovery") }, environment: _environment);
        var path = Path.Combine(_dir, "secrets.oworld.json");
        dialogs.SavePaths.Enqueue(path);
        Assert.True(Pump(document.SaveAsync()));
        var file = File.ReadAllText(path, Encoding.UTF8);
        Assert.Contains("\"orders-db\"", file);
        Assert.DoesNotContain("Hunter2", file);
    }

    [Fact]
    public void Inspector_ShowsSecretNames_NeverValues()
    {
        var connection = _shell.World.Create("leaky.connection");
        _shell.SelectedId = connection.Id;

        var row = Assert.Single(_shell.Inspector.Properties, p => p.Key == "connectionString");
        Assert.True(row.IsSecret);
        Assert.Equal(["orders-db"], _shell.Inspector.SecretNames);

        row.Text = "orders-db";
        Assert.True(row.Commit());
        Assert.Equal("orders-db", connection.GetProperty("connectionString").AsString());
        Assert.DoesNotContain(_shell.Inspector.Properties, p => p.Text.Contains("Hunter2"));
    }

    [Fact]
    public void ScriptSecrets_RequireATrustedWorld()
    {
        _scripting.Session.Trusted = false;
        _scripting.WorkspaceText = "Secrets.Get(\"orders-db\")";
        var result = Pump(_scripting.RunAsync());

        Assert.Equal(WorkspaceOutcome.Threw, result.Outcome);
        Assert.Contains("only available to scripts in a trusted world", result.Exception!.Message);

        _scripting.WorkspaceText = "string.Join(\",\", Secrets.Names)"; // names are not secret
        Assert.Equal("orders-db", Pump(_scripting.RunAsync()).ReturnValue);
    }

    [Fact]
    public void MissingSecret_GivesActionableMessage_WithoutAValue()
    {
        var connection = _shell.World.Create("leaky.connection");
        connection.SetProperty("connectionString", "prod-db");
        _shell.SelectedId = connection.Id;

        Pump(Assert.Single(_shell.Inspector.Actions).RunAsync());
        _shell.PumpUntil(() => _scripting.Output.Contains("Connect failed"));

        Assert.Contains("Secret 'prod-db' (used for this connection) is not set on this computer", _scripting.Output);
    }

    [Fact]
    public void SecretsDialog_AddsUpdatesAndDeletes_WithoutRevealingValues()
    {
        var model = new SecretsViewModel(_store);
        Assert.Equal(["orders-db"], model.Names);

        model.Name = "bad name!";
        model.Value = "x";
        Assert.False(model.Save());
        Assert.True(model.IsError);

        model.Name = "api-key";
        model.Value = "k-123456";
        Assert.True(model.Save());
        Assert.Equal("", model.Value);
        Assert.Equal(["api-key", "orders-db"], model.Names);
        Assert.True(_store.TryGet("api-key", out var stored) && stored == "k-123456");

        model.Name = "api-key";
        model.Value = "k-999999";
        Assert.True(model.Save());
        Assert.Equal("Updated 'api-key'.", model.Message);

        Assert.True(model.Delete("api-key"));
        Assert.Equal(["orders-db"], model.Names);
    }
}
