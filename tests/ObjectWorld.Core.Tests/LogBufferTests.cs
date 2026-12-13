using ObjectWorld.Core.Logs;

namespace ObjectWorld.Core.Tests;

public class LogBufferTests
{
    [Fact]
    public void Append_SplitsLines_AndReadsWhatIsNew()
    {
        var log = new LogBuffer();
        log.Append("one\r\ntwo");
        var (_, _, next, lines) = log.Read();
        Assert.Equal(["one", "two"], lines);

        log.Append("three");

        Assert.Equal(["three"], log.Read(next).Lines);
    }

    [Fact]
    public void KeepsTheLastTenThousandLines()
    {
        var log = new LogBuffer();
        log.AppendRange(Enumerable.Range(0, LogBuffer.Capacity + 5).Select(i => $"line {i}"));

        var (oldest, first, next, lines) = log.Read();

        Assert.Equal(LogBuffer.Capacity, log.Count);
        Assert.Equal((5L, 5L, LogBuffer.Capacity + 5L), (oldest, first, next));
        Assert.Equal("line 5", lines[0]);
        Assert.Equal($"line {LogBuffer.Capacity + 4}", lines[^1]);
    }

    [Fact]
    public void Clear_AndLongLines()
    {
        var log = new LogBuffer();
        var changes = 0;
        log.Changed += () => changes++;
        log.Append(new string('x', LogBuffer.MaxLineLength + 10));
        Assert.Equal(LogBuffer.MaxLineLength, log.Read().Lines[0].Length);

        log.Clear();

        Assert.Equal(0, log.Count);
        Assert.Equal(1, log.Read().Oldest);
        Assert.Equal(2, changes);
    }
}
