using System.Text;

namespace PhoenixLmdb.Sql;

/// <summary>Splits SQL text into tokens. Keywords are case-insensitive; identifiers keep their case.</summary>
/// <remarks>
/// Supports <c>--</c> line comments and <c>/* */</c> block comments, single-quoted strings with <c>''</c> as the
/// escape for a quote, double-quoted identifiers with <c>""</c> as the escape, and <c>?</c> parameters.
/// </remarks>
internal static class SqlLexer
{
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "AND", "AS", "ASC", "BETWEEN", "BY", "CREATE", "DELETE", "DESC", "DROP", "FALSE", "FROM", "IN",
        "INSERT", "INTO", "IS", "KEY", "LIKE", "LIMIT", "NOT", "NULL", "OFFSET", "OR", "ORDER", "PRIMARY",
        "SELECT", "SET", "TABLE", "TRUE", "UPDATE", "VALUES", "WHERE",
    };

    /// <summary>Tokenizes <paramref name="sql"/>. The last token is always <see cref="TokenKind.End"/>.</summary>
    /// <exception cref="SqlParseException">The text contains an unexpected or unterminated token.</exception>
    public static List<Token> Tokenize(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);

        var tokens = new List<Token>();
        var i = 0;
        while (true)
        {
            i = SkipWhitespaceAndComments(sql, i);
            if (i >= sql.Length)
            {
                tokens.Add(new Token(TokenKind.End, string.Empty, sql.Length));
                return tokens;
            }

            var start = i;
            var c = sql[i];
            if (char.IsAsciiLetter(c) || c == '_')
            {
                while (i < sql.Length && (char.IsAsciiLetterOrDigit(sql[i]) || sql[i] == '_'))
                {
                    i++;
                }

                var word = sql[start..i];
                tokens.Add(Keywords.Contains(word)
                    ? new Token(TokenKind.Keyword, word.ToUpperInvariant(), start)
                    : new Token(TokenKind.Identifier, word, start));
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < sql.Length && char.IsAsciiDigit(sql[i + 1])))
            {
                tokens.Add(ScanNumber(sql, ref i));
            }
            else if (c == '\'')
            {
                tokens.Add(ScanQuoted(sql, ref i, '\'', TokenKind.StringLiteral));
            }
            else if (c == '"')
            {
                tokens.Add(ScanQuoted(sql, ref i, '"', TokenKind.Identifier));
            }
            else if (c == '?')
            {
                i++;
                tokens.Add(new Token(TokenKind.Parameter, "?", start));
            }
            else
            {
                var symbol = ScanSymbol(sql, i) ?? throw new SqlParseException($"Unexpected character '{c}'", start);
                i += symbol.Length;
                tokens.Add(new Token(TokenKind.Symbol, symbol, start));
            }
        }
    }

    private static int SkipWhitespaceAndComments(string sql, int i)
    {
        while (i < sql.Length)
        {
            if (char.IsWhiteSpace(sql[i]))
            {
                i++;
            }
            else if (sql[i] == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] != '\n')
                {
                    i++;
                }
            }
            else if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    throw new SqlParseException("Unterminated block comment", i);
                }

                i = end + 2;
            }
            else
            {
                break;
            }
        }

        return i;
    }

    private static Token ScanNumber(string sql, ref int i)
    {
        var start = i;
        var isReal = false;

        while (i < sql.Length && char.IsAsciiDigit(sql[i]))
        {
            i++;
        }

        if (i < sql.Length && sql[i] == '.')
        {
            isReal = true;
            i++;
            while (i < sql.Length && char.IsAsciiDigit(sql[i]))
            {
                i++;
            }
        }

        if (i < sql.Length && (sql[i] == 'e' || sql[i] == 'E'))
        {
            var exponentStart = i;
            i++;
            if (i < sql.Length && (sql[i] == '+' || sql[i] == '-'))
            {
                i++;
            }

            if (i >= sql.Length || !char.IsAsciiDigit(sql[i]))
            {
                throw new SqlParseException("Malformed number exponent", exponentStart);
            }

            isReal = true;
            while (i < sql.Length && char.IsAsciiDigit(sql[i]))
            {
                i++;
            }
        }

        return new Token(isReal ? TokenKind.RealLiteral : TokenKind.IntegerLiteral, sql[start..i], start);
    }

    private static Token ScanQuoted(string sql, ref int i, char quote, TokenKind kind)
    {
        var start = i;
        var value = new StringBuilder();
        i++; // opening quote

        while (true)
        {
            if (i >= sql.Length)
            {
                throw new SqlParseException(
                    kind == TokenKind.StringLiteral ? "Unterminated string literal" : "Unterminated quoted identifier",
                    start);
            }

            var c = sql[i];
            if (c == quote)
            {
                if (i + 1 < sql.Length && sql[i + 1] == quote)
                {
                    value.Append(quote);
                    i += 2;
                    continue;
                }

                i++;
                break;
            }

            value.Append(c);
            i++;
        }

        if (kind == TokenKind.Identifier && value.Length == 0)
        {
            throw new SqlParseException("Empty quoted identifier", start);
        }

        return new Token(kind, value.ToString(), start);
    }

    private static string? ScanSymbol(string sql, int i)
    {
        if (i + 1 < sql.Length)
        {
            var two = sql[i..(i + 2)];
            if (two is "<=" or ">=" or "<>" or "!=")
            {
                return two;
            }
        }

        return sql[i] switch
        {
            '(' or ')' or ',' or '.' or '*' or '+' or '-' or '/' or '%' or '=' or '<' or '>' or ';'
                => sql[i..(i + 1)],
            _ => null,
        };
    }
}
