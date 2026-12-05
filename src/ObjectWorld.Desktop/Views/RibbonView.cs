using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// The two ribbons under the menu bar (docs/ribbon-spec.md): favorites, with overflow into "»", and a
/// row of dropdowns, one per group, where every item has a star to pin it.
/// </summary>
public sealed class RibbonView : UserControl
{
    private const double OverflowButtonWidth = 40;

    private readonly RibbonViewModel _ribbon;
    private readonly StackPanel _favorites = new() { Orientation = Orientation.Horizontal, ClipToBounds = true };
    private readonly DropDownButton _overflow = new() { Content = "»", IsVisible = false, Margin = new Thickness(2), Padding = new Thickness(8, 4) };
    private readonly TextBlock _emptyHint = new()
    {
        Text = "Star a tool in the menus below to pin it here.",
        Foreground = Brushes.Gray,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(6, 0),
    };
    private readonly StackPanel _groups = new() { Orientation = Orientation.Horizontal };
    private readonly Grid _favoritesRow;

    public RibbonView(RibbonViewModel ribbon)
    {
        _ribbon = ribbon;
        ToolTip.SetTip(_overflow, "More favorites");

        _favoritesRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 36 };
        _favoritesRow.Children.Add(_favorites);
        _favoritesRow.Children.Add(_emptyHint);
        Grid.SetColumn(_overflow, 1);
        _favoritesRow.Children.Add(_overflow);
        _favoritesRow.SizeChanged += (_, _) => LayoutFavorites();

        var groupsRow = new ScrollViewer
        {
            Content = _groups,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        Content = new StackPanel
        {
            Margin = new Thickness(8, 4, 8, 6),
            Spacing = 2,
            Children =
            {
                _favoritesRow,
                new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)) },
                groupsRow,
            },
        };

        _ribbon.Favorites.CollectionChanged += (_, _) => BuildFavorites();
        _ribbon.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RibbonViewModel.Groups))
                BuildGroups();
        };
        BuildFavorites();
        BuildGroups();
    }

    /// <summary>The favorite buttons, in order, including any currently moved into overflow.</summary>
    public IReadOnlyList<Control> FavoriteButtons => [.. _favorites.Children];

    /// <summary>Favorites that did not fit and are offered from "»".</summary>
    public IReadOnlyList<ShellCommand> Overflowed { get; private set; } = [];

    public IReadOnlyList<DropDownButton> GroupButtons => [.. _groups.Children.OfType<DropDownButton>()];

    private void BuildFavorites()
    {
        _favorites.Children.Clear();
        foreach (var command in _ribbon.Favorites)
            _favorites.Children.Add(FavoriteButton(command));
        _emptyHint.IsVisible = _ribbon.Favorites.Count == 0;
        LayoutFavorites();
    }

    private Control FavoriteButton(ShellCommand command)
    {
        Control button;
        if (command.IsToggle)
        {
            var toggle = new ToggleButton { Content = ButtonContent(command), Tag = command.Id };
            toggle.Click += async (_, _) =>
            {
                await _ribbon.ExecuteAsync(command);
                toggle.IsChecked = command.IsChecked; // the shell's state, not the click's
            };
            Bind(toggle, command, () => toggle.IsChecked = command.IsChecked);
            button = toggle;
        }
        else
        {
            var plain = new Button { Content = ButtonContent(command), Tag = command.Id };
            plain.Click += async (_, _) => await _ribbon.ExecuteAsync(command);
            Bind(plain, command, () => { });
            button = plain;
        }
        button.Margin = new Thickness(2);
        Avalonia.Automation.AutomationProperties.SetName(button, command.Label); // the content is icon + text
        if (command.Description is { } description)
            ToolTip.SetTip(button, description);

        var remove = new MenuItem { Header = "Remove from favorites" };
        remove.Click += (_, _) => _ribbon.RemoveFavorite(command.Id);
        var left = new MenuItem { Header = "Move left" };
        left.Click += (_, _) => _ribbon.MoveFavorite(command.Id, -1);
        var right = new MenuItem { Header = "Move right" };
        right.Click += (_, _) => _ribbon.MoveFavorite(command.Id, +1);
        button.ContextMenu = new ContextMenu { ItemsSource = new[] { remove, left, right } };
        return button;
    }

    /// <summary>Icon and label, or just the label when the command has no icon.</summary>
    private static object ButtonContent(ShellCommand command) =>
        command.Icon is { } icon ? Icons.WithText(icon, command.Label) : command.Label;

    /// <summary>Keeps a control's enabled state (and <paramref name="sync"/>) following the command while it is shown.</summary>
    private static void Bind(Control control, ShellCommand command, Action sync)
    {
        void Apply()
        {
            control.IsEnabled = command.IsEnabled;
            sync();
        }
        void OnChanged(object? sender, PropertyChangedEventArgs e) => Apply();
        control.AttachedToVisualTree += (_, _) => { command.PropertyChanged += OnChanged; Apply(); };
        control.DetachedFromVisualTree += (_, _) => command.PropertyChanged -= OnChanged;
        Apply();
    }

    /// <summary>Shows the favorites that fit; the rest go into the overflow menu.</summary>
    private void LayoutFavorites()
    {
        var available = _favoritesRow.Bounds.Width;
        if (available <= 0)
            return;
        var used = 0.0;
        var overflowed = new List<ShellCommand>();
        var buttons = _favorites.Children.ToList();
        for (var i = 0; i < buttons.Count; i++)
        {
            var button = buttons[i];
            button.IsVisible = true;
            button.Measure(Size.Infinity);
            var width = button.DesiredSize.Width;
            // Reserve room for "»" unless this is the last button and everything fits.
            var limit = i == buttons.Count - 1 && overflowed.Count == 0 ? available : available - OverflowButtonWidth;
            if (overflowed.Count == 0 && used + width <= limit)
            {
                used += width;
                continue;
            }
            button.IsVisible = false;
            overflowed.Add(_ribbon.Favorites[i]);
        }
        Overflowed = overflowed;
        _overflow.IsVisible = overflowed.Count > 0;
        _overflow.Flyout = overflowed.Count == 0 ? null : MenuFor(overflowed);
    }

    private void BuildGroups()
    {
        _groups.Children.Clear();
        foreach (var group in _ribbon.Groups)
        {
            var button = new DropDownButton
            {
                Content = Icons.WithText(RibbonGroups.Icon(group.Name), group.Name),
                Tag = group.Name,
                Margin = new Thickness(2),
                Padding = new Thickness(10, 4),
            };
            button.Flyout = MenuFor(group.Commands);
            Avalonia.Automation.AutomationProperties.SetName(button, group.Name);
            _groups.Children.Add(button);
        }
    }

    /// <summary>
    /// A menu whose items exist from the start; opening only refreshes their stars, checks and dimming.
    /// (Filling an empty menu while it opens leaves it closed on real windows: the flyout decides it has
    /// nothing to show before the Opening handler runs.)
    /// </summary>
    private MenuFlyout MenuFor(IReadOnlyList<ShellCommand> commands)
    {
        var items = MenuItems(commands);
        var flyout = new MenuFlyout { ItemsSource = items };
        flyout.Opening += (_, _) =>
        {
            _ribbon.RefreshState();
            for (var i = 0; i < items.Count; i++)
                UpdateItem(items[i], commands[i]);
        };
        return flyout;
    }

    private void UpdateItem(MenuItem item, ShellCommand command)
    {
        var header = (Grid)item.Header!;
        header.Children.OfType<TextBlock>().Single().Opacity = command.IsEnabled ? 1 : 0.45;
        var star = header.Children.OfType<Button>().Single();
        var favorite = _ribbon.IsFavorite(command.Id);
        star.Content = favorite ? "★" : "☆";
        ToolTip.SetTip(star, favorite ? "Remove from favorites" : "Add to favorites");
        if (command.IsToggle)
            item.IsChecked = command.IsChecked;
    }

    /// <summary>
    /// The menu items for a group: label (dimmed when the command can't run now) and a star. Items stay
    /// enabled so a currently unavailable command can still be pinned.
    /// </summary>
    public IReadOnlyList<MenuItem> MenuItems(IReadOnlyList<ShellCommand> commands) =>
        [.. commands.Select(command =>
        {
            var star = new Button
            {
                Content = _ribbon.IsFavorite(command.Id) ? "★" : "☆",
                Padding = new Thickness(6, 0),
                Margin = new Thickness(16, 0, 0, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Tag = command.Id,
            };
            ToolTip.SetTip(star, _ribbon.IsFavorite(command.Id) ? "Remove from favorites" : "Add to favorites");
            star.Click += (_, e) =>
            {
                _ribbon.ToggleFavorite(command.Id);
                star.Content = _ribbon.IsFavorite(command.Id) ? "★" : "☆";
                e.Handled = true;
            };
            var label = new TextBlock { Text = command.Label, VerticalAlignment = VerticalAlignment.Center, Opacity = command.IsEnabled ? 1 : 0.45 };
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { label, star } };
            Grid.SetColumn(star, 1);

            var item = new MenuItem { Header = header, Tag = command.Id };
            Avalonia.Automation.AutomationProperties.SetName(item, command.Label); // the header is a grid with a star
            if (command.Icon is { } icon)
                item.Icon = Icons.Create(icon);
            if (command.IsToggle)
            {
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = command.IsChecked;
            }
            if (command.Description is { } description)
                ToolTip.SetTip(item, description);
            item.Click += async (_, _) => await _ribbon.ExecuteAsync(command);
            return item;
        })];
}
