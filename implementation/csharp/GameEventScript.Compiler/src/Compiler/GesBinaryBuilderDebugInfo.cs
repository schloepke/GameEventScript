// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Syntax;

namespace GameEventScript.Compiler;

internal sealed partial class GesBinaryBuilder
{
    private GesDebugInfoOptions _debugInfoOptions;
    private IReadOnlyList<GesSourceDocument> _sourceDocuments = [];

    internal GesBinaryBuilder WithDebugInfo(GesDebugInfoOptions options, IReadOnlyList<GesSourceDocument> sources)
    {
        _debugInfoOptions = options;
        _sourceDocuments = sources ?? [];
        return this;
    }

    private DebugSegments BuildDebugSegments(IReadOnlyList<PlanItem> items, IReadOnlyDictionary<int, ushort> registerMap)
    {
        var symbols = (_debugInfoOptions & GesDebugInfoOptions.DebugSymbols) != 0
            ? BuildDebugSymbols(items, registerMap)
            : null;
        var map = (_debugInfoOptions & GesDebugInfoOptions.SourceMap) != 0
            ? BuildSourceMap(items)
            : null;
        var archive = (_debugInfoOptions & GesDebugInfoOptions.SourceArchive) != 0
            ? BuildSourceArchive()
            : null;
        return new DebugSegments(symbols, map, archive);
    }

    private GesDebugSymbolsSegment BuildDebugSymbols(IReadOnlyList<PlanItem> items, IReadOnlyDictionary<int, ushort> registerMap)
    {
        var routineStarts = new int[_routines.Count];
        var routineEnds = new int[_routines.Count];
        Array.Fill(routineStarts, -1);
        var codeAddress = 0;
        for (var index = 0; index < items.Count; index++)
        {
            if (items[index].Instruction is not { } instruction) continue;
            if (instruction.RoutineId >= 0)
            {
                if (routineStarts[instruction.RoutineId] < 0) routineStarts[instruction.RoutineId] = codeAddress;
                routineEnds[instruction.RoutineId] = codeAddress + 1;
            }
            codeAddress++;
        }

        var symbols = new List<GesDebugSymbol>();
        for (var registerIndex = 0; registerIndex < _registers.Count; registerIndex++)
        {
            var register = _registers[registerIndex];
            if (!IsDebugSymbol(register) || !registerMap.TryGetValue(register.Id, out var physical)) continue;
            var routine = _routines[register.RoutineId];
            if (routineStarts[routine.Id] < 0) continue;
            var kind = ContainsRegister(routine.ArgumentRegisters, register.Id)
                ? GesDebugSymbolKind.Parameter
                : GesDebugSymbolKind.Local;
            symbols.Add(new GesDebugSymbol(kind, physical, register.Name!, checked((uint)routineStarts[routine.Id]), checked((uint)(routineEnds[routine.Id] - routineStarts[routine.Id]))));
        }
        RequireSymbolLimit(symbols.Count, registerMap);
        return new GesDebugSymbolsSegment(symbols);
    }

    // Only parameters and locals of routines with a binding are named.
    private bool IsDebugSymbol(RegisterSymbol register)
        => !register.IsTemporary && register.IsDebugVisible && !string.IsNullOrWhiteSpace(register.Name) && register.RoutineId >= 0 && _routines[register.RoutineId].Kind.HasValue;

    private GesSourceMapSegment BuildSourceMap(IReadOnlyList<PlanItem> items)
    {
        var sourceMetadata = new GesSourceMapSource[_sourceDocuments.Count];
        var sourceData = new SourceData[_sourceDocuments.Count];
        using var sha256 = SHA256.Create();
        for (var index = 0; index < _sourceDocuments.Count; index++)
        {
            var document = _sourceDocuments[index];
            var utf8 = Encoding.UTF8.GetBytes(document.Text);
            var charLines = BuildLineStartCharacters(document.Text);
            var byteLines = new uint[charLines.Length];
            for (var line = 1; line < charLines.Length; line++) byteLines[line] = checked(byteLines[line - 1] + (uint)Encoding.UTF8.GetByteCount(document.Text, charLines[line - 1], charLines[line] - charLines[line - 1]));
            var hash = sha256.ComputeHash(utf8);
            sourceMetadata[index] = new GesSourceMapSource(document.SourceId, document.SourceName, checked((uint)utf8.Length), hash, byteLines);
            sourceData[index] = new SourceData(document, charLines, byteLines);
        }

        var mappings = new List<GesSourceMapEntry>();
        uint codeAddress = 0;
        for (var itemIndex = 0; itemIndex < items.Count; itemIndex++)
        {
            var item = items[itemIndex];
            if (item.Instruction is null) continue;
            if (ResolveSourceData(item.SourceRange, sourceData) is { } data && ResolveByteRange(item.SourceRange!, data) is { } range)
            {
                var mapping = new GesSourceMapEntry(codeAddress, 1, data.Document.SourceId, range.Start, range.Length);
                if (mappings.Count > 0)
                {
                    var previous = mappings[^1];
                    if (previous.CodeStart + previous.CodeLength == mapping.CodeStart && previous.SourceId == mapping.SourceId && previous.SourceStartByteOffset == mapping.SourceStartByteOffset &&
                        previous.SourceByteLength == mapping.SourceByteLength)
                    {
                        mappings[^1] = previous with { CodeLength = previous.CodeLength + 1 };
                    }
                    else mappings.Add(mapping);
                }
                else mappings.Add(mapping);
            }
            codeAddress++;
        }
        return new GesSourceMapSegment(sourceMetadata, mappings);
    }

    private GesSourceArchiveSegment BuildSourceArchive()
    {
        var sources = new GesSourceArchiveEntry[_sourceDocuments.Count];
        for (var index = 0; index < _sourceDocuments.Count; index++)
        {
            var source = _sourceDocuments[index];
            sources[index] = new GesSourceArchiveEntry(source.SourceId, source.SourceName, Encoding.UTF8.GetBytes(source.Text));
        }
        return new GesSourceArchiveSegment(sources);
    }

    private static SourceData? ResolveSourceData(GesSourceLocation? location, IReadOnlyList<SourceData> sources)
    {
        if (location is null) return null;
        if (location.SourceId is { } id)
        {
            // The sources are numbered by their place.
            if (id < sources.Count && sources[(int)id].Document.SourceId == id) return sources[(int)id];
            for (var index = 0; index < sources.Count; index++) if (sources[index].Document.SourceId == location.SourceId.Value) return sources[index];
        }
        for (var index = 0; index < sources.Count; index++) if (string.Equals(sources[index].Document.SourceName, location.SourceName, StringComparison.Ordinal)) return sources[index];
        return null;
    }

    private static ByteRange? ResolveByteRange(GesSourceLocation location, SourceData source)
    {
        if (!location.Line.HasValue || !location.Column.HasValue) return null;
        var start = ResolveByteOffset(source, location.Line.Value, location.Column.Value);
        var end = ResolveByteOffset(source, location.EndLine ?? location.Line.Value, location.EndColumn ?? location.Column.Value);
        return new ByteRange(start, end < start ? 0 : end - start);
    }

    // Counts from the start of the line, because counting from the start of the source would take quadratic time.
    private static uint ResolveByteOffset(SourceData source, int line, int column)
    {
        var (text, lineStarts) = (source.Document.Text, source.LineStartCharacters);
        var lineIndex = Math.Clamp(line - 1, 0, lineStarts.Length - 1);
        var start = lineStarts[lineIndex];
        var end = lineIndex + 1 < lineStarts.Length ? lineStarts[lineIndex + 1] : text.Length;
        var offset = GesText.Utf16OffsetForScalarOffset(text, start, end, Math.Max(0, column - 1));
        return checked(source.LineStartBytes[lineIndex] + (uint)Encoding.UTF8.GetByteCount(text, start, offset - start));
    }

    private static int[] BuildLineStartCharacters(string text)
    {
        var starts = new List<int> { 0 };
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\r')
            {
                if (index + 1 < text.Length && text[index + 1] == '\n') index++;
                starts.Add(index + 1);
            }
            else if (text[index] == '\n') starts.Add(index + 1);
        }
        return starts.ToArray();
    }

    private static bool ContainsRegister(IReadOnlyList<GesRegisterRef> registers, int id)
    {
        for (var index = 0; index < registers.Count; index++) if (registers[index].Id == id) return true;
        return false;
    }

    private sealed record DebugSegments(GesDebugSymbolsSegment? Symbols, GesSourceMapSegment? SourceMap, GesSourceArchiveSegment? SourceArchive);
    private sealed record SourceData(GesSourceDocument Document, int[] LineStartCharacters, uint[] LineStartBytes);
    private readonly record struct ByteRange(uint Start, uint Length);
}
