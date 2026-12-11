using System.Collections.Immutable;
using System.Text.Json;
using ObjectWorld.Core;
using System.Text.Json.Serialization;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Scripting;

/// <summary>Who sent a message: an app instance. Null for the world itself.</summary>
public sealed record BusSender(Guid InstanceId, string AppTitle);

public sealed record BusSubscriber(string Owner, string? AppTitle);

/// <summary>A message's data, copied into a <see cref="WorldValue"/>: no handles or objects cross the bus.</summary>
public sealed class BusData(WorldValue value)
{
    public WorldValue Value { get; } = value;

    /// <summary>The entry of a record: <c>message.Data["customer"]</c>.</summary>
    public BusData this[string key] =>
        Value is MapValue map && map.Entries.TryGetValue(key, out var entry) ? new BusData(entry)
        : throw new KeyNotFoundException(Value is MapValue ? $"The message has no '{key}'." : "The message data isn't a record.");

    /// <summary>An item of a list.</summary>
    public BusData this[int index] =>
        Value is ListValue list && index >= 0 && index < list.Items.Length ? new BusData(list.Items[index])
        : throw new KeyNotFoundException(Value is ListValue ? $"The list has no item {index}." : "The message data isn't a list.");

    public bool Has(string key) => Value is MapValue map && map.Entries.ContainsKey(key);

    public int Count => Value switch { ListValue l => l.Items.Length, MapValue m => m.Entries.Count, _ => 0 };

    public static implicit operator BusData(string value) => new(WorldValue.Of(value));
    public static implicit operator BusData(long value) => new(WorldValue.Of(value));
    public static implicit operator BusData(int value) => new(WorldValue.Of((long)value));
    public static implicit operator BusData(double value) => new(WorldValue.Of(value));
    public static implicit operator BusData(bool value) => new(WorldValue.Of(value));

    public string Text => Value.AsString();
    public long Int => Value.AsInt();
    public double Number => Value.AsDouble();
    public bool Bool => Value.AsBool();
    public bool IsNull => Value.IsNull;

    /// <summary>The data as your own type, e.g. <c>message.Data.As&lt;Order&gt;()</c>.</summary>
    public T? As<T>() => JsonSerializer.Deserialize<T>(BusValues.ToJson(Value));

    public override string ToString() => Value.ToString();
}

/// <summary>What a subscriber's handler gets.</summary>
/// <param name="Offset">Only goes up, per queue. Message queues count too.</param>
public sealed record BusMessage(BusData Data, long Offset, DateTimeOffset Time, BusSender? Sender, int Depth = 0);

/// <summary>How many message hops led to the code running now, so messages that trigger each other stop (Spec 14 §7).</summary>
internal static class BusChain
{
    public static readonly AsyncLocal<int> Depth = new();
}

internal static class BusValues
{
    public const int MaxMessageBytes = 64 * 1024;

    /// <summary>Copies a script value into a world value; plain objects and anonymous types become records.</summary>
    public static WorldValue From(object? data)
    {
        if (data is WorldValue value)
            return value;
        if (data is BusData busData)
            return busData.Value;
        try
        {
            return FromElement(JsonSerializer.SerializeToElement(data, CopyOptions));
        }
        catch (Exception ex) when (ex is NotSupportedException or JsonException or InvalidOperationException)
        {
            throw new WorldException($"The message data can't be copied across the bus: {ex.Message}");
        }
    }

    private static readonly JsonSerializerOptions CopyOptions = new() { Converters = { new RejectHandles() } };

    /// <summary>Handles and object IDs point into one world, so they never cross the bus (Spec 12 §6).</summary>
    private sealed class RejectHandles : JsonConverterFactory
    {
        public override bool CanConvert(Type type) => typeof(ObjectHandle).IsAssignableFrom(type) || type == typeof(ObjectId) || typeof(IWorldRuntime).IsAssignableFrom(type);

        public override System.Text.Json.Serialization.JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
            (System.Text.Json.Serialization.JsonConverter)Activator.CreateInstance(typeof(Rejecter<>).MakeGenericType(type))!;

        private sealed class Rejecter<T> : System.Text.Json.Serialization.JsonConverter<T>
        {
            public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
                throw new NotSupportedException("Objects and handles can't be sent; send their values (text, numbers, true/false, lists and records).");
        }
    }

    public static WorldValue FromJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return FromElement(document.RootElement);
    }

    private static WorldValue FromElement(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => new MapValue(element.EnumerateObject().Select(p => new KeyValuePair<string, WorldValue>(p.Name, FromElement(p.Value)))),
        JsonValueKind.Array => new ListValue(element.EnumerateArray().Select(FromElement)),
        JsonValueKind.String => WorldValue.Of(element.GetString()),
        JsonValueKind.Number => element.TryGetInt64(out var n) ? WorldValue.Of(n) : WorldValue.Of(element.GetDouble()),
        JsonValueKind.True => WorldValue.Of(true),
        JsonValueKind.False => WorldValue.Of(false),
        _ => WorldValue.Null,
    };

    public static string ToJson(WorldValue value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            Write(writer, value);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Write(Utf8JsonWriter w, WorldValue value)
    {
        switch (value)
        {
            case BoolValue b: w.WriteBooleanValue(b.Value); break;
            case IntValue i: w.WriteNumberValue(i.Value); break;
            case DoubleValue d: w.WriteNumberValue(d.Value); break;
            case StringValue s: w.WriteStringValue(s.Value); break;
            case ListValue l:
                w.WriteStartArray();
                foreach (var item in l.Items)
                    Write(w, item);
                w.WriteEndArray();
                break;
            case MapValue m:
                w.WriteStartObject();
                foreach (var (key, item) in m.Entries)
                {
                    w.WritePropertyName(key);
                    Write(w, item);
                }
                w.WriteEndObject();
                break;
            case DateTimeValue t: w.WriteStringValue(t.Value); break;
            default: w.WriteNullValue(); break;
        }
    }
}

/// <summary>
/// The message bus of one host world (Spec 14): the host world and each of its app instances connect
/// to it with a <see cref="BusPort"/>. Queues are the Queue objects of the host world, found by name.
/// </summary>
public sealed class MessageBus(WorldRuntime host, TimeProvider? time = null, IBusStore? store = null) : IDisposable
{
    private const string Category = "bus";

    /// <summary>A standard queue holds this many waiting messages; past that, <c>Publish</c> throws (Spec 14 §7).</summary>
    public const int MaxWaiting = 10_000;

    /// <summary>After this many failed handlings a standard message moves to the Failed list.</summary>
    public const int MaxFailures = 3;

    /// <summary>A message sent from a handler (or a behavior it set off) is one hop deeper; past this the send throws.</summary>
    public const int MaxChainDepth = 8;

    private readonly Lock _pumpGate = new();
    private readonly HashSet<long> _inFlight = [];
    private readonly Dictionary<string, int> _turn = new(StringComparer.Ordinal);

    /// <summary>The durable store of standard queues; in memory unless the host gives one.</summary>
    public IBusStore Store { get; } = store ?? new InMemoryBusStore();

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly List<BusPort> _ports = [];
    private readonly Dictionary<string, long> _offsets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string? From, DateTimeOffset At)> _lastSent = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<StoredMessage>> _recent = new(StringComparer.Ordinal);

    /// <summary>How many recent messages of a message queue are remembered for the Bus pane.</summary>
    public const int RecentCount = 20;
    private bool _disposed;

    public WorldRuntime Host { get; } = host;

    /// <summary>Connects a world's scripts. <paramref name="sender"/> is null for the host world.</summary>
    public BusPort Connect(ScriptingSession session, BusSender? sender)
    {
        var port = new BusPort(this, session, sender);
        lock (_gate)
            _ports.Add(port);
        return port;
    }

    internal void Disconnect(BusPort port)
    {
        lock (_gate)
            _ports.Remove(port);
    }

    /// <summary>The queue object with this name; throws if there is none or several.</summary>
    internal ObjectSnapshot FindQueue(string name)
    {
        if (Host.IsClosed)
            throw new WorldException("The world is closed.");
        var matches = Host.CaptureSnapshot().Objects.Values.Where(o => o.TypeKey == TypeKeys.Queue && o.Name == name).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new WorldException($"No queue is named '{name}'. Add a Queue object with that name to the world."),
            _ => throw new AmbiguousNameException(name, [.. matches.Select(m => m.Id)]),
        };
    }

    internal void Publish(BusPort? from, string queueName, object? data, int depth = 0)
    {
        var queue = FindQueue(queueName);
        var value = BusValues.From(data);
        if (BusValues.ToJson(value).Length > BusValues.MaxMessageBytes)
            throw new WorldException($"A message can be at most {BusValues.MaxMessageBytes / 1024} KB.");
        var hops = Math.Max(depth, BusChain.Depth.Value) + 1;
        if (hops > MaxChainDepth)
            throw new WorldException($"Messages triggered more than {MaxChainDepth} messages in a row; the message to '{queueName}' was not sent. Check for apps that send each other messages forever.");
        if (from is { CanSend: false })
            return; // untrusted worlds and safe mode send nothing

        var type = queue.GetProperty(PropertyKeys.QueueType).AsString();
        lock (_gate)
            _lastSent[queueName] = (from?.Sender?.AppTitle, _time.GetUtcNow());
        if (type == QueueTypes.Standard)
        {
            if (Store.WaitingCount(queueName) >= MaxWaiting)
                throw new WorldException($"The queue '{queueName}' already holds {MaxWaiting:N0} waiting messages. Add a subscriber, or Purge it in the Bus pane.");
            Store.Add(queueName, BusValues.ToJson(value), _time.GetUtcNow(), from?.Sender, hops);
            Pump(queueName);
            return;
        }
        if (type == QueueTypes.Stream)
        {
            var now = _time.GetUtcNow();
            Store.AppendStream(queueName, BusValues.ToJson(value), now, from?.Sender, hops);
            Store.TrimStream(queueName, (int)queue.GetProperty(PropertyKeys.KeepCount).AsInt(),
                now - TimeSpan.FromDays(queue.GetProperty(PropertyKeys.KeepDays).AsInt()));
            PumpStream(queueName);
            return;
        }
        if (type != QueueTypes.Message)
            throw new WorldException($"'{queueName}' is a {type} queue, which this build can't use yet.");

        BusPort[] ports;
        long offset;
        lock (_gate)
        {
            ports = [.. _ports];
            offset = _offsets[queueName] = _offsets.GetValueOrDefault(queueName, -1) + 1;
        }
        var message = new BusMessage(new BusData(value), offset, _time.GetUtcNow(), from?.Sender, hops);
        lock (_gate)
        {
            var ring = _recent.TryGetValue(queueName, out var r) ? r : _recent[queueName] = [];
            ring.Add(new StoredMessage(offset, queueName, BusValues.ToJson(value), message.Time, from?.Sender?.InstanceId.ToString(), from?.Sender?.AppTitle, 0, null));
            if (ring.Count > RecentCount)
                ring.RemoveAt(0);
        }
        foreach (var port in ports)
            port.Deliver(queueName, message);
    }

    /// <summary>Who is subscribed to a queue right now: the behavior that asked, and the app it runs in (null for the world).</summary>
    public IReadOnlyList<BusSubscriber> LiveSubscribers(string queue)
    {
        BusPort[] ports;
        lock (_gate)
            ports = [.. _ports];
        return [.. ports.SelectMany(p => p.SubscribersOf(queue).Select(owner => new BusSubscriber(owner, p.Sender?.AppTitle)))];
    }

    /// <summary>The app (null for the world) that last published to a queue, and when; null if none since the world opened.</summary>
    public (string? From, DateTimeOffset At)? LastSent(string queue)
    {
        lock (_gate)
            return _lastSent.TryGetValue(queue, out var sent) ? sent : null;
    }

    /// <summary>Messages worth showing: the waiting ones of a standard queue, the newest of a stream, the last few of a message queue.</summary>
    public IReadOnlyList<StoredMessage> Recent(string queue, string type)
    {
        switch (type)
        {
            case QueueTypes.Standard:
                return [.. Store.Waiting(queue).Take(RecentCount)];
            case QueueTypes.Stream:
                return Store.ReadStream(queue, Math.Max(0, Store.NextOffset(queue) - RecentCount), RecentCount);
            default:
                lock (_gate)
                    return _recent.TryGetValue(queue, out var ring) ? [.. ring] : [];
        }
    }

    /// <summary>Publishes a message as the host (the Bus pane's "send a test message"); data is JSON.</summary>
    public void SendTest(string queue, string json)
    {
        object? data;
        try
        {
            data = BusValues.FromJson(json);
        }
        catch (JsonException)
        {
            data = json; // not JSON: send it as text
        }
        Publish(null, queue, data);
    }

    /// <summary>Deletes a queue's stored messages (standard and stream) and what the pane remembers of it.</summary>
    public void Purge(string queue)
    {
        Store.DeleteQueue(queue);
        lock (_gate)
            _recent.Remove(queue);
    }

    /// <summary>Retries a failed standard message: it goes to the end of the queue.</summary>
    public void Retry(long id, string queue)
    {
        Store.Retry(id);
        Pump(queue);
    }

    /// <summary>Hands waiting messages of a standard queue to idle subscribers, taking turns, oldest first.</summary>
    public void Pump(string queue)
    {
        lock (_pumpGate)
        {
            if (_disposed)
                return;
            foreach (var stored in Store.Waiting(queue))
            {
                if (_inFlight.Contains(stored.Id))
                    continue;
                BusSubscription[] idle;
                lock (_gate)
                    idle = [.. _ports.SelectMany(p => p.IdleSubscribers(queue))];
                if (idle.Length == 0)
                    break;
                var turn = _turn.GetValueOrDefault(queue);
                _turn[queue] = turn + 1;
                var chosen = idle[turn % idle.Length];
                _inFlight.Add(stored.Id);
                if (!chosen.Port.Dispatch(chosen, stored))
                    _inFlight.Remove(stored.Id);
            }
        }
    }

    /// <summary>Gives each idle stream subscriber its next message, if there is one.</summary>
    public void PumpStream(string queue)
    {
        lock (_pumpGate)
        {
            if (_disposed)
                return;
            BusSubscription[] idle;
            lock (_gate)
                idle = [.. _ports.SelectMany(p => p.IdleSubscribers(queue))];
            foreach (var subscription in idle)
                if (Store.ReadStream(queue, subscription.Next, 1) is [var next])
                    subscription.Port.Dispatch(subscription, next);
        }
    }

    internal enum Outcome { Done, Failed, Released }

    internal void Complete(BusSubscription subscription, StoredMessage stored, Outcome outcome, string? error)
    {
        if (subscription.IsStream)
        {
            lock (_pumpGate)
            {
                if (outcome != Outcome.Released)
                    subscription.Next = stored.Id + 1; // a failed message is logged and skipped
                subscription.Busy = false;
            }
            if (outcome != Outcome.Released || !subscription.Canceled)
                PumpStream(stored.Queue);
            return;
        }
        try
        {
            switch (outcome)
            {
                case Outcome.Done:
                    Store.Remove(stored.Id);
                    break;
                case Outcome.Failed:
                    if (Store.RecordFailure(stored.Id, error ?? "", MaxFailures))
                        subscription.Port.LogFailure($"A message on '{stored.Queue}' failed {MaxFailures} times and moved to the Failed list: {error}");
                    break;
            }
        }
        catch (ObjectDisposedException)
        {
            return; // the world closed; the message stays stored
        }
        lock (_pumpGate)
        {
            _inFlight.Remove(stored.Id);
            subscription.Busy = false;
        }
        if (outcome != Outcome.Released || !subscription.Canceled)
            Pump(stored.Queue);
    }

    public void Dispose()
    {
        BusPort[] ports;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            ports = [.. _ports];
            _ports.Clear();
        }
        foreach (var port in ports)
            port.Dispose();
        Store.Dispose();
    }
}

/// <summary>One world's connection to the bus: what it published and subscribed to, and how messages reach its worker.</summary>
public sealed class BusPort : IDisposable
{
    private readonly MessageBus _bus;
    private readonly ScriptingSession _session;
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Owner, string Queue), BusSubscription> _subscriptions = [];
    private bool _disposed;

    internal BusPort(MessageBus bus, ScriptingSession session, BusSender? sender)
    {
        _bus = bus;
        _session = session;
        Sender = sender;
    }

    public BusSender? Sender { get; }

    /// <summary>False in untrusted worlds and in safe mode, which send and receive nothing.</summary>
    internal bool CanSend => !_disposed && _session.Behaviors.ExecutionEnabled;

    public int SubscriptionCount
    {
        get
        {
            lock (_gate)
                return _subscriptions.Count;
        }
    }

    internal void Publish(string queue, object? data, int depth) => _bus.Publish(this, queue, data, depth);

    /// <summary>
    /// Subscribes <paramref name="owner"/> (a behavior) to a queue. Subscribing again from the same owner
    /// to the same queue replaces the old subscription.
    /// </summary>
    internal IDisposable Subscribe(string owner, string queue, Func<BusMessage, Task> handler, long fromOffset = StreamOffset.New)
    {
        var queueObject = _bus.FindQueue(queue); // fail now, naming the queue, if there is no such queue
        var type = queueObject.GetProperty(PropertyKeys.QueueType).AsString();
        var subscription = new BusSubscription(this, owner, queue, handler)
        {
            IsStream = type == QueueTypes.Stream,
            Next = type == QueueTypes.Stream && fromOffset == StreamOffset.New ? _bus.Store.NextOffset(queue) : Math.Max(0, fromOffset),
        };
        BusSubscription? replaced;
        lock (_gate)
        {
            if (_disposed)
                throw new WorldException("This world has closed.");
            _subscriptions.TryGetValue((owner, queue), out replaced);
            _subscriptions[(owner, queue)] = subscription;
        }
        replaced?.Cancel();
        if (type == QueueTypes.Stream)
            _bus.PumpStream(queue); // a replay may be waiting
        else if (type == QueueTypes.Standard)
            _bus.Pump(queue); // messages may be waiting for a subscriber
        return subscription;
    }

    internal string[] SubscribersOf(string queue)
    {
        lock (_gate)
            return [.. _subscriptions.Values.Where(s => s.Queue == queue && !s.Canceled).Select(s => s.Owner)];
    }

    internal BusSubscription[] IdleSubscribers(string queue)
    {
        if (!CanSend)
            return [];
        lock (_gate)
            return [.. _subscriptions.Values.Where(s => s.Queue == queue && !s.Busy && !s.Canceled)];
    }

    internal void LogFailure(string text) => _session.World.Diagnostics.Log(DiagnosticSeverity.Error, "bus", text, _session.World.WorldId);

    /// <summary>Starts a handler on a stored message; false if the script queue is full.</summary>
    internal bool Dispatch(BusSubscription subscription, StoredMessage stored)
    {
        subscription.Busy = true;
        var sender = stored.SenderId is { } id && Guid.TryParse(id, out var guid) ? new BusSender(guid, stored.SenderName ?? "") : null;
        var message = new BusMessage(new BusData(BusValues.FromJson(stored.Data)), stored.Id, stored.Time, sender, stored.Depth);
        var job = _session.Scheduler.TryEnqueue($"Bus message on {stored.Queue}", async cancellationToken =>
        {
            if (subscription.Canceled || !CanSend)
            {
                _bus.Complete(subscription, stored, MessageBus.Outcome.Released, null);
                return;
            }
            try
            {
                BusChain.Depth.Value = message.Depth;
                try
                {
                    await subscription.Handler(message).ConfigureAwait(false);
                }
                finally
                {
                    BusChain.Depth.Value = 0;
                }
                _bus.Complete(subscription, stored, MessageBus.Outcome.Done, null);
            }
            catch (Exception ex)
            {
                // A world or app that closes mid-handling gives the message back; it isn't the message's fault.
                var closing = cancellationToken.IsCancellationRequested || subscription.Canceled || !CanSend;
                if (!closing)
                    _session.World.Diagnostics.Log(DiagnosticSeverity.Error, "bus",
                        $"A subscriber to '{stored.Queue}' threw: {ex.Message}", _session.World.WorldId, exception: ex);
                _bus.Complete(subscription, stored, closing ? MessageBus.Outcome.Released : MessageBus.Outcome.Failed, ex.Message);
            }
        });
        if (job is null)
        {
            subscription.Busy = false;
            _session.World.Diagnostics.Log(DiagnosticSeverity.Warning, "bus",
                $"The script queue is full; a message on '{stored.Queue}' waits.", _session.World.WorldId);
        }
        return job is not null;
    }

    internal void Remove(BusSubscription subscription)
    {
        lock (_gate)
        {
            if (_subscriptions.TryGetValue((subscription.Owner, subscription.Queue), out var current) && current == subscription)
                _subscriptions.Remove((subscription.Owner, subscription.Queue));
        }
    }

    internal void Deliver(string queue, BusMessage message)
    {
        if (!CanSend)
            return;
        BusSubscription[] targets;
        lock (_gate)
            targets = [.. _subscriptions.Values.Where(s => s.Queue == queue)];
        foreach (var subscription in targets)
        {
            var job = _session.Scheduler.TryEnqueue($"Bus message on {queue}", async cancellationToken =>
            {
                if (subscription.Canceled || !CanSend)
                    return;
                try
                {
                    BusChain.Depth.Value = message.Depth;
                    try
                    {
                        await subscription.Handler(message).ConfigureAwait(false);
                    }
                    finally
                    {
                        BusChain.Depth.Value = 0;
                    }
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    _session.World.Diagnostics.Log(DiagnosticSeverity.Error, "bus",
                        $"A subscriber to '{queue}' threw: {ex.Message}", _session.World.WorldId, exception: ex);
                }
            });
            if (job is null)
                _session.World.Diagnostics.Log(DiagnosticSeverity.Warning, "bus",
                    $"The script queue is full; a message on '{queue}' was dropped for one subscriber.", _session.World.WorldId);
        }
    }

    public void Dispose()
    {
        BusSubscription[] all;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            all = [.. _subscriptions.Values];
            _subscriptions.Clear();
        }
        foreach (var subscription in all)
            subscription.Cancel();
        _bus.Disconnect(this);
    }
}

internal sealed class BusSubscription(BusPort port, string owner, string queue, Func<BusMessage, Task> handler) : IDisposable
{
    public BusPort Port => port;
    public volatile bool Busy;
    public bool IsStream { get; init; }
    public long Next;
    public string Owner { get; } = owner;
    public string Queue { get; } = queue;
    public Func<BusMessage, Task> Handler { get; } = handler;
    public volatile bool Canceled;

    public void Cancel() => Canceled = true;

    public void Dispose()
    {
        Cancel();
        port.Remove(this);
    }
}

/// <summary>
/// The <c>Bus</c> global (Spec 14 §3). A script gets its own, which remembers who is calling, so
/// subscribing twice from the same behavior replaces the first subscription.
/// </summary>
public sealed class ScriptBus
{
    private readonly BusPort? _port;
    private readonly string _owner;
    private readonly int _eventDepth;

    internal ScriptBus(BusPort? port, string owner, int eventDepth = 0)
    {
        _port = port;
        _owner = owner;
        _eventDepth = eventDepth;
    }

    /// <summary>The bus in a world with none, such as the app editor: every call says so.</summary>
    public static readonly ScriptBus None = new(null, "");

    private BusPort Port => _port ?? throw new InvalidOperationException("The message bus is available in the open world and in running apps, not here.");

    /// <summary>Sends a copy of <paramref name="data"/> to the queue. Records, lists, text, numbers and true/false cross.</summary>
    public void Publish(string queue, object? data) => Port.Publish(queue, data, _eventDepth);

    public IDisposable Subscribe(string queue, Action<BusMessage> handler) =>
        Port.Subscribe(_owner, queue, message => { handler(message); return Task.CompletedTask; });

    public IDisposable Subscribe(string queue, Func<BusMessage, Task> handler) => Port.Subscribe(_owner, queue, handler);

    /// <summary>Subscribes to a stream from an offset (<see cref="StreamOffset"/>).</summary>
    public IDisposable Subscribe(string queue, long fromOffset, Action<BusMessage> handler) =>
        Port.Subscribe(_owner, queue, message => { handler(message); return Task.CompletedTask; }, fromOffset);

    public IDisposable Subscribe(string queue, long fromOffset, Func<BusMessage, Task> handler) => Port.Subscribe(_owner, queue, handler, fromOffset);
}
