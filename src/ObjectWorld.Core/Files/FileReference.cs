namespace ObjectWorld.Core.Files;

/// <summary>
/// How a property names a file (Spec 41 §2): by ID, so it survives a rename or move. <c>file:&lt;id&gt;</c> is a file of the
/// document the object is in: the world's, or the app's own for an object in an app. <c>world-file:&lt;id&gt;</c>, in an app, is
/// one of the world's files (§9).
/// </summary>
public readonly record struct FileReference(FileId Id, bool OfWorld = false)
{
    private const string Own = "file:";
    private const string World = "world-file:";

    public static bool TryParse(string? text, out FileReference reference)
    {
        reference = default;
        if (text is null)
            return false;
        var ofWorld = text.StartsWith(World, StringComparison.Ordinal);
        if (!ofWorld && !text.StartsWith(Own, StringComparison.Ordinal) ||
            !Guid.TryParseExact(text[(ofWorld ? World : Own).Length..], "D", out var id) || id == Guid.Empty)
            return false;
        reference = new FileReference(new FileId(id), ofWorld);
        return true;
    }

    public override string ToString() => (OfWorld ? World : Own) + Id;
}
