// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;

namespace GameEventScript.Api;

/// <summary>
/// Selects which optional sections <see cref="GameEventScriptProgram.Read"/> keeps. The five required runtime sections
/// are always read, and an unknown section flagged as required always fails.
/// </summary>
public enum GesProgramRetention
{
    /// <summary>
    /// Parses supported known optional sections and retains every other optional section, unknown or with an unsupported
    /// version or compression, as a <see cref="GesOpaqueSection"/>. This is the default.
    /// </summary>
    PreserveAll = 0,
    /// <summary>
    /// Parses supported known optional sections and drops all other optional sections.
    /// </summary>
    PreserveKnown = 1,
    /// <summary>
    /// Reads only the five required runtime sections; debug symbols, source map, source archive, build metadata and opaque
    /// sections are dropped.
    /// </summary>
    RuntimeOnly = 2
}

/// <summary>
/// Resource bounds that <see cref="GameEventScriptProgram.Read"/> checks before allocating. Exceeding a count limit fails
/// with <see cref="GesProgramFormatErrorCode.TooManyEntries"/>, a byte limit with the code named on the property; a
/// limit outside its supported range makes Read throw <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
public sealed class GesProgramReadLimits
{
    /// <summary>
    /// Gets the shared instance with the specification's default limits.
    /// </summary>
    public static GesProgramReadLimits Default { get; } = new();

    /// <summary>
    /// Gets the maximum size of the whole <c>.gesb</c> image in bytes (default 64 MiB, at least
    /// <see cref="GesBinaryFormat.HeaderSize"/>); larger images fail with <see cref="GesProgramFormatErrorCode.FileTooLarge"/>.
    /// </summary>
    public int MaxFileBytes { get; init; } = 64 * 1024 * 1024;
    /// <summary>
    /// Gets the maximum number of sections (default 256, at least 1); more fail with
    /// <see cref="GesProgramFormatErrorCode.TooManySections"/>.
    /// </summary>
    public int MaxSectionCount { get; init; } = 256;
    /// <summary>
    /// Gets the maximum total UTF-8 content bytes of all SourceArchive entries (default 32 MiB, nonnegative); more fail
    /// with <see cref="GesProgramFormatErrorCode.ReaderLimitExceeded"/>.
    /// </summary>
    public int MaxSourceArchiveBytes { get; init; } = 32 * 1024 * 1024;
    /// <summary>
    /// Gets the maximum total payload bytes retained as <see cref="GesOpaqueSection"/> under
    /// <see cref="GesProgramRetention.PreserveAll"/> (default 16 MiB, nonnegative); more fail with
    /// <see cref="GesProgramFormatErrorCode.ReaderLimitExceeded"/>.
    /// </summary>
    public int MaxRetainedOpaqueBytes { get; init; } = 16 * 1024 * 1024;
    /// <summary>
    /// Gets the maximum CodeSegment instruction count, from 0 to 65,535 (the default and V1 maximum).
    /// </summary>
    public int MaxInstructions { get; init; } = ushort.MaxValue;
    /// <summary>
    /// Gets the maximum BindingSegment entry count, from 0 to 65,535 (the default and V1 maximum).
    /// </summary>
    public int MaxBindings { get; init; } = ushort.MaxValue;
    /// <summary>
    /// Gets the maximum StringConstantSegment entry count, from 0 to 65,535 (the default and V1 maximum).
    /// </summary>
    public int MaxStringEntries { get; init; } = ushort.MaxValue;
    /// <summary>
    /// Gets the maximum UInt16IndexListSegment list count, from 0 to 65,535 (the default and V1 maximum).
    /// </summary>
    public int MaxIndexLists { get; init; } = ushort.MaxValue;
}

/// <summary>
/// Options for <see cref="GameEventScriptProgram.Read"/>.
/// </summary>
public sealed class GesProgramReadOptions
{
    /// <summary>
    /// Gets which optional sections to keep; the default is <see cref="GesProgramRetention.PreserveAll"/>.
    /// </summary>
    public GesProgramRetention Retention { get; init; } = GesProgramRetention.PreserveAll;
    /// <summary>
    /// Gets the resource bounds; the default is <see cref="GesProgramReadLimits.Default"/>. It must not be
    /// <see langword="null"/>.
    /// </summary>
    public GesProgramReadLimits Limits { get; init; } = GesProgramReadLimits.Default;
}

/// <summary>
/// Thrown when a <c>.gesb</c> image or a program is malformed, unsupported, exceeds read limits, or violates a program
/// invariant. Raised by reading, writing, size calculation, validation and <c>Host.Load</c>.
/// </summary>
public sealed class GesProgramFormatException : Exception
{
    /// <summary>
    /// Creates the exception and its <see cref="Diagnostic"/> in the decode phase.
    /// </summary>
    /// <param name="errorCode">The stable error code.</param>
    /// <param name="message">The human-readable message; callers must not depend on its text.</param>
    /// <param name="byteOffset">The zero-based byte offset in the image where the problem was found, if known.</param>
    /// <param name="sectionType">The raw type of the affected section, if known.</param>
    /// <param name="entryIndex">The zero-based index of the affected entry within its section, if known.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    public GesProgramFormatException(GesProgramFormatErrorCode errorCode, string message, long? byteOffset = null, ushort? sectionType = null, int? entryIndex = null, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        ByteOffset = byteOffset;
        SectionType = sectionType;
        EntryIndex = entryIndex;
        Diagnostic = new GesDiagnostic(
            GesDiagnosticPhase.Decode,
            GesDiagnosticCodes.Decode(errorCode),
            message,
            TechnicalDetails: BuildTechnicalDetails(byteOffset, sectionType, entryIndex));
    }

    /// <summary>
    /// Gets the stable portable error code.
    /// </summary>
    public GesProgramFormatErrorCode ErrorCode { get; }
    /// <summary>
    /// Gets the zero-based byte offset in the <c>.gesb</c> image, or <see langword="null"/> when the failure has no
    /// position, for example during validation of an in-memory program.
    /// </summary>
    public long? ByteOffset { get; }
    /// <summary>
    /// Gets the raw type of the affected section, or <see langword="null"/> when unknown.
    /// </summary>
    public ushort? SectionType { get; }
    /// <summary>
    /// Gets the zero-based index of the affected entry within its section, or <see langword="null"/> when unknown.
    /// </summary>
    public int? EntryIndex { get; }
    /// <summary>
    /// Gets the equivalent decode-phase diagnostic, whose code is derived from <see cref="ErrorCode"/> and whose technical
    /// details carry the byte offset, section type and entry index.
    /// </summary>
    public GesDiagnostic Diagnostic { get; }

    private static string? BuildTechnicalDetails(long? byteOffset, ushort? sectionType, int? entryIndex)
    {
        if (byteOffset is null && sectionType is null && entryIndex is null) return null;
        return $"byteOffset={byteOffset?.ToString() ?? "-"};sectionType={sectionType?.ToString() ?? "-"};entryIndex={entryIndex?.ToString() ?? "-"}";
    }
}
