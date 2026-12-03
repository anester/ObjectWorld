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

    public static ManualDispatcher Dispatcher(this ShellViewModel shell) => (ManualDispatcher)shell.World.Dispatcher;

    public static void PumpUntil(this ShellViewModel shell, Func<bool> condition) =>
        Assert.True(shell.Dispatcher().RunUntil(condition, TimeSpan.FromSeconds(60)), "Timed out waiting for scripted work.");
}
