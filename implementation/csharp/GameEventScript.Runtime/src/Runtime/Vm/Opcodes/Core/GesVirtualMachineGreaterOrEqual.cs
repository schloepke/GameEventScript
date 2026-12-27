// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteGreaterOrEqual(ushort destinationRegister, in GesValue a, in GesValue b)
    {
        switch (a.Kind)
        {
            case Nothing:
                SetNothing(destinationRegister, in a, in b);
                return;
            case Integer when b.Kind is Integer:
                SetBoolean(destinationRegister, a.Unit == b.Unit && a.IntegerValue >= b.IntegerValue);
                return;
            case Float when b.Kind is Float:
                SetBoolean(destinationRegister, a.Unit == b.Unit && a.FloatValue >= b.FloatValue);
                return;
            default:
                // Handles have no numeric view, so ordering them gives nothing (specs/Language.md#handles).
                if (b.Kind is Nothing or Handle || a.Kind is Handle)
                {
                    SetNothing(destinationRegister, in a, in b);
                    return;
                }

                // Date and time values order only within one type (specs/Semantics/Time.md#comparison).
                if (a.IsTemporalValue || b.IsTemporalValue)
                {
                    if (GesTemporalOperations.Compare(in a, in b) is { } order) SetBoolean(destinationRegister, order >= 0);
                    else SetNothing(destinationRegister, in a, in b);
                    return;
                }

                if (a.IsNumeric && b.IsNumeric)
                {
                    SetBoolean(destinationRegister, a.Unit == b.Unit && a.AsNumeric >= b.AsNumeric);
                    return;
                }

                SetBoolean(destinationRegister, false);
                return;
        }
    }
}
