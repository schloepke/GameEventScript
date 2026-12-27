// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using static GameEventScript.Api.GesBytecodeTypeKind;

namespace GameEventScript.Runtime.Vm;

internal partial class GesVirtualMachine
{
    private void ExecuteLoadType(ushort destinationRegister, ushort stringIndex)
        => RegisterValues[destinationRegister + RegisterFrameStart].SetTypeReference(ActiveProgram!.TypeReference(stringIndex));

    // `type of x`: a type value, a Message's signature as a Handler, or Nothing for Nothing (specs/Language.md#type-values).
    private void ExecuteTypeOf(ushort destinationRegister, in GesValue xValue)
    {
        if (xValue.Kind == Message && xValue.ObjectValue is GameEventScriptMessage message)
        {
            SetHandler(destinationRegister, GesMessageSignature.Create(message.Name, message.Arguments.SignatureLabels));
            return;
        }

        if (RuntimeTypeOf(in xValue) is { } reference) RegisterValues[destinationRegister + RegisterFrameStart].SetTypeReference(reference);
        else SetNothing(destinationRegister, in xValue);
    }

    internal static GesTypeReference? RuntimeTypeOf(in GesValue value) => value.Kind switch
    {
        Integer or Float => GesTypeReference.Quantity(value.Unit),
        GesBytecodeTypeKind.Boolean => GesTypeReference.BuiltIn("Boolean"),
        Percentage => GesTypeReference.BuiltIn("Percentage"),
        Tag => GesTypeReference.BuiltIn("Tag"),
        Text => GesTypeReference.BuiltIn("Text"),
        Vector => GesTypeReference.BuiltIn("Vector"),
        Point => GesTypeReference.BuiltIn("Point"),
        GesBytecodeTypeKind.Range => GesTypeReference.BuiltIn("Range"),
        Series => GesTypeReference.BuiltIn("Series"),
        Bytes => GesTypeReference.BuiltIn("Bytes"),
        Handler => GesTypeReference.BuiltIn("Handler"),
        GesBytecodeTypeKind.HandlerSet => GesTypeReference.BuiltIn("HandlerSet"),
        GesBytecodeTypeKind.Type => GesTypeReference.BuiltIn("Type"),
        List => GesTypeReference.BuiltIn("List"),
        Dice => GesTypeReference.BuiltIn("Dice"),
        Map => GesTypeReference.BuiltIn("Map"),
        >= Instant and <= Duration => GesTypeReference.BuiltIn(GesValue.TemporalTypeName(value.Kind)),
        Custom when value.CustomTypeName is { } name => GesTypeReference.Custom(name),
        GesBytecodeTypeKind.Handle when value.ObjectValue is GesHandle handle => GesTypeReference.HandleType(handle.TypeName.TrimEnd('~'), null),
        _ => null
    };

    // `x is Name(labels)`: a Message or a Handler of exactly that signature.
    private void ExecuteCheckSignature(ushort destinationRegister, in GesValue xValue, GesUInt16IndexList shape)
    {
        var matches = xValue.ObjectValue switch
        {
            GameEventScriptMessage message when xValue.Kind == Message => MatchesShape(message.Name, message.Arguments.SignatureLabels, shape),
            GesMessageSignature handler when xValue.Kind == Handler => MatchesShape(handler.Name, handler.Parameters, shape),
            _ => false
        };
        SetBoolean(destinationRegister, matches);
    }

    private bool MatchesShape(string name, IReadOnlyList<string> labels, GesUInt16IndexList shape)
    {
        if (shape.Length == 0 || labels.Count != shape.Length - 1) return false;
        if (!string.Equals(name, FetchStringByPointer(shape[0]), StringComparison.Ordinal)) return false;
        for (var index = 1; index < shape.Length; index++)
            if (!string.Equals(labels[index - 1], FetchStringByPointer(shape[index]), StringComparison.Ordinal)) return false;
        return true;
    }
}
