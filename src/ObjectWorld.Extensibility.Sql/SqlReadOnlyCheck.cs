using System.Globalization;
using System.Text;

namespace ObjectWorld.Extensibility.Sql;

/// <summary>
/// How a database reads SQL text, for the check of read-only queries. The defaults are the strict
/// ones; a dialect relaxes them only where its server is known to read the text the same way.
/// </summary>
public sealed record SqlTextRules
{
    /// <summary>Whether <c>/* /* */ */</c> is one comment.</summary>
    public bool NestedComments { get; init; } = true;

    /// <summary>Whether <c>[name]</c> is a quoted name.</summary>
    public bool BracketNames { get; init; }

    /// <summary>Whether <c>`name`</c> is a quoted name.</summary>
    public bool BacktickNames { get; init; }

    /// <summary>Whether <c>$tag$text$tag$</c> is a string.</summary>
    public bool DollarStrings { get; init; }

    /// <summary>Whether <c>E'it\'s'</c> is a string in which a backslash escapes the next character.</summary>
    public bool EscapeStrings { get; init; }

    /// <summary>
    /// Whether two statements always have a semicolon between them. When they don't
    /// (<c>SELECT 1 DELETE FROM orders</c>), words that begin a statement are refused wherever they stand.
    /// </summary>
    public bool StatementsNeedSemicolons { get; init; }

    /// <summary>The words that call a procedure, in capitals.</summary>
    public IReadOnlyList<string> ProcedureWords { get; init; } = ["CALL"];

    /// <summary>Whether a text may begin with the bare name of a procedure to call it.</summary>
    public bool BareProcedureCalls { get; init; }
}

/// <summary>A read-only connection refused a query before it was sent to the server.</summary>
public sealed class SqlReadOnlyException(string message) : InvalidOperationException(message);

/// <summary>
/// Checks the text of a read-only query before it runs. The transaction around the query can't do this
/// alone: text with its own COMMIT ends it, and what follows would be kept. Only statements known to
/// read are allowed, and whatever isn't recognized is refused.
/// </summary>
/// <remarks>Functions that the server lets a SELECT call can't be judged from the text; a login that can only read is the real protection.</remarks>
public static class SqlReadOnlyCheck
{
    private enum Kind { None, Word, QuotedName, Variable, Text, Number, Symbol }

    private readonly record struct Token(Kind Kind, string Text)
    {
        public bool Is(string symbolOrWord) => Kind is Kind.Word or Kind.Symbol && Text == symbolOrWord;
        public bool IsName => Kind is Kind.Word or Kind.QuotedName;
    }

    /// <summary>Statements that write, or keep what a SELECT finds. A WITH can hold them too, so they are refused everywhere.</summary>
    private static readonly HashSet<string> Writes = ["INSERT", "UPDATE", "DELETE", "MERGE", "INTO"];

    /// <summary>Other words that begin a statement or reach past the check, refused everywhere when no semicolon is needed.</summary>
    private static readonly HashSet<string> StatementWords =
    [
        "ALTER", "BACKUP", "BEGIN", "CALL", "CHECKPOINT", "COMMIT", "CREATE", "DBCC", "DENY", "DROP", "DUMP", "EXEC", "EXECUTE",
        "GRANT", "KILL", "LOAD", "OPENDATASOURCE", "OPENQUERY", "OPENROWSET", "RECEIVE", "RECONFIGURE", "RESTORE", "REVERT",
        "REVOKE", "ROLLBACK", "SAVE", "SEND", "SETUSER", "SHUTDOWN", "TRUNCATE", "UPDATETEXT", "WRITETEXT",
    ];

    private static readonly HashSet<string> TransactionWords = ["ABORT", "BEGIN", "COMMIT", "END", "RELEASE", "ROLLBACK", "SAVE", "SAVEPOINT", "START"];

    private static readonly HashSet<string> CallWords = ["CALL", "EXEC", "EXECUTE"];

    /// <exception cref="SqlReadOnlyException">The text could change data, or isn't recognized.</exception>
    public static void Check(string sql, SqlTextRules rules, bool allowProcedures)
    {
        var tokens = new Tokenizer(sql, rules).Read();
        var start = 0;
        var first = true;
        for (var i = 0; i <= tokens.Count; i++)
        {
            if (i < tokens.Count && !tokens[i].Is(";"))
                continue;
            if (i > start)
            {
                CheckStatement(tokens.GetRange(start, i - start), rules, allowProcedures, first);
                first = false;
            }
            start = i + 1;
        }
        if (first)
            throw new SqlReadOnlyException("The query has no SQL.");
    }

    private static void CheckStatement(List<Token> tokens, SqlTextRules rules, bool allowProcedures, bool first)
    {
        CheckBeginning(tokens, rules, allowProcedures, first);

        for (var i = 0; i < tokens.Count; i++)
        {
            // A name after a dot (orders.update) is a column, whatever it is called.
            if (tokens[i].Kind != Kind.Word || (i > 1 && tokens[i - 1].Is(".") && tokens[i - 2].IsName))
                continue;
            var word = tokens[i].Text;
            var next = i + 1 < tokens.Count ? tokens[i + 1] : default;

            if (Writes.Contains(word) && !(word == "MERGE" && (next.Is("JOIN") || next.Is("UNION")))) // a join hint
                throw Refused(word);
            if (rules.StatementsNeedSemicolons)
                continue;

            if (rules.ProcedureWords.Contains(word))
            {
                if (!allowProcedures)
                    throw RefusedProcedure(word);
                if (!next.IsName && next.Kind != Kind.Variable)
                    throw new SqlReadOnlyException($"This connection is read-only: {word} may only call a procedure by its name. {TurnOff}");
            }
            else if (StatementWords.Contains(word))
                throw Refused(word);
            else if (word == "SET" && next.Kind != Kind.Variable)
                throw new SqlReadOnlyException($"This connection is read-only: SET may only give a value to a @variable. {TurnOff}");
            else if ((word is "ENABLE" or "DISABLE" && next.Is("TRIGGER")) || (word is "GET" or "MOVE" && next.Is("CONVERSATION")) || (word == "NEXT" && next.Is("VALUE")))
                throw Refused($"{word} {next.Text}");
        }
    }

    private static void CheckBeginning(List<Token> tokens, SqlTextRules rules, bool allowProcedures, bool first)
    {
        var i = SkipParentheses(tokens, 0);
        var token = i < tokens.Count ? tokens[i] : default;
        if (token.Is("EXPLAIN"))
        {
            // ANALYZE runs the statement it explains.
            if (tokens.Find(t => t.Is("ANALYZE") || t.Is("ANALYSE")) is { Text: not null } analyze)
                throw new SqlReadOnlyException($"This connection is read-only: EXPLAIN may not be used with {analyze.Text}, which runs the statement. Leave {analyze.Text} out.");
            i++;
            if (i < tokens.Count && tokens[i].Is("("))
                i = AfterGroup(tokens, i);
            while (i < tokens.Count && (tokens[i].Is("VERBOSE") || tokens[i].Is("QUERY") || tokens[i].Is("PLAN")))
                i++;
            i = SkipParentheses(tokens, i);
            token = i < tokens.Count ? tokens[i] : default;
            if (!token.Is("SELECT") && !token.Is("WITH") && !token.Is("VALUES"))
                throw Refused(token.Text ?? "EXPLAIN");
            return;
        }

        if (token.Is("SELECT") || token.Is("WITH") || token.Is("VALUES") || token.Is("DECLARE"))
            return;
        if (token.Is("SET"))
        {
            if (i + 1 < tokens.Count && tokens[i + 1].Kind == Kind.Variable)
                return;
            throw new SqlReadOnlyException($"This connection is read-only: SET may only give a value to a @variable. {TurnOff}");
        }

        if (token.Kind == Kind.Word && (rules.ProcedureWords.Contains(token.Text) || CallWords.Contains(token.Text)))
        {
            if (!allowProcedures)
                throw RefusedProcedure(token.Text);
            if (rules.ProcedureWords.Contains(token.Text) && i == 0)
                return;
        }
        else if (rules.BareProcedureCalls && first && i == 0 && token.IsName && !Known(token))
        {
            if (allowProcedures)
                return;
            throw RefusedProcedure(token.Text);
        }
        throw Refused(token.Text ?? "(");
    }

    /// <summary>Whether a statement's first word is a statement we know, and not the name of a procedure.</summary>
    private static bool Known(Token token) =>
        token.Kind == Kind.Word && (Writes.Contains(token.Text) || StatementWords.Contains(token.Text) || TransactionWords.Contains(token.Text));

    private static int SkipParentheses(List<Token> tokens, int i)
    {
        while (i < tokens.Count && tokens[i].Is("("))
            i++;
        return i;
    }

    private static int AfterGroup(List<Token> tokens, int i)
    {
        var depth = 0;
        for (; i < tokens.Count; i++)
        {
            if (tokens[i].Is("("))
                depth++;
            else if (tokens[i].Is(")") && --depth == 0)
                return i + 1;
        }
        return i;
    }

    private const string TurnOff = "To run it anyway, turn off readOnly on the connection.";

    private static SqlReadOnlyException Refused(string word) => new(
        TransactionWords.Contains(word)
            ? $"This connection is read-only: {word} is not allowed, because it could end the transaction that protects the data. Leave it out, or turn off readOnly on the connection."
            : $"This connection is read-only: {word} is not allowed. If it is the name of a column or table, put it in quotes. {TurnOff}");

    private static SqlReadOnlyException RefusedProcedure(string word) => new(
        $"This connection is read-only: {word} calls a procedure, and a procedure can change data. If you trust the procedures you call, turn on allowProcedures on the connection.");

    private static SqlReadOnlyException Unreadable(string why) => new($"This connection is read-only, and the query can't be checked: {why}");

    /// <summary>Splits SQL into words, names, strings and symbols, leaving out comments. Where servers could disagree, it refuses.</summary>
    private sealed class Tokenizer(string sql, SqlTextRules rules)
    {
        private readonly List<Token> _tokens = [];
        private int _at;

        private char Peek(int offset = 0) => _at + offset < sql.Length ? sql[_at + offset] : '\0';

        public List<Token> Read()
        {
            while (_at < sql.Length)
            {
                var c = sql[_at];
                if (char.IsWhiteSpace(c))
                    _at++;
                else if (c == '-' && Peek(1) == '-')
                    LineComment();
                else if (c == '/' && Peek(1) == '*')
                    BlockComment();
                else if (c == '\'')
                    Quoted('\'', Kind.Text, escapes: false);
                else if (c == '"')
                    Quoted('"', Kind.QuotedName, escapes: false);
                else if (c == '[' && rules.BracketNames)
                    Quoted(']', Kind.QuotedName, escapes: false);
                else if (c == '`' && rules.BacktickNames)
                    Quoted('`', Kind.QuotedName, escapes: false);
                else if (c == '$' && rules.DollarStrings && DollarTag() is { } tag)
                    DollarString(tag);
                else if (char.IsAsciiDigit(c))
                    Number();
                else if (IsWordStart(c))
                    Word();
                else if (c == '`' || char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)
                    throw Unreadable($"it has a character that isn't expected outside a string (U+{(int)c:X4}).");
                else
                {
                    _tokens.Add(new Token(Kind.Symbol, c.ToString()));
                    _at++;
                }
            }
            return _tokens;
        }

        // Where $ can begin a string, # and @ are operators and end a word: x@$$text$$ is a word, an operator and a string.
        private bool IsWordStart(char c) => char.IsLetter(c) || c == '_' || (rules.DollarStrings ? c == '@' && char.IsLetter(Peek(1)) : c is '#' or '@');

        private bool IsWordPart(char c) => char.IsLetterOrDigit(c) || c is '_' or '$' || (c is '#' or '@' && !rules.DollarStrings)
            || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;

        private void LineComment()
        {
            for (; _at < sql.Length && sql[_at] != '\n'; _at++)
            {
                // Servers don't agree on whether these end the line, so what follows could be a comment or not.
                if ((sql[_at] == '\r' && Peek(1) != '\n') || sql[_at] is '\u0085' or '\u2028' or '\u2029')
                    throw Unreadable("a comment has an unusual line ending. Type that line break again.");
            }
        }

        private void BlockComment()
        {
            var depth = 0;
            while (_at < sql.Length)
            {
                if (sql[_at] == '*' && Peek(1) == '/')
                {
                    _at += 2;
                    if (--depth == 0)
                        return;
                }
                else if (sql[_at] == '/' && Peek(1) == '*' && (depth == 0 || rules.NestedComments))
                {
                    _at += 2;
                    depth++;
                }
                else
                    _at++;
            }
            throw Unreadable("a comment has no end.");
        }

        private void Quoted(char end, Kind kind, bool escapes)
        {
            var start = ++_at;
            for (; _at < sql.Length; _at++)
            {
                if (sql[_at] == '\\' && escapes)
                    _at++;
                else if (sql[_at] == '\\' && kind == Kind.Text && rules.EscapeStrings && Peek(1) == end)
                    throw Unreadable("a string has a backslash before a quote, which a server setting can give another meaning. Use a parameter for that value.");
                else if (sql[_at] == end)
                {
                    if (Peek(1) != end)
                    {
                        _tokens.Add(new Token(kind, sql[start.._at]));
                        _at++;
                        return;
                    }
                    _at++; // a doubled quote stands for one
                }
            }
            throw Unreadable("a string or quoted name has no end.");
        }

        private string? DollarTag()
        {
            var end = _at + 1;
            while (end < sql.Length && (char.IsLetterOrDigit(sql[end]) || sql[end] == '_'))
                end++;
            return end < sql.Length && sql[end] == '$' && !char.IsAsciiDigit(sql[_at + 1]) ? sql[_at..(end + 1)] : null;
        }

        private void DollarString(string tag)
        {
            var end = sql.IndexOf(tag, _at + tag.Length, StringComparison.Ordinal);
            if (end < 0)
                throw Unreadable("a string has no end.");
            _tokens.Add(new Token(Kind.Text, ""));
            _at = end + tag.Length;
        }

        /// <summary>A word can follow a number with no space (<c>1DELETE</c>), so a number takes only what belongs to it.</summary>
        private void Number()
        {
            var start = _at;
            if (sql[_at] == '0' && Peek(1) is 'x' or 'X')
            {
                _at += 2;
                while (char.IsAsciiHexDigit(Peek()))
                    _at++;
            }
            else
            {
                Digits();
                if (Peek() == '.')
                {
                    _at++;
                    Digits();
                }
                if (Peek() is 'e' or 'E')
                {
                    _at++;
                    if (Peek() is '+' or '-' && char.IsAsciiDigit(Peek(1)))
                        _at++;
                    Digits();
                }
            }
            _tokens.Add(new Token(Kind.Number, sql[start.._at]));
        }

        private void Digits()
        {
            while (char.IsAsciiDigit(Peek()))
                _at++;
        }

        private void Word()
        {
            var start = _at++;
            while (_at < sql.Length && IsWordPart(sql[_at]))
                _at++;
            var word = sql[start.._at];
            if (word[0] == '@')
            {
                if (rules.DollarStrings && word.Contains('$'))
                    throw Unreadable($"the parameter name {word} has a $ in it.");
                _tokens.Add(new Token(Kind.Variable, word));
                return;
            }
            // Look-alikes, such as full-width letters, count as the plain letters.
            word = word.Normalize(NormalizationForm.FormKC).ToUpperInvariant();
            if (word == "E" && rules.EscapeStrings && Peek() == '\'')
                Quoted('\'', Kind.Text, escapes: true);
            else
                _tokens.Add(new Token(Kind.Word, word));
        }
    }
}
