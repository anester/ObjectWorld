using ObjectWorld.Core.Handles;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

public class GeometryEditSessionTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();

    [Fact]
    public void RapidMoves_CoalesceIntoOneCommandPerDispatcherTurn() // A03 (runtime side)
    {
        var label = _shell.World.Create<LabelObject>();
        var revision = label.Revision;
        var session = GeometryEditSession.Move(_shell.World, label.Id);

        for (var i = 1; i <= 50; i++)
            session.Update(i, i * 2);

        Assert.Equal(0, label.X);
        _shell.Dispatcher().RunPending();

        Assert.Equal(1, session.CommandsExecuted);
        Assert.Equal((50.0, 100.0), (label.X, label.Y));
        Assert.Equal(revision + 1, label.Revision);
    }

    [Fact]
    public void Complete_FlushesImmediately_AndLaterTurnIsNoOp()
    {
        var label = _shell.World.Create<LabelObject>();
        var session = GeometryEditSession.Resize(_shell.World, label.Id);

        session.Update(300, 80);
        session.Complete();
        Assert.Equal((300.0, 80.0), (label.Width, label.Height));

        _shell.Dispatcher().RunPending();
        Assert.Equal(1, session.CommandsExecuted);
    }

    [Fact]
    public void InvalidGeometry_IsRejectedByRuntime()
    {
        var label = _shell.World.Create<LabelObject>();
        var session = GeometryEditSession.Move(_shell.World, label.Id);

        session.Update(5_000_000, 0);
        session.Complete();

        Assert.False(session.LastResult!.Succeeded);
        Assert.Equal(0, label.X);
    }

    [Fact]
    public void DeletedTargetMidDrag_IsIgnored()
    {
        var label = _shell.World.Create<LabelObject>();
        var session = GeometryEditSession.Move(_shell.World, label.Id);
        session.Update(10, 10);
        _shell.World.Delete(label.Id);

        _shell.Dispatcher().RunPending();
        Assert.Equal(0, session.CommandsExecuted);
    }
}
