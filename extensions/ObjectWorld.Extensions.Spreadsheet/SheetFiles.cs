using System.Text;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>A workbook in one of the world's files (Spec 41.14): an <c>.owsheet</c> has exactly the JSON of the <c>workbook</c> property, as UTF-8.</summary>
public static class SheetFiles
{
    public const string Extension = "owsheet";
    public const string TypeId = "spreadsheet.owsheet";
    public const string XlsxTypeId = "spreadsheet.xlsx";

    private const string WorkbookKey = "workbook";

    /// <summary>The longest workbook, if every character takes three bytes.</summary>
    public const long MaxBytes = 3L * SpreadsheetLimits.MaxWorkbookChars;

    private static readonly UTF8Encoding s_strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static readonly LinkedFileDefinition Link = new()
    {
        Folder = "Spreadsheets",
        Keys = [WorkbookKey, PropertyKeys.ReadOnly],
        ReadOnlyKey = PropertyKeys.ReadOnly,
        MaxBytes = MaxBytes,
        NameFor = (_, entry) => entry is null ? (Extension, TypeId) : null,
        Write = (properties, _) =>
        {
            try { return s_strict.GetBytes(properties[WorkbookKey].AsString()); }
            catch (EncoderFallbackException) { throw new WorldFileException("The workbook has a character that can't be stored. Nothing was changed."); }
        },
        Read = (entry, bytes) =>
        {
            if (!IsSheet(entry))
                throw new WorldFileException($"'{entry.Name}' isn't a spreadsheet file (.{Extension}). The file is unchanged.");
            return new Dictionary<string, WorldValue> { [WorkbookKey] = WorldValue.Of(ReadText(entry.Name, bytes)) };
        },
    };

    private static bool IsSheet(FileEntry entry) => entry.TypeId is null ? WorldPath.ExtensionOf(entry.Name) == Extension : entry.TypeId == TypeId;

    /// <summary>The JSON in a file. Whether it is a workbook is said where it is shown, as for the property.</summary>
    internal static string ReadText(string name, byte[] bytes)
    {
        try { return s_strict.GetString(bytes); }
        catch (DecoderFallbackException) { throw new WorldFileException($"'{name}' isn't text in UTF-8, so it isn't a spreadsheet. The file is unchanged."); }
    }

    public static byte[] ToBytes(string text) => s_strict.GetBytes(text);

    /// <summary>A new file: one empty sheet.</summary>
    public static byte[] Template() => ToBytes(WorkbookSerializer.Write(Workbook.CreateEmpty()));
}
