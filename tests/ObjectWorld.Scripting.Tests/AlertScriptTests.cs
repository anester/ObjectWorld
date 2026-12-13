using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;

namespace ObjectWorld.Scripting.Tests;

/// <summary>Spec 17 §6: <c>Alerts</c>, <c>Notify</c> and <c>Confirm</c> in scripts.</summary>
public sealed class AlertScriptTests : IDisposable
{
    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ScriptingSession _session;

    public AlertScriptTests()
    {
        _world = WorldRuntime.CreateNew(_dispatcher);
        _session = new ScriptingSession(_world, new ScriptCompiler(), trusted: true,
            options: new BehaviorEngineOptions { CancelAfter = TimeSpan.FromMilliseconds(400) });
    }

    public void Dispose()
    {
        _world.Close();
        _session.Dispose();
    }

    private void Pump(Func<bool> until) => Assert.True(_dispatcher.RunUntil(until, TimeSpan.FromSeconds(30)), "Timed out.");

    private LabelObject Run(string code)
    {
        var button = _world.Create<ButtonObject>("Go");
        var label = _world.Create<LabelObject>("Out");
        _world.ExecuteOrThrow(new BindBehaviorCommand(button.Id, SlotNames.Click, code));
        _session.Behaviors.Raise(button.Id, SlotNames.Click);
        return label;
    }

    [Fact]
    public void ABehavior_RaisesAlerts_AndNotifies()
    {
        var popups = new List<PopupMessage>();
        _world.Alerts.Popup += popups.Add;

        var label = Run("""
            Alerts.Raise(AlertSeverity.Critical, "Shop is down", "no replicas");
            Notify("Deploy done", "Shop");
            World.Find<LabelObject>("Out").Text = "ran";
            """);
        Pump(() => label.Text == "ran");

        Assert.Equal("Shop is down", Assert.Single(_world.Alerts.All).Title);
        Assert.Equal(["Shop is down", "Shop"], popups.Select(p => p.Title));
    }

    [Fact]
    public void Confirm_WaitsForTheUser_WithoutUsingUpTheScriptsTime()
    {
        var answer = new TaskCompletionSource<bool>();
        string? asked = null;
        _world.Alerts.Confirmer = (title, message, _) =>
        {
            asked = $"{title}|{message}";
            return answer.Task;
        };

        var label = Run("""
            var yes = await Confirm("Restart it?", "Shop");
            CancellationToken.ThrowIfCancellationRequested();
            World.Find<LabelObject>("Out").Text = yes ? "yes" : "no";
            """);
        Pump(() => asked is not null);
        // Longer than a behavior may run.
        Thread.Sleep(800);
        answer.SetResult(true);
        Pump(() => label.Text == "yes");

        Assert.Equal("Shop|Restart it?", asked);
    }
}
