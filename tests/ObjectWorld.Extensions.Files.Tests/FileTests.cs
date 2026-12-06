using System.Text;

namespace ObjectWorld.Extensions.Files.Tests;

/// <summary>Spec 7 §3–§5: paths, the File type, its handle and its reads.</summary>
public sealed class FileTests : IDisposable
{
    private readonly FilesTestWorld _w = new();

    public void Dispose() => _w.Dispose();

    [Theory]
    [InlineData("", true)]
    [InlineData(@"C:\Data\orders.csv", true)]
    [InlineData(@"\\server\share\orders.csv", true)]
    [InlineData(@"%USERPROFILE%\Pictures", true)]
    [InlineData(@"%OBJECTWORLD_TEST_UNDEFINED%\x.csv", true)] // may exist on another machine
    [InlineData(@"orders.csv", false)]
    [InlineData(@"..\orders.csv", false)]
    [InlineData(@"\orders.csv", false)] // rooted but not fully qualified
    public void Paths_MustBeFull(string path, bool ok) =>
        Assert.Equal(ok, FilePaths.Validate(path) is null);

    [Fact]
    public void RelativePath_IsRefusedByTheProperty()
    {
        var file = _w.NewFile("");
        Assert.ThrowsAny<Core.WorldException>(() => file.SetProperty("path", "orders.csv"));
    }

    [Fact]
    public void Variables_AreKeptAsTyped_AndExpandedWhenUsed()
    {
        var file = _w.NewFile(@"%USERPROFILE%\x.csv");
        Assert.Equal(@"%USERPROFILE%\x.csv", file.GetProperty("path").AsString());
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "x.csv"), file.Path);
        Assert.Equal("x.csv", file.FileName);
        Assert.Equal(".csv", file.Extension);
    }

    [Fact]
    public void Handle_ReadsTextLinesAndBytes_AndReportsStatus()
    {
        var path = _w.WriteFile("notes.txt", "one\r\ntwo\nthree\n");
        var file = _w.NewFile(path);

        Assert.Equal("one\r\ntwo\nthree\n", file.ReadText());
        Assert.Equal(["one", "two", "three"], file.ReadLines());
        Assert.Equal(15, file.ReadBytes().Length);
        Assert.True(file.FileExists);
        Assert.Equal(15, file.Size);
        Assert.Equal(File.GetLastWriteTimeUtc(path), file.Modified);
        Assert.True(file.GetProperty("exists").AsBool());
        Assert.Equal(15, file.GetProperty("size").AsInt());
        Assert.StartsWith("15 bytes, modified ", file.GetProperty("status").AsString());
    }

    [Fact]
    public async Task AsyncReads_Work()
    {
        var file = _w.NewFile(_w.WriteFile("a.txt", "x\ny"));
        Assert.Equal("x\ny", await file.ReadTextAsync());
        Assert.Equal(["x", "y"], await file.ReadLinesAsync());
        Assert.Equal(3, (await file.ReadBytesAsync()).Length);
    }

    [Fact]
    public void MissingFile_IsAStatus_NotAnError()
    {
        var file = _w.NewFile(Path.Combine(_w.Folder, "missing.csv"));
        Assert.False(file.FileExists);
        Assert.Equal("Not found.", file.GetProperty("status").AsString());
        Assert.Throws<FileNotFoundException>(() => file.ReadText());
    }

    [Fact]
    public void Encoding_IsTheFallback_AndAByteOrderMarkWins()
    {
        var latin = _w.NewFile(_w.WriteFile("latin.txt", Encoding.Latin1.GetBytes("café")), "Latin");
        latin.SetProperty("encoding", "latin1");
        Assert.Equal("café", latin.ReadText());

        var utf16 = _w.NewFile(_w.WriteFile("utf16.txt", [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("héllo")]), "Wide");
        Assert.Equal("utf-8", utf16.GetProperty("encoding").AsString());
        Assert.Equal("héllo", utf16.ReadText()); // the BOM wins over the utf-8 setting
    }

    [Fact]
    public void FilesOver50MB_AreNotRead()
    {
        var path = Path.Combine(_w.Folder, "big.bin");
        using (var stream = File.Create(path))
            stream.SetLength(FilePaths.MaxBytes + 1);
        var file = _w.NewFile(path);
        var error = Assert.Throws<IOException>(() => file.ReadBytes());
        Assert.Contains("over 50 MB", error.Message);
    }

    [Fact]
    public void FilesOpenForWriting_CanStillBeRead_AndExclusiveLocksFailQuickly()
    {
        var path = _w.WriteFile("log.txt", "line");
        var file = _w.NewFile(path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Assert.Equal("line", file.ReadText());

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var error = Assert.Throws<IOException>(() => file.ReadText());
            Assert.Contains("locked", error.Message);
        }
    }

    [Fact]
    public void UntrustedWorld_NeverTouchesTheDisk()
    {
        var path = _w.WriteFile("secret.txt", "data");
        _w.Trusted = false;
        var file = _w.NewFile(path);

        // An exclusive lock would make any open fail with a lock error; the trust check comes first.
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(FilePaths.NotTrusted, Assert.Throws<InvalidOperationException>(() => file.ReadText()).Message);
            Assert.Equal(FilePaths.NotTrusted, Assert.Throws<InvalidOperationException>(() => file.FileExists).Message);
        }
        var runtime = _w.World.GetRuntime<FileRuntime>(file.Id);
        Assert.Equal(FilePaths.NotTrusted, runtime.RefreshStatus().Message);
        Assert.False(file.GetProperty("exists").AsBool()); // though the file is there
        Assert.Equal(FilePaths.NotTrusted, file.GetProperty("status").AsString());
    }

    [Fact]
    public void TrustingTheWorld_ChecksTheFile()
    {
        var path = _w.WriteFile("later.txt", "data");
        _w.Trusted = false;
        var file = _w.NewFile(path);
        _w.World.GetRuntime<FileRuntime>(file.Id).RefreshStatus();
        Assert.Equal(FilePaths.NotTrusted, file.GetProperty("status").AsString());

        _w.Trusted = true;
        _w.Services.RaiseTrustChanged();
        _w.Until(() => file.GetProperty("exists").AsBool());
        Assert.Equal(4, file.GetProperty("size").AsInt());
    }

    [Fact]
    public void ChangingThePath_ChecksTheNewFile()
    {
        var file = _w.NewFile(Path.Combine(_w.Folder, "none.txt"));
        _w.World.GetRuntime<FileRuntime>(file.Id); // the runtime exists once something used it
        file.SetProperty("path", _w.WriteFile("there.txt", "12345"));
        _w.Until(() => file.GetProperty("size").AsInt() == 5);
    }
}

public sealed class FilesHelpTests
{
    [Fact]
    public void HelpTopics_AreEmbedded_ForBothTypes()
    {
        var assembly = typeof(FilesExtension).Assembly;
        var names = assembly.GetManifestResourceNames();
        Assert.Contains("Help.file.md", names);
        Assert.Contains("Help.folder.md", names);
        using var reader = new StreamReader(assembly.GetManifestResourceStream("Help.folder.md")!);
        Assert.Contains("id: objectworld.files/folder", reader.ReadToEnd());
    }
}

public sealed class FilesHelpRegistrationTests
{
    [Fact]
    public void Extension_RegistersItsHelp_ForBothTypes()
    {
        var catalog = Hosting.ExtensionCatalog.Build([Hosting.BuiltInTypesExtension.Source, new Hosting.ExtensionSource("objectworld.files", new FilesExtension())]);
        var (id, provider) = Assert.Single(catalog.HelpProviders);
        Assert.Equal("objectworld.files", id);
        var topics = provider.GetTopics().ToList();
        Assert.Equal(["objectworld.files/file", "objectworld.files/folder", "objectworld.files/overview"], topics.Select(t => t.Id));
        Assert.Equal(["File", "Folder", "Files & folders"], topics.Select(t => t.Title));
        Assert.Equal(["files.folder"], topics[1].TypeKeys);
    }
}
