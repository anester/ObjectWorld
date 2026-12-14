using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ObjectWorld.Extensions.Ssh;

/// <summary>What a script printed on the host and how it ended.</summary>
public sealed record SshResult(int ExitCode, string Output, string Error);

/// <summary>Runs shell scripts on a host. Tests use a fake one.</summary>
public interface ISsh
{
    Task<SshResult> RunAsync(string host, string script, TimeSpan limit, CancellationToken cancellationToken);

    /// <summary>What a script prints, line by line as it arrives (followed logs).</summary>
    IAsyncEnumerable<string> LinesAsync(string host, string script, CancellationToken cancellationToken);
}

/// <summary>
/// The installed OpenSSH <c>ssh</c>, so your own config, keys and agent apply. It never prompts, and
/// refuses a host key it doesn't know. The script goes to the host's <c>sh</c> on standard input, so
/// nothing of it is on a command line here.
/// </summary>
public sealed partial class OpenSsh(Func<string?> program) : ISsh
{
    /// <summary>Another program to run instead of <c>ssh</c>, for tests.</summary>
    public const string ProgramVariable = "OBJECTWORLD_SSH";

    private const int MaxOutput = 1_000_000;

    public static readonly IReadOnlyList<string> Options =
    [
        "-T",
        "-o", "BatchMode=yes",
        "-o", "StrictHostKeyChecking=yes",
        "-o", "ConnectTimeout=10",
        "-o", "ForwardAgent=no",
        "-o", "ClearAllForwardings=yes",
        "-o", "PermitLocalCommand=no",
        "-o", "RemoteCommand=none",
    ];

    [GeneratedRegex(@"^([A-Za-z0-9_][A-Za-z0-9_.\-]*@)?[A-Za-z0-9_\[][A-Za-z0-9_.\-:\[\]%]*$")]
    private static partial Regex Destination();

    /// <summary>A name from your SSH config or <c>user@host</c>, checked so it can't be an option.</summary>
    public static string Host(string text)
    {
        text = text.Trim();
        return text.Length <= 255 && Destination().IsMatch(text)
            ? text
            : throw new InvalidOperationException(text.Length == 0 ? "Set the SSH host's host." : $"'{text}' isn't a host name or user@host.");
    }

    /// <summary>A value as one word for the remote shell, whatever is in it.</summary>
    public static string Quote(string value) => value.Contains('\0')
        ? throw new ArgumentException("A value can't hold a null character.", nameof(value))
        : "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>What went wrong, in words.</summary>
    public static string Problem(SshResult result)
    {
        var error = result.Error.Trim();
        if (error.Contains("Host key verification failed", StringComparison.Ordinal) || error.Contains("host key is known", StringComparison.Ordinal) ||
            error.Contains("REMOTE HOST IDENTIFICATION HAS CHANGED", StringComparison.Ordinal))
        {
            return "The host's key isn't known, or has changed. Connect once with ssh in a terminal and check it.";
        }
        if (error.Contains("Permission denied (", StringComparison.Ordinal))
            return "Sign-in failed. Nothing asks for a password here: a key with one works through the SSH agent only.";
        if (error.Length == 0)
            error = result.Output.Trim();
        return error.Length == 0 ? $"The command ended with code {result.ExitCode}." : error.Length > 1000 ? error[..1000] : error;
    }

    private Process Start(string host, string script)
    {
        var named = program();
        var start = new ProcessStartInfo(string.IsNullOrWhiteSpace(named) ? FindSsh() : named.Trim())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in (string[])[.. Options, "--", Host(host), "sh -s"])
            start.ArgumentList.Add(argument);
        start.Environment["SSH_ASKPASS_REQUIRE"] = "never";
        var process = Process.Start(start) ?? throw new InvalidOperationException("ssh didn't start.");
        try
        {
            // The remote shell wants line feeds only.
            process.StandardInput.Write(script.ReplaceLineEndings("\n") + "\n");
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // It ended before reading; what it said tells why.
        }
        return process;
    }

    // Found on PATH only: not in the current folder, where anything could be.
    private static string FindSsh() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(folder => folder.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Select(folder => Path.Combine(folder, OperatingSystem.IsWindows() ? "ssh.exe" : "ssh"))
            .FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("ssh isn't installed, or not on PATH.");

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It ended meanwhile.
        }
    }

    public async Task<SshResult> RunAsync(string host, string script, TimeSpan limit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Start(host, script);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(limit);
        try
        {
            var output = ReadAsync(process.StandardOutput, stop.Token);
            var error = ReadAsync(process.StandardError, stop.Token);
            await process.WaitForExitAsync(stop.Token).ConfigureAwait(false);
            return new(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"The host didn't finish within {limit.TotalSeconds:0} seconds.");
        }
    }

    public async IAsyncEnumerable<string> LinesAsync(string host, string script, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var process = Start(host, script);
        try
        {
            var error = ReadAsync(process.StandardError, cancellationToken);
            while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                yield return line;
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new InvalidOperationException(Problem(new(process.ExitCode, "", await error.ConfigureAwait(false))));
        }
        finally
        {
            Kill(process);
        }
    }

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
