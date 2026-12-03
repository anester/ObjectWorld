using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>E1 "done when": an extension dropped in a folder is usable in the shell after approval.</summary>
public sealed class ExtensionStartupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "objectworld-tests", "startup", Guid.NewGuid().ToString("N"));
    private readonly ExtensionApprovalStore _approvals;
    private readonly ExtensionHostOptions _options;

    public ExtensionStartupTests()
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, "extensions")).FullName;
        _approvals = new ExtensionApprovalStore(Path.Combine(_dir, "approved.json"));
        _options = new ExtensionHostOptions { Roots = [root] };

        // tests/ObjectWorld.Desktop.Tests/bin/<Configuration>/<tfm>/ → tests/ObjectWorld.TestExtension/bin/<Configuration>/<tfm>/
        var output = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var build = Path.Combine(output.Parent!.Parent!.Parent!.Parent!.FullName, "ObjectWorld.TestExtension", "bin", output.Parent.Name, output.Name);
        var folder = Directory.CreateDirectory(Path.Combine(root, "test.extension")).FullName;
        foreach (var file in Directory.EnumerateFiles(build))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { } // loaded extension DLLs stay locked
    }

    [Fact]
    public async Task ApprovedExtension_AppearsInPalette_AndWorksFromTheWorkspace()
    {
        var discovered = ExtensionHost.Discover(_options);
        var approval = new ExtensionApprovalViewModel(ExtensionHost.PendingApproval(discovered, _approvals, _options), _approvals.Approvals);
        var row = Assert.Single(approval.Items);
        Assert.Contains("Greeter", row.Details.Replace("test.greeter", "Greeter"));
        Assert.False(row.Approve); // never pre-checked

        row.Approve = true;
        Assert.Equal(["test.extension"], approval.Apply(_approvals));

        var loaded = ExtensionHost.Load([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source], discovered, _approvals, _options);
        var environment = new WorldEnvironment(new ManualDispatcher(), loaded.Catalog);
        var shell = new ShellViewModel(() => environment.CreateWorld());
        using var scripting = new ScriptingViewModel(shell, environment.CreateCompiler());

        Assert.Contains(shell.PaletteTypes, t => t.Key == "test.greeter");
        Assert.True(shell.CreateFromPalette("test.greeter").Succeeded);

        scripting.WorkspaceText = """
            var g = World.Create<GreeterObject>("FromScript");
            g.Greeting = "extensions work";
            g.Shout()
            """;
        var run = scripting.RunAsync();
        shell.PumpUntil(() => run.IsCompleted);
        Assert.Equal(WorkspaceOutcome.Completed, (await run).Outcome);
        Assert.Contains("=> EXTENSIONS WORK!", scripting.Output);
    }

    // Synchronous on purpose: the deterministic dispatcher belongs to the test thread (see ManualDispatcher).
    private static T Pump<T>(ShellViewModel shell, Task<T> task)
    {
        shell.PumpUntil(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void InspectorAction_RunsInUntrustedWorld_RuntimeStateKeepsDocumentClean()
    {
        var discovered = ExtensionHost.Discover(_options);
        var d = discovered.Single();
        _approvals.Approve(d.Id, d.Manifest!.Version, d.Hash!);
        var environment = new WorldEnvironment(new ManualDispatcher(),
            ExtensionHost.Load([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source], discovered, _approvals, _options).Catalog);
        var shell = new ShellViewModel(() => environment.CreateWorld());
        using var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog);
        var dialogs = new FakeDialogs();
        using var document = new DocumentViewModel(shell, scripting, environment.CreateFileStore(), dialogs,
            new DocumentOptions { RecoveryDirectory = Path.Combine(_dir, "recovery") }, environment: environment);

        var file = Path.Combine(_dir, "data.txt");
        File.WriteAllText(file, "hello world");
        var reader = shell.World.Create("test.filereader", "Reader");
        reader.SetProperty("path", file);
        reader.SetBehavior("Completed", "Print(\"behavior ran\");");
        var label = shell.World.Create<Core.Handles.LabelObject>("Out");
        var worldPath = Path.Combine(_dir, "reader.oworld.json");
        dialogs.SavePaths.Enqueue(worldPath);
        Assert.True(Pump(shell, document.SaveAsync()));

        Assert.True(Pump(shell, document.OpenAsync(worldPath)));
        Assert.False(scripting.IsTrusted);
        shell.SelectedId = shell.World.Find("Reader").Id;

        var action = Assert.Single(shell.Inspector.Actions);
        Assert.Equal("Read file", action.Label);
        Assert.Contains(shell.Inspector.Properties, p => p.Key == "lastLength" && p.IsRuntimeOnly);
        Assert.True(Pump(shell, action.RunAsync()));
        shell.PumpUntil(() => scripting.Output.Contains("=> Read file: 11 bytes"));

        Assert.Equal(11L, shell.World.Find("Reader").GetProperty("lastLength").AsInt());
        Assert.False(document.IsDirty);                                   // runtime-only change
        Assert.Equal(0, scripting.Session.Behaviors.CompletedInvocations); // untrusted: Completed did not run
        Assert.Contains("lastLength", shell.Inspector.Properties.Select(p => p.Key));
        Assert.Equal("11", shell.Inspector.Properties.Single(p => p.Key == "lastLength").Text);
    }

    [Fact]
    public void UncheckedExtension_IsNotApproved_AndStaysPending()
    {
        var discovered = ExtensionHost.Discover(_options);
        var approval = new ExtensionApprovalViewModel(ExtensionHost.PendingApproval(discovered, _approvals, _options), _approvals.Approvals);

        Assert.Empty(approval.Apply(_approvals));
        Assert.Single(ExtensionHost.PendingApproval(discovered, _approvals, _options));
        var loaded = ExtensionHost.Load([BuiltInTypesExtension.Source], discovered, _approvals, _options);
        Assert.Equal(ExtensionState.AwaitingApproval, Assert.Single(loaded.Extensions).State);
    }

    [Fact]
    public void ExtensionsDialog_ShowsState_AndDisablingTakesEffectNextStart()
    {
        var discovered = ExtensionHost.Discover(_options);
        var d = discovered.Single();
        _approvals.Approve(d.Id, d.Manifest!.Version, d.Hash!);
        var loaded = ExtensionHost.Load([BuiltInTypesExtension.Source], discovered, _approvals, _options);
        var model = new ExtensionsViewModel(loaded.Extensions, _approvals, _options);

        var row = Assert.Single(model.Rows);
        Assert.Equal("Loaded", row.StateText);
        Assert.Contains("test.greeter", row.Details);
        Assert.StartsWith("1 loaded, 0 with problems", model.Summary);

        row.DisabledNextStart = true;
        Assert.True(row.PendingRestart);
        Assert.True(_approvals.IsDisabled("test.extension"));

        // "Next start": now disabled.
        var restarted = ExtensionHost.Load([BuiltInTypesExtension.Source], ExtensionHost.Discover(_options), _approvals, _options);
        Assert.Equal(ExtensionState.Disabled, Assert.Single(restarted.Extensions).State);
    }

    [Fact]
    public void ProblemExtensions_AreFlagged()
    {
        var info = new ExtensionInfo("bad.one", @"C:\x", null, null, ExtensionState.LoadFailed, "boom");
        var row = new ExtensionsViewModel([info], _approvals, _options).Rows.Single();

        Assert.True(row.IsProblem);
        Assert.False(row.CanToggle);
        Assert.Contains("boom", row.Details);
    }
}
