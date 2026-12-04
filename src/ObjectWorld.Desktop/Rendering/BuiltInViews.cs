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

namespace ObjectWorld.Desktop.Rendering;

public sealed class LabelView : ObjectView
{
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };

    public LabelView(IRenderContext context, ObjectId id) : base(context, id) => SetContent(_text);

    public string DisplayedText => _text.Text ?? "";

    protected override void Update(ObjectSnapshot snapshot)
    {
        _text.Text = snapshot.GetProperty(PropertyKeys.Text).AsString();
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
        if (Context.Mode == CanvasMode.Interact)
            Context.RaiseObjectEvent(Id, SlotNames.Click);
    }

    protected override void Update(ObjectSnapshot snapshot) =>
        _button.Content = snapshot.GetProperty(PropertyKeys.Text).AsString();
}

/// <summary>Helpers shared by the built-in control views.</summary>
public static class ControlViews
{
    /// <summary>
    /// Gives a control the automation name screen readers and UI Automation checks use: its visible
    /// text or label when it has one, otherwise the object's name.
    /// </summary>
    public static void SetAutomationName(Control control, string? text, ObjectSnapshot snapshot) =>
        Avalonia.Automation.AutomationProperties.SetName(control,
            !string.IsNullOrWhiteSpace(text) ? text : snapshot.Name ?? snapshot.TypeKey);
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
/// A dropdown of text items. Choosing an item in interact mode stores <c>selected</c> and raises
/// Changed with the chosen text; a script setting <c>selected</c> or <c>items</c> does not.
/// </summary>
public sealed class DropdownView : ObjectView
{
    private readonly ComboBox _combo = new()
    {
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
    };
    private bool _applying;

    public DropdownView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _combo.SelectionChanged += (_, _) => OnUserSelect();
        SetContent(_combo);
    }

    protected override Control InteractiveContent => _combo;

    public IReadOnlyList<string> DisplayedItems => _combo.ItemsSource as IReadOnlyList<string> ?? [];
    public string DisplayedSelection => _combo.SelectedItem as string ?? "";
    public string DisplayedPlaceholder => _combo.PlaceholderText ?? "";

    /// <summary>What a user choosing an item does in interact mode; ignored in design mode.</summary>
    public void Choose(string item)
    {
        if (Context.Mode == CanvasMode.Interact)
            _combo.SelectedItem = item;
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        var items = BuiltInTypes.ItemTexts(snapshot.GetProperty(PropertyKeys.Items));
        var selected = snapshot.GetProperty(PropertyKeys.Selected).AsString();
        _applying = true;
        try
        {
            if (!DisplayedItems.SequenceEqual(items))
                _combo.ItemsSource = items.ToList();
            _combo.SelectedItem = selected.Length == 0 ? null : selected;
            _combo.PlaceholderText = snapshot.GetProperty(PropertyKeys.Placeholder).AsString();
        }
        finally { _applying = false; }
        ControlViews.SetAutomationName(_combo, null, snapshot);
    }

    private void OnUserSelect()
    {
        if (_applying || IsDisposed || Context.Mode != CanvasMode.Interact)
            return;
        var value = DisplayedSelection;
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
public abstract class EditableTextView : ObjectView
{
    private bool _applying;

    protected EditableTextView(IRenderContext context, ObjectId id, TextBox editor) : base(context, id)
    {
        Editor = editor;
        Editor.TextChanged += (_, _) => OnUserEdit();
        SetContent(Editor);
    }

    protected TextBox Editor { get; }
    protected override Control InteractiveContent => Editor;

    protected override void Update(ObjectSnapshot snapshot)
    {
        var text = snapshot.GetProperty(PropertyKeys.Text).AsString();
        if (Editor.Text == text)
            return;
        _applying = true;
        try { Editor.Text = text; }
        finally { _applying = false; }
    }

    // TextBox.Changed is raised by the behavior engine from the resulting runtime change,
    // so typed and scripted edits fire it the same way.
    private void OnUserEdit()
    {
        if (_applying || IsDisposed || Context.Mode != CanvasMode.Interact)
            return;
        Context.Run(new SetPropertyCommand(Id, PropertyKeys.Text, WorldValue.Of(Editor.Text ?? "")));
    }
}

public sealed class TextBoxView(IRenderContext context, ObjectId id)
    : EditableTextView(context, id, new TextBox());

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

public sealed class PanelView : ObjectView
{
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(6, 2) };
    private readonly Canvas _children = new() { ClipToBounds = true };

    public PanelView(IRenderContext context, ObjectId id) : base(context, id)
    {
        var header = new Border { Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)), Child = _title };
        DockPanel.SetDock(header, Dock.Top);
        SetContent(new Border
        {
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(0x18, 0x80, 0x80, 0x80)),
            Child = new DockPanel { Children = { header, _children } },
        });
    }

    public override Canvas ChildHost => _children;

    protected override void Update(ObjectSnapshot snapshot) =>
        _title.Text = snapshot.GetProperty(PropertyKeys.Title).AsString();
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
