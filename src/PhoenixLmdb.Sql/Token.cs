namespace PhoenixLmdb.Sql;

/// <summary>The kinds of token produced by the lexer.</summary>
public enum TokenKind
{
    /// <summary>A name: a bare word, or a double-quoted identifier.</summary>
    Identifier,

    /// <summary>A reserved word such as <c>SELECT</c>. The token text is upper case.</summary>
    Keyword,

    /// <summary>A whole-number literal.</summary>
    IntegerLiteral,

    /// <summary>A number literal with a fraction or an exponent.</summary>
    RealLiteral,

    /// <summary>A string literal. The token text is the unescaped value.</summary>
    StringLiteral,

    /// <summary>A positional parameter, <c>?</c>.</summary>
    Parameter,

    /// <summary>An operator or punctuation mark.</summary>
    Symbol,

    /// <summary>The end of the input.</summary>
    End,
}

/// <summary>A lexical token with its zero-based offset in the SQL text.</summary>
public readonly record struct Token(TokenKind Kind, string Text, int Position);
