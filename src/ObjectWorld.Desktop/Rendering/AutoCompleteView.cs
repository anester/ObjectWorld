using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// A text box that suggests as you type (Spec 22 §3), from <c>items</c> or a column of its source.
/// Typing stores <c>text</c> and raises Changed; picking a suggestion or pressing Enter stores
/// <c>selected</c> and raises SelectionChanged. Data and scripts raise neither.
/// </summary>
public sealed class AutoCompleteView : ObjectView
{
    /// <summary>Most suggestions shown at once; typing more narrows them.</summary>
    public const int MaxShown = 50;

    private static readonly IBrush Highlight = new SolidColorBrush(Color.FromArgb(0x50, 0x33, 0x99, 0xFF));

    private readonly TextBox _box = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll;
    private readonly Popup _popup;
    private readonly Panel _host = new();
    private readonly DataSourceBinding _binding;
    private DataResult? _result;
    private ObjectSnapshot? _snapshot;
    private IReadOnlyList<string> _choices = [];
    private IReadOnlyList<string> _shown = [];
    private int _highlighted = -1;
    private bool _applying;

    // True from a keystroke until a pick, Escape or leaving the box: new data then refreshes the list.
    private bool _typing;

    public AutoCompleteView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _scroll = new ScrollViewer { MaxHeight = 200, Content = _list };
        var frame = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = _scroll };
        frame[!Border.BackgroundProperty] = frame.GetResourceObservable("SystemControlBackgroundAltHighBrush").ToBinding();
        _popup = new Popup { PlacementTarget = _box, Placement = PlacementMode.BottomEdgeAlignedLeft, Child = frame };
        _host.Children.Add(_box);
        _host.Children.Add(_popup);
        _box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty && !_applying)
                OnTyped();
        };
        _box.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _box.LostFocus += (_, _) => Leave();
        SetContent(_host);
        _binding = new DataSourceBinding(context, result =>
        {
            _result = result;
            ReadChoices();
            if (_typing)
                Suggest();
        });
    }

    protected override Control InteractiveContent => _host;

    public TextBox Box => _box;
    public IReadOnlyList<string> Suggestions => _popup.IsOpen ? _shown : [];
    public int Highlighted => _highlighted;

    private bool Interactive => Context.Mode == CanvasMode.Interact && !IsDisposed;

    private bool FreeText => _snapshot?.GetProperty("allowFreeText").AsBool() ?? true;

    private string Selected => _snapshot?.GetProperty(PropertyKeys.Selected).AsString() ?? "";

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        _binding.Update(snapshot);
        ReadChoices();
        var text = snapshot.GetProperty(PropertyKeys.Text).AsString();
        if ((_box.Text ?? "") != text)
        {
            SetBoxText(text);
            Close();
        }
        _box.PlaceholderText = snapshot.GetProperty(PropertyKeys.Placeholder).AsString();
        ControlViews.SetAutomationName(_box, null, snapshot);
    }

    private void ReadChoices()
    {
        if (_snapshot is not { } s)
            return;
        _choices = _binding.SourceId is null
            ? BuiltInTypes.ItemTexts(s.GetProperty(PropertyKeys.Items))
            : Choices.From(_result, s.GetProperty(PropertyKeys.Column).AsString(), "").Values;
    }

    private void SetBoxText(string text)
    {
        _applying = true;
        try
        {
            _box.Text = text;
            _box.CaretIndex = text.Length;
        }
        finally { _applying = false; }
    }

    private void OnTyped()
    {
        if (!Interactive)
            return;
        _typing = true;
        StoreText(_box.Text ?? "");
        Suggest();
    }

    private void StoreText(string text)
    {
        if (_snapshot is { } s && s.GetProperty(PropertyKeys.Text).AsString() != text &&
            Context.Run(new SetPropertyCommand(Id, PropertyKeys.Text, WorldValue.Of(text))).Succeeded)
        {
            Context.RaiseObjectEvent(Id, SlotNames.Changed, WorldValue.Of(text));
        }
    }

    private void Suggest(bool all = false)
    {
        var typed = all ? "" : _box.Text ?? "";
        var startsWith = string.Equals(_snapshot?.GetProperty("match").AsString(), AutoCompleteMatches.StartsWith, StringComparison.OrdinalIgnoreCase);
        _shown = [.. _choices.Where(c => startsWith
            ? c.StartsWith(typed, StringComparison.OrdinalIgnoreCase)
            : c.Contains(typed, StringComparison.OrdinalIgnoreCase)).Take(MaxShown)];
        // Nothing to add when the only suggestion is what is already there.
        if (_shown.Count == 0 || (!all && _shown is [var only] && only == typed))
        {
            Close();
            return;
        }
        _list.Children.Clear();
        foreach (var choice in _shown)
        {
            var button = new Button
            {
                Content = choice,
                Focusable = false,
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(button, choice);
            button.Click += (_, _) => Pick(choice);
            _list.Children.Add(button);
        }
        _scroll.Offset = default;
        // With free text, Enter takes what was typed until an arrow key highlights something.
        SetHighlight(FreeText ? -1 : 0);
        _popup.MinWidth = _box.Bounds.Width;
        _popup.IsOpen = true;
    }

    private void SetHighlight(int index)
    {
        _highlighted = index;
        for (var i = 0; i < _list.Children.Count; i++)
        {
            var button = (Button)_list.Children[i];
            button.Background = i == index ? Highlight : Brushes.Transparent;
            if (i == index)
                button.BringIntoView();
        }
    }

    private void Close()
    {
        _popup.IsOpen = false;
        _highlighted = -1;
    }

    private void Pick(string choice)
    {
        if (!Interactive)
            return;
        _typing = false;
        Close();
        SetBoxText(choice);
        StoreText(choice);
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.Selected, WorldValue.Of(choice))).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.SelectionChanged, WorldValue.Of(choice));
    }

    /// <summary>The choice that is what was typed, whatever its case.</summary>
    private string? Matching(string text) => _choices.FirstOrDefault(c => string.Equals(c, text, StringComparison.OrdinalIgnoreCase));

    private void Restore()
    {
        _typing = false;
        Close();
        SetBoxText(Selected);
        StoreText(Selected);
    }

    private void Enter()
    {
        var typed = _box.Text ?? "";
        if (Matching(typed) is { } choice)
            Pick(choice);
        else if (FreeText)
            Pick(typed);
        else
            Restore();
    }

    private void Leave()
    {
        _typing = false;
        Close();
        if (!Interactive || FreeText || (_box.Text ?? "") == Selected)
            return;
        if (Matching(_box.Text ?? "") is { } choice)
            Pick(choice);
        else
            Restore();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (!Interactive)
            return;
        switch (e.Key)
        {
            case Key.Down or Key.Up when !_popup.IsOpen:
                _typing = true;
                Suggest(all: true);
                break;
            case Key.Down or Key.Up:
                var count = _shown.Count;
                SetHighlight(e.Key == Key.Down ? (_highlighted + 1) % count : (_highlighted <= 0 ? count : _highlighted) - 1);
                break;
            case Key.Enter when _popup.IsOpen && _highlighted >= 0:
                Pick(_shown[_highlighted]);
                break;
            case Key.Enter:
                Enter();
                break;
            case Key.Escape when _popup.IsOpen:
                _typing = false;
                Close();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    public override void Dispose()
    {
        _binding.Dispose();
        base.Dispose();
    }
}
