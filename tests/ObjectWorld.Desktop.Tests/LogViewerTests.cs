using Avalonia.Headless.XUnit;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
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
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        _scripting = new ScriptingViewModel(_shell, environment.CreateCompiler(), catalog: environment.Catalog);
        _host = new WorldViewHost(_shell, environment.CreateRenderers());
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
