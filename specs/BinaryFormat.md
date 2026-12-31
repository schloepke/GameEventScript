<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# `.gesb` binary format specification

> **Since: 0.1.0**

This document is the normative container specification for `GameEventScriptProgram`.
Opcode semantics and operand shapes are normative in [Bytecode](Bytecode.md).
A program contains portable data only. Linking extensions,
external types, delegates, runtime caches, registries, and VM state is exclusively a
`GameEventScriptHost.Load` responsibility.

## Release and format compatibility

Package release versions, the header's `FormatVersion`, section versions and the
application-owned `ProgramVersion` are distinct identifiers. The following
release guarantees apply independently of how many format versions a runtime
implements.

- Before 1.0, a minor release may change the instruction layout, constant pools
  or binary contract incompatibly. Migration notes must identify the need to
  recompile source. Retain source files; pre-1.0 binaries have no guaranteed
  acceptance by 1.0 or later runtimes, even if particular files remain readable.
- From 1.0 onward, a newer 1.x runtime must read and execute valid binaries
  produced by earlier 1.x releases with their defined instruction semantics.
  This rule applies analogously within later major release lines. Acceptance
  does not bypass normal resource limits or required native bindings.
- There is no forward-compatibility promise: an older runtime may reject binaries
  using newer formats or instructions. Unsupported formats, required sections
  and opcode/operand forms must be rejected before execution, never silently
  interpreted as a different operation. Existing optional-section rules below
  still apply.
- An incompatible change to an existing instruction encoding, operand layout or
  binary representation requires a new `FormatVersion`. New opcodes may extend
  an otherwise unchanged format only if older validators reject unknown forms.
  A new format version does not waive the requirement for newer runtimes to
  retain readers/execution support for earlier binaries in the same major line.
- Dropping the guaranteed support or changing the defined semantics of those
  binaries requires a major release. Corrections of nonconforming behavior and
  explicitly permitted numeric variation are governed by the owning semantics.

The cross-version execution and random-stream guarantee is owned by
[Determinism](Semantics/Determinism.md#compatibility-and-recompilation).
Recompilation is governed separately by
[Language](Language.md#source-compatibility-across-releases); identical source
need not produce identical binary bytes.

## Integer encoding and framing

All multi-byte integers use little endian. Sections are contiguous and have no
implicit padding or alignment.

The file starts with this fixed 16-byte header:

| Offset | Size | Field | V1 value |
|---:|---:|---|---|
| 0 | 4 | Magic | ASCII `GESB` |
| 4 | 2 | Version | `1` |
| 6 | 2 | Flags | `0`, reserved |
| 8 | 4 | HeaderSize | `16` |
| 12 | 4 | FileSize | exact total byte count |

Every following section starts with a 12-byte header:

| Offset | Size | Field |
|---:|---:|---|
| 0 | 2 | SectionType |
| 2 | 2 | SectionFlags |
| 4 | 2 | SectionVersion |
| 6 | 2 | Reserved, zero |
| 8 | 4 | PayloadLength |
| 12 | n | Payload |

`SectionFlags & 0x0001` is `Required`. `SectionFlags & 0x00F0` is the
compression-codec field. Codec zero means uncompressed. V1 writers emit only codec
zero for known sections. A loader rejects unsupported compression on a required
section. It may preserve or skip an optional unsupported section according to its
retention mode. All remaining flag bits are invalid in V1.

## Section registry and canonical order

| ID | Name | Cardinality | Required |
|---:|---|---:|---:|
| `0x0001` | ProgramMetadataSegment | exactly one | yes |
| `0x0002` | StringConstantSegment | exactly one | yes |
| `0x0003` | UInt16IndexListSegment | exactly one | yes |
| `0x0004` | BindingSegment | exactly one | yes |
| `0x0010` | CodeSegment | exactly one | yes |
| `0x0020` | DebugSymbolsSegment | zero or one | no |
| `0x0021` | SourceMapSegment | zero or one | no |
| `0x0022` | SourceArchiveSegment | zero or one | no |
| `0x0030` | BuildMetadataSegment | zero or one | no |
| `0x0040` | ReservedSignatureSegment | reserved | undefined |
| `0x0041`–`0x004F` | security sections | reserved | undefined |
| `0x8000`–`0xFFFD` | private/experimental | any | no |
| `0xFFFE` | NamedCustomSection | reserved | no |

Types `0x0000` and `0xFFFF` are invalid. The reserved types `0x0040`–`0x004F` and `0xFFFE` have no V1
meaning, so a V1 reader treats them like any unknown type: an optional one is retained as an opaque section or
dropped by retention, and a Required one fails with `UnknownRequiredSection`. Their names in the public section-type
enumerations only keep the numbers from being used for something else. V1 has one linear code address space and
therefore exactly one CodeSegment. Multiple programs are combined by separate
`Host.Load` calls, not by multiple code sections.

The canonical writer emits the known sections in the table order above, followed by
opaque optional sections in their original relative order. Known sections are always
encoded from the parsed program model; their original raw bytes are not retained.

## Required payloads

ProgramMetadataSegment version 1 has a fixed 16-byte payload:

```text
ModuleNameStringIndex    u16
RequiredRegisterCount   u16
RequiredCallStackDepth  u16
Reserved                u16 = 0
ProgramVersion          u64
```

`ProgramVersion` is always present. Zero means development or unspecified. The
module name is a stable program identity and must exist in StringConstantSegment.

StringConstantSegment:

```text
EntryCount u32
repeat EntryCount:
    ByteLength u32
    Utf8Bytes  byte[ByteLength]
```

UTF-8 is strict. Ordering and duplicates are semantic program data. At most 65,535
entries are allowed because bytecode indexes are `u16`.

UInt16IndexListSegment:

```text
ListCount u32
repeat ListCount:
    ElementCount u32
    Elements     u16[ElementCount]
```

At most 65,535 lists are allowed. Lists carry argument names, tags, register lists,
message shapes, and similar indexed operands; their element interpretation depends
on the referencing field or opcode.

BindingSegment:

```text
EntryCount u32
repeat EntryCount:
    Kind                    u8
    Flags                   u8
    Id                      u16
    NameStringIndex         u16
    ArgumentNamesListIndex  u16
    RequiredTagsListIndex   u16
    ExcludedTagsListIndex   u16
    EntryAddress            u16
    RequiredRegisterCount   u16
    RequiredCallStackDepth  u16
    HandlerList             u16
```

`Flags & 0x01` marks an entry with tag alternatives and `Flags & 0x02` an entry
with resolved arguments (*Since: 0.7.0* — resolved arguments); every other
flag bit fails with `InvalidSectionFlags`. Without either flag `HandlerList` must
be `0`, otherwise `InvalidSectionReserved`. With one, `HandlerList` indexes one
list; an index outside the list table fails with `InvalidListIndex`, and the
sentinel or an empty list fails with `InvalidProgram`. With `0x02` the list
starts with the count of resolved arguments followed by that many argument
positions; with `0x01` the alternative groups follow in order, each as its tag
count followed by that many tag string indexes. A zero count, a count running
past the list's end or data left after the resolved positions without `0x01`
fail with `InvalidProgram`.

Only `MessageHandler` and `MessageNameHandler` entries may carry alternatives;
each group holds at least two distinct plain tag names. Only `MessageHandler`
entries may carry resolved arguments; their positions ascend strictly and are
less than the argument count. Any other use fails with `InvalidProgram`. The
groups' semantics and normalization are defined in
[Language](Language.md#messages-and-dispatch), resolved arguments in
[Language](Language.md#resolved-parameters).

`0xFFFF` is the missing ID/list/address sentinel. Executable binds require a valid
entry address; non-executable binds use the sentinel. The program-level resource
values equal the maxima of the handler metadata. IDs are globally unique per kind,
except handler IDs, which are overload ordinals scoped to their message name.
Function and predicate binding identity is the binding name plus its ordered
argument-name list. Duplicate signatures are invalid. Function and predicate
names may not overlap even when their argument-name lists differ; declared
source types and local parameter names are not encoded identity components.
Record binding names are unique and every Record binding carries an ID, because
casts and `parse` find a Record constructor by its name. These name rules fail
with `InvalidProgram`; `DuplicateBindingId` reports only a repeated ID within its
binding scope.
Binding argument names are `_` or plain lowercase labels without the `_number`
suffix, which belongs to local variables only; a `MessageNameHandler` records
exactly the single label `message` whatever its source binding is called, and
any other argument-name list fails with `InvalidProgram`.
A `ChangeRequestHandler` entry (`0x14`, **Since: 0.7.0**) records exactly the
label `request`, ID `0xFFFF`, no tags or alternatives and a type name unique among
`ChangeRequestHandler` entries; anything else fails with `InvalidProgram`
([Bytecode](Bytecode.md#entry-tables)).

> **Since: Unreleased** — exported functions

An `ExportedFunction` entry (`0x15`) records an [exported function](Language.md#exported-functions) with the fields of a
`Function` entry: name, argument-name list and entry address. Its register count and call depth are those of its own code, as
for a handler, and count in the program-level maxima. For names and signatures it is a function: its signature is unique among the `Function`
and `ExportedFunction` entries together, and no predicate has its name. A Reader that does not know the kind rejects the Program as it does any unknown kind; a Program
without exported functions is encoded as before.

> **Since: 0.7.0** — handle types

A `HandleType` entry (`0x22`) imports one handle type. Its name is the type name
without `@` and unique among `HandleType` entries, which instructions name by text;
its `Id` is the sentinel. `ArgumentNamesListIndex` names a
list of exactly four elements, the type's 64-bit [link hash](Schemas.md#canonical-form) with the least
significant 16 bits first. `EntryAddress` is the first instruction that reads the
type's state or [id of several values](Schemas.md#ids-of-several-values), or the sentinel; it locates `link.missingHandleResolver` and is not an
entry point. Its tag lists name empty lists, it has no tag alternatives, and its
register count and call depth are `0`. Any other shape fails with `InvalidProgram`. See
[Bytecode](Bytecode.md#top-level-artifact).

> **Since: 0.7.0** — internal stores

A `StoreType` entry (`0x23`) declares one [internal store](Language.md#internal-stores)
the Program's `handle` declarations define. Its name is the type name without `@`,
unique among `HandleType` and `StoreType` entries together, and serves as a handle type
name for instructions; its `Id` and `EntryAddress` are the sentinel, its tag lists are
empty, it has no tag alternatives or resolved arguments, and its register count and
call depth are `0`. `ArgumentNamesListIndex` names a list of exactly 31 `u16` words:

| Words | Content |
| --- | --- |
| 0..3 | the store's type hash, least significant 16 bits first |
| 4 | string index of the state record's name, a portable type name with a `Record` entry |
| 5 | flags: `0x1` root, `0x2` part, `0x4` Text id, `0x8` Text part |
| 6 | string index of the root type's name, which has a `HandleType` or `StoreType` entry; `0xFFFF` without a root |
| 7..10, 11..14 | the id's integer minimum and maximum |
| 15..16 | the id's maximum Text length in UTF-8 bytes |
| 17..20, 21..24 | the part's integer minimum and maximum |
| 25..26 | the part's maximum Text length in UTF-8 bytes |
| 27..30 | the [logical bytes](HostRuntime.md#logical-bytes) of one entry with a Text key at its maximum length and every List full, at least 8 plus the bytes of the store's own id or part key |

Multi-word integers are little-endian sequences of 16-bit words; minima and maxima
are two's-complement 64-bit integers. A store has an id exactly when it has no root and
a part only with a root. A present Text key has zero minimum and maximum and a positive
maximum length; a present integer key has a minimum no greater than its maximum and a
zero maximum length; an absent key is all zero. A Text key's own bytes are 2 plus its
maximum length, an integer key's are 8; a root key belongs to the root's entry. Unknown flags or any other shape fail
with `InvalidProgram`. The root's key bytes are known only once the root is linked, so the host checks
the complete key when it loads the Program ([HostRuntime](HostRuntime.md#internal-stores)).

The type hash is the [FNV-1a 64](Schemas.md#canonical-form) hash of the handle type's
canonical form followed by one line per field of the state record, computed fields
included, in declaration order: `field <name> <type>`, then ` of <element type>` for a
typed List, then ` exactly <n>` or ` max <n>` for a bounded List, and a line feed. A field whose type, or whose
List element type, is a record or schema type is followed by a `{` line, the lines of that type's fields in the same
form and a `}` line, nested up to depth 8. Hosts compare these hashes when several Programs
declare the same store and require equal entry sizes too ([HostRuntime](HostRuntime.md#storage)).

The built-in handle type `Transaction` needs neither a `HandleType` nor a `StoreType`
entry; see [Bytecode](Bytecode.md#transactions).

Matching resource declarations alone do not establish validity. The independent
code-derived bounds and frame/staging rules are defined in
[Bytecode](Bytecode.md). Underdeclarations and inconsistent resource states are
reported as `InvalidResourceMetadata` by complete Program validation.

CodeSegment:

```text
InstructionCount u32
repeat InstructionCount:
    OpCode       u8
    Modifiers    u8
    Word0        u16
    Word1        u16
    Word2        u16
    Payload      u64
```

Each instruction is exactly 16 encoded bytes. `Modifiers` is the byte that 0.6.0 and earlier
named `UnitAndFlags` (*renamed in 0.7.0*); its encoding is unchanged. These fields, not CLR layout, define
the file representation. Payload preserves integer bits, IEEE-754 binary64 bits, or
four overlaid `u16` words. V1 permits at most 65,535 instructions.
Opcode assignments and operand constraints are owned by [Bytecode](Bytecode.md).
The canonical `valid-parse-literal.gesb` and `valid-parse-literal-strict.gesb`
fixtures and their invalid operand/flag/opcode variants exercise literal parsing
in this same V1 instruction encoding; no
additional section or executable parser state is serialized. The canonical
`data-forms.gesb` fixture pins ConstructData and both SplitText modes; invalid
variants verify flags, units, indexes, reserved words and mode validation.

## Debug and source payloads

DebugSymbolsSegment has its own name pool, followed by fixed symbol records:

```text
NameCount u32
repeat NameCount: ByteLength u32, Utf8Name byte[ByteLength]
SymbolCount u32
repeat SymbolCount:
    SymbolKind u8          // 1 parameter, 2 local
    Reserved u8 = 0
    RegisterId u16
    NameIndex u32
    CodeStart u32
    CodeLength u32
```

At most 65,535 names and 65,535 symbols are allowed. Only explicit script parameters and locals are named. IDs are physical registers
after final allocation. Multiple non-overlapping ranges may later name the same
physical register; compiler temporaries remain unnamed. Each symbol's code range
lies within one routine, and its register ID is below that routine's maximum
frame length. This also applies to unused routines whose frames exceed the
Program's handler resource bounds.

SourceMapSegment uses stable source IDs assigned in `AddScript` order:

```text
SourceCount u32
repeat SourceCount:
    SourceNameLength u32, SourceName UTF-8
    SourceByteLength u32
    Sha256 byte[32]
    LineCount u32
    LineStartByteOffsets u32[LineCount]
MappingCount u32
repeat MappingCount:
    CodeStart u32
    CodeLength u32
    SourceId u32
    SourceStartByteOffset u32
    SourceByteLength u32
```

The source-table index is its stable `SourceId`; compiler inputs therefore receive
IDs in `AddScript` order. All source offsets address uncompressed UTF-8 bytes. The
first line offset is zero; subsequent offsets are strictly increasing UTF-8
boundaries and may equal the source length for a final empty line. SourceMap is
useful without an embedded source.

SourceArchiveSegment is independent:

```text
SourceCount u32
repeat SourceCount:
    SourceId u32
    SourceNameLength u32, SourceName UTF-8
    ContentByteLength u32
    Utf8Content byte[ContentByteLength]
```

Content is the exact logical compiler input encoded as UTF-8. Original BOM and file
encoding are not preserved. If map and archive are both present, IDs, names, byte
lengths, SHA-256 values, line boundaries, and UTF-8 validity must agree.

BuildMetadataSegment contains exactly two required length-prefixed UTF-8 strings:

```text
CompilerIdLength u32, CompilerId UTF-8
CompilerVersionLength u32, CompilerVersion UTF-8
```

The C# implementation emits compiler ID `steph.ges.compiler.csharp` and version
`0.1.0`. Other ports use stable implementation IDs. Runtime behavior never depends
on these values. Timestamps, host names, user names, absolute paths, and a separate
language field are forbidden so identical inputs remain reproducible.

## Numeric limits

Operand words, addresses and table indexes are `u16`. `0xFFFF` is the sentinel of a missing ID, list or address and is no
register, so the greatest index is 65,534 and each table holds at most 65,535 entries:

| Limit | Maximum |
| --- | --- |
| instructions | 65,535 |
| registers of one frame, its arguments included | 65,535, of which at most 32,767 beyond the arguments, as `RegisterLocals` counts them with a signed word |
| registers and nested calls a routine needs together with the routines it calls | 65,535 each |
| debug symbols, when the Program carries them | 65,535 |
| bindings of all kinds together, and so the IDs of one kind | 65,535 |
| strings, lists | 65,535 each |

> **Since: 0.1.0** — limits. **Since: Unreleased** — the same boundaries and positions in every compiler.

Immediates have the limits of their operand fields, which [Bytecode](Bytecode.md) owns; the length of a list has none of its own.

A compiler reports a source that passes one of these limits as [`compile.numericLimitExceeded`](Diagnostics.md#stable-codes). The limits
apply to the finished Program alone, after optimization, and a compiler has no smaller ones for its own intermediate data: a source
whose Program fits compiles. It checks them in the order of the table, strings and lists in the order in which the Program uses them,
and reports the first one passed at the declaration of the routine that passes it, taking the routines in the order of
their code; where none does, as for imports, it reports the start of the first source. For the requirement with called
routines that is the first routine that passes the limit while none of those it calls does. An immediate that does not
fit needs no finished Program: the [validation](Diagnostics.md#compiler-diagnostic-collection) reports it as `validate.numericLimitExceeded` at
the expression or statement it belongs to. **Since: Unreleased** — limits found by the validation.

## Reading, retention, validation, and writing

`GameEventScriptProgram.Read`/`read` accepts bytes only. `PreserveAll` parses known
optional sections and retains unknown optional payloads as immutable opaque sections.
`PreserveKnown` drops unknown optional sections. `RuntimeOnly` materializes only the
five required runtime sections. Unknown required sections always fail. A known
optional section with unsupported version or compression is opaque only under
`PreserveAll`; otherwise it is skipped.

The default reader limits are 64 MiB per file, 256 sections, 32 MiB of source archive,
16 MiB of retained opaque payload, and 65,535 each for instructions, bindings,
strings, and index lists. Bounds and arithmetic are checked before allocation.

The compiler's final materialization, reader, canonical writer, and `Host.Load`
all invoke the shared program validator. It validates framing, UTF-8, table
references, bind and opcode forms, code targets, the acyclic synchronous call
graph, resource declarations, and debug/source ranges. Failures use
`GesProgramFormatException` with a stable error code and, where
available, byte offset, section type, and entry index.

Call-graph depth within the V1 data limits is not an additional format error.
Validation of an acyclic graph must complete, and a cyclic graph must produce
`CyclicCallGraph`, without terminating the embedding process through exhaustion
of the native implementation stack. Host execution limits do not replace this
validation at the reader boundary.

The portable numeric error codes are fixed as follows:

| Code | Name | Code | Name |
|---:|---|---:|---|
| 1 | InvalidMagic | 20 | InvalidUtf8 |
| 2 | UnsupportedFormatVersion | 21 | TooManyEntries |
| 3 | InvalidHeaderFlags | 22 | InvalidStringIndex |
| 4 | InvalidHeaderSize | 23 | InvalidListIndex |
| 5 | FileSizeMismatch | 24 | InvalidBindingKind |
| 6 | FileTooLarge | 25 | DuplicateBindingId |
| 7 | TooManySections | 26 | InvalidEntryAddress |
| 8 | TruncatedSectionHeader | 27 | InvalidOpcode |
| 9 | TruncatedSectionPayload | 28 | InvalidOperand |
| 10 | SectionTooLarge | 29 | InvalidJumpAddress |
| 11 | InvalidSectionType | 30 | InvalidCallAddress |
| 12 | InvalidSectionFlags | 31 | CyclicCallGraph |
| 13 | InvalidSectionReserved | 32 | InvalidResourceMetadata |
| 14 | UnsupportedSectionVersion | 33 | InvalidDebugSymbol |
| 15 | UnsupportedCompression | 34 | InvalidSourceMap |
| 16 | MissingRequiredSection | 35 | InvalidSourceArchive |
| 17 | DuplicateSection | 36 | SourceMetadataMismatch |
| 18 | UnknownRequiredSection | 37 | ReaderLimitExceeded |
| 19 | InvalidPayloadLength | 38 | InvalidProgram |

The writer exposes size calculation, writing into a caller-provided span, and array
creation. It emits file size from the encoded result; file size is not program state.
For canonical uncompressed data, write/read/rewrite is byte stable. Semantic equality,
not original byte identity, remains the product contract.

## Deferred V1 extensions

Compression codec bits and security section IDs are reserved only. V1 implements no
compression, signatures, certificates, key registry, trust policy, rollback policy,
or authenticity guarantee. Adding those features requires separate specifications.

Numeric arithmetic uses the existing 128-bit V1 instruction layout: bit `0x40`
on Move/Add/Subtract/Multiply/Divide/Power/IntegerDivide/Modulo/Remainder/Min/Max/Negate/Abs/Clamp selects strict numeric operands. Recompile source
for the new numeric sum/average contract; previously compiled aggregates may still
contain ordinary overloaded arithmetic. Pre-1.0 compatibility guarantees apply.
