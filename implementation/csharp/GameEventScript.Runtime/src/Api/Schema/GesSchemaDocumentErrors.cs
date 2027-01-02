// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The check that goes on behind an error, so that all errors of a document are reported (specs/Documents.md#all-errors). It judges
// every part alone: a field, a List element, a Map entry. What an error leaves unknown fits everything and is judged by nothing.
// Only a check that asks for all errors takes this way, after the one that ends at the first has found one.
internal sealed partial class GesSchemaDocumentCheck
{
    // An error of a document against its schema: its code, its UTF-16 offset, its field path and what it breaks beyond the code.
    internal readonly record struct Found(string Code, int Offset, string Path, string Detail);

    // What a check for all errors knows of the document.
    private sealed class Findings(string text, HashSet<GesDocumentNode> unknown, HashSet<GesDocumentNode>? broken)
    {
        internal string Text { get; } = text;

        internal List<Failure> Errors { get; } = [];

        // The values nobody knows: those with an error of their own, and forms that construct nothing.
        internal HashSet<GesDocumentNode> Unknown { get; } = unknown;

        // The containers that may hold more than was read.
        internal HashSet<GesDocumentNode> Broken { get; } = broken ?? [];

        // Whether the alternative being tried rests on something unknown.
        internal bool IsUnsure { get; set; }
    }

    // Null where the first error ends the check.
    private Findings? _findings;

    // Every error of a document whose values `unknown` and containers `broken` could not be read whole. `entries` compares the names
    // that other entries declare, as for `Failing`.
    internal static Found[] Errors(
        GesDocumentLines lines,
        GesDocumentNode root,
        GesResolvedDeclaration schema,
        GesSchemaParameters? parameters,
        HashSet<GesDocumentNode> unknown,
        HashSet<GesDocumentNode>? broken,
        out GesSchemaDocumentCheck? entries,
        int rootStart = 0,
        SchemaFacts? facts = null)
    {
        entries = null;
        var findings = new Findings(lines.Text, unknown, broken);
        var check = new GesSchemaDocumentCheck(parameters, schema.Scope, facts ?? new SchemaFacts()) { _findings = findings };
        if (!check.Fields(root, schema, rootStart)) check.Past(null);
        if (check._entryClauses is { Count: > 0 }) entries = check;
        var errors = findings.Errors;
        var order = new int[errors.Count];
        for (var index = 0; index < order.Length; index++) order[index] = index;
        Array.Sort(order, (left, right) => errors[left].Offset != errors[right].Offset ? errors[left].Offset.CompareTo(errors[right].Offset) : left.CompareTo(right));
        var found = new List<Found>(order.Length);
        for (var position = 0; position < order.Length; position++)
        {
            var error = errors[order[position]];
            // The errors behind the ones a document reports are only counted.
            var shown = found.Count < GesDocumentValidation.MaximumDiagnostics;
            var detail = shown ? Explain(lines, error) : "";
            // Of several fields missing at one place each is named.
            if (shown && error is { Code: MissingField, Field: { } field } && (Same(position - 1) || Same(position + 1))) detail = $"'{field}' is missing";
            var next = new Found(error.Code, error.Offset, shown ? error.Path : "", detail);

            bool Same(int other) => other >= 0 && other < order.Length && errors[order[other]].Code == error.Code && errors[order[other]].Offset == error.Offset;
            if (!shown || found.Count == 0 || found[found.Count - 1] != next) found.Add(next);
        }

        return found.ToArray();
    }

    // Goes on behind a part that does not hold: its error is noted, and its value is unknown from
    // then on. False for the first error alone and inside an alternative that is only tried, which then does not hold.
    private bool Past(GesDocumentNode? value)
    {
        if (_findings is null || _trying > 0) return false;
        _findings.Errors.Add(_failure!);
        if (value is not null) _findings.Unknown.Add(value);
        return true;
    }

    // Whether nobody knows a value, because it could not be read or has an error of its own.
    private bool IsUnknown(GesDocumentNode value) => _findings is { } findings && (value.Kind == GesDocumentNodeKind.Error || findings.Unknown.Contains(value));

    // Whether something nobody knows stands in a form, so that it constructs nothing.
    private bool HoldsUnknown(GesDocumentNode value)
    {
        if (IsUnknown(value) || IsBroken(value)) return true;
        foreach (var child in value.Children)
            if (HoldsUnknown(child)) return true;
        return false;
    }

    // Whether nobody knows what a record holds in a field: its value, or that it has none because text of the record could not be read,
    // a required field is missing, which is an error of its own, or the field takes its value from such a one.
    private bool IsOpen(GesDocumentNode map, GesResolvedDeclaration schema, string name)
    {
        while (_findings is not null)
        {
            var index = Array.IndexOf(map.Labels, name);
            if (index >= 0) return IsUnknown(map.Children[index]);
            if (IsBroken(map)) return true;
            if (GesSchemaRules.Field(schema.Fields, name) is not { } field) return false;
            if (field.Default is not { Kind: GesSchemaDefaultKind.Field } sibling) return GesSchemaRules.Required(field);
            name = sibling.Name;
        }

        return false;
    }

    // Whether nobody knows if the `when` clause of a type applies in a record.
    private bool IsWhenOpen(GesResolvedType type, Frame frame) => type.When.Length > 0 && IsOpen(frame.Map, frame.Schema, type.When);

    // Whether a root list may declare more names than can be read.
    private bool IsOpen(GesDocumentNode list, in RootList entries)
    {
        if (_findings is null) return false;
        if (IsBroken(list)) return true;
        for (var index = 0; index < entries.Items.Length; index++)
            if (Entry(entries, index) is null) return true;
        return false;
    }

    private bool IsBroken(GesDocumentNode container) => _findings?.Broken.Contains(container) == true;

    // Whether an entry may belong to another one: to a block in one before it that could not be read and that commas connect with it,
    // because commas separate the parts of a block too.
    private bool IsDoubtful(GesDocumentNode map, int index)
    {
        if (_findings is null) return false;
        for (var other = index - 1; other >= 0; other--)
            if (map.Children[other].Kind == GesDocumentNodeKind.Error) return IsConnected(_findings.Text, map.KeyOffsets[other], map.KeyOffsets[index]);
        return false;
    }

    // Whether every line with text between two places ends with a comma.
    private static bool IsConnected(string text, int start, int end)
    {
        var last = ',';
        for (var position = start; position < end; position++)
        {
            var next = text[position];
            if (next == '/' && text[position + 1] == '/')
            {
                while (position + 1 < end && text[position + 1] is not ('\n' or '\r')) position++;
            }
            else if (next is '\n' or '\r')
            {
                if (last != ',') return false;
            }
            else if (next is not (' ' or '\t'))
            {
                last = next;
            }
        }

        return true;
    }

    // Whether a block with an error holds a label that the record around it lacks, because the comma before it is missing.
    private bool InBlock(GesDocumentNode map, string name)
    {
        if (_findings is null) return false;
        foreach (var value in map.Children)
            if (value.Kind == GesDocumentNodeKind.Block && IsUnknown(value) && Array.IndexOf(value.Labels, name) >= 0) return true;
        return false;
    }

    // Takes something unknown as fitting.
    private bool Unsure()
    {
        _findings!.IsUnsure = true;
        return true;
    }

    // Notes the errors that chose no alternative once the outermost union has chosen; false for the first error alone.
    private bool PastLater()
    {
        if (_findings is null) return Fail(_later![0]);
        _findings.Errors.AddRange(_later!);
        _later!.Clear();
        return true;
    }

    // The only alternative that takes the form a value is written in, or null for none or several. It is checked like the type of a
    // field of its own, so that all errors in the value are found.
    private GesResolvedType? Taker(GesResolvedType[] alternatives, GesDocumentNode value)
    {
        GesResolvedType? only = null;
        foreach (var alternative in alternatives)
        {
            if (!Takes(alternative, value)) continue;
            if (only is not null) return null;
            only = alternative;
        }

        return only;
    }

    // Whether a type reads values of the form, decided on the value alone: its kind, tag, type name or head word.
    private bool Takes(GesResolvedType type, GesDocumentNode value)
    {
        if (type.Kind == GesSchemaTypeKind.Dependent)
        {
            if (Selected(type) is not { Length: > 0 } selected) return true;
            foreach (var alternative in selected)
                if (Takes(alternative, value)) return true;
            return false;
        }

        switch (value.Kind)
        {
            case GesDocumentNodeKind.Name when value.NameForm == GesDocumentNameForm.Type: return type.Kind == GesSchemaTypeKind.Type;
            case GesDocumentNodeKind.Name when value.NameForm == GesDocumentNameForm.Signature: return type.Kind == GesSchemaTypeKind.Handler;
            case GesDocumentNodeKind.Name:
                return type.Kind == GesSchemaTypeKind.HandlerSet || type.TakesName && type.Kind is GesSchemaTypeKind.Text or GesSchemaTypeKind.Tag
                    || type.Kind == GesSchemaTypeKind.Reference && type.Reference!.HeadWords is { } words && Array.IndexOf(words, value.Name) >= 0;
            case GesDocumentNodeKind.Block: return type.Kind == GesSchemaTypeKind.Reference && type.Reference!.HeadWords is { } heads && Array.IndexOf(heads, value.Name) >= 0;
            case GesDocumentNodeKind.Text: return type.Kind == GesSchemaTypeKind.Text || GesSchemaTypeNames.IsTemporal(type.Kind);
            case GesDocumentNodeKind.Boolean: return type.Kind == GesSchemaTypeKind.Boolean;
            case GesDocumentNodeKind.Nothing: return type.Kind == GesSchemaTypeKind.Nothing;
            case GesDocumentNodeKind.Tag: return type.Kind == GesSchemaTypeKind.Tag && GesSchemaRules.Tag(type, value.Name) is null;
            case GesDocumentNodeKind.Number:
                return value.Number.Kind == GesNumberLiteralKind.Percentage ? type.Kind == GesSchemaTypeKind.Percentage
                    : value.Number.Unit == GesQuantityUnit.UnitNone ? type.Kind == GesSchemaTypeKind.Number
                    : type.Kind == GesSchemaTypeKind.Quantity && type.Unit == value.Number.Unit;
            case GesDocumentNodeKind.List: return type.Kind is GesSchemaTypeKind.List or GesSchemaTypeKind.Poly;
            case GesDocumentNodeKind.Map: return type.Kind is GesSchemaTypeKind.Reference or GesSchemaTypeKind.Map or GesSchemaTypeKind.Flags or GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc;
            case GesDocumentNodeKind.Dice: return type.Kind == GesSchemaTypeKind.Dice;
            case GesDocumentNodeKind.Bytes: return type.Kind == GesSchemaTypeKind.Bytes;
            case GesDocumentNodeKind.Vector: return type.Kind == GesSchemaTypeKind.Vector && type.Unit == value.Unit;
            case GesDocumentNodeKind.Point: return type.Kind == GesSchemaTypeKind.Point && type.Unit == value.Unit;
            case GesDocumentNodeKind.Message: return type.Kind == GesSchemaTypeKind.Message;
            case GesDocumentNodeKind.Handler: return type.Kind == GesSchemaTypeKind.Handler;
            case GesDocumentNodeKind.TypeValue: return type.Kind == GesSchemaTypeKind.Type;
            case GesDocumentNodeKind.HandlerSet: return type.Kind == GesSchemaTypeKind.HandlerSet;
            case GesDocumentNodeKind.Handle: return type.Kind == GesSchemaTypeKind.Handle && GesHandle.Parse(value.Name).TypeName == type.Handle!.Name;
            case GesDocumentNodeKind.Form when value.Name == "record":
                return (type.Kind is GesSchemaTypeKind.Reference or GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc) && RecordName(value) is var name
                    && (name is null || name == (type.Kind == GesSchemaTypeKind.Reference ? type.ReferenceName : type.Kind.ToString()));
            case GesDocumentNodeKind.Form: return value.Name == GesLiteralForms.FormName(type.Kind.ToString());
            default: return false;
        }
    }

    // The type name of a `:Record("Name", ...)`, or null when it holds none that could be read.
    private string? RecordName(GesDocumentNode value)
        => GesLiteralForms.Positions("record", value.Labels) is { } positions && value.Children[Array.IndexOf(positions, 0)] is var name && !IsUnknown(name)
            && Resolved(name) is { Kind: GesDocumentNodeKind.Text } text ? text.Name : null;

    // Checks a value against the only alternative that takes its form.
    private bool Take(GesResolvedType[] alternatives, GesResolvedType only, GesDocumentNode value)
    {
        Choose(Here().ChoiceOf(alternatives), only);
        if (Type(only, value)) return true;
        // A value the alternative does not read at all has the error of one that no alternative takes.
        return IsRejected(_failure!, value) && Mismatch(value);
    }

    // Whether an alternative failed because it reads no such value at all, and not inside the value.
    private bool IsRejected(Failure failure, GesDocumentNode value)
        => (failure.Code == FieldType || value.Pending is { } pending && failure.Code == pending.Code) && failure.Offset == value.Start && failure.Field is null && failure.Place == Here();
}
