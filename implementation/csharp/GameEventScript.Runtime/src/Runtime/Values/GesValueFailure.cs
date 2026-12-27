// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Api;
using static GameEventScript.Api.GesBytecodeTypeKind;
using static GameEventScript.Api.GesQuantityUnit;
using static GameEventScript.Runtime.Values.GesValue.GesValueFlags;

namespace GameEventScript.Runtime.Values;

// Failures: a Nothing with a reason (specs/Language.md#failures). The numeric word holds the word of the tag, which is never 0, so
// that plain Nothing is the only Nothing with 0 there; the object is the tag's text or, with details, a GesFailure.
public partial struct GesValue
{
    /// <summary>
    /// Creates a failure: a Nothing that carries a reason (specs/Language.md#failures). Everything that treats Nothing as absent
    /// treats a failure alike, and equality ignores the reason.
    /// </summary>
    /// <param name="tag">The reason's tag name without the leading <c>#</c>.</param>
    /// <param name="details">A Map or a Record with details, or Nothing for none.</param>
    /// <returns>The failure, whose kind is <see cref="GesBytecodeTypeKind.Nothing"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="tag"/> is no tag name, or <paramref name="details"/> is
    /// neither a Map, a Record nor Nothing.</exception>
    public static GesValue Failure(string tag, GesValue details = default)
    {
        if (tag is null || !GesNameWord.IsTag(tag, out var word))
            throw new ArgumentException("A failure's tag must use the portable ASCII name grammar.", nameof(tag));
        return Failure(tag, word, in details);
    }

    /// <summary>
    /// Creates a failure from a checked tag name, without checking it again.
    /// </summary>
    /// <param name="tag">The reason's tag name.</param>
    /// <param name="details">A Map or a Record with details, or Nothing for none.</param>
    /// <returns>The failure, whose kind is <see cref="GesBytecodeTypeKind.Nothing"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="tag"/> is the default value, which names no tag, or
    /// <paramref name="details"/> is neither a Map, a Record nor Nothing.</exception>
    public static GesValue Failure(GesTagName tag, GesValue details = default)
    {
        if (tag.Text.Length == 0) throw new ArgumentException("The default tag name names no tag.", nameof(tag));
        return Failure(tag.Text, tag.Word, in details);
    }

    private static GesValue Failure(string tag, ulong word, in GesValue details)
    {
        if (details.Kind != Nothing && !details.IsFailureDetails) throw new ArgumentException("Failure details are a Map or a Record.", nameof(details));
        var value = new GesValue();
        value.SetFailure(tag, word, in details);
        return value;
    }

    /// <summary>
    /// Gets whether the value is a failure, a Nothing with a reason; <see cref="IsNothing"/> is <see langword="true"/> for it too.
    /// </summary>
    public readonly bool IsFailure => Kind is Nothing && IntegerValue != 0;

    /// <summary>
    /// Gets the tag name of a failure's reason without the leading <c>#</c>, otherwise <see langword="null"/>.
    /// </summary>
    public readonly string? FailureTag => !IsFailure ? null : ObjectValue as string ?? ((GesFailure)ObjectValue!).Tag;

    /// <summary>
    /// Gets the details of a failure, a Map or a Record; Nothing for a failure without details and every other value.
    /// </summary>
    public readonly GesValue FailureDetails => ObjectValue is GesFailure failure ? failure.Details : default;

    // Whether the value is a Nothing without a reason.
    internal readonly bool IsPlainNothing => Kind is Nothing && IntegerValue == 0;

    // Whether a verb that writes the value clears its place: a nothing, but no failure, which the place has taken before.
    internal readonly bool Clears => IsNothing && !IsFailure;

    // Whether equal values also hold the same failures at the same places. Equality leaves the reason of a nothing out
    // (specs/Language.md#failures), but a state that changes one changes (specs/HostRuntime.md#storage).
    internal readonly bool EqualsWithReasons(in GesValue other) => EqualsValue(in other) && HasReasonsOf(in other);

    private readonly bool HasReasonsOf(in GesValue other)
    {
        if (!HoldsFailure) return !other.HoldsFailure;
        if (!other.HoldsFailure) return false;
        switch (Kind)
        {
            case Nothing:
                return IntegerValue == other.IntegerValue && string.Equals(FailureTag, other.FailureTag, StringComparison.Ordinal) && FailureDetails.EqualsWithReasons(other.FailureDetails);
            case List:
                return HaveReasonsOf((GesValue[])ObjectValue!, (GesValue[])other.ObjectValue!);
            case GesBytecodeTypeKind.Message:
            {
                var arguments = Message!.Arguments;
                var others = other.Message!.Arguments;
                for (var index = 0; index < arguments.Count; index++)
                    if (!arguments.ValueAt(index).HasReasonsOf(others.ValueAt(index))) return false;
                return true;
            }
            default:
                return HaveReasonsOf(AsMap()!.ValueList, other.AsMap()!.ValueList);
        }
    }

    private static bool HaveReasonsOf(GesValue[] items, GesValue[] others)
    {
        for (var index = 0; index < items.Length; index++)
            if (!items[index].HasReasonsOf(in others[index])) return false;
        return true;
    }

    // Whether the value may be a failure's details: a Map or a Record, but no external value.
    internal readonly bool IsFailureDetails => Kind is Map || Kind is Custom && ObjectValue is GesCustomObject;

    // Whether the value is a failure or a List, Map, Record or Message with one anywhere inside.
    internal readonly bool HoldsFailure => Kind switch
    {
        Nothing => IntegerValue != 0,
        List or Map or Custom or GesBytecodeTypeKind.Message => (IntegerValue & HoldsFailureBit) != 0,
        _ => false,
    };

    // The tag is a checked tag name with its word, the details a Map, a Record or Nothing.
    internal void SetFailure(string tag, ulong word, in GesValue details)
    {
        ObjectValue = details.Kind is Nothing ? tag : new GesFailure(tag, details);
        Kind = Nothing;
        Unit = UnitNone;
        Flags = None;
        IntegerValue = (long)word;
    }

    // What `fail tag with details` and `:Failure(tag, details)` give: a failure in place of the tag stays as it is, another value
    // that is no tag gives #invalidFailure, and details that are neither a Map nor a Record are left out.
    internal static GesValue MakeFailure(in GesValue tag, in GesValue details)
    {
        if (tag.IsFailure) return tag;
        var value = new GesValue();
        var kept = details.IsFailureDetails ? details : default;
        if (tag.Kind is Tag && tag.IntegerValue != 0) value.SetFailure((string)tag.ObjectValue!, (ulong)tag.IntegerValue, in kept);
        else value.SetFailure(InvalidFailure, InvalidFailureWord, in kept);
        return value;
    }

    private const string InvalidFailure = "invalidFailure";
    private static readonly ulong InvalidFailureWord = WordOf(InvalidFailure);

    // The reasons GES gives itself, without details (specs/Language.md#reasons-of-ges).
    private static readonly GesValue InvalidCast = Failure("invalidCast");
    private static readonly GesValue InvalidText = Failure("invalidText");
    internal static readonly GesValue InvalidMath = Failure("invalidMath");

    // The value is present and has no form in the type it was cast to.
    internal void SetInvalidCast() => this = InvalidCast;

    // The text does not read as what it was to be read as.
    internal void SetInvalidText() => this = InvalidText;

    // Present operands have no mathematical result.
    internal void SetInvalidMath() => this = InvalidMath;

    private static ulong WordOf(string tag) => GesNameWord.IsTag(tag, out var word) ? word : 0;

    // The value with a plain Nothing in place of every failure: no state holds the reason of one (specs/HostRuntime.md#stores).
    // A value without failures is returned as it is, without a look inside.
    internal readonly GesValue WithoutFailures()
    {
        if (!HoldsFailure) return this;
        var value = new GesValue();
        switch (Kind)
        {
            case List:
                value.SetList(WithoutFailures((GesValue[])ObjectValue!));
                break;
            case Map:
                var map = (GesValueMap)ObjectValue!;
                value.SetMap(map.WithValues(WithoutFailures(map.ValueList)));
                break;
            case Custom when ObjectValue is GesCustomObject record:
                value.SetRecord(record.TypeName, record.Map.WithValues(WithoutFailures(record.Map.ValueList)));
                break;
            case GesBytecodeTypeKind.Message:
                value.SetMessage(Message!.WithoutFailures());
                break;
        }

        return value;
    }

    private static GesValue[] WithoutFailures(GesValue[] values)
    {
        var plain = new GesValue[values.Length];
        for (var index = 0; index < plain.Length; index++) plain[index] = values[index].WithoutFailures();
        return plain;
    }
}
