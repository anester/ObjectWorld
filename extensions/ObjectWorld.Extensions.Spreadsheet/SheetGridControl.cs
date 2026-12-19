using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ObjectWorld.Extensions.Spreadsheet;

public enum GridHit { None, Cell, ColumnHeader, RowHeader, Corner, FillHandle }

/// <summary>
/// The sheet, drawn on one surface (Spec 37 §3): only the cells on screen are visited, so a sheet of any size costs the same.
/// Scroll position and selection belong to this view, not to the workbook. All the input goes through public methods
/// (<see cref="Press"/>, <see cref="Drag"/>, <see cref="Release"/>, <see cref="ScrollBy"/>) that the pointer events call, so tests drive the same code.
/// </summary>
public sealed partial class SheetGridControl : Control
{
    public const double RowHeaderWidth = 46;
    public const double ColumnHeaderHeight = 22;

    private static readonly Typeface Face = new("Segoe UI, Inter, sans-serif");
    private static readonly IBrush HeaderBrush = new SolidColorBrush(Color.FromRgb(0xF1, 0xF3, 0xF4));
    private static readonly IBrush HeaderActiveBrush = new SolidColorBrush(Color.FromRgb(0xD3, 0xE3, 0xFD));
    private static readonly IBrush SelectionFill = new SolidColorBrush(Color.FromArgb(0x30, 0x2F, 0x80, 0xED));
    private static readonly IBrush Accent = new SolidColorBrush(Color.FromRgb(0x1A, 0x73, 0xE8));
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromRgb(0xDA, 0xDC, 0xE0)));
    private static readonly IPen HeaderPen = new Pen(new SolidColorBrush(Color.FromRgb(0xBD, 0xC1, 0xC6)));

    private Sheet _sheet;
    private GridGeometry _geometry;
    private GridHit _dragKind;
    private int _dragAnchor;

    public SheetGridControl()
    {
        _sheet = Workbook.CreateEmpty().Sheets[0];
        _geometry = new GridGeometry(_sheet);
        Focusable = true;
        ClipToBounds = true;
        Selection.Changed += () =>
        {
            ScrollIntoView(Selection.Active);
            InvalidateVisual();
        };
    }

    public GridSelection Selection { get; } = new();
    public bool ShowGridlines { get; set; } = true;
    public double ScrollX { get; private set; }
    public double ScrollY { get; private set; }
    public GridGeometry Geometry => _geometry;
    public Sheet Sheet => _sheet;

    /// <summary>Raised when the scroll position or the scrollable size changes.</summary>
    public event Action? ScrollChanged;

    public void Show(Sheet sheet)
    {
        _sheet = sheet;
        _geometry = new GridGeometry(sheet);
        SetScroll(ScrollX, ScrollY);
        InvalidateVisual();
    }

    /// <summary>Call after cells, sizes or hidden lines changed.</summary>
    public void Refresh()
    {
        _geometry = new GridGeometry(_sheet);
        InvalidateVisual();
        ScrollChanged?.Invoke();
    }

    public double ViewportWidth => Math.Max(0, Bounds.Width - RowHeaderWidth);
    public double ViewportHeight => Math.Max(0, Bounds.Height - ColumnHeaderHeight);

    /// <summary>
    /// How far one can scroll: the used range plus a screenful, or the position already reached plus a screenful, as in Excel
    /// (moving past the edge makes more room, up to the real end of the grid).
    /// </summary>
    public (double Width, double Height) ScrollExtent
    {
        get
        {
            var used = _sheet.UsedRange();
            var usedW = used is { } u ? _geometry.ColumnLeft(u.Column + 1) : 0;
            var usedH = used is { } v ? _geometry.RowTop(v.Row + 1) : 0;
            return (Math.Min(_geometry.TotalWidth, Math.Max(usedW, ScrollX) + ViewportWidth),
                    Math.Min(_geometry.TotalHeight, Math.Max(usedH, ScrollY) + ViewportHeight));
        }
    }

    public void ScrollBy(double dx, double dy) => SetScroll(ScrollX + dx, ScrollY + dy);

    public void SetScroll(double x, double y)
    {
        var maxX = Math.Max(0, _geometry.TotalWidth - ViewportWidth);
        var maxY = Math.Max(0, _geometry.TotalHeight - ViewportHeight);
        x = Math.Clamp(x, 0, maxX);
        y = Math.Clamp(y, 0, maxY);
        if (x == ScrollX && y == ScrollY) return;
        ScrollX = x;
        ScrollY = y;
        InvalidateVisual();
        ScrollChanged?.Invoke();
    }

    /// <summary>The first and last row and column that are at least partly on screen.</summary>
    public CellRange VisibleRange => new(
        new CellAddress(_geometry.RowAt(ScrollY), _geometry.ColumnAt(ScrollX)),
        new CellAddress(_geometry.RowAt(ScrollY + ViewportHeight), _geometry.ColumnAt(ScrollX + ViewportWidth)));

    public void ScrollIntoView(CellAddress cell)
    {
        var left = _geometry.ColumnLeft(cell.Column);
        var right = left + _geometry.ColumnWidth(cell.Column);
        var top = _geometry.RowTop(cell.Row);
        var bottom = top + _geometry.RowHeight(cell.Row);
        var x = ScrollX;
        var y = ScrollY;
        if (left < x) x = left;
        else if (right > x + ViewportWidth) x = right - ViewportWidth;
        if (top < y) y = top;
        else if (bottom > y + ViewportHeight) y = bottom - ViewportHeight;
        SetScroll(x, y);
    }

    /// <summary>What is at a point of this control, and which cell or header.</summary>
    public GridHit HitTest(Point point, out CellAddress cell)
    {
        cell = default;
        if (point.X < 0 || point.Y < 0) return GridHit.None;
        if (FillHandleRect is { } handle && handle.Contains(point))
        {
            cell = Selection.Last is var last ? new CellAddress(last.LastRow, last.LastColumn) : default;
            return GridHit.FillHandle;
        }
        var inColumnHeader = point.Y < ColumnHeaderHeight;
        var inRowHeader = point.X < RowHeaderWidth;
        var column = _geometry.ColumnAt(ScrollX + Math.Max(0, point.X - RowHeaderWidth));
        var row = _geometry.RowAt(ScrollY + Math.Max(0, point.Y - ColumnHeaderHeight));
        cell = new CellAddress(inColumnHeader ? 1 : row, inRowHeader ? 1 : column);
        if (inColumnHeader && inRowHeader) return GridHit.Corner;
        if (inColumnHeader) return GridHit.ColumnHeader;
        if (inRowHeader) return GridHit.RowHeader;
        return GridHit.Cell;
    }

    /// <summary>A pointer press: a cell selects it (Shift extends, Ctrl adds a range); a header selects its whole column or row; the corner selects everything.</summary>
    public void Press(Point point, bool shift = false, bool ctrl = false)
    {
        if (IsEditing && !Commit()) return;
        _tabStartColumn = 0;
        _endMode = false;
        var hit = HitTest(point, out var cell);
        _dragKind = hit;
        FillPreview = null;
        switch (hit)
        {
            case GridHit.FillHandle:
                break;
            case GridHit.Cell:
                _dragAnchor = 0;
                if (shift) Selection.Extend(cell);
                else if (ctrl) Selection.AddRange(cell);
                else Selection.Select(cell);
                break;
            case GridHit.ColumnHeader:
                _dragAnchor = cell.Column;
                if (shift) Selection.SelectRange(new CellRange(new CellAddress(1, Selection.Active.Column), new CellAddress(SpreadsheetLimits.MaxRows, cell.Column)), Selection.Active);
                else Selection.SelectColumns(cell.Column, cell.Column, ctrl);
                break;
            case GridHit.RowHeader:
                _dragAnchor = cell.Row;
                if (shift) Selection.SelectRange(new CellRange(new CellAddress(Selection.Active.Row, 1), new CellAddress(cell.Row, SpreadsheetLimits.MaxColumns)), Selection.Active);
                else Selection.SelectRows(cell.Row, cell.Row, ctrl);
                break;
            case GridHit.Corner:
                Selection.SelectAll();
                break;
        }
    }

    /// <summary>Moves a held press: extends the selection, and scrolls when the pointer is past an edge.</summary>
    public void Drag(Point point)
    {
        if (_dragKind is GridHit.None or GridHit.Corner) return;
        if (_dragKind == GridHit.FillHandle)
        {
            _ = HitTest(new Point(Math.Clamp(point.X, RowHeaderWidth + 1, Math.Max(RowHeaderWidth + 1, Bounds.Width - 1)), Math.Clamp(point.Y, ColumnHeaderHeight + 1, Math.Max(ColumnHeaderHeight + 1, Bounds.Height - 1))), out var over);
            FillPreview = over;
            InvalidateVisual();
            return;
        }
        var dx = point.X < RowHeaderWidth ? point.X - RowHeaderWidth : point.X > Bounds.Width ? point.X - Bounds.Width : 0;
        var dy = point.Y < ColumnHeaderHeight ? point.Y - ColumnHeaderHeight : point.Y > Bounds.Height ? point.Y - Bounds.Height : 0;
        if (_dragKind == GridHit.ColumnHeader) dy = 0;
        if (_dragKind == GridHit.RowHeader) dx = 0;
        if (dx != 0 || dy != 0) ScrollBy(dx, dy);
        var clamped = new Point(Math.Clamp(point.X, RowHeaderWidth, Math.Max(RowHeaderWidth, Bounds.Width - 1)), Math.Clamp(point.Y, ColumnHeaderHeight, Math.Max(ColumnHeaderHeight, Bounds.Height - 1)));
        _ = HitTest(clamped, out var cell);
        switch (_dragKind)
        {
            case GridHit.Cell:
                Selection.Extend(cell);
                break;
            case GridHit.ColumnHeader:
                Selection.SelectRange(new CellRange(new CellAddress(1, _dragAnchor), new CellAddress(SpreadsheetLimits.MaxRows, cell.Column)), new CellAddress(1, _dragAnchor));
                break;
            case GridHit.RowHeader:
                Selection.SelectRange(new CellRange(new CellAddress(_dragAnchor, 1), new CellAddress(cell.Row, SpreadsheetLimits.MaxColumns)), new CellAddress(_dragAnchor, 1));
                break;
        }
    }

    /// <summary>The cell the fill handle is being dragged over, or null.</summary>
    public CellAddress? FillPreview { get; private set; }

    /// <summary>The little square at the bottom right of the selection, in control coordinates (null when it isn't on screen or the selection is whole rows or columns).</summary>
    public Rect? FillHandleRect
    {
        get
        {
            if (ReadOnly || IsEditing || Selection.Last is not { IsWholeColumns: false, IsWholeRows: false } range) return null;
            var x = RowHeaderWidth + _geometry.ColumnLeft(range.LastColumn + 1) - ScrollX;
            var y = ColumnHeaderHeight + _geometry.RowTop(range.LastRow + 1) - ScrollY;
            if (x < RowHeaderWidth + 3 || y < ColumnHeaderHeight + 3 || x > Bounds.Width || y > Bounds.Height) return null;
            return new Rect(x - 4, y - 4, 8, 8);
        }
    }

    public void Release(bool ctrl = false)
    {
        var kind = _dragKind;
        _dragKind = GridHit.None;
        if (kind != GridHit.FillHandle) return;
        var target = FillPreview;
        FillPreview = null;
        if (target is { } t) FillTo(t, ctrl);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        e.Pointer.Capture(this);
        Press(e.GetPosition(this), e.KeyModifiers.HasFlag(KeyModifiers.Shift), e.KeyModifiers.HasFlag(KeyModifiers.Control));
        var hitAt = HitTest(e.GetPosition(this), out _);
        if (e.ClickCount == 2 && hitAt == GridHit.Cell) BeginEdit();
        else if (e.ClickCount == 2 && hitAt == GridHit.FillHandle) AutoFillDown();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured == this) Drag(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
        Release(e.KeyModifiers.HasFlag(KeyModifiers.Control));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var step = SpreadsheetLimits.DefaultRowHeight * 3;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) ScrollBy(-e.Delta.Y * step, 0);
        else ScrollBy(-e.Delta.X * step, -e.Delta.Y * step);
        e.Handled = true;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        SetScroll(ScrollX, ScrollY);
        ScrollChanged?.Invoke();
    }

    /// <summary>How a value is shown. (Number formats arrive with 37.0.7: for now General.)</summary>
    public static string DisplayText(CellValue value) => value.Kind switch
    {
        CellValueKind.Number => value.Number.ToString("G10", CultureInfo.InvariantCulture),
        CellValueKind.Text or CellValueKind.Error => value.Text,
        CellValueKind.Boolean => value.Flag ? "TRUE" : "FALSE",
        _ => "",
    };

    private FormattedText Text(string text, double size, bool bold, IBrush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Face.FontFamily, FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal), size, brush);

    public override void Render(DrawingContext context)
    {
        var back = Brushes.White;
        var ink = Brushes.Black;
        context.FillRectangle(back, new Rect(Bounds.Size));
        if (Bounds.Width <= RowHeaderWidth || Bounds.Height <= ColumnHeaderHeight) return;

        var visible = VisibleRange;
        double X(int column) => RowHeaderWidth + _geometry.ColumnLeft(column) - ScrollX;
        double Y(int row) => ColumnHeaderHeight + _geometry.RowTop(row) - ScrollY;

        using (context.PushClip(new Rect(RowHeaderWidth, ColumnHeaderHeight, Bounds.Width - RowHeaderWidth, Bounds.Height - ColumnHeaderHeight)))
        {
            for (var c = visible.FirstColumn; c <= visible.LastColumn; c++)
            {
                var w = _geometry.ColumnWidth(c);
                if (w <= 0) continue;
                var x = X(c);
                if (ShowGridlines) context.DrawLine(GridPen, new Point(x + w, ColumnHeaderHeight), new Point(x + w, Bounds.Height));
            }
            for (var r = visible.FirstRow; r <= visible.LastRow; r++)
            {
                var h = _geometry.RowHeight(r);
                if (h <= 0) continue;
                var y = Y(r);
                if (ShowGridlines) context.DrawLine(GridPen, new Point(RowHeaderWidth, y + h), new Point(Bounds.Width, y + h));
                for (var c = visible.FirstColumn; c <= visible.LastColumn; c++)
                {
                    var w = _geometry.ColumnWidth(c);
                    if (w <= 0 || _sheet.Get(new CellAddress(r, c)) is not { } cell || cell.Value.IsEmpty) continue;
                    DrawCell(context, cell.Value, X(c), y, w, h, c, r, visible.LastColumn, ink);
                }
            }

            foreach (var range in Selection.Ranges)
            {
                var rect = RangeRect(range);
                context.FillRectangle(SelectionFill, rect);
                context.DrawRectangle(null, new Pen(Accent, 1), rect);
            }
            if (CopyOutline is { } ants)
                context.DrawRectangle(null, new Pen(Accent, 1.5, new DashStyle([4, 3], 0)), RangeRect(ants));
            if (FillPreview is { } preview)
            {
                var last = Selection.Last;
                var span = new CellRange(new CellAddress(Math.Min(last.FirstRow, preview.Row), Math.Min(last.FirstColumn, preview.Column)),
                    new CellAddress(Math.Max(last.LastRow, preview.Row), Math.Max(last.LastColumn, preview.Column)));
                context.DrawRectangle(null, new Pen(Brushes.Black, 1, new DashStyle([3, 3], 0)), RangeRect(span));
            }
            var active = Selection.Active;
            var activeRect = new Rect(X(active.Column), Y(active.Row), _geometry.ColumnWidth(active.Column), _geometry.RowHeight(active.Row));
            context.FillRectangle(back, activeRect.Deflate(1));
            if (IsEditing) DrawEditor(context, activeRect, ink);
            else if (_sheet.Get(active) is { } ac && !ac.Value.IsEmpty)
                DrawCell(context, ac.Value, activeRect.X, activeRect.Y, activeRect.Width, activeRect.Height, active.Column, active.Row, visible.LastColumn, ink);
            context.DrawRectangle(null, new Pen(Accent, 2), activeRect);
            if (FillHandleRect is { } handle) context.DrawRectangle(Accent, new Pen(Brushes.White, 1), handle.Deflate(1));
        }

        DrawHeaders(context, visible);
    }

    private void DrawEditor(DrawingContext context, Rect cell, IBrush ink)
    {
        var text = Text(EditText, 12, false, ink);
        var box = new Rect(cell.X, cell.Y, Math.Max(cell.Width, text.Width + 10), Math.Max(cell.Height, text.Height + 4));
        context.FillRectangle(Brushes.White, box);
        context.DrawRectangle(null, new Pen(Accent, 2), box);
        context.DrawText(text, new Point(box.X + 3, box.Y + (box.Height - text.Height) / 2));
        var caret = Text(EditText[..EditCaret], 12, false, ink);
        var lines = EditText[..EditCaret].Split('\n');
        var line = Text(lines[^1], 12, false, ink);
        var lineHeight = caret.Height / lines.Length;
        context.DrawLine(new Pen(ink, 1), new Point(box.X + 3 + line.WidthIncludingTrailingWhitespace, box.Y + (box.Height - text.Height) / 2 + (lines.Length - 1) * lineHeight),
            new Point(box.X + 3 + line.WidthIncludingTrailingWhitespace, box.Y + (box.Height - text.Height) / 2 + lines.Length * lineHeight));
    }

    private Rect RangeRect(CellRange range)
    {
        var left = RowHeaderWidth + _geometry.ColumnLeft(range.FirstColumn) - ScrollX;
        var right = RowHeaderWidth + _geometry.ColumnLeft(range.LastColumn + 1) - ScrollX;
        var top = ColumnHeaderHeight + _geometry.RowTop(range.FirstRow) - ScrollY;
        var bottom = ColumnHeaderHeight + _geometry.RowTop(range.LastRow + 1) - ScrollY;
        // Whole-grid ranges are far bigger than the screen; keep the numbers sane for the renderer.
        return new Rect(new Point(Math.Max(left, -10), Math.Max(top, -10)), new Point(Math.Min(right, Bounds.Width + 10), Math.Min(bottom, Bounds.Height + 10)));
    }

    private void DrawCell(DrawingContext context, CellValue value, double x, double y, double w, double h, int column, int row, int lastVisibleColumn, IBrush ink)
    {
        var text = DisplayText(value);
        var formatted = Text(text, 12, false, value.Kind == CellValueKind.Error ? Brushes.Firebrick : ink);
        var padded = w - 6;
        var numeric = value.Kind == CellValueKind.Number;
        if (numeric && formatted.Width > padded)
        {
            formatted = Text("####", 12, false, ink);
        }
        var room = padded;
        if (!numeric && value.Kind != CellValueKind.Boolean)
        {
            // Long text flows into the empty cells to its right.
            for (var c = column + 1; c <= lastVisibleColumn + 1 && room < formatted.Width; c++)
            {
                if (_sheet.Get(new CellAddress(row, c)) is { } next && !next.Value.IsEmpty) break;
                room += _geometry.ColumnWidth(c);
            }
        }
        var clip = new Rect(x + 1, y, Math.Min(room + 4, Math.Max(w, formatted.Width + 6)), h);
        var left = numeric ? x + w - 3 - formatted.Width : value.Kind == CellValueKind.Boolean ? x + (w - formatted.Width) / 2 : x + 3;
        using (context.PushClip(clip))
            context.DrawText(formatted, new Point(left, y + (h - formatted.Height) / 2));
    }

    private void DrawHeaders(DrawingContext context, CellRange visible)
    {
        var headerInk = new SolidColorBrush(Color.FromRgb(0x44, 0x47, 0x4B));
        context.FillRectangle(HeaderBrush, new Rect(0, 0, Bounds.Width, ColumnHeaderHeight));
        context.FillRectangle(HeaderBrush, new Rect(0, 0, RowHeaderWidth, Bounds.Height));
        for (var c = visible.FirstColumn; c <= visible.LastColumn; c++)
        {
            var w = _geometry.ColumnWidth(c);
            if (w <= 0) continue;
            var x = RowHeaderWidth + _geometry.ColumnLeft(c) - ScrollX;
            var selected = Selection.Ranges.Any(r => c >= r.FirstColumn && c <= r.LastColumn);
            if (selected) context.FillRectangle(HeaderActiveBrush, new Rect(x, 0, w, ColumnHeaderHeight));
            context.DrawLine(HeaderPen, new Point(x + w, 0), new Point(x + w, ColumnHeaderHeight));
            var t = Text(CellAddress.ColumnName(c), 11, selected, headerInk);
            context.DrawText(t, new Point(x + (w - t.Width) / 2, (ColumnHeaderHeight - t.Height) / 2));
        }
        for (var r = visible.FirstRow; r <= visible.LastRow; r++)
        {
            var h = _geometry.RowHeight(r);
            if (h <= 0) continue;
            var y = ColumnHeaderHeight + _geometry.RowTop(r) - ScrollY;
            var selected = Selection.Ranges.Any(g => r >= g.FirstRow && r <= g.LastRow);
            if (selected) context.FillRectangle(HeaderActiveBrush, new Rect(0, y, RowHeaderWidth, h));
            context.DrawLine(HeaderPen, new Point(0, y + h), new Point(RowHeaderWidth, y + h));
            var t = Text(r.ToString(CultureInfo.InvariantCulture), 11, selected, headerInk);
            context.DrawText(t, new Point((RowHeaderWidth - t.Width) / 2, y + (h - t.Height) / 2));
        }
        context.DrawLine(HeaderPen, new Point(0, ColumnHeaderHeight), new Point(Bounds.Width, ColumnHeaderHeight));
        context.DrawLine(HeaderPen, new Point(RowHeaderWidth, 0), new Point(RowHeaderWidth, Bounds.Height));
    }
}
