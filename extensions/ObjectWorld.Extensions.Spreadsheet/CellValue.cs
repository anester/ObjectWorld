namespace ObjectWorld.Extensions.Spreadsheet;

public enum CellValueKind { Empty, Number, Text, Boolean, Error }

/// <summary>What a cell shows: a number (dates are Excel day counts), text, true or false, or an error such as #DIV/0!.</summary>
public readonly record struct CellValue(CellValueKind Kind, double Number = 0, string Text = "", bool Flag = false)
{
    public static CellValue Empty => default;
    public static CellValue Of(double number) => new(CellValueKind.Number, number);
    public static CellValue Of(string text) => new(CellValueKind.Text, Text: text);
    public static CellValue Of(bool flag) => new(CellValueKind.Boolean, Flag: flag);
    public static CellValue Error(string code) => new(CellValueKind.Error, Text: code);

    public bool IsEmpty => Kind == CellValueKind.Empty;
}
