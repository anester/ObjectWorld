using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Extensions.Browser;

/// <summary>
/// The Browser's view. In design mode (and until the live page exists) it shows a stand-in: a globe
/// and the start page, so the browser selects, drags, resizes and docks like any control.
/// </summary>
public sealed class BrowserView : ObjectView
{
    private const string GlobePath = "M10 2A8 8 0 1 0 10 18A8 8 0 1 0 10 2ZM10 3C10.9 3 12.2 5 12.6 8.5H7.4C7.8 5 9.1 3 10 3ZM8.1 3.3C7.2 4.6 6.6 6.4 6.4 8.5H3.1C3.5 6 5.5 3.9 8.1 3.3ZM11.9 3.3C14.5 3.9 16.5 6 16.9 8.5H13.6C13.4 6.4 12.8 4.6 11.9 3.3ZM3.1 9.5H6.4C6.5 11.6 7.1 13.4 8.1 14.7C5.5 14.1 3.5 12 3.1 9.5ZM7.4 9.5H12.6C12.4 13 11 17 10 17C9 17 7.6 13 7.4 9.5ZM13.6 9.5H16.9C16.5 12 14.5 14.1 11.9 14.7C12.9 13.4 13.5 11.6 13.6 9.5Z";
    private static readonly IBrush Surface = new SolidColorBrush(Color.FromRgb(0xF6, 0xF8, 0xFA));
    private static readonly IBrush Frame = new SolidColorBrush(Color.FromRgb(0xD5, 0xDA, 0xE1));
    private static readonly IBrush Muted = new SolidColorBrush(Color.FromRgb(0x5F, 0x6B, 0x7A));

    private readonly TextBlock _standInUrl = new()
    {
        Foreground = Muted,
        TextTrimming = TextTrimming.CharacterEllipsis,
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(12, 6, 12, 0),
    };

    public BrowserView(IRenderContext context, ObjectId id) : base(context, id)
    {
        var globe = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(GlobePath),
            Fill = Muted,
            Width = 48,
            Height = 48,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        SetContent(new Border
        {
            Background = Surface,
            BorderBrush = Frame,
            BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { globe, _standInUrl },
            },
        });
    }

    /// <summary>The address the stand-in shows.</summary>
    public string StandInText => _standInUrl.Text ?? "";

    protected override void Update(ObjectSnapshot snapshot) =>
        _standInUrl.Text = snapshot.Properties[BrowserExtension.Keys.Url].AsString();
}
