using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>
/// Shows the referenced Spreadsheet's first sheet: name box, the grid with scrollbars, and a status bar. The selection and scroll
/// position live here, not in the workbook, so several views of one workbook don't disturb each other.
/// </summary>
public sealed class SpreadsheetView : ObjectView
{
    private readonly SheetGridControl _grid = new();
    private readonly TextBox _nameBox = new() { Width = 110, MinHeight = 24, Margin = new Avalonia.Thickness(4, 2) };
    private readonly TextBox _formulaBar = new() { MinHeight = 24, Margin = new Avalonia.Thickness(0, 2, 4, 2), AcceptsReturn = false };
    private readonly ScrollBar _vertical = new() { Orientation = Orientation.Vertical, AllowAutoHide = false };
    private readonly ScrollBar _horizontal = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false };
    private readonly TextBlock _status = new() { Margin = new Avalonia.Thickness(8, 2), FontSize = 11 };
    private readonly TextBlock _message = new() { Margin = new Avalonia.Thickness(8, 2), IsVisible = false, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private ObjectId? _source;
    private string _loaded = "\0";
    private Workbook? _workbook;
    private bool _syncing;

    public SpreadsheetView(IRenderContext context, ObjectId id) : base(context, id)
    {
        var top = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_nameBox, Dock.Left);
        top.Children.Add(_nameBox);
        top.Children.Add(_formulaBar);
        _message.Foreground = Avalonia.Media.Brushes.Firebrick;

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("*,Auto") };
        Grid.SetColumn(_vertical, 1);
        Grid.SetRow(_horizontal, 1);
        body.Children.Add(_grid);
        body.Children.Add(_vertical);
        body.Children.Add(_horizontal);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_message, Dock.Top);
        root.Children.Add(_message);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(_status);
        root.Children.Add(body);
        SetContent(root);

        _grid.Selection.Changed += OnSelectionChanged;
        _grid.ScrollChanged += SyncScrollBars;
        _vertical.ValueChanged += (_, e) => { if (!_syncing) _grid.SetScroll(_grid.ScrollX, e.NewValue); };
        _horizontal.ValueChanged += (_, e) => { if (!_syncing) _grid.SetScroll(e.NewValue, _grid.ScrollY); };
        _nameBox.KeyDown += OnNameBoxKey;
        _formulaBar.KeyDown += OnFormulaBarKey;
        _grid.EditChanged += OnEditChanged;
        _grid.CellsChanged += Save;
        _grid.NoticeChanged += () =>
        {
            _message.Text = _grid.Notice;
            _message.IsVisible = true;
        };
        Context.World.Changed += OnWorldChanged;
        OnSelectionChanged();
    }

    protected override Control? InteractiveContent => _grid;

    public SheetGridControl GridControl => _grid;
    public Workbook? Workbook => _workbook;
    public string NameBoxText => _nameBox.Text ?? "";
    public string StatusText => _status.Text ?? "";
    public string MessageText => _message.IsVisible ? _message.Text ?? "" : "";

    protected override void Update(ObjectSnapshot snapshot)
    {
        _source = snapshot.References.TryGetValue("workbook", out var target) ? target : null;
        Reload();
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (!IsDisposed && _source is { } source && change.ObjectId == source) Reload();
    }

    private void Reload()
    {
        var snapshot = _source is { } id ? Context.World.TryGetSnapshot(id) : null;
        if (snapshot is null)
        {
            _workbook = null;
            _loaded = "\0";
            _message.Text = "Pick a Spreadsheet as this view's workbook in the inspector.";
            _message.IsVisible = true;
            _grid.Show(Workbook.CreateEmpty().Sheets[0]);
            return;
        }
        _grid.ReadOnly = snapshot.GetProperty(PropertyKeys.ReadOnly).AsBool();
        _formulaBar.IsReadOnly = _grid.ReadOnly;
        var text = snapshot.GetProperty("workbook").AsString();
        if (text == _loaded) return;
        _loaded = text;
        try
        {
            _workbook = text.Length == 0 ? Workbook.CreateEmpty() : WorkbookSerializer.Read(text);
            _message.IsVisible = false;
            _grid.Show(_workbook.Sheets[0]);
        }
        catch (Exception ex) when (ex is WorkbookFormatException or WorkbookException)
        {
            _workbook = null;
            _message.Text = "This workbook can't be shown: " + ex.Message;
            _message.IsVisible = true;
            _grid.Show(Workbook.CreateEmpty().Sheets[0]);
        }
        OnSelectionChanged();
    }

    public string FormulaBarText => _formulaBar.Text ?? "";

    /// <summary>The formula bar's action: Enter stores the text in the active cell, Escape puts the cell's own text back.</summary>
    public bool CommitFormulaBar(string text)
    {
        _grid.SetEditText(text);
        var ok = _grid.Commit(1, 0);
        if (!ok) ShowEditError();
        else _grid.Focus();
        return ok;
    }

    private void OnFormulaBarKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitFormulaBar(_formulaBar.Text ?? "");
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _grid.CancelEdit();
            ShowActiveCellText();
            _grid.Focus();
            e.Handled = true;
        }
    }

    private void OnEditChanged()
    {
        if (_grid.IsEditing && _formulaBar.Text != _grid.EditText) _formulaBar.Text = _grid.EditText;
        else if (!_grid.IsEditing) ShowActiveCellText();
        ShowEditError();
    }

    private void ShowEditError()
    {
        if (_grid.EditError is { } error)
        {
            _message.Text = error;
            _message.IsVisible = true;
        }
        else if (_workbook is not null) _message.IsVisible = false;
    }

    private void ShowActiveCellText() => _formulaBar.Text = CellInput.EditText(_grid.Sheet.Get(_grid.Selection.Active));

    /// <summary>Writes the workbook back to the object. The view doesn't reload what it just wrote, so scroll and selection stay.</summary>
    private void Save()
    {
        if (_workbook is null || _source is not { } id) return;
        if (_grid.EditError is null && _message.IsVisible && _message.Text == _grid.Notice) _message.IsVisible = false;
        string text;
        try { text = WorkbookSerializer.Write(_workbook); }
        catch (WorkbookException ex)
        {
            _message.Text = ex.Message;
            _message.IsVisible = true;
            return;
        }
        var previous = _loaded;
        _loaded = text;
        var result = Context.RunUserEdit(new SetPropertyCommand(id, "workbook", WorldValue.Of(text)));
        if (!result.Succeeded)
        {
            _loaded = previous;
            _message.Text = result.Error ?? "The change was refused.";
            _message.IsVisible = true;
        }
    }

    private void OnSelectionChanged()
    {
        if (_grid.IsEditing) _grid.Commit();
        ShowActiveCellText();
        _nameBox.Text = _grid.Selection.NameBoxText;
        var stats = SelectionStats.Of(_grid.Sheet, _grid.Selection);
        _status.Text = stats.Count == 0
            ? "Ready"
            : $"Average: {stats.Average:G6}    Count: {stats.Count}    Sum: {stats.Sum:G10}";
    }

    private void OnNameBoxKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _nameBox.Text = _grid.Selection.NameBoxText;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            GoTo(_nameBox.Text);
            e.Handled = true;
        }
    }

    /// <summary>The name box's action: jump to B7, B7:D20, A:A or 3:3. Anything else is refused and the box shows the selection again.</summary>
    public bool GoTo(string? text)
    {
        if (CellRange.TryParse(text, out var range) && _workbook is not null)
        {
            _grid.Selection.SelectRange(range);
            _grid.Focus();
            return true;
        }
        _nameBox.Text = _grid.Selection.NameBoxText;
        return false;
    }

    private void SyncScrollBars()
    {
        _syncing = true;
        var (w, h) = _grid.ScrollExtent;
        _vertical.Maximum = Math.Max(0, h - _grid.ViewportHeight);
        _vertical.ViewportSize = _grid.ViewportHeight;
        _vertical.Value = _grid.ScrollY;
        _horizontal.Maximum = Math.Max(0, w - _grid.ViewportWidth);
        _horizontal.ViewportSize = _grid.ViewportWidth;
        _horizontal.Value = _grid.ScrollX;
        _syncing = false;
    }

    public override void Dispose()
    {
        Context.World.Changed -= OnWorldChanged;
        base.Dispose();
    }
}
