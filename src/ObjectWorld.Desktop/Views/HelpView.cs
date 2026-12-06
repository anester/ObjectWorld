using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views.Markdown;
using ObjectWorld.Hosting.Help;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// The help pane's content (spec 5 §5): Back, Forward and a search box on top; the topic tree (or the
/// search hits) and the rendered topic, beside each other when the pane is wide, else stacked.
/// </summary>
public sealed class HelpView : DockPanel
{
    /// <summary>At this width and above, the tree sits beside the topic instead of above it.</summary>
    public const double WideWidth = 640;

    /// <summary>The style class of C# editors, where F1 opens scripting help.</summary>
    public const string CodeEditorClass = "code-editor";

    private readonly HelpViewModel _help;
    private readonly Grid _body = new();
    private readonly Control _navigator;
    private readonly ScrollViewer _topicScroller;
    private bool _syncing;

    public HelpView(HelpViewModel help)
    {
        _help = help;
        var back = NavButton("ChevronLeft", "Back", help.GoBack);
        var forward = NavButton("ChevronRight", "Forward", help.GoForward);
        Search = new TextBox { PlaceholderText = "Search help", Margin = new Thickness(4, 0, 0, 0) };
        AutomationProperties.SetName(Search, "Search help");
        Search.TextChanged += (_, _) => help.Query = Search.Text ?? "";
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Children = { Docked(back, Dock.Left), Docked(forward, Dock.Left), Search } };
        SetDock(top, Dock.Top);

        Tree = new TreeView
        {
            ItemsSource = null, // filled on first show: the catalog is read lazily
            ItemTemplate = new FuncTreeDataTemplate<HelpTreeNode>((node, _) => new TextBlock { Text = node.Title, FontWeight = node.Topic is null ? FontWeight.SemiBold : FontWeight.Normal }, node => node.Children),
        };
        AutomationProperties.SetName(Tree, "Help topics");
        Tree.SelectionChanged += (_, _) =>
        {
            if (!_syncing && Tree.SelectedItem is HelpTreeNode { Topic: { } topic })
                help.Open(topic.Id);
        };
        Hits = new ListBox
        {
            IsVisible = false,
            ItemTemplate = new FuncDataTemplate<HelpHit>((hit, _) => hit is null ? new TextBlock() : new StackPanel
            {
                Spacing = 1,
                Children =
                {
                    new TextBlock { Text = hit.Topic.Title, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = hit.Snippet.Replace("**", ""), TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.Gray, MaxHeight = 48 },
                },
            }),
        };
        AutomationProperties.SetName(Hits, "Search results");
        Hits.SelectionChanged += (_, _) =>
        {
            if (Hits.SelectedItem is HelpHit hit)
                help.Open(hit.Topic.Id);
        };
        _navigator = new Panel { Children = { Tree, Hits } };

        Topic = new MarkdownView { Margin = new Thickness(4, 0, 8, 8) };
        Topic.LinkClicked += (_, target) => help.FollowLink(target);
        Topic.ImageResolver = ResolveImage;
        _topicScroller = new ScrollViewer { Content = Topic, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(_topicScroller, "Help topic");

        Children.Add(top);
        Children.Add(_body);
        _body.Children.Add(_navigator);
        _body.Children.Add(_topicScroller);
        SizeChanged += (_, _) => Arrange();
        Arrange();

        // The mouse's back and forward buttons.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            var properties = e.GetCurrentPoint(this).Properties;
            if (properties.IsXButton1Pressed) { help.GoBack(); e.Handled = true; }
            else if (properties.IsXButton2Pressed) { help.GoForward(); e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        help.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(HelpViewModel.Markdown):
                    ShowTopic();
                    break;
                case nameof(HelpViewModel.Hits) or nameof(HelpViewModel.IsSearching):
                    Hits.ItemsSource = help.Hits;
                    Hits.IsVisible = help.IsSearching;
                    Tree.IsVisible = !help.IsSearching;
                    break;
                case nameof(HelpViewModel.CanGoBack) or nameof(HelpViewModel.CanGoForward):
                    back.IsEnabled = help.CanGoBack;
                    forward.IsEnabled = help.CanGoForward;
                    break;
            }
        };
        back.IsEnabled = help.CanGoBack;
        forward.IsEnabled = help.CanGoForward;
        AttachedToVisualTree += (_, _) =>
        {
            Tree.ItemsSource ??= help.Tree;
            ShowTopic();
        };
    }

    public TextBox Search { get; }
    public TreeView Tree { get; }
    public ListBox Hits { get; }
    public MarkdownView Topic { get; }

    /// <summary>True when the tree sits beside the topic.</summary>
    public bool IsWide { get; private set; }

    private void ShowTopic()
    {
        if (Topic.Markdown != _help.Markdown)
        {
            Topic.Markdown = _help.Markdown;
            _topicScroller.Offset = default;
        }
        SelectInTree();
    }

    /// <summary>Highlights the open topic in the tree, without opening it again.</summary>
    private void SelectInTree()
    {
        if (_help.Current is not { } current || Tree.ItemsSource is null)
            return;
        var node = Find(_help.Tree, current.Id);
        if (node is null || ReferenceEquals(Tree.SelectedItem, node))
            return;
        _syncing = true;
        try
        {
            Tree.SelectedItem = node;
        }
        finally
        {
            _syncing = false;
        }
    }

    private static HelpTreeNode? Find(IEnumerable<HelpTreeNode> nodes, string id)
    {
        foreach (var node in nodes)
        {
            if (node.Topic?.Id == id)
                return node;
            if (Find(node.Children, id) is { } found)
                return found;
        }
        return null;
    }

    private void Arrange()
    {
        var wide = Bounds.Width >= WideWidth;
        if (wide == IsWide && _body.ColumnDefinitions.Count + _body.RowDefinitions.Count > 0)
            return;
        IsWide = wide;
        _body.ColumnDefinitions.Clear();
        _body.RowDefinitions.Clear();
        if (wide)
        {
            _body.ColumnDefinitions = new ColumnDefinitions("240,*");
            Grid.SetColumn(_navigator, 0);
            Grid.SetRow(_navigator, 0);
            Grid.SetColumn(_topicScroller, 1);
            Grid.SetRow(_topicScroller, 0);
        }
        else
        {
            _body.RowDefinitions = new RowDefinitions("2*,3*");
            Grid.SetRow(_navigator, 0);
            Grid.SetColumn(_navigator, 0);
            Grid.SetRow(_topicScroller, 1);
            Grid.SetColumn(_topicScroller, 0);
        }
        _navigator.Margin = wide ? new Thickness(0, 0, 6, 0) : new Thickness(0, 0, 0, 6);
    }

    /// <summary><c>help-image:</c> resources are looked up in the assemblies that registered help (none ship images yet).</summary>
    private static IImage? ResolveImage(string resource) => null;

    private static Button NavButton(string icon, string name, Action action)
    {
        var button = new Button
        {
            Content = Icons.Create(icon, 14),
            Padding = new Thickness(6, 2),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    private static Control Docked(Control control, Dock dock)
    {
        SetDock(control, dock);
        return control;
    }
}
