// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecutePropertyAccess(ushort destinationRegister, in GesValue property, in GesValue obj)
    {
        switch (property.Kind)
        {
            case Integer:
                ExecuteIndexAccess(destinationRegister, property.IntegerValue, in obj);
                return;
            case Text or Tag:
                ReadNamed(destinationRegister, in property, in obj);
                return;
            case GesBytecodeTypeKind.Handle when property.ObjectValue is GesHandle handle && obj.ObjectValue is GesValueMap map && map.Get(handle) is { } value:
                SetValue(destinationRegister, in value);
                return;
            default:
                SetNothing(destinationRegister, in obj, in property);
                return;
        }
    }

    // The entry, field or member a Text or Tag names. A Map, and a Record that holds its fields, looks first where this
    // instruction found its last key. The meta members `@...` belong to handles only; no other value has them.
    private void ReadNamed(ushort destinationRegister, in GesValue key, in GesValue obj)
    {
        var fields = obj.ObjectValue is GesCustomObject record ? record.Fields : obj.ObjectValue;
        if (fields is not (GesValueMap or GesLazyRecord))
        {
            // `@Root` reads the root only as the member the compiler names; a key a script holds names no type.
            if (obj.Kind == GesBytecodeTypeKind.Handle && key.TextValue is ['@', >= 'A' and <= 'Z', ..]) SetNothing(destinationRegister, in key, in obj);
            else ExecuteMemberAccess(destinationRegister, key.TextValue, in obj);
            return;
        }

        if (key.Kind != Text || key.TextValue is not ['@', ..])
        {
            if (fields is GesValueMap map)
            {
                var index = map.IndexOfKey(in key, ref ActiveProgram!.KeyPlace(InstructionPointer - 1));
                if (index >= 0)
                {
                    SetValue(destinationRegister, in map.ValueList[index]);
                    return;
                }
            }
            else if (((GesLazyRecord)fields).Get(key.TextValue) is { } field)
            {
                SetValue(destinationRegister, in field);
                return;
            }
        }

        SetNothing(destinationRegister, in key, in obj);
    }
}
