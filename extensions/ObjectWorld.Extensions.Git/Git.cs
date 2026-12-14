using System.Diagnostics;
using System.Text;

namespace ObjectWorld.Extensions.Git;

/// <summary>What git printed and how it ended.</summary>
public sealed record GitResult(int ExitCode, string Output, string Error);

/// <summary>
/// Runs the installed git, so your own credentials and settings apply. It never asks for a password:
/// what needs one fails and says so.
/// </summary>
public static class GitCommand
{
    private const int MaxOutput = 4_000_000;

    // Found on PATH only: not in the current folder, where anything could be.
    private static readonly Lazy<string?> Program = new(() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => folder.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, OperatingSystem.IsWindows() ? "git.exe" : "git"))
            .FirstOrDefault(File.Exists));

    /// <summary>Runs git in a repository and returns how it went, without throwing for a failure.</summary>
    public static async Task<GitResult> TryRunAsync(string repository, TimeSpan limit, CancellationToken cancellationToken, params string[] arguments)
    {
        var start = new ProcessStartInfo(Program.Value ?? throw new InvalidOperationException("git isn't installed, or not on PATH."))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in (string[])
            [
                "-C", repository,
                // A repository's settings must not start programs just because it was looked at.
                "-c", "core.fsmonitor=false",
                "-c", "core.quotepath=false",
                "-c", "credential.interactive=never",
                .. arguments,
            ])
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_ASKPASS"] = "";
        start.Environment["SSH_ASKPASS_REQUIRE"] = "never";
        start.Environment["GCM_INTERACTIVE"] = "never";

        using var process = Process.Start(start) ?? throw new InvalidOperationException("git didn't start.");
        process.StandardInput.Close();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(limit);
        try
        {
            var output = ReadAsync(process.StandardOutput, stop.Token);
            var error = ReadAsync(process.StandardError, stop.Token);
            await process.WaitForExitAsync(stop.Token).ConfigureAwait(false);
            return new(process.ExitCode, await output.ConfigureAwait(false), (await error.ConfigureAwait(false)).Trim());
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It ended meanwhile.
            }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"git took longer than {limit.TotalSeconds:0} seconds.");
        }
    }

    /// <summary>Runs git in a repository; a failure is thrown with what git said.</summary>
    public static async Task<string> RunAsync(string repository, CancellationToken cancellationToken, params string[] arguments)
    {
        var result = await TryRunAsync(repository, TimeSpan.FromSeconds(60), cancellationToken, arguments).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.Output : throw new InvalidOperationException(Problem(result));
    }

    /// <summary>What went wrong, in words.</summary>
    public static string Problem(GitResult result)
    {
        var error = result.Error.Length > 0 ? result.Error : result.Output.Trim();
        if (error.Contains("terminal prompts disabled", StringComparison.Ordinal) || error.Contains("could not read Username", StringComparison.Ordinal) ||
            error.Contains("could not read Password", StringComparison.Ordinal) || error.Contains("Permission denied (publickey", StringComparison.Ordinal))
        {
            return "It needs a password or key; run git there yourself once.";
        }
        return error.Length == 0 ? $"git ended with code {result.ExitCode}." : error.Length > 1000 ? error[..1000] : error;
    }

    // Reads to the end, keeping only so much, so a huge diff can't fill the memory.
    private static async Task<string> ReadAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        var buffer = new char[8192];
        int read;
        while ((read = await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            text.Append(buffer, 0, Math.Min(read, MaxOutput - text.Length));
        return text.ToString();
    }
}
