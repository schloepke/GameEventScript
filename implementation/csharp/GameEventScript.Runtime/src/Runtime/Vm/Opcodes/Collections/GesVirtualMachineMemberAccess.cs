// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    // A constant member name: a lazy Record, and a handle whose state is one, reads the field by the index its shape gives,
    // which the linked Program resolves once per name and shape (specs/PublicApi.md#lazy-records); a Map, and a Record that
    // holds its fields, looks first where this instruction found the name last; every other value reads by name.
    private void ExecuteMemberAccess(ushort destinationRegister, ushort keyPointer, in GesValue obj)
    {
        var fields = obj.ObjectValue;
        if (fields is GesCustomObject record)
        {
            fields = record.Fields;
            if (fields is GesLazyRecord lazy)
            {
                var index = ActiveProgram!.MemberIndex(keyPointer, lazy.Shape);
                if (index < 0) SetNothing(destinationRegister, in obj);
                else
                {
                    var field = lazy.ReadField(index);
                    SetValue(destinationRegister, in field);
                }

                return;
            }
        }

        if (fields is GesValueMap map)
        {
            var index = map.IndexOfConstantKey(FetchStringByPointer(keyPointer), in ActiveProgram!.TagConstants[keyPointer], ref ActiveProgram.KeyPlace(InstructionPointer - 1));
            if (index < 0) SetNothing(destinationRegister, in obj);
            else SetValue(destinationRegister, in map.ValueList[index]);
            return;
        }

        // A handle's state is read by index too when it is a lazy Record.
        if (obj.ObjectValue is GesHandle handle)
        {
            ReadHandleMember(destinationRegister, FetchStringByPointer(keyPointer), handle, keyPointer);
            return;
        }

        ExecuteMemberAccess(destinationRegister, FetchStringByPointer(keyPointer), in obj);
    }

    // A member by name of any value but a Map or Record, which the callers read.
    private void ExecuteMemberAccess(ushort destinationRegister, string key, in GesValue obj)
    {
        switch (obj.Kind)
        {
            case GesBytecodeTypeKind.Handle when obj.ObjectValue is GesHandle handle:
                ReadHandleMember(destinationRegister, key, handle);
                return;
            // The meta members `@...` belong to handles only; no other value has them.
            case not GesBytecodeTypeKind.Handle when key.Length > 0 && key[0] == '@':
                SetNothing(destinationRegister, in obj);
                return;
            case Custom when obj.ObjectValue is GesExternalStorage externalValue && externalValue.ReadField(key) is { } value:
                SetValue(destinationRegister, in value);
                return;
            // The parts of a date or time value (specs/Semantics/Time.md#parts).
            case >= Instant and <= Duration:
            {
                var part = GesTemporalOperations.Member(in obj, key);
                SetValue(destinationRegister, in part);
                return;
            }
            case Vector or Point when obj.ObjectValue is GesSpatialValue vp && vp.GetComponent(key) is { } value:
                SetFloat(destinationRegister, value, obj.Unit);
                return;
            case Message when obj.ObjectValue is GameEventScriptMessage message:
                switch (key)
                {
                    case "name":
                        SetText(destinationRegister, message.Name);
                        return;
                    case "arguments":
                        var entries = new GesVmMapBuilder(message.Arguments.Count);
                        for (var index = 0; index < message.Arguments.Count; index++)
                        {
                            entries.Set(message.Arguments.NameAt(index), message.Arguments.VmValueAt(index));
                        }
                        SetMap(destinationRegister, entries.ToMap());
                        return;
                    case "tags":
                        var tagList = new GesValue[message.Tags.Count];
                        for (var i = 0; i < tagList.Length; i++) tagList[i] = GesValue.GesTag(message.CheckedTags.Names[i]);
                        SetList(destinationRegister, tagList);
                        return;
                    case "signature":
                        SetText(destinationRegister, message.SignatureId);
                        return;
                    default:
                        SetNothing(destinationRegister, in obj);
                        return;
                }
            case Handler when obj.ObjectValue is GesMessageSignature signature:
                switch (key)
                {
                    case "name":
                        SetText(destinationRegister, signature.Name);
                        return;
                    case "parameters":
                        var list = new GesValue[signature.Parameters.Count];
                        for (var i = 0; i < list.Length; i++) list[i].SetText(signature.Parameters[i]);
                        SetList(destinationRegister, list);
                        return;
                    case "signature":
                        SetText(destinationRegister, signature.SignatureId);
                        return;
                    default:
                        SetNothing(destinationRegister, in obj);
                        return;
                }
            default:
                SetNothing(destinationRegister, in obj);
                return;
        }
    }
}
