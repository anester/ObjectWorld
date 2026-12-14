namespace ObjectWorld.Extensions.GitHub;

/// <summary>Spec 25.3: a run's artifacts, saved as the zip files GitHub gives.</summary>
public sealed partial class GitHubObject
{
    /// <summary>
    /// Saves every artifact of a run that hasn't expired into <paramref name="folder"/> and returns the
    /// files. Nothing is unpacked, and no file is written over. Needs a token.
    /// </summary>
    public async Task<IReadOnlyList<string>> DownloadArtifactsAsync(string repository, long run, string folder, CancellationToken cancellationToken = default)
    {
        var name = GitHubJson.RepositoryName(repository);
        if (!Path.IsPathFullyQualified(folder))
            throw new ArgumentException("Give a full folder path.", nameof(folder));
        var connection = World.GetRuntime<ConnectionRuntime>(Id);
        if (!connection.HasToken)
            throw new InvalidOperationException("Downloading artifacts needs a token: set the GitHub object's tokenSecret.");
        var api = connection.Api;

        var artifacts = new List<(long Id, string Name)>();
        using (var json = await api.GetAsync($"/repos/{name}/actions/runs/{run}/artifacts?per_page=100", cancellationToken).ConfigureAwait(false))
        {
            artifacts.AddRange(GitHubJson.Items(json.RootElement, "artifacts")
                .Where(a => !(a.TryGetProperty("expired", out var expired) && expired.ValueKind == System.Text.Json.JsonValueKind.True))
                .Select(a => (GitHubJson.Number(a, "id"), GitHubJson.Text(a, "name"))));
        }

        Directory.CreateDirectory(folder);
        var saved = new List<string>();
        foreach (var artifact in artifacts)
        {
            using var response = await api.DownloadAsync($"/repos/{name}/actions/artifacts/{artifact.Id}/zip", cancellationToken).ConfigureAwait(false);
            var part = Path.Combine(folder, $"{Guid.NewGuid():N}.part");
            try
            {
                await using (var file = File.Create(part))
                    await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
                var target = FreeName(folder, artifact.Name);
                File.Move(part, target);
                saved.Add(target);
            }
            finally
            {
                File.Delete(part);
            }
        }
        return saved;
    }

    // The artifact's name comes from a workflow, so it must not choose where the file goes.
    private static string FreeName(string folder, string artifact)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var safe = new string([.. artifact.Select(c => invalid.Contains(c) ? '_' : c)]).Trim(' ', '.');
        if (safe.Length > 100)
            safe = safe[..100];
        safe = "artifact-" + safe;
        var path = Path.Combine(folder, safe + ".zip");
        for (var n = 2; File.Exists(path) || Directory.Exists(path); n++)
            path = Path.Combine(folder, $"{safe} ({n}).zip");
        return path;
    }
}
