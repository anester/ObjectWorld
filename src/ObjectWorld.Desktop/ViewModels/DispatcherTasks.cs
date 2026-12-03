using ObjectWorld.Core.Threading;

namespace ObjectWorld.Desktop.ViewModels;

public static class DispatcherTasks
{
    /// <summary>
    /// Runs <paramref name="action"/> on the world dispatcher and returns its result, whatever thread an
    /// earlier <c>await</c> resumed on. Runs inline when already on the dispatcher.
    /// </summary>
    public static Task<T> InvokeAsync<T>(this IWorldDispatcher dispatcher, Func<T> action)
    {
        if (dispatcher.CheckAccess())
            return Task.FromResult(action());
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher.Post(() =>
        {
            try { completion.SetResult(action()); }
            catch (Exception ex) { completion.SetException(ex); }
        });
        return completion.Task;
    }
}
