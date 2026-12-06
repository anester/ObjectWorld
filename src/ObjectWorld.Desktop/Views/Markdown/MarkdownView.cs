using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace ObjectWorld.Desktop.Views.Markdown;

/// <summary>
/// Renders the Markdown subset of spec 5 §4. Text is selectable. Links to <c>help:</c> topics and
/// http(s) pages raise <see cref="LinkClicked"/>; other links and all non-<c>help-image:</c> images
/// show as text. The view never opens anything itself.
/// </summary>
public sealed class MarkdownView : StackPanel
{
    public static readonly FontFamily Monospace = new("Cascadia Mono, Consolas, monospace");

    private static readonly IBrush Faint = new SolidColorBrush(Color.FromArgb(0x1C, 0x80, 0x80, 0x80));
    private static readonly IBrush Line = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80));
    private static readonly double[] HeadingSizes = [24, 20, 17, 15];

    private string _markdown = "";

    public MarkdownView()
    {
        Spacing = 8;
    }

    /// <summary>A help or web link was clicked; the argument is its target, e.g. <c>help:shell/ribbon</c>.</summary>
    public event EventHandler<string>? LinkClicked;

    /// <summary>Loads a <c>help-image:</c> resource, or returns null to show the alt text.</summary>
    public Func<string, IImage?>? ImageResolver { get; set; }

    /// <summary>Puts a code block's text on the clipboard; by default the window's clipboard.</summary>
    public Func<string, Task>? CopyText { get; set; }

    public string Markdown
    {
        get => _markdown;
        set
        {
            _markdown = value ?? "";
            Render(MarkdownParser.Parse(_markdown));
        }
    }

    /// <summary>True for targets the view turns into links: <c>help:</c> topics and absolute http(s) URLs.</summary>
    public static bool IsLink(string target) =>
        target.StartsWith("help:", StringComparison.OrdinalIgnoreCase) && target.Length > 5
        || ViewModels.ShellViewModel.IsWebUrl(target, out _);

    private void Render(IReadOnlyList<MdBlock> blocks)
    {
        Children.Clear();
        foreach (var block in blocks)
            Children.Add(Block(block));
    }

    private Control Block(MdBlock block) => block switch
    {
        MdHeading h => Heading(h),
        MdParagraph p => Text(p.Inlines),
        MdCodeBlock c => CodeBlock(c),
        MdList l => List(l),
        MdQuote q => new Border
        {
            BorderBrush = Line,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(10, 2, 0, 2),
            Child = Stack(q.Blocks),
        },
        MdRule => new Border { Height = 1, Background = Line, Margin = new Thickness(0, 4) },
        MdTable t => Table(t),
        _ => new TextBlock(),
    };

    private StackPanel Stack(IEnumerable<MdBlock> blocks)
    {
        var panel = new StackPanel { Spacing = 6 };
        foreach (var block in blocks)
            panel.Children.Add(Block(block));
        return panel;
    }

    private SelectableTextBlock Heading(MdHeading heading)
    {
        var text = Text(heading.Inlines);
        text.FontSize = HeadingSizes[Math.Clamp(heading.Level, 1, 4) - 1];
        text.FontWeight = FontWeight.SemiBold;
        text.Margin = new Thickness(0, heading.Level <= 2 ? 6 : 2, 0, 0);
        AutomationProperties.SetHeadingLevel(text, heading.Level);
        AutomationProperties.SetName(text, MarkdownParser.PlainText(heading.Inlines));
        return text;
    }

    private SelectableTextBlock Text(IReadOnlyList<MdInline> inlines)
    {
        var text = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, Inlines = [] };
        foreach (var inline in inlines)
            text.Inlines!.Add(Inline(inline));
        return text;
    }

    private Inline Inline(MdInline inline)
    {
        switch (inline)
        {
            case MdText t:
                return new Run(t.Text);
            case MdBold b:
                return Wrap(new Bold(), b.Inlines);
            case MdItalic it:
                return Wrap(new Italic(), it.Inlines);
            case MdCode c:
                return new Run(c.Code) { FontFamily = Monospace, Background = Faint };
            case MdLineBreak:
                return new LineBreak();
            case MdLink l when IsLink(l.Target):
                var label = MarkdownParser.PlainText(l.Inlines);
                var button = new HyperlinkButton
                {
                    Content = label,
                    Padding = new Thickness(0),
                    Tag = l.Target,
                    [ToolTip.TipProperty] = l.Target.StartsWith("help:", StringComparison.OrdinalIgnoreCase) ? null : l.Target,
                };
                AutomationProperties.SetName(button, label);
                button.Click += (_, _) => LinkClicked?.Invoke(this, l.Target);
                return new InlineUIContainer(button) { BaselineAlignment = BaselineAlignment.TextBottom };
            case MdLink l:
                return Wrap(new Span(), l.Inlines); // not a link we open: just its text
            case MdImage img when img.Target.StartsWith("help-image:", StringComparison.OrdinalIgnoreCase)
                                  && ImageResolver?.Invoke(img.Target["help-image:".Length..]) is { } source:
                var image = new Image { Source = source, Stretch = Stretch.Uniform, MaxWidth = 640 };
                AutomationProperties.SetName(image, img.Alt);
                return new InlineUIContainer(image);
            case MdImage img:
                return new Run(img.Alt);
            default:
                return new Run();
        }
    }

    private Span Wrap(Span span, IReadOnlyList<MdInline> inlines)
    {
        foreach (var inline in inlines)
            span.Inlines.Add(Inline(inline));
        return span;
    }

    private Control CodeBlock(MdCodeBlock block)
    {
        var copy = new Button
        {
            Content = "Copy",
            FontSize = 11,
            Padding = new Thickness(6, 1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Opacity = 0.8,
        };
        AutomationProperties.SetName(copy, "Copy code");
        copy.Click += async (_, _) =>
        {
            if (CopyText is { } write)
                await write(block.Code);
            else if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(block.Code);
        };
        var grid = new Grid();
        grid.Children.Add(new SelectableTextBlock
        {
            Text = block.Code,
            FontFamily = Monospace,
            FontSize = 12.5,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(0, 0, 48, 0),
        });
        grid.Children.Add(copy);
        return new Border
        {
            Background = Faint,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 8),
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = grid,
            },
        };
    }

    private Control List(MdList list)
    {
        var panel = new StackPanel { Spacing = 4 };
        for (var i = 0; i < list.Items.Count; i++)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var marker = new TextBlock
            {
                Text = list.Ordered ? $"{list.Start + i}." : "•",
                MinWidth = list.Ordered ? 22 : 14,
                Margin = new Thickness(0, 0, 4, 0),
            };
            var content = Stack(list.Items[i]);
            Grid.SetColumn(content, 1);
            row.Children.Add(marker);
            row.Children.Add(content);
            panel.Children.Add(row);
        }
        return new Border { Padding = new Thickness(6, 0, 0, 0), Child = panel };
    }

    private Control Table(MdTable table)
    {
        var columns = table.Header.Count;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Range(0, columns).Select(c => c == columns - 1 ? "*" : "Auto"))),
        };
        void Cell(IReadOnlyList<MdInline> inlines, int row, int column, bool header)
        {
            var text = Text(inlines);
            if (header)
                text.FontWeight = FontWeight.SemiBold;
            text.TextAlignment = table.Alignments[column] switch
            {
                MdAlign.Center => TextAlignment.Center,
                MdAlign.Right => TextAlignment.Right,
                _ => TextAlignment.Left,
            };
            var border = new Border
            {
                BorderBrush = Line,
                BorderThickness = new Thickness(column == 0 ? 1 : 0, row == 0 ? 1 : 0, 1, 1),
                Background = header ? Faint : null,
                Padding = new Thickness(6, 3),
                Child = text,
            };
            Grid.SetRow(border, row);
            Grid.SetColumn(border, column);
            grid.Children.Add(border);
        }

        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var c = 0; c < columns; c++)
            Cell(table.Header[c], 0, c, header: true);
        for (var r = 0; r < table.Rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < columns; c++)
                Cell(table.Rows[r][c], r + 1, c, header: false);
        }
        return new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = grid,
        };
    }
}
