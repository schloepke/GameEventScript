// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using static GameEventScript.Syntax.GesTokenKind;
using NodeKind = GameEventScript.Syntax.GesSyntaxNodeKind;

namespace GameEventScript.Syntax;

// Checks the rules of one source that need no other source, store or runtime: the spelling of names and labels,
// repeated parameters, arguments, fields and bindings, shadowing, variables without a visible binding, the forms of
// system endpoints and removed type names.
// The diagnostics come in source order, at one position in the order of the checks.
internal static class GesSyntaxValidator
{
    internal const string InvalidIdentifierCase = "validate.invalidIdentifierCase";
    internal const string InvalidMessageCase = "validate.invalidMessageCase";
    internal const string InvalidTypeConstructor = "validate.invalidTypeConstructor";
    internal const string DuplicateVariable = "validate.duplicateVariable";
    internal const string DuplicateType = "validate.duplicateType";
    internal const string ShadowedVariable = "validate.shadowedVariable";
    internal const string DuplicateDefinitionParameter = "validate.duplicateDefinitionParameter";
    internal const string DuplicateHandlerParameter = "validate.duplicateHandlerParameter";
    internal const string DuplicatePublishArgument = "validate.duplicatePublishArgument";
    internal const string UnresolvedVariable = "validate.unresolvedVariable";
    internal const string InvalidTagFilter = "validate.invalidTagFilter";
    internal const string VerbOutsideTransaction = "validate.verbOutsideTransaction";
    internal const string ForbiddenInTransaction = "validate.forbiddenInTransaction";
    internal const string BoundEntryArgument = "validate.boundEntryArgument";
    internal const string ForbiddenInChangeRequest = "validate.forbiddenInChangeRequest";
    internal const string UndecidedChangeRequest = "validate.undecidedChangeRequest";
    internal const string InvalidChangeRequestHandler = "validate.invalidChangeRequestHandler";
    internal const string FunctionEffect = "validate.functionEffect";
    internal const string ReturnOutsideFunction = "validate.returnOutsideFunction";
    internal const string UnreachableStatement = "validate.unreachableStatement";
    internal const string FailOutsideFunction = "validate.failOutsideFunction";
    internal const string InvalidTry = "validate.invalidTry";
    internal const string InvalidPredicate = "validate.invalidPredicate";

    // The error nodes of a source with syntax errors report nothing, and what one of them may explain is left out. The positions of the
    // variables and of the targets of calls that name no visible binding are added to `unbound`, with true for those that a syntax error may
    // explain; a variable that a broken statement may bind counts as one too.
    internal static IReadOnlyList<GesSyntaxDiagnostic> Validate(GesSyntaxTree tree, Dictionary<(int Line, int Column), bool>? unbound = null) => new Walker(tree, unbound).Run();

    // Whether an instruction of inline assembly draws from the host's random generator or changes it.
    internal static bool IsRandomInstruction(string name)
        => name is "Chance" or "RandomTake" or "RandomTakeFloat" or "RandomPush" or "RandomPushConstant" or "RandomPop" or "CreateDice" or "OneRandom" or "TakeRandom" or "OneWeighted" or "TakeWeighted" or "Shuffle";

    // A scope of the binding rules: a let binding repeats only within its own scope, and a binding shadows any visible one.
    private sealed class Scope(Scope? parent = null)
    {
        // Most block scopes declare nothing and most binder scopes one name, so the set exists only from the second name on.
        private string? _first;
        private HashSet<string>? _names;

        internal Scope? Parent { get; } = parent;

        internal void Declare(string name)
        {
            if (_first is null) _first = name;
            else if (_first != name) (_names ??= new HashSet<string>(StringComparer.Ordinal)).Add(name);
        }

        internal bool ContainsCurrent(string name) => _first == name || _names?.Contains(name) == true;

        internal bool ContainsVisible(string name)
        {
            for (var scope = this; scope is not null; scope = scope.Parent)
                if (scope.ContainsCurrent(name)) return true;
            return false;
        }

        internal bool ContainsInAncestor(string name) => Parent?.ContainsVisible(name) == true;
    }

    private sealed class Walker(GesSyntaxTree tree, Dictionary<(int Line, int Column), bool>? unbound)
    {
        private readonly IReadOnlyList<GesToken> _tokens = tree.Tokens;
        private readonly IReadOnlyList<GesSyntaxRole> _roles = tree.Roles;
        private readonly List<(GesSyntaxDiagnostic Diagnostic, int Line, int Column, int Order)> _found = [];
        private string _module = string.Empty;
        // The transaction blocks around the current statement; a block admits no send, cancel or nested block.
        private int _transactionDepth;
        // Whether the current statement is in a change request handler, whose forbidden statements report only that.
        private bool _changeRequest;
        // Whether the walk is in a function, a predicate or a record, where effects report only that.
        private bool _effectFree;
        // Whether the walk is in the body of a function or a predicate, which `fail` ends.
        private bool _callable;
        // What syntax errors leave unknown about the current declaration, null without one in or beside it.
        private GesBrokenDeclaration? _broken;

        internal IReadOnlyList<GesSyntaxDiagnostic> Run()
        {
            _module = tree.ModuleName();

            for (var index = 0; index < tree.Root.Children.Count; index++)
            {
                var declaration = tree.Root.Children[index];
                _broken = GesBrokenDeclaration.Of(tree, index);
                switch (declaration.Kind)
                {
                    case NodeKind.RecordDefinition: Record(declaration); break;
                    case NodeKind.PredicateDefinition: Callable(declaration, "Predicate", GesSyntaxSymbolKind.Predicate); break;
                    // An exported function starts with the word `export`.
                    case NodeKind.FunctionDefinition: Callable(declaration, "Function", GesSyntaxSymbolKind.Function, _tokens[declaration.FirstToken].Kind != Function); break;
                    case NodeKind.EventHandler: Handler(declaration); break;
                    case NodeKind.ChangeRequestHandler: ChangeRequestHandler(declaration); break;
                }
            }

            _found.Sort((left, right) =>
                left.Line != right.Line ? left.Line.CompareTo(right.Line) :
                left.Column != right.Column ? left.Column.CompareTo(right.Column) :
                left.Order.CompareTo(right.Order));
            var result = new GesSyntaxDiagnostic[_found.Count];
            for (var index = 0; index < result.Length; index++) result[index] = _found[index].Diagnostic;
            return result;
        }

        // Diagnostics ---------------------------------------------------------------------------------------------

        private void Report(string code, string message, string? symbol, GesSyntaxSymbolKind kind, (int Start, int End) anchor)
        {
            if (_broken is not null && DependsOnBlocks(code)) return;
            // A node without a range of its own reports at the whole source.
            if (anchor.Start < 0) anchor = (0, _tokens.Count > 1 ? _tokens.Count - 2 : 0);
            var start = _tokens[anchor.Start];
            var end = _tokens[anchor.End];
            var diagnostic = new GesSyntaxDiagnostic(code, message, start.Line, start.Column, end.EndLine, end.EndColumn, _module, string.IsNullOrEmpty(symbol) ? null : symbol, kind);
            _found.Add((diagnostic, start.Line, start.Column, _found.Count));
        }

        // Whether a finding depends on the block a statement stands in, which nobody knows beside a syntax error.
        private static bool DependsOnBlocks(string code)
            => code is DuplicateVariable or ShadowedVariable or UnreachableStatement or FunctionEffect or ReturnOutsideFunction or FailOutsideFunction or VerbOutsideTransaction or ForbiddenInTransaction or
                ForbiddenInChangeRequest or UndecidedChangeRequest;

        private void Shadow(string name, (int, int) anchor)
            => Report(ShadowedVariable, $"Binding '{name}' shadows a binding from an enclosing scope", name, GesSyntaxSymbolKind.Variable, anchor);

        private void RemovedType(string typeName, (int, int) anchor)
        {
            // Integer and float are numeric checks or casts, never type references.
            var message = typeName switch
            {
                "optional" => "Type ':optional' is not supported; use nothing to represent absence.",
                "set" => "Type ':set' is not supported; use lists or key-only maps.",
                "uuid" => "Type ':Uuid' is not supported; use ':Text' or ':Number' ids in scripts.",
                "Integer" or "Float" => $"Type ':{typeName}' is not a type; use 'as :Number' to convert or 'is integer' / 'is fractional' to check.",
                "ref" => "Type ':ref' is not supported.",
                _ => null,
            };
            if (message is not null) Report(InvalidTypeConstructor, message, typeName, GesSyntaxSymbolKind.Type, anchor);
        }

        // Tree access ---------------------------------------------------------------------------------------------

        private string Text(int token) => _tokens[token].Text;

        // The tokens of a node from its first to its last.
        private static (int, int) Span(GesSyntaxNode node) => (node.FirstToken, node.EndToken - 1);

        // The diagnostic range of an expression node.
        private static (int, int) Range(GesSyntaxNode node) => (node.RangeStart, node.RangeEnd);

        // The diagnostic range of an expression node, or every token of a statement, which has none.
        private static (int, int) Anchor(GesSyntaxNode node) => node.RangeStart < 0 ? Span(node) : Range(node);

        private int OwnToken(GesSyntaxNode node, GesSyntaxRole role)
        {
            var child = 0;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                while (child < node.Children.Count && node.Children[child].EndToken <= token) child++;
                if (child < node.Children.Count && node.Children[child].FirstToken <= token) continue;
                if (_roles[token] == role) return token;
            }

            return -1;
        }

        private List<int> OwnTokens(GesSyntaxNode node, GesSyntaxRole role)
        {
            var result = new List<int>();
            var child = 0;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                while (child < node.Children.Count && node.Children[child].EndToken <= token) child++;
                if (child < node.Children.Count && node.Children[child].FirstToken <= token) continue;
                if (_roles[token] == role) result.Add(token);
            }

            return result;
        }

        private static GesSyntaxNode? Child(GesSyntaxNode node, NodeKind kind)
        {
            foreach (var child in node.Children)
                if (child.Kind == kind) return child;
            return null;
        }

        private static bool IsExpression(GesSyntaxNode node)
            => node.Kind is not (NodeKind.TypeReference or NodeKind.Argument or NodeKind.TagClause or NodeKind.ChoiceBranch or NodeKind.CollectionSelector or NodeKind.MapEntry or
                NodeKind.ObjectPattern or NodeKind.ObjectPatternEntry or NodeKind.DicePattern or NodeKind.Parameter or NodeKind.ParameterList or NodeKind.Block or NodeKind.Error);

        // Declarations --------------------------------------------------------------------------------------------

        private void Record(GesSyntaxNode node)
        {
            var reference = Child(node, NodeKind.TypeReference)!;
            var written = Text(reference.FirstToken)[1..];
            var typeName = GesText.CanonicalTypeName(written);
            RemovedType(typeName, Span(node));
            // A built-in type, such as `:Tag` or `:Quantity(m)`, already defines its name.
            if (typeName != written || reference.EndToken > reference.FirstToken + 1) Report(DuplicateType, $"Type ':{written}' is a built-in type", written, GesSyntaxSymbolKind.Type, Span(node));
            Effects(node, "A record's computed fields, defaults and bounds");
            _effectFree = true;
            var fields = new List<(GesSyntaxNode Node, string Name)>();
            var scope = new Scope();
            foreach (var field in node.Children)
            {
                if (field.Kind != NodeKind.RecordField) continue;
                var nameToken = OwnToken(field, GesSyntaxRole.Field);
                if (nameToken < 0) nameToken = OwnToken(field, GesSyntaxRole.UnlabeledField);
                fields.Add((field, Text(nameToken)));
                scope.Declare(Text(nameToken));
            }

            for (var index = 0; index < fields.Count; index++)
            {
                var (field, name) = fields[index];
                if (!GesText.IsArgumentLabel(name)) Report(InvalidIdentifierCase, "Field names must start with a lowercase ASCII letter and contain only ASCII letters or digits", name, GesSyntaxSymbolKind.Variable, Span(field));
                for (var earlier = 0; earlier < index; earlier++)
                {
                    if (fields[earlier].Name != name) continue;
                    Report(DuplicateVariable, $"Record ':{typeName}' declares field '{name}' more than once", name, GesSyntaxSymbolKind.Variable, Span(field));
                    break;
                }

                Elements(field, scope, validate: true, shadow: true);
            }

            _effectFree = false;
        }

        private List<(GesSyntaxNode Node, int Name, bool Labeled, bool MessageName)> Parameters(GesSyntaxNode? list)
        {
            var result = new List<(GesSyntaxNode, int, bool, bool)>();
            if (list is null) return result;
            foreach (var parameter in list.Children)
            {
                if (parameter.Kind != NodeKind.Parameter) continue;
                var name = OwnToken(parameter, GesSyntaxRole.Parameter);
                if (name >= 0) result.Add((parameter, name, true, false));
                else result.Add((parameter, OwnToken(parameter, GesSyntaxRole.UnlabeledParameter), false, false));
            }

            return result;
        }

        private void CheckParameters(List<(GesSyntaxNode Node, int Name, bool Labeled, bool MessageName)> parameters, string kind, string name, GesSyntaxSymbolKind symbolKind, string duplicateCode)
        {
            foreach (var (parameter, nameToken, labeled, messageName) in parameters)
            {
                var local = Text(nameToken);
                var anchor = messageName ? (nameToken, parameter.EndToken - 1) : Span(parameter);
                if (!GesText.IsIdentifier(local)) Report(InvalidIdentifierCase, $"{kind} '{name}' declares an invalid parameter name '{local}'", name, symbolKind, anchor);
                if (labeled && !GesText.IsArgumentLabel(local)) Report(InvalidIdentifierCase, $"{kind} '{name}' declares an invalid external parameter label '{local}'", name, symbolKind, anchor);
            }

            // Only two or more parameters can repeat a name.
            if (parameters.Count < 2) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (parameter, nameToken, _, messageName) in parameters)
            {
                var local = Text(nameToken);
                if (seen.Add(local) || !reported.Add(local)) continue;
                Report(duplicateCode, $"{kind} '{name}' declares parameter '{local}' more than once", name, symbolKind, messageName ? (nameToken, parameter.EndToken - 1) : Span(parameter));
            }
        }

        private void Callable(GesSyntaxNode node, string kind, GesSyntaxSymbolKind symbolKind, bool exported = false)
        {
            var name = Text(OwnToken(node, GesSyntaxRole.Callable));
            if (!GesText.IsCallableName(name)) Report(InvalidIdentifierCase, $"{kind} names must start with a lowercase ASCII letter and contain only ASCII letters or digits", name, symbolKind, Span(node));
            // `x is failure` asks for a failure, so no test could call such a predicate.
            if (name == "failure" && symbolKind == GesSyntaxSymbolKind.Predicate) Report(InvalidPredicate, "A predicate cannot be named 'failure'; 'is failure' asks for a failure", name, symbolKind, Span(node));
            var parameters = Parameters(Child(node, NodeKind.ParameterList));
            CheckParameters(parameters, kind, name, symbolKind, DuplicateDefinitionParameter);
            var scope = new Scope();
            foreach (var parameter in parameters) scope.Declare(Text(parameter.Name));
            // Only the application calls an exported function, which may do what a handler may.
            if (!exported) Effects(node, kind == "Function" ? "A function" : "A predicate");
            _effectFree = !exported;
            _callable = true;
            if (Child(node, NodeKind.Block) is { } block)
            {
                var shadow = new Scope();
                foreach (var parameter in parameters) shadow.Declare(Text(parameter.Name));
                Statements(block, scope, shadow);
            }
            else Elements(node, scope, validate: true, shadow: true);
            _callable = false;
            _effectFree = false;
        }

        // Reports the outermost statements and expressions that send, change timers or subscriptions or write stores, which only a
        // handler does (specs/Language.md#functions-and-predicates).
        private void Effects(GesSyntaxNode node, string owner)
        {
            foreach (var child in node.Children)
            {
                var effect = child.Kind switch
                {
                    NodeKind.TransactionBlock or NodeKind.VerbStatement => "write stores",
                    NodeKind.EmitStatement or NodeKind.PublishStatement or NodeKind.SendExpression => "send messages",
                    NodeKind.CancelExpression => "cancel sends",
                    NodeKind.SubscribeExpression => "subscribe",
                    _ => null,
                };
                if (effect is not null) Effect(owner, effect, Anchor(child));
                else if (child.Kind == NodeKind.AssemblyBlock) AssemblyEffects(child, owner);
                else Effects(child, owner);
            }
        }

        // The instructions of an assembly block with an effect, each at its name.
        private void AssemblyEffects(GesSyntaxNode node, string owner)
        {
            foreach (var token in Instructions(node))
                if (AssemblyEffect(token) is { } effect) Effect(owner, effect, (token, token));
        }

        // The names of the instructions of an assembly block.
        private List<int> Instructions(GesSyntaxNode node)
        {
            var result = new List<int>();
            var child = 0;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                while (child < node.Children.Count && node.Children[child].EndToken <= token) child++;
                if (child < node.Children.Count && node.Children[child].FirstToken <= token) continue;
                if (_roles[token] == GesSyntaxRole.Opcode || _tokens[token].Kind is Emit or Publish) result.Add(token);
            }

            return result;
        }

        private string? AssemblyEffect(int token)
        {
            var name = Text(token);
            if (name == "CancelTimers") return "cancel sends";
            if (name is "Subscribe" or "Unsubscribe") return "subscribe";
            return _tokens[token].Kind is Emit or Publish || name.StartsWith("Emit", StringComparison.Ordinal) || name.StartsWith("Publish", StringComparison.Ordinal) ? "send messages" : null;
        }

        private void Effect(string owner, string effect, (int, int) anchor)
            => Report(FunctionEffect, $"{owner} cannot {effect}; only a handler has effects", null, GesSyntaxSymbolKind.Variable, anchor);

        private void Handler(GesSyntaxNode node)
        {
            var message = Text(OwnToken(node, GesSyntaxRole.MessageName));
            var asParameter = Child(node, NodeKind.Parameter);
            var parameters = asParameter is null ? Parameters(Child(node, NodeKind.ParameterList)) : [(asParameter, OwnToken(asParameter, GesSyntaxRole.Parameter), false, true)];
            var hasTags = Child(node, NodeKind.HandlerTagFilter) is not null;
            if (hasTags) CheckTagFilters(node, message);
            if (message == "initialization")
            {
                if (asParameter is not null || parameters.Count != 0)
                    Report(InvalidMessageCase, "System endpoint 'initialization' must use parameterless syntax", message, GesSyntaxSymbolKind.Handler, Span(node));
                else if (hasTags)
                    Report(InvalidMessageCase, "System endpoint 'initialization' cannot use tag filters", message, GesSyntaxSymbolKind.Handler, Span(node));
            }
            else if (message == "undeliverable")
            {
                if (asParameter is null) Report(InvalidMessageCase, "System endpoint 'undeliverable' must use 'as message' syntax", message, GesSyntaxSymbolKind.Handler, Span(node));
            }
            else
            {
                if (!GesText.IsMessageName(message)) Report(InvalidMessageCase, "Handler message names must be segments of ASCII letters or digits that start uppercase, joined by single underscores", message, GesSyntaxSymbolKind.Handler, Span(node));
            }

            CheckParameters(parameters, "Handler", message, GesSyntaxSymbolKind.Handler, DuplicateHandlerParameter);
            var validationScope = new Scope();
            var shadowScope = new Scope();
            foreach (var parameter in parameters)
            {
                validationScope.Declare(Text(parameter.Name));
                shadowScope.Declare(Text(parameter.Name));
            }

            Statements(Child(node, NodeKind.Block)!, validationScope, shadowScope);
        }

        // A change request handler takes one labeled parameter without a type, only decides and decides on every path
        // (specs/Language.md#change-requests).
        private void ChangeRequestHandler(GesSyntaxNode node)
        {
            const string name = "changeRequest";
            var parameters = Parameters(Child(node, NodeKind.ParameterList));
            if (parameters.Count != 1 || !parameters[0].Labeled || HasToken(parameters[0].Node, As))
                Report(InvalidChangeRequestHandler, "A change request handler takes exactly one parameter, without a type: on changeRequest(request) for @Type", name, GesSyntaxSymbolKind.Handler, Span(node));
            CheckParameters(parameters, "Handler", name, GesSyntaxSymbolKind.Handler, DuplicateHandlerParameter);
            var body = Child(node, NodeKind.Block)!;
            ForbiddenInRequest(body);
            if (!Decides(body)) Report(UndecidedChangeRequest, "Every path through a change request handler must end in 'accept' or 'reject'", name, GesSyntaxSymbolKind.Handler, Span(node));
            var validationScope = new Scope();
            var shadowScope = new Scope();
            foreach (var parameter in parameters)
            {
                validationScope.Declare(Text(parameter.Name));
                shadowScope.Declare(Text(parameter.Name));
            }

            _changeRequest = true;
            Statements(body, validationScope, shadowScope);
            _changeRequest = false;
        }

        private bool HasToken(GesSyntaxNode node, GesTokenKind kind)
        {
            for (var token = node.FirstToken; token < node.EndToken; token++)
                if (_tokens[token].Kind == kind) return true;
            return false;
        }

        // Reports the outermost statements and expressions that write stores, send or draw random values.
        private void ForbiddenInRequest(GesSyntaxNode node)
        {
            foreach (var child in node.Children)
            {
                var message = child.Kind switch
                {
                    NodeKind.TransactionBlock or NodeKind.VerbStatement => "A change request handler cannot write stores",
                    NodeKind.EmitStatement or NodeKind.PublishStatement or NodeKind.SendExpression or NodeKind.CancelExpression => "A change request handler cannot send messages",
                    NodeKind.SubscribeExpression => "A change request handler cannot subscribe",
                    NodeKind.RandomExpression or NodeKind.SeededRandomExpression or NodeKind.SeededRandomStatement or NodeKind.DiceExpression => "A change request handler cannot draw random values",
                    NodeKind.CollectionSelector when IsRandomSelector(child) => "A change request handler cannot draw random values",
                    _ when _tokens[child.FirstToken].Kind == IntrinsicChance && OwnsFirstToken(child) => "A change request handler cannot draw random values",
                    _ => null,
                };
                if (child.Kind == NodeKind.AssemblyBlock) ForbiddenInRequestAssembly(child);
                else if (message is null) ForbiddenInRequest(child);
                else Report(ForbiddenInChangeRequest, message, null, GesSyntaxSymbolKind.Variable, Anchor(child));
            }
        }

        // The instructions of an assembly block that send, subscribe or draw random values, each at its name.
        private void ForbiddenInRequestAssembly(GesSyntaxNode node)
        {
            foreach (var token in Instructions(node))
            {
                var what = AssemblyEffect(token) switch
                {
                    "subscribe" => "subscribe",
                    not null => "send messages",
                    _ => IsRandomInstruction(Text(token)) ? "draw random values" : null
                };
                if (what is not null) Report(ForbiddenInChangeRequest, $"A change request handler cannot {what}", null, GesSyntaxSymbolKind.Variable, (token, token));
            }
        }

        // Whether a selector starts with a selector word of its own; an index expression may start with one too, as
        // `:count.words(text)` does.
        private static bool OwnsFirstToken(GesSyntaxNode node) => node.Children.Count == 0 || node.Children[0].FirstToken != node.FirstToken;

        // `:shuffle`, `:choose … at random` and `:choose … weighted by` draw from the host's random generator.
        private bool IsRandomSelector(GesSyntaxNode node)
        {
            var first = OwnsFirstToken(node) ? Text(node.FirstToken) : "";
            if (first == ":shuffle") return true;
            if (first != ":choose") return false;
            var child = 0;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                while (child < node.Children.Count && node.Children[child].EndToken <= token) child++;
                if (child < node.Children.Count && node.Children[child].FirstToken <= token) continue;
                if (_tokens[token].Kind == KeywordRandom || _tokens[token].IsWord("weighted")) return true;
            }

            return false;
        }

        // Whether every path through the statements ends in `accept` or `reject`: one statement that decides suffices,
        // an `if` decides only with an `else` and when all of its branches decide, and a loop or a `refuse` never decides.
        private static bool Decides(GesSyntaxNode block)
        {
            foreach (var statement in block.Children)
                if (StatementDecides(statement)) return true;
            return false;
        }

        private static bool StatementDecides(GesSyntaxNode statement)
        {
            switch (statement.Kind)
            {
                case NodeKind.DecisionStatement: return true;
                case NodeKind.Block: return Decides(statement);
                case NodeKind.IfStatement:
                    var hasElse = false;
                    foreach (var child in statement.Children)
                    {
                        if (child.Kind == NodeKind.IfCondition) continue;
                        if (child.Kind == NodeKind.ElseClause)
                        {
                            hasElse = true;
                            foreach (var body in child.Children)
                                if (!StatementDecides(body)) return false;
                        }
                        else if (!StatementDecides(child)) return false;
                    }

                    return hasElse;
                default: return false;
            }
        }

        // Alternatives with `|` belong to `matching`; a `without` filter lists excluded tags with commas only.
        private void CheckTagFilters(GesSyntaxNode node, string message)
        {
            foreach (var child in node.Children)
            {
                if (child.Kind != NodeKind.HandlerTagFilter || _tokens[child.FirstToken].Kind != Without) continue;
                for (var token = child.FirstToken; token < child.EndToken; token++)
                    if (_tokens[token].Kind == OperatorCollectionUnion)
                        Report(InvalidTagFilter, "A 'without' filter cannot use '|' alternatives; separate excluded tags with ','", message, GesSyntaxSymbolKind.Handler, (token, token));
            }
        }

        // Statements ----------------------------------------------------------------------------------------------

        private void Statements(GesSyntaxNode block, Scope validation, Scope shadow)
        {
            string? ended = null;
            var reported = false;
            foreach (var statement in block.Children)
            {
                // Only the first statement no path reaches reports; those behind it follow from it.
                if (ended is not null && !reported)
                {
                    Report(UnreachableStatement, $"No path reaches this statement after '{ended}'", ended, GesSyntaxSymbolKind.Variable, Span(statement));
                    reported = true;
                }

                Statement(statement, validation, shadow);
                if (_callable && ended is null && statement.Kind is NodeKind.ReturnStatement or NodeKind.FailStatement) ended = statement.Kind == NodeKind.FailStatement ? "fail" : "return";
            }
        }

        // A body, braced or a single statement, opens a scope of its own.
        private void Body(GesSyntaxNode body, Scope validation, Scope shadow)
        {
            if (body.Kind == NodeKind.Block) Statements(body, new Scope(validation), new Scope(shadow));
            else Statement(body, new Scope(validation), new Scope(shadow));
        }

        private void Statement(GesSyntaxNode node, Scope validation, Scope shadow)
        {
            switch (node.Kind)
            {
                case NodeKind.EmitStatement or NodeKind.PublishStatement:
                    if (_transactionDepth > 0) Forbidden(node, "A transaction block cannot send messages");
                    Elements(node, shadow, validate: true, shadow: true);
                    return;
                case NodeKind.ExpressionStatement:
                    Elements(node, shadow, validate: true, shadow: true);
                    return;
                case NodeKind.DecisionStatement:
                    return;
                case NodeKind.ReturnStatement:
                    if (_callable) LeavesTransaction(node, "return");
                    else if (!_effectFree) Report(ReturnOutsideFunction, "'return' ends a function or a predicate; a handler has no result", null, GesSyntaxSymbolKind.Variable, Span(node));
                    Elements(node, shadow, validate: true, shadow: true);
                    return;
                case NodeKind.FailStatement:
                    if (!_callable) FailOutside(node);
                    else LeavesTransaction(node, "fail");
                    Elements(node, shadow, validate: true, shadow: true);
                    return;
                case NodeKind.TryStatement:
                    Try(node, validation, shadow);
                    return;
                case NodeKind.RefusalStatement:
                    // The entry and the indexes are expressions; the place's names are fields of the state.
                    Elements(node, shadow, validate: true, shadow: true);
                    return;
                case NodeKind.VerbStatement:
                    if (_transactionDepth == 0 && !_changeRequest && !_effectFree)
                        Report(VerbOutsideTransaction, "A store verb is written only inside a transaction block", null, GesSyntaxSymbolKind.Variable, Span(node));
                    Elements(node, shadow, validate: true, shadow: true);
                    return;
                case NodeKind.TransactionBlock:
                    Transaction(node, validation, shadow);
                    return;
                case NodeKind.AssemblyBlock:
                    Assembly(node, validation, shadow);
                    return;
                case NodeKind.LetStatement:
                    if (Child(node, NodeKind.TransactionBlock) is { } transaction) Transaction(transaction, validation, shadow);
                    else Elements(node, shadow, validate: true, shadow: true);
                    Binding(Text(OwnToken(node, GesSyntaxRole.LetBinding)), Span(node), validation, shadow);
                    return;
                case NodeKind.IfStatement:
                    If(node, validation, shadow);
                    return;
                case NodeKind.ForStatement:
                    For(node, validation, shadow, nested: false);
                    return;
                case NodeKind.SeededRandomStatement:
                    // The seed comes before the body, which is the last element.
                    var body = node.Children[node.Children.Count - 1];
                    Seed(node, body, shadow);
                    Body(body, validation, shadow);
                    return;
            }
        }

        private void FailOutside(GesSyntaxNode node)
            => Report(FailOutsideFunction, "'fail' ends a function or a predicate; write ':Failure(...)' for the value", null, GesSyntaxSymbolKind.Variable, Span(node));

        // A `try` statement: its `let` binds in the scope around the statement, the reason and the details only in its block.
        private void Try(GesSyntaxNode node, Scope validation, Scope shadow)
        {
            var block = node.Children[node.Children.Count - 1];
            if (node.Children.Count > 1)
            {
                var tested = node.Children[0];
                if (tested.Kind == NodeKind.LetStatement)
                {
                    foreach (var value in tested.Children) InvalidTried(value);
                    Statement(tested, validation, shadow);
                }
                else
                {
                    InvalidTried(tested);
                    if (IsExpression(tested) && tested.Kind is not (NodeKind.TransactionBlock or NodeKind.EmitStatement or NodeKind.PublishStatement)) Expression(tested, shadow, validate: true, shadow: true);
                    else Statement(tested, validation, shadow);
                }
            }

            for (var token = node.FirstToken; token < block.FirstToken; token++)
                if (node.Children.Count == 1 || token >= node.Children[0].EndToken) Token(token, shadow);

            var names = OwnTokens(node, GesSyntaxRole.FailureBinding);
            var bodyValidation = new Scope(validation);
            var bodyShadow = new Scope(shadow);
            foreach (var name in names) Binding(Text(name), (name, name), bodyValidation, bodyShadow);
            Statements(block, new Scope(bodyValidation), new Scope(bodyShadow));
        }

        // What a transaction or a send gives is no failure, so `try` cannot test it.
        private void InvalidTried(GesSyntaxNode node)
        {
            var value = node;
            while (value.Kind == NodeKind.ParenthesizedExpression && value.Children.Count == 1) value = value.Children[0];
            var what = value.Kind switch
            {
                NodeKind.TransactionBlock => "a transaction; read its '@Transaction' instead",
                NodeKind.EmitStatement or NodeKind.PublishStatement or NodeKind.SendExpression => "a send",
                _ => null,
            };
            if (what is not null) Report(InvalidTry, $"'try' cannot test {what}", null, GesSyntaxSymbolKind.Variable, Span(value));
        }

        // A transaction block: its body opens a scope of its own and admits only data work.
        private void Transaction(GesSyntaxNode node, Scope validation, Scope shadow)
        {
            if (_transactionDepth > 0) Forbidden(node, "Transaction blocks cannot be nested");
            _transactionDepth++;
            if (Child(node, NodeKind.Block) is { } block) Statements(block, new Scope(validation), new Scope(shadow));
            _transactionDepth--;
        }

        // In a change request handler or a function, the block itself is already forbidden.
        private void Forbidden(GesSyntaxNode node, string message)
        {
            if (!_changeRequest && !_effectFree) Report(ForbiddenInTransaction, message, null, GesSyntaxSymbolKind.Variable, Span(node));
        }

        // A transaction block commits or is rejected as a whole, so an exported function cannot end inside one.
        private void LeavesTransaction(GesSyntaxNode node, string word)
        {
            if (_transactionDepth > 0) Forbidden(node, $"'{word}' cannot leave a transaction block; end the function behind it");
        }

        // The seed of a seeded random statement: every element before its body.
        private void Seed(GesSyntaxNode node, GesSyntaxNode body, Scope shadow)
        {
            var child = 0;
            for (var token = node.FirstToken; token < body.FirstToken; token++)
            {
                if (child < node.Children.Count && node.Children[child].FirstToken == token)
                {
                    var seed = node.Children[child++];
                    if (IsExpression(seed)) Expression(seed, shadow, validate: true, shadow: true);
                    token = seed.EndToken - 1;
                    continue;
                }

                Token(token, shadow);
            }
        }

        // A let binding: its name, a repetition within its scope and the shadowing of an enclosing binding.
        private void Binding(string name, (int, int) anchor, Scope validation, Scope shadow)
        {
            if (!GesText.IsIdentifier(name)) Report(InvalidIdentifierCase, $"Variable '{name}' must start lowercase, contain ASCII letters or digits, and may use one canonical final _index suffix", name, GesSyntaxSymbolKind.Variable, anchor);
            if (validation.ContainsCurrent(name))
                Report(DuplicateVariable, $"Variable '{name}' is already declared in the current scope", name, GesSyntaxSymbolKind.Variable, anchor);
            else validation.Declare(name);
            if (shadow.ContainsInAncestor(name)) Shadow(name, anchor);
            shadow.Declare(name);
        }

        private void Assembly(GesSyntaxNode node, Scope validation, Scope shadow)
        {
            Elements(node, shadow, validate: true, shadow: false);
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                if (_roles[token] != GesSyntaxRole.AssemblyDeclaration) continue;
                var line = token;
                while (_tokens[line].Kind is not (Let or Dot)) line--;
                var name = Text(token);
                var anchor = (line, token);
                if (shadow.ContainsVisible(name)) Shadow(name, anchor);
                if (_tokens[line].Kind != Let) continue;
                shadow.Declare(name);
                if (!GesText.IsIdentifier(name)) Report(InvalidIdentifierCase, $"Variable '{name}' must start lowercase, contain ASCII letters or digits, and may use one canonical final _index suffix", name, GesSyntaxSymbolKind.Variable, anchor);
                if (validation.ContainsCurrent(name))
                    Report(DuplicateVariable, $"Variable '{name}' is already declared in the current scope", name, GesSyntaxSymbolKind.Variable, anchor);
                else validation.Declare(name);
            }
        }

        private void If(GesSyntaxNode node, Scope validation, Scope shadow)
        {
            var conditionValidation = new Scope(validation);
            var conditionShadow = new Scope(shadow);
            foreach (var child in node.Children)
            {
                switch (child.Kind)
                {
                    case NodeKind.IfCondition:
                        Elements(child, conditionShadow, validate: true, shadow: true);
                        var binding = OwnToken(child, GesSyntaxRole.ConditionBinding);
                        if (binding >= 0) Binding(Text(binding), Span(child), conditionValidation, conditionShadow);
                        break;
                    case NodeKind.Block: Statements(child, conditionValidation, conditionShadow); break;
                    case NodeKind.ElseClause:
                        var elseValidation = new Scope(validation);
                        var elseShadow = new Scope(shadow);
                        foreach (var body in child.Children)
                        {
                            if (body.Kind == NodeKind.Block) Statements(body, elseValidation, elseShadow);
                            else Statement(body, elseValidation, elseShadow);
                        }

                        break;
                    default: Statement(child, conditionValidation, conditionShadow); break;
                }
            }
        }

        private void For(GesSyntaxNode node, Scope validation, Scope shadow, bool nested)
        {
            var names = OwnTokens(node, GesSyntaxRole.LoopBinding);
            var start = node.FirstToken;
            // A nested clause ranges from the last line break after its `and`.
            if (nested)
                while (_tokens[start + 1].Kind == NewLine) start++;
            var anchor = (start, node.EndToken - 1);
            // The source is the range or the first element after `in`; the body follows it.
            GesSyntaxNode? bodyNode = null;
            var child = 0;
            var afterIn = false;
            var afterSource = false;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                if (child < node.Children.Count && node.Children[child].FirstToken == token)
                {
                    var element = node.Children[child++];
                    token = element.EndToken - 1;
                    if (afterSource)
                    {
                        bodyNode = element;
                        continue;
                    }

                    if (element.Kind == NodeKind.RangeExpression || IsExpression(element))
                    {
                        Expression(element, shadow, validate: true, shadow: true);
                        afterSource = true;
                    }

                    continue;
                }

                if (afterSource || _tokens[token].Kind == NewLine) continue;
                if (_tokens[token].Kind == In) afterIn = true;
                else if (afterIn)
                {
                    Token(token, shadow);
                    afterSource = true;
                }
            }

            var identifier = Text(names[0]);
            if (!GesText.IsIdentifier(identifier))
                Report(
                    InvalidIdentifierCase,
                    $"Loop variable '{identifier}' must start lowercase, contain ASCII letters or digits, and may use one canonical final _index suffix",
                    identifier,
                    GesSyntaxSymbolKind.Variable,
                    anchor);
            var loopValidation = new Scope(validation);
            loopValidation.Declare(identifier);
            var loopShadow = BinderScope(shadow, names, anchor);
            if (bodyNode is null) return;
            if (bodyNode.Kind == NodeKind.ForStatement) For(bodyNode, loopValidation, loopShadow, nested: true);
            else Body(bodyNode, loopValidation, loopShadow);
        }

        // A binder scope: one name, or several whose first is the element and the rest its components.
        private Scope BinderScope(Scope parent, List<int> names, (int, int) anchor)
        {
            var child = new Scope(parent);
            if (names.Count < 2)
            {
                var name = Text(names[0]);
                if (parent.ContainsVisible(name)) Shadow(name, anchor);
                child.Declare(name);
                return child;
            }

            var first = Text(names[0]);
            for (var index = 0; index < names.Count; index++)
            {
                var name = Text(names[index]);
                if (name != first && !GesText.IsVariableName(name))
                    Report(InvalidIdentifierCase, "Invalid component binding name", name, GesSyntaxSymbolKind.Variable, anchor);
                if (parent.ContainsVisible(name)) Shadow(name, anchor);
                if (child.ContainsVisible(name) && !parent.ContainsVisible(name))
                    Report(DuplicateVariable, "Bindings must be distinct", name, GesSyntaxSymbolKind.Variable, anchor);
                child.Declare(name);
            }

            return child;
        }

        private Scope BinderScope(Scope parent, string name, (int, int) anchor)
        {
            var child = new Scope(parent);
            if (parent.ContainsVisible(name)) Shadow(name, anchor);
            child.Declare(name);
            return child;
        }

        // Expressions ---------------------------------------------------------------------------------------------

        // A variable reference: its spelling, then a binding visible in its scope. Only the source's own bindings can
        // declare a bare name, so one without a visible binding is unresolvable in every program. Assembly operands
        // follow the assembly rules of the compiler and pass no scope.
        private void Token(int token, Scope? scope)
        {
            if (_roles[token] != GesSyntaxRole.Variable) return;
            var name = Text(token);
            if (!GesText.IsIdentifier(name))
                Report(
                    InvalidIdentifierCase,
                    $"Identifier '{name}' must start lowercase, contain ASCII letters or digits, and may use one canonical final _index suffix",
                    name,
                    GesSyntaxSymbolKind.Variable,
                    (token, token));
            if (scope is null) return;
            var isVisible = scope.ContainsVisible(name);
            var isHidden = _broken is { } broken && (isVisible ? broken.MayBind(name) : broken.MayReach(name));
            if (isVisible && !isHidden) return;
            unbound?.TryAdd((_tokens[token].Line, _tokens[token].Column), isHidden);
            if (!isHidden)
                Report(UnresolvedVariable, $"Unknown variable '{name}'. Declare it with let, a parameter or a binding before using it in this scope.", name, GesSyntaxSymbolKind.Variable, (token, token));
        }

        // The expressions among a node's elements: its name tokens and its expression children.
        private void Elements(GesSyntaxNode node, Scope scope, bool validate, bool shadow)
        {
            var child = 0;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                if (child < node.Children.Count && node.Children[child].FirstToken == token)
                {
                    var element = node.Children[child++];
                    token = element.EndToken - 1;
                    if (element.Kind is NodeKind.TagClause or NodeKind.ChoiceBranch or NodeKind.Argument) Elements(element, scope, validate, shadow);
                    else if (IsExpression(element)) Expression(element, scope, validate, shadow);
                    continue;
                }

                if (validate) Token(token, shadow ? scope : null);
            }
        }

        private void Expression(GesSyntaxNode node, Scope scope, bool validate, bool shadow)
        {
            if (_transactionDepth > 0 && node.Kind is NodeKind.SendExpression or NodeKind.CancelExpression or NodeKind.SubscribeExpression)
                Forbidden(node, node.Kind switch
                {
                    NodeKind.CancelExpression => "A transaction block cannot cancel sends",
                    NodeKind.SubscribeExpression => "A transaction block cannot subscribe",
                    _ => "A transaction block cannot send messages",
                });
            switch (node.Kind)
            {
                case NodeKind.AssemblyBlock:
                    if (validate) Elements(node, scope, validate: true, shadow: false);
                    return;
                case NodeKind.CallExpression:
                    if (shadow && OwnToken(node, GesSyntaxRole.CallTarget) is var target && !scope.ContainsVisible(Text(target))) unbound?.TryAdd((_tokens[target].Line, _tokens[target].Column), _broken?.MayReach(Text(target)) == true);
                    if (validate)
                    {
                        var name = Text(OwnToken(node, GesSyntaxRole.CallTarget));
                        if (!GesText.IsCallableName(name)) Report(InvalidIdentifierCase, $"Call target '{name}' must use identifier casing (predicate/function names start lowercase)", name, GesSyntaxSymbolKind.GlobalDefinition, Range(node));
                        Arguments(node, name, GesSyntaxSymbolKind.GlobalDefinition, ArgumentOwner.Call, scope, shadow);
                    }
                    else Elements(node, scope, false, shadow);

                    return;
                case NodeKind.ExtensionCallExpression:
                    if (validate) Arguments(node, ExtensionName(node, node.FirstToken), GesSyntaxSymbolKind.GlobalDefinition, ArgumentOwner.Call, scope, shadow);
                    else Elements(node, scope, false, shadow);

                    return;
                case NodeKind.MessageExpression:
                    if (validate)
                    {
                        var message = Text(OwnToken(node, GesSyntaxRole.MessageName));
                        if (!GesText.IsMessageName(message))
                            Report(
                                InvalidMessageCase,
                                $"Message literal '{message}' must be segments of ASCII letters or digits that start uppercase, joined by single underscores",
                                message,
                                GesSyntaxSymbolKind.Message,
                                Range(node));
                        Arguments(node, message, GesSyntaxSymbolKind.Message, ArgumentOwner.Message, scope, shadow);
                    }
                    else Elements(node, scope, false, shadow);

                    return;
                case NodeKind.HandlerLiteralExpression:
                    if (validate) HandlerLiteral(Text(OwnToken(node, GesSyntaxRole.MessageName)), Range(node), Parameters(node), ranged: true);
                    return;
                case NodeKind.TypeConstructorExpression:
                    TypeConstructor(node, scope, validate, shadow);
                    return;
                case NodeKind.FailExpression:
                    if (validate && !_callable) FailOutside(node);
                    else if (validate) LeavesTransaction(node, "fail");
                    Elements(node, scope, validate, shadow);
                    return;
                case NodeKind.TypeOperationExpression:
                    TypeOperation(node, scope, validate, shadow);
                    return;
                case NodeKind.MemberAccessExpression:
                    if (validate)
                    {
                        var member = Text(OwnToken(node, GesSyntaxRole.Member));
                        if (!(member.Length > 1 && member[0] == '@' ? GesText.IsArgumentLabel(member.Substring(1)) : GesText.IsArgumentLabel(member)))
                            Report(InvalidIdentifierCase, $"Member name '{member}' must start with a lowercase ASCII letter and contain only ASCII letters or digits", member, GesSyntaxSymbolKind.Variable, Range(node));
                    }

                    Elements(node, scope, validate, shadow);
                    return;
                case NodeKind.CollectionAccessExpression:
                    CollectionAccess(node, scope, validate, shadow);
                    return;
                case NodeKind.MapLiteralExpression:
                    foreach (var entry in node.Children)
                    {
                        if (entry.Kind != NodeKind.MapEntry) continue;
                        if (validate)
                        {
                            var key = Text(OwnToken(entry, GesSyntaxRole.MapKey));
                            if (!GesText.IsArgumentLabel(key)) Report(InvalidIdentifierCase, $"Map key '{key}' must start with a lowercase ASCII letter and contain only ASCII letters or digits", key, GesSyntaxSymbolKind.Variable, Range(node));
                        }

                        Elements(entry, scope, validate, shadow);
                    }

                    return;
                case NodeKind.CollectionFactoryExpression:
                    Generated(node, scope, validate, shadow);
                    return;
                case NodeKind.SeededRandomExpression:
                    // The body has a scope of its own for shadowing.
                    var seeded = false;
                    var child = 0;
                    for (var token = node.FirstToken; token < node.EndToken; token++)
                    {
                        if (child < node.Children.Count && node.Children[child].FirstToken == token)
                        {
                            var element = node.Children[child++];
                            token = element.EndToken - 1;
                            if (IsExpression(element)) Expression(element, seeded ? new Scope(scope) : scope, validate, shadow);
                            seeded = true;
                            continue;
                        }

                        if (_roles[token] != GesSyntaxRole.Variable) continue;
                        if (validate) Token(token, shadow ? scope : null);
                        seeded = true;
                    }

                    return;
                case NodeKind.SendExpression when OwnToken(node, GesSyntaxRole.WatchBinding) is >= 0 and var binding:
                    WatchSend(node, binding, scope, validate, shadow);
                    return;
                default:
                    Elements(node, scope, validate, shadow);
                    return;
            }
        }

        // A deferred send with `as name`: the name binds the watched entry for the message's arguments only and must be
        // used exactly once, as the complete value of one argument of the message literal.
        private void WatchSend(GesSyntaxNode node, int binding, Scope scope, bool validate, bool shadow)
        {
            var name = Text(binding);
            var anchor = (binding, binding);
            if (validate && !GesText.IsIdentifier(name)) Report(InvalidIdentifierCase, $"Watch binding '{name}' must use identifier casing (start lowercase)", name, GesSyntaxSymbolKind.Variable, anchor);
            var bound = shadow ? BinderScope(scope, name, anchor) : scope;
            GesSyntaxNode? message = null;
            var child = 0;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                if (child < node.Children.Count && node.Children[child].FirstToken == token)
                {
                    var element = node.Children[child++];
                    token = element.EndToken - 1;
                    var after = element.FirstToken > binding;
                    if (after && element.Kind != NodeKind.TagClause) message = element;
                    if (element.Kind == NodeKind.TagClause) Elements(element, after ? bound : scope, validate, shadow);
                    else if (IsExpression(element)) Expression(element, after ? bound : scope, validate, shadow);
                    continue;
                }

                if (validate) Token(token, shadow ? token > binding ? bound : scope : null);
            }

            if (!validate) return;
            // The message is the last expression after the binding; a name key before it is the other one.
            var uses = 0;
            var placed = 0;
            for (var token = binding + 1; token < node.EndToken; token++)
            {
                if (_roles[token] != GesSyntaxRole.Variable || Text(token) != name) continue;
                uses++;
                if (message is { Kind: NodeKind.MessageExpression } && IsWholeArgument(message, token)) placed++;
            }

            if (uses != 1 || placed != 1)
                Report(BoundEntryArgument, $"Watch binding '{name}' must be used exactly once, as the whole value of one message argument", name, GesSyntaxSymbolKind.Variable, anchor);
        }

        // Whether the token alone is the value of a direct argument of the message literal.
        private bool IsWholeArgument(GesSyntaxNode message, int token)
        {
            foreach (var argument in message.Children)
            {
                if (argument.Kind != NodeKind.Argument || token < argument.FirstToken || token >= argument.EndToken) continue;
                if (argument.Children.Count != 0) return false;
                for (var other = argument.FirstToken; other < argument.EndToken; other++)
                    if (other != token && _roles[other] == GesSyntaxRole.Variable) return false;
                return argument.EndToken - 1 == token;
            }

            return false;
        }

        // Checks the names behind the first dot of an extension reference and returns the whole name, such as
        // `navigation.core.distance`. Its segments and dots are contiguous tokens.
        private string ExtensionName(GesSyntaxNode node, int extension)
        {
            var name = Text(extension)[1..];
            var valid = true;
            for (var dot = extension + 1; dot + 1 < node.EndToken && _tokens[dot].Kind == Dot; dot += 2)
            {
                valid &= GesText.IsCallableName(Text(dot + 1));
                name = $"{name}.{Text(dot + 1)}";
            }

            if (!valid) Report(InvalidIdentifierCase, $"Extension name '{name}' must use identifier casing (names start lowercase)", name, GesSyntaxSymbolKind.GlobalDefinition, Range(node));
            return name;
        }

        // The first token of a type operation's extension reference, or -1. Only such a reference has a dot of its own there.
        private int ExtensionReference(GesSyntaxNode node)
        {
            var child = 0;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                if (child < node.Children.Count && node.Children[child].FirstToken == token) token = node.Children[child++].EndToken - 1;
                else if (_tokens[token].Kind == Dot) return token - 1;
            }

            return -1;
        }

        // Call and message arguments: repeated labels, label spellings and the argument values.
        private void Arguments(GesSyntaxNode node, string symbol, GesSyntaxSymbolKind labelKind, ArgumentOwner owner, Scope scope, bool shadow)
        {
            var arguments = new List<(GesSyntaxNode Node, int Label)>();
            foreach (var child in node.Children)
                if (child.Kind == NodeKind.Argument) arguments.Add((child, OwnToken(child, GesSyntaxRole.ArgumentLabel)));
            DuplicateArguments(arguments, symbol);
            var argument = 0;
            var position = 0;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                if (position < node.Children.Count && node.Children[position].FirstToken == token)
                {
                    var element = node.Children[position++];
                    token = element.EndToken - 1;
                    if (element.Kind == NodeKind.Argument)
                    {
                        var label = arguments[argument++].Label;
                        if (label >= 0 && !GesText.IsArgumentLabel(Text(label))) Report(InvalidIdentifierCase, LabelMessage(owner, symbol, Text(label)), symbol, labelKind, Span(element));
                        Elements(element, scope, validate: true, shadow);
                    }
                    else if (element.Kind == NodeKind.TagClause) Elements(element, scope, validate: true, shadow);
                    else if (IsExpression(element)) Expression(element, scope, validate: true, shadow);
                    continue;
                }

                Token(token, shadow ? scope : null);
            }
        }

        private enum ArgumentOwner : byte
        {
            Call,
            Message,
            TypeConstructor
        }

        private static string LabelMessage(ArgumentOwner owner, string symbol, string label) => owner switch
        {
            ArgumentOwner.Call => $"Call argument label '{label}' must use identifier casing",
            ArgumentOwner.Message => $"Message literal '{symbol}' declares invalid argument name '{label}'",
            _ => $"Type constructor ':{symbol}' declares invalid argument label '{label}'"
        };

        private void DuplicateArguments(List<(GesSyntaxNode Node, int Label)> arguments, string symbol)
        {
            if (arguments.Count < 2) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (argument, label) in arguments)
            {
                if (label < 0 || seen.Add(Text(label)) || !reported.Add(Text(label))) continue;
                Report(DuplicatePublishArgument, $"Named argument '{Text(label)}' is declared more than once", symbol, GesSyntaxSymbolKind.Handler, Span(argument));
            }
        }

        // A handler literal of the `:Handler` data form has no parameter nodes; its diagnostics point at the names.
        private void HandlerLiteral(string message, (int, int) anchor, List<(GesSyntaxNode Node, int Name, bool Labeled, bool MessageName)> parameters, bool ranged)
        {
            if (!GesText.IsMessageName(message)) Report(InvalidMessageCase, $"Handler literal '{message}' must be segments of ASCII letters or digits that start uppercase, joined by single underscores", message, GesSyntaxSymbolKind.Handler, anchor);
            foreach (var parameter in parameters)
            {
                var name = Text(parameter.Name);
                if (!GesText.IsArgumentLabel(name)) Report(InvalidIdentifierCase, $"Handler literal '{message}' declares invalid parameter '{name}'", message, GesSyntaxSymbolKind.Handler, ranged ? anchor : (parameter.Name, parameter.Name));
            }

            if (parameters.Count < 2) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var parameter in parameters)
            {
                var name = Text(parameter.Name);
                if (seen.Add(name) || !reported.Add(name)) continue;
                Report(DuplicateHandlerParameter, $"Handler literal '{message}' declares parameter '{name}' more than once", message, GesSyntaxSymbolKind.Handler, ranged ? Span(parameter.Node) : (parameter.Name, parameter.Name));
            }
        }

        private void TypeConstructor(GesSyntaxNode node, Scope scope, bool validate, bool shadow)
        {
            var typeName = GesText.CanonicalTypeName(Text(node.FirstToken)[1..]);
            var messageToken = OwnToken(node, GesSyntaxRole.MessageName);
            if (typeName == "handler" && messageToken >= 0)
            {
                if (!validate) return;
                var parameters = new List<(GesSyntaxNode, int, bool, bool)>();
                foreach (var name in OwnTokens(node, GesSyntaxRole.Parameter)) parameters.Add((node, name, true, false));
                HandlerLiteral(Text(messageToken), (messageToken, messageToken), parameters, ranged: false);
                return;
            }

            if (typeName == "type" && Child(node, NodeKind.TypeReference) is { } reference)
            {
                // A type value names a type and evaluates nothing.
                if (validate && Text(reference.FirstToken)[0] == ':') RemovedType(GesText.CanonicalTypeName(Text(reference.FirstToken)[1..]), Range(node));
                return;
            }

            if (!validate)
            {
                Elements(node, scope, false, shadow);
                return;
            }

            Arguments(node, typeName, GesSyntaxSymbolKind.Type, ArgumentOwner.TypeConstructor, scope, shadow);
        }

        private void TypeOperation(GesSyntaxNode node, Scope scope, bool validate, bool shadow)
        {
            if (validate)
            {
                var target = OwnToken(node, GesSyntaxRole.PredicateTarget);
                var message = OwnToken(node, GesSyntaxRole.MessageName);
                if (message >= 0)
                {
                    // `is Hit(target, _)` checks the names of a handler literal.
                    var parameters = new List<(GesSyntaxNode, int, bool, bool)>();
                    foreach (var name in OwnTokens(node, GesSyntaxRole.Parameter)) parameters.Add((node, name, true, false));
                    HandlerLiteral(Text(message), (message, message), parameters, ranged: false);
                }
                else if (target >= 0)
                {
                    var name = Text(target);
                    if (!GesText.IsCallableName(name)) Report(InvalidIdentifierCase, $"Predicate test target '{name}' must use identifier casing (start lowercase)", name, GesSyntaxSymbolKind.Predicate, Range(node));
                }
                else if (ExtensionReference(node) is >= 0 and var extension) ExtensionName(node, extension);
                else if (Child(node, NodeKind.TypeReference) is { } type && Text(type.FirstToken)[0] == ':')
                {
                    RemovedType(GesText.CanonicalTypeName(Text(type.FirstToken)[1..]), Range(node));
                }
            }

            Elements(node, scope, validate, shadow);
        }

        private void Generated(GesSyntaxNode node, Scope scope, bool validate, bool shadow)
        {
            var binding = OwnToken(node, GesSyntaxRole.GeneratedBinding);
            var name = Text(binding);
            if (validate && !GesText.IsIdentifier(name)) Report(InvalidIdentifierCase, $"Generated collection identifier '{name}' must use identifier casing (start lowercase)", name, GesSyntaxSymbolKind.Variable, Range(node));
            // The source, the range or the first element after `in`, comes before `where` or the projection; the binding
            // scopes the rest.
            var child = 0;
            var afterIn = false;
            Scope? inner = null;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                if (child < node.Children.Count && node.Children[child].FirstToken == token)
                {
                    var element = node.Children[child++];
                    token = element.EndToken - 1;
                    if (IsExpression(element)) Expression(element, inner ?? scope, validate, shadow);
                    inner ??= shadow ? BinderScope(scope, name, Range(node)) : new Scope(scope);
                    continue;
                }

                if (_tokens[token].Kind == In) afterIn = true;
                if (inner is null && !afterIn || _tokens[token].Kind is In or NewLine) continue;
                if (validate) Token(token, shadow ? inner ?? scope : null);
                inner ??= shadow ? BinderScope(scope, name, Range(node)) : new Scope(scope);
            }
        }

        private void CollectionAccess(GesSyntaxNode node, Scope scope, bool validate, bool shadow)
        {
            var child = 0;
            for (var token = node.FirstToken; token < node.EndToken; token++)
            {
                if (child < node.Children.Count && node.Children[child].FirstToken == token)
                {
                    var element = node.Children[child++];
                    token = element.EndToken - 1;
                    if (element.Kind == NodeKind.CollectionSelector) SelectorStep(element, scope, validate, shadow);
                    else if (IsExpression(element)) Expression(element, scope, validate, shadow);
                    continue;
                }

                if (validate) Token(token, shadow ? scope : null);
            }
        }

        private void SelectorStep(GesSyntaxNode node, Scope scope, bool validate, bool shadow)
        {
            var keyword = _tokens[node.FirstToken];
            var anchor = Span(node);
            var bindings = OwnTokens(node, GesSyntaxRole.SelectorBinding);
            var weights = OwnTokens(node, GesSyntaxRole.WeightBinding);
            var accumulator = OwnToken(node, GesSyntaxRole.FoldAccumulator);
            var operation = OwnsFirstToken(node) && keyword.Kind is Selector or SelectorAny or SelectorAll or SelectorFilter or SelectorHas or SelectorTake or SelectorDrop or SelectorCount or SelectorChoose or
                SelectorDraw or SelectorShuffle or SelectorReverse or SelectorSum or SelectorAverage or SelectorSelect or SelectorContains or SelectorSort
                ? keyword.Text
                : "";

            if (operation is ":split" || IsCombined(operation))
            {
                Elements(node, scope, validate, shadow);
                return;
            }

            if (operation is ":has" or ":take" or ":drop" or ":draw" or ":shuffle" or ":reverse" or ":sort")
            {
                // Patterns bind nothing; their face values and object values are ordinary expressions of the enclosing scope.
                if (shadow) PatternValues(node, scope);
                return;
            }

            if (operation is ":fold" or ":reduce")
            {
                var accumulatorName = Text(accumulator);
                var elementName = Text(bindings[0]);
                if (validate)
                {
                    if (!GesText.IsIdentifier(accumulatorName)) Report(InvalidIdentifierCase, "Accumulator must use identifier casing", accumulatorName, GesSyntaxSymbolKind.Variable, anchor);
                    if (!GesText.IsIdentifier(elementName)) Report(InvalidIdentifierCase, "Element must use identifier casing", elementName, GesSyntaxSymbolKind.Variable, anchor);
                }

                // The seed comes before the bindings; the projection is in their scope.
                var foldScope = scope;
                var bound = false;
                var position = 0;
                for (var token = node.FirstToken; token < node.EndToken; token++)
                {
                    if (position < node.Children.Count && node.Children[position].FirstToken == token)
                    {
                        var element = node.Children[position++];
                        token = element.EndToken - 1;
                        if (IsExpression(element)) Expression(element, foldScope, validate, shadow);
                        continue;
                    }

                    if (_roles[token] == GesSyntaxRole.SelectorBinding && !bound)
                    {
                        bound = true;
                        if (!shadow) continue;
                        foldScope = bindings.Count > 1 && elementName == accumulatorName ? BinderScope(scope, bindings, anchor) : BinderScope(scope, accumulatorName, anchor);
                        if (accumulatorName == elementName)
                            Report(DuplicateVariable, "Fold bindings must be distinct", elementName, GesSyntaxSymbolKind.Variable, anchor);
                        else foldScope = BinderScope(foldScope, bindings, anchor);
                        continue;
                    }

                    if (validate) Token(token, shadow ? foldScope : null);
                }

                return;
            }

            if (bindings.Count == 0 && weights.Count == 0)
            {
                Elements(node, scope, validate, shadow);
                return;
            }

            var weightStart = weights.Count == 0 ? node.EndToken : weights[0];
            if (bindings.Count > 0)
            {
                var first = Text(bindings[0]);
                if (validate && operation != ":foreach")
                    if (!GesText.IsIdentifier(first)) Report(InvalidIdentifierCase, $"Selector identifier '{first}' must use identifier casing (start lowercase)", first, GesSyntaxSymbolKind.Variable, anchor);
                var inner = shadow ? BinderScope(scope, bindings, anchor) : new Scope(scope);
                ElementsBetween(node, bindings[bindings.Count - 1], weightStart, inner, validate, shadow);
            }

            if (weights.Count == 0) return;

            // A weighted choice: the weight in a binding scope of its own.
            var weightName = Text(weights[0]);
            if (validate && !GesText.IsIdentifier(weightName)) Report(InvalidIdentifierCase, $"Selector weight identifier '{weightName}' must use identifier casing (start lowercase)", weightName, GesSyntaxSymbolKind.Variable, anchor);
            var weightScope = shadow ? BinderScope(scope, weights, anchor) : new Scope(scope);
            ElementsAfter(node, weights[weights.Count - 1], weightScope, validate, shadow);
        }

        private static bool IsCombined(string operation) => operation is ":cartesian" or ":lockstep" or ":zip" or ":union" or ":intersect" or ":difference";

        private void ElementsAfter(GesSyntaxNode node, int after, Scope scope, bool validate, bool shadow) => ElementsBetween(node, after, node.EndToken, scope, validate, shadow);

        // The expressions among the elements after token `after` and before token `before`.
        private void ElementsBetween(GesSyntaxNode node, int after, int before, Scope scope, bool validate, bool shadow)
        {
            var child = 0;
            for (var token = node.FirstToken; token < Math.Min(before, node.EndToken); token++)
            {
                if (child < node.Children.Count && node.Children[child].FirstToken == token)
                {
                    var element = node.Children[child++];
                    token = element.EndToken - 1;
                    if (element.FirstToken > after && IsExpression(element)) Expression(element, scope, validate, shadow);
                    continue;
                }

                if (token > after && validate) Token(token, shadow ? scope : null);
            }
        }

        private void PatternValues(GesSyntaxNode node, Scope scope)
        {
            foreach (var child in node.Children)
            {
                switch (child.Kind)
                {
                    case NodeKind.DicePattern: Elements(child, scope, validate: true, shadow: true); break;
                    case NodeKind.ObjectPatternEntry:
                        Elements(child, scope, validate: true, shadow: true);
                        PatternValues(child, scope);
                        break;
                    case NodeKind.ObjectPattern: PatternValues(child, scope); break;
                }
            }
        }
    }
}
