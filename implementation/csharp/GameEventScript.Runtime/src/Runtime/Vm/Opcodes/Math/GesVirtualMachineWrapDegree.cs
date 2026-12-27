// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Api.GesQuantityUnit;

namespace GameEventScript.Runtime.Vm;

[SuppressMessage("ReSharper", "CompareOfFloatsByEqualityOperator")]
internal partial class GesVirtualMachine
{
    private void ExecuteWrapDegree(ushort destinationRegister, in GesValue a)
    {
        if (a.Kind is Nothing)
        {
            SetNothing(destinationRegister, in a);
            return;
        }

        if (!a.IsNumeric || a.Unit.IsNumericUnit() && a.Unit != UnitDegree)
        {
            SetInvalidMath(destinationRegister, in a);
            return;
        }

        var number = a.AsNumeric;
        if (!double.IsFinite(number))
        {
            SetInvalidMath(destinationRegister, in a);
            return;
        }

        var wrapped = number % 360d;
        if (wrapped < 0d) wrapped += 360d;
        SetMathFloat(destinationRegister, wrapped == 360d ? 0d : wrapped, UnitDegree);
    }
}
