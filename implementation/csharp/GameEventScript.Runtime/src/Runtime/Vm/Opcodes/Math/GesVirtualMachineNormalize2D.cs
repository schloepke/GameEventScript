// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteNormalize2D(ushort destinationRegister, in GesValue x, in GesValue y)
    {
        if (x.Kind is Nothing || y.Kind is Nothing)
        {
            SetNothing(destinationRegister, in x, in y);
            return;
        }

        if (ReadSameUnit2(in x, in y) is not { } read)
        {
            SetInvalidMath(destinationRegister, in x, in y);
            return;
        }

        var length = Math.Sqrt(read.A * read.A + read.B * read.B);
        if (length == 0d || double.IsNaN(length))
        {
            SetInvalidMath(destinationRegister, in x, in y);
            return;
        }

        SetMathVector(destinationRegister, read.A / length, read.B / length, 0d);
    }
}
