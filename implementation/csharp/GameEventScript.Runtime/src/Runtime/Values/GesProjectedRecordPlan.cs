// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Generic;
using GameEventScript.Api;

namespace GameEventScript.Runtime.Values;

// The plans of one host's projections of lazy Records, one per projection for the last wider shape it projected. The host
// keeps them, because the schema declarations they belong to are shared between hosts that may run on other threads.
internal sealed class GesProjectedRecordPlans
{
    private readonly Dictionary<GesResolvedDeclaration, GesProjectedRecordPlan> _plans = new();

    internal GesProjectedRecordPlan Plan(GesResolvedDeclaration projection, GesRecordShape wider)
    {
        if (_plans.TryGetValue(projection, out var plan) && ReferenceEquals(plan.Wider, wider)) return plan;
        plan = GesProjectedRecordPlan.Create(projection, wider);
        _plans[projection] = plan;
        return plan;
    }
}

// The lazy form of an unfiltered projection of one lazy Record shape (specs/HostRuntime.md#lazy-records): the projection's
// shape and, per taken field, the wider field it reads or the path it walks.
internal sealed class GesProjectedRecordPlan
{
    private GesProjectedRecordPlan(GesRecordShape wider, GesRecordShape shape, int[] indexes, bool walks)
    {
        Wider = wider;
        Shape = shape;
        Indexes = indexes;
        Walks = walks;
    }

    // The shape of the lazy Records the plan projects.
    internal GesRecordShape Wider { get; }

    // The shape of the projected Records.
    internal GesRecordShape Shape { get; }

    // Per taken field the wider field a one-segment path reads, -1 for a longer path or a field the wider shape lacks.
    internal int[] Indexes { get; }

    // Whether a taken field walks a path of more than one segment.
    internal bool Walks { get; }

    // The projection of a lazy Record of the projection's source as a lazy Record that reads the wider one's fields and charges
    // its host; null when a path ends in a stored Nothing, which only the eager Record keeps.
    internal static GesValue? Project(GesResolvedDeclaration projection, GesLazyRecord wider, GesProjectedRecordPlans plans)
    {
        var plan = plans.Plan(projection, wider.Shape);
        var count = plan.Indexes.Length;
        var walked = plan.Walks ? new GesValue[count] : null;
        var present = 0;
        for (var index = 0; index < count; index++)
        {
            var source = plan.Indexes[index];
            if (source >= 0)
            {
                if (wider.ReadField(source).Kind != GesBytecodeTypeKind.Nothing) present++;
                continue;
            }

            if (walked is null) continue;
            var path = projection.Paths[index];
            if (path.Length < 2) continue;
            if (!Walk(path, wider, out walked[index])) return null;
            if (walked[index].Kind != GesBytecodeTypeKind.Nothing) present++;
        }

        return GesValue.GesRecord(new GesProjectedRecordSource(plan, wider, walked, present), wider);
    }

    // The value at the end of a path, Nothing when a Record on the way is absent or Nothing; false when the last segment holds
    // a stored Nothing. Reads by name without building maps.
    private static bool Walk(GesResolvedField[] path, GesLazyRecord wider, out GesValue value)
    {
        value = default;
        if (wider.Get(path[0].Name) is not { } current || current.Kind == GesBytecodeTypeKind.Nothing) return true;
        for (var segment = 1; segment < path.Length; segment++)
        {
            GesValue? next = current.ObjectValue switch
            {
                GesCustomObject record => record.Get(path[segment].Name),
                GesValueMap map => map.Get(path[segment].Name),
                _ => throw new GesWireException(GesWireException.TypeMismatch, GesSchemaValues.FieldPath(path, segment)),
            };
            if (next is not { } found) return true;
            if (segment == path.Length - 1)
            {
                value = found;
                return found.Kind != GesBytecodeTypeKind.Nothing;
            }

            if (found.Kind == GesBytecodeTypeKind.Nothing) return true;
            current = found;
        }

        return true;
    }

    internal static GesProjectedRecordPlan Create(GesResolvedDeclaration projection, GesRecordShape wider)
    {
        var count = projection.Fields.Length;
        var names = new string[count];
        var kinds = new GesRecordFieldKind[count];
        var indexes = new int[count];
        var walks = false;
        for (var index = 0; index < count; index++)
        {
            names[index] = projection.Fields[index].Name;
            var path = projection.Paths[index];
            if (path.Length == 1)
            {
                var source = wider.IndexOf(path[0].Name);
                indexes[index] = source;
                // A field the wider Record keeps reads from its cell without allocating, as a plain field does.
                kinds[index] = source < 0 ? GesRecordFieldKind.Plain : wider.Kinds[source] == GesRecordFieldKind.Cached ? GesRecordFieldKind.Plain : wider.Kinds[source];
                continue;
            }

            // A longer path is walked once when the Record is created and kept.
            indexes[index] = -1;
            kinds[index] = GesRecordFieldKind.Nested;
            walks = true;
        }

        return new GesProjectedRecordPlan(wider, new GesRecordShape(projection.Name, names, kinds), indexes, walks);
    }
}

// The fields of a projected lazy Record: one-segment paths read the wider lazy Record, longer ones were walked at creation.
internal sealed class GesProjectedRecordSource(GesProjectedRecordPlan plan, GesLazyRecord wider, GesValue[]? walked, int present) : IGesRecordSource
{
    public GesRecordShape Shape => plan.Shape;

    public int PresentFieldCount => present;

    public GesValue Field(int index)
    {
        var source = plan.Indexes[index];
        if (source >= 0) return wider.ReadField(source);
        return walked is null ? default : walked[index];
    }
}
