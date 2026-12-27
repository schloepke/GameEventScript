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

    // A record being checked at its exact path, inside the records that enclose it: the values of its fields checked so far,
    // and what each of its path, name and argument fields selects.
    private sealed class Frame(GesDocumentNode map, GesResolvedDeclaration schema, Frame? outer, string position)
    {
        internal GesDocumentNode Map { get; } = map;

        internal GesResolvedDeclaration Schema { get; } = schema;

        internal Frame? Outer { get; } = outer;

        internal string Position { get; } = position;

        internal Dictionary<string, GesDocumentNode> Values { get; } = new(map.Labels.Length, StringComparer.Ordinal);

        // Null without a selection, as in every record without anchors.
        internal Dictionary<string, Selection>? Selected { get; set; }

        // The field being checked, its value and where that value starts.
        internal string Current { get; set; } = "";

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

    // An answer of an alternative for a value; a type with dependent fields answers within one record, since its anchors
    // decide.
    private readonly record struct Key(GesResolvedType Type, GesDocumentNode Value, Frame? Context);

    private Frame? _frame;
    private Dictionary<GesResolvedType, bool>? _contextual;
    private Dictionary<string, GesResolvedType[]>? _typeValues;

    // The failures of `or first` and `when` in the order they were found inside the alternatives of a union being tried, which
    // choose no alternative: the outermost union reports the first once it has chosen. Those of each alternative that held are
    // repeated with its cached answer.
    private List<Failure>? _later;
    private Dictionary<Key, Failure[]>? _madeLater;
    private int _trying;

    // The argument each element of a covering List names, innermost List last.
    private List<(string Anchor, List<(string Label, int Start)> Found)>? _arguments;

    private Key KeyOf(GesResolvedType type, GesDocumentNode value) => new(type, value, Contextual(type) ? _frame : null);

    // Whether a type reaches a dependent value, whose answer depends on its record.
    private bool Contextual(GesResolvedType type)
    {
        var answers = _contextual ??= new();
        if (answers.TryGetValue(type, out var known)) return known;
        answers[type] = false;
        var contextual = type.Anchor != GesSchemaAnchorKind.None || type.Kind == GesSchemaTypeKind.Dependent;
        foreach (var element in type.Element ?? [])
            contextual |= Contextual(element);
        if (type.Reference is { } reference)
            foreach (var field in reference.Fields)
                foreach (var alternative in field.Alternatives)
                    contextual |= Contextual(alternative);
        return answers[type] = contextual;
    }

    // The entries of a record in the order they are checked: a field after the fields of the record its anchors name.
    private int[] Ordered(GesDocumentNode map, GesResolvedDeclaration schema)
    {
        var order = new int[map.Labels.Length];
        for (var index = 0; index < order.Length; index++) order[index] = index;
        var ranks = _orders.Of(schema);
        var keys = Array.ConvertAll(order, index => ranks.TryGetValue(map.Labels[index], out var rank) ? rank : 0);
        // A stable order: equal ranks keep the document order.
        Array.Sort(order, (left, right) => keys[left] != keys[right] ? keys[left].CompareTo(keys[right]) : left.CompareTo(right));
        return order;
    }

    // The rank of each field of the schemas checked so far, which follows from the schema alone, so that the checks of a store's
    // entries share it.
    internal sealed class Orders
    {
        private readonly Dictionary<GesResolvedDeclaration, Dictionary<string, int>> _ranks = new();

        internal Dictionary<string, int> Of(GesResolvedDeclaration schema)
        {
            if (_ranks.TryGetValue(schema, out var ranks)) return ranks;
            ranks = new Dictionary<string, int>(schema.Fields.Length, StringComparer.Ordinal);
            foreach (var field in schema.Fields) Rank(schema, field, ranks);
            return _ranks[schema] = ranks;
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
            if (name != field.Name && Array.Find(schema.Declared, candidate => candidate.Name == name) is { } anchor)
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
            if (Array.Find(reference.Declared, field => field.Name == name) is null)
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
    // roots does not see the List it stands in.
    private (GesDocumentNode? Value, Frame? Frame, GesResolvedField? Field) Anchor(string name, bool checking = false, Frame? from = null)
    {
        from ??= _frame;
        for (var frame = from; frame is not null; frame = frame.Outer)
        {
            if (Array.Find(frame.Schema.Declared, candidate => candidate.Name == name) is not { } field) continue;
            if (!frame.Values.TryGetValue(name, out var value))
            {
                if (!checking || !field.IsRootList || frame == from || frame.Current != name || frame.CurrentValue is null) return (null, frame, field);
                value = frame.CurrentValue;
            }
            value = Given(value);
            return (value.Kind == GesDocumentNodeKind.Nothing ? null : value, frame, field);
        }

        return (null, null, null);
    }

    // A value as checked: a bare name's given value, a block's record, a form's constructed one.
    private GesDocumentNode Given(GesDocumentNode value)
        => value.Kind is GesDocumentNodeKind.Name or GesDocumentNodeKind.Block ? _names?.TryGetValue(value, out var given) == true ? given : value : Resolved(value);

    private Failure Missing(string anchor, GesDocumentNode value) => Missing(anchor, value.Start);

    private Failure Missing(string anchor, int start, string? path = null)
        => Fail(MissingAnchor, start, path, $"the document gives '{anchor}' no value");

    // Reports a failure that chooses no alternative: at once outside a union, else when the outermost union has chosen.
    private void Later(Failure failure)
    {
        if (_trying == 0) throw failure;
        (_later ??= new()).Add(failure);
    }

    // What the nearest field of that name selects: its value's selection, or for a value left out under `or first` the first
    // name's. Null for none, with whether the document gives the field a value.
    private Selection? Selecting(string name, out bool given)
    {
        var (value, frame, field) = Anchor(name);
        given = value is not null;
        if (frame is null) return null;
        if (value is not null) return frame.Selected?.TryGetValue(name, out var selection) == true ? selection : null;
        foreach (var type in field!.Alternatives)
            if (type.OrFirst && Applies(type, frame))
                return Declared(type.AnchorName, frame, 0, null, "", out _) ?? Failed;
        return null;
    }

    // Whether `when t (#a, ...)` holds in a record: its Tag t, written or by default, is a listed tag. Always without the clause.
    private bool Applies(GesResolvedType type, Frame frame)
    {
        if (type.When.Length == 0) return true;
        var held = Text(Held(frame.Map, frame.Schema, type.When));
        return Array.Exists(type.WhenTags, listed => listed.Tag == held);
    }

    // `type at f` takes the type f selects; `value of t` the type t holds.
    private void Dependent(GesResolvedType type, GesDocumentNode value)
    {
        if (type.Anchor == GesSchemaAnchorKind.TypeAt)
        {
            var selection = Selecting(type.AnchorName, out var given);
            if (selection is null)
                throw given ? Fail(MissingAnchor, value.Start, detail: $"'{type.AnchorName}' names nothing here") : Missing(type.AnchorName, value);
            if (selection != Failed) Foreign(selection.Types, value);
            return;
        }

        var (held, _, _) = Anchor(type.AnchorName);
        if (held is null) throw Missing(type.AnchorName, value);
        Foreign(TypesFor(held.Name), value);
    }

    // Checks a value against the types an anchor selects, which belong to a field of another record.
    private void Foreign(GesResolvedType[] types, GesDocumentNode value)
    {
        var frame = _frame!;
        var outer = frame.Foreign;
        frame.Foreign = true;
        try
        {
            Union(types, value);
        }
        finally
        {
            frame.Foreign = outer;
        }
    }

    // A union with a dependent alternative whose selected types repeat a type name of another alternative, by the rule the schema
    // check applies to fixed alternatives, cannot tell its values apart, whatever value the document writes. A dependent
    // alternative whose anchor gives no type takes no part.
    private void Ambiguous(GesResolvedType[] alternatives, GesDocumentNode value)
    {
        if (!Array.Exists(alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Dependent)) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var alternative in alternatives)
        {
            var types = alternative.Kind == GesSchemaTypeKind.Dependent ? Selected(alternative) : [alternative];
            foreach (var type in types ?? [])
            {
                if (type.Kind == GesSchemaTypeKind.Dependent) continue;
                var key = GesFileScope.AlternativeKey(type);
                if (!seen.Add(key)) throw Fail(AmbiguousUnion, value.Start, detail: $"two alternatives of the union are {key.TrimStart(':')} here, so a value cannot tell them apart");
            }
        }
    }

    // The types a dependent type selects in the document: those `type at f` takes or `value of t` holds; null without them.
    private GesResolvedType[]? Selected(GesResolvedType type)
    {
        if (type.Anchor == GesSchemaAnchorKind.TypeAt) return Selecting(type.AnchorName, out _)?.Types;

        var (held, _, _) = Anchor(type.AnchorName);
        return held is { Kind: GesDocumentNodeKind.TypeValue } ? TypesFor(held.Name) : null;
    }

    // A Text with an anchor: a path, a declared name or an argument label, whose selection a `type at` field takes; a Tag
    // with an anchor: a declared name.
    private void Anchored(GesResolvedType type, GesDocumentNode value, string text)
    {
        if (type.EntryList is not null)
        {
            // Another entry declares the name, which selects no type here.
            _frame!.Selected?.Remove(_frame.Current);
            Collect(type, value, text);
            return;
        }

        if (type.ChecksLater && !Applies(type, _frame!))
        {
            // The value is one of the plain type, which takes no bare name and selects nothing.
            _frame!.Selected?.Remove(_frame.Current);
            if (value.Kind == GesDocumentNodeKind.Name) Later(Pending(value));
            return;
        }

        var selection = type.Anchor switch
        {
            GesSchemaAnchorKind.Path => Path(type, value, text),
            GesSchemaAnchorKind.Name => Declared(type, value, text),
            _ => Argument(type, value, text)
        };
        // No clause names an added field, so none continues what one selects.
        if (Array.Exists(_frame!.Schema.Added.ToArray(), field => field.Name == _frame.Current)) return;
        (_frame!.Selected ??= new(StringComparer.Ordinal))[_frame.Current] = selection;
    }

    // A field left out, or holding nothing, under `or first`: the first name its List declares, which must exist. One whose List
    // covers names of another entry covers none.
    private void First(GesResolvedField field, int start)
    {
        foreach (var type in field.Alternatives)
        {
            if (type.EntryList is not null)
            {
                if (type.ReadsAbsence) CollectAbsent(type, field, start);
                continue;
            }

            if (!type.OrFirst || !Applies(type, _frame!)) continue;
            Declared(type.AnchorName, _frame!, start, null, Join(_path, field.Name), out var failure);
            if (failure is not null) Later(failure);
        }
    }

    // The entry a root list declares under a name, with its type; null when it declares none. The frame holds the List.
    private (string Name, string Type, int Start)? Entry(GesDocumentNode list, GesResolvedField field, Frame frame, string name)
    {
        foreach (var entry in Entries(list, field, frame))
            if (entry.Name == name) return entry;
        return null;
    }

    // The entries of a root list, each a name, a type value and where its name stands. Every alternative of a List of a union
    // keys its entries by a field of the same name, so an entry declares its name whichever alternative it is; its type comes
    // from the `:Type` field of that alternative.
    private List<(string Name, string Type, int Start)> Entries(GesDocumentNode list, GesResolvedField field, Frame frame)
    {
        var entries = new List<(string, string, int)>();
        var element = field.Alternatives[0].Element!;
        var key = Array.Find(element[0].Reference!.Fields, candidate => candidate.Marker == GesSchemaFieldMarker.Key)!.Name;
        var position = Join(frame.Position, field.Name);
        var items = Resolved(list).Children;
        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            var schema = EntrySchema(item, element, Element(position, index));
            if (GesSchemaDocument.Entries(schema is null ? Given(item) : EntryRecord(item, schema)) is not { } fields) continue;
            var keyIndex = Array.IndexOf(fields.Labels, key);
            if (keyIndex < 0) continue;
            // A keyed List that declares only names has no `:Type` field.
            var typedField = schema is null ? null : Array.Find(schema.Declared, candidate => candidate.Alternatives is [{ Kind: GesSchemaTypeKind.Type }]);
            var typeIndex = typedField is null ? -1 : Array.IndexOf(fields.Labels, typedField.Name);
            var name = Given(fields.Children[keyIndex]);
            var type = typeIndex < 0 ? null : Given(fields.Children[typeIndex]);
            entries.Add((name.Name, type is null ? "" : TypeText(type, typedField!.Alternatives[0]), name.Start));
        }

        return entries;
    }

    // The schema an entry of a keyed List is: the only one, else the alternative the check chose for the entry at its exact
    // path; an entry not checked yet is the alternative its head word names when it is a block or lone word, else the first
    // that declares each of its labels and whose required fields it gives. Null for none.
    private GesResolvedDeclaration? EntrySchema(GesDocumentNode item, GesResolvedType[] element, string position)
    {
        if (element.Length == 1) return element[0].Reference;
        if (_chosen?.TryGetValue((position, element), out var chosen) == true) return chosen.Reference;
        var given = Given(item);
        if (given.Kind == GesDocumentNodeKind.Block || given.Kind == GesDocumentNodeKind.Name && given.NameForm == GesDocumentNameForm.Word)
            return GesSchemaBlocks.Alternative(element, given.Name, out _)?.Reference;
        if (GesSchemaDocument.Entries(given) is not { } fields) return null;
        foreach (var alternative in element)
        {
            var schema = alternative.Reference!;
            if (Array.TrueForAll(fields.Labels, label => Array.Exists(schema.Fields, candidate => candidate.Name == label))
                && Array.TrueForAll(schema.Fields, candidate => !GesSchemaRules.Required(candidate) || Array.IndexOf(fields.Labels, candidate.Name) >= 0))
                return schema;
        }

        return null;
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
        if (GesSchemaBlocks.Record(given, schema).Record is { } spelled) return (_spelled ??= new())[(given, schema)] = spelled;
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
    private void Names(GesResolvedField field, GesDocumentNode list)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Entries(list, field, _frame!))
            if (!seen.Add(entry.Name)) throw Fail(DuplicateName, entry.Start, detail: $"'{entry.Name}' is declared twice");
    }

    // `name in r`: a name an entry of the root list r declares. With `or first` or `when` a failure chooses no alternative.
    private Selection Declared(GesResolvedType type, GesDocumentNode value, string text)
    {
        var selection = Declared(type.AnchorName, _frame!, value.Start, text, _path, out var failure);
        if (failure is null) return selection!;
        if (!type.ChecksLater) throw failure;
        Later(failure);
        return Failed;
    }

    // What the entry of that name, or the first entry without one, selects in the List an anchor names, seen from a record; null
    // with the failure at the start and path when the document has no such entry.
    private Selection? Declared(string anchor, Frame from, int start, string? text, string path, out Failure? failure)
    {
        failure = null;
        var (list, frame, field) = Anchor(anchor, checking: true, from: from);
        if (list is null)
        {
            failure = Missing(anchor, start, path);
            return null;
        }

        var entries = Entries(list, field!, frame!);
        foreach (var entry in entries)
            if (text is null || entry.Name == text) return Typed(entry.Type);
        failure = Fail(UnknownName, start, path, text is null ? $"'{anchor}' declares no first name" : $"'{anchor}' declares no '{text}'");
        return null;
    }

    // `argument of f`: a label of the handler f, which selects that parameter of its message.
    private Selection Argument(GesResolvedType type, GesDocumentNode value, string text)
    {
        var (handler, _, _) = Anchor(type.AnchorName);
        if (handler is null) throw Missing(type.AnchorName, value);
        if (Array.IndexOf(handler.Labels, text) < 0) throw Fail(UnknownName, value.Start, detail: $"{handler.Name} has no parameter '{text}'");
        for (var index = (_arguments?.Count ?? 0) - 1; index >= 0; index--)
        {
            if (_arguments![index].Anchor != type.AnchorName) continue;
            _arguments[index].Found.Add((text, value.Start));
            break;
        }

        var parameter = Parameter(handler, text);
        return new Selection(parameter?.Alternatives ?? [], parameter is null ? null : RecordOf(parameter));
    }

    // The parameter of a handler's message with that label, when the set declares the message.
    private GesResolvedField? Parameter(GesDocumentNode handler, string label)
        => _scope.MessageNamed(handler.Name) is { Kind: GesSchemaKind.Message } message ? Array.Find(message.Fields, field => field.Name == label) : null;

    // `:Handler in s`: a signature of the handler set s, whose labels name every parameter.
    private void HandlerIn(GesResolvedType type, GesDocumentNode handler)
    {
        var (set, _, _) = Anchor(type.AnchorName);
        if (set is null) throw Missing(type.AnchorName, handler);
        var member = Array.Exists(set.Children, candidate => candidate.Name == handler.Name && candidate.Labels.AsSpan().SequenceEqual(handler.Labels));
        if (!member) throw Fail(UnknownName, handler.Start, detail: $"'{type.AnchorName}' holds no {handler.Name}({string.Join(", ", handler.Labels)})");
        if (Array.IndexOf(handler.Labels, "_") >= 0)
            throw Fail(UnnamedParameter, handler.Start, detail: $"{handler.Name} has a parameter without a name; name it in its message");
    }

    // A List covering a handler: each of the handler's labels is named by exactly one element.
    private void Covering(GesResolvedType type, GesDocumentNode list, GesResolvedType[] element)
    {
        var (handler, _, _) = Anchor(type.AnchorName);
        if (handler is null) throw Missing(type.AnchorName, list);
        var named = new List<(string Label, int Start)>();
        for (var index = 0; index < list.Children.Length; index++)
        {
            var item = list.Children[index];
            var found = new List<(string Label, int Start)>();
            (_arguments ??= new()).Add((type.AnchorName, found));
            try
            {
                Under("[]", () => Union(element, item), index);
            }
            finally
            {
                _arguments.RemoveAt(_arguments.Count - 1);
            }

            // The alternative that held named its argument last.
            if (found.Count > 0) named.Add(found[found.Count - 1]);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (label, start) in named)
            if (!seen.Add(label)) throw Fail(DuplicateArgument, start, detail: $"'{label}' has an argument already");
        foreach (var label in handler.Labels)
            if (!seen.Contains(label)) throw Fail(MissingArgument, list.Start, detail: $"'{label}' has no argument");
    }

    // A path: field names joined by `.`, from a root's entry, the enclosing path's selection or the anchor's type.
    private Selection Path(GesResolvedType type, GesDocumentNode value, string text)
    {
        var segments = text.Split('.');
        foreach (var segment in segments)
            if (!GesText.IsFieldName(segment)) throw Fail(UnknownName, value.Start, detail: $"'{text}' is no path");
        (string Type, string Root)? root = null;
        foreach (var name in type.Roots)
        {
            var (list, frame, field) = Anchor(name);
            if (list is null || Entry(list, field!, frame!, segments[0]) is not { } entry) continue;
            if (root is not null) throw Fail(AmbiguousName, value.Start, detail: $"'{segments[0]}' is declared by '{root.Value.Root}' and '{name}'");
            root = (entry.Type, name);
        }

        var start = Start(type, value, root is null);
        if (root is { } found)
        {
            if (start is not null && (Array.Exists(start.Fields, field => field.Name == segments[0]) || Array.Exists(start.Computed, field => field.Name == segments[0])))
                throw Fail(AmbiguousName, value.Start, detail: $"'{segments[0]}' is declared by '{found.Root}' and is a field of :{start.Name}");
            var selection = Typed(found.Type);
            // A path that ends at the root selects its type as a path that ends at a field does: a List of one schema is
            // entered, so `relative to` and `relative to enclosing` continue in its element.
            if (segments.Length == 1 && selection.Schema is null) selection = new Selection(selection.Types, RecordOf(selection.Types));
            return Walk(selection, segments, 1, value, text);
        }

        if (start is null) throw Fail(UnknownName, value.Start, detail: $"'{type.AnchorName}' has no field '{segments[0]}'");
        return Walk(new Selection([], start), segments, 0, value, text);
    }

    // Follows the segments from a selection through record fields, computed ones read-only, and the parts of a Vector, Point,
    // Box or Disc; only the last may select a List, union, handle or Map. A computed field holds no record to continue in.
    private Selection Walk(Selection selection, string[] segments, int from, GesDocumentNode value, string text)
    {
        for (var index = from; index < segments.Length; index++)
        {
            var name = segments[index];
            if (selection.Spatial is { } spatial)
            {
                if (Part(spatial, name) is not { } part) throw Fail(UnknownName, value.Start, detail: $"'{text}' names no part '{name}'");
                selection = new Selection([part], null, SpatialOf(part));
            }
            else if (selection.Schema is { } schema && Array.Find(schema.Fields, field => field.Name == name) is { } field)
            {
                // A path continues only in a record; the field it selects may hold a List of records, which a relative path enters.
                var last = index == segments.Length - 1;
                selection = new Selection(field.Alternatives, last ? RecordOf(field) : field.Alternatives is [{ Kind: GesSchemaTypeKind.Reference } only] ? only.Reference : null,
                    field.Alternatives is [var alone] ? SpatialOf(alone) : null);
            }
            else if (selection.Schema is { } record && Array.Find(record.Computed, computed => computed.Name == name) is { } computed)
            {
                var type = new GesResolvedType { Kind = computed.Kind, Unit = computed.Unit, Constraints = new GesResolvedConstraints { Integer = computed.Integer } };
                selection = new Selection([type], null, SpatialOf(type));
            }
            else
            {
                throw Fail(UnknownName, value.Start, detail: $"'{text}' names no field '{name}'");
            }
        }

        return selection;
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
    private GesResolvedDeclaration? Start(GesResolvedType type, GesDocumentNode value, bool required)
    {
        if (type.RelativeTo.Length > 0)
        {
            if (_frame!.Selected?.TryGetValue(type.RelativeTo, out var sibling) == true)
            {
                // A sibling that selects no record gives the path nothing to continue in.
                return sibling.Schema ?? throw Fail(UnknownName, value.Start, detail: $"'{type.RelativeTo}' selects no record that the path could continue in");
            }

            // An optional sibling that the document leaves out or holds nothing in leaves the path at the anchor, as a plain path
            // starts; a required one that is absent is a missing anchor, and a value that is no path gives none to continue.
            var field = Array.Find(_frame.Schema.Declared, candidate => candidate.Name == type.RelativeTo)!;
            var held = _frame.Values.TryGetValue(type.RelativeTo, out var written) ? Given(written) : null;
            if (held is not null && held.Kind != GesDocumentNodeKind.Nothing)
                throw Fail(UnknownName, value.Start, detail: $"'{type.RelativeTo}' holds no path that the path could continue in");
            if (held is null && GesSchemaRules.Required(field)) throw Missing(type.RelativeTo, value);
        }
        else if (type.Relative)
        {
            var continued = type.Enclosing.Length > 0 ? type.Enclosing : _frame!.Current;
            for (var frame = _frame!.Outer; frame is not null; frame = frame.Outer)
            {
                if (frame.Selected?.TryGetValue(continued, out var enclosing) == true && enclosing.Schema is not null)
                    return enclosing.Schema;
                // A record whose path gives no start may give one by its tag.
                if (type.EnclosingTag.Length > 0 && TagStart(type, frame) is { } tagged) return tagged;
            }
        }

        var (anchor, _, _) = Anchor(type.AnchorName);
        if (anchor is null) return required ? throw Missing(type.AnchorName, value) : null;
        if (anchor.Kind == GesDocumentNodeKind.Handler)
        {
            // An event source reads the parameters of its message.
            if (Array.IndexOf(anchor.Labels, "_") >= 0) throw Fail(UnnamedParameter, anchor.Start, detail: $"{anchor.Name} has a parameter without a name");
            return _scope.MessageNamed(anchor.Name) is { Kind: GesSchemaKind.Message } message ? message : null;
        }

        return Typed(anchor.Name).Schema;
    }

    // The record a listed tag starts a path in when the record of a frame holds it in the Tag of `or t (...)`.
    private GesResolvedDeclaration? TagStart(GesResolvedType type, Frame frame)
    {
        if (!Array.Exists(frame.Schema.Declared, field => field.Name == type.EnclosingTag) || !frame.Values.TryGetValue(type.EnclosingTag, out var written) || Given(written) is not { Kind: GesDocumentNodeKind.Tag } held) return null;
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
