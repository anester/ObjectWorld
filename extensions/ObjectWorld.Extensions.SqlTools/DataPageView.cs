using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>The New data page window: what the page shows on the left, its parts and SQL on the right.</summary>
public sealed class DataPageView : UserControl
{
    private readonly IToolContext _context;
    private readonly StackPanel _form = new() { Spacing = 8, Margin = new Thickness(0, 0, 14, 0) };
    private readonly TextBox _preview = new TextBox { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace") }.Named("Preview");
    private readonly TextBlock _status = Ui.Text().Named("Status of the page");
    private readonly Button _create;
    private string _search = "";
    private bool _busy;

    public DataPageView(IToolContext context, ObjectId? connection = null, SqlTableInfo? table = null)
    {
        _context = context;
        Page = new DataPage(context);
        _create = Ui.Button("Create", Create);
        Content = new DockPanel
        {
            Margin = new Thickness(12),
            Children =
            {
                new StackPanel { Spacing = 8, Children = { _status, Ui.Row(_create, Ui.Button("Close", () => Closed?.Invoke())) } }.Docked(Dock.Bottom),
                new ScrollViewer { Content = _form, Width = 400 }.Docked(Dock.Left),
                _preview,
            },
        };
        Draw();
        var connections = SchemaBrowserModel.FindConnections(context.World);
        if (connections.Count == 0)
            Say("This world has no SQL connections. Add a SQL Server or PostgreSQL connection first.", isError: true);
        else if (connection is { } id)
            Ready = ConnectAsync(id, table);
    }

    public DataPage Page { get; }

    /// <summary>The catalog being read, for whoever waits for it.</summary>
    public Task Ready { get; private set; } = Task.CompletedTask;

    /// <summary>Asks to be closed: the page was made, or nobody wants it.</summary>
    public event Action? Closed;

    /// <summary>Shows it in a window of its own, which closes with the world.</summary>
    public static void Open(IToolContext context, ObjectId? connection, SqlTableInfo? table = null)
    {
        var view = new DataPageView(context, connection, table);
        var window = new Window { Title = "New data page", Width = 1000, Height = 720, Content = view, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        view.Closed += window.Close;
        var closing = context.WorldClosing.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(window.Close));
        window.Closed += (_, _) => closing.Dispose();
        if ((Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow is { IsVisible: true } owner)
            window.Show(owner);
        else
            window.Show();
    }

    private async Task ConnectAsync(ObjectId id, SqlTableInfo? table = null)
    {
        _busy = true;
        Say("Reading the tables…");
        Draw();
        try
        {
            await Page.ConnectAsync(id, _context.WorldClosing);
            if (table is not null && Page.Tables.FirstOrDefault(t => t.Schema == table.Schema && t.Name == table.Name) is { } known)
            {
                Page.IsOneTable = true;
                Page.MakeMap(known);
            }
            Say("");
        }
        catch (Exception ex) { Say(ex is OperationCanceledException ? "Cancelled." : ex.Message, isError: true); }
        _busy = false;
        Draw();
    }

    private void Say(string text, bool isError = false)
    {
        _status.Text = text;
        _status.Foreground = isError ? Brushes.Firebrick : Brushes.Gray;
    }

    private void Create()
    {
        try
        {
            Page.Create();
            Closed?.Invoke();
        }
        catch (Exception ex) when (ex is ExplorerException or WorldException or InvalidOperationException) { Say(ex.Message, isError: true); }
    }

    private void Try(Action change)
    {
        try
        {
            change();
            Say("");
        }
        catch (Exception ex) when (ex is ExplorerException or IOException or InvalidOperationException) { Say(ex.Message, isError: true); }
        Draw();
    }

    private sealed record Item<T>(T Value, string Text)
    {
        public override string ToString() => Text;
    }

    private void Draw()
    {
        _form.Children.Clear();
        var world = _context.World;
        var connections = SchemaBrowserModel.FindConnections(world);
        Add("Connection", Ui.Combo("Connection", connections, connections.FirstOrDefault(c => c.Id == Page.ConnectionId), c =>
        {
            if (c.Id != Page.ConnectionId)
                Ready = ConnectAsync(c.Id);
        }));
        if (Page.ConnectionId is not null && !_busy)
            DrawChoices();
        _create.IsEnabled = !_busy && Page.Problem() is null;
        ShowPreview();
    }

    private void ShowPreview()
    {
        try { _preview.Text = Page.Preview(); }
        catch (InvalidOperationException ex) { _preview.Text = ex.Message; }
        _create.IsEnabled = !_busy && Page.Problem() is null;
    }

    private void DrawChoices()
    {
        var kinds = new[] { new Item<bool>(false, "Investigation: start from an ID"), new Item<bool>(true, "One table: filters and rows") };
        Add("What", Ui.Combo("Kind of page", kinds, kinds.First(k => k.Value == Page.IsOneTable), k => Try(() => Page.IsOneTable = k.Value)));

        var maps = Page.Maps().Select(f => new Item<FileId?>(f.Id, f.Name)).Append(new Item<FileId?>(null, "Make a new map now")).ToList();
        var isNew = Page.MapFile is null;
        Add("Data map", Ui.Combo("Data map", maps, isNew && Page.Database is null && maps.Count > 1 ? null : maps.First(m => m.Value == Page.MapFile?.Id), m => Try(() =>
        {
            if (m.Value is { } file)
                Page.UseMap(file);
        })));
        if (isNew)
        {
            var search = new TextBox { Text = _search, PlaceholderText = "Search tables" }.Named("Search tables");
            var tables = new ListBox { Height = 150 }.Named("Tables");
            void Fill() => tables.ItemsSource = Page.Tables.Where(t => t.DisplayName.Contains(_search, StringComparison.OrdinalIgnoreCase)).Take(500).Select(t => new Item<SqlTableInfo>(t, t.DisplayName)).ToList();
            Fill();
            search.TextChanged += (_, _) =>
            {
                _search = search.Text ?? "";
                Fill();
            };
            tables.SelectionChanged += (_, _) =>
            {
                if (tables.SelectedItem is Item<SqlTableInfo> item)
                    Try(() => Page.MakeMap(item.Value));
            };
            Add(Page.Table is null ? "The table to begin with" : $"The table to begin with: {Page.Table.Title}", Ui.Stack(search, tables));
        }
        if (Page.Database is not { } database)
            return;

        if (Page.IsOneTable)
        {
            if (!isNew)
            {
                var tables = database.Tables.OrderBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
                Add("Table", Ui.Combo("Table", tables, Page.Table, t => Try(() => Page.ChooseTable(t))));
            }
            foreach (var (label, chosen) in new[] { ("Columns", Page.Columns), ("Filter boxes", Page.Filters) })
                Add(label, Checks(Page.Table?.Info.Columns.Select(c => c.Name) ?? [], chosen, label == "Columns" ? "Column" : "Filter on"));
        }
        else
        {
            var starts = database.Starts.Select(s => new Item<DataMapStart>(s, s.Name)).ToList();
            Add("Starting point", Ui.Combo("Starting point", starts, starts.FirstOrDefault(s => s.Value == Page.Start), s => Try(() => Page.ChooseStart(s.Value))));
            _form.Children.Add(Ui.Check("One Record explorer only", Page.IsCompact, on => Try(() => Page.IsCompact = on), "One Record explorer only"));
            if (!Page.IsCompact)
                Add("A grid for each of these sections", Checks(Page.AllSections.Select(s => s.Name), Page.Sections, "Section"));
        }

        var title = new TextBox { Text = Page.Title }.Named("Title");
        title.TextChanged += (_, _) =>
        {
            Page.Title = title.Text ?? "";
            ShowPreview();
        };
        Add("Title", title);
        var targets = new[] { new Item<DataPageTarget>(DataPageTarget.Desktop, "On the desktop"), new Item<DataPageTarget>(DataPageTarget.Window, "In a new window"), new Item<DataPageTarget>(DataPageTarget.App, "In a new app") };
        Add("Where", Ui.Combo("Where", targets, targets.First(t => t.Value == Page.Target), t => Try(() => Page.Target = t.Value)));
    }

    private Control Checks(IEnumerable<string> names, HashSet<string> chosen, string what)
    {
        var panel = new WrapPanel();
        foreach (var name in names)
        {
            var check = Ui.Check($"{what} {name}", chosen.Contains(name), on =>
            {
                if (on)
                    chosen.Add(name);
                else
                    chosen.Remove(name);
                ShowPreview();
            }, new TextBlock { Text = name });
            check.Margin = new Thickness(0, 0, 12, 0);
            panel.Children.Add(check);
        }
        return new ScrollViewer { MaxHeight = 170, Content = panel };
    }

    private void Add(string label, Control control) => _form.Children.Add(new StackPanel { Spacing = 3, Children = { Ui.Text(label, gray: true), control } });
}
