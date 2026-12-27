// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Runtime.Values;

internal sealed class GesExternalStorage
{
    internal GesExternalStorage(IGesExternalValue value)
    {
        Value = value ?? throw new System.ArgumentNullException(nameof(value));
        Definition = value.Definition ?? throw new System.ArgumentException("External value does not provide a type definition.", nameof(value));
    }

    internal IGesExternalValue Value { get; }

    internal GesExternalTypeDefinition Definition { get; }

    internal string CustomTypeName => Definition.Name;

    // GES's own geometry values never change, so they compare and hash by content; every other external value is itself only.
    internal bool EqualsStorage(GesExternalStorage other)
    {
        if (ReferenceEquals(this, other)) return true;
        return Value switch
        {
            GameEventScript.Api.GesGeometryLibrary.BoxValue box => other.Value is GameEventScript.Api.GesGeometryLibrary.BoxValue same && box.Unit == same.Unit && box.Box.Equals(same.Box),
            GameEventScript.Api.GesGeometryLibrary.PolyValue poly => other.Value is GameEventScript.Api.GesGeometryLibrary.PolyValue same && poly.Unit == same.Unit && poly.Poly.Equals(same.Poly),
            GameEventScript.Api.GesGeometryLibrary.DiscValue disc => other.Value is GameEventScript.Api.GesGeometryLibrary.DiscValue same && disc.Unit == same.Unit && disc.Disc.Equals(same.Disc),
            _ => false,
        };
    }

    internal int ContentHash => Value switch
    {
        GameEventScript.Api.GesGeometryLibrary.BoxValue box => box.Box.GetHashCode(),
        GameEventScript.Api.GesGeometryLibrary.PolyValue poly => poly.Poly.GetHashCode(),
        GameEventScript.Api.GesGeometryLibrary.DiscValue disc => disc.Disc.GetHashCode(),
        _ => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this),
    };

    // Whether the value is one of GES's own geometry values, which are data: immutable and complete in themselves.
    internal static bool IsGeometry(IGesExternalValue value)
        => value is GameEventScript.Api.GesGeometryLibrary.BoxValue or GameEventScript.Api.GesGeometryLibrary.PolyValue or GameEventScript.Api.GesGeometryLibrary.DiscValue;

    // Runs one getter; the undeclared name and a getter's absence are both absent. Nothing is kept, so a value can
    // change between handlers.
    internal GesValue? ReadField(string name)
    {
        var fields = Definition.Fields;
        for (var index = 0; index < fields.Count; index++)
        {
            if (string.Equals(fields[index].Name, name, System.StringComparison.Ordinal)) return ReadField(fields[index]);
        }

        return null;
    }

    // Runs every getter on each call, for the same reason, in declaration order, so the first failure is deterministic.
    internal GesValueMap ToMap()
    {
        var fields = Definition.Fields;
        var positions = Definition.CanonicalPositions;
        var values = new GesValue[positions.Length];
        bool[]? absent = null;
        for (var index = 0; index < positions.Length; index++)
        {
            if (ReadField(fields[index]) is { } value) values[positions[index]] = value;
            else (absent ??= new bool[positions.Length])[positions[index]] = true;
        }

        return absent is null ? new GesValueMap(Definition.CanonicalKeys, values) : WithoutAbsent(values, absent);
    }

    private GesValueMap WithoutAbsent(GesValue[] values, bool[] absent)
    {
        var count = 0;
        foreach (var isAbsent in absent)
        {
            if (!isAbsent) count++;
        }

        var presentKeys = new string[count];
        var presentValues = new GesValue[count];
        count = 0;
        for (var index = 0; index < absent.Length; index++)
        {
            if (absent[index]) continue;
            presentKeys[count] = Definition.CanonicalKeys[index];
            presentValues[count++] = values[index];
        }

        return new GesValueMap(presentKeys, presentValues);
    }

    private GesValue? ReadField(GesExternalTypeFieldDefinition field)
    {
        GesValue? sourceValue;
        try
        {
            sourceValue = Value.GetField(field.Name);
        }
        catch (GesFatalRuntimeException)
        {
            // A deliberate GesExtensionFaultException, or another
            // internal fatal signal, is reported as-is by the caller.
            throw;
        }
        catch (System.Exception exception)
        {
            throw new GesCallbackFailureException(
                GesDiagnosticCodes.RuntimeExternalFieldAccessFailed,
                $"External value '{Definition.Name}' field '{field.Name}' failed unexpectedly.",
                symbol: Definition.Name + "." + field.Name, exception);
        }

        if (!sourceValue.HasValue) return null;
        if (GesHandleStates.HoldsRef(sourceValue.Value)) throw GesHandleStates.UnresolvedRefFault(Definition.Name + "." + field.Name);
        return GesExternalTypeValueConverter.CoerceToDeclaredType(sourceValue.Value, field);
    }
}
