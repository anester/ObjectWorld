using Avalonia;
using Avalonia.Controls;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>Script handle of a Connection bar: which database a page looks in, and the way to another.</summary>
public sealed class ConnectionBarObject(WorldRuntime world, ObjectId id) : VisualObject(world, id)
{
    /// <summary>The key of this type.</summary>
    public const string Type = "sqltools.connectionbar";

    internal static ObjectTypeDefinition Definition { get; } = new(Type, "Connection bar", isVisual: true, isUserCreatable: true, ContainmentKind.None, BuiltInTypes.GeometryProperties(720, 36))
    {
        Category = "Data",
        Icon = "PlugConnected",
        ReferenceSlots = [new ReferenceSlotDefinition("connection") { Description = "The database everything beside this bar looks in.", TargetCapability = SqlTypes.ConnectionCapability }],
    };

    /// <summary>The connection, or null.</summary>
    public ObjectId? Connection => TryGetReference("connection");

    /// <summary>Has everything on the page look in another database, by the connection's name, and looks up the same values there.</summary>
    public Task SwitchTo(string connection)
    {
        var chosen = PageConnections.Choices(World, Id).FirstOrDefault(c => string.Equals(c.Name, connection, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"There is no connection '{connection}' that everything on this page can use.", nameof(connection));
        return PageConnections.SwitchAsync(World, Id, chosen.Id, World.Invoke);
    }
}

/// <summary>One connection for a page: everything in the bar's container, and the data sources that is shown there.</summary>
internal static class PageConnections
{
    /// <summary>The objects of the bar's page that have a connection, the bar among them.</summary>
    public static IReadOnlyList<ObjectSnapshot> Members(WorldRuntime world, ObjectId bar)
    {
        var objects = world.CaptureSnapshot().Objects;
        if (!objects.TryGetValue(bar, out var start) || start.ParentId is not { } page)
            return [];
        var seen = new HashSet<ObjectId>();
        var next = new Stack<ObjectId>(objects[page].Children);
        while (next.TryPop(out var id))
        {
            if (!seen.Add(id) || !objects.TryGetValue(id, out var o))
                continue;
            foreach (var other in o.Children.Concat(o.References.Values))
                next.Push(other);
        }
        return [.. seen.Select(objects.GetValueOrDefault).OfType<ObjectSnapshot>().Where(o => SlotOf(world, o) is not null)];
    }

    private static ReferenceSlotDefinition? SlotOf(WorldRuntime world, ObjectSnapshot o) =>
        world.Types.TryGet(o.TypeKey, out var type)
            ? type.ReferenceSlots.FirstOrDefault(s => s.Name == "connection" && (s.TargetCapability == SqlTypes.ConnectionCapability
                || s.TargetTypes.Any(t => world.Types.TryGet(t, out var target) && target.Capabilities.Contains(SqlTypes.ConnectionCapability))))
            : null;

    /// <summary>The connections that every object of the page can use: a query of one kind of database can't run on another.</summary>
    public static IReadOnlyList<ConnectionChoice> Choices(WorldRuntime world, ObjectId bar)
    {
        var slots = Members(world, bar).Select(m => SlotOf(world, m)!).ToList();
        return [.. SchemaBrowserModel.FindConnections(world).Where(c => world.TryGetSnapshot(c.Id) is { } connection && slots.All(s => s.TargetTypes.Length == 0 || s.TargetTypes.Contains(connection.TypeKey)))];
    }

    /// <summary>Switches everything, forgets what was shown, and looks up the same starting values again.</summary>
    public static Task SwitchAsync(WorldRuntime world, ObjectId bar, ObjectId connection, Func<WorldCommand, CommandResult> run)
    {
        var members = Members(world, bar).Where(m => m.References.GetValueOrDefault("connection") != connection).ToList();
        foreach (var member in members)
            if (run(new SetReferenceCommand(member.Id, "connection", connection)) is { Succeeded: false } failed)
                throw new InvalidOperationException(failed.Error);
        var work = new List<Task>();
        foreach (var member in members)
        {
            if (member.TypeKey == RecordExplorerObject.Type)
                work.Add(world.GetRuntime<RecordExplorerRuntime>(member.Id).SwitchAsync());
            else if (member.TypeKey == RecordTableObject.Type)
                work.Add(world.GetRuntime<RecordTableRuntime>(member.Id).SwitchAsync());
            else if (member.TypeKey != ConnectionBarObject.Type && world.GetRuntime<SqlQueryRuntime>(member.Id) is { Current: not null } query)
            {
                query.Clear();
                work.Add(Quietly(query.RunAsync(null, CancellationToken.None)));
            }
        }
        return Task.WhenAll(work);

        // The query object says itself what went wrong.
        static async Task Quietly(Task task)
        {
            try { await task.ConfigureAwait(false); }
            catch (Exception) { }
        }
    }
}

/// <summary>The bar: the environment in its colour, and a drop-down with the connections.</summary>
public sealed class ConnectionBarView : ObjectView
{
    private readonly EnvironmentStrip _environment = new();
    private readonly ComboBox _connections = new ComboBox { MinWidth = 180, PlaceholderText = "Choose a connection" }.Named("Connection");
    private readonly DockPanel _content = new();
    private bool _syncing;

    public ConnectionBarView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _content.Children.Add(_connections.Docked(Dock.Right));
        _content.Children.Add(_environment);
        _connections.SelectionChanged += (_, _) =>
        {
            if (_syncing || _connections.SelectedItem is not ConnectionChoice chosen)
                return;
            try { _ = PageConnections.SwitchAsync(Context.World, Id, chosen.Id, Context.Run); }
            catch (Exception ex) when (ex is InvalidOperationException or WorldException) { Context.ReportError(ex.Message, Id); }
        };
        _connections.DropDownOpened += (_, _) => Fill();
        SetContent(_content);
        context.World.Changed += OnWorldChanged;
        Fill();
    }

    protected override Control InteractiveContent => _content;

    protected override void Update(ObjectSnapshot snapshot) => Fill();

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        // Another name, environment or colour of a connection.
        if (!IsDisposed && change.ObjectId == Context.World.TryGetSnapshot(Id)?.References.GetValueOrDefault("connection"))
            Fill();
    }

    private void Fill()
    {
        var current = Context.World.TryGetSnapshot(Id)?.References.GetValueOrDefault("connection");
        _environment.Show(Context.World, current);
        var choices = PageConnections.Choices(Context.World, Id);
        _syncing = true;
        if (_connections.ItemsSource is not IReadOnlyList<ConnectionChoice> shown || !shown.SequenceEqual(choices))
            _connections.ItemsSource = choices;
        _connections.SelectedItem = choices.FirstOrDefault(c => c.Id == current);
        _syncing = false;
    }

    public override void Dispose()
    {
        Context.World.Changed -= OnWorldChanged;
        base.Dispose();
    }
}
