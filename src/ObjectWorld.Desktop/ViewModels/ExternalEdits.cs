using System.Diagnostics;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>Opens a file with the program Windows has for it. Tests use a fake.</summary>
public interface IProgramLauncher
{
    void Open(string path);
}

public sealed class WindowsProgramLauncher : IProgramLauncher
{
    public void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
}

/// <summary>
/// Edit in another program (Spec 41 §8): a temporary copy of a file is opened with Windows' program for it, and each save comes back as a
/// new version, until the user finishes or the world closes. Only the user starts this, from a menu; nothing for scripts leads here.
/// </summary>
public sealed class ExternalEdits : IDisposable
{
    /// <summary>What Windows would run, install or follow instead of opening for editing. Never opened.</summary>
    public static readonly IReadOnlySet<string> Refused = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "ade", "adp", "appinstaller", "application", "appref-ms", "appx", "appxbundle", "bas", "bat", "chm", "cmd", "com", "cpl", "crt", "csh", "der",
        "desktop", "diagcab", "dll", "exe", "gadget", "hlp", "hta", "inf", "ins", "iso", "img", "isp", "jar", "jnlp", "js", "jse", "ksh", "library-ms", "lnk",
        "mad", "maf", "mam", "maq", "mar", "mas", "mat", "mau", "mav", "maw", "mda", "mdb", "mde", "mdt", "mdw", "mdz", "msc", "msh", "msh1", "msh2",
        "mshxml", "msh1xml", "msh2xml", "msi", "msix", "msixbundle", "msp", "mst", "msu", "ocx", "ops", "pcd", "pif", "pl", "plg", "prf", "prg", "ps1", "ps1xml",
        "ps2", "ps2xml", "psc1", "psc2", "psd1", "psm1", "pst", "py", "pyc", "pyo", "pyw", "pyz", "pyzw", "rb", "rdp", "reg", "scf", "scr", "sct",
        "search-ms", "searchconnector-ms", "settingcontent-ms", "sh", "shb", "shs", "slk", "sys", "theme", "themepack", "url", "vb", "vbe", "vbp", "vbs", "vhd",
        "vhdx", "vsmacros", "vsto", "vsw", "website", "ws", "wsc", "wsf", "wsh", "xbap", "xll", "xnk",
    };

    private const string LockName = ".lock";
    private readonly string _folder;
    private readonly IProgramLauncher _launcher;
    private readonly IDialogService _dialogs;
    private readonly TimeProvider _time;
    private readonly List<Edit> _edits = [];

    /// <param name="folder">Where the temporary copies go; leftovers of an earlier run are removed from it now.</param>
    public ExternalEdits(string folder, IProgramLauncher launcher, IDialogService dialogs, TimeProvider? time = null)
    {
        (_folder, _launcher, _dialogs, _time) = (folder, launcher, dialogs, time ?? TimeProvider.System);
        RemoveLeftovers();
    }

    public static string DefaultFolder => Path.Combine(Path.GetTempPath(), "ObjectWorld", "Edits");

    public event EventHandler? Changed;

    public bool IsEditing(WorldRuntime world, FileId id) => _edits.Any(e => e.World == world && e.Id == id);
    public int Count => _edits.Count;

    public static bool IsRefused(string name) => Refused.Contains(WorldPath.ExtensionOf(name));

    /// <summary>Opens a copy. Returns why not, or null when it is open or the user said no.</summary>
    /// <param name="imported">The world came from elsewhere: ask first, and mark the copy as from the internet.</param>
    public async Task<string?> StartAsync(WorldRuntime world, FileId id, Func<WorldCommand, CommandResult> run, Action<string> report, bool imported)
    {
        if (world.Files.Find(id) is not { IsFolder: false } first || world.Files.IsDeleted(id))
            return "The file no longer exists.";
        if (IsRefused(first.Name))
            return $"'{first.Name}' isn't opened in another program: Windows could run it instead of editing it.";
        if (first.ReadOnly)
            return $"'{first.Name}' is read-only.";
        if (_edits.FirstOrDefault(e => e.World == world && e.Id == id) is { } open)
            return Launch(open.Path);
        if (imported && !await _dialogs.ConfirmAsync("Edit in another program",
                $"This world came from somewhere else. Open its file '{first.Name}' in the program Windows has for it? Only do this if you trust where the world came from.", "Open"))
            return null;
        // The answer took a while: look again.
        world.FlushFiles(id);
        if (world.IsClosed || world.Files.Find(id) is not { } entry || world.Files.IsDeleted(id) || IsRefused(entry.Name))
            return "The file no longer exists.";

        var folder = Path.Combine(_folder, Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, entry.Name);
        FileStream? held = null;
        try
        {
            Directory.CreateDirectory(folder);
            held = new FileStream(Path.Combine(folder, LockName), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using (var from = world.Contents.Open(entry.Content!.Value))
            using (var to = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                from.CopyTo(to);
            if (imported && OperatingSystem.IsWindows())
                File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            held?.Dispose();
            Remove(folder);
            return $"A copy of '{entry.Name}' couldn't be made: {ex.Message}";
        }
        var edit = new Edit(world, id, run, report, folder, path, held) { Base = entry.Content!.Value };
        edit.Seen = edit.Taken = Stamp(path);
        if (Launch(path) is { } failed)
        {
            End(edit);
            return failed;
        }
        edit.Flushing = (_, closing) =>
        {
            if (closing)
                Close(edit);
        };
        world.FlushingFiles += edit.Flushing;
        _edits.Add(edit);
        Changed?.Invoke(this, EventArgs.Empty);
        return null;
    }

    private string? Launch(string path)
    {
        try
        {
            _launcher.Open(path);
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return $"No program opened '{Path.GetFileName(path)}': {ex.Message}";
        }
    }

    /// <summary>Looks for saves; call it every second or so. A save is taken once the copy has stayed the same between two calls.</summary>
    public async Task PollAsync()
    {
        foreach (var edit in _edits.ToList())
        {
            var stamp = Stamp(edit.Path);
            var settled = stamp == edit.Seen;
            edit.Seen = stamp;
            if (settled && stamp is not null && stamp != edit.Taken && !edit.Asking)
                await TakeAsync(edit, ask: true);
        }
    }

    /// <summary>Finish editing: takes a last save and removes the copy.</summary>
    public async Task FinishAsync(WorldRuntime world, FileId id)
    {
        if (_edits.FirstOrDefault(e => e.World == world && e.Id == id) is not { } edit)
            return;
        if (Stamp(edit.Path) is { } stamp && stamp != edit.Taken && !await TakeAsync(edit, ask: true))
            return; // refused or still being written: the copy is the only one of these changes, so it stays
        End(edit);
    }

    /// <summary>The world is closing: there is no time to ask, so when both sides changed, both are kept.</summary>
    private void Close(Edit edit)
    {
        if (Stamp(edit.Path) is { } stamp && stamp != edit.Taken && !TakeAsync(edit, ask: false).GetAwaiter().GetResult())
        {
            // The changes couldn't be stored: the copy is never removed, and the message says where it is.
            edit.Report($"The last changes to '{Path.GetFileName(edit.Path)}' couldn't be brought back. They are kept in {edit.Path}.");
            End(edit, keepCopy: true);
            return;
        }
        End(edit);
    }

    private async Task<bool> TakeAsync(Edit edit, bool ask)
    {
        var name = Path.GetFileName(edit.Path);
        try
        {
            var stamp = Stamp(edit.Path);
            ContentRef saved;
            using (var stream = new FileStream(edit.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                saved = edit.World.Contents.Add(stream, edit.World.FileLimits.MaxFileBytes);
            var now = edit.World.Files.Find(edit.Id);
            var gone = now is null || edit.World.Files.IsDeleted(edit.Id);
            if (saved == edit.Base || now?.Content == saved && !gone)
            {
                (edit.Taken, edit.Base) = (stamp, saved);
                return true;
            }
            var both = gone;
            if (!gone && now!.Content != edit.Base)
            {
                const string Mine = "The one saved in the other program", Theirs = "The one in the world", Both = "Keep both";
                string? answer = Both;
                if (ask)
                {
                    edit.Asking = true;
                    try { answer = await _dialogs.ChooseAsync("Edit in another program", $"'{name}' was also changed in the world. Which one do you want?", [Mine, Theirs, Both]); }
                    finally { edit.Asking = false; }
                    if (edit.World.IsClosed || !_edits.Contains(edit))
                        return true; // closed while asking, which kept both
                }
                if (answer == Theirs)
                {
                    (edit.Taken, edit.Base) = (stamp, edit.World.Files.Find(edit.Id)?.Content ?? saved);
                    return true;
                }
                both = answer != Mine;
            }
            var result = both ? KeepBoth(edit, now, saved) : edit.Run(new WriteFileCommand(edit.Id, saved, _time.GetUtcNow()));
            if (!result.Succeeded)
            {
                edit.Report($"The changes to '{name}' couldn't be brought back: {result.Error}");
                edit.Taken = stamp; // said once; the next save tries again
                return false;
            }
            (edit.Taken, edit.Base) = (stamp, both ? edit.World.Files.Find(edit.Id)?.Content ?? saved : saved);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // still being written, most likely: the next look tries again
        }
    }

    private CommandResult KeepBoth(Edit edit, FileEntry? now, ContentRef saved)
    {
        var tree = edit.World.Files;
        var name = Path.GetFileName(edit.Path);
        var parent = now?.ParentId is { } p && tree.Find(p) is not null && !tree.IsDeleted(p) ? p : (FileId?)null;
        var free = WorldPath.FreeName($"{Path.GetFileNameWithoutExtension(name)} (edited){Path.GetExtension(name)}", n => tree.Child(parent, n) is not null);
        return edit.Run(new CreateFileCommand(parent, free, saved, now?.TypeId, _time.GetUtcNow()));
    }

    private void End(Edit edit, bool keepCopy = false)
    {
        edit.World.FlushingFiles -= edit.Flushing;
        edit.Held.Dispose();
        _edits.Remove(edit);
        if (!keepCopy)
            Remove(edit.Folder);
        else
        {
            // Without this file it isn't a leftover, so no later start removes it.
            try { File.Delete(Path.Combine(edit.Folder, LockName)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static (DateTime, long)? Stamp(string path)
    {
        try { return new FileInfo(path) is { Exists: true } info ? (info.LastWriteTimeUtc, info.Length) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Removes a copy's folder; one a program still holds is left for the next start.</summary>
    private static void Remove(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void RemoveLeftovers()
    {
        try
        {
            if (!Directory.Exists(_folder))
                return;
            foreach (var folder in Directory.GetDirectories(_folder))
            {
                // Only folders this class made, and not those another running ObjectWorld still holds.
                var held = Path.Combine(folder, LockName);
                if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) || !File.Exists(held))
                    continue;
                try { using var _ = new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                Remove(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Takes the last saves and removes the copies.</summary>
    public void Dispose()
    {
        foreach (var edit in _edits.ToList())
            if (edit.World.IsClosed)
                End(edit);
            else
                Close(edit);
    }

    private sealed class Edit(WorldRuntime world, FileId id, Func<WorldCommand, CommandResult> run, Action<string> report, string folder, string path, FileStream held)
    {
        public WorldRuntime World { get; } = world;
        public FileId Id { get; } = id;
        public Func<WorldCommand, CommandResult> Run { get; } = run;
        public Action<string> Report { get; } = report;
        public string Folder { get; } = folder;
        public string Path { get; } = path;
        public FileStream Held { get; } = held;

        /// <summary>The contents both sides had last.</summary>
        public ContentRef Base { get; set; }

        /// <summary>The copy when it was last looked at, and when its contents were last taken.</summary>
        public (DateTime, long)? Seen { get; set; }
        public (DateTime, long)? Taken { get; set; }
        public bool Asking { get; set; }
        public Action<FileId?, bool>? Flushing { get; set; }
    }
}
