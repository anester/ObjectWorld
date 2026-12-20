using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace ObjectWorld.Extensions.Spreadsheet;

public enum GridHit { None, Cell, ColumnHeader, RowHeader, Corner, FillHandle, ColumnBorder, RowBorder }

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
    private static readonly IBrush SelectionFill = new SolidColorBrush(Color.FromArgb(0x30, 0x2F, 0x80, 0xED));
    private static readonly IBrush Accent = new SolidColorBrush(Color.FromRgb(0x1A, 0x73, 0xE8));

    /// <summary>The colours the grid draws with when a cell has no colour of its own: the light set or the dark set (Spec 40.9).</summary>
    public sealed class GridColours(Color back, Color ink, Color header, Color headerActive, Color headerInk, Color grid, Color headerLine)
    {
        public IBrush Back { get; } = new SolidColorBrush(back);
        public IBrush Ink { get; } = new SolidColorBrush(ink);
        public IBrush Header { get; } = new SolidColorBrush(header);
        public IBrush HeaderActive { get; } = new SolidColorBrush(headerActive);
        public IBrush HeaderInk { get; } = new SolidColorBrush(headerInk);
        public IPen Grid { get; } = new Pen(new SolidColorBrush(grid));
        public IPen HeaderLine { get; } = new Pen(new SolidColorBrush(headerLine));

        public static GridColours Light { get; } = new(Colors.White, Colors.Black, Color.FromRgb(0xF1, 0xF3, 0xF4), Color.FromRgb(0xD3, 0xE3, 0xFD), Color.FromRgb(0x44, 0x47, 0x4B), Color.FromRgb(0xDA, 0xDC, 0xE0), Color.FromRgb(0xBD, 0xC1, 0xC6));
        public static GridColours Dark { get; } = new(Color.FromRgb(0x1E, 0x1E, 0x1E), Color.FromRgb(0xE8, 0xEA, 0xED), Color.FromRgb(0x2D, 0x2F, 0x31), Color.FromRgb(0x3C, 0x4A, 0x63), Color.FromRgb(0xBD, 0xC1, 0xC6), Color.FromRgb(0x3C, 0x40, 0x43), Color.FromRgb(0x5F, 0x63, 0x68));
    }

    /// <summary>Forces the light or dark colours; null follows the app's theme.</summary>
    public bool? DarkOverride { get; set; }

    public GridColours Colours => (DarkOverride ?? ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark) ? GridColours.Dark : GridColours.Light;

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
            // Extending a selection by dragging scrolls by the pointer's own rule; bringing the anchor cell back into view would undo it.
            if (!_dragExtending) ScrollIntoView(Selection.Active);
            InvalidateVisual();
        };
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    // Holding the pointer past the edge while selecting keeps scrolling, even when the pointer doesn't move (Spec 40.9).
    private bool _dragExtending;
    private Avalonia.Threading.DispatcherTimer? _autoScroll;
    private Point _lastDragPoint;
    public static readonly TimeSpan AutoScrollInterval = TimeSpan.FromMilliseconds(60);

    /// <summary>Whether the held pointer is past an edge, so the timer should keep scrolling.</summary>
    public bool IsAutoScrolling => _autoScroll is { IsEnabled: true };

    private bool PastEdge(Point point) =>
        _dragKind is GridHit.Cell or GridHit.ColumnHeader or GridHit.RowHeader
        && (_dragKind != GridHit.ColumnHeader && (point.Y < ColumnHeaderHeight || point.Y > Bounds.Height) || _dragKind != GridHit.RowHeader && (point.X < RowHeaderWidth || point.X > Bounds.Width));

    private void UpdateAutoScroll(Point point)
    {
        _lastDragPoint = point;
        if (!PastEdge(point))
        {
            _autoScroll?.Stop();
            return;
        }
        _autoScroll ??= new Avalonia.Threading.DispatcherTimer(AutoScrollInterval, Avalonia.Threading.DispatcherPriority.Input, (_, _) => TickAutoScroll());
        _autoScroll.Start();
    }

    /// <summary>One step of the auto-scroll timer: the same as the pointer moving again to where it is held.</summary>
    public void TickAutoScroll()
    {
        if (!PastEdge(_lastDragPoint)) { _autoScroll?.Stop(); return; }
        DragTo(_lastDragPoint, fromTimer: true);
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
        _ = Engine;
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
        new CellAddress(_geometry.RowAt(ScrollY + FrozenHeight), _geometry.ColumnAt(ScrollX + FrozenWidth)),
        new CellAddress(_geometry.RowAt(ScrollY + ViewportHeight), _geometry.ColumnAt(ScrollX + ViewportWidth)));

    /// <summary>The width of the frozen columns and the height of the frozen rows (they stay while the rest scrolls).</summary>
    public double FrozenWidth => _sheet.FrozenColumns > 0 ? _geometry.ColumnLeft(_sheet.FrozenColumns + 1) : 0;
    public double FrozenHeight => _sheet.FrozenRows > 0 ? _geometry.RowTop(_sheet.FrozenRows + 1) : 0;

    /// <summary>Where a column or row starts on screen (frozen ones don't scroll).</summary>
    public double ScreenX(int column) => RowHeaderWidth + _geometry.ColumnLeft(column) - (column <= _sheet.FrozenColumns ? 0 : ScrollX);
    public double ScreenY(int row) => ColumnHeaderHeight + _geometry.RowTop(row) - (row <= _sheet.FrozenRows ? 0 : ScrollY);

    public void ScrollIntoView(CellAddress cell)
    {
        var left = _geometry.ColumnLeft(cell.Column);
        var right = left + _geometry.ColumnWidth(cell.Column);
        var top = _geometry.RowTop(cell.Row);
        var bottom = top + _geometry.RowHeight(cell.Row);
        var x = ScrollX;
        var y = ScrollY;
        if (cell.Column > _sheet.FrozenColumns)
        {
            if (left < x + FrozenWidth) x = left - FrozenWidth;
            else if (right > x + ViewportWidth) x = right - ViewportWidth;
        }
        if (cell.Row > _sheet.FrozenRows)
        {
            if (top < y + FrozenHeight) y = top - FrozenHeight;
            else if (bottom > y + ViewportHeight) y = bottom - ViewportHeight;
        }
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
        if (inColumnHeader && !inRowHeader && BorderBefore(point.X, true) is { } borderColumn)
        {
            cell = new CellAddress(1, borderColumn);
            return GridHit.ColumnBorder;
        }
        if (inRowHeader && !inColumnHeader && BorderBefore(point.Y, false) is { } borderRow)
        {
            cell = new CellAddress(borderRow, 1);
            return GridHit.RowBorder;
        }
        var px = Math.Max(0, point.X - RowHeaderWidth);
        var py = Math.Max(0, point.Y - ColumnHeaderHeight);
        var column = _geometry.ColumnAt(px < FrozenWidth ? px : ScrollX + px);
        var row = _geometry.RowAt(py < FrozenHeight ? py : ScrollY + py);
        cell = new CellAddress(inColumnHeader ? 1 : row, inRowHeader ? 1 : column);
        if (inColumnHeader && inRowHeader) return GridHit.Corner;
        if (inColumnHeader) return GridHit.ColumnHeader;
        if (inRowHeader) return GridHit.RowHeader;
        return GridHit.Cell;
    }

    /// <summary>The column or row whose far edge is within a few pixels of <paramref name="position"/> (a header border you can drag), or null.</summary>
    private int? BorderBefore(double position, bool columns)
    {
        var offset = position - (columns ? RowHeaderWidth : ColumnHeaderHeight);
        if (offset < 0) return null;
        var frozen = columns ? FrozenWidth : FrozenHeight;
        var scroll = columns ? ScrollX : ScrollY;
        var at = offset < frozen ? offset : scroll + offset;
        var index = columns ? _geometry.ColumnAt(at) : _geometry.RowAt(at);
        for (var candidate = Math.Max(1, index - 1); candidate <= index; candidate++)
        {
            var edge = columns ? ScreenX(candidate) + _geometry.ColumnWidth(candidate) : ScreenY(candidate) + _geometry.RowHeight(candidate);
            var size = columns ? _geometry.ColumnWidth(candidate) : _geometry.RowHeight(candidate);
            if (size > 0 && Math.Abs(position - edge) <= 3) return candidate;
        }
        return null;
    }

    /// <summary>A pointer press: a cell selects it (Shift extends, Ctrl adds a range); a header selects its whole column or row; the corner selects everything.</summary>
    public void Press(Point point, bool shift = false, bool ctrl = false)
    {
        if (IsEditing && CanPoint && HitTest(point, out var pointed) == GridHit.Cell)
        {
            PointAt(pointed);
            _dragKind = GridHit.Cell;
            _dragAnchor = -1;
            return;
        }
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
            case GridHit.ColumnBorder:
            case GridHit.RowBorder:
                BeginResize(point, hit == GridHit.ColumnBorder, hit == GridHit.ColumnBorder ? cell.Column : cell.Row);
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
    public void Drag(Point point) => DragTo(point, false);

    private void DragTo(Point point, bool fromTimer)
    {
        if (!fromTimer) UpdateAutoScroll(point);
        if (_dragKind is GridHit.None or GridHit.Corner) return;
        if (_dragKind is GridHit.ColumnBorder or GridHit.RowBorder)
        {
            ResizeTo(point);
            return;
        }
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
            case GridHit.Cell when _dragAnchor == -1 && IsEditing:
                PointAt(_pointAnchor, cell);
                break;
            case GridHit.Cell:
                _dragExtending = true;
                try { Selection.Extend(cell); }
                finally { _dragExtending = false; }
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
            var x = ScreenX(range.LastColumn + 1);
            var y = ScreenY(range.LastRow + 1);
            if (x < RowHeaderWidth + 3 || y < ColumnHeaderHeight + 3 || x > Bounds.Width || y > Bounds.Height) return null;
            return new Rect(x - 4, y - 4, 8, 8);
        }
    }

    public void Release(bool ctrl = false)
    {
        var kind = _dragKind;
        _dragKind = GridHit.None;
        _autoScroll?.Stop();
        if (kind is GridHit.Cell or GridHit.ColumnHeader or GridHit.RowHeader && _painter is not null) PaintFormat();
        if (kind is GridHit.ColumnBorder or GridHit.RowBorder)
        {
            EndResize();
            return;
        }
        if (kind != GridHit.FillHandle) return;
        var target = FillPreview;
        FillPreview = null;
        if (target is { } t) FillTo(t, ctrl);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            PrepareContextMenu(e.GetPosition(this));
            return;
        }
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        e.Pointer.Capture(this);
        Press(e.GetPosition(this), e.KeyModifiers.HasFlag(KeyModifiers.Shift), e.KeyModifiers.HasFlag(KeyModifiers.Control));
        var hitAt = HitTest(e.GetPosition(this), out _);
        if (e.ClickCount == 2 && hitAt == GridHit.Cell) BeginEdit();
        else if (e.ClickCount == 2 && hitAt == GridHit.FillHandle) AutoFillDown();
        else if (e.ClickCount == 2 && hitAt is GridHit.ColumnBorder or GridHit.RowBorder) AutoFitBorder(hitAt == GridHit.ColumnBorder);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured == this) Drag(e.GetPosition(this));
        else
        {
            var over = HitTest(e.GetPosition(this), out var overCell);
            ToolTip.SetTip(this, over == GridHit.Cell && _sheet.Get(overCell) is { Value.Kind: CellValueKind.Error } ? Engine.MessageFor(_sheet, overCell) : null);
            Cursor = over == GridHit.ColumnBorder ? new Cursor(StandardCursorType.SizeWestEast)
                : over == GridHit.RowBorder ? new Cursor(StandardCursorType.SizeNorthSouth)
                : over == GridHit.FillHandle ? new Cursor(StandardCursorType.Cross) : null;
        }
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

    /// <summary>How a value is shown with no format (General).</summary>
    public static string DisplayText(CellValue value) => NumberFormat.Format(value, null).Text;

    /// <summary>How a cell is shown: its value in its number format.</summary>
    public string CellText(Cell cell) => NumberFormat.Format(cell.Value, _sheet.Owner.Styles[cell.Style].NumFmt).Text;

    private FormattedText Text(string text, double size, bool bold, IBrush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(Face.FontFamily, FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal), size, brush);

    private static readonly Dictionary<string, IBrush?> Brushes_ = [];

    private static IBrush? BrushFor(string? color)
    {
        if (string.IsNullOrEmpty(color)) return null;
        if (Brushes_.TryGetValue(color, out var known)) return known;
        var brush = Color.TryParse(color, out var c) ? new SolidColorBrush(c) : null;
        if (Brushes_.Count < 256) Brushes_[color] = brush;
        return brush;
    }

    private CellStyle StyleAt(CellAddress a, Cell? cell)
    {
        var index = cell?.Style ?? 0;
        if (cell is null)
        {
            if (_sheet.Columns.TryGetValue(a.Column, out var column) && column.Style != 0) index = column.Style;
            else if (_sheet.Rows.TryGetValue(a.Row, out var row)) index = row.Style;
        }
        return _sheet.Owner.Styles[index];
    }

    /// <summary>Fill, text and borders of one cell at a place on screen.</summary>
    private void DrawCellFull(DrawingContext context, int row, int column, double x, double y, double w, double h, int lastVisibleColumn, IBrush ink)
    {
        var address = new CellAddress(row, column);
        var cell = _sheet.Get(address);
        var style = StyleAt(address, cell);
        if (cell is null && style.Fill is null && style.GetBorder("top") is null && style.GetBorder("bottom") is null && style.GetBorder("left") is null && style.GetBorder("right") is null) return;
        if (BrushFor(style.Fill) is { } fill) context.FillRectangle(fill, new Rect(x, y, w, h));
        if (cell is not null && !cell.Value.IsEmpty) DrawCell(context, cell.Value, style, x, y, w, h, column, row, lastVisibleColumn, ink);
        foreach (var (side, from, to) in new[] { ("top", new Point(x, y), new Point(x + w, y)), ("bottom", new Point(x, y + h), new Point(x + w, y + h)), ("left", new Point(x, y), new Point(x, y + h)), ("right", new Point(x + w, y), new Point(x + w, y + h)) })
            if (style.GetBorder(side) is { } weight) context.DrawLine(new Pen(ink, weight == "thick" ? 2.5 : 1), from, to);
    }

    public override void Render(DrawingContext context)
    {
        var back = Colours.Back;
        var ink = Colours.Ink;
        context.FillRectangle(back, new Rect(Bounds.Size));
        if (Bounds.Width <= RowHeaderWidth || Bounds.Height <= ColumnHeaderHeight) return;

        var visible = VisibleRange;
        double X(int column) => ScreenX(column);
        double Y(int row) => ScreenY(row);
        var frozenColumns = _sheet.FrozenColumns;
        var frozenRows = _sheet.FrozenRows;
        var bodyLeft = RowHeaderWidth;
        var bodyTop = ColumnHeaderHeight;
        var scrollLeft = bodyLeft + FrozenWidth;
        var scrollTop = bodyTop + FrozenHeight;

        using (context.PushClip(new Rect(RowHeaderWidth, ColumnHeaderHeight, Bounds.Width - RowHeaderWidth, Bounds.Height - ColumnHeaderHeight)))
        {
            var columnBands = new List<(int First, int Last, double Left, double Right)>();
            if (frozenColumns > 0) columnBands.Add((1, frozenColumns, bodyLeft, scrollLeft));
            columnBands.Add((visible.FirstColumn, visible.LastColumn, scrollLeft, Bounds.Width));
            var rowBands = new List<(int First, int Last, double Top, double Bottom)>();
            if (frozenRows > 0) rowBands.Add((1, frozenRows, bodyTop, scrollTop));
            rowBands.Add((visible.FirstRow, visible.LastRow, scrollTop, Bounds.Height));
            foreach (var rowBand in rowBands)
                foreach (var columnBand in columnBands)
                    using (context.PushClip(new Rect(columnBand.Left, rowBand.Top, Math.Max(0, columnBand.Right - columnBand.Left), Math.Max(0, rowBand.Bottom - rowBand.Top))))
                        DrawBand(context, rowBand.First, rowBand.Last, columnBand.First, columnBand.Last, ink);
            if (frozenColumns > 0) context.DrawLine(FreezePen, new Point(scrollLeft, bodyTop), new Point(scrollLeft, Bounds.Height));
            if (frozenRows > 0) context.DrawLine(FreezePen, new Point(bodyLeft, scrollTop), new Point(Bounds.Width, scrollTop));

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
                context.DrawRectangle(null, new Pen(ink, 1, new DashStyle([3, 3], 0)), RangeRect(span));
            }
            var colour = 0;
            foreach (var reference in EditedReferences())
                context.DrawRectangle(null, new Pen(ReferenceColours[colour++ % ReferenceColours.Length], 1.5, new DashStyle([3, 2], 0)), RangeRect(reference));
            var active = Selection.Active;
            var activeRect = new Rect(X(active.Column), Y(active.Row), _geometry.ColumnWidth(active.Column), _geometry.RowHeight(active.Row));
            context.FillRectangle(back, activeRect.Deflate(1));
            if (IsEditing) DrawEditor(context, activeRect, ink);
            else DrawCellFull(context, active.Row, active.Column, activeRect.X, activeRect.Y, activeRect.Width, activeRect.Height, visible.LastColumn, ink);
            context.DrawRectangle(null, new Pen(Accent, 2), activeRect);
            if (FillHandleRect is { } handle) context.DrawRectangle(Accent, new Pen(Colours.Back, 1), handle.Deflate(1));
        }

        DrawHeaders(context, visible);
    }

    private static readonly IBrush[] ReferenceColours =
        [Brushes.RoyalBlue, Brushes.Crimson, Brushes.SeaGreen, Brushes.DarkOrange, Brushes.MediumOrchid, Brushes.Teal];

    private static readonly IPen FreezePen = new Pen(new SolidColorBrush(Color.FromRgb(0x80, 0x86, 0x8B)), 2);

    private void DrawBand(DrawingContext context, int firstRow, int lastRow, int firstColumn, int lastColumn, IBrush ink)
    {
        for (var c = firstColumn; c <= lastColumn; c++)
        {
            var w = _geometry.ColumnWidth(c);
            if (w <= 0) continue;
            var x = ScreenX(c);
            if (ShowGridlines) context.DrawLine(Colours.Grid, new Point(x + w, ColumnHeaderHeight), new Point(x + w, Bounds.Height));
        }
        for (var r = firstRow; r <= lastRow; r++)
        {
            var h = _geometry.RowHeight(r);
            if (h <= 0) continue;
            var y = ScreenY(r);
            if (ShowGridlines) context.DrawLine(Colours.Grid, new Point(RowHeaderWidth, y + h), new Point(Bounds.Width, y + h));
            for (var c = firstColumn; c <= lastColumn; c++)
            {
                var w = _geometry.ColumnWidth(c);
                if (w <= 0) continue;
                DrawCellFull(context, r, c, ScreenX(c), y, w, h, lastColumn, ink);
            }
        }
    }

    private void DrawEditor(DrawingContext context, Rect cell, IBrush ink)
    {
        var text = Text(EditText, 12, false, ink);
        var box = new Rect(cell.X, cell.Y, Math.Max(cell.Width, text.Width + 10), Math.Max(cell.Height, text.Height + 4));
        context.FillRectangle(Colours.Back, box);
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
        var left = ScreenX(range.FirstColumn);
        var right = ScreenX(range.LastColumn + 1);
        var top = ScreenY(range.FirstRow);
        var bottom = ScreenY(range.LastRow + 1);
        // Whole-grid ranges are far bigger than the screen; keep the numbers sane for the renderer.
        return new Rect(new Point(Math.Max(left, -10), Math.Max(top, -10)), new Point(Math.Min(right, Bounds.Width + 10), Math.Min(bottom, Bounds.Height + 10)));
    }

    private void DrawCell(DrawingContext context, CellValue value, CellStyle style, double x, double y, double w, double h, int column, int row, int lastVisibleColumn, IBrush ink)
    {
        var shown = NumberFormat.Format(value, style.NumFmt);
        var brush = value.Kind == CellValueKind.Error ? Brushes.Firebrick
            : BrushFor(shown.Color is { } named ? named : style.Color) ?? ink;
        var size = style.Size is { } points ? points * 12 / 11 : 12;
        var padded = w - 6;
        var typeface = new Typeface(Face.FontFamily, style.Italic ? FontStyle.Italic : FontStyle.Normal, style.Bold ? FontWeight.Bold : FontWeight.Normal);
        var formatted = new FormattedText(shown.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush);
        if (style.Underline || style.Strike)
        {
            var decorations = new TextDecorationCollection();
            if (style.Underline) decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline });
            if (style.Strike) decorations.Add(new TextDecoration { Location = TextDecorationLocation.Strikethrough });
            formatted.SetTextDecorations(decorations);
        }
        var numeric = value.Kind == CellValueKind.Number;
        var align = style.Align is "left" or "center" or "right" ? style.Align : numeric ? "right" : value.Kind == CellValueKind.Boolean ? "center" : "left";
        if (style.Wrap && !numeric)
        {
            formatted.MaxTextWidth = Math.Max(1, padded);
            formatted.MaxTextHeight = Math.Max(1, h);
        }
        else if (numeric && formatted.Width > padded)
        {
            formatted = new FormattedText("####", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush);
        }
        var room = padded;
        var flows = !numeric && !style.Wrap && align == "left" && value.Kind != CellValueKind.Boolean;
        if (flows)
        {
            // Long text flows into the empty cells to its right.
            for (var c = column + 1; c <= lastVisibleColumn + 1 && room < formatted.Width; c++)
            {
                if (_sheet.Get(new CellAddress(row, c)) is { } next && !next.Value.IsEmpty) break;
                room += _geometry.ColumnWidth(c);
            }
        }
        var indent = (style.Indent ?? 0) * 9;
        var clip = new Rect(x + 1, y, Math.Min(room + 4, Math.Max(w, formatted.Width + 6)), h);
        var left = align switch
        {
            "right" => x + w - 3 - formatted.Width,
            "center" => x + (w - formatted.Width) / 2,
            _ => x + 3 + indent,
        };
        var top = style.VAlign switch
        {
            "top" => y + 2,
            "bottom" => y + h - formatted.Height - 2,
            _ => y + (h - formatted.Height) / 2,
        };
        using (context.PushClip(clip))
            context.DrawText(formatted, new Point(left, top));
    }

    private void DrawHeaders(DrawingContext context, CellRange visible)
    {
        var headerInk = Colours.HeaderInk;
        context.FillRectangle(Colours.Header, new Rect(0, 0, Bounds.Width, ColumnHeaderHeight));
        context.FillRectangle(Colours.Header, new Rect(0, 0, RowHeaderWidth, Bounds.Height));
        foreach (var c in Enumerable.Range(1, _sheet.FrozenColumns).Concat(Enumerable.Range(visible.FirstColumn, visible.LastColumn - visible.FirstColumn + 1)))
        {
            var w = _geometry.ColumnWidth(c);
            if (w <= 0) continue;
            var x = ScreenX(c);
            var selected = Selection.Ranges.Any(r => c >= r.FirstColumn && c <= r.LastColumn);
            if (selected) context.FillRectangle(Colours.HeaderActive, new Rect(x, 0, w, ColumnHeaderHeight));
            context.DrawLine(Colours.HeaderLine, new Point(x + w, 0), new Point(x + w, ColumnHeaderHeight));
            var t = Text(CellAddress.ColumnName(c), 11, selected, headerInk);
            context.DrawText(t, new Point(x + (w - t.Width) / 2, (ColumnHeaderHeight - t.Height) / 2));
        }
        foreach (var r in Enumerable.Range(1, _sheet.FrozenRows).Concat(Enumerable.Range(visible.FirstRow, visible.LastRow - visible.FirstRow + 1)))
        {
            var h = _geometry.RowHeight(r);
            if (h <= 0) continue;
            var y = ScreenY(r);
            var selected = Selection.Ranges.Any(g => r >= g.FirstRow && r <= g.LastRow);
            if (selected) context.FillRectangle(Colours.HeaderActive, new Rect(0, y, RowHeaderWidth, h));
            context.DrawLine(Colours.HeaderLine, new Point(0, y + h), new Point(RowHeaderWidth, y + h));
            var t = Text(r.ToString(CultureInfo.InvariantCulture), 11, selected, headerInk);
            context.DrawText(t, new Point((RowHeaderWidth - t.Width) / 2, y + (h - t.Height) / 2));
        }
        context.DrawLine(Colours.HeaderLine, new Point(0, ColumnHeaderHeight), new Point(Bounds.Width, ColumnHeaderHeight));
        context.DrawLine(Colours.HeaderLine, new Point(RowHeaderWidth, 0), new Point(RowHeaderWidth, Bounds.Height));
    }
}
