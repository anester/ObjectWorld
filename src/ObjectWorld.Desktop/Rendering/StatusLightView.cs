using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>A round light in a colour, with its text beside it, so the state doesn't rest on colour alone.</summary>
public sealed class StatusLightView : ObjectView
{
    private readonly Ellipse _light = new() { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _content;

    public StatusLightView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Background = Brushes.Transparent, Children = { _light, _text } };
        _content.Tapped += (_, _) => Click();
        SetContent(_content);
    }

    protected override Control InteractiveContent => _content;

    public string DisplayedText => _text.Text ?? "";

    public IBrush? LightBrush => _light.Fill;

    public void Click()
    {
        if (Context.Mode == CanvasMode.Interact && _content.IsEnabled)
            Context.RaiseObjectEvent(Id, SlotNames.Click);
    }

    protected override void Update(ObjectSnapshot snapshot)
    {
        _text.Text = snapshot.GetProperty(PropertyKeys.Text).AsString();
        _light.Fill = ControlViews.Brush(snapshot.GetProperty(PropertyKeys.Color).AsString()) ?? Brushes.Gray;
        AutomationProperties.SetName(_content, $"{_text.Text} ({snapshot.GetProperty(PropertyKeys.Color).AsString()})");
    }
}
