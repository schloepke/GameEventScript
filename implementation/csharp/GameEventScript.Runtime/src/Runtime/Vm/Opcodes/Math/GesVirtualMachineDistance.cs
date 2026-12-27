// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteDistance(ushort destinationRegister, in GesValue left, in GesValue right)
    {
        if (left.Kind is Nothing || right.Kind is Nothing)
        {
            SetNothing(destinationRegister, in left, in right);
            return;
        }

        if (left.IsNumeric && right.IsNumeric)
        {
            if (ReadSameUnit2(in left, in right) is not { } scalarRead)
            {
                SetInvalidMath(destinationRegister, in left, in right);
                return;
            }

            SetMathFloat(destinationRegister, Math.Abs(scalarRead.A - scalarRead.B), scalarRead.Unit);
            return;
        }

        if (ReadPair3D(in left, in right) is not { } pair)
        {
            SetInvalidMath(destinationRegister, in left, in right);
            return;
        }

        var dx = pair.Lx - pair.Rx;
        var dy = pair.Ly - pair.Ry;
        var dz = pair.Lz - pair.Rz;
        SetMathFloat(destinationRegister, Math.Sqrt(dx * dx + dy * dy + dz * dz), left.Unit);
    }
}
