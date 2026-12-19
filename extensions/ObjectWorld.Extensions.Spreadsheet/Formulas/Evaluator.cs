using System.Diagnostics;
using System.Globalization;

namespace ObjectWorld.Extensions.Spreadsheet.Formulas;

/// <summary>A rectangle of cells on a sheet.</summary>
public sealed record RangeArea(Sheet Sheet, int FirstRow, int FirstColumn, int LastRow, int LastColumn)
{
    public int Rows => LastRow - FirstRow + 1;
    public int Columns => LastColumn - FirstColumn + 1;
    public long CellCount => (long)Rows * Columns;
}

/// <summary>What an argument is: a single value, or a reference to one cell or a range.</summary>
public readonly record struct Operand(CellValue Value, RangeArea? Area = null)
{
    public bool IsReference => Area is not null;
}

/// <summary>An error that ends the evaluation of a formula with an error value.</summary>
public sealed class FormulaError(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public static class ErrorCodes
{
    public const string DivZero = "#DIV/0!", Value = "#VALUE!", Ref = "#REF!", Name = "#NAME?", NotAvailable = "#N/A", Num = "#NUM!", Circular = "#CIRCULAR!";
}

/// <summary>Reads cell values for the evaluator. The engine gives the evaluator its view of the workbook through this.</summary>
public interface ICellSource
{
    CellValue ValueAt(Sheet sheet, CellAddress address);
    IEnumerable<KeyValuePair<CellAddress, Cell>> StoredCells(Sheet sheet);
    Sheet? FindSheet(string name);
    string? NameTarget(string name);
}

/// <summary>
/// Evaluates a formula tree to one value (Spec 37 part 1). Evaluation recurses only as deep as the tree, which the parser keeps under
/// <see cref="FormulaParser.MaxDepth"/> levels; chains of cells are walked by the engine, not here.
/// </summary>
public sealed class Evaluator
{
    private const long RangeLimit = 1_000_000;
    private static readonly TimeSpan CellTimeLimit = TimeSpan.FromSeconds(2);

    private readonly ICellSource _source;
    private readonly Sheet _sheet;
    private readonly CellAddress _address;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private int _ticks;

    public Evaluator(ICellSource source, Sheet sheet, CellAddress address, Func<DateTime> now, Random random)
    {
        _source = source;
        _sheet = sheet;
        _address = address;
        Now = now;
        Random = random;
    }

    public Func<DateTime> Now { get; }
    public Random Random { get; }
    public Sheet Sheet => _sheet;
    public CellAddress Address => _address;
    public ICellSource Source => _source;

    /// <summary>Called from loops over cells: gives up on a cell that takes too long.</summary>
    public void Tick()
    {
        if ((++_ticks & 1023) == 0 && _clock.Elapsed > CellTimeLimit) throw new FormulaError(ErrorCodes.Num, "This formula took too long (more than 2 seconds)");
    }

    /// <summary>The value of a formula, errors included. The message of an error is in <paramref name="message"/>.</summary>
    public CellValue Evaluate(FormulaNode node, out string? message)
    {
        message = null;
        try
        {
            var value = Scalar(node);
            return value.Kind == CellValueKind.Empty ? CellValue.Of(0) : value;
        }
        catch (FormulaError e)
        {
            message = e.Message;
            return CellValue.Error(e.Code);
        }
    }

    // ---- values ----

    public CellValue Scalar(FormulaNode node)
    {
        var operand = Operand(node);
        if (operand.Area is not { } area) return operand.Value;
        if (area.CellCount == 1) return _source.ValueAt(area.Sheet, new CellAddress(area.FirstRow, area.FirstColumn));
        throw new FormulaError(ErrorCodes.Value, "A range was used where one value is needed");
    }

    public Operand Operand(FormulaNode node)
    {
        switch (node)
        {
            case NumberNode n: return new Operand(CellValue.Of(n.Value));
            case TextNode t: return new Operand(CellValue.Of(t.Value));
            case BooleanNode b: return new Operand(CellValue.Of(b.Value));
            case ErrorNode { Code: "" }: return new Operand(CellValue.Empty);
            case ErrorNode e: return new Operand(CellValue.Error(e.Code));
            case RefNode r: return new Operand(default, AreaOf(r.Sheet, r, r));
            case RangeNode r: return new Operand(default, AreaOf(r.Sheet, r.From, r.To, r.WholeColumns, r.WholeRows));
            case NameNode n: return NamedOperand(n.Name);
            case UnaryNode u: return new Operand(Unary(u));
            case BinaryNode b: return new Operand(Binary(b));
            case CallNode c: return new Operand(Call(c));
            default: throw new FormulaError(ErrorCodes.Value, "Unknown formula part");
        }
    }

    private Operand NamedOperand(string name)
    {
        var target = _source.NameTarget(name) ?? throw new FormulaError(ErrorCodes.Name, $"'{name}' is not a function, a defined name or a cell");
        if (!FormulaParser.TryParse(target, out var node, out _) || node is not (RefNode or RangeNode))
            throw new FormulaError(ErrorCodes.Ref, $"The name {name} does not refer to a cell or a range");
        return Operand(node);
    }

    private RangeArea AreaOf(string? sheetName, RefNode from, RefNode to, bool wholeColumns = false, bool wholeRows = false)
    {
        var sheet = _sheet;
        if (sheetName is not null) sheet = _source.FindSheet(sheetName) ?? throw new FormulaError(ErrorCodes.Ref, $"There is no sheet named {sheetName}");
        var area = new RangeArea(sheet, Math.Min(from.Row, to.Row), Math.Min(from.Column, to.Column), Math.Max(from.Row, to.Row), Math.Max(from.Column, to.Column));
        if (!wholeColumns && !wholeRows && area.CellCount > RangeLimit)
            throw new FormulaError(ErrorCodes.Num, $"A range of {area.CellCount:N0} cells is over the limit of {RangeLimit:N0}");
        return area;
    }

    // ---- conversions (Excel's rules) ----

    public static bool TryNumber(CellValue v, out double number, out string? errorCode)
    {
        errorCode = null;
        number = 0;
        switch (v.Kind)
        {
            case CellValueKind.Number: number = v.Number; return true;
            case CellValueKind.Empty: return true;
            case CellValueKind.Boolean: number = v.Flag ? 1 : 0; return true;
            case CellValueKind.Error: errorCode = v.Text; return false;
            default:
                var parsed = CellInput.Parse(v.Text.Trim());
                if (v.Text.Trim().Length > 0 && parsed.Formula is null && parsed.Value.Kind == CellValueKind.Number) { number = parsed.Value.Number; return true; }
                errorCode = ErrorCodes.Value;
                return false;
        }
    }

    public double Number(CellValue v)
    {
        if (TryNumber(v, out var n, out var code)) return n;
        throw new FormulaError(code!, code == ErrorCodes.Value ? $"\"{v.Text}\" can't be read as a number" : $"An argument is the error {code}");
    }

    public double Number(FormulaNode node) => Number(Scalar(node));

    public static string Text(CellValue v) => v.Kind switch
    {
        CellValueKind.Number => v.Number.ToString("G15", CultureInfo.InvariantCulture),
        CellValueKind.Boolean => v.Flag ? "TRUE" : "FALSE",
        CellValueKind.Text or CellValueKind.Error => v.Text ?? "",
        _ => "",
    };

    public string TextOf(CellValue v)
    {
        if (v.Kind == CellValueKind.Error) throw new FormulaError(v.Text, $"An argument is the error {v.Text}");
        return Text(v);
    }

    public bool Truth(CellValue v)
    {
        switch (v.Kind)
        {
            case CellValueKind.Boolean: return v.Flag;
            case CellValueKind.Number: return v.Number != 0;
            case CellValueKind.Empty: return false;
            case CellValueKind.Error: throw new FormulaError(v.Text, $"An argument is the error {v.Text}");
            default:
                if (v.Text.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return true;
                if (v.Text.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return false;
                throw new FormulaError(ErrorCodes.Value, $"\"{v.Text}\" is not true or false");
        }
    }

    /// <summary>Excel's order: numbers, then text (not case sensitive), then booleans. An empty cell counts as 0, "" or FALSE to match the other side.</summary>
    public static int Compare(CellValue a, CellValue b)
    {
        if (a.Kind == CellValueKind.Empty) a = b.Kind switch { CellValueKind.Text => CellValue.Of(""), CellValueKind.Boolean => CellValue.Of(false), _ => CellValue.Of(0) };
        if (b.Kind == CellValueKind.Empty) b = a.Kind switch { CellValueKind.Text => CellValue.Of(""), CellValueKind.Boolean => CellValue.Of(false), _ => CellValue.Of(0) };
        static int Rank(CellValue v) => v.Kind switch { CellValueKind.Number => 0, CellValueKind.Text => 1, _ => 2 };
        var (ra, rb) = (Rank(a), Rank(b));
        if (ra != rb) return ra.CompareTo(rb);
        return ra switch
        {
            0 => a.Number.CompareTo(b.Number),
            1 => string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase),
            _ => a.Flag.CompareTo(b.Flag),
        };
    }

    // ---- operators ----

    private CellValue Unary(UnaryNode u)
    {
        var v = Scalar(u.Operand);
        if (u.Operator == '+') return v.Kind == CellValueKind.Error ? v : v.Kind == CellValueKind.Text ? v : CellValue.Of(Number(v));
        var n = Number(v);
        return CellValue.Of(u.Operator == '-' ? -n : n / 100);
    }

    private CellValue Binary(BinaryNode b)
    {
        var left = Scalar(b.Left);
        var right = Scalar(b.Right);
        switch (b.Operator)
        {
            case BinaryOperator.Concat: return CellValue.Of(TextOf(left) + TextOf(right));
            case BinaryOperator.Equal: return CellValue.Of(Check(left, right) is { } e1 ? throw e1 : Compare(left, right) == 0);
            case BinaryOperator.NotEqual: return CellValue.Of(Check(left, right) is { } e2 ? throw e2 : Compare(left, right) != 0);
            case BinaryOperator.Less: return CellValue.Of(Check(left, right) is { } e3 ? throw e3 : Compare(left, right) < 0);
            case BinaryOperator.Greater: return CellValue.Of(Check(left, right) is { } e4 ? throw e4 : Compare(left, right) > 0);
            case BinaryOperator.LessOrEqual: return CellValue.Of(Check(left, right) is { } e5 ? throw e5 : Compare(left, right) <= 0);
            case BinaryOperator.GreaterOrEqual: return CellValue.Of(Check(left, right) is { } e6 ? throw e6 : Compare(left, right) >= 0);
        }
        var x = Number(left);
        var y = Number(right);
        double result;
        switch (b.Operator)
        {
            case BinaryOperator.Add: result = x + y; break;
            case BinaryOperator.Subtract: result = x - y; break;
            case BinaryOperator.Multiply: result = x * y; break;
            case BinaryOperator.Divide:
                if (y == 0) throw new FormulaError(ErrorCodes.DivZero, "Division by zero");
                result = x / y;
                break;
            default:
                if (x == 0 && y == 0) throw new FormulaError(ErrorCodes.Num, "0 to the power 0 is undefined");
                if (x == 0 && y < 0) throw new FormulaError(ErrorCodes.DivZero, "0 to a negative power");
                result = Math.Pow(x, y);
                if (double.IsNaN(result)) throw new FormulaError(ErrorCodes.Num, "That power has no real result");
                break;
        }
        if (!double.IsFinite(result)) throw new FormulaError(ErrorCodes.Num, "The result is too large");
        return CellValue.Of(result);
    }

    private static FormulaError? Check(CellValue a, CellValue b) =>
        a.Kind == CellValueKind.Error ? new FormulaError(a.Text, $"An argument is the error {a.Text}")
        : b.Kind == CellValueKind.Error ? new FormulaError(b.Text, $"An argument is the error {b.Text}") : null;

    private CellValue Call(CallNode call)
    {
        if (!FunctionTable.TryGet(call.Name, out var function)) throw new FormulaError(ErrorCodes.Name, $"{call.Name} is not a function this spreadsheet knows");
        if (call.Arguments.Count < function.MinArguments || call.Arguments.Count > function.MaxArguments)
            throw new FormulaError(ErrorCodes.Value, $"{call.Name} takes {(function.MinArguments == function.MaxArguments ? function.MinArguments.ToString() : $"{function.MinArguments} to {(function.MaxArguments == int.MaxValue ? "any number of" : function.MaxArguments.ToString())}")} arguments, not {call.Arguments.Count}");
        return function.Run(new FunctionCall(this, call.Arguments));
    }

    // ---- cells of a range ----

    public CellValue ValueAt(RangeArea area, int row, int column) => _source.ValueAt(area.Sheet, new CellAddress(row, column));

    /// <summary>The values of the cells of the area that hold something, in row order. (Blank cells aren't visited.)</summary>
    public IEnumerable<(CellAddress Address, CellValue Value)> FilledCells(RangeArea area)
    {
        if (area.CellCount <= _source.StoredCells(area.Sheet).Count())
        {
            for (var r = area.FirstRow; r <= area.LastRow; r++)
                for (var c = area.FirstColumn; c <= area.LastColumn; c++)
                {
                    Tick();
                    var address = new CellAddress(r, c);
                    var v = _source.ValueAt(area.Sheet, address);
                    if (!v.IsEmpty) yield return (address, v);
                }
            yield break;
        }
        foreach (var (address, _) in _source.StoredCells(area.Sheet).Where(c => c.Key.Row >= area.FirstRow && c.Key.Row <= area.LastRow && c.Key.Column >= area.FirstColumn && c.Key.Column <= area.LastColumn).OrderBy(c => c.Key))
        {
            Tick();
            var v = _source.ValueAt(area.Sheet, address);
            if (!v.IsEmpty) yield return (address, v);
        }
    }
}

/// <summary>The arguments of one function call. They are worked out only when asked for, so IF and IFERROR leave the unused branch alone.</summary>
public sealed class FunctionCall(Evaluator evaluator, IReadOnlyList<FormulaNode> arguments)
{
    public Evaluator Evaluator { get; } = evaluator;
    public int Count => arguments.Count;
    public bool IsOmitted(int index) => index >= arguments.Count || arguments[index] is ErrorNode { Code: "" };
    public CellValue Scalar(int index) => Evaluator.Scalar(arguments[index]);
    public Operand Operand(int index) => Evaluator.Operand(arguments[index]);
    public double Number(int index) => Evaluator.Number(Scalar(index));
    public double NumberOr(int index, double fallback) => IsOmitted(index) ? fallback : Number(index);
    public string Text(int index) => Evaluator.TextOf(Scalar(index));
    public RangeArea Area(int index) => Operand(index).Area ?? throw new FormulaError(ErrorCodes.Value, "A range or cell reference is needed here");
    public bool Truth(int index) => Evaluator.Truth(Scalar(index));

    /// <summary>
    /// The numbers among the arguments, as SUM and AVERAGE see them: in a range only numbers count (text, true/false and blanks are skipped),
    /// a typed value must be a number (or text or a boolean that reads as one). An error anywhere is passed on.
    /// </summary>
    public IEnumerable<double> Numbers(int from = 0)
    {
        for (var i = from; i < Count; i++)
        {
            if (IsOmitted(i)) { yield return 0; continue; }
            var operand = Operand(i);
            if (operand.Area is { } area)
            {
                foreach (var (_, v) in Evaluator.FilledCells(area))
                {
                    if (v.Kind == CellValueKind.Error) throw new FormulaError(v.Text, $"A cell in the range has the error {v.Text}");
                    if (v.Kind == CellValueKind.Number) yield return v.Number;
                }
            }
            else yield return Evaluator.Number(operand.Value);
        }
    }

    /// <summary>Every value of the arguments, ranges flattened (filled cells only).</summary>
    public IEnumerable<CellValue> Values(int from = 0)
    {
        for (var i = from; i < Count; i++)
        {
            if (IsOmitted(i)) continue;
            var operand = Operand(i);
            if (operand.Area is { } area) foreach (var (_, v) in Evaluator.FilledCells(area)) yield return v;
            else yield return operand.Value;
        }
    }
}
