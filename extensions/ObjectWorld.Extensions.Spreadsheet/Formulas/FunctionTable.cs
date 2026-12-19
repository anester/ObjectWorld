using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ObjectWorld.Extensions.Spreadsheet.Formulas;

/// <summary>One registered function: a name, how many arguments, what it is for, and the code (Spec 37 part 1 §4).</summary>
public sealed record FunctionDefinition(string Name, int MinArguments, int MaxArguments, string Signature, string Description, Func<FunctionCall, CellValue> Run, bool Volatile = false);

/// <summary>The functions. Adding one is one <c>Add</c> line; nothing else needs to know.</summary>
public static partial class FunctionTable
{
    private static readonly Dictionary<string, FunctionDefinition> Table = new(StringComparer.OrdinalIgnoreCase);
    private static readonly DateTime Epoch = new(1899, 12, 30);

    public static IReadOnlyCollection<FunctionDefinition> All => Table.Values;
    public static bool TryGet(string name, out FunctionDefinition function) => Table.TryGetValue(name, out function!);
    public static bool IsVolatile(string name) => Table.TryGetValue(name, out var f) && f.Volatile;

    /// <summary>Functions whose name starts with the text (for the edit box's list), in alphabetical order.</summary>
    public static IEnumerable<FunctionDefinition> Suggest(string prefix) =>
        Table.Values.Where(f => f.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(f => f.Name, StringComparer.Ordinal);

    private static void Add(string name, int min, int max, string signature, string description, Func<FunctionCall, CellValue> run, bool isVolatile = false) =>
        Table[name] = new FunctionDefinition(name, min, max, signature, description, run, isVolatile);

    private static CellValue N(double value)
    {
        if (!double.IsFinite(value)) throw new FormulaError(ErrorCodes.Num, "The result is too large or not a number");
        return CellValue.Of(value);
    }

    private static CellValue Bool(bool value) => CellValue.Of(value);
    private static CellValue S(string value)
    {
        if (value.Length > SpreadsheetLimits.MaxCellChars) throw new FormulaError(ErrorCodes.Value, $"The result is longer than {SpreadsheetLimits.MaxCellChars:N0} characters");
        return CellValue.Of(value);
    }

    private static double RoundTo(double value, int digits, MidpointRounding mode)
    {
        if (digits >= 0)
        {
            if (digits > 15) return value;
            if (Math.Abs(value) < 7.9e27) return (double)Math.Round((decimal)value, digits, mode);
            return value;
        }
        var scale = Math.Pow(10, -digits);
        return Math.Round(value / scale, mode) * scale;
    }

    private static double RoundUpDown(double value, int digits, bool away)
    {
        var scale = Math.Pow(10, digits);
        var scaled = (double)(decimal)(value * scale);
        return (away ? Math.Sign(value) * Math.Ceiling(Math.Abs(scaled)) : Math.Sign(value) * Math.Floor(Math.Abs(scaled))) / scale;
    }

    static FunctionTable()
    {
        // ---- Math ----
        Add("SUM", 1, int.MaxValue, "SUM(number1, [number2], …)", "Adds numbers; in a range only numbers count.", c => N(c.Numbers().Sum()));
        Add("AVERAGE", 1, int.MaxValue, "AVERAGE(number1, [number2], …)", "The average of the numbers (text and blank cells in a range are left out).", c =>
        {
            var values = c.Numbers().ToList();
            if (values.Count == 0) throw new FormulaError(ErrorCodes.DivZero, "There are no numbers to average");
            return N(values.Sum() / values.Count);
        });
        Add("MIN", 1, int.MaxValue, "MIN(number1, [number2], …)", "The smallest number (0 when there are none).", c => { var v = c.Numbers().ToList(); return N(v.Count == 0 ? 0 : v.Min()); });
        Add("MAX", 1, int.MaxValue, "MAX(number1, [number2], …)", "The largest number (0 when there are none).", c => { var v = c.Numbers().ToList(); return N(v.Count == 0 ? 0 : v.Max()); });
        Add("COUNT", 1, int.MaxValue, "COUNT(value1, [value2], …)", "How many numbers there are.", c => CountNumbers(c));
        Add("COUNTA", 1, int.MaxValue, "COUNTA(value1, [value2], …)", "How many values are not empty.", c => N(c.Values().Count()));
        Add("COUNTBLANK", 1, 1, "COUNTBLANK(range)", "How many cells in the range are empty.", c =>
        {
            var area = c.Area(0);
            var filled = c.Evaluator.FilledCells(area).Count(f => !(f.Value.Kind == CellValueKind.Text && f.Value.Text.Length == 0));
            return N(area.CellCount - filled);
        });
        Add("ABS", 1, 1, "ABS(number)", "The number without its sign.", c => N(Math.Abs(c.Number(0))));
        Add("ROUND", 2, 2, "ROUND(number, digits)", "Rounds half away from zero.", c => N(RoundTo(c.Number(0), (int)c.Number(1), MidpointRounding.AwayFromZero)));
        Add("ROUNDUP", 2, 2, "ROUNDUP(number, digits)", "Rounds away from zero.", c => N(RoundUpDown(c.Number(0), (int)c.Number(1), true)));
        Add("ROUNDDOWN", 2, 2, "ROUNDDOWN(number, digits)", "Rounds towards zero.", c => N(RoundUpDown(c.Number(0), (int)c.Number(1), false)));
        Add("INT", 1, 1, "INT(number)", "Rounds down to the nearest whole number.", c => N(Math.Floor(c.Number(0))));
        Add("MOD", 2, 2, "MOD(number, divisor)", "The remainder, with the sign of the divisor.", c =>
        {
            var (x, y) = (c.Number(0), c.Number(1));
            if (y == 0) throw new FormulaError(ErrorCodes.DivZero, "MOD by zero");
            return N(x - y * Math.Floor(x / y));
        });
        Add("POWER", 2, 2, "POWER(number, power)", "A number to a power.", c =>
        {
            var (x, y) = (c.Number(0), c.Number(1));
            if (x == 0 && y == 0) throw new FormulaError(ErrorCodes.Num, "0 to the power 0 is undefined");
            if (x == 0 && y < 0) throw new FormulaError(ErrorCodes.DivZero, "0 to a negative power");
            var r = Math.Pow(x, y);
            if (double.IsNaN(r)) throw new FormulaError(ErrorCodes.Num, "That power has no real result");
            return N(r);
        });
        Add("SQRT", 1, 1, "SQRT(number)", "The square root.", c => c.Number(0) < 0 ? throw new FormulaError(ErrorCodes.Num, "The square root of a negative number") : N(Math.Sqrt(c.Number(0))));
        Add("PRODUCT", 1, int.MaxValue, "PRODUCT(number1, [number2], …)", "Multiplies numbers.", c => N(c.Numbers().Aggregate(1.0, (a, b) => a * b)));
        Add("SIGN", 1, 1, "SIGN(number)", "1, 0 or -1.", c => N(Math.Sign(c.Number(0))));
        Add("CEILING", 1, 2, "CEILING(number, [significance])", "Rounds up to a multiple of the significance.", c =>
        {
            var x = c.Number(0);
            var sig = c.NumberOr(1, x < 0 ? -1 : 1);
            if (sig == 0) return N(0);
            if (x > 0 && sig < 0) throw new FormulaError(ErrorCodes.Num, "A positive number needs a positive significance");
            return N(Math.Ceiling(x / sig) * sig);
        });
        Add("FLOOR", 1, 2, "FLOOR(number, [significance])", "Rounds down to a multiple of the significance.", c =>
        {
            var x = c.Number(0);
            var sig = c.NumberOr(1, x < 0 ? -1 : 1);
            if (sig == 0) throw new FormulaError(ErrorCodes.DivZero, "The significance is zero");
            if (x > 0 && sig < 0) throw new FormulaError(ErrorCodes.Num, "A positive number needs a positive significance");
            return N(Math.Floor(x / sig) * sig);
        });
        Add("RAND", 0, 0, "RAND()", "A random number from 0 up to 1, new whenever something changes.", c => N(c.Evaluator.Random.NextDouble()), isVolatile: true);
        Add("RANDBETWEEN", 2, 2, "RANDBETWEEN(bottom, top)", "A random whole number between two numbers.", c =>
        {
            var (lo, hi) = (Math.Ceiling(c.Number(0)), Math.Floor(c.Number(1)));
            if (lo > hi) throw new FormulaError(ErrorCodes.Num, "The bottom is above the top");
            return N(lo + Math.Floor(c.Evaluator.Random.NextDouble() * (hi - lo + 1)));
        }, isVolatile: true);
        Add("PI", 0, 0, "PI()", "3.14159…", _ => N(Math.PI));

        // ---- Logic ----
        Add("IF", 2, 3, "IF(test, then, [else])", "One value if the test is true and another if it is not. Only the chosen one is worked out.", c =>
            c.Truth(0) ? c.Scalar(1) : c.IsOmitted(2) ? CellValue.Of(false) : c.Scalar(2));
        Add("IFERROR", 2, 2, "IFERROR(value, if_error)", "The value, or the second argument when the value is an error.", c =>
        {
            try
            {
                var v = c.Scalar(0);
                return v.Kind == CellValueKind.Error ? c.Scalar(1) : v;
            }
            catch (FormulaError e) when (e.Code != ErrorCodes.Circular)
            {
                return c.Scalar(1);
            }
        });
        Add("AND", 1, int.MaxValue, "AND(test1, [test2], …)", "True when every test is true.", c => Bool(Logical(c).All(x => x)));
        Add("OR", 1, int.MaxValue, "OR(test1, [test2], …)", "True when any test is true.", c => Bool(Logical(c).Any(x => x)));
        Add("NOT", 1, 1, "NOT(test)", "True becomes false and false true.", c => Bool(!c.Truth(0)));
        Add("TRUE", 0, 0, "TRUE()", "The value true.", _ => Bool(true));
        Add("FALSE", 0, 0, "FALSE()", "The value false.", _ => Bool(false));
        Add("ISBLANK", 1, 1, "ISBLANK(value)", "True for an empty cell.", c => Bool(c.Scalar(0).Kind == CellValueKind.Empty));
        Add("ISNUMBER", 1, 1, "ISNUMBER(value)", "True for a number.", c => Bool(c.Scalar(0).Kind == CellValueKind.Number));
        Add("ISTEXT", 1, 1, "ISTEXT(value)", "True for text.", c => Bool(c.Scalar(0).Kind == CellValueKind.Text));
        Add("ISERROR", 1, 1, "ISERROR(value)", "True for any error.", c =>
        {
            try { return Bool(c.Scalar(0).Kind == CellValueKind.Error); }
            catch (FormulaError) { return Bool(true); }
        });

        // ---- Conditional ----
        Add("SUMIF", 2, 3, "SUMIF(range, condition, [sum_range])", "Adds the cells that meet a condition such as \">5\", \"<>x\" or \"a*\".", c =>
        {
            var sum = 0.0;
            foreach (var (r, s) in Matching(c, 0, 1, c.IsOmitted(2) ? null : c.Area(2)))
                if (s.Kind == CellValueKind.Number) sum += s.Number;
            return N(sum);
        });
        Add("COUNTIF", 2, 2, "COUNTIF(range, condition)", "Counts the cells that meet a condition.", c =>
        {
            var area = c.Area(0);
            var hits = Matching(c, 0, 1, null).Count();
            var blanks = area.CellCount - c.Evaluator.FilledCells(area).LongCount();
            // empty cells count too when the condition is true for nothing (<>x, or "")
            if (blanks > 0 && ParseCriteria(c.Scalar(1))(CellValue.Empty)) hits += (int)blanks;
            return N(hits);
        });
        Add("AVERAGEIF", 2, 3, "AVERAGEIF(range, condition, [average_range])", "The average of the cells that meet a condition.", c =>
        {
            var numbers = Matching(c, 0, 1, c.IsOmitted(2) ? null : c.Area(2)).Where(m => m.Value.Kind == CellValueKind.Number).Select(m => m.Value.Number).ToList();
            if (numbers.Count == 0) throw new FormulaError(ErrorCodes.DivZero, "No cell met the condition");
            return N(numbers.Average());
        });

        // ---- Text ----
        Add("CONCAT", 1, int.MaxValue, "CONCAT(text1, [text2], …)", "Joins text.", c => S(string.Concat(c.Values().Select(v => c.Evaluator.TextOf(v)))));
        Add("LEN", 1, 1, "LEN(text)", "The number of characters.", c => N(c.Text(0).Length));
        Add("LEFT", 1, 2, "LEFT(text, [count])", "The first characters.", c => S(Left(c.Text(0), (int)c.NumberOr(1, 1))));
        Add("RIGHT", 1, 2, "RIGHT(text, [count])", "The last characters.", c =>
        {
            var (t, n) = (c.Text(0), (int)c.NumberOr(1, 1));
            if (n < 0) throw new FormulaError(ErrorCodes.Value, "The count is negative");
            return S(n >= t.Length ? t : t[^n..]);
        });
        Add("MID", 3, 3, "MID(text, start, count)", "Characters from the middle.", c =>
        {
            var (t, start, n) = (c.Text(0), (int)c.Number(1), (int)c.Number(2));
            if (start < 1 || n < 0) throw new FormulaError(ErrorCodes.Value, "The start is below 1 or the count is negative");
            return S(start > t.Length ? "" : t.Substring(start - 1, Math.Min(n, t.Length - start + 1)));
        });
        Add("UPPER", 1, 1, "UPPER(text)", "Capital letters.", c => S(c.Text(0).ToUpperInvariant()));
        Add("LOWER", 1, 1, "LOWER(text)", "Small letters.", c => S(c.Text(0).ToLowerInvariant()));
        Add("TRIM", 1, 1, "TRIM(text)", "Removes spaces at the ends and doubled spaces inside.", c => S(SpaceRuns().Replace(c.Text(0).Trim(' '), " ")));
        Add("TEXT", 2, 2, "TEXT(value, format)", "A number shown with a number format such as \"0.00\" or \"yyyy-mm-dd\".", c =>
        {
            var v = c.Scalar(0);
            if (v.Kind == CellValueKind.Error) throw new FormulaError(v.Text, $"An argument is the error {v.Text}");
            if (v.Kind == CellValueKind.Text) return v;
            return S(NumberFormat.Format(v.Kind == CellValueKind.Empty ? CellValue.Of(0) : v, c.Text(1)).Text);
        });
        Add("VALUE", 1, 1, "VALUE(text)", "Reads text as a number.", c =>
        {
            var v = c.Scalar(0);
            if (v.Kind == CellValueKind.Number) return v;
            return N(c.Evaluator.Number(v));
        });
        Add("SUBSTITUTE", 3, 4, "SUBSTITUTE(text, old, new, [instance])", "Replaces text (all of it, or just the instance you name).", c =>
        {
            var (t, old, replacement) = (c.Text(0), c.Text(1), c.Text(2));
            if (old.Length == 0) return S(t);
            if (c.IsOmitted(3)) return S(t.Replace(old, replacement, StringComparison.Ordinal));
            var instance = (int)c.Number(3);
            if (instance < 1) throw new FormulaError(ErrorCodes.Value, "The instance is below 1");
            var at = -1;
            for (var i = 0; i < instance; i++)
            {
                at = t.IndexOf(old, at + 1, StringComparison.Ordinal);
                if (at < 0) return S(t);
            }
            return S(t[..at] + replacement + t[(at + old.Length)..]);
        });
        Add("FIND", 2, 3, "FIND(text, within, [start])", "Where text starts inside other text (case sensitive).", c =>
        {
            var (find, within, start) = (c.Text(0), c.Text(1), (int)c.NumberOr(2, 1));
            if (start < 1 || start > within.Length + 1) throw new FormulaError(ErrorCodes.Value, "The start is outside the text");
            var at = within.IndexOf(find, start - 1, StringComparison.Ordinal);
            return at < 0 ? throw new FormulaError(ErrorCodes.Value, $"\"{find}\" was not found") : N(at + 1);
        });
        Add("REPT", 2, 2, "REPT(text, times)", "Repeats text.", c =>
        {
            var (t, n) = (c.Text(0), (int)c.Number(1));
            if (n < 0) throw new FormulaError(ErrorCodes.Value, "The count is negative");
            if ((long)t.Length * n > SpreadsheetLimits.MaxCellChars) throw new FormulaError(ErrorCodes.Value, $"The result would be longer than {SpreadsheetLimits.MaxCellChars:N0} characters");
            return S(new StringBuilder(t.Length * n).Insert(0, t, n).ToString());
        });

        // ---- Date ----
        Add("TODAY", 0, 0, "TODAY()", "Today's date, new whenever something changes.", c => N(Math.Floor((c.Evaluator.Now().Date - Epoch).TotalDays)), isVolatile: true);
        Add("NOW", 0, 0, "NOW()", "The date and time now, new whenever something changes.", c => N((c.Evaluator.Now() - Epoch).TotalDays), isVolatile: true);
        Add("DATE", 3, 3, "DATE(year, month, day)", "A date from its parts (months and days that run over carry on).", c =>
        {
            var (y, m, d) = ((int)c.Number(0), (int)c.Number(1), (int)c.Number(2));
            if (y < 0 || y > 9999) throw new FormulaError(ErrorCodes.Num, "The year is outside 0 to 9999");
            if (y < 1900) y += 1900;
            try
            {
                var date = new DateTime(y, 1, 1).AddMonths(m - 1).AddDays(d - 1);
                return N((date - Epoch).TotalDays);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new FormulaError(ErrorCodes.Num, "That date is outside the years 1 to 9999");
            }
        });
        Add("YEAR", 1, 1, "YEAR(date)", "The year of a date.", c => N(DateOf(c, 0).Year));
        Add("MONTH", 1, 1, "MONTH(date)", "The month of a date, 1 to 12.", c => N(DateOf(c, 0).Month));
        Add("DAY", 1, 1, "DAY(date)", "The day of the month.", c => N(DateOf(c, 0).Day));
        Add("WEEKDAY", 1, 2, "WEEKDAY(date, [type])", "The day of the week: type 1 gives Sunday as 1, type 2 Monday as 1, type 3 Monday as 0.", c =>
        {
            var day = (int)DateOf(c, 0).DayOfWeek; // Sunday 0
            return (int)c.NumberOr(1, 1) switch
            {
                1 => N(day + 1),
                2 => N(day == 0 ? 7 : day),
                3 => N((day + 6) % 7),
                _ => throw new FormulaError(ErrorCodes.Num, "The type must be 1, 2 or 3"),
            };
        });
        Add("DAYS", 2, 2, "DAYS(end, start)", "The number of days between two dates.", c => N(Math.Floor(c.Number(0)) - Math.Floor(c.Number(1))));

        // ---- Lookup ----
        Add("ROW", 0, 1, "ROW([reference])", "The row number of a reference (this cell's when left out).", c => N(c.Count == 0 ? c.Evaluator.Address.Row : c.Area(0).FirstRow));
        Add("COLUMN", 0, 1, "COLUMN([reference])", "The column number of a reference (this cell's when left out).", c => N(c.Count == 0 ? c.Evaluator.Address.Column : c.Area(0).FirstColumn));
        Add("INDEX", 2, 3, "INDEX(range, row, [column])", "The cell at a row and column of a range (one index into a single row or column).", c =>
        {
            var area = c.Area(0);
            var (row, column) = ((int)c.Number(1), (int)c.NumberOr(2, 0));
            if (c.IsOmitted(2) && area.Rows == 1) (row, column) = (1, row);
            else if (c.IsOmitted(2) && area.Columns == 1) column = 1;
            if (row < 1 || column < 1 || row > area.Rows || column > area.Columns) throw new FormulaError(ErrorCodes.Ref, "The row or column is outside the range");
            return c.Evaluator.ValueAt(area, area.FirstRow + row - 1, area.FirstColumn + column - 1) is { IsEmpty: true } ? CellValue.Of(0) : c.Evaluator.ValueAt(area, area.FirstRow + row - 1, area.FirstColumn + column - 1);
        });
        Add("MATCH", 2, 3, "MATCH(value, range, [type])", "The position of a value in a row or column: 0 exact, 1 (the default) the largest not above it in a sorted list, -1 the smallest not below it in a descending one.", c =>
        {
            var lookup = c.Scalar(0);
            var area = c.Area(1);
            if (area.Rows != 1 && area.Columns != 1) throw new FormulaError(ErrorCodes.NotAvailable, "The range must be one row or one column");
            var type = (int)c.NumberOr(2, 1);
            var count = Math.Max(area.Rows, area.Columns);
            CellValue At(int i) => area.Rows == 1 ? c.Evaluator.ValueAt(area, area.FirstRow, area.FirstColumn + i) : c.Evaluator.ValueAt(area, area.FirstRow + i, area.FirstColumn);
            var found = -1;
            for (var i = 0; i < count; i++)
            {
                c.Evaluator.Tick();
                var v = At(i);
                if (v.IsEmpty) continue;
                var order = Compare(v, lookup);
                if (type == 0) { if (order == 0 && SameKind(v, lookup)) { found = i; break; } }
                else if (type > 0) { if (order <= 0 && SameKind(v, lookup)) found = i; else if (order > 0 && SameKind(v, lookup)) break; }
                else { if (order >= 0 && SameKind(v, lookup)) found = i; else if (order < 0 && SameKind(v, lookup)) break; }
            }
            return found < 0 ? throw new FormulaError(ErrorCodes.NotAvailable, "The value was not found") : N(found + 1);
        });
        Add("VLOOKUP", 3, 4, "VLOOKUP(value, table, column, [exact_match_false])", "Looks a value up in the first column of a table and gives the cell in the column you name. Say FALSE for an exact match.", c =>
        {
            var lookup = c.Scalar(0);
            var area = c.Area(1);
            var column = (int)c.Number(2);
            var exact = !c.IsOmitted(3) && !c.Truth(3);
            if (column < 1) throw new FormulaError(ErrorCodes.Value, "The column is below 1");
            if (column > area.Columns) throw new FormulaError(ErrorCodes.Ref, "The column is beyond the table");
            var found = -1;
            for (var i = 0; i < area.Rows; i++)
            {
                c.Evaluator.Tick();
                var v = c.Evaluator.ValueAt(area, area.FirstRow + i, area.FirstColumn);
                if (v.IsEmpty || !SameKind(v, lookup)) continue;
                var order = Compare(v, lookup);
                if (exact) { if (order == 0) { found = i; break; } }
                else if (order <= 0) found = i;
                else break;
            }
            if (found < 0) throw new FormulaError(ErrorCodes.NotAvailable, "The value was not found");
            var result = c.Evaluator.ValueAt(area, area.FirstRow + found, area.FirstColumn + column - 1);
            return result.IsEmpty ? CellValue.Of(0) : result;
        });
    }

    private static int Compare(CellValue a, CellValue b) => Evaluator.Compare(a, b);
    private static bool SameKind(CellValue a, CellValue b) => a.Kind == b.Kind || (a.Kind == CellValueKind.Empty) || (b.Kind == CellValueKind.Empty);

    [GeneratedRegex(" {2,}")]
    private static partial Regex SpaceRuns();

    private static string Left(string text, int count)
    {
        if (count < 0) throw new FormulaError(ErrorCodes.Value, "The count is negative");
        return count >= text.Length ? text : text[..count];
    }

    private static CellValue CountNumbers(FunctionCall c)
    {
        var count = 0;
        for (var i = 0; i < c.Count; i++)
        {
            if (c.IsOmitted(i)) continue;
            var operand = c.Operand(i);
            if (operand.Area is { } area) count += c.Evaluator.FilledCells(area).Count(f => f.Value.Kind == CellValueKind.Number);
            else if (Evaluator.TryNumber(operand.Value, out _, out _) && operand.Value.Kind != CellValueKind.Empty) count++;
        }
        return N(count);
    }

    private static IEnumerable<bool> Logical(FunctionCall c)
    {
        var any = false;
        for (var i = 0; i < c.Count; i++)
        {
            if (c.IsOmitted(i)) continue;
            var operand = c.Operand(i);
            if (operand.Area is { } area)
            {
                foreach (var (_, v) in c.Evaluator.FilledCells(area))
                {
                    if (v.Kind == CellValueKind.Error) throw new FormulaError(v.Text, $"A cell in the range has the error {v.Text}");
                    if (v.Kind is CellValueKind.Number or CellValueKind.Boolean) { any = true; yield return c.Evaluator.Truth(v); }
                }
            }
            else { any = true; yield return c.Evaluator.Truth(operand.Value); }
        }
        if (!any) throw new FormulaError(ErrorCodes.Value, "There is nothing true or false to test");
    }

    private static DateTime DateOf(FunctionCall c, int index)
    {
        var serial = Math.Floor(c.Number(index));
        if (serial < 0 || serial > 2958465) throw new FormulaError(ErrorCodes.Num, "The date is outside the supported years");
        return Epoch.AddDays(serial);
    }

    // ---- conditions for SUMIF, COUNTIF, AVERAGEIF ----

    private static IEnumerable<(CellAddress Address, CellValue Value)> Matching(FunctionCall c, int rangeIndex, int criteriaIndex, RangeArea? sumArea)
    {
        var area = c.Area(rangeIndex);
        var criteria = c.Scalar(criteriaIndex);
        if (criteria.Kind == CellValueKind.Error) throw new FormulaError(criteria.Text, $"The condition is the error {criteria.Text}");
        var test = ParseCriteria(criteria);
        foreach (var (address, value) in c.Evaluator.FilledCells(area))
        {
            if (!test(value)) continue;
            if (sumArea is null) { yield return (address, value); continue; }
            var shifted = c.Evaluator.ValueAt(sumArea, sumArea.FirstRow + address.Row - area.FirstRow, sumArea.FirstColumn + address.Column - area.FirstColumn);
            yield return (address, shifted);
        }
    }

    private static Func<CellValue, bool> ParseCriteria(CellValue criteria)
    {
        if (criteria.Kind != CellValueKind.Text) return v => Compare(v, criteria) == 0 && SameKind(v, criteria) && v.Kind == criteria.Kind;
        var text = criteria.Text;
        var op = "=";
        foreach (var candidate in new[] { "<>", "<=", ">=", "<", ">", "=" })
            if (text.StartsWith(candidate, StringComparison.Ordinal)) { op = candidate; text = text[candidate.Length..]; break; }
        var parsed = CellInput.Parse(text.Trim());
        var numeric = parsed.Formula is null && parsed.Value.Kind == CellValueKind.Number;
        var number = numeric ? parsed.Value.Number : 0;
        var wildcard = WildcardToRegex(text);
        return v =>
        {
            if (numeric)
            {
                if (v.Kind != CellValueKind.Number) return op == "<>";
                var order = v.Number.CompareTo(number);
                return op switch { "=" => order == 0, "<>" => order != 0, "<" => order < 0, ">" => order > 0, "<=" => order <= 0, _ => order >= 0 };
            }
            var shown = Evaluator.Text(v);
            if (op is "=" or "<>")
            {
                var hit = v.Kind != CellValueKind.Error && wildcard.IsMatch(shown);
                return op == "=" ? hit : !hit;
            }
            if (v.Kind != CellValueKind.Text) return false;
            var cmp = string.Compare(shown, text, StringComparison.OrdinalIgnoreCase);
            return op switch { "<" => cmp < 0, ">" => cmp > 0, "<=" => cmp <= 0, _ => cmp >= 0 };
        };
    }

    private static Regex WildcardToRegex(string pattern)
    {
        var sb = new StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            var ch = pattern[i];
            if (ch == '~' && i + 1 < pattern.Length) sb.Append(Regex.Escape(pattern[++i].ToString()));
            else if (ch == '*') sb.Append(".*");
            else if (ch == '?') sb.Append('.');
            else sb.Append(Regex.Escape(ch.ToString()));
        }
        return new Regex(sb.Append('$').ToString(), RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}
