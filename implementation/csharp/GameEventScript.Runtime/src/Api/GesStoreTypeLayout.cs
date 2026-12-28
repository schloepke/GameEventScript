// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;

namespace GameEventScript.Api;

// The argument words of a StoreType binding (specs/BinaryFormat.md#required-payloads): the canonical hash, the state record and the
// root by string index, flags and the id and part forms. Words 0-3 hold the hash, least significant first; 4 the state
// record name; 5 the flags; 6 the root name or 0xFFFF; 7-14 the id minimum and maximum; 15-16 the id's maximum length;
// 17-24 the part minimum and maximum; 25-26 the part's maximum length; 27-30 the bytes of one entry with full lists. Integers are little-endian 16-bit words.
internal readonly struct GesStoreTypeLayout
{
    internal const int WordCount = 31;
    internal const ushort HasRoot = 0x1;
    internal const ushort HasPart = 0x2;
    internal const ushort IdText = 0x4;
    internal const ushort PartText = 0x8;
    internal const ushort KnownFlags = 0xF;
    internal const ushort NoRoot = ushort.MaxValue;

    internal GesStoreTypeLayout(ulong hash, ushort stateName, ushort flags, ushort rootName, long idMinimum, long idMaximum, uint idMaxLength, long partMinimum, long partMaximum, uint partMaxLength, long entryBytes)
    {
        Hash = hash;
        StateName = stateName;
        Flags = flags;
        RootName = rootName;
        IdMinimum = idMinimum;
        IdMaximum = idMaximum;
        IdMaxLength = idMaxLength;
        PartMinimum = partMinimum;
        PartMaximum = partMaximum;
        PartMaxLength = partMaxLength;
        EntryBytes = entryBytes;
    }

    internal ulong Hash { get; }

    internal ushort StateName { get; }

    internal ushort Flags { get; }

    internal ushort RootName { get; }

    internal long IdMinimum { get; }

    internal long IdMaximum { get; }

    internal uint IdMaxLength { get; }

    internal long PartMinimum { get; }

    internal long PartMaximum { get; }

    internal uint PartMaxLength { get; }

    // The logical bytes of one entry with a Text key at its maximum length and every List full (specs/HostRuntime.md#logical-bytes).
    internal long EntryBytes { get; }

    internal bool Rooted => (Flags & HasRoot) != 0;

    internal bool Parted => (Flags & HasPart) != 0;

    internal static GesStoreTypeLayout Read(GesReadOnlyArray<ushort> words)
        => new(Word64(words, 0), words[4], words[5], words[6], (long)Word64(words, 7), (long)Word64(words, 11), (uint)Word64Short(words, 15),
            (long)Word64(words, 17), (long)Word64(words, 21), (uint)Word64Short(words, 25), (long)Word64(words, 27));

    internal ushort[] Write()
    {
        var words = new ushort[WordCount];
        Put(words, 0, Hash, 4);
        words[4] = StateName;
        words[5] = Flags;
        words[6] = RootName;
        Put(words, 7, (ulong)IdMinimum, 4);
        Put(words, 11, (ulong)IdMaximum, 4);
        Put(words, 15, IdMaxLength, 2);
        Put(words, 17, (ulong)PartMinimum, 4);
        Put(words, 21, (ulong)PartMaximum, 4);
        Put(words, 25, PartMaxLength, 2);
        Put(words, 27, (ulong)EntryBytes, 4);
        return words;
    }

    private static ulong Word64(GesReadOnlyArray<ushort> words, int start)
    {
        ulong value = 0;
        for (var index = 0; index < 4; index++) value |= (ulong)words[start + index] << (16 * index);
        return value;
    }

    private static ulong Word64Short(GesReadOnlyArray<ushort> words, int start) => words[start] | (ulong)words[start + 1] << 16;

    private static void Put(ushort[] words, int start, ulong value, int count)
    {
        for (var index = 0; index < count; index++) words[start + index] = (ushort)(value >> (16 * index));
    }

    // The key of the type's id, or of its part.
    internal GesHandleKey Key(bool part)
        => part
            ? GesHandleType.InternalKey((Flags & PartText) != 0, PartMinimum, PartMaximum, PartMaxLength)
            : GesHandleType.InternalKey((Flags & IdText) != 0, IdMinimum, IdMaximum, IdMaxLength);
}
