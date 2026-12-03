using System.Globalization;
using Avalonia;
using Avalonia.Controls;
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

    public LabelView(ShellViewModel shell, ObjectId id) : base(shell, id) => SetContent(_text);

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

    public ButtonView(ShellViewModel shell, ObjectId id) : base(shell, id)
    {
        _button.Click += (_, _) => Click();
        SetContent(_button);
    }

    protected override Control InteractiveContent => _button;

    public string DisplayedText => _button.Content as string ?? "";

    /// <summary>Fires the Click slot; only reachable in interact mode because the button is not hit-testable in design mode.</summary>
    public void Click()
    {
        if (Shell.Mode == CanvasMode.Interact)
            Shell.RaiseObjectEvent(Id, SlotNames.Click);
    }

    protected override void Update(ObjectSnapshot snapshot) =>
        _button.Content = snapshot.GetProperty(PropertyKeys.Text).AsString();
}

/// <summary>Shared logic for views whose text is edited by the user in interact mode.</summary>
public abstract class EditableTextView : ObjectView
{
    private bool _applying;

    protected EditableTextView(ShellViewModel shell, ObjectId id, TextBox editor) : base(shell, id)
    {
        Editor = editor;
        Editor.TextChanged += (_, _) => OnUserEdit();
        SetContent(Editor);
    }

    protected TextBox Editor { get; }
    protected override Control InteractiveContent => Editor;
    protected virtual string? ChangedSlot => null;

    protected override void Update(ObjectSnapshot snapshot)
    {
        var text = snapshot.GetProperty(PropertyKeys.Text).AsString();
        if (Editor.Text == text)
            return;
        _applying = true;
        try { Editor.Text = text; }
        finally { _applying = false; }
    }

    private void OnUserEdit()
    {
        if (_applying || IsDisposed || Shell.Mode != CanvasMode.Interact)
            return;
        var result = Shell.Run(new SetPropertyCommand(Id, PropertyKeys.Text, WorldValue.Of(Editor.Text ?? "")));
        if (result.Succeeded && ChangedSlot is { } slot)
            Shell.RaiseObjectEvent(Id, slot);
    }
}

public sealed class TextBoxView(ShellViewModel shell, ObjectId id)
    : EditableTextView(shell, id, new TextBox())
{
    protected override string ChangedSlot => SlotNames.Changed;
}

public sealed class NoteView : EditableTextView
{
    public NoteView(ShellViewModel shell, ObjectId id)
        : base(shell, id, new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap })
    {
        Editor.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xB0));
        Editor.Foreground = Brushes.Black;
    }
}

/// <summary>
/// Shows the time in the clock's format. Ticks come from the host scheduler in M2;
/// until then the time is refreshed only when the clock's properties change.
/// </summary>
public sealed class ClockView : ObjectView
{
    private readonly TextBlock _text = new()
    {
        FontFamily = new FontFamily("monospace"),
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
    };

    public ClockView(ShellViewModel shell, ObjectId id) : base(shell, id) => SetContent(_text);

    protected override void Update(ObjectSnapshot snapshot)
    {
        var format = snapshot.GetProperty(PropertyKeys.Format).AsString();
        try
        {
            _text.Text = DateTimeOffset.Now.ToString(format, CultureInfo.CurrentCulture);
        }
        catch (FormatException)
        {
            _text.Text = $"invalid format '{format}'";
        }
    }
}

public sealed class PanelView : ObjectView
{
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(6, 2) };
    private readonly Canvas _children = new() { ClipToBounds = true };

    public PanelView(ShellViewModel shell, ObjectId id) : base(shell, id)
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

    public PlaceholderView(ShellViewModel shell, ObjectId id) : base(shell, id) =>
        SetContent(new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = _text });

    protected override void Update(ObjectSnapshot snapshot) => _text.Text = $"{snapshot.TypeKey} (no renderer)";
}
