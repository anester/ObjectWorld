using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop;

/// <summary>
/// Usage: <c>ObjectWorld.Desktop [--safe-mode] [world.oworld.json]</c>.
/// A world given on the command line opens untrusted, like any opened file. <c>--safe-mode</c> starts
/// with all authored behavior disabled and clocks paused: the recovery path for a world that misbehaves.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect();
}

public sealed record StartupOptions(string? WorldPath, bool SafeMode)
{
    public static StartupOptions Parse(IReadOnlyList<string> args) => new(
        args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)),
        args.Contains("--safe-mode", StringComparer.OrdinalIgnoreCase));
}

public sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var startup = StartupOptions.Parse(desktop.Args ?? []);
            // Extension discovery and loading arrive in E1; for now the catalog holds the built-ins,
            // registered through the same public API extensions use.
            var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]);
            var environment = new WorldEnvironment(new AvaloniaWorldDispatcher(), catalog);
            var shell = new ShellViewModel(() => environment.CreateWorld());
            var scripting = new ScriptingViewModel(shell, environment.CreateCompiler()) { SafeMode = startup.SafeMode };
            var window = new MainWindow(shell, scripting, environment.CreateRenderers(), environment: environment);
            if (startup.WorldPath is { } path)
                window.Opened += async (_, _) => await window.Document.OpenAsync(Path.GetFullPath(path), startup.SafeMode);
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
