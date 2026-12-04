using System.Globalization;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Data;
using StackExchange.Redis;

namespace ObjectWorld.Extensions.Redis;

/// <summary>Which commands may run, and how their replies become world values and tables. No IO.</summary>
public static class RedisCommands
{
    /// <summary>Commands allowed when a connection is read-only (extensibility spec §5.4).</summary>
    public static readonly IReadOnlySet<string> ReadAllowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "GET", "MGET", "STRLEN", "GETRANGE", "EXISTS", "TYPE", "TTL", "PTTL", "EXPIRETIME", "PEXPIRETIME", "DBSIZE",
        "HGET", "HMGET", "HGETALL", "HKEYS", "HVALS", "HLEN", "HEXISTS", "HSTRLEN", "HRANDFIELD",
        "LRANGE", "LLEN", "LINDEX", "LPOS",
        "SMEMBERS", "SCARD", "SISMEMBER", "SMISMEMBER", "SRANDMEMBER", "SINTER", "SUNION", "SDIFF",
        "ZRANGE", "ZRANGEBYSCORE", "ZREVRANGE", "ZREVRANGEBYSCORE", "ZRANGEBYLEX", "ZCARD", "ZCOUNT", "ZSCORE", "ZMSCORE", "ZRANK", "ZREVRANK",
        "XRANGE", "XREVRANGE", "XLEN", "XINFO",
        "SCAN", "HSCAN", "SSCAN", "ZSCAN",
        "PING", "ECHO", "TIME", "INFO", "MEMORY",
    };

    /// <summary>Refused even on read-write connections: blocks the whole server on large keyspaces.</summary>
    public static readonly IReadOnlySet<string> AlwaysRefused = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "KEYS" };

    /// <returns>An explanation when the command must not be sent, otherwise null.</returns>
    public static string? Refusal(string command, bool readOnly)
    {
        if (string.IsNullOrWhiteSpace(command))
            return "The command is empty.";
        if (AlwaysRefused.Contains(command))
            return "KEYS blocks the Redis server while it walks every key. Use SCAN with a pattern instead (it is iterated for you up to maxRows).";
        if (readOnly && !ReadAllowlist.Contains(command))
            return $"'{command.ToUpperInvariant()}' is not a read command, and this connection is read-only. Turn off readOnly on the connection to allow writes.";
        return null;
    }

    /// <summary>The MATCH pattern from SCAN arguments: <c>["user:*"]</c> or <c>["0", "MATCH", "user:*", "COUNT", "100"]</c>.</summary>
    public static string ScanPattern(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], "MATCH", StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return args.Count == 1 && args[0] != "0" ? args[0] : "*";
    }

    public static WorldValue ToWorldValue(RedisResult result)
    {
        if (result.IsNull)
            return WorldValue.Null;
        switch (result.Resp3Type)
        {
            case ResultType.Integer:
                return WorldValue.Of((long)result);
            case ResultType.Double:
                return WorldValue.Of((double)result);
            case ResultType.Boolean:
                return WorldValue.Of((bool)result);
            case ResultType.Map:
            {
                var pairs = result.ToDictionary();
                return WorldValue.Map(pairs.Select(p => new KeyValuePair<string, WorldValue>(p.Key, ToWorldValue(p.Value))));
            }
            case ResultType.Array or ResultType.Set or ResultType.Push:
                return WorldValue.List(((RedisResult[])result!).Take(ValueLimits.MaxCollectionCount).Select(ToWorldValue));
            default:
                return WorldValue.Of(result.ToString());
        }
    }

    /// <summary>
    /// A table view of a reply, so a grid can show it: field/value for HGETALL, member/score for
    /// ZRANGE … WITHSCORES, one value column for lists and sets, one row otherwise.
    /// </summary>
    public static DataResult ToTable(string command, IReadOnlyList<string> args, RedisResult result, DateTimeOffset at, int maxRows)
    {
        var upper = command.ToUpperInvariant();
        var items = result.Resp3Type is ResultType.Array or ResultType.Set && !result.IsNull ? (RedisResult[])result! : null;

        if (upper == "HGETALL" && (items is not null || result.Resp3Type == ResultType.Map))
        {
            var builder = new DataResultBuilder([new("field", ValueKind.String), new("value", ValueKind.Null)], maxRows);
            foreach (var (field, value) in Pairs(result))
                builder.AddRow(WorldValue.Of(field.ToString()), ToWorldValue(value));
            return builder.Build(at);
        }

        if (upper is "ZRANGE" or "ZREVRANGE" or "ZRANGEBYSCORE" or "ZREVRANGEBYSCORE" &&
            args.Any(a => string.Equals(a, "WITHSCORES", StringComparison.OrdinalIgnoreCase)) && items is not null)
        {
            var builder = new DataResultBuilder([new("member", ValueKind.String), new("score", ValueKind.Double)], maxRows);
            foreach (var (member, score) in Pairs(result))
                builder.AddRow(WorldValue.Of(member.ToString()), WorldValue.Of(score.Resp3Type == ResultType.Double
                    ? (double)score
                    : double.Parse(score.ToString(), CultureInfo.InvariantCulture)));
            return builder.Build(at);
        }

        if (items is not null)
        {
            var builder = new DataResultBuilder([new("value", ValueKind.Null)], maxRows);
            foreach (var item in items)
            {
                if (!builder.AddRow(ToWorldValue(item)))
                    break;
            }
            return builder.Build(at);
        }

        var single = new DataResultBuilder([new("value", ValueKind.Null)], maxRows);
        single.AddRow(ToWorldValue(result));
        return single.Build(at);
    }

    /// <summary>
    /// Pairs from alternating key/value arrays (RESP2), maps (RESP3), or arrays of two-element arrays
    /// (RESP3 replies such as ZRANGE … WITHSCORES).
    /// </summary>
    private static IEnumerable<(RedisResult Key, RedisResult Value)> Pairs(RedisResult result)
    {
        if (result.Resp3Type == ResultType.Map)
        {
            foreach (var (key, value) in result.ToDictionary())
                yield return (RedisResult.Create((RedisValue)key), value);
            yield break;
        }
        var items = (RedisResult[])result!;
        if (items.Length > 0 && items.All(i => i.Resp3Type == ResultType.Array && !i.IsNull && ((RedisResult[])i!).Length == 2))
        {
            foreach (var pair in items)
            {
                var parts = (RedisResult[])pair!;
                yield return (parts[0], parts[1]);
            }
            yield break;
        }
        for (var i = 0; i + 1 < items.Length; i += 2)
            yield return (items[i], items[i + 1]);
    }
}
