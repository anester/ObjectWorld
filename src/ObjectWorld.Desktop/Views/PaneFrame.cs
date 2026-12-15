using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// The window's working area (spec 1 §3): left pane, canvas and inspector side by side, the developer
/// pane underneath. Splitters resize; every pane has a collapse button; a collapsed side pane leaves a
/// thin strip that reopens it. Sizes come from and go back to <see cref="PaneLayoutViewModel"/>.
/// </summary>
public sealed class PaneFrame : Grid
{
    public const double StripWidth = 26;
    private const double SplitterSize = 5;
    private const double MinCanvasWidth = 240;

    private readonly PaneLayoutViewModel _layout;
    private readonly Grid _center = new() { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto") };
    private readonly GridSplitter _leftSplitter = new() { ResizeDirection = GridResizeDirection.Columns, Width = SplitterSize, Background = Brushes.Transparent };
    private readonly GridSplitter _inspectorSplitter = new() { ResizeDirection = GridResizeDirection.Columns, Width = SplitterSize, Background = Brushes.Transparent };
    private readonly GridSplitter _helpSplitter = new() { ResizeDirection = GridResizeDirection.Columns, Width = SplitterSize, Background = Brushes.Transparent };
    private readonly GridSplitter _developerSplitter = new() { ResizeDirection = GridResizeDirection.Rows, Height = SplitterSize, Background = Brushes.Transparent };

    public PaneFrame(PaneLayoutViewModel layout, Control left, Control canvas, Control inspector, Control developer, Control? help = null)
    {
        _layout = layout;
        HelpPane = Pane("Help", "ChevronRight", "Close help", layout.ToggleHelp, help ?? new Panel());
        LeftPane = Pane("Explorer & tools", "ChevronLeft", "Collapse (Ctrl+1 or Ctrl+2)", layout.ToggleLeft, left);
        InspectorPane = Pane("Inspector", "ChevronRight", "Collapse (Ctrl+3)", layout.ToggleInspector, inspector);
        DeveloperPane = new Border { Child = developer, BorderBrush = Divider, BorderThickness = new Thickness(0, 1, 0, 0) };
        LeftStrip = Strip("Explorer", layout.ToggleLeft, "Show the explorer and tools (Ctrl+1 or Ctrl+2)");
        InspectorStrip = Strip("Inspector", layout.ToggleInspector, "Show the inspector (Ctrl+3)");

        RowDefinitions = new RowDefinitions("*,Auto,Auto");
        _center.ColumnDefinitions[2].MinWidth = 120;
        Place(_center, LeftPane, 0);
        Place(_center, LeftStrip, 0);
        Place(_center, _leftSplitter, 1);
        Place(_center, canvas, 2);
        Place(_center, _inspectorSplitter, 3);
        Place(_center, InspectorPane, 4);
        Place(_center, InspectorStrip, 4);
        Place(_center, _helpSplitter, 5);
        Place(_center, HelpPane, 6);
        Children.Add(_center);
        SetRow(_developerSplitter, 1);
        SetRow(DeveloperPane, 2);
        Children.Add(_developerSplitter);
        Children.Add(DeveloperPane);

        _leftSplitter.DragCompleted += (_, _) => _layout.ResizeLeft(_center.ColumnDefinitions[0].ActualWidth);
        _inspectorSplitter.DragCompleted += (_, _) => _layout.ResizeInspector(_center.ColumnDefinitions[4].ActualWidth);
        _helpSplitter.DragCompleted += (_, _) => _layout.ResizeHelp(_center.ColumnDefinitions[6].ActualWidth);
        _developerSplitter.DragCompleted += (_, _) => _layout.ResizeDeveloper(RowDefinitions[2].ActualHeight);
        _layout.PropertyChanged += (_, _) => Apply();
        SizeChanged += (_, _) => Apply();
        Apply();
    }

    private static readonly IBrush Divider = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));

    public Control LeftPane { get; }
    public Control InspectorPane { get; }
    public Control DeveloperPane { get; }

    /// <summary>The help pane (Spec 5 §5), right of the inspector; hidden until asked for, with no strip.</summary>
    public Control HelpPane { get; }
    public Control LeftStrip { get; }
    public Control InspectorStrip { get; }

    /// <summary>Current widths of the side columns and the developer row, for tests.</summary>
    public double HelpWidth => _center.ColumnDefinitions[6].Width.Value;

    public (double Left, double Inspector, double Developer) Sizes =>
        (_center.ColumnDefinitions[0].Width.Value, _center.ColumnDefinitions[4].Width.Value, RowDefinitions[2].Height.Value);

    /// <summary>
    /// Run mode (Spec 3): only the canvas, with every pane, strip and splitter hidden. The saved pane
    /// layout is untouched, so turning it off brings the panes back as they were.
    /// </summary>
    public bool CanvasOnly
    {
        get => _canvasOnly;
        set
        {
            _canvasOnly = value;
            Apply();
        }
    }

    private bool _canvasOnly;

    private void Apply()
    {
        if (_canvasOnly)
        {
            foreach (var control in new Control[] { LeftPane, LeftStrip, _leftSplitter, InspectorPane, InspectorStrip, _inspectorSplitter, HelpPane, _helpSplitter, DeveloperPane, _developerSplitter })
                control.IsVisible = false;
            foreach (var column in new[] { 0, 1, 3, 4, 5, 6 })
                _center.ColumnDefinitions[column].Width = new GridLength(0);
            RowDefinitions[1].Height = RowDefinitions[2].Height = new GridLength(0);
            return;
        }
        var (left, inspector) = _layout.FitSidePanes(Bounds.Width > 0 ? Bounds.Width : double.MaxValue, MinCanvasWidth);
        SetSide(0, 1, LeftPane, LeftStrip, _leftSplitter, _layout.LeftCollapsed, left);
        SetSide(4, 3, InspectorPane, InspectorStrip, _inspectorSplitter, _layout.InspectorCollapsed, inspector);

        var helpOpen = !_layout.HelpCollapsed;
        HelpPane.IsVisible = _helpSplitter.IsVisible = helpOpen;
        // The help pane gives way to the canvas on a narrow window, but never below its minimum.
        var room = Bounds.Width > 0 ? Bounds.Width - _center.ColumnDefinitions[0].Width.Value - _center.ColumnDefinitions[4].Width.Value - MinCanvasWidth : double.MaxValue;
        _center.ColumnDefinitions[5].Width = new GridLength(helpOpen ? SplitterSize : 0);
        _center.ColumnDefinitions[6].Width = new GridLength(helpOpen ? Math.Max(PaneLayoutViewModel.MinSideWidth, Math.Min(_layout.HelpWidth, room)) : 0);

        var developerOpen = !_layout.DeveloperCollapsed;
        DeveloperPane.IsVisible = developerOpen;
        _developerSplitter.IsVisible = developerOpen;
        // Leave the canvas some room however tall the saved pane is.
        var maxDeveloper = Bounds.Height > 0 ? Math.Max(PaneLayoutViewModel.MinDeveloperHeight, Bounds.Height - 160) : double.MaxValue;
        RowDefinitions[1].Height = new GridLength(developerOpen ? SplitterSize : 0);
        RowDefinitions[2].Height = new GridLength(developerOpen ? Math.Min(_layout.DeveloperHeight, maxDeveloper) : 0);
    }

    private void SetSide(int column, int splitterColumn, Control pane, Control strip, GridSplitter splitter, bool collapsed, double width)
    {
        pane.IsVisible = !collapsed;
        strip.IsVisible = collapsed;
        splitter.IsVisible = !collapsed;
        _center.ColumnDefinitions[column].Width = new GridLength(collapsed ? StripWidth : width);
        _center.ColumnDefinitions[splitterColumn].Width = new GridLength(collapsed ? 0 : SplitterSize);
    }

    private static void Place(Grid grid, Control control, int column)
    {
        SetColumn(control, column);
        grid.Children.Add(control);
    }

    /// <summary>A pane with a header row: title on the left, collapse button on the right.</summary>
    private static Control Pane(string title, string icon, string tip, Action collapse, Control content)
    {
        var button = CollapseButton(icon, tip, collapse);
        var header = new DockPanel
        {
            Margin = new Thickness(8, 4, 4, 2),
            Children =
            {
                Docked(button, Dock.Right),
                new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        DockPanel.SetDock(header, Dock.Top);
        content.Margin = new Thickness(8, 0, 8, 8);
        return new DockPanel { Children = { header, content } };
    }

    public static Button CollapseButton(string icon, string tip, Action collapse)
    {
        var button = new Button
        {
            Content = Icons.Create(icon, 14),
            Tag = icon,
            Padding = new Thickness(6, 0),
            MinHeight = 22,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => collapse();
        return button;
    }

    /// <summary>The thin strip a collapsed side pane leaves behind; its name reads top to bottom.</summary>
    private static Control Strip(string title, Action expand, string tip)
    {
        var button = new Button
        {
            Content = new LayoutTransformControl
            {
                LayoutTransform = new RotateTransform(90),
                Child = new TextBlock { Text = title, FontSize = 12, Foreground = Brushes.Gray },
            },
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(2, 10),
        };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => expand();
        return button;
    }

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }
}
