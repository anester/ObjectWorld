using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Tests.Mounts;

/// <summary>Spec 42.5: a chosen folder that comes and goes or becomes one that may not be read, and references to its files.</summary>
public sealed class GuardedMountSourceTests : IDisposable
{
    private readonly string _all = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "guarded-mounts", Guid.NewGuid().ToString("N"))).FullName;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_all, recursive: true);

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 1200 && !condition(); i++)
            await Task.Delay(50, Ct);
        Assert.True(condition(), "Timed out.");
    }

    [Fact]
    public async Task A_folder_that_goes_becomes_unavailable_and_comes_back_by_itself()
    {
        var folder = Path.Combine(_all, "Drive");
        using var source = new GuardedMountSource(folder, "", () => []);
        var changes = 0;
        source.Changed += () => Interlocked.Increment(ref changes);
        Assert.False(await source.CheckAsync(Ct));
        Assert.False(source.TryOpenRead("a.txt", out _));
        await Assert.ThrowsAsync<MountException>(async () => { await foreach (var _ in source.ListAsync("", Ct)) { } });

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "a");
        await Until(() => source.IsAvailable);
        Assert.True(changes > 0);
        Assert.NotNull(await source.FindAsync("a.txt", Ct));
        Assert.True(source.TryOpenRead("a.txt", out var stream));
        stream.Dispose();
    }

    [Fact]
    public async Task A_folder_the_rules_refuse_gives_nothing_by_any_call()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_all, "Library", "Worlds")).FullName;
        File.WriteAllText(Path.Combine(folder, "a.txt"), "a");
        using var source = new GuardedMountSource(folder, "", () => [Path.Combine(_all, "Library")]);
        Assert.False(await source.CheckAsync(Ct));
        Assert.False(source.TryOpenRead("a.txt", out _));
        Assert.Null(await source.FindAsync("a.txt", Ct));
        var error = await Assert.ThrowsAsync<MountException>(async () => { await foreach (var _ in source.SearchAsync("a", Ct)) { } });
        Assert.DoesNotContain("Library", error.Message);
    }

    [Fact]
    public void A_reference_only_works_for_its_owner_and_as_it_was_written()
    {
        var owner = Guid.NewGuid();
        var reference = MountReference.Write(owner, "Music", "Albums/Première.mp3");
        Assert.True(MountReference.TryRead(reference, owner, out var mount, out var path));
        Assert.Equal(("Music", "Albums/Première.mp3"), (mount, path));
        Assert.DoesNotContain("Albums", reference);

        Assert.False(MountReference.TryRead(reference, Guid.NewGuid(), out _, out _));
        for (var i = 9; i < reference.Length; i++)
            Assert.False(MountReference.TryRead(reference[..i] + (reference[i] == 'A' ? 'B' : 'A') + reference[(i + 1)..], owner, out _, out _), $"changed at {i}");
        foreach (var wrong in new[] { null, "", "owmount1:", "owmount1:abc", "Music/a.mp3", reference + "A", reference[..^2], "owmount1:!!!" })
            Assert.False(MountReference.TryRead(wrong, owner, out _, out _), wrong);
        // Even one with a right check leads nowhere outside the folder.
        foreach (var outside in new[] { "../a", "C:/a", "/a", "a:b", "a\\b", "NUL" })
            Assert.False(MountReference.TryRead(MountReference.Write(owner, "Music", outside), owner, out _, out _), outside);
    }

    [Fact]
    public void A_saved_property_refuses_a_reference()
    {
        var world = WorldRuntime.CreateNew(new ManualDispatcher());
        var label = world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label)).ObjectId!.Value;
        var reference = MountReference.Write(Guid.NewGuid(), "Music", "a.mp3");
        foreach (var text in new[] { reference, $"now: {reference}!" })
        {
            var refused = world.Execute(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of(text)));
            Assert.False(refused.Succeeded);
            Assert.Contains("App.Store", refused.Error);
            Assert.False(world.Execute(new SetPropertiesCommand(label, new Dictionary<string, WorldValue> { [PropertyKeys.Text] = WorldValue.Of(text) })).Succeeded);
            Assert.False(world.Execute(new CreateObjectCommand(TypeKeys.Label) { InitialProperties = new Dictionary<string, WorldValue> { [PropertyKeys.Text] = WorldValue.Of(text) } }).Succeeded);
        }
        Assert.True(MountReference.IsIn(WorldValue.List([WorldValue.Of("x"), WorldValue.Map([new("a", WorldValue.Of(reference))])])));
        Assert.True(world.Execute(new SetPropertyCommand(label, PropertyKeys.Text, WorldValue.Of("owmount1: is how one begins"))).Succeeded);
    }
}
