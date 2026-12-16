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
// handler whose host last received the Record (specs/HostRuntime.md#lazy-records).
internal sealed class GesLazyRecord
{
    // The depth of nested values a field read walks to find lazy Records whose charges go to this one's root.
    private const int AdoptDepth = 64;

    private GesValueMap? _map;
    private object?[]? _cells;
    // The lazy Record whose field holds this one; the root's target is charged for all of them.
    private GesLazyRecord? _parent;
    // The budget of the host that last delivered the root to a handler.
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
    // field holds a handle. Reads exactly the fields the shape reads at creation.
    internal long Word()
    {
        long deepest = 0;
        long handles = 0;
        if (Shape.ReadsAtCreation)
        {
            var kinds = Shape.Kinds;
            for (var index = 0; index < kinds.Length; index++)
            {
                if (kinds[index] is GesRecordFieldKind.Plain or GesRecordFieldKind.Cached) continue;
                var value = ReadField(index);
                switch (value.Kind)
                {
                    case List or GesBytecodeTypeKind.Map or Custom or GesBytecodeTypeKind.Message:
                        var word = value.IntegerValue;
                        handles |= word;
                        word &= ~GesValue.HoldsHandleBit;
                        if (word > deepest) deepest = word;
                        break;
                    case GesBytecodeTypeKind.Handle:
                        handles |= GesValue.HoldsHandleBit;
                        break;
                }
            }
        }

        return (deepest + 1) | (handles & GesValue.HoldsHandleBit);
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
        cells[index] = value.Kind == Nothing ? Absent : value;
        return value;
    }

    private static readonly object Absent = new();

    internal GesValue? Get(string name)
    {
        var index = Shape.IndexOf(name);
        return index < 0 ? null : ReadField(index);
    }

    // Lets the root of this Record charge the lazy Records that a Nested field holds.
    private void Adopt(in GesValue value, int depth)
    {
        if (depth > AdoptDepth) return;
        switch (value.ObjectValue)
        {
            case GesCustomObject { Lazy: { } child }:
                if (child._parent is null && child != this && !IsDescendantOf(child)) child._parent = this;
                return;
            case GesCustomObject record:
                foreach (var field in record.Map.ValueList) Adopt(field, depth + 1);
                return;
            case GesValue[] items:
                foreach (var item in items) Adopt(item, depth + 1);
                return;
            case GesValueMap map:
                foreach (var entry in map.ValueList) Adopt(entry, depth + 1);
                return;
        }
    }

    // Makes a new Record charge the root of `parent`, as a projection of `parent` does; set once, before the Record is shared.
    internal void ChargeTo(GesLazyRecord parent)
    {
        if (_parent is null && parent != this && !parent.IsDescendantOf(this)) _parent = parent;
    }

    private bool IsDescendantOf(GesLazyRecord record)
    {
        for (var current = _parent; current is not null; current = current._parent)
            if (current == record) return true;
        return false;
    }

    private GesLazyRecord Root
    {
        get
        {
            var root = this;
            while (root._parent is { } parent) root = parent;
            return root;
        }
    }

    // A host that delivers the Record to a handler becomes the one its full map is charged to.
    internal void Target(GesRuntimeBudget budget)
    {
        var root = Root;
        if (root._target != budget) root._target = budget;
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
            if (value.Kind == Nothing) continue;
            if (present == count) throw Inconsistent();
            if (shape.Kinds[order[position]] is GesRecordFieldKind.Plain or GesRecordFieldKind.Cached && value.Kind is List or GesBytecodeTypeKind.Map or Custom or GesBytecodeTypeKind.Message or GesBytecodeTypeKind.Handle)
                throw new InvalidOperationException($"The record source of :{shape.TypeName} gives a {value.Kind} for the {shape.FieldKinds[order[position]]} field '{shape.Names[order[position]]}'.");
            if (keys != shape.CanonicalNames) keys[present] = shape.CanonicalNames[position];
            values[present++] = value;
        }

        if (present != count) throw Inconsistent();
        var map = new GesValueMap(keys, values);
        Root._target?.ChargeRecordFields(order.Length);
        _map = map;
        return map;
    }

    private InvalidOperationException Inconsistent()
        => new($"The record source of :{Shape.TypeName} reports {Count} present fields but gives another number.");
}
