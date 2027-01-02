// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;
using NodeKind = GameEventScript.Syntax.GesSyntaxNodeKind;
using Role = GameEventScript.Syntax.GesSyntaxRole;
using TokenKind = GameEventScript.Syntax.GesTokenKind;

namespace GameEventScript.Editing;

// A local name of a script: its token and the tokens from which and to which it is visible.
internal sealed record GesBinding(int Token, string Name, Role Role, int From, int To);

// A function, predicate, record, constant, store or handler of a script, whose head could be read.
internal sealed record GesScriptDeclaration(NodeKind Kind, int Token, string Name, GesSyntaxNode Node, IReadOnlyList<GesScriptParameter> Parameters);

// A parameter of a declaration or a field of a record: its name and the tokens of its type, none without one.
internal readonly record struct GesScriptParameter(int Token, string Name, bool IsLabeled, int TypeStart, int TypeEnd)
{
    internal string Label => IsLabeled ? Name : "_";
}

// A script source with its syntax tree, also with errors: what it declares and where each local name is visible. The scopes are those of
// the validator of one source (GesSyntaxValidator); in a broken statement, which has no nodes, a name is visible behind its place.
internal sealed class GesScriptText : GesEditText
{
    private Dictionary<string, List<GesBinding>>? _named;

    internal GesScriptText(string name, string text, GesSyntaxTree tree) : base(name, text)
    {
        Tree = tree;
        Tokens = tree.Tokens;
        foreach (var node in tree.Root.Children) Declaration(node);
        Bindings.Sort((left, right) => left.Token.CompareTo(right.Token));
    }

    internal GesSyntaxTree Tree { get; }

    internal IReadOnlyList<GesToken> Tokens { get; }

    internal List<GesBinding> Bindings { get; } = [];

    internal List<GesScriptDeclaration> Declarations { get; } = [];

    internal string Word(int token) => Tokens[token].Text;

    internal GesEditPlace Place(int token) => new(this, Tokens[token].Start, Tokens[token].End);

    internal GesEditPlace Place(int first, int last) => new(this, Tokens[first].Start, Tokens[last].End);

    // The first token that ends behind an offset.
    internal int TokenAt(int offset)
    {
        var (low, high) = (0, Tokens.Count - 1);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (Tokens[middle].End <= offset) low = middle + 1;
            else high = middle;
        }

        return low;
    }

    // The binding that a name at a token reads, the innermost one. The fields of a record see each other whatever their order.
    internal GesBinding? Binding(string name, int token)
    {
        if (_named is null)
        {
            _named = new Dictionary<string, List<GesBinding>>(StringComparer.Ordinal);
            foreach (var binding in Bindings)
            {
                if (!_named.TryGetValue(binding.Name, out var list)) _named[binding.Name] = list = [];
                list.Add(binding);
            }
        }

        GesBinding? found = null;
        if (!_named.TryGetValue(name, out var bindings)) return null;
        foreach (var binding in bindings)
            if (binding.From <= token && token < binding.To) found = binding;
        return found;
    }

    // The nodes around a token, from the declaration inwards.
    internal List<GesSyntaxNode> Around(int token)
    {
        var result = new List<GesSyntaxNode>();
        var node = Tree.Root;
        while (true)
        {
            GesSyntaxNode? inner = null;
            foreach (var child in node.Children)
                if (child.FirstToken <= token && token < child.EndToken) inner = child;
            if (inner is null) return result;
            result.Add(inner);
            node = inner;
        }
    }

    // The bracket that closes the one at a token, or the end of the text.
    internal int Closing(int token)
    {
        var depth = 0;
        for (; token < Tokens.Count - 1; token++)
        {
            if (IsOpening(Tokens[token].Kind)) depth++;
            else if (IsClosing(Tokens[token].Kind) && --depth <= 0) return token;
        }

        return token;
    }

    // The bracket that opens the one at a token, or -1.
    internal int Opening(int token)
    {
        var depth = 0;
        for (; token >= 0; token--)
        {
            if (IsClosing(Tokens[token].Kind)) depth++;
            else if (IsOpening(Tokens[token].Kind) && --depth <= 0) return token;
        }

        return -1;
    }

    internal static bool IsOpening(TokenKind kind) => kind is TokenKind.LeftParen or TokenKind.LeftBracket or TokenKind.LeftBrace;

    internal static bool IsClosing(TokenKind kind) => kind is TokenKind.RightParen or TokenKind.RightBracket or TokenKind.RightBrace;

    // Declarations --------------------------------------------------------------------------------------------------

    private void Declaration(GesSyntaxNode node)
    {
        switch (node.Kind)
        {
            case NodeKind.ConstantDefinition:
                for (var token = node.FirstToken; token < node.EndToken; token++)
                    if (Tokens[token].Kind == TokenKind.ConstantReference)
                    {
                        Declarations.Add(new GesScriptDeclaration(node.Kind, token, Word(token), node, []));
                        break;
                    }
                return;
            case NodeKind.HandleDefinition:
                for (var token = node.FirstToken; token < node.EndToken; token++)
                    if (Tokens[token].Kind == TokenKind.HandleTypeName)
                    {
                        Declarations.Add(new GesScriptDeclaration(node.Kind, token, Word(token), node, []));
                        break;
                    }
                return;
            case NodeKind.RecordDefinition:
                var fields = new List<GesScriptParameter>();
                var name = -1;
                foreach (var child in node.Children)
                {
                    if (child.Kind == NodeKind.TypeReference && name < 0) name = child.FirstToken;
                    if (child.Kind != NodeKind.RecordField) continue;
                    var token = Own(child, Role.Field);
                    if (token < 0) token = Own(child, Role.UnlabeledField);
                    if (token < 0) continue;
                    fields.Add(Parameter(child, token, Tree.Roles[token] == Role.Field));
                    Bindings.Add(new GesBinding(token, Word(token), Role.Field, node.FirstToken, node.EndToken));
                    Expressions(child);
                }

                if (name >= 0) Declarations.Add(new GesScriptDeclaration(node.Kind, name, Word(name), node, fields));
                return;
            case NodeKind.FunctionDefinition or NodeKind.PredicateDefinition:
                var target = Own(node, Role.Callable);
                Declarations.Add(new GesScriptDeclaration(node.Kind, target, Word(target), node, Parameters(node)));
                foreach (var child in node.Children)
                {
                    if (child.Kind == NodeKind.Block) Statements(child, child.EndToken);
                    else if (child.Kind != NodeKind.ParameterList) Expressions(child, self: true);
                }
                return;
            case NodeKind.EventHandler or NodeKind.ChangeRequestHandler:
                var message = Own(node, Role.MessageName);
                var parameters = Parameters(node);
                if (message >= 0) Declarations.Add(new GesScriptDeclaration(node.Kind, message, Word(message), node, parameters));
                foreach (var child in node.Children)
                    if (child.Kind == NodeKind.Block) Statements(child, child.EndToken);
                return;
            case NodeKind.Error:
                BrokenDeclaration(node);
                return;
        }
    }

    private List<GesScriptParameter> Parameters(GesSyntaxNode node)
    {
        var result = new List<GesScriptParameter>();
        foreach (var child in node.Children)
        {
            if (child.Kind == NodeKind.Parameter) Add(child);
            if (child.Kind != NodeKind.ParameterList) continue;
            foreach (var parameter in child.Children)
                if (parameter.Kind == NodeKind.Parameter) Add(parameter);
        }

        return result;

        void Add(GesSyntaxNode parameter)
        {
            var token = Own(parameter, Role.Parameter);
            var isLabeled = token >= 0;
            if (token < 0) token = Own(parameter, Role.UnlabeledParameter);
            if (token < 0) return;
            result.Add(Parameter(parameter, token, isLabeled));
            Bindings.Add(new GesBinding(token, Word(token), Tree.Roles[token], token + 1, node.EndToken));
        }
    }

    private static GesScriptParameter Parameter(GesSyntaxNode node, int token, string name, bool isLabeled)
    {
        foreach (var child in node.Children)
            if (child.Kind == NodeKind.TypeReference) return new GesScriptParameter(token, name, isLabeled, child.FirstToken, child.EndToken);
        return new GesScriptParameter(token, name, isLabeled, token, token);
    }

    private GesScriptParameter Parameter(GesSyntaxNode node, int token, bool isLabeled) => Parameter(node, token, Word(token), isLabeled);

    // A declaration with an error in its head or a limit in it has no nodes, only the roles of the words before the error.
    private void BrokenDeclaration(GesSyntaxNode node)
    {
        var body = node.FirstToken;
        while (body < node.EndToken && Tokens[body].Kind != TokenKind.LeftBrace) body++;
        for (var token = node.FirstToken; token < body; token++)
            if (Tree.Roles[token] is Role.Parameter or Role.UnlabeledParameter) Bindings.Add(new GesBinding(token, Word(token), Tree.Roles[token], token + 1, node.EndToken));
        for (var token = node.FirstToken; token < node.EndToken; token++)
            if (Tree.Roles[token] is Role.Callable or Role.MessageName && token < body)
            {
                var kind = Tree.Roles[token] == Role.MessageName ? NodeKind.EventHandler : Tokens[node.FirstToken].Kind == TokenKind.Predicate ? NodeKind.PredicateDefinition : NodeKind.FunctionDefinition;
                Declarations.Add(new GesScriptDeclaration(kind, token, Word(token), node, []));
                break;
            }
        Broken(node, node.EndToken);
    }

    // Scopes ---------------------------------------------------------------------------------------------------------

    private int Own(GesSyntaxNode node, Role role)
    {
        var child = 0;
        for (var token = node.FirstToken; token < node.EndToken; token++)
        {
            while (child < node.Children.Count && node.Children[child].EndToken <= token) child++;
            if (child < node.Children.Count && node.Children[child].FirstToken <= token) continue;
            if (Tree.Roles[token] == role) return token;
        }

        return -1;
    }

    // Binds every own name of a role.
    private void Bind(GesSyntaxNode node, Role role, int from, int to)
    {
        var child = 0;
        for (var token = node.FirstToken; token < node.EndToken; token++)
        {
            while (child < node.Children.Count && node.Children[child].EndToken <= token) child++;
            if (child < node.Children.Count && node.Children[child].FirstToken <= token) continue;
            if (Tree.Roles[token] == role) Bindings.Add(new GesBinding(token, Word(token), role, from, to));
        }
    }

    private void Statements(GesSyntaxNode block, int end)
    {
        foreach (var statement in block.Children) Statement(statement, end);
    }

    // The names that a statement binds in the scope around it are visible to `end`.
    private void Statement(GesSyntaxNode node, int end)
    {
        switch (node.Kind)
        {
            case NodeKind.LetStatement:
                Bind(node, Role.LetBinding, node.EndToken, end);
                foreach (var child in node.Children) Statement(child, child.EndToken);
                return;
            case NodeKind.Block: Statements(node, node.EndToken); return;
            case NodeKind.IfStatement:
                var then = node.EndToken;
                foreach (var child in node.Children)
                    if (child.Kind == NodeKind.ElseClause) then = child.FirstToken;
                foreach (var child in node.Children)
                {
                    if (child.Kind == NodeKind.IfCondition)
                    {
                        Bind(child, Role.ConditionBinding, child.EndToken, then);
                        Expressions(child);
                    }
                    else if (child.Kind == NodeKind.ElseClause)
                        foreach (var body in child.Children) Statement(body, child.EndToken);
                    else Statement(child, then);
                }
                return;
            case NodeKind.ForStatement:
                // The body is the last child behind the source, which may be one word without a node.
                var last = node.Children.Count > 0 ? node.Children[node.Children.Count - 1] : null;
                if (last is null) return;
                Bind(node, Role.LoopBinding, last.FirstToken, node.EndToken);
                foreach (var child in node.Children)
                    if (child == last) Statement(child, child.EndToken);
                    else Expressions(child, self: true);
                return;
            case NodeKind.TryStatement:
                var block = node.Children[node.Children.Count - 1];
                Bind(node, Role.FailureBinding, block.FirstToken, block.EndToken);
                for (var child = 0; child < node.Children.Count; child++) Statement(node.Children[child], child == node.Children.Count - 1 ? block.EndToken : end);
                return;
            case NodeKind.AssemblyBlock:
                for (var token = node.FirstToken; token < node.EndToken; token++)
                    if (Tree.Roles[token] == Role.AssemblyDeclaration) Bindings.Add(new GesBinding(token, Word(token), Role.AssemblyDeclaration, token + 1, end));
                return;
            case NodeKind.SeededRandomStatement or NodeKind.TransactionBlock:
                foreach (var child in node.Children) Statement(child, child.EndToken);
                return;
            case NodeKind.Error: Broken(node, end); return;
            default: Expressions(node, self: true); return;
        }
    }

    // A broken statement: a `let` is visible from its next line on, every other name behind its place in the statement.
    private void Broken(GesSyntaxNode node, int end)
    {
        for (var token = node.FirstToken; token < node.EndToken; token++)
        {
            var role = Tree.Roles[token];
            if (role == Role.LetBinding)
            {
                var from = token + 1;
                while (from < node.EndToken && Tokens[from].Kind != TokenKind.NewLine) from++;
                if (Tokens[from].Kind == TokenKind.NewLine) from++;
                Bindings.Add(new GesBinding(token, Word(token), role, from, end));
            }
            else if (role is Role.ConditionBinding or Role.LoopBinding or Role.SelectorBinding or Role.WeightBinding or Role.FoldAccumulator or Role.GeneratedBinding or Role.WatchBinding or Role.FailureBinding)
                Bindings.Add(new GesBinding(token, Word(token), role, token + 1, node.EndToken));
        }
    }

    // The names that the expressions inside a node bind for a part of themselves.
    private void Expressions(GesSyntaxNode node, bool self = false)
    {
        if (self) Expression(node);
        foreach (var child in node.Children)
        {
            if (child.Kind is NodeKind.Block or NodeKind.TransactionBlock) Statement(child, child.EndToken);
            else Expressions(child, self: true);
        }
    }

    private void Expression(GesSyntaxNode node)
    {
        switch (node.Kind)
        {
            case NodeKind.CollectionSelector:
                var weights = Own(node, Role.WeightBinding);
                var end = weights < 0 ? node.EndToken : weights;
                var from = -1;
                var fromWeights = -1;
                for (var token = node.FirstToken; token < node.EndToken; token++)
                {
                    if (IsInChild(node, token)) continue;
                    if (Tree.Roles[token] == Role.SelectorBinding) from = token + 1;
                    if (Tree.Roles[token] == Role.WeightBinding) fromWeights = token + 1;
                }

                if (from >= 0)
                {
                    Bind(node, Role.FoldAccumulator, from, end);
                    Bind(node, Role.SelectorBinding, from, end);
                }

                if (fromWeights >= 0) Bind(node, Role.WeightBinding, fromWeights, node.EndToken);
                return;
            case NodeKind.CollectionFactoryExpression:
                // The source is a range or the first element behind `in`.
                var source = node.FirstToken;
                while (source < node.EndToken && Tokens[source].Kind != TokenKind.In && !IsInChild(node, source)) source++;
                if (source < node.EndToken && Tokens[source].Kind == TokenKind.In) source++;
                while (source < node.EndToken && Tokens[source].Kind == TokenKind.NewLine) source++;
                var behind = source + 1;
                foreach (var child in node.Children)
                    if (child.FirstToken == source) behind = child.EndToken;
                Bind(node, Role.GeneratedBinding, behind, node.EndToken);
                return;
            case NodeKind.SendExpression:
                var watch = Own(node, Role.WatchBinding);
                if (watch >= 0) Bindings.Add(new GesBinding(watch, Word(watch), Role.WatchBinding, watch + 1, node.EndToken));
                return;
        }
    }

    private static bool IsInChild(GesSyntaxNode node, int token)
    {
        foreach (var child in node.Children)
            if (child.FirstToken <= token && token < child.EndToken) return true;
        return false;
    }
}
