// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

namespace GameEventScript.Api;

/// <summary>
/// The stable portable error codes of <c>GesProgramFormatException</c>. The numeric values are fixed by the
/// binary format specification; the diagnostic code is <c>decode.</c> followed by the camel-case name.
/// </summary>
public enum GesProgramFormatErrorCode
{
    /// <summary>
    /// The image does not start with ASCII <c>GESB</c>.
    /// </summary>
    InvalidMagic = 1,
    /// <summary>
    /// The header format version is not <c>GesBinaryFormat.Version</c>.
    /// </summary>
    UnsupportedFormatVersion = 2,
    /// <summary>
    /// The reserved header flags are not zero.
    /// </summary>
    InvalidHeaderFlags = 3,
    /// <summary>
    /// The header size is not <c>GesBinaryFormat.HeaderSize</c>, or the image is shorter than the header.
    /// </summary>
    InvalidHeaderSize = 4,
    /// <summary>
    /// The header file size differs from the supplied byte count.
    /// </summary>
    FileSizeMismatch = 5,
    /// <summary>
    /// The image exceeds <c>GesProgramReadLimits.MaxFileBytes</c>.
    /// </summary>
    FileTooLarge = 6,
    /// <summary>
    /// The image exceeds <c>GesProgramReadLimits.MaxSectionCount</c>.
    /// </summary>
    TooManySections = 7,
    /// <summary>
    /// A section header extends beyond the image.
    /// </summary>
    TruncatedSectionHeader = 8,
    /// <summary>
    /// A section payload, or a list within it, extends beyond its bounds.
    /// </summary>
    TruncatedSectionPayload = 9,
    /// <summary>
    /// A section, a length or the encoded program exceeds the representable V1 or in-memory size range.
    /// </summary>
    SectionTooLarge = 10,
    /// <summary>
    /// A section uses the invalid type <c>0x0000</c> or <c>0xFFFF</c>.
    /// </summary>
    InvalidSectionType = 11,
    /// <summary>
    /// Section or record flags contain unassigned bits, or a required runtime section lacks the Required flag.
    /// </summary>
    InvalidSectionFlags = 12,
    /// <summary>
    /// A reserved section-header or payload field is not zero.
    /// </summary>
    InvalidSectionReserved = 13,
    /// <summary>
    /// A required section has an unsupported section version.
    /// </summary>
    UnsupportedSectionVersion = 14,
    /// <summary>
    /// A required section uses a compression codec other than zero.
    /// </summary>
    UnsupportedCompression = 15,
    /// <summary>
    /// One of the five required runtime sections is missing.
    /// </summary>
    MissingRequiredSection = 16,
    /// <summary>
    /// A singleton known section occurs more than once, or is both parsed and opaque.
    /// </summary>
    DuplicateSection = 17,
    /// <summary>
    /// An unknown section, or a known optional one, carries the Required flag.
    /// </summary>
    UnknownRequiredSection = 18,
    /// <summary>
    /// A payload length does not match its fixed size or declared entry count.
    /// </summary>
    InvalidPayloadLength = 19,
    /// <summary>
    /// A string, name or source payload is not strict UTF-8.
    /// </summary>
    InvalidUtf8 = 20,
    /// <summary>
    /// An entry count exceeds its configured or V1 limit.
    /// </summary>
    TooManyEntries = 21,
    /// <summary>
    /// A string-constant index is out of range.
    /// </summary>
    InvalidStringIndex = 22,
    /// <summary>
    /// An index-list reference is out of range or missing.
    /// </summary>
    InvalidListIndex = 23,
    /// <summary>
    /// A binding uses an unassigned kind.
    /// </summary>
    InvalidBindingKind = 24,
    /// <summary>
    /// A binding ID is duplicated within its binding scope.
    /// </summary>
    DuplicateBindingId = 25,
    /// <summary>
    /// An executable binding has an invalid entry address, or a non-executable one lacks the <c>0xFFFF</c> sentinel.
    /// </summary>
    InvalidEntryAddress = 26,
    /// <summary>
    /// An instruction uses an unassigned opcode.
    /// </summary>
    InvalidOpcode = 27,
    /// <summary>
    /// An instruction operand, unit or flag is invalid for its opcode.
    /// </summary>
    InvalidOperand = 28,
    /// <summary>
    /// An instruction references an address outside the code segment.
    /// </summary>
    InvalidJumpAddress = 29,
    /// <summary>
    /// The call graph references an invalid call target.
    /// </summary>
    InvalidCallAddress = 30,
    /// <summary>
    /// The synchronous call graph contains a cycle.
    /// </summary>
    CyclicCallGraph = 31,
    /// <summary>
    /// Declared register or call-depth requirements are lower than the code requires, or inconsistent.
    /// </summary>
    InvalidResourceMetadata = 32,
    /// <summary>
    /// A debug symbol is outside its code or register bounds.
    /// </summary>
    InvalidDebugSymbol = 33,
    /// <summary>
    /// A source-map source or mapping is malformed or out of bounds.
    /// </summary>
    InvalidSourceMap = 34,
    /// <summary>
    /// A source-archive entry has a duplicate ID, an invalid name or a byte order mark.
    /// </summary>
    InvalidSourceArchive = 35,
    /// <summary>
    /// The source map and the source archive disagree on IDs, names, lengths, hashes or line boundaries.
    /// </summary>
    SourceMetadataMismatch = 36,
    /// <summary>
    /// A configured byte limit for the source archive or retained opaque sections is exceeded.
    /// </summary>
    ReaderLimitExceeded = 37,
    /// <summary>
    /// Another program invariant is violated.
    /// </summary>
    InvalidProgram = 38
}
