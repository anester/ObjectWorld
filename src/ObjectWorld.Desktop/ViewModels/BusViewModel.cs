using System.Text.RegularExpressions;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>One line of the queue list.</summary>
public sealed record BusQueueRow(string Name, string Type, int Waiting, int Failed)
{
    public string Text => $"{Name} ({Type}, {Waiting} waiting{(Failed > 0 ? $", {Failed} failed" : "")})";
}

/// <summary>A <c>Bus.Publish</c> or <c>Bus.Subscribe</c> call found in code. <see cref="Queue"/> is null when the name isn't a literal.</summary>
public sealed record BusCodeUse(bool IsPublish, string? Queue, string Where, ObjectId? Object)
{
    public string Text => $"{Where}{(Queue is null ? " (queue decided at run time)" : "")}";
}

/// <summary>
/// The Bus pane (Spec 14 §5): every queue with its type and waiting messages; for the selected one, the
/// publishers and subscribers found in code, who is live now, recent messages, the Failed list, and
/// send a test message, Purge and Retry. Names used in code with no Queue object are listed to create.
/// </summary>
public sealed partial class BusViewModel : ObservableObject
{
    [GeneratedRegex("""\bBus\s*\.\s*(Publish|Subscribe)\s*\(\s*(?:"((?:[^"\\]|\\.)*)"|(?<other>[^\s"]))""")]
    private static partial Regex CallPattern();

    private readonly ShellViewModel _shell;
    private readonly Func<MessageBus?> _bus;
    private readonly Dictionary<ObjectId, string> _queueNames = [];
    private string? _selected;
    private string _status = "";

    public BusViewModel(ShellViewModel shell, Func<MessageBus?> bus)
    {
        _shell = shell;
        _bus = bus;
        shell.WorldChanged += (_, change) =>
        {
            if (change.Kind == WorldChangeKind.Deleted && _queueNames.Remove(change.ObjectId, out var deleted) && !shell.IsEditingApp)
                DropMessages(deleted);
            if (change.Kind is WorldChangeKind.Created or WorldChangeKind.Deleted or WorldChangeKind.Renamed
                or WorldChangeKind.BehaviorsChanged or WorldChangeKind.CodeChanged or WorldChangeKind.AppDocumentChanged
                or WorldChangeKind.PropertiesChanged)
                Refresh();
        };
        shell.WorldReplaced += (_, _) =>
        {
            _selected = null;
            Refresh();
        };
        Refresh();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<BusQueueRow> Queues { get; private set; } = [];

    /// <summary>Every call in the world's code that names a queue, or doesn't.</summary>
    public IReadOnlyList<BusCodeUse> Uses { get; private set; } = [];

    /// <summary>Queue names used in code that no Queue object has.</summary>
    public IReadOnlyList<string> UnknownNames { get; private set; } = [];

    public string? Selected
    {
        get => _selected;
        set
        {
            if (_selected != value)
            {
                _selected = value;
                Status = "";
                Refresh();
            }
        }
    }

    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    public BusQueueRow? SelectedRow => Queues.FirstOrDefault(q => q.Name == _selected);

    public IReadOnlyList<BusCodeUse> Publishers => SelectedUses(true);

    public IReadOnlyList<BusCodeUse> Subscribers => SelectedUses(false);

    /// <summary>Calls that don't name their queue as text, which could be any queue.</summary>
    public IReadOnlyList<BusCodeUse> Dynamic => [.. Uses.Where(u => u.Queue is null)];

    private IReadOnlyList<BusCodeUse> SelectedUses(bool publish) =>
        [.. Uses.Where(u => u.IsPublish == publish && u.Queue is not null && u.Queue == _selected)];

    public IReadOnlyList<string> Live { get; private set; } = [];

    public string LastSent { get; private set; } = "";

    public IReadOnlyList<StoredMessage> Recent { get; private set; } = [];

    public IReadOnlyList<StoredMessage> Failed { get; private set; } = [];

    public void Refresh()
    {
        if (_shell.IsEditingApp)
            return; // the app being edited has no queues of its own; they are the host world's
        var world = _shell.World;
        if (world.IsClosed)
            return;
        var snapshot = world.CaptureSnapshot();
        var queues = snapshot.Objects.Values.Where(o => o.TypeKey == TypeKeys.Queue && o.Name is not null).OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var bus = _bus();
        var rows = new List<BusQueueRow>();
        foreach (var q in queues)
        {
            var type = q.GetProperty(PropertyKeys.QueueType).AsString();
            var (waiting, failed) = bus is null ? (0, 0) : Counts(bus, q.Name!, type);
            rows.Add(new BusQueueRow(q.Name!, type, waiting, failed));
        }
        Queues = rows;
        _queueNames.Clear();
        foreach (var q in queues)
            _queueNames[q.Id] = q.Name!;
        Uses = Scan(snapshot);
        var known = rows.Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        UnknownNames = [.. Uses.Where(u => u.Queue is not null && !known.Contains(u.Queue)).Select(u => u.Queue!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        if (_selected is not null && !known.Contains(_selected))
            _selected = null;
        if (SelectedRow is { } row && bus is not null)
        {
            Live = [.. bus.LiveSubscribers(row.Name).Select(s => s.AppTitle is null ? $"World: {s.Owner}" : $"{s.AppTitle}: {s.Owner}")];
            LastSent = bus.LastSent(row.Name) is { } sent ? $"{sent.From ?? "World"} at {sent.At.ToLocalTime():T}" : "";
            Recent = bus.Recent(row.Name, row.Type);
            Failed = row.Type == QueueTypes.Standard ? bus.Store.Failed(row.Name) : [];
        }
        else
        {
            (Live, LastSent, Recent, Failed) = ([], "", [], []);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// A deleted Queue object takes its stored messages with it (Spec 14 §6). Delete is the user's own
    /// act, so there is no second question; undo brings the object back, but not the messages.
    /// </summary>
    private void DropMessages(string name)
    {
        if (_bus() is not { } bus || _shell.World.Contains(_shell.World.RootId) is false)
            return;
        // Another queue object may carry the same name; then the messages still belong to it.
        if (_shell.World.CaptureSnapshot().Objects.Values.Any(o => o.TypeKey == TypeKeys.Queue && o.Name == name))
            return;
        var had = bus.Store.WaitingCount(name) + bus.Store.Failed(name).Count + bus.Store.ReadStream(name, 0, 1).Count;
        bus.Purge(name);
        if (had > 0)
            Status = $"Deleted queue '{name}' and its stored messages.";
    }

    private static (int Waiting, int Failed) Counts(MessageBus bus, string name, string type) => type switch
    {
        QueueTypes.Standard => (bus.Store.WaitingCount(name), bus.Store.Failed(name).Count),
        QueueTypes.Stream => (0, 0), // a stream doesn't wait; reading removes nothing
        _ => (0, 0),
    };

    /// <summary>Publish and Subscribe calls in behaviors and shared code, in the world and in each app.</summary>
    private static List<BusCodeUse> Scan(WorldSnapshot world)
    {
        var uses = new List<BusCodeUse>();
        void Scan(WorldSnapshot w, string? app, ObjectId? appId)
        {
            foreach (var o in w.Objects.Values)
            {
                var where = o.Name ?? o.TypeKey;
                foreach (var (slot, behavior) in o.Behaviors)
                    Add(behavior.Source, $"{(app is null ? "" : app + ": ")}{where}.{slot}", appId ?? o.Id);
                foreach (var file in o.Code)
                    Add(file.Source, $"{(app is null ? "" : app + ": ")}shared code {file.Name}", appId ?? o.Id);
                if (o.App is { } document && app is null)
                    Scan(document.World, o.Name ?? "App", o.Id);
            }
        }
        void Add(string source, string where, ObjectId target)
        {
            foreach (Match m in CallPattern().Matches(source))
                uses.Add(new BusCodeUse(m.Groups[1].Value == "Publish", m.Groups[2].Success ? m.Groups[2].Value : null, where, target));
        }
        Scan(world, null, null);
        return uses;
    }

    /// <summary>Selects the object holding a call, so its behavior or app can be opened.</summary>
    public void Open(BusCodeUse use)
    {
        if (use.Object is { } id)
            _shell.SelectedId = id;
    }

    public void CreateQueue(string name)
    {
        _shell.Run(new CreateObjectCommand(TypeKeys.Queue, name));
        Status = $"Created queue '{name}'.";
    }

    public void SendTest(string text)
    {
        if (SelectedRow is not { } row || _bus() is not { } bus)
            return;
        try
        {
            bus.SendTest(row.Name, text);
            Status = $"Sent to '{row.Name}'. Untrusted worlds and safe mode send nothing.";
        }
        catch (Exception ex) when (ex is WorldException or InvalidOperationException)
        {
            Status = ex.Message;
        }
        Refresh();
    }

    public void Purge()
    {
        if (SelectedRow is { } row)
        {
            _bus()?.Purge(row.Name);
            Status = $"Purged '{row.Name}'.";
            Refresh();
        }
    }

    public void Retry(StoredMessage message)
    {
        if (SelectedRow is { } row)
        {
            _bus()?.Retry(message.Id, row.Name);
            Refresh();
        }
    }

    public void DeleteFailed(StoredMessage message)
    {
        _bus()?.Store.Remove(message.Id);
        Refresh();
    }
}
