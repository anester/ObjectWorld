using System.Text;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Files;

/// <summary>
/// Path rules (spec 7 §3): any full path on the machine; environment variables are kept as typed
/// and expanded when the path is used; relative paths are refused.
/// </summary>
public static class FilePaths
{
    public const string NotTrusted = "Not read: trust this world to read files.";

    /// <summary>The cap on any single read.</summary>
    public const long MaxBytes = 50L * 1024 * 1024;

    public static string Expand(string path) => Environment.ExpandEnvironmentVariables(path.Trim());

    /// <summary>
    /// Null for an acceptable path (or an empty one). A path that starts with a variable this
    /// machine doesn't define, such as <c>%ONEDRIVE%</c>, is accepted: it may exist elsewhere.
    /// </summary>
    public static string? Validate(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.Length == 0)
            return null;
        var expanded = Expand(trimmed);
        if (expanded.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            return "The path contains characters that aren't allowed in paths.";
        if (!Path.IsPathFullyQualified(expanded) && !expanded.StartsWith('%'))
            return @"Use a full path, such as C:\Data\orders.csv or %USERPROFILE%\Pictures. Relative paths aren't supported.";
        return null;
    }

    /// <summary>The property validator: a String up to 2,000 characters that <see cref="Validate(string)"/> accepts.</summary>
    public static string? Validator(WorldValue value) =>
        value is StringValue s ? s.Value.Length > 2000 ? "At most 2000 characters." : Validate(s.Value) : "Expected a String.";

    /// <summary>The <c>encoding</c> property's values; used when the file has no byte-order mark.</summary>
    public static Encoding EncodingFor(string name) => name switch
    {
        "utf-16" => Encoding.Unicode,
        "latin1" => Encoding.Latin1,
        "ascii" => Encoding.ASCII,
        _ => new UTF8Encoding(false),
    };

    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };
}

/// <summary>Capped, share-friendly reads: other programs may keep the file open for writing.</summary>
public static class FileReading
{
    private static FileStream Open(string path, bool async)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920,
                async ? FileOptions.Asynchronous | FileOptions.SequentialScan : FileOptions.SequentialScan);
        }
        catch (FileNotFoundException)
        {
            throw new FileNotFoundException($"{path} doesn't exist.", path);
        }
        catch (DirectoryNotFoundException)
        {
            throw new FileNotFoundException($"{path} doesn't exist.", path);
        }
        catch (IOException ex)
        {
            throw new IOException($"Could not read {path}: another program may have it locked. {ex.Message}", ex);
        }
    }

    private static void CheckSize(FileStream stream, string path)
    {
        if (stream.Length > FilePaths.MaxBytes)
            throw new IOException($"{Path.GetFileName(path)} is {FilePaths.Size(stream.Length)}; files over 50 MB aren't read.");
    }

    public static byte[] ReadBytes(string path)
    {
        using var stream = Open(path, async: false);
        CheckSize(stream, path);
        var buffer = new byte[stream.Length];
        stream.ReadExactly(buffer);
        return buffer;
    }

    public static async Task<byte[]> ReadBytesAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = Open(path, async: true);
        CheckSize(stream, path);
        var buffer = new byte[stream.Length];
        await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer;
    }

    /// <summary>Decodes with the byte-order mark if there is one, else <paramref name="fallback"/>.</summary>
    public static string Decode(byte[] bytes, Encoding fallback)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), fallback, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>Lines split on CRLF, LF or CR; a final line break doesn't add an empty line.</summary>
    public static IReadOnlyList<string> Lines(string text)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
            lines.Add(line);
        return lines;
    }
}
