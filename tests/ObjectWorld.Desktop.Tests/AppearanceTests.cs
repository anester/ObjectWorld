using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 17 §7: <c>enabled</c>, <c>tooltip</c>, colours and the status light.</summary>
public class AppearanceTests
{
    [AvaloniaFact]
    public void EnabledTooltipAndColours_ShowOnTheViews_AndCanBeBound()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        using var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog);
        using var host = new WorldViewHost(shell, environment.CreateRenderers());
        void Flush()
        {
            shell.Dispatcher().RunPending();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }

        var button = shell.World.Create<ButtonObject>("Restart");
        var light = shell.World.Create<StatusLightObject>("Light");
        Flush();
        var buttonView = (ButtonView)host.Views[button.Id];
        var control = Assert.Single(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(buttonView).OfType<Button>());
        button.Tooltip = "Restarts the shop";
        button.Background = "red";
        button.Enabled = false;
        light.Color = "green";
        light.Text = "Shop";
        Flush();

        Assert.Equal("Restarts the shop", ToolTip.GetTip(buttonView));
        Assert.Equal(Colors.Red, Assert.IsType<SolidColorBrush>(control.Background).Color);
        Assert.True(control.IsEnabled); // design mode: the object is selected and moved as usual
        shell.Mode = CanvasMode.Interact;
        Flush();
        Assert.False(control.IsEnabled);
        button.Enabled = true;
        button.Tooltip = "";
        button.Background = "no such colour";
        Flush();
        Assert.True(control.IsEnabled);
        Assert.Null(ToolTip.GetTip(buttonView));
        Assert.False(control.IsSet(Button.BackgroundProperty));

        var lightView = (StatusLightView)host.Views[light.Id];
        Assert.Equal("Shop", lightView.DisplayedText);
        Assert.Equal(Colors.Green, Assert.IsType<SolidColorBrush>(lightView.LightBrush).Color);
        shell.World.Close();
    }
}
