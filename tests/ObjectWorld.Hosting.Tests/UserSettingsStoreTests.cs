namespace ObjectWorld.Hosting.Tests;

public sealed class UserSettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "objectworld-tests", "settings", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (DirectoryNotFoundException) { }
    }

    [Fact]
    public void NoFile_GivesTheDefaults_WithoutCreatingOne()
    {
        var store = new UserSettingsStore(FilePath, ["a", "b", "a"]);
        Assert.Equal(["a", "b"], store.Favorites);
        Assert.Null(store.LoadError);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void Favorites_PersistInOrder_WithoutDuplicates_IncludingUnknownIds()
    {
        new UserSettingsStore(FilePath, ["a"]).SetFavorites(["c", "create:not.installed", "a", "c", " "]);

        var reopened = new UserSettingsStore(FilePath, ["a"]);
        Assert.Equal(["c", "create:not.installed", "a"], reopened.Favorites);
    }

    [Fact]
    public void AnEmptyList_IsKept_NotReplacedByDefaults()
    {
        new UserSettingsStore(FilePath, ["a"]).SetFavorites([]);
        Assert.Empty(new UserSettingsStore(FilePath, ["a"]).Favorites);
    }

    [Fact]
    public void CorruptFile_FallsBackToDefaults_AndIsRewrittenOnTheNextChange()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");

        var store = new UserSettingsStore(FilePath, ["a"]);
        Assert.Equal(["a"], store.Favorites);
        Assert.Contains("Could not read", store.LoadError);

        store.SetFavorites(["b"]);
        Assert.Null(store.LoadError);
        Assert.Equal(["b"], new UserSettingsStore(FilePath, ["a"]).Favorites);
    }
}
