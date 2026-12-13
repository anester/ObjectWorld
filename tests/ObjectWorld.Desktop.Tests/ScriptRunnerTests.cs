using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 19 §5. Runs only scripts written here, under %TEMP%.</summary>
public sealed class ScriptRunnerTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "scripts", Guid.NewGuid().ToString("N"));

    public ScriptRunnerTests()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "greet.ps1"), "param([Parameter(Mandatory)][string]$Name, [switch]$Loud, [string]$ApiToken)\r\nif ($Loud) { \"HELLO $Name\" } else { \"hello $Name\" }\r\nexit 3\r\n");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task ShowsTheCommand_RunsOnlyWhenAgreed_AndKeepsSecretsOut()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build([BuiltInTypesExtension.Source]));
        var world = environment.CreateWorld(new WorldIdentity(Guid.NewGuid(), ObjectId.New(), ObjectId.New()));
        using var closing = new CancellationTokenSource();
        var id = ObjectId.New();
        world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.ScriptRunner, "Runner", Id: id,
            InitialProperties: new Dictionary<string, WorldValue> { ["folder"] = WorldValue.Of(_folder) }));
        var runtime = new ScriptRunnerRuntime(new(world, id, null!, new ExtensionServices(world.Diagnostics, TimeProvider.System, null!), closing.Token));
        var questions = new List<string>();
        var answer = false;
        world.Alerts.Confirmer = (message, _, _) => { questions.Add(message); return Task.FromResult(answer); };
        var token = TestContext.Current.CancellationToken;

        Assert.Equal(["greet.ps1"], runtime.Scripts);
        var parameters = await runtime.ParametersAsync("greet.ps1", token);
        Assert.Equal(["Name", "Loud", "ApiToken"], parameters.Select(p => p.Name));
        Assert.True(parameters[0].Mandatory && parameters[1].IsSwitch && parameters[2].IsSecret);
        var arguments = new Dictionary<string, string> { ["Name"] = "a; exit 9", ["Loud"] = "true", ["ApiToken"] = "made-up-token" };

        Assert.Null(await runtime.RunAsync("greet.ps1", arguments, token));
        Assert.Equal(0, runtime.Log.Count);

        answer = true;
        Assert.Equal(3, await runtime.RunAsync("greet.ps1", arguments, token));
        var output = string.Join('\n', runtime.Log.Read().Lines);
        Assert.Contains("HELLO a; exit 9", output);
        Assert.DoesNotContain("made-up-token", output + questions[^1] + string.Join(' ', world.Activity.Entries));
        Assert.Contains("greet.ps1", Assert.Single(world.Activity.Entries).ToString());
        await Assert.ThrowsAsync<WorldException>(() => runtime.RunAsync("..\\other.ps1", arguments, token));
    }
}
