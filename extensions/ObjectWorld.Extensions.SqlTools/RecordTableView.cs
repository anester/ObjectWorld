using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>Shows a <see cref="RecordTableRuntime"/>: filter boxes, a page of rows, and the ways to the next and the last one.</summary>
public sealed class RecordTableView : ObjectView
{
    private readonly RecordTableRuntime? _table;
    private readonly EnvironmentStrip _environment = new();
    private readonly WrapPanel _boxes = new();
    private readonly TextBlock _status = Ui.Text().Named("Status");
    private readonly Button _previous, _next, _cancel;
    private readonly Border _rows = new();
    private readonly DockPanel _content = new() { LastChildFill = true };
    private readonly Dictionary<string, TextBox> _filters = new(StringComparer.Ordinal);
    private RecordRows? _shown;
    private string? _shownFilters;
    private bool _scheduled;

    public RecordTableView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _previous = Ui.Button("Previous page", () => _ = _table?.PreviousAsync());
        _next = Ui.Button("Next page", () => _ = _table?.NextAsync());
        _cancel = Ui.Button("Cancel", () => _table?.Cancel());
        var buttons = Ui.Row(Ui.Button("Search", Search), _previous, _next, Ui.Button("Show SQL", ShowSql), _cancel);
        _content.Children.Add(_environment.Docked(Dock.Top));
        _content.Children.Add(new StackPanel { Margin = new Thickness(8), Spacing = 6, Children = { _boxes, buttons, _status } }.Docked(Dock.Top));
        _content.Children.Add(_rows);
        SetContent(new Border { Background = Brushes.White, BorderBrush = RowGrid.LineBrush, BorderThickness = new Thickness(1), Child = _content });
        try
        {
            _table = context.World.GetRuntime<RecordTableRuntime>(id);
            _table.Changed += Schedule;
        }
        catch (Exception ex) when (ex is InvalidOperationException or WorldException or KeyNotFoundException)
        {
            _status.Text = ex.Message; // a world without runtimes, such as a preview
        }
        Draw();
    }

    protected override Control InteractiveContent => _content;

    protected override void Update(ObjectSnapshot snapshot) => Schedule();

    private void Search() => _ = _table?.SearchAsync(_filters.ToDictionary(f => f.Key, f => f.Value.Text ?? ""));

    private void Schedule()
    {
        lock (_filters)
        {
            if (_scheduled)
                return;
            _scheduled = true;
        }
        Dispatcher.UIThread.Post(() =>
        {
            lock (_filters) _scheduled = false;
            if (!IsDisposed)
                Draw();
        });
    }

    private void Draw()
    {
        if (Context.World.TryGetSnapshot(Id) is not { } snapshot)
            return;
        _environment.Show(Context.World, snapshot.References.GetValueOrDefault("connection"));
        if (_table is not { } t)
            return;
        var filters = RecordTableRuntime.Names(snapshot, "filters");
        if (_shownFilters != string.Join('\n', filters))
        {
            _shownFilters = string.Join('\n', filters);
            _boxes.Children.Clear();
            var typed = _filters.ToDictionary(f => f.Key, f => f.Value.Text);
            _filters.Clear();
            foreach (var name in filters.Distinct(StringComparer.Ordinal))
            {
                var box = new TextBox { MinWidth = 110, Text = typed.GetValueOrDefault(name) }.Named($"Filter {name}");
                ToolTip.SetTip(box, "Text finds what begins with it. Also: = <> < <= > >= before a value, empty, not empty.");
                box.AddHandler(KeyDownEvent, (_, e) =>
                {
                    if (e.Key != Key.Enter)
                        return;
                    e.Handled = true;
                    Search();
                }, RoutingStrategies.Tunnel);
                _filters[name] = box;
                _boxes.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 10, 4), Children = { Ui.Text(name, gray: true), box } });
            }
        }
        _previous.IsEnabled = t.HasPrevious && !t.IsBusy;
        _next.IsEnabled = t.HasNext && !t.IsBusy;
        _cancel.IsVisible = t.IsBusy;
        _status.Text = t.Status.Length > 0 || t.Rows is not null ? t.Status : "Press Search to read the first page.";
        _status.Foreground = t.IsError ? Brushes.Firebrick : Brushes.Gray;
        if (ReferenceEquals(_shown, t.Rows))
            return;
        _shown = t.Rows;
        _rows.Child = _shown is not { Rows.Count: > 0 } rows ? null
            : RowGrid.Create(rows, "Rows", Cell, select: row => _ = t.SelectAsync(row), maxHeight: double.PositiveInfinity);
    }

    private static Control Cell(RecordCell cell)
    {
        var text = cell.Text.Length > 200 ? cell.Text[..200] + "…" : cell.Text;
        var labels = cell.Links.Where(l => l.Label is not null || l.IsMissing).Select(l => l.IsMissing ? "(not there)" : $"({l.Label})");
        return new TextBlock { Text = string.Join(" ", labels.Prepend(text.ReplaceLineEndings(" "))), TextTrimming = TextTrimming.CharacterEllipsis };
    }

    private void ShowSql()
    {
        var flyout = new Flyout { Placement = PlacementMode.Center, Content = new TextBox { Text = _table?.Script, IsReadOnly = true, AcceptsReturn = true, MaxWidth = 700, MaxHeight = 400, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace") }.Named("Text") };
        flyout.ShowAt(_content);
    }

    public override void Dispose()
    {
        if (_table is not null)
            _table.Changed -= Schedule;
        base.Dispose();
    }
}
