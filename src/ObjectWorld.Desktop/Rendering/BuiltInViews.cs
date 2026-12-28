using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Desktop.Rendering;

public sealed class LabelView : ObjectView
{
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };

    public LabelView(IRenderContext context, ObjectId id) : base(context, id) => SetContent(_text);

    public string DisplayedText => _text.Text ?? "";

    protected override void Update(ObjectSnapshot snapshot)
    {
        _text.Text = snapshot.GetProperty(PropertyKeys.Text).AsString();
        ControlViews.SetBrush(_text, TextBlock.ForegroundProperty, snapshot, PropertyKeys.Color);
        ControlViews.SetBrush(_text, TextBlock.BackgroundProperty, snapshot, PropertyKeys.Background);
        _text.FontSize = snapshot.GetProperty(PropertyKeys.FontSize).AsDouble();
    }
}

public sealed class ButtonView : ObjectView
{
    private readonly Button _button = new()
    {
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
    };

    public ButtonView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _button.Click += (_, _) => Click();
        SetContent(_button);
    }

    protected override Control InteractiveContent => _button;

    public string DisplayedText => _button.Content as string ?? "";

    /// <summary>Fires the Click slot; only reachable in interact mode because the button is not hit-testable in design mode.</summary>
    public void Click()
    {
        if (Context.Mode == CanvasMode.Interact && _button.IsEnabled)
            Context.RaiseObjectEvent(Id, SlotNames.Click);
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _button.Content = snapshot.GetProperty(PropertyKeys.Text).AsString();
        ControlViews.SetBrush(_button, Button.ForegroundProperty, snapshot, PropertyKeys.Color);
        ControlViews.SetBrush(_button, Button.BackgroundProperty, snapshot, PropertyKeys.Background);
    }
}

/// <summary>Helpers shared by the built-in control views.</summary>
public static class ControlViews
{
    /// <summary>The brush for a colour name or #RRGGBB; null for empty or unknown text.</summary>
    public static IBrush? Brush(string text) =>
        Color.TryParse(text.Trim(), out var color) ? new SolidColorBrush(color) : null;

    /// <summary>Applies an object's colour property to a control, or leaves the theme's colour.</summary>
    public static void SetBrush(Control control, Avalonia.AvaloniaProperty property, ObjectSnapshot snapshot, string key)
    {
        if (snapshot.Properties.TryGetValue(key, out var value) && Brush(value.AsString()) is { } brush)
            control.SetValue(property, brush);
        else
            control.ClearValue(property);
    }

    /// <summary>
    /// Gives a control the automation name screen readers and UI Automation checks use: its visible
    /// text or label when it has one, otherwise the object's name.
    /// </summary>
    public static void SetAutomationName(Control control, string? text, ObjectSnapshot snapshot) =>
        Avalonia.Automation.AutomationProperties.SetName(control,
            !string.IsNullOrWhiteSpace(text) ? text : snapshot.Name ?? snapshot.TypeKey);

    /// <summary>The status palette: blue for normal, amber for warning, red for error.</summary>
    public static IBrush StatusBrush(string state) => state.ToLowerInvariant() switch
    {
        ProgressStates.Warning => WarningBrush,
        ProgressStates.Error => ErrorBrush,
        _ => NormalBrush,
    };

    public static readonly IBrush NormalBrush = new SolidColorBrush(Color.FromRgb(0x2F, 0x80, 0xED));
    public static readonly IBrush WarningBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xA3, 0x17));
    public static readonly IBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));

    /// <summary>Rounds to a whole number of steps above <paramref name="min"/>, kept within the range.</summary>
    public static double Snap(double value, double min, double max, double step) =>
        step > 0 ? Math.Clamp(min + Math.Round((value - min) / step) * step, min, max) : Math.Clamp(value, min, max);
}

/// <summary>
/// A number entry with up/down buttons. A value the user enters or spins to is rounded to
/// <c>decimals</c>, stored, and raised as Changed; text that is not a number reverts on focus loss.
/// </summary>
public sealed class NumberBoxView : ObjectView
{
    private readonly NumericUpDown _box = new()
    {
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
        ClipValueToMinMax = true,
    };
    private double _stored;
    private int _decimals;
    private bool _applying;

    public NumberBoxView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _box.ValueChanged += (_, _) => OnUserChange();
        _box.LostFocus += (_, _) => { if (_box.Value is null) Reapply(); };
        SetContent(_box);
    }

    protected override Control InteractiveContent => _box;

    public double? DisplayedValue => _box.Value is { } v ? (double)v : null;
    public string DisplayedText => _box.Text ?? "";

    /// <summary>
    /// What typing a value and leaving the box does in interact mode: a number is stored (clamped to the
    /// range and rounded to <c>decimals</c>); anything else reverts to the stored value.
    /// </summary>
    public void EnterText(string text)
    {
        if (Context.Mode != CanvasMode.Interact)
            return;
        if (decimal.TryParse(text, System.Globalization.NumberStyles.Float, CultureInfo.CurrentCulture, out var parsed))
            _box.Value = Math.Clamp(parsed, _box.Minimum, _box.Maximum);
        else
            Reapply();
    }

    /// <summary>What the up (+1) and down (-1) buttons do in interact mode.</summary>
    public void Spin(int direction)
    {
        if (Context.Mode == CanvasMode.Interact)
            _box.Value = Math.Clamp((_box.Value ?? 0) + direction * _box.Increment, _box.Minimum, _box.Maximum);
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _stored = snapshot.GetProperty(PropertyKeys.Value).AsDouble();
        _decimals = (int)snapshot.GetProperty(PropertyKeys.Decimals).AsInt();
        _applying = true;
        try
        {
            _box.Minimum = (decimal)snapshot.GetProperty(PropertyKeys.Min).AsDouble();
            _box.Maximum = (decimal)snapshot.GetProperty(PropertyKeys.Max).AsDouble();
            _box.Increment = (decimal)snapshot.GetProperty(PropertyKeys.Step).AsDouble();
            _box.FormatString = "F" + _decimals.ToString(CultureInfo.InvariantCulture);
            _box.Value = (decimal)_stored;
        }
        finally { _applying = false; }
        ControlViews.SetAutomationName(_box, null, snapshot);
    }

    private void Reapply()
    {
        _applying = true;
        try
        {
            _box.Value = null;
            _box.Value = (decimal)_stored;
        }
        finally { _applying = false; }
    }

    private void OnUserChange()
    {
        if (_applying || IsDisposed || Context.Mode != CanvasMode.Interact || _box.Value is not { } entered)
            return;
        var value = Math.Round((double)entered, _decimals, MidpointRounding.AwayFromZero);
        if (value == _stored)
        {
            if ((double)entered != value)
                Reapply();
            return;
        }
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.Value, WorldValue.Of(value))).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.Changed, WorldValue.Of(value));
        else
            Reapply();
    }
}

/// <summary>
/// A slider snapping to <c>step</c>. While the user drags, only the shown value follows; releasing
/// stores it and raises Changed once. Clicks and keys that move it store and raise right away.
/// </summary>
public sealed class SliderView : ObjectView
{
    private readonly Slider _slider = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, IsSnapToTickEnabled = true };
    private readonly TextBlock _valueText = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), MinWidth = 32 };
    private readonly Grid _grid = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
    private double _stored;
    private bool _applying;
    private bool _dragging;

    public SliderView(IRenderContext context, ObjectId id) : base(context, id)
    {
        Grid.SetColumn(_valueText, 1);
        _grid.Children.Add(_slider);
        _grid.Children.Add(_valueText);
        _slider.ValueChanged += (_, _) => OnUserChange();
        _slider.AddHandler(Thumb.DragStartedEvent, (_, _) => BeginDrag());
        _slider.AddHandler(Thumb.DragCompletedEvent, (_, _) => EndDrag());
        SetContent(_grid);
    }

    protected override Control InteractiveContent => _grid;

    public double DisplayedValue => _slider.Value;
    public string DisplayedValueText => _valueText.IsVisible ? _valueText.Text ?? "" : "";

    public void BeginDrag()
    {
        if (Context.Mode == CanvasMode.Interact)
            _dragging = true;
    }

    /// <summary>Moves the slider as user input would, snapped to the step.</summary>
    public void MoveTo(double value)
    {
        if (Context.Mode == CanvasMode.Interact)
            _slider.Value = ControlViews.Snap(value, _slider.Minimum, _slider.Maximum, _slider.TickFrequency);
    }

    public void EndDrag()
    {
        if (!_dragging)
            return;
        _dragging = false;
        Commit();
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _stored = snapshot.GetProperty(PropertyKeys.Value).AsDouble();
        _applying = true;
        try
        {
            var step = snapshot.GetProperty(PropertyKeys.Step).AsDouble();
            _slider.Minimum = snapshot.GetProperty(PropertyKeys.Min).AsDouble();
            _slider.Maximum = snapshot.GetProperty(PropertyKeys.Max).AsDouble();
            _slider.TickFrequency = step;
            _slider.SmallChange = step;
            _slider.LargeChange = step * 10;
            if (!_dragging)
                _slider.Value = _stored;
            _valueText.IsVisible = snapshot.GetProperty(PropertyKeys.ShowValue).AsBool();
            ShowValue();
        }
        finally { _applying = false; }
        ControlViews.SetAutomationName(_slider, null, snapshot);
    }

    private void ShowValue() => _valueText.Text = _slider.Value.ToString("0.###", CultureInfo.CurrentCulture);

    private void OnUserChange()
    {
        ShowValue();
        if (_applying || IsDisposed || Context.Mode != CanvasMode.Interact || _dragging)
            return;
        Commit();
    }

    private void Commit()
    {
        var value = _slider.Value;
        if (IsDisposed || value == _stored)
            return;
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.Value, WorldValue.Of(value))).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.Changed, WorldValue.Of(value));
    }
}

/// <summary>
/// A date, or a date and time. Without <c>includeTime</c> the value is the picked date at 00:00 UTC, so
/// the same date shows everywhere; with it, date and time are shown and picked in local time and
/// stored in UTC. A user's pick in interact mode is stored and raised as Changed.
/// </summary>
public sealed class DatePickerView : ObjectView
{
    private readonly CalendarDatePicker _date = new()
    {
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
        IsTodayHighlighted = true,
    };
    private readonly TimePicker _time = new()
    {
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
        MinWidth = 0,
        Margin = new Thickness(4, 0, 0, 0),
    };
    private readonly Grid _host = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
    private DateTimeOffset? _stored;
    private bool _includeTime;
    private bool _applying;

    public DatePickerView(IRenderContext context, ObjectId id) : base(context, id)
    {
        Grid.SetColumn(_time, 1);
        _host.Children.Add(_date);
        _host.Children.Add(_time);
        // Property changes rather than SelectedDateChanged, which needs the control's template applied.
        _date.PropertyChanged += (_, e) => { if (e.Property == CalendarDatePicker.SelectedDateProperty) OnUserChange(); };
        _time.PropertyChanged += (_, e) => { if (e.Property == TimePicker.SelectedTimeProperty) OnUserChange(); };
        SetContent(_host);
    }

    protected override Control InteractiveContent => _host;

    public DateTime? DisplayedDate => _date.SelectedDate;
    public TimeSpan? DisplayedTime => _time.IsVisible ? _time.SelectedTime : null;
    public bool ShowsTime => _time.IsVisible;

    /// <summary>What picking a date (null clears it) does in interact mode.</summary>
    public void PickDate(DateTime? date)
    {
        if (Context.Mode == CanvasMode.Interact)
            _date.SelectedDate = date?.Date;
    }

    /// <summary>What picking a time of day does in interact mode, when the time is shown.</summary>
    public void PickTime(TimeSpan? time)
    {
        if (Context.Mode == CanvasMode.Interact && _time.IsVisible)
            _time.SelectedTime = time;
    }

    /// <summary>The value a picked date and time stand for: see the class summary.</summary>
    public static DateTimeOffset? Compose(DateTime? date, TimeSpan? time, bool includeTime) =>
        date is not { } d ? null
        : includeTime ? new DateTimeOffset(DateTime.SpecifyKind(d.Date + (time ?? TimeSpan.Zero), DateTimeKind.Local)).ToUniversalTime()
        : new DateTimeOffset(d.Date, TimeSpan.Zero);

    protected override void Update(ObjectSnapshot snapshot)
    {
        _stored = snapshot.GetProperty(PropertyKeys.Value) is DateTimeValue t ? t.Value : null;
        _includeTime = snapshot.GetProperty(PropertyKeys.IncludeTime).AsBool();
        Reapply();
        ControlViews.SetAutomationName(_date, null, snapshot);
        Avalonia.Automation.AutomationProperties.SetName(_time, Avalonia.Automation.AutomationProperties.GetName(_date) + " time");
    }

    private void Reapply()
    {
        _applying = true;
        try
        {
            _time.IsVisible = _includeTime;
            if (_stored is not { } value)
            {
                _date.SelectedDate = null;
                _time.SelectedTime = null;
            }
            else if (_includeTime)
            {
                var local = value.ToLocalTime();
                _date.SelectedDate = local.Date;
                _time.SelectedTime = local.TimeOfDay;
            }
            else
            {
                _date.SelectedDate = value.UtcDateTime.Date;
                _time.SelectedTime = null;
            }
        }
        finally { _applying = false; }
    }

    private void OnUserChange()
    {
        if (_applying || IsDisposed)
            return;
        if (Context.Mode != CanvasMode.Interact)
        {
            Reapply();
            return;
        }
        var value = Compose(_date.SelectedDate, _time.SelectedTime, _includeTime);
        if (value == _stored)
            return;
        var stored = value is { } v ? WorldValue.Of(v) : WorldValue.Null;
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.Value, stored)).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.Changed, stored);
        else
            Reapply();
    }
}

/// <summary>
/// A picture in the world's files, or a local image file. Relative paths resolve against the world file's folder; a missing or unreadable
/// file shows a placeholder naming the problem. Clicking it in interact mode raises Click.
/// </summary>
public sealed class ImageView : ObjectView
{
    private readonly Image _image = new();
    private readonly TextBlock _placeholder = new()
    {
        Foreground = Brushes.Gray,
        TextWrapping = TextWrapping.Wrap,
        TextAlignment = TextAlignment.Center,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Margin = new Thickness(4),
    };
    private readonly Border _host = new() { Background = Brushes.Transparent };
    private string? _loadedPath;
    private ObjectId? _fileId;
    private string? _fileStamp;
    private readonly ReferencedFile _worldFile;
    private bool _showsWorldFile;
    private int _loads;

    public ImageView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _worldFile = new ReferencedFile(context, LoadWorldFile);
        Context.World.Changed += OnWorldChanged;
        _host.Child = new Grid { Children = { _image, _placeholder } };
        _host.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left)
                Click();
        };
        SetContent(_host);
    }

    protected override Control InteractiveContent => _host;

    public bool HasImage => _image.Source is not null;
    public string PlaceholderText => _placeholder.IsVisible ? _placeholder.Text ?? "" : "";
    public Stretch DisplayedStretch => _image.Stretch;

    /// <summary>Done when the picture of one of the world's files is shown, or its problem is.</summary>
    public new Task Loaded { get; private set; } = Task.CompletedTask;

    public void Click()
    {
        if (Context.Mode == CanvasMode.Interact)
            Context.RaiseObjectEvent(Id, SlotNames.Click);
    }

    /// <summary>The full path an image path refers to, or null with the reason it can't be used.</summary>
    public static string? Resolve(string path, string? worldFolder, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            problem = "No image file set";
            return null;
        }
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            problem = "Only local image files can be shown";
            return null;
        }
        if (System.IO.Path.IsPathFullyQualified(path))
            return path;
        if (worldFolder is null)
        {
            problem = "Save the world to use a relative path";
            return null;
        }
        return System.IO.Path.GetFullPath(System.IO.Path.Combine(worldFolder, path));
    }

    /// <summary>A referenced File changed (its path, or its status after a change on disk): show it again.</summary>
    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (_fileId is { } file && change.ObjectId == file && !IsDisposed && Context.World.TryGetSnapshot(Id) is { } self)
            Apply(self);
    }

    /// <summary>The path to show: the referenced File's (variables expanded), else the Image's own.</summary>
    private string PathToShow(ObjectSnapshot snapshot, out string? stamp)
    {
        stamp = null;
        _fileId = null;
        if (snapshot.References.TryGetValue(BuiltInTypes.ImageFileSlot.Name, out var fileId) && Context.World.TryGetSnapshot(fileId) is { } file)
        {
            _fileId = fileId;
            string Prop(string key) => file.Properties.TryGetValue(key, out var value) ? value.ToString() : "";
            stamp = $"{Prop("modified")}|{Prop("size")}";
            return file.Properties.TryGetValue(PropertyKeys.Path, out var path) && path is StringValue s
                ? Environment.ExpandEnvironmentVariables(s.Value.Trim())
                : "";
        }
        return snapshot.GetProperty(PropertyKeys.Path).AsString();
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _image.Stretch = snapshot.GetProperty(PropertyKeys.Stretch).AsString().ToLowerInvariant() switch
        {
            ImageStretches.Fill => Stretch.Fill,
            ImageStretches.None => Stretch.None,
            _ => Stretch.Uniform,
        };
        ControlViews.SetAutomationName(_host, null, snapshot);
        ControlViews.SetAutomationName(_image, null, snapshot); // the Image element is what UI Automation exposes
        var worldFile = snapshot.GetProperty(PropertyKeys.WorldFile).AsString();
        var changed = _worldFile.Look(worldFile);
        if (worldFile.Length > 0)
        {
            _fileId = null;
            if (changed || !_showsWorldFile)
                LoadWorldFile();
            return;
        }
        if (_showsWorldFile)
        {
            _showsWorldFile = false;
            _loadedPath = null;
        }
        var path = PathToShow(snapshot, out var stamp);
        var full = Resolve(path, Context.WorldFolder, out var problem);
        if (full != _loadedPath || full is null || stamp != _fileStamp)
        {
            _fileStamp = stamp;
            Load(full, problem, path);
        }
    }

    private void LoadWorldFile()
    {
        _showsWorldFile = true;
        Loaded = LoadWorldFileAsync();
    }

    private async Task LoadWorldFileAsync()
    {
        var load = ++_loads;
        Avalonia.Media.Imaging.Bitmap? picture = null;
        var problem = _worldFile.Problem;
        if (_worldFile is { World: { } world, Entry: { } entry })
        {
            try
            {
                // Opened here, on the world's thread; only the decoding is in the background. The old picture stays until then.
                var stream = world.Contents.Open(entry.Content!.Value);
                picture = await Task.Run(() =>
                {
                    using (stream)
                        return ImageFileViewer.Decode(stream, ImageFileViewer.MaxPixels);
                });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { problem = $"Can't show {entry.Name}: {ex.Message}"; }
        }
        if (IsDisposed || load != _loads)
        {
            picture?.Dispose();
            return;
        }
        Show(picture, problem);
    }

    private void Load(string? full, string? problem, string path)
    {
        _loadedPath = full;
        _loads++; // a world file still being decoded isn't wanted any more
        Avalonia.Media.Imaging.Bitmap? picture = null;
        if (full is not null && !File.Exists(full))
            problem = $"Image not found:\n{path}";
        else if (full is not null)
        {
            try
            {
                picture = new Avalonia.Media.Imaging.Bitmap(full);
            }
            catch (Exception ex) { problem = $"Can't show {path}: {ex.Message}"; }
        }
        Show(picture, problem);
    }

    private void Show(Avalonia.Media.Imaging.Bitmap? picture, string? problem)
    {
        (_image.Source as IDisposable)?.Dispose();
        _image.Source = picture;
        _placeholder.Text = problem ?? "";
        _placeholder.IsVisible = _image.Source is null;
        _host.BorderBrush = _image.Source is null ? Brushes.LightGray : null;
        _host.BorderThickness = new Thickness(_image.Source is null ? 1 : 0);
    }

    public override void Dispose()
    {
        Context.World.Changed -= OnWorldChanged;
        _worldFile.Dispose();
        (_image.Source as IDisposable)?.Dispose();
        _image.Source = null;
        base.Dispose();
    }
}

/// <summary>
/// A link. Clicking it in interact mode raises Click and opens http(s) URLs in the default browser;
/// other schemes are refused with a message.
/// </summary>
public sealed class HyperlinkView : ObjectView
{
    private static readonly IBrush LinkBrush = new SolidColorBrush(Color.FromRgb(0x1A, 0x5F, 0xB4));
    private readonly TextBlock _text = new() { Foreground = LinkBrush, TextDecorations = TextDecorations.Underline, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _button = new()
    {
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(0),
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
    };
    private string _url = "";

    public HyperlinkView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _button.Content = _text;
        _button.Click += (_, _) => Click();
        SetContent(_button);
    }

    protected override Control InteractiveContent => _button;

    public string DisplayedText => _text.Text ?? "";

    public void Click()
    {
        if (Context.Mode != CanvasMode.Interact)
            return;
        Context.RaiseObjectEvent(Id, SlotNames.Click);
        if (_url.Length > 0)
            Context.OpenUrl(_url);
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _url = snapshot.GetProperty(PropertyKeys.Url).AsString();
        var text = snapshot.GetProperty(PropertyKeys.Text).AsString();
        _text.Text = text.Length > 0 ? text : _url;
        ToolTip.SetTip(_button, _url.Length > 0 ? _url : null);
        ControlViews.SetAutomationName(_button, _text.Text, snapshot);
    }
}

/// <summary>A progress bar; its fill color comes from the status palette through <c>state</c>.</summary>
public sealed class ProgressBarView : ObjectView
{
    private readonly ProgressBar _bar = new()
    {
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
        MinHeight = 4,
    };

    public ProgressBarView(IRenderContext context, ObjectId id) : base(context, id) => SetContent(_bar);

    public double DisplayedValue => _bar.Value;
    public bool IsIndeterminate => _bar.IsIndeterminate;
    public IBrush? Fill => _bar.Foreground;

    protected override void Update(ObjectSnapshot snapshot)
    {
        _bar.Minimum = snapshot.GetProperty(PropertyKeys.Min).AsDouble();
        _bar.Maximum = snapshot.GetProperty(PropertyKeys.Max).AsDouble();
        _bar.Value = snapshot.GetProperty(PropertyKeys.Value).AsDouble();
        _bar.IsIndeterminate = snapshot.GetProperty(PropertyKeys.Indeterminate).AsBool();
        _bar.Foreground = ControlViews.StatusBrush(snapshot.GetProperty(PropertyKeys.State).AsString());
        ControlViews.SetAutomationName(_bar, null, snapshot);
    }
}

/// <summary>
/// A check box, or a toggle switch with <c>style = switch</c>. Toggling it in interact mode stores
/// <c>checked</c> and raises Changed with the new value; a script setting <c>checked</c> does not.
/// </summary>
public sealed class CheckBoxView : ObjectView
{
    private readonly CheckBox _checkBox = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    private readonly ToggleSwitch _switch = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, IsVisible = false };
    private readonly Panel _host = new();
    private bool _applying;

    public CheckBoxView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _host.Children.Add(_checkBox);
        _host.Children.Add(_switch);
        _checkBox.IsCheckedChanged += (_, _) => OnUserToggle(_checkBox);
        _switch.IsCheckedChanged += (_, _) => OnUserToggle(_switch);
        SetContent(_host);
    }

    protected override Control InteractiveContent => _host;

    public bool IsSwitch => _switch.IsVisible;
    public bool DisplayedChecked => Active.IsChecked == true;
    public string DisplayedText => (IsSwitch ? _switch.OnContent : _checkBox.Content) as string ?? "";

    private ToggleButton Active => IsSwitch ? _switch : _checkBox;

    /// <summary>What a user click does in interact mode; ignored in design mode.</summary>
    public void Toggle()
    {
        if (Context.Mode == CanvasMode.Interact)
            Active.IsChecked = Active.IsChecked != true;
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        var text = snapshot.GetProperty(PropertyKeys.Text).AsString();
        var isChecked = snapshot.GetProperty(PropertyKeys.Checked).AsBool();
        var isSwitch = string.Equals(snapshot.GetProperty(PropertyKeys.Style).AsString(), CheckBoxStyles.Switch, StringComparison.OrdinalIgnoreCase);
        _applying = true;
        try
        {
            _checkBox.IsVisible = !isSwitch;
            _switch.IsVisible = isSwitch;
            _checkBox.Content = text;
            _switch.OnContent = text;
            _switch.OffContent = text;
            _checkBox.IsChecked = isChecked;
            _switch.IsChecked = isChecked;
        }
        finally { _applying = false; }
        ControlViews.SetAutomationName(_checkBox, text, snapshot);
        ControlViews.SetAutomationName(_switch, text, snapshot);
    }

    private void OnUserToggle(ToggleButton source)
    {
        if (_applying || IsDisposed || !source.IsVisible)
            return;
        var value = source.IsChecked == true;
        if (Context.Mode != CanvasMode.Interact)
            return;
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.Checked, WorldValue.Of(value))).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.Changed, WorldValue.Of(value));
    }
}

/// <summary>
/// A dropdown of text items, or of a column of its source (Spec 22 §2). Choosing an item in interact
/// mode stores <c>selected</c> and raises Changed with the chosen value; a script setting
/// <c>selected</c> or <c>items</c>, or new data, does not.
/// </summary>
public sealed class DropdownView : ObjectView
{
    private readonly ComboBox _combo = new()
    {
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
    };
    private readonly DataSourceBinding _binding;
    private DataResult? _result;
    private ObjectSnapshot? _snapshot;
    private IReadOnlyList<string> _values = [];
    private bool _applying;

    public DropdownView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _combo.SelectionChanged += (_, _) => OnUserSelect();
        SetContent(_combo);
        _binding = new DataSourceBinding(context, result =>
        {
            _result = result;
            Render();
            DropMissingSelection();
        });
    }

    protected override Control InteractiveContent => _combo;

    public IReadOnlyList<string> DisplayedItems => _combo.ItemsSource as IReadOnlyList<string> ?? [];
    public string DisplayedSelection => _combo.SelectedItem as string ?? "";
    public string DisplayedPlaceholder => _combo.PlaceholderText ?? "";

    /// <summary>What a user choosing an item, by what it shows, does in interact mode; ignored in design mode.</summary>
    public void Choose(string item)
    {
        if (Context.Mode == CanvasMode.Interact)
            _combo.SelectedItem = item;
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        _binding.Update(snapshot);
        Render();
    }

    private void Render()
    {
        if (_snapshot is not { } snapshot)
            return;
        var placeholder = snapshot.GetProperty(PropertyKeys.Placeholder).AsString();
        IReadOnlyList<string> labels;
        if (_binding.SourceId is null)
        {
            labels = _values = BuiltInTypes.ItemTexts(snapshot.GetProperty(PropertyKeys.Items));
        }
        else
        {
            var choices = Choices.From(_result, snapshot.GetProperty(PropertyKeys.Column).AsString(), snapshot.GetProperty(PropertyKeys.LabelColumn).AsString());
            (labels, _values) = (choices.Labels, choices.Values);
            placeholder = choices.Problem ?? placeholder;
        }
        var selected = snapshot.GetProperty(PropertyKeys.Selected).AsString();
        _applying = true;
        try
        {
            if (!DisplayedItems.SequenceEqual(labels))
                _combo.ItemsSource = labels.ToList();
            // By position: two values may show the same label.
            _combo.SelectedIndex = selected.Length == 0 ? -1 : _values.ToList().IndexOf(selected);
            _combo.PlaceholderText = placeholder;
        }
        finally { _applying = false; }
        ControlViews.SetAutomationName(_combo, null, snapshot);
    }

    /// <summary>Clears a selection that new data no longer has, without raising Changed.</summary>
    private void DropMissingSelection()
    {
        bool Missing() => !IsDisposed && _binding.SourceId is not null && _snapshot is { } s &&
            !s.Bindings.ContainsKey(PropertyKeys.Selected) &&
            Choices.Lacks(_result, s.GetProperty(PropertyKeys.Column).AsString(), s.GetProperty(PropertyKeys.Selected).AsString());

        // Posted: this may run while the world is telling views about a change.
        if (Missing())
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Missing())
                    Context.Run(new SetPropertyCommand(Id, PropertyKeys.Selected, WorldValue.Of("")));
            });
        }
    }

    public override void Dispose()
    {
        _binding.Dispose();
        base.Dispose();
    }

    private void OnUserSelect()
    {
        if (_applying || IsDisposed || Context.Mode != CanvasMode.Interact)
            return;
        var index = _combo.SelectedIndex;
        var value = index >= 0 && index < _values.Count ? _values[index] : "";
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.Selected, WorldValue.Of(value))).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.Changed, WorldValue.Of(value));
    }
}

/// <summary>
/// One control holding a whole group of radio buttons, so no group names need wiring. Choosing an item
/// in interact mode stores <c>selected</c> and raises Changed with its text.
/// </summary>
public sealed class RadioGroupView : ObjectView
{
    private readonly StackPanel _stack = new() { Spacing = 2 };
    private readonly string _groupName = Guid.NewGuid().ToString("N");
    private bool _applying;

    public RadioGroupView(IRenderContext context, ObjectId id) : base(context, id) => SetContent(_stack);

    protected override Control InteractiveContent => _stack;

    public IReadOnlyList<RadioButton> Buttons => [.. _stack.Children.OfType<RadioButton>()];
    public string DisplayedSelection => Buttons.FirstOrDefault(b => b.IsChecked == true)?.Content as string ?? "";
    public bool IsHorizontal => _stack.Orientation == Avalonia.Layout.Orientation.Horizontal;

    /// <summary>What a user clicking an item does in interact mode; ignored in design mode.</summary>
    public void Choose(string item)
    {
        if (Context.Mode == CanvasMode.Interact && Buttons.FirstOrDefault(b => (string?)b.Content == item) is { } button)
            button.IsChecked = true;
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        var items = BuiltInTypes.ItemTexts(snapshot.GetProperty(PropertyKeys.Items));
        var selected = snapshot.GetProperty(PropertyKeys.Selected).AsString();
        _applying = true;
        try
        {
            _stack.Orientation = string.Equals(snapshot.GetProperty(PropertyKeys.Orientation).AsString(), Orientations.Horizontal, StringComparison.OrdinalIgnoreCase)
                ? Avalonia.Layout.Orientation.Horizontal
                : Avalonia.Layout.Orientation.Vertical;
            _stack.Spacing = IsHorizontal ? 12 : 2;
            if (!Buttons.Select(b => (string?)b.Content).SequenceEqual(items))
            {
                _stack.Children.Clear();
                foreach (var item in items)
                {
                    var button = new RadioButton { Content = item, GroupName = _groupName };
                    Avalonia.Automation.AutomationProperties.SetName(button, item);
                    button.IsCheckedChanged += (_, _) => OnUserSelect(button);
                    _stack.Children.Add(button);
                }
            }
            foreach (var button in Buttons)
                button.IsChecked = (string?)button.Content == selected && selected.Length > 0;
        }
        finally { _applying = false; }
        ControlViews.SetAutomationName(_stack, null, snapshot);
    }

    private void OnUserSelect(RadioButton button)
    {
        if (_applying || IsDisposed || button.IsChecked != true || Context.Mode != CanvasMode.Interact)
            return;
        var value = (string?)button.Content ?? "";
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.Selected, WorldValue.Of(value))).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.Changed, WorldValue.Of(value));
    }
}

/// <summary>Shared logic for views whose text is edited by the user in interact mode.</summary>
/// <summary>
/// A text editor bound to <c>text</c>. By default every keystroke is stored; with
/// <see cref="CommitOnly"/> the text is stored only on commit (Enter on a single line, or leaving the
/// box), and the view then raises Changed itself.
/// </summary>
public abstract class EditableTextView : ObjectView
{
    private bool _applying;
    private string? _stored;

    protected EditableTextView(IRenderContext context, ObjectId id, TextBox editor) : base(context, id)
    {
        Editor = editor;
        Editor.TextChanged += (_, _) => OnUserEdit();
        Editor.LostFocus += (_, _) => Commit();
        Editor.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && !Editor.AcceptsReturn)
                Commit();
        };
        SetContent(Editor);
    }

    protected TextBox Editor { get; }
    protected override Control InteractiveContent => Editor;

    /// <summary>Store the text and raise Changed only on commit, not on every keystroke.</summary>
    protected bool CommitOnly { get; set; }

    public string DisplayedText => Editor.Text ?? "";

    /// <summary>What typing does in interact mode (the whole new text, as after a keystroke).</summary>
    public void Type(string text)
    {
        if (Context.Mode == CanvasMode.Interact && !Editor.IsReadOnly)
            Editor.Text = text;
    }

    /// <summary>
    /// What pressing Enter (single line) or leaving the box does. In commit mode, changed text is
    /// stored and raised as Changed with the text as <c>Event.Data</c> and <c>Event.Text</c>.
    /// </summary>
    public void Commit()
    {
        if (!CommitOnly || IsDisposed || Context.Mode != CanvasMode.Interact)
            return;
        var text = Editor.Text ?? "";
        if (text == _stored)
            return;
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.Text, WorldValue.Of(text))).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.Changed, WorldValue.Of(text));
        else
            Show(_stored ?? "");
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        // Only a change to the stored text replaces what is shown, so an uncommitted draft survives
        // changes to other properties.
        var text = snapshot.GetProperty(PropertyKeys.Text).AsString();
        if (text == _stored)
            return;
        _stored = text;
        if (Editor.Text != text)
            Show(text);
    }

    private void Show(string text)
    {
        _applying = true;
        try { Editor.Text = text; }
        finally { _applying = false; }
    }

    // In keystroke mode TextBox.Changed is raised by the behavior engine from the resulting runtime
    // change, so typed and scripted edits fire it the same way.
    private void OnUserEdit()
    {
        if (_applying || IsDisposed || CommitOnly || Context.Mode != CanvasMode.Interact)
            return;
        Context.Run(new SetPropertyCommand(Id, PropertyKeys.Text, WorldValue.Of(Editor.Text ?? "")));
    }
}

/// <summary>
/// A text box: <c>placeholder</c>, <c>multiline</c> and <c>readOnly</c>, and Changed on commit or, for
/// worlds made before Spec 2, on every keystroke (<c>changeOn</c>).
/// </summary>
public sealed class TextBoxView : EditableTextView
{
    public TextBoxView(IRenderContext context, ObjectId id) : base(context, id, new TextBox()) { }

    public string DisplayedPlaceholder => Editor.PlaceholderText ?? "";
    public bool IsMultiline => Editor.AcceptsReturn;
    public bool IsReadOnly => Editor.IsReadOnly;
    public bool CommitsOnly => CommitOnly;

    protected override void Update(ObjectSnapshot snapshot)
    {
        Editor.PlaceholderText = snapshot.GetProperty(PropertyKeys.Placeholder).AsString();
        var multiline = snapshot.GetProperty(PropertyKeys.Multiline).AsBool();
        Editor.AcceptsReturn = multiline;
        Editor.TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Editor.VerticalContentAlignment = multiline ? Avalonia.Layout.VerticalAlignment.Top : Avalonia.Layout.VerticalAlignment.Center;
        Editor.IsReadOnly = snapshot.GetProperty(PropertyKeys.ReadOnly).AsBool();
        CommitOnly = !string.Equals(snapshot.GetProperty(PropertyKeys.ChangeOn).AsString(), TextChangeModes.Keystroke, StringComparison.OrdinalIgnoreCase);
        base.Update(snapshot);
        ControlViews.SetAutomationName(Editor, null, snapshot);
    }
}

public sealed class NoteView : EditableTextView
{
    public NoteView(IRenderContext context, ObjectId id)
        : base(context, id, new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap })
    {
        Editor.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xB0));
        Editor.Foreground = Brushes.Black;
    }
}

/// <summary>
/// Shows local time in the clock's format, refreshed by host-scheduler ticks (which carry UTC).
/// The displayed time is projection state only; nothing about it is stored in the world.
/// </summary>
public sealed class ClockView : ObjectView
{
    private readonly TextBlock _text = new()
    {
        FontFamily = new FontFamily("monospace"),
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
    };
    private string _format = "";
    private DateTimeOffset _time = DateTimeOffset.UtcNow;

    public ClockView(IRenderContext context, ObjectId id) : base(context, id)
    {
        SetContent(_text);
        Context.HostEventRaised += OnHostEvent;
    }

    public string DisplayedText => _text.Text ?? "";

    private void OnHostEvent(object? sender, HostObjectEvent e)
    {
        if (e.Target != Id || e.Slot != SlotNames.Tick)
            return;
        _time = e.Timestamp;
        Render();
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _format = snapshot.GetProperty(PropertyKeys.Format).AsString();
        Render();
    }

    private void Render()
    {
        try
        {
            _text.Text = _time.ToLocalTime().ToString(_format, CultureInfo.CurrentCulture);
        }
        catch (FormatException)
        {
            _text.Text = $"invalid format '{_format}'";
        }
    }

    public override void Dispose()
    {
        Context.HostEventRaised -= OnHostEvent;
        base.Dispose();
    }
}

/// <summary>
/// A canvas whose desired size is the bounding box of its children plus <see cref="Padding"/>, so a
/// surrounding <see cref="ScrollViewer"/> can scroll to every child. Moving or resizing a child
/// re-measures it.
/// </summary>
public sealed class ExtentCanvas : Canvas
{
    public const double Padding = 8;

    static ExtentCanvas() => AffectsParentMeasure<ExtentCanvas>(LeftProperty, TopProperty);

    /// <summary>The bounding box of the children (from their position and size) plus padding.</summary>
    public Size Extent
    {
        get
        {
            double right = 0, bottom = 0;
            foreach (var child in Children)
            {
                var left = GetLeft(child) is var l && double.IsFinite(l) ? l : 0;
                var top = GetTop(child) is var t && double.IsFinite(t) ? t : 0;
                right = Math.Max(right, left + (double.IsFinite(child.Width) ? child.Width : child.DesiredSize.Width));
                bottom = Math.Max(bottom, top + (double.IsFinite(child.Height) ? child.Height : child.DesiredSize.Height));
            }
            return Children.Count == 0 ? default : new Size(right + Padding, bottom + Padding);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        base.MeasureOverride(availableSize);
        return Extent;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        Arranged?.Invoke();
        return size;
    }

    /// <summary>Raised after each layout pass, e.g. when a child moved.</summary>
    public event Action? Arranged;
}

/// <summary>
/// A container's child canvas inside a scroll viewer, set up from the container's <c>scroll</c>,
/// <c>scrollX</c> and <c>scrollY</c>. The user's scrolling is written back as runtime-only state, so
/// scripts can read it; a script's <c>ScrollTo</c> scrolls the view.
/// </summary>
public sealed class ScrollingChildHost
{
    private readonly IRenderContext _context;
    private readonly ObjectId _id;
    private bool _applying;

    public ScrollingChildHost(IRenderContext context, ObjectId id)
    {
        _context = context;
        _id = id;
        Viewer = new ScrollViewer { Content = Canvas, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Viewer.ScrollChanged += (_, _) => OnUserScroll();
        Canvas.Arranged += FollowSelectedChild;
    }

    public ExtentCanvas Canvas { get; } = new() { ClipToBounds = true };
    public ScrollViewer Viewer { get; }
    public string Mode { get; private set; } = ScrollModes.None;

    public void Apply(ObjectSnapshot snapshot)
    {
        Mode = snapshot.GetProperty(PropertyKeys.Scroll).AsString().ToLowerInvariant();
        _applying = true;
        try
        {
            Viewer.HorizontalScrollBarVisibility = Mode is ScrollModes.Horizontal or ScrollModes.Both ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            Viewer.VerticalScrollBarVisibility = Mode is ScrollModes.Vertical or ScrollModes.Both ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            var target = new Vector(snapshot.GetProperty(PropertyKeys.ScrollX).AsDouble(), snapshot.GetProperty(PropertyKeys.ScrollY).AsDouble());
            if (Mode == ScrollModes.None)
                target = default;
            if (Math.Abs(target.X - Viewer.Offset.X) > 0.5 || Math.Abs(target.Y - Viewer.Offset.Y) > 0.5)
                Viewer.Offset = target;
        }
        finally { _applying = false; }
    }

    private (ObjectId Id, Rect Bounds)? _followed;

    /// <summary>
    /// In design mode, scrolls so the selected child stays in view when it moves or grows, so a drag
    /// past the edge is followed. Only the child's own changes count, not the user scrolling.
    /// </summary>
    private void FollowSelectedChild()
    {
        if (Mode == ScrollModes.None || _context.Mode != CanvasMode.Design || _context.SelectedId is not { } selected)
            return;
        var child = Canvas.Children.OfType<ObjectView>().FirstOrDefault(v => v.Id == selected);
        if (child is null)
            return;
        var bounds = new Rect(Avalonia.Controls.Canvas.GetLeft(child), Avalonia.Controls.Canvas.GetTop(child), child.Width, child.Height);
        var previous = _followed;
        _followed = (selected, bounds);
        if (previous is { } p && p.Id == selected && p.Bounds != bounds)
            child.BringIntoView();
    }

    private void OnUserScroll()
    {
        if (_applying || _context.World.IsClosed || _context.World.TryGetSnapshot(_id) is not { } snapshot)
            return;
        var (x, y) = (Math.Round(Viewer.Offset.X), Math.Round(Viewer.Offset.Y));
        if (x == snapshot.GetProperty(PropertyKeys.ScrollX).AsDouble() && y == snapshot.GetProperty(PropertyKeys.ScrollY).AsDouble())
            return;
        _context.Run(new SetPropertiesCommand(_id, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.ScrollX] = WorldValue.Of(x),
            [PropertyKeys.ScrollY] = WorldValue.Of(y),
        }));
    }
}

public sealed class PanelView : ObjectView
{
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(6, 2) };
    private readonly ScrollingChildHost _scroll;

    public PanelView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _scroll = new ScrollingChildHost(context, id);
        var header = new Border { Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), Child = _title };
        DockPanel.SetDock(header, Dock.Top);
        SetContent(new Border
        {
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(0x18, 0x80, 0x80, 0x80)),
            Child = new DockPanel { Children = { header, _scroll.Viewer } },
        });
    }

    public override Canvas ChildHost => _scroll.Canvas;

    public ScrollViewer Scroller => _scroll.Viewer;
    public Size ScrollExtent => _scroll.Canvas.Extent;

    protected override void Update(ObjectSnapshot snapshot)
    {
        _title.Text = snapshot.GetProperty(PropertyKeys.Title).AsString();
        _scroll.Apply(snapshot);
    }
}

/// <summary>
/// Pages of children. The header strip switches pages in interact mode (raising SelectionChanged);
/// only children whose <c>tab</c> is the selected page show. Children on a page that no longer
/// exists show on the last page. Pages scroll like panels.
/// </summary>
public sealed class TabsView : ObjectView
{
    private readonly TabStrip _strip = new();
    private readonly ScrollingChildHost _scroll;
    private string[] _titles = [];
    private int _selected;
    private bool _applying;

    public TabsView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _scroll = new ScrollingChildHost(context, id);
        DockPanel.SetDock(_strip, Dock.Top);
        SetContent(new Border
        {
            BorderBrush = Brushes.Silver,
            BorderThickness = new Thickness(1),
            Child = new DockPanel { Children = { _strip, _scroll.Viewer } },
        });
        _strip.SelectionChanged += (_, _) => OnUserSelect();
        _scroll.Canvas.Children.CollectionChanged += (_, _) => RefreshPages();
        Context.World.Changed += OnWorldChanged;
    }

    protected override Control InteractiveContent => _strip;

    public override Canvas ChildHost => _scroll.Canvas;

    public IReadOnlyList<string> Titles => _titles;
    public int DisplayedIndex => _strip.SelectedIndex;

    /// <summary>The ids of the children currently shown.</summary>
    public IReadOnlyList<ObjectId> VisibleChildren => [.. _scroll.Canvas.Children.OfType<ObjectView>().Where(v => v.IsVisible).Select(v => v.Id)];

    /// <summary>What clicking a tab header does in interact mode.</summary>
    public void SelectPage(int index)
    {
        if (Context.Mode == CanvasMode.Interact)
            _strip.SelectedIndex = index;
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        var titles = BuiltInTypes.ItemTexts(snapshot.GetProperty(PropertyKeys.TabTitles)).ToArray();
        _selected = (int)snapshot.GetProperty(PropertyKeys.SelectedIndex).AsInt();
        _applying = true;
        try
        {
            if (!titles.SequenceEqual(_titles))
            {
                _titles = titles;
                _strip.ItemsSource = titles;
            }
            _strip.SelectedIndex = _selected;
        }
        finally { _applying = false; }
        _scroll.Apply(snapshot);
        ControlViews.SetAutomationName(_strip, null, snapshot);
        RefreshPages();
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        // A child moving to another page changes only the child, so watch the world for it.
        if (change.ChangedKeys.Contains(PropertyKeys.Tab) && Context.World.TryGetSnapshot(change.ObjectId)?.ParentId == Id)
            RefreshPages();
    }

    private void RefreshPages()
    {
        if (IsDisposed || Context.World.IsClosed)
            return;
        var last = Math.Max(0, _titles.Length - 1);
        foreach (var view in _scroll.Canvas.Children.OfType<ObjectView>())
        {
            var tab = Context.World.TryGetSnapshot(view.Id)?.GetProperty(PropertyKeys.Tab) is IntValue t ? (int)t.Value : 0;
            view.IsVisible = Math.Min(tab, last) == _selected;
        }
    }

    private void OnUserSelect()
    {
        if (_applying || IsDisposed)
            return;
        var index = _strip.SelectedIndex;
        if (Context.Mode != CanvasMode.Interact || index < 0 || index == _selected)
        {
            _applying = true;
            try { _strip.SelectedIndex = _selected; }
            finally { _applying = false; }
            return;
        }
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.SelectedIndex, WorldValue.Of((long)index))).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.SelectionChanged, WorldValue.Of((long)index));
    }

    public override void Dispose()
    {
        Context.World.Changed -= OnWorldChanged;
        base.Dispose();
    }
}

/// <summary>A container with a titled border; lighter than a panel, for grouping form fields.</summary>
public sealed class GroupBoxView : ObjectView
{
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 2, 8, 0) };
    private readonly Canvas _children = new() { ClipToBounds = true };
    private readonly Border _frame;

    public GroupBoxView(IRenderContext context, ObjectId id) : base(context, id)
    {
        DockPanel.SetDock(_title, Dock.Top);
        _frame = new Border
        {
            BorderBrush = Brushes.Silver,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Child = new DockPanel { Children = { _title, _children } },
        };
        SetContent(_frame);
    }

    public override Canvas ChildHost => _children;

    public string DisplayedTitle => _title.Text ?? "";

    protected override void Update(ObjectSnapshot snapshot)
    {
        var title = snapshot.GetProperty(PropertyKeys.Title).AsString();
        _title.Text = title;
        _title.IsVisible = title.Length > 0;
        ControlViews.SetAutomationName(_frame, title, snapshot);
    }
}

/// <summary>Fallback for visual types with no registered renderer; keeps the object visible and selectable.</summary>
public sealed class PlaceholderView : ObjectView
{
    private readonly TextBlock _text = new() { Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap };

    public PlaceholderView(IRenderContext context, ObjectId id) : base(context, id) =>
        SetContent(new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = _text });

    protected override void Update(ObjectSnapshot snapshot) =>
        _text.Text = Context.World.Types.TryGet(snapshot.TypeKey, out var type) && type.IsPlaceholder
            ? $"{snapshot.TypeKey}\n(unknown type, preserved read-only)"
            : $"{snapshot.TypeKey} (no renderer)";
}
