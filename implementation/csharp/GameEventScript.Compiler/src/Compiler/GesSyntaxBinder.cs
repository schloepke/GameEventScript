// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Syntax;
using static GameEventScript.Syntax.GesTokenKind;
using NodeKind = GameEventScript.Syntax.GesSyntaxNodeKind;

namespace GameEventScript.Compiler;

// Builds the semantic tree of one source from its lossless syntax tree. Each node's tokens are read in the order the
// parser consumed them; a semantic node ranges over the tokens of its syntax, except where noted.
internal sealed partial class GesSyntaxBinder
{
    private readonly GesSyntaxTree _tree;
    private readonly IReadOnlyList<GesToken> _tokens;
    private readonly string _sourceName;
    private readonly uint? _sourceId;
    // What the warnings of imports read; null for a compilation without imports.
    private readonly GesExchangeNotes? _notes;
    private string _moduleName = string.Empty;
    // Whether the blocks of the current declaration may be other ones, because of a syntax error in or beside it.
    private bool _isBroken;

    private GesSyntaxBinder(GesSyntaxTree tree, string? sourceName, uint? sourceId, GesExchangeNotes? notes)
    {
        _notes = notes;
        _tree = tree;
        _tokens = tree.Tokens;
        _sourceName = string.IsNullOrWhiteSpace(sourceName) ? "UnknownSource" : sourceName!;
        _sourceId = sourceId;
    }

    // Parses one source and adds its syntax errors and the findings of its own rules. Its readable imports are added to `imports`.
    internal static GesSyntaxTree Parse(string text, string? sourceName, uint? sourceId, GesFindings findings, List<GesImportSyntax> imports, Dictionary<(int Line, int Column), bool> unbound)
    {
        var tree = GesSyntaxParser.Parse(text);
        imports.AddRange(GesImportSyntax.ReadAll(tree));
        findings.Hidden.Add(tree);
        var name = string.IsNullOrWhiteSpace(sourceName) ? "UnknownSource" : sourceName!;
        foreach (var diagnostic in tree.Diagnostics) findings.Add(Convert(diagnostic, GesDiagnosticPhase.Parse, name, sourceId));
        foreach (var diagnostic in GesSyntaxValidator.Validate(tree, unbound)) findings.Add(Convert(diagnostic, GesDiagnosticPhase.Validate, name, sourceId));
        return tree;
    }

    internal static GesDiagnostic Convert(GesSyntaxDiagnostic diagnostic, GesDiagnosticPhase phase, string sourceName, uint? sourceId)
    {
        var location = new GesSourceLocation(sourceName, diagnostic.Line, diagnostic.Column, diagnostic.EndLine, diagnostic.EndColumn, diagnostic.ModuleName, sourceId);
        var code = diagnostic.Code switch
        {
            GesSyntaxDiagnostic.SourceNestingExceeded => GesDiagnosticCodes.ParseSourceNestingExceeded,
            GesSyntaxDiagnostic.Syntax => GesDiagnosticCodes.ParseSyntax,
            GesSyntaxDiagnostic.AmbiguousUnit => GesDiagnosticCodes.ParseAmbiguousUnit,
            _ => diagnostic.Code
        };
        var kind = diagnostic.SymbolKind switch
        {
            GesSyntaxSymbolKind.Type => GesDiagnosticSymbolKind.Type,
            GesSyntaxSymbolKind.Predicate => GesDiagnosticSymbolKind.Predicate,
            GesSyntaxSymbolKind.Function => GesDiagnosticSymbolKind.Function,
            GesSyntaxSymbolKind.Handler => GesDiagnosticSymbolKind.Handler,
            GesSyntaxSymbolKind.Message => GesDiagnosticSymbolKind.Message,
            GesSyntaxSymbolKind.Variable => GesDiagnosticSymbolKind.Variable,
            GesSyntaxSymbolKind.GlobalDefinition => GesDiagnosticSymbolKind.GlobalDefinition,
            _ => GesDiagnosticSymbolKind.Unknown
        };
        return new GesDiagnostic(phase, code, diagnostic.Message, diagnostic.Symbol, kind, location, diagnostic.ModuleName);
    }

    // Declarations with a syntax error are left out; a statement with one becomes a node that says nothing.
    internal static GesParsedScript Bind(GesSyntaxTree tree, string? sourceName = null, uint? sourceId = null, GesExchangeNotes? notes = null)
        => new GesSyntaxBinder(tree ?? throw new ArgumentNullException(nameof(tree)), sourceName, sourceId, notes).BindScript();

    // Reads the elements of one node: its own tokens and its children, in source order.
    private struct Cursor
    {
        private readonly IReadOnlyList<GesToken> _tokens;
        private readonly GesSyntaxNode.ChildList _children;
        private readonly int _end;
        private int _position;
        private int _child;
        private int _previous;

        internal Cursor(GesSyntaxBinder binder, GesSyntaxNode node)
        {
            _tokens = binder._tokens;
            _children = node.Children;
            _end = node.EndToken;
            _position = node.FirstToken;
            _previous = node.FirstToken - 1;
        }

        // The token at the cursor, also where a child starts; past the node's end it is the next token of the source.
        internal readonly GesToken Current => _tokens[Math.Min(_position, _tokens.Count - 1)];

        // The last token consumed, as the parser's previous token.
        internal readonly GesToken Previous => _tokens[Math.Max(_previous, 0)];

        internal readonly bool AtEnd => _position >= _end;

        internal readonly GesSyntaxNode? Node => _child < _children.Count && _children[_child].FirstToken == _position ? _children[_child] : null;

        internal readonly bool IsNode(NodeKind kind) => Node is { } node && node.Kind == kind;

        // Whether the cursor is at a token of this node itself rather than at a child.
        internal readonly bool IsOwnToken => _position < _end && Node is null;

        internal readonly bool Is(GesTokenKind kind) => IsOwnToken && _tokens[_position].Kind == kind;

        internal readonly bool IsWord(string word) => IsOwnToken && _tokens[_position].IsWord(word);

        // A record field name, which may be one of the keyword-like words of an argument label.
        internal GesToken ExpectFieldName() => IsOwnToken && GesSyntaxParser.IsArgumentLabelKind(_tokens[_position].Kind) ? Advance() : throw Mismatch(_position);

        internal readonly bool IsSelector(string text) => Is(Selector) && string.Equals(_tokens[_position].Text, text, StringComparison.Ordinal);

        // The own token `offset` significant tokens ahead; EndOfFile where a child or the node's end comes first.
        internal readonly GesToken PeekSignificant(int offset)
        {
            var limit = Math.Min(_end, _child < _children.Count ? _children[_child].FirstToken : int.MaxValue);
            var seen = 0;
            for (var index = _position; index < limit; index++)
            {
                if (_tokens[index].Kind == NewLine) continue;
                if (seen++ == offset) return _tokens[index];
            }

            return _tokens[_tokens.Count - 1];
        }

        internal GesToken Advance()
        {
            if (!IsOwnToken) throw Mismatch(_position);
            _previous = _position;
            return _tokens[_position++];
        }

        internal GesSyntaxNode TakeNode()
        {
            var node = Node ?? throw Mismatch(_position);
            _child++;
            if (node.EndToken > node.FirstToken)
            {
                _position = node.EndToken;
                _previous = node.EndToken - 1;
            }

            return node;
        }

        internal GesSyntaxNode TakeNode(NodeKind kind) => IsNode(kind) ? TakeNode() : throw Mismatch(_position);

        internal GesToken Expect(GesTokenKind kind) => Is(kind) ? Advance() : throw Mismatch(_position);

        internal bool Match(GesTokenKind kind)
        {
            if (!Is(kind)) return false;
            Advance();
            return true;
        }

        internal bool MatchWord(string word)
        {
            if (!IsWord(word)) return false;
            Advance();
            return true;
        }

        internal bool MatchSelector(string text)
        {
            if (!IsSelector(text)) return false;
            Advance();
            return true;
        }

        internal void ExpectWord(string word)
        {
            if (!MatchWord(word)) throw Mismatch(_position);
        }

        internal void SkipNewLines()
        {
            while (Is(NewLine)) Advance();
        }

        internal void SkipSeparators()
        {
            while (Is(NewLine) || Is(Semicolon)) Advance();
        }
    }

    private static InvalidOperationException Mismatch(int token) => new($"The syntax tree does not have the expected form at token {token}.");

    private GesSourceLocation Range(GesToken token) => new(_sourceName, token.Line, token.Column, token.EndLine, token.EndColumn, _moduleName, _sourceId);

    private GesSourceLocation Range(GesToken start, GesToken end) => new(_sourceName, start.Line, start.Column, end.EndLine, end.EndColumn, _moduleName, _sourceId);

    private GesSourceLocation? MergeRanges(GesScriptNode? first, GesScriptNode? last = null) => MergeRanges(first?.SourceRange, (last ?? first)?.SourceRange);

    private GesSourceLocation? MergeRanges(GesSourceLocation? start, GesSourceLocation? end)
    {
        if (start is null || end is null || start.Line is null || start.Column is null) return null;

        var endLine = end.EndLine ?? end.Line;
        var endColumn = end.EndColumn ?? end.Column;
        return endLine is null || endColumn is null
            ? null
            : new GesSourceLocation(_sourceName, start.Line, start.Column, endLine, endColumn, _moduleName, _sourceId);
    }

    private static T Set<T>(T node, GesSourceLocation? location) where T : GesScriptNode
    {
        node.SourceRange = location;
        return node;
    }

    private T Set<T>(T node, GesToken start, GesToken end) where T : GesScriptNode => Set(node, Range(start, end));

    // Notes a node that draws a random value.
    private T Drawing<T>(T node) where T : GesScriptNode
    {
        _notes?.Draw(node);
        return node;
    }

    private T Merge<T>(T node, GesScriptNode? first, GesScriptNode? last = null) where T : GesScriptNode => Set(node, MergeRanges(first, last));

    private GesParsedScript BindScript()
    {
        var constants = new List<GesConstantDefinitionNode>();
        var types = new List<GesTypeDefinitionNode>();
        var predicates = new List<GesPredicateDefinitionNode>();
        var functions = new List<GesFunctionDefinitionNode>();
        var handlers = new List<GesEventHandlerNode>();
        var handleDefinitions = new List<GesHandleDefinitionNode>();
        var c = new Cursor(this, _tree.Root);
        c.SkipSeparators();
        for (var index = 0; c.Node is { } node; index++)
        {
            c.TakeNode();
            _isBroken = GesBrokenDeclaration.Of(_tree, index) is not null;
            switch (node.Kind)
            {
                case NodeKind.ConstantDefinition: constants.Add(BindConstant(node)); break;
                case NodeKind.RecordDefinition: types.Add(BindRecord(node)); break;
                case NodeKind.HandleDefinition: handleDefinitions.Add(BindHandleDefinition(node)); break;
                case NodeKind.PredicateDefinition: predicates.Add(BindPredicate(node)); break;
                case NodeKind.FunctionDefinition: functions.Add(BindFunction(node)); break;
                case NodeKind.EventHandler: handlers.Add(BindHandler(node)); break;
                case NodeKind.ChangeRequestHandler: handlers.Add(BindChangeRequestHandler(node)); break;
                case NodeKind.ModuleDeclaration: BindModule(node); break;
                // The imports are read apart (GesImportSyntax).
                case NodeKind.ImportDeclaration or NodeKind.Error: break;
                default: throw Mismatch(node.FirstToken);
            }

            _notes?.EndDeclaration(_tree, node);
            c.SkipSeparators();
        }

        if (!c.Is(EndOfFile)) throw Mismatch(_tokens.Count - 1);
        var first = _tokens[0];
        return new GesParsedScript(_moduleName, _sourceName, constants, types, predicates, functions, handlers)
        {
            HandleDefinitions = handleDefinitions,
            SourceRange = first.Kind == EndOfFile ? Range(first) : Range(first, _tokens[_tokens.Count - 2])
        };
    }

    private void BindModule(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        c.Expect(Module);
        c.SkipNewLines();
        var name = new StringBuilder(c.Expect(Identifier).Text);
        while (c.Match(Dot)) name.Append('.').Append(c.Expect(Identifier).Text);
        _moduleName = name.ToString();
    }

    private GesConstantDefinitionNode BindConstant(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Expect(Constant);
        var name = c.Expect(ConstantReference);
        c.Expect(Be);
        c.SkipNewLines();
        var value = Operand(ref c);
        return Set(new GesConstantDefinitionNode(name.Text[1..], value), start, c.Previous);
    }

    private GesTypeDefinitionNode BindRecord(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Expect(Record);
        var name = BindTypeName(c.TakeNode(NodeKind.TypeReference));
        c.Expect(As);
        c.SkipNewLines();
        c.Expect(LeftBrace);
        c.SkipSeparators();
        var fields = new List<GesTypeFieldDefinitionNode>();
        while (c.IsNode(NodeKind.RecordField))
        {
            fields.Add(BindRecordField(c.TakeNode()));
            c.Match(Comma);
            c.SkipSeparators();
        }

        c.Expect(RightBrace);
        var definition = Set(new GesTypeDefinitionNode(name, fields), start, c.Previous);
        _notes?.EndRoutine(_isBroken, GesRoutineKind.Record, name, GesRoutine.TypeTarget(name), definition);
        return definition;
    }

    private GesHandleDefinitionNode BindHandleDefinition(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Advance();
        c.SkipNewLines();
        var name = c.Expect(HandleTypeName).Text;
        c.SkipNewLines();
        c.Expect(Of);
        c.SkipNewLines();
        var record = BindTypeName(c.TakeNode(NodeKind.TypeReference));
        c.SkipNewLines();
        if (c.MatchWord("keyed"))
        {
            c.ExpectWord("by");
            c.SkipNewLines();
            var root = c.Expect(HandleTypeName).Text;
            GesHandleKeyNode? part = null;
            c.SkipNewLines();
            if (c.Match(With))
            {
                c.ExpectWord("part");
                part = BindHandleKey(ref c);
            }

            return Set(new GesHandleDefinitionNode(name, record, root, part), start, c.Previous);
        }

        c.Expect(With);
        c.ExpectWord("id");
        var id = BindHandleKey(ref c);
        return Set(new GesHandleDefinitionNode(name, record, null, id), start, c.Previous);
    }

    private GesHandleKeyNode BindHandleKey(ref Cursor c)
    {
        c.SkipNewLines();
        var start = c.Current;
        var type = BindTypeName(c.TakeNode(NodeKind.TypeReference));
        c.SkipNewLines();
        if (type == "text")
        {
            c.Expect(Max);
            var length = HandleKeyBound(ref c);
            return Set(new GesHandleKeyNode(true, 0, 0, length), start, c.Previous);
        }

        c.ExpectWord("integer");
        c.ExpectWord("between");
        var minimum = HandleKeyBound(ref c);
        c.Expect(OperatorAnd);
        var maximum = HandleKeyBound(ref c);
        return Set(new GesHandleKeyNode(false, minimum, maximum, 0), start, c.Previous);
    }

    // A whole-number bound; one beyond Int64 saturates, which the validator rejects as out of range.
    private static long HandleKeyBound(ref Cursor c)
    {
        c.SkipNewLines();
        var negative = c.Match(OperatorMinus);
        var text = c.Expect(GesTokenKind.Float).Text;
        if (!ulong.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)) value = ulong.MaxValue;
        if (negative) return value > (ulong)long.MaxValue + 1 ? long.MinValue : unchecked(-(long)value);
        return value > long.MaxValue ? long.MaxValue : (long)value;
    }

    private GesTypeFieldDefinitionNode BindRecordField(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Current;
        var unlabeled = c.Match(Underscore);
        if (unlabeled) c.SkipNewLines();
        var name = c.ExpectFieldName().Text;
        c.Expect(Colon);
        c.SkipNewLines();
        var typeName = BindTypeName(c.TakeNode(NodeKind.TypeReference));
        _notes?.Type(typeName);
        string? elementTypeName = null;
        long listBound = 0;
        var listExact = false;
        if (c.Match(LeftParen))
        {
            c.SkipNewLines();
            elementTypeName = BindTypeName(c.TakeNode(NodeKind.TypeReference));
            _notes?.Type(elementTypeName);
            c.SkipNewLines();
            c.Expect(RightParen);
            listExact = c.MatchWord("exactly");
            if (listExact || c.Match(Max)) listBound = long.Parse(c.Expect(Float).Text, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        c.SkipNewLines();

        GesExpressionNode? minimum = null;
        GesExpressionNode? maximum = null;
        GesExpressionNode? computed = null;
        if (c.MatchWord("clamped"))
        {
            c.ExpectWord("between");
            minimum = Operand(ref c);
            c.Expect(OperatorAnd);
            maximum = Operand(ref c);
            c.SkipNewLines();
        }

        GesExpressionNode? fallback = null;
        if (c.Match(Default))
        {
            c.SkipNewLines();
            fallback = Operand(ref c);
            c.SkipNewLines();
        }

        if (c.MatchWord("computed"))
        {
            c.ExpectWord("by");
            computed = AssemblyOrExpression(ref c, name);
        }

        var constructorLabel = computed is null ? unlabeled ? GesMessageSignature.UnlabeledParameterName : name : null;
        return Set(new GesTypeFieldDefinitionNode(name, typeName, minimum, maximum, computed, constructorLabel, fallback, elementTypeName, listBound, listExact), start, c.Previous);
    }

    private GesPredicateDefinitionNode BindPredicate(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Expect(Predicate);
        var name = c.Expect(Identifier).Text;
        var parameters = BindParameterList(c.TakeNode(NodeKind.ParameterList));
        var statements = BindCallableBody(ref c, name, start, predicate: true);
        var definition = Set(new GesPredicateDefinitionNode(name, parameters, statements), start, c.Previous);
        _notes?.EndRoutine(_isBroken, GesRoutineKind.Predicate, name, GesCallableSignatures.Create(name, parameters), definition);
        return definition;
    }

    // A block, or `be expression` as the one statement `return expression` with the range of the definition.
    private IReadOnlyList<GesStatementNode> BindCallableBody(ref Cursor c, string name, GesToken start, bool predicate)
    {
        c.SkipNewLines();
        if (c.IsNode(NodeKind.Block)) return BindBody(c.TakeNode());
        c.Expect(Be);
        c.SkipNewLines();
        var expression = AssemblyOrExpression(ref c, name, predicate);
        return [Set(new GesReturnStatementNode(expression), start, c.Previous)];
    }

    private GesFunctionDefinitionNode BindFunction(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Current;
        var exported = c.MatchWord("export");
        if (exported) c.SkipNewLines();
        c.Expect(Function);
        var name = c.Expect(Identifier).Text;
        var parameters = BindParameterList(c.TakeNode(NodeKind.ParameterList));
        var statements = BindCallableBody(ref c, name, start, predicate: false);
        var definition = Set(new GesFunctionDefinitionNode(name, parameters, statements, exported), start, c.Previous);
        if (!exported) _notes?.EndRoutine(_isBroken, GesRoutineKind.Function, name, GesCallableSignatures.Create(name, parameters), definition);
        return definition;
    }

    private List<GesParameterNode> BindParameterList(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var parameters = new List<GesParameterNode>();
        c.Expect(LeftParen);
        if (c.IsNode(NodeKind.Parameter))
        {
            parameters.Add(BindParameter(c.TakeNode()));
            while (c.Match(Comma)) parameters.Add(BindParameter(c.TakeNode(NodeKind.Parameter)));
        }

        c.Expect(RightParen);
        return parameters;
    }

    private GesParameterNode BindParameter(GesSyntaxNode node, bool allowDeclaredType = true)
    {
        var c = new Cursor(this, node);
        var start = c.Current;
        if (c.Match(Underscore))
        {
            c.SkipNewLines();
            var localName = c.Expect(Identifier).Text;
            var declaredType = allowDeclaredType ? OptionalDeclaredType(ref c) : null;
            return Set(new GesParameterNode(null, localName, declaredType, declaredType is not null && c.MatchWord("resolved")), start, c.Previous);
        }

        var name = c.Expect(Identifier).Text;
        var typeName = allowDeclaredType ? OptionalDeclaredType(ref c) : null;
        return Set(new GesParameterNode(name, name, typeName, typeName is not null && c.MatchWord("resolved")), start, c.Previous);
    }

    private string? OptionalDeclaredType(ref Cursor c)
    {
        c.SkipNewLines();
        if (!c.Match(As)) return null;
        c.SkipNewLines();
        var typeName = BindTypeName(c.TakeNode(NodeKind.TypeReference));
        _notes?.Type(typeName);
        return typeName;
    }

    private GesEventHandlerNode BindHandler(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Expect(On);
        c.SkipNewLines();
        var message = c.Advance().Text;
        var dispatchKind = GesEventHandlerDispatchKind.ExactSignature;
        var parameters = new List<GesParameterNode>();
        if (c.IsNode(NodeKind.Parameter))
        {
            var p = new Cursor(this, c.TakeNode());
            p.Expect(As);
            p.SkipNewLines();
            var messageToken = p.Current;
            var localName = p.Expect(Identifier).Text;
            dispatchKind = GesEventHandlerDispatchKind.MessageName;
            _notes?.Known(localName);
            parameters.Add(Set(new GesParameterNode(GesSystemEndpoints.MessageArgumentName, localName, "message"), messageToken, p.Previous));
        }
        else if (c.IsNode(NodeKind.ParameterList))
        {
            parameters.AddRange(BindParameterList(c.TakeNode()));
        }

        var requiredTags = new List<string>();
        var excludedTags = new List<string>();
        List<List<string>>? alternatives = null;
        var tagSets = new TagSets();
        while (true)
        {
            c.SkipNewLines();
            if (!c.IsNode(NodeKind.HandlerTagFilter)) break;
            BindTagFilter(c.TakeNode(), requiredTags, excludedTags, ref alternatives, tagSets);
        }

        c.SkipNewLines();
        var statements = BindBody(c.TakeNode(NodeKind.Block));
        return Set(new GesEventHandlerNode(message, dispatchKind, parameters, statements, requiredTags, excludedTags, ReduceTagAlternatives(requiredTags, alternatives)), start, c.Previous);
    }

    private GesEventHandlerNode BindChangeRequestHandler(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Expect(On);
        c.SkipNewLines();
        c.Advance();
        c.SkipNewLines();
        var parameters = BindParameterList(c.TakeNode(NodeKind.ParameterList));
        c.SkipNewLines();
        c.Expect(For);
        c.SkipNewLines();
        var typeName = c.Expect(HandleTypeName).Text;
        c.SkipNewLines();
        var statements = BindBody(c.TakeNode(NodeKind.Block));
        var handler = Set(new GesEventHandlerNode(typeName, GesEventHandlerDispatchKind.ChangeRequest, parameters, statements), start, c.Previous);
        _notes?.EndRoutine(_isBroken, GesRoutineKind.ChangeRequestHandler, typeName, typeName, handler);
        return handler;
    }

    // A `matching` filter is a conjunction of groups: a single tag is required, a `|` group needs one of its tags.
    // `without` filters hold no `|`, which the syntax validator reports.
    // Sets beside the ordered tag lists keep long filters linear.
    private sealed class TagSets
    {
        internal HashSet<string> Group { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> Required { get; } = new(StringComparer.Ordinal);
        internal HashSet<string> Excluded { get; } = new(StringComparer.Ordinal);
    }

    private void BindTagFilter(GesSyntaxNode node, List<string> requiredTags, List<string> excludedTags, ref List<List<string>>? alternatives, TagSets sets)
    {
        var c = new Cursor(this, node);
        var matching = c.Advance().Kind == Matching;
        var group = new List<string>();
        do
        {
            group.Clear();
            sets.Group.Clear();
            do
            {
                c.SkipNewLines();
                var normalized = GameEventScriptMessage.NormalizeTagName(c.Expect(Tag).Text[1..]);
                if (normalized.Length > 0 && sets.Group.Add(normalized)) group.Add(normalized);
                c.SkipNewLines();
            }
            while (c.Match(OperatorCollectionUnion));

            if (group.Count > 1 && matching)
            {
                (alternatives ??= []).Add([.. group]);
                continue;
            }

            var tags = matching ? requiredTags : excludedTags;
            var seen = matching ? sets.Required : sets.Excluded;
            foreach (var tag in group)
                if (seen.Add(tag)) tags.Add(tag);
        }
        while (c.Match(Comma));
    }

    // Drops every group that a required tag or a smaller or earlier equal group already satisfies, so duplicates and
    // absorbed groups vanish; the kept groups keep their source order.
    private static List<IReadOnlyList<string>>? ReduceTagAlternatives(List<string> requiredTags, List<List<string>>? alternatives)
    {
        if (alternatives is null) return null;
        var required = new HashSet<string>(requiredTags, StringComparer.Ordinal);
        var kept = new List<IReadOnlyList<string>>();
        if (alternatives.Count == 1)
        {
            if (!ContainsAny(required, alternatives[0])) kept.Add(alternatives[0]);
            return kept;
        }

        // Tags become dense numbers. A group satisfied by a required tag is dropped, and of equal groups the first stays.
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var counts = new List<int>();
        var groups = new List<(List<string> Tags, int[] Ids)>();
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in alternatives)
        {
            if (ContainsAny(required, group)) continue;
            var groupIds = new int[group.Count];
            for (var tag = 0; tag < group.Count; tag++)
            {
                if (!ids.TryGetValue(group[tag], out var id))
                {
                    ids.Add(group[tag], id = ids.Count);
                    counts.Add(0);
                }

                groupIds[tag] = id;
            }

            Array.Sort(groupIds);
            if (!unique.Add(string.Join(",", groupIds))) continue;
            foreach (var id in groupIds) counts[id]++;
            groups.Add((group, groupIds));
        }

        // A group is absorbed by a smaller group whose tags it all contains, so it contains that group's rarest tag:
        // candidates are listed under it, and a group's shared tags do not make every group a candidate.
        var byRarestTag = new List<int>?[ids.Count];
        var signatures = new ulong[groups.Count];
        for (var index = 0; index < groups.Count; index++)
        {
            var rarest = groups[index].Ids[0];
            foreach (var id in groups[index].Ids)
            {
                if (counts[id] < counts[rarest]) rarest = id;
                signatures[index] |= 1UL << (id & 63);
            }

            (byRarestTag[rarest] ??= []).Add(index);
        }

        var marks = new int[ids.Count];
        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index].Ids;
            foreach (var id in group) marks[id] = index + 1;
            var absorbed = false;
            for (var tag = 0; tag < group.Length && !absorbed; tag++)
            {
                var candidates = byRarestTag[group[tag]];
                if (candidates is null) continue;
                for (var position = 0; position < candidates.Count && !absorbed; position++)
                {
                    var other = candidates[position];
                    var candidate = groups[other].Ids;
                    // Distinct groups of equal size never contain each other; the signature rejects most others at once.
                    absorbed = candidate.Length < group.Length && (signatures[other] & ~signatures[index]) == 0 && Contains(marks, index + 1, candidate);
                }
            }

            if (!absorbed) kept.Add(groups[index].Tags);
        }

        return kept.Count == 0 ? null : kept;
    }

    private static bool ContainsAny(HashSet<string> set, List<string> tags)
    {
        foreach (var tag in tags)
            if (set.Contains(tag)) return true;
        return false;
    }

    private static bool Contains(int[] marks, int mark, int[] tags)
    {
        foreach (var id in tags)
            if (marks[id] != mark) return false;
        return true;
    }

    private static string CanonicalTypeName(string typeName) => typeName switch
    {
        "Record" => "record",
        "Nothing" => "nothing",
        "Failure" => "failure",
        "Boolean" => "boolean",
        "Number" => "number",
        "Percentage" => "percentage",
        "Vector" => "vector",
        "Point" => "point",
        "Series" => "series",
        "Range" => "range",
        "Message" => "message",
        "Handler" => "handler",
        "Type" => "type",
        "HandlerSet" => "handlerSet",
        "Tag" => "tag",
        "Text" => "text",
        "List" => "list",
        "Map" => "map",
        "Dice" => "dice",
        "Bytes" => "bytes",
        "Instant" => "instant",
        "DateTime" => "dateTime",
        "Date" => "date",
        "Time" => "time",
        "YearWeek" => "yearWeek",
        "YearMonth" => "yearMonth",
        "Duration" => "duration",
        _ => typeName
    };

    private string BindTypeName(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        // A handle type keeps its `@` and `~`; a union joins its alternatives with `|`, such as `@Drone|:Number`.
        if (c.Is(HandleTypeName) || c.PeekSignificant(1).Kind == OperatorCollectionUnion)
        {
            var alternatives = new StringBuilder();
            while (true)
            {
                alternatives.Append(c.Is(HandleTypeName) ? c.Advance().Text : CanonicalTypeName(c.Expect(TypeName).Text[1..]));
                if (!c.Match(OperatorCollectionUnion)) return alternatives.ToString();
                c.SkipNewLines();
                alternatives.Append('|');
            }
        }

        var typeName = c.Expect(TypeName).Text[1..];
        if (!c.Is(LeftParen)) return CanonicalTypeName(typeName);

        // Only a quantity type owns a parenthesized unit, such as `:Quantity(m/s)`.
        c.Advance();
        c.SkipNewLines();
        var unit = new StringBuilder();
        var depth = 0;
        while (!c.Is(RightParen) || depth > 0)
        {
            if (c.Is(LeftParen)) depth++;
            else if (c.Is(RightParen)) depth--;
            var part = c.Advance();
            unit.Append(part.Kind == SuperscriptInteger ? part.Text == "2" ? "²" : "³" : part.Text);
            c.SkipNewLines();
        }

        c.Expect(RightParen);
        return $"quantity:{unit}";
    }

    // The body of a declaration. One whose blocks may be other ones starts with a node that says so.
    private List<GesStatementNode> BindBody(GesSyntaxNode node)
    {
        var statements = BindBlock(node);
        if (_isBroken) statements.Insert(0, Set(new GesErrorStatementNode(), _tokens[node.FirstToken], _tokens[node.FirstToken]));
        return statements;
    }

    private List<GesStatementNode> BindBlock(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var statements = new List<GesStatementNode>();
        c.Expect(LeftBrace);
        c.SkipSeparators();
        while (c.Node is { } statement)
        {
            c.TakeNode();
            if (statement.Kind == NodeKind.TryStatement) statements.AddRange(BindTry(statement));
            else statements.Add(BindStatement(statement));
            c.SkipSeparators();
        }

        // A source that is nested too deeply ends in an error node, without the braces around it.
        if (!c.Match(RightBrace) && _tree.Diagnostics.Count == 0) throw Mismatch(node.EndToken);
        return statements;
    }

    private GesStatementNode BindStatement(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        switch (node.Kind)
        {
            case NodeKind.Error: return Set(new GesErrorStatementNode(), _tokens[node.FirstToken], _tokens[Math.Max(node.EndToken - 1, node.FirstToken)]);
            case NodeKind.AssemblyBlock:
            {
                c.ExpectWord("asm");
                var block = BindAssemblyBlock(ref c, null);
                return Merge(new GesAssemblyStatementNode(block), block);
            }
            case NodeKind.SeededRandomStatement:
            {
                var start = c.Expect(KeywordRandom);
                c.SkipNewLines();
                c.Expect(With);
                c.SkipNewLines();
                var seed = Expression(ref c);
                var body = BindBody(ref c);
                return Drawing(Set(new GesSeededRandomStatementNode(seed, body), start, c.Previous));
            }
            case NodeKind.EmitStatement or NodeKind.PublishStatement:
            {
                var start = c.Advance();
                var kind = start.Kind == Emit ? GesPublishStatementKind.Emit : GesPublishStatementKind.Publish;
                c.SkipNewLines();
                // A statement's delayed send starts at `after`; a send expression as the sent value, as in
                // `emit emit Done()`, starts with its own keyword and binds as an ordinary value.
                if (c.IsNode(NodeKind.SendExpression) && c.Current.Kind is not (Emit or Publish))
                {
                    var send = BindSend(c.TakeNode(), kind, start);
                    return Set(new GesExpressionStatementNode(send), start, c.Previous);
                }

                var message = Expression(ref c);
                _notes?.Send(message);
                var tags = OptionalTags(ref c);
                return Set(new GesPublishStatementNode(kind, message, tags), start, c.Previous);
            }
            case NodeKind.TransactionBlock: return BindTransaction(node, null);
            case NodeKind.VerbStatement: return BindVerb(node);
            case NodeKind.DecisionStatement:
            {
                var start = c.Advance();
                var accept = start.Text == "accept";
                var detail = !accept && c.Is(Tag) ? GameEventScriptMessage.NormalizeTagName(c.Advance().Text[1..]) : null;
                return Set(new GesDecisionStatementNode(accept, detail), start, c.Previous);
            }
            case NodeKind.ReturnStatement:
            {
                var start = c.Advance();
                var result = c.AtEnd ? null : Expression(ref c);
                return Set(new GesReturnStatementNode(result), start, c.Previous);
            }
            case NodeKind.FailStatement:
            {
                var fail = BindFail(node);
                return Merge(new GesExpressionStatementNode(fail), fail);
            }
            case NodeKind.RefusalStatement:
            {
                var start = c.Advance();
                var entry = Expression(ref c);
                List<GesRefusalStep>? place = null;
                if (c.MatchWord("at"))
                {
                    c.SkipNewLines();
                    place = [];
                    do
                    {
                        var name = c.Expect(Identifier).Text;
                        GesExpressionNode? index = null;
                        if (c.Match(LeftBracket))
                        {
                            c.SkipNewLines();
                            index = Expression(ref c);
                            c.SkipNewLines();
                            c.Expect(RightBracket);
                        }

                        place.Add(new GesRefusalStep(name, index));
                    }
                    while (c.Match(Dot));
                }

                string? detail = null;
                if (c.Match(With))
                {
                    c.SkipNewLines();
                    detail = GameEventScriptMessage.NormalizeTagName(c.Expect(Tag).Text[1..]);
                }

                return Set(new GesRefusalStatementNode(entry, place, detail), start, c.Previous);
            }
            case NodeKind.LetStatement:
            {
                var start = c.Expect(Let);
                var identifier = c.Expect(Identifier).Text;
                c.Expect(Be);
                c.SkipNewLines();
                if (c.IsNode(NodeKind.TransactionBlock))
                {
                    var transaction = BindTransaction(c.TakeNode(), identifier);
                    return Set(transaction, start, c.Previous);
                }

                var expression = AssemblyOrExpression(ref c, identifier);
                if (expression is GesMessageLiteralExpressionNode message) _notes?.Known(identifier, message);
                return Set(new GesLetStatementNode(identifier, expression), start, c.Previous);
            }
            case NodeKind.IfStatement: return BindIf(node);
            case NodeKind.ForStatement: return BindFor(node, nested: false);
            case NodeKind.ExpressionStatement:
            {
                var expression = Expression(ref c);
                return Merge(new GesExpressionStatementNode(expression), expression);
            }
            default: throw Mismatch(node.FirstToken);
        }
    }

    private GesTransactionStatementNode BindTransaction(GesSyntaxNode node, string? binding)
    {
        var c = new Cursor(this, node);
        var start = c.Expect(Transaction);
        c.SkipNewLines();
        var overwrite = c.MatchWord("overwrite");
        c.SkipNewLines();
        GesExpressionNode? key = null;
        if (c.MatchWord("keyed"))
        {
            c.ExpectWord("by");
            c.SkipNewLines();
            key = Expression(ref c);
            c.SkipNewLines();
        }

        var statements = BindBlock(c.TakeNode(NodeKind.Block));
        return Set(new GesTransactionStatementNode(overwrite, key, statements, binding), start, c.Previous);
    }

    private GesVerbStatementNode BindVerb(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Advance();
        GesExpressionNode path;
        GesExpressionNode? value = null;
        GesVerbKind verb;
        switch (start.Text)
        {
            case "set":
                verb = GesVerbKind.Set;
                path = VerbOperand(ref c);
                c.Expect(To);
                value = VerbOperand(ref c);
                break;
            case "add" or "append":
                verb = start.Text == "add" ? GesVerbKind.Add : GesVerbKind.Append;
                value = VerbOperand(ref c);
                c.Expect(To);
                path = VerbOperand(ref c);
                break;
            case "subtract":
                verb = GesVerbKind.Subtract;
                value = VerbOperand(ref c);
                c.ExpectWord("from");
                path = VerbOperand(ref c);
                break;
            case "scale":
                verb = GesVerbKind.Scale;
                path = VerbOperand(ref c);
                c.ExpectWord("by");
                value = VerbOperand(ref c);
                break;
            case "raise" or "lower":
                verb = start.Text == "raise" ? GesVerbKind.Raise : GesVerbKind.Lower;
                path = VerbOperand(ref c);
                c.Expect(To);
                c.ExpectWord("at");
                c.ExpectWord(verb == GesVerbKind.Raise ? "least" : "most");
                value = VerbOperand(ref c);
                break;
            default:
                verb = GesVerbKind.Remove;
                if (c.IsWord("first") && c.PeekSignificant(1).IsWord("from"))
                {
                    c.Advance();
                    c.ExpectWord("from");
                    verb = GesVerbKind.RemoveFirst;
                }

                path = VerbOperand(ref c);
                break;
        }

        return Set(new GesVerbStatementNode(verb, path, value), start, c.Previous);
    }

    private GesExpressionNode VerbOperand(ref Cursor c)
    {
        c.SkipNewLines();
        return Expression(ref c);
    }

    private IReadOnlyList<GesExpressionNode> OptionalTags(ref Cursor c)
    {
        if (!c.IsNode(NodeKind.TagClause)) return [];
        var t = new Cursor(this, c.TakeNode());
        t.Expect(With);
        var tags = new List<GesExpressionNode>();
        do
        {
            t.SkipNewLines();
            tags.Add(Expression(ref t));
            t.SkipNewLines();
        }
        while (t.Match(Comma));

        return tags;
    }

    private GesIfStatementNode BindIf(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Expect(If);
        var conditions = new List<GesIfConditionNode>();
        do
        {
            c.SkipNewLines();
            if (c.IsNode(NodeKind.Block) && conditions.Count > 0) break;
            var condition = new Cursor(this, c.TakeNode(NodeKind.IfCondition));
            var conditionStart = condition.Current;
            string? binding = null;
            if (condition.Match(Let))
            {
                binding = condition.Expect(Identifier).Text;
                condition.Expect(Be);
            }

            var value = Expression(ref condition);
            if (binding is not null && value is GesMessageLiteralExpressionNode message) _notes?.Known(binding, message);
            conditions.Add(Set(new GesIfConditionNode(value, binding), conditionStart, condition.Previous));
            c.SkipNewLines();
        }
        while (c.Match(Semicolon));

        _notes?.EnterGuard(conditions);
        var thenBody = BindBody(ref c);
        _notes?.LeaveGuard();
        GesStatementBodyNode? elseBody = null;
        c.SkipNewLines();
        if (c.IsNode(NodeKind.ElseClause))
        {
            var e = new Cursor(this, c.TakeNode());
            e.Expect(Else);
            elseBody = BindBody(ref e);
        }

        return Set(new GesIfStatementNode(conditions, thenBody, elseBody), start, c.Previous);
    }

    private GesForStatementNode BindFor(GesSyntaxNode node, bool nested)
    {
        var c = new Cursor(this, node);
        // A nested clause starts with `and`; its range starts at the last token before its bindings, as in the parser.
        c.Advance();
        if (nested) c.SkipNewLines();
        var start = c.Previous;
        var (identifier, bindings) = BindingNames(ref c);
        c.SkipNewLines();
        GesIterationSourceNode source;
        if (c.Match(In))
        {
            c.SkipNewLines();
            var sourceStart = c.Current;
            source = Set(new GesCollectionIterationSourceNode(Expression(ref c)), sourceStart, c.Previous);
        }
        else
        {
            source = BindRangeSource(c.TakeNode(NodeKind.RangeExpression));
        }

        c.SkipNewLines();
        GesStatementBodyNode body;
        if (c.IsNode(NodeKind.ForStatement))
        {
            var inner = BindFor(c.TakeNode(), nested: true);
            body = Set(new GesStatementBodyNode(false, [inner]), start, c.Previous);
        }
        else body = BindBody(ref c);

        return Set(new GesForStatementNode(identifier, source, body) { BindingNames = bindings }, start, c.Previous);
    }

    private GesRangeIterationSourceNode BindRangeSource(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var from = c.Advance();
        return Set(new GesRangeIterationSourceNode(BindRangeCore(ref c)), from, c.Previous);
    }

    private GesStatementBodyNode BindBody(ref Cursor c)
    {
        var start = c.Current;
        c.SkipNewLines();
        if (c.IsNode(NodeKind.Block))
        {
            var statements = BindBlock(c.TakeNode());
            return Set(new GesStatementBodyNode(true, statements), start, c.Previous);
        }

        var node = c.TakeNode();
        return Set(new GesStatementBodyNode(false, node.Kind == NodeKind.TryStatement ? BindTry(node) : [BindStatement(node)]), start, c.Previous);
    }

    // `try let x be E on failure as reason, details { … }` is `let x be E` and an `if x is failure` whose body first binds the
    // names it is given. `try E` binds its value to a name no source can write.
    private GesStatementNode[] BindTry(GesSyntaxNode node)
    {
        var c = new Cursor(this, node);
        var start = c.Advance();
        GesLetStatementNode let;
        // The Syntax validator has rejected a transaction or a send in place of the expression; its block still binds, for the diagnostics in it.
        if (c.IsNode(NodeKind.LetStatement))
        {
            var statement = c.TakeNode();
            if (BindStatement(statement) is GesLetStatementNode bound) let = bound;
            else
            {
                var rejected = new Cursor(this, statement);
                var first = rejected.Advance();
                let = Set(new GesLetStatementNode(rejected.Expect(Identifier).Text, Set(new GesNothingLiteralExpressionNode(), first, first)), first, rejected.Previous);
            }
        }
        else
        {
            var first = c.Current;
            GesExpressionNode value;
            if (c.IsNode(NodeKind.TransactionBlock) || c.IsNode(NodeKind.EmitStatement) || c.IsNode(NodeKind.PublishStatement))
            {
                c.TakeNode();
                value = Set(new GesNothingLiteralExpressionNode(), first, c.Previous);
            }
            else value = Expression(ref c);

            let = Set(new GesLetStatementNode(GesLetStatementNode.HiddenPrefix + node.FirstToken, value), first, c.Previous);
        }

        c.SkipNewLines();
        var on = c.Expect(On);
        c.SkipNewLines();
        c.ExpectWord("failure");
        var last = c.Previous;
        c.SkipNewLines();
        var tried = Set(new GesIdentifierExpressionNode(let.Identifier), on, last);
        var statements = new List<GesStatementNode>();
        if (c.Match(As))
        {
            c.SkipNewLines();
            var reason = c.Expect(Identifier);
            statements.Add(Set(new GesLetStatementNode(reason.Text, Set(new GesUnaryExpressionNode(GesUnaryOperator.FailureOf, tried), reason, reason)), reason, reason));
            if (c.Match(Comma))
            {
                c.SkipNewLines();
                var details = c.Expect(Identifier);
                statements.Add(Set(new GesLetStatementNode(details.Text, Set(new GesUnaryExpressionNode(GesUnaryOperator.FailureDetailsOf, tried), details, details)), details, details));
            }

            c.SkipNewLines();
        }

        var bodyStart = c.Current;
        statements.AddRange(BindBlock(c.TakeNode(NodeKind.Block)));
        var body = Set(new GesStatementBodyNode(true, statements), bodyStart, c.Previous);
        var condition = Set(new GesIfConditionNode(Set(new GesUnaryExpressionNode(GesUnaryOperator.IsFailure, tried), on, last)), on, last);
        return [let, Set(new GesIfStatementNode([condition], body, null), start, c.Previous)];
    }

    private (string Identifier, IReadOnlyList<string> Names) BindingNames(ref Cursor c)
    {
        var identifier = c.Expect(Identifier).Text;
        if (!c.Is(Comma)) return (identifier, []);
        var names = new List<string> { identifier };
        while (c.Match(Comma))
        {
            c.SkipNewLines();
            names.Add(c.Expect(Identifier).Text);
        }

        return (identifier, names);
    }

    private GesExpressionNode AssemblyOrExpression(ref Cursor c, string output, bool predicate = false)
    {
        if (!c.IsNode(NodeKind.AssemblyBlock)) return Expression(ref c);
        var a = new Cursor(this, c.TakeNode());
        a.ExpectWord("asm");
        var block = BindAssemblyBlock(ref a, output) with { Predicate = predicate };
        return Merge(new GesAssemblyExpressionNode(block), block);
    }
}
