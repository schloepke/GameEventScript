// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// Checks a read document against a schema on the document's nodes, so errors keep their positions. It needs no VM. Each check answers
// whether the value holds and leaves the reason in `_failure` when it does not: most failures only rule out an alternative of a union,
// so they are no exceptions, and their paths and texts are written only for the one that is reported.
internal sealed partial class GesSchemaDocumentCheck
{
    internal const string MissingField = GesSchemaRules.MissingField;
    internal const string UnknownField = GesSchemaRules.UnknownField;
    internal const string FieldType = GesSchemaRules.FieldType;
    internal const string OutOfRange = GesSchemaRules.OutOfRange;
    internal const string UnknownName = GesSchemaRules.UnknownName;

    // What a value breaks beyond its code, kept as its parts, because most failures only rule out an alternative of a union and are
    // never reported: text, or a format and its arguments.
    internal readonly struct FailureDetail
    {
        private readonly string? _format;
        private readonly object?[]? _arguments;
        private readonly object? _only;

        private FailureDetail(string format, object? only, object?[]? arguments)
        {
            _format = format;
            _only = only;
            _arguments = arguments;
        }

        public static implicit operator FailureDetail(string text) => new(text, null, null);

        internal static FailureDetail Of(string format, object argument) => new(format, argument, null);

        internal static FailureDetail Of(string format, params object?[] arguments) => new(format, null, arguments);

        public override string ToString() => _format is null ? "" : _only is not null ? string.Format(_format, _only) : _arguments is not null ? string.Format(_format, _arguments) : _format;
    }

    private sealed class Failure(string code, int offset, GesUnionChoices place, string? field, FailureDetail detail)
    {
        internal string Code { get; } = code;

        // What the value breaks beyond its code, such as `deeper than depth 3`; empty for most codes.
        internal FailureDetail Detail { get; } = detail;

        internal int Offset { get; } = offset;

        // The place of the value that fails, or of the record whose `Field` does.
        internal GesUnionChoices Place { get; } = place;

        internal string? Field { get; } = field;

        // The value path of the field that fails, as the value path and generated code name it, such as `units[].name`.
        internal string Path => Place.Path(Field);

        // The offset of the block a label was read into, whose location the detail names; -1 for other failures.
        internal int Within { get; init; } = -1;
    }

    // One step from the root to the value being checked: a field or named part, a List element or a handle Map entry. The node of its
    // place is made only when a union chooses, a check fails or a clause stays there.
    private struct Step
    {
        internal string? Name;
        internal int Index;
        internal GesHandle? Key;
        internal GesUnionChoices? Place;
    }

    // What an alternative of a union answered for a value: why it does not hold, or what it chose, which a cached answer repeats: the
    // unions directly inside it, whose own answers hold the deeper ones, so nesting stores every choice once; the names it gave a
    // value; and the failures and clauses that are judged later. A value's place follows from the document alone, so a repeated choice
    // keeps its recorded one.
    private class Answer
    {
        internal Failure? Failure;
        internal Made[]? Made;
        internal (GesDocumentNode Name, GesDocumentNode Value)[]? Names;
        internal Failure[]? Later;
        internal EntryClause[]? EntryClauses;

        // Whether it holds only if something unknown does.
        internal bool IsUnsure => this is UnsureAnswer;
    }

    // A class instead of a field, which would make every answer larger.
    private sealed class UnsureAnswer : Answer;

    private readonly GesSchemaParameters? _parameters;

    // What each alternative of a union answered and what each form constructed, so nested unions stay linear. These and the
    // collections below are created for their first item: a store is read with one check per entry, which needs few of them.
    private Dictionary<Key, Answer>? _answers;
    private Dictionary<GesDocumentNode, GesDocumentNode>? _resolved;

    // Every choice in the order it was made, with the alternative it replaced, so that an alternative that fails takes back
    // the choices of the unions inside it.
    private List<(GesUnionChoices.Choice Union, GesResolvedType? Replaced)>? _choices;

    // The unions directly inside the alternatives being checked, until their alternative answers.
    private List<Made>? _direct;

    // The fixed List types of fields whose default fills them, which may be shorter.
    private HashSet<GesResolvedType>? _filled;

    // How many records of each schema enclose the value being checked, which a recursive List counts against its depth.
    private Dictionary<GesResolvedDeclaration, int>? _levels;

    // The value each bare name takes, with the values it replaced in the order they were given, so that an alternative that
    // fails takes them back.
    private Dictionary<GesDocumentNode, GesDocumentNode>? _names;
    private List<(GesDocumentNode Name, GesDocumentNode? Replaced)>? _named;

    // The record Map each block or lone word spells for a schema.
    private Dictionary<(GesDocumentNode Node, GesResolvedDeclaration Schema), GesDocumentNode>? _spelled;

    // The unchecked entries of a root list that spell no record for their schema, which a lookup leaves as they stand.
    private HashSet<(GesDocumentNode Node, GesResolvedDeclaration Schema)>? _unspelled;

    // Why the last check that answered false did.
    private Failure? _failure;

    // The steps to the value being checked; the first one is the root.
    private Step[] _steps = new Step[16];
    private int _depth;

    // A file of the set, through which the check looks up the names the set declares.
    private readonly GesFileScope _scope;

    private readonly SchemaFacts _facts;

    private GesSchemaDocumentCheck(GesSchemaParameters? parameters, GesFileScope scope, SchemaFacts facts)
    {
        _parameters = parameters;
        _scope = scope;
        _facts = facts;
    }

    internal static void Check(GesDocumentLines lines, GesDocumentNode root, GesResolvedDeclaration schema, GesSchemaParameters? parameters)
    {
        if (Run(root, schema, parameters, 0, out _, out _) is not { } failure) return;
        var (line, column) = lines.Location(failure.Offset);
        throw new GesSchemaException(failure.Code, "", line, column, Message(failure.Code, line, column, Explain(lines, failure)));
    }

    internal static string Message(string code, int line, int column, string detail)
        => $"The document breaks its schema ({code}) at line {line}, column {column}{(detail.Length > 0 ? ": " : "")}{detail}.";

    // The first error of a document against its schema, with its position and field path, or null.
    internal static GesDocumentException? Failing(GesDocumentLines lines, GesDocumentNode root, GesResolvedDeclaration schema, GesSchemaParameters? parameters)
        => Failing(lines, root, schema, parameters, out _);

    // The first error, or null with the alternative that held for each union of several, null without one. A missing field of the root is
    // reported at rootStart: the start of the text for a document, the entry's value for a store entry.
    internal static GesDocumentException? Failing(
        GesDocumentLines lines,
        GesDocumentNode root,
        GesResolvedDeclaration schema,
        GesSchemaParameters? parameters,
        out GesUnionChoices? chosen,
        int rootStart = 0)
        => Failing(lines, root, schema, parameters, out chosen, out _, rootStart);

    // As above, with the check of the names that other entries declare, which `CheckEntries` compares once those entries are
    // checked; null when the document holds none. A caller that checks many documents passes the same facts.
    internal static GesDocumentException? Failing(
        GesDocumentLines lines,
        GesDocumentNode root,
        GesResolvedDeclaration schema,
        GesSchemaParameters? parameters,
        out GesUnionChoices? chosen,
        out GesSchemaDocumentCheck? entries,
        int rootStart = 0,
        SchemaFacts? facts = null)
        => Run(root, schema, parameters, rootStart, out chosen, out entries, facts) is { } failure ? Error(lines, failure) : null;

    private static GesDocumentException Error(GesDocumentLines lines, Failure failure) => Error(lines, failure.Code, failure.Offset, failure.Path, Explain(lines, failure));

    internal static GesDocumentException Error(GesDocumentLines lines, string code, int offset, string path, string detail)
    {
        var (line, column) = lines.Location(offset);
        if (detail.Length == 0) return new GesDocumentException(code, line, column, path: path);
        var field = path.Length == 0 ? "" : $", field '{path}'";
        return new GesDocumentException(code, line, column, path: path, message: $"Invalid GES document ({code}) at line {line}, column {column}{field}: {detail}.");
    }

    // The detail of a failure, with the location of the block a label was read into.
    private static string Explain(GesDocumentLines lines, Failure failure)
    {
        if (failure.Within < 0) return failure.Detail.ToString();
        var (line, column) = lines.Location(failure.Within);
        return $"{failure.Detail} that starts at line {line}, column {column}; end the block before it or move it before the block";
    }

    // The first failure, or null with the alternative that held for each union of several.
    private static Failure? Run(
        GesDocumentNode root,
        GesResolvedDeclaration schema,
        GesSchemaParameters? parameters,
        int rootStart,
        out GesUnionChoices? chosen,
        out GesSchemaDocumentCheck? entries,
        SchemaFacts? facts = null)
    {
        entries = null;
        if (parameters is not null) GesSchemaBinder.CheckParameters(schema, parameters);
        var check = new GesSchemaDocumentCheck(parameters, schema.Scope, facts ?? new SchemaFacts());
        var holds = check.Fields(root, schema, rootStart);
        chosen = check._steps[0].Place;
        if (!holds) return check._failure;
        // Each bare name takes the value the check gave it (specs/Documents.md#type-directed-names).
        if (check._names is not null)
            foreach (var name in check._names) name.Key.Resolved = name.Value;
        if (check._entryClauses is { Count: > 0 }) entries = check;
        return null;
    }

    // A failure of the value being checked, or of a field of it.
    private Failure Broken(string code, int offset, string? field = null, FailureDetail detail = default) => new(code, offset, Here(), field, detail);

    private bool Fail(string code, int offset, string? field = null, FailureDetail detail = default) => Fail(Broken(code, offset, field, detail));

    private bool Fail(Failure failure)
    {
        _failure = failure;
        return false;
    }

    // Goes on to a value inside the one being checked; `Leave` comes back from it.
    private void Enter(string name) => Push(new Step { Name = name });

    private void Enter(int index) => Push(new Step { Index = index });

    private void Enter(GesHandle key) => Push(new Step { Key = key });

    private void Push(Step step)
    {
        if (++_depth == _steps.Length) Array.Resize(ref _steps, 2 * _depth);
        _steps[_depth] = step;
    }

    private void Leave() => _depth--;

    // The place of the value being checked, and of one that encloses it.
    private GesUnionChoices Here() => PlaceAt(_depth);

    private GesUnionChoices PlaceAt(int depth)
    {
        if (_steps[depth].Place is { } known) return known;
        if (depth == 0) return _steps[0].Place = new GesUnionChoices();
        var outer = PlaceAt(depth - 1);
        ref var step = ref _steps[depth];
        return step.Place = step.Name is { } name ? outer.Field(name) : step.Key is { } key ? outer.Entry(key.ToString()) : outer.Element(step.Index);
    }

    // A missing field is reported where the value that lacks it starts. `block` is the block that spells the record, and
    // `enclosing` the schema of the record whose field holds that block directly, or null when a List, a body or another
    // value holds it.
    private bool Fields(GesDocumentNode map, GesResolvedDeclaration schema, int start, GesDocumentNode? block = null, GesResolvedDeclaration? enclosing = null)
    {
        var levels = _levels ??= new();
        levels.TryGetValue(schema, out var level);
        levels[schema] = level + 1;
        var outer = _frame;
        _frame = new Frame(map, schema, outer, _depth, Ordered(map, schema));
        var holds = CheckEntries(map, schema, start, _frame, block, enclosing);
        _frame = outer;
        if (level == 0) levels.Remove(schema);
        else levels[schema] = level;
        return holds;
    }

    // Checks the entries of a record: in document order, except that a field the record's own dependent fields name is checked
    // before them (specs/Schemas.md#dependent-fields).
    private bool CheckEntries(GesDocumentNode map, GesResolvedDeclaration schema, int start, Frame frame, GesDocumentNode? block, GesResolvedDeclaration? enclosing)
    {
        for (; frame.Checked < map.Labels.Length; frame.Checked++)
        {
            var index = frame.Entry(frame.Checked);
            var value = map.Children[index];
            if (GesSchemaRules.Field(schema.Fields, map.Labels[index]) is not { } field)
            {
                if (IsDoubtful(map, index) ? Unsure() : Unknown(map, index, block, enclosing) || Past(value)) continue;
                return false;
            }

            frame.Current = field;
            frame.CurrentValue = value;
            frame.CurrentStart = value.Start;
            Enter(field.Name);
            var holds = Union(field, value) && (!field.IsRootList || Resolved(value).Kind != GesDocumentNodeKind.List || Names(field, value));
            Leave();
            if (!holds && !Past(value)) return false;
            if (IsUnknown(value)) (frame.Selected ??= new(StringComparer.Ordinal))[field.Name] = Failed;
        }

        foreach (var field in schema.Fields)
        {
            bool holds;
            if (frame.Value(field.Name) is not { } value)
            {
                var required = GesSchemaRules.Required(field);
                if (IsBroken(map) || InBlock(map, field.Name)) holds = !required || Unsure();
                else holds = required ? Fail(MissingField, start, field.Name) : First(field, start);
            }
            else
            {
                holds = !ReadsAbsence(field.Alternatives) || Given(value).Kind != GesDocumentNodeKind.Nothing || First(field, value.Start);
            }

            if (!holds && !Past(null)) return false;
        }

        // What could not be read may not fit.
        return !IsBroken(map) || Unsure();
    }

    private static bool ReadsAbsence(GesResolvedType[] alternatives)
    {
        foreach (var type in alternatives)
            if (type.ReadsAbsence) return true;
        return false;
    }

    // A label that names no field. A label a block took after a comma may have been meant for the record that holds the
    // block, so when that record declares the label, the detail says where the block starts (specs/Schemas.md#block-documents).
    private bool Unknown(GesDocumentNode map, int index, GesDocumentNode? block, GesResolvedDeclaration? enclosing)
    {
        var label = map.Labels[index];
        var offset = map.KeyOffsets[index];
        if (block is null || enclosing is null || GesSchemaRules.Field(enclosing.Fields, label) is null || offset <= (block.Positional?.Start ?? block.KeyOffsets[0]))
            return Fail(UnknownField, offset, label);
        return Fail(new Failure(UnknownField, offset, Here(), label, FailureDetail.Of("'{0}' was read as a part of the block '{1}'", label, block.Name))
        {
            Within = block.Start
        });
    }

    private bool Union(GesResolvedField field, GesDocumentNode value)
    {
        if (IsUnknown(value)) return Unsure();
        if (TakesFailure(field.Alternatives, value, out var holds)) return holds;
        value = Resolved(value);
        if (field.Marker == GesSchemaFieldMarker.Optional && value.Kind == GesDocumentNodeKind.Nothing) return true;
        // A fixed List with a literal default fills a shorter List of its field (specs/Schemas.md#fixed-lists).
        if (GesSchemaRules.Filled(field) is { } fixedList) (_filled ??= new()).Add(fixedList);
        return Union(field.Alternatives, value);
    }

    // The first alternative that holds decides; a single type reports its own error.
    private bool Union(GesResolvedType[] alternatives, GesDocumentNode value)
    {
        if (IsUnknown(value)) return Unsure();
        if (TakesFailure(alternatives, value, out var fits)) return fits;
        value = Resolved(value);
        if (IsUnknown(value)) return Unsure();
        if (alternatives.Length == 1) return Type(alternatives[0], value);

        if (!Distinct(alternatives, value)) return false;
        // A block stands only for a block-form alternative, which its head chooses; a dependent alternative may select one.
        GesResolvedType? form = null;
        if (value.Kind == GesDocumentNodeKind.Block)
        {
            form = GesSchemaBlocks.Alternative(alternatives, value.Name, out var forms);
            if (form is null && forms > 1) return Fail(UnknownName, value.Start, detail: FailureDetail.Of("no block form of the union has the head word '{0}'", value.Name));
        }

        if (_findings is not null && _trying == 0 && (form ?? Taker(alternatives, value)) is { } taker) return Take(alternatives, taker, value);
        var answers = _answers ??= new();
        _direct ??= new();
        // The alternatives that hold if something unknown does, of which the last one is kept.
        var unsure = 0;
        Made open = default;
        foreach (var alternative in alternatives)
        {
            if (value.Kind == GesDocumentNodeKind.Block && alternative != form && (form is not null || alternative.Kind != GesSchemaTypeKind.Dependent)) continue;
            var key = KeyOf(alternative, value);
            if (!answers.TryGetValue(key, out var answer)) answers[key] = answer = Try(alternative, value);
            else if (answer.Failure is null && !answer.IsUnsure) Repeat(answer);
            if (answer.Failure is not null) continue;

            var made = new Made(Here().ChoiceOf(alternatives), alternative, answer);
            if (!answer.IsUnsure) return Choose(made);
            unsure++;
            open = made;
        }

        // What holds only with an unknown part is taken when nothing else is left, and decides nothing beside another one.
        if (unsure > 0)
        {
            Unsure();
            if (unsure > 1) return true;
            Repeat(open.Answer);
            return Choose(open);
        }

        // Data deeper than a recursive List's depth is reported where the depth runs out, not as a value no alternative holds.
        foreach (var alternative in alternatives)
            if (answers.TryGetValue(KeyOf(alternative, value), out var deep) && deep.Failure is { Code: GesSchemaRules.TooDeep }) return Fail(deep.Failure);
        // The alternative that got furthest into the value reports its own error at its own position and path: one that
        // took the value's kind and failed inside it, the furthest first and, at the same place, the first written. An
        // alternative that takes no bare name got no further than one of another kind.
        Failure? furthest = null;
        foreach (var alternative in alternatives)
        {
            if (!answers.TryGetValue(KeyOf(alternative, value), out var answer) || answer.Failure is not { } failure) continue;
            if (IsRejected(failure, value)) continue;
            if (furthest is null || failure.Offset > furthest.Offset) furthest = failure;
        }

        // A bare name or block no alternative reads keeps the error plain reading reports.
        return furthest is not null ? Fail(furthest) : Mismatch(value);
    }

    private bool Choose(in Made made)
    {
        Choose(made.Union, made.Alternative);
        _direct!.Add(made);
        // The failures that choose no alternative are reported now that every union around the value has chosen.
        return _trying > 0 || _later is not { Count: > 0 } || PastLater();
    }

    // Checks a value against one alternative of a union. Where it fails the next one may hold, so the unions inside it chose nothing
    // and gave no name a value.
    private Answer Try(GesResolvedType alternative, GesDocumentNode value)
    {
        var mark = _choices?.Count ?? 0;
        var direct = _direct!.Count;
        var named = _named?.Count ?? 0;
        var later = _later?.Count ?? 0;
        var clauses = _entryClauses?.Count ?? 0;
        var unsure = _findings?.IsUnsure == true;
        if (unsure) _findings!.IsUnsure = false;
        _trying++;
        var holds = Type(alternative, value);
        var answer = holds && _findings?.IsUnsure == true ? new UnsureAnswer() : new Answer();
        if (holds)
        {
            if (_direct.Count > direct) answer.Made = _direct.GetRange(direct, _direct.Count - direct).ToArray();
            if (_named?.Count > named)
            {
                answer.Names = new (GesDocumentNode, GesDocumentNode)[_named.Count - named];
                for (var index = 0; index < answer.Names.Length; index++) answer.Names[index] = (_named[named + index].Name, _names![_named[named + index].Name]);
            }

            if (_later?.Count > later) answer.Later = _later.GetRange(later, _later.Count - later).ToArray();
            if (_entryClauses?.Count > clauses) answer.EntryClauses = _entryClauses.GetRange(clauses, _entryClauses.Count - clauses).ToArray();
        }
        else
        {
            answer.Failure = _failure;
        }

        if (answer.Failure is not null || answer.IsUnsure)
        {
            Revert(mark);
            RevertNames(named);
            _later?.RemoveRange(later, _later.Count - later);
            _entryClauses?.RemoveRange(clauses, _entryClauses.Count - clauses);
        }

        _trying--;
        if (_findings is not null) _findings.IsUnsure = unsure;
        _direct.RemoveRange(direct, _direct.Count - direct);
        return answer;
    }

    // Whether a value is a failure that the alternatives take, and whether its tag and details then hold; without a `:Failure`
    // alternative one is read as a nothing (specs/Schemas.md#failures).
    private bool TakesFailure(GesResolvedType[] alternatives, GesDocumentNode value, out bool holds)
    {
        holds = false;
        if (!IsForm(value, "failure") || GesSchemaRules.FailureType(alternatives) is not { } type) return false;
        holds = FailureHolds(alternatives, type, value);
        return true;
    }

    private bool FailureHolds(GesResolvedType[] alternatives, GesResolvedType type, GesDocumentNode value)
    {
        if (GesLiteralForms.Positions("failure", value.Labels) is not { } positions) return Mismatch(value);
        var given = value.Children[Array.IndexOf(positions, 0)];
        if (IsUnknown(given)) return Unsure();
        // `:Failure(...)` in place of the tag stays that failure.
        if (TakesFailure(alternatives, given, out var holds)) return holds;
        var tag = Resolved(given);
        if (tag.Kind != GesDocumentNodeKind.Tag) return Mismatch(tag);
        if (!Rule(GesSchemaRules.Failure(type, tag.Name, false), tag.Start)) return false;
        if (Array.IndexOf(positions, 1) is not (>= 0 and var second) || Resolved(value.Children[second]) is not { Kind: not GesDocumentNodeKind.Nothing } details) return true;
        if (IsUnknown(details)) return Unsure();
        if (!Rule(GesSchemaRules.Failure(type, tag.Name, true), details.Start)) return false;
        Enter("details");
        holds = Type(type.Details![0], details);
        Leave();
        return holds;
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

    // A union that chose an alternative for a value, with the answer that alternative gave.
    private readonly record struct Made(GesUnionChoices.Choice Union, GesResolvedType Alternative, Answer Answer);

    // Repeats what an alternative that held chose and found.
    private void Repeat(Answer answer)
    {
        RepeatChoices(answer);
        if (answer.Names is { } names)
            foreach (var (name, given) in names) Name(name, given);
        if (answer.Later is { } later) (_later ??= new()).AddRange(later);
        if (answer.EntryClauses is { } clauses) (_entryClauses ??= new()).AddRange(clauses);
    }

    private void RepeatChoices(Answer answer)
    {
        foreach (var union in answer.Made ?? [])
        {
            Choose(union.Union, union.Alternative);
            RepeatChoices(union.Answer);
        }
    }

    private void Choose(GesUnionChoices.Choice union, GesResolvedType alternative)
    {
        (_choices ??= new()).Add((union, union.Alternative));
        union.Alternative = alternative;
    }

    // Takes back the choices made since the mark, latest first.
    private void Revert(int mark)
    {
        if (_choices is null) return;
        for (var index = _choices.Count - 1; index >= mark; index--)
        {
            var (union, replaced) = _choices[index];
            union.Alternative = replaced;
        }

        _choices.RemoveRange(mark, _choices.Count - mark);
    }

    private bool Type(GesResolvedType type, GesDocumentNode value)
    {
        if (type.Kind == GesSchemaTypeKind.Dependent) return Dependent(type, value);
        if (value.Kind == GesDocumentNodeKind.Block) return Spelled(type, value);
        if (value.Kind == GesDocumentNodeKind.Name) return Bare(type, value);

        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean: return Require(value, value.Kind == GesDocumentNodeKind.Boolean);
            case GesSchemaTypeKind.Number:
            case GesSchemaTypeKind.Percentage:
            case GesSchemaTypeKind.Quantity: return Number(type, value);
            case GesSchemaTypeKind.Point: return Spatial(type, value, GesDocumentNodeKind.Point);
            case GesSchemaTypeKind.Vector: return Spatial(type, value, GesDocumentNodeKind.Vector);
            case GesSchemaTypeKind.Box: return Box(type, value);
            case GesSchemaTypeKind.Disc: return Disc(type, value);
            // A document has no geometry literal: a Poly is the List of its points.
            case GesSchemaTypeKind.Poly:
                return Require(value, value.Kind == GesDocumentNodeKind.List) && Counts(GesSchemaRules.Count(type, value.Children.Length), value) && Points(type, value);
            case GesSchemaTypeKind.Tag:
                return Require(value, value.Kind == GesDocumentNodeKind.Tag) && Rule(GesSchemaRules.Tag(type, value.Name), value.Start)
                    && (type.Anchor == GesSchemaAnchorKind.None || Anchored(type, value, value.Name));
            case GesSchemaTypeKind.Text:
                return Require(value, value.Kind == GesDocumentNodeKind.Text) && Rule(GesSchemaRules.Utf8(type, value.Name), value.Start)
                    && (type.Anchor == GesSchemaAnchorKind.None || Anchored(type, value, value.Name));
            case GesSchemaTypeKind.Bytes:
                return Require(value, value.Kind == GesDocumentNodeKind.Bytes) && Rule(GesSchemaRules.Count(type, value.Bytes.Length), value.Start);
            case GesSchemaTypeKind.List: return List(type, value);
            case GesSchemaTypeKind.Reference: return Reference(type, value);
            case GesSchemaTypeKind.Handle:
                if (!Require(value, value.Kind == GesDocumentNodeKind.Handle) || !HandleRule(type.Handle!, type.Versioned, GesHandle.Parse(value.Name), value.Start)) return false;
                if (type.Within is not null && (type.When.Length == 0 || !_frame!.Foreign)) Collect(type, value);
                return true;
            case GesSchemaTypeKind.Map when type.Handle is { } key: return HandleMap(type, key, value);
            // Free data takes no bare names.
            case GesSchemaTypeKind.Map: return Require(value, value.Kind == GesDocumentNodeKind.Map) && NoNames(value);
            case GesSchemaTypeKind.Flags: return Flags(type, value);
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal): return Temporal(type, value);
            case GesSchemaTypeKind.Range: return Require(value, IsForm(value, "range"));
            case GesSchemaTypeKind.Series: return Require(value, IsForm(value, "series"));
            case GesSchemaTypeKind.Dice:
                if (!Require(value, value.Kind == GesDocumentNodeKind.Dice) || !Rule(GesSchemaRules.Count(type, value.Rolls.Length), value.Start)) return false;
                foreach (var roll in value.Rolls)
                    if (!Rule(GesSchemaRules.Numeric(type.Constraints, _parameters, true, roll, roll), value.Start)) return false;
                return true;
            case GesSchemaTypeKind.Message: return Require(value, value.Kind == GesDocumentNodeKind.Message || IsForm(value, "message"));
            case GesSchemaTypeKind.Handler when type.Anchor == GesSchemaAnchorKind.Handler: return Require(value, value.Kind == GesDocumentNodeKind.Handler) && HandlerIn(type, value);
            case GesSchemaTypeKind.Handler: return Require(value, value.Kind == GesDocumentNodeKind.Handler || IsForm(value, "handler"));
            case GesSchemaTypeKind.Type: return Require(value, value.Kind == GesDocumentNodeKind.TypeValue) && TypeValue(type, value, value.Name);
            case GesSchemaTypeKind.HandlerSet: return Require(value, value.Kind == GesDocumentNodeKind.HandlerSet || IsForm(value, "handlerSet"));
            // Only a failure, which its union has checked before, is one.
            case GesSchemaTypeKind.Failure: return Mismatch(value);
            default: return Require(value, value.Kind == GesDocumentNodeKind.Nothing);
        }
    }

    private bool List(GesResolvedType type, GesDocumentNode value)
    {
        if (!Require(value, value.Kind == GesDocumentNodeKind.List)) return false;
        var reached = type.Recursion is { } recursion && _levels!.TryGetValue(recursion, out var level) ? level : 0;
        if (GesSchemaRules.List(type, value.Children.Length, reached, _filled?.Contains(type) == true) is { } failure)
        {
            if (failure == GesSchemaRules.TooDeep) return Fail(failure, value.Start, detail: FailureDetail.Of("deeper than depth {0}", type.Depth));
            if (!Counts(failure, value)) return false;
        }

        if (type.Anchor == GesSchemaAnchorKind.Covering && type.EntryList is null)
        {
            if (!Covering(type, value, type.Element!)) return false;
        }
        else if (type.Element is { } element)
        {
            for (var index = 0; index < value.Children.Length; index++)
                if (!Element(element, value, index)) return false;
        }

        if (type.EntryList is not null) Collect(type, value);
        return true;
    }

    // Goes on into a container with a wrong count where all errors are asked for: one that may hold more than was read has no known count.
    private bool Counts(string? failure, GesDocumentNode container)
        => failure is null || (IsBroken(container) ? Unsure() : Fail(failure, container.Start) || Past(null));

    private bool Element(GesResolvedType[] element, GesDocumentNode list, int index)
    {
        Enter(index);
        var holds = Union(element, list.Children[index]) || Past(list.Children[index]);
        Leave();
        return holds;
    }

    private bool Points(GesResolvedType type, GesDocumentNode list)
    {
        for (var index = 0; index < list.Children.Length; index++)
        {
            Enter(index);
            var holds = Corner(type, list.Children[index]) || Past(list.Children[index]);
            Leave();
            if (!holds) return false;
        }

        return true;
    }

    private bool Corner(GesResolvedType type, GesDocumentNode value)
    {
        value = Resolved(value);
        return IsUnknown(value) ? Unsure() : Spatial(type, value, GesDocumentNodeKind.Point);
    }

    // Each key names a member and each value is a Boolean.
    private bool Flags(GesResolvedType type, GesDocumentNode value)
    {
        if (!Require(value, value.Kind == GesDocumentNodeKind.Map)) return false;
        for (var index = 0; index < value.Labels.Length; index++)
        {
            var child = value.Children[index];
            var flag = Resolved(child);
            var holds = Array.IndexOf(type.Tags!, value.Labels[index]) < 0 ? Fail(FieldType, value.KeyOffsets[index])
                : IsUnknown(flag) ? Unsure()
                : Require(child, flag.Kind == GesDocumentNodeKind.Boolean);
            if (!holds && !Past(child)) return false;
        }

        return true;
    }

    // A bare name, which only a type that names something reads: a type, a message set, a signature, or a Text or Tag with an
    // anchor.
    private bool Bare(GesResolvedType type, GesDocumentNode name)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Type when name.NameForm == GesDocumentNameForm.Type:
                if (!TypeValue(type, name, name.Name)) return false;
                Name(name, GesDocumentNode.TypeValue(name.Name));
                return true;
            case GesSchemaTypeKind.HandlerSet when name.NameForm == GesDocumentNameForm.Word:
                if (name.Name.IndexOf('.') >= 0 || _scope.MessageNamed(name.Name) is not { } set)
                    return Fail(UnknownName, name.Start, detail: FailureDetail.Of("the set declares no message set '{0}'", name.Name));
                if (set.Kind != GesSchemaKind.Messages) return Fail(FieldType, name.Start, detail: FailureDetail.Of("'{0}' is a message, not a message set", name.Name));
                var handlers = new GesDocumentNode[set.Members.Length];
                for (var index = 0; index < handlers.Length; index++)
                {
                    var member = set.Members[index];
                    handlers[index] = GesDocumentNode.Handler(member.Name, Array.ConvertAll(member.Fields, field => field.Unlabeled ? "_" : field.Name));
                }

                Name(name, GesDocumentNode.HandlerSet(handlers));
                return true;
            case GesSchemaTypeKind.Handler when name.NameForm == GesDocumentNameForm.Signature:
                var handler = GesDocumentNode.Handler(name.Name, name.Labels);
                handler.Start = name.Start;
                Name(name, handler);
                return type.Anchor != GesSchemaAnchorKind.Handler || HandlerIn(type, handler);
            case GesSchemaTypeKind.Text when name.NameForm == GesDocumentNameForm.Word && type.TakesName:
                if (!Rule(GesSchemaRules.Utf8(type, name.Name), name.Start)) return false;
                var text = GesDocumentNode.Text(name.Name);
                text.Start = name.Start;
                Name(name, text);
                return Anchored(type, name, name.Name);
            // A lone word is a leaf block of a schema with a block form (specs/Schemas.md#block-forms).
            case GesSchemaTypeKind.Reference when name.NameForm == GesDocumentNameForm.Word && type.Reference?.HeadWords is not null:
                return Spelled(type, name);
            case GesSchemaTypeKind.Tag when name.NameForm == GesDocumentNameForm.Word && type.TakesName:
                // A declared name written bare, `showHistory` for `#showHistory`.
                if (name.Name.IndexOf('.') >= 0) return Fail(FieldType, name.Start, detail: FailureDetail.Of("'{0}' is no tag name", name.Name));
                if (!Rule(GesSchemaRules.Tag(type, name.Name), name.Start)) return false;
                var tag = GesDocumentNode.Tag(name.Name);
                tag.Start = name.Start;
                Name(name, tag);
                return Anchored(type, name, name.Name);
            default:
                return Mismatch(name);
        }
    }

    // A block or a lone word where a schema with a block form is expected stands for the record it spells, which the check
    // gives it as its value and checks; anywhere else it keeps the error plain reading reports.
    private bool Spelled(GesResolvedType type, GesDocumentNode node)
    {
        if (type.Kind != GesSchemaTypeKind.Reference || type.Reference!.HeadWords is null) return Mismatch(node);
        var schema = type.Reference;
        var records = _spelled ??= new();
        if (!records.TryGetValue((node, schema), out var record))
        {
            var problems = _findings is not null && _trying == 0 ? new List<GesSchemaBlocks.Spelled>() : null;
            var spelled = GesSchemaBlocks.Record(node, schema, problems);
            if (spelled.Record is null) return Fail(spelled.Code, spelled.Offset, detail: spelled.Detail);
            for (var index = 0; index < problems?.Count; index++)
                if (!Fail(problems[index].Code, problems[index].Offset, detail: problems[index].Detail)) Past(null);
            records[(node, schema)] = record = spelled.Record;
            if (IsBroken(node)) _findings!.Broken.Add(record);
        }

        Name(node, record);
        // A block the field of a record holds directly may have taken a label meant for that record, decided at each check.
        var block = node.Kind == GesDocumentNodeKind.Block ? node : null;
        return Fields(record, schema, node.Start, block, block is not null && _frame is { } frame && frame.CurrentStart == node.Start ? frame.Schema : null);
    }

    // A type value of a `:Type` field: a name the set declares, of the kind the field's bound takes.
    private bool TypeValue(GesResolvedType type, GesDocumentNode value, string text)
        => TypeValueFailure(type, _scope, text, out var detail) is not { } code || Fail(code, value.Start, detail: detail);

    // Why a type value does not fit a `:Type` field: UnknownName for a name the set does not declare, FieldType for a type of
    // another kind than the bound takes; null when it fits. Script-written values are checked the same way.
    internal static string? TypeValueFailure(GesResolvedType type, GesFileScope scope, string text, out FailureDetail detail)
    {
        detail = default;
        return GesTypeReferenceText.Parse(text) is { } reference ? TypeValueFailure(type, scope, reference, out detail) : FieldType;
    }

    private static string? TypeValueFailure(GesResolvedType type, GesFileScope scope, GesTypeReferenceParts reference, out FailureDetail detail)
    {
        detail = default;
        switch (reference.Category)
        {
            case GesTypeReferenceCategory.Handle:
                if (scope.HandleNamed(reference.Name) is not { } handle)
                {
                    detail = FailureDetail.Of("the set declares no handle type '@{0}'", reference.Name);
                    return UnknownName;
                }

                GesResolvedDeclaration? projection = null;
                if (reference.Projection is { } projectionName && (projection = scope.SchemaNamed(projectionName)) is null)
                {
                    detail = FailureDetail.Of("the set declares no projection ':{0}'", projectionName);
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
                    detail = FailureDetail.Of("the set declares no schema or type ':{0}'", reference.Name);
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
    private bool NoNames(GesDocumentNode value)
    {
        if (value.Kind is GesDocumentNodeKind.Name or GesDocumentNodeKind.Block) return Mismatch(value);
        foreach (var child in value.Children)
            if (!NoNames(child) && !Past(child)) return false;
        return true;
    }

    private bool Reference(GesResolvedType type, GesDocumentNode value)
        => Parts(value, type.ReferenceName, out var fields) && (IsUnknown(fields) ? Unsure() : Fields(fields, type.Reference!, value.Start));

    // The Map of a record written as one or as `:Record("Name", ...)`, whose labels may come in any order.
    private bool Parts(GesDocumentNode value, string typeName, out GesDocumentNode fields)
    {
        fields = value;
        if (IsForm(value, "record"))
        {
            if (GesLiteralForms.Positions("record", value.Labels) is not { } positions) return Mismatch(value);
            var name = Resolved(value.Children[Array.IndexOf(positions, 0)]);
            if (!IsUnknown(name) && (name.Kind != GesDocumentNodeKind.Text || name.Name != typeName)) return Mismatch(value);
            fields = value.Children[Array.IndexOf(positions, 1)];
        }

        fields = Resolved(fields);
        return Require(value, fields.Kind == GesDocumentNodeKind.Map || IsUnknown(fields));
    }

    // A handle Map: handle keys of the key type, within the maximum count, and values of the element union.
    private bool HandleMap(GesResolvedType type, GesResolvedHandle key, GesDocumentNode value)
    {
        if (!Require(value, value.Kind == GesDocumentNodeKind.Map) || !Counts(GesSchemaRules.Count(type, value.Labels.Length), value)) return false;
        for (var index = 0; index < value.Labels.Length; index++)
        {
            var offset = value.KeyOffsets.Length > index ? value.KeyOffsets[index] : value.Start;
            if (!value.IsHandleKey(index))
            {
                if (Fail(FieldType, offset) || Past(value.Children[index])) continue;
                return false;
            }

            var handle = GesHandle.Parse(value.Labels[index]);
            Enter(handle);
            Enter("key");
            var holds = HandleRule(key, false, handle, offset) || Past(null);
            Leave();
            if (holds)
            {
                Enter("value");
                holds = Union(type.Element!, value.Children[index]) || Past(value.Children[index]);
                Leave();
            }

            Leave();
            if (!holds) return false;
        }

        return true;
    }

    private bool Number(GesResolvedType type, GesDocumentNode value)
    {
        if (!Require(value, value.Kind == GesDocumentNodeKind.Number)) return false;
        var number = value.Number;
        return Rule(GesSchemaRules.Number(type, _parameters, number.Kind == GesNumberLiteralKind.Percentage, number.Unit, number.Kind == GesNumberLiteralKind.Integer, number.IntegerValue, number.FloatValue), value.Start);
    }

    // A document has no geometry literal: a Box is the Map of its corners, as Points, or a Record "Box" of them.
    private bool Box(GesResolvedType type, GesDocumentNode value)
    {
        if (!Parts(value, "Box", out var fields)) return false;
        if (IsUnknown(fields)) return Unsure();
        var seen = 0;
        for (var index = 0; index < fields.Labels.Length; index++)
        {
            var corner = fields.Labels[index] switch { "lower" => 1, "upper" => 2, _ => 0 };
            var child = fields.Children[index];
            if (corner == 0)
            {
                if (Fail(UnknownField, fields.KeyOffsets[index], fields.Labels[index]) || Past(child)) continue;
                return false;
            }

            seen |= corner;
            Enter(fields.Labels[index]);
            var holds = Corner(type, child) || Past(child);
            Leave();
            if (!holds) return false;
        }

        return seen == 3 || (IsBroken(fields) ? Unsure() : Fail(MissingField, value.Start));
    }

    // A Disc is the Map of its centre, a Point, and its radius, a number of the unit, or a Record "Disc" of them.
    private bool Disc(GesResolvedType type, GesDocumentNode value)
    {
        if (!Parts(value, "Disc", out var fields)) return false;
        if (IsUnknown(fields)) return Unsure();
        var seen = 0;
        for (var index = 0; index < fields.Labels.Length; index++)
        {
            var part = fields.Labels[index] switch { "center" => 1, "radius" => 2, _ => 0 };
            var child = fields.Children[index];
            if (part == 0)
            {
                if (Fail(UnknownField, fields.KeyOffsets[index], fields.Labels[index]) || Past(child)) continue;
                return false;
            }

            seen |= part;
            Enter(fields.Labels[index]);
            var holds = (part == 1 ? Corner(type, child) : Radius(type, Resolved(child))) || Past(child);
            Leave();
            if (!holds) return false;
        }

        return seen == 3 || (IsBroken(fields) ? Unsure() : Fail(MissingField, value.Start));
    }

    // A radius of the Disc's unit, whose magnitude lies within the block's radius, as a disc takes the magnitude, or zero when
    // the block leaves it out.
    private bool Radius(GesResolvedType type, GesDocumentNode value)
    {
        if (IsUnknown(value)) return Unsure();
        if (!Require(value, value.Kind == GesDocumentNodeKind.Number)) return false;
        var number = value.Number;
        return Rule(GesSchemaRules.Radius(type, _parameters, number.Kind == GesNumberLiteralKind.Percentage, number.Unit, number.Kind == GesNumberLiteralKind.Integer, number.IntegerValue, number.FloatValue), value.Start);
    }

    private bool Spatial(GesResolvedType type, GesDocumentNode value, GesDocumentNodeKind kind)
        => Require(value, value.Kind == kind && value.Unit == type.Unit) && Rule(GesSchemaRules.Spatial(type, _parameters, value.X, value.Y, value.Z), value.Start);

    private bool Rule(string? failure, int start) => failure is null || Fail(failure, start);

    // A handle of the declared type; the message of an id of several values in another spelling names the right one.
    private bool HandleRule(GesResolvedHandle type, bool versioned, GesHandle handle, int start)
        => GesSchemaRules.Handle(type, _parameters, versioned, handle) is not { } failure || Fail(failure, start, detail: GesSchemaRules.IdSpelling(type, handle));

    // A form counts as the value it constructs; these five the check accepts by their type.
    private GesDocumentNode Resolved(GesDocumentNode value)
    {
        if (value.Kind != GesDocumentNodeKind.Form || value.Name is "record" or "range" or "series" or "message" or "handler") return value;
        var known = _resolved ??= new();
        if (!known.TryGetValue(value, out var resolved)) known[value] = resolved = _findings is not null && HoldsUnknown(value) ? GesDocumentNode.Error(value.Start) : GesDocumentReading.Resolve(value);
        return resolved;
    }

    // A date and time value: its quoted ISO text in a form of the type, or its explicit form, whose resolved node holds the
    // canonical text; then the range of `between` or the parts of the Duration's form (specs/Documents.md#type-directed-values).
    private bool Temporal(GesResolvedType type, GesDocumentNode value)
    {
        string text;
        if (value.Kind == GesDocumentNodeKind.Text) text = value.Name;
        else if (IsForm(value, GesLiteralForms.FormName(type.Kind.ToString())) && value.Children is [{ Kind: GesDocumentNodeKind.Text } iso]) text = iso.Name;
        else return Mismatch(value);

        if (type.Kind == GesSchemaTypeKind.Duration)
        {
            if (!GesTemporalText.ReadDuration(text, out var months, out var days, out var milliseconds))
                return Fail(GesDocumentDiagnostic.InvalidLiteral, value.Start, detail: FailureDetail.Of("'{0}' is no Duration", text));
            return Rule(GesSchemaRules.Duration(type, months, days, milliseconds), value.Start);
        }

        if (GesSchemaTemporal.Read(type.Kind, text) is not { } count)
            return Fail(GesDocumentDiagnostic.InvalidLiteral, value.Start, detail: FailureDetail.Of("'{0}' is no {1}", text, type.Kind));
        return Rule(GesSchemaRules.Temporal(type, count), value.Start);
    }

    private static bool IsForm(GesDocumentNode value, string name) => value.Kind == GesDocumentNodeKind.Form && value.Name == name;

    private bool Require(GesDocumentNode value, bool holds) => holds || Mismatch(value);

    // A value its type does not read; a bare name or block keeps the error plain reading reports.
    private bool Mismatch(GesDocumentNode value)
        => value.Kind is not (GesDocumentNodeKind.Name or GesDocumentNodeKind.Block) ? Fail(FieldType, value.Start)
            : value.Kind == GesDocumentNodeKind.Block && (IsBroken(value) || value.Positional is { } positional && IsUnknown(positional)) ? Unsure()
            : Fail(value.Pending!.Code, value.Pending.Start);
}
