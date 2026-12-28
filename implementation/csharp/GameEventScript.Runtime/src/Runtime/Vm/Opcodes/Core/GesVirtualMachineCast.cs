// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteCast(ushort destinationRegister, in GesValue xValue, GesBytecodeTypeKind type, bool keepsFailure, GesContext context)
    {
        // The cast to a declared type gives no value for a failure (specs/Language.md#passing-failures-on).
        if (xValue.Kind is GesBytecodeTypeKind.Nothing && keepsFailure && xValue.IsFailure)
        {
            SetNothing(destinationRegister, in xValue);
            return;
        }

        var dst = CastValue(in xValue, type, this, destinationRegister, context);
        if (!dst.IsNothing) SetValue(destinationRegister, in dst);
        else if (type is GesBytecodeTypeKind.Nothing) SetNothing(destinationRegister, in xValue);
        else SetInvalidCast(destinationRegister, in xValue, ReadsText(type));
    }
}
