using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using ObjectWorld.Scripting.Language;

namespace ObjectWorld.Desktop.Views.Code;

/// <summary>Draws live diagnostics (spec 4 §5): a red wavy line under errors, a green one under warnings.</summary>
public sealed class SquiggleRenderer : IBackgroundRenderer
{
    private static readonly IPen ErrorPen = new Pen(Brushes.Red, 1);
    private static readonly IPen WarningPen = new Pen(Brushes.Green, 1);

    /// <summary>The markers to draw, for the text they were computed for.</summary>
    public IReadOnlyList<ScriptMarker> Markers { get; set; } = [];

    public KnownLayer Layer => KnownLayer.Selection;

    /// <summary>The marker under <paramref name="offset"/>, errors first, or null.</summary>
    public ScriptMarker? At(int offset) =>
        Markers.Where(m => offset >= m.Start && offset < m.Start + Math.Max(1, m.Length)).OrderByDescending(m => m.IsError).FirstOrDefault();

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (textView.Document is not { } document)
            return;
        foreach (var marker in Markers)
        {
            if (marker.Start + marker.Length > document.TextLength)
                continue;
            var segment = new TextSegment { StartOffset = marker.Start, Length = marker.Length };
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
            {
                var geometry = new StreamGeometry();
                using (var context = geometry.Open())
                {
                    var y = rect.Bottom - 1;
                    context.BeginFigure(new Point(rect.Left, y), false);
                    for (var x = rect.Left; x < rect.Right; x += 2)
                        context.LineTo(new Point(x + 2, (int)((x - rect.Left) / 2) % 2 == 0 ? y - 2 : y));
                    context.EndFigure(false);
                }
                drawingContext.DrawGeometry(null, marker.IsError ? ErrorPen : WarningPen, geometry);
            }
        }
    }
}
