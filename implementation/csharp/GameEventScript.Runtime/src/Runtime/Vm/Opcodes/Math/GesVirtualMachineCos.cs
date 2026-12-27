// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteCos(ushort destinationRegister, in GesValue value)
    {
        if (value.Kind is Nothing)
        {
            SetNothing(destinationRegister, in value);
            return;
        }

        if (ReadRadians(in value) is not { } radians)
        {
            SetInvalidMath(destinationRegister, in value);
            return;
        }

        SetMathFloat(destinationRegister, Math.Cos(radians));
    }
}
