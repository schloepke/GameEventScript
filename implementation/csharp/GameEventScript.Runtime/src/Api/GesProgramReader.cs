// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text;
using static GameEventScript.Api.GesBindingSegment;

namespace GameEventScript.Api;

/// <summary>
/// Decodes bounded, portable <c>.gesb</c> V1 bytes into an immutable program.
/// </summary>
internal static class GesProgramReader
{
    private const ushort KnownFlagMask = (ushort)(GesSectionFlags.Required | GesSectionFlags.CompressionMask);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>
    /// Reads and fully validates a program from one complete <c>.gesb</c> image.
    /// </summary>
    /// <param name="bytes">The complete byte image. The returned program owns all retained data.</param>
    /// <param name="options">Optional retention and resource limits; defaults preserve all supported and opaque optional sections.</param>
    /// <returns>A structurally and semantically validated immutable program.</returns>
    /// <exception cref="GesProgramFormatException">Thrown with a stable error code when the image is malformed, unsupported, exceeds limits, or describes an invalid program.</exception>
    public static GameEventScriptProgram Read(ReadOnlySpan<byte> bytes, GesProgramReadOptions? options = null)
    {
        var readOptions = options ?? new GesProgramReadOptions();
        var limits = readOptions.Limits ?? throw new ArgumentException("Read limits must not be null.", nameof(options));
        ValidateLimits(limits);
        if (bytes.Length > limits.MaxFileBytes) Throw(GesProgramFormatErrorCode.FileTooLarge, "The .gesb file exceeds MaxFileBytes.");
        if (bytes.Length < GesBinaryFormat.HeaderSize) Throw(GesProgramFormatErrorCode.InvalidHeaderSize, "The .gesb file is shorter than its fixed header.");

        var header = new PayloadReader(bytes, 0, null);
        if (header.ReadByte() != GesBinaryFormat.MagicG || header.ReadByte() != GesBinaryFormat.MagicE ||
            header.ReadByte() != GesBinaryFormat.MagicS || header.ReadByte() != GesBinaryFormat.MagicB)
            Throw(GesProgramFormatErrorCode.InvalidMagic, "The file does not start with ASCII 'GESB'.");
        var formatVersion = header.ReadUInt16();
        if (formatVersion != GesBinaryFormat.Version) Throw(GesProgramFormatErrorCode.UnsupportedFormatVersion, $"Unsupported .gesb version '{formatVersion}'.", 4);
        if (header.ReadUInt16() != 0) Throw(GesProgramFormatErrorCode.InvalidHeaderFlags, "V1 file-header flags must be zero.", 6);
        if (header.ReadUInt32() != GesBinaryFormat.HeaderSize) Throw(GesProgramFormatErrorCode.InvalidHeaderSize, "V1 HeaderSize must be 16.", 8);
        if (header.ReadUInt32() != bytes.Length) Throw(GesProgramFormatErrorCode.FileSizeMismatch, "Header FileSize does not equal the supplied byte count.", 12);

        var sections = ScanSections(bytes, limits, readOptions.Retention, out var opaqueSections);
        var metadataSection = Require(sections, GesSectionType.ProgramMetadata);
        var strings = ReadStringConstants(bytes, Require(sections, GesSectionType.StringConstants), limits);
        var lists = ReadIndexLists(bytes, Require(sections, GesSectionType.UInt16IndexLists), limits);
        var metadata = ReadProgramMetadata(bytes, metadataSection, strings);
        var bindings = ReadBindings(bytes, Require(sections, GesSectionType.Bindings), strings, lists, limits);
        var code = ReadCode(bytes, Require(sections, GesSectionType.Code), limits);

        GesDebugSymbolsSegment? debug = null;
        GesSourceMapSegment? sourceMap = null;
        GesSourceArchiveSegment? sourceArchive = null;
        GesBuildMetadataSegment? buildMetadata = null;
        if (readOptions.Retention != GesProgramRetention.RuntimeOnly)
        {
            if (Find(sections, GesSectionType.DebugSymbols) is { ParseKnown: true } debugSection) debug = ReadDebugSymbols(bytes, debugSection);
            if (Find(sections, GesSectionType.SourceMap) is { ParseKnown: true } sourceMapSection) sourceMap = ReadSourceMap(bytes, sourceMapSection);
            if (Find(sections, GesSectionType.SourceArchive) is { ParseKnown: true } archiveSection) sourceArchive = ReadSourceArchive(bytes, archiveSection, limits);
            if (Find(sections, GesSectionType.BuildMetadata) is { ParseKnown: true } buildSection) buildMetadata = ReadBuildMetadata(bytes, buildSection);
        }

        var program = new GameEventScriptProgram(
            formatVersion,
            metadata.ModuleName,
            metadata.ProgramVersion,
            metadata.RequiredRegisters,
            metadata.RequiredCallDepth,
            strings,
            lists,
            bindings,
            code,
            debug,
            sourceMap,
            sourceArchive,
            buildMetadata,
            opaqueSections);
        program.Validate();
        return program;
    }

    private static List<SectionDescriptor> ScanSections(ReadOnlySpan<byte> bytes, GesProgramReadLimits limits, GesProgramRetention retention, out GesOpaqueSection[] opaque)
    {
        var sections = new List<SectionDescriptor>();
        var opaqueList = new List<GesOpaqueSection>();
        var seenKnown = new HashSet<ushort>();
        long retainedOpaqueBytes = 0;
        var offset = checked((int)GesBinaryFormat.HeaderSize);
        var ordinal = 0;
        while (offset < bytes.Length)
        {
            if (sections.Count >= limits.MaxSectionCount) Throw(GesProgramFormatErrorCode.TooManySections, "The file exceeds MaxSectionCount.", offset);
            if (bytes.Length - offset < GesBinaryFormat.SectionHeaderSize)
                Throw(GesProgramFormatErrorCode.TruncatedSectionHeader, "A section header is truncated.", offset);
            var sectionHeader = new PayloadReader(bytes.Slice(offset, checked((int)GesBinaryFormat.SectionHeaderSize)), offset, null);
            var type = sectionHeader.ReadUInt16();
            var flags = sectionHeader.ReadUInt16();
            var version = sectionHeader.ReadUInt16();
            var reserved = sectionHeader.ReadUInt16();
            var payloadLength = sectionHeader.ReadUInt32();
            if (type is 0 or ushort.MaxValue) Throw(GesProgramFormatErrorCode.InvalidSectionType, "Section type 0x0000 and 0xFFFF are invalid.", offset, type);
            if ((flags & ~KnownFlagMask) != 0) Throw(GesProgramFormatErrorCode.InvalidSectionFlags, "Section flags contain unassigned V1 bits.", offset + 2, type);
            if (reserved != 0) Throw(GesProgramFormatErrorCode.InvalidSectionReserved, "Section Reserved must be zero.", offset + 6, type);
            if (payloadLength > int.MaxValue || payloadLength > bytes.Length - offset - GesBinaryFormat.SectionHeaderSize)
                Throw(GesProgramFormatErrorCode.TruncatedSectionPayload, "A section payload extends beyond FileSize.", offset + 8, type);

            var required = (flags & (ushort)GesSectionFlags.Required) != 0;
            var codec = flags & (ushort)GesSectionFlags.CompressionMask;
            var known = IsKnown(type);
            var requiredRuntime = IsRequiredRuntime(type);
            if (known && !seenKnown.Add(type)) Throw(GesProgramFormatErrorCode.DuplicateSection, "A singleton known section occurs more than once.", offset, type);
            if (requiredRuntime && !required) Throw(GesProgramFormatErrorCode.InvalidSectionFlags, "A runtime section must carry the Required flag.", offset + 2, type);
            if (known && !requiredRuntime && required) Throw(GesProgramFormatErrorCode.UnknownRequiredSection, "Optional V1 sections cannot be required.", offset + 2, type);
            if (!known && required) Throw(GesProgramFormatErrorCode.UnknownRequiredSection, "An unknown Required section cannot be loaded.", offset, type);

            var supportedKnown = known && version == 1 && codec == 0;
            if (requiredRuntime && version != 1) Throw(GesProgramFormatErrorCode.UnsupportedSectionVersion, "Required V1 section has an unsupported version.", offset + 4, type);
            if (requiredRuntime && codec != 0) Throw(GesProgramFormatErrorCode.UnsupportedCompression, "Required V1 section uses an unsupported compression codec.", offset + 2, type);

            var payloadOffset = checked(offset + (int)GesBinaryFormat.SectionHeaderSize);
            var descriptor = new SectionDescriptor(type, (GesSectionFlags)flags, version, payloadOffset, checked((int)payloadLength), ordinal, supportedKnown);
            sections.Add(descriptor);
            var retainOpaque = retention == GesProgramRetention.PreserveAll && (!known || !supportedKnown);
            if (retainOpaque)
            {
                retainedOpaqueBytes = checked(retainedOpaqueBytes + payloadLength);
                if (retainedOpaqueBytes > limits.MaxRetainedOpaqueBytes) Throw(GesProgramFormatErrorCode.ReaderLimitExceeded, "Opaque payloads exceed MaxRetainedOpaqueBytes.", offset, type);
                opaqueList.Add(new GesOpaqueSection(type, (GesSectionFlags)flags, version, bytes.Slice(payloadOffset, checked((int)payloadLength)).ToArray(), ordinal));
            }
            offset = checked(payloadOffset + (int)payloadLength);
            ordinal++;
        }
        opaque = opaqueList.ToArray();
        return sections;
    }

    private static ProgramMetadata ReadProgramMetadata(ReadOnlySpan<byte> bytes, SectionDescriptor section, GesStringConstantSegment strings)
    {
        if (section.PayloadLength != 16) Throw(GesProgramFormatErrorCode.InvalidPayloadLength, "ProgramMetadataSegment payload must be 16 bytes.", section.PayloadOffset, section.Type);
        var reader = Reader(bytes, section);
        var moduleIndex = reader.ReadUInt16();
        var registers = reader.ReadUInt16();
        var callDepth = reader.ReadUInt16();
        if (reader.ReadUInt16() != 0) Throw(GesProgramFormatErrorCode.InvalidSectionReserved, "ProgramMetadata Reserved must be zero.", section.PayloadOffset + 6, section.Type);
        var programVersion = reader.ReadUInt64();
        if (moduleIndex >= strings.Slices.Count) Throw(GesProgramFormatErrorCode.InvalidStringIndex, "ModuleNameStringIndex is invalid.", section.PayloadOffset, section.Type);
        return new ProgramMetadata(strings.Resolve(moduleIndex), programVersion, registers, callDepth);
    }

    private static GesStringConstantSegment ReadStringConstants(ReadOnlySpan<byte> bytes, SectionDescriptor section, GesProgramReadLimits limits)
    {
        var reader = Reader(bytes, section);
        var count = reader.ReadCount(limits.MaxStringEntries);
        var slices = new GesStringConstantSegment.SliceEntry[count];
        // The pool bytes are at most the section payload; copy each string as a span into one buffer.
        var data = new byte[reader.Remaining];
        var used = 0;
        for (var index = 0; index < count; index++)
        {
            var length = reader.ReadLength();
            var value = reader.ReadBytes(length, index);
            try { _ = StrictUtf8.GetString(value); }
            catch (DecoderFallbackException exception) { throw Format(GesProgramFormatErrorCode.InvalidUtf8, "StringConstantSegment contains invalid UTF-8.", reader.AbsoluteOffset - length, section.Type, index, exception); }
            slices[index] = new GesStringConstantSegment.SliceEntry { Start = used, Length = length };
            value.CopyTo(data.AsSpan(used));
            used += length;
        }
        reader.RequireEnd();
        Array.Resize(ref data, used);
        return GesStringConstantSegment.FromOwned(slices, data);
    }

    private static GesUInt16IndexListSegment ReadIndexLists(ReadOnlySpan<byte> bytes, SectionDescriptor section, GesProgramReadLimits limits)
    {
        var reader = Reader(bytes, section);
        var count = reader.ReadCount(limits.MaxIndexLists);
        var slices = new GesUInt16IndexListSegment.SliceEntry[count];
        var data = new ushort[reader.Remaining / 2];
        var used = 0;
        for (var index = 0; index < count; index++)
        {
            var elementCount = reader.ReadLength();
            if (elementCount > reader.Remaining / 2) Throw(GesProgramFormatErrorCode.TruncatedSectionPayload, "Index list exceeds its section payload.", reader.AbsoluteOffset, section.Type, index);
            slices[index] = new GesUInt16IndexListSegment.SliceEntry { Start = used, Length = elementCount };
            for (var element = 0; element < elementCount; element++) data[used++] = reader.ReadUInt16();
        }
        reader.RequireEnd();
        Array.Resize(ref data, used);
        return GesUInt16IndexListSegment.FromOwned(slices, data);
    }

    private static GesBindingSegment ReadBindings(ReadOnlySpan<byte> bytes, SectionDescriptor section, GesStringConstantSegment strings, GesUInt16IndexListSegment lists, GesProgramReadLimits limits)
    {
        var reader = Reader(bytes, section);
        var count = reader.ReadCount(limits.MaxBindings);
        if (count > reader.Remaining / 20 || reader.Remaining != count * 20) Throw(GesProgramFormatErrorCode.InvalidPayloadLength, "BindingSegment length does not match EntryCount.", reader.AbsoluteOffset, section.Type);
        var entries = new GesBindingSegment.Entry[count];
        var resolvedLists = new IReadOnlyList<ushort>?[lists.Slices.Count];
        GesBindingSegment.SharedTagGroups?[]? resolvedAlternatives = null;
        for (var index = 0; index < count; index++)
        {
            var kind = (GesBinaryBindKind)reader.ReadByte();
            var flags = reader.ReadByte();
            if ((flags & ~(GesBindingSegment.TagAlternativesFlag | GesBindingSegment.ResolvedArgumentsFlag)) != 0)
                Throw(GesProgramFormatErrorCode.InvalidSectionFlags, "Binding Flags contain an unknown bit.", reader.AbsoluteOffset - 1, section.Type, index);
            var id = reader.ReadUInt16();
            var name = reader.ReadUInt16();
            var arguments = ResolveList(lists, resolvedLists, reader.ReadUInt16(), section, index);
            var requiredTags = ResolveList(lists, resolvedLists, reader.ReadUInt16(), section, index);
            var excludedTags = ResolveList(lists, resolvedLists, reader.ReadUInt16(), section, index);
            var entryAddress = reader.ReadUInt16();
            var requiredRegisters = reader.ReadUInt16();
            var requiredDepth = reader.ReadUInt16();
            var alternativesList = reader.ReadUInt16();
            GesBindingSegment.SharedTagGroups? alternatives = null;
            ushort[]? resolvedArguments = null;
            if (flags == 0)
            {
                if (alternativesList != 0) Throw(GesProgramFormatErrorCode.InvalidSectionReserved, "Binding HandlerList must be zero without a handler flag.", reader.AbsoluteOffset - 2, section.Type, index);
            }
            else if (flags == GesBindingSegment.TagAlternativesFlag)
            {
                alternatives = ReadTagAlternatives(lists, resolvedAlternatives ??= new GesBindingSegment.SharedTagGroups?[lists.Slices.Count], alternativesList, section, index);
            }
            else
            {
                (resolvedArguments, alternatives) = ReadHandlerList(lists, alternativesList, (flags & GesBindingSegment.TagAlternativesFlag) != 0, section, index);
            }

            entries[index] = new GesBindingSegment.Entry(kind, name, arguments, entryAddress, id, requiredTags, excludedTags, requiredRegisters, requiredDepth, alternatives, resolvedArguments);
        }
        reader.RequireEnd();
        return new GesBindingSegment(entries);
    }

    private static GesCodeSegment ReadCode(ReadOnlySpan<byte> bytes, SectionDescriptor section, GesProgramReadLimits limits)
    {
        var reader = Reader(bytes, section);
        var count = reader.ReadCount(limits.MaxInstructions);
        if (count > reader.Remaining / 16 || reader.Remaining != count * 16) Throw(GesProgramFormatErrorCode.InvalidPayloadLength, "CodeSegment length does not match InstructionCount.", reader.AbsoluteOffset, section.Type);
        var instructions = new GesBytecodeInstruction[count];
        for (var index = 0; index < count; index++)
        {
            instructions[index] = new GesBytecodeInstruction
            {
                OpCode = (GesBytecodeOpCode)reader.ReadByte(),
                UnitAndFlags = reader.ReadByte(),
                DestinationRegister = reader.ReadUInt16(),
                XRegister = reader.ReadUInt16(),
                YRegister = reader.ReadUInt16(),
                Payload = reader.ReadUInt64()
            };
        }
        reader.RequireEnd();
        return new GesCodeSegment(instructions);
    }

    private static GesDebugSymbolsSegment ReadDebugSymbols(ReadOnlySpan<byte> bytes, SectionDescriptor section)
    {
        var reader = Reader(bytes, section);
        var nameCount = reader.ReadCount(ushort.MaxValue);
        var names = new string[nameCount];
        for (var index = 0; index < nameCount; index++) names[index] = reader.ReadString(index);
        var symbolCount = reader.ReadCount(ushort.MaxValue);
        if (symbolCount > reader.Remaining / 16 || reader.Remaining != symbolCount * 16) Throw(GesProgramFormatErrorCode.InvalidPayloadLength, "DebugSymbols length does not match SymbolCount.", reader.AbsoluteOffset, section.Type);
        var symbols = new GesDebugSymbol[symbolCount];
        for (var index = 0; index < symbolCount; index++)
        {
            var kind = (GesDebugSymbolKind)reader.ReadByte();
            if (reader.ReadByte() != 0) Throw(GesProgramFormatErrorCode.InvalidSectionReserved, "Debug symbol Reserved must be zero.", reader.AbsoluteOffset - 1, section.Type, index);
            var register = reader.ReadUInt16();
            var nameIndex = reader.ReadUInt32();
            var codeStart = reader.ReadUInt32();
            var codeLength = reader.ReadUInt32();
            if (nameIndex >= names.Length) Throw(GesProgramFormatErrorCode.InvalidStringIndex, "Debug symbol NameIndex is invalid.", reader.AbsoluteOffset - 12, section.Type, index);
            symbols[index] = new GesDebugSymbol(kind, register, names[nameIndex], codeStart, codeLength);
        }
        reader.RequireEnd();
        return new GesDebugSymbolsSegment(symbols);
    }

    private static GesSourceMapSegment ReadSourceMap(ReadOnlySpan<byte> bytes, SectionDescriptor section)
    {
        var reader = Reader(bytes, section);
        var sourceCount = reader.ReadCount(ushort.MaxValue);
        var sources = new GesSourceMapSource[sourceCount];
        for (var index = 0; index < sourceCount; index++)
        {
            var name = reader.ReadString(index);
            var byteLength = reader.ReadUInt32();
            var hash = reader.ReadBytes(32, index).ToArray();
            var lineCount = reader.ReadCount(int.MaxValue);
            if (lineCount > reader.Remaining / 4) Throw(GesProgramFormatErrorCode.TruncatedSectionPayload, "SourceMap line offsets exceed the payload.", reader.AbsoluteOffset, section.Type, index);
            var lines = new uint[lineCount];
            for (var line = 0; line < lineCount; line++) lines[line] = reader.ReadUInt32();
            sources[index] = new GesSourceMapSource(checked((uint)index), name, byteLength, hash, lines);
        }
        var mappingCount = reader.ReadCount(int.MaxValue);
        if (mappingCount > reader.Remaining / 20 || reader.Remaining != mappingCount * 20) Throw(GesProgramFormatErrorCode.InvalidPayloadLength, "SourceMap mapping length is invalid.", reader.AbsoluteOffset, section.Type);
        var mappings = new GesSourceMapEntry[mappingCount];
        for (var index = 0; index < mappingCount; index++) mappings[index] = new GesSourceMapEntry(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32());
        reader.RequireEnd();
        return new GesSourceMapSegment(sources, mappings);
    }

    private static GesSourceArchiveSegment ReadSourceArchive(ReadOnlySpan<byte> bytes, SectionDescriptor section, GesProgramReadLimits limits)
    {
        var reader = Reader(bytes, section);
        var count = reader.ReadCount(ushort.MaxValue);
        var sources = new GesSourceArchiveEntry[count];
        long contentBytes = 0;
        for (var index = 0; index < count; index++)
        {
            var id = reader.ReadUInt32();
            var name = reader.ReadString(index);
            var length = reader.ReadLength();
            contentBytes = checked(contentBytes + length);
            if (contentBytes > limits.MaxSourceArchiveBytes) Throw(GesProgramFormatErrorCode.ReaderLimitExceeded, "SourceArchive exceeds MaxSourceArchiveBytes.", reader.AbsoluteOffset, section.Type, index);
            var content = reader.ReadBytes(length, index).ToArray();
            try { _ = StrictUtf8.GetString(content); }
            catch (DecoderFallbackException exception) { throw Format(GesProgramFormatErrorCode.InvalidUtf8, "SourceArchive contains invalid UTF-8.", reader.AbsoluteOffset - length, section.Type, index, exception); }
            sources[index] = new GesSourceArchiveEntry(id, name, content);
        }
        reader.RequireEnd();
        return new GesSourceArchiveSegment(sources);
    }

    private static GesBuildMetadataSegment ReadBuildMetadata(ReadOnlySpan<byte> bytes, SectionDescriptor section)
    {
        var reader = Reader(bytes, section);
        var compilerId = reader.ReadString(0);
        var compilerVersion = reader.ReadString(1);
        reader.RequireEnd();
        return new GesBuildMetadataSegment(compilerId, compilerVersion);
    }

    private static IReadOnlyList<ushort>? ResolveList(GesUInt16IndexListSegment lists, IReadOnlyList<ushort>?[] resolvedLists, ushort index, SectionDescriptor section, int entryIndex)
    {
        if (index == ushort.MaxValue) return null;
        if (index >= lists.Slices.Count) Throw(GesProgramFormatErrorCode.InvalidListIndex, "Binding references a missing UInt16 index list.", section.PayloadOffset, section.Type, entryIndex);
        if (resolvedLists[index] is { } resolved) return resolved;
        var list = lists.Resolve(index);
        var result = new ushort[list.Length];
        for (var element = 0; element < list.Length; element++) result[element] = list[element];
        return resolvedLists[index] = new GesReadOnlyArray<ushort>(result);
    }

    // Bindings naming the same list share one immutable group set, so a repeated list costs its size only once.
    private static GesBindingSegment.SharedTagGroups ReadTagAlternatives(GesUInt16IndexListSegment lists, GesBindingSegment.SharedTagGroups?[] resolved, ushort index, SectionDescriptor section, int entryIndex)
    {
        RequireHandlerList(lists, index, section, entryIndex);
        if (resolved[index] is { } shared) return shared;
        return resolved[index] = ReadTagGroups(lists.Resolve(index), 0, section, entryIndex);
    }

    // A handler with resolved arguments names a list that begins with their count and ascending positions; the
    // alternative groups, when flagged, follow them.
    private static (ushort[] Resolved, GesBindingSegment.SharedTagGroups? Alternatives) ReadHandlerList(GesUInt16IndexListSegment lists, ushort index, bool alternatives, SectionDescriptor section, int entryIndex)
    {
        RequireHandlerList(lists, index, section, entryIndex);
        var list = lists.Resolve(index);
        var count = list.Length > 0 ? list[0] : 0;
        if (count == 0 || count > list.Length - 1) Throw(GesProgramFormatErrorCode.InvalidProgram, "Binding HandlerList is malformed.", section.PayloadOffset, section.Type, entryIndex);
        var positions = new ushort[count];
        for (var position = 0; position < count; position++) positions[position] = list[1 + position];
        if (alternatives) return (positions, ReadTagGroups(list, 1 + count, section, entryIndex));
        if (list.Length != 1 + count) Throw(GesProgramFormatErrorCode.InvalidProgram, "Binding HandlerList is malformed.", section.PayloadOffset, section.Type, entryIndex);
        return (positions, null);
    }

    private static void RequireHandlerList(GesUInt16IndexListSegment lists, ushort index, SectionDescriptor section, int entryIndex)
    {
        if (index == ushort.MaxValue) Throw(GesProgramFormatErrorCode.InvalidProgram, "Binding with handler flags names no HandlerList.", section.PayloadOffset, section.Type, entryIndex);
        if (index >= lists.Slices.Count) Throw(GesProgramFormatErrorCode.InvalidListIndex, "Binding references a missing UInt16 index list.", section.PayloadOffset, section.Type, entryIndex);
    }

    private static GesBindingSegment.SharedTagGroups ReadTagGroups(GesUInt16IndexList list, int start, SectionDescriptor section, int entryIndex)
    {
        var groups = new List<GesReadOnlyArray<ushort>>();
        var position = start;
        while (position < list.Length)
        {
            var count = list[position++];
            if (count == 0 || count > list.Length - position) Throw(GesProgramFormatErrorCode.InvalidProgram, "Binding tag alternatives are malformed.", section.PayloadOffset, section.Type, entryIndex);
            var tags = new ushort[count];
            for (var tag = 0; tag < count; tag++) tags[tag] = list[position++];
            groups.Add(GesReadOnlyArray<ushort>.FromOwnedArray(tags));
        }

        if (groups.Count == 0) Throw(GesProgramFormatErrorCode.InvalidProgram, "Binding tag alternatives are empty.", section.PayloadOffset, section.Type, entryIndex);
        return new GesBindingSegment.SharedTagGroups(GesReadOnlyArray<GesReadOnlyArray<ushort>>.FromOwnedArray([.. groups]));
    }

    private static SectionDescriptor Require(List<SectionDescriptor> sections, GesSectionType type)
        => Find(sections, type) ?? throw Format(GesProgramFormatErrorCode.MissingRequiredSection, $"Required section {type} is missing.", sectionType: (ushort)type);

    private static SectionDescriptor? Find(List<SectionDescriptor> sections, GesSectionType type)
    {
        for (var index = 0; index < sections.Count; index++) if (sections[index].Type == (ushort)type) return sections[index];
        return null;
    }

    private static bool IsRequiredRuntime(ushort type)
        => type is (ushort)GesSectionType.ProgramMetadata or (ushort)GesSectionType.StringConstants or (ushort)GesSectionType.UInt16IndexLists or
            (ushort)GesSectionType.Bindings or (ushort)GesSectionType.Code;

    private static bool IsKnown(ushort type)
        => IsRequiredRuntime(type) || type is (ushort)GesSectionType.DebugSymbols or (ushort)GesSectionType.SourceMap or (ushort)GesSectionType.SourceArchive or (ushort)GesSectionType.BuildMetadata;

    private static PayloadReader Reader(ReadOnlySpan<byte> bytes, SectionDescriptor section)
        => new(bytes.Slice(section.PayloadOffset, section.PayloadLength), section.PayloadOffset, section.Type);

    private static void ValidateLimits(GesProgramReadLimits limits)
    {
        if (limits.MaxFileBytes < GesBinaryFormat.HeaderSize || limits.MaxSectionCount < 1 || limits.MaxSourceArchiveBytes < 0 || limits.MaxRetainedOpaqueBytes < 0 ||
            limits.MaxInstructions is < 0 or > ushort.MaxValue || limits.MaxBindings is < 0 or > ushort.MaxValue || limits.MaxStringEntries is < 0 or > ushort.MaxValue || limits.MaxIndexLists is < 0 or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(limits), "Reader limits are outside the V1 supported range.");
    }

    private static GesProgramFormatException Format(GesProgramFormatErrorCode code, string message, long? offset = null, ushort? sectionType = null, int? entryIndex = null, Exception? inner = null)
        => new(code, message, offset, sectionType, entryIndex, inner);

    private static void Throw(GesProgramFormatErrorCode code, string message, long? offset = null, ushort? sectionType = null, int? entryIndex = null)
        => throw Format(code, message, offset, sectionType, entryIndex);

    private readonly record struct SectionDescriptor(ushort Type, GesSectionFlags Flags, ushort Version, int PayloadOffset, int PayloadLength, int Ordinal, bool ParseKnown);
    private readonly record struct ProgramMetadata(string ModuleName, ulong ProgramVersion, ushort RequiredRegisters, ushort RequiredCallDepth);

    private ref struct PayloadReader
    {
        private readonly ReadOnlySpan<byte> _bytes;
        private readonly int _baseOffset;
        private readonly ushort? _sectionType;
        private int _offset;

        internal PayloadReader(ReadOnlySpan<byte> bytes, int baseOffset, ushort? sectionType) { _bytes = bytes; _baseOffset = baseOffset; _sectionType = sectionType; _offset = 0; }
        internal int Remaining => _bytes.Length - _offset;
        internal int AbsoluteOffset => _baseOffset + _offset;
        internal byte ReadByte() { Require(1); return _bytes[_offset++]; }
        internal ushort ReadUInt16()
        {
            Require(2);
            var value = (ushort)(_bytes[_offset] | _bytes[_offset + 1] << 8);
            _offset += 2;
            return value;
        }
        internal uint ReadUInt32()
        {
            var low = ReadUInt16();
            var high = ReadUInt16();
            return (uint)(low | high << 16);
        }
        internal ulong ReadUInt64()
        {
            var low = ReadUInt32();
            var high = ReadUInt32();
            return low | (ulong)high << 32;
        }
        internal int ReadCount(int maximum)
        {
            var value = ReadUInt32();
            if (value > maximum || value > int.MaxValue) Throw(GesProgramFormatErrorCode.TooManyEntries, "Entry count exceeds its configured or V1 limit.", AbsoluteOffset - 4, _sectionType);
            return checked((int)value);
        }
        internal int ReadLength()
        {
            var value = ReadUInt32();
            if (value > int.MaxValue) Throw(GesProgramFormatErrorCode.SectionTooLarge, "Length exceeds the portable in-memory range.", AbsoluteOffset - 4, _sectionType);
            return checked((int)value);
        }
        internal ReadOnlySpan<byte> ReadBytes(int length, int? entryIndex = null)
        {
            Require(length, entryIndex);
            var value = _bytes.Slice(_offset, length);
            _offset += length;
            return value;
        }
        internal string ReadString(int? entryIndex = null)
        {
            var length = ReadLength();
            var value = ReadBytes(length, entryIndex);
            try { return StrictUtf8.GetString(value); }
            catch (DecoderFallbackException exception) { throw Format(GesProgramFormatErrorCode.InvalidUtf8, "String contains invalid UTF-8.", AbsoluteOffset - length, _sectionType, entryIndex, exception); }
        }
        internal void RequireEnd()
        {
            if (_offset != _bytes.Length) Throw(GesProgramFormatErrorCode.InvalidPayloadLength, "Section payload has trailing or unconsumed bytes.", AbsoluteOffset, _sectionType);
        }
        private void Require(int count, int? entryIndex = null)
        {
            if (count < 0 || count > Remaining) Throw(GesProgramFormatErrorCode.TruncatedSectionPayload, "Section payload is truncated.", AbsoluteOffset, _sectionType, entryIndex);
        }
    }
}
