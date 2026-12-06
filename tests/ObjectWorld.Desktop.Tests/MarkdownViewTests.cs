using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using ObjectWorld.Desktop.Views.Markdown;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 5 §4: the Markdown view renders headlessly, links raise events and code copies.</summary>
public sealed class MarkdownViewTests
{
    private const string Sample = """
        # Title

        Some **bold** text with `code`, a [topic](help:shell/ribbon), a [site](https://example.com)
        and a [file](C:/secret.txt).

        ```csharp
        var x = 1;
        ```

        - one
          1. nested

        | A | B |
        |---|---|
        | 1 | 2 |

        > quoted

        ---

        ![missing](help-image:none.png) ![web](https://example.com/a.png)
        """;

    private static (Window Window, MarkdownView View) Show(Action<MarkdownView>? setup = null)
    {
        var view = new MarkdownView();
        setup?.Invoke(view);
        view.Markdown = Sample;
        var window = new Window { Width = 500, Height = 800, Content = new ScrollViewer { Content = view } };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    [AvaloniaFact]
    public void Renders_EveryBlock_WithSelectableText()
    {
        var (window, view) = Show();
        Assert.Equal(8, view.Children.Count);
        var heading = Assert.IsType<SelectableTextBlock>(view.Children[0]);
        Assert.Equal("Title", AutomationProperties.GetName(heading));
        Assert.Equal(1, AutomationProperties.GetHeadingLevel(heading));
        Assert.True(view.Bounds.Height > 100);
        Assert.Contains(view.GetLogicalDescendants().OfType<SelectableTextBlock>(), t => t.Text == "var x = 1;");
        window.Close();
    }

    [AvaloniaFact]
    public void OnlyHelpAndWebTargets_BecomeLinks()
    {
        var clicked = new List<string>();
        var (window, view) = Show(v => v.LinkClicked += (_, target) => clicked.Add(target));
        var links = view.GetLogicalDescendants().OfType<HyperlinkButton>().ToList();
        Assert.Equal(["topic", "site"], links.Select(AutomationProperties.GetName));
        foreach (var link in links)
            link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(["help:shell/ribbon", "https://example.com"], clicked);
        window.Close();
    }

    [AvaloniaFact]
    public void Images_OnlyHelpImages_ThroughTheResolver()
    {
        var asked = new List<string>();
        var (window, view) = Show(v => v.ImageResolver = name =>
        {
            asked.Add(name);
            return null; // not found: the alt text shows
        });
        Assert.Equal(["none.png"], asked);
        Assert.Empty(view.GetLogicalDescendants().OfType<Image>());
        window.Close();
    }

    [AvaloniaFact]
    public async Task CopyButton_CopiesTheCode()
    {
        string? copied = null;
        var (window, view) = Show(v => v.CopyText = text =>
        {
            copied = text;
            return Task.CompletedTask;
        });
        var copy = view.GetLogicalDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Copy code");
        copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Yield();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("var x = 1;", copied);
        window.Close();
    }
}
