// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Text;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// The form of an id of several values (specs/Schemas.md#ids-of-several-values): a List that is a set, or the fields of a
/// record. Such an id is a Text everywhere, the canonical JSON of its value; only its type knows the form, converts between
/// the two and refuses every other spelling.
/// </summary>
internal sealed class GesIdForm
{
    /// <summary>The longest canonical text an id may have, in UTF-8 bytes.</summary>
    internal const int LargestLength = 4096;

    // A length beyond every limit, at which sums and products stop growing.
    private const long Unbounded = 1_000_000_000_000_000;

    // The bound layout of the value: the List and its element, or the fields of the record.
    private readonly GesSchemaNode[] _nodes;

    // The field names of a record as the text writes them, `"name":`, by node; empty for a set.
    private readonly byte[][] _names;

    internal GesIdForm(string recordName, GesSchemaNode[] nodes, string canonical)
    {
        RecordName = recordName;
        _nodes = nodes;
        Canonical = canonical;
        _names = new byte[IsSet ? 0 : nodes.Length][];
        for (var index = 0; index < _names.Length; index++) _names[index] = Encoding.UTF8.GetBytes("\"" + nodes[index].Name + "\":");
        MaxLength = IsSet ? Longest(0) : 2;
        if (IsSet) return;
        for (var index = 0; index < nodes.Length; index = nodes[index].Next)
            MaxLength = Math.Min(Unbounded, MaxLength + (index > 0 ? 1 : 0) + _names[index].Length + Longest(index));
    }

    // The schema whose record the id is, or empty for a set.
    internal string RecordName { get; }

    internal bool IsSet => RecordName.Length == 0;

    // The bound layout of the value, which generation layouts describe.
    internal GesSchemaNode[] Nodes => _nodes;

    // `set n type` or `record { field ; field }`, as the handle's canonical form writes it.
    internal string Canonical { get; }

    // The longest canonical text in UTF-8 bytes, which takes the place of a Text id's `max`.
    internal long MaxLength { get; }

    // Why a resolved type is no id of several values, naming the field; null when it is one.
    internal static string? Refusal(GesResolvedType type)
    {
        if (type.Kind == GesSchemaTypeKind.List) return ListRefusal(type) is { } list ? "the List " + list : null;
        if (type is not { Kind: GesSchemaTypeKind.Reference, Reference: { } record }) return "it is neither a List nor a schema";
        if (record.Abstract) return $"':{record.Name}' is abstract";
        if (record.IsProjection) return $"':{record.Name}' is a projection";
        if (record.Computed.Length > 0) return $"':{record.Name}' has the computed field '{record.Computed[0].Name}'";
        if (record.Fields.Length == 0) return $"':{record.Name}' has no field";
        foreach (var field in record.Fields)
        {
            var reason = field.Marker == GesSchemaFieldMarker.Key ? "is a key"
                : field.Alternatives.Length != 1 ? "is a union"
                : field.Alternatives[0].Kind == GesSchemaTypeKind.List ? ListRefusal(field.Alternatives[0])
                : field.Alternatives[0].Kind == GesSchemaTypeKind.Boolean ? null
                : ScalarRefusal(field.Alternatives[0]);
            if (reason is not null) return $"'{field.Name}' of ':{record.Name}' {reason}";
        }

        return null;
    }

    private static string? ListRefusal(GesResolvedType type)
    {
        if (type.Anchor != GesSchemaAnchorKind.None) return "depends on another field";
        if (type.Exact) return "has a fixed count, but a List in an id is a set";
        if (type.Depth > 0) return "has a depth";
        if (type.Max is null) return "has no max";
        if (type.Element is not { Length: 1 } element) return "holds no single scalar type";
        return ScalarRefusal(element[0]) is { } reason ? "holds an element that " + reason : null;
    }

    private static string? ScalarRefusal(GesResolvedType type)
    {
        if (type.Anchor != GesSchemaAnchorKind.None) return "depends on another field";
        var constraints = type.Constraints;
        return type.Kind switch
        {
            GesSchemaTypeKind.Text => type.Max is null ? "has no max" : null,
            GesSchemaTypeKind.Tag => type.Tags is null ? "names no tags" : null,
            GesSchemaTypeKind.Number or GesSchemaTypeKind.Percentage or GesSchemaTypeKind.Quantity =>
                constraints.Wrapping ? "wraps"
                : constraints.Delta is not null ? "has delta within"
                : constraints.Lower is null || constraints.Upper is null ? "has no range"
                : constraints.Lower.IsParameter || constraints.Upper.IsParameter ? "has a bound that is a parameter"
                : !constraints.Integer && constraints.Step is null ? "has neither integer nor a step"
                : null,
            _ => "is no Text, Tag, Number, Percentage or Quantity"
        };
    }

    // The longest text of a node. It is part of the contract, since the count of a Text on the wire follows from it.
    private long Longest(int index)
    {
        ref readonly var node = ref _nodes[index];
        switch (node.Kind)
        {
            case GesSchemaNodeKind.Boolean:
                return 5;
            case GesSchemaNodeKind.Text:
                return 2 + Times(6, node.MaxCount);
            case GesSchemaNodeKind.Tag:
                var longest = 0;
                foreach (var tag in node.Tags!) longest = Math.Max(longest, tag.Length);
                return 2 + longest;
            case GesSchemaNodeKind.List:
                return Math.Min(Unbounded, 1 + Times(node.MaxCount, Longest(index + 1) + 1));
            case GesSchemaNodeKind.Integer:
                return Math.Max(WholeLength(node.Lower), WholeLength(unchecked((long)((ulong)node.Lower + node.MaxIndex))));
            default:
                // The longer bound without its fraction, and `.` with the step's fractional digits.
                var digits = 0;
                for (var power = (long)node.SBinary; power > 1; power /= 10) digits++;
                return Math.Max(StepLength(node.LowerValue), StepLength(node.UpperValue)) + (digits > 0 ? 1 + digits : 0);
        }
    }

    private static long WholeLength(long value) => value.ToString(CultureInfo.InvariantCulture).Length;

    // The length of a value's whole part with the sign the value has.
    private static long StepLength(double value) => WholeLength((long)Math.Abs(value)) + (value < 0 ? 1 : 0);

    private static long Times(long count, long length) => count > Unbounded / length ? Unbounded : count * length;

    // Whether a Text is the canonical text of a value of the form.
    internal bool Accepts(string text)
    {
        if (text.Length > MaxLength) return false;
        var count = Encoding.UTF8.GetByteCount(text);
        if (count > MaxLength) return false;
        Span<byte> bytes = stackalloc byte[count];
        Encoding.UTF8.GetBytes(text.AsSpan(), bytes);
        return Accepts(bytes);
    }

    // The same for UTF-8 that the caller has checked: one pass over the bytes without building the value or allocating.
    internal bool Accepts(ReadOnlySpan<byte> text)
    {
        if (text.Length > MaxLength) return false;
        var at = 0;
        return (IsSet ? AcceptsSet(in _nodes[0], in _nodes[1], text, ref at) : AcceptsRecord(text, ref at)) && at == text.Length;
    }

    private bool AcceptsRecord(ReadOnlySpan<byte> text, ref int at)
    {
        if (!Take(text, ref at, (byte)'{')) return false;
        var first = true;
        for (var index = 0; index < _nodes.Length; index = _nodes[index].Next)
        {
            ref readonly var node = ref _nodes[index];
            var start = at;
            if ((first || Take(text, ref start, (byte)',')) && text.Slice(start).StartsWith(_names[index]))
            {
                at = start + _names[index].Length;
                first = false;
                var accepted = node.Kind == GesSchemaNodeKind.List ? AcceptsSet(in node, in _nodes[index + 1], text, ref at) : AcceptsScalar(in node, text, ref at, out _);
                if (!accepted) return false;
            }
            else if (!node.Optional) return false;
        }

        return Take(text, ref at, (byte)'}');
    }

    // Each element lies above the one before it, so none repeats.
    private static bool AcceptsSet(in GesSchemaNode list, in GesSchemaNode element, ReadOnlySpan<byte> text, ref int at)
    {
        if (!Take(text, ref at, (byte)'[')) return false;
        if (Take(text, ref at, (byte)']')) return true;
        var count = 0L;
        var previous = 0;
        var previousIndex = 0UL;
        do
        {
            var start = at;
            if (++count > list.MaxCount || !AcceptsScalar(in element, text, ref at, out var index)) return false;
            if (count > 1 && (element.Kind is GesSchemaNodeKind.Text or GesSchemaNodeKind.Tag ? !Ascends(text, previous, start) : index <= previousIndex)) return false;
            previous = start;
            previousIndex = index;
        }
        while (Take(text, ref at, (byte)','));
        return Take(text, ref at, (byte)']');
    }

    // A scalar in its one spelling; `index` orders the numbers of a set.
    private static bool AcceptsScalar(in GesSchemaNode node, ReadOnlySpan<byte> text, ref int at, out ulong index)
    {
        index = 0;
        var start = at;
        switch (node.Kind)
        {
            case GesSchemaNodeKind.Boolean:
                var word = text.Slice(at).StartsWith("true"u8) ? 4 : text.Slice(at).StartsWith("false"u8) ? 5 : 0;
                at += word;
                return word > 0;
            case GesSchemaNodeKind.Tag:
                if (!SkipString(text, ref at, out _)) return false;
                var name = text.Slice(start + 1, at - start - 2);
                foreach (var tag in node.Tags!)
                    if (Same(tag, name)) return true;
                return false;
            case GesSchemaNodeKind.Text:
                return SkipString(text, ref at, out var length) && length <= node.MaxCount;
        }

        while (at < text.Length && text[at] is not ((byte)',' or (byte)']' or (byte)'}')) at++;
        var written = text.Slice(start, at - start);
        if (written.Length is 0 or > GesNumber.LongestFloat) return false;
        Span<char> digits = stackalloc char[GesNumber.LongestFloat];
        for (var position = 0; position < written.Length; position++) digits[position] = (char)written[position];
        digits = digits.Slice(0, written.Length);
        Span<char> canonical = stackalloc char[GesNumber.LongestFloat];
        int size;
        if (node.Kind == GesSchemaNodeKind.Integer)
        {
            if (!long.TryParse(digits, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) || !InRange(in node, whole)) return false;
            index = unchecked((ulong)whole - (ulong)node.Lower);
            if (!whole.TryFormat(canonical, out size, default, CultureInfo.InvariantCulture)) return false;
        }
        else
        {
            if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !InRange(in node, number)) return false;
            index = Index(in node, number);
            size = GesNumber.FormatCanonicalFloat(Value(in node, index), canonical);
        }

        return digits.SequenceEqual(canonical.Slice(0, size));
    }

    private static bool Take(ReadOnlySpan<byte> text, ref int at, byte expected)
    {
        if (at >= text.Length || text[at] != expected) return false;
        at++;
        return true;
    }

    private static bool Same(string name, ReadOnlySpan<byte> text)
    {
        if (name.Length != text.Length) return false;
        for (var index = 0; index < text.Length; index++)
            if (name[index] != text[index]) return false;
        return true;
    }

    // Passes a string that escapes exactly what GesJson does, and counts the bytes of its Text.
    private static bool SkipString(ReadOnlySpan<byte> text, ref int at, out int length)
    {
        length = 0;
        if (!Take(text, ref at, (byte)'"')) return false;
        while (at < text.Length)
        {
            if (text[at] == '"')
            {
                at++;
                return true;
            }

            if (text[at] < 0x20) return false;
            if (text[at] == '\\' && !IsEscape(text.Slice(at))) return false;
            Next(text, ref at);
            length++;
        }

        return false;
    }

    // `\"`, `\\`, or `\u00` with two lowercase hex digits below 20.
    private static bool IsEscape(ReadOnlySpan<byte> text)
        => text.Length > 1 && (text[1] is (byte)'"' or (byte)'\\'
            || (text.Length > 5 && text[1] == 'u' && text[2] == '0' && text[3] == '0' && text[4] is (byte)'0' or (byte)'1' && text[5] is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f'));

    // The next byte of a string's Text, an escape as the character it stands for.
    private static byte Next(ReadOnlySpan<byte> text, ref int at)
    {
        var value = text[at++];
        if (value != '\\') return value;
        value = text[at++];
        if (value != 'u') return value;
        at += 4;
        return (byte)(((text[at - 2] - '0') << 4) | (text[at - 1] <= '9' ? text[at - 1] - '0' : text[at - 1] - 'a' + 10));
    }

    // Whether the string at `second` lies above the one at `first`, both already accepted. UTF-8 bytes order like scalars, but
    // only once an escape is the character it stands for.
    private static bool Ascends(ReadOnlySpan<byte> text, int first, int second)
    {
        first++;
        second++;
        while (text[second] != '"')
        {
            if (text[first] == '"') return true;
            var left = Next(text, ref first);
            var right = Next(text, ref second);
            if (left != right) return left < right;
        }

        return false;
    }

    internal static bool InRange(in GesSchemaNode node, long value) => value >= node.Lower && unchecked((ulong)value - (ulong)node.Lower) <= node.MaxIndex;

    internal static bool InRange(in GesSchemaNode node, double value) => value >= node.LowerValue && value <= node.UpperValue;

    // The index of a number in the range, rounded to the step.
    internal static ulong Index(in GesSchemaNode node, double value) => (ulong)(GesQuantization.Nearest(GesQuantization.Quotient(value, node.SBinary, node.PBinary)) - node.Lower);

    internal static double Value(in GesSchemaNode node, ulong index) => GesQuantization.Value(index, node.Lower, node.P, node.SBinary);
}
