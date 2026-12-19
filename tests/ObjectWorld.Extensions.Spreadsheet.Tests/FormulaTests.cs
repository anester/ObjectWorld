using ObjectWorld.Extensions.Spreadsheet;
using ObjectWorld.Extensions.Spreadsheet.Formulas;

namespace ObjectWorld.Extensions.Spreadsheet.Tests;

public class FormulaParserTests
{
    [Theory]
    [InlineData("1+2*3", "1+2*3")]
    [InlineData("(1+2)*3", "(1+2)*3")]
    [InlineData("-2^2", "-2^2")]
    [InlineData("2^3^2", "2^3^2")]
    [InlineData("2^(3^2)", "2^(3^2)")]
    [InlineData("a1 + $b$2", "A1+$B$2")]
    [InlineData("sum( a1:b3 , 4 )", "SUM(A1:B3,4)")]
    [InlineData("SUM(A:A)", "SUM(A:A)")]
    [InlineData("SUM($B:$C)", "SUM($B:$C)")]
    [InlineData("SUM(3:3)", "SUM(3:3)")]
    [InlineData("Sheet2!B7", "Sheet2!B7")]
    [InlineData("'My Sheet'!B7:C9", "'My Sheet'!B7:C9")]
    [InlineData("'It''s'!A1", "'It''s'!A1")]
    [InlineData("\"a \"\"quoted\"\" word\"&B1", "\"a \"\"quoted\"\" word\"&B1")]
    [InlineData("12%+1", "12%+1")]
    [InlineData("1e3", "1000")]
    [InlineData("A1<>B1", "A1<>B1")]
    [InlineData("IF(A1,,2)", "IF(A1,,2)")]
    [InlineData("tax*2", "tax*2")]
    [InlineData("TRUE", "TRUE")]
    [InlineData("#REF!+1", "#REF!+1")]
    [InlineData("LOG10(A1)", "LOG10(A1)")]
    public void Formulas_are_read_and_written_back_in_a_standard_form(string text, string expected) =>
        Assert.Equal(expected, FormulaWriter.Write(FormulaParser.Parse(text)));

    [Theory]
    [InlineData("", 1)]
    [InlineData("1+", 3)]
    [InlineData("(1+2", 5)]
    [InlineData("1 2", 3)]
    [InlineData("SUM(1,", 7)]
    [InlineData("\"abc", 1)]
    [InlineData("1+*2", 3)]
    [InlineData("SUM(1;2)", 6)]
    [InlineData("A1:", 3)]
    [InlineData("Sheet!", 7)]
    public void Formulas_that_cannot_be_read_say_where(string text, int position)
    {
        var e = Assert.Throws<FormulaSyntaxException>(() => FormulaParser.Parse(text));
        Assert.Equal(position, e.Position);
    }

    [Fact]
    public void Nesting_is_limited_and_length_is_limited()
    {
        var deep = new string('(', 200) + "1" + new string(')', 200);
        Assert.Contains("nested too deeply", Assert.Throws<FormulaSyntaxException>(() => FormulaParser.Parse(deep)).Message);
        var minus = new string('-', 5000) + "1";
        Assert.Throws<FormulaSyntaxException>(() => FormulaParser.Parse(minus));
        Assert.Throws<FormulaSyntaxException>(() => FormulaParser.Parse("1" + new string('+', SpreadsheetLimits.MaxFormulaChars)));
    }
}

public class FormulaEvaluationTests
{
    private static readonly DateTime Now = new(2026, 3, 4, 18, 0, 0);

    private static (Workbook Book, WorkbookEngine Engine) NewBook(params (string Address, object Value)[] cells)
    {
        var book = Workbook.CreateEmpty();
        var engine = WorkbookEngine.For(book);
        engine.Clock = () => Now;
        foreach (var (address, value) in cells)
        {
            Assert.True(CellAddress.TryParse(address, out var a));
            book.Sheets[0].Set(a, value switch
            {
                string s when s.StartsWith('=') => new Cell { Formula = FormulaWriter.Write(FormulaParser.Parse(s[1..])) },
                string s => new Cell { Value = CellValue.Of(s) },
                int i => new Cell { Value = CellValue.Of(i) },
                double d => new Cell { Value = CellValue.Of(d) },
                bool b => new Cell { Value = CellValue.Of(b) },
                _ => throw new ArgumentException("kind"),
            });
        }
        engine.RecalculateAll();
        return (book, engine);
    }

    private static string Show(Workbook book, string address)
    {
        Assert.True(CellAddress.TryParse(address, out var a));
        var v = book.Sheets[0].Get(a)!.Value;
        return v.Kind switch
        {
            CellValueKind.Number => v.Number.ToString("0.############", System.Globalization.CultureInfo.InvariantCulture),
            CellValueKind.Boolean => v.Flag ? "TRUE" : "FALSE",
            _ => v.Text,
        };
    }

    private static string Eval(string formula, params (string Address, object Value)[] cells)
    {
        var (book, _) = NewBook([.. cells, ("Z99", "=" + formula)]);
        return Show(book, "Z99");
    }

    // The expected results below are written by hand from Excel's documented behaviour.
    [Theory]
    [InlineData("1+2*3", "7")]
    [InlineData("(1+2)*3", "9")]
    [InlineData("-2^2", "4")]
    [InlineData("2^3^2", "64")]
    [InlineData("10/4", "2.5")]
    [InlineData("50%", "0.5")]
    [InlineData("200*10%", "20")]
    [InlineData("\"3\"+1", "4")]
    [InlineData("\"abc\"+1", "#VALUE!")]
    [InlineData("1/0", "#DIV/0!")]
    [InlineData("0^0", "#NUM!")]
    [InlineData("\"a\"&\"b\"&1", "ab1")]
    [InlineData("1=1", "TRUE")]
    [InlineData("\"A\"=\"a\"", "TRUE")]
    [InlineData("2<10", "TRUE")]
    [InlineData("\"2\"<\"10\"", "FALSE")]
    [InlineData("1<\"a\"", "TRUE")]
    [InlineData("\"a\"<TRUE", "TRUE")]
    [InlineData("1<>2", "TRUE")]
    [InlineData("NOSUCH(1)", "#NAME?")]
    [InlineData("nothing", "#NAME?")]
    [InlineData("TRUE+1", "2")]
    [InlineData("#N/A", "#N/A")]
    [InlineData("1+#N/A", "#N/A")]
    public void Operators_precedence_and_errors(string formula, string expected) => Assert.Equal(expected, Eval(formula));

    [Theory]
    [InlineData("SUM(A1:A4)", "10")]
    [InlineData("SUM(A1:A4,5)", "15")]
    [InlineData("SUM(A:A)", "10")]
    [InlineData("SUM(B1:B3)", "5")]
    [InlineData("SUM(\"3\",4)", "7")]
    [InlineData("AVERAGE(A1:A4)", "2.5")]
    [InlineData("AVERAGE(B1:B3)", "2.5")]
    [InlineData("AVERAGE(C1:C3)", "#DIV/0!")]
    [InlineData("MIN(A1:A4)", "1")]
    [InlineData("MAX(A1:A4)", "4")]
    [InlineData("MIN(C1:C3)", "0")]
    [InlineData("COUNT(A1:A4,B1:B3)", "6")]
    [InlineData("COUNTA(A1:A4,B1:B3)", "7")]
    [InlineData("COUNTBLANK(A1:A6)", "2")]
    [InlineData("ABS(-3.5)", "3.5")]
    [InlineData("ROUND(2.675,2)", "2.68")]
    [InlineData("ROUND(-2.5,0)", "-3")]
    [InlineData("ROUND(1234.5,-2)", "1200")]
    [InlineData("ROUNDUP(2.341,2)", "2.35")]
    [InlineData("ROUNDDOWN(-2.349,2)", "-2.34")]
    [InlineData("INT(-1.5)", "-2")]
    [InlineData("MOD(-3,2)", "1")]
    [InlineData("MOD(3,-2)", "-1")]
    [InlineData("MOD(1,0)", "#DIV/0!")]
    [InlineData("POWER(2,10)", "1024")]
    [InlineData("SQRT(16)", "4")]
    [InlineData("SQRT(-1)", "#NUM!")]
    [InlineData("PRODUCT(A1:A4)", "24")]
    [InlineData("SIGN(-9)", "-1")]
    [InlineData("CEILING(2.5,1)", "3")]
    [InlineData("FLOOR(2.5,2)", "2")]
    [InlineData("FLOOR(-2.5,2)", "-4")]
    [InlineData("PI()", "3.14159265359")]
    public void Math_functions(string formula, string expected) =>
        Assert.Equal(expected, Eval(formula, ("A1", 1), ("A2", 2), ("A3", 3), ("A4", 4), ("B1", 1), ("B2", "text"), ("B3", 4), ("B4", "x")));

    [Theory]
    [InlineData("IF(1>2,\"yes\",\"no\")", "no")]
    [InlineData("IF(TRUE,1)", "1")]
    [InlineData("IF(FALSE,1)", "FALSE")]
    [InlineData("IF(1,5,1/0)", "5")]
    [InlineData("IF(0,1/0,6)", "6")]
    [InlineData("IFERROR(1/0,\"oops\")", "oops")]
    [InlineData("IFERROR(7,\"oops\")", "7")]
    [InlineData("IFERROR(NOSUCH(),3)", "3")]
    [InlineData("AND(TRUE,1,2>1)", "TRUE")]
    [InlineData("AND(TRUE,0)", "FALSE")]
    [InlineData("OR(FALSE,0,A1)", "TRUE")]
    [InlineData("AND(C1:C2)", "#VALUE!")]
    [InlineData("NOT(0)", "TRUE")]
    [InlineData("TRUE()", "TRUE")]
    [InlineData("FALSE()", "FALSE")]
    [InlineData("ISBLANK(C1)", "TRUE")]
    [InlineData("ISBLANK(A1)", "FALSE")]
    [InlineData("ISNUMBER(A1)", "TRUE")]
    [InlineData("ISNUMBER(B2)", "FALSE")]
    [InlineData("ISTEXT(B2)", "TRUE")]
    [InlineData("ISERROR(1/0)", "TRUE")]
    [InlineData("ISERROR(5)", "FALSE")]
    public void Logic_functions(string formula, string expected) =>
        Assert.Equal(expected, Eval(formula, ("A1", 1), ("B2", "text")));

    [Theory]
    [InlineData("SUMIF(A1:A5,\">2\")", "12")]
    [InlineData("SUMIF(A1:A5,\"<>3\")", "12")]
    [InlineData("SUMIF(A1:A5,3)", "3")]
    [InlineData("SUMIF(B1:B5,\"a*\",A1:A5)", "6")]
    [InlineData("SUMIF(B1:B5,\"?b\",A1:A5)", "5")]
    [InlineData("COUNTIF(B1:B5,\"apple\")", "1")]
    [InlineData("COUNTIF(B1:B5,\"<>apple\")", "4")]
    [InlineData("COUNTIF(B1:B8,\"<>apple\")", "7")]
    [InlineData("COUNTIF(B1:B8,\"\")", "4")]
    [InlineData("COUNTIF(A1:A5,\">=2\")", "4")]
    [InlineData("COUNTIF(B1:B5,\"*e\")", "2")]
    [InlineData("AVERAGEIF(A1:A5,\">1\")", "3.5")]
    [InlineData("AVERAGEIF(B1:B5,\"zzz\",A1:A5)", "#DIV/0!")]
    public void Conditional_functions(string formula, string expected) =>
        Assert.Equal(expected, Eval(formula, ("A1", 1), ("A2", 2), ("A3", 3), ("A4", 4), ("A5", 5), ("B1", "apple"), ("B2", "ab"), ("B3", "ab"), ("B4", "fine"), ("B5", "")));

    [Theory]
    [InlineData("CONCAT(\"a\",1,TRUE)", "a1TRUE")]
    [InlineData("CONCAT(A1:A2)", "xy")]
    [InlineData("LEN(\"hello\")", "5")]
    [InlineData("LEFT(\"hello\",2)", "he")]
    [InlineData("LEFT(\"hello\")", "h")]
    [InlineData("RIGHT(\"hello\",3)", "llo")]
    [InlineData("RIGHT(\"hi\",9)", "hi")]
    [InlineData("MID(\"hello\",2,3)", "ell")]
    [InlineData("MID(\"hello\",9,3)", "")]
    [InlineData("UPPER(\"aBc\")", "ABC")]
    [InlineData("LOWER(\"aBc\")", "abc")]
    [InlineData("TRIM(\"  a   b  \")", "a b")]
    [InlineData("TEXT(1234.5,\"#,##0.00\")", "1,234.50")]
    [InlineData("TEXT(0.256,\"0%\")", "26%")]
    [InlineData("TEXT(46085,\"yyyy-mm-dd\")", "2026-03-04")]
    [InlineData("VALUE(\"12\")", "12")]
    [InlineData("VALUE(\"abc\")", "#VALUE!")]
    [InlineData("SUBSTITUTE(\"a-b-c\",\"-\",\"+\")", "a+b+c")]
    [InlineData("SUBSTITUTE(\"a-b-c\",\"-\",\"+\",2)", "a-b+c")]
    [InlineData("FIND(\"b\",\"abcb\")", "2")]
    [InlineData("FIND(\"b\",\"abcb\",3)", "4")]
    [InlineData("FIND(\"B\",\"abc\")", "#VALUE!")]
    [InlineData("REPT(\"ab\",3)", "ababab")]
    [InlineData("REPT(\"a\",100000)", "#VALUE!")]
    [InlineData("LEN(12345)", "5")]
    public void Text_functions(string formula, string expected) =>
        Assert.Equal(expected, Eval(formula, ("A1", "x"), ("A2", "y")));

    [Theory]
    [InlineData("TODAY()", "46085")]
    [InlineData("NOW()", "46085.75")]
    [InlineData("DATE(2026,3,4)", "46085")]
    [InlineData("DATE(2026,14,1)", "46419")]
    [InlineData("DATE(2026,3,0)", "46081")]
    [InlineData("YEAR(46085)", "2026")]
    [InlineData("MONTH(46085)", "3")]
    [InlineData("DAY(46085)", "4")]
    [InlineData("WEEKDAY(46085)", "4")]
    [InlineData("WEEKDAY(46085,2)", "3")]
    [InlineData("WEEKDAY(46085,3)", "2")]
    [InlineData("DAYS(46100,46085)", "15")]
    [InlineData("A1+7", "46092")]
    public void Date_functions(string formula, string expected) => Assert.Equal(expected, Eval(formula, ("A1", 46085)));

    [Theory]
    [InlineData("VLOOKUP(\"b\",A1:B3,2,FALSE)", "20")]
    [InlineData("VLOOKUP(\"z\",A1:B3,2,FALSE)", "#N/A")]
    [InlineData("VLOOKUP(\"bb\",A1:B3,2)", "20")]
    [InlineData("VLOOKUP(\"b\",A1:B3,3,FALSE)", "#REF!")]
    [InlineData("INDEX(B1:B3,2)", "20")]
    [InlineData("INDEX(A1:B3,3,2)", "30")]
    [InlineData("INDEX(A1:B3,4,1)", "#REF!")]
    [InlineData("MATCH(\"c\",A1:A3,0)", "3")]
    [InlineData("MATCH(25,B1:B3)", "2")]
    [InlineData("MATCH(25,B1:B3,0)", "#N/A")]
    [InlineData("MATCH(25,C1:C3,-1)", "1")]
    [InlineData("ROW()", "99")]
    [InlineData("COLUMN()", "26")]
    [InlineData("ROW(B7)", "7")]
    [InlineData("COLUMN(C1:D2)", "3")]
    public void Lookup_functions(string formula, string expected) =>
        Assert.Equal(expected, Eval(formula, ("A1", "a"), ("A2", "b"), ("A3", "c"), ("B1", 10), ("B2", 20), ("B3", 30), ("C1", 30), ("C2", 20), ("C3", 10)));

    [Fact]
    public void Other_sheets_and_names_are_read()
    {
        var (book, engine) = NewBook(("A1", 5));
        var other = book.AddSheet("My Data");
        other.Set(new CellAddress(2, 2), new Cell { Value = CellValue.Of(7) });
        book.Names["Tax"] = "'My Data'!$B$2";
        book.Names["Block"] = "Sheet1!A1:A1";
        book.Sheets[0].Set(new CellAddress(1, 3), new Cell { Formula = "'My Data'!B2*2+Tax+Block" });
        book.Sheets[0].Set(new CellAddress(2, 3), new Cell { Formula = "Missing!A1" });
        engine.RecalculateAll();
        Assert.Equal(26, book.Sheets[0].Get(new CellAddress(1, 3))!.Value.Number);
        Assert.Equal("#REF!", book.Sheets[0].Get(new CellAddress(2, 3))!.Value.Text);
        Assert.Contains("no sheet named Missing", engine.MessageFor(book.Sheets[0], new CellAddress(2, 3)));
    }

    [Fact]
    public void RAND_and_friends_stay_in_range()
    {
        for (var i = 0; i < 20; i++)
        {
            Assert.InRange(double.Parse(Eval("RAND()"), System.Globalization.CultureInfo.InvariantCulture), 0, 1);
            Assert.InRange(double.Parse(Eval("RANDBETWEEN(3,5)")), 3, 5);
        }
        Assert.Equal("#NUM!", Eval("RANDBETWEEN(5,3)"));
    }

    [Fact]
    public void Every_function_of_the_spec_is_registered()
    {
        string[] names =
        [
            "SUM", "AVERAGE", "MIN", "MAX", "COUNT", "COUNTA", "COUNTBLANK", "ABS", "ROUND", "ROUNDUP", "ROUNDDOWN", "INT", "MOD", "POWER", "SQRT", "PRODUCT", "SIGN", "CEILING", "FLOOR", "RAND", "RANDBETWEEN", "PI",
            "IF", "IFERROR", "AND", "OR", "NOT", "TRUE", "FALSE", "ISBLANK", "ISNUMBER", "ISTEXT", "ISERROR", "SUMIF", "COUNTIF", "AVERAGEIF",
            "CONCAT", "LEN", "LEFT", "RIGHT", "MID", "UPPER", "LOWER", "TRIM", "TEXT", "VALUE", "SUBSTITUTE", "FIND", "REPT",
            "TODAY", "NOW", "DATE", "YEAR", "MONTH", "DAY", "WEEKDAY", "DAYS", "VLOOKUP", "INDEX", "MATCH", "ROW", "COLUMN",
        ];
        Assert.All(names, n => Assert.True(FunctionTable.TryGet(n, out _), n));
        Assert.Equal(names.Length, FunctionTable.All.Count);
        Assert.Equal(["SUM", "SUMIF", "SUBSTITUTE"], FunctionTable.Suggest("SU").Select(f => f.Name).OrderByDescending(n => n == "SUM" ? 2 : n == "SUMIF" ? 1 : 0));
        Assert.Equal("RAND", FunctionTable.Suggest("rand").First().Name);
    }

    [Fact]
    public void Wrong_argument_counts_are_value_errors_with_a_message()
    {
        var (book, engine) = NewBook(("A1", "=SUM()"), ("A2", "=ABS(1,2)"));
        Assert.Equal("#VALUE!", Show(book, "A2"));
        Assert.Contains("takes 1 arguments", engine.MessageFor(book.Sheets[0], new CellAddress(2, 1)));
    }
}
