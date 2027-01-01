// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

// The errors of a schema set while it loads. Each part of a declaration that is judged on its own gives at most one
// (specs/Schemas.md#parts-of-a-declaration): an error is thrown inside the part, caught around it and noted here.
internal sealed class GesSchemaFindings
{
    private List<(int Source, int Sequence, GesDiagnostic Diagnostic)>? _found;

    internal bool Any => _found is not null;

    internal void Add(int source, GesDiagnostic diagnostic)
    {
        _found ??= [];
        _found.Add((source, _found.Count, diagnostic));
    }

    // Notes the error of a part, or nothing for a part that only needs a broken one.
    internal void Add(GesSchemaException error)
    {
        if (!error.IsHidden) Add(error.SourceIndex, error.Diagnostics[0]);
    }

    // Throws all errors, or nothing without one.
    internal void Throw()
    {
        if (_found is null) return;
        var found = Ordered();
        throw new GesSchemaException(found.ConvertAll(static entry => entry.Diagnostic).ToArray()) { DiagnosticSources = found.ConvertAll(static entry => entry.Source).ToArray() };
    }

    // All errors by source, place and code, each once: a field that ten schemas take is wrong in one place.
    internal List<(int Source, int Sequence, GesDiagnostic Diagnostic)> Ordered()
    {
        if (_found is not { } found) return [];
        found.Sort(static (left, right) => Compare(left, right) is var order && order != 0 ? order : left.Sequence.CompareTo(right.Sequence));
        var result = new List<(int Source, int Sequence, GesDiagnostic Diagnostic)>(found.Count);
        foreach (var entry in found)
            if (result.Count == 0 || Compare(result[^1], entry) != 0) result.Add(entry);
        return result;
    }

    private static int Compare((int Source, int Sequence, GesDiagnostic Diagnostic) left, (int Source, int Sequence, GesDiagnostic Diagnostic) right)
    {
        var (first, second) = (left.Diagnostic.SourceLocation!, right.Diagnostic.SourceLocation!);
        var order = left.Source.CompareTo(right.Source);
        if (order == 0) order = first.Line!.Value.CompareTo(second.Line!.Value);
        if (order == 0) order = first.Column!.Value.CompareTo(second.Column!.Value);
        return order != 0 ? order : GesText.CompareScalarOrdinal(left.Diagnostic.Code, right.Diagnostic.Code);
    }
}

// The groups of things that reach each other, for one error per group (specs/Schemas.md#hidden-errors). Looked for only once a cycle is
// known to exist.
internal static class GesSchemaCycles
{
    // For each node in a cycle its group, in the order of the nodes; a node that reaches only itself is a group too.
    internal static Dictionary<T, List<T>> Groups<T>(IReadOnlyList<T> nodes, Func<T, List<T>> next) where T : class
    {
        var groups = new Dictionary<T, List<T>>();
        var order = new Dictionary<T, int>();
        for (var index = 0; index < nodes.Count; index++) order.TryAdd(nodes[index], index);
        var numbers = new Dictionary<T, (int Number, int Low)>();
        var waiting = new Stack<T>();
        var isWaiting = new HashSet<T>();
        var open = new Stack<(T Node, List<T> Next, int Index)>();
        foreach (var root in nodes)
        {
            if (numbers.ContainsKey(root)) continue;
            Enter(root);
            while (open.Count > 0)
            {
                var (node, targets, index) = open.Pop();
                if (index < targets.Count)
                {
                    open.Push((node, targets, index + 1));
                    var target = targets[index];
                    if (!numbers.ContainsKey(target)) Enter(target);
                    else if (isWaiting.Contains(target)) Lower(node, numbers[target].Number);
                    continue;
                }

                var (number, low) = numbers[node];
                if (open.Count > 0) Lower(open.Peek().Node, low);
                if (low != number) continue;
                var group = new List<T>();
                T member;
                do
                {
                    member = waiting.Pop();
                    isWaiting.Remove(member);
                    group.Add(member);
                }
                while (member != node);
                if (group.Count == 1 && !targets.Contains(node)) continue;
                group.Sort((left, right) => order[left].CompareTo(order[right]));
                foreach (var each in group) groups[each] = group;
            }
        }

        return groups;

        void Enter(T node)
        {
            numbers[node] = (numbers.Count, numbers.Count);
            waiting.Push(node);
            isWaiting.Add(node);
            open.Push((node, next(node), 0));
        }

        void Lower(T node, int low)
        {
            var (number, known) = numbers[node];
            if (low < known) numbers[node] = (number, low);
        }
    }
}

// The names that the sources of a set declare, each where it stands first. A broken declaration takes part with the name its head gives
// (specs/Schemas.md#hidden-errors).
internal sealed class GesSchemaNames
{
    // By the source for a name known only there, the kind of name, `:`, `@`, `(` for messages, `$` or `,` for parameters, and the name.
    private readonly Dictionary<(GesFileScope? Scope, char Kind, string Name), (GesFileScope Scope, int Offset)> _first = [];

    // Where the name stood before, or null for its first declaration, which is then known.
    internal (GesFileScope Scope, int Offset)? Declare(GesFileScope? only, char kind, string name, GesFileScope scope, int offset)
        => _first.TryAdd((only, kind, name), (scope, offset)) ? null : _first[(only, kind, name)];

    internal (GesFileScope Scope, int Offset)? Shared(string constant) => _first.TryGetValue((null, '$', constant), out var first) ? first : null;
}

internal sealed partial class GesFileScope
{
    // The position of the source in its set, which orders the errors.
    internal int Index { get; init; }

    // Where the errors go while the set loads; null afterwards, when hosts on other threads may share it.
    private GesSchemaFindings? _findings;

    // What skipped text may declare, in the whole set and, for constants and parameters, in this source; null without any.
    private GesHiddenNames _hidden = null!;
    private GesHiddenNames? _hiddenHere;

    // The declaration whose lets a value may name while its fields are resolved.
    private GesResolvedDeclaration? _holder;

    private GesDocumentLines? _lines;

    private (int Line, int Column) Place(int offset)
        => _findings is null ? GesDocumentSyntax.Location(_syntax.Text, offset) : (_lines ??= new GesDocumentLines(_syntax.Text)).Location(offset);

    private GesSchemaDeclarationSyntax? DeclarationAt(int offset)
    {
        var declarations = _syntax.Declarations;
        var low = 0;
        var high = declarations.Length - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (declarations[middle].Offset == offset) return declarations[middle];
            if (declarations[middle].Offset < offset) low = middle + 1;
            else high = middle - 1;
        }

        return null;
    }

    internal void Report(GesSchemaException error) => _findings!.Add(error);

    // The error that a name is not declared or not as what is needed; none when a broken declaration may be it, or when the name is declared
    // twice, so that nobody knows which of the two is meant.
    private GesSchemaException Missing(GesMissing missing, string name, string code, int offset, string message, GesSourceLocation? other = null)
        => _hidden.Hides(missing, name) || missing == GesMissing.Name && _hiddenHere?.Hides(missing, name) == true ? GesSchemaException.Hidden() : Error(code, offset, message, other);

    // The error that what a name declares is not what is needed; none when a broken declaration may have the name too.
    private GesSchemaException Mismatch(string name, string code, int offset, string message, GesSourceLocation? other = null)
        => _hidden.MayDeclare(name) ? GesSchemaException.Hidden() : Error(code, offset, message, other);

    // The error that a declaration has no such field or let; none when one of its broken parts may declare it.
    internal GesSchemaException MissingField(GesResolvedDeclaration? declaration, string name, string code, int offset, string message)
        => declaration?.MayHave(name) == true ? GesSchemaException.Hidden() : Error(code, offset, message);

    // Connects the source with the set, and adds what its skipped text may declare. A constant or parameter that is not shared is known
    // only here.
    internal void Begin(GesSchemaFindings findings, GesHiddenNames hidden)
    {
        _findings = findings;
        _hidden = hidden;
        foreach (var error in _syntax.Errors)
        {
            findings.Add(Index, new GesDiagnostic(GesDiagnosticPhase.Schema, error.Code, error.Message,
                SourceLocation: new GesSourceLocation(_source.Name, error.Line, error.Column, error.EndLine, error.EndColumn, ModuleName: "")));
            if (error.Code != Code.TooLarge || _syntax.Declarations.Length > 0) continue;
            hidden.HideAll(GesMissing.Name);
            hidden.HideAll(GesMissing.Type);
            hidden.HideAll(GesMissing.HandleType);
            hidden.HideAll(GesMissing.Message);
        }

        if (_syntax.Errors.Length == 0) return;
        foreach (var declaration in _syntax.Declarations)
        {
            if (declaration.Skipped is not { } skipped) continue;
            foreach (var (start, end) in skipped)
            {
                var tokens = GesSchemaPlaces.Tokens(_syntax.Text, start, end);
                if (tokens.Count > 0 && tokens[0].Text is "constant" or "parameter") (_hiddenHere ??= new GesHiddenNames()).AddSchema(tokens, declaration.IsBroken);
                else hidden.AddSchema(tokens, declaration.IsBroken);
            }
        }
    }

    // The set is loaded: what only errors need goes, and nothing of the source changes any more.
    internal void End()
    {
        _findings = null;
        _lines = null;
        _holder = null;
    }

    // Adds the fields that the skipped text of a declaration may declare: the first two names of each part and every `name:` and `let name`
    // in it; in a list of names every name. A part without a name, or with a `with`, may declare any.
    private void AddPossible(GesSchemaDeclarationSyntax syntax, GesResolvedDeclaration declaration)
    {
        if (!syntax.IsIncomplete && !syntax.IsBroken) return;
        declaration.AddPossible(null);
        if (syntax.IsBroken) declaration.AddAnyPossible();
        foreach (var (start, end) in syntax.Skipped ?? [])
        {
            var tokens = GesSchemaPlaces.Tokens(_syntax.Text, start, end);
            var first = tokens.FindIndex(token => token.Text is not ("(" or ")" or "[" or "]" or "{" or "}" or ","));
            if (first < 0) continue;
            if (tokens[first].IsWord("let") || tokens[first].IsWord("party")) first++;
            var second = first + 1;
            if (first == tokens.Count || tokens[first].Kind is not (GesTokenKind.Identifier or GesTokenKind.Message) || tokens[first].IsWord("be")
                || tokens[first].Kind == GesTokenKind.Message && declaration.Kind != GesSchemaKind.Messages
                || second < tokens.Count && tokens[second].Kind == GesTokenKind.TypeName && !GesSchemaTypeNames.IsBuiltIn(tokens[second].Text.Substring(1))) declaration.AddAnyPossible();
            var names = 0;
            for (var index = first; index < tokens.Count; index++)
            {
                var token = tokens[index];
                if (token.IsWord("with")) declaration.AddAnyPossible();
                if (token.Kind is not (GesTokenKind.Identifier or GesTokenKind.Message)) continue;
                if (names++ < 2 || declaration.IsProjection || declaration.Kind == GesSchemaKind.Messages
                    || index + 1 < tokens.Count && tokens[index + 1].Text == ":" || index > 0 && tokens[index - 1].IsWord("let")) declaration.AddPossible(token.Text);
            }
        }
    }
}
