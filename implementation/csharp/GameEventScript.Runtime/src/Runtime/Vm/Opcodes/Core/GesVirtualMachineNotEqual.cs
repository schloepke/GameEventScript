// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteNotEqual(ushort destinationRegister, in GesValue a, in GesValue b)
    {
        if (a.Kind is Nothing || b.Kind is Nothing) SetNothing(destinationRegister, in a, in b);
        else SetBoolean(destinationRegister, !ValuesEqual(in a, in b));
    }
}
