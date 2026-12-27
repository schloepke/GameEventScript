// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Values;

// The state of a lazy Record (specs/PublicApi.md#lazy-records): its immutable source, the values of the fields it keeps
// and, once a whole-record use needs it, the full map. A field read reads one field by index; Cached and Nested fields are
// kept after their first read, each value in its own box, so a reader on another thread sees either nothing or a complete
// value (the race of two first reads is benign: the source gives equal values). Building the full map charges the
// handler whose host last received the Record or a lazy Record holding it (specs/HostRuntime.md#lazy-records).
internal sealed class GesLazyRecord
{
    // The depth of nested values a field read walks to find lazy Records whose charges go to this one's holders.
    private const int AdoptDepth = 64;
    // The most Records a walk over the holders visits; beyond it a charge is dropped and a holder is not added.
    private const int HolderVisits = 1024;

    private GesValueMap? _map;
    private object?[]? _cells;
    // The lazy Records whose fields hold this one, or that this one projects: null, one GesLazyRecord, or for a shared Record
    // a GesLazyRecord[] of all of them, replaced as a whole when one is added. A build charges the first running target
    // among this Record and all its holders, transitively.
    private object? _holders;
    // The budget of the host that last delivered this Record to a handler.
    private GesRuntimeBudget? _target;

    internal GesLazyRecord(IGesRecordSource source, GesRecordShape shape, int count)
    {
        Source = source;
        Shape = shape;
        Count = count;
    }

    internal IGesRecordSource Source { get; }
    internal GesRecordShape Shape { get; }
    // The number of present fields, as the source reports it.
    internal int Count { get; }

    internal GesValueMap Map => _map ?? Materialize();

    // The nesting word of the Record: one level above its deepest Nested field, with the handle bit when a Handle or Nested
    // field holds a handle and the failure bit when a Nested field holds a failure. Reads exactly the fields the shape reads at creation.
    internal long Word()
    {
        long deepest = 0;
        long marks = 0;
        if (Shape.ReadsAtCreation)
        {
            var kinds = Shape.Kinds;
            for (var index = 0; index < kinds.Length; index++)
            {
                if (kinds[index] is GesRecordFieldKind.Plain or GesRecordFieldKind.Cached) continue;
                var value = ReadField(index);
                switch (value.Kind)
                {
                    case List or GesBytecodeTypeKind.Map or Custom or GesBytecodeTypeKind.Message or Nothing:
                        if (value.IsPlainNothing) break;
                        var word = value.Kind == Nothing ? value.FailureWord : value.IntegerValue;
                        marks |= word;
                        word &= ~GesValue.ContainerMarks;
                        if (word > deepest) deepest = word;
                        break;
                    case GesBytecodeTypeKind.Handle:
                        marks |= GesValue.HoldsHandleBit;
                        break;
                }
            }
        }

        return (deepest + 1) | (marks & GesValue.ContainerMarks);
    }

    // One field by declared index, Nothing when absent: Plain and Handle fields from the source, the others kept.
    internal GesValue ReadField(int index)
    {
        var kind = Shape.Kinds[index];
        if (kind is GesRecordFieldKind.Plain or GesRecordFieldKind.Handle) return Source.Field(index);
        return Kept(index, kind);
    }

    private GesValue Kept(int index, GesRecordFieldKind kind)
    {
        var cells = _cells ??= new object?[Shape.Names.Length];
        if (cells[index] is { } cell) return cell as GesValue? ?? default;
        var value = Source.Field(index);
        if (kind == GesRecordFieldKind.Nested) Adopt(value, 0);
        // An absent field keeps a marker, so the source is asked once.
        cells[index] = value.IsPlainNothing ? Absent : value;
        return value;
    }

    private static readonly object Absent = new();

    internal GesValue? Get(string name)
    {
        var index = Shape.IndexOf(name);
        return index < 0 ? null : ReadField(index);
    }

    // Lets the targets of this Record and its holders charge the lazy Records that a Nested field holds.
    private void Adopt(in GesValue value, int depth)
    {
        if (depth > AdoptDepth) return;
        switch (value.ObjectValue)
        {
            case GesCustomObject { Lazy: { } child }:
                child.AddHolder(this);
                return;
            case GesCustomObject record:
                foreach (var field in record.Map.ValueList) Adopt(field, depth + 1);
                return;
            case GesFailure failure:
                Adopt(failure.Details, depth + 1);
                return;
            case GesValue[] items:
                foreach (var item in items) Adopt(item, depth + 1);
                return;
            case GesValueMap map:
                foreach (var entry in map.ValueList) Adopt(entry, depth + 1);
                return;
        }
    }

    // Makes a new Record charge the targets of `parent`, as a projection of `parent` does.
    internal void ChargeTo(GesLazyRecord parent) => AddHolder(parent);

    // Adds a Record that holds this one, unless it already does or the link would close a cycle.
    private void AddHolder(GesLazyRecord holder)
    {
        var holders = _holders;
        if (holder == this || ReferenceEquals(holder, holders) || (holders is GesLazyRecord[] several && Array.IndexOf(several, holder) >= 0)) return;
        var visits = HolderVisits;
        if (holder.Reaches(this, ref visits) || visits < 0) return;
        switch (holders)
        {
            case null:
                _holders = holder;
                return;
            case GesLazyRecord single:
                _holders = new[] { single, holder };
                return;
            default:
                var previous = (GesLazyRecord[])holders;
                var added = new GesLazyRecord[previous.Length + 1];
                Array.Copy(previous, added, previous.Length);
                added[previous.Length] = holder;
                _holders = added;
                return;
        }
    }

    // Whether `record` is one of the holders of this Record, transitively.
    private bool Reaches(GesLazyRecord record, ref int visits)
    {
        for (var current = this; --visits >= 0;)
        {
            switch (current._holders)
            {
                case GesLazyRecord single:
                    if (single == record) return true;
                    current = single;
                    continue;
                case GesLazyRecord[] several:
                    foreach (var holder in several)
                        if (holder == record || holder.Reaches(record, ref visits)) return true;
                    return false;
                default:
                    return false;
            }
        }

        return false;
    }

    // A host that delivers the Record to a handler becomes the one its full map, and those of the lazy Records it holds,
    // are charged to.
    internal void Target(GesRuntimeBudget budget)
    {
        if (_target != budget) _target = budget;
    }

    // Charges the first target among this Record and its holders whose host is running a script handler.
    private static bool Charge(GesLazyRecord record, int fields, ref int visits)
    {
        for (var current = record; --visits >= 0;)
        {
            if (current._target?.ChargeRecordFields(fields) == true) return true;
            switch (current._holders)
            {
                case GesLazyRecord single:
                    current = single;
                    continue;
                case GesLazyRecord[] several:
                    foreach (var holder in several)
                        if (Charge(holder, fields, ref visits)) return true;
                    return false;
                default:
                    return false;
            }
        }

        return false;
    }

    private GesValueMap Materialize()
    {
        var shape = Shape;
        var order = shape.CanonicalOrder;
        var count = Count;
        var keys = count == order.Length ? shape.CanonicalNames : new string[count];
        var values = new GesValue[count];
        var present = 0;
        for (var position = 0; position < order.Length; position++)
        {
            var value = ReadField(order[position]);
            if (value.IsPlainNothing) continue;
            if (present == count) throw Inconsistent();
            if (shape.Kinds[order[position]] is GesRecordFieldKind.Plain or GesRecordFieldKind.Cached && value.Kind is List or GesBytecodeTypeKind.Map or Custom or GesBytecodeTypeKind.Message or GesBytecodeTypeKind.Handle or Nothing)
                throw new InvalidOperationException($"The record source of :{shape.TypeName} gives a {(value.Kind == Nothing ? "Failure" : value.Kind.ToString())} for the {shape.FieldKinds[order[position]]} field '{shape.Names[order[position]]}'.");
            if (keys != shape.CanonicalNames) keys[present] = shape.CanonicalNames[position];
            values[present++] = value;
        }

        if (present != count) throw Inconsistent();
        var map = new GesValueMap(keys, values);
        var visits = HolderVisits;
        _ = Charge(this, order.Length, ref visits);
        _map = map;
        return map;
    }

    private InvalidOperationException Inconsistent()
        => new($"The record source of :{Shape.TypeName} reports {Count} present fields but gives another number.");
}
