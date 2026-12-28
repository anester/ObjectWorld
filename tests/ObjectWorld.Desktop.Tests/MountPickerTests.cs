using Avalonia.Headless.XUnit;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 42 §6 in the window: a script asks for a file, and whose mounts the app editor's scripts see.</summary>
public sealed class MountPickerTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "mount-picker", Guid.NewGuid().ToString("N"))).FullName;

    public MountPickerTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Albums"));
        File.WriteAllText(Path.Combine(_root, "one.mp3"), "1");
        File.WriteAllText(Path.Combine(_root, "Albums", "two.mp3"), "2");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [AvaloniaFact]
    public async Task The_dialog_looks_in_folders_and_searches_and_gives_a_path_in_the_mount()
    {
        using var source = new GuardedMountSource(_root, "", () => []);
        var dialog = new MountPickDialog("Music", source);
        dialog.Show();
        await dialog.Loading;
        MountRow Row(string name) => dialog.List.ItemsSource!.Cast<MountRow>().Single(r => r.Name == name);
        Assert.Equal("2 items", dialog.Status);
        dialog.List.SelectedItem = Row("Albums");
        dialog.Accept(); // a folder is opened, not chosen
        await dialog.Loading;
        Assert.True(dialog.IsVisible);
        Assert.Equal("Albums/two.mp3", Row("two.mp3").Entry.Path);

        dialog.Search.Text = "TWO";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        await dialog.Loading;
        Assert.Equal("Albums", Row("two.mp3").Where);
        dialog.List.SelectedItem = Row("two.mp3");
        dialog.Accept();
        Assert.False(dialog.IsVisible);
    }

    [AvaloniaFact]
    public void The_app_editors_scripts_have_the_apps_mounts()
    {
        var shell = TestApp.CreateShell();
        using var scripting = new ScriptingViewModel(shell, TestApp.Compiler);
        void Declare(ObjectWorld.Core.ObjectId on, string name) =>
            Assert.True(shell.Run(new SetPropertyCommand(on, PropertyKeys.Mounts, WorldValue.Of(MountDeclarations.Write([new() { Name = name }])))).Succeeded);
        string Names()
        {
            var run = scripting.Session.Workspace.RunAsync("string.Join(\",\", Mounts.Names)", null, _ => { }, default);
            shell.PumpUntil(() => run.IsCompleted);
            return (string)run.Result.ReturnValue!;
        }

        var app = shell.Run(new CreateObjectCommand(TypeKeys.App, "Player")).ObjectId!.Value;
        Declare(app, "Music");
        Declare(shell.World.RootId, "Pictures");
        Assert.Equal("Pictures", Names());
        Assert.True(shell.EditApp(app));
        Assert.Equal("Music", Names());
        shell.CloseAppEditor();
        Assert.Equal("Pictures", Names());
    }
}
