using System.ComponentModel;
using System.Diagnostics;
using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Logs;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting;

/// <summary>
/// Spec 19 §5. Scripts run with the user's permissions, so only in a trusted world, and only after
/// showing the whole command. Parameters are read by parsing the script, which does not run it.
/// </summary>
public sealed class ScriptRunnerRuntime(ObjectRuntimeContext context) : ObjectRuntime(context), IScriptRunner
{
    private const string Discover = """
        $tokens = $null; $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($env:OBJECTWORLD_SCRIPT, [ref]$tokens, [ref]$errors)
        if ($errors.Count) { [Console]::Error.WriteLine($errors[0].Message); exit 1 }
        foreach ($p in $ast.ParamBlock.Parameters) {
          $mandatory = $false
          foreach ($a in $p.Attributes) {
            foreach ($n in $a.NamedArguments) { if ($n.ArgumentName -eq 'Mandatory' -and ($n.ExpressionOmitted -or $n.Argument.Extent.Text -eq '$true')) { $mandatory = $true } }
          }
          '{0}|{1}|{2}' -f $p.Name.VariablePath.UserPath, $p.StaticType.Name, $mandatory
        }
        """;

    private static readonly string Shell = FindShell();
    private readonly Lock _gate = new();
    private Process? _running;
    private bool _busy;

    public LogBuffer Log { get; } = new();

    public bool IsRunning => _busy;

    private string Folder => ((ScriptRunnerObject)Self).Folder;

    public IReadOnlyList<string> Scripts
    {
        get
        {
            var folder = Folder;
            return Path.IsPathFullyQualified(folder) && Directory.Exists(folder)
                ? [.. Directory.EnumerateFiles(folder, "*.ps1").Select(f => Path.GetFileName(f)).Order(StringComparer.OrdinalIgnoreCase)]
                : [];
        }
    }

    public async Task<IReadOnlyList<ScriptParameter>> ParametersAsync(string script, CancellationToken cancellationToken = default)
    {
        var start = Start(["-Command", Discover]);
        start.Environment["OBJECTWORLD_SCRIPT"] = ScriptPath(script);
        using var process = Process.Start(start) ?? throw new WorldException("PowerShell did not start.");
        process.StandardInput.Close();
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new WorldException($"'{script}' can't be read: {(await error.ConfigureAwait(false)).Trim()}");
        return
        [
            .. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => line.Split('|'))
                .Where(p => p.Length == 3)
                .Select(p => new ScriptParameter(p[0], p[1], p[2] == "True")),
        ];
    }

    public async Task<int?> RunAsync(string script, IReadOnlyDictionary<string, string> arguments, CancellationToken cancellationToken = default)
    {
        var path = ScriptPath(script);
        var parameters = await ParametersAsync(script, cancellationToken).ConfigureAwait(false);
        var args = new List<string> { "-File", path };
        var shown = new List<string> { Path.GetFileNameWithoutExtension(Shell), "-File", Quote(path) };
        foreach (var (name, value) in arguments)
        {
            var parameter = parameters.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new WorldException($"'{script}' has no parameter '{name}'.");
            if (parameter.IsSwitch)
            {
                if (bool.TryParse(value, out var on) && on)
                {
                    args.Add("-" + parameter.Name);
                    shown.Add("-" + parameter.Name);
                }
                continue;
            }
            args.AddRange(["-" + parameter.Name, value]);
            shown.AddRange(["-" + parameter.Name, parameter.IsSecret ? "•••" : Quote(value)]);
        }

        lock (_gate)
        {
            if (_busy)
                throw new WorldException("A script is already running here.");
            _busy = true;
        }
        try
        {
            var command = string.Join(' ', shown);
            if (!await Context.World.Alerts.ConfirmAsync($"Run this script? It runs with your full permissions.\n\n{command}", "Run script", cancellationToken).ConfigureAwait(false))
                return null;
            return await ExecuteAsync(path, args, command, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<int> ExecuteAsync(string path, List<string> args, string command, CancellationToken cancellationToken)
    {
        var start = Start(args);
        start.WorkingDirectory = Path.GetDirectoryName(path)!;
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data is null ? null : "ERROR " + e.Data);
        using var closing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Context.WorldClosing);
        Log.Append("> " + command);
        process.Start();
        lock (_gate)
            _running = process;
        try
        {
            using var kill = closing.Token.Register(Stop);
            process.StandardInput.Close();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            var code = process.ExitCode;
            Log.Append($"> exit {code}");
            Context.World.Activity.Record("Run " + command, Self.Name ?? "Script runner", code == 0, code == 0 ? "" : $"exit {code}");
            return code;
        }
        finally
        {
            lock (_gate)
                _running = null;
        }
    }

    private void Append(string? line)
    {
        if (line is not null)
            Log.Append(line);
    }

    public void Stop()
    {
        lock (_gate)
        {
            try
            {
                _running?.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
                // It ended by itself.
            }
        }
    }

    public override ValueTask DisposeAsync()
    {
        Stop();
        return ValueTask.CompletedTask;
    }

    // A file name in the folder, never a path, in a trusted world only.
    private string ScriptPath(string script)
    {
        if (!Context.Services.IsTrusted)
            throw new WorldException("Scripts only run in a trusted world.");
        return Scripts.Contains(script, StringComparer.OrdinalIgnoreCase)
            ? Path.Combine(Folder, script)
            : throw new WorldException($"There is no script '{script}' in the folder.");
    }

    private static ProcessStartInfo Start(IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(Shell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // RemoteSigned: local scripts run, downloaded ones still need a signature.
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "RemoteSigned" }.Concat(args))
            start.ArgumentList.Add(arg);
        return start;
    }

    private static string FindShell()
    {
        var name = OperatingSystem.IsWindows() ? "pwsh.exe" : "pwsh";
        var found = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, name))
            .FirstOrDefault(File.Exists);
        return found ?? (OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh");
    }

    private static string Quote(string text) => "\"" + text.Replace("\"", "\\\"") + "\"";
}
