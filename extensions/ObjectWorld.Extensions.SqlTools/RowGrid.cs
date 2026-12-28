using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>Rows with their labels, as the Record explorer and the Table view show them. Only those in view are made.</summary>
internal static class RowGrid
{
    public static readonly IBrush LineBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xDA, 0xE1));

    /// <param name="actions">What stands before a row; null leaves the place empty.</param>
    /// <param name="select">Called with a row that is selected.</param>
    public static Control Create(RecordRows rows, string name, Func<RecordCell, Control> cell, Func<RecordRow, Control?>? actions = null, Action<RecordRow>? select = null, double maxHeight = 320)
    {
        var first = rows.Rows[0];
        var titles = first.Way.Select(w => $"{w.Title}.{w.Cell.Column.Name}").Concat(first.Cells.Select(c => c.Column.Name)).ToList();
        var times = rows.Rows.Any(r => r.Times > 1);
        var hasActions = actions is not null && rows.Rows.Any(r => r.Key is not null);
        const double width = 150;
        var header = new StackPanel { Orientation = Orientation.Horizontal, Background = new SolidColorBrush(Color.FromRgb(0xEC, 0xEF, 0xF3)) };
        if (hasActions)
            header.Children.Add(new Border { Width = 110 });
        if (times)
            header.Children.Add(Title("Times", 60));
        foreach (var title in titles)
            header.Children.Add(Title(title, width));
        var list = new ListBox
        {
            ItemsSource = rows.Rows, MaxHeight = maxHeight, Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<RecordRow>((row, _) => row is null ? null : Line(row)),
        }.Named(name);
        if (select is not null)
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedItem is RecordRow row)
                    select(row);
            };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        return new Border
        {
            BorderBrush = LineBrush, BorderThickness = new Thickness(1),
            Child = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = new DockPanel { Children = { header.Docked(Dock.Top), list } } },
        };

        static Control Title(string text, double width) => new TextBlock { Text = text, Width = width, Margin = new Thickness(4, 3), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };

        Control Line(RecordRow row)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            if (hasActions)
                line.Children.Add(new Border { Width = 110, Child = actions!(row) });
            if (times)
                line.Children.Add(new TextBlock { Text = row.Times == 1 ? "" : $"× {row.Times}", Width = 60, Margin = new Thickness(4, 0) });
            foreach (var each in row.Way.Select(w => w.Cell).Concat(row.Cells))
                line.Children.Add(new Border { Width = width, Margin = new Thickness(4, 0), Child = cell(each), ClipToBounds = true });
            return line;
        }
    }
}

/// <summary>Which database this is, always in sight: the environment and the connection, in the environment's colour.</summary>
internal sealed class EnvironmentStrip : Border
{
    private readonly TextBlock _text = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

    public EnvironmentStrip()
    {
        Padding = new Thickness(8, 3);
        Child = _text;
        _text.Named("Environment");
    }

    public string Text => _text.Text ?? "";

    public void Show(WorldRuntime world, ObjectId? connectionId)
    {
        var connection = connectionId is { } id ? world.TryGetSnapshot(id) : null;
        var color = Colors.DimGray;
        if (connection is null)
            _text.Text = "No connection";
        else
        {
            var environment = connection.GetProperty("environment").AsString().Trim();
            var name = connection.Name ?? connection.TypeKey;
            _text.Text = (environment.Length == 0 ? name : $"{environment}  ·  {name}") + (connection.GetProperty("readOnly").AsBool() ? "" : "  ·  this connection isn't read-only; what is shown here only reads");
            if (Color.TryParse(connection.GetProperty("environmentColor").AsString().Trim(), out var chosen))
                color = chosen;
        }
        Background = new SolidColorBrush(color);
        // Readable on any colour.
        _text.Foreground = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B > 150 ? Brushes.Black : Brushes.White;
    }
}
