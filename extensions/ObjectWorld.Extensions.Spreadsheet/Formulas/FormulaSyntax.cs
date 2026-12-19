using System.Globalization;
using System.Text;

namespace ObjectWorld.Extensions.Spreadsheet.Formulas;

/// <summary>A formula that can't be read: what is wrong and where (a 1-based position in the text after the =).</summary>
public sealed class FormulaSyntaxException(string message, int position) : Exception($"{message} (at character {position})")
{
    public int Position { get; } = position;
    public string Problem { get; } = message;
}

public enum BinaryOperator { Add, Subtract, Multiply, Divide, Power, Concat, Equal, NotEqual, Less, Greater, LessOrEqual, GreaterOrEqual }

/// <summary>A formula as a tree. Trees are immutable and are written back to text with <see cref="FormulaWriter"/>.</summary>
public abstract record FormulaNode;

public sealed record NumberNode(double Value) : FormulaNode;
public sealed record TextNode(string Value) : FormulaNode;
public sealed record BooleanNode(bool Value) : FormulaNode;
public sealed record ErrorNode(string Code) : FormulaNode;

/// <summary>A cell reference. <see cref="Sheet"/> is null when none was written (the formula's own sheet).</summary>
public sealed record RefNode(string? Sheet, int Column, bool ColumnAbsolute, int Row, bool RowAbsolute) : FormulaNode;

/// <summary>A range <c>B7:D20</c>, whole columns <c>A:A</c> (rows 1 to the last) or whole rows <c>3:3</c>.</summary>
public sealed record RangeNode(string? Sheet, RefNode From, RefNode To, bool WholeColumns = false, bool WholeRows = false) : FormulaNode;

public sealed record NameNode(string Name) : FormulaNode;
public sealed record UnaryNode(char Operator, FormulaNode Operand) : FormulaNode;   // '-', '+' or '%'
public sealed record BinaryNode(BinaryOperator Operator, FormulaNode Left, FormulaNode Right) : FormulaNode;
public sealed record CallNode(string Name, IReadOnlyList<FormulaNode> Arguments) : FormulaNode;

/// <summary>Reads Excel's formula language, cut down (Spec 37 part 1 §1), without recursion past a fixed depth.</summary>
public sealed class FormulaParser
{
    public const int MaxDepth = 64;

    private readonly string _text;
    private int _at;
    private int _depth;

    private FormulaParser(string text) => _text = text;

    /// <summary>Parses the text after the =. Throws <see cref="FormulaSyntaxException"/> with the position of the problem.</summary>
    public static FormulaNode Parse(string formula)
    {
        if (formula.Length > SpreadsheetLimits.MaxFormulaChars)
            throw new FormulaSyntaxException(SpreadsheetLimits.TooLong("The formula", formula.Length, SpreadsheetLimits.MaxFormulaChars), 1);
        var parser = new FormulaParser(formula);
        parser.SkipSpace();
        if (parser.At >= formula.Length) throw new FormulaSyntaxException("The formula is empty", 1);
        var node = parser.ParseComparison();
        parser.SkipSpace();
        if (parser.At < formula.Length) throw new FormulaSyntaxException($"Unexpected '{formula[parser.At]}'", parser.At + 1);
        return node;
    }

    public static bool TryParse(string formula, out FormulaNode node, out string? problem)
    {
        try
        {
            node = Parse(formula);
            problem = null;
            return true;
        }
        catch (FormulaSyntaxException e)
        {
            node = new ErrorNode("#NAME?");
            problem = e.Message;
            return false;
        }
    }

    private int At => _at;
    private char Peek => _at < _text.Length ? _text[_at] : '\0';
    private void SkipSpace() { while (_at < _text.Length && char.IsWhiteSpace(_text[_at])) _at++; }
    private FormulaSyntaxException Fail(string message) => new(message, _at + 1);

    private T Nested<T>(Func<T> parse)
    {
        if (++_depth > MaxDepth) throw Fail($"The formula is nested too deeply (more than {MaxDepth} levels)");
        try { return parse(); }
        finally { _depth--; }
    }

    // comparison < concat < additive < multiplicative < power < unary minus/plus < percent < primary (Excel's order: negation binds tighter than ^)
    private FormulaNode ParseComparison()
    {
        var left = ParseConcat();
        while (true)
        {
            SkipSpace();
            BinaryOperator op;
            if (Match("<>")) op = BinaryOperator.NotEqual;
            else if (Match("<=")) op = BinaryOperator.LessOrEqual;
            else if (Match(">=")) op = BinaryOperator.GreaterOrEqual;
            else if (Match("=")) op = BinaryOperator.Equal;
            else if (Match("<")) op = BinaryOperator.Less;
            else if (Match(">")) op = BinaryOperator.Greater;
            else return left;
            left = new BinaryNode(op, left, ParseConcat());
        }
    }

    private FormulaNode ParseConcat()
    {
        var left = ParseAdditive();
        while (true)
        {
            SkipSpace();
            if (!Match("&")) return left;
            left = new BinaryNode(BinaryOperator.Concat, left, ParseAdditive());
        }
    }

    private FormulaNode ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (true)
        {
            SkipSpace();
            if (Match("+")) left = new BinaryNode(BinaryOperator.Add, left, ParseMultiplicative());
            else if (Match("-")) left = new BinaryNode(BinaryOperator.Subtract, left, ParseMultiplicative());
            else return left;
        }
    }

    private FormulaNode ParseMultiplicative()
    {
        var left = ParsePower();
        while (true)
        {
            SkipSpace();
            if (Match("*")) left = new BinaryNode(BinaryOperator.Multiply, left, ParsePower());
            else if (Match("/")) left = new BinaryNode(BinaryOperator.Divide, left, ParsePower());
            else return left;
        }
    }

    private FormulaNode ParsePower()
    {
        var left = ParseUnary();
        while (true)
        {
            SkipSpace();
            if (!Match("^")) return left;
            left = new BinaryNode(BinaryOperator.Power, left, ParseUnary());   // left to right: 2^3^2 is 64 as in Excel
        }
    }

    private FormulaNode ParseUnary()
    {
        SkipSpace();
        if (Peek is '-' or '+')
        {
            var op = Peek;
            _at++;
            return new UnaryNode(op, Nested(ParseUnary));
        }
        return ParsePostfix();
    }

    private FormulaNode ParsePostfix()
    {
        var node = ParsePrimary();
        while (true)
        {
            SkipSpace();
            if (Peek != '%') return node;
            _at++;
            node = new UnaryNode('%', node);
        }
    }

    private bool Match(string token)
    {
        if (string.CompareOrdinal(_text, _at, token, 0, token.Length) != 0) return false;
        _at += token.Length;
        return true;
    }

    private FormulaNode ParsePrimary()
    {
        SkipSpace();
        var c = Peek;
        if (_at >= _text.Length) throw Fail("The formula ends too early");
        if (c == '(')
        {
            _at++;
            var inner = Nested(ParseComparison);
            SkipSpace();
            if (Peek != ')') throw Fail("A closing ) is missing");
            _at++;
            return inner;
        }
        if (c == '"') return new TextNode(ReadString());
        if (char.IsAsciiDigit(c) || (c == '.' && _at + 1 < _text.Length && char.IsAsciiDigit(_text[_at + 1]))) return ReadNumberOrRowRange();
        if (c == '#') return ReadError();
        if (c == '\'') return ReadQuotedSheetReference();
        if (c == '$' || char.IsLetter(c) || c == '_') return ReadWord();
        throw Fail($"Unexpected '{c}'");
    }

    private string ReadString()
    {
        var start = _at;
        _at++;
        var sb = new StringBuilder();
        while (true)
        {
            if (_at >= _text.Length) { _at = start; throw Fail("A closing \" is missing"); }
            var c = _text[_at++];
            if (c != '"') { sb.Append(c); continue; }
            if (Peek == '"') { sb.Append('"'); _at++; continue; }
            return sb.ToString();
        }
    }

    private FormulaNode ReadError()
    {
        foreach (var code in new[] { "#DIV/0!", "#VALUE!", "#REF!", "#NAME?", "#N/A", "#NUM!", "#CIRCULAR!" })
            if (Match(code)) return new ErrorNode(code);
        throw Fail("Unknown error value");
    }

    private FormulaNode ReadNumberOrRowRange()
    {
        var start = _at;
        // whole rows: 3:3 or 3:10
        var digits = _at;
        while (digits < _text.Length && char.IsAsciiDigit(_text[digits])) digits++;
        if (digits < _text.Length && _text[digits] == ':' && digits + 1 < _text.Length && char.IsAsciiDigit(_text[digits + 1]))
        {
            var end = digits + 1;
            while (end < _text.Length && char.IsAsciiDigit(_text[end])) end++;
            if (int.TryParse(_text.AsSpan(start, digits - start), CultureInfo.InvariantCulture, out var r1) && int.TryParse(_text.AsSpan(digits + 1, end - digits - 1), CultureInfo.InvariantCulture, out var r2)
                && r1 is >= 1 and <= SpreadsheetLimits.MaxRows && r2 is >= 1 and <= SpreadsheetLimits.MaxRows)
            {
                _at = end;
                return new RangeNode(null, new RefNode(null, 1, false, r1, false), new RefNode(null, SpreadsheetLimits.MaxColumns, false, r2, false), WholeRows: true);
            }
        }
        while (char.IsAsciiDigit(Peek)) _at++;
        if (Peek == '.') { _at++; while (char.IsAsciiDigit(Peek)) _at++; }
        if (Peek is 'e' or 'E')
        {
            var save = _at;
            _at++;
            if (Peek is '+' or '-') _at++;
            if (char.IsAsciiDigit(Peek)) while (char.IsAsciiDigit(Peek)) _at++;
            else _at = save;
        }
        var text = _text[start.._at];
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n)) { _at = start; throw Fail($"'{text}' is not a number"); }
        return new NumberNode(n);
    }

    private FormulaNode ReadQuotedSheetReference()
    {
        var start = _at;
        _at++;
        var sb = new StringBuilder();
        while (true)
        {
            if (_at >= _text.Length) { _at = start; throw Fail("A closing ' is missing"); }
            var c = _text[_at++];
            if (c != '\'') { sb.Append(c); continue; }
            if (Peek == '\'') { sb.Append('\''); _at++; continue; }
            break;
        }
        if (Peek != '!') { _at = start; throw Fail("A quoted name must be followed by ! and a cell"); }
        _at++;
        return ReadReferenceAfterSheet(sb.ToString());
    }

    private FormulaNode ReadWord()
    {
        var start = _at;
        if (Peek == '$' || char.IsLetter(Peek))
        {
            // maybe a reference (A1, $A$1, A:A) or a sheet name before !
            var save = _at;
            if (TryReadReference(out var reference, out var range)) return range is not null ? range : reference!;
            _at = save;
        }
        while (_at < _text.Length && (char.IsLetterOrDigit(_text[_at]) || _text[_at] is '_' or '.')) _at++;
        var word = _text[start.._at];
        if (word.Length == 0) throw Fail($"Unexpected '{Peek}'");
        if (Peek == '!')
        {
            _at++;
            return ReadReferenceAfterSheet(word);
        }
        var afterWord = _at;
        SkipSpace();
        if (Peek == '(')
        {
            _at++;
            var args = new List<FormulaNode>();
            SkipSpace();
            if (Peek == ')') { _at++; return new CallNode(word.ToUpperInvariant(), args); }
            while (true)
            {
                SkipSpace();
                if (Peek is ',' or ')') args.Add(new ErrorNode("")); // an omitted argument, as in IF(A1,,2)
                else args.Add(Nested(ParseComparison));
                SkipSpace();
                if (Peek == ',') { _at++; continue; }
                if (Peek == ')') { _at++; break; }
                throw Fail(Peek == '\0' ? "A closing ) is missing" : $"Expected , or ) but found '{Peek}'");
            }
            if (args.Count > 255) throw Fail("A function takes at most 255 arguments");
            return new CallNode(word.ToUpperInvariant(), args);
        }
        _at = afterWord;
        if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return new BooleanNode(true);
        if (word.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return new BooleanNode(false);
        if (word.Length > 255) throw Fail("A name is at most 255 characters");
        return new NameNode(word);
    }

    private FormulaNode ReadReferenceAfterSheet(string sheet)
    {
        var start = _at;
        if (!TryReadReference(out var reference, out var range)) { _at = start; throw Fail($"A cell or range is expected after {sheet}!"); }
        return range is { } r ? r with { Sheet = sheet, From = r.From with { Sheet = sheet }, To = r.To with { Sheet = sheet } } : reference! with { Sheet = sheet };
    }

    /// <summary>Reads <c>A1</c>, <c>$A$1</c>, <c>A1:B2</c> or <c>A:A</c> at the position, leaving it untouched when it isn't one.</summary>
    private bool TryReadReference(out RefNode? reference, out RangeNode? range)
    {
        reference = null;
        range = null;
        var start = _at;
        if (TryReadCell(out var first))
        {
            var afterFirst = _at;
            if (Peek == ':' && TryReadAfterColon(out var second))
            {
                range = new RangeNode(null, first!, second!);
                return true;
            }
            _at = afterFirst;
            reference = first;
            return true;
        }
        _at = start;
        // whole columns A:A
        var s = _at;
        var abs1 = Peek == '$';
        if (abs1) _at++;
        var c1 = _at;
        while (char.IsAsciiLetter(Peek)) _at++;
        var col1 = CellAddress.ParseColumn(_text.AsSpan(c1.._at));
        if (col1 != 0 && Peek == ':')
        {
            _at++;
            var abs2 = Peek == '$';
            if (abs2) _at++;
            var c2 = _at;
            while (char.IsAsciiLetter(Peek)) _at++;
            var col2 = CellAddress.ParseColumn(_text.AsSpan(c2.._at));
            if (col2 != 0 && !char.IsLetterOrDigit(Peek) && Peek != '(')
            {
                range = new RangeNode(null, new RefNode(null, col1, abs1, 1, false), new RefNode(null, col2, abs2, SpreadsheetLimits.MaxRows, false), WholeColumns: true);
                return true;
            }
        }
        _at = s;
        return false;
    }

    private bool TryReadAfterColon(out RefNode? second)
    {
        var save = _at;
        _at++;
        if (TryReadCell(out second)) return true;
        _at = save;
        return false;
    }

    private bool TryReadCell(out RefNode? cell)
    {
        cell = null;
        var start = _at;
        var colAbs = Peek == '$';
        if (colAbs) _at++;
        var c = _at;
        while (char.IsAsciiLetter(Peek)) _at++;
        var column = CellAddress.ParseColumn(_text.AsSpan(c.._at));
        if (column == 0) { _at = start; return false; }
        var rowAbs = Peek == '$';
        if (rowAbs) _at++;
        var r = _at;
        while (char.IsAsciiDigit(Peek)) _at++;
        if (_at == r || _at - r > 7 || !int.TryParse(_text.AsSpan(r.._at), CultureInfo.InvariantCulture, out var row) || row is < 1 or > SpreadsheetLimits.MaxRows)
        {
            _at = start;
            return false;
        }
        // A1 followed by more name characters (A1B, A1.5) or a ( is a name or function, not a cell
        if (char.IsLetterOrDigit(Peek) || Peek is '_' or '(' or '.') { _at = start; return false; }
        cell = new RefNode(null, column, colAbs, row, rowAbs);
        return true;
    }
}

/// <summary>Writes a tree back as formula text (without the =), with names and references in a standard form.</summary>
public static class FormulaWriter
{
    public static string Write(FormulaNode node)
    {
        var sb = new StringBuilder();
        Append(sb, node, 0);
        return sb.ToString();
    }

    private static int Precedence(FormulaNode node) => node switch
    {
        BinaryNode { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less or BinaryOperator.Greater or BinaryOperator.LessOrEqual or BinaryOperator.GreaterOrEqual } => 1,
        BinaryNode { Operator: BinaryOperator.Concat } => 2,
        BinaryNode { Operator: BinaryOperator.Add or BinaryOperator.Subtract } => 3,
        BinaryNode { Operator: BinaryOperator.Multiply or BinaryOperator.Divide } => 4,
        BinaryNode { Operator: BinaryOperator.Power } => 5,
        UnaryNode { Operator: '-' or '+' } => 6,
        UnaryNode { Operator: '%' } => 7,
        _ => 9,
    };

    private static string Symbol(BinaryOperator op) => op switch
    {
        BinaryOperator.Add => "+", BinaryOperator.Subtract => "-", BinaryOperator.Multiply => "*", BinaryOperator.Divide => "/",
        BinaryOperator.Power => "^", BinaryOperator.Concat => "&", BinaryOperator.Equal => "=", BinaryOperator.NotEqual => "<>",
        BinaryOperator.Less => "<", BinaryOperator.Greater => ">", BinaryOperator.LessOrEqual => "<=", _ => ">=",
    };

    public static string Reference(RefNode r) =>
        (r.ColumnAbsolute ? "$" : "") + CellAddress.ColumnName(r.Column) + (r.RowAbsolute ? "$" : "") + r.Row.ToString(CultureInfo.InvariantCulture);

    private static string SheetPrefix(string? sheet) => sheet is null ? "" : FormulaReferences.QuoteSheet(sheet) + "!";

    private static void Append(StringBuilder sb, FormulaNode node, int parentPrecedence)
    {
        var own = Precedence(node);
        var parens = own < parentPrecedence;
        if (parens) sb.Append('(');
        switch (node)
        {
            case NumberNode n: sb.Append(n.Value.ToString("R", CultureInfo.InvariantCulture)); break;
            case TextNode t: sb.Append('"').Append(t.Value.Replace("\"", "\"\"")).Append('"'); break;
            case BooleanNode b: sb.Append(b.Value ? "TRUE" : "FALSE"); break;
            case ErrorNode e: sb.Append(e.Code); break;
            case RefNode r: sb.Append(SheetPrefix(r.Sheet)).Append(Reference(r)); break;
            case RangeNode { WholeColumns: true } w:
                sb.Append(SheetPrefix(w.Sheet)).Append(w.From.ColumnAbsolute ? "$" : "").Append(CellAddress.ColumnName(w.From.Column)).Append(':')
                    .Append(w.To.ColumnAbsolute ? "$" : "").Append(CellAddress.ColumnName(w.To.Column));
                break;
            case RangeNode { WholeRows: true } w:
                sb.Append(SheetPrefix(w.Sheet)).Append(w.From.Row.ToString(CultureInfo.InvariantCulture)).Append(':').Append(w.To.Row.ToString(CultureInfo.InvariantCulture));
                break;
            case RangeNode r: sb.Append(SheetPrefix(r.Sheet)).Append(Reference(r.From)).Append(':').Append(Reference(r.To)); break;
            case NameNode n: sb.Append(n.Name); break;
            case UnaryNode { Operator: '%' } u: Append(sb, u.Operand, own); sb.Append('%'); break;
            case UnaryNode u: sb.Append(u.Operator); Append(sb, u.Operand, own); break;
            case BinaryNode b:
                Append(sb, b.Left, own);
                sb.Append(Symbol(b.Operator));
                Append(sb, b.Right, own + 1);
                break;
            case CallNode c:
                sb.Append(c.Name).Append('(');
                for (var i = 0; i < c.Arguments.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    if (c.Arguments[i] is not ErrorNode { Code: "" }) Append(sb, c.Arguments[i], 0);
                }
                sb.Append(')');
                break;
        }
        if (parens) sb.Append(')');
    }
}
