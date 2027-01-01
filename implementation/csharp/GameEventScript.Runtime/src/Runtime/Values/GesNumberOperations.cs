// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;

namespace GameEventScript.Runtime.Values;

// The cast to a number and the power of values, shared by the compilers' constant folding and the virtual machine.
internal static class GesNumberOperations
{
    internal static GesValue Cast(in GesValue value)
    {
        if (value.Kind == GesBytecodeTypeKind.Integer) return value;
        if (value.Kind == GesBytecodeTypeKind.Text)
        {
            return GesTextNumberCast.Read(value.TextValue) ?? GesValue.GesNothing();
        }

        if (value.Kind == GesBytecodeTypeKind.Series && value.ObjectValue is GesSeriesValue series)
        {
            var first = series.GetTerm(0);
            return Cast(in first);
        }

        return GesValue.GesFloat(value.AsNumeric, value.Kind == GesBytecodeTypeKind.Float ? value.Unit : GesQuantityUnit.UnitNone);
    }

    internal static GesValue Power(in GesValue value, in GesValue exponent)
    {
        if (value.IsNothing || exponent.IsNothing) return GesValue.GesNothing();
        if (exponent.HasUnit) return GesValue.GesFloat(double.NaN);

        var right = exponent.AsNumeric;
        if (double.IsNaN(right)) return GesValue.GesFloat(double.NaN);

        // Quantity powers follow the unit derivations, for example `m` squared is `m²`; others are invalid.
        var unit = GesQuantityUnit.UnitNone;
        if (value.HasUnit)
        {
            if (GesQuantityUnits.Power(value.Unit, right) is not { } powered) return GesValue.GesFloat(double.NaN);
            unit = powered;
        }

        return GesValue.GesFloat(GesNumber.Power(value.AsNumeric, right), unit);
    }
}
