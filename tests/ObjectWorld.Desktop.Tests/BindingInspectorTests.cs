using Avalonia.Headless.XUnit;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Desktop.Views;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 17 §1: Bind… and Remove binding in the inspector.</summary>
public sealed class BindingInspectorTests : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly ScriptingViewModel _scripting;
    private readonly FakeDialogs _dialogs = new();

    public BindingInspectorTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        _scripting = new ScriptingViewModel(_shell, environment.CreateCompiler(), catalog: environment.Catalog);
    }

    public void Dispose()
    {
        _shell.World.Close();
        _scripting.Dispose();
    }

    private PropertyRow Row(string key) => _shell.Inspector.Properties.Single(r => r.Key == key);

    private void Settle()
    {
        _shell.Dispatcher().RunPending();
        _shell.PumpUntil(() => !_scripting.Session.Bindings.Busy);
    }

    [AvaloniaFact]
    public async Task Bind_MakesTheRowReadOnly_AndRemoveFreesIt()
    {
        var source = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        _shell.Run(new RenameCommand(source, "Source"));
        _shell.Run(new SetPropertyCommand(source, PropertyKeys.Text, WorldValue.Of("from source")));
        var target = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        _shell.SelectedId = target;
        var view = new InspectorView(_shell.Inspector, _dialogs);

        _dialogs.Prompts.Enqueue("{Source.text}");
        Assert.True(await _shell.Inspector.BindAsync(Row(PropertyKeys.Text), _dialogs));
        Settle();

        var row = Row(PropertyKeys.Text);
        Assert.True(row.IsBound);
        Assert.Equal("from source", row.Text);
        row.Text = "typed";
        Assert.False(row.Commit());

        Assert.True(_shell.Inspector.RemoveBinding(row, PropertyKeys.Text));
        Assert.False(row.IsBound);
        row.Text = "typed";
        Assert.True(row.Commit());
        Assert.NotNull(view.Content);
    }

    [AvaloniaFact]
    public async Task RefusedAndFailingBindings_AreShownOnTheRow()
    {
        var label = _shell.CreateFromPalette(TypeKeys.Label).ObjectId!.Value;
        _shell.Run(new RenameCommand(label, "Me"));
        _shell.SelectedId = label;

        _dialogs.Prompts.Enqueue("{Me.text}");
        Assert.False(await _shell.Inspector.BindAsync(Row(PropertyKeys.Text), _dialogs));
        Assert.Contains("cycle", Row(PropertyKeys.Text).BindError);

        _dialogs.Prompts.Enqueue("{Nobody.text}");
        Assert.True(await _shell.Inspector.BindAsync(Row(PropertyKeys.Text), _dialogs));
        Settle();
        Settle();

        Assert.Contains("Nobody", Assert.Single(Row(PropertyKeys.Text).Bindings).Error);
    }
}
