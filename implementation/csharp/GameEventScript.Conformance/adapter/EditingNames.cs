// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections;
using System.Reflection;
using System.Text.Json;
using GameEventScript.Api;
using GameEventScript.Editing;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

// Compares the names of GameEventScript.Editing with the semantic tree of the binder: for every name that an expression of a script without
// errors reads or calls, both have to give the same declaration. The scopes here follow only from the tree, without the tokens and roles
// that the module goes by.
internal sealed class EditingNames
{
    private static readonly Dictionary<Type, PropertyInfo[]> Properties = [];
    private readonly GesScriptModel _model;
    private readonly GesScriptText _text;
    private readonly List<(string Name, int Start)> _scope = [];
    private readonly List<string> _problems = [];
    private readonly HashSet<string> _callables;
    private int _count;

    private EditingNames(GesScriptModel model, GesScriptText text, GesScriptAnalysis analysis)
    {
        (_model, _text) = (model, text);
        _callables = analysis.Modules.SelectMany(module => module.FunctionDefinitions.Select(function => function.Name).Concat(module.PredicateDefinitions.Select(predicate => predicate.Name))).ToHashSet(StringComparer.Ordinal);
    }

    // The problems of each case and how many names were compared.
    internal static object Run(JsonElement cases)
    {
        var problems = new List<string>();
        var (sources, names) = (0, 0);
        foreach (var test in cases.EnumerateArray())
            foreach (var program in test.GetProperty("sources").EnumerateArray().Select(source => source.GetProperty("program").GetString()!).Distinct(StringComparer.Ordinal).ToArray())
            {
                GesScriptValidation validation;
                try
                {
                    validation = AdapterCompiler.Analyze(test, program);
                }
                catch (GesSchemaException)
                {
                    continue;
                }

                if (validation.HasErrors) continue;
                var model = AdapterCompiler.Model(validation, AdapterCompiler.Schemas(test));
                for (var index = 0; index < model.Scripts.Count; index++)
                {
                    var check = new EditingNames(model, model.Scripts[index], validation.Analysis!);
                    check.Module(validation.Analysis!.Modules[index]);
                    sources++;
                    names += check._count;
                    problems.AddRange(check._problems.Select(problem => $"{test.GetProperty("id").GetString()} {model.Scripts[index].Name}: {problem}"));
                }
            }

        return new { sources, names, problems };
    }

    private void Module(GesParsedScript module)
    {
        foreach (var type in module.TypeDefinitions)
        {
            foreach (var field in type.Fields) Bind(field.Name, Offset(field));
            foreach (var field in type.Fields) Children(field);
            _scope.Clear();
        }

        foreach (var function in module.FunctionDefinitions) Callable(function.ParameterList, function.Statements);
        foreach (var predicate in module.PredicateDefinitions) Callable(predicate.ParameterList, predicate.Statements);
        foreach (var handler in module.Handlers)
        {
            Message(handler.Message, handler);
            Callable(handler.ParameterList, handler.Statements);
        }
    }

    private void Callable(IReadOnlyList<GesParameterNode> parameters, IReadOnlyList<GesStatementNode> statements)
    {
        foreach (var parameter in parameters) Bind(parameter.LocalName, Offset(parameter));
        Statements(statements);
        _scope.Clear();
    }

    private void Statements(IReadOnlyList<GesStatementNode> statements)
    {
        var count = _scope.Count;
        foreach (var statement in statements) Node(statement);
        _scope.RemoveRange(count, _scope.Count - count);
    }

    private int Offset(GesScriptNode node) => node.SourceRange is { } place ? _text.Lines.OffsetOf(place.Line!.Value, place.Column!.Value) : -1;

    // Binds a name that stands first at or behind a place.
    private void Bind(string name, int start)
    {
        if (start < 0 || name.Length == 0 || name.StartsWith(GesLetStatementNode.HiddenPrefix, StringComparison.Ordinal)) return;
        var token = _text.TokenAt(start);
        while (token < _text.Tokens.Count && (_text.Word(token) != name || token > 0 && _text.Tokens[token - 1].Kind == GesTokenKind.Dot)) token++;
        if (token < _text.Tokens.Count) _scope.Add((name, _text.Tokens[token].Start));
    }

    private void Node(GesScriptNode node)
    {
        var count = _scope.Count;
        switch (node)
        {
            case GesIdentifierExpressionNode identifier: Name(identifier); return;
            case GesLetStatementNode let:
                Node(let.Expression);
                Bind(let.Identifier, Offset(let));
                return;
            case GesTransactionStatementNode transaction:
                if (transaction.Key is not null) Node(transaction.Key);
                Statements(transaction.Statements);
                if (transaction.Binding is not null) Bind(transaction.Binding, Offset(transaction));
                return;
            case GesStatementBodyNode body: Statements(body.Statements); return;
            case GesIfStatementNode choice:
                foreach (var condition in choice.Conditions)
                {
                    Node(condition.Expression);
                    if (condition.Binding is not null) Bind(condition.Binding, Offset(condition));
                }
                Node(choice.ThenBody);
                _scope.RemoveRange(count, _scope.Count - count);
                if (choice.ElseBody is not null) Node(choice.ElseBody);
                return;
            case GesForStatementNode loop:
                Node(loop.Source);
                foreach (var name in Names(loop.BindingNames, loop.Identifier)) Bind(name, Offset(loop));
                Node(loop.Body);
                break;
            case GesGeneratedCollectionExpressionNode generated:
                Node(generated.Source);
                Bind(generated.Identifier, Offset(generated));
                if (generated.Predicate is not null) Node(generated.Predicate);
                Node(generated.Projection);
                break;
            case GesCollectionSelectorNode selector:
                // No name may shadow another one, so that all names of a selector may count in all of it.
                if (selector is GesFoldSelectorNode fold) Bind(fold.Accumulator, Offset(selector));
                foreach (var name in Names(selector.BindingNames, selector.GetType().GetProperty("Identifier")?.GetValue(selector) as string)) Bind(name, Offset(selector));
                if (selector is GesChooseSelectorNode choose)

                {
                    if (choose.Predicate is not null) Node(choose.Predicate);
                    _scope.RemoveRange(count, _scope.Count - count);
                    var weighted = Find("weighted", selector, 200);
                    if (weighted >= 0)
                        foreach (var name in Names(choose.WeightBindingNames, choose.WeightIdentifier)) Bind(name, _text.Tokens[weighted].Start);
                    if (choose.WeightExpression is not null) Node(choose.WeightExpression);
                    break;
                }

                Children(selector);
                break;
            case GesSendExpressionNode { Watched: not null } send:
                Node(send.Watched);
                var bound = _text.TokenAt(Offset(send));
                while (bound < _text.Tokens.Count && _text.Tree.Roles[bound] != GesSyntaxRole.WatchBinding && _text.Tokens[bound].Kind is not (GesTokenKind.NewLine or GesTokenKind.RightBrace)) bound++;
                if (_text.Tree.Roles[bound] == GesSyntaxRole.WatchBinding) _scope.Add((_text.Word(bound), _text.Tokens[bound].Start));
                Children(send);
                break;
            case GesCallExpressionNode call:
                // The operand `handler(...)` of inline assembly names a register.
                if (_callables.Contains(call.Name)) Compare(call.Name, call, "s-call:" + GesCallableSignatures.Create(call.Name, call.ArgumentList.Arguments));
                Children(call);
                break;
            case GesPredicateCallExpressionNode predicate:
                Children(predicate);
                break;
            case GesMessageLiteralExpressionNode message:
                Message(message.Message, message);
                Children(message);
                break;
            case GesExtensionCallExpressionNode extension:
                var key = $"function:{extension.ExtensionName}|{extension.FunctionName}({string.Join(",", extension.ArgumentList.Arguments.Select(argument => argument.Name))})";
                Compare(extension.FunctionName, extension, key);
                Children(extension);
                break;
            case GesTypeConstructorExpressionNode constructor:
                Type(constructor.TypeName, constructor);
                Children(constructor);
                break;
            default: Children(node); return;
        }

        _scope.RemoveRange(count, _scope.Count - count);
    }

    private static IEnumerable<string> Names(IReadOnlyList<string> names, string? single) => names.Count > 0 ? names : single is null ? [] : [single];

    private void Children(GesScriptNode node)
    {
        if (!Properties.TryGetValue(node.GetType(), out var properties)) Properties[node.GetType()] = properties = node.GetType().GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var property in properties)
        {
            if (property.GetIndexParameters().Length > 0 || property.Name is "SourceRange" or "Arguments" or "Expressions" or "EqualityContract") continue;
            Value(property.GetValue(node));
        }

        if (node is GesIntrinsicCallExpressionNode intrinsic) Value(intrinsic.Arguments);
        if (node is GesVariadicTaggedExpressionNode variadic) Value(variadic.Arguments);
        if (node is GesArgumentListNode list) Value(list.Arguments);

        void Value(object? value)
        {
            if (value is GesScriptNode child)
            {
                if (seen.Add(child)) Node(child);
            }
            else if (value is GesRefusalStep { Index: { } index }) Node(index);
            else if (value is IEnumerable values and not string)
                foreach (var item in values) Value(item);
        }
    }

    private void Name(GesIdentifierExpressionNode identifier)
    {
        if (identifier.Name.StartsWith(GesLetStatementNode.HiddenPrefix, StringComparison.Ordinal)) return;
        var found = _scope.FindLastIndex(name => name.Name == identifier.Name);
        var start = Offset(identifier);
        // The binder makes names of its own, which do not stand at their place.
        if (found < 0 || start < 0 || _text.Word(_text.TokenAt(start)) != identifier.Name) return;
        _count++;
        var names = _model.NamesAt(_text, start);
        var place = names.Count == 0 ? null : _model.Symbol(names[0].Key)?.Place;
        if (place is not { } declared || declared.Source != _text || declared.Start != _scope[found].Start) Problem(identifier.Name, start, $"the binder reads the name at {_scope[found].Start}, the query the one at {place?.Start}");
    }

    private void Message(string name, GesScriptNode node)
    {
        if (name is "initialization" or "undeliverable" or "changeRequest") return;
        var token = Find(name, node);
        if (token < 0 || _text.Tokens[token].Kind != GesTokenKind.Message) return;
        // A message of a script has no declaration but its handlers.
        if (_model.MessageKey(name) is { } key) Compare(token, name, key);
    }

    private void Type(string name, GesScriptNode node)
    {
        var token = Find(":" + name, node);
        if (token >= 0 && _model.TypeKey(name) is { } key) Compare(token, name, key);
    }

    private void Compare(string name, GesScriptNode node, string? key)
    {
        var token = Find(name, node);
        if (token >= 0 && key is not null) Compare(token, name, key);
    }

    private void Compare(int token, string name, string key)
    {
        _count++;
        var start = _text.Tokens[token].Start;
        var names = _model.NamesAt(_text, start);
        if (names.Count == 0 || names[0].Key != key) Problem(name, start, $"the binder calls {key}, the query {(names.Count == 0 ? "nothing" : names[0].Key)}");
        else if (_model.Symbol(key)?.Place is null) Problem(name, start, $"{key} has no declaration");
    }

    private int Find(string name, GesScriptNode node, int distance = 12)
    {
        var start = Offset(node);
        if (start < 0) return -1;
        for (var token = _text.TokenAt(start); token < _text.Tokens.Count && token < _text.TokenAt(start) + distance; token++)
            if (_text.Word(token) == name) return token;
        return -1;
    }

    private void Problem(string name, int start, string text) => _problems.Add($"'{name}' at {start}: {text}");
}
