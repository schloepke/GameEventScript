// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

/// <summary>
/// The value rules of the schema wire format over plain operands: Text and tag validity, the exact quantization of a step
/// <c>p / 10^k</c> and wrapping. Generated schema code calls them with constant operands, and the interpreted writer and
/// reader use the same rules, so both encode identical bytes.
/// </summary>
public static class GesWireRules
{
    // 2^50, the largest step count of a quantized value.
    private const double LargestSteps = 1125899906842624d;

    // One in each of eight bytes, their high bits, and the high bits of four UTF-16 units that are not ASCII.
    private const ulong Ones = 0x0101010101010101;
    private const ulong HighBits = 0x8080808080808080;
    private const ulong NotAsciiUnits = 0xFF80FF80FF80FF80;

    /// <summary>Gets whether bytes are well-formed UTF-8 without surrogates or overlong forms.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>Whether the bytes are valid.</returns>
    public static bool IsValidUtf8(ReadOnlySpan<byte> bytes)
    {
        // The ASCII at the start passes a word at a time.
        var index = 0;
        while (index + 8 <= bytes.Length && IsAscii(BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(index)))) index += 8;
        while (index < bytes.Length)
        {
            var first = bytes[index];
            int more;
            int least;
            int value;
            if (first < 0x80)
            {
                index++;
                continue;
            }

            if (first is >= 0xC2 and <= 0xDF) (more, least, value) = (1, 0x80, first & 0x1F);
            else if (first is >= 0xE0 and <= 0xEF) (more, least, value) = (2, 0x800, first & 0x0F);
            else if (first is >= 0xF0 and <= 0xF4) (more, least, value) = (3, 0x10000, first & 0x07);
            else return false;
            if (index + more >= bytes.Length) return false;
            for (var offset = 1; offset <= more; offset++)
            {
                var next = bytes[index + offset];
                if ((next & 0xC0) != 0x80) return false;
                value = (value << 6) | (next & 0x3F);
            }

            if (value < least || value > 0x10FFFF || value is >= 0xD800 and <= 0xDFFF) return false;
            index += more + 1;
        }

        return true;
    }

    /// <summary>Gets whether bytes are a tag name without <c>#</c>: a lowercase ASCII letter, then ASCII letters and digits.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>Whether the bytes are a tag name.</returns>
    public static bool IsTagName(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0 || bytes[0] is < 0x61 or > 0x7A) return false;
        if (bytes.Length < 4)
        {
            for (var index = 1; index < bytes.Length; index++)
                if (bytes[index] is not (>= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x61 and <= 0x7A)) return false;
            return true;
        }

        if (bytes.Length < 8) return AreLettersOrDigits(LastBytes(bytes, bytes.Length), bytes.Length);
        for (var index = 0; index + 8 <= bytes.Length; index += 8)
            if (!AreLettersOrDigits(BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(index)), 8)) return false;
        return AreLettersOrDigits(BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(bytes.Length - 8)), 8);
    }

    // Whether all eight bytes of a word are ASCII.
    internal static bool IsAscii(ulong word) => (word & HighBits) == 0;

    // Whether the first 1 to 8 bytes of a word are ASCII letters or digits; the bytes after them are zero. Each comparison adds
    // a number that carries into the high bit of a byte from its bound on.
    internal static bool AreLettersOrDigits(ulong word, int count)
    {
        if (!IsAscii(word)) return false;
        if (count < 8) word |= (Ones * 0x30) << (count * 8);
        var lower = word | (Ones * 0x20);
        var digits = (word + (Ones * (0x80 - 0x30))) & ~(word + (Ones * (0x80 - 0x3A)));
        var letters = (lower + (Ones * (0x80 - 0x61))) & ~(lower + (Ones * (0x80 - 0x7B)));
        return ((digits | letters) & HighBits) == HighBits;
    }

    // The last 1 to 7 bytes in Little Endian order, without reading before or after the bytes.
    internal static ulong LastBytes(ReadOnlySpan<byte> bytes, int count)
    {
        if (bytes.Length >= 8) return BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(bytes.Length - 8)) >> (64 - (count * 8));
        bytes = bytes.Slice(bytes.Length - count);
        if (count >= 4) return BinaryPrimitives.ReadUInt32LittleEndian(bytes) | ((ulong)BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(count - 4)) << ((count - 4) * 8));
        var middle = count >> 1;
        return bytes[0] | ((ulong)bytes[middle] << (middle * 8)) | ((ulong)bytes[count - 1] << ((count - 1) * 8));
    }

    // Four UTF-16 units of a text, the first one lowest.
    internal static ulong FourUnits(string text, int index)
    {
        var units = text.AsSpan(index, 4);
        return BitConverter.IsLittleEndian ? MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(units)) : units[0] | ((ulong)units[1] << 16) | ((ulong)units[2] << 32) | ((ulong)units[3] << 48);
    }

    // Whether four UTF-16 units are ASCII.
    internal static bool AreAscii(ulong units) => (units & NotAsciiUnits) == 0;

    // The low bytes of four UTF-16 units.
    internal static uint Narrow(ulong units)
    {
        units |= units >> 8;
        return (uint)(units & 0xFFFF) | (uint)((units >> 16) & 0xFFFF0000);
    }

    /// <summary>Gets the index of a value in a closed quantized range.</summary>
    /// <param name="value">The value.</param>
    /// <param name="lowerValue">The decoded value of the lower bound.</param>
    /// <param name="upperValue">The decoded value of the upper bound.</param>
    /// <param name="tenPower">The binary64 value of <c>10^k</c> of the step <c>p / 10^k</c>.</param>
    /// <param name="numerator">The binary64 value of <c>p</c> of the step.</param>
    /// <param name="lower">The lower bound in steps.</param>
    /// <param name="path">The field path for an error.</param>
    /// <returns>The index.</returns>
    /// <exception cref="GesWireException"><c>wire.outOfRange</c> when the value is not finite or lies outside the range.</exception>
    public static ulong QuantizedIndex(double value, double lowerValue, double upperValue, double tenPower, double numerator, long lower, string path)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < lowerValue || value > upperValue) throw new GesWireException(GesWireException.OutOfRange, path);
        return (ulong)(Steps(value, tenPower, numerator, path) - lower);
    }

    /// <summary>Gets the index of a value in a wrapping quantized range, which reduces it into its period.</summary>
    /// <param name="value">The value.</param>
    /// <param name="tenPower">The binary64 value of <c>10^k</c> of the step <c>p / 10^k</c>.</param>
    /// <param name="numerator">The binary64 value of <c>p</c> of the step.</param>
    /// <param name="lower">The lower bound in steps.</param>
    /// <param name="period">The number of steps in one period.</param>
    /// <param name="path">The field path for an error.</param>
    /// <returns>The index.</returns>
    /// <exception cref="GesWireException"><c>wire.outOfRange</c> when the value is not finite or exceeds 2^50 steps.</exception>
    public static ulong WrappedQuantizedIndex(double value, double tenPower, double numerator, long lower, ulong period, string path)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) throw new GesWireException(GesWireException.OutOfRange, path);
        return WrappedIndex(Steps(value, tenPower, numerator, path), lower, period);
    }

    /// <summary>Gets the value of a quantized index: <c>(index + lower) * p / 10^k</c>, exact as the format requires.</summary>
    /// <param name="index">The index.</param>
    /// <param name="lower">The lower bound in steps.</param>
    /// <param name="numerator">The integer <c>p</c> of the step <c>p / 10^k</c>.</param>
    /// <param name="tenPower">The binary64 value of <c>10^k</c>.</param>
    /// <returns>The value.</returns>
    public static double QuantizedValue(ulong index, long lower, long numerator, double tenPower) => GesQuantization.Value(index, lower, numerator, tenPower);

    /// <summary>Gets the index of an integer in a wrapping range, reduced into its period.</summary>
    /// <param name="value">The value.</param>
    /// <param name="lower">The lower bound.</param>
    /// <param name="period">The number of values in one period.</param>
    /// <returns>The index.</returns>
    public static ulong WrappedIndex(long value, long lower, ulong period)
    {
        if (value >= lower) return ((ulong)value - (ulong)lower) % period;
        var remainder = ((ulong)lower - (ulong)value) % period;
        return remainder == 0 ? 0 : period - remainder;
    }

    /// <summary>
    /// Writes a changed index of a field with <c>delta within</c>: its difference from the baseline's index in the range form
    /// when that is at most <paramref name="deltaRange"/>, otherwise the full index after a fallback bit. A wrapping field
    /// takes the shorter way around its period.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="index">The record's index, different from <paramref name="held"/>.</param>
    /// <param name="held">The baseline's index.</param>
    /// <param name="maxIndex">The largest index; a wrapping field's period is one more.</param>
    /// <param name="wrapping">Whether the field wraps.</param>
    /// <param name="deltaRange">The largest difference of the range form.</param>
    /// <param name="deltaWidth">The width of the range form.</param>
    /// <param name="width">The width of a full index.</param>
    /// <exception cref="GesWireException"><c>wire.bufferTooSmall</c> when the buffer is full.</exception>
    public static void WriteDeltaRange(ref GesBitWriter writer, ulong index, ulong held, ulong maxIndex, bool wrapping, ulong deltaRange, int deltaWidth, int width)
    {
        var difference = Difference(index, held, maxIndex, wrapping, out var negative);
        if (difference > deltaRange)
        {
            writer.Write(1, 1);
            writer.Write(index, width);
            return;
        }

        writer.Write(0, 1);
        writer.Write(negative ? deltaRange - difference : deltaRange + difference, deltaWidth);
    }

    /// <summary>
    /// Reads a changed index of a field with <c>delta within</c> against the baseline's index, and rejects every form that is
    /// not the canonical one.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="held">The baseline's index.</param>
    /// <param name="maxIndex">The largest index; a wrapping field's period is one more.</param>
    /// <param name="wrapping">Whether the field wraps.</param>
    /// <param name="deltaRange">The largest difference of the range form.</param>
    /// <param name="deltaWidth">The width of the range form.</param>
    /// <param name="width">The width of a full index.</param>
    /// <param name="path">The field path for an error.</param>
    /// <returns>The record's index.</returns>
    /// <exception cref="GesWireException">The data ends early, a full index is invalid (<c>wire.invalidIndex</c>), or the form
    /// is not canonical or leaves the range (<c>wire.invalidDelta</c>).</exception>
    public static ulong ReadDeltaRange(ref GesBitReader reader, ulong held, ulong maxIndex, bool wrapping, ulong deltaRange, int deltaWidth, int width, string path)
    {
        if (reader.Read(1, path) == 1)
        {
            var value = reader.Read(width, path);
            if (value > maxIndex) throw new GesWireException(GesWireException.InvalidIndex, path);
            if (value == held || Difference(value, held, maxIndex, wrapping, out _) <= deltaRange) throw new GesWireException(GesWireException.InvalidDelta, path);
            return value;
        }

        var range = reader.Read(deltaWidth, path);
        if (range > deltaRange * 2 || range == deltaRange) throw new GesWireException(GesWireException.InvalidDelta, path);
        if (range > deltaRange)
        {
            var forward = range - deltaRange;
            if (wrapping) return forward >= maxIndex + 1 - held ? held - (maxIndex + 1 - forward) : held + forward;
            if (forward > maxIndex - held) throw new GesWireException(GesWireException.InvalidDelta, path);
            return held + forward;
        }

        var backward = deltaRange - range;
        if (backward <= held) return held - backward;
        if (!wrapping) throw new GesWireException(GesWireException.InvalidDelta, path);
        return maxIndex + 1 - (backward - held);
    }

    /// <summary>
    /// Writes Text from a string as its UTF-8 byte count in <paramref name="width"/> bits followed by the bytes; a lone surrogate
    /// becomes U+FFFD, as with <see cref="System.Text.Encoding.UTF8"/>. Generated code writes the text id of a handle with it.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="text">The text.</param>
    /// <param name="width">The width of the count.</param>
    /// <param name="maxCount">The largest byte count.</param>
    /// <param name="path">The field path for an error.</param>
    /// <exception cref="GesWireException"><c>wire.tooLong</c> when the text has more bytes, or <c>wire.bufferTooSmall</c>.</exception>
    public static void WriteText(ref GesBitWriter writer, string text, int width, int maxCount, string path)
    {
        var ascii = 0;
        if (text.Length < 8)
        {
            // A short text, the usual id, is one word, collected while its bytes are counted.
            var word = 0UL;
            var index = 0;
            for (; index < text.Length; index++)
            {
                var unit = text[index];
                if (unit >= 0x80) break;
                word |= (ulong)unit << (index * 8);
            }

            if (index < text.Length) WriteShortText(ref writer, text, width, maxCount, path, word, index);
            else
            {
                if (index > maxCount) throw new GesWireException(GesWireException.TooLong, path);
                writer.Write((ulong)index, width);
                writer.PutWord(word, index);
            }

            return;
        }

        while (ascii + 4 <= text.Length && AreAscii(FourUnits(text, ascii))) ascii += 4;
        var count = Utf8Length(text, ascii);
        if (count > maxCount) throw new GesWireException(GesWireException.TooLong, path);
        writer.Write((ulong)count, width);
        writer.PutText(text, (int)count, ascii);
    }

    // Writes up to 7 characters, of which the first are ASCII and collected in a word: their bytes are at most three words.
    private static void WriteShortText(ref GesBitWriter writer, string text, int width, int maxCount, string path, ulong first, int index)
    {
        var second = 0UL;
        var third = 0UL;
        var bits = index * 8;
        while (index < text.Length)
        {
            uint bytes = text[index];
            var size = 8;
            if (bytes < 0x80) index++;
            else if (bytes < 0x800)
            {
                bytes = TwoBytes(bytes);
                size = 16;
                index++;
            }
            else if (!char.IsSurrogate((char)bytes))
            {
                bytes = ThreeBytes(bytes);
                size = 24;
                index++;
            }
            else (bytes, size) = ScalarBytes(text, ref index);

            if (bits + size <= 64)
            {
                first |= (ulong)bytes << bits;
                bits += size;
                continue;
            }

            var shift = bits & 63;
            var low = (ulong)bytes << shift;
            var high = ((ulong)bytes >> 1) >> (63 - shift);
            if (bits < 64)
            {
                first |= low;
                second |= high;
            }
            else if (bits < 128)
            {
                second |= low;
                third |= high;
            }
            else third |= low;
            bits += size;
        }

        var count = bits >> 3;
        if (count > maxCount) throw new GesWireException(GesWireException.TooLong, path);
        writer.Write((ulong)count, width);
        writer.PutWord(first, Math.Min(count, 8));
        if (count <= 8) return;
        writer.PutWord(second, Math.Min(count - 8, 8));
        if (count > 16) writer.PutWord(third, count - 16);
    }

    // The UTF-8 bytes of the scalar at an index, the first one lowest, and their bits; a lone surrogate becomes U+FFFD.
    internal static (uint Bytes, int Width) ScalarBytes(string text, ref int index)
    {
        uint scalar = text[index++];
        if (scalar < 0x80) return (scalar, 8);
        if (scalar < 0x800) return (TwoBytes(scalar), 16);
        if (scalar is >= 0xD800 and <= 0xDFFF)
        {
            if (scalar < 0xDC00 && index < text.Length && char.IsLowSurrogate(text[index]))
            {
                scalar = 0x10000 + ((scalar - 0xD800) << 10) + (text[index++] - 0xDC00U);
                return (0x808080F0 | (scalar >> 18) | (((scalar >> 12) & 0x3F) << 8) | (((scalar >> 6) & 0x3F) << 16) | ((scalar & 0x3F) << 24), 32);
            }

            scalar = 0xFFFD;
        }

        return (ThreeBytes(scalar), 24);
    }

    // The UTF-8 bytes of a scalar from U+0080 to U+07FF.
    internal static uint TwoBytes(uint scalar) => 0x80C0 | (scalar >> 6) | ((scalar & 0x3F) << 8);

    // The UTF-8 bytes of a scalar from U+0800 to U+FFFF.
    internal static uint ThreeBytes(uint scalar) => 0x8080E0 | (scalar >> 12) | (((scalar >> 6) & 0x3F) << 8) | ((scalar & 0x3F) << 16);

    // The UTF-8 byte count of a text that starts with so many ASCII characters, where a lone surrogate counts as U+FFFD; the
    // text's length when it is all ASCII.
    private static long Utf8Length(string text, int ascii)
    {
        var count = (long)ascii;
        for (var index = ascii; index < text.Length; index++)
        {
            var unit = text[index];
            if (unit < 0x80) count += 1;
            else if (unit < 0x800) count += 2;
            else if (char.IsHighSurrogate(unit) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                count += 4;
                index++;
            }
            else count += 3;
        }

        return count;
    }

    /// <summary>
    /// Reads Text written by <see cref="WriteText"/> into a string. When <paramref name="current"/> holds the same bytes it is
    /// returned unchanged, so reading an unchanged value does not allocate.
    /// </summary>
    /// <param name="reader">The reader.</param>
    /// <param name="width">The width of the count.</param>
    /// <param name="maxCount">The largest byte count.</param>
    /// <param name="current">The string held so far, or <see langword="null"/>.</param>
    /// <param name="path">The field path for an error.</param>
    /// <returns>The text.</returns>
    /// <exception cref="GesWireException">The data ends early, the count is larger (<c>wire.invalidCount</c>) or the bytes
    /// are not valid UTF-8 (<c>wire.invalidText</c>).</exception>
    public static string ReadText(ref GesBitReader reader, int width, int maxCount, string? current, string path)
    {
        var count = reader.Read(width, path);
        if (count > (ulong)maxCount) throw new GesWireException(GesWireException.InvalidCount, path);
        reader.Require((long)count * 8L, path);
        Span<byte> bytes = count <= 256 ? stackalloc byte[(int)count] : new byte[count];
        reader.GetBytes(bytes, path);
        if (!IsValidUtf8(bytes)) throw new GesWireException(GesWireException.InvalidText, path);
        if (current is not null && SameUtf8(current, bytes)) return current;
        return System.Text.Encoding.UTF8.GetString(bytes);
    }

    // Whether a string's UTF-8 form equals valid UTF-8 bytes, without allocating.
    private static bool SameUtf8(string text, ReadOnlySpan<byte> bytes)
    {
        var start = 0;
        for (; start + 4 <= text.Length && start + 4 <= bytes.Length; start += 4)
        {
            var units = FourUnits(text, start);
            if (!AreAscii(units)) break;
            if (Narrow(units) != BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(start))) return false;
        }

        var at = start;
        for (var index = start; index < text.Length; index++)
        {
            int scalar = text[index];
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                scalar = char.ConvertToUtf32(text[index], text[index + 1]);
                index++;
            }
            else if (char.IsSurrogate(text[index])) return false;

            if (at >= bytes.Length) return false;
            int decoded;
            var first = bytes[at];
            if (first < 0x80)
            {
                decoded = first;
                at += 1;
            }
            else if (first < 0xE0)
            {
                decoded = ((first & 0x1F) << 6) | (bytes[at + 1] & 0x3F);
                at += 2;
            }
            else if (first < 0xF0)
            {
                decoded = ((first & 0x0F) << 12) | ((bytes[at + 1] & 0x3F) << 6) | (bytes[at + 2] & 0x3F);
                at += 3;
            }
            else
            {
                decoded = ((first & 0x07) << 18) | ((bytes[at + 1] & 0x3F) << 12) | ((bytes[at + 2] & 0x3F) << 6) | (bytes[at + 3] & 0x3F);
                at += 4;
            }

            if (decoded != scalar) return false;
        }

        return at == bytes.Length;
    }

    // The difference of two indices without overflow; a wrapping field takes the shorter way, and an exact half period is negative.
    internal static ulong Difference(ulong index, ulong baseline, ulong maxIndex, bool wrapping, out bool negative)
    {
        if (!wrapping)
        {
            negative = index < baseline;
            return negative ? baseline - index : index - baseline;
        }

        var period = maxIndex + 1;
        var forward = index >= baseline ? index - baseline : period - (baseline - index);
        negative = forward >= period - (period / 2);
        return negative ? period - forward : forward;
    }

    private static long Steps(double value, double tenPower, double numerator, string path)
    {
        var quotient = GesQuantization.Quotient(value, tenPower, numerator);
        if (IsBeyondSteps(quotient)) throw new GesWireException(GesWireException.OutOfRange, path);
        return GesQuantization.Nearest(quotient);
    }

    private static bool IsBeyondSteps(double quotient) => quotient > LargestSteps || quotient < -LargestSteps;

    // Whether a finite value is at most 2^50 steps from zero, for the step p · 10^-k that the binder reads from the decimal.
    internal static bool IsWithinSteps(double value, GesSchemaDecimal step)
        => step.Exponent < 0
            ? !IsBeyondSteps(value * GesSchemaRules.Binary(new GesSchemaDecimal(1, -step.Exponent)) / step.Significand)
            : !IsBeyondSteps(value * 1d / GesSchemaRules.Binary(step));
}
