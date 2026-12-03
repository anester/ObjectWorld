using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;

namespace ObjectWorld.Desktop;

public static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect();
}

// M0 placeholder shell: proves the desktop project restores, builds and can host a runtime.
// The real shell (canvas, explorer, inspector) arrives in M1.
public sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var world = WorldRuntime.CreateNew(new ManualDispatcher());
            desktop.MainWindow = new Window
            {
                Title = "ObjectWorld",
                Width = 640,
                Height = 360,
                Content = new TextBlock
                {
                    Margin = new Thickness(24),
                    Text = $"ObjectWorld M0 skeleton\nWorld {world.WorldId}\n{world.ListObjects().Count} objects (root + desktop)",
                },
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
