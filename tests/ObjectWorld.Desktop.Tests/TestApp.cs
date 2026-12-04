using Avalonia;
using Avalonia.Headless;
using Microsoft.Extensions.Time.Testing;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Scripting;

[assembly: AvaloniaTestApplication(typeof(ObjectWorld.Desktop.Tests.TestApp))]

namespace ObjectWorld.Desktop.Tests;

public static class TestApp
{
    // Roslyn compilation dominates test time; share one compiler and its cache.
    public static readonly ScriptCompiler Compiler = new();

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    /// <summary>A shell over a deterministic dispatcher owned by the calling thread.</summary>
    public static ShellViewModel CreateShell() =>
        new(() => WorldRuntime.CreateNew(new ManualDispatcher()));

    public static (ShellViewModel Shell, ScriptingViewModel Scripting, FakeTimeProvider Time) CreateScriptedShell()
    {
        var shell = CreateShell();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        return (shell, new ScriptingViewModel(shell, Compiler, time), time);
    }

    /// <summary>A main window whose prompts are scripted (unsaved changes are discarded on close).</summary>
    public static Views.MainWindow CreateWindow(ShellViewModel shell, ScriptingViewModel? scripting = null)
    {
        scripting ??= new ScriptingViewModel(shell, Compiler);
        return new Views.MainWindow(shell, scripting, Rendering.RendererRegistry.CreateBuiltIn(), CreateDocument(shell, scripting));
    }

    /// <summary>A document over a fresh library in the temp folder; never the user's own library.</summary>
    public static DocumentViewModel CreateDocument(ShellViewModel shell, ScriptingViewModel scripting, WorldEnvironment? environment = null, IDialogService? dialogs = null) =>
        new(shell, scripting,
            new Persistence.WorldLibrary(Path.Combine(Path.GetTempPath(), "objectworld-tests", "library", Guid.NewGuid().ToString("N")),
                registryFactory: environment is null ? null : environment.Catalog.CreateTypeRegistry),
            dialogs ?? new FakeDialogs(), environment: environment);

    /// <summary>Closes a window, letting a deferred close (after the unsaved-changes prompt) run.</summary>
    public static void CloseAndFlush(this Views.MainWindow window)
    {
        window.Close();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    public static ManualDispatcher Dispatcher(this ShellViewModel shell) => (ManualDispatcher)shell.World.Dispatcher;

    /// <summary>
    /// Copies an extension's build output into <paramref name="root"/>/<paramref name="folderName"/>, as a
    /// user would drop it in. <paramref name="projectDirectory"/> is relative to the repository root.
    /// </summary>
    public static string InstallExtension(string projectDirectory, string root, string folderName)
    {
        // tests/ObjectWorld.Desktop.Tests/bin/<Configuration>/<tfm>/ → <repo>/<projectDirectory>/bin/<Configuration>/<tfm>/
        var output = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var repo = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        var build = Path.Combine(repo, projectDirectory, "bin", output.Parent.Name, output.Name);
        var folder = Directory.CreateDirectory(Path.Combine(root, folderName)).FullName;
        foreach (var file in Directory.EnumerateFiles(build))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), overwrite: true);
        return folder;
    }

    public static void PumpUntil(this ShellViewModel shell, Func<bool> condition) =>
        Assert.True(shell.Dispatcher().RunUntil(condition, TimeSpan.FromSeconds(60)), "Timed out waiting for scripted work.");
}
