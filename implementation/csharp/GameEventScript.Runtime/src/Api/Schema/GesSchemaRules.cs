// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The rules a value of a schema type must meet, shared by the check of a read document (GesSchemaDocumentCheck) and the direct
// check of a value (GesSchemaValueCheck), so both accept exactly the same states. Each rule answers the failing code or null.
internal static class GesSchemaRules
{
    internal const string MissingField = "document.missingField";
    internal const string UnknownField = "document.unknownField";
    internal const string FieldType = "document.fieldType";
    internal const string OutOfRange = "document.outOfRange";
    internal const string TooDeep = "document.tooDeep";
    internal const string UnexpectedVersion = "document.unexpectedVersion";
    internal const string UnknownName = "document.unknownName";

    // The field of a name, or null.
    internal static GesResolvedField? Field(GesResolvedField[] fields, string name)
    {
        foreach (var field in fields)
            if (field.Name == name) return field;
        return null;
    }

    // Whether a record that leaves the field out breaks its schema: the field has no default, is not optional and takes no
    // Nothing.
    internal static bool Required(GesResolvedField field)
        => field.Default is null && field.Marker != GesSchemaFieldMarker.Optional
            && !Array.Exists(field.Alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Nothing);

    // Whether a state keeps the field with `nothing` where it is left out: a required one with a `:Nothing` alternative, which
    // takes no default (specs/Schemas.md#rules).
    internal static bool KeepsNothing(GesResolvedField field)
        => field.Marker != GesSchemaFieldMarker.Optional && Array.Exists(field.Alternatives, alternative => alternative.Kind == GesSchemaTypeKind.Nothing);

    // The `:Failure` alternative of a union, which takes every failure; null where a failure is a plain nothing
    // (specs/Schemas.md#failures).
    internal static GesResolvedType? FailureType(GesResolvedType[] alternatives)
    {
        foreach (var alternative in alternatives)
            if (alternative.Kind == GesSchemaTypeKind.Failure) return alternative;
        return null;
    }

    // A failure against its type: a tag of the closed set, and details only where the type names them.
    internal static string? Failure(GesResolvedType type, string tag, bool hasDetails)
        => type.Tags is { } tags && Array.IndexOf(tags, tag) < 0 || hasDetails && type.Details is null ? FieldType : null;

    // The fixed List of a field whose literal default fills a shorter List (specs/Schemas.md#fixed-lists), or null.
    internal static GesResolvedType? Filled(GesResolvedField field)
        => field.Alternatives is [{ Exact: true } fixedList] && field.Default is { Kind: not GesSchemaDefaultKind.Field } ? fixedList : null;

    // A count against the type's maximum.
    internal static string? Count(GesResolvedType type, long count) => type.Max is { } max && count > max ? OutOfRange : null;

    // A text against the type's maximum length in UTF-8 bytes.
    internal static string? Utf8(GesResolvedType type, string text)
        => type.Max is { } max && Encoding.UTF8.GetByteCount(text) > max ? OutOfRange : null;

    // A List: the depth of a recursive List, its maximum and, for a fixed List no default fills, its exact count.
    internal static string? List(GesResolvedType type, int count, int reached, bool filled)
    {
        if (type.Recursion is not null && count > 0 && reached >= type.Depth) return TooDeep;
        if (Count(type, count) is { } failure) return failure;
        return type.Exact && count < type.Max!.Value && !filled ? OutOfRange : null;
    }

    // A number of a Number, Percentage or Quantity type: its kind and unit, then its constraints.
    internal static string? Number(GesResolvedType type, GesSchemaParameters? parameters, bool percent, GesQuantityUnit unit, bool isInteger, long integer, double number)
    {
        if (percent != (type.Kind == GesSchemaTypeKind.Percentage) || unit != type.Unit) return FieldType;
        return Numeric(type.Constraints, parameters, isInteger, integer, number);
    }

    // The count of a scalar date and time value against the range of `between`.
    internal static string? Temporal(GesResolvedType type, long count)
        => type.Constraints.Lower is { } lower && count < GesSchemaTemporal.Count(lower.Value) || type.Constraints.Upper is { } upper && count > GesSchemaTemporal.Count(upper.Value) ? OutOfRange : null;

    // The parts of a Duration against the form of the field and the range of an exact Duration.
    internal static string? Duration(GesResolvedType type, long months, long days, long milliseconds)
        => GesSchemaTemporal.Breaks(type.DurationForm, type.Constraints.Lower is { } lower ? GesSchemaTemporal.Count(lower.Value) : null, type.Constraints.Upper is { } upper ? GesSchemaTemporal.Count(upper.Value) : null, months, days, milliseconds) ? OutOfRange : null;

    // The components of a Point, Vector, Box corner, Poly point or Disc centre of the type's unit; an axis that the block
    // leaves out must be zero. Without a block the points of a Poly and the centre of a Disc lie in the plane z = 0.
    internal static string? Spatial(GesResolvedType type, GesSchemaParameters? parameters, double x, double y, double z)
    {
        if (type.Axes is not { } axes)
            return type.Kind is GesSchemaTypeKind.Poly or GesSchemaTypeKind.Disc && z != 0 ? FieldType : null;
        foreach (var axis in new[] { "x", "y", "z" })
        {
            var component = axis == "x" ? x : axis == "y" ? y : z;
            var declared = Array.Find(axes, candidate => candidate.Axis == axis);
            if (declared is null)
            {
                if (component != 0) return FieldType;
            }
            else if (Numeric(declared.Constraints, parameters, false, 0, component) is { } failure) return failure;
        }

        return null;
    }

    // A radius of the Disc's unit, whose magnitude lies within the block's radius, as a disc takes the magnitude, or zero when
    // the block leaves it out.
    internal static string? Radius(GesResolvedType type, GesSchemaParameters? parameters, bool percent, GesQuantityUnit unit, bool isInteger, long integer, double number)
    {
        if (percent || unit != type.Unit) return FieldType;
        if (type.Axes is not { } axes) return null;
        var declared = Array.Find(axes, candidate => candidate.Axis == "radius");
        // long.MinValue has no Int64 magnitude, so it is checked as its binary64 magnitude.
        var whole = isInteger && integer != long.MinValue;
        var magnitude = whole ? Math.Abs(integer) : 0;
        var fraction = Math.Abs(whole ? integer : isInteger ? (double)integer : number);
        if (declared is null) return (whole ? magnitude == 0 : fraction == 0) ? null : FieldType;
        return Numeric(declared.Constraints, parameters, whole, magnitude, fraction);
    }

    // A handle of the field's type whose id, part and version have the declared forms. An `@Name~` field requires a version or
    // a ref; an `@Name` field takes neither.
    internal static string? Handle(GesResolvedHandle type, GesSchemaParameters? parameters, bool versioned, GesHandle handle)
    {
        if (handle.TypeName != type.Name || handle.HasPart != type.HasPart) return FieldType;

        // A keyed handle writes its version after the part, an attached handle its root's before it.
        if (handle.HasPart && (handle.HasVersion || !handle.Ref.IsNothing) && handle.IsKeyed != type.IsKeyed) return FieldType;
        if (HandleKey((type.Root ?? type).Id, parameters, handle, false) is { } idFailure) return idFailure;
        if (handle.HasPart && HandleKey(type.Id, parameters, handle, true) is { } partFailure) return partFailure;
        var identity = type.VersionOwner;
        if (handle.HasVersion || !handle.Ref.IsNothing)
        {
            // Only an `@Name~` field holds a version or a ref; a type without versions takes neither.
            if (identity.VersionKind == GesHandleVersionKind.None) return FieldType;
            if (!versioned) return UnexpectedVersion;
            if (!handle.HasVersion) return null;
            if (identity.Revision is { } revision)
            {
                if (handle.Version.ValueKind != GesBytecodeTypeKind.Integer) return FieldType;
                var number = handle.Version.AsInteger();
                return Numeric(revision.Constraints, parameters, true, number, number);
            }

            return handle.Version.ValueKind != GesBytecodeTypeKind.Bytes || handle.Version.AsBytes().Length != (identity.VersionKind == GesHandleVersionKind.Sha1 ? 20 : 32)
                ? FieldType
                : null;
        }

        return versioned ? FieldType : null;
    }

    // How the id of several values of a handle that its type refused is written, for the message; empty when that was not why.
    internal static string IdSpelling(GesResolvedHandle type, GesHandle handle)
        => (type.Root ?? type).Id.IdForm is not { } form || handle.TypeName != type.Name || handle.Id.ValueKind != GesBytecodeTypeKind.Text || form.Accepts(handle.Id.AsText()) ? ""
            : form.Spelling(handle.Id.AsText()) is { } spelling ? $"the id is written '{spelling.Replace("'", "''")}'" : "the text is no value of the id";

    // The id of a handle, or its part, against the declared key type.
    private static string? HandleKey(GesResolvedType type, GesSchemaParameters? parameters, GesHandle handle, bool part)
    {
        var key = part ? handle.Part : handle.Id;
        if (type.IdForm is { } form) return key.ValueKind == GesBytecodeTypeKind.Text && form.Accepts(key.AsText()) ? null : FieldType;
        if (type.Kind == GesSchemaTypeKind.Text)
            return key.ValueKind != GesBytecodeTypeKind.Text ? FieldType : Utf8(type, key.AsText());
        if (key.ValueKind != GesBytecodeTypeKind.Integer) return FieldType;
        return Numeric(type.Constraints, parameters, true, key.AsInteger(), key.AsInteger());
    }

    // A tag of the type's members within its maximum length.
    internal static string? Tag(GesResolvedType type, string name)
        => type.Tags is not null && Array.IndexOf(type.Tags, name) < 0 ? FieldType : Utf8(type, name);

    // A number against integer, wrapping and bound constraints; a bound whose parameter has no value is not checked.
    internal static string? Numeric(GesResolvedConstraints constraints, GesSchemaParameters? parameters, bool isInteger, long integer, double number)
    {
        if (constraints.Integer)
        {
            if (!isInteger && (number != Math.Floor(number) || number >= 9223372036854775808d || number < -9223372036854775808d)) return FieldType;
            if (!isInteger) integer = (long)number;
            isInteger = true;
        }

        if (constraints.Wrapping) return !isInteger && (double.IsNaN(number) || double.IsInfinity(number)) ? OutOfRange : null;
        return InRange(constraints, parameters, isInteger, integer, number) ? null : OutOfRange;
    }

    // Whether a number lies within the bounds that have a value: an integer compares exactly, any other in binary64.
    private static bool InRange(GesResolvedConstraints constraints, GesSchemaParameters? parameters, bool isInteger, long integer, double number)
        => !(Bound(constraints.Lower, parameters) is { } lower && Below(isInteger, integer, number, lower))
            && !(Bound(constraints.Upper, parameters) is { } upper && Above(isInteger, integer, number, upper));

    // The wire code with which encoding refuses a number, or null (specs/Schemas.md#message-check). A number that encoding rounds,
    // to a step or to binary64, is none; only its range counts, which holds before it is rounded.
    internal static string? WireNumber(GesResolvedConstraints constraints, GesSchemaParameters? parameters, bool isInteger, long integer, double number)
    {
        if (constraints.Step is { } step)
        {
            if (isInteger && integer is >= (1L << 53) or <= -(1L << 53)) return GesWireException.OutOfRange;
            if (isInteger) number = integer;
            if (double.IsNaN(number) || double.IsInfinity(number) || !GesWireRules.IsWithinSteps(number, step.Value)) return GesWireException.OutOfRange;
            isInteger = false;
        }
        else if (constraints.Integer)
        {
            if (!isInteger)
            {
                if (double.IsNaN(number) || number != Math.Floor(number) || number is >= 9223372036854775808d or < -9223372036854775808d) return GesWireException.NotRepresentable;
                integer = (long)number;
                isInteger = true;
            }
        }
        else
        {
            if (isInteger)
            {
                number = integer;
                if (number >= 9223372036854775808d || (long)number != integer) return GesWireException.NotRepresentable;
                isInteger = false;
            }

            if (double.IsNaN(number)) return GesWireException.NotRepresentable;
            // Only documents have a wrapping field without a step or integer, which no infinity fits.
            if (constraints.Wrapping && double.IsInfinity(number)) return GesWireException.OutOfRange;
        }

        return constraints.Wrapping || InRange(constraints, parameters, isInteger, integer, number) ? null : GesWireException.OutOfRange;
    }

    private static bool Below(bool isInteger, long integer, double number, GesSchemaDecimal bound)
        => isInteger ? GesSchemaBinder.Compare(new GesSchemaDecimal(integer, 0), bound) < 0 : number < Binary(bound);

    private static bool Above(bool isInteger, long integer, double number, GesSchemaDecimal bound)
        => isInteger ? GesSchemaBinder.Compare(new GesSchemaDecimal(integer, 0), bound) > 0 : number > Binary(bound);

    // The binary64 of an exact decimal. When the digits and the power of ten are exact in binary64, as those of nearly every bound,
    // one division or multiplication rounds correctly, so no text is read.
    internal static double Binary(GesSchemaDecimal value)
    {
        if (value.Significand is < -(1L << 53) or > (1L << 53) || value.Exponent is < -22 or > 22) return double.Parse(value.Canonical, CultureInfo.InvariantCulture);
        return value.Exponent < 0 ? value.Significand / PowersOfTen[-value.Exponent] : value.Significand * PowersOfTen[value.Exponent];
    }

    private static readonly double[] PowersOfTen =
    [
        1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22
    ];

    internal static GesSchemaDecimal? Bound(GesResolvedValue? value, GesSchemaParameters? parameters)
    {
        if (value is null) return null;
        if (!value.IsParameter) return value.Value;
        return parameters is not null && parameters.TryGet(value.Parameter, out var bound) ? bound.Number : null;
    }
}
