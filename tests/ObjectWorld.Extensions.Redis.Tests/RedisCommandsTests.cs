using ObjectWorld.Core.Values;
using StackExchange.Redis;

namespace ObjectWorld.Extensions.Redis.Tests;

public class RedisCommandsTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch;

    private static RedisResult Array(params string[] values) => RedisResult.Create([.. values.Select(v => RedisResult.Create((RedisValue)v))]);

    [Theory]
    [InlineData("GET", true, false)]
    [InlineData("hgetall", true, false)]
    [InlineData("SCAN", true, false)]
    [InlineData("SET", true, true)]
    [InlineData("DEL", true, true)]
    [InlineData("FLUSHALL", true, true)]
    [InlineData("SET", false, false)]
    [InlineData("KEYS", false, true)]
    [InlineData("KEYS", true, true)]
    [InlineData("", false, true)]
    public void Refusal_FollowsTheAllowlist(string command, bool readOnly, bool refused) =>
        Assert.Equal(refused, RedisCommands.Refusal(command, readOnly) is not null);

    [Fact]
    public void RefusalMessages_AreActionable()
    {
        Assert.Contains("Use SCAN", RedisCommands.Refusal("KEYS", false));
        Assert.Contains("Turn off readOnly", RedisCommands.Refusal("SET", true));
    }

    [Theory]
    [InlineData(new string[0], "*")]
    [InlineData(new[] { "user:*" }, "user:*")]
    [InlineData(new[] { "0", "MATCH", "order:*", "COUNT", "100" }, "order:*")]
    [InlineData(new[] { "0" }, "*")]
    public void ScanPattern_IsParsed(string[] args, string expected) =>
        Assert.Equal(expected, RedisCommands.ScanPattern(args));

    [Fact]
    public void Replies_MapToWorldValues()
    {
        Assert.Equal(WorldValue.Of("v"), RedisCommands.ToWorldValue(RedisResult.Create((RedisValue)"v")));
        Assert.Equal(WorldValue.Of(42L), RedisCommands.ToWorldValue(RedisResult.Create((RedisValue)42, ResultType.Integer)));
        Assert.True(RedisCommands.ToWorldValue(RedisResult.Create(RedisValue.Null)).IsNull);
        Assert.Equal(WorldValue.List(WorldValue.Of("a"), WorldValue.Of("b")), RedisCommands.ToWorldValue(Array("a", "b")));
    }

    [Fact]
    public void HGetAll_BecomesFieldValueTable()
    {
        var table = RedisCommands.ToTable("HGETALL", ["user:1"], Array("name", "Ada", "city", "London"), At, 100);

        Assert.Equal(["field", "value"], table.Columns.Select(c => c.Name));
        Assert.Equal(2, table.RowCount);
        Assert.Equal(WorldValue.Of("city"), table.GetValue(1, "field"));
        Assert.Equal(WorldValue.Of("London"), table.GetValue(1, "value"));
    }

    [Fact]
    public void ZRangeWithScores_BecomesMemberScoreTable()
    {
        var table = RedisCommands.ToTable("zrange", ["board", "0", "-1", "WITHSCORES"], Array("ada", "10", "bob", "7.5"), At, 100);

        Assert.Equal(["member", "score"], table.Columns.Select(c => c.Name));
        Assert.Equal(WorldValue.Of(7.5), table.GetValue(1, "score"));
    }

    [Fact]
    public void ListsAndSets_BecomeOneColumn_Capped()
    {
        var table = RedisCommands.ToTable("LRANGE", ["q", "0", "-1"], Array("a", "b", "c"), At, maxRows: 2);

        Assert.Equal(["value"], table.Columns.Select(c => c.Name));
        Assert.Equal(2, table.RowCount);
        Assert.True(table.Truncated);
    }

    [Fact]
    public void ZRangeWithScores_Resp3NestedPairs_BecomeMemberScoreTable()
    {
        // RESP3 (Redis 6+ with a client that negotiates it) replies [[member, score], …] with double scores.
        static RedisResult Pair(string member, double score) => RedisResult.Create(
            [RedisResult.Create((RedisValue)member), RedisResult.Create((RedisValue)score, ResultType.Double)], ResultType.Array);
        var reply = RedisResult.Create([Pair("ada", 10), Pair("bob", 7.5)], ResultType.Array);

        var table = RedisCommands.ToTable("ZRANGE", ["board", "0", "-1", "WITHSCORES"], reply, At, 100);

        Assert.Equal(["member", "score"], table.Columns.Select(c => c.Name));
        Assert.Equal(2, table.RowCount);
        Assert.Equal(WorldValue.Of("bob"), table.GetValue(1, "member"));
        Assert.Equal(WorldValue.Of(7.5), table.GetValue(1, "score"));
    }

    [Fact]
    public void Scalars_BecomeOneRow()
    {
        var table = RedisCommands.ToTable("GET", ["k"], RedisResult.Create((RedisValue)"hello"), At, 100);
        Assert.Equal(1, table.RowCount);
        Assert.Equal(WorldValue.Of("hello"), table.GetValue(0, 0));
    }
}
