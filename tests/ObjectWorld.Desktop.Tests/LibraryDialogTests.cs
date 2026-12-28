using ObjectWorld.Core.Handles;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 1b §5: the Open world… dialog.</summary>
public sealed class LibraryDialogTests
{
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly FakeDialogs _dialogs = new();
    private readonly DocumentViewModel _document;

    public LibraryDialogTests()
    {
        var scripting = new ScriptingViewModel(_shell, TestApp.Compiler);
        _document = TestApp.CreateDocument(_shell, scripting, dialogs: _dialogs);
    }

    /// <summary>Three worlds with content; "Gamma" is open.</summary>
    private LibraryViewModel ThreeWorlds()
    {
        foreach (var title in new[] { "Alpha report", "Beta dashboard", "Gamma report" })
        {
            _document.New();
            _document.Rename(title);
            _shell.World.Create<LabelObject>("content");
        }
        return new LibraryViewModel(_document, _dialogs);
    }

    [Fact]
    public void Lists_MostRecentFirst_MarksTheOpenWorld_AndSearches()
    {
        var library = ThreeWorlds();
        Assert.Equal(["Gamma report", "Beta dashboard", "Alpha report"], library.Rows.Select(r => r.Title));
        Assert.True(library.Rows[0].IsCurrent);
        Assert.Contains("1 object", library.Rows[1].Details);
        Assert.Contains("trusted", library.Rows[1].Details);

        library.SearchText = "REPORT";
        Assert.Equal(["Gamma report", "Alpha report"], library.Rows.Select(r => r.Title));
    }

    [Fact]
    public async Task Open_SwitchesWorlds_AndClosesTheDialog()
    {
        var library = ThreeWorlds();
        var closed = false;
        library.Done += (_, _) => closed = true;

        Assert.True(await library.OpenAsync(library.Rows.Single(r => r.Title == "Alpha report")));
        Assert.Equal("Alpha report", _document.Title);
        Assert.True(closed);
    }

    [Fact]
    public async Task RenameAndDuplicate_WorkOnClosedWorldsToo()
    {
        var library = ThreeWorlds();
        _dialogs.Prompts.Enqueue("Alpha final");
        Assert.True(await library.RenameAsync(library.Rows.Single(r => r.Title == "Alpha report")));
        Assert.Contains(library.Rows, r => r.Title == "Alpha final");

        await library.DuplicateAsync(library.Rows.Single(r => r.Title == "Alpha final"));
        Assert.Equal("Alpha final copy", library.Selected!.Title);
        Assert.Equal("Gamma report", _document.Title); // still the open one
    }

    [Fact]
    public async Task Trash_RestoreAndPermanentDelete()
    {
        var library = ThreeWorlds();
        library.Delete(library.Rows.Single(r => r.Title == "Beta dashboard"));
        library.Delete(library.Rows.Single(r => r.IsCurrent)); // the open one: the app switches away first
        Assert.Equal(["Alpha report"], library.Rows.Select(r => r.Title));
        Assert.Equal("Alpha report", _document.Title);
        Assert.Equal(2, library.TrashCount);

        library.ShowTrash = true;
        Assert.Equal(2, library.Rows.Count);
        library.Restore(library.Rows.Single(r => r.Title == "Beta dashboard"));
        Assert.Equal(1, library.TrashCount);

        _dialogs.Confirms.Enqueue(false);
        Assert.False(await library.DeletePermanentlyAsync(library.Rows.Single()));
        Assert.Equal(1, library.TrashCount);
        Assert.True(await library.EmptyTrashAsync());
        Assert.Equal(0, library.TrashCount);
        Assert.Empty(library.Rows);
    }
}
