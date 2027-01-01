// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

// What a dependent field needs of the field its constraint names (specs/Schemas.md#dependent-fields).
internal enum GesAnchorNeedKind : byte
{
    Path,
    Root,
    Name,
    Argument,
    Handler,
    TypeAt,
    Covering,

    // `relative` or `relative to enclosing g`: a field of the same name, or g, in an enclosing record, which may be absent.
    Relative,

    // `or t (...)` after `relative to enclosing g`: a Tag field t in the enclosing records, which may be absent; some record
    // that can enclose a field of the clause holds each listed tag.
    EnclosingTag,

    // `name in h.l` and `covering h.l by ...`: a field with one handle alternative, whose type's state declares the keyed List l.
    Entry
}

// One anchor a dependent field looks up, where its name stands.
internal sealed class GesAnchorNeed
{
    internal GesAnchorNeedKind Kind { get; init; }

    internal string Name { get; init; } = "";

    // The anchor of a relative path, which the enclosing path must share.
    internal string PathAnchor { get; init; } = "";

    // The pairs of an enclosing tag clause and the written clause they come from, whose tags the Tag t of some enclosing
    // record must be able to hold.
    internal GesResolvedTagStart[] TagStarts { get; init; } = [];

    internal GesTagClause? TagClause { get; init; }

    // The type with the clause of a name in another entry.
    internal GesResolvedType? EntryType { get; init; }

    internal string Declaration { get; init; } = "";

    internal int Offset { get; init; }

    internal GesFileScope Scope { get; init; } = null!;

    // The field whose clause it is, by its source and place, so that the clause gives one error.
    internal int Field { get; init; }

    internal (GesFileScope, int) Clause => (Scope, Field);
}

// Checks the anchors of dependent fields. An anchor is looked up in the field's own record and then in the records that
// enclose it, so each declaration keeps the anchors none of its fields holds, for the records that reach it. A
// declaration no other one reaches is checked as a root when the set is read, any other when it is bound or checks a
// document. Each port keeps this order, which decides the first error.
internal static class GesSchemaAnchors
{
    // `isWhole` tells whether every declaration is known completely; otherwise nobody knows what encloses a record.
    internal static void Check(List<GesResolvedDeclaration> ordered, bool isWhole)
    {
        // The clauses with an error, none of whose needs is judged any more.
        var broken = new HashSet<(GesFileScope, int)>();
        foreach (var declaration in ordered) declaration.IndexNames();
        // An abstract schema's fields are checked in the schemas that take them.
        foreach (var declaration in ordered) declaration.OpenAnchors = declaration.Abstract ? [] : Local(declaration, broken);
        var tagNeeds = new List<GesAnchorNeed>();
        foreach (var declaration in ordered)
            foreach (var need in declaration.OpenAnchors)
                if (need.Kind == GesAnchorNeedKind.EnclosingTag) tagNeeds.Add(need);
        var held = new Dictionary<GesTagClause, HashSet<string>>();
        var verified = new HashSet<(GesResolvedDeclaration, GesAnchorNeed)>();
        var children = new Dictionary<GesResolvedDeclaration, List<GesResolvedDeclaration>>();
        foreach (var declaration in ordered) children[declaration] = Children(declaration);
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var declaration in ordered)
            {
                foreach (var child in children[declaration])
                {
                    for (var index = 0; index < child.OpenAnchors.Count; index++)
                    {
                        var need = child.OpenAnchors[index];
                        if (broken.Contains(need.Clause) || !verified.Add((declaration, need))) continue;
                        if (need.Kind == GesAnchorNeedKind.EnclosingTag)
                        {
                            // Every record that can enclose the field counts, so the Tag t passes on outward.
                            if (Find(declaration, need.Name) is { } tag) Hold(need, tag, held);
                        }
                        else if (Find(declaration, need.Name) is { } field)
                        {
                            Verify(need, field, broken);
                            continue;
                        }
                        else if (declaration.MayHave(need.Name)) continue;

                        if (!declaration.OpenAnchors.Contains(need))
                        {
                            declaration.OpenAnchors.Add(need);
                            changed = true;
                        }
                    }
                }
            }
        }

        if (!isWhole) return;
        CheckHeld(tagNeeds, held, broken);
        var reached = new HashSet<GesResolvedDeclaration>();
        foreach (var declaration in ordered)
            foreach (var child in children[declaration])
                if (child != declaration) reached.Add(child);
        foreach (var declaration in ordered)
            if (!declaration.Abstract && !reached.Contains(declaration))
                foreach (var need in declaration.OpenAnchors)
                    if (!Optional(need) && broken.Add(need.Clause)) need.Scope.Report(MissingAnchor(need, declaration));
    }

    // Whether a declaration's fields still look for an anchor or root list that no field of it holds; a relative path may
    // start at its anchor instead.
    internal static bool NeedsEnclosingRecord(GesResolvedDeclaration declaration)
    {
        foreach (var need in declaration.OpenAnchors)
            if (!Optional(need)) return true;
        return false;
    }

    // Whether a record around the field may lack the anchor: an enclosing path or Tag that only gives a start where present.
    private static bool Optional(GesAnchorNeed need) => need.Kind is GesAnchorNeedKind.Relative or GesAnchorNeedKind.EnclosingTag;

    // A root has no record around it, so every anchor its fields still look for is missing; a relative path then starts at
    // its anchor.
    internal static void CheckRoot(GesResolvedDeclaration root)
    {
        foreach (var need in root.OpenAnchors)
            if (!Optional(need)) throw MissingAnchor(need, root);
    }

    private static GesSchemaException MissingAnchor(GesAnchorNeed need, GesResolvedDeclaration root)
        => need.Scope.Error(Code.UnknownName, need.Offset,
            $"The {(need.Kind == GesAnchorNeedKind.Root ? "root list" : "anchor")} '{need.Name}' of a field of '{need.Declaration}' is no field of it or of a record that encloses it from the root '{root.Name}'.");

    // The anchors of a declaration's own fields that none of its fields holds; those it holds are verified here.
    private static List<GesAnchorNeed> Local(GesResolvedDeclaration declaration, HashSet<(GesFileScope, int)> broken)
    {
        var needs = new List<GesAnchorNeed>();
        foreach (var field in declaration.Fields)
        {
            try
            {
                foreach (var type in field.Alternatives) Collect(declaration, field, type, needs);
            }
            catch (GesSchemaException error)
            {
                broken.Add((field.Scope, field.Offset));
                field.Scope.Report(error);
            }
        }

        var open = new List<GesAnchorNeed>();
        foreach (var need in needs)
        {
            if (broken.Contains(need.Clause)) continue;
            // The own record is not enclosing, so a relative path and its Tag look only outward.
            if (Optional(need)) open.Add(need);
            else if (Find(declaration, need.Name) is { } field) Verify(need, field, broken);
            else if (!declaration.MayHave(need.Name)) open.Add(need);
        }

        HashSet<GesResolvedField>? cyclic = null;
        foreach (var field in declaration.Fields)
        {
            if (broken.Contains((field.Scope, field.Offset))) continue;
            try { CheckRelativeTo(declaration, field, ref cyclic); }
            catch (GesSchemaException error)
            {
                broken.Add((field.Scope, field.Offset));
                field.Scope.Report(error);
            }
        }

        return open;
    }

    private static void Collect(GesResolvedDeclaration declaration, GesResolvedField field, GesResolvedType type, List<GesAnchorNeed> needs)
    {
        GesAnchorNeed Need(GesAnchorNeedKind kind, string name, int offset, string pathAnchor = "")
            => new() { Kind = kind, Name = name, PathAnchor = pathAnchor, Declaration = declaration.Name, Offset = offset, Scope = field.Scope, Field = field.Offset };

        if (type.When.Length > 0) CheckWhen(declaration, field, type);
        if (type.EntryList is not null)
        {
            needs.Add(new GesAnchorNeed
            {
                Kind = GesAnchorNeedKind.Entry,
                Name = type.AnchorName,
                EntryType = type,
                Declaration = declaration.Name,
                Offset = type.AnchorOffset,
                Scope = field.Scope,
                Field = field.Offset
            });
            foreach (var element in type.Element ?? []) Collect(declaration, field, element, needs);
            return;
        }

        switch (type.Anchor)
        {
            case GesSchemaAnchorKind.Path:
                needs.Add(Need(GesAnchorNeedKind.Path, type.AnchorName, type.AnchorOffset));
                for (var index = 0; index < type.Roots.Length; index++) needs.Add(Need(GesAnchorNeedKind.Root, type.Roots[index], type.RootOffsets[index]));
                if (type.Relative && type.RelativeTo.Length == 0)
                {
                    needs.Add(type.Enclosing.Length > 0
                        ? Need(GesAnchorNeedKind.Relative, type.Enclosing, type.EnclosingOffset, type.AnchorName)
                        : Need(GesAnchorNeedKind.Relative, field.Name, type.AnchorOffset, type.AnchorName));
                }

                if (type.EnclosingTag.Length > 0)
                {
                    needs.Add(new GesAnchorNeed
                    {
                        Kind = GesAnchorNeedKind.EnclosingTag,
                        Name = type.EnclosingTag,
                        TagStarts = type.TagStarts,
                        TagClause = type.TagClause,
                        Declaration = declaration.Name,
                        Offset = type.EnclosingTagOffset,
                        Scope = field.Scope,
                        Field = field.Offset
                    });
                }

                break;
            case GesSchemaAnchorKind.Name: needs.Add(Need(GesAnchorNeedKind.Name, type.AnchorName, type.AnchorOffset)); break;
            case GesSchemaAnchorKind.Argument: needs.Add(Need(GesAnchorNeedKind.Argument, type.AnchorName, type.AnchorOffset)); break;
            case GesSchemaAnchorKind.Handler: needs.Add(Need(GesAnchorNeedKind.Handler, type.AnchorName, type.AnchorOffset)); break;
            case GesSchemaAnchorKind.TypeAt: needs.Add(Need(GesAnchorNeedKind.TypeAt, type.AnchorName, type.AnchorOffset)); break;
            case GesSchemaAnchorKind.ValueOf:
                // `value of` reads a sibling's type, never one of an enclosing record.
                var sibling = Find(declaration, type.AnchorName)
                    ?? throw field.Scope.MissingField(declaration, type.AnchorName, Code.UnknownName, type.AnchorOffset, $"'{type.AnchorName}' is no field of '{declaration.Name}', whose :Type 'value of' reads.");
                if (!Array.TrueForAll(sibling.Alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Type))
                    throw field.Scope.Error(Code.InvalidAnchor, type.AnchorOffset, $"'{type.AnchorName}' holds no :Type, which 'value of' reads.");
                break;
            case GesSchemaAnchorKind.Covering:
                needs.Add(Need(GesAnchorNeedKind.Covering, type.AnchorName, type.AnchorOffset));
                foreach (var element in type.Element ?? [])
                {
                    if (element.Reference is not { } record || !Array.Exists(record.Declared, candidate => Array.Exists(candidate.Alternatives,
                            alternative => alternative.Anchor == GesSchemaAnchorKind.Argument && alternative.AnchorName == type.AnchorName)))
                        throw element.Reference?.IsIncomplete == true ? GesSchemaException.Hidden() : field.Scope.Error(Code.InvalidAnchor, type.AnchorOffset, $"Each element of a List covering '{type.AnchorName}' is a schema with an 'argument of {type.AnchorName}' field.");
                }

                break;
        }

        foreach (var element in type.Element ?? []) Collect(declaration, field, element, needs);
    }

    // `when t (#a, ...)` reads a closed Tag field of the own record, never one of an enclosing record, which holds each listed tag.
    private static void CheckWhen(GesResolvedDeclaration declaration, GesResolvedField field, GesResolvedType type)
    {
        var tag = Find(declaration, type.When)
            ?? throw field.Scope.MissingField(declaration, type.When, Code.UnknownName, type.WhenOffset, $"'{type.When}' is no field of '{declaration.Name}', whose tag 'when' reads.");
        if (tag.Alternatives is not [{ Kind: GesSchemaTypeKind.Tag, Tags: { } members }])
            throw field.Scope.Error(Code.InvalidAnchor, type.WhenOffset, $"'{type.When}' is not a closed :Tag field, whose tag 'when' reads.");
        foreach (var listed in type.WhenTags)
            if (Array.IndexOf(members, listed.Tag) < 0) throw field.Scope.Error(Code.InvalidAnchor, listed.Offset, $"'{type.When}' holds no '#{listed.Tag}'.");
    }

    // `relative to g` reads in the type its sibling path selects, which must share its anchor; such siblings form no cycle. What is wrong with
    // a sibling is its own error, and a cycle that of its first field; `cyclic` holds the fields of the cycles found.
    private static void CheckRelativeTo(GesResolvedDeclaration declaration, GesResolvedField field, ref HashSet<GesResolvedField>? cyclic)
    {
        var current = field;
        var seen = new HashSet<GesResolvedField> { field };
        while (PathOf(current) is { RelativeTo.Length: > 0 } path)
        {
            var sibling = Find(declaration, path.RelativeTo)
                ?? throw (current != field ? GesSchemaException.Hidden() : current.Scope.MissingField(declaration, path.RelativeTo, Code.UnknownName, path.RelativeToOffset, $"'{path.RelativeTo}' is no field of '{declaration.Name}', which 'relative to' names."));
            if (PathOf(sibling) is not { } other || other.AnchorName != path.AnchorName)
                throw current != field ? GesSchemaException.Hidden() : current.Scope.Error(Code.InvalidAnchor, path.RelativeToOffset, $"'{path.RelativeTo}' is no path in '{path.AnchorName}', which 'relative to' reads in.");
            if (!seen.Add(sibling))
            {
                if (sibling != field || cyclic?.Contains(field) == true) return;
                (cyclic ??= []).UnionWith(seen);
                var start = PathOf(field)!;
                throw field.Scope.Error(Code.Cycle, start.RelativeToOffset, $"The relative paths of '{field.Name}' form a cycle.");
            }

            current = sibling;
        }
    }

    // A List in another entry: the handle field names one handle type with a state schema, which declares the keyed List, and a
    // covering List names the keys of that List by fields of its elements.
    private static void VerifyEntry(GesAnchorNeed need, GesResolvedField field)
    {
        var type = need.EntryType!;
        var clause = type.EntryList!;
        var handles = Array.FindAll(field.Alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Handle);
        if (handles is not [{ Handle: { } handle }])
            throw need.Scope.Error(Code.InvalidAnchor, need.Offset, $"'{need.Name}' holds no handle of exactly one type, whose entry declares '{clause.List}'.");
        if (handle.IsStateBroken) throw GesSchemaException.Hidden();
        if (handle.State is not { } state)
            throw need.Scope.Error(Code.InvalidAnchor, need.Offset, $"'@{handle.Name}' has no state schema, whose List '{clause.List}' would declare names.");
        var list = Find(state, clause.List)
            ?? throw need.Scope.MissingField(state, clause.List, Code.UnknownName, clause.ListOffset, $"'{clause.List}' is no field of ':{state.Name}', the state of '@{handle.Name}'.");
        if (KeyedListProblem(list, typed: false) is { } problem)
            throw HoldsIncomplete(list) ? GesSchemaException.Hidden() : need.Scope.Error(Code.InvalidRoot, clause.ListOffset, $"'{clause.List}' is not a keyed List, whose entries declare names: {problem}.");
        if (type.Anchor != GesSchemaAnchorKind.Covering) return;

        var entries = list.Alternatives[0].Element!;
        var key = Array.Find(entries[0].Reference!.Fields, candidate => candidate.Marker == GesSchemaFieldMarker.Key)!.Alternatives[0].Kind;
        var elements = new List<GesResolvedDeclaration>();
        foreach (var element in type.Element!)
            if (element.Reference is { } schema) elements.Add(schema);
        if (elements.Count == 0) throw need.Scope.Error(Code.InvalidAnchor, clause.ByOffset, $"No element of a List covering '{need.Name}.{clause.List}' is a schema, whose '{clause.By}' 'by' reads.");
        if (elements.Exists(element => Find(element, clause.By) is null && element.MayHave(clause.By))) throw GesSchemaException.Hidden();
        if (!elements.Exists(element => Find(element, clause.By) is not null))
            throw need.Scope.Error(Code.UnknownName, clause.ByOffset, $"'{clause.By}' is no field of an element, which 'by' reads.");
        if (clause.ByTags.Length == 0)
        {
            if (!type.OrFirst && (elements.Count < type.Element!.Length || elements.Exists(element => Find(element, clause.By) is null)))
                throw need.Scope.Error(Code.InvalidAnchor, clause.ByOffset, $"Each element of the List is a schema with a field '{clause.By}'; with 'or first' another one stands for the first name.");
            foreach (var element in elements)
                if (Find(element, clause.By) is { } named) CheckKey(need, type, named, clause.ByOffset, key);
        }
        else
        {
            foreach (var element in elements)
                if (Find(element, clause.By) is { } tag && tag.Alternatives is not [{ Kind: GesSchemaTypeKind.Tag, Tags: not null }])
                    throw need.Scope.Error(Code.InvalidAnchor, clause.ByOffset, $"'{clause.By}' is not a closed :Tag field, whose tag 'by' reads.");
            for (var index = 0; index < clause.ByTags.Length; index++)
            {
                var pair = clause.ByTags[index];
                for (var earlier = 0; earlier < index; earlier++)
                    if (clause.ByTags[earlier].Tag == pair.Tag) throw need.Scope.Error(Code.InvalidAnchor, pair.Offset, $"Tag '#{pair.Tag}' is listed twice.");
                var held = elements.FindAll(element => Find(element, clause.By) is { } tag && Array.IndexOf(tag.Alternatives[0].Tags!, pair.Tag) >= 0);
                if (held.Count == 0) throw need.Scope.Error(Code.InvalidAnchor, pair.Offset, $"'{clause.By}' holds no '#{pair.Tag}'.");
                foreach (var element in held)
                {
                    var named = Find(element, pair.Field)
                        ?? throw need.Scope.MissingField(element, pair.Field, Code.UnknownName, pair.FieldOffset, $"'{pair.Field}' is no field of '{element.Name}', which 'by' reads.");
                    CheckKey(need, type, named, pair.FieldOffset, key);
                }
            }
        }

        if (clause.Unless.Length == 0) return;
        foreach (var entry in entries)
        {
            var optional = Find(entry.Reference!, clause.Unless)
                ?? throw need.Scope.MissingField(entry.Reference!, clause.Unless, Code.UnknownName, clause.UnlessOffset, $"'{clause.Unless}' is no field of '{entry.Reference!.Name}', which 'unless' reads.");
            if (optional.Alternatives is not [{ Kind: GesSchemaTypeKind.Boolean }])
                throw need.Scope.Error(Code.InvalidAnchor, clause.UnlessOffset, $"'{clause.Unless}' is no :Boolean, which 'unless' reads.");
        }
    }

    // A field that names a key of a covered List: a Text or Tag as that key is, and never absent unless `or first` says what that means.
    private static void CheckKey(GesAnchorNeed need, GesResolvedType type, GesResolvedField field, int offset, GesSchemaTypeKind key)
    {
        if (field.Alternatives is not [{ } only] || only.Kind != key)
            throw need.Scope.Error(Code.InvalidAnchor, offset, $"'{field.Name}' is no :{key}, as the key of '{type.EntryList!.List}' is.");
        if (!type.OrFirst && field.Marker == GesSchemaFieldMarker.Optional)
            throw need.Scope.Error(Code.InvalidAnchor, offset, $"'{field.Name}' may be absent; 'or first' lets it stand for the first name.");
    }

    private static void Verify(GesAnchorNeed need, GesResolvedField field, HashSet<(GesFileScope, int)> broken)
    {
        try { Verify(need, field); }
        catch (GesSchemaException error)
        {
            broken.Add(need.Clause);
            need.Scope.Report(error);
        }
    }

    // Whether the entries of a List are not known completely, so that what is wrong with them as a keyed List may be missing only.
    private static bool HoldsIncomplete(GesResolvedField field)
        => Array.Exists(field.Alternatives, type => Array.Exists(type.Element ?? [], element => element.Reference?.IsIncomplete == true));

    private static void Verify(GesAnchorNeed need, GesResolvedField field)
    {
        if (need.Kind == GesAnchorNeedKind.Entry)
        {
            VerifyEntry(need, field);
            return;
        }

        var valid = need.Kind switch
        {
            GesAnchorNeedKind.Path => Array.TrueForAll(field.Alternatives, type => type.Kind == GesSchemaTypeKind.Type
                || type.Kind == GesSchemaTypeKind.Handler && type.Anchor == GesSchemaAnchorKind.Handler),
            GesAnchorNeedKind.Root => KeyedListProblem(field, typed: true) is null,
            GesAnchorNeedKind.Name => KeyedListProblem(field, typed: false) is null,
            GesAnchorNeedKind.Argument or GesAnchorNeedKind.Covering => Array.TrueForAll(field.Alternatives, type => type.Kind == GesSchemaTypeKind.Handler && type.Anchor == GesSchemaAnchorKind.Handler),
            GesAnchorNeedKind.Handler => Array.TrueForAll(field.Alternatives, type => type.Kind == GesSchemaTypeKind.HandlerSet),
            GesAnchorNeedKind.TypeAt => Array.TrueForAll(field.Alternatives, type => type.EntryList is null && (type.Kind == GesSchemaTypeKind.Text
                && type.Anchor is GesSchemaAnchorKind.Path or GesSchemaAnchorKind.Name or GesSchemaAnchorKind.Argument
                || type.Kind == GesSchemaTypeKind.Tag && type.Anchor == GesSchemaAnchorKind.Name)),
            _ => PathOf(field) is { } path && path.AnchorName == need.PathAnchor
        };
        if (valid)
        {
            if (need.Kind is GesAnchorNeedKind.Root or GesAnchorNeedKind.Name) field.IsRootList = true;
            return;
        }

        if (need.Kind is GesAnchorNeedKind.Root or GesAnchorNeedKind.Name && HoldsIncomplete(field)) throw GesSchemaException.Hidden();
        if (need.Kind == GesAnchorNeedKind.Root)
            throw need.Scope.Error(Code.InvalidRoot, need.Offset, $"'{need.Name}' is not a root list, whose entries start paths: {KeyedListProblem(field, typed: true)}.");
        if (need.Kind == GesAnchorNeedKind.Name)
            throw need.Scope.Error(Code.InvalidRoot, need.Offset, $"'{need.Name}' is not a keyed List, whose entries declare names: {KeyedListProblem(field, typed: false)}.");
        var expected = need.Kind switch
        {
            GesAnchorNeedKind.Path => "a :Type or :Handler in field, whose type a path reads",
            GesAnchorNeedKind.Argument or GesAnchorNeedKind.Covering => "a :Handler in field, whose labels it names",
            GesAnchorNeedKind.Handler => "a :HandlerSet field, whose signatures it names",
            GesAnchorNeedKind.TypeAt => "a path in, name in or argument of field, whose type it takes",
            _ => $"a path in '{need.PathAnchor}', which a relative path continues"
        };
        throw need.Scope.Error(Code.InvalidAnchor, need.Offset, $"'{need.Name}' is not {expected}.");
    }

    // The listed tags the field t of a record that encloses a field of the clause can hold: every one for an open Tag, its
    // members for a closed one; an alternative that is no Tag holds none, so such a record never starts the path.
    private static void Hold(GesAnchorNeed need, GesResolvedField field, Dictionary<GesTagClause, HashSet<string>> held)
    {
        if (!held.TryGetValue(need.TagClause!, out var tags)) held[need.TagClause!] = tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in field.Alternatives)
        {
            if (type.Kind != GesSchemaTypeKind.Tag) continue;
            foreach (var start in need.TagStarts)
                if (type.Tags is not { } members || Array.IndexOf(members, start.Tag) >= 0) tags.Add(start.Tag);
        }
    }

    // A listed tag that no record able to enclose a field of the clause can hold in its t never starts a path: the first such
    // tag of a clause, in written order, is its error.
    private static void CheckHeld(List<GesAnchorNeed> tagNeeds, Dictionary<GesTagClause, HashSet<string>> held, HashSet<(GesFileScope, int)> broken)
    {
        foreach (var need in tagNeeds)
        {
            held.TryGetValue(need.TagClause!, out var tags);
            foreach (var start in need.TagStarts)
                if ((tags is null || !tags.Contains(start.Tag)) && broken.Add(need.Clause))
                    need.Scope.Report(need.Scope.Error(Code.InvalidAnchor, start.Offset, $"No record that encloses the path holds '#{start.Tag}' in a :Tag field '{need.Name}'."));
        }
    }

    // Why a field is no keyed List, or null when it is one: a List of one schema, or of a union of schemas, whose
    // alternatives each have one `:Text` or open `:Tag` key, all of the same name and kind, so an entry declares its name
    // before it is known which alternative it is. A root list is a List of one schema that also has one `:Type` field.
    private static string? KeyedListProblem(GesResolvedField field, bool typed)
    {
        const string NoList = "it is no List of one schema or of a union of schemas";
        if (field.Alternatives is not [{ Kind: GesSchemaTypeKind.List, Element: { Length: > 0 } element }]) return NoList;
        if (typed && element.Length != 1) return "a root list is a List of one schema";
        GesResolvedField? first = null;
        GesResolvedDeclaration? firstEntry = null;
        foreach (var alternative in element)
        {
            if (alternative is not { Kind: GesSchemaTypeKind.Reference, Reference: { } entry }) return NoList;
            var keys = 0;
            var types = 0;
            GesResolvedField? key = null;
            foreach (var candidate in entry.Declared)
            {
                if (candidate.Alternatives is not [{ } only]) continue;
                if (candidate.Marker == GesSchemaFieldMarker.Key && only.Kind is GesSchemaTypeKind.Text or GesSchemaTypeKind.Tag && only.Anchor == GesSchemaAnchorKind.None)
                {
                    keys++;
                    key = candidate;
                }

                if (only.Kind == GesSchemaTypeKind.Type) types++;
            }

            if (keys != 1) return $":{entry.Name} needs exactly one :Text or open :Tag key";
            if (typed && types != 1) return $":{entry.Name} needs exactly one :Type field";
            if (first is null)
            {
                first = key;
                firstEntry = entry;
                continue;
            }

            if (key!.Name != first.Name) return $"the key '{key.Name}' of :{entry.Name} differs in name from the key '{first.Name}' of :{firstEntry!.Name}";
            if (key.Alternatives[0].Kind != first.Alternatives[0].Kind) return $"the key '{key.Name}' of :{entry.Name} differs in kind from the key of :{firstEntry!.Name}";
        }

        return null;
    }

    private static GesResolvedType? PathOf(GesResolvedField field)
        => Array.Find(field.Alternatives, type => type.Anchor == GesSchemaAnchorKind.Path);

    // The field a clause names; an added field is none, or another source would change what a clause means.
    private static GesResolvedField? Find(GesResolvedDeclaration declaration, string name)
        => declaration.FindDeclared(name);

    // The declarations a declaration's fields reach directly, in field order, each once.
    private static List<GesResolvedDeclaration> Children(GesResolvedDeclaration declaration)
    {
        var children = new List<GesResolvedDeclaration>();
        foreach (var field in declaration.Fields)
            foreach (var type in field.Alternatives) Reach(type, children);
        return children;
    }

    private static void Reach(GesResolvedType type, List<GesResolvedDeclaration> children)
    {
        if (type.Reference is { } reference && !children.Contains(reference)) children.Add(reference);
        foreach (var element in type.Element ?? []) Reach(element, children);
    }
}
