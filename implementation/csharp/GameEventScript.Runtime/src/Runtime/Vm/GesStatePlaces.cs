// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

// Reads and writes the value at a change path of an entry's state (specs/HostRuntime.md#change-paths). A write copies the
// records and Lists on the path, once each, and never changes a value that something else holds.
internal static class GesStatePlaces
{
    // Why a state of the schema can have no such place: #fieldRule for a name the record there lacks and for a path through
    // anything but a record or one element of a List of records, #typeMismatch for one that goes on below an index of a field
    // that is no List; None for a place the schema has. Whether the last step names an element is the value's to decide.
    internal static GesTransactionReason Missing(GesResolvedDeclaration schema, in GesChangePath path) => Missing(schema, path, out _);

    // The same, with the field the last step of a place names.
    internal static GesTransactionReason Missing(GesResolvedDeclaration schema, in GesChangePath path, out GesResolvedField? place)
    {
        place = null;
        for (var step = 0; ; step++)
        {
            var (name, index) = path.Step(step);
            if (Field(schema, name) is not { } field) return GesTransactionReason.FieldRule;
            if (step == path.LastStep)
            {
                place = field;
                return GesTransactionReason.None;
            }

            if (field.Alternatives is not [var type]) return GesTransactionReason.FieldRule;
            if (index > 0)
            {
                if (type.Kind != GesSchemaTypeKind.List) return GesTransactionReason.TypeMismatch;
                if (type.Element is not [var element]) return GesTransactionReason.FieldRule;
                type = element;
            }

            if (type is not { Kind: GesSchemaTypeKind.Reference, Reference: { Kind: GesSchemaKind.Schema } next }) return GesTransactionReason.FieldRule;
            schema = next;
        }
    }

    // The types of what a `set` or `append` at a place writes, the entry's state included: the element of its List below an index and
    // for an append. Null for a place without any.
    internal static GesResolvedType[]? Types(GesResolvedDeclaration schema, in GesChangePath path, bool append)
    {
        if (path.IsEntry) return [new GesResolvedType { Kind = GesSchemaTypeKind.Reference, Reference = schema, ReferenceName = schema.Name }];
        Missing(schema, path, out var field);
        if (!append && path.Step(path.LastStep).Index == 0) return field?.Alternatives;
        return field is null ? null : Array.Find(field.Alternatives, type => type.Kind == GesSchemaTypeKind.List)?.Element;
    }

    // The value at a place whose only index is its last step, as the base path of every path is; Nothing when the state holds
    // none there. Below the state's own fields a left-out field reads as its default.
    internal static GesValue Read(GesResolvedDeclaration schema, in GesValue state, in GesChangePath path)
    {
        if (state.IsNothing || path.IsEntry) return state;
        var value = state.AsMap()?.Get(path.Name!) ?? default;
        for (var step = 1; step <= path.LastStep; step++)
        {
            if (value.AsMap() is not { } fields) return default;
            schema = Field(schema, path.Step(step - 1).Name)!.Alternatives[0].Reference!;
            value = Held(schema, Field(schema, path.Step(step).Name)!, fields);
        }

        var index = path.Step(path.LastStep).Index;
        if (index == 0) return value;
        if (value.ValueKind != List) return default;
        var items = value.AsList();
        return index <= items.Length ? items[index - 1] : default;
    }

    // Applies a verb at a nested path, which Missing accepted, to the value of its top-level field; returns whether it wrote
    // one. A verb that cannot apply rejects the block.
    internal static bool Write(GesStorage storage, GesResolvedDeclaration schema, ref GesValue slot, in GesChangePath path, GesChangeVerb verb, in GesValue operand)
        => Write(storage, Field(schema, path.Name!)!, ref slot, path, 0, verb, operand);

    private static bool Write(GesStorage storage, GesResolvedField field, ref GesValue slot, in GesChangePath path, int step, GesChangeVerb verb, in GesValue operand)
    {
        var type = field.Alternatives[0];
        var at = path.Step(step).Index;
        // A field set to Nothing is left out, so that the schema gives it its default.
        if (step == path.LastStep) return Apply(storage, ref slot, at, verb, operand, field.Alternatives is [{ Kind: GesSchemaTypeKind.List, Max: { } max }] ? max : long.MaxValue, default, field);
        if (at == 0) return WriteInto(storage, type.Reference!, ref slot, path, step + 1, verb, operand);
        if (GesVirtualMachine.ElementIndex(storage, in slot, GesValue.GesInteger(at)) is not { } position) return false;
        var item = slot.AsList()[position];
        if (!WriteInto(storage, type.Element![0].Reference!, ref item, path, step + 1, verb, operand)) return false;
        SetElement(ref slot, position, in item);
        return true;
    }

    // Applies a verb at a nested path to the value of a field in an internal store, whose records are those of the Program: they
    // hold each of their fields, and one the verb sets to Nothing takes the value of the default record.
    internal static bool Write(GesStorage storage, GesStoredPlace place, ref GesValue slot, in GesChangePath path, int step, GesChangeVerb verb, in GesValue operand, in GesValue fallback)
    {
        var at = path.Step(step).Index;
        if (step == path.LastStep) return Apply(storage, ref slot, at, verb, operand, place.Bound, fallback);
        if (at == 0) return WriteInto(storage, place, ref slot, path, step + 1, verb, operand);
        if (GesVirtualMachine.ElementIndex(storage, in slot, GesValue.GesInteger(at)) is not { } position) return false;
        var item = slot.AsList()[position];
        if (!WriteInto(storage, place, ref item, path, step + 1, verb, operand)) return false;
        SetElement(ref slot, position, in item);
        return true;
    }

    private static bool WriteInto(GesStorage storage, GesStoredPlace place, ref GesValue record, in GesChangePath path, int step, GesChangeVerb verb, in GesValue operand)
    {
        ref readonly var created = ref place.Records[step - 1];
        if (record.IsNothing)
        {
            if (!Creates(storage, path, step, verb, operand)) return false;
            record = created;
        }

        var name = path.Step(step).Name;
        if (record.ObjectValue is not GesCustomObject custom || created.ObjectValue is not GesCustomObject defaults || !string.Equals(custom.TypeName, defaults.TypeName, StringComparison.Ordinal) ||
            defaults.Map.Get(name) is not { } fallback)
            return Rejected(storage, GesTransactionReason.TypeMismatch);
        var fields = custom.Map;
        var value = fields.Get(name) ?? default;
        if (!Write(storage, place, ref value, path, step, verb, operand, fallback)) return false;
        record.SetRecord(custom.TypeName, fields.WithField(name, value));
        return true;
    }

    private static void SetElement(ref GesValue list, int position, in GesValue item)
    {
        var copy = GesVirtualMachine.CopyList(in list);
        copy[position] = item;
        list.SetList(copy);
    }

    // Whether a verb creates the absent record its path goes on into at the step. One that only takes something away does not, and
    // RemoveFirst rejects the block; an element the path names below is missing anyway.
    private static bool Creates(GesStorage storage, in GesChangePath path, int step, GesChangeVerb verb, in GesValue operand)
    {
        if (EntersElement(path, step)) return true;
        if (verb == GesChangeVerb.RemoveFirst) return Rejected(storage, GesTransactionReason.IndexOutOfBounds);
        return verb != GesChangeVerb.Set || !operand.Clears;
    }

    // Writes below a record, which is created with its defaults when it is absent, unless the verb only takes something away.
    private static bool WriteInto(GesStorage storage, GesResolvedDeclaration schema, ref GesValue record, in GesChangePath path, int step, GesChangeVerb verb, in GesValue operand)
    {
        if (record.IsNothing)
        {
            if (!Creates(storage, path, step, verb, operand)) return false;
            record = Created(schema);
        }

        if (record.AsMap() is not { HasHandleKeys: false } fields)
        {
            storage.Reject(GesTransactionReason.FieldRule);
            return false;
        }

        var field = Field(schema, path.Step(step).Name)!;
        var value = Held(schema, field, fields);
        if (!Write(storage, field, ref value, path, step, verb, operand)) return false;
        var name = record.CustomTypeName;
        fields = fields.With(field.Name, value);
        if (name is null) record.SetMap(fields);
        else record.SetRecord(name, fields);
        return true;
    }

    // Applies a verb to a field's value or to one element of its List; returns whether it wrote the value, which is always a
    // new one. `bound` is the most elements an append may leave, `fallback` the value a field set to Nothing takes.
    // `field` is the schema's field of an external store, whose date and time places cast what `set` and `append` write.
    internal static bool Apply(GesStorage storage, ref GesValue slot, int index, GesChangeVerb verb, in GesValue written, long bound, in GesValue fallback, GesResolvedField? field = null)
    {
        var operand = written;
        if (!CastTemporal(storage, field, index, verb, ref operand)) return false;
        if (index > 0)
        {
            var element = default(GesValue);
            element.SetInteger(index);
            if (GesVirtualMachine.ElementIndex(storage, in slot, in element) is not { } position) return false;
            var item = operand;
            if (verb == GesChangeVerb.Set)
            {
                if (operand.Clears) return Rejected(storage, GesTransactionReason.TypeMismatch);
            }
            else
            {
                item = slot.AsList()[position];
                if (!Combine(storage, verb, ref item, in operand, -1)) return false;
            }

            var copy = GesVirtualMachine.CopyList(in slot);
            copy[position] = item;
            slot.SetList(copy);
            return true;
        }

        switch (verb)
        {
            case GesChangeVerb.Set:
                slot = operand.Clears ? fallback : operand;
                return true;
            case GesChangeVerb.Append or GesChangeVerb.RemoveFirst:
            {
                if (slot.Kind is not (List or Nothing)) return Rejected(storage, GesTransactionReason.TypeMismatch);
                var length = slot.Kind == List ? slot.AsList().Length : 0;
                if (verb == GesChangeVerb.Append)
                {
                    if (operand.Clears) return Rejected(storage, GesTransactionReason.TypeMismatch);
                    if (length >= bound) return Rejected(storage, GesTransactionReason.IndexOutOfBounds);
                    var grown = new GesValue[length + 1];
                    for (var at = 0; at < length; at++) grown[at] = slot.AsList()[at];
                    grown[length] = operand;
                    slot.SetList(grown);
                    return true;
                }

                if (length == 0) return Rejected(storage, GesTransactionReason.IndexOutOfBounds);
                var shrunk = new GesValue[length - 1];
                for (var at = 1; at < length; at++) shrunk[at - 1] = slot.AsList()[at];
                slot.SetList(shrunk);
                return true;
            }
        }

        if (slot.Kind != List) return Combine(storage, verb, ref slot, in operand, -1);
        var combined = GesVirtualMachine.CopyList(in slot);
        for (var at = 0; at < combined.Length; at++)
        {
            if (!Combine(storage, verb, ref combined[at], in operand, at)) return false;
        }

        slot.SetList(combined);
        return true;
    }

    // The operand a `set` or `append` writes at a date or time place of a schema, cast to the place's type
    // (specs/Language.md#transactions): Text in another form or a value of another kind rejects the block as a type mismatch, and
    // Nothing stays Nothing. Returns false when it rejects.
    internal static bool CastTemporal(GesStorage storage, GesResolvedField? field, int index, GesChangeVerb verb, ref GesValue operand)
    {
        if (field is null || operand.IsNothing || verb is not (GesChangeVerb.Set or GesChangeVerb.Append) || field.Alternatives is not [var type]) return true;
        if (index > 0 || verb == GesChangeVerb.Append)
        {
            if (type.Kind != GesSchemaTypeKind.List || type.Element is not [var element]) return true;
            type = element;
        }

        if (!GesSchemaTypeNames.IsTemporal(type.Kind)) return true;
        var cast = GesTemporalOperations.Cast(in operand, GesSchemaValues.BytecodeKind(type.Kind));
        if (cast.IsNothing) return Rejected(storage, GesTransactionReason.TypeMismatch);
        operand = cast;
        return true;
    }

    // Combines one number, the element from 0 of a List or the whole place, with the operand. A result that is no number rejects the
    // block with #invalidMath, whose place the caller of Write or Apply names (GesStorage.PlaceFailure).
    private static bool Combine(GesStorage storage, GesChangeVerb verb, ref GesValue number, in GesValue operand, int element)
    {
        var result = number;
        switch (GesVirtualMachine.Combine(Operator(verb), ref result, in operand))
        {
            case GesVirtualMachine.ArithmeticStatus.Mismatch:
                return Rejected(storage, GesTransactionReason.TypeMismatch);
            case GesVirtualMachine.ArithmeticStatus.NotANumber:
                storage.RejectInvalidMath(element);
                return false;
            default:
                number = result;
                return true;
        }
    }

    private static GesTransactionOperator Operator(GesChangeVerb verb) => verb switch
    {
        GesChangeVerb.Add => GesTransactionOperator.Add,
        GesChangeVerb.Subtract => GesTransactionOperator.Subtract,
        GesChangeVerb.Scale => GesTransactionOperator.Scale,
        GesChangeVerb.Raise => GesTransactionOperator.Raise,
        _ => GesTransactionOperator.Lower,
    };

    private static bool Rejected(GesStorage storage, GesTransactionReason reason)
    {
        storage.Reject(reason);
        return false;
    }

    private static GesResolvedField? Field(GesResolvedDeclaration schema, string name)
    {
        foreach (var field in schema.Fields)
            if (string.Equals(field.Name, name, StringComparison.Ordinal)) return field;
        return null;
    }

    // The value of a record's field as the schema completes it: its default when the record leaves it out.
    private static GesValue Held(GesResolvedDeclaration schema, GesResolvedField field, GesValueMap fields)
        => GesSchemaValues.HeldState(schema, field, fields, out var value) ? GesSchemaValues.FillState(field, value) : default;

    // A new record with the literal defaults of its schema; the check of the record rules completes the others.
    private static GesValue Created(GesResolvedDeclaration schema)
    {
        var names = new string[schema.Fields.Length];
        var values = new GesValue[names.Length];
        var count = 0;
        foreach (var field in schema.Fields)
        {
            var value = GesSchemaValues.LiteralDefault(field);
            if (value.IsNothing) continue;
            names[count] = field.Name;
            values[count++] = value;
        }

        var record = new GesValue();
        record.SetRecord(schema.Name, new GesValueMap(names, values, count));
        return record;
    }

    // Whether the path names an element at the step or below it.
    private static bool EntersElement(in GesChangePath path, int step)
    {
        for (; step <= path.LastStep; step++)
            if (path.Step(step).Index > 0) return true;
        return false;
    }
}
