// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using GameEventScript.Api;
using static GameEventScript.Syntax.GesTokenKind;

namespace GameEventScript.Syntax;

// Parses one source into its lossless syntax tree and reports its syntax errors. After an error, parsing resumes at the
// next declaration or statement, and the skipped tokens form an error node. The parser keeps of each expression only
// what the syntax rules test: its source nesting depth, its range for a nesting diagnostic, and a few literal shapes.
internal sealed partial class GesSyntaxParser
{
    private const int MaximumExpressionDepth = 32;
    private const int MaximumStatementDepth = 32;

    // A fragment may also hold statements outside a handler, as editor input does; the Compiler never parses fragments.
    // A single import is one that the host or a schema writes: an error in it ends the parsing, and the rest of the text is its error node.
    internal static GesSyntaxTree Parse(string text, bool fragment = false, bool singleImport = false)
    {
        _ = text ?? throw new ArgumentNullException(nameof(text));
        var parser = new GesSyntaxParser(new GesTokenReader(new GesLexer(text)), text.Length) { _fragment = fragment, _singleImport = singleImport };
        try
        {
            parser.ParseScript();
        }
        catch (NestingLimitException)
        {
            // The nesting limit ends parsing at once; the syntax errors found before it stay reported. The innermost
            // open statement or declaration and the rest of the source form one error node.
            var (depth, start) = parser._recoveryPoints[^1];
            parser._tree.DiscardTo(depth, start);
            parser._tree.StartNodeAt(start, GesSyntaxNodeKind.Error);
            while (!parser.Is(EndOfFile)) parser.Advance();
        }

        return parser.CompleteTree(text);
    }

    private readonly GesTokenReader _reader;
    private readonly GesSyntaxTreeBuilder _tree;
    private readonly List<GesSyntaxDiagnostic> _errors = [];
    // Where the open declarations and statements start; a failure turns the innermost one into an error node.
    private readonly List<(int Depth, GesSyntaxTreeBuilder.Checkpoint Start)> _recoveryPoints = [];
    private string _moduleName = string.Empty;
    private bool _fragment;
    private bool _singleImport;

    // Whether the parser is inside the body of a change request handler, where `accept` and `reject` are statements.
    private bool _inChangeRequest;

    // Whether the parser is inside the body of a function or a predicate, where `fail` also stands before a parenthesis or a choice.
    private bool _inFunction;
    private int _expressionNesting;
    private int _statementNesting;
    private int _delimiterDepth;
    // Whether the parser reads a bound, the default or the computed value of a record field.
    private bool _inFieldValue;

    // The contextual word that follows the value being read, which a line break may stand before when the value ends in a test.
    private string? _wordAfterValue;
    private int? _forSourceDepth;
    private int? _choiceConditionDepth;

    private GesSyntaxParser(GesTokenReader reader, int sourceLength)
    {
        _reader = reader;
        _tree = new GesSyntaxTreeBuilder(sourceLength);
    }

    private sealed class ParseException(string message, int line, int column, int endLine, int endColumn, string code = GesSyntaxDiagnostic.Syntax, string? symbol = null)
        : Exception($"{message} (line {line}, col {column})")
    {
        public int Line { get; } = line;
        public int Column { get; } = column;
        public int EndLine { get; } = endLine;
        public int EndColumn { get; } = endColumn;
        public string Code { get; } = code;
        public string? Symbol { get; } = symbol;

        public ParseException(string message, int line, int column) : this(message, line, column, line, column)
        {
        }

        // Every failure at an ambiguous data literal such as `5KB` reports it with its hint, whatever was expected there.
        public ParseException(string message, GesToken token) : this(message, token, AmbiguousUnitSpelling(token))
        {
        }

        private ParseException(string message, GesToken token, string? ambiguous)
            : this(ambiguous is null ? message : $"The unit '{ambiguous}' is ambiguous; write {GesQuantityUnits.AmbiguousSpellingHint(ambiguous)}.",
                token.Line, token.Column, token.EndLine, token.EndColumn, ambiguous is null ? GesSyntaxDiagnostic.Syntax : GesSyntaxDiagnostic.AmbiguousUnit, ambiguous)
        {
        }
    }

    // The ambiguous data spelling that ends an illegal number word such as `5KB`, or null.
    private static string? AmbiguousUnitSpelling(GesToken token)
    {
        if (token.Kind != Illegal || token.Text.Length == 0 || !GesText.IsAsciiDigit(token.Text[0])) return null;
        var text = token.Text;
        var index = 0;
        while (index < text.Length && (GesText.IsAsciiDigit(text[index]) || text[index] is '_' or '.')) index++;
        return GesQuantityUnits.AmbiguousSpellingAt(text, index, text.Length) is { } spelling && index + spelling.Length == text.Length ? spelling : null;
    }

    private sealed class NestingLimitException : Exception;

    // Literal shapes that syntax rules test: number literals before implicit multiplication, scalar literals in constants.
    private enum Shape : byte
    {
        None,
        Number,
        Numeric,
        Scalar,
        NegatedNumeric
    }

    // An expression as the parser keeps it: its source nesting depth, the tokens its range spans (-1 without a range)
    // and its literal shape.
    private readonly struct Expression(int depth, int start, int end, Shape shape)
    {
        internal int Depth { get; } = depth;

        internal int Start { get; } = start;

        internal int End { get; } = end;

        internal Shape Shape { get; } = shape;

        internal Expression Nested() => new(Depth + 1, Start, End, Shape);
    }

    // The index the current token takes in the tree once consumed, and the index of the previous one.
    private int CurrentIndex => _tree.TokenCount;

    private int PreviousIndex => _tree.TokenCount - 1;

    private GesToken TokenAt(int index) => index < _tree.TokenCount ? _tree.TokenAt(index) : Current;

    // A node with the given greatest child depth, ranging from `start` to the previous token.
    private Expression Node(int childDepth, int start, Shape shape = Shape.None) => Checked(new Expression(childDepth + 1, start, PreviousIndex, shape));

    // A node ranging from the start of `first` to the end of `last`, or without a range when either has none.
    private Expression Merged(int childDepth, Expression first, Expression? last = null)
    {
        var end = (last ?? first).End;
        return first.Start < 0 || end < 0 ? Checked(new Expression(childDepth + 1, -1, -1, Shape.None)) : Checked(new Expression(childDepth + 1, first.Start, end, Shape.None));
    }

    private Expression Leaf(int index, Shape shape = Shape.None) => new(1, index, index, shape);

    private Expression Checked(Expression expression)
    {
        if (expression.Depth > MaximumExpressionDepth)
        {
            if (expression.Start < 0) ThrowNestingLimit(Current, Current);
            ThrowNestingLimit(TokenAt(expression.Start), TokenAt(expression.End));
        }

        return expression;
    }

    private static int Deepest(int first, int second) => Math.Max(first, second);

    private static int Deepest(int first, int second, int third) => Math.Max(first, Math.Max(second, third));

    // Ends parsing at once, after the syntax errors already collected in this source.
    private void ThrowNestingLimit(GesToken start, GesToken end)
    {
        _errors.Add(new GesSyntaxDiagnostic(GesSyntaxDiagnostic.SourceNestingExceeded, "Source exceeds the portable expression or statement nesting limit.",
            start.Line, start.Column, end.EndLine, end.EndColumn, _moduleName));
        throw new NestingLimitException();
    }

    private void ThrowNestingLimitAtCurrent() => ThrowNestingLimit(Current, Current);

    // Closes the open nodes, attaches the tokens a failure left unread as an error node and ends with EndOfFile.
    private GesSyntaxTree CompleteTree(string text)
    {
        _tree.FinishTo(1);
        if (!Is(EndOfFile))
        {
            _tree.StartNode(GesSyntaxNodeKind.Error);
            while (!Is(EndOfFile)) Advance();
            _tree.FinishNode();
        }

        _tree.Token(Current);
        return _tree.Finish(text, _errors);
    }

    // Wraps everything parsed since the checkpoint into one node, for nodes whose kind is known only at their end.
    private T WrapNode<T>(GesSyntaxTreeBuilder.Checkpoint start, GesSyntaxNodeKind kind, T value)
    {
        _tree.StartNodeAt(start, kind);
        _tree.FinishNode();
        return value;
    }

    private T FinishNode<T>(T value)
    {
        _tree.FinishNode();
        return value;
    }

    // Completes an expression node with the expression's diagnostic range.
    private Expression FinishNode(Expression value)
    {
        _tree.FinishNode();
        _tree.SetLastRange(value.Start, value.End);
        return value;
    }

    private Expression WrapNode(GesSyntaxTreeBuilder.Checkpoint start, GesSyntaxNodeKind kind, Expression value)
    {
        _tree.StartNodeAt(start, kind);
        return FinishNode(value);
    }

    // Records the role of the token consumed last.
    private void Role(GesSyntaxRole role) => _tree.SetRole(PreviousIndex, role);

    // Recovery skips tokens until a synchronization point. The failed declaration or statement, from its start, and the
    // skipped tokens form one error node, whatever part of it was parsed before the failure.
    private bool RecoverInto(Func<bool> synchronize)
    {
        var (depth, start) = _recoveryPoints[^1];
        _tree.DiscardTo(depth, start);
        _tree.StartNodeAt(start, GesSyntaxNodeKind.Error);
        var result = synchronize();
        _tree.FinishNode();
        return result;
    }

    private void EnterRecoveryPoint() => _recoveryPoints.Add((_tree.Depth, _tree.Mark()));

    private void LeaveRecoveryPoint() => _recoveryPoints.RemoveAt(_recoveryPoints.Count - 1);

    private void ParseScript()
    {
        _tree.StartNode(GesSyntaxNodeKind.CompilationUnit);
        SkipStatementSeparators();
        EnterRecoveryPoint();
        try
        {
            ParseOptionalModuleDeclaration();
        }
        catch (ParseException ex)
        {
            AddParseError(ex);
            RecoverInto(() => { SynchronizeTopLevel(); return true; });
        }

        LeaveRecoveryPoint();

        SkipStatementSeparators();
        // Imports precede every declaration but the module; one after another declaration is reported as late.
        var importsAllowed = true;
        while (!Is(EndOfFile))
        {
            if (_fragment && !IsImportStart() && !Is(Constant) && !Is(Record) && !IsHandleDefinitionStart() && !IsExportStart() && !Is(Predicate) && !Is(Function) && !Is(Module) && !Is(On) && !Is(Illegal))
            {
                ParseFragmentStatement();
                importsAllowed = false;
                continue;
            }

            var declarationStart = Current;
            var isImport = IsWord("import");
            var isLateImport = isImport && !importsAllowed;
            importsAllowed = importsAllowed && (isImport || Is(Module));
            ParseException? failure = null;
            EnterRecoveryPoint();
            try
            {
                _tree.StartNode(isImport ? GesSyntaxNodeKind.ImportDeclaration : IsHandleDefinitionStart() ? GesSyntaxNodeKind.HandleDefinition : IsChangeRequestHandlerStart() ? GesSyntaxNodeKind.ChangeRequestHandler : IsExportStart() ? GesSyntaxNodeKind.FunctionDefinition : Current.Kind switch
                {
                    Constant => GesSyntaxNodeKind.ConstantDefinition,
                    Record => GesSyntaxNodeKind.RecordDefinition,
                    Predicate => GesSyntaxNodeKind.PredicateDefinition,
                    Function => GesSyntaxNodeKind.FunctionDefinition,
                    Module => GesSyntaxNodeKind.ModuleDeclaration,
                    Illegal => GesSyntaxNodeKind.Error,
                    _ => GesSyntaxNodeKind.EventHandler
                });
                if (Is(Illegal))
                {
                    var token = Advance();
                    throw new ParseException($"Illegal token '{token.Text}'", token);
                }

                if (Match(Module)) throw new ParseException("A module declaration must precede all other declarations and appear once.", Previous);
                if (isImport) failure = ParseImportDeclaration(isLateImport);
                else if (Match(Constant)) ParseConstantDefinition();
                else if (Match(Record)) ParseTypeDefinition();
                else if (IsHandleDefinitionStart()) ParseHandleDefinition();
                else if (IsExportStart()) ParseExportedFunction();
                else if (Match(Predicate) || Match(Function)) ParseCallableDefinition();
                else if (IsWord("export")) throw new ParseException("Only a function can be exported: export function name(...)", Current);
                else if (IsChangeRequestHandlerStart()) ParseChangeRequestHandler();
                else ParseEventHandler();
                if (failure is null)
                {
                    _tree.FinishNode();
                    RequireHandlerSeparatorOrEndOfFile();
                    SkipStatementSeparators();
                }
            }
            catch (ParseException ex)
            {
                failure = ex;
            }

            if (failure is not null)
            {
                AddParseError(failure);
                RecoverInto(() =>
                {
                    if (_singleImport)
                    {
                        while (!Is(EndOfFile)) Advance();
                        return true;
                    }

                    // A declaration that fails on its first token must still move on, or recovery would stop there again.
                    if (Current.Line == declarationStart.Line && Current.Column == declarationStart.Column) Advance();
                    SynchronizeTopLevel();
                    return true;
                });
            }

            LeaveRecoveryPoint();
        }
    }

    private void ParseFragmentStatement()
    {
        EnterRecoveryPoint();
        try
        {
            ParseStatement();
            RequireStatementSeparatorOrClosing(EndOfFile);
            SkipStatementSeparators();
        }
        catch (ParseException ex)
        {
            AddParseError(ex);
            RecoverInto(() => SynchronizeStatement(EndOfFile));
        }

        LeaveRecoveryPoint();
    }

    private void ParseOptionalModuleDeclaration()
    {
        if (!Is(Module)) return;
        _tree.StartNode(GesSyntaxNodeKind.ModuleDeclaration);
        Advance();

        SkipNewLines();
        ThrowIfIllegalToken();
        if (!Is(Identifier)) throw new ParseException($"Expected module name but found {Current.Kind}", Current);

        var builder = new StringBuilder(Advance().Text);
        while (Match(Dot))
        {
            if (!Is(Identifier)) throw new ParseException($"Expected module segment but found {Current.Kind}", Current);
            builder.Append('.').Append(Advance().Text);
        }

        _moduleName = builder.ToString();
        if (!GesText.IsModuleName(_moduleName)) throw new ParseException($"Invalid module identifier '{_moduleName}'", Previous);
        _tree.FinishNode();
    }

    // Whether an import certainly starts here: `import` with what it names on the same line. Only this form ends the recovery
    // of a declaration or stands in a fragment, where `import` may also be a name.
    private bool IsImportStart()
    {
        if (!IsWord("import")) return false;
        var next = _reader.Peek(1);
        return next.Kind is Message or TypeName or HandleTypeName || IsSelectorKind(next.Kind) || next.Kind == Identifier && !next.IsQuotedName || IsModuleSegment(next) && _reader.Peek(2).Kind == Dot;
    }

    // `import` of a module, of names or of messages with their direction (specs/Language.md#imports). It ends at the line, but for a
    // list, which goes on after a comma. Whether the words fit the names is for the Compiler to decide.
    // Its failures are results, not exceptions: a schema source can hold hundreds of thousands of broken imports, and each is parsed alone.
    private ParseException? ParseImportDeclaration(bool isLate)
    {
        AdvanceKeyword();
        if (isLate) return new ParseException("An import must follow the module declaration and precede all other declarations.", Previous);
        if (Is(Illegal)) return IllegalToken();
        if (IsImportDirection()) AdvanceKeyword();
        if (IsModuleSegment(Current))
        {
            if (ParseImportModule() is { } wrongModule) return wrongModule;
            return IsImportEnd() ? null : new ParseException($"Expected the end of the import but found {Current.Kind}. An import names one module, and a direction stands before message names.", Current);
        }

        if (ParseImportItem() is { } wrongItem) return wrongItem;
        while (Match(Comma))
        {
            SkipNewLines();
            if (ParseImportItem() is { } wrongNext) return wrongNext;
        }

        MatchWord("partial");
        if (MatchWord("leading"))
        {
            if (!Match(LeftParen)) return Missing(nameof(LeftParen));
            do
            {
                if (!IsArgumentLabelKind(Current.Kind)) return Missing("argument label");
                Advance();
                Role(GesSyntaxRole.Parameter);
            } while (Match(Comma));

            if (!Match(RightParen)) return Missing(nameof(RightParen));
        }

        if (MatchWord("by") && !MatchWord("name")) return new ParseException($"Expected 'name' after 'by' but found {Current.Kind}", Current);
        if (MatchWord("from") && ParseImportModule() is { } wrongOrigin) return wrongOrigin;
        return IsImportEnd() ? null : new ParseException($"Expected the end of the import but found {Current.Kind}. After the names stand 'partial', 'leading (...)', 'by name' and 'from', in this order.", Current);
    }

    // Behind an unclosed parenthesis of an earlier declaration line ends are no tokens, so the line decides too.
    private bool IsImportEnd() => Is(EndOfFile) || Is(NewLine) || Is(Semicolon) || Previous.EndLine < Current.Line;

    // `inbound` and `outbound` are directions only before a name with an uppercase letter or a sigil, so a module may be called that.
    private bool IsImportDirection()
        => (IsWord("inbound") || IsWord("outbound")) && (_reader.Peek(1).Kind is Message or TypeName or HandleTypeName || IsSelectorKind(_reader.Peek(1).Kind));

    private ParseException? ParseImportItem()
    {
        if (Is(Illegal)) return IllegalToken();
        if (Match(Message))
        {
            Role(GesSyntaxRole.MessageName);
            return null;
        }

        if (Match(TypeName, HandleTypeName)) return null;
        if (!IsSelectorKind(Current.Kind)) return new ParseException($"Expected a module, message, type, handle type or extension namespace but found {Current.Kind}", Current);
        var start = Advance();
        while (Match(Dot))
        {
            var dot = Previous;
            if (!IsExtensionFunctionNameKind(Current.Kind)) return Missing("extension function name");
            var segment = Advance();
            if (!IsContiguous(TokenAt(PreviousIndex - 2), dot) || !IsContiguous(dot, segment)) return new ParseException("Extension names must be contiguous: :namespace.name.", start);
        }

        return null;
    }

    private ParseException? ParseImportModule()
    {
        do
        {
            if (Is(Illegal)) return IllegalToken();
            if (!IsModuleSegment(Current)) return new ParseException($"Expected module segment but found {Current.Kind}", Current);
            Advance();
        } while (Match(Dot));

        return null;
    }

    private ParseException Missing(string expected) => Is(Illegal) ? IllegalToken() : new ParseException($"Expected {expected} but found {Current.Kind}", Current);

    private ParseException IllegalToken() => new($"Illegal token '{Current.Text}'", Current);

    // A segment of an imported module: any lowercase word, those of the language included, since schema sources have others.
    private static bool IsModuleSegment(GesToken token)
        => token.Text.Length > 0 && token.End - token.Start == token.Text.Length && GesText.IsAsciiLower(token.Text[0]) && GesText.IsModuleName(token.Text);

    private void ParseConstantDefinition()
    {
        var nameToken = Expect(ConstantReference);
        Expect(Be);
        SkipNewLines();
        var value = ParseUnaryExpression();
        if (value.Shape == Shape.None) throw new ParseException("Constant initializers must be scalar literals.", nameToken);
    }

    private void ParseTypeDefinition()
    {
        ParseTypeName();
        Expect(As);
        SkipNewLines();
        Expect(LeftBrace);
        SkipStatementSeparators();

        while (!Is(RightBrace))
        {
            ParseTypeFieldDefinition();
            if (Match(Comma))
            {
                SkipStatementSeparators();
                continue;
            }

            SkipStatementSeparators();
        }

        Expect(RightBrace);
    }

    // `handle @X of :R with id <key>` or `handle @X of :R keyed by @Root [with part <key>]` declares an internal handle type
    // (specs/Language.md#internal-stores).
    private bool IsHandleDefinitionStart() => IsWord("handle") && _reader.PeekSignificant(1).Kind == HandleTypeName;

    private void ParseHandleDefinition()
    {
        AdvanceKeyword();
        SkipNewLines();
        Expect(HandleTypeName);
        SkipNewLines();
        Expect(Of);
        SkipNewLines();
        ParseTypeName();
        SkipNewLines();
        if (MatchWord("keyed"))
        {
            ExpectWord("by");
            SkipNewLines();
            Expect(HandleTypeName);
            if (!IsHandleKeyClauseAhead("part")) return;
            SkipNewLines();
            Expect(With);
            ExpectWord("part");
            ParseHandleKeyType();
            return;
        }

        Expect(With);
        ExpectWord("id");
        ParseHandleKeyType();
    }

    private bool IsHandleKeyClauseAhead(string word) => _reader.PeekSignificant(0).Kind == With && _reader.PeekSignificant(1).IsWord(word);

    // `:Number integer between <integer> and <integer>` or `:Text max <whole number>`.
    private void ParseHandleKeyType()
    {
        SkipNewLines();
        var typeToken = Current;
        var typeName = ParseTypeName();
        SkipNewLines();
        if (typeName == "Text")
        {
            Expect(Max);
            Role(GesSyntaxRole.Keyword);
            ExpectHandleKeyBound(negative: false);
            return;
        }

        if (typeName != "Number") throw new ParseException("A handle key is ':Number integer between' or ':Text max'.", typeToken);
        ExpectWord("integer");
        ExpectWord("between");
        ExpectHandleKeyBound(negative: true);
        Expect(OperatorAnd);
        ExpectHandleKeyBound(negative: true);
    }

    private void ExpectHandleKeyBound(bool negative)
    {
        SkipNewLines();
        if (negative) Match(OperatorMinus);
        var bound = Current;
        if (bound.Kind != Float || !IsHandleKeyBound(bound.Text)) throw new ParseException("A handle key bound is a whole number.", bound);
        Advance();
    }

    internal static bool IsHandleKeyBound(string text)
    {
        if (text.Length is 0 or > 19 || (text[0] == '0' && text.Length > 1)) return false;
        foreach (var c in text)
        {
            if (c is < '0' or > '9') return false;
        }

        return true;
    }

    private void ParseTypeFieldDefinition()
    {
        _tree.StartNode(GesSyntaxNodeKind.RecordField);
        var startToken = Current;
        var isUnlabeledConstructorParameter = Match(Underscore);
        if (isUnlabeledConstructorParameter) SkipNewLines();

        ExpectFieldName();
        Role(isUnlabeledConstructorParameter ? GesSyntaxRole.UnlabeledField : GesSyntaxRole.Field);
        Expect(Colon);
        SkipNewLines();
        var typeName = ParseTypeName(allowHandle: true, allowUnion: true);
        var list = typeName == "List" && Match(LeftParen);
        var exact = list && ParseListElement();
        SkipNewLines();

        // On the next line, `clamped:` and `computed:` are the names of the next field.
        if (IsWord("clamped") && !IsArgumentLabelStart())
        {
            if (list) throw new ParseException("A List field with an element type is not clamped.", Current);
            AdvanceKeyword();
            ExpectWord("between");
            _inFieldValue = true;
            try
            {
                ParseEqualityExpression();
                Expect(OperatorAnd);
                ParseEqualityExpression();
            }
            finally { _inFieldValue = false; }
            SkipNewLines();
        }

        var defaultToken = Current;
        var hasDefault = Match(Default);
        if (hasDefault)
        {
            SkipNewLines();
            if (exact && Is(LeftBracket) && _reader.PeekSignificant(1).Kind == RightBracket)
                throw new ParseException("The default of a fixed List is its fill element, not an empty List.", defaultToken);
            _inFieldValue = true;
            try { ParseEqualityExpression(); }
            finally { _inFieldValue = false; }
            SkipNewLines();
        }

        var computed = !IsArgumentLabelStart() && MatchWord("computed");
        if (computed)
        {
            if (hasDefault) throw new ParseException("Computed record fields cannot have a default.", defaultToken);
            ExpectWord("by");
            _inFieldValue = true;
            try { ParseAssemblyOrExpression(); }
            finally { _inFieldValue = false; }
        }

        if (isUnlabeledConstructorParameter && computed) throw new ParseException("Computed record fields cannot be constructor parameters.", startToken);
        _tree.FinishNode();
    }

    // The element type of a record field's `:List(T)` and its optional bound, `max n` or `exactly n` with a positive whole n
    // of at most 12 digits. Returns whether the List is fixed.
    private bool ParseListElement()
    {
        SkipNewLines();
        ParseTypeName();
        SkipNewLines();
        Expect(RightParen);
        var exact = false;
        if (Match(Max)) Role(GesSyntaxRole.Keyword);
        else if (MatchWord("exactly")) exact = true;
        else return false;

        var bound = Current;
        if (bound.Kind != Float || !IsListBound(bound.Text)) throw new ParseException("A List bound is a positive whole number of at most 12 digits.", bound);
        Advance();
        return exact;
    }

    internal static bool IsListBound(string text)
    {
        if (text.Length is 0 or > 12 || text[0] == '0') return false;
        foreach (var c in text)
        {
            if (c is < '0' or > '9') return false;
        }

        return true;
    }

    // `export` is a word only before `function` at the top level (specs/Language.md#exported-functions).
    private bool IsExportStart() => IsWord("export") && _reader.PeekSignificant(1).Kind == Function;

    private void ParseExportedFunction()
    {
        AdvanceKeyword();
        SkipNewLines();
        Expect(Function);
        ParseCallableDefinition();
    }

    private void ParseCallableDefinition()
    {
        ExpectIdentifier();
        Role(GesSyntaxRole.Callable);
        ParseDefinitionParameters();
        _inFunction = true;
        try { ParseCallableBody(); }
        finally { _inFunction = false; }
    }

    private void ParseCallableBody()
    {
        if (_reader.PeekSignificant(0).Kind == LeftBrace)
        {
            SkipNewLines();
            _tree.StartNode(GesSyntaxNodeKind.Block);
            Advance();
            ParseStatementsUntil(RightBrace);
            Expect(RightBrace);
            _tree.FinishNode();
            return;
        }

        Expect(Be);
        SkipNewLines();
        ParseAssemblyOrExpression();
    }

    private void ParseDefinitionParameters()
    {
        _tree.StartNode(GesSyntaxNodeKind.ParameterList);
        Expect(LeftParen);
        if (!Is(RightParen))
        {
            ParseParameter();
            while (Match(Comma)) ParseParameter();
        }

        Expect(RightParen);
        _tree.FinishNode();
    }

    private void ParseParameter(bool allowDeclaredType = true)
    {
        _tree.StartNode(GesSyntaxNodeKind.Parameter);
        var unlabeled = Match(Underscore);
        if (unlabeled) SkipNewLines();
        ExpectIdentifier();
        Role(unlabeled ? GesSyntaxRole.UnlabeledParameter : GesSyntaxRole.Parameter);
        if (allowDeclaredType) ParseOptionalParameterDeclaredType();
        _tree.FinishNode();
    }

    private void ParseOptionalParameterDeclaredType()
    {
        SkipNewLines();
        if (!Match(As)) return;

        SkipNewLines();
        ParseTypeName(allowHandle: true, allowUnion: true);
        // `resolved` marks a handle parameter whose state must be current before the handler runs; the validator
        // restricts it to handler parameters of handle types.
        if (Current.IsWord("resolved")) AdvanceKeyword();
    }

    private void ParseEventHandler()
    {
        Expect(On);
        SkipNewLines();
        ParseEventHandlerMessageName();

        if (Is(As))
        {
            _tree.StartNode(GesSyntaxNodeKind.Parameter);
            Advance();
            SkipNewLines();
            ExpectIdentifier();
            Role(GesSyntaxRole.Parameter);
            _tree.FinishNode();
        }
        else if (Is(LeftParen))
        {
            _tree.StartNode(GesSyntaxNodeKind.ParameterList);
            Advance();
            if (!Is(RightParen))
            {
                ParseParameter();
                while (Match(Comma)) ParseParameter();
            }

            Expect(RightParen);
            _tree.FinishNode();
        }

        ParseOptionalHandlerTagFilters();

        SkipNewLines();
        _tree.StartNode(GesSyntaxNodeKind.Block);
        Expect(LeftBrace);
        ParseStatementsUntil(RightBrace);
        Expect(RightBrace);
        _tree.FinishNode();
    }

    // `on changeRequest(request) for @Type { ... }` declares a change request handler (specs/Language.md#change-requests).
    private bool IsChangeRequestHandlerStart() => Is(On) && _reader.PeekSignificant(1).IsWord("changeRequest");

    private void ParseChangeRequestHandler()
    {
        Expect(On);
        SkipNewLines();
        AdvanceKeyword();
        SkipNewLines();
        ParseDefinitionParameters();
        SkipNewLines();
        Expect(For);
        SkipNewLines();
        Expect(HandleTypeName);
        SkipNewLines();
        _tree.StartNode(GesSyntaxNodeKind.Block);
        Expect(LeftBrace);
        var outer = _inChangeRequest;
        _inChangeRequest = true;
        try
        {
            ParseStatementsUntil(RightBrace);
        }
        finally
        {
            _inChangeRequest = outer;
        }

        Expect(RightBrace);
        _tree.FinishNode();
    }

    // Inside a change request handler, `accept` and `reject [#detail]` at the start of a statement decide the request;
    // elsewhere, and when another token follows on the line, they remain names.
    private bool IsDecisionStatementStart() => IsDecision(Current, _reader.Peek(1).Kind);

    private bool IsDecision(GesToken word, GesTokenKind next)
        => _inChangeRequest && word.Kind == Identifier && word.Text is "accept" or "reject" &&
           (next is NewLine or Semicolon or RightBrace or EndOfFile || next == Tag && word.Text == "reject");

    private void ParseDecisionStatement()
    {
        var reject = Current.Text == "reject";
        AdvanceKeyword();
        if (reject && Is(Tag)) Advance();
    }

    // Inside a change request handler, `refuse` starts a statement when an operand follows it on its line, as a verb does:
    // `refuse <entry> [at <place>] [with #detail]` (specs/Language.md#change-requests). Elsewhere it remains a name.
    private bool IsRefusalStatementStart() => IsRefusal(Current, _reader.Peek(1).Kind);

    private bool IsRefusal(GesToken word, GesTokenKind next) => _inChangeRequest && word.Kind == Identifier && word.Text == "refuse" && IsVerbOperandStart(next);

    // The place names fields of the state from the handler's type on; each index is an expression.
    private void ParseRefusalStatement()
    {
        AdvanceKeyword();
        ParseExpressionBefore("at");
        if (MatchWord("at"))
        {
            SkipNewLines();
            do
            {
                Expect(Identifier);
                Role(GesSyntaxRole.Member);
                if (!Match(LeftBracket)) continue;
                SkipNewLines();
                ParseExpression();
                SkipNewLines();
                Expect(RightBracket);
            }
            while (Match(Dot));
        }

        if (!Match(With)) return;
        SkipNewLines();
        Expect(Tag);
    }

    // `return` is a word at the start of a statement and a name everywhere else; the validator restricts it to functions and
    // predicates (specs/Language.md#return).
    private bool IsReturnStatementStart() => IsWord("return");

    // The result starts on the line of its `return`; without one, the result is nothing.
    private void ParseReturnStatement()
    {
        AdvanceKeyword();
        if (Current.Kind is not (NewLine or Semicolon or RightBrace or EndOfFile or Else)) ParseExpression();
    }

    // `fail` is a word before a tag and otherwise a name outside functions and predicates; inside them, a name, a constant, a
    // parenthesis or a choice on its line makes it a word too (specs/Language.md#fail).
    private bool IsFailStart() => IsFail(Current, _reader.Peek(1));

    private bool IsFail(GesToken word, GesToken next)
        => word.IsWord("fail") && (next.Kind is Tag or ConstantReference ||
            next.Kind == Identifier && !(next.IsWord("then") || next.IsWord("between") || next.IsWord("where") || next.IsWord("from") || next.IsWord("at") || next.IsWord("named")) ||
            _inFunction && next.Kind is LeftParen or When);

    // As a statement, the tag and the details are whole expressions, so `fail #a when x otherwise #b` chooses the tag.
    private void ParseFailStatement()
    {
        AdvanceKeyword();
        ParseExpression();
        if (!Match(With)) return;
        SkipNewLines();
        ParseExpression();
    }

    // `try` is a word at the start of a statement before `let` or an operand on its line, and a name everywhere else.
    private bool IsTryStatementStart() => IsTry(Current, _reader.Peek(1).Kind);

    private static bool IsTry(GesToken word, GesTokenKind next)
        => word.IsWord("try") && (next is Let or Transaction or Emit or Publish || IsExtensionOperandKind(next) && next is not (LeftParen or LeftBracket or OperatorMinus or Has));

    // `try let x be E on failure [as reason[, details]] { … }` and `try E on failure … { … }` (specs/Language.md#try). A transaction
    // or a send is read here too, so that the validator can name what is wrong with it.
    private void ParseTryStatement()
    {
        AdvanceKeyword();
        if (Is(Let))
        {
            _tree.StartNode(GesSyntaxNodeKind.LetStatement);
            Advance();
            ParseLetStatement();
            _tree.FinishNode();
        }
        else if (Is(Transaction))
        {
            _tree.StartNode(GesSyntaxNodeKind.TransactionBlock);
            ParseTransactionBlockCore();
            _tree.FinishNode();
        }
        else if (Is(Emit) || Is(Publish))
        {
            _tree.StartNode(Is(Emit) ? GesSyntaxNodeKind.EmitStatement : GesSyntaxNodeKind.PublishStatement);
            Advance();
            ParsePublishStatement();
            _tree.FinishNode();
        }
        else ParseExpression();

        SkipNewLines();
        Expect(On);
        SkipNewLines();
        ExpectWord("failure");
        SkipNewLines();
        if (Match(As))
        {
            SkipNewLines();
            ExpectIdentifier();
            Role(GesSyntaxRole.FailureBinding);
            if (Match(Comma))
            {
                SkipNewLines();
                ExpectIdentifier();
                Role(GesSyntaxRole.FailureBinding);
            }

            SkipNewLines();
        }

        if (!Is(LeftBrace)) throw new ParseException($"Expected '{{' but found {Current.Kind}", Current);
        ParseStatementBody();
    }

    private void ParseEventHandlerMessageName()
    {
        ThrowIfIllegalToken();

        if (Is(Message) || Current.Kind == Identifier && GesText.IsSystemEndpointName(Current.Text))
        {
            Advance();
            Role(GesSyntaxRole.MessageName);
            return;
        }

        var token = Current;
        throw new ParseException($"Expected {Message} or system endpoint but found {token.Kind}", token);
    }

    private void ParseOptionalHandlerTagFilters()
    {
        while (true)
        {
            SkipNewLines();
            if (!Is(Matching) && !Is(Without)) return;

            _tree.StartNode(GesSyntaxNodeKind.HandlerTagFilter);
            Advance();
            do
            {
                SkipNewLines();
                Expect(Tag);
                SkipNewLines();
                while (Match(OperatorCollectionUnion))
                {
                    SkipNewLines();
                    Expect(Tag);
                    SkipNewLines();
                }
            }
            while (Match(Comma));

            _tree.FinishNode();
        }
    }

    private void ParseStatementsUntil(GesTokenKind closingKind)
    {
        SkipStatementSeparators();

        while (!Is(closingKind))
        {
            if (Is(EndOfFile))
            {
                var token = Current;
                AddParseError(new ParseException($"Expected '{closingKind}' before end of input", token.Line, token.Column));
                return;
            }

            EnterRecoveryPoint();
            try
            {
                ParseStatement();
                RequireStatementSeparatorOrClosing(closingKind);
            }
            catch (ParseException ex)
            {
                AddParseError(ex);
                if (!RecoverInto(() => SynchronizeStatement(closingKind)))
                {
                    LeaveRecoveryPoint();
                    return;
                }
            }

            LeaveRecoveryPoint();
        }
    }

    private void ParseStatement()
    {
        _tree.StartNode(IsWord("asm") ? GesSyntaxNodeKind.AssemblyBlock : IsDecisionStatementStart() ? GesSyntaxNodeKind.DecisionStatement :
            IsRefusalStatementStart() ? GesSyntaxNodeKind.RefusalStatement :
            IsReturnStatementStart() ? GesSyntaxNodeKind.ReturnStatement :
            IsFailStart() ? GesSyntaxNodeKind.FailStatement :
            IsTryStatementStart() ? GesSyntaxNodeKind.TryStatement :
            IsSeededRandomStatementStart() ? GesSyntaxNodeKind.SeededRandomStatement :
            IsVerbStatementStart() ? GesSyntaxNodeKind.VerbStatement : Current.Kind switch
            {
                Transaction => GesSyntaxNodeKind.TransactionBlock,
                Emit => GesSyntaxNodeKind.EmitStatement,
                Publish => GesSyntaxNodeKind.PublishStatement,
                Let => GesSyntaxNodeKind.LetStatement,
                If => GesSyntaxNodeKind.IfStatement,
                For => GesSyntaxNodeKind.ForStatement,
                _ => GesSyntaxNodeKind.ExpressionStatement
            });
        ParseStatementCore();
        _tree.FinishNode();
    }

    private void ParseStatementCore()
    {
        if (MatchWord("asm")) ParseAssemblyBlock(standalone: true);
        else if (IsDecisionStatementStart()) ParseDecisionStatement();
        else if (IsRefusalStatementStart()) ParseRefusalStatement();
        else if (IsReturnStatementStart()) ParseReturnStatement();
        else if (IsFailStart()) ParseFailStatement();
        else if (IsTryStatementStart()) ParseTryStatement();
        else if (IsSeededRandomStatementStart()) ParseSeededRandomStatement();
        else if (Match(Emit) || Match(Publish)) ParsePublishStatement();
        else if (Match(Let)) ParseLetStatement();
        else if (Match(If)) ParseIfStatement();
        else if (Match(For)) ParseForStatement();
        else if (Is(Transaction)) ParseTransactionBlockCore();
        else if (IsVerbStatementStart()) ParseVerbStatement();
        else ParseExpression();
    }

    // `transaction [overwrite] [keyed by EXPR] { … }`: the statements of one transaction (specs/Language.md#transactions).
    // The key expression ends at the block's `{`, which no expression form contains.
    private void ParseTransactionBlockCore()
    {
        Expect(Transaction);
        SkipNewLines();
        MatchWord("overwrite");
        SkipNewLines();
        if (MatchWord("keyed"))
        {
            ExpectWord("by");
            SkipNewLines();
            ParseExpression();
            SkipNewLines();
        }

        if (!Is(LeftBrace)) throw new ParseException($"Expected '{{' but found {Current.Kind}", Current);
        if (_statementNesting >= MaximumStatementDepth) ThrowNestingLimitAtCurrent();
        _statementNesting++;
        try
        {
            _tree.StartNode(GesSyntaxNodeKind.Block);
            Advance();
            ParseStatementsUntil(RightBrace);
            Expect(RightBrace);
            _tree.FinishNode();
        }
        finally { _statementNesting--; }
    }

    // The verbs of a transaction are contextual: a verb word starts a verb statement only when an operand follows it on the
    // same line, so a variable named like a verb still reads as an expression.
    private bool IsVerbStatementStart() => IsVerb(Current, _reader.Peek(1).Kind);

    private static bool IsVerb(GesToken word, GesTokenKind next) => word.Kind == Identifier && IsVerbWord(word.Text) && IsVerbOperandStart(next);

    // Whether the line break ahead ends an extension call without arguments: the next line starts a statement other than an
    // expression, a declaration or the next field of a record, which no argument and no operator starts.
    private bool IsLineBreakBeforeStatement()
    {
        if (!Is(NewLine)) return false;
        var offset = 1;
        while (_reader.Peek(offset).Kind == NewLine) offset++;
        var first = _reader.Peek(offset);
        var next = _reader.Peek(offset + 1).Kind;
        var significant = _reader.PeekSignificant(1).Kind;
        return first.Kind switch
        {
            Let or If or For or Emit or Publish or On or Constant or Record or Predicate or Function or Module => true,
            Transaction => significant != Colon,
            KeywordRandom => significant == With,
            _ => IsVerb(first, next) || IsDecision(first, next) || IsRefusal(first, next) || first.IsWord("asm") && significant == LeftBrace ||
                 first.IsWord("return") && significant != Colon || IsFail(first, _reader.Peek(offset + 1)) || IsTry(first, next) ||
                 first.IsWord("handle") && significant == HandleTypeName || first.IsWord("export") && significant == Function || IsRecordFieldAhead(first, significant)
        };
    }

    // Whether the line break ahead ends the test `is value`: the next line neither continues the test with `or less` or
    // `or more` nor its expression with an operator or whatever else may stand behind an expression, none of which starts a
    // statement (specs/Language.md#tests-at-the-end-of-a-line).
    private bool IsLineBreakAfterTest()
    {
        if (!Is(NewLine)) return false;
        var first = _reader.PeekSignificant(0);
        if (IsArgumentLabelKind(first.Kind) && _reader.PeekSignificant(1).Kind == Colon) return IsRecordFieldAhead(first, Colon);
        if (_wordAfterValue is { } word && first.IsWord(word)) return false;
        return first.Kind is not (OperatorOr or OperatorAnd or OperatorXor or OperatorEqual or OperatorNotEqual or OperatorImplication or
            OperatorCollectionUnion or OperatorCollectionIntersect or Zip or Default or GesTokenKind.Is or As or Has or In or NotIn or Starts or Ends or
            When or Comma or With or To);
    }

    // In the value of a record field, `name: :Type` on the next line is a field. A type name with a parenthesis is a type only for a
    // List or Quantity; elsewhere it builds the value of a labeled argument.
    private bool IsRecordFieldAhead(GesToken name, GesTokenKind next)
    {
        if (!_inFieldValue || !IsArgumentLabelKind(name.Kind) || next != Colon) return false;
        var type = _reader.PeekSignificant(2);
        return type.Kind == HandleTypeName || type.Kind == TypeName && (_reader.PeekSignificant(3).Kind != LeftParen || type.Text is ":List" or ":Quantity");
    }

    private static bool IsVerbOperandStart(GesTokenKind kind)
        => kind is HandleTypeName or Identifier or GesTokenKind.Float or UnitNumber or Percentage or Text or True or False or Nothing or Tag or TypeName or
            ConstantReference or OperatorMinus or MathConstantPi or MathConstantE or MathConstantTau or MathConstantInfinity;

    // `subscribe` and `unsubscribe` start a subscription only before an operand on the same line, like a verb.
    private bool IsSubscribeStart()
        => Current.Kind == Identifier && Current.Text is "subscribe" or "unsubscribe" && IsVerbOperandStart(_reader.Peek(1).Kind);

    internal static bool IsVerbWord(string text) => text is "set" or "add" or "subtract" or "scale" or "raise" or "lower" or "append" or "remove";

    private void ParseVerbStatement()
    {
        var verb = Current.Text;
        AdvanceKeyword();
        switch (verb)
        {
            case "set":
                ParseVerbPath();
                Expect(To);
                ParseVerbValue();
                break;
            case "add":
            case "append":
                ParseVerbValue();
                Expect(To);
                ParseVerbPath();
                break;
            case "subtract":
                SkipNewLines();
                ParseExpressionBefore("from");
                ExpectWord("from");
                ParseVerbPath();
                break;
            case "scale":
                ParseVerbPath();
                ExpectWord("by");
                ParseVerbValue();
                break;
            case "raise":
            case "lower":
                ParseVerbPath();
                Expect(To);
                ExpectWord("at");
                ExpectWord(verb == "raise" ? "least" : "most");
                ParseVerbValue();
                break;
            default:
                // `first` and `from` are read on one line; `first` alone, or before a line break, is the entry's binding.
                if (IsWord("first") && _reader.Peek(1).IsWord("from"))
                {
                    AdvanceKeyword();
                    ExpectWord("from");
                }

                ParseVerbPath();
                break;
        }
    }

    private void ParseVerbPath()
    {
        SkipNewLines();
        ParseUnaryExpression();
    }

    private void ParseVerbValue()
    {
        SkipNewLines();
        ParseExpression();
    }

    private void ParsePublishStatement()
    {
        var startToken = PreviousIndex;
        SkipNewLines();
        if (IsWord("after") || IsWord("every") || Is(On))
        {
            ParseSendExpression(startToken, _tree.Mark());
            return;
        }

        ParsePublishMessageExpression();
        ParseOptionalTagExpressions();
    }

    private Expression ParseSendExpression(int startToken, GesSyntaxTreeBuilder.Checkpoint start)
    {
        _tree.StartNodeAt(start, GesSyntaxNodeKind.SendExpression);
        SkipNewLines();
        var delay = 0;
        var repeat = IsWord("every");
        if (Match(On))
        {
            // `on [every] CONDITION of OPERAND [as name] [named key]`: only change, creation and removal repeat.
            SkipNewLines();
            repeat = MatchWord("every");
            if (repeat) SkipNewLines();
            if (!(MatchWord("change") || MatchWord("creation") || MatchWord("removal")
                || !repeat && (MatchWord("success") || MatchWord("failure") || MatchWord("conflict") || MatchWord("result"))))
                throw new ParseException($"Expected a watched condition but found {Current.Text}", Current);
            SkipNewLines();
            Expect(Of);
            SkipNewLines();
            delay = ParseUnaryExpression().Depth;
            if (Match(As))
            {
                SkipNewLines();
                Expect(Identifier);
                Role(GesSyntaxRole.WatchBinding);
            }

            if (repeat) ExpectWord("named");
            if (repeat || MatchWord("named")) delay = Deepest(delay, ParseUnaryExpression().Depth);
        }
        else if (MatchWord("after") || MatchWord("every"))
        {
            delay = ParseExpressionBefore("named").Depth;
            // A repeating send needs a name: only a name can cancel it.
            if (repeat) ExpectWord("named");
            if (repeat || MatchWord("named")) delay = Deepest(delay, ParseUnaryExpression().Depth);
        }
        var message = Current.Kind == Message ? ParseMessageLiteralExpressionCore() : ParseUnaryExpression();
        var tags = ParseOptionalTagExpressions(resultSend: true);
        return FinishNode(Node(Deepest(message.Depth, delay, tags), startToken));
    }

    private Expression ParsePublishMessageExpression() => Current.Kind == Message ? ParseMessageLiteralExpressionCore() : ParseExpression();

    // The greatest depth of the tag expressions after `with`, or zero without them.
    // Only inside parentheses may a line break stand before the comma of a further tag.
    private int ParseOptionalTagExpressions(bool resultSend = false, bool lineBreaks = false)
    {
        if (!Is(With)) return 0;

        _tree.StartNode(GesSyntaxNodeKind.TagClause);
        Advance();
        var depth = 0;
        do
        {
            SkipNewLines();
            depth = Deepest(depth, (resultSend ? ParseUnaryExpression() : ParseExpression()).Depth);
            if (lineBreaks) SkipNewLines();
        }
        while (Match(Comma));

        return FinishNode(depth);
    }

    private int ParseArgument(bool seriesArgument = false)
    {
        _tree.StartNode(GesSyntaxNodeKind.Argument);
        var label = "";
        if (IsArgumentLabelStart())
        {
            label = Current.Text;
            ExpectArgumentLabel();
            Role(GesSyntaxRole.ArgumentLabel);
            SkipNewLines();
            Match(Colon);
            SkipNewLines();
        }

        // Only the `kind` argument of `:Series` names a series without quotes.
        if (seriesArgument && label == "kind" && Current.Kind is Fibonacci or Factorial)
        {
            Advance();
            return FinishNode(0);
        }

        return FinishNode(ParseExpression().Depth);
    }

    // The greatest argument depth of a list after its opening parenthesis.
    private int ParseArgumentListAfterLeftParen(bool seriesArguments = false)
    {
        SkipNewLines();
        if (Match(RightParen)) return 0;

        var depth = ParseArgumentListAfterFirstArgument(ParseArgument(seriesArguments), RightParen, seriesArguments);
        Expect(RightParen);
        return depth;
    }

    private int ParseArgumentListAfterFirstArgument(int depth, GesTokenKind closingKind, bool seriesArguments = false)
    {
        while (true)
        {
            SkipNewLines();
            if (Match(Comma))
            {
                SkipNewLines();
                depth = Deepest(depth, ParseArgument(seriesArguments));
                continue;
            }

            if (!Is(closingKind) && IsArgumentLabelStart())
            {
                depth = Deepest(depth, ParseArgument(seriesArguments));
                continue;
            }

            return depth;
        }
    }

    private int ParseUngroupedLabeledArgumentList()
    {
        var depth = 0;
        do depth = Deepest(depth, ParseArgument()); while (IsArgumentLabelStart());
        return depth;
    }

    private int ParseOfArgumentList()
    {
        Expect(Of);
        SkipNewLines();
        var depth = ParseEqualityExpression().Depth;
        while (!IsForClauseStart() && Match(OperatorAnd))
        {
            SkipNewLines();
            depth = Deepest(depth, ParseEqualityExpression().Depth);
        }

        return depth;
    }

    private void ParseLetStatement()
    {
        ExpectIdentifier();
        Role(GesSyntaxRole.LetBinding);
        if (Match(Be))
        {
            if (_reader.PeekSignificant(0).Kind == Transaction)
            {
                SkipNewLines();
                _tree.StartNode(GesSyntaxNodeKind.TransactionBlock);
                ParseTransactionBlockCore();
                _tree.FinishNode();
                return;
            }

            ParseAssemblyOrExpression();
            return;
        }

        var token = Current;
        throw new ParseException($"Expected {Be} but found {token.Kind}", token);
    }

    private void ParseIfStatement()
    {
        var conditions = 0;
        do
        {
            SkipNewLines();
            if (Is(LeftBrace) && conditions > 0) break;
            _tree.StartNode(GesSyntaxNodeKind.IfCondition);
            if (Match(Let))
            {
                ExpectIdentifier();
                Role(GesSyntaxRole.ConditionBinding);
                Expect(Be);
            }

            ParseExpression();
            conditions++;
            _tree.FinishNode();
            SkipNewLines();
        }
        while (Match(Semicolon));

        ParseStatementBody();
        if (IsElseClauseStart())
        {
            SkipNewLines();
            _tree.StartNode(GesSyntaxNodeKind.ElseClause);
            Expect(Else);
            ParseStatementBody();
            _tree.FinishNode();
        }
    }

    private void ParseForStatement()
    {
        ParseBindingNames(GesSyntaxRole.LoopBinding);
        SkipNewLines();
        var previousSourceDepth = _forSourceDepth;
        _forSourceDepth = _delimiterDepth;
        try
        {
            if (Match(In))
            {
                SkipNewLines();
                if (Current.IsWord("from"))
                {
                    throw new ParseException("Direct ranges are not allowed after 'in'; use 'for item from ... to ...' or iterate a range variable", Current);
                }

                ParseExpression();
            }
            else if (IsWord("from"))
            {
                _tree.StartNode(GesSyntaxNodeKind.RangeExpression);
                AdvanceKeyword();
                FinishNode(ParseRangeExpressionCore());
            }
            else
            {
                var token = Current;
                throw new ParseException($"Expected {In} or 'from' but found {token.Text}", token);
            }
        }
        finally { _forSourceDepth = previousSourceDepth; }

        SkipNewLines();
        if (IsForClauseStart(requireSourceContext: false))
        {
            if (_statementNesting >= MaximumStatementDepth) ThrowNestingLimitAtCurrent();
            // `and item in ...` continues with a nested for statement.
            _tree.StartNode(GesSyntaxNodeKind.ForStatement);
            Advance();
            SkipNewLines();
            _statementNesting++;
            try { ParseForStatement(); }
            finally { _statementNesting--; }
            _tree.FinishNode();
        }
        else ParseStatementBody();
    }

    private bool IsForClauseStart(bool requireSourceContext = true)
    {
        if (requireSourceContext && _forSourceDepth != _delimiterDepth || !Is(OperatorAnd)) return false;
        var offset = 1;
        if (_reader.PeekSignificant(offset++).Kind != Identifier) return false;
        while (_reader.PeekSignificant(offset).Kind == Comma)
        {
            offset++;
            if (_reader.PeekSignificant(offset++).Kind != Identifier) return false;
        }
        var token = _reader.PeekSignificant(offset);
        return token.Kind == In || token.IsWord("from");
    }

    private void ParseSeededRandomStatement()
    {
        Expect(KeywordRandom);
        SkipNewLines();
        Expect(With);
        SkipNewLines();
        ParseExpression();
        ParseStatementBody();
    }

    private void ParseStatementBody()
    {
        if (_statementNesting >= MaximumStatementDepth) ThrowNestingLimitAtCurrent();
        _statementNesting++;
        try { ParseStatementBodyCore(); }
        finally { _statementNesting--; }
    }

    private void ParseStatementBodyCore()
    {
        SkipNewLines();
        if (Is(LeftBrace))
        {
            _tree.StartNode(GesSyntaxNodeKind.Block);
            Advance();
            ParseStatementsUntil(RightBrace);
            Expect(RightBrace);
            _tree.FinishNode();
            return;
        }

        ParseStatement();
    }

    // The type name without its colon, such as `Number` or `Quantity`. A handle type keeps its `@` and `~`, and a union of
    // parameter and field types joins further alternatives with `|`; a union without any handle alternative is no type.
    private string ParseTypeName(bool allowHandle = false, bool allowUnion = false)
    {
        ThrowIfIllegalToken();
        _tree.StartNode(GesSyntaxNodeKind.TypeReference);
        var first = Current;
        var name = allowHandle && Is(HandleTypeName) ? Advance().Text : ParseTypeNameCore();
        if (!allowUnion || !Is(OperatorCollectionUnion)) return FinishNode(name);
        var handles = name[0] == '@';
        while (Match(OperatorCollectionUnion))
        {
            SkipNewLines();
            ThrowIfIllegalToken();
            if (Is(HandleTypeName))
            {
                handles = true;
                Advance();
            }
            else ParseTypeNameCore();
        }

        if (!handles) throw new ParseException("A type union is written only of handle types", first);
        return FinishNode(name);
    }

    private string ParseTypeNameCore()
    {
        if (!Is(TypeName))
        {
            var token = Current;
            throw new ParseException($"Expected type name but found {token.Kind}", token);
        }

        var typeToken = Advance();
        var typeName = typeToken.Text[1..];

        if (string.Equals(typeName, "Numeric", StringComparison.Ordinal)) throw new ParseException("The numeric type helper is a keyword; use numeric without ':'.", typeToken);

        if (string.Equals(typeName, "Quantity", StringComparison.Ordinal) &&
            Is(LeftParen) &&
            IsQuantityTypeSpecifierAhead())
        {
            SkipNewLines();
            Expect(LeftParen);
            SkipNewLines();
            var depth = 0;
            while (!Is(RightParen) || depth > 0)
            {
                if (Is(LeftParen)) depth++;
                else if (Is(RightParen)) depth--;
                Advance();
                SkipNewLines();
            }
            Expect(RightParen);
        }

        return typeName;
    }

    // A quantity unit is a name optionally followed by `/`, `*` and further unit parts, such as `m/s`, `m/s^2`, `°/s`,
    // `N·m` or `J/(kg·K)`; parentheses inside the unit nest.
    private bool IsQuantityTypeSpecifierAhead()
    {
        if (_reader.PeekSignificant(0).Kind != LeftParen) return false;

        // Uppercase unit symbols such as N or Hz read as message-name tokens.
        if (_reader.PeekSignificant(1).Kind is not (Identifier or Message or IntrinsicDeg)) return false;

        var depth = 0;
        for (var offset = 2; offset < 12; offset++)
        {
            var kind = _reader.PeekSignificant(offset).Kind;
            if (kind == RightParen)
            {
                if (depth == 0) return true;
                depth--;
            }
            else if (kind == LeftParen) depth++;
            // A unit number covers `3/s` in `m^3/s`.
            else if (kind is not (Identifier or Message or OperatorDivide or OperatorMultiply or OperatorPower or SuperscriptInteger or GesTokenKind.Float or UnitNumber)) return false;
        }

        return false;
    }

    private GesToken Expect(GesTokenKind kind)
    {
        ThrowIfIllegalToken();

        if (Is(kind)) return Advance();

        var token = Current;
        throw new ParseException($"Expected {kind} but found {token.Kind}", token);
    }

    private string ExpectIdentifier()
    {
        ThrowIfIllegalToken();

        if (Is(Identifier)) return Advance().Text;

        var token = Current;
        throw new ParseException($"Expected Identifier but found {token.Kind}", token);
    }

    private bool Match(GesTokenKind kind)
    {
        if (!Is(kind)) return false;
        Advance();
        return true;
    }

    // Matches any of the given kinds; the span is stack-allocated, so matching allocates nothing.
    private bool Match(params ReadOnlySpan<GesTokenKind> kinds)
    {
        foreach (var kind in kinds)
        {
            if (!Is(kind)) continue;
            Advance();
            return true;
        }

        return false;
    }

    private bool MatchSelector(string selectorText)
    {
        if (Current.Kind == Selector && string.Equals(Current.Text, selectorText, StringComparison.Ordinal))
        {
            Advance();
            return true;
        }

        return false;
    }

    private bool Is(GesTokenKind kind) => Current.Kind == kind;

    private bool IsNextSignificantToken(GesTokenKind kind) => _reader.PeekSignificant(1).Kind == kind;

    private bool IsSeededRandomStatementStart() => Current.Kind == KeywordRandom && _reader.PeekSignificant(1).Kind == With;

    private bool IsElseClauseStart() => _reader.PeekSignificant(0).Kind == Else;

    // A call's parenthesis follows its name on the same line: a line break outside brackets separates statements.
    private bool IsCallExpressionStart() => Current.Kind is Identifier or Message && _reader.Peek(1).Kind == LeftParen;

    private bool IsExtensionCallStart()
        => IsSelectorKind(Current.Kind) && _reader.PeekSignificant(1).Kind == Dot && IsExtensionFunctionNameKind(_reader.PeekSignificant(2).Kind);

    // A selector word, which is also how the namespace of an extension is spelled.
    internal static bool IsSelectorKind(GesTokenKind kind) => kind is Selector or >= SelectorAny and <= SelectorSort;

    private bool IsTypeConstructorStart() => Current.Kind == TypeName && _reader.PeekSignificant(1).Kind == LeftParen;

    // A dotted path such as `:navigation.core.distance`: the longest one is the name, and its last segment the function. A dot
    // continues the path only directly behind a segment, so a directive on the next line of inline assembly stays apart.
    private void ParseExtensionSymbol()
    {
        var extensionToken = Advance();
        SkipNewLines();
        var previous = extensionToken;
        do
        {
            var dot = Expect(Dot);
            SkipNewLines();
            var segment = ExpectExtensionFunctionName();
            if (!IsContiguous(previous, dot) || !IsContiguous(dot, segment)) throw new ParseException("Extension names must be contiguous: :namespace.name.", extensionToken);
            previous = segment;
        } while (Is(Dot) && IsContiguous(previous, Current));

        if (extensionToken.Text is ":integer" or ":degree") throw new ParseException($"Standard extension namespace '{extensionToken.Text}' is not supported; use direct math intrinsics.", extensionToken);
    }

    private static bool IsContiguous(GesToken left, GesToken right) => left.EndLine == right.Line && left.EndColumn == right.Column;

    private bool IsExtensionUnaryArgumentStart() => !IsPipelineSelectorStart() && (IsExtensionOperandKind(Current.Kind) || IsExtensionCallStart());

    // The tokens that start the single operand of an unparenthesized extension call; Swift `extensionOperandKinds` copies
    // them, checked by scripts/verify-swift-parser-tokens.py.
    private static bool IsExtensionOperandKind(GesTokenKind kind)
        => kind is Identifier or Message or Tag or Selector or TypeName or ConstantReference or Float or Percentage or UnitNumber or Text or True or False or Nothing or
            MathConstantPi or MathConstantE or MathConstantTau or MathConstantInfinity or
            IntrinsicAbs or IntrinsicLn or IntrinsicExp or IntrinsicSqrt or IntrinsicCbrt or IntrinsicChance or
            IntrinsicFloor or IntrinsicCeil or IntrinsicTruncate or IntrinsicRad or IntrinsicDeg or IntrinsicWrap or IntrinsicRound or
            IntrinsicSin or IntrinsicCos or IntrinsicTan or IntrinsicAsin or IntrinsicAcos or IntrinsicAtan or IntrinsicAtan2 or
            IntrinsicHypot or IntrinsicDistance or IntrinsicSquared or IntrinsicLength or IntrinsicNormalize or IntrinsicDot or IntrinsicCross or IntrinsicAngle or
            KeywordParse or KeywordRandom or Series or Clamp or Min or Max or Roll or
            LeftBracket or LeftParen or OperatorMinus or Has or Empty or OperatorNot;

    private bool IsArgumentLabelStart() => IsArgumentLabelKind(Current.Kind) && _reader.PeekSignificant(1).Kind == Colon;

    private void ExpectArgumentLabel()
    {
        ThrowIfIllegalToken();

        if (IsArgumentLabelKind(Current.Kind))
        {
            Advance();
            return;
        }

        var token = Current;
        throw new ParseException($"Expected argument label but found {token.Kind}", token);
    }

    // The token kinds an argument label may have; the Compiler binder reads labels by the same rule.
    internal static bool IsArgumentLabelKind(GesTokenKind kind)
        => kind is Identifier or To or Transaction or Nothing or MathConstantPi or MathConstantE or MathConstantTau or MathConstantInfinity or
            IntrinsicAbs or IntrinsicLn or IntrinsicExp or IntrinsicSqrt or IntrinsicCbrt or IntrinsicChance or
            IntrinsicFloor or IntrinsicCeil or IntrinsicTruncate or IntrinsicRad or IntrinsicDeg or IntrinsicWrap or IntrinsicRound or
            IntrinsicSin or IntrinsicCos or IntrinsicTan or IntrinsicAsin or IntrinsicAcos or IntrinsicAtan or IntrinsicAtan2 or
            IntrinsicHypot or IntrinsicDistance or IntrinsicSquared or IntrinsicLength or IntrinsicNormalize or IntrinsicDot or IntrinsicCross or IntrinsicAngle;

    // A record field name in a declaration or after `.`: a name or one of the keyword-like words of an argument label.
    private void ExpectFieldName()
    {
        ThrowIfIllegalToken();

        if (IsArgumentLabelKind(Current.Kind))
        {
            Advance();
            return;
        }

        var token = Current;
        throw new ParseException($"Expected Identifier but found {token.Kind}", token);
    }

    private static bool IsExtensionFunctionNameKind(GesTokenKind kind)
        => kind is Identifier or
            IntrinsicAbs or IntrinsicLn or IntrinsicExp or IntrinsicSqrt or IntrinsicCbrt or IntrinsicChance or
            IntrinsicFloor or IntrinsicCeil or IntrinsicTruncate or IntrinsicRad or IntrinsicDeg or IntrinsicWrap or IntrinsicRound or
            IntrinsicSin or IntrinsicCos or IntrinsicTan or IntrinsicAsin or IntrinsicAcos or IntrinsicAtan or IntrinsicAtan2 or
            IntrinsicHypot or IntrinsicDistance or IntrinsicSquared or IntrinsicLength or IntrinsicNormalize or IntrinsicDot or IntrinsicCross or IntrinsicAngle;

    private GesToken ExpectExtensionFunctionName()
    {
        ThrowIfIllegalToken();

        if (IsExtensionFunctionNameKind(Current.Kind)) return Advance();

        var token = Current;
        throw new ParseException($"Expected extension function name but found {token.Kind}", token);
    }

    private void ExpectValueWord()
    {
        if (Current.IsWord("value"))
        {
            AdvanceKeyword();
            return;
        }

        throw new ParseException($"Expected value but found {Current.Text}", Current);
    }

    private bool MatchWord(string word)
    {
        if (!IsWord(word)) return false;
        AdvanceKeyword();
        return true;
    }

    private bool IsWord(string word) => Current.IsWord(word);

    private bool IsNextSignificantWord(string word) => _reader.PeekSignificant(1).IsWord(word);

    private void ExpectWord(string word)
    {
        ThrowIfIllegalToken();

        if (MatchWord(word)) return;

        throw new ParseException($"Expected {word} but found {Current.Text}", Current);
    }

    private void ThrowIfIllegalToken()
    {
        if (Is(Illegal)) throw IllegalToken();
    }

    private void SkipNewLines()
    {
        while (Is(NewLine)) Advance();
    }

    private void SkipStatementSeparators()
    {
        while (Match(Semicolon, NewLine))
        {
        }
    }

    private void RequireStatementSeparatorOrClosing(GesTokenKind closingKind)
    {
        if (Is(closingKind)) return;

        if (Match(Semicolon, NewLine))
        {
            SkipStatementSeparators();
            return;
        }

        var token = Current;
        throw new ParseException($"Expected statement separator or '{closingKind}' but found {token.Kind}", token);
    }

    private void RequireHandlerSeparatorOrEndOfFile()
    {
        if (Is(EndOfFile)) return;

        if (Match(Semicolon, NewLine))
        {
            SkipStatementSeparators();
            return;
        }

        var token = Current;
        throw new ParseException($"Expected event handler separator but found {token.Kind}", token);
    }

    private GesToken Advance()
    {
        var token = _reader.Advance();
        // EndOfFile is never consumed; the tree receives it once, when it is completed.
        if (token.Kind != EndOfFile) _tree.Token(token);
        if (token.Kind is LeftParen or LeftBracket or LeftBrace) _delimiterDepth++;
        else if (token.Kind is RightParen or RightBracket or RightBrace) _delimiterDepth--;
        return token;
    }

    // Consumes an identifier the grammar reads as a contextual keyword, such as `between` or `from`.
    private void AdvanceKeyword()
    {
        Advance();
        Role(GesSyntaxRole.Keyword);
    }

    private GesToken Current => _reader.Current;

    private GesToken Previous => _reader.Previous;

    private void AddParseError(ParseException exception)
        => _errors.Add(new GesSyntaxDiagnostic(exception.Code, exception.Message, exception.Line, exception.Column, exception.EndLine, exception.EndColumn, _moduleName,
            exception.Symbol));

    private void SynchronizeTopLevel()
    {
        while (!Is(EndOfFile))
        {
            if (Is(Module) || Is(Constant) || Is(Record) || Is(Predicate) || Is(Function) || IsExportStart() || Is(On) || IsImportStart() && (Previous.Kind is NewLine or Semicolon || IsImportEnd())) return;

            Advance();
        }
    }

    private bool SynchronizeStatement(GesTokenKind closingKind)
    {
        while (!Is(EndOfFile))
        {
            if (Is(closingKind)) return false;

            if (Match(Semicolon, NewLine))
            {
                SkipStatementSeparators();
                return true;
            }

            Advance();
        }

        return false;
    }
}
