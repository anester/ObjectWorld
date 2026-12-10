using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Extensions.Browser;

/// <summary>
/// The browsers showing pages now, per world, so script handles (on the script thread) can reach the
/// controller of their view (on the UI thread). Registered by <see cref="BrowserView"/>.
/// </summary>
public static class LiveBrowsers
{
    private static readonly ConditionalWeakTable<WorldRuntime, ConcurrentDictionary<ObjectId, BrowserController>> Worlds = new();

    public static void Register(WorldRuntime world, ObjectId id, BrowserController controller) =>
        Worlds.GetOrCreateValue(world)[id] = controller;

    public static void Unregister(WorldRuntime world, ObjectId id, BrowserController controller)
    {
        if (Worlds.TryGetValue(world, out var live))
            live.TryRemove(new KeyValuePair<ObjectId, BrowserController>(id, controller));
    }

    public static bool IsLive(WorldRuntime world, ObjectId id) => Worlds.TryGetValue(world, out var live) && live.ContainsKey(id);

    /// <summary>Runs <paramref name="action"/> on the world's thread with the browser's controller, if it's still live then.</summary>
    public static void Post(WorldRuntime world, ObjectId id, Action<BrowserController> action) =>
        world.Dispatcher.Post(() =>
        {
            if (Worlds.TryGetValue(world, out var live) && live.TryGetValue(id, out var controller))
                action(controller);
        });
}
