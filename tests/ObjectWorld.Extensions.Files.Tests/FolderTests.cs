using System.Diagnostics;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Files.Tests;

/// <summary>Spec 7 §6: listing a folder, the Folder handle and the folder as a data source.</summary>
public sealed class FolderTests : IDisposable
{
    private readonly FilesTestWorld _w = new();

    public void Dispose() => _w.Dispose();

    private void Tree()
    {
        _w.WriteFile("a.png", "1");
        _w.WriteFile("b.JPG", "22");
        _w.WriteFile("notes.txt", "333");
        _w.WriteFile(Path.Combine("2026", "c.png"), "4444");
        _w.WriteFile(Path.Combine("2026", "deep", "d.png"), "55555");
        var hidden = _w.WriteFile("hidden.png", "x");
        File.SetAttributes(hidden, FileAttributes.Hidden);
    }

    private FolderObject NewFolder(string? path = null)
    {
        var folder = (FolderObject)_w.World.Create("files.folder", "Drop");
        folder.SetProperty("path", path ?? _w.Folder);
        return folder;
    }

    [Fact]
    public void Patterns_SeveralSeparatedBySemicolons_CaseInsensitive_HiddenSkipped()
    {
        Tree();
        var listing = FolderListing.List(_w.Folder, "*.png;*.jpg", recursive: false, includeFolders: false, maxItems: 100);
        Assert.Equal(["a.png", "b.JPG"], listing.Entries.Select(e => e.Name));
        Assert.False(listing.Truncated);
        Assert.Equal(["*"], FolderListing.Patterns(" ; "));
    }

    [Fact]
    public void Recursion_GivesRelativeFolders_AndFoldersCanBeRows()
    {
        Tree();
        var listing = FolderListing.List(_w.Folder, "*.png", recursive: true, includeFolders: false, maxItems: 100);
        Assert.Equal([("", "a.png"), ("2026", "c.png"), (Path.Combine("2026", "deep"), "d.png")], listing.Entries.Select(e => (e.Folder, e.Name)));

        var withFolders = FolderListing.List(_w.Folder, "*.png", recursive: false, includeFolders: true, maxItems: 100);
        Assert.Equal(["2026", "a.png"], withFolders.Entries.Select(e => e.Name));
        Assert.True(withFolders.Entries[0].IsFolder);
    }

    [Fact]
    public void MaxItems_StopsTheListing_AndSaysSo()
    {
        Tree();
        var listing = FolderListing.List(_w.Folder, "*", recursive: true, includeFolders: false, maxItems: 2);
        Assert.Equal(2, listing.Entries.Count);
        Assert.True(listing.Truncated);
    }

    [Fact]
    public void Junctions_AreNeitherListedNorFollowed()
    {
        Tree();
        var junction = Path.Combine(_w.Folder, "loop");
        using (var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{_w.Folder}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
            Assert.True(mklink.WaitForExit(10_000) && mklink.ExitCode == 0, "mklink /J failed");
        try
        {
            var listing = FolderListing.List(_w.Folder, "*", recursive: true, includeFolders: true, maxItems: 1000);
            Assert.DoesNotContain(listing.Entries, e => e.Path.Contains("loop", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(7, listing.Entries.Count); // 2026, deep, a, b, notes, c, d
        }
        finally
        {
            Directory.Delete(junction); // removes the link only
        }
    }

    [Fact]
    public void Folder_IsADataSource_WithTheSpecColumns()
    {
        Tree();
        var folder = NewFolder();
        folder.SetProperty("pattern", "*.png");
        folder.SetProperty("recursive", true);

        var result = _w.Run(folder.RunAsync());
        Assert.Equal(["name", "path", "folder", "extension", "size", "modified", "isFolder"], result.Columns.Select(c => c.Name));
        Assert.Equal(3, result.RowCount);
        Assert.Equal(".png", result.GetValue(0, "extension").AsString());
        Assert.Equal(1L, result.GetValue(0, "size").AsInt());
        Assert.Same(result, _w.World.GetRuntime<IDataSource>(folder.Id).Current);
        Assert.Equal("3 items.", folder.GetProperty("status").AsString());
        Assert.Equal(3L, folder.GetProperty("itemCount").AsInt());
        Assert.True(folder.GetProperty("exists").AsBool());

        folder.SetProperty("maxItems", 2);
        Assert.True(_w.Run(folder.RunAsync()).Truncated);
        Assert.Equal("2 items; stopped at maxItems.", folder.GetProperty("status").AsString());
    }

    [Fact]
    public void Handle_ListsFilesAndFolders_AndReadsAFileInside()
    {
        Tree();
        var folder = NewFolder();
        Assert.True(folder.FolderExists);
        Assert.Equal(["a.png", "b.JPG", "notes.txt"], folder.Files().Select(f => f.Name));
        Assert.Equal(["a.png", "c.png", "d.png"], folder.Files("*.png", recursive: true).Select(f => f.Name));
        Assert.Equal(["2026"], folder.Folders().Select(f => f.Name));

        var notes = folder.File("notes.txt");
        Assert.Equal("333", notes.ReadText());
        Assert.Equal(3, notes.Size);
        Assert.Equal("4444", folder.File(Path.Combine("2026", "c.png")).ReadText());
        Assert.Throws<ArgumentException>(() => folder.File(@"..\outside.txt"));
        Assert.Throws<ArgumentException>(() => folder.File(@"C:\Windows\win.ini"));
    }

    [Fact]
    public void MissingFolder_IsAStatus()
    {
        var folder = NewFolder(Path.Combine(_w.Folder, "nope"));
        Assert.Throws<DirectoryNotFoundException>(() => _w.Run(folder.RunAsync()));
        Assert.Equal("Not found.", folder.GetProperty("status").AsString());
        Assert.False(folder.GetProperty("exists").AsBool());
    }

    [Fact]
    public void UntrustedWorld_NeverListsOrReads()
    {
        Tree();
        _w.Trusted = false;
        var folder = NewFolder();
        Assert.Equal(FilePaths.NotTrusted, Assert.Throws<InvalidOperationException>(() => _w.Run(folder.RunAsync())).Message);
        Assert.Equal(FilePaths.NotTrusted, folder.GetProperty("status").AsString());
        Assert.Null(folder.Result);
        Assert.Throws<InvalidOperationException>(() => folder.Files());
        Assert.Throws<InvalidOperationException>(() => folder.File("notes.txt"));
    }
}
