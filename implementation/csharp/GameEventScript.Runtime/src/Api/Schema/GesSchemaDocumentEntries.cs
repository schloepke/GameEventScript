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
    // `nothing`, with its place in the document and that of its field in the schema.
    private sealed record EntryClause(GesResolvedType Type, Frame Frame, GesDocumentNode? Value, string Text, int Start, GesUnionChoices Place, int Order);

    // What an element of a covering List names: the key it gives, or none, where that stands, and the element and the field of it that
    // hold the key; the value of the clause itself without an element.
    private readonly record struct EntryKey(string? Text, int Start, int Element = -1, string? Field = null, bool Tag = false)
    {
        internal string Shown => Tag ? "#" + Text : Text!;
    }

    // The clauses found so far, taken back with an alternative that fails.
    private List<EntryClause>? _entryClauses;

    private void Collect(GesResolvedType type, GesDocumentNode value, string text = "")
        => (_entryClauses ??= new()).Add(new EntryClause(type, _frame!, value, text, value.Start, Here(), Array.IndexOf(_frame!.Schema.Fields, _frame.Current)));

    // A field left out: a covering List without elements, or the first name under `or first`.
    private void CollectAbsent(GesResolvedType type, GesResolvedField field, int start)
        => (_entryClauses ??= new()).Add(new EntryClause(type, _frame!, null, "", start, Here().Field(field.Name), Array.IndexOf(_frame!.Schema.Fields, field)));

    // Every name that does not fit the entry it is meant for, with the location of that entry.
    internal List<(GesDocumentException Error, GesSourceLocation? Entry)> CheckEntries(GesDocumentLines lines, EntryLookup entry)
    {
        var errors = new List<(GesDocumentException, GesSourceLocation?)>();
        // Errors at one position follow the fields of their record.
        var clauses = _entryClauses!.ToArray();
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
        if (IsWhenOpen(clause.Type, clause.Frame) || !Applies(clause.Type, clause.Frame) || entry(clause.Value!.Name) is not { } named || named.IsWithin(clause.Type.Within!)) yield break;
        yield return (new Failure(InvalidEntry, clause.Start, clause.Place, null, FailureDetail.Of("{0} is no :{1}", named.Handle, clause.Type.Within!.Name)), named.Origin);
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
        if (IsWhenOpen(clause.Type, clause.Frame) || !Applies(clause.Type, clause.Frame)) yield break;
        var (node, held, type) = HandleOf(clause.Type.AnchorName, clause.Frame);
        if (!held)
        {
            if (clause.Value is not null) yield return (Nameless(clause, new EntryKey(clause.Text, clause.Start, Tag: clause.Type.Kind == GesSchemaTypeKind.Tag), true), null);
            yield break;
        }

        if (Names(node, type!, clause.Type.EntryList!, entry) is not { } names) yield break;
        var keys = names.Keys;
        if (clause.Value is null ? keys.Count == 0 : !Declares(keys, clause.Text))
            yield return (Undeclared(clause, names, clause.Value is null ? null : clause.Text, new EntryKey(null, clause.Start)), names.Origin);
    }

    private static bool Declares(List<(string Name, bool Optional)> keys, string name)
    {
        foreach (var key in keys)
            if (key.Name == name) return true;
        return false;
    }

    // `covering h.l by ...`: each element names a key of the List l in the entry h names, each key once, and each that is not
    // left to the entry by `unless b` is named.
    private IEnumerable<(Failure, GesSourceLocation?)> CoveringEntry(EntryClause clause, EntryLookup entry)
    {
        if (IsWhenOpen(clause.Type, clause.Frame)) yield break;
        var given = Keys(clause, out var hides);
        var applies = Applies(clause.Type, clause.Frame);
        var (node, held, type) = HandleOf(clause.Type.AnchorName, clause.Frame);
        if (!applies || !held)
        {
            // An element without a key is fine where there is nothing to name.
            foreach (var key in given)
                if (key.Text is not null) yield return (Nameless(clause, key, applies), null);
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

            if (text is null || !Declares(keys, text))
                yield return (Undeclared(clause, names, text, key), names.Origin);
            else if (!seen.Add(text))
                yield return (new Failure(DuplicateArgument, key.Start, PlaceOf(clause, key), key.Field, FailureDetail.Of("'{0}' of {1} is given already", names.Shown(text), names.Handle)), names.Origin);
        }

        if (hides) yield break;
        foreach (var (name, optional) in keys)
            if (!optional && seen.Add(name))
                yield return (new Failure(MissingArgument, node!.Start, clause.Place, null, FailureDetail.Of("{0} needs '{1}' of '{2}'", names.Handle, names.Shown(name), clause.Type.EntryList!.List)), names.Origin);
    }

    // A name where the clause does not apply or its handle is absent, so that it names nothing.
    private static Failure Nameless(EntryClause clause, EntryKey key, bool applies)
    {
        var type = clause.Type;
        return new Failure(MissingAnchor, key.Start, PlaceOf(clause, key), key.Field, applies
            ? $"'{key.Shown}' names an entry of '{type.EntryList!.List}', but the document gives '{type.AnchorName}' no value"
            : $"'{key.Shown}' names an entry of '{type.EntryList!.List}', which only a record whose '{type.When}' is {string.Join(" or ", Array.ConvertAll(type.WhenTags, tag => "#" + tag.Tag))} does");
    }

    private static GesUnionChoices PlaceOf(EntryClause clause, EntryKey key) => key.Element < 0 ? clause.Place : clause.Place.Element(key.Element);

    private static Failure Undeclared(EntryClause clause, EntryNames entry, string? text, EntryKey key)
    {
        const int Listed = 8;
        var names = new List<string>();
        for (var index = 0; index < entry.Keys.Count && index < Listed; index++) names.Add(entry.Shown(entry.Keys[index].Name));
        if (entry.Keys.Count > Listed) names.Add("...");
        var declared = names.Count == 0 ? "" : $" ({string.Join(", ", names)})";
        return new Failure(UnknownName, key.Start, PlaceOf(clause, key), key.Field,
            $"{entry.Handle} declares no {(text is null ? "first name" : $"'{entry.Shown(text)}'")} in '{clause.Type.EntryList!.List}'{declared}");
    }

    // The handle that the nearest field h holds, whether the document gives h a value, and h's handle type. The node is null for a
    // value of another alternative, whose entry is known only when the program runs.
    private (GesDocumentNode? Handle, bool Held, GesResolvedHandle? Type) HandleOf(string name, Frame? frame)
    {
        for (; frame is not null; frame = frame.Outer)
        {
            if (GesSchemaRules.Field(frame.Schema.Declared, name) is not { } field) continue;
            if (IsOpen(frame.Map, frame.Schema, name)) return (null, true, null);
            var (value, _) = Held(frame.Map, frame.Schema, name);
            if (value is null) return (null, false, null);
            return (value.Kind == GesDocumentNodeKind.Handle ? value : null, true, Array.Find(field.Alternatives, static type => type.Kind == GesSchemaTypeKind.Handle)!.Handle);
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
            if (index >= 0 || GesSchemaRules.Field(schema.Fields, name)?.Default is not { } standing) return (null, null);
            if (standing.Kind != GesSchemaDefaultKind.Field) return (null, standing);
            name = standing.Name;
        }
    }

    // What each element of a covering List names. `hides` is for a List in which an error may hide a name.
    private List<EntryKey> Keys(EntryClause clause, out bool hides)
    {
        var keys = new List<EntryKey>();
        hides = clause.Value is not null && IsBroken(clause.Value);
        if (clause.Value is null) return keys;
        var element = clause.Type.Element!;
        var by = clause.Type.EntryList!;
        for (var index = 0; index < clause.Value.Children.Length; index++)
        {
            var item = clause.Value.Children[index];
            var none = new EntryKey(null, item.Start, index);
            if (EntrySchema(item, element, clause.Place, index) is not { } schema || GesSchemaDocument.Entries(EntryRecord(item, schema)) is not { } fields)
            {
                if (_findings is null) keys.Add(none);
                else hides = true;
                continue;
            }

            var name = by.By;
            if (IsOpen(fields, schema, by.By))
            {
                hides = true;
                continue;
            }

            if (by.ByTags.Length > 0)
            {
                var tag = Text(Held(fields, schema, by.By));
                name = Array.Find(by.ByTags, pair => pair.Tag == tag).Field;
                if (name is not null && IsOpen(fields, schema, name))
                {
                    hides = true;
                    continue;
                }
            }

            if (name is null || Held(fields, schema, name) is var held && Text(held) is not { } text) keys.Add(none);
            else keys.Add(new EntryKey(text, held.Value?.Start ?? item.Start, index, name, held.Value?.Kind == GesDocumentNodeKind.Tag || held.Default?.Kind == GesSchemaDefaultKind.Tag));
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
