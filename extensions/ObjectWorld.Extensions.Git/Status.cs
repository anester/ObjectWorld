using System.Globalization;

namespace ObjectWorld.Extensions.Git;

/// <summary>A changed file: <paramref name="Status"/> is git's two letters, "??" for one it doesn't track.</summary>
public sealed record ChangedFile(string Status, string Path);

/// <summary>Where a repository stands.</summary>
public sealed record RepositoryStatus(string Branch, string Upstream, int Ahead, int Behind, IReadOnlyList<ChangedFile> Changes)
{
    /// <summary>Reads <c>git status --porcelain=v2 --branch -z</c>.</summary>
    public static RepositoryStatus Parse(string output)
    {
        var (branch, upstream, ahead, behind) = ("", "", 0, 0);
        var changes = new List<ChangedFile>();
        var entries = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry.StartsWith("# branch.head ", StringComparison.Ordinal))
            {
                branch = entry[14..];
            }
            else if (entry.StartsWith("# branch.upstream ", StringComparison.Ordinal))
            {
                upstream = entry[18..];
            }
            else if (entry.StartsWith("# branch.ab ", StringComparison.Ordinal))
            {
                var parts = entry[12..].Split(' ');
                ahead = int.Parse(parts[0], CultureInfo.InvariantCulture);
                behind = -int.Parse(parts[1], CultureInfo.InvariantCulture);
            }
            else if (entry[0] is '1' or '2' or 'u')
            {
                // The path follows a fixed number of fields, and may hold spaces.
                var fields = entry.Split(' ', entry[0] switch { '1' => 9, '2' => 10, _ => 11 });
                changes.Add(new(fields[1].Replace('.', ' '), fields[^1]));
                // A rename is followed by the old name.
                if (entry[0] == '2')
                    i++;
            }
            else if (entry.StartsWith("? ", StringComparison.Ordinal))
            {
                changes.Add(new("??", entry[2..]));
            }
        }
        return new(branch, upstream, ahead, behind, changes);
    }

    public static async Task<RepositoryStatus> ReadAsync(string repository, CancellationToken cancellationToken) => Parse(await GitCommand.RunAsync(
        repository, cancellationToken, "--no-optional-locks", "status", "--porcelain=v2", "--branch", "--untracked-files=all", "-z").ConfigureAwait(false));
}
