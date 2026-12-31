// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Syntax;

// How close two names are, for the suggestions of store documents and of imports: the Levenshtein distance in UTF-16 code units.
internal static class GesNameDistance
{
    // Names this far apart, or farther, are no suggestion.
    internal const int Limit = 4;

    // The distance of two names, or the limit, at most 4, when it is no smaller. Smaller distances only pass cells fewer than
    // `limit` places from the diagonal: `cells` holds those of one row. It does not allocate and stops where it cannot win any more.
    internal static int Distance(string left, string right, int limit = Limit)
    {
        var width = limit - 1;
        if (Math.Abs(left.Length - right.Length) > width) return limit;
        Span<int> cells = stackalloc int[9];
        for (var place = 0; place <= width * 2 + 1; place++) cells[place] = place < width || place > width * 2 ? limit : place - width;
        for (var i = 1; i <= left.Length; i++)
        {
            var least = limit;
            var before = limit;
            for (var place = 0; place <= width * 2; place++)
            {
                var j = i + place - width;
                before = j < 0 || j > right.Length ? limit : j == 0 ? i : Math.Min(cells[place] + (left[i - 1] == right[j - 1] ? 0 : 1), Math.Min(cells[place + 1], before) + 1);
                cells[place] = before;
                least = Math.Min(least, before);
            }

            if (least >= limit) return limit;
        }

        return Math.Min(limit, cells[right.Length - left.Length + width]);
    }

    // The first of the closest candidates below the limit, or null. One that differs in more than half of its characters is only a short name.
    internal static string? Closest(string name, System.Collections.Generic.IEnumerable<string> candidates)
    {
        string? best = null;
        var bestDistance = Limit;
        foreach (var candidate in candidates)
        {
            var distance = Distance(name, candidate, bestDistance);
            if (distance >= bestDistance || distance * 2 > Math.Max(name.Length, candidate.Length)) continue;
            best = candidate;
            bestDistance = distance;
        }

        return best;
    }
}
