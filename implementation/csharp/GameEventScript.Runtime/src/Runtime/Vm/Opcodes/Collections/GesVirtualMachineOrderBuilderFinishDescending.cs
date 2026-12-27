// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteOrderBuilderFinishDescending(ushort destinationRegister, in GesValue orderBuilder)
    {
        if (orderBuilder.Kind is not OrderBuilder || orderBuilder.ObjectValue is not GesVmOrderBuilder builder) SetNothing(destinationRegister);
        else if (builder.ToList(descending: true) is { } list) SetList(destinationRegister, list);
        else SetValue(destinationRegister, builder.FirstFailure());
    }
}
