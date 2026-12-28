using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.Samples;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// The Music sample (Spec 43 §7), regenerated with OBJECTWORLD_REGENERATE_SAMPLES=1, run with the Music extension from its folder and a sound
/// device that does nothing.
/// </summary>
public sealed class MusicSampleTests : IDisposable
{
    private const string Telltale = "Telltale-4743";

    /// <summary>An output, and the device it opens: nothing is ever read from it, so a track plays until it is stopped.</summary>
    public class Silent : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method!.ReturnType == typeof(void) ? null : Create(method.ReturnType, typeof(Silent));
    }

    private static readonly Lazy<ExtensionSource> Music = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "music", Guid.NewGuid().ToString("N"));
        var folder = TestApp.InstallExtension(Path.Combine("extensions", "ObjectWorld.Extensions.Music"), root, "objectworld.music");
        var manifest = ExtensionManifest.Load(folder);
        var (assembly, real) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        var output = assembly.GetType("ObjectWorld.Extensions.Music.Playback.ISoundOutput")!;
        var make = Expression.Lambda(typeof(Func<>).MakeGenericType(output), Expression.Constant(DispatchProxy.Create(output, typeof(Silent)), output)).Compile();
        return new ExtensionSource(manifest.Id, (IObjectWorldExtension)Activator.CreateInstance(real.GetType(), make)!, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    });

    private static WorldEnvironment Environment() => new(new ManualDispatcher(), ExtensionCatalog.Build([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source, Music.Value]));

    private readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "music-sample", Guid.NewGuid().ToString("N"))).FullName;
    private readonly string _songs, _own;
    private readonly FakeDialogs _dialogs = new();

    public MusicSampleTests()
    {
        _songs = Directory.CreateDirectory(Path.Combine(_root, "elsewhere", Telltale)).FullName;
        _own = Directory.CreateDirectory(Path.Combine(_root, "own")).FullName;
        Directory.CreateDirectory(Path.Combine(_songs, "Live"));
        foreach (var file in new[] { "Harbour, at 'dawn'.wav", "Low tide.wav", "Live/Harbour.wav" })
            File.WriteAllBytes(Path.Combine(_songs, file), Wav());
        File.WriteAllText(Path.Combine(_songs, "Harbour.txt"), "no song");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>A second of silence, 8000 samples of 16 bits.</summary>
    private static byte[] Wav()
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write("RIFF"u8);
        writer.Write(36 + 16000);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(8000);
        writer.Write(16000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(16000);
        writer.Write(new byte[16000]);
        return file.ToArray();
    }

    [Fact]
    public void The_file_matches_the_generator_and_its_scripts_compile()
    {
        static byte[] Generate()
        {
            var world = MusicSample.Create(Environment());
            return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, world.Types);
        }
        var path = Path.Combine(SampleWorldTests.RepoRoot(), "samples", MusicSample.FileName);
        var generated = Generate();
        Assert.Equal(generated, Generate());
        if (System.Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));

        var compiler = Environment().CreateCompiler();
        foreach (var script in new[] { MusicSample.Start, MusicSample.Search, MusicSample.Add, MusicSample.PlayAll, MusicSample.Save, MusicSample.Open })
        {
            var result = compiler.Compile<Scripting.BehaviorGlobals>(script);
            Assert.True(result.Succeeded, result.FormatErrors());
        }
    }

    [AvaloniaFact]
    public async Task The_app_asks_for_the_folder_plays_and_remembers_and_the_place_of_the_folder_is_in_no_file()
    {
        var environment = Environment();
        Assert.All(environment.Catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        var shell = new ShellViewModel(() => environment.CreateWorld()) { MountChoices = new MountChoices(Path.Combine(_own, "choices")), OwnFolders = () => [_own] };
        var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog, dataFolder: Path.Combine(_own, "data"), stateFolder: Path.Combine(_own, "state"));
        var document = new DocumentViewModel(shell, scripting, new WorldLibrary(Path.Combine(_own, "library"), registryFactory: environment.Catalog.CreateTypeRegistry), _dialogs, environment: environment);
        var window = new MainWindow(shell, scripting, environment.CreateRenderers(), document, environment);
        window.Show();
        void Pump(Func<bool> until, string what) => Assert.True(shell.Dispatcher().RunUntil(() =>
        {
            Dispatcher.UIThread.RunJobs();
            return until();
        }, TimeSpan.FromSeconds(60)), "Timed out: " + what);

        // The world itself needs no folder; starting the app does.
        Assert.True(await document.OpenSampleAsync(MusicSample.Key));
        Assert.Empty(_dialogs.MountsAsked);
        scripting.TrustWorld();
        shell.Mode = CanvasMode.Interact;
        var app = shell.World.Find("Music").Id;
        Assert.False(await scripting.LaunchAppAsync(app));
        Assert.Single(_dialogs.MountsAsked);
        shell.MountChoices.Set(shell.World.WorldId, app.Value, MusicSample.Mount, _songs);

        InstanceWindow running = null!;
        ObjectHandle Get(string name) => running.Instance.World.Find(name);
        string Text(string name, string key) => Get(name).GetProperty(key).AsString();
        string Status() => Text("Status", PropertyKeys.Text);
        void Raise(string name, string slot) => running.Shell.RaiseObjectEvent(Get(name).Id, slot);
        void Set(string name, string key, string value) => running.Instance.World.ExecuteOrThrow(new SetPropertyCommand(Get(name).Id, key, WorldValue.Of(value)));
        DataListView Found() => (DataListView)running.Content.Views[Get("Found").Id];
        async Task Launch(string expected)
        {
            Assert.True(await scripting.LaunchAppAsync(app));
            running = Assert.Single(window.Instances.All);
            Pump(() => Status().StartsWith(expected, StringComparison.Ordinal), $"'{expected}', but it says '{Status()}'");
        }

        await Launch("Songs: 3.");
        Assert.True(await scripting.LaunchAppAsync(app));
        Assert.Single(window.Instances.All);
        Set("Search", PropertyKeys.Text, "harbour");
        Raise("Search", SlotNames.Changed);
        Pump(() => Status().StartsWith("Songs: 2.", StringComparison.Ordinal), "the search");
        Pump(() => Found().Items.Count == 2, "the list");
        Assert.Contains("Harbour, at 'dawn'", Found().Items);
        Raise("Save", SlotNames.Click);
        Pump(() => Status().StartsWith("Type a name", StringComparison.Ordinal), "no name yet");

        // A click adds a song, also the same one again.
        var added = Found().Items[0];
        for (var i = 0; i < 2; i++)
        {
            Found().Select(0);
            Pump(() => Text("Found", PropertyKeys.Selected) == "" && Found().SelectedIndex == -1, "the click is done");
        }
        Set("Name", PropertyKeys.Text, "Evening");
        Raise("Save", SlotNames.Click);
        Pump(() => Status() == "Saved as Evening.", "saved");

        Raise("Play all", SlotNames.Click);
        Pump(() => Get("Player").GetProperty("playing").AsBool(), "it plays");
        Assert.Equal((Found().Items[0], 0L), (Text("Player", "title"), Get("Player").GetProperty("index").AsInt()));
        document.SaveNow();
        var closing = running.View.CloseAsync();
        Pump(() => closing.IsCompleted && window.Instances.All.Count == 0, "closed");

        // Started again: the saved playlist is there, and plays what it had.
        await Launch("Songs: 3.");
        Assert.Equal(["Evening"], running.Instance.World.Find<DropdownObject>("Saved").Items);
        Set("Saved", PropertyKeys.Selected, "Evening");
        Raise("Saved", SlotNames.Changed);
        Pump(() => Text("Player", "title") == added && Text("Name", PropertyKeys.Text) == "Evening", "the saved playlist plays");
        document.SaveNow();
        closing = running.View.CloseAsync();
        Pump(() => closing.IsCompleted && window.Instances.All.Count == 0, "closed again");

        // It does with every stand-in.
        foreach (var kind in Enum.GetValues<TestMountKind>())
        {
            Assert.True(window.RunMode.Test(kind));
            await Launch(kind switch { TestMountKind.Missing => "The music folder isn't there", TestMountKind.Empty => "No songs found", _ => "Songs: 3." });
            var there = kind is TestMountKind.Scrambled or TestMountKind.Vanishing;
            Pump(() => Found().Items.Count == (there ? 3 : 0), "the list of " + kind);
            if (there)
            {
                Found().Select(1);
                Pump(() => Text("Found", PropertyKeys.Selected) == "" && Found().SelectedIndex == -1, "the click with " + kind);
            }
            Set("Name", PropertyKeys.Text, "Test");
            Raise("Save", SlotNames.Click);
            Pump(() => Status() == "Saved as Test.", "saved with " + kind);
            Raise("Play all", SlotNames.Click);
            if (there)
                Pump(() => kind == TestMountKind.Scrambled ? Get("Player").GetProperty("playing").AsBool() : Text("Player", "lastError").Length > 0, "play with " + kind);
            Set("Saved", PropertyKeys.Selected, "Test");
            Set("Name", PropertyKeys.Text, "");
            Raise("Saved", SlotNames.Changed);
            Pump(() => Text("Name", PropertyKeys.Text) == "Test", "opened with " + kind);
            Assert.Equal(0, window.RunMode.ScriptErrors);
            Assert.DoesNotContain(running.Instance.World.Diagnostics.Entries, e => e.Severity >= Core.Diagnostics.DiagnosticSeverity.Warning);
            Assert.True(window.RunMode.Exit());
        }
        Assert.True(document.SaveNow());

        _dialogs.SavePaths.Enqueue(Path.Combine(_own, "exported.oworld.json"));
        Assert.True(await document.ExportAsync());
        window.CloseAndFlush();
        scripting.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var files = Directory.GetFiles(_own, "*", SearchOption.AllDirectories);
        string[] Holding(string text) => [.. files.Where(f => File.ReadAllBytes(f).AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0).Select(f => Path.GetRelativePath(_own, f)).Order(StringComparer.Ordinal)];
        Assert.Equal([Path.Combine("choices", "mounts.json")], Holding(Telltale));
        // What was played is in the app's own store, and in no world.
        Assert.NotEmpty(Holding("Harbour"));
        Assert.DoesNotContain(Holding("Harbour"), f => f.EndsWith(".json", StringComparison.Ordinal));
    }
}
