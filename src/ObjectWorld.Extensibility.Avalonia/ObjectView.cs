using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensibility.Avalonia;

/// <summary>
/// Base for the Avalonia projection of one visual world object. Views hold no world state:
/// <see cref="Apply"/> pushes a snapshot in, and design-mode input becomes runtime commands.
/// </summary>
public abstract class ObjectView : Border, IDisposable
{
    private const double MinSize = 8;
    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.FromRgb(0x2F, 0x80, 0xED));

    private readonly Grid _layers = new();
    private readonly Border _resizeThumb;
    private GeometryEditSession? _session;
    private Point _pointerStart;
    private (double X, double Y) _valueStart;

    protected ObjectView(IRenderContext context, ObjectId id)
    {
        Context = context;
        Id = id;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(2);
        BorderBrush = Brushes.Transparent;
        Child = _layers;

        _resizeThumb = new Border
        {
            Width = 10,
            Height = 10,
            Background = SelectionBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = new Cursor(StandardCursorType.BottomRightCorner),
            IsVisible = false,
            ZIndex = 1,
        };
        _resizeThumb.PointerPressed += OnResizePressed;
        _resizeThumb.PointerMoved += OnPointerMovedDuringEdit;
        _resizeThumb.PointerReleased += OnPointerReleasedDuringEdit;
        _layers.Children.Add(_resizeThumb);

        PointerPressed += OnMovePressed;
        PointerMoved += OnPointerMovedDuringEdit;
        PointerReleased += OnPointerReleasedDuringEdit;
        Context.PropertyChanged += OnContextPropertyChanged;
    }

    public ObjectId Id { get; }
    protected IRenderContext Context { get; }

    /// <summary>Canvas hosting child object views, for containers such as panels.</summary>
    public virtual Canvas? ChildHost => null;

    /// <summary>
    /// The part of the view that receives input in interact mode. In design mode it is not hit-testable,
    /// so pointer input selects and drags the object instead of, say, clicking a button.
    /// </summary>
    protected virtual Control? InteractiveContent => null;

    public bool IsDisposed { get; private set; }

    protected void SetContent(Control content) => _layers.Children.Insert(0, content);

    /// <summary>How the container lays this object out (Spec 9): its dock, stored geometry and margin.</summary>
    public DockChild DockInfo { get; private set; } = new(DockModes.None, 0, 0, 120, 40);

    /// <summary>The Tabs page the object is on (its <c>tab</c>), used to dock each page separately.</summary>
    public long Page { get; private set; }

    /// <summary>True while <see cref="DockInfo"/> docks the object; its container's <see cref="DockHost"/> places it.</summary>
    public bool IsDocked => DockLayout.IsDocked(DockInfo.Dock);

    public void Apply(ObjectSnapshot snapshot)
    {
        // Placeholders for unknown types may lack geometry (or store it oddly); fall back to defaults.
        DockInfo = new DockChild(
            snapshot.Properties.TryGetValue(PropertyKeys.Dock, out var dock) && dock is StringValue ? dock.AsString() : DockModes.None,
            Geometry(snapshot, PropertyKeys.X, 0), Geometry(snapshot, PropertyKeys.Y, 0),
            Geometry(snapshot, PropertyKeys.Width, 120), Geometry(snapshot, PropertyKeys.Height, 40),
            Geometry(snapshot, PropertyKeys.Margin, 0));
        Page = snapshot.Properties.TryGetValue(PropertyKeys.Tab, out var tab) && tab is IntValue page ? page.Value : 0;
        if (!IsDocked)
            Place(new DockRect(DockInfo.X, DockInfo.Y, DockInfo.Width, DockInfo.Height));
        Update(snapshot);
        UpdateChrome();
    }

    /// <summary>Puts the view at <paramref name="bounds"/> in its container; for docked objects this is the view's own state only.</summary>
    internal void Place(DockRect bounds)
    {
        Canvas.SetLeft(this, bounds.X);
        Canvas.SetTop(this, bounds.Y);
        Width = Math.Max(0, bounds.Width);
        Height = Math.Max(0, bounds.Height);
        ActualBounds = bounds;
    }

    /// <summary>Where the object is shown in its container: the docked bounds, or the stored geometry.</summary>
    public DockRect ActualBounds { get; private set; }

    /// <summary>Docked after an object that fills the container, so it gets no space (Spec 9 §3).</summary>
    public bool NoRoom { get; internal set; }

    private static double Geometry(ObjectSnapshot snapshot, string key, double fallback) =>
        snapshot.Properties.TryGetValue(key, out var value) && value.Kind is ValueKind.Double or ValueKind.Int
            ? value.AsDouble()
            : fallback;

    protected abstract void Update(ObjectSnapshot snapshot);

    private void OnContextPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IRenderContext.SelectedId) or nameof(IRenderContext.Mode))
            UpdateChrome();
    }

    private void UpdateChrome()
    {
        var design = Context.Mode == CanvasMode.Design;
        var selected = Context.SelectedId == Id;
        BorderBrush = selected && design ? SelectionBrush : Brushes.Transparent;
        _resizeThumb.IsVisible = selected && design;
        Cursor = design ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
        if (InteractiveContent is { } interactive)
        {
            interactive.IsHitTestVisible = !design;
            interactive.Focusable = !design;
        }
    }

    // ---- Design-mode move and resize ----

    private void OnMovePressed(object? sender, PointerPressedEventArgs e) =>
        BeginEdit(e, this, GeometryEditSession.Move(Context.World, Id, Context.Run), PropertyKeys.X, PropertyKeys.Y);

    private void OnResizePressed(object? sender, PointerPressedEventArgs e) =>
        BeginEdit(e, _resizeThumb, GeometryEditSession.Resize(Context.World, Id, Context.Run), PropertyKeys.Width, PropertyKeys.Height);

    private void BeginEdit(PointerPressedEventArgs e, IInputElement captureTarget, GeometryEditSession session, string firstKey, string secondKey)
    {
        if (Context.Mode != CanvasMode.Design || Parent is not Visual container ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        Context.SelectedId = Id;
        e.Handled = true;
        var snapshot = Context.World.GetSnapshot(Id);
        if (Context.World.Types.Get(snapshot.TypeKey).IsPlaceholder)
            return; // Unknown types are read-only: selectable, not movable.
        _session = session;
        _pointerStart = e.GetPosition(container);
        _valueStart = (snapshot.GetProperty(firstKey).AsDouble(), snapshot.GetProperty(secondKey).AsDouble());
        e.Pointer.Capture(captureTarget);
        e.Handled = true;
    }

    private void OnPointerMovedDuringEdit(object? sender, PointerEventArgs e)
    {
        if (_session is null || Parent is not Visual container)
            return;
        var delta = e.GetPosition(container) - _pointerStart;
        var min = sender == _resizeThumb ? MinSize : 0;
        _session.Update(Math.Max(min, _valueStart.X + delta.X), Math.Max(min, _valueStart.Y + delta.Y));
        e.Handled = true;
    }

    private void OnPointerReleasedDuringEdit(object? sender, PointerReleasedEventArgs e)
    {
        if (_session is null)
            return;
        _session.Complete();
        if (_session.LastResult is { Succeeded: false, Error: { } error })
            Context.ReportError(error, Id);
        _session = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    public virtual void Dispose()
    {
        if (IsDisposed)
            return;
        IsDisposed = true;
        Context.PropertyChanged -= OnContextPropertyChanged;
    }
}
