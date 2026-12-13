using Avalonia.Headless.XUnit;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 18 §1: an object that names the window, such as a Kubernetes cluster.</summary>
public class NamesWindowTests
{
    private sealed class NamingExtension : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) => builder.AddType(
            new ObjectTypeDefinition("fake.cluster", "Fake cluster", isVisual: false, isUserCreatable: true, ContainmentKind.None,
                [new("title", ValueKind.String, WorldValue.Of("")), new("color", ValueKind.String, WorldValue.Of("red"))])
            {
                NamesWindow = true,
                OnePerWorld = true,
            });
    }

    [AvaloniaFact]
    public void TheTitleAndBand_NameIt()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, new ExtensionSource("fake", new NamingExtension())]));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        using var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        var window = TestApp.CreateWindow(shell, scripting);
        window.Show();

        var id = shell.World.ExecuteOrThrow(new CreateObjectCommand("fake.cluster", "Main")).ObjectId!.Value;
        shell.Dispatcher().RunPending();
        Assert.Contains("[Main]", window.Title);
        Assert.NotNull(window.Band);

        shell.World.ExecuteOrThrow(new SetPropertyCommand(id, "title", WorldValue.Of("PRODUCTION")));
        shell.Dispatcher().RunPending();
        Assert.Contains("[PRODUCTION]", window.Title);

        shell.World.ExecuteOrThrow(new DeleteCommand(id));
        shell.Dispatcher().RunPending();
        Assert.DoesNotContain("[", window.Title);
        Assert.Null(window.Band);
        window.CloseAndFlush();
    }
}
