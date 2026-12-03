using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop;

public static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect();
}

public sealed class App : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var shell = new ShellViewModel(() => WorldRuntime.CreateNew(new AvaloniaWorldDispatcher()));
            var scripting = new ScriptingViewModel(shell, new ScriptCompiler());
            desktop.MainWindow = new MainWindow(shell, scripting, RendererRegistry.CreateBuiltIn());
        }

        base.OnFrameworkInitializationCompleted();
    }
}
