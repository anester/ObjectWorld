using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>
/// Shows a <see cref="RecordExplorerRuntime"/>: starting points, the record with labels beside its values, and a section for each way
/// to other rows (Spec 44 §4). It only reads the runtime, and draws again when that changes.
/// </summary>
public sealed class RecordExplorerView : ObjectView
{
    private const int LongText = 200;
    private static readonly IBrush LinkBrush = new SolidColorBrush(Color.FromRgb(0x1F, 0x5F, 0xBF));
    private static readonly IBrush LineBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xDA, 0xE1));

    private readonly RecordExplorerRuntime? _explorer;
    private readonly DockPanel _content = new() { LastChildFill = true };
    private readonly ComboBox _start = new ComboBox { MinWidth = 160, PlaceholderText = "Starting point" }.Named("Starting point");
    private readonly WrapPanel _boxes = new();
    private readonly Button _lookUp;
    private readonly Button _recent = new Button { Content = "Recent" }.Named("Recent lookups");
    private readonly WrapPanel _tools = new() { Margin = new Thickness(0, 4) };
    private readonly WrapPanel _trail = new();
    private readonly TextBlock _status = Ui.Text().Named("Status");
    private readonly Button _cancel;
    private readonly ScrollViewer _body = new();
    private readonly Dictionary<string, Func<string>> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);
    private MappedDatabase? _shownDatabase;
    private object? _shownBody;
    private bool _hideEmpty;
    private bool _finding;
    private bool _comparing;
    private bool _scheduled;
    private bool _syncing;
    private string? _addingTo;

    public RecordExplorerView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _lookUp = Ui.Button("Look up", LookUp);
        _cancel = Ui.Button("Cancel", () => _explorer?.Cancel());
        _start.SelectionChanged += (_, _) =>
        {
            if (!_syncing)
                ShowBoxes();
        };
        _recent.Click += (_, _) => ShowRecent();
        var lookup = new DockPanel
        {
            Children =
            {
                Ui.Row(_start).Docked(Dock.Left),
                Ui.Row(_lookUp, _recent).Docked(Dock.Right),
                _boxes,
            },
        };
        var top = new StackPanel { Margin = new Thickness(8), Children = { lookup, _tools, _trail, new DockPanel { Children = { _cancel.Docked(Dock.Right), _status } } } };
        _content.Children.Add(top.Docked(Dock.Top));
        _content.Children.Add(_body);
        SetContent(new Border { Background = Brushes.White, BorderBrush = LineBrush, BorderThickness = new Thickness(1), Child = _content });
        try
        {
            _explorer = context.World.GetRuntime<RecordExplorerRuntime>(id);
            _explorer.Changed += OnExplorerChanged;
        }
        catch (Exception ex) when (ex is InvalidOperationException or WorldException or KeyNotFoundException)
        {
            _status.Text = ex.Message; // a world without runtimes, such as a preview
        }
        Draw();
    }

    protected override Control InteractiveContent => _content;

    protected override void Update(ObjectSnapshot snapshot) => Schedule();

    private void OnExplorerChanged() => Schedule();

    /// <summary>Draws once for many changes, on the UI thread.</summary>
    private void Schedule()
    {
        lock (_values)
        {
            if (_scheduled)
                return;
            _scheduled = true;
        }
        Dispatcher.UIThread.Post(() =>
        {
            lock (_values) _scheduled = false;
            if (!IsDisposed)
                Draw();
        });
    }

    private void Draw()
    {
        if (_explorer is not { } x)
            return;
        // Nothing is asked of a database until someone presses a button, except in a world that is trusted and has all it needs.
        if (x.Database != _shownDatabase || (_start.ItemsSource is null && x.Database is not null))
        {
            _shownDatabase = x.Database;
            ShowStarts();
        }
        _start.IsVisible = _recent.IsVisible = x.Database is not null;
        _lookUp.Content = x.Database is null || x.IsOutdated ? "Read the map" : "Look up";
        _lookUp.Named((string)_lookUp.Content);
        _recent.IsEnabled = x.Recent.Count > 0;
        _status.Text = x.Status.Length > 0 || x.Database is not null ? x.Status : "Choose a connection and a data map in the inspector, then press Read the map.";
        _status.Foreground = x.IsError ? Brushes.Firebrick : Brushes.Gray;
        _cancel.IsVisible = x.IsBusy;
        DrawTools(x);
        DrawTrail(x);

        // Typing in a form isn't thrown away because a section has loaded.
        object body = (x.Record, x.Beside, x.Found, x.Places, x.Comparison, _finding, _comparing, _hideEmpty, _addingTo, x.IsFinding, x.Database,
            string.Join('|', AllSections(x).Select(s => $"{s.State} {s.Count} {s.Rows?.Rows.Count} {_open.Contains(IdOf(s))}")));
        if (Equals(body, _shownBody))
            return;
        _shownBody = body;
        var offset = _body.Offset;
        _body.Content = Body(x);
        _body.Offset = offset;
    }

    private static IEnumerable<ExplorerSection> AllSections(RecordExplorerRuntime x) => (x.Record?.Sections ?? []).Concat(x.Beside?.Sections ?? []);

    // Starting points

    private sealed record StartItem(DataMapStart Start)
    {
        public override string ToString() => Start.Name;
    }

    private void ShowStarts()
    {
        var starts = _shownDatabase?.Starts.Select(s => new StartItem(s)).ToList() ?? [];
        var wanted = (_start.SelectedItem as StartItem)?.Start.Name ?? Context.World.TryGetSnapshot(Id)?.GetProperty("startingPoint").AsString();
        _syncing = true;
        _start.ItemsSource = starts;
        _start.SelectedItem = starts.FirstOrDefault(s => string.Equals(s.Start.Name, wanted, StringComparison.OrdinalIgnoreCase)) ?? starts.FirstOrDefault();
        _syncing = false;
        ShowBoxes();
    }

    private void ShowBoxes(IReadOnlyDictionary<string, string>? values = null)
    {
        values ??= _values.ToDictionary(v => v.Key, v => v.Value());
        _boxes.Children.Clear();
        _values.Clear();
        if ((_start.SelectedItem as StartItem)?.Start is not { } start)
            return;
        foreach (var box in start.Boxes)
        {
            var text = values.GetValueOrDefault(box.Name, "");
            Control control;
            if (box.Choices is { } choices)
            {
                var combo = new ComboBox { MinWidth = 130 }.Named(box.DisplayLabel);
                _values[box.Name] = () => (combo.SelectedItem as Choice)?.Value ?? "";
                _ = FillAsync(combo, choices, text);
                control = combo;
            }
            else
            {
                // One box takes a pasted list, one value a line.
                var input = new TextBox { Text = text, MinWidth = 130, MaxHeight = 90, AcceptsReturn = start.Boxes.Count == 1, PlaceholderText = box.Optional ? "(any)" : null }.Named(box.DisplayLabel);
                input.AddHandler(KeyDownEvent, (_, e) =>
                {
                    if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                        return;
                    e.Handled = true;
                    LookUp();
                }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                _values[box.Name] = () => input.Text ?? "";
                control = input;
            }
            _boxes.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(6, 0), Children = { Ui.Text(box.DisplayLabel, gray: true), control } });
        }
    }

    private sealed record Choice(string Value, string Label)
    {
        public override string ToString() => Label.Length == 0 || Label == Value ? Value : $"{Label} ({Value})";
    }

    private async Task FillAsync(ComboBox combo, DataMapChoices choices, string selected)
    {
        try
        {
            var found = await _explorer!.ChoicesAsync(choices);
            List<Choice> items = [new("", "(any)"), .. found.Select(c => new Choice(c.Value, c.Label))];
            combo.ItemsSource = items;
            combo.SelectedItem = items.FirstOrDefault(i => i.Value == selected) ?? items[0];
        }
        catch (Exception ex)
        {
            combo.PlaceholderText = "(couldn't be read)";
            ToolTip.SetTip(combo, ex.Message);
        }
    }

    private void LookUp()
    {
        if (_explorer is not { } x)
            return;
        if (x.Database is null || x.IsOutdated)
            _ = x.PrepareAsync();
        else if ((_start.SelectedItem as StartItem)?.Start is { } start)
            _ = x.OpenAsync(start.Name, _values.ToDictionary(v => v.Key, v => v.Value()));
    }

    private void ShowRecent()
    {
        var menu = new ContextMenu();
        foreach (var recent in _explorer!.Recent)
        {
            var item = new MenuItem { Header = new TextBlock { Text = recent.ToString() } }.Named(recent.ToString());
            item.Click += (_, _) =>
            {
                _syncing = true;
                _start.SelectedItem = (_start.ItemsSource as IEnumerable<StartItem>)?.FirstOrDefault(s => s.Start.Name == recent.Start);
                _syncing = false;
                ShowBoxes(recent.Values);
                _ = _explorer.OpenAsync(recent.Start, recent.Values);
            };
            menu.Items.Add(item);
        }
        menu.Open(_recent);
    }

    // Tools and trail

    private void DrawTools(RecordExplorerRuntime x)
    {
        var state = (x.CanGoBack, x.CanGoForward, x.Record is null, x.Snapshots.Count, x.Database is null);
        if (Equals(_tools.Tag, state))
            return;
        _tools.Tag = state;
        _tools.Children.Clear();
        _tools.IsVisible = x.Database is not null;
        Add("Back", () => _ = x.BackAsync(), x.CanGoBack);
        Add("Forward", () => _ = x.ForwardAsync(), x.CanGoForward);
        Add("Refresh", () => _ = x.RefreshAsync(), true);
        Add("Remember this", () => _ = x.RememberAsync(), x.Record is not null);
        Add("Compare…", () => Toggle(ref _comparing), x.Record is not null || x.Snapshots.Count > 0);
        Add("Find a value…", () => Toggle(ref _finding), true);
        _tools.Children.Add(Ui.Check("Hide empty values", _hideEmpty, on =>
        {
            _hideEmpty = on;
            Schedule();
        }, "Hide empty values"));

        void Add(string text, Action click, bool enabled)
        {
            var button = Ui.Button(text, click);
            button.IsEnabled = enabled;
            button.Margin = new Thickness(0, 0, 4, 4);
            _tools.Children.Add(button);
        }
    }

    private void Toggle(ref bool what)
    {
        what = !what;
        if (!_finding)
            _explorer!.CloseFind();
        Schedule();
    }

    private void DrawTrail(RecordExplorerRuntime x)
    {
        var trail = x.Trail;
        var at = x.TrailPosition;
        _trail.Children.Clear();
        for (var i = 0; i < trail.Count; i++)
        {
            var place = i;
            if (i > 0)
                _trail.Children.Add(Ui.Text(" › ", gray: true));
            _trail.Children.Add(i == at ? Ui.Text(trail[i].Title, bold: true) : LinkButton(trail[i].Title, $"Go to {trail[i].Title}", () => _ = x.GoAsync(place)));
        }
    }

    private static Button LinkButton(string text, string name, Action click)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = text, Foreground = LinkBrush, TextDecorations = TextDecorations.Underline },
            Background = Brushes.Transparent, BorderThickness = default, Padding = new Thickness(0), MinHeight = 0, Cursor = new Cursor(StandardCursorType.Hand),
        }.Named(name);
        button.Click += (_, _) => click();
        return button;
    }

    // The body

    private Control Body(RecordExplorerRuntime x)
    {
        var all = new StackPanel { Margin = new Thickness(8, 0, 8, 8), Spacing = 10 };
        if (_finding)
            all.Children.Add(FindPanel(x));
        if (_comparing)
            all.Children.Add(ComparePanel(x));
        if (x.Found is { } found)
        {
            all.Children.Add(new DockPanel { Children = { Ui.Button("Close list", x.CloseFound).Docked(Dock.Right), Ui.Text($"Found: {found.Title}", bold: true) } });
            all.Children.Add(Rows(found.Rows, "Found rows"));
        }
        if (x.Record is { } record)
        {
            var shown = RecordPanel(x, record, isBeside: false);
            if (x.Beside is { } beside)
            {
                var both = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
                var other = RecordPanel(x, beside, isBeside: true);
                Grid.SetColumn(other, 2);
                both.Children.Add(shown);
                both.Children.Add(other);
                all.Children.Add(both);
            }
            else
                all.Children.Add(shown);
        }
        return all;
    }

    private Control RecordPanel(RecordExplorerRuntime x, ExplorerRecord record, bool isBeside)
    {
        var header = new WrapPanel { Children = { Ui.Text(record.Title, bold: true).Named(isBeside ? "Record beside" : "Record") } };
        if (isBeside)
        {
            header.Children.Add(Ui.Text($"  in {record.Connection}  ", gray: true));
            header.Children.Add(Ui.Button("Close beside", x.CloseBeside));
        }
        else
        {
            header.Children.Add(new Border { Width = 10 });
            header.Children.Add(Ui.Button("Show SQL", () => ShowText($"SQL: {record.Title}", x.ScriptOf(record))));
            header.Children.Add(Ui.Button("Make a query object", () => MakeQuery(record, null)));
        }
        var cells = record.Row.Cells.Where(c => !_hideEmpty || c.Value is not null).ToList();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        for (var i = 0; i < cells.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var name = Ui.Text(cells[i].Column.Name, gray: true);
            name.Margin = new Thickness(0, 2, 16, 2);
            var value = Cell(cells[i], inGrid: false);
            Grid.SetRow(name, i);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            grid.Children.Add(name);
            grid.Children.Add(value);
        }
        var panel = Ui.Stack(header, grid);
        var tabs = record.Sections.GroupBy(s => s.Definition.Tab ?? "").ToList();
        if (tabs.Count > 1)
            panel.Children.Add(new TabControl { ItemsSource = tabs.Select(t => new TabItem { Header = t.Key.Length == 0 ? "Sections" : t.Key, FontSize = 14, Content = Ui.Stack([.. t.Select(s => Section(x, record, s))]) }.Named(t.Key.Length == 0 ? "Sections" : t.Key)).ToList() });
        else
            panel.Children.AddRange(record.Sections.Select(s => Section(x, record, s)));
        if (!isBeside)
            panel.Children.Add(AddSectionPanel(x, record));
        return panel;
    }

    private string IdOf(ExplorerSection section) => $"{section.Definition.Table} {section.Definition.Name}";

    private Control Section(RecordExplorerRuntime x, ExplorerRecord record, ExplorerSection section)
    {
        var name = section.Definition.Name;
        var id = IdOf(section);
        var isOpen = _open.Contains(id) || section.State != SectionState.NotLoaded && !_open.Contains("-" + id);
        var expander = new Expander
        {
            Header = new TextBlock { Text = section.Count is null ? name : $"{name} ({section.Count})", FontWeight = FontWeight.SemiBold },
            IsExpanded = isOpen, HorizontalAlignment = HorizontalAlignment.Stretch,
        }.Named(name);
        if (isOpen)
            expander.Content = Inside();
        expander.Expanded += (_, _) =>
        {
            _open.Add(id);
            _open.Remove("-" + id);
            if (section.State == SectionState.NotLoaded)
                _ = x.LoadAsync(section);
            Schedule();
        };
        expander.Collapsed += (_, _) =>
        {
            _open.Remove(id);
            _open.Add("-" + id);
        };
        // A new record has the same sections open as the last one.
        if (_open.Contains(id) && section.State == SectionState.NotLoaded)
            Dispatcher.UIThread.Post(() => _ = section.State == SectionState.NotLoaded ? x.LoadAsync(section) : Task.CompletedTask);
        return expander;

        Control Inside()
        {
            var tools = Ui.Row(Ui.Button($"Refresh {name}", () => _ = x.LoadAsync(section)), Ui.Button($"SQL of {name}", () => ShowText($"SQL: {name}", x.ScriptOf(section))),
                Ui.Button($"Query object of {name}", () => MakeQuery(record, section)));
            foreach (var (button, text) in tools.Children.OfType<Button>().Zip(["Refresh", "Show SQL", "Make a query object"]))
                button.Content = text;
            if (section.State == SectionState.Loading)
            {
                var cancel = Ui.Button($"Cancel {name}", () => RecordExplorerRuntime.Cancel(section));
                cancel.Content = "Cancel";
                tools.Children.Add(cancel);
                tools.Children.Add(Ui.Text("Loading…", gray: true));
            }
            var panel = Ui.Stack(tools);
            if (section.Error is not null)
                panel.Children.Add(new TextBlock { Text = section.Error, Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap }.Named($"Problem of {name}"));
            if (section.Rows is { } rows && section.State == SectionState.Loaded)
                panel.Children.Add(rows.Rows.Count == 0 ? Ui.Text("None.", gray: true) : Rows(rows, $"Rows of {name}"));
            return panel;
        }
    }

    /// <summary>Rows as a grid. Only those in view are made.</summary>
    private Control Rows(RecordRows rows, string name)
    {
        var first = rows.Rows[0];
        var titles = first.Way.Select(w => $"{w.Title}.{w.Cell.Column.Name}").Concat(first.Cells.Select(c => c.Column.Name)).ToList();
        var times = rows.Rows.Any(r => r.Times > 1);
        var canOpen = rows.Rows.Any(r => r.Key is not null);
        const double width = 150;
        var header = new StackPanel { Orientation = Orientation.Horizontal, Background = new SolidColorBrush(Color.FromRgb(0xEC, 0xEF, 0xF3)) };
        if (canOpen)
            header.Children.Add(new Border { Width = 110 });
        if (times)
            header.Children.Add(Title("Times", 60));
        foreach (var title in titles)
            header.Children.Add(Title(title, width));
        var list = new ListBox
        {
            ItemsSource = rows.Rows, MaxHeight = 320, Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<RecordRow>((row, _) => row is null ? null : Line(row)),
        }.Named(name);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        return new Border
        {
            BorderBrush = LineBrush, BorderThickness = new Thickness(1),
            Child = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = new DockPanel { Children = { header.Docked(Dock.Top), list } } },
        };

        static Control Title(string text, double width) => new TextBlock { Text = text, Width = width, Margin = new Thickness(4, 3), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };

        Control Line(RecordRow row)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            if (canOpen)
                line.Children.Add(new Border
                {
                    Width = 110,
                    Child = row.Key is not { } key ? null : Ui.Row(LinkButton("Open", $"Open {row.DisplayLabel}", () => _ = _explorer!.OpenRecordAsync(key)), LinkButton("Beside", $"Open {row.DisplayLabel} beside", () => _ = _explorer!.OpenBesideAsync(key))),
                });
            if (times)
                line.Children.Add(new TextBlock { Text = row.Times == 1 ? "" : $"× {row.Times}", Width = 60, Margin = new Thickness(4, 0) });
            foreach (var cell in row.Way.Select(w => w.Cell).Concat(row.Cells))
                line.Children.Add(new Border { Width = width, Margin = new Thickness(4, 0), Child = Cell(cell, inGrid: true), ClipToBounds = true });
            return line;
        }
    }

    /// <summary>A value with the labels of what it points at, which can be followed.</summary>
    private Control Cell(RecordCell cell, bool inGrid)
    {
        var text = cell.Value?.Value is byte[] bytes && !cell.Links.Any() ? $"({bytes.Length:N0} bytes)" : cell.Text;
        var isLong = text.Length > LongText || text.AsSpan().IndexOfAny('\r', '\n') >= 0;
        var shown = new TextBlock
        {
            Text = isLong ? text[..Math.Min(text.Length, LongText)].ReplaceLineEndings(" ") + "…" : text,
            TextWrapping = inGrid ? TextWrapping.NoWrap : TextWrapping.Wrap, TextTrimming = inGrid ? TextTrimming.CharacterEllipsis : TextTrimming.None, VerticalAlignment = VerticalAlignment.Center,
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Background = Brushes.Transparent, Children = { shown } };
        foreach (var link in cell.Links)
        {
            if (link.IsMissing)
                row.Children.Add(Ui.Text("(not there)", gray: true));
            else if (link.Key is { } key)
                row.Children.Add(LinkButton($"({link.Label ?? link.Step.Name})", $"Follow {cell.Column.Name}", () => _ = _explorer!.OpenRecordAsync(key)));
            else if (link.Label is not null)
                row.Children.Add(Ui.Text($"({link.Label})"));
        }
        if (cell.Value is null)
            return row;
        if (isLong || LooksStructured(text))
            row.Children.Add(LinkButton("Open text", $"Text of {cell.Column.Name}", () => ShowText(cell.Column.Name, Formatted(text))));
        var copy = new MenuItem { Header = "Copy value" };
        copy.Click += (_, _) => Copy(cell.Text);
        var menu = new ContextMenu { Items = { copy } };
        foreach (var link in cell.Links.Where(l => l.Key is not null))
        {
            var beside = new MenuItem { Header = new TextBlock { Text = $"Open {link.Step.Name} beside" } };
            beside.Click += (_, _) => _ = _explorer!.OpenBesideAsync(link.Key!);
            menu.Items.Add(beside);
        }
        row.ContextMenu = menu;
        return row;
    }

    private static bool LooksStructured(string text) => text.Length > 1 && ((text[0] == '{' && text[^1] == '}') || (text[0] == '[' && text[^1] == ']') || (text[0] == '<' && text[^1] == '>'));

    /// <summary>JSON and XML with line breaks; anything else as it is.</summary>
    public static string Formatted(string text)
    {
        var trimmed = text.Trim();
        if (!LooksStructured(trimmed) || trimmed.Length > 5_000_000)
            return text;
        try
        {
            if (trimmed[0] == '<')
            {
                using var reader = System.Xml.XmlReader.Create(new StringReader(trimmed), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
                return XDocument.Load(reader).ToString();
            }
            using var json = JsonDocument.Parse(trimmed);
            return JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }
        catch (Exception ex) when (ex is JsonException or System.Xml.XmlException)
        {
            return text;
        }
    }

    private void Copy(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            _ = clipboard.SetTextAsync(text);
    }

    /// <summary>A text over the explorer, to read and copy.</summary>
    private void ShowText(string title, string text)
    {
        var flyout = new Flyout { Placement = PlacementMode.Center };
        flyout.Content = new StackPanel
        {
            Spacing = 6, MaxWidth = 700,
            Children =
            {
                Ui.Text(title, bold: true),
                new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, MaxHeight = 400, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace") }.Named("Text"),
                Ui.Row(Ui.Button("Copy", () => Copy(text)), Ui.Button("Close", flyout.Hide)),
            },
        };
        flyout.ShowAt(_content);
    }

    private void MakeQuery(ExplorerRecord record, ExplorerSection? section)
    {
        if (_explorer?.QueryOf(record, section) is not { } query)
            return;
        var created = Context.Run(new CreateObjectCommand(query.TypeKey, Name: query.Name, InitialProperties: new Dictionary<string, WorldValue>
        {
            ["sql"] = WorldValue.Of(query.Sql),
            ["parameters"] = WorldValue.Map(query.Parameters.Select(p => KeyValuePair.Create(p, WorldValue.Null))),
        }));
        if (created.ObjectId is not { } made)
            return;
        Context.Run(new SetReferenceCommand(made, "connection", query.Connection));
        // The key isn't written into the world: rows and keys never are, unless someone types them.
        Context.ShowInfo($"Made '{query.Name}'. Give its parameters a value: {string.Join(", ", query.Parameters)}.");
    }

    // Adding a section

    private Control AddSectionPanel(RecordExplorerRuntime x, ExplorerRecord record)
    {
        var table = record.Key.Table.ToString();
        if (_addingTo != table)
            return new Border { HorizontalAlignment = HorizontalAlignment.Left, Child = Ui.Button("Add section…", () => Add(table)) };

        var root = record.Row.Table!;
        var search = new TextBox { PlaceholderText = "Search the tables that can be reached" }.Named("Search reachable tables");
        var tables = new ListBox { Height = 170 }.Named("Reachable tables");
        var ways = new ListBox { Height = 110 }.Named("Ways");
        var columns = new WrapPanel();
        var name = new TextBox { MinWidth = 200 }.Named("Section name");
        var problem = Ui.Text().Named("Problem of the new section");
        var reachable = x.Queries!.Reachable(root);
        var chosen = new List<DataMapSectionColumn>();
        search.TextChanged += (_, _) => Fill();
        tables.SelectionChanged += (_, _) =>
        {
            ways.ItemsSource = (tables.SelectedItem as ReachableItem)?.Paths.Select(p => new WayItem(p, x.Queries.Describe(root, p))).ToList();
            ways.SelectedIndex = 0;
        };
        ways.SelectionChanged += (_, _) =>
        {
            columns.Children.Clear();
            chosen.Clear();
            if (ways.SelectedItem is not WayItem way)
                return;
            name.Text = x.Queries.NameOf(way.Path);
            for (var i = 0; i < way.Path.Count - 1; i++)
            {
                var step = i + 1;
                foreach (var column in way.Path[i].Target.Columns)
                    columns.Children.Add(Ui.Check($"Also show {way.Path[i].Target.Title}.{column.Name}", false, on =>
                    {
                        var item = new DataMapSectionColumn(step, column.Name);
                        if (on) chosen.Add(item);
                        else chosen.Remove(item);
                    }, $"{way.Path[i].Target.Title}.{column.Name}  "));
            }
        };
        Fill();
        return new Border
        {
            BorderBrush = LineBrush, BorderThickness = new Thickness(1), Padding = new Thickness(8),
            Child = Ui.Stack(Ui.Text($"Add a section to every {root.Title}", bold: true), search, tables, Ui.Text("The way there", gray: true), ways, Ui.Text("Columns on the way", gray: true), columns,
                Ui.Field("Name", name), problem, Ui.Row(Ui.Button("Add section", Save), Ui.Button("Cancel adding", () => Add(null)))),
        };

        void Fill() => tables.ItemsSource = reachable.Where(r => r.Table.Title.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase) || r.Table.Info.DisplayName.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase))
            .Select(r => new ReachableItem(r.Table, r.Paths)).ToList();

        void Save()
        {
            if (ways.SelectedItem is not WayItem way)
            {
                problem.Text = "Choose a table and a way.";
                return;
            }
            var section = new DataMapSection(string.IsNullOrWhiteSpace(name.Text) ? x.Queries.NameOf(way.Path) : name.Text.Trim(), root.Map.Table) { Path = [.. way.Path.Select(RecordQueries.Saved)], Columns = [.. chosen] };
            if (SaveMap(m => DataMapEditing.AddSection(m, x.Database!, section)) is { } error)
            {
                problem.Text = error;
                return;
            }
            _open.Add($"{section.Table} {section.Name}");
            Add(null);
            _ = x.RefreshAsync();
        }
    }

    private void Add(string? table)
    {
        _addingTo = table;
        Schedule();
    }

    private sealed record ReachableItem(MappedTable Table, IReadOnlyList<IReadOnlyList<MappedStep>> Paths)
    {
        public override string ToString() => $"{Table.Title}  ·  {Paths[0].Count} step{(Paths[0].Count == 1 ? "" : "s")}{(Paths.Count == 1 ? "" : $", {Paths.Count} ways")}";
    }

    private sealed record WayItem(IReadOnlyList<MappedStep> Path, string Text)
    {
        public override string ToString() => Text;
    }

    /// <summary>Saves a change of the map as one undo step. Null, or why it was refused.</summary>
    private string? SaveMap(Func<DataMap, DataMap> change)
    {
        if (_explorer?.Database is not { } database || Context.World.TryGetSnapshot(Id) is not { } snapshot)
            return "There is no map.";
        if (!FileReference.TryParse(snapshot.GetProperty("map").AsString(), out var reference))
            return "There is no map.";
        if (reference.OfWorld)
            return "The map is one of the world's files. Add the section to it there.";
        if (_explorer.IsOutdated)
            return "The map was changed meanwhile. Press Read the map, and try again.";
        var changed = change(database.Map);
        if (changed.Check() is { } problem)
            return $"Not saved: {problem}.";
        var result = Context.RunUserEdit(new WriteFileCommand(reference.Id, Context.World.Contents.Add(changed.Write()), DateTimeOffset.UtcNow));
        return result.Succeeded ? null : result.Error;
    }

    // Finding a value

    private Control FindPanel(RecordExplorerRuntime x)
    {
        var value = new TextBox { MinWidth = 220, PlaceholderText = "An ID or another value" }.Named("Value to find");
        value.Text = _findText;
        value.TextChanged += (_, _) => _findText = value.Text ?? "";
        var unindexed = Ui.Check("Also columns without an index", _findUnindexed, on => _findUnindexed = on, "Also columns without an index (slow)");
        var find = Ui.Button("Find", () => _ = x.FindAsync(_findText, null, _findUnindexed));
        var panel = Ui.Stack(Ui.Text("Where does a value appear?", bold: true), Ui.Row(value, find, unindexed));
        if (x.IsFinding)
            panel.Children.Add(Ui.Button("Stop finding", x.CancelFind));
        if (x.Places is { } places)
        {
            var shown = places.Where(p => p.Count != 0).ToList();
            if (!x.IsFinding)
                panel.Children.Add(Ui.Text(places.Count == 0 ? "It fits no key or link column of the map." : $"{places.Count(p => p.Count > 0)} of {places.Count(p => p.Count is not null)} searched columns have it.", gray: true).Named("Result of finding"));
            foreach (var place in shown)
                panel.Children.Add(Ui.Row(Ui.Text(place.Place.ToString()), Ui.Text(place.Count is { } n ? $"{n:N0} row{(n == 1 ? "" : "s")}" : place.Problem ?? "", gray: true),
                    place.Count > 0 ? LinkButton("Open", $"Open rows of {place.Place}", () => _ = x.OpenAsync(place.Place)) : new Border()));
        }
        return Boxed(panel);
    }

    private string _findText = "";
    private bool _findUnindexed;
    private string _leaveOut = "";

    // Comparing

    private sealed record SnapshotItem(RecordSnapshot Snapshot)
    {
        public override string ToString() => Snapshot.ToString();
    }

    private Control ComparePanel(RecordExplorerRuntime x)
    {
        var snapshots = new ComboBox { ItemsSource = x.Snapshots.Select(s => new SnapshotItem(s)).ToList(), SelectedIndex = 0, MinWidth = 260, PlaceholderText = "Nothing remembered yet" }.Named("Remembered");
        var others = SchemaBrowserModel.FindConnections(Context.World).Where(c => c.Name != x.ConnectionName).ToList();
        var connections = new ComboBox { ItemsSource = others, MinWidth = 160 }.Named("Other connection");
        var leaveOut = new TextBox { Text = _leaveOut, MinWidth = 220, PlaceholderText = "e.g. ModifiedAt, Version" }.Named("Leave out columns");
        leaveOut.TextChanged += (_, _) => _leaveOut = leaveOut.Text ?? "";
        string[] Ignored() => _leaveOut.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var panel = Ui.Stack(Ui.Text("Compare", bold: true),
            Ui.Row(Ui.Text("Remembered:"), snapshots, Ui.Button("Compare with now", () =>
            {
                if (snapshots.SelectedItem is SnapshotItem item)
                    _ = x.CompareAsync(item.Snapshot, Ignored());
            })),
            Ui.Row(Ui.Text("The same record in:"), connections, Ui.Button("Compare databases", () =>
            {
                if (connections.SelectedItem is ConnectionChoice other)
                    _ = x.CompareWithAsync(other.Id, Ignored());
            })),
            Ui.Row(Ui.Text("Leave out:"), leaveOut));
        if (x.Comparison is { } comparison)
        {
            panel.Children.Add(Ui.Text($"{comparison.Before}  →  {comparison.After}", gray: true));
            foreach (var note in comparison.Notes)
                panel.Children.Add(Ui.Text(note, gray: true));
            panel.Children.Add(Ui.Text(comparison.Differences.Count == 0 ? "Nothing is different." : $"{comparison.Differences.Count:N0} differences").Named("Differences"));
            panel.Children.Add(new ListBox { ItemsSource = comparison.Differences, MaxHeight = 300, ItemTemplate = new FuncDataTemplate<RecordDifference>((d, _) => d is null ? null : Difference(d)) }.Named("List of differences"));
            panel.Children.Add(Ui.Row(Ui.Button("Copy as text", () => Copy(comparison.ToText())), Ui.Button("Copy as CSV", () => Copy(comparison.ToCsv())), Ui.Button("Close comparison", x.CloseComparison)));
        }
        return Boxed(panel);
    }

    private static Control Difference(RecordDifference d)
    {
        var (sign, brush) = d.Change switch { RowChange.Added => ("+", Brushes.SeaGreen), RowChange.Removed => ("−", Brushes.Firebrick), _ => ("•", Brushes.DarkGoldenrod) };
        var text = d.Column is null ? d.Before ?? d.After : $"{d.Column}: {d.Before ?? "(empty)"} → {d.After ?? "(empty)"}";
        return new TextBlock { Text = $"{sign} {d.Section} {d.Row}  {text}", Foreground = brush, TextWrapping = TextWrapping.Wrap };
    }

    private static Border Boxed(Control child) => new() { BorderBrush = LineBrush, BorderThickness = new Thickness(1), Padding = new Thickness(8), Child = child };

    public override void Dispose()
    {
        if (_explorer is not null)
            _explorer.Changed -= OnExplorerChanged;
        base.Dispose();
    }
}
