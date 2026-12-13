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

/// <summary>Spec 17 §6: the alerts list.</summary>
public class AlertListTests
{
    [AvaloniaFact]
    public void TheList_ShowsCurrentAlerts_AndAClickRaisesTheSlot()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        using var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog);
        using var host = new WorldViewHost(shell, environment.CreateRenderers());
        var popups = new List<PopupMessage>();
        scripting.PopupRequested += popups.Add;

        var list = shell.World.Create<AlertListObject>("Problems");
        shell.Dispatcher().RunPending();
        var view = (AlertListView)host.Views[list.Id];
        var saved = shell.World.PersistentRevision;

        shell.World.Alerts.Raise(AlertSeverity.Warning, "Mail is slow");
        shell.World.Alerts.Raise(AlertSeverity.Critical, "Shop is down", "no replicas", key: "shop");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Shop is down", "Mail is slow"], view.Shown.Select(a => a.Title));
        Assert.Equal("Shop is down", Assert.Single(popups).Title);
        Assert.Equal(saved, shell.World.PersistentRevision);

        var raised = new List<ObjectEvent>();
        shell.ObjectEventRaised += (_, e) => raised.Add(e);
        view.Select(view.Shown[0]);
        Assert.Empty(raised); // design mode: clicks select the object instead
        shell.Mode = CanvasMode.Interact;
        view.Select(view.Shown[0]);
        Assert.Equal(SlotNames.AlertSelected, Assert.Single(raised).Slot);

        shell.World.Alerts.Clear("shop");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("Mail is slow", Assert.Single(view.Shown).Title);
        shell.World.Close();
    }
}
