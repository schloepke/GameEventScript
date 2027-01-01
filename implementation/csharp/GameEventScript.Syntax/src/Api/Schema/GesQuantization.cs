// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Api;

// The arithmetic of a range with a step p / 10^k in binary64 (specs/Schemas.md#decimal-form), which the ids of several values and the
// wire rules share. No formula adds next to a multiplication, so that no compiler can fuse them.
internal static class GesQuantization
{
    // The steps of a value from zero, before they are rounded.
    internal static double Quotient(double value, double tenPower, double numerator) => value * tenPower / numerator;

    internal static long Nearest(double quotient) => (long)Math.Round(quotient, MidpointRounding.ToEven);

    internal static double Value(ulong index, long lower, long numerator, double tenPower) => (((long)index + lower) * numerator) / tenPower;
}
