// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameEventScript.Syntax;
using Code = GameEventScript.Syntax.GesSchemaDiagnostic;

namespace GameEventScript.Api;

/// <summary>The parameter values of one binding.</summary>
public sealed class GesSchemaParameters
{
    internal readonly struct Value(GesSchemaDecimal number, GesQuantityUnit unit, bool isPercent, bool isLiteral)
    {
        internal GesSchemaDecimal Number { get; } = number;

        internal GesQuantityUnit Unit { get; } = unit;

        internal bool IsPercent { get; } = isPercent;

        // A literal says whether it is a percentage; a plain number is the ratio of either kind.
        internal bool IsLiteral { get; } = isLiteral;
    }

    private readonly Dictionary<string, Value> _values = new(StringComparer.Ordinal);

    /// <summary>Sets a parameter from a literal such as <c>5km</c> or <c>10%</c>, exactly as written.</summary>
    /// <param name="name">The parameter's name.</param>
    /// <param name="literal">The literal.</param>
    /// <returns>This instance.</returns>
    /// <exception cref="GesSchemaException">The text is no exact finite literal (<c>schema.syntax</c>).</exception>
    public GesSchemaParameters With(string name, string literal)
    {
        if (literal is null) throw new ArgumentNullException(nameof(literal));
        var read = GesSchemaLiterals.Read(literal, 0, literal.Length) ?? throw new GesSchemaException(Code.Syntax, "", 0, 0, "Expected an exact finite literal.");
        _values[name] = new Value(read.Value, read.Unit, read.IsPercent, isLiteral: true);
        return this;
    }

    /// <summary>Sets a parameter to an integer.</summary>
    /// <param name="name">The parameter's name.</param>
    /// <param name="value">The value in base units.</param>
    /// <param name="unit">The unit.</param>
    /// <returns>This instance.</returns>
    public GesSchemaParameters With(string name, long value, GesQuantityUnit unit = GesQuantityUnit.UnitNone)
    {
        _values[name] = new Value(new GesSchemaDecimal(value, 0), unit, isPercent: false, isLiteral: false);
        return this;
    }

    /// <summary>Sets a parameter to a Binary64, which converts through its shortest roundtrip text.</summary>
    /// <param name="name">The parameter's name.</param>
    /// <param name="value">The value in base units.</param>
    /// <param name="unit">The unit.</param>
    /// <returns>This instance.</returns>
    /// <exception cref="GesSchemaException">The value is not finite (<c>schema.invalidBound</c>).</exception>
    public GesSchemaParameters With(string name, double value, GesQuantityUnit unit = GesQuantityUnit.UnitNone)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) throw new GesSchemaException(Code.InvalidBound, "", 0, 0, "Expected a finite value.");
        _values[name] = new Value(Shortest(value), unit, isPercent: false, isLiteral: false);
        return this;
    }

    internal bool TryGet(string name, out Value value) => _values.TryGetValue(name, out value);

    // The shortest decimal that reads back to the same Binary64.
    private static GesSchemaDecimal Shortest(double value)
    {
        for (var digits = 0; digits < 17; digits++)
        {
            var text = value.ToString("E" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            if (double.Parse(text, CultureInfo.InvariantCulture) != value) continue;
            return GesSchemaLiterals.Read(text, 0, text.Length)!.Value.Value;
        }

        throw new ArgumentException("Expected a finite value.", nameof(value));
    }
}

internal enum GesSchemaNodeKind : byte
{
    Boolean,
    Integer,
    Quantized,
    Float,
    Tag,
    Text,
    List,
    Group,
    Union,
    Nothing,
    // One bit per member of a :Flags set, in declared order, as one mask of Width bits.
    Flags
}

// One field of a bound layout. A subtree occupies consecutive nodes, and Next is the first node after it. After is where
// writing goes on: the same, except that the end of a union alternative continues behind the union. IsTagText marks a Text
// on the wire that holds a tag name, for a Tag with a max instead of a set.
internal struct GesSchemaNode
{
    internal GesSchemaNodeKind Kind;
    internal bool Optional;
    internal bool Key;
    internal bool Wrapping;
    internal bool HasRange;
    internal bool IsTagBit;
    internal bool IsTagText;

    // A handle group of a keyed type, whose version is its own.
    internal bool KeyedHandle;

    // The projection a handle group reads through; null for the full state.
    internal string? HandleView;

    // A record of a packed schema, whose delta is its whole word.
    internal bool Packed;
    // A :Bytes max n: a Text on the wire whose bytes need not be UTF-8.
    internal bool IsBytes;
    // A Text whose white space at both ends a network with `trim text from client` removes: neither untrimmed nor the id or
    // part of a handle (specs/Network.md#trimmed-text).
    internal bool Trimmed;
    // The form of a Text that is the id of several values, of which only the canonical text is valid; null for any other.
    internal GesIdForm? IdForm;
    // Bytes of exactly MaxCount bytes without a count, such as the hash version of a handle, or a fixed List of exactly
    // MaxCount elements; Width is 0.
    internal bool Fixed;
    // The `depth` of a recursive List at its deepest level, which holds no element; 0 otherwise.
    internal int DepthLimit;
    internal int Width;
    internal int Next;
    internal int After;

    // The direct children of a group, which its delta has one change bit each for.
    internal int ChildCount;
    // A list whose single element type is a schema with a key has deltas by element, with positions of this width. Its
    // element is the next node and the element's key the one after that.
    internal bool KeyedElements;
    internal int PositionWidth;
    internal string Name;
    internal string Path;
    internal string[]? Tags;
    // The named tag set of a Tag, or null.
    internal string? TagSet;

    // Integer: its lower bound. Quantized: lowerN. The largest valid index; for a wrapping field the period is one more.
    internal long Lower;
    internal ulong MaxIndex;

    // The largest difference in indices of a `delta within` and the width of its range form; zero without one.
    internal ulong DeltaRange;
    internal int DeltaWidth;
    internal long P;
    internal double PBinary;
    internal double SBinary;
    internal double LowerValue;
    internal double UpperValue;
    internal long MaxCount;

    // What a value of this node is, for the value path.
    internal GesSchemaTypeKind ValueKind;
    internal GesQuantityUnit Unit;
    internal string SchemaName;

    // The value a value or document that leaves the field out takes, for the field's first node.
    internal GesResolvedDefault? Default;
}

/// <summary>A schema, message or message set bound to parameter values. Immutable; it can be shared between threads.</summary>
public sealed class GesBoundSchema
{
    private readonly Dictionary<string, int> _fields = new(StringComparer.Ordinal);

    internal GesBoundSchema(GesSchema schema, string name, GesSchemaKind kind, GesSchemaNode[] nodes, GesBoundSchema[] members, int memberWidth, long maxByteCount, ulong hash, ulong bindingHash)
    {
        Schema = schema;
        Name = name;
        Kind = kind;
        Nodes = nodes;
        Members = members;
        MemberWidth = memberWidth;
        MaxByteCount = maxByteCount;
        Hash = hash;
        BindingHash = bindingHash;
        for (var index = 0; index < nodes.Length; index++)
        {
            _fields[nodes[index].Path] = index;
            if (nodes[index].Trimmed) TrimmedEnd = index + 1;
        }

        var declarations = new List<GesResolvedDeclaration>();
        GesSchemaCanonical.Reach(schema.Declaration, declarations, new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer));
        foreach (var declaration in declarations)
        {
            if (declaration.Computed.Length > 0) Computed[declaration.Name] = declaration.Computed;
            if (declaration.OpenNames is { } names) (Open ??= new Dictionary<string, HashSet<string>>(StringComparer.Ordinal))[declaration.Name] = names;
        }
    }

    // The computed fields of every reached schema that has any, by schema name, which decoding derives.
    internal Dictionary<string, GesResolvedComputed[]> Computed { get; } = new(StringComparer.Ordinal);

    // The declared names of every reached open schema, by schema name; null without one. A value with another field has no encoding.
    internal Dictionary<string, HashSet<string>>? Open { get; private set; }

    /// <summary>Gets the description this binding comes from.</summary>
    public GesSchema Schema { get; }

    /// <summary>Gets the declaration's name.</summary>
    public string Name { get; }

    /// <summary>Gets the size of the largest encoding in bytes, of a full record or of a delta.</summary>
    public long MaxByteCount { get; }

    /// <summary>Gets the schema hash, independent of parameter values. A member of a bound message set carries the set's
    /// hash, since its records exist only within the set's encoding.</summary>
    public ulong Hash { get; }

    /// <summary>Gets the hash over the schema hash and the parameter values; a member of a bound message set carries the
    /// set's.</summary>
    public ulong BindingHash { get; }

    /// <summary>Gets whether the first field is a key that a reader can take first.</summary>
    public bool HasKey => Nodes.Length > 0 && Nodes[0].Key;

    internal GesSchemaKind Kind { get; }

    internal GesSchemaNode[] Nodes { get; }

    internal GesBoundSchema[] Members { get; }

    // The node after the last Text a network that trims its client's Texts trims; 0 without one (specs/Network.md#trimmed-text).
    internal int TrimmedEnd { get; }

    // Whether a record, a set's parameters and members included, can hold such a Text.
    internal bool HoldsTrimmed => TrimmedEnd > 0 || Array.Exists(Members, member => member.TrimmedEnd > 0);

    // The labels of a message's arguments, `_` for an unlabeled one.
    internal string[] Labels { get; init; } = [];

    internal int MemberWidth { get; }

    // The top-level fields with a change bit in a delta: all but the key.
    internal int DeltaFieldCount { get; init; }

    // The largest encoding of a schema or message in bits, which a message set adds its index to.
    internal long MaxBitCount { get; init; }

    /// <summary>Gets the handle of a field; resolve it once and reuse it.</summary>
    /// <param name="path">The path, such as <c>x</c>, <c>position.x</c>, <c>units[]</c>, <c>units[].name</c>, <c>#critical</c>, or <c>facing:Tag</c> for a union alternative.</param>
    /// <returns>The handle.</returns>
    /// <exception cref="ArgumentException">The field does not exist.</exception>
    public GesSchemaField Field(string path)
        => _fields.TryGetValue(path, out var index) ? new GesSchemaField(this, index) : throw new ArgumentException($"Field '{path}' does not exist.", nameof(path));

    /// <summary>Gets a member of a message set.</summary>
    /// <param name="name">The message's name.</param>
    /// <returns>The bound message.</returns>
    /// <exception cref="ArgumentException">The set has no such message.</exception>
    public GesBoundSchema Member(string name)
    {
        foreach (var member in Members)
            if (member.Name == name) return member;
        throw new ArgumentException($"Message '{name}' is not in this set.", nameof(name));
    }

    /// <summary>Gets a member's index, which selects it in a writer.</summary>
    /// <param name="name">The message's name.</param>
    /// <returns>The index in declared order.</returns>
    /// <exception cref="ArgumentException">The set has no such message.</exception>
    public int MemberIndex(string name)
    {
        for (var index = 0; index < Members.Length; index++)
            if (Members[index].Name == name) return index;
        throw new ArgumentException($"Message '{name}' is not in this set.", nameof(name));
    }
}

/// <summary>The handle of a field in a bound schema. Resolving it once makes further uses free of lookups.</summary>
public readonly struct GesSchemaField
{
    internal GesSchemaField(GesBoundSchema owner, int index)
    {
        Owner = owner;
        Index = index;
    }

    internal GesBoundSchema Owner { get; }

    internal int Index { get; }

    /// <summary>Gets the field's path.</summary>
    public string Path => Owner.Nodes[Index].Path;
}

/// <summary>Builds the layout of a declaration for fixed parameter values.</summary>
internal static class GesSchemaBinder
{
    internal const long MaximumByteCount = 67108864;
    private const long LargestSteps = 1L << 50;
    private const long LargestMultiple = 1L << 53;
    private const int MaximumFractionDigits = 15;
    private const int MaximumListNesting = 4;
    private const int MaximumNodeCount = 1048576;

    // The numbers of a numeric field, from literals alone or with parameter values. Parameters without a value leave the
    // checks that need them to binding.
    private sealed class Numeric
    {
        internal long Lower;
        internal long Upper;
        internal long P;
        internal int K;
        internal bool Known;
        internal ulong DeltaRange;
    }

    internal static void CheckLiterals(GesFileScope scope, GesResolvedConstraints constraints)
        => Compute(scope, constraints, null);

    private static Numeric Compute(GesFileScope scope, GesResolvedConstraints constraints, Func<GesResolvedValue, GesSchemaDecimal>? parameter)
    {
        var numeric = new Numeric();
        GesSchemaDecimal? lower = constraints.Lower is { } l ? (l.IsParameter ? parameter?.Invoke(l) : l.Value) : null;
        GesSchemaDecimal? upper = constraints.Upper is { } u ? (u.IsParameter ? parameter?.Invoke(u) : u.Value) : null;
        if (constraints.Step is { } step)
        {
            if (step.Value.Significand <= 0) throw scope.Error(Code.InvalidStep, step.Offset, "A step is positive.");
            var exponent = step.Value.Exponent;
            numeric.K = exponent < 0 ? -exponent : 0;
            if (numeric.K > MaximumFractionDigits) throw scope.Error(Code.TooWide, step.Offset, "A step has at most 15 fractional digits.");
            if (!TryScale(step.Value.Significand, exponent < 0 ? 0 : exponent, out numeric.P)) throw scope.Error(Code.TooWide, step.Offset, "A step is too large.");
            if (lower is { } first) numeric.Lower = Steps(scope, first, numeric, constraints.Lower!);
            if (upper is { } last) numeric.Upper = Steps(scope, last, numeric, constraints.Upper!);
            numeric.Known = lower.HasValue && upper.HasValue;
            if (numeric.Known && numeric.Lower >= numeric.Upper) throw scope.Error(Code.InvalidRange, constraints.Lower!.Offset, "A lower bound is below its upper bound.");
            if (constraints.Delta is { } delta)
            {
                if (delta.Value.Significand <= 0) throw scope.Error(Code.InvalidStep, delta.Offset, "A delta range is positive.");
                numeric.DeltaRange = (ulong)Steps(scope, delta.Value, numeric, delta);
            }
        }
        else if (constraints.Integer)
        {
            if (lower is { } first) numeric.Lower = Whole(scope, first, constraints.Lower!);
            if (upper is { } last) numeric.Upper = Whole(scope, last, constraints.Upper!);
            numeric.Known = lower.HasValue && upper.HasValue;
            if (numeric.Known && numeric.Lower >= numeric.Upper) throw scope.Error(Code.InvalidRange, constraints.Lower!.Offset, "A lower bound is below its upper bound.");
            if (constraints.Delta is { } delta)
            {
                if (delta.Value.Significand <= 0) throw scope.Error(Code.InvalidStep, delta.Offset, "A delta range is positive.");
                numeric.DeltaRange = (ulong)Whole(scope, delta.Value, delta);
            }
        }
        else
        {
            if (lower is { } first) CheckBinary(scope, first, constraints.Lower!);
            if (upper is { } last) CheckBinary(scope, last, constraints.Upper!);
            if (lower is { } from && upper is { } to && Compare(from, to) >= 0)
                throw scope.Error(Code.InvalidRange, constraints.Lower!.Offset, "A lower bound is below its upper bound.");
        }

        return numeric;
    }

    // A let is an integer when it is a whole unitless number within Int64, and otherwise a binary64 in base units, which must
    // keep its meaning there as a bound does.
    internal static bool CheckLet(GesFileScope scope, GesResolvedLet let)
    {
        if (let.Kind == GesSchemaTypeKind.Number && let.Value.Exponent >= 0 && TryScale(let.Value.Significand, let.Value.Exponent, out _)) return true;
        var binary = double.Parse(let.Value.Canonical, CultureInfo.InvariantCulture);
        if (double.IsInfinity(binary) || (binary == 0 && let.Value.Significand != 0))
            throw scope.Error(Code.TooWide, let.Offset, "A let lies beyond binary64.");
        return false;
    }

    // A numeric default lies in the range, a wrapping one below its upper bound, on the step and, for an integer field, is whole
    // within Int64; a fractional one keeps its meaning in binary64. Bounds that a parameter without a value decides stay unchecked.
    internal static void CheckDefault(GesFileScope scope, GesResolvedConstraints constraints, GesSchemaDecimal value, int offset, Func<GesResolvedValue, GesSchemaDecimal>? parameter)
    {
        if (constraints.Integer)
        {
            if (value.Exponent < 0 || !TryScale(value.Significand, value.Exponent, out _)) throw scope.Error(Code.InvalidDefault, offset, "The default of an integer field is whole and within Int64.");
        }
        else
        {
            var binary = double.Parse(value.Canonical, CultureInfo.InvariantCulture);
            if (double.IsInfinity(binary) || (binary == 0 && value.Significand != 0)) throw scope.Error(Code.TooWide, offset, "A default lies beyond binary64.");
        }

        GesSchemaDecimal? lower = constraints.Lower is { } l ? (l.IsParameter ? parameter?.Invoke(l) : l.Value) : null;
        GesSchemaDecimal? upper = constraints.Upper is { } u ? (u.IsParameter ? parameter?.Invoke(u) : u.Value) : null;
        if (lower is { } from && Compare(value, from) < 0) throw scope.Error(Code.InvalidDefault, offset, "A default lies within the field's range.");
        if (upper is { } to && Compare(value, to) is var order && (order > 0 || (order == 0 && constraints.Wrapping)))
            throw scope.Error(Code.InvalidDefault, offset, "A default lies within the field's range.");
        if (constraints.Step is { } step && step.Value.Significand > 0)
        {
            // value / step is whole: value · 10^k is a multiple of p for the step p · 10^-k.
            var exponent = step.Value.Exponent;
            var k = exponent < 0 ? -exponent : 0;
            var shift = value.Exponent + k;
            if (!TryScale(step.Value.Significand, exponent < 0 ? 0 : exponent, out var p) || shift < 0 || !TryScale(value.Significand, shift, out var scaled) || scaled % p != 0)
                throw scope.Error(Code.InvalidDefault, offset, "A default lies on the field's step.");
        }
    }

    // A fractional field compares in binary64, so its bounds must keep their meaning there.
    private static void CheckBinary(GesFileScope scope, GesSchemaDecimal value, GesResolvedValue origin)
    {
        var binary = double.Parse(value.Canonical, CultureInfo.InvariantCulture);
        if (double.IsInfinity(binary) || (binary == 0 && value.Significand != 0))
            throw scope.Error(Code.TooWide, origin.Offset, "A bound of a fractional field lies beyond binary64.");
    }

    // value / step as an exact integer within the limits.
    private static long Steps(GesFileScope scope, GesSchemaDecimal value, Numeric numeric, GesResolvedValue origin)
    {
        var shift = value.Exponent + numeric.K;
        if (shift < 0) throw scope.Error(Code.InvalidStep, origin.Offset, "A bound or delta range is a multiple of the step.");
        if (!TryScale(value.Significand, shift, out var scaled)) throw scope.Error(Code.TooWide, origin.Offset, "A value exceeds 2^50 steps.");
        if (scaled % numeric.P != 0) throw scope.Error(Code.InvalidStep, origin.Offset, "A bound or delta range is a multiple of the step.");
        var steps = scaled / numeric.P;
        if (steps > LargestSteps || steps < -LargestSteps || scaled > LargestMultiple || scaled < -LargestMultiple)
            throw scope.Error(Code.TooWide, origin.Offset, "A value exceeds 2^50 steps.");
        return steps;
    }

    private static long Whole(GesFileScope scope, GesSchemaDecimal value, GesResolvedValue origin)
    {
        if (value.Exponent < 0 || !TryScale(value.Significand, value.Exponent, out var whole))
            throw scope.Error(Code.InvalidBound, origin.Offset, "An integer bound is integral and within Int64.");
        return whole;
    }

    private static bool TryScale(long value, int power, out long result)
    {
        result = value;
        for (var index = 0; index < power && result != 0; index++)
        {
            if (result > long.MaxValue / 10 || result < long.MinValue / 10)
                return false;
            result *= 10;
        }

        return true;
    }

    internal static int Compare(GesSchemaDecimal left, GesSchemaDecimal right)
    {
        var (a, b) = (left.Significand, right.Significand);
        if (a == 0 || b == 0 || (a < 0) != (b < 0)) return a.CompareTo(b);
        var magnitude = Digits(a) + left.Exponent;
        var other = Digits(b) + right.Exponent;
        if (magnitude != other) return (a > 0) == (magnitude > other) ? 1 : -1;
        var common = Math.Min(left.Exponent, right.Exponent);
        var order = Magnitude(a, left.Exponent - common).CompareTo(Magnitude(b, right.Exponent - common));
        return a > 0 ? order : -order;
    }

    // Equal magnitudes have at most 19 digits when scaled, which an UInt64 holds also where an Int64 does not.
    private static ulong Magnitude(long value, int power)
    {
        var magnitude = value < 0 ? 0UL - unchecked((ulong)value) : (ulong)value;
        for (var index = 0; index < power; index++) magnitude *= 10;
        return magnitude;
    }

    private static int Digits(long value)
    {
        var digits = 1;
        while (value is >= 10 or <= -10)
        {
            value /= 10;
            digits++;
        }

        return digits;
    }

    // The width of n values given n - 1: the bit length.
    internal static int BitLength(ulong value)
    {
        var length = 0;
        while (value != 0)
        {
            value >>= 1;
            length++;
        }

        return length;
    }

    private sealed class Build
    {
        internal readonly List<GesSchemaNode> Nodes = [];
        internal readonly GesSchemaParameters Parameters;

        // How many records of each schema enclose the node being added, which a recursive List counts against its depth.
        internal readonly Dictionary<GesResolvedDeclaration, int> Levels = [];

        internal Build(GesSchemaParameters parameters) => Parameters = parameters;
    }

    // The values a document check uses must have their declared kind and unit, as at binding; others stay unchecked.
    internal static void CheckParameters(GesResolvedDeclaration root, GesSchemaParameters parameters)
    {
        var reached = new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer);
        GesSchemaCanonical.Reach(root, [], reached);
        foreach (var parameter in reached)
            if (parameters.TryGet(parameter.Key, out var value)) CheckKind(root, parameter.Key, parameter.Value, value);
    }

    // The same from the description, which holds the reached parameters already, so that checking a message allocates nothing.
    internal static void CheckParameters(GesSchema root, GesSchemaParameters parameters)
    {
        for (var index = 0; index < root.Parameters.Count; index++)
        {
            var parameter = root.Parameters[index];
            if (parameters.TryGet(parameter.Name, out var value)) CheckKind(root.Declaration, parameter.Name, parameter.Kind, parameter.Unit, value);
        }
    }

    private static void CheckKind(GesResolvedDeclaration root, string name, GesSchemaTypeSyntax declared, GesSchemaParameters.Value value)
        => CheckKind(root, name, declared.Kind, declared.Unit, value);

    private static void CheckKind(GesResolvedDeclaration root, string name, GesSchemaTypeKind kind, GesQuantityUnit unit, GesSchemaParameters.Value value)
    {
        var percentage = kind == GesSchemaTypeKind.Percentage;
        if (value.Unit != unit || (value.IsLiteral && value.IsPercent != percentage))
            throw root.Scope.Error(Code.UnitMismatch, root.Offset, $"Parameter '{name}' has another kind or unit.");
    }

    // A packed schema holds only fields of a fixed width that no parameter decides: integers and quantized numbers with a range,
    // Booleans, closed Tags, Flags and packed schemas, with neither `optional`, a key nor `delta within`. Its bits, those of
    // its record on the wire, fit its word. Nested packed schemas are checked first, since their bits count here. `known` holds the schemas
    // already checked; one of them without a width has an error or is incomplete, and so has none that holds it.
    internal static void CheckPacked(GesResolvedDeclaration declaration, HashSet<GesResolvedDeclaration> known)
    {
        if (!known.Add(declaration)) return;
        try { FindPackedWidth(declaration, known); }
        catch (GesSchemaException error) { declaration.Scope.Report(error); }
    }

    private static void FindPackedWidth(GesResolvedDeclaration declaration, HashSet<GesResolvedDeclaration> known)
    {
        var isWhole = !declaration.IsIncomplete;
        var scope = declaration.Scope;
        if (declaration.Computed.Length > 0) throw scope.Error(Code.PackedField, declaration.Computed[0].Offset, "A packed schema holds no computed field.");
        foreach (var field in declaration.Fields)
        {
            if (field.Marker != GesSchemaFieldMarker.None) throw scope.Error(Code.PackedField, field.Offset, $"A packed schema holds no {(field.Marker == GesSchemaFieldMarker.Key ? "key" : "optional field")}, since its width is fixed.");
            if (field.Alternatives.Length != 1) throw scope.Error(Code.PackedField, field.Offset, "A packed schema holds no union, since its width is fixed.");
            var type = field.Alternatives[0];
            var constraints = type.Constraints;
            var fixedNumber = type.Kind is GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity
                && constraints.Lower is { IsParameter: false } && constraints.Upper is { IsParameter: false } && constraints.Delta is null
                && (constraints.Integer || constraints.Step is { IsParameter: false });
            var accepted = type.Kind switch
            {
                GesSchemaTypeKind.Boolean or GesSchemaTypeKind.Flags => true,
                GesSchemaTypeKind.Tag => type.Tags is not null,
                GesSchemaTypeKind.Reference => type.Reference!.Packed,
                _ => fixedNumber
            };
            if (!accepted)
                throw scope.Error(Code.PackedField, type.Offset, "A packed field is an integer or quantized number with a range and no delta range, a Boolean, a closed Tag, Flags or a packed schema.");
            if (type.Kind != GesSchemaTypeKind.Reference) continue;
            CheckPacked(type.Reference!, known);
            isWhole &= type.Reference!.PackedWidth > 0;
        }

        if (!isWhole) return;
        var build = new Build(new GesSchemaParameters());
        foreach (var field in declaration.Fields) AddField(build, field.Scope, field, "", 0, top: false);
        var bits = 0;
        foreach (var node in build.Nodes) bits += node.Width;
        var width = declaration.Syntax.PackedWidth;
        if (bits > 64 || (width > 0 && bits > width))
            throw scope.Error(Code.PackedTooWide, declaration.Syntax.PackedOffset, $"'{declaration.Name}' has {bits} bits, more than {(width > 0 ? width : 64)}.");
        declaration.PackedBits = bits;
        declaration.PackedWidth = width > 0 ? width : bits <= 8 ? 8 : bits <= 16 ? 16 : bits <= 32 ? 32 : 64;
    }

    // A reached type (asRoot false) keeps the anchors that the records enclosing it hold, which its root has checked.
    internal static GesBoundSchema Bind(GesResolvedDeclaration root, GesSchemaParameters parameters, bool asRoot = true)
    {
        if (root.Abstract) throw root.Scope.Error(Code.InvalidAbstract, root.Offset, $"'{root.Name}' is abstract; it is never encoded.");
        RefuseAddedFields(root);
        if (asRoot) GesSchemaAnchors.CheckRoot(root);
        var declarations = new List<GesResolvedDeclaration>();
        var reached = new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer);
        GesSchemaCanonical.Reach(root, declarations, reached);
        var hash = GesSchemaCanonical.Hash(GesSchemaCanonical.Form(root));
        var lines = new StringBuilder(GesSchemaCanonical.Hex(hash)).Append('\n');
        foreach (var parameter in reached)
        {
            if (!parameters.TryGet(parameter.Key, out var value))
                throw root.Scope.Error(Code.UnknownName, root.Offset, $"Parameter '{parameter.Key}' has no value.");
            CheckKind(root, parameter.Key, parameter.Value, value);
            lines.Append(parameter.Key).Append(' ').Append(value.Number.Canonical).Append('\n');
        }

        var bindingHash = GesSchemaCanonical.Hash(lines.ToString());
        if (root.Kind == GesSchemaKind.Messages)
        {
            var members = new GesBoundSchema[root.Members.Length];
            var largest = 0L;
            for (var index = 0; index < members.Length; index++)
            {
                members[index] = BindNodes(root.Members[index], parameters, hash, bindingHash);
                largest = Math.Max(largest, members[index].MaxBitCount);
            }

            // The set's parameters come first, then the member index and the message.
            var own = BindNodes(root, parameters, hash, bindingHash);
            var width = BitLength((ulong)members.Length - 1);
            var total = own.MaxBitCount + largest + width;
            if (total > MaximumByteCount * 8) throw root.Scope.Error(Code.TooLarge, root.Offset, $"The largest encoding of '{root.Name}' exceeds {MaximumByteCount} bytes.");
            return new GesBoundSchema(root.Public, root.Name, root.Kind, own.Nodes, members, width, (total + 7) / 8, hash, bindingHash) { Labels = own.Labels, MaxBitCount = total };
        }

        return BindNodes(root, parameters, hash, bindingHash);
    }

    // The nodes of one handle type on its own, with its version when it has one: the group, the id or the root's id, the
    // version and the part of a type with a part, as a field of the type would hold them. Generation lays them out.
    internal static GesSchemaNode[] BindHandle(GesResolvedHandle handle)
    {
        var build = new Build(new GesSchemaParameters());
        var type = new GesResolvedType { Kind = GesSchemaTypeKind.Handle, Handle = handle, Versioned = handle.Versioned, ReferenceName = handle.Name, Offset = handle.Offset };
        AddType(build, handle.Scope, type, handle.Name, "@" + handle.Name, false, false, 0);
        var nodes = build.Nodes.ToArray();
        Seal(nodes);
        return nodes;
    }

    // The nodes of the value of an id of several values: the List and its element, or the fields of the record.
    internal static GesSchemaNode[] BindId(GesFileScope scope, GesResolvedType type)
    {
        var build = new Build(new GesSchemaParameters());
        if (type.Reference is { } record)
            foreach (var field in record.Fields) AddField(build, field.Scope, field, "", 0, top: false);
        else AddType(build, scope, type, "", "", false, false, 0);
        var nodes = build.Nodes.ToArray();
        Seal(nodes);
        return nodes;
    }

    private static GesBoundSchema BindNodes(GesResolvedDeclaration declaration, GesSchemaParameters parameters, ulong hash, ulong bindingHash)
    {
        var inner = new Build(parameters);
        inner.Levels[declaration] = 1;
        foreach (var field in declaration.Fields) AddField(inner, field.Scope, field, "", 0, top: true);
        foreach (var tag in declaration.Tags)
            inner.Nodes.Add(new GesSchemaNode { Kind = GesSchemaNodeKind.Boolean, IsTagBit = true, Width = 1, Name = tag, Path = "#" + tag, Next = inner.Nodes.Count + 1, SchemaName = "" });
        var nodes = inner.Nodes.ToArray();
        Seal(nodes);
        var bits = Cost(nodes, 0, nodes.Length);
        // A packed record's delta is a change bit and its whole word.
        if (declaration.Kind == GesSchemaKind.Schema) bits = Math.Max(bits, declaration.PackedWidth > 0 ? 1 + bits : DeltaCost(nodes));
        if (bits > MaximumByteCount * 8) throw declaration.Scope.Error(Code.TooLarge, declaration.Offset, $"The largest encoding of '{declaration.Name}' exceeds {MaximumByteCount} bytes.");
        var labels = new string[declaration.Fields.Length];
        for (var index = 0; index < labels.Length; index++) labels[index] = declaration.Fields[index].Unlabeled ? "_" : declaration.Fields[index].Name;
        return new GesBoundSchema(declaration.Public, declaration.Name, declaration.Kind, nodes, [], 0, (bits + 7) / 8, hash, bindingHash)
        {
            Labels = labels,
            DeltaFieldCount = CountFields(nodes, nodes.Length > 0 && nodes[0].Key ? nodes[0].Next : 0, nodes.Length),
            MaxBitCount = bits
        };
    }

    private static int CountFields(GesSchemaNode[] nodes, int start, int end)
    {
        var count = 0;
        for (var index = start; index < end; index = nodes[index].Next) count++;
        return count;
    }

    private static void Seal(GesSchemaNode[] nodes)
    {
        for (var index = 0; index < nodes.Length; index++)
        {
            nodes[index].After = nodes[index].Next;
            if (nodes[index].Kind == GesSchemaNodeKind.Group) nodes[index].ChildCount = CountFields(nodes, index + 1, nodes[index].Next);
        }

        for (var union = 0; union < nodes.Length; union++)
        {
            if (nodes[union].Kind != GesSchemaNodeKind.Union) continue;
            for (var alternative = union + 1; alternative < nodes[union].Next; alternative = nodes[alternative].Next)
            {
                var end = nodes[alternative].Next;
                for (var index = alternative; index < end; index++)
                    if (nodes[index].After == end) nodes[index].After = nodes[union].After;
            }
        }
    }

    // The largest delta in bits: the key, then a change bit and the largest payload of each field.
    private static long DeltaCost(GesSchemaNode[] nodes)
    {
        var start = nodes.Length > 0 && nodes[0].Key ? nodes[0].Next : 0;
        return Math.Min(MaximumByteCount * 8 + 1, (start == 0 ? 0 : nodes[0].Width) + DeltaCost(nodes, start, nodes.Length));
    }

    private static long DeltaCost(GesSchemaNode[] nodes, int start, int end)
    {
        var limit = MaximumByteCount * 8 + 1;
        long total = 0;
        for (var index = start; index < end; index = nodes[index].Next)
        {
            var payload = PayloadCost(nodes, index);
            if (nodes[index].Optional) payload = 1 + Math.Max(payload, FullCost(nodes, index));
            total = Math.Min(limit, total + 1 + payload);
        }

        return total;
    }

    private static long PayloadCost(GesSchemaNode[] nodes, int index)
    {
        ref readonly var node = ref nodes[index];
        switch (node.Kind)
        {
            case GesSchemaNodeKind.Boolean or GesSchemaNodeKind.Nothing:
                return 0;
            case GesSchemaNodeKind.Group when node.Packed:
                return FullCost(nodes, index);
            case GesSchemaNodeKind.Group:
                return DeltaCost(nodes, index + 1, node.Next);
            case GesSchemaNodeKind.List when node.KeyedElements:
                return KeyedListCost(nodes, index);
            case GesSchemaNodeKind.Union:
                long largest = 0;
                for (var alternative = index + 1; alternative < node.Next; alternative = nodes[alternative].Next)
                    largest = Math.Max(largest, Math.Max(FullCost(nodes, alternative), PayloadCost(nodes, alternative)));
                return node.Width + largest;
            default:
                return node.DeltaRange > 0 ? 1 + Math.Max(node.DeltaWidth, node.Width) : FullCost(nodes, index);
        }
    }

    // The form bit and the larger form: three counts, and a position and the larger of an element and its delta for each.
    private static long KeyedListCost(GesSchemaNode[] nodes, int index)
    {
        var limit = MaximumByteCount * 8 + 1;
        ref readonly var node = ref nodes[index];
        var delta = DeltaCost(nodes, nodes[index + 2].Next, nodes[index + 1].Next);
        var each = node.PositionWidth + Math.Max(Cost(nodes, index + 1, node.Next), delta);
        var byElement = (3L * node.Width) + (Math.Min(node.MaxCount, (limit / Math.Max(each, 1)) + 1) * each);
        return Math.Min(limit, 1 + Math.Max(FullCost(nodes, index), byElement));
    }

    // The full encoding of a value, without its presence bit.
    private static long FullCost(GesSchemaNode[] nodes, int index) => Cost(nodes, index, nodes[index].Next) - (nodes[index].Optional ? 1 : 0);

    // The largest encoding in bits. Sums stop growing beyond the limit, so nothing overflows.
    private static long Cost(GesSchemaNode[] nodes, int start, int end)
    {
        var limit = MaximumByteCount * 8 + 1;
        long full = 0;
        for (var index = start; index < end; index = nodes[index].Next)
        {
            ref readonly var node = ref nodes[index];
            long field;
            switch (node.Kind)
            {
                case GesSchemaNodeKind.Boolean:
                    field = 1;
                    break;
                case GesSchemaNodeKind.Text:
                    field = node.Width + Math.Min(node.MaxCount, limit) * 8;
                    break;
                case GesSchemaNodeKind.List:
                    var element = Cost(nodes, index + 1, node.Next);
                    field = node.Width + (element == 0 ? 0 : Math.Min(node.MaxCount, limit / Math.Max(element, 1) + 1) * element);
                    break;
                case GesSchemaNodeKind.Group:
                    field = Cost(nodes, index + 1, node.Next);
                    break;
                case GesSchemaNodeKind.Union:
                    long largest = 0;
                    for (var alternative = index + 1; alternative < node.Next; alternative = nodes[alternative].Next)
                        largest = Math.Max(largest, Cost(nodes, alternative, nodes[alternative].Next));
                    field = node.Width + largest;
                    break;
                default:
                    field = node.Width;
                    break;
            }

            if (node.Optional) field++;
            full = Math.Min(full + field, limit);
        }

        return full;
    }

    private static void AddField(Build build, GesFileScope scope, GesResolvedField field, string prefix, int lists, bool top)
    {
        var path = prefix.Length == 0 ? field.Name : prefix + "." + field.Name;
        var index = build.Nodes.Count;
        AddUnion(build, scope, field.Alternatives, field.Name, path, field.Marker == GesSchemaFieldMarker.Optional, top && field.Marker == GesSchemaFieldMarker.Key, lists);
        if (field.Default is not { } fallback) return;
        if (fallback.Kind == GesSchemaDefaultKind.Number) CheckDefault(scope, DefaultConstraints(field), fallback.Value, fallback.Offset, Bound(build));
        else if (fallback.Kind == GesSchemaDefaultKind.Record) CheckRecord(build, scope, fallback);
        var node = build.Nodes[index];
        node.Default = fallback;
        build.Nodes[index] = node;
    }

    // The constraints a number default meets: those of the field's type, or of a fixed List's element it fills.
    private static GesResolvedConstraints DefaultConstraints(GesResolvedField field)
    {
        var type = field.Alternatives[0];
        return type.Exact ? type.Element![0].Constraints : type.Constraints;
    }

    // The numbers of a record literal against the bounds its parameters decide.
    private static void CheckRecord(Build build, GesFileScope scope, GesResolvedDefault fallback)
    {
        foreach (var entry in fallback.Entries)
            if (entry.Value.Kind == GesSchemaDefaultKind.Number) CheckDefault(scope, DefaultConstraints(entry.Field), entry.Value.Value, entry.Value.Offset, Bound(build));
            else if (entry.Value.Kind == GesSchemaDefaultKind.Record) CheckRecord(build, scope, entry.Value);
    }

    private static void AddUnion(Build build, GesFileScope scope, GesResolvedType[] alternatives, string name, string path, bool optional, bool key, int lists)
    {
        if (alternatives.Length == 1)
        {
            AddType(build, scope, alternatives[0], name, path, optional, key, lists);
            return;
        }

        CheckNodeCount(build, scope, alternatives[0].Offset);
        var index = build.Nodes.Count;
        var maxIndex = (ulong)alternatives.Length - 1;
        build.Nodes.Add(new GesSchemaNode { Kind = GesSchemaNodeKind.Union, Name = name, Path = path, Optional = optional, MaxIndex = maxIndex, Width = BitLength(maxIndex), SchemaName = "" });
        var quantities = 0;
        foreach (var alternative in alternatives)
            if (alternative.Kind == GesSchemaTypeKind.Quantity) quantities++;
        foreach (var alternative in alternatives)
        {
            var alternativePath = path + ":" + GesSchemaType.AlternativeTypeName(alternative.Kind, alternative.ReferenceName, alternative.Unit, quantities > 1);
            if (alternative.Kind == GesSchemaTypeKind.Nothing)
            {
                CheckNodeCount(build, scope, alternative.Offset);
                build.Nodes.Add(new GesSchemaNode { Kind = GesSchemaNodeKind.Nothing, ValueKind = GesSchemaTypeKind.Nothing, Name = name, Path = alternativePath, Next = build.Nodes.Count + 1, SchemaName = "" });
            }
            else AddType(build, scope, alternative, name, alternativePath, false, false, lists);
        }

        var added = build.Nodes[index];
        added.Next = build.Nodes.Count;
        build.Nodes[index] = added;
    }

    private static void AddType(Build build, GesFileScope scope, GesResolvedType type, string name, string path, bool optional, bool key, int lists)
    {
        CheckNodeCount(build, scope, type.Offset);
        var index = build.Nodes.Count;
        var node = new GesSchemaNode { Name = name, Path = path, Optional = optional, Key = key, ValueKind = type.Kind, Unit = type.Unit, SchemaName = "" };
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean:
                node.Kind = GesSchemaNodeKind.Boolean;
                node.Width = 1;
                break;
            case GesSchemaTypeKind.Number:
            case GesSchemaTypeKind.Percentage:
            case GesSchemaTypeKind.Quantity:
                Number(build, scope, type.Constraints, type.Offset, ref node);
                break;
            case GesSchemaTypeKind.Duration:
                // Each part the form holds, an integer over its bound; an exact Duration's milliseconds over its range.
                node.Kind = GesSchemaNodeKind.Group;
                build.Nodes.Add(node);
                for (var part = 0; part < 3; part++)
                {
                    if (!GesSchemaTemporal.Holds(type.DurationForm, part)) continue;
                    var bound = GesSchemaTemporal.PartBounds[part];
                    var exact = part == 2 && type.Constraints.Lower is not null;
                    var range = new GesResolvedConstraints
                    {
                        Integer = true,
                        Lower = new GesResolvedValue { Value = exact ? type.Constraints.Lower!.Value : new GesSchemaDecimal(-bound, 0), Offset = type.Offset },
                        Upper = new GesResolvedValue { Value = exact ? type.Constraints.Upper!.Value : new GesSchemaDecimal(bound, 0), Offset = type.Offset }
                    };
                    AddAxis(build, scope, GesSchemaTemporal.PartNames[part], range, path, type.Offset);
                }

                break;
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal):
                // The count as an integer with a range: `between`, or the full range of the type (specs/Schemas.md#date-and-time).
                var lower = type.Constraints.Lower?.Value ?? new GesSchemaDecimal(GesSchemaTemporal.Lower(temporal), 0);
                var upper = type.Constraints.Upper?.Value ?? new GesSchemaDecimal(GesSchemaTemporal.Upper(temporal), 0);
                var counts = new GesResolvedConstraints { Integer = true, Lower = new GesResolvedValue { Value = lower, Offset = type.Offset }, Upper = new GesResolvedValue { Value = upper, Offset = type.Offset } };
                Number(build, scope, counts, type.Offset, ref node);
                break;
            case GesSchemaTypeKind.Tag:
                if (type.Tags is null)
                {
                    if (type.Max is not { } tagMax) throw scope.Error(Code.NotEncodable, type.Offset, "A Tag without a set or max has no hard limit.");
                    node.Kind = GesSchemaNodeKind.Text;
                    node.IsTagText = true;
                    node.MaxCount = tagMax;
                    node.Width = BitLength((ulong)tagMax);
                    break;
                }

                node.Kind = GesSchemaNodeKind.Tag;
                node.Tags = type.Tags;
                node.TagSet = type.TagSet.Length > 0 ? type.TagSet : null;
                node.MaxIndex = (ulong)type.Tags.Length - 1;
                node.Width = BitLength(node.MaxIndex);
                break;
            case GesSchemaTypeKind.Flags:
                node.Kind = GesSchemaNodeKind.Flags;
                node.Tags = type.Tags;
                node.Width = type.Tags!.Length;
                node.MaxIndex = node.Width == 64 ? ulong.MaxValue : (1UL << node.Width) - 1;
                break;
            case GesSchemaTypeKind.Text or GesSchemaTypeKind.Bytes:
                if (type.Max is not { } textMax) throw scope.Error(Code.NotEncodable, type.Offset, $"A {type.Kind} without max has no hard limit.");
                node.Kind = GesSchemaNodeKind.Text;
                node.IsBytes = type.Kind == GesSchemaTypeKind.Bytes;
                node.Trimmed = !node.IsBytes && !type.Untrimmed;
                node.MaxCount = textMax;
                node.Width = BitLength((ulong)textMax);
                break;
            case GesSchemaTypeKind.List when type.Recursion is { } recursion && build.Levels.TryGetValue(recursion, out var reached) && reached >= type.Depth:
                // The deepest level of a recursive List holds no element: it is empty, so it takes no bits and no list nesting.
                node.Kind = GesSchemaNodeKind.List;
                node.DepthLimit = type.Depth;
                build.Nodes.Add(node);
                break;
            case GesSchemaTypeKind.List:
                if (type.Element is not { } element || type.Max is not { } listMax) throw scope.Error(Code.NotEncodable, type.Offset, "A List without element type and max has no hard limit.");
                if (lists >= MaximumListNesting) throw scope.Error(Code.NotEncodable, type.Offset, $"Lists nest at most {MaximumListNesting} levels for encoding.");
                node.Kind = GesSchemaNodeKind.List;
                node.MaxCount = listMax;
                node.Fixed = type.Exact;
                node.Width = type.Exact ? 0 : BitLength((ulong)listMax);
                node.KeyedElements = element.Length == 1 && element[0].Kind == GesSchemaTypeKind.Reference && element[0].Reference!.Fields.Length > 0 && element[0].Reference!.Fields[0].Marker == GesSchemaFieldMarker.Key;
                if (type.Exact && node.KeyedElements) throw scope.Error(Code.InvalidConstraint, type.Offset, "A List of keyed records has a count; it cannot be fixed.");
                node.PositionWidth = BitLength((ulong)listMax - 1);
                build.Nodes.Add(node);
                AddUnion(build, scope, element, "[]", path + "[]", false, false, lists + 1);
                if (!HasBits(build.Nodes, index + 1)) throw scope.Error(Code.NotEncodable, type.Offset, "A List element without bits has a count that no data limits.");
                break;
            case GesSchemaTypeKind.Dice:
                if (type.Max is not { } diceMax) throw scope.Error(Code.NotEncodable, type.Offset, "A Dice without max has no hard limit.");
                if (lists >= MaximumListNesting) throw scope.Error(Code.NotEncodable, type.Offset, $"Lists nest at most {MaximumListNesting} levels for encoding.");
                CheckDice(scope, type.Constraints, type.Offset, Bound(build));
                node.Kind = GesSchemaNodeKind.List;
                node.MaxCount = diceMax;
                node.Width = BitLength((ulong)diceMax);
                build.Nodes.Add(node);
                CheckNodeCount(build, scope, type.Offset);
                var roll = new GesSchemaNode { Name = "[]", Path = path + "[]", ValueKind = GesSchemaTypeKind.Number, SchemaName = "", Next = index + 2 };
                Number(build, scope, RollConstraints(type.Constraints), type.Offset, ref roll);
                build.Nodes.Add(roll);
                break;
            case GesSchemaTypeKind.Point:
            case GesSchemaTypeKind.Vector:
                node.Kind = GesSchemaNodeKind.Group;
                build.Nodes.Add(node);
                AddAxes(build, scope, type, path, "xyz");
                break;
            case GesSchemaTypeKind.Box:
                // Two corners of the axes of the block, each a Point; the value orders them.
                node.Kind = GesSchemaNodeKind.Group;
                build.Nodes.Add(node);
                AddCorner(build, scope, type, "lower", path + ".lower", "xyz");
                AddCorner(build, scope, type, "upper", path + ".upper", "xyz");
                break;
            case GesSchemaTypeKind.Disc:
                // A centre Point in the plane z = 0 and a radius, of the axes of the block.
                node.Kind = GesSchemaNodeKind.Group;
                build.Nodes.Add(node);
                AddCorner(build, scope, type, "center", path + ".center", "xy");
                AddAxes(build, scope, type, path, "radius");
                break;
            case GesSchemaTypeKind.Poly:
                // A List of Points in the plane z = 0.
                if (type.Max is not { } polyMax) throw scope.Error(Code.NotEncodable, type.Offset, "A Poly without max has no hard limit.");
                if (lists >= MaximumListNesting) throw scope.Error(Code.NotEncodable, type.Offset, $"Lists nest at most {MaximumListNesting} levels for encoding.");
                node.Kind = GesSchemaNodeKind.List;
                node.MaxCount = polyMax;
                node.Width = BitLength((ulong)polyMax);
                node.PositionWidth = BitLength((ulong)polyMax - 1);
                build.Nodes.Add(node);
                AddCorner(build, scope, type, "[]", path + "[]", "xy");
                if (!HasBits(build.Nodes, index + 1)) throw scope.Error(Code.NotEncodable, type.Offset, "A Poly point without bits has a count that no data limits.");
                break;
            case GesSchemaTypeKind.Reference:
                node.Kind = GesSchemaNodeKind.Group;
                node.SchemaName = type.ReferenceName;
                node.Packed = type.Reference!.Packed;
                build.Nodes.Add(node);
                var reference = type.Reference!;
                build.Levels.TryGetValue(reference, out var level);
                build.Levels[reference] = level + 1;
                foreach (var field in reference.Fields) AddField(build, field.Scope, field, path, lists, top: false);
                if (level == 0) build.Levels.Remove(reference);
                else build.Levels[reference] = level;
                break;
            case GesSchemaTypeKind.Failure:
                // The tag of the closed set. With details of the schema that `with` names it is laid out like a record of two fields,
                // the tag and the details, which a failure may leave out (specs/Schemas.md#failures).
                if (type.Tags is null) throw scope.Error(Code.NotEncodable, type.Offset, "A :Failure without a set of tags has no hard limit and is only for documents and values.");
                if (type.Details is not [var details])
                {
                    node.Kind = GesSchemaNodeKind.Tag;
                    node.Tags = type.Tags;
                    node.MaxIndex = (ulong)type.Tags.Length - 1;
                    node.Width = BitLength(node.MaxIndex);
                    build.Nodes.Add(node);
                    break;
                }

                node.Kind = GesSchemaNodeKind.Group;
                build.Nodes.Add(node);
                AddType(build, scope, new GesResolvedType { Kind = GesSchemaTypeKind.Tag, Tags = type.Tags, Offset = type.Offset }, "tag", path + ".tag", false, false, lists);
                AddType(build, scope, details, "details", path + ".details", true, false, lists);
                break;
            case GesSchemaTypeKind.Handle:
                // The identity: the id, or the root id of a type with a root; the version for `~`, an attached type's its
                // root's; the part, if the type has one.
                var handle = type.Handle!;
                CheckRootReach(scope, handle, type.Offset, build.Levels.ContainsKey);
                node.Kind = GesSchemaNodeKind.Group;
                node.SchemaName = handle.Name;
                node.KeyedHandle = handle.IsKeyed;
                node.HandleView = type.Projection?.Name;
                build.Nodes.Add(node);
                var identity = handle.Root ?? handle;
                AddIdentity(build, identity, "id", path + ".id", lists);
                if (type.Versioned) AddVersion(build, handle.VersionOwner, path + ".version", lists);
                if (handle.HasPart) AddIdentity(build, handle, "part", path + ".part", lists);
                break;
            case GesSchemaTypeKind.Map when type.Handle is { } mapKey:
                // Entries in ascending key order, each an entry group of the key and the value.
                if (type.Max is not { } mapMax) throw scope.Error(Code.NotEncodable, type.Offset, "A Map without max has no hard limit.");
                if (lists >= MaximumListNesting) throw scope.Error(Code.NotEncodable, type.Offset, $"Lists nest at most {MaximumListNesting} levels for encoding.");
                node.Kind = GesSchemaNodeKind.List;
                node.MaxCount = mapMax;
                node.Width = BitLength((ulong)mapMax);
                node.PositionWidth = BitLength((ulong)mapMax - 1);
                build.Nodes.Add(node);
                CheckNodeCount(build, scope, type.Offset);
                var entry = build.Nodes.Count;
                build.Nodes.Add(new GesSchemaNode { Kind = GesSchemaNodeKind.Group, Name = "[]", Path = path + "[]", ValueKind = GesSchemaTypeKind.Map, SchemaName = "" });
                AddType(build, scope, new GesResolvedType { Kind = GesSchemaTypeKind.Handle, Handle = mapKey, ReferenceName = mapKey.Name, Offset = type.Offset }, "key", path + "[].key", false, false, lists + 1);
                AddUnion(build, scope, type.Element!, "value", path + "[].value", false, false, lists + 1);
                var entryNode = build.Nodes[entry];
                entryNode.Next = build.Nodes.Count;
                build.Nodes[entry] = entryNode;
                break;
            default:
                throw scope.Error(Code.NotEncodable, type.Offset, $"A {type.Kind} has no width and is only for documents.");
        }

        if (node.Kind is not (GesSchemaNodeKind.List or GesSchemaNodeKind.Group)) build.Nodes.Add(node);
        var added = build.Nodes[index];
        added.Next = build.Nodes.Count;
        build.Nodes[index] = added;
    }

    // The id or part of a handle, a number or a Text, which names an object exactly and so is never trimmed.
    private static void AddIdentity(Build build, GesResolvedHandle handle, string name, string path, int lists)
    {
        AddType(build, handle.Scope, handle.Id, name, path, false, false, lists);
        var added = build.Nodes[^1];
        added.Trimmed = false;
        added.IdForm = handle.Id.IdForm;
        build.Nodes[^1] = added;
    }

    // A handle's version: a revision as its integer, a hash as its bytes without a count.
    private static void AddVersion(Build build, GesResolvedHandle identity, string path, int lists)
    {
        if (identity.Revision is { } revision)
        {
            AddType(build, identity.Scope, revision, "version", path, false, false, lists);
            return;
        }

        CheckNodeCount(build, identity.Scope, identity.Offset);
        var length = identity.VersionKind == GesHandleVersionKind.Sha1 ? 20 : 32;
        build.Nodes.Add(new GesSchemaNode { Kind = GesSchemaNodeKind.Text, IsBytes = true, Fixed = true, MaxCount = length, Name = "version", Path = path, ValueKind = GesSchemaTypeKind.Bytes, SchemaName = "", Next = build.Nodes.Count + 1 });
    }

    // A handle of a type with a root reached from the state of its own root would repeat the root's identity in each element;
    // a relative encoding is an open point.
    private static void CheckRootReach(GesFileScope scope, GesResolvedHandle handle, int offset, Func<GesResolvedDeclaration, bool> enclosing)
    {
        if (handle.Root is { State: { } rootState } root && enclosing(rootState))
            throw scope.Error(Code.NotEncodable, offset, $"'@{handle.Name}' inside the state of its root '@{root.Name}' points into its own root's value; each element would repeat the root's identity, so it has no encoding.");
    }

    // Added fields have no encoding, since the other side of a connection cannot tell that it lacks them: the schema hashes leave them out
    // (specs/Schemas.md#added-fields). This is the one place that says so; everything behind it binds and encodes them like any field.
    internal static void RefuseAddedFields(GesResolvedDeclaration root)
    {
        foreach (var error in AddedFieldErrors(root)) throw error;
    }

    // The same while the set loads, with one error for each block.
    internal static void ReportAddedFields(GesResolvedDeclaration root)
    {
        try
        {
            foreach (var error in AddedFieldErrors(root)) root.Scope.Report(error);
        }
        catch (GesSchemaException error) { root.Scope.Report(error); }
    }

    private static List<GesSchemaException> AddedFieldErrors(GesResolvedDeclaration root)
    {
        var errors = new List<GesSchemaException>();
        var reached = new List<GesResolvedDeclaration>();
        GesSchemaCanonical.Reach(root, reached, new SortedDictionary<string, GesSchemaTypeSyntax>(GesText.ScalarComparer));
        foreach (var declaration in reached)
        {
            GesSourceLocation? block = null;
            foreach (var field in declaration.Added)
            {
                if (field.AddedBy == block) continue;
                block = field.AddedBy;
                errors.Add(field.Scope.Error(Code.NotEncodable, field.AddedAt,
                    $"'{root.Name}' cannot be encoded: this block adds fields to ':{declaration.Name}', {(declaration == root ? "and" : "which it reaches, and")} added fields have no encoding.",
                    declaration.Scope.Location(declaration.Offset)));
            }
        }

        return errors;
    }

    // The encodability of a wire root as far as it is known without parameter values: the same conditions as binding, in
    // the same depth-first order, so that `check` reports what binding would. Bounds that a parameter decides stay binding
    // errors.
    internal static void CheckEncodable(GesResolvedDeclaration root)
    {
        ReportAddedFields(root);
        var known = new HashSet<(GesResolvedDeclaration, int, int)>();
        var levels = new Dictionary<GesResolvedDeclaration, int>();
        if (root.Kind == GesSchemaKind.Messages)
        {
            CheckEncodable(root, 0, known, levels);
            foreach (var member in root.Members) CheckEncodable(member, 0, known, levels);
            return;
        }

        CheckEncodable(root, 0, known, levels);
    }

    private static void CheckEncodable(GesResolvedDeclaration declaration, int lists, HashSet<(GesResolvedDeclaration, int, int)> known, Dictionary<GesResolvedDeclaration, int> levels)
    {
        levels.TryGetValue(declaration, out var outer);
        if (known.Add((declaration, lists, outer + 1)))
        {
            levels[declaration] = outer + 1;
            // An added field is an error already.
            foreach (var field in declaration.Declared)
            {
                try
                {
                    if (field.Alternatives.Length == 1) CheckEncodable(field.Scope, field.Alternatives[0], lists, known, levels);
                    else
                        foreach (var alternative in field.Alternatives)
                            if (alternative.Kind != GesSchemaTypeKind.Nothing) CheckEncodable(field.Scope, alternative, lists, known, levels);
                }
                catch (GesSchemaException error) { field.Scope.Report(error); }
            }

            if (outer == 0) levels.Remove(declaration);
            else levels[declaration] = outer;
        }
    }

    private static void CheckEncodable(GesFileScope scope, GesResolvedType type, int lists, HashSet<(GesResolvedDeclaration, int, int)> known, Dictionary<GesResolvedDeclaration, int> levels)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean or GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector or GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc:
                if (type.Axes is { } axes)
                    foreach (var axis in axes) CheckWrapping(scope, axis.Constraints, type.Offset);
                break;
            case GesSchemaTypeKind.Poly:
                if (type.Max is null) throw scope.Error(Code.NotEncodable, type.Offset, "A Poly without max has no hard limit.");
                if (lists >= MaximumListNesting) throw scope.Error(Code.NotEncodable, type.Offset, $"Lists nest at most {MaximumListNesting} levels for encoding.");
                if (type.Axes is { } points)
                    foreach (var axis in points) CheckWrapping(scope, axis.Constraints, type.Offset);
                if (type.Axes is { Length: 0 }) throw scope.Error(Code.NotEncodable, type.Offset, "A Poly point without bits has a count that no data limits.");
                break;
            case GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity:
                CheckWrapping(scope, type.Constraints, type.Offset);
                break;
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal):
                break;
            case GesSchemaTypeKind.Tag:
                if (type.Tags is null && type.Max is null) throw scope.Error(Code.NotEncodable, type.Offset, "A Tag without a set or max has no hard limit.");
                break;
            case GesSchemaTypeKind.Flags:
                break;
            case GesSchemaTypeKind.Text or GesSchemaTypeKind.Bytes:
                if (type.Max is null) throw scope.Error(Code.NotEncodable, type.Offset, $"A {type.Kind} without max has no hard limit.");
                break;
            case GesSchemaTypeKind.List when type.Recursion is { } recursion && levels.TryGetValue(recursion, out var level) && level >= type.Depth:
                break;
            case GesSchemaTypeKind.List:
                if (type.Element is not { } element || type.Max is null) throw scope.Error(Code.NotEncodable, type.Offset, "A List without element type and max has no hard limit.");
                if (lists >= MaximumListNesting) throw scope.Error(Code.NotEncodable, type.Offset, $"Lists nest at most {MaximumListNesting} levels for encoding.");
                if (element.Length == 1) CheckEncodable(scope, element[0], lists + 1, known, levels);
                else
                    foreach (var alternative in element)
                        if (alternative.Kind != GesSchemaTypeKind.Nothing) CheckEncodable(scope, alternative, lists + 1, known, levels);
                if (!HasBits(element)) throw scope.Error(Code.NotEncodable, type.Offset, "A List element without bits has a count that no data limits.");
                break;
            case GesSchemaTypeKind.Dice:
                if (type.Max is null) throw scope.Error(Code.NotEncodable, type.Offset, "A Dice without max has no hard limit.");
                if (lists >= MaximumListNesting) throw scope.Error(Code.NotEncodable, type.Offset, $"Lists nest at most {MaximumListNesting} levels for encoding.");
                break;
            case GesSchemaTypeKind.Reference:
                CheckEncodable(type.Reference!, lists, known, levels);
                break;
            case GesSchemaTypeKind.Failure:
                if (type.Tags is null) throw scope.Error(Code.NotEncodable, type.Offset, "A :Failure without a set of tags has no hard limit and is only for documents and values.");
                if (type.Reference is { } details) CheckEncodable(details, lists, known, levels);
                break;
            case GesSchemaTypeKind.Handle:
                CheckRootReach(scope, type.Handle!, type.Offset, levels.ContainsKey);
                break;
            case GesSchemaTypeKind.Map when type.Handle is { } mapKey:
                if (type.Max is null) throw scope.Error(Code.NotEncodable, type.Offset, "A Map without max has no hard limit.");
                if (lists >= MaximumListNesting) throw scope.Error(Code.NotEncodable, type.Offset, $"Lists nest at most {MaximumListNesting} levels for encoding.");
                CheckRootReach(scope, mapKey, type.Offset, levels.ContainsKey);
                foreach (var alternative in type.Element!)
                    if (alternative.Kind != GesSchemaTypeKind.Nothing) CheckEncodable(scope, alternative, lists + 1, known, levels);
                break;
            default:
                throw scope.Error(Code.NotEncodable, type.Offset, $"A {type.Kind} has no width and is only for documents.");
        }
    }

    private static void CheckWrapping(GesFileScope scope, GesResolvedConstraints constraints, int offset)
    {
        if (constraints.Wrapping && constraints.Step is null && !constraints.Integer)
            throw scope.Error(Code.NotEncodable, offset, "A wrapping field without a step or integer has no index and is only for documents.");
    }

    // Whether an element takes bits whatever the parameters: only a Tag of one tag, a Nothing and a schema of such fields have none.
    private static bool HasBits(GesResolvedType[] alternatives) => alternatives.Length > 1 || HasBits(alternatives[0]);

    private static bool HasBits(GesResolvedType type)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Tag:
                return type.Tags is not { Length: 1 };
            case GesSchemaTypeKind.Nothing:
                return false;
            case GesSchemaTypeKind.Point or GesSchemaTypeKind.Vector or GesSchemaTypeKind.Box or GesSchemaTypeKind.Disc:
                return type.Axes is not { Length: 0 };
            case GesSchemaTypeKind.Reference:
                foreach (var field in type.Reference!.Fields)
                    if (field.Marker == GesSchemaFieldMarker.Optional || HasBits(field.Alternatives)) return true;
                // A broken field may have some.
                return type.Reference.IsIncomplete;
            default:
                return true;
        }
    }

    // References expand into nodes, so a small source can ask for more than any encoding holds.
    private static void CheckNodeCount(Build build, GesFileScope scope, int offset)
    {
        if (build.Nodes.Count >= MaximumNodeCount) throw scope.Error(Code.TooLarge, offset, $"A bound layout has at most {MaximumNodeCount} fields.");
    }

    private static bool HasBits(List<GesSchemaNode> nodes, int start)
    {
        for (var index = start; index < nodes.Count; index++)
            if (nodes[index].Width > 0 || nodes[index].Optional) return true;
        return false;
    }

    // The axes of a block among `all`, the letters x, y and z or the word radius, or each of them as a binary64 without one.
    private static void AddAxes(Build build, GesFileScope scope, GesResolvedType type, string path, string all)
    {
        var names = all == "radius" ? [all] : Array.ConvertAll(all.ToCharArray(), axis => axis.ToString());
        if (type.Axes is { } axes)
        {
            foreach (var axis in axes)
                if (Array.IndexOf(names, axis.Axis) >= 0) AddAxis(build, scope, axis.Axis, axis.Constraints, path, type.Offset);
            return;
        }

        var none = new GesResolvedConstraints();
        foreach (var axis in names) AddAxis(build, scope, axis, none, path, type.Offset);
    }

    // A corner of a Box, a point of a Poly or the centre of a Disc: a Point of the type's unit and axes.
    private static void AddCorner(Build build, GesFileScope scope, GesResolvedType type, string name, string path, string all)
    {
        CheckNodeCount(build, scope, type.Offset);
        var index = build.Nodes.Count;
        build.Nodes.Add(new GesSchemaNode { Kind = GesSchemaNodeKind.Group, Name = name, Path = path, ValueKind = GesSchemaTypeKind.Point, Unit = type.Unit, SchemaName = "" });
        AddAxes(build, scope, type, path, all);
        var corner = build.Nodes[index];
        corner.Next = build.Nodes.Count;
        build.Nodes[index] = corner;
    }

    private static void AddAxis(Build build, GesFileScope scope, string name, GesResolvedConstraints constraints, string path, int offset)
    {
        CheckNodeCount(build, scope, offset);
        var index = build.Nodes.Count;
        var node = new GesSchemaNode { Name = name, Path = path + "." + name, ValueKind = GesSchemaTypeKind.Number, SchemaName = "", Next = index + 1 };
        Number(build, scope, constraints, offset, ref node);
        build.Nodes.Add(node);
    }

    private static Func<GesResolvedValue, GesSchemaDecimal> Bound(Build build) => value =>
    {
        build.Parameters.TryGet(value.Parameter, out var bound);
        return bound.Number;
    };

    // The rolls of a Dice are positive Int32 values.
    private static GesResolvedConstraints RollConstraints(GesResolvedConstraints constraints) => new()
    {
        Integer = true,
        Lower = constraints.Lower ?? new GesResolvedValue { Value = new GesSchemaDecimal(1, 0) },
        Upper = constraints.Upper ?? new GesResolvedValue { Value = new GesSchemaDecimal(int.MaxValue, 0) }
    };

    internal static void CheckDice(GesFileScope scope, GesResolvedConstraints constraints, int offset, Func<GesResolvedValue, GesSchemaDecimal>? parameter)
    {
        var rolls = RollConstraints(constraints);
        var numeric = Compute(scope, rolls, parameter);
        if ((parameter is not null || !rolls.Lower!.IsParameter) && numeric.Lower < 1) throw scope.Error(Code.InvalidBound, offset, "A Dice roll is at least 1.");
        if ((parameter is not null || !rolls.Upper!.IsParameter) && numeric.Upper > int.MaxValue) throw scope.Error(Code.InvalidBound, offset, "A Dice roll fits Int32.");
    }

    private static void Number(Build build, GesFileScope scope, GesResolvedConstraints constraints, int offset, ref GesSchemaNode node)
    {
        var numeric = Compute(scope, constraints, Bound(build));
        node.HasRange = constraints.Lower is not null;
        node.Wrapping = constraints.Wrapping;
        if (constraints.Step is not null)
        {
            node.Kind = GesSchemaNodeKind.Quantized;
            node.P = numeric.P;
            TryScale(1, numeric.K, out var tenPower);
            node.PBinary = numeric.P;
            node.SBinary = tenPower;
            node.Lower = numeric.Lower;
            var span = (ulong)(numeric.Upper - numeric.Lower);
            node.MaxIndex = constraints.Wrapping ? span - 1 : span;
            node.Width = BitLength(node.MaxIndex);
            node.LowerValue = numeric.Lower * numeric.P / node.SBinary;
            node.UpperValue = numeric.Upper * numeric.P / node.SBinary;
        }
        else if (constraints.Integer)
        {
            node.Kind = GesSchemaNodeKind.Integer;
            node.Lower = numeric.Lower;
            if (node.HasRange)
            {
                var span = (ulong)numeric.Upper - (ulong)numeric.Lower;
                node.MaxIndex = constraints.Wrapping ? span - 1 : span;
                node.Width = BitLength(node.MaxIndex);
            }
            else
            {
                node.MaxIndex = ulong.MaxValue;
                node.Width = 64;
            }
        }
        else
        {
            if (constraints.Wrapping) throw scope.Error(Code.NotEncodable, offset, "A wrapping field without a step or integer has no index and is only for documents.");
            node.Kind = GesSchemaNodeKind.Float;
            node.Width = 64;
            if (node.HasRange)
            {
                node.LowerValue = Binary(constraints.Lower!, build);
                node.UpperValue = Binary(constraints.Upper!, build);
            }
        }

        if (constraints.Delta is not null)
        {
            node.DeltaRange = numeric.DeltaRange;
            node.DeltaWidth = BitLength(numeric.DeltaRange * 2);
            if (node.DeltaWidth >= node.Width) throw scope.Error(Code.InvalidConstraint, constraints.Delta.Offset, "A delta range is narrower than its field.");
        }
    }

    private static double Binary(GesResolvedValue value, Build build)
    {
        var number = value.Value;
        if (value.IsParameter)
        {
            build.Parameters.TryGet(value.Parameter, out var bound);
            number = bound.Number;
        }

        return double.Parse(number.Canonical, CultureInfo.InvariantCulture);
    }
}
