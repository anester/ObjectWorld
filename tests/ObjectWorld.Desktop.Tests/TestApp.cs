using Avalonia;
using Avalonia.Headless;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.ViewModels;

[assembly: AvaloniaTestApplication(typeof(ObjectWorld.Desktop.Tests.TestApp))]

namespace ObjectWorld.Desktop.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    /// <summary>A shell over a deterministic dispatcher owned by the calling thread.</summary>
    public static ShellViewModel CreateShell() =>
        new(() => WorldRuntime.CreateNew(new ManualDispatcher()));

    public static ManualDispatcher Dispatcher(this ShellViewModel shell) => (ManualDispatcher)shell.World.Dispatcher;
}
