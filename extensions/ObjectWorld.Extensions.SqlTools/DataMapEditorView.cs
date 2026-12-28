using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>Small controls the views of this extension share.</summary>
internal static class Ui
{
    public static T Named<T>(this T control, string name) where T : Control
    {
        AutomationProperties.SetName(control, name);
        return control;
    }

    public static T Docked<T>(this T control, Dock dock) where T : Control
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    public static Button Button(string text, Action click)
    {
        var button = new Button { Content = text }.Named(text);
        button.Click += (_, _) => click();
        return button;
    }

    public static TextBlock Text(string text = "", bool gray = false, bool bold = false) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = gray ? Brushes.Gray : null, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>A box that gives its text when it is left, or with Enter.</summary>
    public static TextBox Box(string name, string? text, Action<string> commit, bool lines = false)
    {
        var last = text ?? "";
        var box = new TextBox { Text = last, AcceptsReturn = lines, TextWrapping = lines ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = lines ? 90 : 0 }.Named(name);
        if (lines)
            box.FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace");
        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (!lines || e.KeyModifiers.HasFlag(KeyModifiers.Control)))
            {
                Commit();
                e.Handled = true;
            }
        };
        return box;

        void Commit()
        {
            if ((box.Text ?? "") == last)
                return;
            last = box.Text ?? "";
            commit(last);
        }
    }

    public static ComboBox Combo<T>(string name, IReadOnlyList<T> items, T? selected, Action<T> choose) where T : class
    {
        var combo = new ComboBox { ItemsSource = items, SelectedItem = selected, HorizontalAlignment = HorizontalAlignment.Stretch }.Named(name);
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is T item)
                choose(item);
        };
        return combo;
    }

    public static CheckBox Check(string name, bool isOn, Action<bool> change, object? content = null)
    {
        var check = new CheckBox { IsChecked = isOn, Content = content, MinWidth = 0 }.Named(name);
        check.IsCheckedChanged += (_, _) => change(check.IsChecked == true);
        return check;
    }

    public static StackPanel Row(params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        row.Children.AddRange(children);
        return row;
    }

    public static StackPanel Stack(params Control[] children)
    {
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.AddRange(children);
        return stack;
    }

    public static Control Field(string label, Control control) => new StackPanel { Children = { Text(label, gray: true), control } };
}

/// <summary>A data map in its window or a File browser: tables, links, starting points and sections, each a list with search (Spec 44.6).</summary>
public sealed class DataMapEditorView : DockPanel, IDisposable
{
    private readonly ComboBox _connections = new ComboBox { PlaceholderText = "Connection", MinWidth = 180 }.Named("Connection");
    private readonly Button _read;
    private readonly TextBlock _status = Ui.Text().Named("Status");
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick, Margin = new Thickness(12) };
    private readonly TabControl _tabs;
    private readonly MapTab[] _pages;
    private bool _syncing;

    public DataMapEditorView(IFileContext file)
    {
        Model = new DataMapEditorModel(file);
        _read = Ui.Button("Read tables", () => _ = Model.ReadTablesAsync());
        _connections.SelectionChanged += (_, _) =>
        {
            if (!_syncing)
                Model.ConnectionId = (_connections.SelectedItem as ConnectionChoice)?.Id;
        };
        _pages = [new TablesTab(Model), new LinksTab(Model), new StartsTab(Model), new SectionsTab(Model)];
        _tabs = new TabControl { ItemsSource = _pages.Select(p => new TabItem { Header = p.Title, Content = p, FontSize = 15 }.Named(p.Title)).ToList() };
        var top = new DockPanel { Margin = new Thickness(4), Children = { Ui.Row(_connections, _read).Docked(Dock.Left), _status } };
        _status.Margin = new Thickness(10, 0, 0, 0);
        Children.Add(top.Docked(Dock.Top));
        Children.Add(_problem.Docked(Dock.Top));
        Children.Add(_tabs);
        Model.PropertyChanged += (_, e) => Sync(e.PropertyName);
        Sync(nameof(Model.Map));
    }

    public DataMapEditorModel Model { get; }

    private void Sync(string? changed)
    {
        _syncing = true;
        if (!ReferenceEquals(_connections.ItemsSource, Model.Connections))
            _connections.ItemsSource = Model.Connections;
        _connections.SelectedItem = Model.Connections.FirstOrDefault(c => c.Id == Model.ConnectionId);
        _syncing = false;
        _read.IsEnabled = Model.ConnectionId is not null && !Model.IsBusy;
        _status.Text = Model.Status;
        _status.Foreground = Model.IsError ? Brushes.Firebrick : Brushes.Gray;
        if (changed != nameof(Model.Map))
            return;
        _problem.Text = Model.Problem is null ? "" : $"{Model.Problem} The file is unchanged.";
        _problem.IsVisible = Model.Problem is not null;
        _tabs.IsVisible = Model.Map is not null;
        foreach (var page in _pages)
            page.Refresh();
    }

    public void Dispose() => Model.Dispose();
}

/// <summary>One kind of thing of the map: a list with search on the left, the chosen one on the right.</summary>
internal abstract class MapTab : DockPanel
{
    protected MapTab(DataMapEditorModel model, string title)
    {
        (Model, Title) = (model, title);
        Margin = new Thickness(0, 6, 0, 0);
    }

    public string Title { get; }
    protected DataMapEditorModel Model { get; }
    public abstract void Refresh();
}

internal abstract class MapTab<T> : MapTab where T : class
{
    private readonly TextBox _search = new TextBox { PlaceholderText = "Search" };
    private readonly ListBox _list = new();
    private readonly ScrollViewer _detail = new() { Padding = new Thickness(12, 0, 12, 12) };
    private readonly Button _remove;
    private T? _current;
    private Control? _panel;
    private int _index = -1;
    private bool _syncing;

    protected MapTab(DataMapEditorModel model, string title) : base(model, title)
    {
        _search.Named($"Search {title.ToLowerInvariant()}");
        _list.Named(title);
        _search.TextChanged += (_, _) => Refresh();
        _remove = Ui.Button("Remove", () =>
        {
            if (_current is { } item)
                Remove(item);
        });
        _list.SelectionChanged += (_, _) =>
        {
            if (!_syncing)
                Show((_list.SelectedItem as MapItem<T>)?.Item);
        };
        Buttons = new WrapPanel { Margin = new Thickness(0, 6), Children = { _remove } };
        var left = new DockPanel { Width = 330, Children = { _search.Docked(Dock.Top), Buttons.Docked(Dock.Bottom), _list } };
        Children.Add(left.Docked(Dock.Left));
        Children.Add(_detail);
    }

    protected WrapPanel Buttons { get; }

    /// <summary>The item on the right, with its latest changes.</summary>
    protected T? Current => _current;

    protected abstract IReadOnlyList<MapItem<T>> Items(string search);
    protected abstract Control Detail(T item);
    protected abstract void Remove(T item);
    protected abstract bool Replace(T old, T changed);

    /// <summary>The list again. The right side stays, unless its item was changed elsewhere: it may be in the middle of typing.</summary>
    public override void Refresh()
    {
        var items = Items(_search.Text ?? "");
        _syncing = true;
        _list.ItemsSource = items;
        var at = _current is null ? -1 : items.ToList().FindIndex(i => ReferenceEquals(i.Item, _current));
        _list.SelectedIndex = at;
        _syncing = false;
        if (at >= 0)
            _index = at;
        else if (_current is not null && _panel is null)
        {
            // Undone or changed elsewhere: what is now in its place.
            if (_index >= 0 && _index < items.Count)
                _list.SelectedIndex = _index;
            else
                Show(null);
        }
        _remove.IsEnabled = _current is not null && !Model.IsReadOnly;
        foreach (var button in Buttons.Children.OfType<Button>().Where(b => b != _remove))
            button.IsEnabled = !Model.IsReadOnly;
    }

    protected void Show(T? item)
    {
        _panel = null;
        _current = item;
        _index = (_list.ItemsSource as IReadOnlyList<MapItem<T>>)?.ToList().FindIndex(i => ReferenceEquals(i.Item, item)) ?? -1;
        _remove.IsEnabled = item is not null && !Model.IsReadOnly;
        _detail.Content = item is null ? null : Detail(item);
        if (_detail.Content is Control control)
            control.IsEnabled = !Model.IsReadOnly;
    }

    /// <summary>Chooses an item that was just made.</summary>
    protected void Select(T item)
    {
        _current = item;
        Refresh();
        Show(item);
    }

    /// <summary>Shows something else on the right, such as a form for a new item.</summary>
    protected void ShowPanel(Control panel)
    {
        _syncing = true;
        _list.SelectedIndex = -1;
        _syncing = false;
        _current = null;
        _remove.IsEnabled = false;
        _detail.Content = _panel = panel;
    }

    /// <summary>Changes the shown item, and keeps the right side as it is.</summary>
    protected void Change(Func<T, T> change)
    {
        if (_current is not { } old)
            return;
        var changed = change(old);
        _current = changed;
        if (!Replace(old, changed))
            _current = old;
        Refresh();
    }

    /// <summary>Shows the item again, for a change that adds or removes controls.</summary>
    protected void ShowAgain() => Show(_current);

    protected static string? Empty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

internal sealed class TablesTab : MapTab<DataMapTable>
{
    public TablesTab(DataMapEditorModel model) : base(model, "Tables") =>
        Buttons.Children.Insert(0, Ui.Button("Add tables…", ShowAdd));

    protected override IReadOnlyList<MapItem<DataMapTable>> Items(string search) => Model.Tables(search);
    protected override void Remove(DataMapTable item) => Model.Remove(item);
    protected override bool Replace(DataMapTable old, DataMapTable changed) => Model.Change(old, changed);

    protected override Control Detail(DataMapTable table)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,60,60,60,60") };
        Row(0, Ui.Text("Column", gray: true), Ui.Text("Label", gray: true), Ui.Text("Key", gray: true), Ui.Text("First", gray: true), Ui.Text("Hide", gray: true));
        var columns = Model.ColumnsOf(table.Table);
        var info = Model.Database?.Find(table.Table)?.Info;
        for (var i = 0; i < columns.Count; i++)
        {
            var name = columns[i];
            var type = info?.Columns.FirstOrDefault(c => c.Name == name)?.DisplayType;
            Row(i + 1, Ui.Text(type is null ? name : $"{name}  {type}"),
                Mark("Label", table.Label, (t, list) => t with { Label = list }),
                Mark("Key", table.Key, (t, list) => t with { Key = list }),
                Mark("First", table.First, (t, list) => t with { First = list }),
                Mark("Hide", table.Hidden, (t, list) => t with { Hidden = list }));

            CheckBox Mark(string what, IReadOnlyList<string> marked, Func<DataMapTable, IReadOnlyList<string>, DataMapTable> set) =>
                Ui.Check($"{what}: {name}", marked.Contains(name), on => Change(t =>
                {
                    var now = what switch { "Label" => t.Label, "Key" => t.Key, "First" => t.First, _ => t.Hidden };
                    return set(t, on ? [.. now, name] : [.. now.Where(c => c != name)]);
                }));
        }
        return Ui.Stack(
            Ui.Text(table.Table.ToString(), bold: true),
            Ui.Field("Friendly name of one row", Ui.Box("Friendly name", table.Title, text => Change(t => t with { Title = Empty(text) }))),
            Ui.Text("Label names a row wherever it is linked. Key is only needed for views, and tables without a primary key.", gray: true),
            columns.Count == 0 ? Ui.Text("Read the tables of a connection to see the columns.", gray: true) : grid);

        void Row(int row, params Control[] cells)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var i = 0; i < cells.Length; i++)
            {
                Grid.SetRow(cells[i], row);
                Grid.SetColumn(cells[i], i);
                grid.Children.Add(cells[i]);
            }
        }
    }

    private void ShowAdd()
    {
        if (Model.Schema is null)
        {
            ShowPanel(Ui.Text("Choose a connection and press Read tables first.", gray: true));
            return;
        }
        SqlTableInfo? around = null;
        var search = new TextBox { PlaceholderText = "Search the database" }.Named("Search the database");
        var steps = new NumericUpDown { Minimum = 1, Maximum = 6, Value = 1, Increment = 1, FormatString = "0", Width = 120 }.Named("Steps");
        var list = new ListBox { SelectionMode = SelectionMode.Multiple | SelectionMode.Toggle, Height = 320 }.Named("Tables to add");
        var note = Ui.Text(gray: true);
        search.TextChanged += (_, _) =>
        {
            around = null;
            Fill();
        };
        steps.ValueChanged += (_, _) =>
        {
            if (around is not null)
                Fill();
        };
        var linked = Ui.Button("With linked tables", () =>
        {
            if (list.SelectedItem is not RelatedTableItem { Table: var start })
            {
                note.Text = "Choose one table first.";
                return;
            }
            around = start;
            Fill();
            list.SelectAll();
        });
        var add = Ui.Button("Add", () =>
        {
            var chosen = list.SelectedItems!.OfType<RelatedTableItem>().Select(i => i.Table).ToList();
            if (chosen.Count > 0 && Model.AddTables(chosen))
                Show(null);
        });
        Fill();
        ShowPanel(Ui.Stack(Ui.Text("Add tables", bold: true), search, list, note, Ui.Row(linked, steps, Ui.Text("steps away")), Ui.Row(add, Ui.Button("Cancel", () => Show(null)))));

        void Fill()
        {
            var found = Model.TablesToAdd(search.Text ?? "", around, (int)(steps.Value ?? 1));
            var known = Model.Map!.Tables.Select(t => t.Table).ToHashSet();
            list.ItemsSource = found.Select(t => new RelatedTableItem(t.Table, t.Why, known.Contains(new(t.Table.Schema, t.Table.Name)))).ToList();
            note.Text = around is null ? $"{found.Count:N0} tables and views." : $"{around.DisplayName} and {found.Count - 1:N0} tables around it. Take out those you don't need.";
        }
    }

    private sealed record RelatedTableItem(SqlTableInfo Table, string? Why, bool IsKnown)
    {
        public override string ToString() => Table.DisplayName + (Table.IsView ? " (view)" : "") + (IsKnown ? " · in the map" : "") + (Why is null ? "" : $" · {Why}");
    }
}

internal sealed class LinksTab : MapTab<DataMapLink>
{
    public LinksTab(DataMapEditorModel model) : base(model, "Links")
    {
        Buttons.Children.Insert(0, Ui.Button("New link…", ShowNew));
        Buttons.Children.Insert(0, Ui.Button("Suggest links…", ShowSuggestions));
    }

    protected override IReadOnlyList<MapItem<DataMapLink>> Items(string search) => Model.Links(search);
    protected override void Remove(DataMapLink item) => Model.Remove(item);
    protected override bool Replace(DataMapLink old, DataMapLink changed) => Model.Change(old, changed);

    protected override Control Detail(DataMapLink link)
    {
        var result = Ui.Text().Named("Result of the check");
        var check = Ui.Button("Check this link", () => { });
        check.Click += async (_, _) =>
        {
            result.Text = "Checking…";
            result.Text = await Model.CheckAsync(Current ?? link);
        };
        var mapped = Model.Database?.FindLink(link.Id);
        var condition = link.Conditions.Count == 0 ? "" : $"Only where {string.Join(" and ", link.Conditions.Select(c => $"{c.Column} = '{c.Value}'"))}.";
        return Ui.Stack(
            Ui.Text(link.ToString(), bold: true),
            Ui.Text($"Origin: {DataMapEditorModel.OriginText(link.Origin)}. {condition}", gray: true),
            Ui.Field($"What {link.To.Name} is to {link.From.Name}", Ui.Box("Name", link.Name, text => Change(l => l with { Name = Empty(text) }))),
            Ui.Field($"What {link.From.Name} is to {link.To.Name}", Ui.Box("Name the other way", link.ReverseName, text => Change(l => l with { ReverseName = Empty(text) }))),
            Ui.Text(mapped?.SlowReason ?? "", gray: true),
            Ui.Row(check, result),
            Ui.Text("The check looks up as many as 100 values.", gray: true));
    }

    private void ShowSuggestions()
    {
        if (Model.Database is null)
        {
            ShowPanel(Ui.Text("Choose a connection and press Read tables first.", gray: true));
            return;
        }
        var list = new ListBox { SelectionMode = SelectionMode.Multiple | SelectionMode.Toggle, Height = 360 }.Named("Suggested links");
        var note = Ui.Text(gray: true);
        Fill();
        ShowPanel(Ui.Stack(Ui.Text("Suggested links", bold: true), Ui.Text("Guessed from names and types. None is used until you accept it, and a dismissed one doesn't come back.", gray: true),
            list, note, Ui.Row(Ui.Button("Accept", () => Take(Model.Accept)), Ui.Button("Dismiss", () => Take(Model.Dismiss)), Ui.Button("Select all", list.SelectAll), Ui.Button("Close", () => Show(null)))));

        void Take(Func<IEnumerable<SuggestionItem>, bool> what)
        {
            var chosen = list.SelectedItems!.OfType<SuggestionItem>().ToList();
            if (chosen.Count > 0 && what(chosen))
                Fill();
        }

        void Fill()
        {
            var found = Model.Suggestions();
            list.ItemsSource = found;
            note.Text = found.Count == 0 ? "Nothing to suggest between the tables of the map." : $"{found.Count} found.";
        }
    }

    private void ShowNew()
    {
        var tables = Model.Map!.Tables.Select(t => t.Table).ToList();
        if (tables.Count == 0)
        {
            ShowPanel(Ui.Text("Add tables first.", gray: true));
            return;
        }
        DataMapTableRef? from = null, to = null;
        var pairs = new List<(ComboBox From, ComboBox To)>();
        var rows = new StackPanel { Spacing = 4 };
        var conditionColumn = new ComboBox { MinWidth = 160 }.Named("Condition column");
        var conditionValue = new TextBox { MinWidth = 140, PlaceholderText = "value" }.Named("Condition value");
        AddPair();
        ShowPanel(Ui.Stack(Ui.Text("New link", bold: true),
            Ui.Field("From table (it holds the value)", Ui.Combo("From table", tables, null, t =>
            {
                from = t;
                Fill();
            })),
            Ui.Field("To table (the value identifies a row there)", Ui.Combo("To table", tables, null, t =>
            {
                to = t;
                Fill();
            })),
            Ui.Text("Columns", gray: true), rows, Ui.Button("Another column", AddPair),
            Ui.Field("Only when a column has a fixed value (leave empty otherwise)", Ui.Row(conditionColumn, Ui.Text("="), conditionValue)),
            Ui.Row(Ui.Button("Add link", Add), Ui.Button("Cancel", () => Show(null)))));

        void AddPair()
        {
            var n = pairs.Count + 1;
            var pair = (From: new ComboBox { MinWidth = 160 }.Named($"From column {n}"), To: new ComboBox { MinWidth = 160 }.Named($"To column {n}"));
            pairs.Add(pair);
            rows.Children.Add(Ui.Row(pair.From, Ui.Text("→"), pair.To));
            Fill();
        }

        void Fill()
        {
            var fromColumns = from is null ? [] : Model.ColumnsOf(from);
            var toColumns = to is null ? [] : Model.ColumnsOf(to);
            foreach (var pair in pairs)
            {
                Set(pair.From, fromColumns);
                Set(pair.To, toColumns);
            }
            Set(conditionColumn, fromColumns);
        }

        static void Set(ComboBox combo, IReadOnlyList<string> items)
        {
            if (combo.ItemsSource is IReadOnlyList<string> now && now.SequenceEqual(items))
                return;
            combo.ItemsSource = items;
        }

        void Add()
        {
            var used = pairs.Where(p => p.From.SelectedItem is not null || p.To.SelectedItem is not null).ToList();
            var text = conditionValue.Text ?? "";
            DataMapCondition[] conditions = conditionColumn.SelectedItem is string column && text.Length > 0 ? [new(column, text)] : [];
            if (from is not null && to is not null
                && Model.AddLink(from, [.. used.Select(p => p.From.SelectedItem as string ?? "")], to, [.. used.Select(p => p.To.SelectedItem as string ?? "")], conditions))
                Select(Model.Map!.Links[^1]);
        }
    }
}

internal sealed class StartsTab : MapTab<DataMapStart>
{
    private static readonly DataMapTableRef s_none = new("", "(typed)");

    public StartsTab(DataMapEditorModel model) : base(model, "Starting points") =>
        Buttons.Children.Insert(0, Ui.Button("New starting point…", ShowNew));

    protected override IReadOnlyList<MapItem<DataMapStart>> Items(string search) => Model.Starts(search);
    protected override void Remove(DataMapStart item) => Model.Remove(item);
    protected override bool Replace(DataMapStart old, DataMapStart changed) => Model.Change(old, changed);

    private void ShowNew()
    {
        var tables = Model.Map!.Tables.Select(t => t.Table).ToList();
        if (tables.Count == 0)
        {
            ShowPanel(Ui.Text("Add tables first.", gray: true));
            return;
        }
        var choices = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
        ShowPanel(Ui.Stack(Ui.Text("New starting point", bold: true), Ui.Field("What it finds", Ui.Combo("Root table", tables, null, table =>
        {
            choices.Children.Clear();
            foreach (var ready in Model.ReadyStarts(table))
                choices.Children.Add(Ui.Button(ready.Name, () => Add(ready)));
            var name = Model.Map!.Find(table)!.DisplayTitle;
            choices.Children.Add(Ui.Button("By other columns", () => Add(new($"{name} by columns", table, []))));
            choices.Children.Add(Ui.Button("By a query", () => Add(new($"{name} by a query", table, []) { Sql = "SELECT " + string.Join(", ", (Model.Database?.Find(table)?.Key ?? []).Select(k => k.Name).DefaultIfEmpty("key")) + "\nFROM …\nWHERE … = @value" })));
        })), choices, Ui.Button("Cancel", () => Show(null))));

        void Add(DataMapStart start)
        {
            if (Model.Add(start))
                Select(Model.Map!.Starts[^1]);
        }
    }

    protected override Control Detail(DataMapStart start)
    {
        var columns = Model.ColumnsOf(start.Table);
        var boxes = new StackPanel { Spacing = 10 };
        for (var i = 0; i < start.Boxes.Count; i++)
            boxes.Children.Add(Box(i, start.Boxes[i]));

        var panel = Ui.Stack(
            Ui.Text($"Finds a row of {start.Table}", bold: true),
            Ui.Field("Name", Ui.Box("Name", start.Name, text => Change(s => s with { Name = Empty(text) ?? s.Name }))));
        if (start.Sql is not null)
            panel.Children.Add(Ui.Field("Query: returns the key columns of the table, with a @name for each box (Ctrl+Enter saves)",
                Ui.Box("Query", start.Sql, text => Change(s => s with { Sql = text }), lines: true)));
        panel.Children.Add(Ui.Text("Boxes", bold: true));
        panel.Children.Add(boxes);
        var name = start.Sql is null
            ? Ui.Combo("New box for column", columns.Except(start.Boxes.Select(b => b.Name)).ToList(), null, AddBox)
            : (Control)Ui.Box("New box for parameter", "", text =>
            {
                if (Empty(text)?.TrimStart('@') is { Length: > 0 } parameter)
                    AddBox(parameter);
            });
        panel.Children.Add(Ui.Field(start.Sql is null ? "Add a box for the column" : "Add a box for the parameter", name));
        return panel;

        void AddBox(string box)
        {
            Change(s => s.Boxes.Any(b => b.Name == box) ? s : s with { Boxes = [.. s.Boxes, new DataMapBox(box) { Type = s.Sql is null ? null : "nvarchar" }] });
            ShowAgain();
        }

        void Set(int index, Func<DataMapBox, DataMapBox> change) => Change(s => s with { Boxes = [.. s.Boxes.Select((b, i) => i == index ? change(b) : b)] });

        Control Box(int index, DataMapBox box)
        {
            var n = $"{box.Name}: ";
            var row = Ui.Row(Ui.Text(start.Sql is null ? box.Name : "@" + box.Name, bold: true),
                new Border { Width = 150, Child = Ui.Box(n + "label", box.Label, text => Set(index, b => b with { Label = Empty(text) })) },
                Ui.Check(n + "may be empty", box.Optional, on => Set(index, b => b with { Optional = on }), "may be empty"),
                Ui.Button("Remove box", () =>
                {
                    Change(s => s with { Boxes = [.. s.Boxes.Where((_, i) => i != index)] });
                    ShowAgain();
                }));
            if (start.Sql is not null)
                row.Children.Insert(2, new Border { Width = 110, Child = Ui.Box(n + "type", box.Type, text => Set(index, b => b with { Type = Empty(text) })) });

            // A drop-down filled from a table.
            List<DataMapTableRef> tables = [s_none, .. Model.Map!.Tables.Select(t => t.Table)];
            var from = Ui.Combo(n + "choices from", tables, box.Choices?.Table ?? s_none, table =>
            {
                var map = Model.Map!.Find(table);
                Set(index, b => b with
                {
                    Choices = map is null ? null : new DataMapChoices(table, Model.Database?.Find(table)?.Key.FirstOrDefault()?.Name ?? Model.ColumnsOf(table).FirstOrDefault() ?? "", map.Label.FirstOrDefault()),
                });
                ShowAgain();
            });
            var choices = Ui.Row(Ui.Text("Choices from", gray: true), from);
            if (box.Choices is { } chosen)
            {
                var names = Model.ColumnsOf(chosen.Table);
                choices.Children.Add(Ui.Text("value", gray: true));
                choices.Children.Add(Ui.Combo(n + "choice value", names, chosen.Value, c => Set(index, b => b with { Choices = b.Choices! with { Value = c } })));
                choices.Children.Add(Ui.Text("shown as", gray: true));
                choices.Children.Add(Ui.Combo(n + "choice label", names, chosen.Label, c => Set(index, b => b with { Choices = b.Choices! with { Label = c } })));
            }
            return Ui.Stack(row, choices);
        }
    }
}

internal sealed class SectionsTab : MapTab<DataMapSection>
{
    public SectionsTab(DataMapEditorModel model) : base(model, "Sections") { }

    protected override IReadOnlyList<MapItem<DataMapSection>> Items(string search) => Model.Sections(search);
    protected override void Remove(DataMapSection item) => Model.Remove(item);
    protected override bool Replace(DataMapSection old, DataMapSection changed) => Model.Change(old, changed);

    protected override Control Detail(DataMapSection section)
    {
        var panel = Ui.Stack(
            Ui.Text(Model.Describe(section), bold: true),
            Ui.Field("Name", Ui.Box("Name", section.Name, text => Change(s => s with { Name = Empty(text) ?? s.Name }))),
            Ui.Field("Tab (sections with the same one are shown together)", Ui.Box("Tab", section.Tab, text => Change(s => s with { Tab = Empty(text) }))));
        if (section.Sql is not null)
            panel.Children.Add(Ui.Field("Query, with the record's key columns as parameters (Ctrl+Enter saves)", Ui.Box("Query", section.Sql, text => Change(s => s with { Sql = text }), lines: true)));
        panel.Children.Add(Ui.Row(Ui.Button("Move up", () => Move(-1)), Ui.Button("Move down", () => Move(1))));
        return panel;

        void Move(int by)
        {
            if (Current is { } current)
                Model.Move(current, by);
        }
    }
}
