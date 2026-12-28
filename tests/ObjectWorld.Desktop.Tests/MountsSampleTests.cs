using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Samples;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>The mounts sample (Spec 42 §9), regenerated with OBJECTWORLD_REGENERATE_SAMPLES=1, and that using mounts leaves no trace of where they are.</summary>
public sealed class MountsSampleTests : IDisposable
{
    private const string Telltale = "Telltale-4714";
    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "mounts-sample", Guid.NewGuid().ToString("N"))).FullName;
    private readonly string _pictures, _own;
    private readonly FakeDialogs _dialogs = new();

    public MountsSampleTests()
    {
        _pictures = Directory.CreateDirectory(Path.Combine(_root, "elsewhere", Telltale)).FullName;
        _own = Directory.CreateDirectory(Path.Combine(_root, "own")).FullName;
        Directory.CreateDirectory(Path.Combine(_pictures, "Trips"));
        foreach (var file in new[] { "a.png", "Trips/b.jpg", "words.txt" })
            File.WriteAllBytes(Path.Combine(_pictures, file), new byte[1024]);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static byte[] Generate()
    {
        var world = MountsSample.Create(WorldEnvironment.BuiltIn(new ManualDispatcher()));
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, world.Types);
    }

    [Fact]
    public void The_file_matches_the_generator_and_asks_for_nothing_it_requires()
    {
        var path = Path.Combine(SampleWorldTests.RepoRoot(), "samples", MountsSample.FileName);
        var generated = Generate();
        Assert.Equal(generated, Generate());
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));

        var root = WorldDocumentSerializer.Deserialize(generated).Snapshot.Root;
        var mount = Assert.Single(MountDeclarations.Parse(root.GetProperty(PropertyKeys.Mounts).AsString(), out _));
        Assert.Equal((MountsSample.Mount, false), (mount.Name, mount.Required));
    }

    [AvaloniaFact]
    public async Task Its_scripts_work_with_any_folder_and_the_place_of_it_is_in_no_file()
    {
        var ct = TestContext.Current.CancellationToken;
        var shell = TestApp.CreateShell();
        var settings = new UserSettingsStore(Path.Combine(_root, "settings.json"), []);
        settings.SetMounts([new PersonalMount("Private things", _pictures)]);
        shell.MountChoices = new MountChoices(Path.Combine(_own, "choices"));
        shell.OwnFolders = () => [_own];
        var scripting = new ScriptingViewModel(shell, TestApp.Compiler, dataFolder: Path.Combine(_own, "data"), stateFolder: Path.Combine(_own, "state"));
        var document = new DocumentViewModel(shell, scripting, new WorldLibrary(Path.Combine(_own, "library")), _dialogs);
        void Pump(Func<bool> until) => Assert.True(shell.Dispatcher().RunUntil(() =>
        {
            Dispatcher.UIThread.RunJobs();
            return until();
        }, TimeSpan.FromSeconds(60)), "Timed out.");
        string Text(string label) => shell.World.Find<LabelObject>(label)!.Text;
        void Click(string button) => scripting.Session.Behaviors.Raise(shell.World.Find<ButtonObject>(button)!.Id, SlotNames.Click);

        Assert.True(await document.OpenSampleAsync(MountsSample.Key));
        Assert.Empty(_dialogs.MountsAsked);
        scripting.TrustWorld();
        Click("Count");
        Pump(() => Text("Result").StartsWith("There is no folder", StringComparison.Ordinal));
        shell.MountChoices.Set(shell.World.WorldId, null, MountsSample.Mount, _pictures);
        Click("Count");
        Pump(() => Text("Result").StartsWith("Pictures: 2", StringComparison.Ordinal));
        scripting.MountPicker = (_, _, _) => Task.FromResult<string?>("Trips/b.jpg");
        Click("Pick");
        Pump(() => Text("Favourite").Contains("b.jpg", StringComparison.Ordinal));
        document.SaveNow();
        scripting.State.SetValue("shared", "count", "2");

        // The user's own folders are nothing to a script; only the declared name is there.
        var names = scripting.Session.Workspace.RunAsync("return string.Join(\",\", Mounts.Names);", null, _ => { }, ct);
        Pump(() => names.IsCompleted);
        Assert.Equal(MountsSample.Mount, (await names).ReturnValue);

        // After a restart of the world, its reference still finds the file.
        Assert.True(await document.ReloadAsync());
        Pump(() => Text("Favourite").Contains("still b.jpg", StringComparison.Ordinal));

        // Every script does with every stand-in.
        var run = new RunModeViewModel(shell, document, scripting);
        foreach (var kind in Enum.GetValues<TestMountKind>())
        {
            Assert.True(run.Test(kind));
            Click("Count");
            Pump(() => Text("Result").StartsWith(kind switch { TestMountKind.Missing => "There is no folder", TestMountKind.Empty => "There are no pictures", _ => "Pictures: 2" }, StringComparison.Ordinal));
            Assert.Equal(0, run.ScriptErrors);
            Assert.True(run.Exit());
        }

        _dialogs.SavePaths.Enqueue(Path.Combine(_own, "exported.oworld.json"));
        Assert.True(await document.ExportAsync()); // with its state
        Assert.DoesNotContain(_dialogs.Asked, a => a.Contains(Telltale, StringComparison.Ordinal));
        Assert.DoesNotContain(shell.World.Diagnostics.Entries, e => e.ToString().Contains(Telltale, StringComparison.Ordinal));
        document.Dispose();
        scripting.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var files = Directory.GetFiles(_own, "*", SearchOption.AllDirectories);
        Assert.Contains(files, f => f.Contains("exported", StringComparison.Ordinal));
        Assert.Contains(files, f => f.Contains("state", StringComparison.Ordinal));
        string[] with = [.. files.Where(f => Holds(f)).Select(f => Path.GetRelativePath(_own, f))];
        Assert.Equal([Path.Combine("choices", "mounts.json")], with); // which says it on purpose, and stays on this computer
    }

    private static bool Holds(string file)
    {
        var bytes = File.ReadAllBytes(file);
        return bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Telltale)) >= 0 || bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(Telltale)) >= 0;
    }
}
