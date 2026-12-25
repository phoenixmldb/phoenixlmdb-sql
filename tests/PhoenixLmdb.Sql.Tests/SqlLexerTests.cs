namespace PhoenixLmdb.Sql.Tests;

public sealed class SqlLexerTests
{
    [Fact]
    public void KeywordsAreCaseInsensitiveAndUpperCased()
    {
        var tokens = SqlLexer.Tokenize("select Name from people");

        Assert.Equal(TokenKind.Keyword, tokens[0].Kind);
        Assert.Equal("SELECT", tokens[0].Text);
        Assert.Equal(TokenKind.Identifier, tokens[1].Kind);
        Assert.Equal("Name", tokens[1].Text);
        Assert.Equal("FROM", tokens[2].Text);
        Assert.Equal(TokenKind.End, tokens[^1].Kind);
    }

    [Theory]
    [InlineData("42", TokenKind.IntegerLiteral)]
    [InlineData("1.5", TokenKind.RealLiteral)]
    [InlineData(".5", TokenKind.RealLiteral)]
    [InlineData("1e3", TokenKind.RealLiteral)]
    [InlineData("2.5E-2", TokenKind.RealLiteral)]
    public void NumbersAreClassified(string text, TokenKind kind)
    {
        var token = SqlLexer.Tokenize(text)[0];

        Assert.Equal(kind, token.Kind);
        Assert.Equal(text, token.Text);
    }

    [Fact]
    public void StringEscapesAreUnescaped()
    {
        var token = SqlLexer.Tokenize("'it''s'")[0];

        Assert.Equal(TokenKind.StringLiteral, token.Kind);
        Assert.Equal("it's", token.Text);
    }

    [Fact]
    public void QuotedIdentifierKeepsReservedWordsAsNames()
    {
        var token = SqlLexer.Tokenize("\"select\"\"x\"")[0];

        Assert.Equal(TokenKind.Identifier, token.Kind);
        Assert.Equal("select\"x", token.Text);
    }

    [Theory]
    [InlineData("<=")]
    [InlineData(">=")]
    [InlineData("<>")]
    [InlineData("!=")]
    public void TwoCharacterOperatorsAreSingleTokens(string op)
    {
        var tokens = SqlLexer.Tokenize($"a {op} b");

        Assert.Equal(op, tokens[1].Text);
        Assert.Equal(TokenKind.Symbol, tokens[1].Kind);
        Assert.Equal(4, tokens.Count);
    }

    [Fact]
    public void CommentsAreSkipped()
    {
        var tokens = SqlLexer.Tokenize("SELECT /* block */ 1 -- rest of line\n + 2");

        Assert.Equal(["SELECT", "1", "+", "2"], tokens.Take(4).Select(t => t.Text));
    }

    [Fact]
    public void PositionsPointAtTokenStart()
    {
        var tokens = SqlLexer.Tokenize("SELECT  abc");

        Assert.Equal(8, tokens[1].Position);
    }

    [Fact]
    public void UnterminatedStringIsAnError()
    {
        var error = Assert.Throws<SqlParseException>(() => SqlLexer.Tokenize("SELECT 'oops"));

        Assert.Equal(7, error.Position);
    }

    [Fact]
    public void UnexpectedCharacterIsAnError()
    {
        var error = Assert.Throws<SqlParseException>(() => SqlLexer.Tokenize("SELECT @x"));

        Assert.Equal(7, error.Position);
    }

    [Fact]
    public void UnterminatedBlockCommentIsAnError()
    {
        Assert.Throws<SqlParseException>(() => SqlLexer.Tokenize("SELECT /* never closed"));
    }

    [Fact]
    public void EmptyQuotedIdentifierIsAnError()
    {
        Assert.Throws<SqlParseException>(() => SqlLexer.Tokenize("\"\""));
    }
}
