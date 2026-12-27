// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteCastCustom(ushort destinationRegister, in GesValue xValue, ushort typeTextPointer)
    {
        var typeName = FetchStringByPointer(typeTextPointer);
        // A handle type checks without converting; a handle casts only to its type's state schema.
        if (typeName.Length > 0 && typeName[0] == '@')
        {
            var text = new HandleTypeText(typeName);
            if (!IsHandleType(in xValue, typeName)) SetInvalidCast(destinationRegister, in xValue);
            else if (text.Projected) CastHandleView(destinationRegister, in xValue, (GesHandle)xValue.ObjectValue!, in text);
            else SetValue(destinationRegister, in xValue);
            return;
        }

        if (xValue.ObjectValue is GesHandle handle)
        {
            // An object this host cannot resolve is absent, as a missing entry is.
            if (TryCastHandleState(destinationRegister, handle, typeName)) return;
            if (HandleBinding(handle) is null) SetNothing(destinationRegister);
            else SetInvalidCast(destinationRegister, in xValue);
            return;
        }

        if (IsCustomType(in xValue, typeName))
        {
            if (xValue.Kind is Custom)
            {
                SetValue(destinationRegister, in xValue);
                return;
            }

            SetInvalidCast(destinationRegister, in xValue);
            return;
        }

        if (xValue.CustomTypeName is { } recordName && TryProjectRecord(destinationRegister, in xValue, recordName, typeName)) return;

        if (xValue.Kind is Map && xValue.ObjectValue is GesValueMap map)
        {
            for (ushort recordId = 0; recordId < RecordConstructors.Length; recordId++)
            {
                var bind = RecordConstructors[recordId];
                if (bind.Kind is not GesBinaryBindKind.Record ||
                    !string.Equals(FetchStringByPointer(bind.Name), typeName, StringComparison.Ordinal))
                {
                    continue;
                }

                ClearStage();
                for (var argumentIndex = 0; argumentIndex < bind.ArgumentNames.Count; argumentIndex++)
                {
                    var argumentName = FetchStringByPointer(bind.ArgumentNames[argumentIndex]);
                    if (map.Get(argumentName) is { } argument)
                    {
                        var stagedArgument = argument;
                        StageValue(in stagedArgument);
                    }
                    else StageNothing();
                }

                CallRecordConstructor(recordId, destinationRegister);
                return;
            }

            SetInvalidCast(destinationRegister, in xValue);
            return;
        }

        SetInvalidCast(destinationRegister, in xValue);
    }
}
