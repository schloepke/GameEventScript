// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// Checks a read document against a schema on the document's nodes, so errors keep their positions. It needs no VM.
internal sealed partial class GesSchemaDocumentCheck
{
    internal const string MissingField = GesSchemaRules.MissingField;
    internal const string UnknownField = GesSchemaRules.UnknownField;
    internal const string FieldType = GesSchemaRules.FieldType;
    internal const string OutOfRange = GesSchemaRules.OutOfRange;
    internal const string UnknownName = GesSchemaRules.UnknownName;

    private sealed class Failure(string code, int offset, string path, string detail = "") : Exception(code)
    {
        internal string Code { get; } = code;

        // What the value breaks beyond its code, such as `deeper than depth 3`; empty for most codes.
        internal string Detail { get; } = detail;

        internal int Offset { get; } = offset;

        // The value path of the field that fails, as the value path and generated code name it, such as `units[].name`.
        internal string Path { get; } = path;

        // The offset of the block a label was read into, whose location the detail names; -1 for other failures.
        internal int Within { get; init; } = -1;
    }

    private readonly GesSchemaParameters? _parameters;

    // The answer of a check without a union of several.
    private static readonly IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType> NoChoices =
        new Dictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType>();

    // What each alternative of a union answered and what each form constructed, so nested unions stay linear. These and the
    // collections below are created for their first item: a store is read with one check per entry, which needs few of them.
    private Dictionary<Key, bool>? _holds;
    private Dictionary<GesDocumentNode, GesDocumentNode>? _resolved;

    // The alternative that held for each union of several, by the exact path of its value and the union's alternatives, so
    // that converting the checked document takes the alternative the check chose. The exact path names each list element by
    // its index, as `items[2].value`, since the values of an explicit form share the form's position.
    private Dictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType>? _chosen;

    // Every choice in the order it was made, with the alternative it replaced, so that an alternative that fails takes back
    // the choices of the unions inside it.
    private List<((string Position, GesResolvedType[] Alternatives) Union, GesResolvedType? Replaced)>? _choices;

    // The unions directly inside each alternative that held, which a cached answer repeats. Each records only its direct
    // unions, whose own cached answers hold the deeper ones, so nesting stores every choice once. A value's exact path
    // follows from the document alone, so a repeated choice keeps its recorded position. `_direct` collects the direct
    // unions of the alternatives being checked until their alternative answers.
    private Dictionary<Key, Made[]>? _made;
    private List<Made>? _direct;

    // The fixed List types of fields whose default fills them, which may be shorter.
    private HashSet<GesResolvedType>? _filled;

    // How many records of each schema enclose the value being checked, which a recursive List counts against its depth.
    private Dictionary<GesResolvedDeclaration, int>? _levels;

    // The too-deep failure of each alternative that failed only for data deeper than a recursive List's depth, which the union
    // reports where no alternative holds, at the List where the depth runs out instead of at the union.
    private Dictionary<Key, Failure>? _deep;

    // Why an alternative does not hold a value, for the error a union reports.
    private Dictionary<Key, Failure>? _failures;

    // The value each bare name takes, with the values it replaced in the order they were given, so that an alternative that
    // fails takes them back; and the names each alternative that held gave, which a cached answer gives again.
    private Dictionary<GesDocumentNode, GesDocumentNode>? _names;
    private List<(GesDocumentNode Name, GesDocumentNode? Replaced)>? _named;
    private Dictionary<Key, (GesDocumentNode Name, GesDocumentNode Value)[]>? _madeNames;

    // The record Map each block or lone word spells for a schema.
    private Dictionary<(GesDocumentNode Node, GesResolvedDeclaration Schema), GesDocumentNode>? _spelled;

    // The unchecked entries of a root list that spell no record for their schema, which a lookup leaves as they stand.
    private HashSet<(GesDocumentNode Node, GesResolvedDeclaration Schema)>? _unspelled;

    // The path of the value being checked, and its exact path with list indices.
    private string _path = "";
    private string _position = "";

    // A file of the set, through which the check looks up the names the set declares.
    private readonly GesFileScope _scope;

    private readonly Orders _orders;

    private GesSchemaDocumentCheck(GesSchemaParameters? parameters, GesFileScope scope, Orders orders)
    {
        _parameters = parameters;
        _scope = scope;
        _orders = orders;
    }

    internal static void Check(GesDocumentLines lines, GesDocumentNode root, GesResolvedDeclaration schema, GesSchemaParameters? parameters)
    {
        if (Run(root, schema, parameters, 0, out _, out _) is not { } failure) return;
        var (line, column) = lines.Location(failure.Offset);
        var detail = failure.Detail.Length == 0 ? "" : ": " + Detail(lines, failure);
        throw new GesSchemaException(failure.Code, "", line, column, $"The document breaks its schema ({failure.Code}) at line {line}, column {column}{detail}.");
    }

    // The first error of a document against its schema, with its position and field path, or null.
    internal static GesDocumentException? Failing(GesDocumentLines lines, GesDocumentNode root, GesResolvedDeclaration schema, GesSchemaParameters? parameters)
        => Failing(lines, root, schema, parameters, out _);

    // The first error, or null with the alternative that held for each union of several. A missing field of the root is
    // reported at rootStart: the start of the text for a document, the entry's value for a store entry.
    internal static GesDocumentException? Failing(
        GesDocumentLines lines,
        GesDocumentNode root,
        GesResolvedDeclaration schema,
        GesSchemaParameters? parameters,
        out IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType> chosen,
        int rootStart = 0)
        => Failing(lines, root, schema, parameters, out chosen, out _, rootStart);

    // As above, with the check of the names that other entries declare, which `CheckEntries` compares once those entries are
    // checked; null when the document holds none. A caller that checks many documents passes the same orders.
    internal static GesDocumentException? Failing(
        GesDocumentLines lines,
        GesDocumentNode root,
        GesResolvedDeclaration schema,
        GesSchemaParameters? parameters,
        out IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType> chosen,
        out GesSchemaDocumentCheck? entries,
        int rootStart = 0,
        Orders? orders = null)
        => Run(root, schema, parameters, rootStart, out chosen, out entries, orders) is { } failure ? Error(lines, failure) : null;

    private static GesDocumentException Error(GesDocumentLines lines, Failure failure)
    {
        var (line, column) = lines.Location(failure.Offset);
        if (failure.Detail.Length == 0) return new GesDocumentException(failure.Code, line, column, path: failure.Path);
        var field = failure.Path.Length == 0 ? "" : $", field '{failure.Path}'";
        return new GesDocumentException(failure.Code, line, column, path: failure.Path,
            message: $"Invalid GES document ({failure.Code}) at line {line}, column {column}{field}: {Detail(lines, failure)}.");
    }

    // The detail of a failure, with the location of the block a label was read into.
    private static string Detail(GesDocumentLines lines, Failure failure)
    {
        if (failure.Within < 0) return failure.Detail;
        var (line, column) = lines.Location(failure.Within);
        return $"{failure.Detail} that starts at line {line}, column {column}; end the block before it or move it before the block";
    }

    // The first failure, or null with the alternative that held for each union of several.
    private static Failure? Run(
        GesDocumentNode root,
        GesResolvedDeclaration schema,
        GesSchemaParameters? parameters,
        int rootStart,
        out IReadOnlyDictionary<(string Position, GesResolvedType[] Alternatives), GesResolvedType> chosen,
        out GesSchemaDocumentCheck? entries,
        Orders? orders = null)
    {
        entries = null;
        if (parameters is not null) GesSchemaBinder.CheckParameters(schema, parameters);
        var check = new GesSchemaDocumentCheck(parameters, schema.Scope, orders ?? new Orders());
        try
        {
            check.Fields(root, schema, rootStart);
            // Each bare name takes the value the check gave it (specs/Documents.md#type-directed-names).
            if (check._names is not null)
                foreach (var name in check._names) name.Key.Resolved = name.Value;
            if (check._entryClauses is { Count: > 0 }) entries = check;
            return null;
        }
        catch (Failure failure)
        {
            return failure;
        }
        finally
        {
            chosen = check._chosen ?? NoChoices;
        }
    }

    private Failure Fail(string code, int offset, string? path = null, string detail = "") => new(code, offset, path ?? _path, detail);

    internal static string Join(string path, string name) => path.Length == 0 ? name : path + "." + name;

    // Checks a nested value under its path segment: a field name, or `[]` for the element at an index or, in a handle Map,
    // for the entry of a key.
    private void Under(string segment, Action check, int index = 0, string? key = null)
    {
        var outer = _path;
        var outerPosition = _position;
        _path = segment == "[]" ? outer + segment : Join(outer, segment);
        _position = segment != "[]" ? Join(outerPosition, segment) : key is null ? Element(outerPosition, index) : Entry(outerPosition, key);
        try
        {
            check();
        }
        finally
        {
            _path = outer;
            _position = outerPosition;
        }
    }

    // The exact path of a list element, which converting the checked document follows to the alternatives the check chose.
    internal static string Element(string position, int index) => position + "[" + index.ToString(CultureInfo.InvariantCulture) + "]";

    // The exact path of a handle Map entry, by the canonical text of its key, since a Map orders its keys canonically.
    internal static string Entry(string position, GesHandle key) => Entry(position, key.ToString());

    private static string Entry(string position, string key) => position + "[" + key + "]";

    // A missing field is reported where the value that lacks it starts. `block` is the block that spells the record, and
    // `enclosing` the schema of the record whose field holds that block directly, or null when a List, a body or another
    // value holds it.
    private void Fields(GesDocumentNode map, GesResolvedDeclaration schema, int start, GesDocumentNode? block = null, GesResolvedDeclaration? enclosing = null)
    {
        var levels = _levels ??= new();
        levels.TryGetValue(schema, out var level);
        levels[schema] = level + 1;
        try
        {
            CheckFields(map, schema, start, block, enclosing);
        }
        finally
        {
            if (level == 0) levels.Remove(schema);
            else levels[schema] = level;
        }
    }

    private void CheckFields(GesDocumentNode map, GesResolvedDeclaration schema, int start, GesDocumentNode? block, GesResolvedDeclaration? enclosing)
    {
        var outer = _frame;
        var frame = _frame = new Frame(map, schema, outer, _position);
        try
        {
            CheckEntries(map, schema, start, frame, block, enclosing);
        }
        finally
        {
            _frame = outer;
        }
    }

    // Checks the entries of a record: in document order, except that a field the record's own dependent fields name is checked
    // before them (specs/Schemas.md#dependent-fields).
    private void CheckEntries(GesDocumentNode map, GesResolvedDeclaration schema, int start, Frame frame, GesDocumentNode? block, GesResolvedDeclaration? enclosing)
    {
        foreach (var index in Ordered(map, schema))
        {
            var field = Array.Find(schema.Fields, candidate => candidate.Name == map.Labels[index]);
            if (field is null) throw Unknown(map, index, block, enclosing);
            var value = map.Children[index];
            frame.Current = field.Name;
            frame.CurrentValue = value;
            frame.CurrentStart = value.Start;
            Under(field.Name, () =>
            {
                Union(field, value);
                if (field.IsRootList && Resolved(value).Kind == GesDocumentNodeKind.List) Names(field, value);
            });
            frame.Values[field.Name] = value;
        }

        foreach (var field in schema.Fields)
        {
            if (!frame.Values.TryGetValue(field.Name, out var value))
            {
                if (GesSchemaRules.Required(field)) throw Fail(MissingField, start, Join(_path, field.Name));
                First(field, start);
            }
            else if (Array.Exists(field.Alternatives, type => type.ReadsAbsence) && Given(value).Kind == GesDocumentNodeKind.Nothing)
            {
                First(field, value.Start);
            }
        }
    }

    // A label that names no field. A label a block took after a comma may have been meant for the record that holds the
    // block, so when that record declares the label, the detail says where the block starts (specs/Schemas.md#block-documents).
    private Failure Unknown(GesDocumentNode map, int index, GesDocumentNode? block, GesResolvedDeclaration? enclosing)
    {
        var label = map.Labels[index];
        var offset = map.KeyOffsets[index];
        var path = Join(_path, label);
        if (block is null || enclosing is null || Array.Find(enclosing.Fields, field => field.Name == label) is null)
            return Fail(UnknownField, offset, path);
        if (offset <= (block.Positional?.Start ?? block.KeyOffsets[0])) return Fail(UnknownField, offset, path);
        return new Failure(UnknownField, offset, path, $"'{label}' was read as a part of the block '{block.Name}'")
        {
            Within = block.Start
        };
    }

    private void Union(GesResolvedField field, GesDocumentNode value)
    {
        if (TakesFailure(field.Alternatives, value)) return;
        value = Resolved(value);
        if (field.Marker == GesSchemaFieldMarker.Optional && value.Kind == GesDocumentNodeKind.Nothing) return;
        // A fixed List with a literal default fills a shorter List of its field (specs/Schemas.md#fixed-lists).
        if (GesSchemaRules.Filled(field) is { } fixedList) (_filled ??= new()).Add(fixedList);
        Union(field.Alternatives, value);
    }

    // The first alternative that holds decides; a single type reports its own error.
    private void Union(GesResolvedType[] alternatives, GesDocumentNode value)
    {
        if (TakesFailure(alternatives, value)) return;
        value = Resolved(value);
        if (alternatives.Length == 1)
        {
            Type(alternatives[0], value);
            return;
        }

        Ambiguous(alternatives, value);
        // A block stands only for a block-form alternative, which its head chooses; a dependent alternative may select one.
        GesResolvedType? form = null;
        if (value.Kind == GesDocumentNodeKind.Block)
        {
            form = GesSchemaBlocks.Alternative(alternatives, value.Name, out var forms);
            if (form is null && forms > 1) throw Fail(UnknownName, value.Start, detail: $"no block form of the union has the head word '{value.Name}'");
        }

        foreach (var alternative in alternatives)
        {
            if (value.Kind == GesDocumentNodeKind.Block && alternative != form && (form is not null || alternative.Kind != GesSchemaTypeKind.Dependent)) continue;
            var key = KeyOf(alternative, value);
            var known = _holds ??= new();
            var directs = _direct ??= new();
            if (!known.TryGetValue(key, out var holds))
            {
                var mark = _choices?.Count ?? 0;
                var direct = directs.Count;
                var named = _named?.Count ?? 0;
                var later = _later?.Count ?? 0;
                var clauses = _entryClauses?.Count ?? 0;
                _trying++;
                try
                {
                    Type(alternative, value);
                    holds = true;
                    if (directs.Count > direct) (_made ??= new())[key] = directs.GetRange(direct, directs.Count - direct).ToArray();
                    if (_named?.Count > named)
                    {
                        var names = new (GesDocumentNode, GesDocumentNode)[_named.Count - named];
                        for (var index = 0; index < names.Length; index++) names[index] = (_named[named + index].Name, _names![_named[named + index].Name]);
                        (_madeNames ??= new())[key] = names;
                    }

                    if (_later?.Count > later) (_madeLater ??= new())[key] = _later.GetRange(later, _later.Count - later).ToArray();
                    if (_entryClauses?.Count > clauses) (_madeEntryClauses ??= new())[key] = _entryClauses.GetRange(clauses, _entryClauses.Count - clauses).ToArray();
                }
                catch (Failure failure)
                {
                    // The next alternative may hold; the unions inside this one chose nothing and gave no name a value.
                    Revert(mark);
                    RevertNames(named);
                    _later?.RemoveRange(later, _later.Count - later);
                    _entryClauses?.RemoveRange(clauses, _entryClauses.Count - clauses);
                    if (failure.Code == GesSchemaRules.TooDeep) (_deep ??= new())[key] = failure;
                    (_failures ??= new())[key] = failure;
                }
                finally
                {
                    _trying--;
                }

                directs.RemoveRange(direct, directs.Count - direct);
                known[key] = holds;
            }
            else if (holds)
            {
                Repeat(key);
                if (_madeNames?.TryGetValue(key, out var names) == true)
                    foreach (var (name, given) in names) Name(name, given);
                if (_madeLater?.TryGetValue(key, out var found) == true) (_later ??= new()).AddRange(found);
                if (_madeEntryClauses?.TryGetValue(key, out var named) == true) (_entryClauses ??= new()).AddRange(named);
            }

            if (holds)
            {
                Choose((_position, alternatives), alternative);
                directs.Add(new Made(_position, alternatives, alternative, key));
                // The failures that choose no alternative are reported now that every union around the value has chosen.
                if (_trying == 0 && _later is { Count: > 0 }) throw _later[0];
                return;
            }
        }

        // Data deeper than a recursive List's depth is reported where the depth runs out, not as a value no alternative holds.
        foreach (var alternative in alternatives)
            if (_deep?.TryGetValue(KeyOf(alternative, value), out var deep) == true) throw deep;
        // The alternative that got furthest into the value reports its own error at its own position and path: one that
        // took the value's kind and failed inside it, the furthest first and, at the same place, the first written. An
        // alternative that takes no bare name got no further than one of another kind.
        Failure? furthest = null;
        foreach (var alternative in alternatives)
        {
            if (_failures?.TryGetValue(KeyOf(alternative, value), out var failure) != true) continue;
            var rejected = failure.Code == FieldType || value.Pending is { } pending && failure.Code == pending.Code;
            if (rejected && failure.Offset == value.Start && failure.Path == _path) continue;
            if (furthest is null || failure.Offset > furthest.Offset) furthest = failure;
        }

        if (furthest is not null) throw furthest;
        // A bare name or block no alternative reads keeps the error plain reading reports.
        if (value.Kind is GesDocumentNodeKind.Name or GesDocumentNodeKind.Block) throw Pending(value);
        throw Fail(FieldType, value.Start);
    }

    // Whether a value is a failure that the alternatives take, whose tag and details it then checks; without a `:Failure`
    // alternative one is read as a nothing (specs/Schemas.md#failures).
    private bool TakesFailure(GesResolvedType[] alternatives, GesDocumentNode value)
    {
        if (!IsForm(value, "failure") || GesSchemaRules.FailureType(alternatives) is not { } type) return false;
        var positions = GesLiteralForms.Positions("failure", value.Labels);
        Require(value, positions is not null);
        var given = value.Children[Array.IndexOf(positions!, 0)];
        // `:Failure(...)` in place of the tag stays that failure.
        if (TakesFailure(alternatives, given)) return true;
        var tag = Resolved(given);
        Require(tag, tag.Kind == GesDocumentNodeKind.Tag);
        Rule(GesSchemaRules.Failure(type, tag.Name, false), tag.Start);
        if (Array.IndexOf(positions!, 1) is not (>= 0 and var second) || Resolved(value.Children[second]) is not { Kind: not GesDocumentNodeKind.Nothing } details) return true;
        Rule(GesSchemaRules.Failure(type, tag.Name, true), details.Start);
        Under("details", () => Type(type.Details![0], details));
        return true;
    }

    // Gives a bare name its value.
    private void Name(GesDocumentNode name, GesDocumentNode given)
    {
        var names = _names ??= new();
        (_named ??= new()).Add((name, names.TryGetValue(name, out var replaced) ? replaced : null));
        names[name] = given;
    }

    // Takes back the values given since the mark, latest first.
    private void RevertNames(int mark)
    {
        if (_named is null) return;
        for (var index = _named.Count - 1; index >= mark; index--)
        {
            var (name, replaced) = _named[index];
            if (replaced is null) _names!.Remove(name);
            else _names![name] = replaced;
        }

        _named.RemoveRange(mark, _named.Count - mark);
    }

    // The error plain reading reports for a bare name.
    private Failure Pending(GesDocumentNode name) => Fail(name.Pending!.Code, name.Pending.Start);

    // A union that chose an alternative for a value at its exact path.
    private readonly record struct Made(string Position, GesResolvedType[] Alternatives, GesResolvedType Alternative, Key Key);

    // Repeats the choices of the unions inside a cached alternative.
    private void Repeat(Key key)
    {
        if (_made?.TryGetValue(key, out var made) != true) return;
        foreach (var union in made!)
        {
            Choose((union.Position, union.Alternatives), union.Alternative);
            Repeat(union.Key);
        }
    }

    private void Choose((string Position, GesResolvedType[] Alternatives) union, GesResolvedType alternative)
    {
        var chosen = _chosen ??= new();
        (_choices ??= new()).Add((union, chosen.TryGetValue(union, out var replaced) ? replaced : null));
        chosen[union] = alternative;
    }

    // Takes back the choices made since the mark, latest first.
    private void Revert(int mark)
    {
        if (_choices is null) return;
        for (var index = _choices.Count - 1; index >= mark; index--)
        {
            var (union, replaced) = _choices[index];
            if (replaced is null) _chosen!.Remove(union);
            else _chosen![union] = replaced;
        }

        _choices.RemoveRange(mark, _choices.Count - mark);
    }

    private void Type(GesResolvedType type, GesDocumentNode value)
    {
        if (type.Kind == GesSchemaTypeKind.Dependent)
        {
            Dependent(type, value);
            return;
        }

        if (value.Kind == GesDocumentNodeKind.Block)
        {
            Spelled(type, value);
            return;
        }

        if (value.Kind == GesDocumentNodeKind.Name)
        {
            Bare(type, value);
            return;
        }

        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean: Require(value, value.Kind == GesDocumentNodeKind.Boolean); break;
            case GesSchemaTypeKind.Number:
            case GesSchemaTypeKind.Percentage:
            case GesSchemaTypeKind.Quantity: Number(type, value); break;
            case GesSchemaTypeKind.Point: Spatial(type, value, GesDocumentNodeKind.Point); break;
            case GesSchemaTypeKind.Vector: Spatial(type, value, GesDocumentNodeKind.Vector); break;
            case GesSchemaTypeKind.Box: Box(type, value); break;
            case GesSchemaTypeKind.Disc: Disc(type, value); break;
            case GesSchemaTypeKind.Poly:
                // A document has no geometry literal: a Poly is the List of its points.
                Require(value, value.Kind == GesDocumentNodeKind.List);
                Rule(GesSchemaRules.Count(type, value.Children.Length), value.Start);
                for (var index = 0; index < value.Children.Length; index++)
                {
                    var point = value.Children[index];
                    Under("[]", () => Spatial(type, Resolved(point), GesDocumentNodeKind.Point), index);
                }
                break;
            case GesSchemaTypeKind.Tag:
                Require(value, value.Kind == GesDocumentNodeKind.Tag);
                Rule(GesSchemaRules.Tag(type, value.Name), value.Start);
                if (type.Anchor != GesSchemaAnchorKind.None) Anchored(type, value, value.Name);
                break;
            case GesSchemaTypeKind.Text:
                Require(value, value.Kind == GesDocumentNodeKind.Text);
                Rule(GesSchemaRules.Utf8(type, value.Name), value.Start);
                if (type.Anchor != GesSchemaAnchorKind.None) Anchored(type, value, value.Name);
                break;
            case GesSchemaTypeKind.Bytes:
                Require(value, value.Kind == GesDocumentNodeKind.Bytes);
                Rule(GesSchemaRules.Count(type, value.Bytes.Length), value.Start);
                break;
            case GesSchemaTypeKind.List:
                Require(value, value.Kind == GesDocumentNodeKind.List);
                var reached = type.Recursion is { } recursion && _levels!.TryGetValue(recursion, out var level) ? level : 0;
                if (GesSchemaRules.List(type, value.Children.Length, reached, _filled?.Contains(type) == true) is { } failure)
                    throw Fail(failure, value.Start, detail: failure == GesSchemaRules.TooDeep ? $"deeper than depth {type.Depth}" : "");
                if (type.Anchor == GesSchemaAnchorKind.Covering && type.EntryList is null) Covering(type, value, type.Element!);
                else if (type.Element is { } element)
                {
                    for (var index = 0; index < value.Children.Length; index++)
                    {
                        var item = value.Children[index];
                        Under("[]", () => Union(element, item), index);
                    }
                }

                if (type.EntryList is not null) Collect(type, value);
                break;
            case GesSchemaTypeKind.Reference:
                Reference(type, value);
                break;
            case GesSchemaTypeKind.Handle:
                Require(value, value.Kind == GesDocumentNodeKind.Handle);
                HandleRule(type.Handle!, type.Versioned, GesHandle.Parse(value.Name), value.Start);
                if (type.Within is not null && (type.When.Length == 0 || !_frame!.Foreign)) Collect(type, value);
                break;
            case GesSchemaTypeKind.Map when type.Handle is { } key:
                HandleMap(type, key, value);
                break;
            case GesSchemaTypeKind.Map:
                Require(value, value.Kind == GesDocumentNodeKind.Map);
                // Free data takes no bare names.
                NoNames(value);
                break;
            case GesSchemaTypeKind.Flags:
                // Each key names a member and each value is a Boolean.
                Require(value, value.Kind == GesDocumentNodeKind.Map);
                for (var index = 0; index < value.Labels.Length; index++)
                {
                    if (Array.IndexOf(type.Tags!, value.Labels[index]) < 0) throw Fail(FieldType, value.KeyOffsets[index]);
                    Require(value.Children[index], Resolved(value.Children[index]).Kind == GesDocumentNodeKind.Boolean);
                }

                break;
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal): Temporal(type, value); break;
            case GesSchemaTypeKind.Range: Require(value, IsForm(value, "range")); break;
            case GesSchemaTypeKind.Series: Require(value, IsForm(value, "series")); break;
            case GesSchemaTypeKind.Dice:
                Require(value, value.Kind == GesDocumentNodeKind.Dice);
                Rule(GesSchemaRules.Count(type, value.Rolls.Length), value.Start);
                foreach (var roll in value.Rolls) Rule(GesSchemaRules.Numeric(type.Constraints, _parameters, true, roll, roll), value.Start);
                break;
            case GesSchemaTypeKind.Message: Require(value, value.Kind == GesDocumentNodeKind.Message || IsForm(value, "message")); break;
            case GesSchemaTypeKind.Handler when type.Anchor == GesSchemaAnchorKind.Handler:
                Require(value, value.Kind == GesDocumentNodeKind.Handler);
                HandlerIn(type, value);
                break;
            case GesSchemaTypeKind.Handler: Require(value, value.Kind == GesDocumentNodeKind.Handler || IsForm(value, "handler")); break;
            case GesSchemaTypeKind.Type:
                Require(value, value.Kind == GesDocumentNodeKind.TypeValue);
                TypeValue(type, value, value.Name);
                break;
            case GesSchemaTypeKind.HandlerSet: Require(value, value.Kind == GesDocumentNodeKind.HandlerSet || IsForm(value, "handlerSet")); break;
            // Only a failure, which its union has checked before, is one.
            case GesSchemaTypeKind.Failure: Require(value, false); break;
            default: Require(value, value.Kind == GesDocumentNodeKind.Nothing); break;
        }
    }

    // A bare name, which only a type that names something reads: a type, a message set, a signature, or a Text or Tag with an
    // anchor.
    private void Bare(GesResolvedType type, GesDocumentNode name)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Type when name.NameForm == GesDocumentNameForm.Type:
                TypeValue(type, name, name.Name);
                Name(name, GesDocumentNode.TypeValue(name.Name));
                break;
            case GesSchemaTypeKind.HandlerSet when name.NameForm == GesDocumentNameForm.Word:
                if (name.Name.IndexOf('.') >= 0 || _scope.MessageNamed(name.Name) is not { } set)
                    throw Fail(UnknownName, name.Start, detail: $"the set declares no message set '{name.Name}'");
                if (set.Kind != GesSchemaKind.Messages) throw Fail(FieldType, name.Start, detail: $"'{name.Name}' is a message, not a message set");
                var handlers = new GesDocumentNode[set.Members.Length];
                for (var index = 0; index < handlers.Length; index++)
                {
                    var member = set.Members[index];
                    handlers[index] = GesDocumentNode.Handler(member.Name, Array.ConvertAll(member.Fields, field => field.Unlabeled ? "_" : field.Name));
                }

                Name(name, GesDocumentNode.HandlerSet(handlers));
                break;
            case GesSchemaTypeKind.Handler when name.NameForm == GesDocumentNameForm.Signature:
                var handler = GesDocumentNode.Handler(name.Name, name.Labels);
                handler.Start = name.Start;
                Name(name, handler);
                if (type.Anchor == GesSchemaAnchorKind.Handler) HandlerIn(type, handler);
                break;
            case GesSchemaTypeKind.Text when name.NameForm == GesDocumentNameForm.Word && type.TakesName:
                Rule(GesSchemaRules.Utf8(type, name.Name), name.Start);
                var text = GesDocumentNode.Text(name.Name);
                text.Start = name.Start;
                Name(name, text);
                Anchored(type, name, name.Name);
                break;
            // A lone word is a leaf block of a schema with a block form (specs/Schemas.md#block-forms).
            case GesSchemaTypeKind.Reference when name.NameForm == GesDocumentNameForm.Word && type.Reference?.HeadWords is not null:
                Spelled(type, name);
                break;
            case GesSchemaTypeKind.Tag when name.NameForm == GesDocumentNameForm.Word && type.TakesName:
                // A declared name written bare, `showHistory` for `#showHistory`.
                if (name.Name.IndexOf('.') >= 0) throw Fail(FieldType, name.Start, detail: $"'{name.Name}' is no tag name");
                Rule(GesSchemaRules.Tag(type, name.Name), name.Start);
                var tag = GesDocumentNode.Tag(name.Name);
                tag.Start = name.Start;
                Name(name, tag);
                Anchored(type, name, name.Name);
                break;
            default:
                throw Pending(name);
        }
    }

    // A block or a lone word where a schema with a block form is expected stands for the record it spells, which the check
    // gives it as its value and checks; anywhere else it keeps the error plain reading reports.
    private void Spelled(GesResolvedType type, GesDocumentNode node)
    {
        if (type.Kind != GesSchemaTypeKind.Reference || type.Reference!.HeadWords is null) throw Pending(node);
        var schema = type.Reference;
        var records = _spelled ??= new();
        if (!records.TryGetValue((node, schema), out var record))
        {
            var spelled = GesSchemaBlocks.Record(node, schema);
            if (spelled.Record is null) throw Fail(spelled.Code, spelled.Offset, detail: spelled.Detail);
            records[(node, schema)] = record = spelled.Record;
        }

        Name(node, record);
        // A block the field of a record holds directly may have taken a label meant for that record, decided at each check.
        var block = node.Kind == GesDocumentNodeKind.Block ? node : null;
        Fields(record, schema, node.Start, block, block is not null && _frame is { } frame && frame.CurrentStart == node.Start ? frame.Schema : null);
    }

    // A type value of a `:Type` field: a name the set declares, of the kind the field's bound takes.
    private void TypeValue(GesResolvedType type, GesDocumentNode value, string text)
    {
        if (TypeValueFailure(type, _scope, text, out var detail) is { } code) throw Fail(code, value.Start, detail: detail);
    }

    // Why a type value does not fit a `:Type` field: UnknownName for a name the set does not declare, FieldType for a type of
    // another kind than the bound takes; null when it fits. Script-written values are checked the same way.
    internal static string? TypeValueFailure(GesResolvedType type, GesFileScope scope, string text, out string detail)
    {
        detail = "";
        return GesTypeReferenceText.Parse(text) is { } reference ? TypeValueFailure(type, scope, reference, out detail) : FieldType;
    }

    private static string? TypeValueFailure(GesResolvedType type, GesFileScope scope, GesTypeReferenceParts reference, out string detail)
    {
        detail = "";
        switch (reference.Category)
        {
            case GesTypeReferenceCategory.Handle:
                if (scope.HandleNamed(reference.Name) is not { } handle)
                {
                    detail = $"the set declares no handle type '@{reference.Name}'";
                    return UnknownName;
                }

                GesResolvedDeclaration? projection = null;
                if (reference.Projection is { } projectionName && (projection = scope.SchemaNamed(projectionName)) is null)
                {
                    detail = $"the set declares no projection ':{projectionName}'";
                    return UnknownName;
                }

                var fits = type.Bound is GesSchemaTypeBound.Any or GesSchemaTypeBound.Handle && (type.BoundHandle is null || type.BoundHandle == handle)
                    && (type.Bound == GesSchemaTypeBound.Any || handle.State is not null)
                    && (projection is null || handle.State is { } state && projection.IsProjection && projection.Narrows(state));
                return fits ? null : FieldType;
            case GesTypeReferenceCategory.List:
                // A List type is no named type and no schema: only a plain `:Type` takes it, and its element is a type value of any
                // kind.
                return type.Bound != GesSchemaTypeBound.Any ? FieldType : TypeValueFailure(AnyType, scope, reference.Element!.Value, out detail);
            case GesTypeReferenceCategory.Custom:
                // Schemas, named types and tag sets share the data namespace; `:Type named` takes only named types and tag sets,
                // `:Type of :Name` only that one.
                if (scope.NamedType(reference.Name) is not null || scope.TagSetNamed(reference.Name) is not null)
                    return type.Bound == GesSchemaTypeBound.Any || type.Bound == GesSchemaTypeBound.Named && (type.BoundNamed.Length == 0 || type.BoundNamed == reference.Name)
                        ? null
                        : FieldType;
                if (scope.SchemaNamed(reference.Name) is not { } schema)
                {
                    detail = $"the set declares no schema or type ':{reference.Name}'";
                    return UnknownName;
                }

                return type.Bound is GesSchemaTypeBound.Handle or GesSchemaTypeBound.Named || type.BoundHandle is not null
                    || type.BoundSchema is { } bound && schema != bound && !schema.Narrows(bound)
                    ? FieldType
                    : null;
            default:
                return type.Bound != GesSchemaTypeBound.Any ? FieldType : null;
        }
    }

    // A plain `:Type` field, against which the element of a List type is checked.
    private static readonly GesResolvedType AnyType = new() { Kind = GesSchemaTypeKind.Type };

    // A value no type reads, whose bare names keep the errors plain reading reports.
    private void NoNames(GesDocumentNode value)
    {
        if (value.Kind is GesDocumentNodeKind.Name or GesDocumentNodeKind.Block) throw Pending(value);
        foreach (var child in value.Children) NoNames(child);
    }

    private void Reference(GesResolvedType type, GesDocumentNode value)
    {
        var fields = value;
        if (IsForm(value, "record"))
        {
            // Labels may come in any order.
            var positions = GesLiteralForms.Positions("record", value.Labels);
            Require(value, positions is not null);
            var name = Resolved(value.Children[Array.IndexOf(positions!, 0)]);
            Require(value, name.Kind == GesDocumentNodeKind.Text && name.Name == type.ReferenceName);
            fields = value.Children[Array.IndexOf(positions!, 1)];
        }

        fields = Resolved(fields);
        Require(value, fields.Kind == GesDocumentNodeKind.Map);
        Fields(fields, type.Reference!, value.Start);
    }

    // A handle Map: handle keys of the key type, within the maximum count, and values of the element union.
    private void HandleMap(GesResolvedType type, GesResolvedHandle key, GesDocumentNode value)
    {
        Require(value, value.Kind == GesDocumentNodeKind.Map);
        Rule(GesSchemaRules.Count(type, value.Labels.Length), value.Start);
        for (var index = 0; index < value.Labels.Length; index++)
        {
            var offset = value.KeyOffsets.Length > index ? value.KeyOffsets[index] : value.Start;
            if (!value.IsHandleKey(index)) throw Fail(FieldType, offset);
            var label = value.Labels[index];
            var child = value.Children[index];
            Under("[]", () =>
            {
                Under("key", () => HandleRule(key, false, GesHandle.Parse(label), offset));
                Under("value", () => Union(type.Element!, child));
            }, index, GesHandle.Parse(label).ToString());
        }
    }

    private void Number(GesResolvedType type, GesDocumentNode value)
    {
        Require(value, value.Kind == GesDocumentNodeKind.Number);
        var number = value.Number;
        Rule(GesSchemaRules.Number(type, _parameters, number.Kind == GesNumberLiteralKind.Percentage, number.Unit, number.Kind == GesNumberLiteralKind.Integer, number.IntegerValue, number.FloatValue), value.Start);
    }

    // A document has no geometry literal: a Box is the Map of its corners, as Points, or a Record "Box" of them.
    private void Box(GesResolvedType type, GesDocumentNode value)
    {
        var fields = value;
        if (IsForm(value, "record"))
        {
            var positions = GesLiteralForms.Positions("record", value.Labels);
            Require(value, positions is not null);
            var name = Resolved(value.Children[Array.IndexOf(positions!, 0)]);
            Require(value, name.Kind == GesDocumentNodeKind.Text && name.Name == "Box");
            fields = value.Children[Array.IndexOf(positions!, 1)];
        }

        fields = Resolved(fields);
        Require(value, fields.Kind == GesDocumentNodeKind.Map);
        var seen = 0;
        for (var index = 0; index < fields.Labels.Length; index++)
        {
            var corner = fields.Labels[index] switch { "lower" => 1, "upper" => 2, _ => 0 };
            if (corner == 0) throw Fail(UnknownField, fields.KeyOffsets[index], Join(_path, fields.Labels[index]));
            seen |= corner;
            Under(fields.Labels[index], () => Spatial(type, Resolved(fields.Children[index]), GesDocumentNodeKind.Point));
        }

        if (seen != 3) throw Fail(MissingField, value.Start);
    }

    // A Disc is the Map of its centre, a Point, and its radius, a number of the unit, or a Record "Disc" of them.
    private void Disc(GesResolvedType type, GesDocumentNode value)
    {
        var fields = value;
        if (IsForm(value, "record"))
        {
            var positions = GesLiteralForms.Positions("record", value.Labels);
            Require(value, positions is not null);
            var name = Resolved(value.Children[Array.IndexOf(positions!, 0)]);
            Require(value, name.Kind == GesDocumentNodeKind.Text && name.Name == "Disc");
            fields = value.Children[Array.IndexOf(positions!, 1)];
        }

        fields = Resolved(fields);
        Require(value, fields.Kind == GesDocumentNodeKind.Map);
        var seen = 0;
        for (var index = 0; index < fields.Labels.Length; index++)
        {
            var part = fields.Labels[index] switch { "center" => 1, "radius" => 2, _ => 0 };
            if (part == 0) throw Fail(UnknownField, fields.KeyOffsets[index], Join(_path, fields.Labels[index]));
            seen |= part;
            var child = Resolved(fields.Children[index]);
            if (part == 1) Under("center", () => Spatial(type, child, GesDocumentNodeKind.Point));
            else Under("radius", () => Radius(type, child));
        }

        if (seen != 3) throw Fail(MissingField, value.Start);
    }

    // A radius of the Disc's unit, whose magnitude lies within the block's radius, as a disc takes the magnitude, or zero when
    // the block leaves it out.
    private void Radius(GesResolvedType type, GesDocumentNode value)
    {
        Require(value, value.Kind == GesDocumentNodeKind.Number);
        var number = value.Number;
        Rule(GesSchemaRules.Radius(type, _parameters, number.Kind == GesNumberLiteralKind.Percentage, number.Unit, number.Kind == GesNumberLiteralKind.Integer, number.IntegerValue, number.FloatValue), value.Start);
    }

    private void Spatial(GesResolvedType type, GesDocumentNode value, GesDocumentNodeKind kind)
    {
        Require(value, value.Kind == kind && value.Unit == type.Unit);
        Rule(GesSchemaRules.Spatial(type, _parameters, value.X, value.Y, value.Z), value.Start);
    }

    private void Rule(string? failure, int start)
    {
        if (failure is not null) throw Fail(failure, start);
    }

    // A handle of the declared type; the message of an id of several values in another spelling names the right one.
    private void HandleRule(GesResolvedHandle type, bool versioned, GesHandle handle, int start)
    {
        if (GesSchemaRules.Handle(type, _parameters, versioned, handle) is { } failure) throw Fail(failure, start, detail: GesSchemaRules.IdSpelling(type, handle));
    }

    // A form counts as the value it constructs; these five the check accepts by their type.
    private GesDocumentNode Resolved(GesDocumentNode value)
    {
        if (value.Kind != GesDocumentNodeKind.Form || value.Name is "record" or "range" or "series" or "message" or "handler") return value;
        var known = _resolved ??= new();
        if (!known.TryGetValue(value, out var resolved)) known[value] = resolved = GesDocumentReading.Resolve(value);
        return resolved;
    }

    // A date and time value: its quoted ISO text in a form of the type, or its explicit form, whose resolved node holds the
    // canonical text; then the range of `between` or the parts of the Duration's form (specs/Documents.md#type-directed-values).
    private void Temporal(GesResolvedType type, GesDocumentNode value)
    {
        string text;
        if (value.Kind == GesDocumentNodeKind.Text) text = value.Name;
        else if (IsForm(value, GesLiteralForms.FormName(type.Kind.ToString())) && value.Children is [{ Kind: GesDocumentNodeKind.Text } iso]) text = iso.Name;
        else
        {
            Require(value, false);
            return;
        }

        if (type.Kind == GesSchemaTypeKind.Duration)
        {
            if (!GesTemporalText.ReadDuration(text, out var months, out var days, out var milliseconds))
                throw Fail(GesDocumentDiagnostic.InvalidLiteral, value.Start, detail: $"'{text}' is no Duration");
            Rule(GesSchemaRules.Duration(type, months, days, milliseconds), value.Start);
            return;
        }

        if (GesSchemaTemporal.Read(type.Kind, text) is not { } count)
            throw Fail(GesDocumentDiagnostic.InvalidLiteral, value.Start, detail: $"'{text}' is no {type.Kind}");
        Rule(GesSchemaRules.Temporal(type, count), value.Start);
    }

    private static bool IsForm(GesDocumentNode value, string name) => value.Kind == GesDocumentNodeKind.Form && value.Name == name;

    private void Require(GesDocumentNode value, bool holds)
    {
        if (holds) return;
        throw value.Kind is GesDocumentNodeKind.Name or GesDocumentNodeKind.Block ? Pending(value) : Fail(FieldType, value.Start);
    }
}
