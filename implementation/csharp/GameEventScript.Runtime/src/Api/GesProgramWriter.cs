// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;

namespace GameEventScript.Api;

/// <summary>
/// Writes immutable programs as canonical Little-Endian <c>.gesb</c> V1 byte images.
/// </summary>
internal static class GesProgramWriter
{
    private const ushort SectionVersion = 1;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>
    /// Validates a program and computes its exact canonical encoded size.
    /// </summary>
    /// <param name="program">The immutable program to encode.</param>
    /// <returns>The required destination size in bytes.</returns>
    /// <exception cref="GesProgramFormatException">Thrown when the program is invalid or cannot be represented by V1.</exception>
    public static int GetEncodedSize(GameEventScriptProgram program)
    {
        _ = program ?? throw new ArgumentNullException(nameof(program));
        program.EnsureValid();
        return MeasureValidated(program);
    }

    // The size of a Program that was just validated; the public entries validate once and measure here.
    private static int MeasureValidated(GameEventScriptProgram program)
    {
        long size = GesBinaryFormat.HeaderSize;
        size = AddSection(size, 16);
        size = AddSection(size, GetStringConstantsSize(program.StringConstants));
        size = AddSection(size, GetIndexListsSize(program.UInt16IndexLists));
        size = AddSection(size, GetBindingsSize(program.Bindings));
        size = AddSection(size, GetCodeSize(program.Code));
        if (program.DebugSymbols is not null) size = AddSection(size, GetDebugSymbolsSize(program.DebugSymbols));
        if (program.SourceMap is not null) size = AddSection(size, GetSourceMapSize(program.SourceMap));
        if (program.SourceArchive is not null) size = AddSection(size, GetSourceArchiveSize(program.SourceArchive));
        if (program.BuildMetadata is not null) size = AddSection(size, GetBuildMetadataSize(program.BuildMetadata));
        for (var index = 0; index < program.OpaqueSections.Count; index++)
            size = AddSection(size, program.OpaqueSections[index].RawPayload.Count);

        if (size > uint.MaxValue || size > int.MaxValue)
            throw Format(GesProgramFormatErrorCode.SectionTooLarge, "The encoded program exceeds the V1 file-size range.");
        return checked((int)size);
    }

    /// <summary>
    /// Validates and encodes a program into a newly allocated canonical byte array.
    /// </summary>
    /// <param name="program">The immutable program to encode.</param>
    /// <returns>The complete canonical <c>.gesb</c> image.</returns>
    public static byte[] ToArray(GameEventScriptProgram program)
    {
        var result = new byte[GetEncodedSize(program)];
        WriteValidated(program, result, result.Length);
        return result;
    }

    /// <summary>
    /// Validates and writes a canonical program image into caller-provided storage.
    /// </summary>
    /// <param name="program">The immutable program to encode.</param>
    /// <param name="destination">The destination span, which may be larger than the encoded image.</param>
    /// <returns>The number of destination bytes written.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="destination"/> is too small.</exception>
    /// <exception cref="GesProgramFormatException">Thrown when the program is invalid or cannot be represented by V1.</exception>
    public static int Write(GameEventScriptProgram program, Span<byte> destination)
    {
        var size = GetEncodedSize(program);
        if (destination.Length < size) throw new ArgumentException("Destination is smaller than the encoded program.", nameof(destination));
        return WriteValidated(program, destination, size);
    }

    private static int WriteValidated(GameEventScriptProgram program, Span<byte> destination, int size)
    {
        var writer = new SpanWriter(destination[..size]);
        writer.WriteByte(GesBinaryFormat.MagicG);
        writer.WriteByte(GesBinaryFormat.MagicE);
        writer.WriteByte(GesBinaryFormat.MagicS);
        writer.WriteByte(GesBinaryFormat.MagicB);
        writer.WriteUInt16(GesBinaryFormat.Version);
        writer.WriteUInt16(0);
        writer.WriteUInt32(GesBinaryFormat.HeaderSize);
        writer.WriteUInt32(checked((uint)size));

        WriteSectionHeader(ref writer, GesSectionType.ProgramMetadata, GesSectionFlags.Required, 16);
        WriteProgramMetadata(ref writer, program);
        WriteSectionHeader(ref writer, GesSectionType.StringConstants, GesSectionFlags.Required, GetStringConstantsSize(program.StringConstants));
        WriteStringConstants(ref writer, program.StringConstants);
        WriteSectionHeader(ref writer, GesSectionType.UInt16IndexLists, GesSectionFlags.Required, GetIndexListsSize(program.UInt16IndexLists));
        WriteIndexLists(ref writer, program.UInt16IndexLists);
        WriteSectionHeader(ref writer, GesSectionType.Bindings, GesSectionFlags.Required, GetBindingsSize(program.Bindings));
        WriteBindings(ref writer, program);
        WriteSectionHeader(ref writer, GesSectionType.Code, GesSectionFlags.Required, GetCodeSize(program.Code));
        WriteCode(ref writer, program.Code);

        if (program.DebugSymbols is not null)
        {
            var payloadSize = GetDebugSymbolsSize(program.DebugSymbols);
            WriteSectionHeader(ref writer, GesSectionType.DebugSymbols, GesSectionFlags.None, payloadSize);
            WriteDebugSymbols(ref writer, program.DebugSymbols);
        }
        if (program.SourceMap is not null)
        {
            var payloadSize = GetSourceMapSize(program.SourceMap);
            WriteSectionHeader(ref writer, GesSectionType.SourceMap, GesSectionFlags.None, payloadSize);
            WriteSourceMap(ref writer, program.SourceMap);
        }
        if (program.SourceArchive is not null)
        {
            var payloadSize = GetSourceArchiveSize(program.SourceArchive);
            WriteSectionHeader(ref writer, GesSectionType.SourceArchive, GesSectionFlags.None, payloadSize);
            WriteSourceArchive(ref writer, program.SourceArchive);
        }
        if (program.BuildMetadata is not null)
        {
            var payloadSize = GetBuildMetadataSize(program.BuildMetadata);
            WriteSectionHeader(ref writer, GesSectionType.BuildMetadata, GesSectionFlags.None, payloadSize);
            WriteBuildMetadata(ref writer, program.BuildMetadata);
        }

        if (program.OpaqueSections.Count == 1)
        {
            WriteOpaqueSection(ref writer, program.OpaqueSections[0]);
        }
        else if (program.OpaqueSections.Count > 1)
        {
            var opaque = new GesOpaqueSection[program.OpaqueSections.Count];
            for (var index = 0; index < opaque.Length; index++) opaque[index] = program.OpaqueSections[index];
            Array.Sort(opaque, static (left, right) => left.OriginalOrdinal.CompareTo(right.OriginalOrdinal));
            for (var index = 0; index < opaque.Length; index++) WriteOpaqueSection(ref writer, opaque[index]);
        }

        return writer.Offset;
    }

    private static void WriteOpaqueSection(ref SpanWriter writer, GesOpaqueSection section)
    {
        WriteSectionHeader(ref writer, section.SectionType, section.Flags, section.RawPayload.Count, section.SectionVersion);
        writer.WriteBytes(section.RawPayload.AsSpan());
    }

    private static void WriteProgramMetadata(ref SpanWriter writer, GameEventScriptProgram program)
    {
        writer.WriteUInt16(FindString(program.StringConstants, program.ModuleName));
        writer.WriteUInt16(program.RequiredRegisterCount);
        writer.WriteUInt16(program.RequiredCallStackDepth);
        writer.WriteUInt16(0);
        writer.WriteUInt64(program.ProgramVersion);
    }

    private static int GetStringConstantsSize(GesStringConstantSegment segment)
    {
        long size = 4;
        for (var index = 0; index < segment.Slices.Count; index++) size += 4L + segment.Slices[index].Length;
        return CheckedPayloadSize(size);
    }

    private static void WriteStringConstants(ref SpanWriter writer, GesStringConstantSegment segment)
    {
        writer.WriteUInt32(checked((uint)segment.Slices.Count));
        for (var index = 0; index < segment.Slices.Count; index++)
        {
            var slice = segment.Slices[index];
            writer.WriteUInt32(checked((uint)slice.Length));
            writer.WriteBytes(segment.Data.AsSpan().Slice(slice.Start, slice.Length));
        }
    }

    private static int GetIndexListsSize(GesUInt16IndexListSegment segment)
    {
        long size = 4;
        for (var index = 0; index < segment.Slices.Count; index++) size += 4L + 2L * segment.Slices[index].Length;
        return CheckedPayloadSize(size);
    }

    private static void WriteIndexLists(ref SpanWriter writer, GesUInt16IndexListSegment segment)
    {
        writer.WriteUInt32(checked((uint)segment.Slices.Count));
        for (var index = 0; index < segment.Slices.Count; index++)
        {
            var list = segment.Resolve(checked((ushort)index));
            writer.WriteUInt32(checked((uint)list.Length));
            for (var element = 0; element < list.Length; element++) writer.WriteUInt16(list[element]);
        }
    }

    private static int GetBindingsSize(GesBindingSegment segment)
        => CheckedPayloadSize(4L + 20L * segment.Entries.Count);

    private static void WriteBindings(ref SpanWriter writer, GameEventScriptProgram program)
    {
        writer.WriteUInt32(checked((uint)program.Bindings.Entries.Count));
        var lists = ListIndexes(program.UInt16IndexLists);
        Dictionary<object, ushort>? alternativeLists = null;
        for (var index = 0; index < program.Bindings.Entries.Count; index++)
        {
            var bind = program.Bindings.Entries[index];
            var alternatives = bind.RequiredTagAlternatives.Count > 0;
            var resolved = bind.ResolvedArguments.Count > 0;
            writer.WriteByte((byte)bind.Kind);
            writer.WriteByte((byte)((alternatives ? GesBindingSegment.TagAlternativesFlag : 0) | (resolved ? GesBindingSegment.ResolvedArgumentsFlag : 0)));
            writer.WriteUInt16(bind.Id);
            writer.WriteUInt16(bind.Name);
            writer.WriteUInt16(FindList(lists, bind.ArgumentNames));
            writer.WriteUInt16(FindList(lists, bind.RequiredTags));
            writer.WriteUInt16(FindList(lists, bind.ExcludedTags));
            writer.WriteUInt16(bind.EntryAddress);
            writer.WriteUInt16(bind.RequiredRegisterCount);
            writer.WriteUInt16(bind.RequiredCallStackDepth);
            writer.WriteUInt16(resolved
                ? FindList(lists, GesBindingSegment.FlattenHandlerList(bind.ResolvedArguments, bind.RequiredTagAlternatives))
                : alternatives ? FindAlternativesList(lists, ref alternativeLists, bind.RequiredTagAlternatives) : (ushort)0);
        }
    }

    // Handlers that share one alternatives list share its storage, so the list index is found once per storage.
    private static ushort FindAlternativesList(Dictionary<string, ushort> lists, ref Dictionary<object, ushort>? found, GesReadOnlyArray<GesReadOnlyArray<ushort>> groups)
    {
        found ??= new Dictionary<object, ushort>();
        var storage = groups.Storage!;
        if (found.TryGetValue(storage, out var index)) return index;
        index = FindList(lists, GesBindingSegment.FlattenHandlerList(default, groups));
        found.Add(storage, index);
        return index;
    }

    private static int GetCodeSize(GesCodeSegment segment)
        => CheckedPayloadSize(4L + 16L * segment.Count);

    private static void WriteCode(ref SpanWriter writer, GesCodeSegment segment)
    {
        writer.WriteUInt32(checked((uint)segment.Count));
        for (var index = 0; index < segment.Count; index++)
        {
            var instruction = segment[index];
            writer.WriteByte((byte)instruction.OpCode);
            writer.WriteByte(instruction.UnitAndFlags);
            writer.WriteUInt16(instruction.DestinationRegister);
            writer.WriteUInt16(instruction.XRegister);
            writer.WriteUInt16(instruction.YRegister);
            writer.WriteUInt64(instruction.Payload);
        }
    }

    private static int GetDebugSymbolsSize(GesDebugSymbolsSegment segment)
    {
        var names = BuildDebugNames(segment);
        long size = 4 + 4L + 16L * segment.Symbols.Count;
        for (var index = 0; index < names.Count; index++) size += 4L + Utf8.GetByteCount(names[index]);
        return CheckedPayloadSize(size);
    }

    private static void WriteDebugSymbols(ref SpanWriter writer, GesDebugSymbolsSegment segment)
    {
        var order = BuildDebugNames(segment);
        var names = new Dictionary<string, int>(order.Count, StringComparer.Ordinal);
        for (var index = 0; index < order.Count; index++) names.Add(order[index], index);
        writer.WriteUInt32(checked((uint)order.Count));
        for (var index = 0; index < order.Count; index++) writer.WriteString(order[index]);
        writer.WriteUInt32(checked((uint)segment.Symbols.Count));
        for (var index = 0; index < segment.Symbols.Count; index++)
        {
            var symbol = segment.Symbols[index];
            writer.WriteByte((byte)symbol.Kind);
            writer.WriteByte(0);
            writer.WriteUInt16(symbol.RegisterId);
            writer.WriteUInt32(checked((uint)names[symbol.Name]));
            writer.WriteUInt32(symbol.CodeStart);
            writer.WriteUInt32(symbol.CodeLength);
        }
    }

    // Distinct symbol names in first-occurrence order.
    private static List<string> BuildDebugNames(GesDebugSymbolsSegment segment)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < segment.Symbols.Count; index++)
        {
            var name = segment.Symbols[index].Name;
            if (seen.Add(name)) names.Add(name);
        }
        return names;
    }

    private static int GetSourceMapSize(GesSourceMapSegment segment)
    {
        long size = 4;
        for (var index = 0; index < segment.Sources.Count; index++)
        {
            var source = segment.Sources[index];
            size += 4L + Utf8.GetByteCount(source.SourceName) + 4L + 32L + 4L + 4L * source.LineStartByteOffsets.Count;
        }
        size += 4L + 20L * segment.Entries.Count;
        return CheckedPayloadSize(size);
    }

    private static void WriteSourceMap(ref SpanWriter writer, GesSourceMapSegment segment)
    {
        writer.WriteUInt32(checked((uint)segment.Sources.Count));
        for (var index = 0; index < segment.Sources.Count; index++)
        {
            var source = segment.Sources[index];
            writer.WriteString(source.SourceName);
            writer.WriteUInt32(source.SourceByteLength);
            writer.WriteBytes(source.Sha256.AsSpan());
            writer.WriteUInt32(checked((uint)source.LineStartByteOffsets.Count));
            for (var line = 0; line < source.LineStartByteOffsets.Count; line++) writer.WriteUInt32(source.LineStartByteOffsets[line]);
        }
        writer.WriteUInt32(checked((uint)segment.Entries.Count));
        for (var index = 0; index < segment.Entries.Count; index++)
        {
            var mapping = segment.Entries[index];
            writer.WriteUInt32(mapping.CodeStart);
            writer.WriteUInt32(mapping.CodeLength);
            writer.WriteUInt32(mapping.SourceId);
            writer.WriteUInt32(mapping.SourceStartByteOffset);
            writer.WriteUInt32(mapping.SourceByteLength);
        }
    }

    private static int GetSourceArchiveSize(GesSourceArchiveSegment segment)
    {
        long size = 4;
        for (var index = 0; index < segment.Sources.Count; index++)
        {
            var source = segment.Sources[index];
            size += 4L + 4L + Utf8.GetByteCount(source.SourceName) + 4L + source.Utf8Content.Count;
        }
        return CheckedPayloadSize(size);
    }

    private static void WriteSourceArchive(ref SpanWriter writer, GesSourceArchiveSegment segment)
    {
        writer.WriteUInt32(checked((uint)segment.Sources.Count));
        for (var index = 0; index < segment.Sources.Count; index++)
        {
            var source = segment.Sources[index];
            writer.WriteUInt32(source.SourceId);
            writer.WriteString(source.SourceName);
            writer.WriteUInt32(checked((uint)source.Utf8Content.Count));
            writer.WriteBytes(source.Utf8Content.AsSpan());
        }
    }

    private static int GetBuildMetadataSize(GesBuildMetadataSegment segment)
        => CheckedPayloadSize(8L + Utf8.GetByteCount(segment.CompilerId) + Utf8.GetByteCount(segment.CompilerVersion));

    private static void WriteBuildMetadata(ref SpanWriter writer, GesBuildMetadataSegment segment)
    {
        writer.WriteString(segment.CompilerId);
        writer.WriteString(segment.CompilerVersion);
    }

    private static ushort FindString(GesStringConstantSegment segment, string value)
    {
        for (var index = 0; index < segment.Slices.Count; index++)
            if (string.Equals(segment.Resolve(checked((ushort)index)), value, StringComparison.Ordinal)) return checked((ushort)index);
        throw Format(GesProgramFormatErrorCode.InvalidStringIndex, "ModuleName is not present in StringConstantSegment.");
    }

    // The first list of each content, keyed by its elements, so every binding finds its lists without a scan.
    private static Dictionary<string, ushort> ListIndexes(GesUInt16IndexListSegment segment)
    {
        var indexes = new Dictionary<string, ushort>(segment.Slices.Count, StringComparer.Ordinal);
        for (var index = 0; index < segment.Slices.Count; index++)
        {
            var list = segment.Resolve(checked((ushort)index));
            var key = new char[list.Length];
            for (var element = 0; element < list.Length; element++) key[element] = (char)list[element];
            indexes.TryAdd(new string(key), checked((ushort)index));
        }

        return indexes;
    }

    private static ushort FindList(Dictionary<string, ushort> lists, GesReadOnlyArray<ushort> values)
    {
        var key = new char[values.Count];
        for (var element = 0; element < values.Count; element++) key[element] = (char)values[element];
        if (lists.TryGetValue(new string(key), out var index)) return index;
        if (values.Count == 0) return ushort.MaxValue;
        throw Format(GesProgramFormatErrorCode.InvalidListIndex, "A binding list is not present in UInt16IndexListSegment.");
    }

    private static void WriteSectionHeader(ref SpanWriter writer, GesSectionType type, GesSectionFlags flags, int payloadLength, ushort version = SectionVersion)
        => WriteSectionHeader(ref writer, (ushort)type, flags, payloadLength, version);

    private static void WriteSectionHeader(ref SpanWriter writer, ushort type, GesSectionFlags flags, int payloadLength, ushort version)
    {
        writer.WriteUInt16(type);
        writer.WriteUInt16((ushort)flags);
        writer.WriteUInt16(version);
        writer.WriteUInt16(0);
        writer.WriteUInt32(checked((uint)payloadLength));
    }

    private static long AddSection(long total, int payloadLength)
        => checked(total + GesBinaryFormat.SectionHeaderSize + payloadLength);

    private static int CheckedPayloadSize(long value)
    {
        if (value < 0 || value > uint.MaxValue || value > int.MaxValue)
            throw Format(GesProgramFormatErrorCode.SectionTooLarge, "A section payload exceeds the V1 size range.");
        return checked((int)value);
    }

    private static GesProgramFormatException Format(GesProgramFormatErrorCode code, string message)
        => new(code, message);

    private ref struct SpanWriter
    {
        private readonly Span<byte> _destination;
        internal SpanWriter(Span<byte> destination) { _destination = destination; Offset = 0; }
        internal int Offset { get; private set; }
        internal void WriteByte(byte value) => _destination[Offset++] = value;
        internal void WriteUInt16(ushort value)
        {
            _destination[Offset++] = (byte)value;
            _destination[Offset++] = (byte)(value >> 8);
        }
        internal void WriteUInt32(uint value)
        {
            WriteUInt16((ushort)value);
            WriteUInt16((ushort)(value >> 16));
        }
        internal void WriteUInt64(ulong value)
        {
            WriteUInt32((uint)value);
            WriteUInt32((uint)(value >> 32));
        }
        internal void WriteBytes(ReadOnlySpan<byte> bytes)
        {
            bytes.CopyTo(_destination[Offset..]);
            Offset += bytes.Length;
        }
        internal void WriteString(string value)
        {
            var count = Utf8.GetByteCount(value);
            WriteUInt32(checked((uint)count));
            Offset += Utf8.GetBytes(value.AsSpan(), _destination[Offset..]);
        }
    }
}
