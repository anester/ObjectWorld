using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Core.Values;
using ObjectWorld.Scripting;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 32 §1: <c>{state:Object.key}</c> in a binding.</summary>
public sealed class StateBindingTests : IDisposable
{
    private static readonly ScriptCompiler Compiler = new();
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly ManualDispatcher _dispatcher = new();
    private readonly WorldRuntime _world;
    private readonly ScriptingSession _session;
    private readonly SqliteWorldState _state = new(null);
    private readonly ObjectId _label;
    private readonly ObjectId _owner;

    public StateBindingTests()
    {
        _world = WorldRuntime.CreateNew(_dispatcher);
        _session = new ScriptingSession(_world, Compiler, trusted: true) { State = _state };
        _owner = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "Counter")).ObjectId!.Value;
        _label = _world.ExecuteOrThrow(new CreateObjectCommand(TypeKeys.Label, "Shown")).ObjectId!.Value;
    }

    public void Dispose()
    {
        _world.Close();
        _session.Dispose();
        _state.Dispose();
    }

    private string Text => _world.GetSnapshot(_label).GetProperty(PropertyKeys.Text).AsString();

    private void Settle()
    {
        _dispatcher.RunPending();
        Assert.True(_dispatcher.RunUntil(() => !_session.Bindings.Busy, Timeout), "Timed out.");
    }

    private void Bind(string text) => _world.ExecuteOrThrow(new SetBindingCommand(_label, PropertyKeys.Text, text));

    [Fact]
    public void MissingKey_ReadsEmpty_WithANote_ThenFollowsWrites()
    {
        Bind("n = {state:Counter.n}");
        Settle();

        Assert.Equal("n = ", Text);
        Assert.Equal("no value yet", _session.Bindings.NoteFor(_label, PropertyKeys.Text));

        _state.SetValue(ScriptState.ObjectScope(_owner), "n", "5");
        Settle();

        Assert.Equal("n = 5", Text);
        Assert.Null(_session.Bindings.NoteFor(_label, PropertyKeys.Text));
    }

    [Fact]
    public void SharedKeys_AndRemoval_Follow()
    {
        Bind("{state:shared.mode}");
        _state.SetValue(ScriptState.SharedScope, "mode", "\"dark\"");
        Settle();
        Assert.Equal("dark", Text);

        _state.RemoveValue(ScriptState.SharedScope, "mode");
        Settle();
        Assert.Equal("", Text);
    }

    [Fact]
    public void ValueStored_BeforeTheBinding_ShowsAfterARestart()
    {
        _state.SetValue(ScriptState.ObjectScope(_owner), "n", "7");
        Bind("{state:Counter.n}");
        Settle();

        Assert.Equal("7", Text);
    }

    [Fact]
    public void UnknownObject_IsAnError()
    {
        Bind("{state:Nobody.n}");
        Settle();

        Assert.Contains("Nobody", _session.Bindings.ErrorFor(_label, PropertyKeys.Text));
    }

    [Fact]
    public void UntrustedWorld_ShowsTheDefault()
    {
        _session.Trusted = false;
        Bind("{state:shared.mode}");
        _state.SetValue(ScriptState.SharedScope, "mode", "\"dark\"");
        Settle();

        Assert.Equal("Label", Text); // the property's own default
        Assert.False(_session.Bindings.Enabled);
    }

    [Fact]
    public void Apps_HaveNoState_ForBindings()
    {
        using var appSession = new ScriptingSession(_world, Compiler, trusted: true);

        Assert.Null(appSession.State);
        Assert.Null(appSession.Bindings.State);
    }
}
