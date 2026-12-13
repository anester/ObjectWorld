using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>Pick a script, fill in its parameters, run it. A log viewer shows what it writes.</summary>
public sealed class ScriptRunnerView : ObjectView
{
    private readonly ComboBox _scripts = new() { PlaceholderText = "Script", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _fields = new() { Spacing = 4 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly StackPanel _content;
    private readonly List<(ScriptParameter Parameter, Control Input)> _inputs = [];

    public ScriptRunnerView(IRenderContext context, ObjectId id) : base(context, id)
    {
        AutomationProperties.SetName(_scripts, "Script");
        _scripts.DropDownOpened += (_, _) => Guard(() => { Refresh(); return Task.CompletedTask; });
        _scripts.SelectionChanged += (_, _) => Guard(ShowParametersAsync);
        var run = new Button { Content = "Run", FontSize = 12, Padding = new(8, 2) };
        run.Click += (_, _) => Guard(RunAsync);
        var stop = new Button { Content = "Stop", FontSize = 12, Padding = new(8, 2) };
        stop.Click += (_, _) => Guard(() => { Runner()?.Stop(); return Task.CompletedTask; });
        _content = new StackPanel
        {
            Margin = new(8),
            Spacing = 6,
            Children = { _scripts, _fields, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { run, stop } }, _status },
        };
        SetContent(new Border { Background = Brushes.White, BorderBrush = Brushes.Silver, BorderThickness = new(1), Child = new ScrollViewer { Content = _content } });
    }

    protected override Control InteractiveContent => _content;

    public string StatusText => _status.Text ?? "";

    protected override void Update(ObjectSnapshot snapshot) => Guard(() => { Refresh(); return Task.CompletedTask; });

    private IScriptRunner? Runner() =>
        !Context.World.IsClosed && Context.World.Contains(Id) && Context.World.RuntimeProvider is not null ? Context.World.GetRuntime<IScriptRunner>(Id) : null;

    private void Refresh()
    {
        if (Runner() is not { } runner)
            return;
        var scripts = runner.Scripts;
        if (_scripts.ItemsSource is IReadOnlyList<string> old && old.SequenceEqual(scripts))
            return;
        var selected = _scripts.SelectedItem;
        _scripts.ItemsSource = scripts;
        _scripts.SelectedItem = selected;
    }

    private async Task ShowParametersAsync()
    {
        _inputs.Clear();
        _fields.Children.Clear();
        _status.Text = "";
        if (_scripts.SelectedItem is not string script || Runner() is not { } runner)
            return;
        var parameters = await runner.ParametersAsync(script);
        if (!Equals(_scripts.SelectedItem, script))
            return;
        foreach (var parameter in parameters)
        {
            var label = parameter.Mandatory ? parameter.Name + " (required)" : parameter.Name;
            Control input = parameter.IsSwitch
                ? new CheckBox { Content = label, FontSize = 12 }
                : new TextBox { PlaceholderText = label, FontSize = 12, MinHeight = 26, PasswordChar = parameter.IsSecret ? '•' : default };
            AutomationProperties.SetName(input, parameter.Name);
            _inputs.Add((parameter, input));
            _fields.Children.Add(input);
        }
    }

    private async Task RunAsync()
    {
        if (_scripts.SelectedItem is not string script || Runner() is not { } runner)
            return;
        var arguments = new Dictionary<string, string>();
        foreach (var (parameter, input) in _inputs)
        {
            if (input is CheckBox { IsChecked: true })
                arguments[parameter.Name] = "true";
            else if (input is TextBox { Text.Length: > 0 } box)
                arguments[parameter.Name] = box.Text;
            else if (parameter.Mandatory)
                throw new InvalidOperationException($"{parameter.Name} is required.");
        }
        _status.Text = "Running…";
        var code = await runner.RunAsync(script, arguments);
        _status.Text = code is null ? "Not run." : $"Finished with exit code {code}.";
    }

    private async void Guard(Func<Task> run)
    {
        try
        {
            await run();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _status.Text = ex.Message;
        }
    }
}
