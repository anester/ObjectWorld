using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Samples;
using ObjectWorld.Persistence;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

public class SampleWorldTests
{
    internal static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ObjectWorld.sln")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Repository root not found.");
    }

    private static byte[] Generate()
    {
        var world = SampleWorlds.CreateCounterWorld(new ManualDispatcher());
        // With the registry, as the app saves: runtime-only properties stay out of the file.
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), new WorldMetadata(SampleWorlds.CounterWorkspace), DateTimeOffset.UnixEpoch, world.Types);
    }

    [Fact]
    public void Generator_IsDeterministic() => Assert.Equal(Generate(), Generate());

    /// <summary>
    /// The committed sample must match the generator. To regenerate after changing the sample, run the
    /// tests with OBJECTWORLD_REGENERATE_SAMPLES=1.
    /// </summary>
    [Fact]
    public void CommittedSampleFile_MatchesGenerator()
    {
        var path = Path.Combine(RepoRoot(), "samples", SampleWorlds.CounterFileName);
        var generated = Generate();
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);

        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));
    }

    [Fact]
    public void EverySampleBehavior_Compiles()
    {
        var world = SampleWorlds.CreateCounterWorld(new ManualDispatcher());
        var compiler = TestApp.Compiler;
        var behaviors = world.CaptureSnapshot().Objects.Values.SelectMany(o => o.Behaviors.Values).ToList();

        Assert.Equal(4, behaviors.Count);
        Assert.All(behaviors, b => Assert.True(compiler.Compile<BehaviorGlobals>(b.Source).Succeeded, b.Source));
        Assert.True(compiler.Compile<WorkspaceGlobals>(SampleWorlds.CounterWorkspace).Succeeded);
    }

    [Fact]
    public void Sample_LoadsFromFile_AndItsBehaviorsWorkOnceTrusted()
    {
        var loaded = WorldDocumentSerializer.Deserialize(File.ReadAllBytes(Path.Combine(RepoRoot(), "samples", SampleWorlds.CounterFileName)));
        Assert.Empty(loaded.Warnings);

        var shell = TestApp.CreateShell();
        using var scripting = new ViewModels.ScriptingViewModel(shell, TestApp.Compiler);
        shell.ReplaceWorld(Core.Runtime.WorldRuntime.Restore(loaded.Snapshot, shell.Dispatcher(), loaded.Registry), trusted: false);
        scripting.TrustWorld();

        var increment = shell.World.Find("Increment");
        shell.RaiseObjectEvent(increment.Id, SlotNames.Click);
        shell.RaiseObjectEvent(increment.Id, SlotNames.Click);
        shell.PumpUntil(() => shell.World.Find<LabelObject>("CountLabel").Text == "2");

        var name = shell.World.Find<TextBoxObject>("Name"); // a commit text box: its view stores, then raises Changed
        name.Text = "Ada";
        shell.RaiseObjectEvent(name.Id, SlotNames.Changed, Core.Values.WorldValue.Of("Ada"));
        shell.PumpUntil(() => shell.World.Find<LabelObject>("Greeting").Text == "Hello, Ada!");

        shell.RaiseObjectEvent(shell.World.Find("Reset").Id, SlotNames.Click);
        shell.PumpUntil(() => shell.World.Find<CounterObject>("Count").Value == 0);
    }

    [Fact]
    public void StartupOptions_ParseFlagsFoldersAndWorld()
    {
        var empty = StartupOptions.Parse([]);
        Assert.Equal((null, false, false), (empty.WorldPath, empty.SafeMode, empty.NoExtensions));
        Assert.Empty(empty.ExtensionFolders);

        var all = StartupOptions.Parse(["--safe-mode", "--extensions", "ext1", "w.oworld.json", "--no-extensions", "--trust-extension-folder", "dev", "--extensions", "ext2"]);
        Assert.Equal("w.oworld.json", all.WorldPath);
        Assert.True(all.SafeMode && all.NoExtensions);
        Assert.Equal([Path.GetFullPath("ext1"), Path.GetFullPath("ext2")], all.ExtensionFolders);
        Assert.Equal([Path.GetFullPath("dev")], all.TrustedExtensionFolders);

        var roots = all.ToHostOptions().Roots;
        Assert.Equal(Hosting.ExtensionHostOptions.DefaultRoots.Count + 2, roots.Count);
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--extensions"]));

        var isolated = StartupOptions.Parse(["--library", "lib", "--settings", "s.json"]);
        Assert.Equal(Path.GetFullPath("lib"), isolated.LibraryPath);
        Assert.Equal(Path.GetFullPath("s.json"), isolated.SettingsPath);
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--settings"]));
    }

    [Fact]
    public void StartupOptions_RunTrustAndLocked() // Spec 3 §1, §3, §4
    {
        var run = StartupOptions.Parse(["--run", "Orders dashboard", "--trust", "--locked"]);
        Assert.Equal(("Orders dashboard", true, true), (run.RunTarget, run.TrustRunWorld, run.Locked));

        // --trust and --locked only apply to the world given with --run.
        var editor = StartupOptions.Parse(["--trust", "--locked", "w.oworld.json"]);
        Assert.Equal((null, false, false), (editor.RunTarget, editor.TrustRunWorld, editor.Locked));
        Assert.Equal("w.oworld.json", editor.WorldPath);

        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--run"]));
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--run", " "]));
    }

    [Fact]
    public void RelativeExtensionFolder_IsFoundFromTheAppFolder_WhateverTheWorkingDirectory()
    {
        var repo = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "resolve", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var extensions = Directory.CreateDirectory(Path.Combine(repo, "artifacts", "extensions")).FullName;
            var app = Directory.CreateDirectory(Path.Combine(repo, "src", "App", "bin", "Debug")).FullName;
            var elsewhere = Directory.CreateDirectory(Path.Combine(repo, "elsewhere")).FullName;

            Assert.Equal(extensions, StartupOptions.ResolveFolder(Path.Combine("artifacts", "extensions"), elsewhere, app)); // e.g. the IDE runs in bin
            Assert.Equal(extensions, StartupOptions.ResolveFolder(Path.Combine("artifacts", "extensions"), repo, app)); // from the repository root
            Assert.Equal(Path.Combine(elsewhere, "missing"), StartupOptions.ResolveFolder("missing", elsewhere, app)); // reported at startup
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    [Fact]
    public void DesktopSample_MatchesGenerator() // Spec 10 §8
    {
        static byte[] Generate()
        {
            var w = SampleWorlds.CreateDesktopWorld(WorldEnvironment.BuiltIn(new ManualDispatcher()));
            return WorldDocumentSerializer.Serialize(w.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, w.Types);
        }
        var path = Path.Combine(RepoRoot(), "samples", SampleWorlds.DesktopFileName);
        var generated = Generate();
        Assert.Equal(generated, Generate());
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));

        var world = SampleWorlds.CreateDesktopWorld(WorldEnvironment.BuiltIn(new ManualDispatcher()));
        var windows = world.Desktop.Children.Select(world.GetSnapshot).ToList();
        Assert.Equal(3, windows.Count(o => o.TypeKey == TypeKeys.Window));
        Assert.Equal(WindowStates.Minimized, windows.Single(o => o.Name == "Clock").GetProperty(PropertyKeys.WindowState).AsString());
    }

    [Fact]
    public void MiniAppsSample_MatchesGenerator_AndItsAppsWork() // Spec 12 §9
    {
        static byte[] Generate()
        {
            var w = MiniAppsSample.Create(WorldEnvironment.BuiltIn(new ManualDispatcher()));
            return WorldDocumentSerializer.Serialize(w.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, w.Types);
        }
        var path = Path.Combine(RepoRoot(), "samples", MiniAppsSample.FileName);
        var generated = Generate();
        Assert.Equal(generated, Generate());
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));

        var loaded = WorldDocumentSerializer.Deserialize(generated);
        var apps = loaded.Snapshot.Objects.Values.Where(o => o.TypeKey == TypeKeys.App).ToList();
        Assert.Equal(["Counter", "Stopwatch"], apps.Select(a => a.Name).Order());
        Assert.Equal(2, loaded.Snapshot.Objects.Values.Count(o => o.TypeKey == TypeKeys.AppLauncher));
        var behaviors = apps.SelectMany(a => a.App!.World.Objects.Values).SelectMany(o => o.Behaviors.Values).ToList();
        Assert.Equal(3, behaviors.Count);
        Assert.All(behaviors, b => Assert.True(TestApp.Compiler.Compile<Scripting.BehaviorGlobals>(b.Source).Succeeded, b.Source));
    }

    [Fact]
    public void SharedCodeSample_MatchesGenerator_AndItsCodeAndBehaviorsCompile() // Spec 13.6
    {
        static byte[] Generate()
        {
            var w = SharedCodeSample.Create(WorldEnvironment.BuiltIn(new ManualDispatcher()));
            return WorldDocumentSerializer.Serialize(w.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, w.Types);
        }
        var path = Path.Combine(RepoRoot(), "samples", SharedCodeSample.FileName);
        var generated = Generate();
        Assert.Equal(generated, Generate());
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));

        var loaded = WorldDocumentSerializer.Deserialize(generated);
        var library = TestApp.Compiler.CompileLibrary(loaded.Snapshot.Root.Code);
        Assert.True(library.Succeeded, library.FormatErrors());
        var behaviors = loaded.Snapshot.Objects.Values.Concat(loaded.Snapshot.Objects.Values.SelectMany(o => o.App?.World.Objects.Values ?? []))
            .SelectMany(o => o.Behaviors.Values).ToList();
        Assert.Equal(3, behaviors.Count);
        Assert.All(behaviors, b => Assert.True(TestApp.Compiler.Compile<Scripting.BehaviorGlobals>(b.Source, library: library.Library).Succeeded, b.Source));
    }

    [Fact]
    public void MessageBusSample_MatchesGenerator_AndItsBehaviorsCompile() // Spec 14.6
    {
        static byte[] Generate()
        {
            var w = MessageBusSample.Create(WorldEnvironment.BuiltIn(new ManualDispatcher()));
            return WorldDocumentSerializer.Serialize(w.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, w.Types);
        }
        var path = Path.Combine(RepoRoot(), "samples", MessageBusSample.FileName);
        var generated = Generate();
        Assert.Equal(generated, Generate());
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));

        var loaded = WorldDocumentSerializer.Deserialize(generated);
        Assert.Equal(["announce", "orders", "prices"], loaded.Snapshot.Objects.Values.Where(o => o.TypeKey == TypeKeys.Queue).Select(o => o.Name!).Order());
        var behaviors = loaded.Snapshot.Objects.Values.Concat(loaded.Snapshot.Objects.Values.SelectMany(o => o.App?.World.Objects.Values ?? []))
            .SelectMany(o => o.Behaviors.Values).ToList();
        Assert.Equal(4, behaviors.Count);
        Assert.All(behaviors, b => Assert.True(TestApp.Compiler.Compile<Scripting.BehaviorGlobals>(b.Source).Succeeded, b.Source));
    }

    private static byte[] GenerateFiles()
    {
        var w = FilesSample.Create(WorldEnvironment.BuiltIn(new ManualDispatcher()));
        return WorldDocumentSerializer.Serialize(w.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, w.Types, w.Contents);
    }

    [Fact]
    public void FilesSample_MatchesGenerator_HasEveryBuiltInTypeAndItsBehaviorsCompile() // Spec 41 §12
    {
        var path = Path.Combine(RepoRoot(), "samples", FilesSample.FileName);
        var generated = GenerateFiles();
        Assert.Equal(generated, GenerateFiles());
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));

        var environment = WorldEnvironment.BuiltIn(new ManualDispatcher());
        var world = environment.Restore(WorldDocumentSerializer.Deserialize(generated, environment.Catalog.CreateTypeRegistry));
        var used = world.Files.Entries.Values.Select(e => e.TypeId).ToHashSet();
        Assert.All(environment.Catalog.FileTypes.All, t => Assert.Contains(t.Id, used));
        Assert.Equal("table", world.Find<DocumentObject>("Tasks")!.Kind);
        var snapshot = world.CaptureSnapshot();
        var behaviors = snapshot.Objects.Values.Concat(snapshot.Objects.Values.SelectMany(o => o.App?.World.Objects.Values ?? [])).SelectMany(o => o.Behaviors.Values).ToList();
        Assert.Equal(5, behaviors.Count);
        Assert.All(behaviors, b =>
        {
            var result = TestApp.Compiler.Compile<BehaviorGlobals>(b.Source);
            Assert.True(result.Succeeded, result.FormatErrors());
        });
    }

    private static byte[] GenerateAppLayout()
    {
        var world = SampleWorlds.CreateAppLayoutWorld(WorldEnvironment.BuiltIn(new ManualDispatcher()));
        return WorldDocumentSerializer.Serialize(world.CaptureSnapshot(), WorldMetadata.Empty, DateTimeOffset.UnixEpoch, world.Types);
    }

    [Fact]
    public void AppLayoutSample_MatchesGenerator_AndItsBehaviorCompiles() // Spec 9 §8
    {
        var path = Path.Combine(RepoRoot(), "samples", SampleWorlds.AppLayoutFileName);
        var generated = GenerateAppLayout();
        Assert.Equal(generated, GenerateAppLayout());
        if (Environment.GetEnvironmentVariable("OBJECTWORLD_REGENERATE_SAMPLES") == "1")
            File.WriteAllBytes(path, generated);
        Assert.True(File.Exists(path), $"Missing {path}; run with OBJECTWORLD_REGENERATE_SAMPLES=1.");
        Assert.Equal(generated, File.ReadAllBytes(path));

        var world = SampleWorlds.CreateAppLayoutWorld(WorldEnvironment.BuiltIn(new ManualDispatcher()));
        Assert.Equal(DesktopSizes.Stretch, world.Get<WorldObject>(world.RootId).DesktopSize);
        Assert.Equal(["top", "bottom", "left", "fill"], world.Desktop.Children.Select(id => world.GetSnapshot(id).GetProperty(PropertyKeys.Dock).AsString()));
        var source = world.Desktop.Snapshot.Behaviors[SlotNames.Resized].Source;
        Assert.True(TestApp.Compiler.Compile<BehaviorGlobals>(source).Succeeded, source);
    }
}
