// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// What a document asks of other store entries: names of entries of a List there (specs/Schemas.md#names-in-another-entry), `name in
// h.l` and `covering h.l by ...`, and the rule an entry passes (specs/Schemas.md#restricted-handles), `@X in :P`. The check of a
// document only collects where they stand, without choosing an alternative by them; reading a store compares them once every entry
// is checked, because entries may name each other in a circle.
internal sealed partial class GesSchemaDocumentCheck
{
    // The entry a handle names, or null for one that is missing, failed its own check or has no known store, which is not
    // compared.
    internal delegate GesSchemaNamedEntry? EntryLookup(string handle);

    // What an entry declares in a List: the key of each List entry in order with whether `unless b` lets it be left out, and
    // whether the keys are Tags.
    private sealed record EntryNames(string Handle, List<(string Name, bool Optional)> Keys, bool Tags, GesSourceLocation? Origin)
    {
        internal string Shown(string name) => Tags ? "#" + name : name;
    }

    // A clause on a value the document holds, or on a field it leaves out, where `Value` is null and `Start` is the record or the
    // `nothing`, with the exact path of the value and the place of its field in the schema.
    private sealed record EntryClause(GesResolvedType Type, Frame Frame, GesDocumentNode? Value, string Text, int Start, string Path, string Position, int Order);

    // What an element of a covering List names: the key it gives, or none, and where that stands.
    private readonly record struct EntryKey(string? Text, int Start, string Path, bool Tag = false)
    {
        internal string Shown => Tag ? "#" + Text : Text!;
    }

    // The clauses found so far, taken back with an alternative that fails and repeated with one whose answer is cached.
    private readonly List<EntryClause> _entryClauses = new();
    private readonly Dictionary<Key, EntryClause[]> _madeEntryClauses = new();

    private void Collect(GesResolvedType type, GesDocumentNode value, string text = "")
        => _entryClauses.Add(new EntryClause(type, _frame!, value, text, value.Start, _path, _position, Array.FindIndex(_frame!.Schema.Fields, field => field.Name == _frame.Current)));

    // A field left out: a covering List without elements, or the first name under `or first`.
    private void CollectAbsent(GesResolvedType type, GesResolvedField field, int start)
        => _entryClauses.Add(new EntryClause(type, _frame!, null, "", start, Join(_path, field.Name), Join(_position, field.Name), Array.IndexOf(_frame!.Schema.Fields, field)));

    // Every name that does not fit the entry it is meant for, with the location of that entry.
    internal List<(GesDocumentException Error, GesSourceLocation? Entry)> CheckEntries(GesDocumentLines lines, EntryLookup entry)
    {
        var errors = new List<(GesDocumentException, GesSourceLocation?)>();
        // Errors at one position follow the fields of their record.
        var clauses = _entryClauses.ToArray();
        var order = new int[clauses.Length];
        for (var index = 0; index < order.Length; index++) order[index] = index;
        Array.Sort(order, (left, right) => clauses[left].Order != clauses[right].Order ? clauses[left].Order.CompareTo(clauses[right].Order) : left.CompareTo(right));
        foreach (var index in order)
        {
            var clause = clauses[index];
            var failures = clause.Type.Within is not null ? EntryWithin(clause, entry)
                : clause.Type.Anchor == GesSchemaAnchorKind.Covering ? CoveringEntry(clause, entry)
                : NameInEntry(clause, entry);
            foreach (var (failure, origin) in failures) errors.Add((Error(lines, failure), origin));
        }

        return errors;
    }

    // `@X in :P`: the entry the handle names passes the rule of the filtered projection P.
    private IEnumerable<(Failure, GesSourceLocation?)> EntryWithin(EntryClause clause, EntryLookup entry)
    {
        if (!Applies(clause.Type, clause.Frame) || entry(clause.Value!.Name) is not { } named || named.IsWithin(clause.Type.Within!)) yield break;
        yield return (Fail(InvalidEntry, clause.Start, clause.Path, $"{named.Handle} is no :{clause.Type.Within!.Name}"), named.Origin);
    }

    private static EntryNames? Names(GesDocumentNode? handle, GesResolvedHandle type, GesSchemaEntryListSyntax list, EntryLookup entry)
    {
        if (handle is null || entry(handle.Name) is not { } named) return null;
        var (names, tags) = named.DeclaredNames(type, list);
        return new EntryNames(named.Handle, names, tags, named.Origin);
    }

    // `name in h.l`: a key of the List l in the entry h names; one left out under `or first` is the first, which must exist.
    private IEnumerable<(Failure, GesSourceLocation?)> NameInEntry(EntryClause clause, EntryLookup entry)
    {
        if (!Applies(clause.Type, clause.Frame)) yield break;
        var (node, held, type) = HandleOf(clause.Type.AnchorName, clause.Frame);
        if (!held)
        {
            if (clause.Value is not null) yield return (Nameless(clause.Type, new EntryKey(clause.Text, clause.Start, clause.Path, clause.Type.Kind == GesSchemaTypeKind.Tag), true), null);
            yield break;
        }

        if (Names(node, type!, clause.Type.EntryList!, entry) is not { } names) yield break;
        var keys = names.Keys;
        if (clause.Value is null ? keys.Count == 0 : !keys.Exists(key => key.Name == clause.Text))
            yield return (Undeclared(clause.Type, names, clause.Value is null ? null : clause.Text, clause.Start, clause.Path), names.Origin);
    }

    // `covering h.l by ...`: each element names a key of the List l in the entry h names, each key once, and each that is not
    // left to the entry by `unless b` is named.
    private IEnumerable<(Failure, GesSourceLocation?)> CoveringEntry(EntryClause clause, EntryLookup entry)
    {
        var given = Keys(clause);
        var applies = Applies(clause.Type, clause.Frame);
        var (node, held, type) = HandleOf(clause.Type.AnchorName, clause.Frame);
        if (!applies || !held)
        {
            // An element without a key is fine where there is nothing to name.
            foreach (var key in given)
                if (key.Text is not null) yield return (Nameless(clause.Type, key, applies), null);
            yield break;
        }

        // A value other than a handle names its entry only when the program runs.
        if (Names(node, type!, clause.Type.EntryList!, entry) is not { } names) yield break;
        var keys = names.Keys;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var first = false;
        foreach (var key in given)
        {
            var text = key.Text;
            if (text is null)
            {
                // All elements without a key stand for the first one, once.
                if (first || !clause.Type.OrFirst) continue;
                first = true;
                if (keys.Count > 0) text = keys[0].Name;
            }

            if (text is null || !keys.Exists(declared => declared.Name == text))
                yield return (Undeclared(clause.Type, names, text, key.Start, key.Path), names.Origin);
            else if (!seen.Add(text))
                yield return (Fail(DuplicateArgument, key.Start, key.Path, $"'{names.Shown(text)}' of {names.Handle} is given already"), names.Origin);
        }

        foreach (var (name, optional) in keys)
            if (!optional && seen.Add(name))
                yield return (Fail(MissingArgument, node!.Start, clause.Path, $"{names.Handle} needs '{names.Shown(name)}' of '{clause.Type.EntryList!.List}'"), names.Origin);
    }

    // A name where the clause does not apply or its handle is absent, so that it names nothing.
    private Failure Nameless(GesResolvedType type, EntryKey key, bool applies)
        => Fail(MissingAnchor, key.Start, key.Path, applies
            ? $"'{key.Shown}' names an entry of '{type.EntryList!.List}', but the document gives '{type.AnchorName}' no value"
            : $"'{key.Shown}' names an entry of '{type.EntryList!.List}', which only a record whose '{type.When}' is {string.Join(" or ", Array.ConvertAll(type.WhenTags, tag => "#" + tag.Tag))} does");

    private Failure Undeclared(GesResolvedType type, EntryNames entry, string? text, int start, string path)
    {
        const int Listed = 8;
        var names = new List<string>();
        for (var index = 0; index < entry.Keys.Count && index < Listed; index++) names.Add(entry.Shown(entry.Keys[index].Name));
        if (entry.Keys.Count > Listed) names.Add("...");
        var declared = names.Count == 0 ? "" : $" ({string.Join(", ", names)})";
        return Fail(UnknownName, start, path, $"{entry.Handle} declares no {(text is null ? "first name" : $"'{entry.Shown(text)}'")} in '{type.EntryList!.List}'{declared}");
    }

    // The handle that the nearest field h holds, whether the document gives h a value, and h's handle type. The node is null for a
    // value of another alternative, whose entry is known only when the program runs.
    private (GesDocumentNode? Handle, bool Held, GesResolvedHandle? Type) HandleOf(string name, Frame? frame)
    {
        for (; frame is not null; frame = frame.Outer)
        {
            if (Array.Find(frame.Schema.Fields, candidate => candidate.Name == name) is not { } field) continue;
            var (value, _) = Held(frame.Map, frame.Schema, name);
            if (value is null) return (null, false, null);
            return (value.Kind == GesDocumentNodeKind.Handle ? value : null, true, Array.Find(field.Alternatives, type => type.Kind == GesSchemaTypeKind.Handle)!.Handle);
        }

        return (null, false, null);
    }

    // The value a field holds: the one written, one its default takes from a sibling, or its literal default; none when it is
    // left out or holds nothing.
    private (GesDocumentNode? Value, GesResolvedDefault? Default) Held(GesDocumentNode map, GesResolvedDeclaration schema, string name)
    {
        while (true)
        {
            var index = Array.IndexOf(map.Labels, name);
            if (index >= 0 && Given(map.Children[index]) is { Kind: not GesDocumentNodeKind.Nothing } written) return (written, null);
            if (index >= 0 || Array.Find(schema.Fields, field => field.Name == name)?.Default is not { } standing) return (null, null);
            if (standing.Kind != GesSchemaDefaultKind.Field) return (null, standing);
            name = standing.Name;
        }
    }

    // What each element of a covering List names.
    private List<EntryKey> Keys(EntryClause clause)
    {
        var keys = new List<EntryKey>();
        if (clause.Value is null) return keys;
        var element = clause.Type.Element!;
        var by = clause.Type.EntryList!;
        for (var index = 0; index < clause.Value.Children.Length; index++)
        {
            var item = clause.Value.Children[index];
            var path = clause.Path + "[]";
            var none = new EntryKey(null, item.Start, path);
            if (EntrySchema(item, element, Element(clause.Position, index)) is not { } schema || GesSchemaDocument.Entries(EntryRecord(item, schema)) is not { } fields)
            {
                keys.Add(none);
                continue;
            }

            var name = by.By;
            if (by.ByTags.Length > 0)
            {
                var tag = Text(Held(fields, schema, by.By));
                name = Array.Find(by.ByTags, pair => pair.Tag == tag).Field;
            }

            if (name is null || Held(fields, schema, name) is var held && Text(held) is not { } text) keys.Add(none);
            else keys.Add(new EntryKey(text, held.Value?.Start ?? item.Start, Join(path, name), held.Value?.Kind == GesDocumentNodeKind.Tag || held.Default?.Kind == GesSchemaDefaultKind.Tag));
        }

        return keys;
    }

    // The text of a Text or Tag a field holds, written or by default.
    private static string? Text((GesDocumentNode? Value, GesResolvedDefault? Default) held) => held switch
    {
        ({ Kind: GesDocumentNodeKind.Text or GesDocumentNodeKind.Tag } value, _) => value.Name,
        (null, { Kind: GesSchemaDefaultKind.Text or GesSchemaDefaultKind.Tag } standing) => standing.Name,
        _ => null
    };
}
