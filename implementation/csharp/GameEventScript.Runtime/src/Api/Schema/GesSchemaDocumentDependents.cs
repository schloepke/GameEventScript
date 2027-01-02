// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The document side of dependent fields (specs/Schemas.md#dependent-fields): a value checks against what its anchor holds in
// the document. An anchor is the nearest record, from the value's own outward, whose schema declares the named field.
internal sealed partial class GesSchemaDocumentCheck
{
    internal const string MissingAnchor = "document.missingAnchor";
    internal const string UnnamedParameter = "document.unnamedParameter";
    internal const string MissingArgument = "document.missingArgument";
    internal const string DuplicateArgument = "document.duplicateArgument";
    internal const string DuplicateName = "document.duplicateName";
    internal const string AmbiguousName = "document.ambiguousName";

    internal const string AmbiguousUnion = "document.ambiguousUnion";

    internal const string InvalidEntry = "document.invalidEntry";

    // A record being checked, inside the records that enclose it: the values of its fields checked so far, and what each of its
    // path, name and argument fields selects. `order` is the order its entries are checked in, null for that of the document.
    private sealed class Frame(GesDocumentNode map, GesResolvedDeclaration schema, Frame? outer, int depth, int[]? order)
    {
        internal GesDocumentNode Map { get; } = map;

        internal GesResolvedDeclaration Schema { get; } = schema;

        internal Frame? Outer { get; } = outer;

        // The step the record stands at, which stays the same while it is checked.
        internal int Depth { get; } = depth;

        // How many entries are checked, in their order.
        internal int Checked { get; set; }

        internal int Entry(int position) => order is null ? position : order[position];

        // The value of a field checked so far, or null.
        internal GesDocumentNode? Value(string name)
        {
            for (var position = 0; position < Checked; position++)
                if (Map.Labels[Entry(position)] == name) return Map.Children[Entry(position)];
            return null;
        }

        // Null without a selection, as in every record without anchors.
        internal Dictionary<string, Selection>? Selected { get; set; }

        // The field being checked, its value and where that value starts.
        internal GesResolvedField? Current { get; set; }

        internal GesDocumentNode? CurrentValue { get; set; }

        internal int CurrentStart { get; set; } = -1;

        // Whether the value is checked against types an anchor selects, so that a `when` of theirs does not read this record.
        internal bool Foreign { get; set; }
    }

    // What a path, name or argument selects: the union a `type at` value checks against, the record type a path continues
    // in, null when it ends there, and the Vector, Point, Box or Disc type whose parts a path continues in.
    private sealed class Selection(GesResolvedType[] types, GesResolvedDeclaration? schema, GesResolvedType? spatial = null)
    {
        internal GesResolvedType[] Types { get; } = types;

        internal GesResolvedDeclaration? Schema { get; } = schema;

        internal GesResolvedType? Spatial { get; } = spatial;
    }

    // What a name that failed its check selects until the failure is reported: a `type at` value takes anything there.
    private static readonly Selection Failed = new([], null);

    // The start of a path where a check for all errors does not know it.
    private static readonly GesResolvedDeclaration Open = new();

    private bool IsOpen(Selection selection) => _findings is not null && selection == Failed;

    // An answer of an alternative for a value; a type with dependent fields answers within one record, since its anchors
    // decide.
    private readonly record struct Key(GesResolvedType Type, GesDocumentNode Value, Frame? Context);

    private Frame? _frame;
    private Dictionary<string, GesResolvedType[]>? _typeValues;

    // The failures of `or first` and `when` in the order they were found inside the alternatives of a union being tried, which
    // choose no alternative: the outermost union reports the first once it has chosen.
    private List<Failure>? _later;
    private int _trying;

    // The argument each element of a covering List names, innermost List last.
    private List<(string Anchor, List<(string Label, int Start)> Found)>? _arguments;

    private Key KeyOf(GesResolvedType type, GesDocumentNode value) => new(type, value, _facts.IsContextual(type) ? _frame : null);

    // The order the entries of a record are checked in, a field after the fields of the record its anchors name and else that of the
    // document; null when nothing moves.
    private int[]? Ordered(GesDocumentNode map, GesResolvedDeclaration schema)
    {
        if (_facts.Ranks(schema) is not { } ranks) return null;
        var order = new int[map.Labels.Length];
        var count = 0;
        for (var rank = 0; count < order.Length; rank++)
            for (var index = 0; index < order.Length; index++)
                if ((ranks.TryGetValue(map.Labels[index], out var own) ? own : 0) == rank) order[count++] = index;
        return order;
    }

    // What follows from the schemas alone, so that the checks of a store's entries share it.
    internal sealed class SchemaFacts
    {
        private readonly Dictionary<GesResolvedDeclaration, Dictionary<string, int>?> _ranks = new();

        private readonly Dictionary<GesResolvedType, bool> _contextual = new();

        // The rank of each field of a schema, null where all are checked in the order of the document.
        internal Dictionary<string, int>? Ranks(GesResolvedDeclaration schema)
        {
            if (_ranks.TryGetValue(schema, out var known)) return known;
            var ranks = new Dictionary<string, int>(schema.Fields.Length, StringComparer.Ordinal);
            var moves = false;
            foreach (var field in schema.Fields) moves |= Rank(schema, field, ranks) > 0;
            return _ranks[schema] = moves ? ranks : null;
        }

        // Whether a type reaches a dependent value, whose answer depends on its record.
        internal bool IsContextual(GesResolvedType type)
        {
            if (_contextual.TryGetValue(type, out var known)) return known;
            var visited = new HashSet<GesResolvedType>();
            if (Reaches(type, visited)) return _contextual[type] = true;
            // Nothing the type reaches is dependent, so neither is what those types reach.
            foreach (var other in visited) _contextual[other] = false;
            return false;
        }

        private bool Reaches(GesResolvedType type, HashSet<GesResolvedType> visited)
        {
            if (_contextual.TryGetValue(type, out var known)) return known;
            if (type.Anchor != GesSchemaAnchorKind.None || type.Kind == GesSchemaTypeKind.Dependent) return true;
            if (!visited.Add(type)) return false;
            foreach (var element in type.Element ?? [])
                if (Reaches(element, visited)) return true;
            foreach (var field in type.Reference?.Fields ?? [])
                foreach (var alternative in field.Alternatives)
                    if (Reaches(alternative, visited)) return true;
            return false;
        }
    }

    private static int Rank(GesResolvedDeclaration schema, GesResolvedField field, Dictionary<string, int> ranks)
    {
        if (ranks.TryGetValue(field.Name, out var known)) return known;
        ranks[field.Name] = 0;
        var rank = 0;
        var names = new List<string>();
        foreach (var alternative in field.Alternatives) Anchors(alternative, names, null);
        foreach (var name in names)
            if (name != field.Name && GesSchemaRules.Field(schema.Declared, name) is { } anchor)
                rank = Math.Max(rank, Rank(schema, anchor, ranks) + 1);
        return ranks[field.Name] = rank;
    }

    // The names a value of the type looks up as anchors in its record: its own, its elements', and those that the dependent
    // fields of a nested record look up outside that record, so an enclosing field comes before a record that depends on it.
    // A relative path continues an enclosing field, which is always outside its own record.
    private static void Anchors(GesResolvedType type, List<string> names, HashSet<GesResolvedDeclaration>? visited)
    {
        // The handle of a List in another entry is read only once the document is checked.
        if (type.Anchor != GesSchemaAnchorKind.None && type.EntryList is null) names.Add(type.AnchorName);
        if (type.When.Length > 0) names.Add(type.When);
        names.AddRange(type.Roots);
        if (type.RelativeTo.Length > 0) names.Add(type.RelativeTo);
        foreach (var element in type.Element ?? []) Anchors(element, names, visited);
        if (type.Reference is not { } reference || !(visited ??= []).Add(reference)) return;
        var inner = new List<string>();
        foreach (var field in reference.Fields)
        {
            foreach (var alternative in field.Alternatives)
            {
                Anchors(alternative, inner, visited);
                Enclosing(alternative, field.Name, names);
            }
        }

        foreach (var name in inner)
            if (GesSchemaRules.Field(reference.Declared, name) is null)
                names.Add(name);
    }

    // The enclosing field a relative path of a field continues: `g` of `relative to enclosing g`, else the field's own name;
    // and the Tag t of `or t (...)`, whose tag may start it.
    private static void Enclosing(GesResolvedType type, string field, List<string> names)
    {
        if (type.Relative && type.RelativeTo.Length == 0) names.Add(type.Enclosing.Length > 0 ? type.Enclosing : field);
        if (type.EnclosingTag.Length > 0) names.Add(type.EnclosingTag);
        foreach (var element in type.Element ?? []) Enclosing(element, field, names);
    }

    // The value of the nearest field of that name from the current record outward, with its record and field; the value is null
    // when the document leaves the field out or holds nothing there. For `name in`, a root list is also the anchor of the values
    // inside its own entries while they are checked, so an entry may name any entry of its List, itself included; a path with
    // roots does not see the List it stands in. `Open` is for a field of which nobody knows what it holds.
    private (GesDocumentNode? Value, Frame? Frame, GesResolvedField? Field, bool Open) Anchor(string name, bool checking = false, Frame? from = null)
    {
        from ??= _frame;
        for (var frame = from; frame is not null; frame = frame.Outer)
        {
            if (GesSchemaRules.Field(frame.Schema.Declared, name) is not { } field) continue;
            if (frame.Value(name) is not { } value)
            {
                if (!checking || !field.IsRootList || frame == from || frame.Current?.Name != name || frame.CurrentValue is null) return (null, frame, field, IsOpen(frame.Map, frame.Schema, name));
                value = frame.CurrentValue;
            }

            if (IsUnknown(value)) return (value, frame, field, true);
            value = Given(value);
            return (value.Kind == GesDocumentNodeKind.Nothing ? null : value, frame, field, false);
        }

        return (null, null, null, false);
    }

    // A value as checked: a bare name's given value, a block's record, a form's constructed one.
    private GesDocumentNode Given(GesDocumentNode value)
        => value.Kind is GesDocumentNodeKind.Name or GesDocumentNodeKind.Block ? _names?.TryGetValue(value, out var given) == true ? given : value : Resolved(value);

    private bool Missing(string anchor, GesDocumentNode value) => Fail(Missing(anchor, value.Start));

    private Failure Missing(string anchor, int start, string? field = null)
        => Broken(MissingAnchor, start, field, FailureDetail.Of("the document gives '{0}' no value", anchor));

    // Reports a failure that chooses no alternative: at once outside a union, else when the outermost union has chosen.
    private bool Later(Failure failure)
    {
        if (_trying == 0) return Fail(failure);
        (_later ??= new()).Add(failure);
        return true;
    }

    // What the nearest field of that name selects: its value's selection, or for a value left out under `or first` the first
    // name's. Null for none, with whether the document gives the field a value.
    private Selection? Selecting(string name, out bool given)
    {
        var (value, frame, field, open) = Anchor(name);
        given = value is not null;
        if (frame is null) return null;
        if (open) return Failed;
        if (value is not null) return frame.Selected?.TryGetValue(name, out var selection) == true ? selection : null;
        foreach (var type in field!.Alternatives)
        {
            if (type.OrFirst && IsWhenOpen(type, frame)) return Failed;
            if (type.OrFirst && Applies(type, frame)) return Declared(type.AnchorName, frame, 0, null, null, out _) ?? Failed;
        }

        return null;
    }

    // Whether `when t (#a, ...)` holds in a record: its Tag t, written or by default, is a listed tag. Always without the clause.
    private bool Applies(GesResolvedType type, Frame frame)
    {
        if (type.When.Length == 0) return true;
        var held = Text(Held(frame.Map, frame.Schema, type.When));
        foreach (var listed in type.WhenTags)
            if (listed.Tag == held) return true;
        return false;
    }

    // `type at f` takes the type f selects; `value of t` the type t holds.
    private bool Dependent(GesResolvedType type, GesDocumentNode value)
    {
        if (type.Anchor == GesSchemaAnchorKind.TypeAt)
        {
            if (Selecting(type.AnchorName, out var given) is { } selection) return selection == Failed ? _findings is null || Unsure() : Foreign(selection.Types, value);
            return given ? Fail(MissingAnchor, value.Start, detail: FailureDetail.Of("'{0}' names nothing here", type.AnchorName)) : Missing(type.AnchorName, value);
        }

        var (held, _, _, open) = Anchor(type.AnchorName);
        if (open) return Unsure();
        return held is null ? Missing(type.AnchorName, value) : Foreign(TypesFor(held.Name), value);
    }

    // Checks a value against the types an anchor selects, which belong to a field of another record.
    private bool Foreign(GesResolvedType[] types, GesDocumentNode value)
    {
        var frame = _frame!;
        var outer = frame.Foreign;
        frame.Foreign = true;
        var holds = Union(types, value);
        frame.Foreign = outer;
        return holds;
    }

    // A union with a dependent alternative whose selected types repeat a type name of another alternative, by the rule the schema
    // check applies to fixed alternatives, cannot tell its values apart, whatever value the document writes. A dependent
    // alternative whose anchor gives no type takes no part.
    private bool Distinct(GesResolvedType[] alternatives, GesDocumentNode value)
    {
        var depends = false;
        foreach (var alternative in alternatives) depends |= alternative.Kind == GesSchemaTypeKind.Dependent;
        if (!depends) return true;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var alternative in alternatives)
        {
            var types = alternative.Kind == GesSchemaTypeKind.Dependent ? Selected(alternative) : [alternative];
            foreach (var type in types ?? [])
            {
                if (type.Kind == GesSchemaTypeKind.Dependent) continue;
                var key = GesFileScope.AlternativeKey(type);
                if (!seen.Add(key)) return Fail(AmbiguousUnion, value.Start, detail: FailureDetail.Of("two alternatives of the union are {0} here, so a value cannot tell them apart", key.TrimStart(':')));
            }
        }

        return true;
    }

    // The types a dependent type selects in the document: those `type at f` takes or `value of t` holds; null without them.
    private GesResolvedType[]? Selected(GesResolvedType type)
    {
        if (type.Anchor == GesSchemaAnchorKind.TypeAt) return Selecting(type.AnchorName, out _)?.Types;

        var (held, _, _, open) = Anchor(type.AnchorName);
        return !open && held is { Kind: GesDocumentNodeKind.TypeValue } ? TypesFor(held.Name) : null;
    }

    // A Text with an anchor: a path, a declared name or an argument label, whose selection a `type at` field takes; a Tag
    // with an anchor: a declared name.
    private bool Anchored(GesResolvedType type, GesDocumentNode value, string text)
    {
        var frame = _frame!;
        var field = frame.Current!.Name;
        if (type.EntryList is not null)
        {
            // Another entry declares the name, which selects no type here.
            frame.Selected?.Remove(field);
            Collect(type, value, text);
            return true;
        }

        if (type.ChecksLater && IsWhenOpen(type, frame))
        {
            (frame.Selected ??= new(StringComparer.Ordinal))[field] = Failed;
            return Unsure();
        }

        if (type.ChecksLater && !Applies(type, frame))
        {
            // The value is one of the plain type, which takes no bare name and selects nothing.
            frame.Selected?.Remove(field);
            return value.Kind != GesDocumentNodeKind.Name || Later(Broken(value.Pending!.Code, value.Pending.Start));
        }

        Selection? selection;
        var holds = type.Anchor switch
        {
            GesSchemaAnchorKind.Path => TryPath(type, value, text, out selection),
            GesSchemaAnchorKind.Name => TryDeclared(type, value, text, out selection),
            _ => TryArgument(type, value, text, out selection)
        };
        if (!holds) return false;
        // No clause names an added field, so none continues what one selects.
        foreach (var added in frame.Schema.Added)
            if (added.Name == field) return true;
        (frame.Selected ??= new(StringComparer.Ordinal))[field] = selection!;
        return true;
    }

    // A field left out, or holding nothing, under `or first`: the first name its List declares, which must exist. One whose List
    // covers names of another entry covers none.
    private bool First(GesResolvedField field, int start)
    {
        foreach (var type in field.Alternatives)
        {
            if (type.EntryList is not null)
            {
                if (type.ReadsAbsence) CollectAbsent(type, field, start);
                continue;
            }

            if (!type.OrFirst || IsWhenOpen(type, _frame!) || !Applies(type, _frame!)) continue;
            Declared(type.AnchorName, _frame!, start, null, field.Name, out var failure);
            if (failure is not null && !Later(failure)) return false;
        }

        return true;
    }

    // An entry of a root list: its name, its type value and where its name stands. Nobody knows the type of an open one.
    private readonly record struct Named(string Name, string Type, int Start, bool IsOpen);

    // A root list to look names up in: its elements, their type, the field that names them, and its place in the document where the
    // entries are of several schemas.
    private readonly record struct RootList(GesDocumentNode[] Items, GesResolvedType[] Element, string Key, GesUnionChoices? Place);

    // The frame holds the List in the field.
    private RootList Listed(GesDocumentNode list, GesResolvedField field, Frame frame)
    {
        var element = field.Alternatives[0].Element!;
        var key = Array.Find(element[0].Reference!.Fields, static candidate => candidate.Marker == GesSchemaFieldMarker.Key)!.Name;
        return new RootList(Resolved(list).Children, element, key, element.Length == 1 ? null : PlaceAt(frame.Depth).Field(field.Name));
    }

    // An entry of a root list, or null for an element without a name. Every alternative of a List of a union keys its entries by a
    // field of the same name, so an entry declares its name whichever alternative it is; its type comes from the `:Type` field of
    // that alternative.
    private Named? Entry(in RootList list, int index)
    {
        var item = list.Items[index];
        var schema = EntrySchema(item, list.Element, list.Place, index);
        if (GesSchemaDocument.Entries(schema is null ? Given(item) : EntryRecord(item, schema)) is not { } fields) return null;
        var keyIndex = Array.IndexOf(fields.Labels, list.Key);
        if (keyIndex < 0) return null;
        // A keyed List that declares only names has no `:Type` field.
        var typedField = schema is null ? null : Array.Find(schema.Declared, static candidate => candidate.Alternatives is [{ Kind: GesSchemaTypeKind.Type }]);
        var typeIndex = typedField is null ? -1 : Array.IndexOf(fields.Labels, typedField.Name);
        if (IsUnknown(fields.Children[keyIndex])) return null;
        var name = Given(fields.Children[keyIndex]);
        var open = typedField is not null && IsOpen(fields, schema!, typedField.Name);
        var type = typeIndex < 0 || open ? "" : TypeText(Given(fields.Children[typeIndex]), typedField!.Alternatives[0]);
        // A value that names no type of the field is an error there, which an entry not checked yet has not shown.
        // An entry that could not be read whole may be another alternative.
        open |= list.Element.Length > 1 && IsBroken(fields);
        open |= _findings is not null && typeIndex >= 0 && (type.Length == 0 || TypeValueFailure(typedField!.Alternatives[0], _scope, type, out _) is not null);
        return new Named(name.Name, type, name.Start, open);
    }

    // The entry a root list declares under a name, or its first one without a name; null when it declares none.
    private Named? Entry(in RootList list, string? name)
    {
        for (var index = 0; index < list.Items.Length; index++)
            if (Entry(list, index) is { } entry && (name is null || entry.Name == name)) return entry;
        return null;
    }

    // The schema an entry of a keyed List is: the only one, else the alternative the check chose for the entry at its place;
    // an entry not checked yet is the alternative its head word names when it is a block or lone word, else the first
    // that declares each of its labels and whose required fields it gives. Null for none.
    private GesResolvedDeclaration? EntrySchema(GesDocumentNode item, GesResolvedType[] element, GesUnionChoices? list, int index)
    {
        if (element.Length == 1) return element[0].Reference;
        if (list?.FindElement(index)?.Chosen(element) is { } chosen) return chosen.Reference;
        var given = Given(item);
        if (given.Kind == GesDocumentNodeKind.Block || given.Kind == GesDocumentNodeKind.Name && given.NameForm == GesDocumentNameForm.Word)
            return GesSchemaBlocks.Alternative(element, given.Name, out _)?.Reference;
        if (GesSchemaDocument.Entries(given) is not { } fields) return null;
        foreach (var alternative in element)
            if (Spells(fields, alternative.Reference!)) return alternative.Reference;
        return null;
    }

    private static bool Spells(GesDocumentNode fields, GesResolvedDeclaration schema)
    {
        foreach (var label in fields.Labels)
            if (GesSchemaRules.Field(schema.Fields, label) is null) return false;
        foreach (var field in schema.Fields)
            if (GesSchemaRules.Required(field) && Array.IndexOf(fields.Labels, field.Name) < 0) return false;
        return true;
    }

    // An entry as checked; one that a block or a lone word spells and that is not checked yet, because a value inside the List
    // looks it up, is read as the record it spells.
    private GesDocumentNode EntryRecord(GesDocumentNode item, GesResolvedDeclaration schema)
    {
        var given = Given(item);
        var spells = given.Kind == GesDocumentNodeKind.Block || given.Kind == GesDocumentNodeKind.Name && given.NameForm == GesDocumentNameForm.Word;
        if (!spells || schema.HeadWords is null) return given;
        if (_spelled?.TryGetValue((given, schema), out var record) == true) return record;
        if (_unspelled?.Contains((given, schema)) == true) return given;
        // The spelling depends only on the entry and the schema, so the check of the entry later takes the same record; one that
        // spells none is kept apart, and that check reports its error itself.
        if (GesSchemaBlocks.Record(given, schema).Record is { } spelled)
        {
            if (IsBroken(given)) _findings!.Broken.Add(spelled);
            return (_spelled ??= new())[(given, schema)] = spelled;
        }

        (_unspelled ??= new()).Add((given, schema));
        return given;
    }

    // The type value of an entry's `:Type` field; one written bare in an entry not checked yet counts when the field takes it.
    private string TypeText(GesDocumentNode type, GesResolvedType field) => type.Kind switch
    {
        GesDocumentNodeKind.TypeValue => type.Name,
        GesDocumentNodeKind.Name when type.NameForm == GesDocumentNameForm.Type && TypeValueFailure(field, _scope, type.Name, out _) is null => type.Name,
        _ => ""
    };

    // Each entry of a root list declares a name of its own, across all alternatives of a union.
    private bool Names(GesResolvedField field, GesDocumentNode value)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = Listed(value, field, _frame!);
        for (var index = 0; index < list.Items.Length; index++)
            if (Entry(list, index) is { } entry && !seen.Add(entry.Name) && !Fail(DuplicateName, entry.Start, detail: FailureDetail.Of("'{0}' is declared twice", entry.Name)) && !Past(null)) return false;
        return true;
    }

    // `name in r`: a name an entry of the root list r declares. With `or first` or `when` a failure chooses no alternative.
    private bool TryDeclared(GesResolvedType type, GesDocumentNode value, string text, out Selection? selection)
    {
        selection = Declared(type.AnchorName, _frame!, value.Start, text, null, out var failure);
        if (failure is null) return selection != Failed || Unsure();
        selection = Failed;
        return type.ChecksLater ? Later(failure) : Fail(failure);
    }

    // What the entry of that name, or the first entry without one, selects in the List an anchor names, seen from a record; null
    // with the failure, of the value being checked or a field of it, when the document has no such entry.
    private Selection? Declared(string anchor, Frame from, int start, string? text, string? at, out Failure? failure)
    {
        failure = null;
        var (list, frame, field, open) = Anchor(anchor, checking: true, from: from);
        if (open) return Failed;
        if (list is null)
        {
            failure = Missing(anchor, start, at);
            return null;
        }

        var entries = Listed(list, field!, frame!);
        var found = Entry(entries, text);
        // The first name may be that of an entry that cannot be read.
        if ((found is null || text is null) && IsOpen(list, entries)) return Failed;
        if (found is { } entry) return entry.IsOpen ? Failed : Typed(entry.Type);
        failure = Broken(UnknownName, start, at, text is null ? FailureDetail.Of("'{0}' declares no first name", anchor) : FailureDetail.Of("'{0}' declares no '{1}'", anchor, text));
        return null;
    }

    // `argument of f`: a label of the handler f, which selects that parameter of its message.
    private bool TryArgument(GesResolvedType type, GesDocumentNode value, string text, out Selection? selection)
    {
        selection = null;
        var (handler, _, _, open) = Anchor(type.AnchorName);
        if (open)
        {
            selection = Failed;
            return Unsure();
        }

        if (handler is null) return Missing(type.AnchorName, value);
        if (Array.IndexOf(handler.Labels, text) < 0) return Fail(UnknownName, value.Start, detail: FailureDetail.Of("{0} has no parameter '{1}'", handler.Name, text));
        for (var index = (_arguments?.Count ?? 0) - 1; index >= 0; index--)
        {
            if (_arguments![index].Anchor != type.AnchorName) continue;
            _arguments[index].Found.Add((text, value.Start));
            break;
        }

        var parameter = Parameter(handler, text);
        selection = new Selection(parameter?.Alternatives ?? [], parameter is null ? null : RecordOf(parameter));
        return true;
    }

    // The parameter of a handler's message with that label, when the set declares the message.
    private GesResolvedField? Parameter(GesDocumentNode handler, string label)
        => _scope.MessageNamed(handler.Name) is { Kind: GesSchemaKind.Message } message ? GesSchemaRules.Field(message.Fields, label) : null;

    // `:Handler in s`: a signature of the handler set s, whose labels name every parameter.
    private bool HandlerIn(GesResolvedType type, GesDocumentNode handler)
    {
        var (set, _, _, open) = Anchor(type.AnchorName);
        if (open) return Unsure();
        if (set is null) return Missing(type.AnchorName, handler);
        var member = Array.Exists(set.Children, candidate => candidate.Name == handler.Name && candidate.Labels.AsSpan().SequenceEqual(handler.Labels));
        if (!member) return Fail(UnknownName, handler.Start, detail: FailureDetail.Of("'{0}' holds no {1}({2})", type.AnchorName, handler.Name, string.Join(", ", handler.Labels)));
        return Array.IndexOf(handler.Labels, "_") < 0
            || Fail(UnnamedParameter, handler.Start, detail: FailureDetail.Of("{0} has a parameter without a name; name it in its message", handler.Name));
    }

    // A List covering a handler: each of the handler's labels is named by exactly one element.
    private bool Covering(GesResolvedType type, GesDocumentNode list, GesResolvedType[] element)
    {
        var (handler, _, _, open) = Anchor(type.AnchorName);
        if (handler is null && !open) return Missing(type.AnchorName, list);
        var named = new List<(string Label, int Start)>();
        // Whether an element may name an argument that an error hides.
        var hides = open || IsBroken(list);
        var unsure = _findings?.IsUnsure == true;
        for (var index = 0; index < list.Children.Length; index++)
        {
            var found = new List<(string Label, int Start)>();
            (_arguments ??= new()).Add((type.AnchorName, found));
            var errors = _findings?.Errors.Count;
            if (_findings is not null) _findings.IsUnsure = false;
            var holds = Element(element, list, index);
            _arguments.RemoveAt(_arguments.Count - 1);
            if (!holds) return false;

            // The alternative that held named its argument last.
            if (found.Count > 0) named.Add(found[found.Count - 1]);
            else if (_findings is not null) hides |= _findings.IsUnsure || _findings.Errors.Count > errors;
            if (_findings is not null) unsure |= _findings.IsUnsure;
        }

        if (unsure) Unsure();
        if (open) return Unsure();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (label, start) in named)
            if (!seen.Add(label) && !Fail(DuplicateArgument, start, detail: FailureDetail.Of("'{0}' has an argument already", label)) && !Past(null)) return false;
        foreach (var label in handler!.Labels)
        {
            if (seen.Contains(label)) continue;
            if (hides) return Unsure();
            if (!Fail(MissingArgument, list.Start, detail: FailureDetail.Of("'{0}' has no argument", label)) && !Past(null)) return false;
        }

        return true;
    }

    // A path: field names joined by `.`, from a root's entry, the enclosing path's selection or the anchor's type.
    private bool TryPath(GesResolvedType type, GesDocumentNode value, string text, out Selection? selection)
    {
        selection = null;
        var segments = text.Split('.');
        foreach (var segment in segments)
            if (!GesText.IsFieldName(segment)) return Fail(UnknownName, value.Start, detail: FailureDetail.Of("'{0}' is no path", text));
        (string Type, string Root)? root = null;
        // Whether nobody knows if a root declares the name, or what it declares it as.
        var open = false;
        foreach (var name in type.Roots)
        {
            var (list, frame, field, unknown) = Anchor(name);
            open |= unknown;
            if (list is null || unknown) continue;
            var entries = Listed(list, field!, frame!);
            if (Entry(entries, segments[0]) is not { } entry)
            {
                open |= IsOpen(list, entries);
                continue;
            }

            if (root is not null) return Fail(AmbiguousName, value.Start, detail: FailureDetail.Of("'{0}' is declared by '{1}' and '{2}'", segments[0], root.Value.Root, name));
            root = (entry.Type, name);
            open |= entry.IsOpen;
        }

        if (open)
        {
            selection = Failed;
            return Unsure();
        }

        if (!TryStart(type, value, root is null, out var start)) return false;
        if (start == Open)
        {
            selection = Failed;
            return Unsure();
        }

        if (root is { } found)
        {
            if (start is not null && (GesSchemaRules.Field(start.Fields, segments[0]) is not null || Computed(start, segments[0]) is not null))
                return Fail(AmbiguousName, value.Start, detail: FailureDetail.Of("'{0}' is declared by '{1}' and is a field of :{2}", segments[0], found.Root, start.Name));
            selection = Typed(found.Type);
            // A path that ends at the root selects its type as a path that ends at a field does: a List of one schema is
            // entered, so `relative to` and `relative to enclosing` continue in its element.
            if (segments.Length == 1 && selection.Schema is null) selection = new Selection(selection.Types, RecordOf(selection.Types));
            return Walk(ref selection, segments, 1, value, text);
        }

        if (start is null) return Fail(UnknownName, value.Start, detail: FailureDetail.Of("'{0}' has no field '{1}'", type.AnchorName, segments[0]));
        selection = new Selection([], start);
        return Walk(ref selection, segments, 0, value, text);
    }

    // Follows the segments from a selection through record fields, computed ones read-only, and the parts of a Vector, Point,
    // Box or Disc; only the last may select a List, union, handle or Map. A computed field holds no record to continue in.
    private bool Walk(ref Selection selection, string[] segments, int from, GesDocumentNode value, string text)
    {
        for (var index = from; index < segments.Length; index++)
        {
            var name = segments[index];
            if (selection.Spatial is { } spatial)
            {
                if (Part(spatial, name) is not { } part) return Fail(UnknownName, value.Start, detail: FailureDetail.Of("'{0}' names no part '{1}'", text, name));
                selection = new Selection([part], null, SpatialOf(part));
            }
            else if (selection.Schema is { } schema && GesSchemaRules.Field(schema.Fields, name) is { } field)
            {
                // A path continues only in a record; the field it selects may hold a List of records, which a relative path enters.
                var last = index == segments.Length - 1;
                selection = new Selection(field.Alternatives, last ? RecordOf(field) : field.Alternatives is [{ Kind: GesSchemaTypeKind.Reference } only] ? only.Reference : null,
                    field.Alternatives is [var alone] ? SpatialOf(alone) : null);
            }
            else if (selection.Schema is { } record && Computed(record, name) is { } computed)
            {
                var type = new GesResolvedType { Kind = computed.Kind, Unit = computed.Unit, Constraints = new GesResolvedConstraints { Integer = computed.Integer } };
                selection = new Selection([type], null, SpatialOf(type));
            }
            else
            {
                return Fail(UnknownName, value.Start, detail: FailureDetail.Of("'{0}' names no field '{1}'", text, name));
            }
        }

        return true;
    }

    private static GesResolvedComputed? Computed(GesResolvedDeclaration schema, string name)
    {
        foreach (var field in schema.Computed)
            if (field.Name == name) return field;
        return null;
    }

    // The type itself when a path may continue in its parts: a Vector, Point, Box or Disc.
    private static GesResolvedType? SpatialOf(GesResolvedType type)
        => type.Kind is GesSchemaTypeKind.Vector or GesSchemaTypeKind.Point or GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc ? type : null;

    // A part of a spatial type as computed fields read it: x, y and z of a Vector or Point in its unit, lower, upper and center
    // Points and the size Vector of a Box, the center Point and radius of a Disc; null for no part.
    private static GesResolvedType? Part(GesResolvedType spatial, string name)
    {
        var number = spatial.Unit == GesQuantityUnit.UnitNone ? GesSchemaTypeKind.Number : GesSchemaTypeKind.Quantity;
        GesSchemaTypeKind? kind = (spatial.Kind, name) switch
        {
            (GesSchemaTypeKind.Vector or GesSchemaTypeKind.Point, "x" or "y" or "z") => number,
            (GesSchemaTypeKind.Box, "lower" or "upper" or "center") => GesSchemaTypeKind.Point,
            (GesSchemaTypeKind.Box, "size") => GesSchemaTypeKind.Vector,
            (GesSchemaTypeKind.Disc, "center") => GesSchemaTypeKind.Point,
            (GesSchemaTypeKind.Disc, "radius") => number,
            _ => null
        };
        return kind is { } found ? new GesResolvedType { Kind = found, Unit = spatial.Unit } : null;
    }

    // The record type a path starts in: the selection of the nearest enclosing path of the same field, or of g for `relative to
    // enclosing g`, that selects a record, for a relative path (a scalar keeps the start outside it), a sibling's for `relative
    // to` (an optional sibling the document leaves out keeps the anchor's), else the anchor's type; null when it has no fields.
    // A path that a root starts needs no anchor.
    // `Open` where nobody knows it.
    private bool TryStart(GesResolvedType type, GesDocumentNode value, bool required, out GesResolvedDeclaration? start)
    {
        start = null;
        if (type.RelativeTo.Length > 0)
        {
            if (_frame!.Selected?.TryGetValue(type.RelativeTo, out var sibling) == true)
            {
                // A sibling that selects no record gives the path nothing to continue in.
                start = IsOpen(sibling) ? Open : sibling.Schema;
                return start is not null || Fail(UnknownName, value.Start, detail: FailureDetail.Of("'{0}' selects no record that the path could continue in", type.RelativeTo));
            }

            // An optional sibling that the document leaves out or holds nothing in leaves the path at the anchor, as a plain path
            // starts; a required one that is absent is a missing anchor, and a value that is no path gives none to continue.
            if (IsOpen(_frame.Map, _frame.Schema, type.RelativeTo))
            {
                start = Open;
                return true;
            }

            var held = _frame.Value(type.RelativeTo) is { } written ? Given(written) : null;
            if (held is not null && held.Kind != GesDocumentNodeKind.Nothing)
                return Fail(UnknownName, value.Start, detail: FailureDetail.Of("'{0}' holds no path that the path could continue in", type.RelativeTo));
            if (held is null && GesSchemaRules.Required(GesSchemaRules.Field(_frame.Schema.Declared, type.RelativeTo)!)) return Missing(type.RelativeTo, value);
        }
        else if (type.Relative)
        {
            var continued = type.Enclosing.Length > 0 ? type.Enclosing : _frame!.Current!.Name;
            for (var frame = _frame!.Outer; frame is not null; frame = frame.Outer)
            {
                start = frame.Selected?.TryGetValue(continued, out var enclosing) == true ? IsOpen(enclosing) ? Open : enclosing.Schema
                    : IsBroken(frame.Map) && GesSchemaRules.Field(frame.Schema.Declared, continued) is not null && Array.IndexOf(frame.Map.Labels, continued) < 0 ? Open
                    : null;
                // A record whose path gives no start may give one by its tag.
                if (start is null && type.EnclosingTag.Length > 0)
                    start = GesSchemaRules.Field(frame.Schema.Declared, type.EnclosingTag) is not null && IsOpen(frame.Map, frame.Schema, type.EnclosingTag) ? Open : TagStart(type, frame);
                if (start is not null) return true;
            }
        }

        var (anchor, _, _, open) = Anchor(type.AnchorName);
        if (open)
        {
            start = Open;
            return true;
        }

        if (anchor is null) return !required || Missing(type.AnchorName, value);
        if (anchor.Kind == GesDocumentNodeKind.Handler)
        {
            // An event source reads the parameters of its message.
            if (Array.IndexOf(anchor.Labels, "_") >= 0) return Fail(UnnamedParameter, anchor.Start, detail: FailureDetail.Of("{0} has a parameter without a name", anchor.Name));
            start = _scope.MessageNamed(anchor.Name) is { Kind: GesSchemaKind.Message } message ? message : null;
            return true;
        }

        start = Typed(anchor.Name).Schema;
        return true;
    }

    // The record a listed tag starts a path in when the record of a frame holds it in the Tag of `or t (...)`.
    private GesResolvedDeclaration? TagStart(GesResolvedType type, Frame frame)
    {
        if (GesSchemaRules.Field(frame.Schema.Declared, type.EnclosingTag) is null || frame.Value(type.EnclosingTag) is not { } written || Given(written) is not { Kind: GesDocumentNodeKind.Tag } held) return null;
        foreach (var start in type.TagStarts)
            if (start.Tag == held.Name) return start.Start;
        return null;
    }

    // The record a field leads into: its schema, or the element schema of its List.
    private static GesResolvedDeclaration? RecordOf(GesResolvedField field) => RecordOf(field.Alternatives);

    // The record a type leads into: its schema, or the element schema of its List; a union leads into none.
    private static GesResolvedDeclaration? RecordOf(GesResolvedType[] alternatives) => alternatives switch
    {
        [{ Kind: GesSchemaTypeKind.Reference } only] => only.Reference,
        [{ Kind: GesSchemaTypeKind.List, Element: [{ Kind: GesSchemaTypeKind.Reference } element] }] => element.Reference,
        _ => null
    };

    // The selection of a type value: the type itself, and the record a path continues in.
    private Selection Typed(string text)
    {
        if (text.Length == 0) return new Selection([], null);
        var types = TypesFor(text);
        var schema = types is [var type]
            ? type.Kind switch
            {
                GesSchemaTypeKind.Reference => type.Reference,
                GesSchemaTypeKind.Handle => type.Projection ?? type.Handle?.State,
                _ => null
            }
            : null;
        return new Selection(types, schema);
    }

    // The schema types a type value names, built once per text: one, or the alternatives of a named type with their
    // constraints.
    private GesResolvedType[] TypesFor(string text)
    {
        var types = _typeValues ??= new(StringComparer.Ordinal);
        if (types.TryGetValue(text, out var known)) return known;
        return types[text] = TypesFor(GesTypeReferenceText.Parse(text)!.Value);
    }

    // A tag set stands for its Tag, a List type for a List of its element's types with its bound.
    private GesResolvedType[] TypesFor(GesTypeReferenceParts reference)
    {
        if (reference.Category == GesTypeReferenceCategory.Custom && _scope.NamedType(reference.Name) is { } named) return named;
        if (reference.Category == GesTypeReferenceCategory.Custom && _scope.TagSetNamed(reference.Name) is { } tagSet) return [tagSet];
        var type = reference.Category switch
        {
            GesTypeReferenceCategory.List => new GesResolvedType
            {
                Kind = GesSchemaTypeKind.List,
                Element = TypesFor(reference.Element!.Value),
                Max = reference.Max,
                Exact = reference.Exact
            },
            GesTypeReferenceCategory.Handle => new GesResolvedType
            {
                Kind = GesSchemaTypeKind.Handle,
                Handle = _scope.HandleNamed(reference.Name),
                Projection = reference.Projection is { } projection ? _scope.SchemaNamed(projection) : null,
                ReferenceName = reference.Name
            },
            GesTypeReferenceCategory.Custom => new GesResolvedType
            {
                Kind = GesSchemaTypeKind.Reference,
                Reference = _scope.SchemaNamed(reference.Name),
                ReferenceName = reference.Name
            },
            _ => new GesResolvedType { Kind = BuiltIn(reference.Name), Unit = reference.Unit }
        };
        return [type];
    }

    private static GesSchemaTypeKind BuiltIn(string name) => name switch
    {
        "Boolean" => GesSchemaTypeKind.Boolean,
        "Number" => GesSchemaTypeKind.Number,
        "Percentage" => GesSchemaTypeKind.Percentage,
        "Quantity" => GesSchemaTypeKind.Quantity,
        "Vector" => GesSchemaTypeKind.Vector,
        "Point" => GesSchemaTypeKind.Point,
        "Series" => GesSchemaTypeKind.Series,
        "Range" => GesSchemaTypeKind.Range,
        "Message" => GesSchemaTypeKind.Message,
        "Handler" => GesSchemaTypeKind.Handler,
        "HandlerSet" => GesSchemaTypeKind.HandlerSet,
        "Tag" => GesSchemaTypeKind.Tag,
        "Text" => GesSchemaTypeKind.Text,
        "List" => GesSchemaTypeKind.List,
        "Map" => GesSchemaTypeKind.Map,
        "Dice" => GesSchemaTypeKind.Dice,
        "Bytes" => GesSchemaTypeKind.Bytes,
        _ when GesSchemaTypeNames.Kind(name) is { } temporal && GesSchemaTypeNames.IsTemporal(temporal) => temporal,
        _ => GesSchemaTypeKind.Type
    };
}
