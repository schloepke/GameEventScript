// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers.Binary;

namespace GameEventScript.Api;

/// <summary>
/// Writes values of 0 to 64 bits into a caller's buffer in the bit order of the schema wire format: least significant bit
/// first, bytes in Little Endian order. It knows no schema; generated schema code and <see cref="GesSchemaWriter"/> build
/// on it. Writing allocates nothing.
/// </summary>
/// <remarks>
/// Bits are collected in a 64-bit word that is stored once it is full, so a buffer of the record's byte count suffices; a
/// full buffer fails with <c>wire.bufferTooSmall</c>. A <see cref="Counting"/> writer stores nothing and only counts, so
/// that a caller learns the exact byte count of a record before it writes it. The writer must not be copied while it is
/// used, since each copy holds its own pending bits.
/// </remarks>
public ref struct GesBitWriter
{
    private readonly Span<byte> _buffer;
    private readonly bool _counting;
    private int _required;
    private int _position;
    private ulong _pending;
    private int _pendingBits;

    /// <summary>Starts writing at the beginning of a buffer.</summary>
    /// <param name="buffer">The buffer that receives the bits.</param>
    public GesBitWriter(Span<byte> buffer)
    {
        _buffer = buffer;
        _counting = false;
        _required = 0;
        _position = 0;
        _pending = 0;
        _pendingBits = 0;
    }

    private GesBitWriter(bool counting)
    {
        _buffer = default;
        _counting = counting;
        _required = 0;
        _position = 0;
        _pending = 0;
        _pendingBits = 0;
    }

    /// <summary>Creates a writer that stores nothing: it accepts every write, and <see cref="Finish"/> returns the byte count
    /// that a buffer needs for the same writes.</summary>
    /// <returns>The writer.</returns>
    public static GesBitWriter Counting() => new GesBitWriter(true);

    /// <summary>Gets, for a <see cref="Counting"/> writer, the bytes a buffer needs for the writes so far, including bits that
    /// <see cref="Rewind"/> took back; it is at least the count <see cref="Finish"/> returns. A writer over a buffer reports
    /// 0.</summary>
    public readonly int RequiredByteCount => _required;

    /// <summary>Gets the number of bits written so far.</summary>
    public readonly long BitPosition => (_position * 8L) + _pendingBits;

    /// <summary>Writes the low <paramref name="width"/> bits of a value.</summary>
    /// <param name="value">The value; its bits above <paramref name="width"/> must be zero.</param>
    /// <param name="width">The number of bits, from 0 to 64.</param>
    /// <exception cref="GesWireException"><c>wire.bufferTooSmall</c> when the buffer is full.</exception>
    public void Write(ulong value, int width)
    {
        if (width == 0) return;
        _pending |= value << _pendingBits;
        var total = _pendingBits + width;
        if (total < 64)
        {
            _pendingBits = total;
            return;
        }

        // A counting writer has no buffer, so only this branch, which a full buffer takes anyway, asks for it.
        if (_position + 8 <= _buffer.Length) BinaryPrimitives.WriteUInt64LittleEndian(_buffer.Slice(_position), _pending);
        else if (!_counting) throw new GesWireException(GesWireException.BufferTooSmall, "");
        else if (_position + 8 > _required) _required = _position + 8;
        _position += 8;
        _pendingBits = total - 64;
        _pending = _pendingBits == 0 ? 0 : value >> (width - _pendingBits);
    }

    /// <summary>Writes bytes of eight bits each, as the bytes of a Text are written.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <exception cref="GesWireException"><c>wire.bufferTooSmall</c> when the buffer is full.</exception>
    public void WriteBytes(ReadOnlySpan<byte> bytes) => PutBytes(bytes);

    // No or one byte is written faster without the look for words.
    internal void PutBytes(scoped ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 1) PutWords(bytes);
        else if (bytes.Length == 1) Write(bytes[0], 8);
    }

    // Writes the bytes a word at a time, whatever the bit position is. A full buffer fails at the byte that fills it, as
    // writing the bytes one by one does, so the position is the same then.
    private void PutWords(scoped ReadOnlySpan<byte> bytes)
    {
        var shift = _pendingBits;
        if (bytes.Length < 8 && shift + (bytes.Length * 8) < 64)
        {
            var collected = _pending;
            foreach (var value in bytes)
            {
                collected |= (ulong)value << shift;
                shift += 8;
            }

            _pending = collected;
            _pendingBits = shift;
            return;
        }

        if (_counting)
        {
            Count(bytes.Length);
            return;
        }

        var index = 0;
        if (bytes.Length >= 8)
        {
            var position = _position;
            var pending = _pending;
            for (; index + 8 <= bytes.Length && position + 8 <= _buffer.Length; index += 8, position += 8)
            {
                var word = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(index));
                BinaryPrimitives.WriteUInt64LittleEndian(_buffer.Slice(position), pending | (word << shift));
                pending = (word >> 1) >> (63 - shift);
            }

            _position = position;
            _pending = pending;
        }

        var rest = bytes.Length - index;
        if (rest == 0) return;
        if (rest < 8) PutWord(GesWireRules.LastBytes(bytes, rest), rest);
        else
            for (; index < bytes.Length; index++) Write(bytes[index], 8);
    }

    // Writes the first 0 to 8 bytes of a word like PutBytes; the bytes after them are zero.
    internal void PutWord(ulong word, int count)
    {
        var width = count * 8;
        if (_pendingBits + width < 64)
        {
            _pending |= word << _pendingBits;
            _pendingBits += width;
        }
        else if (_counting || Holds(width)) Write(word, width);
        else
            for (; count > 0; count--, word >>= 8) Write((byte)word, 8);
    }

    // Writes the UTF-8 bytes of a text like PutBytes: their count and how many characters at its start are surely ASCII are known.
    internal void PutText(string text, int count, int ascii)
    {
        if (_counting)
        {
            Count(count);
            return;
        }

        var index = 0;
        if (!Holds(count * 8L))
        {
            while (index < text.Length)
                for (var (bytes, width) = GesWireRules.ScalarBytes(text, ref index); width > 0; width -= 8, bytes >>= 8) Write((byte)bytes, 8);
            return;
        }

        var position = _position;
        var pending = _pending;
        var shift = _pendingBits;
        for (; index + 8 <= ascii; index += 8, position += 8)
        {
            var word = GesWireRules.Narrow(GesWireRules.FourUnits(text, index)) | ((ulong)GesWireRules.Narrow(GesWireRules.FourUnits(text, index + 4)) << 32);
            BinaryPrimitives.WriteUInt64LittleEndian(_buffer.Slice(position), pending | (word << shift));
            pending = (word >> 1) >> (63 - shift);
        }

        while (index < text.Length)
        {
            uint bytes = text[index];
            int width;
            if (bytes < 0x80)
            {
                index++;
                pending |= (ulong)bytes << shift;
                shift += 8;
                if (shift < 64) continue;
                BinaryPrimitives.WriteUInt64LittleEndian(_buffer.Slice(position), pending);
                position += 8;
                shift -= 64;
                pending = bytes >> (8 - shift);
                continue;
            }

            if (bytes < 0x800)
            {
                bytes = GesWireRules.TwoBytes(bytes);
                width = 16;
                index++;
            }
            else if (!char.IsSurrogate((char)bytes))
            {
                bytes = GesWireRules.ThreeBytes(bytes);
                width = 24;
                index++;
            }
            else (bytes, width) = GesWireRules.ScalarBytes(text, ref index);
            pending |= (ulong)bytes << shift;
            shift += width;
            if (shift < 64) continue;
            BinaryPrimitives.WriteUInt64LittleEndian(_buffer.Slice(position), pending);
            position += 8;
            shift -= 64;
            pending = shift == 0 ? 0 : bytes >> (width - shift);
        }

        _position = position;
        _pending = pending;
        _pendingBits = shift;
    }

    // Only the count matters, so a counting writer skips the bytes at once.
    private void Count(int bytes)
    {
        var total = _pendingBits + (bytes * 8L);
        _position += (int)(total >> 6) * 8;
        if (_position > _required) _required = _position;
        _pendingBits = (int)(total & 63);
        _pending = 0;
    }

    // Whether the buffer has room for the words that these bits fill.
    private readonly bool Holds(long bits) => _position + (((_pendingBits + bits) >> 6) << 3) <= _buffer.Length;

    /// <summary>Sets a bit that was already written as zero, for example a flag that is known only later.</summary>
    /// <param name="bit">The bit's position, below <see cref="BitPosition"/>.</param>
    public void SetBit(long bit)
    {
        var flushed = _position * 8L;
        if (bit >= flushed) _pending |= 1UL << (int)(bit - flushed);
        else if (!_counting) _buffer[(int)(bit >> 3)] |= (byte)(1 << (int)(bit & 7));
    }

    /// <summary>Goes back to an earlier position; the bits from there on are discarded and written again.</summary>
    /// <param name="bit">The position, at most <see cref="BitPosition"/>.</param>
    public void Rewind(long bit)
    {
        // Whole words are flushed, so the word that holds the position can be read back.
        var position = (int)((bit >> 6) << 3);
        if (position < _position) _pending = _counting ? 0 : BinaryPrimitives.ReadUInt64LittleEndian(_buffer.Slice(position));
        _position = position;
        _pendingBits = (int)(bit & 63);
        _pending = _pendingBits == 0 ? 0 : _pending & ((1UL << _pendingBits) - 1);
    }

    /// <summary>Pads the bits with zeros to a byte boundary and stores them.</summary>
    /// <returns>The number of bytes written.</returns>
    /// <exception cref="GesWireException"><c>wire.bufferTooSmall</c> when the buffer is full.</exception>
    public int Finish()
    {
        var bytes = (_pendingBits + 7) / 8;
        if (_counting)
        {
            _position += bytes;
            if (_position > _required) _required = _position;
            _pendingBits = 0;
            return _position;
        }

        if (_position + bytes > _buffer.Length) throw new GesWireException(GesWireException.BufferTooSmall, "");
        for (var index = 0; index < bytes; index++)
        {
            _buffer[_position++] = (byte)_pending;
            _pending >>= 8;
        }

        _pendingBits = 0;
        return _position;
    }
}
