// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Syntax;

internal enum GesTokenKind
{
    EndOfFile,
    Illegal,
    NewLine,
    Message,
    Identifier,
    TypeName,
    // A handle type, `@Name` or `@Name~`.
    HandleTypeName,
    // A handle meta member name after `.`, `@` and a lowercase word such as `@id`.
    HandleMetaName,
    ConstantReference,
    Tag,
    // A `:word` that is not a selector keyword, such as an extension namespace or a pipeline selector name.
    Selector,
    Float,
    Percentage,
    UnitNumber,
    Text,
    True,
    False,
    Nothing,
    MathConstantPi,
    MathConstantE,
    MathConstantTau,
    MathConstantInfinity,
    IntrinsicAbs,
    IntrinsicLn,
    IntrinsicExp,
    IntrinsicSqrt,
    IntrinsicCbrt,
    IntrinsicChance,
    IntrinsicFloor,
    IntrinsicCeil,
    IntrinsicTruncate,
    IntrinsicRad,
    IntrinsicDeg,
    IntrinsicWrap,
    IntrinsicRound,
    IntrinsicSin,
    IntrinsicCos,
    IntrinsicTan,
    IntrinsicAsin,
    IntrinsicAcos,
    IntrinsicAtan,
    IntrinsicAtan2,
    IntrinsicHypot,
    IntrinsicDistance,
    IntrinsicSquared,
    IntrinsicLength,
    IntrinsicNormalize,
    IntrinsicDot,
    IntrinsicCross,
    IntrinsicAngle,
    KeywordRandom,
    KeywordParse,
    Series,
    Fibonacci,
    Factorial,
    Clamp,
    Min,
    Max,
    Zip,
    Roll,
    Default,
    Module,
    Constant,
    Record,
    Predicate,
    Function,
    On,
    Emit,
    Publish,
    Cancel,
    Transaction,
    Matching,
    Without,
    Let,
    As,
    Be,
    When,
    Otherwise,
    Has,
    Empty,
    If,
    Else,
    For,
    In,
    Of,
    NotIn,
    Starts,
    Ends,
    With,
    Is,
    Numeric,
    To,
    SelectorAny,
    SelectorAll,
    SelectorFilter,
    SelectorHas,
    SelectorTake,
    SelectorDrop,
    SelectorCount,
    SelectorChoose,
    SelectorDraw,
    SelectorShuffle,
    SelectorReverse,
    SelectorSum,
    SelectorAverage,
    SelectorSelect,
    SelectorContains,
    SelectorSort,
    Dot,
    Comma,
    Semicolon,
    LeftParen,
    RightParen,
    LeftBrace,
    RightBrace,
    LeftBracket,
    RightBracket,
    Colon,
    Underscore,
    OperatorImplication,
    ProjectionArrow,
    OperatorOr,
    OperatorXor,
    OperatorAnd,
    OperatorCollectionUnion,
    OperatorCollectionIntersect,
    OperatorEqual,
    OperatorNotEqual,
    OperatorLess,
    OperatorGreater,
    OperatorLessOrEqual,
    OperatorGreaterOrEqual,
    OperatorPlus,
    OperatorMinus,
    OperatorMultiply,
    OperatorDivide,
    OperatorIntegerDivide,
    OperatorModulo,
    OperatorRemainder,
    OperatorPower,
    SuperscriptInteger,
    OperatorNot
}

// Text is the token's normalized value, such as a decoded Text literal or `*` for `×`. Offsets index the lexed source:
// [FullStart, Start) is the leading trivia (inline whitespace, comments and a leading BOM) and [Start, End) the token's
// own spelling, so the tokens of a source, ending with EndOfFile, cover it without gaps. A tree keeps every token, so the
// token stays small: the unit of a UnitNumber follows from its spelling.
internal readonly record struct GesToken(GesTokenKind Kind, string Text, int Line, int Column, int EndLine, int EndColumn, int FullStart = 0, int Start = 0, int End = 0)
{
    // A name written in backticks: its spelling is its value between two backticks. Only the `°` spelling of `degree` is
    // another identifier whose spelling differs from its value, and it is shorter.
    public bool IsQuotedName => Kind == GesTokenKind.Identifier && End - Start == Text.Length + 2;

    // A contextual word such as `from` or `where`: a plain identifier with this value. A name in backticks is never one.
    public bool IsWord(string word) => Kind == GesTokenKind.Identifier && string.Equals(Text, word, StringComparison.Ordinal) && !IsQuotedName;

    public override string ToString() => $"{Kind}('{Text}', {Line}:{Column}-{EndLine}:{EndColumn})";
}

internal sealed class GesLexer
{
    private readonly string _input;
    private readonly int _length;
    private int _index;
    private int _line = 1;
    private int _column = 1;
    private bool _previousWasCarriageReturn;
    private int _fullStart;
    private int _start;

    public GesLexer(string input)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        GesText.RequireValidUnicode(_input, nameof(input));
        _length = _input.Length;
        // A leading BOM is trivia of the first token and occupies no column.
        if (_length > 0 && _input[0] == '\uFEFF') _index = 1;
    }

    // Every token of a source, ending with EndOfFile; together they reproduce the source exactly.
    public static List<GesToken> Tokenize(string input)
    {
        var lexer = new GesLexer(input);
        var tokens = new List<GesToken>();
        GesToken token;
        do tokens.Add(token = lexer.ReadNextToken());
        while (token.Kind != GesTokenKind.EndOfFile);
        return tokens;
    }

    public GesToken ReadNextToken()
    {
        _fullStart = _tokenEnd;
        while (true)
        {
            SkipTriviaExceptNewLine();
            _start = _index;

            if (IsAtEnd) return Finish(new GesToken(GesTokenKind.EndOfFile, string.Empty, _line, _column, _line, _column));

            switch (Current)
            {
                // Inside parentheses and brackets a line break separates nothing and is leading trivia.
                case '\r' or '\n' when InGroup:
                {
                    var carriageReturn = Current == '\r';
                    Advance();
                    if (carriageReturn && !IsAtEnd && Current == '\n') Advance();
                    continue;
                }
                case '\r':
                {
                    var newlineLine = _line;
                    var newlineColumn = _column;
                    Advance();
                    if (!IsAtEnd && Current == '\n') Advance();

                    return Finish(new GesToken(GesTokenKind.NewLine, "\\n", newlineLine, newlineColumn, _line, _column));
                }
                case '\n':
                {
                    var newlineLine = _line;
                    var newlineColumn = _column;
                    Advance();
                    return Finish(new GesToken(GesTokenKind.NewLine, "\\n", newlineLine, newlineColumn, _line, _column));
                }
            }

            var startLine = _line;
            var startColumn = _column;
            var ch = Current;

            if (IsWordStart(ch)) return ReadWordLikeToken(startLine, startColumn);

            if (GesText.IsAsciiDigit(ch)) return ReadNumberLikeToken(startLine, startColumn);

            switch (ch)
            {
                case '\'':
                case '"': return ReadTextToken(startLine, startColumn);
                case ':' when GesText.IsAsciiUpper(Peek()): return ReadTypeToken(startLine, startColumn);
                case '@' when GesText.IsAsciiUpper(Peek()): return ReadHandleTypeToken(startLine, startColumn);
                case '@' when GesText.IsAsciiLower(Peek()): return ReadHandleMetaNameToken(startLine, startColumn);
                case ':' when GesText.IsAsciiLower(Peek()): return ReadSelectorToken(startLine, startColumn);
                case '#' when GesText.IsAsciiLower(Peek()): return ReadTagToken(startLine, startColumn);
                case '$' when GesText.IsAsciiLower(Peek()): return ReadConstantReferenceToken(startLine, startColumn);
                case '`': return ReadQuotedNameToken(startLine, startColumn);
                default: return ReadOperatorToken(startLine, startColumn);
            }
        }
    }

    private bool IsAtEnd => _index >= _length;

    private char Current => _input[_index];

    private char Peek(int offset = 1)
    {
        var idx = _index + offset;
        return idx >= _length ? '\0' : _input[idx];
    }

    private void Advance()
    {
        if (IsAtEnd) return;
        if (Current == '\r')
        {
            _line++;
            _column = 1;
            _previousWasCarriageReturn = true;
            _index++;
            return;
        }

        if (Current == '\n')
        {
            if (!_previousWasCarriageReturn) _line++;
            _column = 1;
            _previousWasCarriageReturn = false;
            _index++;
            return;
        }

        _previousWasCarriageReturn = false;
        _column++;
        _index += GesText.ScalarUtf16LengthAt(_input, _index);
    }

    private void ReadWordName()
    {
        while (!IsAtEnd && (IsWordLetter(Current) || GesText.IsAsciiDigit(Current))) Advance();
    }

    // Any other `_` stays behind the name, which makes the whole word illegal.
    private void ReadUpperNameSegments()
    {
        while (!IsAtEnd && Current == '_' && GesText.IsAsciiUpper(Peek()))
        {
            Advance();
            ReadWordName();
        }
    }

    private void ReadDigits()
    {
        while (!IsAtEnd && GesText.IsAsciiDigit(Current)) Advance();
    }

    private GesToken CreateToken(GesTokenKind kind, string text, int startLine, int startColumn) => Finish(new(kind, text, startLine, startColumn, _line, _column));

    // Attaches the source offsets; the next token's leading trivia starts where this token ends.
    // Open groups: `(` and `[` make line breaks trivia, `{` makes them statement separators again
    // (specs/Language.md#lexical-rules). A closer also ends the unclosed groups inside it, but never one outside the
    // innermost open block, so an unclosed `(` cannot swallow the line breaks after its block.
    private readonly List<char> _groups = [];

    private bool InGroup => _groups.Count > 0 && _groups[^1] != '{';

    private void Track(GesTokenKind kind)
    {
        switch (kind)
        {
            case GesTokenKind.LeftParen: _groups.Add('('); break;
            case GesTokenKind.LeftBracket: _groups.Add('['); break;
            case GesTokenKind.LeftBrace: _groups.Add('{'); break;
            case GesTokenKind.RightParen: Close('('); break;
            case GesTokenKind.RightBracket: Close('['); break;
            case GesTokenKind.RightBrace: Close('{'); break;
        }
    }

    private void Close(char opener)
    {
        for (var index = _groups.Count - 1; index >= 0; index--)
        {
            if (_groups[index] == opener)
            {
                _groups.RemoveRange(index, _groups.Count - index);
                return;
            }

            if (_groups[index] == '{') return;
        }
    }

    private GesToken Finish(GesToken token)
    {
        Track(token.Kind);
        _tokenEnd = _index;
        return token with { FullStart = _fullStart, Start = _start, End = _index };
    }

    private int _tokenEnd;

    private GesToken CreateWordToken(int start, int length, int line, int column, int endLine, int endColumn)
    {
        // Keywords reuse their constant spelling, so only identifiers and messages allocate text.
        var (kind, text) = _input.AsSpan(start, length) switch
        {
            "on" => (GesTokenKind.On, "on"),
            "record" => (GesTokenKind.Record, "record"),
            "predicate" => (GesTokenKind.Predicate, "predicate"),
            "function" => (GesTokenKind.Function, "function"),
            "emit" => (GesTokenKind.Emit, "emit"),
            "publish" => (GesTokenKind.Publish, "publish"),
            "cancel" => (GesTokenKind.Cancel, "cancel"),
            "transaction" => (GesTokenKind.Transaction, "transaction"),
            "matching" => (GesTokenKind.Matching, "matching"),
            "without" => (GesTokenKind.Without, "without"),
            "let" => (GesTokenKind.Let, "let"),
            "as" => (GesTokenKind.As, "as"),
            "be" => (GesTokenKind.Be, "be"),
            "when" => (GesTokenKind.When, "when"),
            "otherwise" => (GesTokenKind.Otherwise, "otherwise"),
            "has" => (GesTokenKind.Has, "has"),
            "parse" => (GesTokenKind.KeywordParse, "parse"),
            "empty" => (GesTokenKind.Empty, "empty"),
            "if" => (GesTokenKind.If, "if"),
            "else" => (GesTokenKind.Else, "else"),
            "for" => (GesTokenKind.For, "for"),
            "in" => (GesTokenKind.In, "in"),
            "of" => (GesTokenKind.Of, "of"),
            "starts" => (GesTokenKind.Starts, "starts"),
            "ends" => (GesTokenKind.Ends, "ends"),
            "with" => (GesTokenKind.With, "with"),
            "is" => (GesTokenKind.Is, "is"),
            "numeric" => (GesTokenKind.Numeric, "numeric"),
            "or" => (GesTokenKind.OperatorOr, "or"),
            "xor" => (GesTokenKind.OperatorXor, "xor"),
            "and" => (GesTokenKind.OperatorAnd, "and"),
            "div" => (GesTokenKind.OperatorIntegerDivide, "div"),
            "mod" => (GesTokenKind.OperatorModulo, "mod"),
            "rem" => (GesTokenKind.OperatorRemainder, "rem"),
            "not" => (GesTokenKind.OperatorNot, "not"),
            "to" => (GesTokenKind.To, "to"),
            "true" => (GesTokenKind.True, "true"),
            "false" => (GesTokenKind.False, "false"),
            "nothing" => (GesTokenKind.Nothing, "nothing"),
            "pi" => (GesTokenKind.MathConstantPi, "pi"),
            "e" => (GesTokenKind.MathConstantE, "e"),
            "tau" => (GesTokenKind.MathConstantTau, "tau"),
            "infinity" => (GesTokenKind.MathConstantInfinity, "infinity"),
            "abs" => (GesTokenKind.IntrinsicAbs, "abs"),
            "ln" => (GesTokenKind.IntrinsicLn, "ln"),
            "exp" => (GesTokenKind.IntrinsicExp, "exp"),
            "sqrt" => (GesTokenKind.IntrinsicSqrt, "sqrt"),
            "cbrt" => (GesTokenKind.IntrinsicCbrt, "cbrt"),
            "chance" => (GesTokenKind.IntrinsicChance, "chance"),
            "floor" => (GesTokenKind.IntrinsicFloor, "floor"),
            "ceil" => (GesTokenKind.IntrinsicCeil, "ceil"),
            "truncate" => (GesTokenKind.IntrinsicTruncate, "truncate"),
            "rad" => (GesTokenKind.IntrinsicRad, "rad"),
            "deg" => (GesTokenKind.IntrinsicDeg, "deg"),
            "wrap" => (GesTokenKind.IntrinsicWrap, "wrap"),
            "round" => (GesTokenKind.IntrinsicRound, "round"),
            "sin" => (GesTokenKind.IntrinsicSin, "sin"),
            "cos" => (GesTokenKind.IntrinsicCos, "cos"),
            "tan" => (GesTokenKind.IntrinsicTan, "tan"),
            "asin" => (GesTokenKind.IntrinsicAsin, "asin"),
            "acos" => (GesTokenKind.IntrinsicAcos, "acos"),
            "atan" => (GesTokenKind.IntrinsicAtan, "atan"),
            "atan2" => (GesTokenKind.IntrinsicAtan2, "atan2"),
            "hypot" => (GesTokenKind.IntrinsicHypot, "hypot"),
            "distance" => (GesTokenKind.IntrinsicDistance, "distance"),
            "squared" => (GesTokenKind.IntrinsicSquared, "squared"),
            "length" => (GesTokenKind.IntrinsicLength, "length"),
            "normalize" => (GesTokenKind.IntrinsicNormalize, "normalize"),
            "dot" => (GesTokenKind.IntrinsicDot, "dot"),
            "cross" => (GesTokenKind.IntrinsicCross, "cross"),
            "angle" => (GesTokenKind.IntrinsicAngle, "angle"),
            "random" => (GesTokenKind.KeywordRandom, "random"),
            "series" => (GesTokenKind.Series, "series"),
            "fibonacci" => (GesTokenKind.Fibonacci, "fibonacci"),
            "factorial" => (GesTokenKind.Factorial, "factorial"),
            "clamp" => (GesTokenKind.Clamp, "clamp"),
            "min" => (GesTokenKind.Min, "min"),
            "max" => (GesTokenKind.Max, "max"),
            "zip" => (GesTokenKind.Zip, "zip"),
            "roll" => (GesTokenKind.Roll, "roll"),
            "default" => (GesTokenKind.Default, "default"),
            "module" => (GesTokenKind.Module, "module"),
            "constant" => (GesTokenKind.Constant, "constant"),
            _ => (GesText.IsAsciiUpper(_input[start]) ? GesTokenKind.Message : GesTokenKind.Identifier, null)
        };
        return Finish(new GesToken(kind, text ?? _input[start..(start + length)], line, column, endLine, endColumn));
    }

    private GesToken ReadWordLikeToken(int line, int column)
    {
        var start = _index;
        var first = Current;
        ReadWordName();
        if (GesText.IsAsciiUpper(first)) ReadUpperNameSegments();
        if (GesText.IsAsciiLower(first) && !IsAtEnd && Current == '_')
        {
            Advance();
            if (!ReadValidIdentifierSuffix())
            {
                while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();

                return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
            }

            if (IsAtEnd || (!StartsAttachedIllegalOperatorSequence() && IsValidWordBoundary(Current))) return CreateToken(GesTokenKind.Identifier, _input[start.._index], line, column);
        }
        if (IsAtEnd || (!StartsAttachedIllegalOperatorSequence() && IsValidWordBoundary(Current))) return CreateWordToken(start, _index - start, line, column, _line, _column);
        while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();

        return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    // A name in backticks, such as `length` in backticks, is an identifier whose value is the inner name: a lower name,
    // which may be any keyword word, optionally with a binding's derivation suffix (specs/Language.md#lexical-rules).
    // Other content up to the closing backtick on the same line is one illegal token; an unclosed backtick alone is one.
    private GesToken ReadQuotedNameToken(int line, int column)
    {
        var start = _index;
        var close = start + 1;
        while (close < _length && _input[close] is not ('`' or '\r' or '\n')) close++;
        if (close >= _length || _input[close] != '`')
        {
            Advance();
            return CreateToken(GesTokenKind.Illegal, "`", line, column);
        }

        while (_index <= close) Advance();
        var name = _input.Substring(start + 1, close - start - 1);
        return IsQuotableName(name)
            ? CreateToken(GesTokenKind.Identifier, name, line, column)
            : CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    // A lowercase ASCII letter, then ASCII letters or digits, then optionally `_0` or `_` with digits without a leading zero.
    private static bool IsQuotableName(string name)
    {
        if (name.Length == 0 || !GesText.IsAsciiLower(name[0])) return false;
        var index = 1;
        while (index < name.Length && (GesText.IsAsciiLetter(name[index]) || GesText.IsAsciiDigit(name[index]))) index++;
        if (index == name.Length) return true;
        if (name[index++] != '_' || index == name.Length) return false;
        if (name[index] == '0') return index + 1 == name.Length;
        for (; index < name.Length; index++)
            if (!GesText.IsAsciiDigit(name[index])) return false;
        return true;
    }

    private bool ReadValidIdentifierSuffix()
    {
        if (IsAtEnd || !GesText.IsAsciiDigit(Current)) return false;

        if (Current == '0')
        {
            Advance();
            return IsAtEnd || !GesText.IsAsciiDigit(Current);
        }

        ReadDigits();
        return true;
    }

    private GesToken ReadSelectorToken(int line, int column)
    {
        var start = _index;
        Advance();
        var selectorStart = _index;
        ReadWordName();
        var selectorLength = _index - selectorStart;

        if (IsAtEnd || (!StartsAttachedIllegalOperatorSequence() && IsValidWordBoundary(Current)))
        {
            var (kind, text) = _input.AsSpan(selectorStart, selectorLength) switch
            {
                "any" => (GesTokenKind.SelectorAny, ":any"),
                "all" => (GesTokenKind.SelectorAll, ":all"),
                "filter" => (GesTokenKind.SelectorFilter, ":filter"),
                "has" => (GesTokenKind.SelectorHas, ":has"),
                "take" => (GesTokenKind.SelectorTake, ":take"),
                "drop" => (GesTokenKind.SelectorDrop, ":drop"),
                "count" => (GesTokenKind.SelectorCount, ":count"),
                "choose" => (GesTokenKind.SelectorChoose, ":choose"),
                "draw" => (GesTokenKind.SelectorDraw, ":draw"),
                "shuffle" => (GesTokenKind.SelectorShuffle, ":shuffle"),
                "reverse" => (GesTokenKind.SelectorReverse, ":reverse"),
                "sum" => (GesTokenKind.SelectorSum, ":sum"),
                "average" => (GesTokenKind.SelectorAverage, ":average"),
                "select" => (GesTokenKind.SelectorSelect, ":select"),
                "contains" => (GesTokenKind.SelectorContains, ":contains"),
                "sort" => (GesTokenKind.SelectorSort, ":sort"),
                _ => (GesTokenKind.Selector, null)
            };
            return CreateToken(kind, text ?? _input[start.._index], line, column);
        }

        while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();

        return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    private GesToken ReadTagToken(int line, int column)
    {
        var start = _index;
        Advance();
        var tagStart = _index;
        ReadWordName();

        if (_index == tagStart) return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);

        if (IsAtEnd || (!StartsAttachedIllegalOperatorSequence() && IsValidWordBoundary(Current)))
            return CreateToken(GesTokenKind.Tag, _input[start.._index], line, column);

        while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();

        return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    private GesToken ReadTypeToken(int line, int column)
    {
        var start = _index;
        Advance();
        ReadWordName();
        ReadUpperNameSegments();
        if (IsAtEnd || (!StartsAttachedIllegalOperatorSequence() && IsValidWordBoundary(Current)))
            return CreateToken(GesTokenKind.TypeName, _input[start.._index], line, column);
        while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();
        return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    // `@Name` with an attached `~` for a handle type with a version.
    // `@word`: a handle meta member such as `@id`; the word reads like an identifier.
    private GesToken ReadHandleMetaNameToken(int line, int column)
    {
        var start = _index;
        Advance();
        ReadWordName();
        if (IsAtEnd || (!StartsAttachedIllegalOperatorSequence() && IsValidWordBoundary(Current)))
            return CreateToken(GesTokenKind.HandleMetaName, _input[start.._index], line, column);
        while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();
        return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    private GesToken ReadHandleTypeToken(int line, int column)
    {
        var start = _index;
        Advance();
        ReadWordName();
        ReadUpperNameSegments();
        var projectionEnd = GesText.HandleProjectionEnd(_input, _index);
        while (_index < projectionEnd) Advance();
        if (!IsAtEnd && Current == '~') Advance();
        if (IsAtEnd || (!StartsAttachedIllegalOperatorSequence() && IsValidWordBoundary(Current)))
            return CreateToken(GesTokenKind.HandleTypeName, _input[start.._index], line, column);
        while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();
        return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    private GesToken ReadConstantReferenceToken(int line, int column)
    {
        var start = _index;
        Advance();
        ReadWordName();
        if (IsAtEnd || (!StartsAttachedIllegalOperatorSequence() && IsValidWordBoundary(Current)))
            return CreateToken(GesTokenKind.ConstantReference, _input[start.._index], line, column);
        while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();
        return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    private GesToken ReadNumberLikeToken(int line, int column)
    {
        var start = _index;
        if (Current == '0' && Peek() == 'x') return ReadHexadecimalToken(start, line, column);
        ReadNumberDigits();
        if (!IsAtEnd && Current == '.' && GesText.IsAsciiDigit(Peek()))
        {
            Advance();
            ReadNumberDigits();
        }

        var text = _input[start.._index];
        if (!IsAtEnd && Current == '%')
        {
            Advance();
            text = _input[start..(_index - 1)];
            if (IsAtEnd || IsValidNumberBoundary(Current)) return CreateToken(GesTokenKind.Percentage, text, line, column);
            while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();

            return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
        }

        // The longest unit spelling directly followed by a boundary forms one quantity literal, so `10m/s` is a speed
        // and `10m / s` a division. The token text keeps the spelling, whose decoding applies prefix scaling.
        if (!IsAtEnd && MayStartUnitSuffix(Current))
            foreach (var suffix in GesQuantityUnits.Suffixes)
            {
                var length = suffix.Text.Length;
                var next = _index + length;
                if (next > _length || string.CompareOrdinal(_input, _index, suffix.Text, 0, length) != 0 || next < _length && !IsValidUnitBoundary(_input[next])) continue;
                for (var i = 0; i < length; i++) Advance();
                return CreateToken(GesTokenKind.UnitNumber, _input[start.._index], line, column);
            }

        // An ambiguous data spelling such as `5KB` is one illegal word, which the parser reports with its hint.
        if (!IsAtEnd && Current is 'K' or 'k' && GesQuantityUnits.AmbiguousSpellingAt(_input, _index, _length) is { } ambiguous &&
            (_index + ambiguous.Length == _length || IsValidUnitBoundary(_input[_index + ambiguous.Length])))
        {
            for (var i = 0; i < ambiguous.Length; i++) Advance();
            return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
        }

        if (!IsAtEnd && Current == '\u00B0')
        {
            while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();

            return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
        }

        if (!IsAtEnd && GesText.IsAsciiLetter(Current)) return CreateToken(GesTokenKind.Float, text, line, column);

        if (IsAtEnd || IsValidNumberBoundary(Current)) return CreateToken(GesTokenKind.Float, text, line, column);
        while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();

        return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    // A hexadecimal integer such as `0xff_88_00` is a number token without unit or percentage; missing digits, other
    // attached characters and values above Int64.MaxValue make the whole word illegal.
    private GesToken ReadHexadecimalToken(int start, int line, int column)
    {
        Advance();
        Advance();
        while (!IsAtEnd && (GesNumberLiteral.HexDigit(Current) >= 0 || Current == '_' && GesNumberLiteral.HexDigit(Peek()) >= 0)) Advance();
        if ((IsAtEnd || GesText.IsTokenWhitespace(Current) || IsStructuralBoundary(Current)) && GesNumberLiteral.Read(_input, start, _index - start).IsValid)
            return CreateToken(GesTokenKind.Float, _input[start.._index], line, column);
        while (!IsAtEnd && !GesText.IsTokenWhitespace(Current)) Advance();
        return CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column);
    }

    private void ReadNumberDigits()
    {
        while (!IsAtEnd)
        {
            if (GesText.IsAsciiDigit(Current))
            {
                Advance();
                continue;
            }

            if (Current == '_' && GesText.IsAsciiDigit(Peek()))
            {
                Advance();
                continue;
            }

            break;
        }
    }

    private GesToken ReadTextToken(int line, int column)
    {
        var start = _index;
        var end = _index;
        var text = GesTextLiteralReader.Read(_input, ref end);
        while (_index < end) Advance();
        return text is null
            ? CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column)
            : CreateToken(GesTokenKind.Text, text, line, column);
    }

    private GesToken ReadOperatorToken(int line, int column)
    {
        var ch = Current;
        var next = Peek();
        var start = _index;
        Advance();
        switch (ch)
        {
            case '<' when next == '>': Advance(); return CreateToken(GesTokenKind.OperatorNotEqual, "<>", line, column);
            case '<' when next == '=': Advance(); return CreateToken(GesTokenKind.OperatorLessOrEqual, "<=", line, column);
            case '>' when next == '=': Advance(); return CreateToken(GesTokenKind.OperatorGreaterOrEqual, ">=", line, column);
            case '-' when next == '>': Advance(); return CreateToken(GesTokenKind.OperatorImplication, "->", line, column);
            case '=' when next == '>': Advance(); return CreateToken(GesTokenKind.ProjectionArrow, "=>", line, column);
            default:
                return ch switch
                {
                    '.' => CreateToken(GesTokenKind.Dot, ".", line, column),
                    ',' => CreateToken(GesTokenKind.Comma, ",", line, column),
                    ';' => CreateToken(GesTokenKind.Semicolon, ";", line, column),
                    '(' => CreateToken(GesTokenKind.LeftParen, "(", line, column),
                    ')' => CreateToken(GesTokenKind.RightParen, ")", line, column),
                    '{' => CreateToken(GesTokenKind.LeftBrace, "{", line, column),
                    '}' => CreateToken(GesTokenKind.RightBrace, "}", line, column),
                    '[' => CreateToken(GesTokenKind.LeftBracket, "[", line, column),
                    ']' => CreateToken(GesTokenKind.RightBracket, "]", line, column),
                    ':' => CreateToken(GesTokenKind.Colon, ":", line, column),
                    '_' => CreateToken(GesTokenKind.Underscore, "_", line, column),
                    '=' => CreateToken(GesTokenKind.OperatorEqual, "=", line, column),
                    '<' => CreateToken(GesTokenKind.OperatorLess, "<", line, column),
                    '>' => CreateToken(GesTokenKind.OperatorGreater, ">", line, column),
                    '|' => CreateToken(GesTokenKind.OperatorCollectionUnion, "|", line, column),
                    '^' => CreateToken(GesTokenKind.OperatorPower, "^", line, column),
                    '&' => CreateToken(GesTokenKind.OperatorCollectionIntersect, "&", line, column),
                    '+' => CreateToken(GesTokenKind.OperatorPlus, "+", line, column),
                    '-' => CreateToken(GesTokenKind.OperatorMinus, "-", line, column),
                    '*' => CreateToken(GesTokenKind.OperatorMultiply, "*", line, column),
                    '/' => CreateToken(GesTokenKind.OperatorDivide, "/", line, column),
                    '\u00B7' => CreateToken(GesTokenKind.OperatorMultiply, "*", line, column),
                    '\u00D7' => CreateToken(GesTokenKind.OperatorMultiply, "*", line, column),
                    '\u00F7' => CreateToken(GesTokenKind.OperatorDivide, "/", line, column),
                    '\u2212' => CreateToken(GesTokenKind.OperatorMinus, "-", line, column),
                    '\u221E' => CreateToken(GesTokenKind.MathConstantInfinity, "infinity", line, column),
                    '\u03C0' => CreateToken(GesTokenKind.MathConstantPi, "pi", line, column),
                    '\u220F' => CreateToken(GesTokenKind.MathConstantPi, "pi", line, column),
                    '\u2107' => CreateToken(GesTokenKind.MathConstantE, "e", line, column),
                    '\u03C4' => CreateToken(GesTokenKind.MathConstantTau, "tau", line, column),
                    '\u221A' => CreateToken(GesTokenKind.IntrinsicSqrt, "sqrt", line, column),
                    '\u221B' => CreateToken(GesTokenKind.IntrinsicCbrt, "cbrt", line, column),
                    '\u00B0' => CreateToken(GesTokenKind.Identifier, "degree", line, column),
                    '\u03A9' => CreateToken(GesTokenKind.Identifier, "ohm", line, column),
                    '\u2126' => CreateToken(GesTokenKind.Identifier, "ohm", line, column),
                    '\u2227' => CreateToken(GesTokenKind.OperatorAnd, "\u2227", line, column),
                    '\u2228' => CreateToken(GesTokenKind.OperatorOr, "\u2228", line, column),
                    '\u2208' => CreateToken(GesTokenKind.In, "in", line, column),
                    '\u2209' => CreateToken(GesTokenKind.NotIn, "not in", line, column),
                    '\u2295' => CreateToken(GesTokenKind.OperatorXor, "xor", line, column),
                    '\u22C5' => CreateToken(GesTokenKind.OperatorMultiply, "*", line, column),
                    '\u2264' => CreateToken(GesTokenKind.OperatorLessOrEqual, "<=", line, column),
                    '\u2265' => CreateToken(GesTokenKind.OperatorGreaterOrEqual, ">=", line, column),
                    '\u00AC' => CreateToken(GesTokenKind.OperatorNot, "!", line, column),
                    '\u2260' => CreateToken(GesTokenKind.OperatorNotEqual, "<>", line, column),
                    '\u2248' => CreateToken(GesTokenKind.Illegal, "\u2248", line, column),
                    '\u2245' => CreateToken(GesTokenKind.Illegal, "\u2245", line, column),
                    '\u2192' => CreateToken(GesTokenKind.OperatorImplication, "->", line, column),
                    '\u21D2' => CreateToken(GesTokenKind.OperatorImplication, "->", line, column),
                    '\u21A6' => CreateToken(GesTokenKind.ProjectionArrow, "=>", line, column),
                    '\u00B2' => CreateToken(GesTokenKind.SuperscriptInteger, "2", line, column),
                    '\u00B3' => CreateToken(GesTokenKind.SuperscriptInteger, "3", line, column),
                    '%' => CreateToken(GesTokenKind.Illegal, "%", line, column),
                    '!' => CreateToken(GesTokenKind.OperatorNot, "!", line, column),
                    '~' => CreateToken(GesTokenKind.OperatorNot, "~", line, column),
                    // Only an unknown scalar allocates its spelling.
                    _ => CreateToken(GesTokenKind.Illegal, _input[start.._index], line, column)
                };
        }
    }

    private void SkipTriviaExceptNewLine()
    {
        while (!IsAtEnd)
        {
            if (GesText.IsInlineWhitespace(Current))
            {
                Advance();
                continue;
            }

            if (Current == '/' && Peek() == '/')
            {
                Advance();
                Advance();
                while (!IsAtEnd && Current is not '\n' and not '\r') Advance();

                continue;
            }

            break;
        }
    }

    private static bool IsValidWordBoundary(char ch) => GesText.IsTokenWhitespace(ch) || IsStructuralBoundary(ch);

    private bool IsValidNumberBoundary(char ch) => GesText.IsTokenWhitespace(ch) || IsStructuralBoundary(ch) || (ch == 'd' && GesText.IsAsciiDigit(Peek()));

    // Only these characters start a unit spelling, so unitless numbers skip the suffix table. A native test keeps the
    // set in step with GesQuantityUnits.Suffixes.
    internal static bool MayStartUnitSuffix(char ch) =>
        ch is 'm' or 's' or 'd' or 'k' or 'c' or 't' or 'h' or 'o' or 'b' or 'e' or 'l' or 'n' or 'p' or 'r' or 'u' or 'M' or 'W' or 'H' or 'N' or 'J' or 'V' or 'A' or
            'K' or 'P' or 'C' or 'B' or 'F' or 'G' or 'L' or 'S' or 'T' or '/' or '\u00B0' or '\u00B5' or '\u03A9' or '\u03BC' or '\u2126';

    private static bool IsValidUnitBoundary(char ch) => ch == '\0' || GesText.IsTokenWhitespace(ch) || IsStructuralBoundary(ch);

    private static bool IsWordStart(char ch) => GesText.IsAsciiLetter(ch);

    private static bool IsWordLetter(char ch) => GesText.IsAsciiLetter(ch);

    private static bool IsStructuralBoundary(char ch)
        => ch is '(' or ')' or '{' or '}' or '[' or ']' or ',' or ';' or '.' or ':' or '#' or '+' or '-' or '*' or '/' or '!' or '~' or '&' or '|' or '^' or '=' or '<' or '>' or
            '\u00B7' or '\u00D7' or '\u00F7' or '\u2212' or '\u221E' or '\u220F' or '\u2107' or '\u03C4' or '\u03C6' or '\u221A' or '\u221B' or '\u00B0' or '\u03A9' or '\u2126' or
            '\u2227' or '\u2228' or '\u2208' or '\u2209' or '\u2295' or '\u22C5' or
            '\u2264' or '\u2265' or '\u00AC' or '\u2260' or '\u2248' or '\u2245' or
            '\u2192' or '\u21D2' or '\u21A6' or '\u00B2' or '\u00B3';

    private bool StartsAttachedIllegalOperatorSequence()
    {
        if (IsAtEnd) return false;

        return Current switch
        {
            '&' when Peek() == '&' => true,
            '|' when Peek() == '|' => true,
            '^' when Peek() is '&' or '|' or '^' => true,
            _ => false
        };
    }
}
