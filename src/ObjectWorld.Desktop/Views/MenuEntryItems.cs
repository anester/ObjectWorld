using Avalonia.Controls;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>Turns the shared object menu (Spec 30) into Avalonia menu items.</summary>
public static class MenuEntryItems
{
    public static List<object> Create(IEnumerable<MenuEntry> entries)
    {
        var items = new List<object>();
        foreach (var entry in entries)
        {
            if (entry.IsSeparator)
            {
                if (items.Count > 0 && items[^1] is not Separator)
                    items.Add(new Separator());
                continue;
            }
            var item = new MenuItem { Header = entry.Header, IsEnabled = entry.Enabled };
            Avalonia.Automation.AutomationProperties.SetName(item, entry.Header);
            if (entry.Children is { } children)
                item.ItemsSource = Create(children);
            else if (entry.Run is { } run)
                item.Click += async (_, _) => await run();
            items.Add(item);
        }
        if (items.Count > 0 && items[^1] is Separator)
            items.RemoveAt(items.Count - 1);
        return items;
    }
}
