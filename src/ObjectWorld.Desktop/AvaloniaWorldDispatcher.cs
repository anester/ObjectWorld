using Avalonia.Threading;
using ObjectWorld.Core.Threading;

namespace ObjectWorld.Desktop;

/// <summary>For the MVP the Avalonia UI thread is the world's owner dispatcher.</summary>
public sealed class AvaloniaWorldDispatcher : IWorldDispatcher
{
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}
