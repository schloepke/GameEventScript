// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Syntax;

// What a finding did not find, so that an error which may hide it leaves the finding out.
internal enum GesMissing : byte
{
    None,
    // A function, predicate or constant.
    Name,
    Type,
    HandleType,
    // An extension function, named by its path.
    Extension,
    // What sends a message to a handler.
    Sender,
    // What takes a sent message.
    Receiver,
    // A message, message set or set of imports of a schema.
    Message
}

// What the errors of a program may hide (specs/Diagnostics.md#hidden-findings): the declarations and words in the parts of the sources
// that do not parse, and what failed imports would have brought. A finding that something does not exist is left out when it may be there.
// Schemas use it alike for the declarations they could not read (specs/Schemas.md#hidden-errors).
internal sealed class GesHiddenNames
{
    private readonly HashSet<string> _declarations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _words = new(StringComparer.Ordinal);
    private readonly HashSet<string> _handleTypes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _namespaces = new(StringComparer.Ordinal);
    // Where the keyword of a broken declaration of a schema stands, which a field named like one cannot be.
    private int _firstWord;
    private bool _allNames;
    private bool _allTypes;
    private bool _allHandleTypes;
    private bool _allExtensions;
    private bool _allSenders;
    private bool _allReceivers;
    private bool _allMessages;

    internal bool Hides(GesMissing missing, string name) => missing switch
    {
        GesMissing.Name => _allNames || _declarations.Contains(name),
        GesMissing.Type => _allTypes || _declarations.Contains(name),
        GesMissing.HandleType => _allHandleTypes || _handleTypes.Contains(name) || _declarations.Contains(name),
        GesMissing.Extension => _allExtensions || _namespaces.Contains(name.Substring(0, Math.Max(name.LastIndexOf('.'), 0))) || _declarations.Contains(name.Substring(name.LastIndexOf('.') + 1)),
        GesMissing.Sender => _allSenders,
        GesMissing.Receiver => _allReceivers || _words.Contains(name),
        GesMissing.Message => _allMessages || _declarations.Contains(name),
        _ => false
    };

    // Whether a broken part may declare this very name, which another declaration has.
    internal bool MayDeclare(string name) => _declarations.Contains(name);

    // A name that is declared, but not in a way that tells what it is.
    internal void HideDeclaration(string name) => _declarations.Add(name);

    // All declarations of a kind, of which one has no legible name.
    internal void HideAll(GesMissing missing)
    {
        _allNames |= missing == GesMissing.Name;
        _allTypes |= missing == GesMissing.Type;
        _allHandleTypes |= missing == GesMissing.HandleType;
        _allMessages |= missing == GesMissing.Message;
    }

    // A handle type whose declaration is wrong for a reason that is reported there.
    internal void HideHandleType(string name) => _handleTypes.Add(name);

    internal void HideTypes() => _allTypes = _allHandleTypes = true;

    internal void HideExtensions() => _allExtensions = true;

    internal void HideNamespace(string name) => _namespaces.Add(name);

    // The messages of a failed import: inbound ones reach handlers, outbound ones take sends.
    internal void HideMessages(GesImportDirection direction)
    {
        _allSenders |= direction != GesImportDirection.Outbound;
        _allReceivers |= direction != GesImportDirection.Inbound;
    }

    // An import that cannot be read could have brought anything.
    internal void HideImports()
    {
        HideTypes();
        HideExtensions();
        HideMessages(GesImportDirection.None);
    }

    internal void Add(GesSyntaxTree tree)
    {
        if (tree.Diagnostics.Count == 0) return;
        // A broken part may send any message, for example with a misspelled `emit` or a name.
        _allSenders = true;
        var mayImport = true;
        foreach (var node in tree.Root.Children)
        {
            if (node.Kind == GesSyntaxNodeKind.Error)
            {
                // A broken line above the declarations may be an import with a misspelled keyword.
                if (mayImport && !StartsDeclaration(tree.Tokens[node.FirstToken])) HideImports();
                AddError(tree, node, isDeclaration: true);
            }
            else AddErrorsIn(tree, node);

            mayImport &= node.Kind is GesSyntaxNodeKind.Error or GesSyntaxNodeKind.ModuleDeclaration or GesSyntaxNodeKind.ImportDeclaration;
        }
    }

    private static bool StartsDeclaration(GesToken token)
        => token.Kind is GesTokenKind.On or GesTokenKind.Constant or GesTokenKind.Record or GesTokenKind.Predicate or GesTokenKind.Function || token.IsWord("handle") || token.IsWord("export");

    private void AddErrorsIn(GesSyntaxTree tree, GesSyntaxNode node)
    {
        foreach (var child in node.Children)
        {
            if (child.Kind != GesSyntaxNodeKind.Error)
            {
                AddErrorsIn(tree, child);
                continue;
            }

            AddError(tree, child, isDeclaration: false);
            // The arguments of a message right in front of the error may stand in it.
            var before = child.FirstToken - 1;
            while (before > node.FirstToken && tree.Tokens[before].Kind == GesTokenKind.NewLine) before--;
            if (before >= node.FirstToken && tree.Tokens[before].Kind == GesTokenKind.Message) _words.Add(tree.Tokens[before].Text);
        }
    }

    private void AddError(GesSyntaxTree tree, GesSyntaxNode node, bool isDeclaration)
        => AddNames(tree.Tokens, node.FirstToken, node.EndToken, isDeclaration, AddKeyword);

    // A broken declaration may declare its first two names, of which one may be its misspelled keyword. An unclosed brace also swallows
    // the declarations behind it, so a name behind each declaration keyword counts as well; `keyword` looks for it. One whose name is not
    // what stands there could be any of its kind.
    private void AddNames(IReadOnlyList<GesToken> tokens, int first, int end, bool isDeclaration, Action<IReadOnlyList<GesToken>, int, bool> keyword)
    {
        var names = isDeclaration ? 2 : 0;
        for (var index = first; index < end; index++)
        {
            var token = tokens[index];
            if (token.Kind == GesTokenKind.NewLine) continue;
            keyword(tokens, index, isDeclaration);
            if (NameOf(token) is not { } name) continue;
            _words.Add(name);
            if (token.Kind == GesTokenKind.Selector) continue;
            // `$name be` stands only in a constant, whose misspelled keyword may belong to the line above.
            if (names > 0 || token.Kind == GesTokenKind.ConstantReference && index + 1 < tokens.Count && IsBe(tokens[Significant(tokens, index + 1)])) _declarations.Add(name);
            names--;
        }
    }

    private static bool IsBe(GesToken token) => token.Kind == GesTokenKind.Be || token.IsWord("be");

    private void AddKeyword(IReadOnlyList<GesToken> tokens, int index, bool isDeclaration)
    {
        var token = tokens[index];
        if (token.IsWord("import")) HideImports();
        if (token.Kind is GesTokenKind.Predicate or GesTokenKind.Function) _allNames |= !Declares(tokens, index, GesTokenKind.Identifier, GesTokenKind.LeftParen);
        else if (token.Kind == GesTokenKind.Constant) _allNames |= !Declares(tokens, index, GesTokenKind.ConstantReference, GesTokenKind.Be);
        else if (token.Kind == GesTokenKind.Record) _allTypes |= !Declares(tokens, index, GesTokenKind.TypeName, GesTokenKind.As);
        else if (token.Kind == GesTokenKind.On) _allReceivers |= !IsHandler(tokens, index);
        else if (isDeclaration && token.IsWord("handle")) _allHandleTypes |= !Declares(tokens, index, GesTokenKind.HandleTypeName, null);
    }

    // The declarations in a part of a schema source that was not read, in the same way.
    internal void AddSchema(List<GesToken> tokens, bool isDeclaration)
    {
        // The words in front of a keyword that say more about it are no names.
        var first = 0;
        while (isDeclaration && first < tokens.Count && (tokens[first].Text is "wire" or "model" or "packed" or "shared" or "open" or "abstract" or "(" or ")" || first > 0 && tokens[first - 1].Text == "(")) first++;
        _firstWord = first;
        AddNames(tokens, first, tokens.Count, isDeclaration, AddSchemaKeyword);
    }

    private void AddSchemaKeyword(IReadOnlyList<GesToken> tokens, int index, bool isDeclaration)
    {
        if (tokens[index].Kind != GesTokenKind.Identifier) return;
        var (missing, name) = tokens[index].Text switch
        {
            "schema" or "tags" or "type" or "network" or "external" or "projection" => (GesMissing.Type, GesTokenKind.TypeName),
            "message" or "messages" or "imports" => (GesMissing.Message, GesTokenKind.Message),
            "handle" => (GesMissing.HandleType, GesTokenKind.HandleTypeName),
            "constant" => (GesMissing.Name, GesTokenKind.ConstantReference),
            "parameter" => (GesMissing.Name, GesTokenKind.Identifier),
            _ => default
        };
        if (missing == GesMissing.None && isDeclaration && index + 2 < tokens.Count && tokens[index + 2].Text is "as" or "of" or "with" or "("
            && tokens[index + 1].Kind is GesTokenKind.TypeName or GesTokenKind.HandleTypeName or GesTokenKind.Message)
        {
            // A declaration behind the broken one whose own keyword is misspelled.
            _declarations.Add(NameOf(tokens[index + 1])!);
        }

        // A field may be named like a keyword.
        if (missing == GesMissing.None || (!isDeclaration || index > _firstWord) && index + 1 < tokens.Count && tokens[index + 1].Text == ":") return;
        if (index + 1 < tokens.Count && (Declares(tokens, index, name, null)
                // The sign in front of the name may be what is missing.
                || missing != GesMissing.Name && Declares(tokens, index, GesTokenKind.Message, null))) return;
        if (isDeclaration) HideAll(missing);
    }

    // Whether the name that a declaration keyword needs stands behind it, with what follows a name; then it counts as declared.
    private bool Declares(IReadOnlyList<GesToken> tokens, int keyword, GesTokenKind name, GesTokenKind? next)
    {
        var index = Significant(tokens, keyword + 1);
        if (tokens[index].Kind != name || next is { } follows && tokens[Significant(tokens, index + 1)].Kind != follows) return false;
        _declarations.Add(NameOf(tokens[index])!);
        return true;
    }

    // Whether a message name stands behind `on`, with what follows one.
    private static bool IsHandler(IReadOnlyList<GesToken> tokens, int keyword)
    {
        var name = Significant(tokens, keyword + 1);
        var next = Significant(tokens, name + 1);
        return tokens[name].Kind == GesTokenKind.Message && (tokens[next].Kind == GesTokenKind.As
            ? tokens[Significant(tokens, next + 1)].Kind == GesTokenKind.Identifier
            : tokens[next].Kind is GesTokenKind.LeftParen or GesTokenKind.LeftBrace or GesTokenKind.Matching or GesTokenKind.Without);
    }

    // The next token that is no line break, at most the last one of the source.
    private static int Significant(IReadOnlyList<GesToken> tokens, int index)
    {
        while (index < tokens.Count - 1 && tokens[index].Kind == GesTokenKind.NewLine) index++;
        return Math.Min(index, tokens.Count - 1);
    }

    // The name a token spells, without the sign of its kind.
    private static string? NameOf(GesToken token) => token.Kind switch
    {
        GesTokenKind.Identifier or GesTokenKind.Message => token.Text,
        GesTokenKind.TypeName or GesTokenKind.ConstantReference or GesTokenKind.Selector => token.Text.Substring(1),
        GesTokenKind.HandleTypeName => token.Text.Trim('@', '~'),
        _ => null
    };
}

// A declaration whose blocks may be other ones than those that were read: one of its statements does not parse, or what stands beside it
// does not, because a brace is missing or too many (specs/Diagnostics.md#hidden-findings).
internal sealed class GesBrokenDeclaration
{
    private readonly HashSet<string> _words = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bound = new(StringComparer.Ordinal);
    private bool _bindsAny;

    // Whether a broken statement may bind the name, so that nobody knows what it is, even if another binding is visible.
    internal bool MayBind(string name) => _bindsAny || _words.Contains(name);

    // Whether a binding of the name may be visible when the blocks are repaired.
    internal bool MayReach(string name) => MayBind(name) || _bound.Contains(name);

    // The declaration at an index of the source, null when nothing in or beside it is broken.
    internal static GesBrokenDeclaration? Of(GesSyntaxTree tree, int index)
    {
        if (tree.Diagnostics.Count == 0) return null;
        var siblings = tree.Root.Children;
        var node = siblings[index];
        if (node.Kind == GesSyntaxNodeKind.Error) return null;
        // A declaration may have ended too early, and a misspelled word may stand before its keyword.
        var isBroken = index + 1 < siblings.Count && siblings[index + 1].Kind == GesSyntaxNodeKind.Error || index > 0 && siblings[index - 1] is { Kind: GesSyntaxNodeKind.Error } before && before.EndToken == node.FirstToken;
        var result = new GesBrokenDeclaration();
        if (!result.AddErrors(tree, node) && !isBroken) return null;
        for (var token = node.FirstToken; token < node.EndToken; token++)
            if (tree.Roles[token] is GesSyntaxRole.LetBinding or GesSyntaxRole.ConditionBinding or GesSyntaxRole.LoopBinding or GesSyntaxRole.SelectorBinding or GesSyntaxRole.WeightBinding or
                GesSyntaxRole.FoldAccumulator or GesSyntaxRole.GeneratedBinding or GesSyntaxRole.WatchBinding or GesSyntaxRole.FailureBinding or GesSyntaxRole.AssemblyDeclaration)
                result._bound.Add(tree.Tokens[token].Text);
            // `y in values` on a line of its own may be a clause of the loop above it that lost its `and`.
            else if (tree.Tokens[token].Kind == GesTokenKind.NewLine && token + 2 < node.EndToken && tree.Tokens[token + 1].Kind == GesTokenKind.Identifier && tree.Tokens[token + 2].Kind == GesTokenKind.In)
                result._bound.Add(tree.Tokens[token + 1].Text);
        return result;
    }

    // Adds the words of the error statements; one without the name it binds, or with a text that does not end, could bind any.
    private bool AddErrors(GesSyntaxTree tree, GesSyntaxNode node)
    {
        var found = false;
        foreach (var child in node.Children)
        {
            if (child.Kind != GesSyntaxNodeKind.Error)
            {
                found |= AddErrors(tree, child);
                continue;
            }

            found = true;
            for (var index = child.FirstToken; index < child.EndToken; index++)
            {
                var token = tree.Tokens[index];
                if (token.Kind == GesTokenKind.Identifier) _words.Add(token.Text);
                if (token.Kind == GesTokenKind.Illegal) _bindsAny = true;
                if (token.Kind is not (GesTokenKind.Let or GesTokenKind.For)) continue;
                var name = tree.Tokens[Math.Min(index + 1, tree.Tokens.Count - 1)];
                if (name.Kind != GesTokenKind.Identifier || name.IsWord("from")) _bindsAny = true;
            }
        }

        return found;
    }
}
