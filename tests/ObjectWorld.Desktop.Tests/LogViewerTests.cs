using Avalonia.Headless.XUnit;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Extensibility;
using ObjectWorld.Core.Logs;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 17 §4: the log viewer.</summary>
public sealed class LogViewerTests : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly WorldViewHost _host;

    public LogViewerTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("fake", new FakeLogExtension())]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        _scripting = new ScriptingViewModel(_shell, environment.CreateCompiler(), catalog: environment.Catalog);
        _host = new WorldViewHost(_shell, environment.CreateRenderers());
    }

    public sealed class FakeLogRuntime(ObjectRuntimeContext context) : ObjectRuntime(context), ILogChoices
    {
        public LogBuffer Log { get; } = new();
        public IReadOnlyList<LogChoice> Choices { get; private set; } = [];
        public string Chosen { get; private set; } = "";
        public List<string> Picked { get; } = [];
        public event Action? ChoicesChanged;

        public void Offer(params string[] names)
        {
            Choices = [.. names.Select(n => new LogChoice(n, n))];
            Chosen = names.FirstOrDefault() ?? "";
            ChoicesChanged?.Invoke();
        }

        public void Choose(string key)
        {
            Picked.Add(key);
            Chosen = key;
            ChoicesChanged?.Invoke();
        }
    }

    private sealed class FakeLogExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) =>
            builder.AddType(new ObjectTypeDefinition("fake.log", "Fake log", isVisual: false, isUserCreatable: true, ContainmentKind.None, [])
                { Capabilities = [BuiltInTypes.LogSourceCapability] })
                .WithRuntime(context => new FakeLogRuntime(context));
    }

    [AvaloniaFact]
    public void ASourceWithSeveralLogs_GetsAList_ThatPicksOne()
    {
        var (log, view) = Create();
        var source = _shell.World.Create("fake.log", "Pod");
        _shell.World.ExecuteOrThrow(new SetReferenceCommand(log.Id, "source", source.Id));
        Flush(view);
        var runtime = _shell.World.GetRuntime<FakeLogRuntime>(source.Id);

        runtime.Offer("web");
        Flush(view);
        Assert.Empty(view.Choices);

        runtime.Offer("web", "proxy");
        Flush(view);
        Assert.Equal(["web", "proxy"], view.Choices.Select(c => c.Key));
        Assert.Empty(runtime.Picked);

        view.Choose("proxy"); // design mode: nothing
        Assert.Empty(runtime.Picked);
        runtime.Offer("web", "proxy");
        Flush(view);

        _shell.Mode = CanvasMode.Interact;
        view.Choose("proxy");
        Assert.Equal(["proxy"], runtime.Picked);
    }

    public void Dispose()
    {
        _host.Dispose();
        _shell.World.Close();
        _scripting.Dispose();
    }

    private (LogViewObject Log, LogViewerView View) Create()
    {
        var log = _shell.World.Create<LogViewObject>("Log");
        _shell.Dispatcher().RunPending();
        return (log, (LogViewerView)_host.Views[log.Id]);
    }

    private void Flush(LogViewerView view)
    {
        _shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        view.Refresh();
    }

    [AvaloniaFact]
    public void AppendedLines_AreShown_Searched_AndPaused()
    {
        var (log, view) = Create();
        var saved = _shell.World.PersistentRevision;
        log.Append("2026-01-01 INFO started\n2026-01-01 ERROR no room");
        Flush(view);

        Assert.Equal(["2026-01-01 INFO started", "2026-01-01 ERROR no room"], view.Lines.Select(l => l.Text));
        Assert.Equal([LogLevel.Info, LogLevel.Error], view.Lines.Select(l => l.Level));
        Assert.Equal(saved, _shell.World.PersistentRevision);

        log.Search = "room";
        Flush(view);
        Assert.Single(view.Lines);
        Assert.StartsWith("1 of 2 lines", view.FooterText);

        log.Search = "";
        log.Paused = true;
        Flush(view);
        log.Append("later");
        Flush(view);
        Assert.Equal(2, view.Lines.Count);
        Assert.Contains("paused", view.FooterText);

        log.Paused = false;
        Flush(view);
        Assert.Equal("later", view.Lines[^1].Text);
        Assert.Equal(3, log.Lines.Count);
        Assert.EndsWith("later", view.SelectedText());

        log.Clear();
        Flush(view);
        Assert.Empty(view.Lines);
    }

    [AvaloniaFact]
    public void Source_ShowsAnotherLog()
    {
        var other = _shell.World.Create<LogViewObject>("Other");
        var (log, view) = Create();
        log.Append("mine");
        other.Append("theirs");

        log.SetReference("source", other);
        Flush(view);
        Assert.Equal(["theirs"], view.Lines.Select(l => l.Text));

        log.ClearReference("source");
        Flush(view);
        Assert.Equal(["mine"], view.Lines.Select(l => l.Text));
    }
}

/// <summary>Apart from the class above: its constructor builds UI objects, which only tests on the UI thread may do.</summary>
public class LogLineTests
{
    [Theory]
    [InlineData("12:00 [WARN] disk", LogLevel.Warning)]
    [InlineData("level=debug msg=x", LogLevel.Debug)]
    [InlineData("{\"level\":\"error\"}", LogLevel.Error)]
    [InlineData("INFO retry after error", LogLevel.Info)]
    [InlineData("errand done", LogLevel.Info)]
    public void Levels(string line, LogLevel level) => Assert.Equal(level, LogLine.LevelOf(line));
}
