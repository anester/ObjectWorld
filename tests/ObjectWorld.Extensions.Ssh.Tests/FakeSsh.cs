using System.Runtime.CompilerServices;

namespace ObjectWorld.Extensions.Ssh.Tests;

/// <summary>Answers scripts by what they contain; nothing is connected to.</summary>
public sealed class FakeSsh : ISsh
{
    private readonly List<(string Host, string Script)> _ran = [];

    /// <summary>The first key found in a script gives its answer.</summary>
    public Dictionary<string, SshResult> Answers { get; } = [];

    public IReadOnlyList<(string Host, string Script)> Ran
    {
        get
        {
            lock (_ran)
                return [.. _ran];
        }
    }

    public void Answer(string contains, string output, int exit = 0, string error = "") => Answers[contains] = new(exit, output, error);

    private SshResult Find(string host, string script)
    {
        lock (_ran)
            _ran.Add((host, script));
        return Answers.FirstOrDefault(a => script.Contains(a.Key, StringComparison.Ordinal)).Value ?? new SshResult(127, "", "not found");
    }

    public Task<SshResult> RunAsync(string host, string script, TimeSpan limit, CancellationToken cancellationToken) => Task.FromResult(Find(host, script));

    public async IAsyncEnumerable<string> LinesAsync(string host, string script, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var result = Find(host, script);
        await Task.Yield();
        foreach (var line in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            yield return line;
        await Task.Delay(Timeout.Infinite, cancellationToken);
    }
}
