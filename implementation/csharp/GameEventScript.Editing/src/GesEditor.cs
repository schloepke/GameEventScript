// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Editing;

// The help for the texts of one check: its schemas, its scripts and its documents. Every offset that goes in or out is one of the text with
// its byte order mark.
internal sealed class GesEditor(GesSchemaIndex schemas, GesScriptModel? scripts, IReadOnlyList<GesDocumentText> documents)
{
    private readonly Dictionary<GesDocumentText, IReadOnlyList<GesEditName>> _documentNames = [];

    internal GesSchemaIndex Schemas { get; } = schemas;

    internal GesScriptModel? Scripts { get; } = scripts;

    internal IReadOnlyList<GesDocumentText> Documents { get; } = documents;

    internal GesEditText? Text(string name)
    {
        foreach (var document in Documents)
            if (document.Name == name) return document;
        foreach (var script in Scripts?.Scripts ?? [])
            if (script.Name == name) return script;
        foreach (var source in Schemas.Sources)
            if (source.Name == name) return source;
        return null;
    }

    internal GesCompletionList Completion(string name, int offset)
    {
        var text = Text(name);
        // Nothing stands before a byte order mark.
        if (offset < text?.Shift) return GesCompletionList.Empty(offset);
        var place = Inside(text, offset);
        var list = text switch
        {
            GesScriptText script => GesScriptCompletion.At(Scripts!, script, place),
            GesSchemaText source => GesSchemaCompletion.At(Schemas, source, place),
            GesDocumentText document => GesDocumentModel.Completion(document, Schemas, place),
            _ => GesCompletionList.Empty(offset)
        };
        return text is null ? list : list with { Start = list.Start + text.Shift, End = list.End + text.Shift };
    }

    // What the name at a place stands for, or null where there is none or its meaning is not sure.
    internal GesHover? Hover(string name, int offset)
    {
        if (Text(name) is not { } text || At(text, Inside(text, offset)) is not [var found, ..] || Symbol(found.Key) is not { } symbol) return null;
        var source = symbol.Text ?? (symbol.Declaration is { } declaration ? GesEditTokens.Slice(declaration.Source.Text, declaration.Start, declaration.End) : null);
        if (source is null) return null;
        var comment = symbol.Declaration is { } commented ? GesEditTokens.CommentAbove(commented.Source.Text, commented.Start) : symbol.Place is { } place ? GesEditTokens.CommentAbove(place.Source.Text, place.Start) : null;
        var language = (symbol.Declaration ?? symbol.Place)?.Source switch { GesScriptText => "ges", GesDocumentText => "gesd", _ => "gess" };
        return new GesHover(found.Start + text.Shift, found.End + text.Shift, source, symbol.Type, symbol.Owner, comment) { Language = language };
    }

    // Where the name at a place is declared. A parameter of a handler leads to the message that it is an argument of.
    internal IReadOnlyList<GesEditPlace> Definition(string name, int offset)
    {
        if (Text(name) is not { } text) return [];
        var names = At(text, Inside(text, offset));
        if (names.Count == 0) return [];
        if (names[0].IsDeclaration)
            foreach (var other in names)
                if (other.Start == names[0].Start && !other.IsDeclaration && Places(other.Key) is { Count: > 0 } outer) return outer;
        return Places(names[0].Key);
    }

    // The key of the name at a place, with which its uses are found.
    internal string? KeyAt(string name, int offset) => Text(name) is { } text && At(text, Inside(text, offset)) is [var found, ..] ? found.Key : null;

    internal GesEditSymbol? Symbol(string key)
    {
        if (!key.StartsWith("d-", StringComparison.Ordinal)) return Scripts?.Symbol(key) ?? Schemas.Symbol(key);
        foreach (var document in Documents)
            if (key.StartsWith("d-name:" + document.Name + "|", StringComparison.Ordinal)) return GesDocumentModel.Symbol(document, key);
        return null;
    }

    // The places where a name is declared, without those of the language itself, which has no source.
    internal IReadOnlyList<GesEditPlace> Places(string key)
    {
        var result = new List<GesEditPlace>();
        if (Symbol(key) is not { } symbol) return result;
        foreach (var place in symbol.Places ?? (symbol.Place is { } one ? [one] : (IReadOnlyList<GesEditPlace>)[]))
            if (place.Source.Name.Length > 0) result.Add(Outside(place));
        return result;
    }

    // The key of what is declared at a place, of the same kind as another key, or null.
    internal string? KeyOf(string name, int start, string other)
    {
        if (Text(name) is not { } text) return null;
        var kind = other.Substring(0, other.IndexOf(':') + 1);
        foreach (var found in NamesOf(text))
            if (found.IsDeclaration && found.Start + text.Shift == start && found.Key.StartsWith(kind, StringComparison.Ordinal)) return found.Key;
        return null;
    }

    // Every place of a text that names a key, with whether it is a declaration.
    internal IReadOnlyList<(GesEditPlace Place, bool IsDeclaration)> Uses(GesEditText text, string key)
    {
        var result = new List<(GesEditPlace, bool)>();
        foreach (var name in NamesOf(text))
            if (name.Key == key) result.Add((Outside(new GesEditPlace(text, name.Start, name.End)), name.IsDeclaration));
        return result;
    }

    internal IReadOnlyList<GesEditName> NamesOf(GesEditText text)
    {
        switch (text)
        {
            case GesScriptText script: return Scripts!.NamesOf(script);
            case GesSchemaText source: return Schemas.NamesOf(source);
            case GesDocumentText document:
                if (!_documentNames.TryGetValue(document, out var names)) _documentNames[document] = names = GesDocumentModel.NamesOf(document, Schemas);
                return names;
            default: return [];
        }
    }

    private IReadOnlyList<GesEditName> At(GesEditText text, int offset)
    {
        if (text is GesScriptText script) return Scripts!.NamesAt(script, offset);
        var result = new List<GesEditName>();
        foreach (var name in NamesOf(text))
            if (name.Start <= offset && offset <= name.End) result.Add(name);
        // At the border of two names the one that begins counts.
        result.Sort((left, right) => left.Start != right.Start ? right.Start.CompareTo(left.Start) : right.IsDeclaration.CompareTo(left.IsDeclaration));
        return result;
    }

    private static int Inside(GesEditText? text, int offset) => text is null ? offset : Math.Min(Math.Max(offset - text.Shift, 0), text.Text.Length);

    private static GesEditPlace Outside(GesEditPlace place) => place with { Start = place.Start + place.Source.Shift, End = place.End + place.Source.Shift };
}
