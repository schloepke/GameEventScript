// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using static GameEventScript.Syntax.GesTokenKind;

namespace GameEventScript.Syntax;

internal sealed partial class GesSyntaxParser
{
    // An assembly block in expression position assigns a definition or binding, so it cannot export bindings.
    private Expression ParseAssemblyOrExpression()
    {
        if (!IsWord("asm")) return ParseExpression();
        _tree.StartNode(GesSyntaxNodeKind.AssemblyBlock);
        var start = CurrentIndex;
        AdvanceKeyword();
        ParseAssemblyBlock(standalone: false);
        return FinishNode(Node(0, start));
    }

    private void ParseAssemblyBlock(bool standalone)
    {
        SkipNewLines();
        Expect(LeftBrace);
        SkipStatementSeparators();
        var lines = 0;
        while (!Is(RightBrace))
        {
            var token = Current;
            var exported = Match(Let);
            if (exported || Match(Dot))
            {
                if (!exported) ExpectWord("register");
                if (lines != 0 || (exported && !standalone))
                    throw new ParseException("Assembly declarations must precede instructions; only standalone blocks export bindings.", token);
                do
                {
                    ExpectIdentifier();
                    Role(GesSyntaxRole.AssemblyDeclaration);
                }
                while (Match(Comma));
            }
            else if (Match(Emit) || Match(Publish))
            {
                // As in a statement send, the message may stand on the next line.
                SkipNewLines();
                ParsePublishMessageExpression();
                ParseOptionalTagExpressions();
                lines++;
            }
            else if (Is(Identifier))
            {
                Advance();
                Role(GesSyntaxRole.AssemblyLabel);
                Expect(Colon);
                lines++;
            }
            else
            {
                var name = Expect(Message).Text;
                Role(GesSyntaxRole.Opcode);
                if (!Is(NewLine) && !Is(Semicolon) && !Is(RightBrace))
                {
                    var operands = 0;
                    do ParseAssemblyOperand(AssemblyMessageOperand(name, operands++)); while (Match(Comma));
                }

                lines++;
            }

            RequireStatementSeparatorOrClosing(RightBrace);
            SkipStatementSeparators();
        }

        Expect(RightBrace);
    }

    private static bool AssemblyMessageOperand(string opcode, int index)
        => opcode switch
        {
            "LoadMessage" or "EmitInstant" or "PublishInstant" => index == 1,
            "EmitAfter" or "PublishAfter" => index == 2,
            "EmitNamed" or "PublishNamed" or "EmitNamedEvery" or "PublishNamedEvery" => index == 3,
            "EmitOn" or "PublishOn" => index == 3,
            "EmitOnNamed" or "PublishOnNamed" or "EmitOnEvery" or "PublishOnEvery" => index == 4,
            "EmitMessage" or "EmitMessageWithTags" or "PublishMessage" or "PublishMessageWithTags" => index == 0,
            _ => false
        };

    private void ParseAssemblyOperand(bool message)
    {
        if (message && Is(Message))
        {
            ParseMessageLiteralExpressionCore();
            return;
        }

        if (Is(OperatorMinus) && _reader.Peek(1).Kind == GesTokenKind.Float && _reader.Peek(1).Text == "9223372036854775808")
        {
            Advance();
            Advance();
            return;
        }

        if (Is(TypeName) && _reader.Peek(1).Kind != LeftParen)
        {
            Advance();
            return;
        }

        // Literal decoding and compound-expression rejection belong to the Compiler's assembly validation.
        ParseExpression();
    }

    private Expression ParseExpression() => ParseGuardedChoiceExpression();

    // An expression that the contextual word may follow.
    private Expression ParseExpressionBefore(string word)
    {
        var outer = _wordAfterValue;
        _wordAfterValue = word;
        try { return ParseExpression(); }
        finally { _wordAfterValue = outer; }
    }

    private Expression ParseGuardedChoiceExpression()
    {
        SkipNewLines();
        if (Is(When))
        {
            if (_expressionNesting >= MaximumExpressionDepth) ThrowNestingLimitAtCurrent();
            _tree.StartNode(GesSyntaxNodeKind.GuardedChoiceExpression);
            Advance();
            return FinishNode(ParseConditionFirstChoiceExpression());
        }

        var start = _tree.Mark();
        var expression = ParseImplicationExpression();
        if (!Is(When)) return expression;

        _tree.StartNodeAt(start, GesSyntaxNodeKind.GuardedChoiceExpression);
        _tree.StartNodeAt(start, GesSyntaxNodeKind.ChoiceBranch);
        Advance();
        SkipNewLines();
        var depth = Deepest(expression.Depth, ParseNestedImplication().Depth);
        _tree.FinishNode();

        while (Match(Comma))
        {
            SkipNewLines();
            if (Is(Otherwise)) break;

            Match(OperatorOr);
            SkipNewLines();

            _tree.StartNode(GesSyntaxNodeKind.ChoiceBranch);
            depth = Deepest(depth, ParseNestedImplication().Depth);
            SkipNewLines();
            Expect(When);
            SkipNewLines();
            depth = Deepest(depth, ParseNestedImplication().Depth);
            _tree.FinishNode();
        }

        SkipNewLines();
        Expect(Otherwise);
        SkipNewLines();
        var otherwise = ParseNestedImplication();
        return FinishNode(Merged(Deepest(depth, otherwise.Depth), expression, otherwise));
    }

    private Expression ParseConditionFirstChoiceExpression()
    {
        var startToken = PreviousIndex;
        var depth = 0;
        while (true)
        {
            SkipNewLines();
            _tree.StartNode(GesSyntaxNodeKind.ChoiceBranch);
            var savedConditionDepth = _choiceConditionDepth;
            _choiceConditionDepth = _delimiterDepth;
            try { depth = Deepest(depth, ParseNestedImplication().Depth); }
            finally { _choiceConditionDepth = savedConditionDepth; }
            SkipNewLines();
            ExpectWord("then");
            SkipNewLines();
            depth = Deepest(depth, ParseNestedImplication().Depth);
            _tree.FinishNode();
            if (!Match(Comma)) break;
            SkipNewLines();
            if (Is(Otherwise)) break;
            Match(OperatorOr);
            SkipNewLines();
            Expect(When);
        }

        SkipNewLines();
        Expect(Otherwise);
        SkipNewLines();
        var fallback = ParseNestedImplication();
        return Node(Deepest(depth, fallback.Depth), startToken);
    }

    // An operand behind an operator or a part of a choice stands one level inside the expression, so that the limit ends the source at the
    // first token of the operand that passes it.
    private Expression ParseNested(Func<GesSyntaxParser, Expression> parse)
    {
        _expressionNesting++;
        try { return parse(this); }
        finally { _expressionNesting--; }
    }

    private Expression ParseNestedImplication() => ParseNested(static parser => parser.ParseImplicationExpression());

    private Expression ParseNestedTypeOperation() => ParseNested(static parser => parser.ParseTypeOperationExpression());

    private Expression ParseNestedAdditive() => ParseNested(static parser => parser.ParseAdditiveExpression());

    private Expression ParseNestedUnary() => ParseNested(static parser => parser.ParseUnaryExpression());

    private Expression Binary(Expression left, Expression right) => Merged(Deepest(left.Depth, right.Depth), left, right);

    private Expression ParseImplicationExpression()
    {
        var start = _tree.Mark();
        var expression = ParseDefaultExpression();
        if (!Is(OperatorImplication)) return expression;

        _tree.StartNodeAt(start, GesSyntaxNodeKind.BinaryExpression);
        Advance();
        SkipNewLines();
        return FinishNode(Binary(expression, ParseNestedImplication()));
    }

    // Left-associative binary levels, loosest first. A null level ends a chain at its tighter, non-table form:
    // membership after equality, multiplication after addition.
    private static readonly GesTokenKind[]?[] BinaryLevels =
    [
        [Default], [OperatorCollectionUnion], [OperatorCollectionIntersect], [Zip], [OperatorOr], [OperatorXor], [OperatorAnd], [OperatorEqual, OperatorNotEqual], null,
        [OperatorLess, OperatorGreater, OperatorLessOrEqual, OperatorGreaterOrEqual], [OperatorPlus, OperatorMinus], null,
    ];

    private const int AndLevel = 6;
    private const int EqualityLevel = 7;
    private const int RelationalLevel = 9;
    private const int AdditiveLevel = 10;

    private Expression ParseDefaultExpression() => ParseBinaryLevel(0);

    private Expression ParseEqualityExpression() => ParseBinaryLevel(EqualityLevel);

    private Expression ParseRelationalExpression() => ParseBinaryLevel(RelationalLevel);

    private Expression ParseAdditiveExpression() => ParseBinaryLevel(AdditiveLevel);

    private Expression ParseBinaryLevel(int level)
    {
        if (BinaryLevels[level] is not { } operators) return level < RelationalLevel ? ParseMembershipExpression() : ParseMultiplicativeExpression();
        var start = _tree.Mark();
        var expression = ParseBinaryLevel(level + 1);
        while ((level != AndLevel || !IsForClauseStart()) && Match(operators))
        {
            _tree.StartNodeAt(start, GesSyntaxNodeKind.BinaryExpression);
            SkipNewLines();
            _expressionNesting++;
            Expression right;
            try { right = ParseBinaryLevel(level + 1); }
            finally { _expressionNesting--; }
            expression = FinishNode(Binary(expression, right));
        }

        return expression;
    }

    private Expression ParseMembershipExpression()
    {
        var start = _tree.Mark();
        var expression = ParseTypeOperationExpression();
        while (Match(Has, In, NotIn, Starts, Ends))
        {
            _tree.StartNodeAt(start, GesSyntaxNodeKind.MembershipExpression);
            var operatorKind = Previous.Kind;
            SkipNewLines();
            switch (operatorKind)
            {
                case Has:
                    ExpectValueWord();
                    expression = Merged(expression.Depth, expression);
                    break;
                case In when IsValuesOfOperator():
                    ExpectWord("values");
                    SkipNewLines();
                    Expect(Of);
                    SkipNewLines();
                    expression = Binary(expression, ParseNestedTypeOperation());
                    break;
                case In: expression = Binary(expression, ParseNestedTypeOperation()); break;
                case NotIn:
                    // `not in` counts the membership and its negation.
                    var membership = Binary(expression, ParseNestedTypeOperation());
                    expression = Merged(membership.Depth, membership);
                    break;
                default:
                    Expect(With);
                    SkipNewLines();
                    expression = Binary(expression, ParseNestedTypeOperation());
                    break;
            }
            FinishNode(expression);
        }

        return expression;
    }

    private bool IsValuesOfOperator()
    {
        var first = _reader.PeekSignificant(0);
        if (!first.IsWord("values")) return false;

        return _reader.PeekSignificant(1).Kind == Of;
    }

    // A dice pattern; its depth is that of its face, since a pattern itself adds no level.
    private int ParseDicePattern()
    {
        _tree.StartNode(GesSyntaxNodeKind.DicePattern);
        return FinishNode(ParseDicePatternCore());
    }

    private int ParseDicePatternCore()
    {
        if (MatchWord("pair"))
        {
            SkipNewLines();
            if (!Match(Of)) return 0;
            SkipNewLines();
            return ParseUnaryExpression().Depth;
        }

        if (MatchWord("three") || MatchWord("four") || MatchWord("five") || MatchWord("six") || MatchWord("seven"))
        {
            SkipNewLines();
            Expect(Of);
            SkipNewLines();
            if (!MatchWord("a")) return ParseUnaryExpression().Depth;
            SkipNewLines();
            ExpectWord("kind");
            return 0;
        }

        if (MatchWord("full"))
        {
            SkipNewLines();
            ExpectWord("house");
            return 0;
        }

        if (MatchWord("straight")) return 0;

        var token = Current;
        throw new ParseException($"Expected dice pattern but found {token.Text}", token);
    }

    private Expression ParseTypeOperationExpression()
    {
        var start = _tree.Mark();
        var expression = ParseRelationalExpression();
        while (true)
        {
            if (Is(GesTokenKind.Is))
            {
                _tree.StartNodeAt(start, GesSyntaxNodeKind.TypeOperationExpression);
                Advance();
                SkipNewLines();
                var negated = Match(OperatorNot);
                if (negated) SkipNewLines();
                expression = FinishNode(ApplyIsNegation(ParseIsTest(expression), negated));
            }
            else if (Is(As))
            {
                _tree.StartNodeAt(start, GesSyntaxNodeKind.TypeOperationExpression);
                Advance();
                SkipNewLines();
                ParseTypeName(allowHandle: true);
                expression = FinishNode(Merged(expression.Depth, expression));
            }
            else return expression;
        }
    }

    // `is not` counts the test and its negation.
    private Expression ApplyIsNegation(Expression expression, bool negated) => negated ? Merged(expression.Depth, expression) : expression;

    // The test after `is` or `is not`, without the negation.
    private Expression ParseIsTest(Expression subject)
    {
        if (IsExtensionCallStart())
        {
            ParseExtensionSymbol();
            // The test calls the extension, so its range is that of the call: from the subject to the function name.
            return Merged(subject.Depth, subject, Leaf(PreviousIndex));
        }

        if (Match(Numeric) || MatchWord("integer") || MatchWord("fractional") || MatchWord("failure") || Match(Nothing)) return Merged(subject.Depth, subject);
        if (Is(TypeName) || Is(HandleTypeName))
        {
            ParseTypeName(allowHandle: true);
            return Merged(subject.Depth, subject);
        }

        if (Match(Empty)) return Merged(subject.Depth, subject);
        if (MatchWord("between"))
        {
            SkipNewLines();
            var minimum = ParseNestedAdditive();
            SkipNewLines();
            Expect(OperatorAnd);
            SkipNewLines();
            var maximum = ParseNestedAdditive();
            return Merged(Deepest(subject.Depth, minimum.Depth, maximum.Depth), subject, maximum);
        }

        if (MatchWord("at"))
        {
            SkipNewLines();
            if (MatchWord("least") || MatchWord("most")) return ParseIsComparison(subject);
            throw new ParseException($"Expected least or most but found {Current.Text}", Current);
        }

        if (IsWord("less") || IsWord("more"))
        {
            AdvanceKeyword();
            SkipNewLines();
            ExpectWord("than");
            return ParseIsComparison(subject);
        }

        if (Current.Kind == Identifier)
        {
            Advance();
            Role(GesSyntaxRole.PredicateTarget);
            return Merged(subject.Depth, subject);
        }

        // `is Hit` and `is Hit(target, _)` test a message signature; `is Hit(target: 1)` stays a comparison with a Message.
        if (Current.Kind == Message && !(_reader.PeekSignificant(1).Kind == LeftParen && IsArgumentLabelKind(_reader.PeekSignificant(2).Kind) && _reader.PeekSignificant(3).Kind == Colon))
        {
            ParseSignatureLabels();
            return Merged(subject.Depth, subject);
        }

        // `is value`, `is value or less` and `is value or more`.
        var threshold = ParseNestedAdditive();
        if (IsLineBreakAfterTest()) return Binary(subject, threshold);
        SkipNewLines();
        if (!Match(OperatorOr)) return Binary(subject, threshold);
        SkipNewLines();
        if (MatchWord("less") || MatchWord("more")) return Binary(subject, threshold);
        throw new ParseException($"Expected less or more but found {Current.Text}", Current);
    }

    // A message name with its label list, each label a name or `_`, as in `Hit(target, _)`; the list is optional after `is`.
    private void ParseSignatureLabels(bool required = false)
    {
        Expect(Message);
        Role(GesSyntaxRole.MessageName);
        // Without `required`, only a parenthesis on the same line belongs to the name.
        if (!required && !Is(LeftParen)) return;
        Expect(LeftParen);
        SkipNewLines();
        if (!Is(RightParen))
        {
            do
            {
                SkipNewLines();
                if (!Match(Underscore))
                {
                    ExpectIdentifier();
                    Role(GesSyntaxRole.Parameter);
                }

                SkipNewLines();
            } while (Match(Comma));
        }

        Expect(RightParen);
    }

    // The right operand of an `is` comparison after its operator words.
    private Expression ParseIsComparison(Expression subject)
    {
        SkipNewLines();
        return Binary(subject, ParseNestedAdditive());
    }

    private Expression ParseMultiplicativeExpression()
    {
        var start = _tree.Mark();
        var expression = ParseUnaryExpression();

        while (true)
        {
            if (Match(OperatorMultiply, OperatorDivide, OperatorIntegerDivide, OperatorModulo, OperatorRemainder))
            {
                _tree.StartNodeAt(start, GesSyntaxNodeKind.BinaryExpression);
                SkipNewLines();
                var right = ParseNestedUnary();
                expression = FinishNode(Binary(expression, right));
                continue;
            }

            // Implicit multiplication, such as `2pi`, has no operator token.
            if (expression.Shape == Shape.Number && IsImplicitMultiplicationRightStart() && AreAdjacent(Previous, Current))
            {
                _tree.StartNodeAt(start, GesSyntaxNodeKind.BinaryExpression);
                var right = ParseNestedUnary();
                expression = FinishNode(Binary(expression, right));
                continue;
            }

            break;
        }

        return expression;
    }

    private Expression ParsePowerExpression()
    {
        var start = _tree.Mark();
        var startToken = CurrentIndex;
        Expression expression;
        if (ParseKeywordUnaryOperator())
        {
            _tree.StartNodeAt(start, GesSyntaxNodeKind.UnaryExpression);
            SkipNewLines();
            var parenthesized = Is(LeftParen);
            var keywordOperand = ParseUnaryIntrinsicOperand();
            // A root lowers to a power whose exponent has no depth of its own, so it measures as the unary operators do.
            expression = FinishNode(Node(keywordOperand.Depth, startToken));
            // Only an operand in parentheses directly after the intrinsic word makes the intrinsic a power base.
            if (!parenthesized) return expression;
        }
        else expression = ParsePowerBaseExpression();

        if (Match(OperatorPower))
        {
            _tree.StartNodeAt(start, GesSyntaxNodeKind.BinaryExpression);
            SkipNewLines();
            var right = ParseUnaryExpression();
            expression = FinishNode(Binary(expression, right));
        }
        else if (Match(SuperscriptInteger))
        {
            _tree.StartNodeAt(start, GesSyntaxNodeKind.BinaryExpression);
            expression = FinishNode(Binary(expression, Leaf(PreviousIndex)));
        }

        return expression;
    }

    private bool IsImplicitMultiplicationRightStart() => Current.Kind is Identifier or MathConstantPi or MathConstantE or MathConstantTau or MathConstantInfinity;

    private static bool AreAdjacent(GesToken left, GesToken right) => left.EndLine == right.Line && left.EndColumn == right.Column;

    private Expression ParseUnaryExpression()
    {
        if (_expressionNesting >= MaximumExpressionDepth) ThrowNestingLimitAtCurrent();
        _expressionNesting++;
        try { return ParseUnaryExpressionCore(); }
        finally { _expressionNesting--; }
    }

    private Expression ParseUnaryExpressionCore()
    {
        SkipNewLines();
        if (Current.Kind is OperatorMinus or KeywordParse or Empty or OperatorNot)
        {
            _tree.StartNode(GesSyntaxNodeKind.UnaryExpression);
            var operation = Advance().Kind;
            var opToken = PreviousIndex;
            // `strict` directly after `parse` on the same line is always the mode word, never an operand.
            // The mode word stands on the line of `parse`; inside parentheses a line break is trivia, so compare lines.
            if (operation == KeywordParse && Current.IsWord("strict") && Current.Line == Previous.EndLine) AdvanceKeyword();
            if (operation != KeywordParse) SkipNewLines();
            var operand = ParseUnaryExpression();
            var shape = operation == OperatorMinus && operand.Shape is Shape.Number or Shape.Numeric ? Shape.NegatedNumeric : Shape.None;
            return FinishNode(Node(operand.Depth, opToken, shape));
        }

        return ParsePowerExpression();
    }

    private Expression ParsePowerBaseExpression()
    {
        if (ParseIntrinsicCallExpression() is { } intrinsicCall) return intrinsicCall;

        if (Is(Series))
        {
            _tree.StartNode(GesSyntaxNodeKind.SeriesExpression);
            Advance();
            var startToken = PreviousIndex;
            SkipNewLines();
            if (!Match(Fibonacci) && !Match(Factorial)) throw new ParseException("Expected series kind 'fibonacci' or 'factorial'.", Current);
            return FinishNode(Node(0, startToken));
        }

        if (IsExtensionCallStart()) return ParseExtensionCallExpression();

        if (Is(Clamp))
        {
            _tree.StartNode(GesSyntaxNodeKind.ClampExpression);
            Advance();
            return FinishNode(ParseClampExpression());
        }

        if (Current.IsWord("type") && Current.Kind == Identifier && IsNextSignificantToken(Of))
        {
            // `type of x`: `type` is a keyword only before `of`.
            _tree.StartNode(GesSyntaxNodeKind.UnaryExpression);
            var startToken = CurrentIndex;
            AdvanceKeyword();
            SkipNewLines();
            Advance();
            SkipNewLines();
            var operand = ParseUnaryExpression();
            return FinishNode(Node(operand.Depth, startToken));
        }

        if (Current.IsWord("failure") && (IsNextSignificantToken(Of) || IsNextSignificantWord("details") && _reader.PeekSignificant(2).Kind == Of))
        {
            // `failure of x` and `failure details of x`: the words are keywords only before `of`.
            _tree.StartNode(GesSyntaxNodeKind.UnaryExpression);
            var startToken = CurrentIndex;
            AdvanceKeyword();
            SkipNewLines();
            if (MatchWord("details")) SkipNewLines();
            Advance();
            SkipNewLines();
            var operand = ParseUnaryExpression();
            return FinishNode(Node(operand.Depth, startToken));
        }

        if (IsFailStart()) return ParseFailExpression();

        if ((Is(Min) || Is(Max)) && IsNextSignificantToken(Of))
        {
            _tree.StartNode(GesSyntaxNodeKind.VariadicExpression);
            Advance();
            return FinishNode(ParseVariadicTaggedExpression());
        }

        var start = _tree.Mark();
        return ParsePostfixSuffixes(ParsePrimaryExpression(), start);
    }

    // In an expression, the tag and the details of `fail` are single operands, so that a choice, a `default` or an operator
    // around it keeps its meaning; only a choice that starts with `when` belongs to `fail`.
    private Expression ParseFailExpression()
    {
        _tree.StartNode(GesSyntaxNodeKind.FailExpression);
        var startToken = CurrentIndex;
        AdvanceKeyword();
        var depth = (Is(When) ? ParseGuardedChoiceExpression() : ParseUnaryExpression()).Depth;
        if (Match(With))
        {
            SkipNewLines();
            depth = Deepest(depth, ParseUnaryExpression().Depth);
        }

        return FinishNode(Node(depth, startToken));
    }

    private bool ParseKeywordUnaryOperator()
    {
        if (Current.Kind is IntrinsicAbs or IntrinsicLn or IntrinsicExp or IntrinsicChance or IntrinsicFloor or IntrinsicCeil or IntrinsicTruncate or IntrinsicRad or IntrinsicDeg or
            IntrinsicSin or IntrinsicCos or IntrinsicTan or IntrinsicAsin or IntrinsicAcos or IntrinsicAtan or IntrinsicSqrt or IntrinsicCbrt)
        {
            Advance();
            return true;
        }

        if (Match(IntrinsicWrap))
        {
            SkipNewLines();
            ExpectWord("degree");
            return true;
        }

        if (!Match(IntrinsicRound)) return false;
        SkipNewLines();
        ExpectWord("half");
        SkipNewLines();
        if (MatchWord("even") || MatchWord("up") || MatchWord("down")) return true;
        throw new ParseException("Expected round mode 'even', 'up', or 'down'.", Current);
    }

    private Expression? ParseIntrinsicCallExpression()
    {
        var start = _tree.Mark();
        var startToken = CurrentIndex;
        string name;
        if (Current.Kind is IntrinsicAtan2 or IntrinsicHypot or IntrinsicNormalize or IntrinsicDot or IntrinsicCross) name = Advance().Text;
        else if (Match(IntrinsicDistance))
        {
            SkipNewLines();
            name = Match(IntrinsicSquared) ? "distance squared" : "distance";
        }
        else if (Match(IntrinsicLength))
        {
            SkipNewLines();
            Expect(IntrinsicSquared);
            name = "length squared";
        }
        else if (Match(IntrinsicAngle))
        {
            SkipNewLines();
            ExpectWord("between");
            name = "angle between";
        }
        else return null;

        _tree.StartNodeAt(start, GesSyntaxNodeKind.IntrinsicCallExpression);
        SkipNewLines();
        var depth = ParseIntrinsicArgumentExpressions(name);
        return FinishNode(Node(depth, startToken));
    }

    private int ParseIntrinsicArgumentExpressions(string name)
    {
        Expect(LeftParen);
        SkipNewLines();

        if (Match(RightParen)) return 0;

        var depth = 0;
        while (true)
        {
            depth = Deepest(depth, ParseExpression().Depth);
            SkipNewLines();

            if (Match(RightParen)) return depth;

            if (!Match(Comma))
            {
                var token = Current;
                throw new ParseException($"Expected ',' or ')' in {name} argument list.", token);
            }

            SkipNewLines();
        }
    }

    private Expression ParseUnaryIntrinsicOperand()
    {
        SkipNewLines();
        if (!Match(LeftParen)) return ParseUnaryExpression();

        SkipNewLines();
        var operand = ParseExpression();
        SkipNewLines();
        Expect(RightParen);
        return operand;
    }

    private Expression ParsePostfixSuffixes(Expression expression, GesSyntaxTreeBuilder.Checkpoint start)
    {
        while (true)
        {
            if (Match(Dot))
            {
                _tree.StartNodeAt(start, GesSyntaxNodeKind.MemberAccessExpression);
                SkipNewLines();
                // `.@name` reads a handle meta member, `.name` a field.
                if (Current.Kind == HandleMetaName) Advance();
                else ExpectFieldName();
                Role(GesSyntaxRole.Member);
                expression = FinishNode(Merged(expression.Depth, expression));
                continue;
            }

            if (Match(LeftBracket))
            {
                _tree.StartNodeAt(start, GesSyntaxNodeKind.CollectionAccessExpression);
                SkipNewLines();
                expression = ParsePipelineSteps(expression);
                Expect(RightBracket);
                FinishNode(expression);
                continue;
            }

            return expression;
        }
    }

    // `names where predicate`: a selector's binders and the predicate they scope.
    private int ParseBoundWhere()
    {
        ParseBindingNames(GesSyntaxRole.SelectorBinding);
        ExpectWord("where");
        return ParseExpression().Depth;
    }

    // `names => projection`: a selector's binders and the projection they scope.
    private int ParseBoundProjection()
    {
        ParseBindingNames(GesSyntaxRole.SelectorBinding);
        Expect(ProjectionArrow);
        return ParseExpression().Depth;
    }

    private void ParseBindingNames(GesSyntaxRole role)
    {
        ExpectIdentifier();
        Role(role);
        while (Match(Comma))
        {
            SkipNewLines();
            ExpectIdentifier();
            Role(role);
        }
    }

    // A selector word that a dot and a name follow is the namespace of an extension call, such as `:count.words(text)`.
    private bool IsCombinedSelector()
        => Current.Kind == Selector && Current.Text is ":cartesian" or ":lockstep" or ":zip" or ":union" or ":intersect" or ":difference" && !IsExtensionCallStart();

    private bool IsPipelineSelectorStart()
        => IsSelectorKind(Current.Kind) && !IsExtensionCallStart() && (IsCombinedSelector() || Current.Text is
            ":entries" or ":keys" or ":values" or ":bytes" or ":entryBytes" or ":filter" or ":select" or ":foreach" or ":any" or ":all" or ":count" or
            ":sum" or ":average" or ":min" or ":max" or ":argmax" or ":argmin" or ":highest" or ":lowest" or ":fold" or ":reduce" or ":map" or
            ":first" or ":last" or ":single" or ":distinct" or ":order" or ":group" or ":sort" or ":reverse" or ":shuffle" or
            ":split" or ":choose" or ":draw" or ":take" or ":drop" or ":contains" or ":has" or ":term");

    // Each step extends the expression of the steps before it by one collection access.
    private Expression ParsePipelineSteps(Expression? source)
    {
        do
        {
            _tree.StartNode(GesSyntaxNodeKind.CollectionSelector);
            var start = Current;
            var startToken = CurrentIndex;
            if (!IsExtensionCallStart() && MatchSelector(":split"))
            {
                if (source is not { } input) throw new ParseException("Split requires a source.", start);
                Expect(On);
                var delimiter = MatchWord("whitespace") ? 0 : ParseExpression().Depth;
                source = Merged(Deepest(input.Depth, delimiter), input);
            }
            else if (IsCombinedSelector())
            {
                Advance();
                var sources = source is null ? 0 : 1;
                var depth = source?.Depth ?? 0;
                SkipNewLines();
                depth = Deepest(depth, ParseExpression().Depth);
                sources++;
                while (Match(Comma))
                {
                    SkipNewLines();
                    depth = Deepest(depth, ParseExpression().Depth);
                    sources++;
                }

                if (sources < 2) throw new ParseException("Combined selectors require at least two sources.", start);
                source = Node(depth, startToken);
            }
            else
            {
                if (source is not { } input) throw new ParseException("Selector requires a source.", start);
                var selector = ParseCollectionSelector();
                source = Merged(Deepest(input.Depth, selector.Depth), input, selector);
            }
            _tree.FinishNode();
            SkipNewLines();
        } while (IsPipelineSelectorStart());
        return source!.Value;
    }

    // A selector adds no level of its own; it ranges from its keyword to its last clause.
    private Expression Selected(int depth, int start) => new(depth, start, PreviousIndex, Shape.None);

    private Expression ParseCollectionSelector()
    {
        var start = CurrentIndex;
        SkipNewLines();
        if (IsExtensionCallStart()) return Selected(ParseExpression().Depth, start);
        if (MatchSelector(":foreach") || Match(SelectorAny, SelectorAll) || Match(SelectorFilter) || Match(SelectorSelect))
            return Selected(Previous.Kind == SelectorSelect || Previous.Text == ":foreach" ? ParseBoundProjection() : ParseBoundWhere(), start);

        if (Match(SelectorHas))
        {
            SkipNewLines();
            // An object-match selector has no range.
            if (Is(LeftBracket)) return new Expression(ParseObjectMatchPattern().Depth, -1, -1, Shape.None);

            return Selected(ParseDicePattern(), start);
        }

        if (Match(SelectorTake))
        {
            SkipNewLines();
            if (MatchSliceScope())
            {
                SkipNewLines();
                ParsePositiveInteger(Expect(GesTokenKind.Float), "take count");
                return Selected(0, start);
            }

            return Selected(ParseDicePattern(), start);
        }

        if (Match(SelectorDrop))
        {
            SkipNewLines();
            if (!MatchSliceScope())
            {
                var token = Current;
                throw new ParseException($"Expected drop scope but found {token.Text}", token);
            }

            SkipNewLines();
            ParsePositiveInteger(Expect(GesTokenKind.Float), "drop count");
            return Selected(0, start);
        }

        if (MatchSelector(":term"))
        {
            SkipNewLines();
            return Selected(ParseExpression().Depth, start);
        }

        if (Match(SelectorCount))
        {
            SkipNewLines();
            if (Is(RightBracket) || IsPipelineSelectorStart()) return Selected(0, start);
            return Selected(ParseBoundWhere(), start);
        }

        if (Match(SelectorChoose)) return ParseChooseSelector(start);

        if (Match(SelectorDraw))
        {
            SkipNewLines();
            ParsePositiveInteger(Expect(GesTokenKind.Float), "draw count");
            return Selected(0, start);
        }

        if (Match(SelectorShuffle) || Match(SelectorReverse)) return Selected(0, start);

        if (MatchSelector(":first") || MatchSelector(":last") || MatchSelector(":single"))
        {
            SkipNewLines();
            return Selected(Current.Kind != Identifier ? 0 : ParseBoundWhere(), start);
        }

        if (Match(SelectorSum) || Match(SelectorAverage) || MatchSelector(":argmax") || MatchSelector(":argmin"))
        {
            SkipNewLines();
            if (Is(RightBracket) || IsPipelineSelectorStart()) return Selected(0, start);
            return Selected(ParseBoundProjection(), start);
        }

        if (MatchSelector(":min") || MatchSelector(":max") || MatchSelector(":highest") || MatchSelector(":lowest"))
        {
            SkipNewLines();
            return Selected(ParseBoundProjection(), start);
        }

        if (Current.Kind == Selector && Current.Text is ":fold" or ":reduce")
        {
            var reduce = MatchSelector(":reduce");
            if (!reduce) MatchSelector(":fold");
            ExpectIdentifier();
            Role(GesSyntaxRole.FoldAccumulator);
            var depth = 0;
            if (!reduce)
            {
                Expect(Be);
                depth = ParseExpression().Depth;
            }

            Expect(Comma);
            SkipNewLines();
            ParseBindingNames(GesSyntaxRole.SelectorBinding);
            Expect(ProjectionArrow);
            SkipNewLines();
            return Selected(Deepest(depth, ParseExpression().Depth), start);
        }

        if (MatchSelector(":map"))
        {
            SkipNewLines();
            ParseBindingNames(GesSyntaxRole.SelectorBinding);
            SkipNewLines();
            ExpectWord("by");
            SkipNewLines();
            var depth = ParseExpression().Depth;
            SkipNewLines();
            if (Match(ProjectionArrow))
            {
                SkipNewLines();
                depth = Deepest(depth, ParseExpression().Depth);
            }

            return Selected(depth, start);
        }

        if (Match(SelectorContains))
        {
            SkipNewLines();
            if (MatchWord("all") || MatchWord("any")) SkipNewLines();
            return Selected(ParseExpression().Depth, start);
        }

        if (MatchSelector(":distinct"))
        {
            SkipNewLines();
            if (!MatchWord("by")) return Selected(0, start);
            SkipNewLines();
            return Selected(ParseBoundProjection(), start);
        }

        if (MatchSelector(":group"))
        {
            SkipNewLines();
            ExpectWord("by");
            SkipNewLines();
            return Selected(ParseBoundProjection(), start);
        }

        if (Match(SelectorSort))
        {
            SkipNewLines();
            ParseSortDirection();
            return Selected(0, start);
        }

        if (MatchSelector(":order"))
        {
            SkipNewLines();
            ExpectWord("by");
            SkipNewLines();
            var depth = ParseBoundProjection();
            ParseSortDirection();
            return Selected(depth, start);
        }

        // `:keys`, `:values`, `:entries` and the store sizes `:bytes` and `:entryBytes` select by a tag literal.
        if (Current.Kind == Selector && Current.Text is ":keys" or ":values" or ":entries" or ":bytes" or ":entryBytes")
        {
            Advance();
            return Selected(1, start);
        }

        return Selected(ParseExpression().Depth, start);
    }

    private void ParseSortDirection()
    {
        SkipNewLines();
        if (MatchWord("ascending") || MatchWord("descending")) return;

        var token = Current;
        throw new ParseException($"Expected sort direction but found {token.Text}", token);
    }

    private bool MatchSliceScope() => MatchWord("first") || MatchWord("last") || MatchWord("highest") || MatchWord("lowest");

    private Expression ParseChooseSelector(int start)
    {
        SkipNewLines();
        ParsePositiveInteger(Expect(GesTokenKind.Float), "choose count");
        SkipNewLines();

        if (MatchWord("at"))
        {
            SkipNewLines();
            Expect(KeywordRandom);
            SkipNewLines();
        }

        var depth = 0;
        if (Current.Kind == Identifier)
        {
            var lookahead = _reader.PeekSignificant(1);
            if (lookahead.Kind == Comma || lookahead.IsWord("where")) depth = ParseBoundWhere();
        }

        SkipNewLines();
        if (MatchWord("weighted"))
        {
            SkipNewLines();
            ExpectWord("by");
            SkipNewLines();
            ParseBindingNames(GesSyntaxRole.WeightBinding);
            SkipNewLines();
            Expect(ProjectionArrow);
            SkipNewLines();
            depth = Deepest(depth, ParseExpression().Depth);
        }

        return Selected(depth, start);
    }

    private Expression ParseObjectMatchPattern()
    {
        if (_expressionNesting >= MaximumExpressionDepth) ThrowNestingLimitAtCurrent();
        _expressionNesting++;
        try { return ParseObjectMatchPatternCore(); }
        finally { _expressionNesting--; }
    }

    // An object pattern adds one level to the greatest depth of its entry values.
    private Expression ParseObjectMatchPatternCore()
    {
        _tree.StartNode(GesSyntaxNodeKind.ObjectPattern);
        var startToken = CurrentIndex;
        Expect(LeftBracket);
        SkipNewLines();
        var depth = 0;
        if (!Is(RightBracket))
        {
            depth = ParseObjectMatchEntry();
            while (Match(Comma))
            {
                SkipNewLines();
                depth = Deepest(depth, ParseObjectMatchEntry());
            }
        }

        SkipNewLines();
        Expect(RightBracket);
        return FinishNode(Node(depth, startToken));
    }

    private int ParseObjectMatchEntry()
    {
        _tree.StartNode(GesSyntaxNodeKind.ObjectPatternEntry);
        ExpectIdentifier();
        Role(GesSyntaxRole.MapKey);
        Expect(Colon);
        SkipNewLines();
        return FinishNode(IsNestedPatternStart() ? ParseObjectMatchPattern().Depth : ParseExpression().Depth);
    }

    // Only brackets that begin with an entry hold a nested pattern; `[]`, `[:]` and every other value are expressions.
    private bool IsNestedPatternStart() => Is(LeftBracket) && _reader.PeekSignificant(1).Kind == Identifier && _reader.PeekSignificant(2).Kind == Colon;

    private Expression ParsePrimaryExpression()
    {
        if (Is(GesTokenKind.Is))
        {
            _tree.StartNode(GesSyntaxNodeKind.TypeOperationExpression);
            Advance();
            var startToken = PreviousIndex;
            SkipNewLines();
            var negated = Match(OperatorNot);
            SkipNewLines();
            Expect(Identifier);
            Role(GesSyntaxRole.PredicateTarget);
            return FinishNode(ApplyIsNegation(Node(0, startToken), negated));
        }

        // The send node of an expression includes its emit or publish keyword.
        var sendStart = _tree.Mark();
        if (Match(Emit) || Match(Publish)) return ParseSendExpression(PreviousIndex, sendStart);
        if (Current.Kind == Cancel)
        {
            _tree.StartNode(GesSyntaxNodeKind.CancelExpression);
            Advance();
            var cancelStart = PreviousIndex;
            if (MatchWord("named") || MatchWord("all")) return FinishNode(Node(0, cancelStart));
            return FinishNode(Node(ParseUnaryExpression().Depth, cancelStart));
        }

        // `subscribe OPERAND` and `unsubscribe OPERAND` are contextual: the word is a keyword only before a store or a name.
        if (IsSubscribeStart())
        {
            _tree.StartNode(GesSyntaxNodeKind.SubscribeExpression);
            AdvanceKeyword();
            var subscribeStart = PreviousIndex;
            return FinishNode(Node(ParseUnaryExpression().Depth, subscribeStart));
        }
        ThrowIfIllegalToken();

        if (IsTypeConstructorStart())
        {
            _tree.StartNode(GesSyntaxNodeKind.TypeConstructorExpression);
            return FinishNode(ParseTypeConstructorExpressionCore());
        }

        if (Current.Kind == TypeName && string.Equals(Current.Text, ":Dice", StringComparison.Ordinal) && IsNextSignificantToken(LeftBracket)) return ParseDiceLiteralExpression(bytes: false);
        if (Current.Kind == TypeName && string.Equals(Current.Text, ":Bytes", StringComparison.Ordinal) && IsNextSignificantToken(LeftBracket)) return ParseDiceLiteralExpression(bytes: true);

        if (IsWord("from"))
        {
            _tree.StartNode(GesSyntaxNodeKind.RangeExpression);
            AdvanceKeyword();
            return FinishNode(ParseRangeExpressionCore());
        }

        if (Is(KeywordRandom))
        {
            var randomStart = _tree.Mark();
            var randomToken = _tree.TokenCount;
            Advance();
            SkipNewLines();
            if (Match(With)) return WrapNode(randomStart, GesSyntaxNodeKind.SeededRandomExpression, ParseSeededRandomExpression());

            return WrapNode(randomStart, GesSyntaxNodeKind.RandomExpression, ParseRandomExpression(randomToken));
        }

        if (Is(Roll) && IsNextSignificantWord("dice"))
        {
            _tree.StartNode(GesSyntaxNodeKind.DiceExpression);
            Advance();
            SkipNewLines();
            ExpectWord("dice");
            return FinishNode(ParseDiceExpression());
        }

        if (Current.Kind == TypeName && string.Equals(Current.Text, ":List", StringComparison.Ordinal) && IsNextSignificantToken(LeftBracket))
        {
            _tree.StartNode(GesSyntaxNodeKind.CollectionFactoryExpression);
            Advance();
            SkipNewLines();
            return FinishNode(ParseCollectionFactoryExpression());
        }

        if (Current.Kind == Selector && string.Equals(Current.Text, ":set", StringComparison.Ordinal) && IsNextSignificantToken(LeftBracket))
            throw new ParseException("Type ':set' is not supported; use lists or key-only maps.", Current);

        switch (Current.Kind)
        {
            case GesTokenKind.Float:
            case MathConstantPi or MathConstantE or MathConstantTau or MathConstantInfinity:
                Advance();
                return Leaf(PreviousIndex, Shape.Number);
            case Percentage:
                // A percentage beyond the binary64 range reads as nothing, which a negation cannot take.
                Advance();
                return Leaf(PreviousIndex, GesNumberText.IsFinitePercentage(Previous.Text) ? Shape.Numeric : Shape.Scalar);
            case UnitNumber:
                Advance();
                return Leaf(PreviousIndex, Shape.Numeric);
            case Text or True or False or Nothing or Tag:
                Advance();
                return Leaf(PreviousIndex, Shape.Scalar);
            case ConstantReference:
                Advance();
                return Leaf(PreviousIndex);
            case LeftBracket:
                var bracketStart = _tree.Mark();
                Advance();
                return ParseBracketLiteralExpression(bracketStart);
        }

        if ((Current.Kind == Identifier || Current.Kind == Message) && IsCallExpressionStart()) return ParseCallOrHandlerBindExpression();

        if (Current.Kind == Identifier)
        {
            Advance();
            Role(GesSyntaxRole.Variable);
            return Leaf(PreviousIndex);
        }

        // `@X` is the store of a handle type and `@X(root)` the parts of one root (specs/Language.md#stores).
        if (Is(HandleTypeName))
        {
            _tree.StartNode(GesSyntaxNodeKind.StoreExpression);
            Advance();
            var storeStart = PreviousIndex;
            if (!Match(LeftParen)) return FinishNode(Node(0, storeStart));
            SkipNewLines();
            var depth = ParseExpression().Depth;
            SkipNewLines();
            // `@X(root, part)` and `@X(id)` construct a handle of an internal type, whose owner is the script.
            if (Match(Comma))
            {
                SkipNewLines();
                depth = Deepest(depth, ParseExpression().Depth);
                SkipNewLines();
            }

            Expect(RightParen);
            return FinishNode(Node(depth, storeStart));
        }

        if (Is(LeftParen))
        {
            // Parentheses add one level and keep the range and shape of the enclosed expression.
            _tree.StartNode(GesSyntaxNodeKind.ParenthesizedExpression);
            Advance();
            SkipNewLines();
            var expression = ParseExpression();
            SkipNewLines();
            Expect(RightParen);
            return FinishNode(Checked(expression.Nested()));
        }

        var token = Current;
        throw new ParseException($"Unexpected token '{token.Text}'", token);
    }

    private Expression ParseBracketLiteralExpression(GesSyntaxTreeBuilder.Checkpoint start)
    {
        var startToken = PreviousIndex;
        SkipNewLines();
        if (IsCombinedSelector())
        {
            // A combined selector without a source, such as `[:cartesian a, b]`.
            var combined = ParsePipelineSteps(null);
            Expect(RightBracket);
            return WrapNode(start, GesSyntaxNodeKind.CollectionAccessExpression, combined);
        }

        if (Match(Colon))
        {
            SkipNewLines();
            Expect(RightBracket);
            return WrapNode(start, GesSyntaxNodeKind.MapLiteralExpression, Node(0, startToken));
        }

        if (Is(RightBracket))
        {
            Expect(RightBracket);
            return WrapNode(start, GesSyntaxNodeKind.ListLiteralExpression, Node(0, startToken));
        }

        return IsMapLiteralEntryStart()
            ? WrapNode(start, GesSyntaxNodeKind.MapLiteralExpression, ParseDictionaryLiteralExpression())
            : WrapNode(start, GesSyntaxNodeKind.ListLiteralExpression, ParseListLiteralExpression());
    }

    private Expression ParseMessageLiteralExpressionCore()
    {
        SkipNewLines();
        _tree.StartNode(GesSyntaxNodeKind.MessageExpression);
        var startToken = CurrentIndex;
        Expect(Message);
        Role(GesSyntaxRole.MessageName);
        var depth = Match(LeftParen) ? ParseArgumentListAfterLeftParen() : 0;
        return FinishNode(Node(depth, startToken));
    }

    private Expression ParseCallOrHandlerBindExpression()
    {
        var start = _tree.Mark();
        var startToken = CurrentIndex;
        var isMessageCallee = Current.Kind == Message;
        if (isMessageCallee) Expect(Message);
        else ExpectIdentifier();
        Role(isMessageCallee ? GesSyntaxRole.MessageName : GesSyntaxRole.CallTarget);
        Expect(LeftParen);
        SkipNewLines();
        if (Is(RightParen))
        {
            Expect(RightParen);
            return WrapNode(start, isMessageCallee ? GesSyntaxNodeKind.HandlerLiteralExpression : GesSyntaxNodeKind.CallExpression, Node(0, startToken));
        }

        if (IsArgumentLabelStart())
        {
            var labeled = ParseArgumentListAfterFirstArgument(ParseArgument(), RightParen);
            Expect(RightParen);
            return WrapNode(start, isMessageCallee ? GesSyntaxNodeKind.MessageExpression : GesSyntaxNodeKind.CallExpression, Node(labeled, startToken));
        }

        if (isMessageCallee)
        {
            ParseParameter(allowDeclaredType: false);
            while (Match(Comma))
            {
                SkipNewLines();
                ParseParameter(allowDeclaredType: false);
            }

            SkipNewLines();
            Expect(RightParen);
            return WrapNode(start, GesSyntaxNodeKind.HandlerLiteralExpression, Node(0, startToken));
        }

        // A positional first argument may be followed by labeled ones, as in `scale(2, factor: 3)` for `scale(_ value, factor)`.
        var depth = ParseArgumentListAfterFirstArgument(ParseArgument(), RightParen);
        Expect(RightParen);
        return WrapNode(start, GesSyntaxNodeKind.CallExpression, Node(depth, startToken));
    }

    // A non-empty list ranges from the last token before its first item.
    private Expression ParseListLiteralExpression()
    {
        var startToken = PreviousIndex;
        var depth = 0;
        SkipNewLines();
        if (!Is(RightBracket))
        {
            depth = ParseExpression().Depth;
            while (Match(Comma))
            {
                SkipNewLines();
                depth = Deepest(depth, ParseExpression().Depth);
            }
        }

        SkipNewLines();
        Expect(RightBracket);
        return Node(depth, startToken);
    }

    // A Dice or Bytes literal reads as a constructor over a list of its values.
    private Expression ParseDiceLiteralExpression(bool bytes)
    {
        _tree.StartNode(bytes ? GesSyntaxNodeKind.BytesLiteralExpression : GesSyntaxNodeKind.DiceLiteralExpression);
        Advance();
        var startToken = PreviousIndex;
        SkipNewLines();
        Expect(LeftBracket);
        var bracketToken = PreviousIndex;
        var depth = 0;
        SkipNewLines();
        if (!Is(RightBracket))
        {
            while (true)
            {
                var token = Expect(GesTokenKind.Float);
                if (bytes ? !GesNumberText.IsByte(token.Text) : !GesNumberText.IsPositiveInt32(token.Text))
                    throw new ParseException(bytes ? "Bytes literals require integer literals from 0 to 255." : "Dice literals require positive Int32 numeric literals.", token);
                depth = 1;
                SkipNewLines();
                if (!Match(Comma)) break;
                SkipNewLines();
            }
        }

        Expect(RightBracket);
        var values = Node(depth, bracketToken);
        return FinishNode(Node(values.Depth, startToken));
    }

    private Expression ParseCollectionFactoryExpression()
    {
        Expect(LeftBracket);
        SkipNewLines();

        if (Match(SelectorSelect))
        {
            var expression = ParseGeneratedCollectionExpression();
            SkipNewLines();
            Expect(RightBracket);
            return expression;
        }

        var token = Current;
        throw new ParseException($"Expected :select but found {token.Text}", token);
    }

    private Expression ParseGeneratedCollectionExpression()
    {
        var startToken = PreviousIndex;
        SkipNewLines();
        ExpectIdentifier();
        Role(GesSyntaxRole.GeneratedBinding);
        SkipNewLines();
        int depth;
        if (IsWord("from"))
        {
            _tree.StartNode(GesSyntaxNodeKind.RangeExpression);
            AdvanceKeyword();
            depth = FinishNode(ParseRangeExpressionCore()).Depth;
        }
        else if (Match(In))
        {
            SkipNewLines();
            if (Current.IsWord("from"))
            {
                throw new ParseException("Direct ranges are not allowed after 'in'; use ':select item from ... to ...' or iterate a range value", Current);
            }

            depth = ParseExpression().Depth;
        }
        else
        {
            var token = Current;
            throw new ParseException($"Expected 'from' or {In} but found {token.Text}", token);
        }

        SkipNewLines();
        if (MatchWord("where"))
        {
            SkipNewLines();
            depth = Deepest(depth, ParseExpression().Depth);
        }

        SkipNewLines();
        Expect(ProjectionArrow);
        SkipNewLines();
        return Node(Deepest(depth, ParseExpression().Depth), startToken);
    }

    // A non-empty map ranges from the last token before its first entry.
    private Expression ParseDictionaryLiteralExpression()
    {
        var startToken = PreviousIndex;
        var depth = 0;
        SkipNewLines();
        if (!Is(RightBracket))
        {
            depth = ParseDictionaryEntry();
            while (Match(Comma))
            {
                SkipNewLines();
                depth = Deepest(depth, ParseDictionaryEntry());
            }
        }

        SkipNewLines();
        Expect(RightBracket);
        return Node(depth, startToken);
    }

    // An entry adds no level; a key without a value, such as `a:`, holds the literal true.
    private int ParseDictionaryEntry()
    {
        _tree.StartNode(GesSyntaxNodeKind.MapEntry);
        ExpectIdentifier();
        Role(GesSyntaxRole.MapKey);
        Expect(Colon);
        SkipNewLines();
        return FinishNode(Is(Comma) || Is(RightBracket) ? 1 : ParseExpression().Depth);
    }

    private bool IsMapLiteralEntryStart() => Current.Kind == Identifier && _reader.PeekSignificant(1).Kind == Colon;

    // The range starts at `random`, also when a line break follows it.
    private Expression ParseRandomExpression(int startToken)
    {
        MatchWord("from");
        SkipNewLines();
        var from = ParseRangeBoundExpression();
        SkipNewLines();
        Expect(To);
        SkipNewLines();
        var to = ParseRangeBoundExpression();
        return Node(Deepest(from.Depth, to.Depth), startToken);
    }

    private Expression ParseRangeExpressionCore()
    {
        var startToken = PreviousIndex;
        SkipNewLines();
        var from = ParseRangeBoundExpression();
        SkipNewLines();
        Expect(To);
        SkipNewLines();
        var to = ParseRangeBoundExpression();

        var step = 0;
        if (MatchWord("step"))
        {
            SkipNewLines();
            step = ParseExpression().Depth;
        }

        return Node(Deepest(from.Depth, to.Depth, step), startToken);
    }

    private Expression ParseSeededRandomExpression()
    {
        var startToken = PreviousIndex;
        SkipNewLines();
        var seed = ParseExpression();
        SkipNewLines();
        var body = ParseExpression();
        return Node(Deepest(seed.Depth, body.Depth), startToken);
    }

    private Expression ParseRangeBoundExpression()
    {
        SkipNewLines();
        return ParseAdditiveExpression();
    }

    private Expression ParseDiceExpression()
    {
        var startToken = PreviousIndex;
        var diceCountToken = Expect(GesTokenKind.Float);
        var sideCountToken = ParseDiceSideCountToken();

        ParsePositiveInteger(diceCountToken, "dice count");
        ParsePositiveInteger(sideCountToken, "side count");
        return Node(0, startToken);
    }

    private Expression ParseExtensionCallExpression()
    {
        var start = _tree.Mark();
        var startToken = CurrentIndex;
        ParseExtensionSymbol();
        var nameEnd = PreviousIndex;
        if (IsLineBreakBeforeStatement()) return WrapNode(start, GesSyntaxNodeKind.ExtensionCallExpression, Node(0, startToken));

        SkipNewLines();

        var depth = 0;
        var parenthesized = Match(LeftParen);
        if (parenthesized) depth = ParseArgumentListAfterLeftParen();
        else if (Current.Kind == Of) depth = ParseOfArgumentList();
        else if (IsArgumentLabelStart()) depth = ParseUngroupedLabeledArgumentList();
        else if (IsExtensionUnaryArgumentStart() && !(_choiceConditionDepth == _delimiterDepth && Current.IsWord("then"))) depth = ParseUnaryExpression().Depth;

        // Without arguments the call ends at its name, before a line break that was read in search of them.
        var call = Node(depth, startToken);
        if (nameEnd < PreviousIndex && TokenAt(PreviousIndex).Kind == NewLine) call = new Expression(call.Depth, startToken, nameEnd, Shape.None);
        var expression = WrapNode(start, GesSyntaxNodeKind.ExtensionCallExpression, call);
        return parenthesized ? ParsePostfixSuffixes(expression, start) : expression;
    }

    private Expression ParseTypeConstructorExpressionCore()
    {
        var startToken = CurrentIndex;
        var typeToken = Current;
        var typeName = GesText.CanonicalTypeName(ParseTypeName());
        // A type name that starts no constructor is itself the unexpected token, also after a quantity unit; the failure
        // leaves a following line break unread, so recovery stops there and the next statement parses.
        if (_reader.PeekSignificant(0).Kind != LeftParen) throw new ParseException($"Unexpected token '{typeToken.Text}'", typeToken);
        SkipNewLines();
        Advance();
        if (typeName == "handler" && _reader.PeekSignificant(0).Kind == Message)
        {
            // The handler literal of this data form adds no level of its own.
            SkipNewLines();
            ParseSignatureLabels(required: true);
            SkipNewLines();
            Expect(RightParen);
            return Node(0, startToken);
        }

        if (typeName == "type")
        {
            // A type value holds one type reference and adds no level of its own.
            SkipNewLines();
            ParseTypeName(allowHandle: true);
            SkipNewLines();
            Expect(RightParen);
            return Node(0, startToken);
        }

        if (typeName == "message" && _reader.PeekSignificant(0).Kind == Message)
        {
            var message = ParseMessageLiteralExpressionCore();
            SkipNewLines();
            var tags = ParseOptionalTagExpressions(lineBreaks: true);
            SkipNewLines();
            Expect(RightParen);
            return Node(Deepest(message.Depth, tags), startToken);
        }

        if (typeName == "series" && _reader.PeekSignificant(0).Kind is Fibonacci or Factorial)
        {
            SkipNewLines();
            Advance();
            SkipNewLines();
            var depth = 0;
            if (Match(Comma)) depth = ParseArgumentListAfterLeftParen();
            else Expect(RightParen);
            return Node(depth, startToken);
        }

        return Node(ParseArgumentListAfterLeftParen(typeName == "series"), startToken);
    }

    private Expression ParseClampExpression()
    {
        var startToken = PreviousIndex;
        SkipNewLines();
        var value = ParseUnaryExpression();
        SkipNewLines();
        ExpectWord("between");
        SkipNewLines();
        var minimum = ParseEqualityExpression();
        SkipNewLines();
        Expect(OperatorAnd);
        SkipNewLines();
        var maximum = ParseEqualityExpression();
        return Node(Deepest(value.Depth, minimum.Depth, maximum.Depth), startToken);
    }

    private Expression ParseVariadicTaggedExpression()
    {
        var startToken = PreviousIndex;
        SkipNewLines();
        Expect(Of);
        SkipNewLines();
        var depth = ParseEqualityExpression().Depth;
        while (!IsForClauseStart() && Match(OperatorAnd))
        {
            SkipNewLines();
            depth = Deepest(depth, ParseEqualityExpression().Depth);
        }

        return Node(depth, startToken);
    }

    private GesToken ParseDiceSideCountToken()
    {
        if (Is(Identifier) && !Current.IsQuotedName)
        {
            var token = Current;
            if (string.Equals(token.Text, "d", StringComparison.Ordinal))
            {
                Advance();
                return Expect(GesTokenKind.Float);
            }

            if (IsCompactDiceToken(token.Text))
            {
                Advance();
                // The rest of a compact dice token such as `d6` is its side count.
                return token with { Kind = GesTokenKind.Float, Text = token.Text[1..], Column = token.Column + 1, FullStart = token.Start + 1, Start = token.Start + 1 };
            }
        }

        var current = Current;
        throw new ParseException($"Expected dice separator but found {current.Kind}", current);
    }

    private static bool IsCompactDiceToken(string text)
    {
        if (text.Length <= 1 || text[0] != 'd') return false;

        for (var i = 1; i < text.Length; i++)
        {
            if (!GesText.IsAsciiDigit(text[i])) return false;
        }

        return true;
    }

    private static void ParsePositiveInteger(GesToken numberToken, string name)
    {
        var value = GesNumberText.Value(numberToken.Text);
        if (!double.IsFinite(value) || value <= 0 || value != Math.Truncate(value))
        {
            throw new ParseException($"Expected positive integer for {name}", numberToken);
        }

        if (value > int.MaxValue) throw new ParseException($"{name} is too large", numberToken);
    }
}
