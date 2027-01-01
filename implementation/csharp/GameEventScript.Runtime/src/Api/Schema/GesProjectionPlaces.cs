// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Api;

// Where the fields of a projection stand in the state it shows, for the change paths of transactions.
internal static class GesProjectionPlaces
{
    // The field of a projection of a state that takes the place of a change path or the nearest one above it, through every
    // projection between them, and the leading steps of the path that name that place; -1 and 0 when the projection does not show it.
    internal static int Taking(this GesResolvedDeclaration projection, GesResolvedDeclaration state, in GesChangePath path, out int steps)
    {
        var nearest = -1;
        steps = 0;
        for (var field = 0; field < projection.Paths.Length; field++)
            if (TakenSteps(projection, state, field, path) is var taken and > 0 && (nearest < 0 || taken < steps)) (nearest, steps) = (field, taken);
        return nearest;
    }

    // Whether this projection of a state shows the place of a change path: it takes that place or one above it, by its name,
    // renamed or from inside a Record, through every projection between them.
    internal static bool Shows(this GesResolvedDeclaration projection, GesResolvedDeclaration state, in GesChangePath path)
    {
        for (var field = 0; field < projection.Paths.Length; field++)
            if (TakenSteps(projection, state, field, path) > 0) return true;
        return false;
    }

    // The leading steps of the path that name the place a field takes; 0 when the path does not lead there. The path may name
    // an element of the taken place itself, but none on the way to it.
    private static int TakenSteps(GesResolvedDeclaration projection, GesResolvedDeclaration state, int field, in GesChangePath path)
    {
        var taken = projection.Paths[field];
        var steps = 0;
        var segment = 0;
        if (projection.Source != state)
        {
            var origin = projection.Source!;
            var source = Array.FindIndex(origin.Fields, candidate => string.Equals(candidate.Name, taken[0].Name, StringComparison.Ordinal));
            steps = TakenSteps(origin, state, source, path);
            if (steps == 0) return 0;
            segment = 1;
        }

        for (; segment < taken.Length; segment++, steps++)
            if (steps > path.LastStep || (steps > 0 && path.Step(steps - 1).Index > 0) || !string.Equals(path.Step(steps).Name, taken[segment].Name, StringComparison.Ordinal)) return 0;
        return steps;
    }
}
