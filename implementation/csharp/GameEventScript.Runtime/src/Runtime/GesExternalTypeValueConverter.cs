// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime;

internal static class GesExternalTypeValueConverter
{
    internal static GesValue CoerceToDeclaredType(in GesValue value, GesExternalTypeParameterDefinition definition)
        => CoerceToDeclaredType(in value, definition.Kind, definition.Unit);

    internal static GesValue CoerceToDeclaredType(in GesValue value, GesExternalTypeFieldDefinition definition)
        => CoerceToDeclaredType(in value, definition.Kind, definition.Unit);

    // Dispatches on the declared kind and unit resolved once with the definition, never on its type name.
    private static GesValue CoerceToDeclaredType(in GesValue value, GesBytecodeTypeKind? kind, GesQuantityUnit unit)
    {
        // Nothing marks an absent value and is never converted into a value of the declared type.
        if (value.Kind == GesBytecodeTypeKind.Nothing)
        {
            return value;
        }

        var result = new GesValue();
        switch (kind)
        {
            case GesBytecodeTypeKind.Float:
                // Without a unit constraint a Quantity keeps its unit, as an unconstrained Vector or Point does.
                result.SetFloat(value.AsNumeric, unit != GesQuantityUnit.UnitNone ? unit
                    : value.Kind is GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Float ? value.ValueUnit : GesQuantityUnit.UnitNone);
                return result;
            case GesBytecodeTypeKind.Vector when unit != GesQuantityUnit.UnitNone && value.ObjectValue is GesSpatialValue vector:
                result.SetVector(vector.X, vector.Y, vector.Z, unit);
                return result;
            case GesBytecodeTypeKind.Point when unit != GesQuantityUnit.UnitNone && value.ObjectValue is GesSpatialValue point:
                result.SetPoint(point.X, point.Y, point.Z, unit);
                return result;
            case GesBytecodeTypeKind.Nothing:
                result.SetNothing();
                return result;
            case GesBytecodeTypeKind.Tag:
                return CoerceToTag(in value);
            case GesBytecodeTypeKind.Text:
                result.SetText(value.ToText);
                return result;
            case GesBytecodeTypeKind.Percentage:
                result.SetPercentage(value.AsNumeric);
                return result;
            case GesBytecodeTypeKind.Boolean:
                result.SetBoolean(value.IsTrue);
                return result;
            default:
                return value;
        }
    }

    private static GesValue CoerceToTag(in GesValue value)
    {
        // A Tag keeps its name; its text form carries the leading '#', which is not a tag name.
        if (value.Kind == GesBytecodeTypeKind.Tag)
        {
            return value;
        }

        var result = new GesValue();
        if (value.Kind == GesBytecodeTypeKind.Boolean)
        {
            result.SetTag(value.IsTrue ? "true" : "false");
            return result;
        }

        var text = value.ToText;
        if (value.Kind == GesBytecodeTypeKind.Text)
        {
            if (GesTagRules.NormalizeTextCast(text) is { } normalized)
            {
                result.SetTag(normalized);
                return result;
            }

            result.SetNothing();
            return result;
        }

        if (GesTagRules.IsValidTagName(text))
        {
            result.SetTag(text);
            return result;
        }

        result.SetNothing();
        return result;
    }

}
