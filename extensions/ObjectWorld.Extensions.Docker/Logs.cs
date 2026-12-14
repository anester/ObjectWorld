using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Logs;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Docker;

/// <summary>A container's log, read line by line.</summary>
public static class DockerLogStream
{
    private const int MaxLine = 16_000;

    /// <summary>
    /// Without a terminal the engine frames what it sends: one byte for the stream (stdout, stderr),
    /// three empty, four for the length. With one, it sends the text as it is.
    /// </summary>
    public static async Task ReadAsync(Stream stream, bool terminal, Action<string> line, CancellationToken cancellationToken)
    {
        var lines = new[] { new Lines(line), new Lines(line) };
        var header = new byte[8];
        var buffer = new byte[4096];
        while (true)
        {
            var (output, left) = (0, buffer.Length);
            if (!terminal)
            {
                if (await stream.ReadAtLeastAsync(header, header.Length, false, cancellationToken).ConfigureAwait(false) < header.Length)
                    break;
                output = header[0] == 2 ? 1 : 0;
                left = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(4));
                if (left < 0)
                    throw new InvalidDataException("Not a Docker log stream.");
            }
            var read = 0;
            do
            {
                read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(left, buffer.Length)), cancellationToken).ConfigureAwait(false);
                lines[output].Add(buffer.AsSpan(0, read));
                left -= read;
            }
            while (!terminal && read > 0 && left > 0);
            if (read == 0 && (terminal || left > 0))
                break;
        }
        foreach (var rest in lines)
            rest.End();
    }

    // Each output has its own half-finished line, and characters may be split between reads.
    private sealed class Lines(Action<string> line)
    {
        private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
        private readonly StringBuilder _text = new();

        public void Add(ReadOnlySpan<byte> bytes)
        {
            var characters = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
            var count = _decoder.GetChars(bytes, characters, flush: false);
            foreach (var c in characters.AsSpan(0, count))
            {
                if (c == '\n')
                    Emit();
                else if (_text.Append(c).Length >= MaxLine)
                    Emit();
            }
        }

        public void End()
        {
            if (_text.Length > 0)
                Emit();
        }

        private void Emit()
        {
            line(_text.ToString().TrimEnd('\r'));
            _text.Clear();
        }
    }
}

/// <summary>Follows one container's log into a log buffer, again after the container restarts.</summary>
public sealed class ContainerLogsRuntime : EngineWatcherRuntime, ILogSource
{
    public static readonly string[] Settings = ["container", "tail"];

    private DateTimeOffset? _ended;

    public ContainerLogsRuntime(ObjectRuntimeContext context) : base(context, Settings) => Restart();

    public LogBuffer Log { get; } = new();

    protected override void OnSettingsChanged()
    {
        _ended = null;
        Log.Clear();
    }

    protected override async Task<TimeSpan> RunAsync(IDockerApi api, ObjectSnapshot settings, CancellationToken cancellationToken)
    {
        var pause = TimeSpan.FromSeconds(5);
        var container = settings.GetProperty("container").AsString().Trim();
        if (container.Length == 0)
            return pause;
        var path = $"/containers/{Uri.EscapeDataString(container)}";

        bool terminal, running;
        using (var found = await api.GetAsync($"{path}/json", cancellationToken).ConfigureAwait(false))
        {
            terminal = DockerJson.Flag(found.RootElement, "Config", "Tty");
            running = DockerJson.Flag(found.RootElement, "State", "Running");
        }
        // A stopped container's log has been shown; wait for it to run again.
        if (_ended is not null && !running)
            return pause;

        var from = _ended is { } ended
            ? $"since={ended.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}"
            : $"tail={settings.GetProperty("tail").AsInt()}";
        await using var stream = await api.OpenAsync($"{path}/logs?follow=true&stdout=true&stderr=true&{from}", cancellationToken).ConfigureAwait(false);
        await DockerLogStream.ReadAsync(stream, terminal, text =>
        {
            if (!cancellationToken.IsCancellationRequested)
                Log.Append(text);
        }, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        _ended = Context.Services.Time.GetUtcNow();
        return pause;
    }
}

/// <summary>A container's log, for a log viewer's <c>source</c>.</summary>
public sealed class ContainerLogsObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The container's name or id.</summary>
    public string Container
    {
        get => GetString("container");
        set => Set("container", WorldValue.Of(value));
    }

    /// <summary>The latest lines.</summary>
    public IReadOnlyList<string> Lines => World.GetRuntime<ILogSource>(Id).Log.Read().Lines;
}
