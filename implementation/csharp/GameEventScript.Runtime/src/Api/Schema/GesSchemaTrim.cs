// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Api;

// Trims the Texts in the encoded messages a client sends to the server of a network with `trim text from client`
// (specs/Network.md#trimmed-text). GesChangeTrim does the same for the operands of change requests, which are values.
internal static class GesSchemaTrim
{
    // The payload with its Texts trimmed, written into the reused buffer; the payload itself when there is nothing to trim or it
    // is no valid encoding, which its reader then finds. Bytes after the record stay. The first pass copies nothing.
    internal static ReadOnlySpan<byte> Payload(GesBoundSchema schema, ReadOnlySpan<byte> payload, ref byte[] buffer)
    {
        if (!new Scanner(payload).Finds(schema)) return payload;
        if (buffer.Length < payload.Length) buffer = new byte[Math.Max(payload.Length, 256)];
        try
        {
            var source = new GesSchemaReader(schema, payload);
            var target = new GesSchemaWriter(schema, buffer);
            CopyFields(ref source, schema.Nodes, 0, schema.Nodes.Length, ref target);
            if (schema.Kind == GesSchemaKind.Messages)
            {
                var member = source.GetBits(schema.MemberWidth, "");
                if (member >= (ulong)schema.Members.Length) return payload;
                target.PutBits(member, schema.MemberWidth);
                var nodes = schema.Members[(int)member].Nodes;
                CopyFields(ref source, nodes, 0, nodes.Length, ref target);
            }

            var rest = payload.Slice(source.FinishBits());
            var length = target.FinishBits();
            rest.CopyTo(buffer.AsSpan(length));
            return buffer.AsSpan(0, length + rest.Length);
        }
        catch (GesWireException)
        {
            return payload;
        }
    }

    private static void CopyFields(ref GesSchemaReader source, GesSchemaNode[] nodes, int start, int end, ref GesSchemaWriter target)
    {
        for (var index = start; index < end; index = nodes[index].Next) CopyField(ref source, nodes, index, ref target);
    }

    private static void CopyField(ref GesSchemaReader source, GesSchemaNode[] nodes, int index, ref GesSchemaWriter target)
    {
        ref readonly var node = ref nodes[index];
        if (node.Optional)
        {
            var present = source.GetBits(1, node.Path);
            target.PutBits(present, 1);
            if (present == 0) return;
        }

        CopyValue(ref source, nodes, index, ref target);
    }

    // Copies a value with every check of its encoding, as a delta copies a full field.
    private static void CopyValue(ref GesSchemaReader source, GesSchemaNode[] nodes, int index, ref GesSchemaWriter target)
    {
        ref readonly var node = ref nodes[index];
        switch (node.Kind)
        {
            case GesSchemaNodeKind.Text when node.Trimmed:
                CopyText(ref source, in node, ref target);
                break;
            case GesSchemaNodeKind.List:
                var count = node.Fixed ? (ulong)node.MaxCount : source.GetBits(node.Width, node.Path);
                if (count > (ulong)node.MaxCount) throw new GesWireException(GesWireException.InvalidCount, node.Path);
                target.PutBits(count, node.Width);
                for (var item = 0UL; item < count; item++) CopyField(ref source, nodes, index + 1, ref target);
                break;
            case GesSchemaNodeKind.Group:
                CopyFields(ref source, nodes, index + 1, node.Next, ref target);
                break;
            case GesSchemaNodeKind.Union:
                var position = source.GetBits(node.Width, node.Path);
                if (position > node.MaxIndex) throw new GesWireException(GesWireException.InvalidIndex, node.Path);
                target.PutBits(position, node.Width);
                CopyValue(ref source, nodes, GesSchemaNumbers.Alternative(nodes, index, (int)position), ref target);
                break;
            default:
                GesSchemaDelta.FullValue(ref source, nodes, index, ref target, true);
                break;
        }
    }

    private static void CopyText(ref GesSchemaReader source, in GesSchemaNode node, ref GesSchemaWriter target)
    {
        var start = source.BitPosition + node.Width;
        GesSchemaDelta.FullText(ref source, in node, ref target, false);
        var end = source.BitPosition;
        var last = end;
        for (int width; start < last && (width = Leading(ref source, start, last)) > 0;) start += width * 8;
        for (int width; start < last && (width = Trailing(ref source, start, last)) > 0;) last -= width * 8;
        target.PutBits((ulong)(last - start) / 8, node.Width);
        source.Seek(start);
        for (var left = last - start; left > 0;)
        {
            var width = (int)Math.Min(left, 64);
            target.PutBits(source.GetBits(width, node.Path), width);
            left -= width;
        }

        source.Seek(end);
    }

    private static int Leading(ref GesSchemaReader source, long start, long end)
    {
        source.Seek(start);
        return WhitespaceBytes(source.GetBits((int)Math.Min(end - start, 24), ""));
    }

    private static int Trailing(ref GesSchemaReader source, long start, long end)
    {
        for (var bytes = 1; bytes <= 3 && end - start >= bytes * 8; bytes++)
        {
            source.Seek(end - (bytes * 8));
            if (WhitespaceBytes(source.GetBits(bytes * 8, "")) == bytes) return bytes;
        }

        return 0;
    }

    // The UTF-8 bytes of the white space scalar that the first of up to three bytes, in Little Endian order, start; 0 for
    // another one. All white space lies below U+10000 and takes at most three bytes.
    private static int WhitespaceBytes(ulong bytes)
    {
        var first = (int)bytes & 0xFF;
        if (first < 0x80) return GesDataConstruction.IsWhitespace((char)first) ? 1 : 0;
        var second = (int)(bytes >> 8) & 0xFF;
        if ((second & 0xC0) != 0x80) return 0;
        if ((first & 0xE0) == 0xC0) return GesDataConstruction.IsWhitespace((char)(((first & 0x1F) << 6) | (second & 0x3F))) ? 2 : 0;
        var third = (int)(bytes >> 16) & 0xFF;
        if ((first & 0xF0) != 0xE0 || (third & 0xC0) != 0x80) return 0;
        return GesDataConstruction.IsWhitespace((char)(((first & 0x0F) << 12) | ((second & 0x3F) << 6) | (third & 0x3F))) ? 3 : 0;
    }

    // Looks for a Text to trim without copying and without exceptions: it passes a record of untrusted data until the first such
    // Text, the end of the last field that can hold one, or an error of the counts, positions or the end of the data.
    private ref struct Scanner
    {
        private GesBitReader _source;
        private bool _found;

        internal Scanner(ReadOnlySpan<byte> payload)
        {
            _source = new GesBitReader(payload);
            _found = false;
        }

        internal bool Finds(GesBoundSchema schema)
        {
            var parameters = schema.Kind == GesSchemaKind.Messages ? schema.Nodes.Length : schema.TrimmedEnd;
            if (!Fields(schema.Nodes, 0, parameters) || schema.Kind != GesSchemaKind.Messages) return _found;
            if (!Take(schema.MemberWidth, out var index) || index >= (ulong)schema.Members.Length) return false;
            var member = schema.Members[(int)index];
            Fields(member.Nodes, 0, member.TrimmedEnd);
            return _found;
        }

        private bool Take(int width, out ulong value)
        {
            value = 0;
            if (_source.RemainingBits < width) return false;
            value = _source.Read(width, "");
            return true;
        }

        private bool Skip(long bits)
        {
            if (_source.RemainingBits < bits) return false;
            _source.Seek(_source.BitPosition + bits);
            return true;
        }

        // Each returns false when the pass ends here, with a Text to trim or an error.
        private bool Fields(GesSchemaNode[] nodes, int start, int end)
        {
            for (var index = start; index < end; index = nodes[index].Next)
                if (!Field(nodes, index)) return false;
            return true;
        }

        private bool Field(GesSchemaNode[] nodes, int index)
        {
            if (nodes[index].Optional)
            {
                if (!Take(1, out var present)) return false;
                if (present == 0) return true;
            }

            return Value(nodes, index);
        }

        private bool Value(GesSchemaNode[] nodes, int index)
        {
            ref readonly var node = ref nodes[index];
            ulong count;
            switch (node.Kind)
            {
                case GesSchemaNodeKind.Text:
                    count = (ulong)node.MaxCount;
                    if (!node.Fixed && !Take(node.Width, out count)) return false;
                    if (count > (ulong)node.MaxCount || _source.RemainingBits < (long)count * 8) return false;
                    if (!node.Trimmed || count == 0) return Skip((long)count * 8);
                    var start = _source.BitPosition;
                    var head = _source.Read((int)Math.Min(count, 3) * 8, "");
                    _source.Seek(start + ((long)count * 8) - 8);
                    var tail = _source.Read(8, "");
                    // An ASCII letter or mark at both ends, the usual case, needs no further look.
                    _found = (byte)head is <= 0x20 or >= 0x80 && WhitespaceBytes(head) > 0 || tail is <= 0x20 or >= 0x80 && EndsInWhitespace(start, (long)count * 8, tail);
                    return !_found;
                case GesSchemaNodeKind.List:
                    count = (ulong)node.MaxCount;
                    if ((!node.Fixed && !Take(node.Width, out count)) || count > (ulong)node.MaxCount) return false;
                    // The deepest level of a recursive List has no element at all.
                    if (count == 0) return true;
                    if (nodes[index + 1] is { Optional: false, Kind: not (GesSchemaNodeKind.Text or GesSchemaNodeKind.List or GesSchemaNodeKind.Group or GesSchemaNodeKind.Union) } element)
                        return Skip((long)count * element.Width);
                    for (var item = 0UL; item < count; item++)
                        if (!Field(nodes, index + 1)) return false;
                    return true;
                case GesSchemaNodeKind.Group:
                    return Fields(nodes, index + 1, node.Next);
                case GesSchemaNodeKind.Union:
                    return Take(node.Width, out var position) && position <= node.MaxIndex && Value(nodes, GesSchemaNumbers.Alternative(nodes, index, (int)position));
                default:
                    return Skip(node.Width);
            }
        }

        private bool EndsInWhitespace(long start, long bits, ulong last)
        {
            if (WhitespaceBytes(last) == 1) return true;
            var end = _source.BitPosition;
            for (var bytes = 2; bytes <= 3 && bits >= bytes * 8; bytes++)
            {
                _source.Seek(start + bits - (bytes * 8));
                if (WhitespaceBytes(_source.Read(bytes * 8, "")) == bytes) return true;
            }

            _source.Seek(end);
            return false;
        }
    }
}
