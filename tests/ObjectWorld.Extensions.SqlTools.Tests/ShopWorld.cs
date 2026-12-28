using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Automation;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql.Tests;
using ObjectWorld.Hosting;

[assembly: AvaloniaTestApplication(typeof(ObjectWorld.Extensions.SqlTools.Tests.TestApp))]

namespace ObjectWorld.Extensions.SqlTools.Tests;

public sealed class TestApp : Application
{
    public override void Initialize() => Styles.Add(new global::Avalonia.Themes.Fluent.FluentTheme());
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

/// <summary>A world with a connection to the made-up shop.</summary>
public sealed class ShopWorld : IDisposable
{
    private sealed class Events : IObjectEventSink
    {
        public List<(ObjectId Source, string Slot, WorldValue? Data)> Raised { get; } = [];
        public void Raise(ObjectId source, string slot, WorldValue? data = null)
        {
            lock (Raised) Raised.Add((source, slot, data));
        }
    }

    private readonly Events _events = new();
    private readonly ObjectRuntimeManager _runtimes;

    public ShopWorld(bool foreignKeys = true)
    {
        Shop = new ShopDatabase(foreignKeys);
        Catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("lite", new LiteExtension(Lite), typeof(LiteExtension).Assembly),
            new ExtensionSource("objectworld.sqltools", new SqlToolsExtension(), typeof(SqlToolsExtension).Assembly)]);
        World = WorldRuntime.CreateNew(Dispatcher, Catalog.CreateTypeRegistry(), Catalog.Handles);
        _runtimes = new ObjectRuntimeManager(World, Catalog, _events, new ExtensionServices(World.Diagnostics, TimeProvider.System, Secrets) { Trusted = () => Trusted });
        Secrets.Set("shop", Shop.ConnectionString);
        Connection = AddConnection("Shop", "shop");
    }

    public SqliteDialect Lite { get; } = new();
    public ShopDatabase Shop { get; }
    public ExtensionCatalog Catalog { get; }
    public ManualDispatcher Dispatcher { get; } = new();
    public WorldRuntime World { get; }
    public InMemorySecretStore Secrets { get; } = new();
    public bool Trusted { get; set; } = true;
    public ObjectId Connection { get; }
    public IReadOnlyList<(ObjectId Source, string Slot, WorldValue? Data)> Raised { get { lock (_events.Raised) return [.. _events.Raised]; } }

    public ObjectId AddConnection(string name, string secret) =>
        World.Execute(new CreateObjectCommand("lite.connection", Name: name, InitialProperties: new Dictionary<string, WorldValue> { ["connectionString"] = WorldValue.Of(secret) })).ObjectId!.Value;

    public void Dispose()
    {
        World.Close();
        _runtimes.ShutdownAsync().GetAwaiter().GetResult();
        Shop.Dispose();
    }
}

public sealed class FakeFile(WorldRuntime? world, byte[] contents) : IFileContext
{
    public byte[] Contents { get; private set; } = contents;
    public int Saves { get; private set; }
    public string? Refuse { get; set; }
    public string Name => "Shop.owdatamap";
    public string? TypeId => "sqltools.datamap";
    public long Size => Contents.Length;
    public bool IsReadOnly { get; set; }
    public WorldRuntime? World => world;
    public Stream OpenRead() => new MemoryStream(Contents, writable: false);

    public bool Save(byte[] contents, out string? error)
    {
        error = Refuse;
        if (error is not null)
            return false;
        Saves++;
        Change(contents);
        return true;
    }

    public void Change(byte[] contents)
    {
        Contents = contents;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Changed;
}

/// <summary>Finds controls as people do, by name, and uses them.</summary>
public static class Drive
{
    public static Window Show(Control control)
    {
        var window = new Window { Width = 1100, Height = 800, Content = control };
        window.Show();
        Pump();
        return window;
    }

    public static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    public static T? TryGet<T>(this Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == name);

    public static T Get<T>(this Control root, string name) where T : Control
    {
        Pump();
        return root.TryGet<T>(name) ?? throw new InvalidOperationException($"No {typeof(T).Name} '{name}'. There are: "
            + string.Join(", ", root.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).Select(c => AutomationProperties.GetName(c))));
    }

    public static void Click(this Control root, string name)
    {
        var button = root.Get<Button>(name);
        Assert.True(button.IsEffectivelyEnabled, $"'{name}' is disabled.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }

    public static void Tab(this Control root, string name)
    {
        root.Get<TabItem>(name).IsSelected = true;
        Pump();
    }

    public static void Type(this Control root, string name, string text)
    {
        var box = root.Get<TextBox>(name);
        box.Focus();
        box.Text = text;
        box.RaiseEvent(new global::Avalonia.Input.KeyEventArgs { RoutedEvent = global::Avalonia.Input.InputElement.KeyDownEvent, Key = global::Avalonia.Input.Key.Enter,
            KeyModifiers = box.AcceptsReturn ? global::Avalonia.Input.KeyModifiers.Control : default });
        Pump();
    }

    public static void Choose(this Control root, string name, string item)
    {
        var combo = root.Get<ComboBox>(name);
        combo.SelectedItem = combo.Items.FirstOrDefault(i => i?.ToString() == item) ?? throw new InvalidOperationException($"'{name}' has no {item}: {string.Join(", ", combo.Items)}");
        Pump();
    }

    /// <summary>Selects the list's items whose text contains any of these.</summary>
    public static void Pick(this Control root, string list, params string[] texts)
    {
        var box = root.Get<ListBox>(list);
        box.SelectedItems!.Clear();
        foreach (var text in texts)
        {
            var item = box.Items.FirstOrDefault(i => i!.ToString()!.Contains(text, StringComparison.Ordinal)) ?? throw new InvalidOperationException($"'{list}' has no {text}: {string.Join("; ", box.Items)}");
            if (box.SelectionMode.HasFlag(SelectionMode.Multiple))
                box.SelectedItems.Add(item);
            else
                box.SelectedItem = item;
        }
        Pump();
    }

    public static string[] Items(this Control root, string list) => [.. root.Get<ListBox>(list).Items.Select(i => i!.ToString()!)];

    /// <summary>Waits for the whole condition; the time is only for a test that would never end.</summary>
    public static async Task Until(Func<bool> condition)
    {
        for (var end = DateTime.UtcNow.AddSeconds(60); !condition();)
        {
            Assert.True(DateTime.UtcNow < end, "Timed out.");
            await Task.Delay(10);
            Pump();
        }
    }
}
