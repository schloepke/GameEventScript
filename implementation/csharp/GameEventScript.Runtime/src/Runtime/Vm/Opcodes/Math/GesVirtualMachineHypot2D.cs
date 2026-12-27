// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteHypot2D(ushort destinationRegister, in GesValue x, in GesValue y)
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

        SetMathFloat(destinationRegister, Math.Sqrt(read.A * read.A + read.B * read.B), read.Unit);
    }
}
