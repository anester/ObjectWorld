using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Mounts;

/// <summary>
/// The text by which a script remembers a file of a mounted folder (Spec 42 §6): the mount's name and the path in it, encoded, with a check
/// that ties it to the world or app that declared the mount. One that was typed, changed or brought from elsewhere means nothing. It isn't
/// a secret; what keeps everyone in the folder is <see cref="MountPath"/> and the source.
/// </summary>
public static partial class MountReference
{
    private const string Prefix = "owmount1:";
    private const int CheckLength = 12;

    [GeneratedRegex(Prefix + "[A-Za-z0-9_-]{16,}", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Pattern { get; }

    /// <param name="owner">The world's or App object's ID.</param>
    public static string Write(Guid owner, string mount, string path)
    {
        var content = Encoding.UTF8.GetBytes($"{mount}/{path}");
        return Prefix + Base64Url.EncodeToString([.. Check(owner, content), .. content]);
    }

    /// <summary>The mount and path of a reference of this owner; false for any other text.</summary>
    public static bool TryRead(string? reference, Guid owner, [NotNullWhen(true)] out string? mount, [NotNullWhen(true)] out string? path)
    {
        (mount, path) = (null, null);
        if (reference is null || reference.Length > 32_000 || !reference.StartsWith(Prefix, StringComparison.Ordinal) || !Base64Url.IsValid(reference.AsSpan(Prefix.Length)))
            return false;
        var bytes = Base64Url.DecodeFromChars(reference.AsSpan(Prefix.Length));
        if (bytes.Length <= CheckLength || !bytes.AsSpan(0, CheckLength).SequenceEqual(Check(owner, bytes.AsSpan(CheckLength))))
            return false;
        var content = Encoding.UTF8.GetString(bytes.AsSpan(CheckLength)).Split('/', 2);
        if (content.Length < 2 || !MountDeclarations.IsName(content[0]) || !MountPath.TryParse(content[1], out _))
            return false;
        (mount, path) = (content[0], content[1]);
        return true;
    }

    /// <summary>Whether a value has a reference in it, anywhere. A saved world must not (§6).</summary>
    public static bool IsIn(WorldValue value) => value switch
    {
        StringValue s => s.Value.Contains(Prefix, StringComparison.Ordinal) && Pattern.IsMatch(s.Value),
        ListValue l => l.Items.Any(IsIn),
        MapValue m => m.Entries.Values.Any(IsIn),
        _ => false,
    };

    private static byte[] Check(Guid owner, ReadOnlySpan<byte> content)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(owner.ToByteArray());
        hash.AppendData(content);
        return hash.GetHashAndReset()[..CheckLength];
    }
}
