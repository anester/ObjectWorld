using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

public sealed class SecretsWindow : Window
{
    public SecretsWindow(SecretsViewModel model)
    {
        Title = "Secrets";
        Width = 520;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var list = new ListBox
        {
            ItemsSource = model.Names,
            ItemTemplate = new FuncDataTemplate<string>((name, _) =>
            {
                var delete = new Button { Content = "Delete", Padding = new Thickness(6, 1) };
                delete.Click += (_, _) => model.Delete(name!);
                return new DockPanel
                {
                    Children =
                    {
                        WithDock(delete, Dock.Right),
                        new TextBlock { Text = $"{name}   ••••••", VerticalAlignment = VerticalAlignment.Center },
                    },
                };
            }),
        };

        var name = new TextBox { PlaceholderText = "Name, e.g. orders-db" };
        name.TextChanged += (_, _) => model.Name = name.Text ?? "";
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is string selected)
                name.Text = selected;
        };
        var value = new TextBox { PlaceholderText = "Value (connection string, API key…)", PasswordChar = '•', RevealPassword = false };
        value.TextChanged += (_, _) => model.Value = value.Text ?? "";
        var save = new Button { Content = "Save" };
        save.Click += (_, _) =>
        {
            if (model.Save())
                value.Text = "";
        };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap };
        model.PropertyChanged += (_, _) =>
        {
            message.Text = model.Message;
            message.Foreground = model.IsError ? new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)) : Brushes.Gray;
        };

        var editor = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(0, 12, 0, 0),
            Children =
            {
                new TextBlock { Text = "Add or replace a secret", FontWeight = FontWeight.SemiBold },
                name,
                value,
                save,
                message,
            },
        };

        Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                WithDock(new TextBlock { Text = model.Guidance, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 12) }, Dock.Top),
                WithDock(editor, Dock.Bottom),
                list,
            },
        };
    }

    private static Control WithDock(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }
}
