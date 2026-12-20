namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>Spec 37 §9: every number that limits a workbook, in one place.</summary>
public static class SpreadsheetLimits
{
    public const int MaxRows = 1_048_576;
    public const int MaxColumns = 16_384;
    public const int MaxSheets = 32;
    public const int MaxCellsPerSheet = 250_000;
    public const int MaxCellsPerWorkbook = 1_000_000;
    public const int MaxCellChars = 32_000;
    public const int MaxFormulaChars = 8_192;
    public const int MaxSheetNameChars = 31;
    public const int MaxWorkbookChars = 25 * 1024 * 1024;
    public const int MaxWorkbookCharsPerWorld = 50 * 1024 * 1024;
    public const int MaxImportFileBytes = 20 * 1024 * 1024;
    public const int MinUndoSteps = 100;
    public const int MaxUndoBytes = 20 * 1024 * 1024;
    public const double DefaultColumnWidth = 64;
    public const double DefaultRowHeight = 20;
    public const double MinLineSize = 2;
    public const double MaxColumnWidth = 2000;
    public const double MaxRowHeight = 1000;

    public static string TooMany(string what, long count, long limit) =>
        $"Too many {what}: {count:N0} is {count - limit:N0} over the limit of {limit:N0}.";

    public static string TooLong(string what, long length, long limit) =>
        $"{what} is too long: {length:N0} characters is {length - limit:N0} over the limit of {limit:N0}.";
}
