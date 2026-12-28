using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop;

/// <summary>
/// Usage: <c>ObjectWorld.Desktop [options] [world.oworld.json]</c>
/// <list type="bullet">
/// <item><c>--safe-mode</c>: start with all authored behavior disabled and clocks paused.</item>
/// <item><c>--no-extensions</c>: load no extensions (recovery from an extension that breaks startup).</item>
/// <item><c>--extensions &lt;dir&gt;</c>: also search this folder for extensions (repeatable).</item>
/// <item><c>--trust-extension-folder &lt;dir&gt;</c>: load extensions under this folder without approval,
/// for your own build output (repeatable).</item>
/// <item><c>--library &lt;dir&gt;</c>: use this world library instead of <c>Documents\ObjectWorld</c>.</item>
/// <item><c>--settings &lt;file&gt;</c>: keep favorites and layout in this file instead of the user's own.</item>
/// <item><c>--browser-data &lt;dir&gt;</c>: keep the browser's profile (cookies, cache) in this folder.
/// Without it, a <c>--settings</c> file other than the default puts it next to that file.</item>
/// <item><c>--data &lt;dir&gt;</c>: keep durable queue messages and app storage (Spec 14) in this folder instead of
/// <c>%LOCALAPPDATA%\ObjectWorld\Data</c>. A <c>--settings</c> file other than the default puts it beside that file.</item>
/// <item><c>--secrets &lt;file&gt;</c>: keep secrets in this file instead of the user's own, e.g. for a test run.</item>
/// <item><c>--run &lt;world&gt;</c>: start in run mode (Spec 3) with a library world, given by title or ID,
/// or a world file, which is imported into the library first.</item>
/// <item><c>--mount &lt;name&gt;=&lt;folder&gt;</c>: the folder of a world's own mount (Spec 42 §4) for this run; it isn't saved (repeatable).</item>
/// <item><c>--trust</c>: trust the world given with <c>--run</c> (ignored without it).</item>
/// <item><c>--locked</c>: with <c>--run</c>, hide Edit this world and Open…, and turn Esc/F5 off.</item>
/// <item><c>--fullscreen</c>: with <c>--run</c>, start in full screen (Spec 8 §4).</item>
/// </list>
/// A world file given on the command line is imported into the library (untrusted) and opened.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect();
}

public sealed record StartupOptions(
    string? WorldPath,
    bool SafeMode,
    bool NoExtensions,
    IReadOnlyList<string> ExtensionFolders,
    IReadOnlyList<string> TrustedExtensionFolders,
    string? LibraryPath = null,
    string? SettingsPath = null,
    string? RunTarget = null,
    bool TrustRunWorld = false,
    bool Locked = false,
    bool FullScreen = false,
    string? BrowserDataPath = null,
    string? DataPath = null,
    string? SecretsPath = null,
    IReadOnlyDictionary<string, string>? Mounts = null)
{
    /// <summary>
    /// The browser's profile folder (Spec 11 §4): <c>--browser-data</c>; else, for a <c>--settings</c>
    /// file other than the default, <c>&lt;settings name&gt;.browser</c> beside it, so a test instance
    /// never shares the user's profile; else <c>%LOCALAPPDATA%\ObjectWorld\Browser</c>.
    /// </summary>
    public string BrowserDataFolder(string defaultSettingsPath, string localAppData)
    {
        if (BrowserDataPath is { } explicitFolder)
            return explicitFolder;
        if (SettingsPath is { } settings && !string.Equals(Path.GetFullPath(settings), Path.GetFullPath(defaultSettingsPath), StringComparison.OrdinalIgnoreCase))
            return Path.Combine(Path.GetDirectoryName(settings)!, Path.GetFileNameWithoutExtension(settings) + ".browser");
        return Path.Combine(localAppData, "ObjectWorld", "Browser");
    }

    /// <summary>
    /// The durable data folder (Spec 14 §6): <c>--data</c>; else, for a <c>--settings</c> file other than
    /// the default, <c>&lt;settings name&gt;.data</c> beside it, so a test instance never shares the user's
    /// messages; else <c>%LOCALAPPDATA%\ObjectWorld\Data</c>.
    /// </summary>
    public string DataFolder(string defaultSettingsPath, string localAppData)
    {
        if (DataPath is { } explicitFolder)
            return explicitFolder;
        if (SettingsPath is { } settings && !string.Equals(Path.GetFullPath(settings), Path.GetFullPath(defaultSettingsPath), StringComparison.OrdinalIgnoreCase))
            return Path.Combine(Path.GetDirectoryName(settings)!, Path.GetFileNameWithoutExtension(settings) + ".data");
        return Path.Combine(localAppData, "ObjectWorld", "Data");
    }

    /// <summary>Every folder this run keeps something of its own in, whether it is there yet or not. None can be mounted (Spec 42 §2).</summary>
    public IReadOnlyList<string> OwnFolders(string defaultSettingsPath, string defaultSecretsPath, string defaultLibrary, string localAppData) =>
    [
        LibraryPath ?? defaultLibrary,
        DataFolder(defaultSettingsPath, localAppData),
        BrowserDataFolder(defaultSettingsPath, localAppData),
        Path.GetDirectoryName(Path.GetFullPath(SettingsPath ?? defaultSettingsPath))!,
        Path.GetDirectoryName(Path.GetFullPath(SecretsPath ?? defaultSecretsPath))!,
        // The user's own stay closed when a run is told to use others.
        defaultLibrary,
        Path.GetDirectoryName(defaultSettingsPath)!,
        Path.GetDirectoryName(defaultSecretsPath)!,
    ];

    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        string? world = null;
        bool safeMode = false, noExtensions = false;
        var folders = new List<string>();
        var trusted = new List<string>();
        string? library = null, settings = null, run = null, browserData = null, data = null, secretsFile = null;
        var mounts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool trust = false, locked = false, fullScreen = false;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            string Value() => i + 1 < args.Count ? ResolveFolder(args[++i]) : throw new ArgumentException($"{arg} needs a folder.");
            switch (arg.ToLowerInvariant())
            {
                case "--safe-mode": safeMode = true; break;
                case "--no-extensions": noExtensions = true; break;
                case "--extensions": folders.Add(Value()); break;
                case "--trust-extension-folder": trusted.Add(Value()); break;
                case "--library": library = i + 1 < args.Count ? Path.GetFullPath(args[++i]) : throw new ArgumentException($"{arg} needs a folder."); break;
                case "--settings": settings = i + 1 < args.Count ? Path.GetFullPath(args[++i]) : throw new ArgumentException($"{arg} needs a file."); break;
                case "--run": run = i + 1 < args.Count && !string.IsNullOrWhiteSpace(args[i + 1]) ? args[++i] : throw new ArgumentException($"{arg} needs a world: a library title or ID, or a file."); break;
                case "--browser-data": browserData = i + 1 < args.Count ? Path.GetFullPath(args[++i]) : throw new ArgumentException($"{arg} needs a folder."); break;
                case "--data": data = i + 1 < args.Count ? Path.GetFullPath(args[++i]) : throw new ArgumentException($"{arg} needs a folder."); break;
                case "--secrets": secretsFile = i + 1 < args.Count ? Path.GetFullPath(args[++i]) : throw new ArgumentException($"{arg} needs a file."); break;
                case "--mount":
                    var mount = i + 1 < args.Count ? args[++i].Split('=', 2) : [];
                    if (mount.Length < 2 || !Core.Mounts.MountDeclarations.IsName(mount[0]) || !Path.IsPathFullyQualified(mount[1]))
                        throw new ArgumentException($"{arg} needs a name and a folder with its full path, such as Music=D:\\Music.");
                    mounts[mount[0]] = Path.GetFullPath(mount[1]);
                    break;
                case "--trust": trust = true; break;
                case "--locked": locked = true; break;
                case "--fullscreen": fullScreen = true; break;
                default:
                    if (!arg.StartsWith("--", StringComparison.Ordinal))
                        world ??= arg;
                    break;
            }
        }
        // --trust, --locked and --fullscreen only mean something for the world given with --run.
        return new StartupOptions(world, safeMode, noExtensions, folders, trusted, library, settings, run,
            trust && run is not null, locked && run is not null, fullScreen && run is not null, browserData, data, secretsFile, mounts);
    }

    /// <summary>
    /// A relative folder is looked up from the current directory, then from the app's folder and each
    /// of its parents, so <c>artifacts/extensions</c> finds the repository's folder however the app is
    /// started (IDEs differ in the working directory they use). Unfound folders stay relative to the
    /// current directory and are reported at startup.
    /// </summary>
    public static string ResolveFolder(string folder, string? currentDirectory = null, string? appDirectory = null)
    {
        if (Path.IsPathRooted(folder))
            return Path.GetFullPath(folder);
        var fromCurrent = Path.GetFullPath(folder, currentDirectory ?? Environment.CurrentDirectory);
        if (Directory.Exists(fromCurrent))
            return fromCurrent;
        for (var dir = new DirectoryInfo(appDirectory ?? AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, folder);
            if (Directory.Exists(candidate))
                return Path.GetFullPath(candidate);
        }
        return fromCurrent;
    }

    public ExtensionHostOptions ToHostOptions() => new()
    {
        Roots = [.. ExtensionHostOptions.DefaultRoots, .. ExtensionFolders],
        NoExtensions = NoExtensions,
        TrustedFolders = TrustedExtensionFolders,
    };
}

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://ObjectWorld.Desktop/"))
        {
            Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml"),
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var startup = StartupOptions.Parse(desktop.Args ?? []);
            var hostOptions = startup.ToHostOptions();
            var approvals = new ExtensionApprovalStore(ExtensionApprovalStore.DefaultPath);

            // Discovery reads manifests only; no extension code runs before the user has approved it.
            var discovered = ExtensionHost.Discover(hostOptions);
            var pending = ExtensionHost.PendingApproval(discovered, approvals, hostOptions);
            if (pending.Count == 0)
            {
                desktop.MainWindow = CreateMainWindow(startup, hostOptions, discovered, approvals);
            }
            else
            {
                var approval = new ExtensionApprovalViewModel(pending, approvals.Approvals);
                var prompt = new ExtensionApprovalWindow(approval);
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                prompt.Closed += (_, _) =>
                {
                    approval.Apply(approvals);
                    var main = CreateMainWindow(startup, hostOptions, discovered, approvals);
                    desktop.MainWindow = main;
                    desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                    main.Show();
                };
                desktop.MainWindow = prompt;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static MainWindow CreateMainWindow(
        StartupOptions startup, ExtensionHostOptions hostOptions, IReadOnlyList<DiscoveredExtension> discovered, ExtensionApprovalStore approvals)
    {
        var loaded = ExtensionHost.Load([BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source], discovered, approvals, hostOptions);
        var environment = new WorldEnvironment(new AvaloniaWorldDispatcher(), loaded.Catalog);
        var shell = new ShellViewModel(() => environment.CreateWorld())
        {
            UrlLauncher = uri => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose(),
        };
        shell.MountChoices = new MountChoices(startup.DataFolder(UserSettingsStore.DefaultPath, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), startup.Mounts);
        var (secrets, redact) = CreateSecretStore(startup.SecretsPath);
        var libraryPath = startup.LibraryPath ?? WorldLibrary.DefaultRoot;
        var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog, secrets: secrets, redact: redact,
            stateFolder: Path.Combine(Path.GetFullPath(libraryPath), "state"),
            dataFolder: startup.DataFolder(UserSettingsStore.DefaultPath, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)))
        {
            SafeMode = startup.SafeMode,
            WarmUpLanguage = true,
        };
        var extensions = new ExtensionsViewModel(loaded.Extensions, approvals, hostOptions);
        var settings = new UserSettingsStore(startup.SettingsPath ?? UserSettingsStore.DefaultPath, RibbonViewModel.DefaultFavorites);
        var library = new WorldLibrary(libraryPath, registryFactory: environment.Catalog.CreateTypeRegistry);
        shell.BrowserDataFolder = startup.BrowserDataFolder(UserSettingsStore.DefaultPath,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        var window = new MainWindow(shell, scripting, environment.CreateRenderers(), environment: environment, extensions: extensions, settings: settings, library: library);
        window.OwnFolders = [.. startup.OwnFolders(UserSettingsStore.DefaultPath, OperatingSystem.IsWindows() ? DpapiSecretStore.DefaultPath : UserSettingsStore.DefaultPath, WorldLibrary.DefaultRoot,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)), ViewModels.ExternalEdits.DefaultFolder];
        window.PersonalMounts.ShowInExplorer = window.DeclaredMounts.ShowInExplorer = ShowInExplorer;
        window.EnableExternalEdits(ViewModels.ExternalEdits.DefaultFolder, new ViewModels.WindowsProgramLauncher());

        // Open the library world first, so the startup messages below are logged into it. That may take until the user has chosen folders.
        var starting = startup.RunTarget is { } run
            ? window.StartRunAsync(run, startup.TrustRunWorld, startup.Locked, startup.FullScreen)
            : window.Document.StartAsync(startup.WorldPath is { } path ? Path.GetFullPath(path) : null);
        _ = LogStartupAsync();
        return window;

        async Task LogStartupAsync()
        {
            try { await starting; }
            catch (Exception ex) { shell.ReportError($"Startup failed: {ex.Message}"); }
            if (settings.LoadError is { } settingsError)
                shell.World.Diagnostics.Log(DiagnosticSeverity.Warning, "settings", settingsError, shell.World.WorldId);

            LogExtensionSummary(shell, loaded.Extensions, approvals);
            var missing = startup.ExtensionFolders.Concat(startup.TrustedExtensionFolders).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(f => !Directory.Exists(f)).ToList();
            foreach (var folder in missing)
                shell.World.Diagnostics.Log(DiagnosticSeverity.Warning, "extensions", $"Extension folder not found: {folder}", shell.World.WorldId);
            if (missing.Count > 0)
                shell.ShowStatus($"Extension folder not found: {missing[0]}. Build the solution, or check --extensions.", isError: true);
        }
    }

    /// <summary>Shows a folder, or a file selected in its folder. The file itself is never opened.</summary>
    private static void ShowInExplorer(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows() && (File.Exists(path) || Directory.Exists(path)))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { File.Exists(path) ? "/select," + path : path } })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    /// <summary>DPAPI-encrypted secrets on Windows (the supported platform); an in-memory store elsewhere.</summary>
    private static (Extensibility.ISecretStore Store, Func<string, string> Redact) CreateSecretStore(string? path)
    {
        if (OperatingSystem.IsWindows())
        {
            var store = new DpapiSecretStore(path ?? DpapiSecretStore.DefaultPath);
            return (store, SecretRedactor.For(store).Redact);
        }
        var memory = new InMemorySecretStore();
        return (memory, memory.CreateRedactor().Redact);
    }

    private static void LogExtensionSummary(ShellViewModel shell, IReadOnlyList<ExtensionInfo> extensions, ExtensionApprovalStore approvals)
    {
        var log = shell.World.Diagnostics;
        if (approvals.LoadError is { } storeError)
            log.Log(DiagnosticSeverity.Warning, "extensions", storeError);
        foreach (var e in extensions)
        {
            var (severity, text) = e.State switch
            {
                ExtensionState.Loaded => (DiagnosticSeverity.Info, $"Loaded extension {e.Id} ({string.Join(", ", e.RegisteredTypes ?? [])})."),
                ExtensionState.Disabled or ExtensionState.AwaitingApproval => (DiagnosticSeverity.Info, $"Extension {e.Id} not loaded: {e.State}."),
                _ => (DiagnosticSeverity.Warning, $"Extension {e.Id} not loaded ({e.State}): {e.Error}"),
            };
            log.Log(severity, "extensions", text, shell.World.WorldId);
        }
    }
}
