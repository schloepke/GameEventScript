// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// The form of one entry on the wire (specs/Schemas.md#entry-deltas).
internal enum GesEntryForm : byte
{
    // The full encoding of the view state.
    Full = 0,

    // A GesSchemaDelta against the entry the receiver holds.
    Delta = 1,

    // The receiver's version is current; no payload.
    Unchanged = 2,

    // The entry left the listed set; no payload.
    Removed = 3,

    // The owner has no such object; no payload.
    Missing = 4,

    // The object exists but the receiver may not read it; no payload.
    NotVisible = 5
}

// How one entry differs between a baseline and a current list.
internal enum GesEntryChangeKind : byte
{
    Added,
    Removed,
    Changed
}

// One object of a store on the wire: its identity, the entry hash of its encoded view state, its native version and the
// encoded view state. Encoded is null where only identities and versions are compared, as in an index.
internal readonly struct GesEntryItem(GesHandle identity, GesHash32 version, GesValue native, byte[]? encoded)
{
    internal GesHandle Identity { get; } = identity;
    internal GesHash32 Version { get; } = version;
    internal GesValue Native { get; } = native;
    internal byte[]? Encoded { get; } = encoded;
}

// One difference found by GesEntryDelta.Diff; Baseline is set for Removed and Changed, Current for Added and Changed.
internal readonly struct GesEntryChange(GesEntryChangeKind kind, GesEntryItem baseline, GesEntryItem current)
{
    internal GesEntryChangeKind Kind { get; } = kind;
    internal GesEntryItem Baseline { get; } = baseline;
    internal GesEntryItem Current { get; } = current;
}

// One entry read from the wire. Payload is the full encoding or a delta, by Form, and stays valid as long as the data it was read from.
internal readonly ref struct GesEntryRead
{
    internal GesEntryRead(GesHandle identity, GesEntryForm form, GesHash32 version, GesValue native, ReadOnlySpan<byte> payload)
    {
        Identity = identity;
        Form = form;
        Version = version;
        Native = native;
        Payload = payload;
    }

    internal GesHandle Identity { get; }
    internal GesEntryForm Form { get; }
    internal GesHash32 Version { get; }
    internal GesValue Native { get; }
    internal ReadOnlySpan<byte> Payload { get; }
}

// A growable byte buffer for store frames.
internal sealed class GesWireBuffer(int capacity = 256)
{
    private byte[] _bytes = new byte[Math.Max(capacity, 16)];

    internal int Length { get; private set; }

    internal ReadOnlySpan<byte> Span => _bytes.AsSpan(0, Length);

    internal void Clear() => Length = 0;

    // Cuts the buffer back to an earlier length.
    internal void Truncate(int length) => Length = length;

    internal void WriteByte(byte value)
    {
        Ensure(1);
        _bytes[Length++] = value;
    }

    internal void WriteVarint(ulong value)
    {
        Ensure(10);
        while (value >= 0x80)
        {
            _bytes[Length++] = (byte)(value | 0x80);
            value >>= 7;
        }

        _bytes[Length++] = (byte)value;
    }

    internal void WriteZigzag(long value) => WriteVarint((ulong)((value << 1) ^ (value >> 63)));

    internal void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        Ensure(bytes.Length);
        bytes.CopyTo(_bytes.AsSpan(Length));
        Length += bytes.Length;
    }

    // A Text as its UTF-8 byte count and bytes.
    internal void WriteText(string text)
    {
        var count = Encoding.UTF8.GetByteCount(text);
        WriteVarint((ulong)count);
        Ensure(count);
        Length += Encoding.UTF8.GetBytes(text, 0, text.Length, _bytes, Length);
    }

    private void Ensure(int count)
    {
        if (_bytes.Length - Length >= count) return;
        Array.Resize(ref _bytes, Math.Max(_bytes.Length * 2, Length + count));
    }
}

// Reads store frames; every error is a GesWireException.
internal ref struct GesWireCursor(ReadOnlySpan<byte> data)
{
    private static readonly UTF8Encoding Strict = new(false, true);
    private readonly ReadOnlySpan<byte> _data = data;

    internal int Position { get; private set; }

    internal readonly bool AtEnd => Position == _data.Length;

    internal byte ReadByte()
    {
        if (Position >= _data.Length) throw new GesWireException(GesWireException.Truncated, "");
        return _data[Position++];
    }

    internal ulong ReadVarint()
    {
        ulong value = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            var next = ReadByte();
            if (shift == 63 && next > 1) break;
            value |= (ulong)(next & 0x7f) << shift;
            // Only the shortest form is valid: a last byte of zero only as the single byte of 0.
            if (next < 0x80) return next == 0 && shift > 0 ? throw new GesWireException(GesWireException.InvalidNumber, "") : value;
        }

        throw new GesWireException(GesWireException.InvalidNumber, "");
    }

    internal long ReadZigzag()
    {
        var value = ReadVarint();
        return (long)(value >> 1) ^ -(long)(value & 1);
    }

    // A count of at most maximum.
    internal int ReadCount(long maximum)
    {
        var value = ReadVarint();
        if (value > (ulong)Math.Min(maximum, int.MaxValue)) throw new GesWireException(GesWireException.InvalidCount, "");
        return (int)value;
    }

    internal ReadOnlySpan<byte> ReadBytes(int count)
    {
        if (count < 0 || _data.Length - Position < count) throw new GesWireException(GesWireException.Truncated, "");
        var bytes = _data.Slice(Position, count);
        Position += count;
        return bytes;
    }

    // A Text of at most maxBytes UTF-8 bytes.
    internal string ReadText(long maxBytes)
    {
        var count = ReadCount(maxBytes);
        var bytes = ReadBytes(count);
        try
        {
            return Strict.GetString(bytes);
        }
        catch (ArgumentException)
        {
            throw new GesWireException(GesWireException.InvalidText, "");
        }
    }
}

// The per-entry codec and delta of stores on the wire (specs/Schemas.md#entry-deltas): identities, versions and view states of
// objects, compared by identity. A network store sync and a Map keyed by handles share it.
internal static class GesEntryDelta
{
    private const byte TextKey = 0;
    private const byte IntegerKey = 1;
    private const byte NoPart = 2;
    private const byte NoNative = 0;
    private const byte IntegerNative = 1;
    private const byte BytesNative = 2;

    // The identity of a handle: its id and its part, never its version or projection.
    internal static void WriteIdentity(GesWireBuffer buffer, GesHandle handle)
    {
        WriteKey(buffer, handle.Id);
        if (handle.HasPart) WriteKey(buffer, handle.Part);
        else buffer.WriteByte(NoPart);
    }

    // Reads an identity of a type and checks it against the forms of its id and part, which a type with a part requires.
    internal static GesHandle ReadIdentity(ref GesWireCursor cursor, GesHandleType type)
    {
        var id = ReadKey(ref cursor, cursor.ReadByte(), IdForm(type));
        var tag = cursor.ReadByte();
        var part = default(GesValue);
        if (tag != NoPart)
        {
            if (type.Part is not { } form) throw new GesWireException(GesWireException.TypeMismatch, "part");
            part = ReadKey(ref cursor, tag, form);
        }
        else if (type.Part is not null)
        {
            throw new GesWireException(GesWireException.TypeMismatch, "part");
        }

        return GesHandle.FromWire(type.Name, id, default, part, type.IsKeyed);
    }

    // Reads the identity of a root of a type with a part, as WriteIdentity writes a partless handle: the root's id and no part.
    internal static GesHandle ReadRoot(ref GesWireCursor cursor, GesHandleType type)
    {
        if (type.Part is null) throw new GesWireException(GesWireException.TypeMismatch, "part");
        var id = ReadKey(ref cursor, cursor.ReadByte(), IdForm(type));
        if (cursor.ReadByte() != NoPart) throw new GesWireException(GesWireException.TypeMismatch, "part");
        return GesHandle.FromWire(type.Name, id, default, default, type.IsKeyed);
    }

    // The form of a type's id: its own, or its root's for a type with a part.
    internal static GesHandleKey IdForm(GesHandleType type)
    {
        for (var current = type; ; current = current.Root!)
            if (current.Id is { } form) return form;
    }

    // The entry hash of an encoded view state (specs/Schemas.md#entry-deltas): SHA-256 over its full record, the bytes the
    // receiver rebuilds. The caller owns the hash algorithm, which netstandard2.1 cannot hash with in one static call.
    internal static GesHash32 EntryHash(HashAlgorithm sha256, ReadOnlySpan<byte> encoded)
    {
        Span<byte> digest = stackalloc byte[GesHash32.Length];
        if (!sha256.TryComputeHash(encoded, digest, out var written) || written != GesHash32.Length)
            throw new InvalidOperationException("SHA-256 wrote no digest.");
        return GesHash32.FromBytes(digest);
    }

    // The native version an entry carries: a revision or SHA type's own, and for a hash(#ges) type the content hash of the
    // state the receiver decodes from the encoding, which rounds to the view's steps; none for an unversioned type.
    internal static GesValue NativeVersion(GesHandleType type, GesBoundSchema bound, GesResolvedDeclaration view, GesValue viewVersion, byte[] encoded)
    {
        if (type.Version == GesHandleVersionKind.None) return default;
        if (type.Version != GesHandleVersionKind.GesHash) return viewVersion;
        Span<byte> bytes = stackalloc byte[GesHash32.Length];
        GesSchemaValues.ProjectedHash(type, view, Decode(bound, encoded)).CopyTo(bytes);
        return GesValue.GesBytes(bytes);
    }

    // An identity and a version, as an index lists them.
    internal static void WriteIndexItem(GesWireBuffer buffer, GesHandle identity, GesHash32 version)
    {
        WriteIdentity(buffer, identity);
        WriteHash(buffer, version);
    }

    internal static GesEntryItem ReadIndexItem(ref GesWireCursor cursor, GesHandleType type)
    {
        var identity = ReadIdentity(ref cursor, type);
        return new GesEntryItem(identity, ReadHash(ref cursor), default, null);
    }

    // Writes an entry with its state: in full, or as a delta against the baseline the receiver holds when that is shorter. The
    // scratch buffer holds at least view.MaxByteCount bytes.
    internal static GesEntryForm WriteEntry(GesWireBuffer buffer, GesBoundSchema view, in GesEntryItem item, byte[]? baseline, byte[] scratch)
    {
        WriteIdentity(buffer, item.Identity);
        var form = GesEntryForm.Full;
        ReadOnlySpan<byte> payload = item.Encoded;
        if (baseline is not null)
        {
            var length = GesSchemaDelta.Encode(view, item.Encoded, baseline, scratch);
            if (length < payload.Length)
            {
                form = GesEntryForm.Delta;
                payload = scratch.AsSpan(0, length);
            }
        }

        buffer.WriteByte((byte)form);
        WriteHash(buffer, item.Version);
        WriteNative(buffer, item.Native);
        buffer.WriteVarint((ulong)payload.Length);
        buffer.WriteBytes(payload);
        return form;
    }

    // Writes an entry without a state: Unchanged, Removed, Missing or NotVisible.
    internal static void WriteMarker(GesWireBuffer buffer, GesHandle identity, GesEntryForm form)
    {
        WriteIdentity(buffer, identity);
        buffer.WriteByte((byte)form);
    }

    // Reads an entry of a store of the type. The entries of a store that hides its versions carry none
    // (specs/Network.md#stores).
    internal static GesEntryRead ReadEntry(ref GesWireCursor cursor, GesHandleType type, long maxPayload, bool hidesVersion = false)
    {
        var identity = ReadIdentity(ref cursor, type);
        var form = (GesEntryForm)cursor.ReadByte();
        if (form > GesEntryForm.NotVisible) throw new GesWireException(GesWireException.InvalidTag, "");
        if (form is not (GesEntryForm.Full or GesEntryForm.Delta)) return new GesEntryRead(identity, form, default, default, default);
        var version = ReadHash(ref cursor);
        var native = ReadNative(ref cursor, type, hidesVersion);
        var payload = cursor.ReadBytes(cursor.ReadCount(maxPayload));
        return new GesEntryRead(identity, form, version, native, payload);
    }

    // The full encoding of a read entry: its payload, or its delta applied to the baseline the receiver holds.
    internal static byte[] Encoding(GesBoundSchema view, in GesEntryRead entry, byte[]? baseline, byte[] scratch)
    {
        if (entry.Form == GesEntryForm.Full) return entry.Payload.ToArray();
        if (baseline is null) throw new GesWireException(GesWireException.InvalidDelta, "");
        var decoded = GesSchemaDelta.Decode(view, entry.Payload, baseline, scratch, scratch.Length);
        if (decoded.DeltaByteCount != entry.Payload.Length) throw new GesWireException(GesWireException.InvalidDelta, "");
        return scratch.AsSpan(0, decoded.ByteCount).ToArray();
    }

    // Decodes a full encoding of the view state, which it must fill exactly, as its stored fields: the cache answers it to a
    // host, which adds the computed fields itself.
    internal static GesValue Decode(GesBoundSchema view, byte[] encoded)
    {
        var decoded = GesSchemaValues.Decode(view, encoded);
        if (decoded.ByteCount != encoded.Length) throw new GesWireException(GesWireException.InvalidPadding, "");
        return GesSchemaValues.StoredFields(view, decoded.Value);
    }

    // Compares two lists sorted by identity: every identity only in the baseline is Removed, only in the current list Added, and in
    // both with another version Changed. An equal version skips the comparison of the states.
    internal static void Diff(IReadOnlyList<GesEntryItem> baseline, IReadOnlyList<GesEntryItem> current, List<GesEntryChange> changes)
    {
        int left = 0, right = 0;
        while (left < baseline.Count || right < current.Count)
        {
            var order = left == baseline.Count ? 1 : right == current.Count ? -1 : baseline[left].Identity.CompareTo(current[right].Identity);
            if (order < 0) changes.Add(new GesEntryChange(GesEntryChangeKind.Removed, baseline[left++], default));
            else if (order > 0) changes.Add(new GesEntryChange(GesEntryChangeKind.Added, default, current[right++]));
            else
            {
                if (!baseline[left].Version.Equals(current[right].Version))
                    changes.Add(new GesEntryChange(GesEntryChangeKind.Changed, baseline[left], current[right]));
                left++;
                right++;
            }
        }
    }

    private static void WriteKey(GesWireBuffer buffer, GesValue key)
    {
        if (key.ValueKind == GesBytecodeTypeKind.Integer)
        {
            buffer.WriteByte(IntegerKey);
            buffer.WriteZigzag(key.AsInteger());
            return;
        }

        buffer.WriteByte(TextKey);
        buffer.WriteText(key.AsText());
    }

    private static GesValue ReadKey(ref GesWireCursor cursor, byte tag, GesHandleKey form)
    {
        switch (tag)
        {
            case TextKey when form.IsText:
                var text = cursor.ReadText(form.MaxLength);
                if (form.Form is not null && !form.Form.Accepts(text)) throw new GesWireException(GesWireException.InvalidText, "");
                return GesValue.GesText(text);
            case IntegerKey when !form.IsText:
                var value = cursor.ReadZigzag();
                if (value < form.Minimum || value > form.Maximum) throw new GesWireException(GesWireException.OutOfRange, "");
                return GesValue.GesInteger(value);
            case TextKey or IntegerKey:
                throw new GesWireException(GesWireException.TypeMismatch, "");
            default:
                throw new GesWireException(GesWireException.InvalidTag, "");
        }
    }

    private static void WriteHash(GesWireBuffer buffer, GesHash32 hash)
    {
        Span<byte> bytes = stackalloc byte[GesHash32.Length];
        hash.CopyTo(bytes);
        buffer.WriteBytes(bytes);
    }

    private static GesHash32 ReadHash(ref GesWireCursor cursor) => GesHash32.FromBytes(cursor.ReadBytes(GesHash32.Length));

    private static void WriteNative(GesWireBuffer buffer, GesValue native)
    {
        if (native.IsNothing) buffer.WriteByte(NoNative);
        else if (native.ValueKind == GesBytecodeTypeKind.Integer)
        {
            buffer.WriteByte(IntegerNative);
            buffer.WriteZigzag(native.AsInteger());
        }
        else
        {
            var bytes = native.AsBytes();
            buffer.WriteByte(BytesNative);
            buffer.WriteVarint((ulong)bytes.Length);
            buffer.WriteBytes(bytes);
        }
    }

    // A native version, which every versioned type requires and an unversioned one or a store that hides it leaves out.
    private static GesValue ReadNative(ref GesWireCursor cursor, GesHandleType type, bool hidden)
    {
        var native = cursor.ReadByte() switch
        {
            NoNative => default,
            IntegerNative => GesValue.GesInteger(cursor.ReadZigzag()),
            BytesNative => GesValue.GesBytes(cursor.ReadBytes(cursor.ReadCount(GesHash32.Length))),
            _ => throw new GesWireException(GesWireException.InvalidTag, "")
        };
        var required = !hidden && type.Version != GesHandleVersionKind.None;
        if (required ? !GesHandleStates.IsVersionOf(type.Version, native) : !native.IsNothing)
            throw new GesWireException(GesWireException.MissingVersion, "");
        return native;
    }
}
