using System.Text;

namespace ObjectWorld.Core.Files;

/// <summary>How a text file is stored (Spec 41 §7), so an edit keeps its encoding: UTF-8 with or without a BOM, or UTF-16.</summary>
public sealed record TextFormat(string Name, bool HasBom)
{
    public static readonly TextFormat Utf8 = new("UTF-8", false);
    public static readonly TextFormat Utf8Bom = new("UTF-8", true);
    public static readonly TextFormat Utf16 = new("UTF-16 LE", true);
    public static readonly TextFormat Utf16BigEndian = new("UTF-16 BE", true);

    private Encoding Encoding => Name switch
    {
        "UTF-16 LE" => new UnicodeEncoding(bigEndian: false, HasBom, throwOnInvalidBytes: true),
        "UTF-16 BE" => new UnicodeEncoding(bigEndian: true, HasBom, throwOnInvalidBytes: true),
        _ => new UTF8Encoding(HasBom, throwOnInvalidBytes: true),
    };

    /// <summary>The text of a file and how it is stored; false when it isn't text in one of these encodings, so an edit would damage it.</summary>
    public static bool TryRead(ReadOnlySpan<byte> bytes, out string text, out TextFormat format)
    {
        format = bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? Utf8Bom
            : bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) ? Utf16
            : bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) ? Utf16BigEndian
            : Utf8;
        var encoding = format.Encoding;
        try
        {
            text = encoding.GetString(bytes[encoding.Preamble.Length..]);
            return !text.Contains('\0');
        }
        catch (DecoderFallbackException)
        {
            text = "";
            return false;
        }
    }

    /// <exception cref="EncoderFallbackException">The text has half of a surrogate pair, which can't be stored.</exception>
    public byte[] GetBytes(string text) => [.. Encoding.GetPreamble(), .. Encoding.GetBytes(text)];

    /// <summary>The line ending most lines of a text have; Windows' own for a text of one line.</summary>
    public static string LineEnding(string text)
    {
        var lines = text.AsSpan().Count('\n');
        return lines == 0 ? "\r\n" : text.AsSpan().Count("\r\n") * 2 >= lines ? "\r\n" : "\n";
    }

    /// <summary><paramref name="text"/> with every line ended as in <paramref name="like"/>.</summary>
    public static string WithLineEndings(string text, string like) => text.ReplaceLineEndings(LineEnding(like));
}
