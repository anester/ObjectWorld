using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Scripting wired through the shell: workspace, button clicks, behavior editor, clocks, world replacement.</summary>
public class ScriptingIntegrationTests
{
    private const string CounterSetup = """"
        var count = World.Create<CounterObject>("Count");
        var label = World.Create<LabelObject>("CountLabel");
        label.Text = "0";
        var button = World.Create<ButtonObject>("Increment");
        button.SetReference("counter", count.Id);
        button.SetReference("label", label.Id);
        button.SetBehavior("Click", """
            var counter = World.Get<CounterObject>(Self.GetReference("counter"));
            var label = World.Get<LabelObject>(Self.GetReference("label"));
            counter.Value++;
            label.Text = counter.Value.ToString();
            """);
        "ok"
        """";

    private static async Task<WorkspaceResult> Run(ShellViewModel shell, ScriptingViewModel scripting, string code)
    {
        scripting.WorkspaceText = code;
        var task = scripting.RunAsync();
        shell.PumpUntil(() => task.IsCompleted);
        return await task;
    }

    [Fact]
    public async Task Workspace_RunsScript_AndReportsOutput()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;

        var result = await Run(shell, scripting, CounterSetup);

        Assert.Equal(WorkspaceOutcome.Completed, result.Outcome);
        Assert.Contains("=> ok", scripting.Output);
        Assert.False(scripting.IsRunning);
        Assert.Contains(shell.Explorer.Nodes, n => n.Name == "Increment");
    }

    [AvaloniaFact]
    public async Task ProductionDispatcher_RunsCounterExampleEndToEnd()
    {
        // Same wiring as App: the Avalonia UI thread owns the world, scripts marshal writes onto it.
        var shell = new ShellViewModel(() => Core.Runtime.WorldRuntime.CreateNew(new AvaloniaWorldDispatcher()));
        using var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        void PumpUntil(Func<bool> done)
        {
            var deadline = DateTime.UtcNow.AddSeconds(60);
            while (!done() && DateTime.UtcNow < deadline)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(2);
            }
            Assert.True(done(), "Timed out on the Avalonia dispatcher.");
        }

        scripting.WorkspaceText = CounterSetup;
        var run = scripting.RunAsync();
        PumpUntil(() => run.IsCompleted);
        Assert.Equal(WorkspaceOutcome.Completed, (await run).Outcome);

        var label = shell.World.Find<LabelObject>("CountLabel");
        shell.Mode = CanvasMode.Interact;
        shell.RaiseObjectEvent(shell.World.Find("Increment").Id, SlotNames.Click);
        PumpUntil(() => label.Text == "1");
        Assert.Equal(1, shell.World.Find<CounterObject>("Count").Value);
    }

    [Fact]
    public async Task Workspace_ReportsCompileErrorsWithPositions()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;

        var result = await Run(shell, scripting, "var x = 1;\nvar y = ;");

        Assert.Equal(WorkspaceOutcome.CompileFailed, result.Outcome);
        Assert.Contains("(2,9): error", scripting.Output);
        Assert.Contains("Not run", scripting.Output);
    }

    [Fact]
    public async Task Workspace_SeesShellSelection()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var note = shell.World.Create<NoteObject>("Picked");
        shell.SelectedId = note.Id;

        await Run(shell, scripting, "Selected!.Name");

        Assert.Contains("=> Picked", scripting.Output);
    }

    [Fact]
    public async Task Workspace_PrintedLinesPrecedeResult()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;

        await Run(shell, scripting, "Print(\"first\"); Print(\"second\"); \"last\"");

        var output = scripting.Output;
        Assert.True(output.IndexOf("first") < output.IndexOf("second") && output.IndexOf("second") < output.IndexOf("=> last"), output);
    }

    [AvaloniaFact]
    public void ClickingButtonInInteractMode_RunsBehavior() // A04 through the UI path
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        using var host = new WorldViewHost(shell, RendererRegistry.CreateBuiltIn());
        var count = shell.World.Create<CounterObject>("Count");
        var label = shell.World.Create<LabelObject>("CountLabel");
        var button = shell.World.Create<ButtonObject>("Increment");
        button.SetReference("counter", count);
        button.SetReference("label", label);
        button.SetBehavior(SlotNames.Click, """
            var counter = World.Get<CounterObject>(Self.GetReference("counter"));
            counter.Value++;
            World.Get<LabelObject>(Self.GetReference("label")).Text = counter.Value.ToString();
            """);
        var buttonView = Assert.IsType<ButtonView>(host.Views[button.Id]);
        var labelView = Assert.IsType<LabelView>(host.Views[label.Id]);

        buttonView.Click(); // design mode: ignored
        shell.Mode = CanvasMode.Interact;
        buttonView.Click();
        shell.PumpUntil(() => labelView.DisplayedText == "1");

        Assert.Equal(1, count.Value);
    }

    [Fact]
    public async Task BehaviorEditor_RejectsInvalidSource_KeepingActiveBehavior() // A06 through the inspector
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var button = shell.World.Create<ButtonObject>();
        button.SetBehavior(SlotNames.Click, "Print(1);");
        shell.SelectedId = button.Id;
        var row = Assert.Single(shell.Inspector.Behaviors);

        row.Draft = "Print(2;";
        var apply = row.ApplyAsync();
        shell.PumpUntil(() => apply.IsCompleted);

        Assert.False(await apply);
        Assert.Contains("(1,8): error", row.Error);
        Assert.Equal("Print(1);", button.GetBehavior(SlotNames.Click)!.Source);
        Assert.True(row.IsDirty);

        row.Draft = "Print(2);";
        apply = row.ApplyAsync();
        shell.PumpUntil(() => apply.IsCompleted);

        Assert.True(await apply);
        Assert.Null(row.Error);
        Assert.Equal("Print(2);", button.GetBehavior(SlotNames.Click)!.Source);
        Assert.Same(row, shell.Inspector.Behaviors[0]);
        Assert.Equal("Print(2);", row.Active?.Source);
        Assert.False(row.IsDirty);
    }

    [Fact]
    public void BehaviorEditor_TogglesAndRemovesSlot()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var button = shell.World.Create<ButtonObject>();
        button.SetBehavior(SlotNames.Click, "Print(1);");
        shell.SelectedId = button.Id;
        var row = shell.Inspector.Behaviors[0];

        row.SetEnabled(false);
        Assert.False(button.GetBehavior(SlotNames.Click)!.Enabled);
        Assert.False(row.Enabled);

        row.Remove();
        Assert.Null(button.GetBehavior(SlotNames.Click));
        Assert.False(row.IsBound);
        Assert.Equal("", row.Draft);
    }

    [AvaloniaFact]
    public void ClockView_UpdatesOnTicks()
    {
        var (shell, scripting, time) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        using var host = new WorldViewHost(shell, RendererRegistry.CreateBuiltIn());
        var clock = shell.World.Create<ClockObject>();
        clock.Format = "HH:mm:ss.fff";
        var view = Assert.IsType<ClockView>(host.Views[clock.Id]);

        time.Advance(TimeSpan.FromSeconds(1));
        shell.Dispatcher().RunPending();
        var expected = new DateTimeOffset(2026, 12, 3, 9, 0, 1, TimeSpan.Zero).ToLocalTime().ToString("HH:mm:ss.fff");

        Assert.Equal(expected, view.DisplayedText);
    }

    [Fact]
    public void SafeMode_StopsBehaviors_AndShowsInStatus()
    {
        var (shell, scripting, _) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        var button = shell.World.Create<ButtonObject>();
        var counter = shell.World.Create<CounterObject>();
        button.SetReference("c", counter);
        button.SetBehavior(SlotNames.Click, """World.Get<CounterObject>(Self.GetReference("c")).Value++;""");

        scripting.SafeMode = true;
        shell.RaiseObjectEvent(button.Id, SlotNames.Click);
        shell.Dispatcher().RunPending();

        Assert.Equal(0, scripting.Session.Behaviors.CompletedInvocations);
        Assert.False(scripting.Session.BehaviorsActive);
    }

    [Fact]
    public void NewWorld_StartsFreshSession_AndStopsOldOne() // A15 (session lifecycle)
    {
        var (shell, scripting, time) = TestApp.CreateScriptedShell();
        using var _ = scripting;
        shell.World.Create<ClockObject>();
        var oldSession = scripting.Session;

        shell.NewWorld();

        Assert.NotSame(oldSession, scripting.Session);
        Assert.True(oldSession.Scheduler.IsStopped);
        Assert.Empty(oldSession.Clocks.ActiveClocks);
        Assert.Same(shell.World, scripting.Session.World);
        Assert.Same(scripting.Session.SharedCode, shell.World.BehaviorValidator);

        var ticks = 0;
        shell.HostEventRaised += (_, _) => ticks++;
        time.Advance(TimeSpan.FromSeconds(5));
        shell.Dispatcher().RunPending();
        Assert.Equal(0, ticks);
    }
}
