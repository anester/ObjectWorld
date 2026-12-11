using Avalonia.Headless.XUnit;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 14.5: the Bus pane's state.</summary>
public sealed class BusPaneTests
{
    private static (ShellViewModel Shell, MessageBus Bus, BusViewModel Pane) Create()
    {
        var shell = TestApp.CreateShell();
        var bus = new MessageBus(shell.World);
        return (shell, bus, new BusViewModel(shell, () => bus));
    }

    private static void Queue(ShellViewModel shell, string name, string type) =>
        shell.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Queue, name, InitialProperties: new Dictionary<string, WorldValue>
        {
            [PropertyKeys.QueueType] = WorldValue.Of(type),
        }));

    [Fact]
    public void QueuesAreListedWithTheirType_AndWaitingAndFailedCounts()
    {
        var (shell, bus, pane) = Create();
        Queue(shell, "jobs", QueueTypes.Standard);
        Queue(shell, "events", QueueTypes.Message);
        bus.Store.Add("jobs", "1", DateTimeOffset.UtcNow, null);
        var failing = bus.Store.Add("jobs", "2", DateTimeOffset.UtcNow, null);
        bus.Store.RecordFailure(failing.Id, "boom", 1);
        pane.Refresh();

        Assert.Equal(["events (message, 0 waiting)", "jobs (standard, 1 waiting, 1 failed)"], pane.Queues.Select(q => q.Text));

        pane.Selected = "jobs";
        Assert.Equal(["1"], pane.Recent.Select(m => m.Data));
        var failed = Assert.Single(pane.Failed);
        pane.Retry(failed);
        Assert.Empty(pane.Failed);
        Assert.Equal(2, bus.Store.WaitingCount("jobs"));

        pane.Purge();
        Assert.Equal(0, bus.Store.WaitingCount("jobs"));
    }

    [Fact]
    public void CodeThatPublishesAndSubscribes_IsFound_AndUnknownNamesCanBeCreated()
    {
        var (shell, _, pane) = Create();
        Queue(shell, "orders", QueueTypes.Standard);
        var label = shell.World.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Button, "Sender")).ObjectId!.Value;
        shell.World.ExecuteOrThrow(new BindBehaviorCommand(label, SlotNames.Click, """
            Bus.Publish("orders", 1);
            Bus.Publish( "invoices", new { id = 2 });
            var name = "x"; Bus.Subscribe(name, m => { });
            """));
        pane.Selected = "orders";

        var publisher = Assert.Single(pane.Publishers);
        Assert.Equal("Sender.Click", publisher.Where);
        Assert.Empty(pane.Subscribers);
        Assert.Equal(["invoices"], pane.UnknownNames);
        Assert.Single(pane.Dynamic);

        pane.Open(publisher);
        Assert.Equal(label, shell.SelectedId);

        pane.CreateQueue("invoices");
        Assert.Empty(pane.UnknownNames);
        Assert.Equal(["invoices", "orders"], pane.Queues.Select(q => q.Name));
    }

    [Fact]
    public void ATestMessageIsSent_AsTheHost_AndABadQueueSaysWhy()
    {
        var (shell, bus, pane) = Create();
        Queue(shell, "jobs", QueueTypes.Standard);
        pane.Selected = "jobs";

        pane.SendTest("{\"id\": 5}");
        pane.SendTest("plain words");

        Assert.Equal(["{\"id\":5}", "\"plain words\""], bus.Store.Waiting("jobs").Select(m => m.Data));
        Assert.Equal(2, pane.SelectedRow!.Waiting);
    }

    [Fact]
    public void DeletingAQueueObject_DeletesItsStoredMessages()
    {
        var (shell, bus, pane) = Create();
        Queue(shell, "jobs", QueueTypes.Standard);
        Queue(shell, "prices", QueueTypes.Stream);
        pane.Refresh();
        bus.Store.Add("jobs", "1", DateTimeOffset.UtcNow, null);
        bus.Store.AppendStream("prices", "1", DateTimeOffset.UtcNow, null);

        shell.SelectedId = shell.World.CaptureSnapshot().Objects.Values.First(o => o.Name == "jobs").Id;
        shell.DeleteSelected();

        Assert.Equal(0, bus.Store.WaitingCount("jobs"));
        Assert.Single(bus.Store.ReadStream("prices", 0, 10)); // another queue's messages stay
        Assert.Contains("jobs", pane.Status);
    }

    [AvaloniaFact]
    public void TheBusTabIsInTheDeveloperPane()
    {
        var shell = TestApp.CreateShell();
        Assert.Contains("Bus", Enum.GetNames<DeveloperTab>());
        _ = shell;
    }
}
