using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace ObjectWorld.Desktop.Views.Code;

/// <summary>
/// Bracket matching: when the caret is next to a bracket, it and its partner get a box. The scan counts
/// brackets only; it does not skip strings or comments (the language service in Spec 4.2 could).
/// </summary>
public sealed class BracketHighlighter : IBackgroundRenderer
{
    private const string Open = "([{";
    private const string Close = ")]}";
    private static readonly IBrush Fill = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));
    private static readonly IPen Border = new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0x80, 0x80, 0x80)), 1);

    /// <summary>The bracket pair to draw, as document offsets, or null.</summary>
    public (int First, int Second)? Match { get; set; }

    public KnownLayer Layer => KnownLayer.Selection;

    /// <summary>
    /// The pair next to <paramref name="caret"/>: the bracket just before the caret wins, then the one
    /// just after it. Returns the offsets of both brackets, or null when there is none or it is unmatched.
    /// </summary>
    public static (int First, int Second)? FindMatch(string text, int caret)
    {
        foreach (var at in new[] { caret - 1, caret })
        {
            if (at < 0 || at >= text.Length)
                continue;
            var c = text[at];
            if (Open.IndexOf(c) is var o and >= 0)
                return Scan(text, at, c, Close[o], +1);
            if (Close.IndexOf(c) is var k and >= 0)
                return Scan(text, at, c, Open[k], -1);
        }
        return null;
    }

    private static (int, int)? Scan(string text, int start, char self, char partner, int step)
    {
        var depth = 0;
        for (var i = start; i >= 0 && i < text.Length; i += step)
        {
            if (text[i] == self)
                depth++;
            else if (text[i] == partner && --depth == 0)
                return step > 0 ? (start, i) : (i, start);
        }
        return null;
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Match is not { } match || textView.Document is not { } document || match.Second >= document.TextLength)
            return;
        foreach (var offset in new[] { match.First, match.Second })
        {
            var builder = new BackgroundGeometryBuilder { CornerRadius = 1 };
            builder.AddSegment(textView, new TextSegment { StartOffset = offset, Length = 1 });
            if (builder.CreateGeometry() is { } geometry)
                drawingContext.DrawGeometry(Fill, Border, geometry);
        }
    }
}
