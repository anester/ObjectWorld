using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The folders a world or an app asks for, in the Files pane (Spec 42 §4).</summary>
public sealed class DeclaredMountsTests : IDisposable
{
    private static readonly ExtensionCatalog Catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "declared-mounts", Guid.NewGuid().ToString("N"));
    private readonly string _folder;
    private readonly FakeDialogs _dialogs = new();
    private readonly ShellViewModel _shell = TestApp.CreateShell();
    private readonly List<IDisposable> _cleanup = [];

    public DeclaredMountsTests()
    {
        _folder = Path.Combine(_root, "Telltale-4711");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "one.mp3"), "1");
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "2");
        _shell.OwnFolders = () => [Path.Combine(_root, "Own")];
        Directory.CreateDirectory(Path.Combine(_root, "Own"));
    }

    public void Dispose()
    {
        foreach (var each in _cleanup)
            each.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private DeclaredMountsViewModel Mounts(ShellViewModel shell)
    {
        var files = new FilesViewModel(new FilesHost(shell.World, shell.Run, shell.History.BeginGroup, _ => { }), Catalog.FileTypes, _dialogs);
        var mounts = new DeclaredMountsViewModel(shell, files, _dialogs);
        _cleanup.AddRange([mounts, files]);
        return mounts;
    }

    private void Declare(ObjectId on, params MountDeclaration[] mounts) =>
        Assert.True(_shell.Run(new SetPropertyCommand(on, PropertyKeys.Mounts, WorldValue.Of(MountDeclarations.Write(mounts)))).Succeeded);

    [AvaloniaFact]
    public async Task A_mount_is_asked_for_chosen_listed_by_type_and_forgotten()
    {
        var mounts = Mounts(_shell);
        Assert.Empty(mounts.Mounts);
        Declare(_shell.World.RootId, new MountDeclaration { Name = "Music", Purpose = "Songs", FileTypes = "mp3" });
        mounts.Choose(Assert.Single(mounts.Mounts));
        await mounts.Loading;
        Assert.Contains("No folder", mounts.Status);
        Assert.False(mounts.HasFolder);

        _dialogs.Confirms.Enqueue(false);
        Assert.False(await mounts.ChooseFolderAsync("Music"));
        _dialogs.OpenPaths.Enqueue(Path.Combine(_root, "Own"));
        Assert.False(await mounts.ChooseFolderAsync("Music"));
        Assert.Single(_dialogs.Errors);
        _dialogs.OpenPaths.Enqueue(_folder);
        Assert.True(await mounts.ChooseFolderAsync("Music"));
        await mounts.Loading;
        Assert.Equal("one.mp3", Assert.Single(mounts.Rows).Name);

        // The real path is in no log and no part of the world.
        Assert.DoesNotContain(_shell.World.Diagnostics.Entries, e => e.Message.Contains("Telltale", StringComparison.Ordinal));
        Assert.DoesNotContain("Telltale", System.Text.Encoding.UTF8.GetString(ObjectWorld.Persistence.WorldDocumentSerializer.Serialize(_shell.World.CaptureSnapshot(), new(), DateTimeOffset.UnixEpoch, null)));

        // The author allows more types: seen at once. Then the user forgets the folder.
        Declare(_shell.World.RootId, new MountDeclaration { Name = "Music" });
        await mounts.Loading;
        Assert.Equal(2, mounts.Rows.Count);
        mounts.ClearFolder("Music");
        await mounts.Loading;
        Assert.Empty(mounts.Rows);
        Declare(_shell.World.RootId);
        Assert.Empty(mounts.Mounts);
        Assert.Null(mounts.Current);
    }

    [AvaloniaFact]
    public void An_app_has_only_its_own_mounts()
    {
        var app = _shell.Run(new CreateObjectCommand(TypeKeys.App, "Player")).ObjectId!.Value;
        Declare(_shell.World.RootId, new MountDeclaration { Name = "Music" }, new MountDeclaration { Name = "Private" });
        Declare(app, new MountDeclaration { Name = "Music" });
        _shell.MountChoices.Set(_shell.World.WorldId, null, "Music", _folder);
        var inside = TestApp.CreateShell().World;

        var player = new ShellViewModel(() => inside) { HostWorld = _shell.World, HostApp = app, MountChoices = _shell.MountChoices };
        Assert.Equal(new PersonalMount("Music", ""), Assert.Single(Mounts(player).Mounts));
        // An instance whose app isn't known gets nothing, rather than the world's.
        Assert.Empty(Mounts(new ShellViewModel(() => inside) { HostWorld = _shell.World, MountChoices = _shell.MountChoices }).Mounts);
        Assert.Equal(["Music", "Private"], Mounts(_shell).Mounts.Select(m => m.Name));

        Assert.True(_shell.EditApp(app));
        Assert.Equal("", Assert.Single(Mounts(_shell).Mounts).Folder);
    }

    [AvaloniaFact]
    public void The_dialog_refuses_a_wrong_name_and_gives_what_to_store()
    {
        var dialog = new MountsDialog("");
        dialog.Add();
        dialog.Edit(0, m => m with { Name = "my music" });
        Assert.Null(dialog.Accept());
        dialog.Edit(0, m => m with { Name = "Music", Required = true });
        Assert.Equal(new MountDeclaration { Name = "Music", Required = true }, Assert.Single(MountDeclarations.Parse(dialog.Accept(), out _)));
    }
}
