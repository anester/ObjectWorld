using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;

namespace ObjectWorld.Persistence.Tests;

/// <summary>
/// Treats every thread as the owner. Persistence tests are a single logical flow with awaits in between;
/// with a thread-affine dispatcher, a write after an await could resume on a thread nobody pumps for.
/// </summary>
internal sealed class InlineDispatcher : IWorldDispatcher
{
    public bool CheckAccess() => true;

    public void Post(Action action) => action();
}

internal static class TestSupport
{
    public static WorldRuntime NewWorld() => WorldRuntime.CreateNew(new InlineDispatcher());

    public static LoadedWorld RoundTrip(WorldSnapshot snapshot, WorldMetadata? metadata = null) =>
        WorldDocumentSerializer.Deserialize(WorldDocumentSerializer.Serialize(snapshot, metadata ?? WorldMetadata.Empty, DateTimeOffset.UnixEpoch));

    /// <summary>Asserts two graphs are identical: identity, types, names, hierarchy order, values, references, behaviors, revisions.</summary>
    public static void AssertGraphEqual(WorldSnapshot expected, WorldSnapshot actual)
    {
        Assert.Equal(expected.WorldId, actual.WorldId);
        Assert.Equal(expected.RootId, actual.RootId);
        Assert.Equal(expected.DesktopId, actual.DesktopId);
        Assert.Equal(expected.Revision, actual.Revision);
        Assert.Equal(expected.Objects.Keys.OrderBy(k => k.Value), actual.Objects.Keys.OrderBy(k => k.Value));
        foreach (var (id, e) in expected.Objects)
            AssertObjectEqual(e, actual.Objects[id]);
    }

    /// <summary>Structural equality; record equality would compare the immutable collections by reference.</summary>
    public static void AssertObjectEqual(ObjectSnapshot e, ObjectSnapshot a)
    {
        Assert.Equal(e.Id, a.Id);
        Assert.Equal(e.TypeKey, a.TypeKey);
        Assert.Equal(e.Name, a.Name);
        Assert.Equal(e.ParentId, a.ParentId);
        Assert.Equal(e.Children, a.Children);
        Assert.Equal(e.Revision, a.Revision);
        Assert.Equal(e.Properties, a.Properties);
        Assert.Equal(e.References, a.References);
        Assert.Equal(e.Behaviors, a.Behaviors);
        Assert.Equal(e.Code.AsEnumerable(), a.Code.AsEnumerable());
    }

    public static string TempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "objectworld-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
