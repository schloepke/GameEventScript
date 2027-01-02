<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Portable public API specification

> **Since: 0.1.0**

This document defines the normative language-neutral public API shared by the
Swift, Kotlin, Go, Rust, C++, C#, and Unity implementations. It specifies concepts
and observable behavior, not the spelling imposed by one language.

The C# implementation is the current reference implementation. A port may use
idiomatic constructors, optionals, result types, collection views, naming, and
callback forms, but it must preserve the responsibilities, state transitions,
ordering, errors, and data described here. The public C# API snapshot is a
regression tool for the C# binding and is not the portable API definition.

The optional standalone presentation API for GES, GESA and GES documents is
specified in [Syntax highlighting](SyntaxHighlighting.md). Its C# and Swift packages have no
Runtime, Compiler, Bridge or Conformance dependency and are not part of VM execution.
The optional build-time Generator package writes typed schema code; see
[Schema code generation](#schema-code-generation).

## Scope and dependency direction

The portable product modules and independent verification tooling are separated as follows:

```text
GameEventScript Syntax
  lossless lexer and parser, source validation, documents, linked schema sets, highlighting,
  diagnostics with their codes and source locations
  -> depends on no GES module

GameEventScript Runtime
  values, messages, program, binary codec, validation, host, VM, literal parsing, schema wire format and values
  -> depends only on GameEventScript Syntax

GameEventScript Compiler
  source builder, binding, validation, optimizer, bytecode generation
  -> depends only on GameEventScript Runtime and Syntax

GameEventScript Generator (build-time)
  schema generation layout and C#/Swift emitters
  -> depends only on GameEventScript Syntax and Runtime; no Runtime or Compiler depends on it

GameEventScript Network
  network declarations bound by Syntax, synchronous session state machine, ends, pairs, simulator
  -> depends only on GameEventScript Runtime and Syntax

GameEventScript Network Sockets (optional)
  TCP, WebSocket and UDP transports (.NET 8 sockets; SwiftNIO)
  -> depends only on GameEventScript Network, Runtime and Syntax; no portable module depends on it

TypeScript client (npm, Since: 0.7.0)
  @gameeventscript/runtime: values, messages, message/value JSON, schema wire primitives, generation layout
  @gameeventscript/network: network client end, message transports, store caches, static stores
  -> network depends only on runtime; no compiler, VM, host or server; see TypeScript below

Independent Conformance runner (Python, repository tooling)
  Markdown parser, normalized test model, assertions, reports, received output
  -> communicates with internal implementation adapters over JSON
  -> C# and Swift adapters depend on their Runtime and Compiler; no public Conformance library
```

Runtime must load and execute precompiled Programs without a source compiler.
Shared value semantics, text/number conversions, runtime literal parsing, Program
validation, and declarative external-type definitions remain in Runtime. There
is no additional shared Core module; Syntax holds only what both source tools and the Runtime read from text. Compiler
uses these Runtime contracts;
Runtime never references Compiler or Conformance. Compiler never references
Conformance or language-specific adapters. Both portable modules remain
synchronous and independent of filesystem, network, threads, and test frameworks.

Conformance is repository tooling, not a published NuGet library or root SwiftPM
product. The Python runner owns assertions; the internal C# and Swift adapters expose only
the process protocol in [PythonRunner.md](Conformance/PythonRunner.md). Neither
implementation publishes a Conformance library.

The following documents own detailed behavior and are incorporated by reference:

- [Language](Language.md) owns source-language syntax and evaluation.
- [Host runtime](HostRuntime.md) owns dispatch, random boundaries, execution,
  and the host state machine.
- [Program model](ProgramModel.md) owns immutable program data and permitted
  representation.
- [Bytecode](Bytecode.md) and [Binary format](BinaryFormat.md) own numeric IDs,
  instructions, segments, validation, and `.gesb` encoding.
- [Diagnostics](Diagnostics.md) owns stable diagnostic phases and codes.
- [Text](Semantics/Text.md), [numbers](Semantics/Numbers.md), and
  [determinism](Semantics/Determinism.md) own value-level portable semantics.
- [Conformance Markdown](Conformance/MarkdownFormat.md) and the
  [Conformance runner](Conformance/Runner.md) own normalized test fields and
  execution details.

C# reflection attributes, delegates, locks, threads, tasks, `System.Type`, and
dictionary conveniences belong to `CSharpBridge`. They are public C# adapters,
not portable Runtime or Compiler concepts. Other ports may provide equivalent
conveniences, but conformance code and portable application code must not
require them.

## Embedding API baseline and compatibility

The reviewed application API baseline consists of Runtime, the optional Compiler
and the native Bridge in each implementation. Syntax is a separate product
that Runtime builds on; its highlighting has its own [contract](SyntaxHighlighting.md). CLI and
Conformance are not application library products. Public implementation details
must not be inferred from private types, compiler SPI or the shape of generated
code.

From 1.0 onward, compatible releases preserve the supported public source API:
existing calls and implementations of public callback interfaces/protocols must
remain valid under the declared platform/toolchain requirements. Signatures,
argument labels/order, specified defaults, result interpretation, ownership,
lifetime and error contracts are part of that surface. An addition is compatible
only if existing conforming consumers continue to work; for example, requiring
an extra callback implementation is not automatically compatible merely because
it adds a member. Deprecation may guide migration but does not permit removal
within a compatible major line.

Native naming, value/reference representation and error transport may differ
between languages as specified below; each published language binding retains
its own source API compatibility. Corresponding types and members use the same names in both ports, apart from the
language-idiomatic mappings that [PortConventions](../implementation/PortConventions.md) lists. Native object layout and compiler-generated ABI are not
the portable binary interchange contract; `.gesb` compatibility is owned by
[Binary format](BinaryFormat.md#release-and-format-compatibility).

The existing compiler and host builder workflows are the selected baseline;
no additional manager/facade or combined load-and-run operation is required.
Programs remain reusable data. Host-specific bindings, execution and lifecycle
handles remain separate from compilation. Existing native adapters provide
callbacks and external type bindings without bringing Compiler into Runtime or
Bridge consumers.

The approved C# and Swift snapshots record each implementation's declared surface
and are checked against freshly built APIs. XML documentation and authored Swift
symbol documentation are checked alongside them. Snapshots detect signature drift;
the normative contracts and shared Conformance govern behavior. Keeping a snapshot
unchanged does not justify changing ownership, defaults or execution semantics.
The review evidence and intentional language differences are summarized in the
[API review](../docs/guide/distribution/Packages.md#public-api-review-for-10).

This baseline does not turn a 0.x release into a stable 1.0 release. The
[version policy](../docs/guide/distribution/Packages.md#version-policy) governs any
subsequent pre-1.0 correction; required bytecode changes must be rechecked for
impact on the public Program representation and codec APIs before 1.0.

## Normative conventions

### Names used by this specification

Type and operation names below are conceptual PascalCase names. They correspond
closely to the C# reference API only to make cross-checking practical. Swift,
Kotlin, Go, Rust, and C++ may use their normal naming and callable conventions.
Removing a concept, changing its ownership, or changing its result is not an
idiomatic mapping and is therefore not permitted.

`List<T>` means an ordered immutable view unless the operation is explicitly a
builder input. `Bytes` means an ordered immutable byte sequence. `Optional<T>`
means explicit absence, not a sentinel native object. Fixed-width integer names
refer to their exact bit width.

### Nullability and invalid arguments

- Required object, string, callback, and sequence inputs must be present.
- Optional inputs are identified explicitly. An absent optional sequence has the
  same meaning as an empty sequence only where this document says so.
- Public output collections are never null. They are empty when no items exist.
- Collection elements that are not explicitly optional must not be null.
- Invalid caller arguments fail synchronously before observable state changes.
  Each language uses its idiomatic argument/precondition error.
- Script, decode, link, and runtime failures use structured GES diagnostics or
  format errors. Platform exception text and exception class names are never a
  portable comparison value.
- Portable identifiers use the grammar and normalization rules in
  [Text](Semantics/Text.md). Comparisons are ordinal and culture independent.

### Copy and reference semantics

- Immutable data objects copy mutable input sequences before returning from
  construction. Their public sequences are read-only views.
- Value records may be native value types or immutable reference objects. Their
  equality and hash behavior must follow portable content, never object identity.
- `Program`, messages, signatures, definitions, diagnostics, and normalized
  conformance models may be shared for concurrent read access.
- `Builder`, `Host`, `Context`, lifecycle handles, random generator, extension
  calls, and runner callbacks are identity-bearing reference objects.
- Returning a read-only view must not expose storage that a caller can mutate.

### Synchronization and reentrancy

- Core operations are synchronous, threadless, and internally unsynchronized.
- Immutable values and programs permit concurrent reads. A builder, host,
  context, random generator, or active call object does not permit concurrent use.
- A host is serial but not thread-affine. A later call may run on another thread
  after an embedding-provided happens-before handoff.
- Host pumping is not reentrant: a callback must not call ExecuteFrame or
  RunToCompletion on the active Host. Synchronous Receive, Load, Subscribe,
  Detach, and Unsubscribe calls from a native callback are permitted and obey
  the enqueue-time snapshot rules; they must return before the callback returns.
- Observer and publish-sink callbacks run synchronously on the pumping caller.
- Portable library operations remain synchronous. Conformance process orchestration
  belongs to repository tooling, outside the application library contract.

### Allocation contract

The allocation contract applies to the warmed runtime hot path, not compilation,
Markdown/YAML parsing, `.gesb` decoding, message construction, debug dumping, or
report creation.

After host warmup, queue dispatch, handler selection, execution-result creation,
publish-result creation, VM stepping/resume, and random scope operations must not
allocate heap objects by themselves. Value-style execution and publish results
must therefore remain representable without heap allocation. User callbacks,
extension implementations, emitted messages, and values may allocate.

The dispatch guarantee applies equally to exact-signature and message-name
handlers, with no observer or with observer callbacks that allocate nothing.
Obtaining the dispatch signature for VM entry or observer callbacks is part of
the runtime's own dispatch work and must not allocate after warmup.

## Compiler API

### ProgramBuilder

`ProgramBuilder` (C# and Swift `GesProgramBuilder`) is a mutable, single-caller configuration and source accumulator.
It owns snapshots of all inputs needed after an operation returns.

| Operation | Contract |
| --- | --- |
| construction | Returns an empty builder with debug information set to `All`, program version `0`, and no schemas or imports. |
| `AddScript(text, sourceName?)` | Adds one logical source in call order. Text is required and must be valid Unicode. The optional source name is diagnostic/debug identity, not a path to open; absence uses the implementation's stable unknown-source name. The builder retains its own source snapshot. |
| `WithDebugInfo(options)` | Replaces the debug emission mask. `None`, `DebugSymbols`, `SourceMap`, and `SourceArchive` are independent flags; `All` is their union. |
| `WithProgramVersion(version)` | Sets the exact unsigned 64-bit application program version; zero means development/unspecified. |
| `WithSchemas(schemas, open?)` | Sets the one schema set that [imports](Language.md#imports) name, and what sources may import themselves: `open` lists it in the spelling of an import without the word `import`; absent opens everything, or what [sets of imports](Language.md#sets-of-imports) among the standard imports open; an empty list opens nothing ([what is open](Language.md#what-is-open)). A later call replaces both. The set alone brings nothing into the sources. *Since: Unreleased.* |
| `WithImports(imports...)` | Adds [standard imports](Language.md#imports-of-the-host) in the same spelling, such as `"@Target"` or `"inbound DamageEvents leading (drone)"`, or by the name of a [set of imports](Schemas.md#sets-of-imports) of the schemas, such as `"DroneScripts"`. The [modules of GES](Schemas.md#modules-of-ges), such as `"ges.geometry"`, need no `WithSchemas`. *Since: Unreleased.* |
| `WithMessageStrictness(strictness)` | Says what a handler no message reaches and a send nothing takes are: `GesMessageStrictness.Off` nothing, `Warn` warnings, the default, `Error` errors, with a warning for each send the compiler cannot judge ([message checks](Language.md#message-checks)). The Program has the same bytes at every level. *Since: Unreleased.* |
| `WithHandleAccess(access, names...)` | Marks what sources may do with the stores of the named [handle types](#handle-api), see [access marks](#access-marks). *Since: Unreleased.* |
| `Validate()` | Checks all added sources as one compilation and returns every error and warning as a [validation](#validation), without generating a Program. *Since: Unreleased.* |
| `Compile(validation, options)` | Generates the Program of a [validation](#validation) of this builder, without checking its sources again. *Since: Unreleased.* |
| `Compile(options)` | `Validate`, then `Compile` of its result: optimizes, materializes an immutable Program, and validates that Program before returning it. Sources retain their AddScript order and source IDs. |
| `Warnings` | The warnings of the last `Validate` or `Compile(options)`, in report order, also after it found errors. *Since: 0.7.0.* |

#### Validation

> **Since: Unreleased**

```csharp
var validation = builder.Validate();
foreach (var finding in validation.Diagnostics) Show(finding.Severity, finding.SourceLocation, finding.Message);
if (!validation.HasErrors) program = builder.Compile(validation);
```

```swift
let validation = builder.validate()
for finding in validation.diagnostics { show(finding.severity, finding.sourceLocation, finding.message) }
if !validation.hasErrors { program = try builder.compile(validation) }
```

| | C# | Swift |
| --- | --- | --- |
| the result | `sealed class GesScriptValidation` | `final class GesScriptValidation` |
| every error and warning, in the [order of the findings](Diagnostics.md#order-of-the-findings) | `Diagnostics` (`IReadOnlyList<GesDiagnostic>`) | `diagnostics` |
| whether an error keeps the sources from compiling | `HasErrors` | `hasErrors` |
| what all imports brought together, see [imports](#imports) | `Imports` (`GesImports`) | `imports` |

- `Validate` fails for nothing that a script or a text for `open` or an import contains: it reports it. The result is immutable; it
  belongs to its builder and keeps the sources as they were, so later changes of the builder do not touch it.
- `Compile(validation, options)` with errors in the validation fails with these errors, without the warnings. A valid one can still fail for a
  [limit of the whole Program or inline assembly](Diagnostics.md#stable-codes); a tool that wants every error compiles once the validation has none.
  The validation of another builder is an argument error (Swift `GesApiError.invalidArgument`). The same validation may be compiled again,
  with other options too.
- `Compile(options)` fails with all errors of the validation, or with the one of the generation, and never with warnings.

#### Script validator

> **Since: Unreleased**

`GesScriptValidator` checks scripts without the Compiler. It stands in the Syntax module (C# package `GameEventScript.Syntax`, namespace
`GameEventScript.Api`; Swift product `GameEventScriptSyntax`, also exported by Runtime), for an editor or a client that links no Compiler.

```csharp
var validation = new GesScriptValidator().WithSchemas(contract).WithImports("@Target").AddScript(text, "Carrier.ges").Validate();
var highlighting = new GesSyntaxHighlighter().Highlight(validation, "Carrier.ges");
```

```swift
let validation = GesScriptValidator().withSchemas(contract).withImports("@Target").addScript(text, sourceName: "Carrier.ges").validate()
let highlighting = try GesSyntaxHighlighter().highlight(validation, sourceName: "Carrier.ges")
```

- It has `AddScript`, `WithSchemas`, `WithImports`, `WithMessageStrictness`, `WithHandleAccess`, `WithEnumerableHandleTypes` and `Validate` of the program builder, with the same arguments and errors,
  and its `Validate` gives the same diagnostics and imports for the same input.
- Its validation is no input for `Compile`, which takes only those of its own builder.
- A validation without errors can still fail to compile for a [limit of the whole Program or inline assembly](Diagnostics.md#stable-codes).
- [Syntax highlighting](SyntaxHighlighting.md#findings-of-a-validation) shows the findings at their places in a source.

#### Imports

> **Since: Unreleased**

```csharp
var builder = GameEventScriptProgram.CreateBuilder()
    .WithSchemas(contract, open: ["engine.perception", ":navigation.core"])
    .WithImports("@Target", "inbound DamageEvents leading (drone)", "outbound LocomotionCommands")
    .WithHandleAccess(GesHandleAccess.ReadOnly, "Target")
    .AddScript(text, "Carrier.ges");
```

```swift
let builder = GameEventScriptProgram.makeBuilder()
    .withSchemas(contract, open: ["engine.perception", ":navigation.core"])
    .withImports("@Target", "inbound DamageEvents leading (drone)", "outbound LocomotionCommands")
    .withHandleAccess(.readOnly, for: ["Target"])
    .addScript(text, sourceName: "Carrier.ges")
```

- Scripts and schemas are enough to compile. The builder needs no host and no extension registry, and it reads no files. Imports bring
  the [external types](Schemas.md#external-types) and [extensions](Schemas.md#extensions) the sources use. A type or a call that no import brings is an error,
  also in a builder without schemas ([undeclared extensions](Language.md#undeclared-extensions)).
- `WithSchemas` and `WithImports` accept any text; the validation reports what is wrong with one as a diagnostic at source `open` or `imports`, its
  line being the place in the list, from one, or in the schema where a [set of imports](Language.md#sets-of-imports) holds the entry, in the [order of the findings](Diagnostics.md#order-of-the-findings). C# rejects a null set, list
  element or import, and an unpaired surrogate, as an argument error.
- `Imports` of a [validation](#validation) holds what the valid imports bring, also beside errors,
  so an editor can offer names while a source is written.
- Imports of messages are what the validation judges handlers and sends against ([message checks](Language.md#message-checks)). An embedding whose
  schemas do not declare its messages yet turns that off with `WithMessageStrictness(GesMessageStrictness.Off)`, Swift
  `withMessageStrictness(.off)`; one that declares them all takes `Error`, so that a misspelled message is found before the script runs.

| | C# | Swift |
| --- | --- | --- |
| the result | `sealed class GesImports` | `struct GesImports` |
| schemas and projections a script may name, those that others reach included | `Schemas` (`IReadOnlyList<GesSchema>`) | `schemas` |
| external types a script may name, those that others reach included | `ExternalTypes` (`IReadOnlyList<GesExternalDeclaration>`) | `externalTypes` |
| handle types, roots included | `HandleTypes` (`IReadOnlyList<GesHandleType>`) | `handleTypes` |
| functions and predicates | `Extensions` (`IReadOnlyList<GesExtensionDeclaration>`) | `extensions` |
| messages by direction | `Inbound`, `Outbound` (`IReadOnlyList<GesImportedMessage>`) | `inbound`, `outbound` |
| one message | `sealed class GesImportedMessage` with `Schema`, `Signature` (the `leading` labels, then the declared ones; for a set with parameters that of its envelope message), `IsPartial`, `Leading`, `IsByName`, `ToString()` | `final class GesImportedMessage` with `schema`, `signature`, `isPartial`, `leading`, `isByName`, `description` |

Every list follows the order of the declarations in the schema set, with those of the modules of GES behind it.

#### Access marks

> **Since: Unreleased**

`WithHandleAccess(access, names...)`, Swift `withHandleAccess(_:for:)`, tells the compiler what sources may do with the stores of external
handle types; [Ownership](Language.md#ownership) defines the effect of each `GesHandleAccess`. Names are written without `@`.

- A mark applies to the named type, not to its roots. A type without a mark is `Unknown`. A later call replaces the marks of the names it
  gives and keeps all others.
- A mark holds for the type whichever way it is imported, also when only a source imports it.
- A mark of a type that the compilation does not import, or that its set does not declare, has no effect. It is neither an error nor a
  warning, so a host may mark all types of its set once and compile sources with different imports. No diagnostic tells a source about such a mark.
- C# rejects a null list, a null name and an undefined access as an argument error.

`CompileOptions` is an immutable or snapshot-at-call value containing
`DebugInfo` and `ProgramVersion`. Operation-local options override matching
builder defaults. Ports may choose either builder setters or one options object,
provided there is one unambiguous resolved configuration. Compilation never
modifies an earlier Program.

An empty builder produces a valid empty Program with the derived anonymous name that
[Language](Language.md) defines for a compilation without a module name.
Malformed source fails with one or more structured diagnostics.
The fixed source nesting limits in [Language](Language.md#source-nesting-limits)
apply to every compilation. Exceeding them produces the Parse diagnostic
`parse.sourceNestingExceeded` (`DiagnosticCodes.ParseSourceNestingExceeded` in
C#), including source identity and location.
An ambiguous data unit after a number, such as `5KB`, produces the Parse
diagnostic `parse.ambiguousUnit` (`DiagnosticCodes.ParseAmbiguousUnit` in C#,
`parseAmbiguousUnit` in Swift) with the spelling as its symbol. CompileOptions cannot disable
these limits.
`CompileException` is the C# transport carrying an ordered,
non-empty diagnostic list. A port may return a result union instead. Diagnostics
remain the portable failure value.

The compiler entry point is a directly created builder:
`new GesProgramBuilder().AddScript(text, sourceName).Compile(options)` in C#
and `GesProgramBuilder().addScript(text, sourceName:).compile(options:)` in Swift.
The target type offers the same builder as a convenience:
`GameEventScriptProgram.CreateBuilder()` in C# (a C# 14 static extension member;
earlier language versions such as Unity use the constructor) and
`GameEventScriptProgram.makeBuilder()` in Swift. Host construction independently
uses `new GesHostBuilder()` or `GameEventScriptHost.CreateBuilder()`
(Swift: `GesHostBuilder()` or `GameEventScriptHost.makeBuilder()`); hosts have
no public constructor or initializer.

## Program and bytecode data API

### Program

`Program` is the immutable, reusable, language-neutral parsed representation of
one `.gesb` artifact. Only the Compiler and `Program.Read` create Programs publicly.
There is no free-form public Program constructor.

The Program exposes:

| Property | Contract |
| --- | --- |
| `FormatVersion` | `.gesb` format version represented by the model. |
| `ModuleName`, `ProgramVersion` | Stable program identity and unsigned application version from ProgramMetadata. |
| `RequiredRegisterCount`, `RequiredCallStackDepth` | Maxima across executable handlers, verified by the validator. |
| `Metadata`, `StringConstants`, `UInt16IndexLists`, `Bindings`, `Code` | Exactly one required immutable runtime segment of each kind. |
| `DebugSymbols`, `SourceMap`, `SourceArchive`, `BuildMetadata` | Independent optional known segments. Absence is represented explicitly. |
| `OpaqueSections` | Immutable retained unknown optional sections in original relative order. |

The Program also reports `EntryBytesOf(typeName)` (Swift `entryBytes(of:)`): the
[logical bytes](HostRuntime.md#logical-bytes) of one entry of an internal store type it
declares, named without `@`, with a Text key at its maximum length and every List full,
the value a script reads as `@Name[:entryBytes]`; 0 when it declares no internal type of
that name. A null name is an invalid argument. *Since: 0.7.0.*

`ExportedFunctions` (Swift `exportedFunctions`) lists what `export function` gives to the application, each as an `ExportedFunction` with `Name`,
`Labels`, `SignatureId` (Swift `signatureID`), `Needs`, `NeedsReason` and `ExtensionCalls`. `Needs` is a `FunctionNeeds`:
`Nothing`, `Context` or `Host`. A `FunctionNeedsReason` has `Cause` (`FunctionNeedsCause`), `CodeAddress`, `Symbol` and `SourceLocation`; its
text describes it for messages. [Program model](ProgramModel.md#exported-functions) owns their meaning. C# derives the list at the first
access, Swift when the Program is made. [Function calls](#function-calls) run the functions. *Since: Unreleased.*

Segments and sections are read-only: they have no public constructors, because
only the Compiler and the binary Reader create Programs
([Program model](ProgramModel.md)). All segment entry order, duplicate string
constants, instruction bits, source bytes, and opaque payload bytes are
meaningful immutable data. Resolving a
string or index list returns a decoded value/view without mutating Program.
Out-of-range access fails as an argument/index error for direct low-level API
use; Reader, Writer, Validator, and Host must report structured format/link
failures before such access can occur for untrusted input.

### Required segment views

The portable segment model contains these data records and operations:

- `ProgramMetadataSegment`: module name, required register count, required call
  depth, and program version.
- `StringConstantSegment`: immutable UTF-8 storage and slice records;
  `Resolve(index)` strictly decodes one string and `ResolveSize(index)` returns
  its byte length.
- `UInt16IndexListSegment`: immutable `u16` storage and slice records;
  `Resolve(index)` returns one immutable indexed list view.
- `BindingSegment`: ordered bindings containing kind, ID, name index, ordered
  argument-name indices, required/excluded tag indices, optional entry address,
  and per-handler resource requirements. Each entry also exposes its handler
  tag alternatives as ordered groups of tag string indices (C#
  `RequiredTagAlternatives`, Swift `requiredTagAlternatives`; empty without
  alternatives; **Since: 0.6.0**) and the ascending indices of its `resolved`
  arguments (C# `ResolvedArguments`, Swift `resolvedArguments`; empty without
  them; **Since: 0.7.0**).
- `CodeSegment`: ordered 16-byte logical instructions; `Count`/`Length` and
  indexed access do not expose mutable program storage.

`ReadOnlyArray<T>`, string slices, and `UInt16IndexList` are representation
helpers for immutable ordered access. A port may use its native immutable list
or slice type instead. `Count` and `Length` are aliases where both exist in C#;
they must report the same value.

An index into a resolved `UInt16IndexList` is zero-based relative to that list.
Only `0 <= index < Length` is valid, irrespective of storage before or after the
slice. An empty list has no valid index. Access outside these relative bounds
fails as an argument/index error before applying the storage offset.

### Instruction and numeric identifier types

`BytecodeInstruction` exposes opcode, the `Modifiers` byte (*Since: 0.1.0, renamed from `UnitAndFlags` in
0.7.0*), three `u16` words, and a
`u64` payload with the semantic aliases specified by [Bytecode](Bytecode.md).
The aliases read and write the same logical words/bits. C# struct layout and
native endianness do not define the binary format.

The following enum-like types expose the fixed numeric IDs from the bytecode and
binary specifications and must reject undefined values at validation boundaries:

- `BytecodeOpCode`, `BytecodeTypeKind`, `QuantityUnit`, `BytecodePatternKind`,
  and `BytecodeSeriesKind`; instruction flags, mode fields and units are exposed
  only as the raw opcode-defined `Modifiers` byte;
- `BinaryBindKind`, `SectionType`, `SectionFlags`, and
  `DebugSymbolKind`.

`BytecodeOpCode.ParseLiteral` exposes the portable `parse` and `parse strict`
operations at opcode `0xD9`, with operand, Strict flag and limit semantics owned
by [Bytecode](Bytecode.md).

`QuantityUnits` (C# `GesQuantityUnits` and Swift `QuantityUnits.swift` in the Syntax module) supplies pure conversions between type names, units,
and suffixes. Parse operations return absence for an unknown valid string;
predicate operations never use locale; formatting returns canonical GES text.

> **Since: 0.5.0** — physical units

> **Since: 0.6.0** — `UnitPascal` through `UnitCoulomb`

> **Since: 0.7.0** — `UnitByte` through `UnitMeterPerWatt`, `parse.ambiguousUnit`

`QuantityUnit` has one member per defined UnitId: C# `UnitNone`, `UnitDegree`,
`UnitMeter`, `UnitSecond`, `UnitMeterPerSecond`, `UnitMeterPerSecondSquared`,
`UnitKilogram`, `UnitNewton`, `UnitJoule`, `UnitWatt`, `UnitVolt`, `UnitAmpere`,
`UnitHertz`, `UnitSquareMeter`, `UnitCubicMeter`, `UnitWattPerSquareMeter`,
`UnitKelvin`, `UnitDegreePerSecond`, `UnitDecibel`, `UnitWattPerKelvin`,
`UnitJoulePerKelvin`, `UnitPascal`, `UnitKilogramPerCubicMeter`,
`UnitJoulePerKilogram`, `UnitJoulePerKilogramKelvin`, `UnitNewtonMeter`,
`UnitKilogramSquareMeter`, `UnitDegreePerSecondSquared`, `UnitKilogramPerSecond`,
`UnitOhm`, `UnitCoulomb`, `UnitByte`, `UnitBytePerSecond`, `UnitDisplayPoint`, `UnitEm`,
`UnitNewtonSecond`, `UnitNewtonPerMeter`, `UnitNewtonSecondPerMeter`, `UnitCubicMeterPerSecond`,
`UnitKilogramPerSquareMeter`, `UnitDecibelPerMeter`, `UnitFarad`, `UnitLux`, `UnitLumen`, `UnitTesla`,
`UnitWattPerMeterKelvin`, `UnitJoulePerSquareMeter`, `UnitHenry`, `UnitSievert`, `UnitCharacter` and `UnitMeterPerWatt`, plus the invalid sentinel `UnitInvalid`; Swift uses the same cases in lower camel case (`.none`,
`.meterPerSecond`, …), whose raw values are the portable unit names. C#
`GesQuantityUnits.ToTypeName`/`ParseTypeName` convert portable names and
`ToSuffix` returns the canonical symbol, which Swift exposes as `suffix`;
`IsNumericUnit` is true for every defined unit other than none. Swift
`GesQuantityUnit` is `Sendable`. Symbols, names and arithmetic are defined in
[Language quantities](Language.md#quantities).
`BinaryFormat` exposes the fixed V1 magic bytes, format version, file-header
size, and section-header size as named constants; their numeric values are owned
by BinaryFormat.md.

### Optional program data

- `DebugSymbolsSegment` exposes ordered `DebugSymbol` records. Each record has
  kind, physical register ID, name, and half-open code range.
- `SourceMapSegment` exposes ordered `SourceMapSource` and `SourceMapEntry`
  records. Hashes and line offsets are immutable bytes/integers; source and code
  ranges are half-open and use the units defined by the binary specification.
- `SourceArchiveSegment` exposes ordered `SourceArchiveEntry` records.
  `ResolveText()` strictly decodes retained UTF-8 content.
- `BuildMetadataSegment` exposes required non-empty compiler ID and compiler
  version when the optional segment exists. Runtime decisions must ignore them.
- `OpaqueSection` exposes type, flags, version, original ordinal, and immutable
  raw payload. Only unknown optional sections may be represented this way.

The public constructors of individual segment records are data helpers. They
defensively copy their inputs but cannot assemble a Program and do not bypass
Program validation.

## Program codec, validation, and dump API

### Reading

The static `Program.Read(bytes, options) -> Program` consumes caller-provided bytes
only. It performs overflow-safe bounded structural decoding followed by complete
semantic validation. It retains no caller buffer. Success returns a fully valid
immutable Program; failure returns/throws `ProgramFormatError` with a stable
`ProgramFormatErrorCode` and optional byte offset, section type, and entry index.

`ProgramReadOptions` contains a required `ProgramReadLimits` snapshot and one
retention mode:

- `PreserveAll`: parse all supported known sections and retain unknown optional
  sections as opaque data;
- `PreserveKnown`: parse supported known sections and discard unknown optional
  sections;
- `RuntimeOnly`: materialize required runtime sections only.

`ProgramReadLimits` exposes maxima for file bytes, section count, source archive
bytes, retained opaque bytes, instructions, bindings, strings, and index lists.
All values are validated before allocation. The shared Default object is
read-only by convention; a mutable language mapping must snapshot settings at
the start of Read.

### Writing

Encoding operations are members of the Program:

| Operation | Contract |
| --- | --- |
| `GetEncodedSize()` | Fully validates Program and returns the exact canonical byte count with checked arithmetic. |
| `Write(destination)` | Fully validates before modifying destination, requires sufficient caller storage, writes canonical Little Endian `.gesb`, and returns bytes written. |
| `Encode()` | Allocates exactly the required output byte array and delegates to canonical Write semantics. |

The writer reconstructs every known section from structured data. Only opaque
payloads are copied raw. It performs no file or stream I/O.

### Validation and dump

`Program.Validate()` is deterministic, side-effect free, and
performs the same complete semantic checks used by Reader, Writer, and Host.Load.
It does not link executable callbacks. Failure uses ProgramFormatError.

`Program.Dump(includeInstructionAddresses = false)` returns
canonical `.gesa` text for a valid Program. It uses embedded debug/source
segments when available, performs no file I/O, and never changes Program. The
dumper is not a trust boundary and does not replace explicit Program validation.
Dump allocation is outside the runtime hot path.

## Message and value API

### MessageSignature

`MessageSignature` is immutable content identified by normalized message name
plus ordered parameter labels. Tags and values are not part of a signature.

> **Since: 0.5.0** — system endpoint names

A signature may name a system endpoint to subscribe, but creates no Message from it:
message creation and JSON decoding reject `initialization` and `undeliverable`, as
defined by [Host runtime](HostRuntime.md).

| Operation | Contract |
| --- | --- |
| `Create(name, parameters)` | Normalizes and copies the name and ordered labels. An absent parameter sequence means empty. Repeated labels remain part of the signature; constructing actual MessageArguments later rejects duplicate named labels while repeated `_` labels remain permitted. |
| `NormalizeMessageName(name)` | Trims portable ASCII edge whitespace and validates the message-name grammar; absent input yields empty only for this normalization helper. |
| `NormalizeParameterName(name)` | Trims portable ASCII edge whitespace; absent/empty becomes `_`; otherwise validates a portable identifier. |
| `CreateSignatureId(name, parameters)` | Returns canonical `Name(label,...)` from normalized content. |
| `Matches(message)` | True exactly when normalized name and complete signature ID are equal ordinally. Message tags and values are ignored. |
| `CreateMessage(values)` | Binds values in parameter order. Returns absence when arity does not match, the signature is Empty or it names a system endpoint. |
| `CreateMessage(values, tags)` | The same binding with [checked tags](#message-tags) (absent means none), without checking the name, labels or tags again (*Since: 0.7.0*, [message derivation](#message-derivation)). |
| `WithArguments(values...)` | Same binding, but invalid arity or a system endpoint is a synchronous argument error. |

Signature equality and hashing use canonical signature content. `Empty` is a
read-only sentinel and cannot create a message.
Public parameter views cannot change the signature or any message created from
it. Message factories snapshot caller-owned value collections; later changes to
those collections cannot change an existing message.

### Message and arguments

`MessageArgument` is an immutable name/value pair. `MessageArguments` is an
immutable ordered collection exposing Count, indexed argument access, indexed
name/value access, and lookup by normalized named label. Lookup returns absence
when not found. It never converts the collection to unordered semantics.

`Message.Create(name, arguments?, tags?)` validates and copies the logical
inputs. Absent arguments/tags mean empty. `WithTags(tags)` returns a new Message
whose normalized tag set is the stable merge of existing and supplied tags; it does not
mutate the original. `HasTag(tag)` uses normalized ordinal matching; it also takes a [tag name](#tag-names) (*Since: Unreleased*).
Public tag and argument-label views cannot modify a message, its signature, or
any other message sharing its immutable data. This also applies after a message
has been enqueued: its delivery tags and argument labels remain unchanged.

Message equality compares signature, argument values in order, and normalized
tags in order. Hashing must preserve the equal-values-have-equal-hash invariant.
Human formatting is diagnostic only and must not be parsed as transport.

### Message tags

> **Since: 0.7.0**

`MessageTags` (C# `GesMessageTags`, Swift `GesMessageTags`) holds checked delivery
tags: normalized, unique and in first-occurrence order, immutable and reusable for
any number of messages. It is the only way to hand tags to an operation that does
not check them again, so no unchecked tag can reach a message.

| Operation | Contract |
| --- | --- |
| `Create(tags)` (Swift `init(_:)`) | Normalizes and checks the tags as `WithTags(tags)` does: a leading `#` and surrounding ASCII whitespace are removed, empty tags are skipped and a repeated tag keeps its first occurrence. An invalid tag is a synchronous argument error (Swift `GesMessageError.invalidTag`). No remaining tag yields `Empty`. |
| `Create(first, others...)` of [tag names](#tag-names) (Swift `init(_:_:)`) | Takes the names, which are already checked; a repeated one keeps its first occurrence. Swift's form does not throw. *Since: Unreleased.* |
| `Of(message)` (Swift `init(of:)`) | Takes a message's tags, which are already checked, without checking or copying them. |
| `Empty` | The tags without any tag. |
| `Count`, indexed access, iteration | The normalized tag names without `#`, in order. |

Equality and hashing compare the tag names in order, as message equality compares
tags.

### Tag names

> **Since: Unreleased**

`TagName` (C# `readonly struct GesTagName`, Swift `struct GesTagName`) is one checked tag name, for native code that uses
the same tag again and again, such as in every message or `Wants` question. The text is checked once, when the name is
created; every operation that takes a name instead of a text checks nothing again and throws no error about it.

| Operation | Contract |
| --- | --- |
| `TagName(text)` (Swift `init(_:) throws(GesMessageError)`) | The name without `#`, by the tag grammar of [Text](Semantics/Text.md#portable-name-grammars). It is not normalized: an absent, empty or malformed text, a leading `#` or white space included, is an `ArgumentException` (Swift `GesMessageError.invalidTag`). |
| `Text` | The name without `#`. |
| `ToString()` (Swift `description`) | The tag literal, `#tracked`. |
| `Value.Tag(TagName)` (C# `GesValue.GesTag(GesTagName)`, Swift `GesValue.tag(_:)`) | The Tag value of the name, equal to that of its text. |
| `MessageTags.Create(TagName, ...)`, `Host.Wants(name, TagName)`, `Message.HasTag(TagName)` | As the forms with the text; see [message tags](#message-tags) and [Host](#host). |

Names are equal by their text and are ordered by it as Tag values are: by Unicode scalar value. They are immutable and may
be shared between threads. A port may keep a name in another form that compares faster; such a form is not part of this
contract, appears in no output, order or result, and native code cannot reach it. The C# `default` value is no tag: its
`Text` is empty, `GesTag` refuses it with an `ArgumentException`, `Wants` treats it as no tag, `MessageTags` skips it and
no message has it.

A tag name is one tag of any script or schema. The enum that generated code declares for a closed Tag names the cases of
that Tag only (Swift `GesTag`, [tag sets](#tag-sets)); its text gives the name, for example
`try GesTagName(side.rawValue)`.

### Message derivation

> **Since: 0.7.0**

A message can be derived from checked parts so that only what is new is checked.
Every derived message equals, hashes, formats and serializes exactly like the
message `Message.Create(name, arguments, tags)` creates with the same content, and
argument values are stored as given: a [lazy Record](#lazy-records) argument stays
lazy.

| Operation | Contract |
| --- | --- |
| `Message.WithTags(MessageTags)` | Merges checked tags into the message's tags in first-occurrence order without checking them again; a message without tags shares them. Returns the message itself when every tag is already present. |
| `Message.WithLeadingArgument(name, value, tags?)` | A message with one more argument in front of the existing ones and, when given, checked tags merged as by `WithTags(MessageTags)`. Only the new label is checked: it is normalized as a `MessageArgument` label (absent or empty means the positional `_`), and a named label must differ from every existing label, while `_` may repeat. An invalid label is a synchronous argument error (Swift `GesMessageError.invalidParameterName`), a repeated named label too (Swift `GesMessageError.duplicateArgumentName`). The signature ID becomes `Name(label,` followed by the old labels. |
| `MessageSignature.CreateMessage(values, MessageTags)` (Swift `makeMessage(_:tags:)`) | Binds values to a held signature with checked tags; see [MessageSignature](#messagesignature). |

C# declares `WithLeadingArgument(string? name, in GesValue value, GesMessageTags? tags = null)`;
Swift declares `withLeadingArgument(name:value:tags:)` with the default `.empty`.
A signature and tags held for the life of a program, as generated message types
hold them, make a message cost only its values: no name, label or tag is checked
or normalized per message.

### Value

`Value` is the compact tagged GES runtime value. A language may map it to a
struct or another compact representation. Public factory operations create:

- Nothing and Boolean;
- [failures](#failure-values), a Nothing with a reason (*Since: Unreleased*);
- signed-64 Integer, Binary64 Float, Percentage, and numeric values with a unit;
- Text and Tag;
- Vector and Point;
- IntegerRange and FloatRange;
- Dice from ordered roll values;
- Bytes from a byte sequence (C# `GesBytes(ReadOnlySpan<byte>)` copies it, Swift `bytes(_:)` shares the
  copy-on-write array);
- immutable List and Map;
- Handler signature and Message;
- immutable Record by type name and ordered fields, or [lazily from a record source](#lazy-records) (*Since: 0.7.0*);
- [handles](#handle-api) (*Since: 0.7.0*);
- [date and time values](#date-and-time-values) (*Since: 0.7.0*);
- External values through the external-type boundary.

Factory operations snapshot mutable arrays/maps before returning. The portable
ordered map/record model must not derive order from platform dictionary
iteration. C# dictionary factories belong to CSharpBridge and delegate to the
portable ordered factories; their canonical ordering is governed by
[Determinism](Semantics/Determinism.md).

> **Since: 0.5.0** — ordered entries, member reads, map traversal

A Map or Record value can be created from ordered key-value entries. The last value
of a duplicate key wins, and the result has canonical key order. The parallel key and
value factories follow the same rule.

`Value` reads a member by name: the field of a Record, the entry of a Map, the
coordinate `x`, `y` or `z` of a Point or Vector, which keeps its unit. Anything else,
and a missing name, gives Nothing, without an error. An external value gives Nothing
and runs no field getter. A missing name and a stored Nothing read the same;
`AsMap` with `ContainsKey` tells them apart. Lists have no such read, because the API
counts from 0 and the language from 1.

`Length` of an external value is the number of its declared fields. It runs no getter, so
it also counts a field that a materialized map leaves out.

`AsMap` returns only stored Map entries and Record fields. An external value is read
in three ways, from the fastest: `ExternalValue` returns the host object itself,
`ReadField(name)` runs one getter and applies the declared type, and `MaterializedMap`
runs every getter into a Map. The last two propagate getter failures as a
[runtime failure](#diagnostics-and-failure-transport) with a stable diagnostic; `AsMap` and
the member read never run host code.

A `ValueMap` can be traversed in canonical key order; `Length`, `Key(index)` and
`Value(index)` are its minimal form.

> **Since: 0.7.0** — handle keys

A Map key is a Text or a [handle](#handle-api). Handle keys follow every Text key, in handle order. `Key(index)` of a
handle key is the handle's text form; `HandleKey(index)` (Swift `handleKey(at:)`) returns the handle and null for a
Text key, and `Get(handle)` and `ContainsKey(handle)` look one up by type and identity. `GesValue.GesMapOfKeys(GesValue[]
keys, GesValue[] values)` (Swift `GesValue.map(keyValues:values:)`) creates a Map whose keys are Text or handle values;
another key kind or a length mismatch is an `ArgumentException` (Swift `GesApiError.invalidArgument`), and the last
entry of an equal key wins. A handle key keeps the version it was created with; equal keys compare without it.

#### Date and time values

> **Since: 0.7.0**

The seven [date and time types](Semantics/Time.md) have value types of the same names in the Runtime: `GesInstant`,
`GesDateTime`, `GesDate`, `GesTime`, `GesYearWeek`, `GesYearMonth` and `GesDuration`, C# `readonly struct`s in the
namespace `GameEventScript.Api` usable from C# 9 and Swift structs that are `Hashable`, `Sendable`,
`CustomStringConvertible` and `Codable` as their canonical text.

| Type | C# | Swift |
| --- | --- | --- |
| all seven | `static T? Parse(string)` reads every [text form](Semantics/Time.md#reading) and gives null otherwise; `ToString()` writes the [extended text](Semantics/Time.md#writing); `IEquatable<T>`, `==` and `!=`; the arithmetic of [Time](Semantics/Time.md#arithmetic) as `Add(GesDuration)` and `Subtract(GesDuration)`, null when the result is `nothing`, and `Subtract(T)` for the differences | `init?(_ text: String)`; `init()`, the zero count as C#'s `default` (1970-01-01, midnight, `PT0S`); `description`; `Hashable`; `adding(_:)` and `subtracting(_:)` of a `GesDuration`, nil when the result is `nothing`, and `subtracting(_:)` of the same type for the differences; `Codable` encodes the canonical text and decodes every text form, any other text throws `DecodingError.dataCorrupted` |
| all but `GesDuration` | `IComparable<T>`, `<`, `>`, `<=`, `>=` by count | `Comparable` by count |
| `GesInstant` | `EpochMilliseconds`; `FromEpochMilliseconds(long)`; `AtOffset(int minutes)` gives the local `GesDateTime?` | `epochMilliseconds`; `init(epochMilliseconds:)`; `atOffset(minutes:)` |
| `GesDateTime` | `MillisecondCount`, `FromMillisecondCount(long)`; `GesDateTime(GesDate, GesTime)`; `Date`, `Time`; `AtOffset(int minutes)` gives the `GesInstant?` | `millisecondCount`, `init(millisecondCount:)`; `init(_:_:)`; `date`, `time`; `atOffset(minutes:)` |
| `GesDate` | `DayCount`, `FromDayCount(long)`; `DayNumber` and `FromDayNumber(int)`, the days since 0001-01-01 like `DateOnly.DayNumber`; `GesDate(int year, int month, int day)`; `Year`, `Month`, `Day`, `Weekday`, `DayOfYear`, `Week`, `WeekYear`; `At(GesTime)` | `dayCount`, `init(dayCount:)`; `dayNumber`, `init(dayNumber:)`; `init(year:month:day:)`; `year`, `month`, `day`, `weekday`, `dayOfYear`, `week`, `weekYear`; `at(_:)` |
| `GesTime` | `MillisecondOfDay`, `FromMillisecondOfDay(long)`; `GesTime(int hour, int minute, int second = 0, int millisecond = 0)`; `Hour`, `Minute`, `Second`, `Millisecond`; `ToTimeSpan()` | `millisecondOfDay`, `init(millisecondOfDay:)`; `init(hour:minute:second:millisecond:)`; `hour`, `minute`, `second`, `millisecond` |
| `GesYearWeek` | `WeekCount`, `FromWeekCount(long)`; `GesYearWeek(int weekYear, int week)`; `Of(GesDate)`; `WeekYear`, `Week`, `Start`, `End` | `weekCount`, `init(weekCount:)`; `init(weekYear:week:)`; `init(containing:)`; `weekYear`, `week`, `start`, `end` |
| `GesYearMonth` | `MonthCount`, `FromMonthCount(long)`; `GesYearMonth(int year, int month)`; `Of(GesDate)`; `Year`, `Month`, `Days`, `Start`, `End` | `monthCount`, `init(monthCount:)`; `init(year:month:)`; `init(containing:)`; `year`, `month`, `days`, `start`, `end` |
| `GesDuration` | `GesDuration(long months, long days, long milliseconds)`; `Months`, `Days`, `Milliseconds`, `IsExact`, `IsCalendar`; `FromTimeSpan(TimeSpan)` and `ToTimeSpan()`, which throws `InvalidOperationException` for a Duration that is not exact; `Add`, `Subtract`, `Multiply(long)` (null for `nothing`), `Negate()`; `Compare(GesDuration)` gives -1, 0, 1 or null where the two do not [compare](Semantics/Time.md#comparison) | `init(months:days:milliseconds:)`; `months`, `days`, `milliseconds`, `isExact`, `isCalendar`; `adding(_:)`, `subtracting(_:)`, `multiplied(by:)` (nil for `nothing`), `negated()`; `compare(_:)` gives -1, 0, 1 or nil |

Constructors and factories throw `ArgumentOutOfRangeException` (Swift initializers `GesApiError.invalidArgument`) for
parts outside the calendar ranges, mixed Duration signs or a value outside the range; nothing maps to or from
`System.DateTime`. `DateTimeOffset` is an ambient-clock type the portable Runtime does not reference, so CSharpBridge
converts: `GesBridgeValueConversion.ToGesInstant(this DateTimeOffset)` takes the UTC moment and refuses sub-millisecond
ticks, and `ToDateTimeOffset(this GesInstant)` gives offset zero. The Swift Runtime imports no Foundation and has no
`TimeSpan` counterparts; `Swift.Duration` would need macOS 13, above the package minimum. `GesValue.GesInstant(GesInstant)`
and the six other factories of the same names (Swift `GesValue.instant(_:)`, `.dateTime(_:)`, `.date(_:)`, `.time(_:)`,
`.yearWeek(_:)`, `.yearMonth(_:)`, `.duration(_:)`) create values, and `AsInstant()`, `AsDateTime()`, `AsDate()`,
`AsTime()`, `AsYearWeek()`, `AsYearMonth()` and `AsDuration()` (Swift `instantValue`, `dateTimeValue`, `dateValue`,
`timeValue`, `yearWeekValue`, `yearMonthValue`, `durationValue`) return the value type or null for another kind;
`ValueKind` is `GesBytecodeTypeKind.Instant` and so on (Swift `valueKind` is `.instant` and so on).

#### Lazy records

> **Since: 0.7.0**

A lazy Record is a Record whose fields an embedding's record source reads on demand, so that a message built from a
model costs no map and a handler that reads a few fields reads only those. `GesValue.GesRecord(IGesRecordSource source)`
(Swift `GesValue.record(_ source: any GesRecordSource) throws(GesApiError)`) creates one; `RecordSource` (Swift
`recordSource`) returns the source of a lazy Record and null for every other value.

| Type | Contract |
| --- | --- |
| `GesRecordShape` | Type name and fields in declared order, each with a `GesRecordFieldKind`; created once per type and shared by its sources. `FieldNames`, `FieldKinds`, `FieldCount` and `IndexOf(name)` (Swift `index(of:)`, nil when missing; C# -1). Repeated names or lists of different length are an `ArgumentException` (Swift `GesApiError.invalidArgument`). |
| `GesRecordFieldKind` | `Plain`: never a container or handle, read on every access; `Cached`: never a container or handle, read once and kept; `Handle`: a handle or absent, read at creation and on every access; `Nested`: any value, read and kept at creation. |
| `IGesRecordSource` (Swift `GesRecordSource`, a class protocol) | `Shape`, `PresentFieldCount` and `Field(index)`, which gives the declared field's value or Nothing when it is absent. |

A source is an immutable snapshot taken when the value is created: it gives the same value for an index on every call,
never fails, never wraps a mutable model and agrees with its shape and present field count. The runtime trusts it like
the values of an eager Record; building the full map of a source that breaks this contract fails with an
`InvalidOperationException` (Swift traps). Creation reads only the `Handle` and `Nested` fields, so a lazy Record knows its
nesting depth and whether it holds a handle like an eager one; a present field count outside the shape is an
`ArgumentException` (Swift `GesApiError.invalidArgument`).

Scripts and APIs cannot tell a lazy Record from the eager Record of its present fields: equality, hashing, text, JSON,
`AsMap`, traversal, storing and every check give the same results. A member read (`value["name"]`, a script's
`contact.bearing`) reads one field; the script read finds it by an index each linked Program resolves once per member name
and shape, without a name search, and reads it without allocating when the source does not. `Length` is the present field
count. A whole-record use builds the full map once and keeps it, and `Cached` and `Nested` fields keep their values; under
the host's serial model this needs no lock. When a script handler builds the map, the handler pays one execution step
per declared field ([Host runtime](HostRuntime.md#lazy-records)). An external value is the alternative whose fields may
change between handlers; a lazy Record never changes.

Generated models give their values as lazy Records over generated sources (`ToGesValue()`, Swift `toGesValue()`), and
generated [model messages and sets](Schemas.md#lazy-model-values) pass their model record arguments as such; their readers
take such a Record back without reading a map. A resolver's
[model answer](HostRuntime.md#model-answers) whose value is a lazy Record stays lazy as the host's handle state, and the
host's unfiltered projections of it are lazy Records over it; `GesSchemaValues.Project` (Swift `project(_:state:)`) still
returns an eager Record.

#### Failure values

> **Since: Unreleased**

A [failure](Language.md#failures) is a value of the kind Nothing with a reason and optionally details:

| Concept | C# | Swift |
| --- | --- | --- |
| create | `GesValue.Failure(string tag, GesValue details = default)`, `GesValue.Failure(GesTagName tag, GesValue details = default)` | `GesValue.failure(_:details:)` for a `String` and a `GesTagName` |
| ask | `IsFailure` | `isFailure` |
| reason without `#` | `FailureTag`, null for every other value | `failureTag`, nil for every other value |
| details | `FailureDetails`, Nothing without any and for every other value | `failureDetails` |

The tag must be a tag name and the details a Map, a Record or Nothing: C# throws `ArgumentException`, Swift `GesValueError.invalidTag` or
`GesApiError.invalidArgument`. `ValueKind`, `IsNothing`, `HasValue`, every `As...` read, the text, equality and hash of a failure are those of Nothing. A
failure without details whose tag has at most ten characters needs no allocation in Swift; C# keeps the text it was given.
TypeScript clients have `GesValue.failure(tag, details?)`, `isFailure`, `failureTag`, undefined for every other value, and `failureDetails`.
The bridges convert a failure like Nothing, to null or nil where the native type is optional. A [lazy Record](#lazy-records)
declares a field that may hold a failure as `Nested`, since the Record knows only of these whether it holds one, and such a failure
counts as a field that is there.

##### Failures in models

`GesModelFailure<TTag, TDetails>` (Swift `GesModelFailure<Tag, Details>`, TypeScript a type of the same name) is what
[generated models](Schemas.md#model-types) hold for a [failure](Schemas.md#failures) whose type names details: `Tag` and `Details`, null or nil
without any. Two are equal when both are. C#: a readonly struct with the constructor `(TTag tag, TDetails details = default)`; Swift: a
struct with `init(_:details:)` that is `Equatable`, `Hashable`, `Sendable` and `Codable` where its parts are.

#### Free data

> **Since: 0.7.0**

`GesDataMap` and `GesDataList` hold free data: an immutable plain Map or List whose values contain no external value
anywhere inside, not in nested Lists, Maps, Records or Message arguments. The values of the
[geometry library](#geometry-library), `:Box`, `:Poly` and `:Disc`, never change and are data as well (*Since: Unreleased*); Swift's
`Codable` restores them from their Records. Models of open schemas hold their
[added fields](Schemas.md#models-of-open-schemas) in a `GesDataMap`. Generated
[models](Schemas.md#model-types) hold `:Map` and untyped `:List` fields in them. `GesDataValue` holds one such value of
any kind, `nothing` by default (`Nothing`, Swift `.nothing`); models hold the values of `type at` and `value of` fields in
it. `GesHandlerSet` holds the distinct signatures of a `:HandlerSet` in their order, empty by default; models hold
`:HandlerSet` fields in it. Creating one from program code with a repeated signature fails where it is created, never
with a trap: C# throws `ArgumentException` and `TryCreate` returns `null`, Swift `init(_:)` throws `.invalidArgument`
(`try?` gives nil). Values, documents and JSON never reach that failure: a document reports `document.duplicateKey` and
the value JSON rejects the set. It offers `Length` (Swift `count`), `signatures` in Swift, an indexer, `Contains`, `FromValue`/`init?(value:)`,
`ToValue()` and enumeration in order; equality compares the signatures in order. *Since: 0.7.0* — `GesDataValue`,
`GesHandlerSet`.

| Operation | C# | Swift |
| --- | --- | --- |
| create, rejecting an external value | `new GesDataMap(GesValueMap)`, `new GesDataList(GesValue[])`, `new GesDataValue(in GesValue)`, `ArgumentException` | `init(_:) throws(GesApiError)`, `.invalidArgument` |
| read a value; a Record, another kind or another external value inside gives none | `FromValue(in GesValue)`, nullable | `init?(value:)` |
| empty | `Empty`, equal to `default` | `.empty`, `init()` |
| the value, without copying | `ToValue()` | `toValue()` |
| the stored entries or elements, without copying | `AsMap()`, `AsList()` | `asMap`, `asList` |

A data map shares the entries of its `ValueMap`, the stored fields of a Record included; a C# data list copies the
array it is created from, a Swift one shares the copy-on-write array. Lookups, iteration and `Length` follow
`ValueMap` and List. Equality, hashing and text follow GES Map and List semantics, and those of the value for a data
value. All are `Sendable` in Swift, since
they hold only immutable data, and `Codable` as the value object of the [V1 value JSON](MessageFormat.md), the form
`json()` writes inside its envelope: decoding never invokes constructors, and a value of another kind fails as
`DecodingError.typeMismatch`. A data value accepts every kind. Swift `GesTypeReference` and `GesMessageSignature` are
`Codable` as the type and Handler value objects, which models of `:Type` and `:Handler` fields need. Swift `GesValue` is
`Codable` in the same form; what `json()` or `init(json:)` rejects
fails as `EncodingError.invalidValue` or `DecodingError.dataCorrupted` with the `GesMessageFormatError` as the
underlying error.

Each port spells these with the language's own means, without another library.

`ValueKind`, `ValueUnit`, `HasValue`, `IsNothing`, `IsNumeric`, `HasUnit`,
`Length`, `CustomTypeName`, coordinate/range/message/handler views, and typed
read operations expose the active value. A typed `As...` operation never fails and never exposes uninitialized
native storage; on another kind it applies the following conversion, which both ports share:

| Read | Integer, Dice | Float, Percentage | Boolean | Text, Tag | other kinds |
| --- | --- | --- | --- | --- | --- |
| `AsInteger` | the value; a Dice its roll sum | truncated toward zero and saturated to Int64; NaN gives 0 | 1 or 0 | 0 | 0 |
| `AsNumber` | the value as binary64; a Dice its roll sum | the value; a Percentage its ratio, so 50% is 0.5 | 1 or 0 | NaN | NaN |
| `AsBoolean` | not 0; a Dice is false | not 0 | the value | a Text `1` or ASCII case-insensitive `true`; a Tag is false | false; a Vector or Point is true when a component is not 0 |
| `AsText` | the language text | the language text | the language text | the text, or the bare tag name | the language text |

The language text is the representation of `as :Text`, the same as `ToString()` / `description`. Units are not part of
these reads; `ValueUnit` reports them. A read that must not convert checks the kind first: Swift offers kind-strict
optionals (`integerValue`, `floatValue`, `textValue`, `listValue`, `bytesValue`, `diceRolls`, `integerRangeValue`,
`floatRangeValue`), and C# compares `ValueKind` before calling an `As...` read or uses the nullable views
(`IntegerRange`, `FloatRange`, `ExternalValue`, `Message`, `Handler`, `Handle`).

`ValueKind` uses the bytecode type kinds of [Bytecode](Bytecode.md) on purpose: the language's `is` checks, casts and the
`.gesb` type operands use the same numbering, so a host compares a value's kind with the same constants as a Program.
A host observes only Nothing, Boolean, Integer, Float, Percentage, Text, Tag, Vector, Point, Range, Dice, Bytes, List,
Map, Handler, Message, Handle and Custom; the builder and iterator kinds exist only inside the VM's registers and never reach a
value a host receives. Range covers both range storages and Custom both Records and external values, as the language
does; `IntegerRange` / `integerRangeValue` and `FloatRange` / `floatRangeValue` tell the ranges apart, and
`ExternalValue` / `externalValue` tells an external value from a Record. Renumbering these kinds is therefore a
change of the bytecode format and of this API alike. `AsList` and `AsMap` return immutable
views; `AsDice` returns an independent ordered copy in the C# mapping. C#
`AsBytes()` returns a read-only span over the stored bytes without copying; Swift
`bytesValue` and `asBytes` return the stored array.

Numeric register storage is a numeric projection only. Boolean stores 0/1 and Dice
stores its exact Int64 roll sum (zero for empty Dice). Nonnumeric values have no
numeric projection; their numeric storage is cleared. Collection counts and cached
Unicode scalar/range lengths belong to the immutable payload. `GesValue.Length`
returns zero for scalar values and saturates collection lengths at Int32.MaxValue.

Value equality is the strict structural equality in [Determinism](Semantics/Determinism.md),
including numeric rules in [Numbers](Semantics/Numbers.md). Hashing must be
consistent with this equality. `ToString` is nonnormative diagnostic formatting.

`ValueSlice`, `ValueArguments`, and `ValueMap` are read-only runtime views.
They expose Length, indexed values, kind/unit checks, typed reads, and map key
lookup. Indexes are zero-based at the API boundary. Invalid indexes fail as
argument/index errors; VM opcodes must instead evaluate according to Language
semantics. A borrowed read-only value reference must not outlive the callback or
operation that supplied its backing storage.

`IntegerRange` and `FloatRange` are immutable triples `(from, to, step)`; they do
not enumerate by themselves. Range termination and overflow behavior belong to
the deterministic language semantics.

#### Spatial values

> **Since: 0.5.0**

`GesPoint` and `GesVector` are the native counterparts of the language's [Point and Vector](Language.md#vector-and-point):
plain values with three Binary64 components `x`, `y` and `z`, where a 2D value has `z` 0, and with no unit. Generated
schema code uses them for every spatial field, so hosts in both ports compute with one pair of types.

- A point moves by a vector (`point + vector`, `point - vector`) and two points give the vector between them
  (`end - start`); a vector adds, subtracts, negates, scales and divides by a scalar; a point does not scale.
- `length` and `distance(to:)` (C# `Length`, `DistanceTo`) compute the square root of the summed squares, as the
  language's `length` and `distance` do, so hosts and scripts agree bit for bit; `lengthSquared`, `dot`, `cross` (three
  dimensions) and `isFinite` follow. `normalized` is absent for a zero or non-finite vector, as `normalize` gives `nothing`.
  `zero` is the origin.
- Equality compares components with Binary64 equality, so 0 and -0 are equal and hash alike. C# values are mutable structs
  with settable components, like Unity's `Vector3`; Swift values are `Hashable`, `Sendable` and `Codable` with `var`
  components.
- **Units.** The schema or host fixes the unit, so the types carry none. Converting to a `GesValue` takes the unit
  (`ToValue(unit)`, Swift `value(unit:)`) and yields `nothing` when a component is NaN, as the language does. Converting
  back takes the expected unit (`FromValue(value, unit)`, Swift `init?(_:unit:)`) and gives absence for a value of another
  kind or another unit: units never convert.

| Concept | C# | Swift |
| --- | --- | --- |
| types | `struct GesPoint`, `struct GesVector` with `X`, `Y`, `Z` | `struct GesPoint`, `struct GesVector` with `x`, `y`, `z` |
| operations | `Zero`, `IsFinite`, `Length`, `LengthSquared`, `Normalized`, `Dot`, `Cross`, `DistanceTo`, operators and the compound assignments C# derives from them | `zero`, `init()`, `isFinite`, `length`, `lengthSquared`, `normalized`, `dot(_:)`, `cross(_:)`, `distance(to:)`, operators, `+=`, `-=`, `*=`, `/=` |
| conversion | `ToValue(unit)`, `static FromValue(value, unit)` returning a nullable value | `value(unit:)`, `init?(_:unit:)` |

#### Geometry library

> **Since: 0.5.0**

`GesBox`, `GesPoly` and `GesDisc` are unitless shapes built on the spatial values, the same in both ports, and
`GesGeometryLibrary` offers them to scripts as external types with a standard extension library, so that a host and its scripts compute alike.
Game logic, such as rounded hulls, bearings or sensor sectors, stays in hosts.

- **`GesBox`** is an axis-aligned box. It is created from two corners in any order (C# `new GesBox(a, b)`, Swift
  `GesBox(_:_:)`), from a centre and a size (`FromCenter`, `init(center:size:)`), whose negative components count as
  their magnitude, or from the origin to a size (`FromSize`, `init(size:)`), where a negative component spans the negative
  side, so `min` is never above `max`. `MinX` through `MaxZ` (Swift `minX` through `maxZ`) read the corners' components for
  host code; they are no script fields. It is 2D when `z` is 0 on both corners. `size`, `center`,
  `contains(point)` and `intersects(box)` include the boundary; `union` encloses both; `inset(by:)` moves the sides of x and
  y, and in 3D also of z, inward or outward for a negative distance, and is absent when the sides would cross or the
  distance is not finite; `clamp` returns the nearest point of the box. Equality compares the corners.
- **`GesPoly`** is a closed polygon in the plane z = 0: its points in order, the last connecting to the first (C# a sealed
  class with `Points`, Swift a `Hashable`, `Sendable`, `Codable` struct with `points`). It is valid with at least three
  finite points with `z` 0, no edge of zero length, no two edges that cross, touch or fold back over each other, and an area
  other than 0. An invalid polygon exists, but `area` (signed: positive counterclockwise), `bounds`, `centroid`,
  `contains(point)` (the outline counts as inside), `distance(to:)` (to the outline, for points inside and outside) and
  `intersects(poly)` (crossing or touching outlines, or one inside the other) are absent, as GES operations give `nothing`
  for a domain failure. Equality compares the points in order.
- **`GesDisc`** is a filled circle in the plane z = 0: a centre and a radius (C# a readonly struct with `Center` and
  `Radius`, Swift a `Hashable`, `Sendable`, `Codable` struct with `center` and `radius`). It is created from a centre and a
  radius (C# `new GesDisc(center, radius)`, Swift `GesDisc(center:radius:)`) or from a radius around the origin
  (`new GesDisc(radius)`, `GesDisc(radius:)`), and keeps the radius's magnitude, also when decoded. It is valid with a
  finite centre whose `z` is 0 and a finite radius; an invalid disc exists, but its operations are absent. `area` is π·r²;
  `bounds` is the 2D box around it; `contains(point)` includes the outline and is false for a point off the plane;
  `distance(to:)` is the distance to the outline, for points inside and outside; `clamp` (Swift `clamp(_:)`) returns the
  nearest point of the disc; `inset(by:)` shrinks the radius, grows it for a negative distance and is absent when the radius
  would turn negative or the distance is not finite. `intersects` takes a disc (the centres within both radii), a box,
  which must be 2D and finite, and is met at its point nearest to the centre, or a polygon, which holds the centre or whose
  outline comes within the radius. Equality compares centre and radius.
- All three convert to and from a `GesValue` like the spatial values, with an explicit unit, as the external values `:Box`,
  `:Poly` and `:Disc` of the library; another value or unit converts to absence.
- **`GesGeometryLibrary`** provides `ExternalTypes(next)` and `Extensions(next)` for the host
  (Swift `externalTypes(next:)`, `extensions(next:)`), each resolving the library first and
  everything else through `next`. A compilation imports the module [`ges.geometry`](Schemas.md#modules-of-ges) (*Since: Unreleased*).
  - `:Box(lower: p, upper: q)` takes two corners and `:Box(center: p, size: v)` a centre and a size, all of one unit, which
    the value keeps; its fields are `lower`, `upper`, `center` and `size`. `:Poly(points: [...])` takes a list of Points of
    one unit and has the field `points`. `:Disc(center: p, radius: r)` takes a centre and a radius of one unit and
    `:Disc(radius: r)` a radius around the origin, whose unit the origin takes; its fields are `center` and `radius`. The
    radius follows its declared Number type, so a Percentage is its unitless ratio, as for any external constructor. Another
    kind or a mixed unit constructs `nothing`. `min` and `max` are GES keywords,
    so the corner fields are `lower` and `upper`.
  - The functions are `:geometry.size`, `center`, `union(_, _)`, `inset(_, by:)` and `nearest(_, point)` of boxes
    (`clamp` is a GES keyword); `bounds`, `area`, `distance(_, point)` and `centroid` of polygons, where `bounds` of a box is
    the box; `center`, `bounds`, `area`, `distance(_, point)`, `inset(_, by:)` and `nearest(_, point)` of discs; and
    `contains(_, point)` and `intersects(_, _)` of all, where a 2D box meets a polygon as the polygon of its outline and a disc
    meets each shape as `GesDisc.intersects` does, in either order. `area` is unitless, like `dot`; `distance` and a disc's
    `radius` have the unit. Another kind, another unit or an invalid polygon or disc gives `nothing`. The functions have no purity contract, so the compiler treats them as effectful like every host call.

| Concept | C# | Swift |
| --- | --- | --- |
| box | `readonly struct GesBox` with `Min`, `Max`, `Is2D`, `IsFinite`, `Size`, `Center`, `Contains`, `Intersects`, `Union`, `Inset`, `Clamp`, `ToValue`, `FromValue` | `struct GesBox` with `min`, `max`, `is2D`, `isFinite`, `size`, `center`, `contains(_:)`, `intersects(_:)`, `union(_:)`, `inset(by:)`, `clamp(_:)`, `value(unit:)`, `init?(_:unit:)` |
| polygon | `sealed class GesPoly` with `Points`, `IsValid`, `Area`, `Bounds`, `Centroid`, `Contains`, `DistanceTo`, `Intersects`, `ToValue`, `FromValue` | `struct GesPoly` with `points`, `isValid`, `area`, `bounds`, `centroid`, `contains(_:)`, `distance(to:)`, `intersects(_:)`, `value(unit:)`, `init?(_:unit:)` |
| disc | `readonly struct GesDisc` with `Center`, `Radius`, `IsValid`, `Area`, `Bounds`, `Contains`, `DistanceTo`, `Clamp`, `Inset`, `Intersects`, `ToValue`, `FromValue` | `struct GesDisc` with `center`, `radius`, `isValid`, `area`, `bounds`, `contains(_:)`, `distance(to:)`, `clamp(_:)`, `inset(by:)`, `intersects(_:)`, `value(unit:)`, `init?(_:unit:)` |
| library | `static class GesGeometryLibrary` with `Namespace`, `Types`, `ExternalTypes`, `Extensions` | `enum GesGeometryLibrary` with `namespace`, `types`, `externalTypes(next:)`, `extensions(next:)` |

#### Literal parsing

> **Since: 0.5.0**

`Value` recognizes one complete data literal from Text without a Host, with the
rules of `parse` and `parse strict` as owned by
[Text semantics](Semantics/Text.md#recognition-outside-a-program):

| Operation | C# | Swift |
| --- | --- | --- |
| lenient | `GesValue GesValue.ParseLiteral(string input)` | `GesValue(literal:) throws` |
| strict | `GesValue? GesValue.ParseLiteralStrict(string input)` | `GesValue(strictLiteral:) throws`, failable |

A [type value](Language.md#type-values) *(Since: 0.7.0)* holds one type reference:

| Concept | C# | Swift |
| --- | --- | --- |
| reference | `sealed class GesTypeReference` with `Kind` (`GesTypeReferenceKind`: `BuiltIn`, `Custom`, `Handle`, `List`), `Name`, `Unit` (the unit of `:Quantity(unit)`, else `UnitNone`), `Projection` (the projection of a handle type or empty), `Element`, `Max` and `IsExact` (the element and bound of a List type such as `:List(:Actor) max 3`, else null, null and false), `Text` (the canonical text, such as `:Quantity(m/s)`), `static Parse(text)`, `ToString()`; `IEquatable<GesTypeReference>` by `Text` | `struct GesTypeReference` with `kind` (`GesTypeReferenceKind`: `.builtIn`, `.custom`, `.handle`, `.list`), `name`, `unit`, `projection`, `element`, `max`, `isExact`, `text`, `init(parsing:) throws`, `description`; `Hashable`, `Sendable`, `Codable` |
| value | `GesValue.GesType(reference)`, `ValueKind == GesBytecodeTypeKind.Type`, `TypeReference` (null for another kind) | `GesValue.type(_:)`, `kind == .type`, `typeReference` |

A [handler set](Language.md#handler-sets) *(Since: 0.7.0)* holds distinct message signatures in order:

| Concept | C# | Swift |
| --- | --- | --- |
| value | `GesValue.GesHandlerSet(IReadOnlyList<GesMessageSignature>)`, which throws `ArgumentException` for a repeated signature; `ValueKind == GesBytecodeTypeKind.HandlerSet`; `HandlerSet` (`IReadOnlyList<GesMessageSignature>`, null for another kind) | `GesValue.handlerSet(_:) throws` with `[GesMessageSignature]`, throwing `GesApiError.invalidArgument` for a repeated signature; `kind == .handlerSet`; `handlerSetValue` (`[GesMessageSignature]?`) |

Lenient parsing returns unrecognized input as unchanged Text. Strict parsing
returns absence for unrecognized input and Nothing for the `nothing` literal.
Both are synchronous and data-only: they never execute constructors or callbacks.
Exceeding a fixed parsing limit fails with `GesLiteralLimitException` (C#) or
`GesLiteralLimitError` (Swift), exposing the stable `LimitName`/`limitName`
and the numeric `Limit`/`limit`. C# rejects a null input with
`ArgumentNullException` and unpaired surrogates with `ArgumentException`.

#### Documents

> **Since: 0.5.0**

`Document` is an immutable [GES document](Documents.md): a Map or Record root
with an optional schema reference, read from and printed to `.gesd` text.

| Concept | C# | Swift |
| --- | --- | --- |
| document | `sealed class GesDocument : IEquatable<GesDocument>` | `struct GesDocument: Hashable` |
| from a root value | `new GesDocument(GesValue value, GesDocumentSchema? schema = null)` | `GesDocument(_ value:, schema:) throws` |
| read | `static GesDocument GesDocument.Parse(string text)` | `GesDocument(parsing:) throws` |
| print | `string Print(GesDocumentFormat? format = null)` | `text(format:) -> String` |
| root, schema, entries | `Value`, `Schema`, `Entries` | `value`, `schema`, `entries` |
| schema reference | `sealed record GesDocumentSchema(GesDocumentSchemaKind Kind, string Name)` | `struct GesDocumentSchema` with `kind`, `name`, `.type(_:)`, `.file(_:)` |
| schema kind | `enum GesDocumentSchemaKind { Type, File }` | `enum GesDocumentSchemaKind { case type, file }` |
| layout options | `sealed record GesDocumentFormat` with `Indentation`, `LineWidth`, `PrefixedUnits`, `Blocks` *(Since: 0.7.0)* | `struct GesDocumentFormat` with `indentation`, `lineWidth`, `prefixedUnits`, `blocks` *(Since: 0.7.0)*; `init(indentation:lineWidth:prefixedUnits:blocks:)` |
| all errors (*Since: Unreleased*) | `static GesDocumentValidation GesDocument.Validate(string text)`; `sealed class GesDocumentValidation` with `Diagnostics` and `HasErrors` | `static func GesDocument.validate(_:)`; `struct GesDocumentValidation` with `diagnostics` and `hasErrors` |
| reading error | `GesDocumentException` with `Code`, `Line`, `Column`, `LimitName`, `Limit`, `Path` | `GesDocumentError` with `code`, `line`, `column`, `limitName`, `limit`, `path`, `message` |
| single-value printer | `string GesValue.Format(GesDocumentFormat? format = null)` | `GesValue.formatted(_:) throws -> String` |

Building a document validates the root and schema as owned by the document
specification; C# throws `ArgumentException` and Swift `GesApiError.invalidArgument`.
A schema reference validates its name the same way. Reading throws only the
document error, whose `Code` is one of the stable `document.*` codes; C# also
rejects a null text and unpaired surrogates like `ParseLiteral`. `Blocks` (default off) applies only where a schema
directs printing (`GesSchemaDocument.Print`, store printing, `PrintStores`, generated `ToDocument` and typed store
`Print`): records of schemas with a [block form](Schemas.md#block-forms) are written as blocks wherever they read back as
the same records; `GesDocument.Print` and value formatting ignore it. `Path` (Swift `path`) is empty for a reading error and names the field of a schema check or model error, as
`GesSchemaDocument` reports them. Printing never
fails: documents cannot contain values without literal text. The single-value
printer rejects the same values as the document constructor: External values,
Dice rolls below 1 and Records whose type name is not a `TypeName`. Indentation is
limited to `MaximumIndentation`/`maximumIndentation` (100). C# layout options reject
an indentation outside 0 to 100 and a line width below 1; Swift prints such values
clamped to that range. Equality compares the root values and schema references.

#### Stores

> **Since: 0.7.0**

A [store](Documents.md#the-store-model) is one read API whatever its source: it is read from named roots through
a host-provided file source, or from root handles through a versioned source; Runtime does no file I/O.

| Concept | C# | Swift |
| --- | --- | --- |
| root | `sealed record GesStoreRoot(string Name, string Path)` | `struct GesStoreRoot` with `init(name:path:)` |
| files | `interface IGesStoreFiles` with `string? Read(string root, string path)` | `protocol GesStoreFiles` with `read(root:path:) -> String?` |
| read | `static GesStore GesStore.Read(GesHandleType type, IReadOnlyList<GesStoreRoot> roots, IGesStoreFiles files, IReadOnlyList<GesStore>? dependencies = null, GesDocumentLimits? limits = null)` | `static func GesStore.read(_:roots:files:dependencies:limits:) throws`, throwing `GesStoreError` |
| read several types | `static IReadOnlyList<GesStore> GesStore.Read(IReadOnlyList<GesHandleType> types, IReadOnlyList<GesStoreRoot> roots, IGesStoreFiles files, IReadOnlyList<GesStore>? dependencies = null, GesDocumentLimits? limits = null)` | `static func GesStore.read(_ types: [GesHandleType], roots:files:dependencies:limits:) throws -> [GesStore]` |
| source root | `sealed record GesStoreSourceRoot(GesHandle Handle, string Path)` | `struct GesStoreSourceRoot` with `init(handle:path:)` |
| source file | `readonly struct GesStoreFile` with `GesStoreFile(string? text, GesValue version = default)`, `Text`, `Version`, `static Missing` | `struct GesStoreFile` with `init(text:version:)`, `text`, `version`, `static missing` |
| source | `interface IGesStoreSource` with `GesStoreFile Read(GesHandle root, string path)` | `protocol GesStoreSource` with `read(root:path:) throws -> GesStoreFile` |
| read from handles | `static GesStore GesStore.Read(GesHandleType type, IReadOnlyList<GesStoreSourceRoot> roots, IGesStoreSource source, IReadOnlyList<GesStore>? dependencies = null, GesDocumentLimits? limits = null)` | `static func GesStore.read(_:roots:source:dependencies:limits:) throws` |
| read several types from handles | `static IReadOnlyList<GesStore> GesStore.Read(IReadOnlyList<GesHandleType> types, IReadOnlyList<GesStoreSourceRoot> roots, IGesStoreSource source, IReadOnlyList<GesStore>? dependencies = null, GesDocumentLimits? limits = null)` | `static func GesStore.read(_ types: [GesHandleType], roots:source:dependencies:limits:) throws -> [GesStore]` |
| read a state document *(Since: 0.7.0)* | `static GesValue GesStore.ReadState(GesHandleType type, string text, IReadOnlyList<GesStore>? stores = null, GesDocumentLimits? limits = null)` | `static func GesStore.readState(_ type: GesHandleType, text: String, stores: [GesStore] = [], limits: GesDocumentLimits = .default) throws -> GesValue` |
| store | `sealed class GesStore : IGesHandleResolver` with `Type`, `Sources`, `Entries`, `this[id]`, `Module(name)`, `Index(projection)`, `Contains(handle)` | `final class GesStore: GesHandleResolver` with `type`, `sources`, `entries`, `subscript(_:)`, `module(_:)`, `index(_:)`, `contains(_:)` |
| create *(Since: 0.7.0)* | `static GesStore GesStore.Create(GesHandleType type, IEnumerable<(GesHandle Handle, GesValue State)> entries)` | `convenience init(_ type: GesHandleType, entries: [(handle: GesHandle, state: GesValue)]) throws` |
| print *(Since: 0.7.0)* | `string Print(GesDocumentFormat? format = null)` | `func text(format: GesDocumentFormat = .init()) throws -> String` |
| print several types *(Since: 0.7.0)* | `static string GesStore.Print(IReadOnlyList<GesStore> stores, GesDocumentFormat? format = null)` | `static func GesStore.text(_ stores: [GesStore], format: GesDocumentFormat = .init()) throws -> String` |
| limits *(Since: Unreleased)* | `sealed class GesDocumentLimits` with `MaxInputScalars`, `MaxItems` (`int`, `init`), `static Default` and `static Stores` | `struct GesDocumentLimits: Hashable, Sendable` with `init(maxInputScalars:maxItems:)`, `maxInputScalars`, `maxItems`, `static default` and `static stores` |
| measure a document *(Since: Unreleased)* | `GesDocumentUsage GesDocumentLimits.Measure(string text)` | `func GesDocumentLimits.measure(_ text: String) throws(GesDocumentError) -> GesDocumentUsage` |
| usage *(Since: Unreleased)* | `sealed class GesDocumentUsage` with `InputScalars`, `Items`, `Percent` (`int`) and `Limits` | `struct GesDocumentUsage: Hashable, Sendable` with `inputScalars`, `items`, `percent` and `limits` |
| entry | `sealed class GesStoreEntry` with `Id`, `Handle`, `Value`, `Origin` | `struct GesStoreEntry` with `id`, `handle`, `value`, `origin` |
| error | `GesStoreException` with `Diagnostics` and a constant per `store.*` code | `GesStoreError` with `diagnostics` and a static constant per code |
| diagnostic | `sealed class GesStoreDiagnostic` with `Code`, `Message`, `Location`, `FieldPath`, `Other`, `Suggestion` | `struct GesStoreDiagnostic` with `code`, `message`, `location`, `fieldPath`, `other`, `suggestion` |

Every read type must have a state; the types of one read must be distinct and at least one,
root names must be unique and dependencies must have distinct types other than the read types; otherwise C# throws
`ArgumentException` and Swift `GesApiError.invalidArgument`. A read of several types
returns one store per type in the given order and reads only the [requested types](Documents.md#reading-a-store);
a one-type overload reads exactly that type. A dependency is a store
read before; its entries are the targets of handles and pinned references of its type.
*Since: Unreleased —* the optional `limits` bound each file and each state document on its own; without them the
[limits of every document](Documents.md#limits) hold. A new `GesDocumentLimits` starts with these, 0 or less is no limit, and
`Stores` are the [defaults of a host](HostRuntime.md#store-document-limits). `Print` (Swift `text`) checks no limits.
`Measure` [counts exactly](HostRuntime.md#store-document-limits) how much of the limits a text uses, `Percent` that of the closer one
rounded up; it throws `GesDocumentException` (Swift `GesDocumentError`) for a text that is no readable document.
A file source returns null (Swift nil) for a file it does not have. `Origin` is a
`GesSourceLocation` whose module name is the root name and whose source name is the
root-relative path. Entries and module lists are sorted by id in [scalar order](Semantics/Determinism.md#text-order); an
unknown id yields null (Swift nil), an unknown module an empty list. `Index(projection)` returns the handles of all
entries in id order, through a [filtered projection](Schemas.md#filtered-projections) only those whose state passes its rule, each carrying the projection and its version; a projection of another state schema throws
`ArgumentException` (Swift `GesApiError.invalidArgument`).

*Since: 0.7.0* — creating and printing. `Create` builds a store from handles and states as
[Documents](Documents.md#creating-and-printing-stores) describes, without files and without a host; `Print` (Swift `text`)
prints one store or the stores of several types as one store document, the text a host owning the same entries prints
with `PrintStores`. A type without a state or an internal type, a handle that does not fit the type or carries a
projection or ref, an identity given twice and a state that does not fit the state schema throw `ArgumentException`
(Swift `GesApiError.invalidArgument`), as do two printed stores of one type and a network cache among several printed
stores; printing one network cache throws `InvalidOperationException` (Swift `GesApiError.invalidOperation`). For
example, a server that keeps entries in a database prints them with
`GesStore.Create(type, rows).Print()` (Swift `try GesStore(type, entries: rows).text()`).

*Since: 0.7.0* — reading from handles. The source overload reads every root as
[Documents](Documents.md#reading-from-handles) describes: it asks the source for each file by the root
handle and the file's root-relative path. A root handle names its source logically, carries no part and may
carry a version or a ref; root handles must be distinct; otherwise C# throws `ArgumentException` and Swift
`GesApiError.invalidArgument`. A root without a version is asked as given until its first answer, afterwards
with that answer's version. Store errors throw `GesStoreException` (Swift `GesStoreError`); an answer with an
invalid version, and a version that changes within a root, throw `GesHandleException` (Swift `GesHandleError`)
with `runtime.handleResolveFailed` or `runtime.handleVersionMismatch`; errors the source throws propagate
unchanged. `Sources` holds the root handles with the version each was read at.


### Schemas

> **Since: 0.5.0**

GES schemas ([Schemas](Schemas.md)) use neither `GesValue` nor the VM apart from the value path, and
report their own error types. Two modules hold them, both in the C# namespace `GameEventScript.Api`:

- Syntax holds the [linked set](Syntax.md#schema-sets): `GesSchemaSource`, `GesSchemaSet`, `GesSchema` and the parts that
  describe it, `GesSchemaParameters`, `GesBoundSchema`, `GesSchemaField`, the declarations of extensions, external types and
  sets of imports with `GesExtensionReference` and `GesExternalTypeConstructorReference`, `GesHandleType` and
  `GesHandleKey`, `GesNetwork` with its parts and `GesBoundNetwork`, and `GesSchemaException` (Swift `GesSchemaError`, with
  `GesApiError` and `GesMessageError`).
- Runtime holds what works on bytes, values and registries: every other type of this section.

*Since: Unreleased* — the split. An application that refers to Runtime uses all of them
without naming Syntax: the C# package brings its assembly along, and Swift Runtime re-exports the types. The operations
of a linked type that need a value or a registry are extension methods of Runtime in C#, called as before:
`CheckDocument` of `GesSchemaSet` and `GesSchema` (`GesSchemaDocuments`), `CheckExtensions` and `CheckExternalTypes`
(`GesRegistryChecks`), and `Takes`, `CreateHandle` and `IdValue` of handle keys and types (`GesHandleTypeValues`). In Swift
they are members in extensions of Runtime.

| Concept | C# | Swift |
| --- | --- | --- |
| source | `readonly struct GesSchemaSource(string name, string text)` | `struct GesSchemaSource` with `init(name:text:)` |
| schema set | `sealed class GesSchemaSet` with `static Parse(params GesSchemaSource[])`, `static Parse(string)` | `final class GesSchemaSet` with `init(sources:) throws`, `init(parsing:) throws` |
| further sources *(Since: Unreleased)* | `static Extend(GesSchemaSet baseSet, params GesSchemaSource[])`, a new set over the sources of `baseSet` and the given ones ([building on a set](Schemas.md#building-on-a-set)) | `init(extending:sources:) throws` |
| declarations | `Schemas`, `Schema(name)` (a name written `Name`, `:Name` or `Name()`, [roots](Schemas.md#declarations)) | `schemas`, `schema(_:)` |
| modules *(Since: Unreleased)* | `Modules`, the distinct names in order of appearance, and `Module` of `GesSchema`, `GesHandleType`, `GesNetwork`, `GesExtensionDeclaration` and `GesExternalDeclaration`, empty without one ([schema modules](Schemas.md#schema-modules)) | `modules`, `module` |
| extensions *(Since: Unreleased)* | `Extensions`, a list of `sealed class GesExtensionDeclaration` with `Namespace`, `Name`, `IsPredicate`, `Arguments` (`GesSchemaFieldInfo`), `Result` (`GesSchemaType`), `IsResultOptional`, `Reference` (`GesExtensionReference`), what the [`extension` blocks](Schemas.md#extensions) declare | `extensions`, an array of `final class GesExtensionDeclaration` with `namespace`, `name`, `isPredicate`, `arguments`, `result`, `isResultOptional`, `reference` |
| external types *(Since: Unreleased)* | `ExternalTypes`, a list of `sealed class GesExternalDeclaration` with `Module`, `Name`, `Fields` (`GesSchemaFieldInfo`) and `Constructors`, each a `sealed class GesExternalConstructorDeclaration` with `Arguments` (`GesSchemaFieldInfo`) and `Reference` (`GesExternalTypeConstructorReference`), what the [`external` blocks](Schemas.md#external-types) declare; `HasFreeUnit` and `ExternalType` of `GesSchemaType` | `externalTypes`, an array of `final class GesExternalDeclaration` with `module`, `name`, `fields`, `constructors` (`final class GesExternalConstructorDeclaration` with `arguments`, `reference`); `hasFreeUnit`, `externalType` |
| sets of imports *(Since: Unreleased)* | `ImportSets`, a list of `sealed class GesImportSet` with `Module`, `Name`, `Imports` and `Open` (lists of texts), what the [`imports` blocks](Schemas.md#sets-of-imports) declare; `CheckImportSets()`, a list of `GesDiagnostic`, the [errors in what they name](Schemas.md#check-of-sets-of-imports) | `importSets`, an array of `final class GesImportSet` with `module`, `name`, `imports`, `open`; `checkImportSets()` |
| registry check *(Since: Unreleased)* | `CheckExtensions(registry, params namespaces)`, `GesExtensionIssue`, `GesExtensionIssueKind`; `CheckExternalTypes(registry, params types)`, `GesExternalTypeIssue`, `GesExternalTypeIssueKind` ([registry check](#registry-check)) | `checkExtensions(_:namespaces:)`, `GesExtensionIssue`, `GesExtensionIssueKind`; `checkExternalTypes(_:types:)`, `GesExternalTypeIssue`, `GesExternalTypeIssueKind` |
| document check by header | `CheckDocument(text, parameters)` | `checkDocument(_:parameters:)` |
| [all errors](Documents.md#all-errors) of a document by header (*Since: Unreleased*) | `ValidateDocument(text, parameters)`, a `GesDocumentValidation` | `validateDocument(_:parameters:)` |
| document read as a model reads it | `sealed class GesSchemaDocument` with `static Read(schemas, text, params expected)`, `Schema`, `Value`, `Locate(GesWireException)` and the constant `SchemaMismatch` | `struct GesSchemaDocument` with `init(_:schemas:expected:) throws(GesDocumentError)`, `schema`, `value`, `error(for:)` and the constant `schemaMismatch` |
| document printed as a model prints it | `static string GesSchemaDocument.Print(schemas, record, GesDocumentFormat? format = null)` | `static func GesSchemaDocument.text(_:schemas:format:) throws(GesApiError) -> String` |
| description | `sealed class GesSchema` with `Name`, `Kind`, `WireGroup`, `ModelGroup`, `IsAbstract`, `IsOpen` and `ExtensionHash` ([added fields](Schemas.md#added-fields), *Since: Unreleased*), `PackedWidth`, `PackedBits`, `Source`, `Takes`, `Hash`, `CanonicalForm`, `Parameters`, `Fields`, `ComputedFields`, `Constants`, `Tags`, `Members`, `Bind(parameters)`, `BindReached(parameters)` (binds a type that a root reaches without checking the anchors only an enclosing record holds, as generated code does; [dependent fields](Schemas.md#dependent-fields), *Since: 0.7.0*), `CheckDocument(text, parameters)` | `final class GesSchema` with `name`, `kind`, `wireGroup`, `modelGroup`, `isAbstract`, `isOpen`, `extensionHash`, `packedWidth`, `packedBits`, `source`, `takes`, `hash`, `canonicalForm`, `parameters`, `fields`, `computedFields`, `constants`, `tags`, `members`, `bind(parameters:)`, `bindReached(parameters:)`, `checkDocument(_:parameters:)` |
| description parts | `enum GesSchemaKind`, `GesSchemaTypeKind`, `GesSchemaDefaultKind` (`Number`, `Boolean`, `Tag`, `Field`, `Record`, `Empty` and `Text`, a text literal whose text `GesSchemaDefaultInfo.Name` holds; *Since: 0.7.0 — `Text`*), `GesSchemaTypeBound`, `GesSchemaAnchorKind`, `GesSchemaBlockPart` (`None`, `Word`, `Value`, `Body`; *Since: 0.7.0*); `sealed class GesSchemaParameterInfo`, `GesSchemaConstantInfo` (a `let` with `Name`, `Kind`, `Unit`, `IsInteger` and `Value`), `GesSchemaFieldInfo` (with `Default`, `Block`, the field's [block marker](Schemas.md#block-forms), and `AddedBy`, the `GesSourceLocation` of the block that [adds](Schemas.md#added-fields) it or null, *Since: Unreleased*), `GesSchemaDefaultInfo` (a field's `default` with `Kind`, `Number`, `Boolean`, `Name` and `Entries`, the fields of a record literal), `GesSchemaDefaultEntryInfo` (with `Name` and `Value`), `GesSchemaTakeInfo` (a `with` with `Schema`, `IsAllOptional`, `Without` and `IsUnchanged`), `GesSchemaComputedFieldInfo` (a field written `computed by` with `Name`, `Kind`, `Unit`, `IsInteger` (written [`integer`](Schemas.md#computed-integers), *Since: 0.7.0*), `IsOptional` and `Expression`, the prefix form of the canonical form), `GesSchemaType` (with `TagSet`, the name of a declared tag set, `Union`, the name of a named union the type stands for alone or empty, `Named`, the name of the named type of one alternative it was written as or empty, `Label`, the label of a union alternative, `Depth`, the depth of a recursive List or 0, `IsExact`, true for a fixed List `exactly n`, `IsUntrimmed`, true for a Text written [`untrimmed`](Schemas.md#untrimmed-text) (*Since: 0.7.0*), `DurationForm`, the `GesSchemaDurationForm` (`Full`, `Exact` or `Calendar`) of a [Duration](Schemas.md#date-and-time) (*Since: 0.7.0*), and `Projection`, the projection of a handle written `@Name(:P)` or null, and `Within`, the filtered projection of a [handle written `@Name in :P`](Schemas.md#restricted-handles) or null (*Since: 0.7.0 — `Within`*); for [dependent fields](Schemas.md#dependent-fields) `Bound`, the kind of type a `:Type` holds (`Any`, `Handle`, `Schema` or `Named`), `BoundType`, the named type of `:Type of :Name` or empty, `AnchorKind` and `Anchor`, the field a constraint names, `AnchorList`, the List `l` of `name in h.l` and `covering h.l by …` or empty (*Since: 0.7.0 — `AnchorList`*), `Roots`, `IsRelative`, `RelativeTo` and `RelativeToEnclosing`), `GesSchemaAxisInfo`; `readonly struct GesSchemaBound` with `ToDouble()` | `enum GesSchemaKind`, `GesSchemaTypeKind`, `GesSchemaDefaultKind` (with `.text`, whose text `name` holds), `GesSchemaTypeBound`, `GesSchemaAnchorKind`, `GesSchemaBlockPart` (`.none`, `.word`, `.value`, `.body`); `struct GesSchemaParameterInfo`, `GesSchemaConstantInfo` (with `name`, `kind`, `unit`, `isInteger` and `value`), `GesSchemaFieldInfo` (with `defaultValue` and `block`), `GesSchemaDefaultInfo` (with `kind`, `number`, `boolean`, `name` and `entries`), `GesSchemaDefaultEntryInfo` (with `name` and `value`), `GesSchemaTakeInfo` (with `schema`, `isAllOptional`, `without` and `isUnchanged`), `GesSchemaComputedFieldInfo` (with `name`, `kind`, `unit`, `isInteger`, `isOptional` and `expression`), `GesSchemaType` (with `tagSet`, `union`, `named`, `label`, `depth`, `isExact`, `durationForm` (`GesSchemaDurationForm` `.full`, `.exact`, `.calendar`), `projection`, `within`, `bound`, `boundType`, `anchorKind`, `anchor`, `anchorList`, `roots`, `isRelative`, `relativeTo` and `relativeToEnclosing`), `GesSchemaAxisInfo`, `GesSchemaBound` with `doubleValue` |
| parameters | `sealed class GesSchemaParameters` with `With(name, literal)`, `With(name, long, unit)`, `With(name, double, unit)` | `final class GesSchemaParameters` with `with(_:literal:)`, `with(_:_:unit:)` |
| bound schema | `sealed class GesBoundSchema` with `Schema`, `Name`, `MaxByteCount`, `Hash`, `BindingHash`, `HasKey`, `Field(path)`, `Member(name)`, `MemberIndex(name)` | `final class GesBoundSchema` with `schema`, `name`, `maxByteCount`, `hash`, `bindingHash`, `hasKey`, `field(_:)`, `member(_:)`, `memberIndex(_:)` |
| field handle | `readonly struct GesSchemaField` with `Path` | `struct GesSchemaField` with `path` |
| writer | `ref struct GesSchemaWriter(schema, Span<byte>)`: `SelectMember`, `SelectAlternative`, `WriteBoolean`, `WriteInteger`, `WriteNumber`, `WriteIndex`, `WriteTag`, `WriteFlags`, `WriteText`, `WriteBytes`, `BeginList`, `BeginNested`, `WriteAbsent`, `Finish` | `struct GesSchemaWriter(_:into:)` over an `UnsafeMutableRawBufferPointer`, with the same operations |
| reader | `ref struct GesSchemaReader(schema, ReadOnlySpan<byte>, byteLimit)`: `ReadMember`, `ReadAlternative`, `ReadKey`, `ReadPresence`, `ReadBoolean`, `ReadInteger`, `ReadNumber`, `ReadIndex`, `ReadTag`, `ReadFlags`, `ReadText`, `ReadBytes`, `BeginList`, `BeginNested`, `Finish` | `struct GesSchemaReader(_:data:byteLimit:)` over an `UnsafeRawBufferPointer`, with the same operations |
| dump | `static GesSchemaDump.Read(schema, data)` returning `GesSchemaDumpResult` with `Text`, `IsValid` | `GesSchemaDump.read(_:data:)` returning `GesSchemaDumpResult` with `text`, `isValid` |
| source and binding error | `GesSchemaException` with `Code`, `SourceName`, `Line`, `Column` and `Other`, the `GesSourceLocation` of the other declaration of a conflict or null, which describe the first error, and `Diagnostics`, all of them (*Since: Unreleased — `Diagnostics`*) | `GesSchemaError` with `code`, `sourceName`, `line`, `column`, `message`, `other`, an optional `GesSourceLocation`, and `diagnostics` |
| source validation (*Since: Unreleased*) | `static GesSchemaValidation GesSchemaSet.Validate(params GesSchemaSource[] sources)`, `Validate(GesSchemaSet baseSet, params GesSchemaSource[] sources)`; `sealed class GesSchemaValidation` with `Diagnostics`, `HasErrors` and `Schemas`, null exactly with an error; [highlighting](SyntaxHighlighting.md#findings-of-a-validation) shows it in a source | `static func GesSchemaSet.validate(sources:)`, `validate(extending:sources:)`; `struct GesSchemaValidation` with `diagnostics`, `hasErrors` and the optional `schemas` |
| wire error | `GesWireException(code, path)` and `GesWireException(code, path, detail)` with `Code`, `Path`, `Detail` (informative, empty unless a code gives one, such as `deeper than depth 3` for `wire.tooDeep`) and a public constant per `wire.*` code | `GesWireError(code:path:)` and `GesWireError(code:path:detail:)` with `code`, `path`, `detail` and a static constant per code |
| bit writer | `ref struct GesBitWriter(Span<byte>)`, `GesBitWriter.Counting()`: `BitPosition`, `RequiredByteCount`, `Write(value, width)`, `WriteBytes`, `SetBit`, `Rewind`, `Finish` | `struct GesBitWriter(into:)`, `GesBitWriter.counting()`: `bitPosition`, `requiredByteCount`, `write(_:width:)`, `writeBytes(_:)` over a raw buffer or a `[UInt8]`, `setBit(_:)`, `rewind(to:)`, `finish()` |
| bit reader | `ref struct GesBitReader(ReadOnlySpan<byte>, byteLimit)`: `BitPosition`, `RemainingBits`, `Read(width, path)`, `ReadBytes`, `Require`, `Seek`, `Finish` | `struct GesBitReader(data:byteLimit:)`: `bitPosition`, `remainingBits`, `read(_:path:)`, `readBytes(into:path:)`, `readBytes(_:into:path:)` into a `[UInt8]` that keeps its capacity, `require(_:path:)`, `seek(to:)`, `finish()` |
| wire rules | `static class GesWireRules`: `IsValidUtf8`, `IsTagName`, `QuantizedIndex`, `WrappedQuantizedIndex`, `QuantizedValue`, `WrappedIndex`, `WriteDeltaRange`, `ReadDeltaRange`, `WriteText`, `ReadText` | `enum GesWireRules`: `isValidUTF8(_:)`, `isTagName(_:)`, `quantizedIndex(_:lowerValue:upperValue:tenPower:numerator:lower:path:)`, `wrappedQuantizedIndex(_:tenPower:numerator:lower:period:path:)`, `quantizedValue(_:lower:numerator:tenPower:)`, `wrappedIndex(_:lower:period:)`, `writeDeltaRange(_:index:held:maxIndex:wrapping:deltaRange:deltaWidth:width:)`, `readDeltaRange(_:held:maxIndex:wrapping:deltaRange:deltaWidth:width:path:)`, `writeText(_:_:width:maxCount:path:)`, `readText(_:width:maxCount:current:path:)` |
| deltas | `static GesSchemaDelta.Encode(schema, record, baseline, buffer)`, `Decode(schema, delta, baseline, buffer, byteLimit)` returning `GesSchemaDeltaDecoded` with `ByteCount`, `DeltaByteCount` | `GesSchemaDelta.encode(_:record:baseline:into:)`, `decode(_:delta:baseline:into:byteLimit:)` returning `GesSchemaDeltaDecoded` with `byteCount`, `deltaByteCount` |
| value path (Runtime) | `static GesSchemaValues.Encode`, `Decode` returning `GesSchemaDecoded`, `ReadKey`, each `Encode` and `Decode` also with a baseline value, and the [lenient read](Schemas.md#lenient-read) `CompleteMessage(schema, message)` for a `GesSchema` or a `GesBoundSchema`; `TrimText(text)` returning a Text without the [white space at both ends](Schemas.md#untrimmed-text), the same instance when there is none (*Since: 0.7.0*) | `GesSchemaValues.encode`, `decode` returning `GesSchemaDecoded`, `readKey`, each `encode` and `decode` also with `baseline:`, and `completeMessage(_:_:)` for both; `trimText(_:)` |
| message check (Runtime, *Since: Unreleased*) | `static IReadOnlyList<GesSchemaIssue> GesSchemaValues.CheckMessage(GesSchema schema, GameEventScriptMessage message, GesSchemaParameters? parameters = null)`, every issue of a message as it was sent ([message check](Schemas.md#message-check)); `readonly struct GesSchemaIssue` with `Code`, `Place`, `Path` and `Detail`; `ArgumentException` for a schema that is no message, `GesSchemaException` for a parameter value of another kind or unit | `static func GesSchemaValues.checkMessage(_ schema: GesSchema, _ message: GameEventScriptMessage, parameters: GesSchemaParameters? = nil) throws -> [GesSchemaIssue]`; `struct GesSchemaIssue` with `code`, `place`, `path` and `detail`; `GesWireError` with `wire.typeMismatch` for a schema that is no message, `GesSchemaError` for a parameter value |
| dump | `static GesSchemaDump.Read(schema, data)`, also with a baseline record | `GesSchemaDump.read(_:data:)`, also with `baseline:` |

`GesSchemaDocument` reads a document as [generated models](Schemas.md#model-documents) do: its header must name one of the
expected schemas, or the error is `document.schemaMismatch` at line 1, column 1, naming both; so is an expected name that
names no concrete `schema` of the set, such as an abstract schema or a message; the document is then checked
against that schema, whose error carries its `document.*` code, position and field path. `Value` is the Record of the
document's entries, with a Box, Poly or Disc written as their corners, points or centre and radius turned into the geometry
library's values.
*Since: Unreleased.* When the schema reaches an [open one](Schemas.md#added-fields), `Value` is the Record a
[store](#stores) would keep: nested values are Records of their schemas with defaults and computed fields, so what a model keeps of
[added fields](Schemas.md#models-of-open-schemas) is complete.
`Locate` places a `GesWireException` of converting it into a model at the deepest entry its path names, a List for an
element, and keeps its code and path.

*Since: 0.7.0 —* `Print` (Swift `text(_:schemas:format:)`) is its counterpart, which generated models use to print
their documents: it writes a Record of a concrete schema of the set with the header `:Schema(:Name)` of its type name and
its entries in Record order in the [recommended layout](Documents.md#recommended-layout) of a checked document, nested
records as Maps and the values the schema reads by name bare, as `ges document format --blocks` writes them, and a Box,
Poly or Disc of the geometry library as the Map of its corners, the List of its points or the Map of its centre and radius,
which `Read` turns back into the same values. It takes the stored fields, as a model's `ToStoredValue` gives them, and
checks no constraint; computed fields, as `ToGesValue`, decoding or an internal store's state give them, are left out of
the Record and of every nested record whose schema it knows, since a document never writes them. A value that is no
Record of such a schema, a key that is no field name, a key its schema declares neither a stored nor a computed field
for, or a value without literal text other than geometry is `ArgumentException` (Swift `GesApiError.invalidArgument`).

`GesSyntaxLanguage` adds `Gess` (Swift `.gess`) for highlighting schema sources.

### Schema code generation

> **Since: 0.5.0**

The Generator package (C# `GameEventScript.Generator`, namespace `GameEventScript.Generator`; Swift product
`GameEventScriptGenerator`) computes the [generation layout](Schemas.md#generation-layout) and writes the
[generated code](Schemas.md#tools) that `ges schema layout` and `ges schema generate` print, so that build
integrations generate without the CLI. It depends on Syntax and Runtime only; neither Runtime nor Compiler
depends on it, so a game never ships it. It is synchronous, reads no files and returns the text.

| Concept | C# | Swift |
| --- | --- | --- |
| generator | `static class GesSchemaGenerator` with `Layout(set, roots, parameters)` and `Generate(set, roots, parameters, options)`, returning the text | `enum GesSchemaGenerator` with `layout(_:roots:parameters:)` and `generate(_:roots:parameters:options:)`, throwing and returning the text |
| roles | `WireRoots(set, group)`, `ModelRoots(set, group)` | `wireRoots(_:group:)`, `modelRoots(_:group:)` |
| models | `ModelLayout(set, roots)`, `GenerateModels(set, roots, options)` | `modelLayout(_:roots:)`, `generateModels(_:roots:options:)` |
| split files | `GenerateFiles(set, roots, parameters, options)`, `GenerateModelFiles(set, roots, options)`, returning `IReadOnlyList<GesGeneratedFile>` | `generateFiles(_:roots:parameters:options:)`, `generateModelFiles(_:roots:options:)`, returning `[GesGeneratedFile]` |
| generated file | `sealed class GesGeneratedFile` with `Path`, `Text` | `struct GesGeneratedFile` with `path`, `text` |
| options | `sealed class GesSchemaGenerateOptions` with `Language`, `Namespace`, `Access`, `Values`, `CheckedExclusivity`, `Documents`, `Stores`, `Split`, `Models`, `ExtendNamespace`, `SchemaSet`, `UseSchemaSet`, `Imports`, `MessageSuffix`, `UseModels` (a list of `GesSchemaUsedModels`) | `struct GesSchemaGenerateOptions` with `init(language:namespace:access:values:checkedExclusivity:documents:stores:split:models:extendNamespace:schemaSet:useSchemaSet:imports:messageSuffix:useModels:)` and the same properties |
| used models | `sealed class GesSchemaUsedModels(string @namespace, IReadOnlyList<string> roots)` with `Namespace` and `Roots` | `struct GesSchemaUsedModels` with `init(namespace:roots:)`, `namespace` and `roots` |
| split | `enum GesSchemaSplit` with `None`, `Schema`, `File` | `enum GesSchemaSplit` with `none`, `schema`, `file` |
| target language | `enum GesSchemaLanguage` with `CSharp`, `Swift`, `TypeScript` (*Since: 0.7.0*) | `enum GesSchemaLanguage` with `csharp`, `swift`, `typescript` (*Since: 0.7.0*) |
| access | `enum GesSchemaAccess` with `Public`, `Internal` | `enum GesSchemaAccess` with `public`, `internal` |
| generation error | `GesGeneratorException` with `Code` | `GesGeneratorError` with `code`, `message` |
| warnings | `Warnings(set, roots, parameters, options)` returning `IReadOnlyList<GesGeneratorWarning>`; `sealed class GesGeneratorWarning` with `Code`, `Message` (*Since: 0.7.0*) | `warnings(_:roots:parameters:options:)` returning `[GesGeneratorWarning]`; `struct GesGeneratorWarning` with `code`, `message` (*Since: 0.7.0*) |

The roots are schema, message or message set names of the set; a repeated root counts once, and an empty
list fails with `generate.usage`. Errors of the sources, of binding and of parameters keep their `schema.*`
codes and types (`GesSchemaException`, `GesSchemaError`), so a root that names no declaration fails with
`schema.unknownName`; a request that cannot be generated fails with a `generate.*` code. The options default to C#, no namespace, public access, no value conversion and
unchecked exclusivity in Swift classes, as the CLI's defaults do. Equal inputs give identical text in every
port.

> **Since: 0.7.0** — TypeScript

`TypeScript` writes [TypeScript code](Schemas.md#typescript) for the ES modules `@gameeventscript/runtime` and
`@gameeventscript/network`; the C# and Swift generators write identical text. Its wire code takes no
value conversion, schema set, model, import or checked-exclusivity options, and its models no documents, stores,
schema sets or shared models; those fail with `generate.usage`.
`Warnings` lists what a wire generation with the same arguments succeeds with but supports only in part, in root order:
`generate.clientOwnedStore` for each network whose client owns stores when TypeScript is generated (see
[TypeScript networks](Schemas.md#typescript)). Generation itself never warns, and C# and Swift give no warnings.

> **Since: 0.7.0** — party values and visibility rules

The generated code of a network with [party values](Network.md#party-values) holds them in the nested type `Party`
(C# `readonly struct`, Swift `struct`, TypeScript interface `<Network>_Party`) with `ToGesValue()` (Swift `toGesValue()`)
for `SetParty`, and every typed C# and Swift end of such a network gets `SetParty(in Party)` or
`SetParty(int client, in Party)` (Swift `setParty(_:)`, `setParty(_:client:)`). Each owned type with a
[visibility rule](Network.md#visibility-rules) whose state record the generation holds gets the static
`Is<Type>Visible(state, handle, party)` (Swift and TypeScript `is<Type>Visible`), which answers as
`GesSchemaValues.IsVisible` does ([generated party values](Schemas.md#generated-party-values),
[generated visibility rules](Schemas.md#generated-visibility-rules)). Networks without them generate unchanged code.

> **Since: 0.5.0** — roles and models

`WireRoots` and `ModelRoots` list the [roots of a group](Schemas.md#roles) in declaration order, empty when it has none.
`ModelLayout` and `GenerateModels` write the [model layout](Schemas.md#model-layout) and the
[model types](Schemas.md#model-types) of schema roots and the [model sets](Schemas.md#model-message-sets) of message set
roots, where `Values` adds their plain values; any other root fails with `generate.usage`, and so do the wire-only options `CheckedExclusivity` and `Models`; `MessageSuffix` names the model messages as it names wire messages ([message type names](Schemas.md#message-type-names)); `Generate` rejects the model-only options
`Documents` and `Stores` with `generate.usage`. A reached type without a model type fails with `generate.unsupported`.
`Stores` (*Since: 0.7.0*) adds the [model stores](Schemas.md#model-stores) and includes `Documents`. With `Values`, a model's
`ToStoredValue()` (Swift `toStoredValue()`, *Since: 0.7.0*) gives its value without computed fields, which a store
resolver, `Commit` or `Put` takes as it is; `ToGesValue()` carries them ([handles](HostRuntime.md#handles)).
Message models and, with `Values`, schema models implement the Runtime's model protocols, so that libraries handle them
generically ([generic code](Schemas.md#generic-code-over-models), *Since: 0.7.0*).

> **Since: 0.7.0** — integer types

Generated Swift models hold an integer in an `Int` or an `Int64` by its declared range, so that the same code builds and
holds every value on 64-bit and 32-bit platforms (wasm32); the rule is owned by
[integer types](Schemas.md#integer-types). C# models and all wire code keep `long` and `Int64`.

> **Since: 0.5.0** — split files

`GenerateFiles` and `GenerateModelFiles` return the [split output](Schemas.md#split-output) of `Generate` and
`GenerateModels` as files, `Split` choosing one per declaration (`Schema`) or per schema source (`File`): each file's name
relative to the output directory and its text, ordered by name, with the manifest `.ges-generated.json` last. They write
nothing; the CLI owns the directory. `Split` stays `None` for `Generate` and `GenerateModels`, and the file methods need
`Schema` or `File`; otherwise they fail with `generate.usage`. File names that differ only in ASCII case fail with
`generate.nameCollision`.

## Network

> **Since: 0.6.0**

Syntax binds the `network` declarations of a schema set ([GES network](Network.md#declaration)). The Network
package (C# `GameEventScript.Network`, netstandard2.1; Swift product `GameEventScriptNetwork`) holds the session
state machine. It depends on Runtime and Syntax only, is synchronous and opens no socket, starts no thread and reads no clock.
The optional Sockets package (C# `GameEventScript.Network.Sockets`, .NET 8; Swift product
`GameEventScriptNetworkSockets` over SwiftNIO) carries a connection over TCP, WebSocket or UDP; only it is asynchronous.

| Concept | C# | Swift |
| --- | --- | --- |
| declaration | `GesSchemaSet.Network(name)` returning `sealed class GesNetwork` with `Name`, `Routes`, `Owners`, `Subscriptions` (the `GesNetworkSubscription`s of the `subscribes` routes, *Since: 0.7.0*), `TrimsText` (whether it says [`trim text from client`](Network.md#trimmed-text), *Since: 0.7.0*), `Bind(parameters)` | `network(_:)` (throwing) returning `final class GesNetwork` with `name`, `routes`, `owners`, `subscriptions`, `trimsText`, `bind(parameters:)` |
| subscription *(Since: 0.7.0)* | `sealed class GesNetworkSubscription` with `Side` (the subscribing side), `Handle` (`GesHandleType`), `Projection` (`GesSchema?`, the subscribed view, null for the full state) | `final class GesNetworkSubscription` with `side`, `handle`, `projection` |
| owner, one per [view](Network.md#owns-blocks) *(Since: 0.7.0)* | `sealed class GesNetworkOwner` with `Side`, `Handle` (`GesHandleType`), `Projection` (`GesSchema?`, the projection the other side reads), `SendsState`, `AcceptsChanges` (the route accepts change requests from the other side) | `final class GesNetworkOwner` with `side`, `handle`, `projection` (`GesSchema?`), `sendsState`, `acceptsChanges` |
| route | `sealed class GesNetworkRoute` with `Index`, `Channel`, `Side`, `Verb`, `Root`, `DeliveryClass`, `RateMicroseconds` | `final class GesNetworkRoute` with the same properties in lower camel case |
| route enums | `GesNetworkSide`, `GesNetworkVerb`, `GesNetworkClass` | the same enums |
| bound network | `sealed class GesBoundNetwork` with `Network`, `Roots`, `Stores`, `FindStore(typeName)` and `FindStore(typeName, viewName)` ([choosing a view](Network.md#choosing-a-view)), `CanonicalForm`, `Hash` | `final class GesBoundNetwork` with `network`, `roots`, `stores`, `findStore(_:)`, `findStore(_:_:)`, `canonicalForm`, `hash` |
| store *(Since: 0.7.0)* | `sealed class GesNetworkStore` with `Index`, `Channel`, `Type` (`GesHandleType`), `Side` (the owner), `Projection` (`GesSchema?`, null for the full state), `View` (`GesSchema`, the state or projection that travels), `BoundView`, `SendsState`, `AcceptsChanges`, `Subscribed` (the other side subscribes to the whole store with a `subscribes` route) | `final class GesNetworkStore` with the same properties in lower camel case |
| connection | `sealed class GesNetworkConnection` with `CreateClient(network, token, now, options)`, `CreateServer(network, now, options)` | `final class GesNetworkConnection` with `makeClient(network:token:now:options:)`, `makeServer(network:now:options:)` |
| driving | `Receive(data, now)`, `Advance(now)`, `Transmit(buffer)`, `NextDeadline`, `TransportClosed()` | `receive(_:now:)`, `advance(_:)`, `transmit(into:)`, `nextDeadline`, `transportClosed()` |
| session control | `Send(route, payload)`, `Publish(route, payload)`, `Accept()`, `Refuse(detail)`, `Close(detail)`, `NextEvent()` | `send(route:payload:)`, `publish(route:payload:)`, `accept()`, `refuse(_:)`, `close(_:)`, `nextEvent()` |
| topics | server `Subscribe(route)`, `Unsubscribe(route)` | `subscribe(route:)`, `unsubscribe(route:)` (throwing) |
| transfers | `LastTransferId`, `Cancel(route, transferId, code)` with optional code returning `bool` | `lastTransferId`, `cancel(route:transferId:code:)` (throwing) with defaulted code returning `Bool` |
| state | `State`, `Security`, `IsClient`, `Transport`, `MaxPacketBytes`, `Now`, `RoundTripMicroseconds`, `PendingReceiveBytes`, `QueuedSendBytes`, `CanReceive`, `UsesInsecureTestKeys`, settable `SendBudgetBytesPerSecond` | the same properties; `setSendBudgetBytesPerSecond(_:)` |
| event | `readonly ref struct GesNetworkEvent` with `Kind`, `Route`, `Payload` (span), `Code`, `Detail`, `Cause`, `ByPeer`, `TransferId`, `Bytes`, `Total` | `struct GesNetworkEvent` with `kind`, `route`, `payload` (borrowed `UnsafeRawBufferPointer`), `code`, `detail`, `cause`, `byPeer`, `transferId`, `bytes`, `total` |
| enums | `GesNetworkEventKind`, `GesNetworkState`, `GesNetworkTransport`, `GesNetworkSendStatus` | the same enums |
| options | `sealed class GesNetworkOptions` with settable limits and timings, including the byte limits `MaxPendingReceiveBytes`, `MaxSendQueueBytes`, `MaxBaselineBytes` and `MaxTransferBytes` as `long?`, unset by default ([derived](Network.md#limits)), `DeflateTransfers`, `ClientSecurity`, `ServerSecurity` (both unset by default) and `InsecureTestKeySeed`; presets `InProcess()`, `Message(security)`, `Stream(security)`, `Datagram(security)` with a client or server security | `struct GesNetworkOptions` with the same properties in lower camel case; the byte limits are `Int64?`; presets `inProcess()`, `message(client:)`, `message(server:)`, `stream(client:)`, `stream(server:)`, `datagram(client:)`, `datagram(server:)` |
| security | `sealed class GesNetworkClientSecurity` with `None`, `Development`, `Pinned(serverPublicKey)`, `Level`, `ServerPublicKey` (span); `sealed class GesNetworkServerSecurity` with `None`, `Key(key)`, `ServerKey` | `struct GesNetworkClientSecurity` with `unencrypted`, `development`, `pinned(_:)` (throwing), `level`, `serverPublicKey`; `struct GesNetworkServerSecurity` with `unencrypted`, `key(_:)`, `serverKey` |
| encryption | `sealed class GesNetworkKey` with `Generate()`, `FromPrivateKey(privateKey)`, `PublicKey` (span), `CopyPrivateKey(destination)`; `enum GesNetworkSecurity` with `None`, `Encrypted`, `Verified` | `struct GesNetworkKey` with `generate()`, `init(privateKey:)` (throwing), `publicKey`, `copyPrivateKey(into:)` (throwing); `enum GesNetworkSecurity` with `none`, `encrypted`, `verified` |
| codes | `static class GesNetworkCodes` with `const string` members | `enum GesNetworkCodes` with `static let` members |
| stores *(Since: 0.7.0)* | owner `Own(type, resolver, party)` with optional party, once per type for all its [views](Network.md#owns-blocks); receiver `Fetch(type, module, projection)` and `Resolve(handles, projection)` returning `GesNetworkSendStatus`, `Store(type, projection)` returning the cache `GesStore`, each with an optional `projection` naming the [view](Network.md#choosing-a-view), `Resolver(type)` reading the caches of all views; event kind `StoreUpdated` with the store index in `Route`; option `MaxStoreBytes`; code `StoreFailed` ([stores](Network.md#stores)) | `own(_:resolver:party:)`, `fetch(_:module:projection:)`, `resolve(_:projection:)`, `store(_:projection:)`, `resolver(_:)`, all throwing; event kind `storeUpdated`; option `maxStoreBytes`; code `storeFailed` |
| store subscriptions *(Since: 0.7.0)* | `Own(type, resolver, party, host)` with optional host counting owned subscriptions, whose [known keys](Network.md#rights-to-change) pass the checks of rights; `StoreListener` (`IGesStoreListener`) on a connection and on the server end; event kind `SubscriptionRefused` with `Subscription` and `Refusal`, and `Changes` of a `StoreUpdated` event, on connection and end events; the [cache view](Network.md#cache-updates) `Added` and `Changed` (`IReadOnlyList<GesHandle>`) and `Removed` and `Evicted` (`IReadOnlyList<GesStoreRemoval>`, a `readonly struct` with `Handle`, `Reason` and the constructor `(handle, reason)`; `enum GesStoreRemovalReason { Missing, NotVisible, Removed, Unlisted, Evicted, Reset }`, [removal reasons](Network.md#removal-reasons)) of a `StoreUpdated` event; options `MaxSubscriptions` and `MaxSubscribedBytes`; `ReceivingHost` (`GameEventScriptHost?`) on a connection, whose `AcceptSubscription` receives accepted answers and `RefuseSubscription` refusals ([store subscriptions](Network.md#store-subscriptions)) | `own(_:resolver:party:host:)`; `receivingHost` (weak `GameEventScriptHost?`); `storeListener` (`GesStoreListener`) on a connection and on the server end; event kind `subscriptionRefused` with `subscription` and `refusal`, and `changes`; `added` and `changed` (`[GesHandle]`), `removed` and `evicted` (`[GesStoreRemoval]`, a `Hashable` struct with `handle`, `reason` and `init(handle:reason:)`; `enum GesStoreRemovalReason` with `missing`, `notVisible`, `removed`, `unlisted`, `evicted`, `reset`); options `maxSubscriptions` and `maxSubscribedBytes` |
| party values *(Since: 0.7.0)* | `SetParty(values)` on a connection and `SetParty(client, values)` on the server end, setting all [party values](Network.md#party-values) from a Map or Record (Nothing clears all); `Party` (a Map) on a connection | `setParty(_:)` on a connection and `setParty(_:client:)` on the server end, throwing; `party` |
| visibility test *(Since: 0.7.0)* | `GesSchemaValues.IsVisible(store, state, handle, partyValues = default)` testing a store's [visibility rule](Network.md#visibility-rules) for one entry as its owner does | `GesSchemaValues.isVisible(_:state:handle:partyValues:)`, throwing |
| change requests *(Since: 0.7.0)* | `ChangeRoute` (`IGesChangeRoute`) for a writer host's `WithChangeRoute`, `ChangeAnswers` (`IGesChangeAnswerSink`) for the owner's `SubmitChangeRequest`, `AnswerChange(request, reason, detail, conflicts, issues)` with optional detail, [parked conflicts](HostRuntime.md#parked-conflicts) and [issues](HostRuntime.md#answer-issues) (`IReadOnlyList<GesChangeIssue>`, `ArgumentException` for issues that do not fit the request or come with an application) returning `GesNetworkSendStatus`; event kinds `ChangeRequested` with `ChangeRequest` and `ChangeAnswered` with `Transaction`, `Reason`, `Detail`, `Conflicts` and `Issues`, both with the store index in `Route`; `CompensationAnswers` (`IGesCompensationSink`) for the owner's `CompensateChangeRequest`, event kinds `CompensationRequested` with `CompensationRequest` and `CompensationAnswered` with `Transaction` and `Reason`; `Own` requires a party of at least 1 on a store that accepts changes ([change requests](Network.md#change-requests)) | `changeRoute` (`GesChangeRoute`), `changeAnswers` (`GesChangeAnswerSink`), `answerChange(_:reason:detail:conflicts:issues:)` (throwing) with defaulted detail, conflicts and issues; event kinds `changeRequested` with `changeRequest` and `changeAnswered` with `transaction`, `reason`, `detail`, `conflicts` and `issues`; `compensationAnswers` (`GesCompensationSink`), event kinds `compensationRequested` with `compensationRequest` and `compensationAnswered` with `transaction` and `reason` |
| leases *(Since: 0.7.0)* | `UseLeases(leases, session)` on a connection without an end, `AddLeases(leases)` on the server end, both `ArgumentException` without an owned store of the leased type, for leases or another source the type has already and for a session that is not open; `LeaseSession(type)` on a connection and `LeaseSession(client, type)` on the server end returning `long`, 0 without a session ([leases](Network.md#leases)) | `useLeases(_:session:)`, `addLeases(_:)` and `leaseSession(client:type:)`, throwing; `leaseSession(_:)`; a connection or end that is dropped without `close` or `release()` leaves its sessions open |
| lease view *(Since: 0.7.0)* | `sealed class GesLeaseView(connection, leaseType, entry)` with a `GesHandleType` and a handle of the leased entry or its lease, `ArgumentException` for a type that is no lease type or has no store here and for an entry of another type; `Lease` (the handle to subscribe to), `State`, `Holder` (`GesValue`), `LostReason` (`GesLeaseLostReason?`), `Refusal` (`GesTransactionReason`), `RefusalDetail`, the event `Changed`; `Acquire(idleMicroseconds = null)`, `TakeOver(idleMicroseconds = null)`, `Acted()` and `Release()` returning whether a request was sent, `Detach()`; `enum GesLeaseViewState` with `Unknown`, `Mine`, `Other`, `Free`; `enum GesLeaseLostReason` with `TakenOver`, `Ended`, `Session`, `Refused` ([lease views](Network.md#lease-views)) | `final class GesLeaseView` with `init(connection:leaseType:entry:) throws`, the same members in camel case, `onChange` in place of the event and `detach()`; the connection does not retain the view; both enums with the cases in camel case |
| ticks | `BeginTick()`, `Include(route)`, `EndTick()` returning `GesNetworkSendStatus`; event kind `Tick` with `TickNumber` | `beginTick()`, `include(route:)`, `endTick()`, all throwing; event kind `tick` with `tickNumber` |
| simulated network | `GesNetworkSimulator(client, server, seed, latencyMicroseconds, jitterMicroseconds, lossPerMille, duplicatePerMille, reorder)` with optional last three and `Advance(now)` | `GesNetworkSimulator(client:server:seed:latencyMicroseconds:jitterMicroseconds:lossPerMille:duplicatePerMille:reorder:)` (throwing) with defaulted last three and `advance(_:)` |
| transport plug-ins | interfaces `IGesNetworkLink` (`Connection`, `RemoteAddress` with the default null *(Since: 0.7.0)*, `Receive(now)`, `Transmit()`), `IGesNetworkConnector` (`Transport`, `Connect(connection)`), `IGesNetworkAcceptor` (`Accept(now)`) | protocols `GesNetworkLink` (`connection`, `remoteAddress` with the default nil, `receive(now:)`, `transmit()`, `close()`), `GesNetworkConnector` (`transport`, `connect(_:)`), `GesNetworkAcceptor` (`accept(now:)` returning its `Accepted` link type, `close()`), throwing where they do I/O |
| client end | `sealed class GesNetworkClientEnd(network, connector, options, token, clock)` with `Connection`, `Network`, `Connector`, `Clock`, `NextDeadline`, `Send(route, payload)`, `Publish(route, payload)`, the tick members, `Close(detail)`, `Poll(ref handler)`, `Dispose()` | `final class GesNetworkClientEnd(network:connector:options:token:clock:)` (throwing) with `connection`, `network`, `connector`, `clock`, `nextDeadline`, `send(route:payload:)`, `publish(route:payload:)` with a buffer or `[UInt8]`, the tick members, `close(_:)`, `poll(_:)` (throwing), `release()` |
| reconnect *(Since: 0.7.0)* | `sealed class GesNetworkReconnect(firstDelayMicroseconds, factorPercent, maxDelayMicroseconds, maxAttempts, jitterPercent, resume)` with optional arguments (500000, 200, 30000000, 0, 20, true), the same read-only properties, `const long MaximumDelayMicroseconds` and `ArgumentOutOfRangeException` outside the [ranges](Network.md#reconnecting); optional last argument `reconnect` of the client end's constructor, `Reconnect`, `IsReconnecting`, `ReconnectAttempt`, `SetToken(token)`; end event kinds `Reconnecting` with `Attempt`, `DelayMicroseconds`, `Code`, `Detail`, `ByPeer` and `Reconnected` with `Security` and `Resumed`; `GesNetworkState.Suspended`, `GesNetworkCodes.Restarting`, `GesStoreRemovalReason.Reset`; `Close(detail, reconnect)` on a connection (`InvalidOperationException` on a client) and on the server end; `DropTransport()` on the pair and the simulated network; optional `reconnect` of both pair factories | `struct GesNetworkReconnect` with `init(firstDelayMicroseconds:factorPercent:maxDelayMicroseconds:maxAttempts:jitterPercent:resume:)` (throwing) with defaulted arguments, the same properties in lower camel case and `maximumDelayMicroseconds`; `reconnect:` of the client end's initializer, `reconnect`, `isReconnecting`, `reconnectAttempt`, `setToken(_:)` (throwing); event kinds `reconnecting` with `attempt`, `delayMicroseconds`, `code`, `detail`, `byPeer` and `reconnected` with `security` and `resumed`; `suspended`, `restarting`, `reset`; `close(_:reconnect:)` on a connection (throwing) and on the server end; `dropTransport()` on the pair (throwing) and the simulated network; `reconnect:` of both pair factories |
| resume *(Since: 0.7.0)* | `GesNetworkOptions.ResumeWindowMicroseconds` (`long`, 0 to 3600000000, `ArgumentOutOfRangeException` when a connection is created outside it); optional last argument `int maxSuspended = 256` of the server end's constructor (`ArgumentOutOfRangeException` when negative); `GesNetworkServerEnd.Resume(int client, int previous)` (`ArgumentException` for an unknown client or a previous client other than the event's, `InvalidOperationException` outside the client's `Connecting` event); end event kinds `ClientSuspended` with `Code`, `Detail`, `ByPeer` and `ClientResumed` with `Security`; `GesNetworkEndEvent.Previous` (`-1` without one); `GesNetworkCodes.NotResumed`; `GesNetworkReconnect.Resume` asks for a [resumption](Network.md#resuming) | `resumeWindowMicroseconds` (`Int64`, `GesApiError.invalidArgument` outside the range); `maxSuspended: Int = 256` of the server end's initializer (throwing when negative); `resume(client:previous:)` (throwing `invalidArgument` or `invalidOperation`); event kinds `clientSuspended` and `clientResumed`; `previous` (`-1` without one); `notResumed`; `resume` asks for a resumption |
| server end | `sealed class GesNetworkServerEnd(network, acceptor, clock, subscribeAll)` with optional `subscribeAll`, `Network`, `Acceptor`, `Clock`, `ClientCount`, `NextDeadline`, `Connection(client)`, `RemoteAddress(client)` (`GesNetworkAddress?`, `ArgumentException` for an unknown client) *(Since: 0.7.0)*, `Send(route, payload)`, `Send(route, payload, client)`, `Publish(route, payload)`, the tick members, `Subscribe(client, route)`, `Unsubscribe(client, route)`, `Unpublish(route)` *(Since: 0.7.0)*, `Refuse(client, detail)`, `Close(client, detail)`, `Close(detail)`, `Poll(ref handler)`, `PollValues<THandler>(ref THandler handler) where THandler : IGesNetworkValueHandler` for [decoded messages](Network.md#decoded-messages) *(Since: 0.7.0)*, `Dispose()` | `final class GesNetworkServerEnd(network:acceptor:clock:subscribeAll:)` (throwing) with the same members in lower camel case, `connection(client:)`, `remoteAddress(client:)`, `send(route:payload:client:)`, `subscribe(client:route:)`, `unsubscribe(client:route:)`, `unpublish(route:)`, `refuse(client:detail:)`, `close(client:detail:)` throwing, `pollValues(_ handler: (GesNetworkEndEvent, GesValue) throws -> Void) throws` *(Since: 0.7.0)*, `release()` |
| end events | `IGesNetworkEndHandler` with `Handle(GesNetworkEndEvent)`; `IGesNetworkValueHandler` with `Handle(GesNetworkEndEvent networkEvent, GesValue value)` *(Since: 0.7.0)*; `readonly ref struct GesNetworkEndEvent` with `Kind`, `Client`, `RemoteAddress` (`GesNetworkAddress?`, *Since: 0.7.0*), `Route`, `Payload` (span), `Code`, `Detail`, `Cause`, `ByPeer`, `Security`, `TickNumber`, `TransferId`, `Bytes`, `Total`, `ChangeRequest`, `Transaction`, `Reason`, `Issues`; `enum GesNetworkEndEventKind` | a non-escaping closure over `struct GesNetworkEndEvent`, for `pollValues` also over the `GesValue`, with the same properties in lower camel case and a borrowed `UnsafeRawBufferPointer`; `enum GesNetworkEndEventKind` |
| client address *(Since: 0.7.0)* | `readonly struct GesNetworkAddress(ReadOnlySpan<byte> bytes, int port = 0)` (`ArgumentException`, `ArgumentOutOfRangeException`) with `IsIPv4`, `Bytes` (`GesReadOnlyArray<byte>`), `Port`, `WithoutPort`, `Prefix(length)`, `IsIn(network, length)` (`ArgumentOutOfRangeException`), value equality, `static Parse(text)` (`FormatException`) and `ToString()`; see [client addresses](Network.md#client-addresses) | `struct GesNetworkAddress` (`Hashable`, `Sendable`, `LosslessStringConvertible`) with `init(bytes:port:)`, `init?(_:)`, `isIPv4`, `bytes` (`[UInt8]`), `port`, `withoutPort`, `prefix(_:)`, `isIn(_:length:)` and `description`, throwing `GesApiError.invalidArgument` |
| pair | `sealed class GesNetworkPair` with `Realtime(network, token, options)`, `Synchronous(network, token, options)` with optional options, `Client`, `Server`, `IsSynchronous`, `Now`, `Advance(microseconds)`, `Dispose()` | `final class GesNetworkPair` with `realtime(network:token:options:)`, `synchronous(network:token:options:)` (throwing) with defaulted token and options, `client`, `server`, `isSynchronous`, `now`, `advance(by:)` (throwing), `release()` |
| socket connector and wait | `GesNetworkSocketConnector.Tcp(host, port)`, `WebSocket(uri)`, `Udp(host, port)`; `Wait()` and `WaitAsync(cancellationToken)` extensions of both ends; `Wait(listener)` and `WaitAsync(listener, cancellationToken)` on a server end whose acceptor [wraps the listener](Network.md#waiting) *(Since: 0.7.0)* | `GesNetworkSocketConnector.tcp(host:port:)`, `webSocket(_:)`, `udp(host:port:)` (throwing); `wait()` (async, throwing) on both ends; `wait(on: listener)` (async) on a server end *(Since: 0.7.0)* |
| address validation | `sealed class GesNetworkCookies(key, windowMicroseconds)` with `Check(packet, address, now, retry)` returning `GesNetworkCookieResult`, `RetryBytes`, `Dispose()` | `final class GesNetworkCookies(key:windowMicroseconds:)` (throwing) with `check(_:address:now:retry:)` returning `GesNetworkCookieResult`, `retryBytes` |
| socket listener | `GesNetworkSocketListener.ListenTcp(endPoint, network, options)`, `ListenWebSocket(endPoint, path, network, options, allowedOrigins, trustedProxies)` with optional `allowedOrigins` (`IEnumerable<string>?`, *Since: 0.7.0*, [origins](Network.md#api)) and `trustedProxies` (`IEnumerable<string>?`, *Since: 0.7.0*, [trusted proxies](Network.md#trusted-proxies)), `ListenUdp(endPoint, network, options)`, `Accept(now)`, `Dispose()` | `GesNetworkSocketListener.listenTcp(host:port:network:options:)`, `listenWebSocket(host:port:path:network:options:allowedOrigins:trustedProxies:)` with defaulted `allowedOrigins` and `trustedProxies` (`[String]?`), `listenUdp(host:port:network:options:)` (async), `accept(now:)`, `close()` |
| socket session | `GesNetworkSocketSession.ConnectTcpAsync(host, port, connection, cancellationToken)`, `ConnectWebSocketAsync(uri, connection, cancellationToken)`, `ConnectUdpAsync(host, port, connection, cancellationToken)`, `Update(now)`, `Connection`, `RemoteAddress` *(Since: 0.7.0)*, `Dispose()` | `GesNetworkSocketSession.connectTcp(host:port:connection:)`, `connectWebSocket(url:connection:)`, `connectUdp(host:port:connection:)` (async), `update(now:)`, `connection`, `remoteAddress`, `close()` |

`Send` and `Publish` never throw; they report `GesNetworkSendStatus`, including `NotSubscribed` for a server topic without subscription. `Subscribe` and `Unsubscribe` are idempotent and throw on a client or on a route that is no server topic. A sent transfer gets the next id of the bulk numbering across all bulk routes, which `LastTransferId` reports; `Cancel` returns `false` without a connection and for an unknown or completely sent transfer and throws on a route this side does not send in bulk or an invalid code. An event's payload stays valid until the next
`NextEvent` call. A peer's violation closes the connection with a `network.*` code and never throws; API misuse
(a time going back, `Accept` outside a pending handshake, a too-small transmit buffer, a connection or listener without the security of its side, a pinned key
that is not 32 bytes, an option outside its range, insecure test keys on a socket transport) throws the
port's argument or operation error. A socket session's event loop only moves bytes; the connection is touched only where `Update`
runs.

## Host construction and lifecycle API

### HostBuilder

`HostBuilder` is mutable and single-caller. Every `Build()` creates an independent
Host and private random generator. Reusing a builder must not cause hosts to
share queues, random state, runtime budgets, dispatch state, or VM state.
Immutable configuration and configured registry, sink, or observer callback
identities may be shared; the embedding then owns any synchronization and
reentrancy requirements of those callbacks.

| Operation | Contract |
| --- | --- |
| `WithRuntimeLimits(limits)` | Replaces the required immutable limits configuration. A language with mutable option objects must snapshot all scalar values at Build. |
| `WithRandomSeed(seed)` | Selects the complete signed-64 deterministic seed and clears a prior entropy or sequence configuration. |
| `WithRandomEntropy(entropy)` | Folds a non-empty entropy byte span into the deterministic seed with the portable mixing function and clears a prior direct seed or sequence configuration. |
| `WithRandomSequence(values, fallbackSeed?)` | Copies a finite Binary64 start sequence, optionally selects a deterministic fallback seed, and clears a prior direct seed. Exhaustion continues with the private fallback generator. |
| `WithExtensionRegistry(registry)` | Selects the extension registry. Absence is represented by an empty registry, not null. |
| `WithExternalTypeRegistry(registry)` | Selects the runtime external-constructor registry. |
| `WithHandleResolver(type, resolver)` | Registers the resolver of one [handle type](#handle-api); a type named `Transaction`, which the host's transaction log owns, is an invalid argument. *Since: 0.7.0.* |
| `WithStorageLimit(bytes)` | Sets the [storage limit](HostRuntime.md#transactions) of the hosts it builds in logical bytes; 0 or less, the default, means no limit. *Since: 0.7.0.* |
| `WithStoreDocumentLimits(limits)` | Sets the [store document limits](HostRuntime.md#store-document-limits) of the hosts it builds, `GesDocumentLimits.Stores` by default; null is an invalid argument. *Since: Unreleased.* |
| `WithModelChecks(enabled = true)` | Makes the hosts it builds check [model answers](HostRuntime.md#model-answers) like Record answers instead of trusting them; off by default. *Since: 0.7.0.* |
| `WithHandleCacheLimit(entries)` | Sets how many handle states the hosts it builds hold across handlers ([state cache](HostRuntime.md#state-cache)), 1024 by default; 0 holds none, a negative limit is an invalid argument. *Since: 0.7.0.* |
| `WithConflictTextLimit(bytes)` | Sets the most UTF-8 bytes of one printed value of a [parked conflict](HostRuntime.md#parked-conflicts), 4096 by default; less than 1 is an invalid argument. *Since: 0.7.0.* |
| `WithIdempotencyWindow(microseconds)` | Sets how long the host keeps the first result of a [keyed transaction](HostRuntime.md#idempotency-keys), 60,000,000 microseconds (60 s) by default; 0 or less turns keys off. *Since: 0.7.0.* |
| `WithPublishSink(sink)` | Selects the single outbound sink. Not calling it means no sink. |
| `WithProfiler(profiler)` | Selects optional synchronous opcode instrumentation; omission disables it. See [opcode instrumentation](#opcode-instrumentation). |
| `WithRuntimeObserver(observer)` | Selects the single observer. Not calling it means no observer. |
| `WithClock(clock)` | Selects the borrowed monotonic clock; omission uses the system clock. See [delayed-send scheduling](#monotonic-scheduling-api). |
| `WithWallClock(clock)` | Selects the wall clock `:host.now()` reads; omission uses the system's. See [wall clock API](#wall-clock-api). *Since: 0.7.0.* |
| `Build()` | Validates configuration and returns a new loading, native-capable Host with no loaded Program or subscription. |

### RuntimeLimits

`RuntimeLimits` is a configuration snapshot with the following signed integer
settings: processed events per ordinary pump call (Start completes its whole
initial group regardless), queued logical
messages, execution steps per handler, register values, loop iterations, call
depth, random scope depth, range items, generated collection items, value
nesting depth, dice count, dice sides, named timers, the transaction log, pending transactions and idempotency keys. The exact defaults are part of the public versioned API.

| Setting | Default |
| --- | ---: |
| `MaxProcessedMessagesPerRun` | 64 |
| `MaxQueuedMessages` | 0 (unlimited) |
| `MaxExecutionSteps` | 100,000 |
| `MaxRegisterValues` | 512 |
| `MaxLoopIterations` | 100,000 |
| `MaxCallDepth` | 64 |
| `MaxRandomScopeDepth` | 16 |
| `MaxRangeItems` | 10,000 |
| `MaxGeneratedCollectionItems` | 10,000 |
| `MaxValueDepth` *(Since: 0.5.0)* | 64 |
| `MaxDiceCount` | 1,000 |
| `MaxDiceSides` | 1,000,000 |
| `MaxNamedTimers` *(Since: 0.7.0)* | 0 (unlimited) |
| `MaxTransactionLog` *(Since: 0.7.0)* | 64 |
| `MaxPendingTransactions` *(Since: 0.7.0)* | 64 |
| `MaxIdempotencyKeys` *(Since: 0.7.0)* | 1,024 |
| `MaxIdempotencyKeysPerParty` *(Since: 0.7.0)* | 256 |
| `MaxCompensationImages` *(Since: 0.7.0)* | 4,096 |

A nonpositive value disables the processed-event, queue, execution-step, loop,
range, generated-item, value-depth, dice-count, dice-side, named-timer, pending-transaction, idempotency-key or compensation-image limit. A nonpositive register
limit selects the portable default capacity of 512, and a nonpositive
`MaxTransactionLog` the default of 64 logged transactions ([Host runtime](HostRuntime.md#transaction-log); *Since: 0.7.0*). Call depth is clamped to the
encoded `u16` range for linking; zero permits only root handlers. Random scope
depth alone must be in `0...65535` and is validated at Build. Host.Load checks
static register/call requirements before registration. Dynamic limit exhaustion
is a structured runtime-limit result/observation, not a thrown script exception.
The counting rules and boundary behavior for loops and incrementally generated
collections are defined in [Host runtime](HostRuntime.md#iterator-and-generated-collection-limits).

### Host

Host owns one serial execution domain. The complete state machine and snapshot
rules are in [Host runtime](HostRuntime.md).

| Operation | Contract |
| --- | --- |
| `CreateBuilder()` | Returns a new HostBuilder. |
| `Load(program, priority = 0)` | Validates, links and atomically registers one instance with an initialization snapshot when present. During initial loading it joins the Start group; on a ready host it joins the ordinary FIFO. |
| `Start()` | Synchronously initializes the initial group without processing ordinary messages and returns StartResult. Repeated calls return the original result. |
| `Reset(keepStorage = false)` | Discards queued, delayed and active work, named timers and start results, keeps Programs, instances, subscriptions and random state, and requeues initialization for the next Start; it empties the internal stores and the transaction log unless `keepStorage` is set; see [Host reset](HostRuntime.md#host-reset). Throws `InvalidOperationException` (Swift `GesApiError.invalidOperation`) while the host starts or pumps. |
| `IsReady` | True after successful initial Start; later instance failures and queued messages do not reset it, `Reset()` does. |
| `Subscribe(signature, handler, matchingTags?, withoutTags?, priority = 0)` | Adds one exact-signature native subscription and returns a Subscription. Inputs are copied/retained as immutable registration data. |
| `SubscribeMessageName(name, handler, matchingTags?, withoutTags?, priority = 0)` | Adds a native subscription matching every signature of that normalized message name. |
| `Receive(message)` | Captures current matching subscriptions and attempts to enqueue the logical message locally. Returns whether accepted. Before Start succeeds it returns false. It never pumps and never publishes outbound. |
| `Wants(name, tags)` | Answers whether a current registration of that name, or an `undeliverable` one, accepts the tags by its tag filters on a ready host; arguments, labels and queue capacity are ignored, so only a false answer is a promise (every `Receive` of that name and those tags is refused until `HandlerRevision` changes). Tags are a `GesMessageTags` or tags as given (`IReadOnlyList<string>?`, with or without `#`, default none); neither form allocates for a normalized name. Malformed names and tags throw `ArgumentException` as message construction does; an empty name and the system endpoints answer false. Swift `wants(_:tags:)` for `GesMessageTags` and `[String]`, throwing `GesMessageError`. `Wants(name, tag)` (Swift `wants(_:tag:)`) asks for one [tag name](#tag-names) (*Since: Unreleased*). See [Message Semantics](HostRuntime.md#message-semantics). *Since: 0.7.0.* |
| `HandlerRevision` | Int64 that changes on every successful Load, successful detach, native subscribe, successful unsubscribe, successful Start and Reset, and never on receiving, pumping or dispatch; `Wants` answers stay valid while it is unchanged. Swift `handlerRevision`. *Since: 0.7.0.* |
| `ExecuteFrame(opcodeBudget)` | Synchronously pumps on the caller until the scheduler budget pauses script execution, the Host becomes idle, or a runtime limit/error ends the call. A frame runs over the budget to [end a transaction block](HostRuntime.md#frames-and-transaction-blocks) *(Since: Unreleased)*. Budget must be positive and the host must be ready. |
| `RunToCompletion()` | Synchronously pumps until idle, only future messages remain, or a runtime limit/error terminates this pump call. The host must be ready. It creates no worker thread. |
| `IsIdle` | True only when no active message/handler and no queued logical message exists. |
| `IdleDurationMicroseconds` | Optional Int64 idle duration on a ready Host; see [idle observation](HostRuntime.md#idle-duration-observation). |
| `PendingMessageCount` | Number of queued logical messages according to HostRuntime, held messages included; it never counts handler invocations. |
| `Receive(message, source, route, latestReplaces)` | Receives a message on an ordered route of one source; it may be held until the state of its `resolved` arguments is current, and with `latestReplaces` it drops the held messages of its route and signature. Swift `receive(_:source:route:latestReplaces:)`; see [resolved arguments](HostRuntime.md#resolved-arguments). *Since: 0.7.0.* |
| `HeldMessageCount` | Number of messages held for their `resolved` arguments. Swift `heldMessageCount`. *Since: 0.7.0.* |
| `SkippedDispatchCount` | Number of handler dispatches skipped because a `resolved` argument was missing, since the host was built. Swift `skippedDispatchCount`. *Since: 0.7.0.* |
| `DiscardHeld(source)` | Drops the held messages of one source and returns their number; each is reported as discarded. Swift `discardHeld(source:)`. *Since: 0.7.0.* |
| `ResolveRef(handle)` | Returns the handle with its ref resolved to a version; see [Handle API](#handle-api). *Since: 0.7.0.* |
| `PendingTimers` | A new snapshot list of `TimerInfo` values for the registered named timers, ordered by deadline and then send ID; reading never pumps. |

Equal priority uses stable registration order. A logical message completes all
captured handlers before the next logical message. Load/Subscribe/Detach/
Unsubscribe changes affect snapshots captured afterward only.
`Load` rejects insufficient initialization-queue capacity with
`link.initializationQueueFull`. The full atomicity and retry contract is defined
in [Host runtime](HostRuntime.md#loading-and-startup).

`Instance` is a Host-owned lifecycle handle for one linked Program. `Program`
is the original immutable object. `Detach()` returns true exactly once when it
transitions attached to detached; later calls return false. `IsAttached` reports
that transition. Detach never cancels handlers already captured by an enqueued
message and never attaches to another Host.

`Subscription` is the equivalent native-handler lifecycle handle.
`Unsubscribe()` returns true exactly once; later calls return false.
`IsSubscribed` reports that transition. Both handle types retain host identity
and a stable non-reused host-local registration ID, not a closure.

> **Since: 0.7.0** — `Reset`, `PendingTimers` and `TimerInfo`

`TimerInfo` (C# and Swift `GesTimerInfo`) is an immutable snapshot of one named
timer with `Name` (the key as a Text or handle value), `Deadline` (the current firing's absolute
deadline in whole microseconds on the Host clock), `Period` (whole microseconds,
0 for a one-shot `after` timer), `MessageName`, the sending `Instance` and
`Publish`. Their meaning is defined in [Named timers](HostRuntime.md#named-timers).

`StartResult` is an immutable value containing `State` (Ready, RuntimeError or
RuntimeLimitReached) and optional structured `Diagnostic`. Ready does not imply
an empty message queue. `Instance.StartResult` is absent while initialization is
pending and retains its completed outcome after detachment or init failure.
Init failure cancels captured recipients as specified by HostRuntime; ordinary
Detach retains its existing captured-delivery semantics.

StartResult includes ExecutedOpcodes, ProcessedMessages, EmittedMessages, and
PublishedMessages for initialization work, using the same counter meanings as
ExecutionResult. A host result covers its initial group; an instance result covers
that instance. Repeated Start returns the original counters.

### Host storage

> **Since: 0.7.0**

The host exposes its [storage](HostRuntime.md#storage) for inspection; reading never
pumps.

| Member | Contract |
| --- | --- |
| `StorageLimit` | Gets or sets the storage limit in logical bytes; 0 or less means no limit. Lowering it keeps the stored entries. |
| `StoreDocumentLimits` | Gets or sets the [limits](HostRuntime.md#store-document-limits) of the documents `LoadStores` and `PrintStores` take and give, for the next call; null is an invalid argument. *Since: Unreleased.* |
| `StorageBytes` | The logical bytes the host's own storage holds now: all internal stores and the external types it stores with `WithHandleStorage`. |
| `StorageBytesOf(typeName)` | The logical bytes of one store, named without `@`; 0 when no loaded Program declares the type. A null name is an invalid argument. |
| `EntryBytesOf(typeName)` | The logical bytes of one entry of an internal store type with full lists, as the declaring Program carries it; 0 when no loaded Program declares an internal type of that name. A null name is an invalid argument. |
| `LastTransactionId` | The id of the latest transaction, 0 before the first one. |
| `SnapshotStores()` | A new list of `GesStoreSnapshot` values, one per store in type-name order. Throws `InvalidOperationException` from the host's own callbacks. |
| `LoadStores(document, types)` | [Loads](HostRuntime.md#loading-stores) the entries of the named types, without `@`, from a store document as one transaction and returns its `GesStoreLoadResult`; without `types`, every type of the header the host knows. Throws `GesStoreException` when the document cannot be read for the types, `ArgumentException` for a null or repeated name, and `InvalidOperationException` from the host's own callbacks, while it pumps or while a script handler is paused. |
| `PrintStores(types, format)` | [Prints](HostRuntime.md#printing-stores) the entries of the named owned types, without `@`, as one store document that `LoadStores` reads back, with the layout options `format` (defaults when null); without `types`, the types of the host's own storage in code-point order of the names, so native sources and lease types only by name. Throws `ArgumentException` for a null or repeated name or a type the host does not own, `InvalidOperationException` from the host's own callbacks, while it pumps or while a script handler is paused, and *since: Unreleased* `GesDocumentException` with `document.limitExceeded` for a document over the `StoreDocumentLimits` or the nesting limit. |

`GesStoreSnapshot` is an immutable table of one store: `TypeName` (without `@`),
`Bytes`, `FieldNames` (canonical field order, empty before the store's first write),
`Count`, `HandleAt(index)` and `RecordAt(index)` with zero-based indexes in key order.
Later transactions do not change it.

`GesStoreLoadResult` holds a load's `TransactionId`, its `Reason`, `IsCommitted`, which is
true exactly when the reason is `None`, and `Orphans`, the entries a load rejected with `MissingRoot` would have left without
their [root](HostRuntime.md#loading-stores): a read-only list of `GesStoreOrphan` with `Handle` and `Origin` (`GesSourceLocation`, null
for an entry the document does not hold).

`GesTransactionReason` names why a block was rejected: `None` (0), `StorageLimit` (1),
`IndexOutOfBounds` (2), `TypeMismatch` (3), `FieldRule` (4), `NotOwned` (5), `ReadOnly` (6),
`SourceFailed` (7), `SeveralSources` (8), `DocumentLimit` (22, *Since: Unreleased*), `FailedValue` (23, *Since: Unreleased*) and the [change request](#change-requests) reasons `NoRight` (9),
`Refused` (10), `Undecided` (11), `OwnerLimit` (12), `Unreachable` (13), `PendingLimit` (14), `Conflict` (15),
`OverwriteForbidden` (16), `MissingRoot` (17) and `Leased` (21); scripts
read the same reasons as camel-case tags ([Language](Language.md#transactions)).

Swift spells these `storageLimit`, `storageBytes`, `storageBytes(of:)`, `entryBytes(of:)`,
`lastTransactionId`, `snapshotStores()`, `loadStores(_:types:)` and `printStores(_:format:)`, which throw `GesApiError.invalidOperation`,
`loadStores` also `GesStoreError` and `printStores` also `GesApiError.invalidArgument`; the load result's members are `transactionId`, `reason`, `isCommitted` and `orphans`, whose `GesStoreOrphan` has `handle` and `origin`;
the snapshot's members are `typeName`, `bytes`, `fieldNames`, `count`, `handle(at:)` and
`record(at:)`, and the reasons are the cases `none`, `storageLimit`, `indexOutOfBounds`,
`typeMismatch`, `fieldRule`, `notOwned`, `readOnly`, `sourceFailed`, `severalSources`, `noRight`, `refused`,
`undecided`, `ownerLimit`, `unreachable`, `pendingLimit`, `conflict`, `overwriteForbidden`, `missingRoot`, `leased`, `documentLimit` and `failedValue` of `GesTransactionReason`.

### Host state cache

> **Since: 0.7.0**

The host exposes its [state cache](HostRuntime.md#state-cache); none of these members pumps or calls a resolver.

| Member | Contract |
| --- | --- |
| `HandleCacheCount` | The number of handle states the host holds across handlers. |
| `HandleCacheEvictions` | How many held states the limit has dropped since the host was built. |
| `ForgetHandleStates()` | Drops every held state. |
| `ForgetHandleStates(typeName)` | Drops the held states of one type, named without `@`. A null name is an invalid argument. |
| `ForgetHandleStates(handle)` | Drops the held states of one object, of every projection and party; its version and view do not matter. A null handle is an invalid argument. |

Swift spells them `handleCacheCount`, `handleCacheEvictions`, `forgetHandleStates()` and `forgetHandleStates(of:)` for a type
name or a handle, and the builder `withHandleCacheLimit(_:)`, which throws `GesApiError.invalidArgument` for a
negative limit.


## Context, messaging, and execution results

### Context

Exactly one Context exists per Host. The Host passes the same identity to native
handlers and extensions. Context exposes `Random`, `RuntimeLimits`, the extension
registry, `IsIdle`, and `PendingMessageCount` as borrowed Host views.

`Emit(message)` attempts local enqueue and returns acceptance. Convenience
overloads construct a message from name and ordered arguments. `Publish(message)`
first attempts the identical local enqueue, then invokes the configured outbound
sink once unless a random fault gate forbids delivery or initialization defers it. It returns PublishResult.

An extension that an exported function uses without a host gets a Context of that function instead, whose sends wait
until the function returns ([Function calls](#function-calls)); its `PendingMessageCount` counts them. *Since: Unreleased.*

Context has no independent queue, VM, or scheduler. It must not be used
concurrently or retained for asynchronous calls after its callback. Emit and
Publish do not recursively dispatch the new message.

### PublishSink and PublishResult

`PublishResult.OutboundDeferred` distinguishes initialization publication waiting
for commitment from a sink call already attempted. Its complete ordering and
failure semantics are owned by HostRuntime.

`PublishSink.Publish(message) -> bool` is a synchronous, preferably nonblocking
handoff. `true` means accepted by the next layer, not remotely delivered.

`PublishResult` is a value with:

- `LocalAccepted`: local queue accepted the message;
- `OutboundAttempted`: a configured sink was invoked;
- `OutboundAccepted`: that invocation returned true;
- `OutboundDeferred`: outbound delivery is waiting for successful initialization;
- `AnyAccepted`: derived `LocalAccepted || OutboundAccepted || OutboundDeferred`.

No sink produces attempted=false/accepted=false. Sink rejection is not an error.
A sink exception becomes a runtime diagnostic and outbound rejection; it never
rolls back successful local enqueue and does not escape the portable Host API.

### NativeMessageHandler and RuntimeObserver

`NativeMessageHandler.Handle(message, context)` is one atomic trusted callback.
It may Emit, Publish, and use Context.Random synchronously. An implementation
failure becomes `runtime.nativeHandlerFailure`; it aborts that handler, restores
runtime boundaries, and does not corrupt Host state.

RuntimeObserver receives synchronous callbacks in exact dispatch order:

- `MessageEmitted(message, id, accepted)` after each Emit attempt;
- `MessagePublished(message, id, result)` after local/outbound Publish processing;
- `DispatchStarted(message, id, dispatchSignatureId)` immediately before a handler;
- `DispatchCompleted(message, id, dispatchSignatureId)` when the handler boundary closes, including cleanup after a handler failure or limit;
- `DispatchSkipped(message, id, dispatchSignatureId, argument)` (Swift `dispatchSkipped(_:id:signatureID:argument:)`)
  instead of the two dispatch callbacks when a `resolved` argument of the handler is missing or its resolver failed,
  with the argument's zero-based position; a failure is reported through `RuntimeError` first (*Since: 0.7.0*);
- `RuntimeLimitReached(name, detail, limit)` for a limit stop;
- `RuntimeError(diagnostic)` for a runtime diagnostic;
- `MessageScheduled(message, id, deadline, publish, name, period)` once when a
  delayed Emit or Publish is accepted, before that Emit's `MessageEmitted`, and
  for each re-arming of a repeating named timer; `name` is the timer's Text or
  handle value, `nothing` and `period` 0 for an unnamed send;
- `MessageDiscarded(id)` once for each message removed before it was dispatched;
- `HostReset()` once for each successful `Reset()`, which reports no individual discards;
- `TransactionCommitted(id, delta)` after the writes of a committed transaction block, with its transaction id and the
  change of the host's logical bytes, and `TransactionRejected(id, reason)` for a rejected one with its
  `GesTransactionReason` ([Host runtime](HostRuntime.md#transactions); *Since: 0.7.0*);
- `FunctionCallStarted(function)` and `FunctionCallCompleted(function, status, steps)` around everything reported for a
  [function call through the host](HostRuntime.md#function-calls-of-a-host), with its `ExportedFunction`, its `FunctionStatus` and the executed
  steps; a refused call reports neither (*Since: Unreleased*).

Swift spells these `messageEmitted(_:id:accepted:)`, `messagePublished(_:id:result:)`,
`dispatchStarted(_:id:signatureID:)`, `dispatchCompleted(_:id:signatureID:)`,
`runtimeLimitReached(_:detail:limit:)`, `runtimeError(_:)`,
`messageScheduled(_:id:deadline:publish:name:period:)`, `messageDiscarded(id:)`,
`hostReset()`, `transactionCommitted(id:delta:)`, `transactionRejected(id:reason:)`, `functionCallStarted(_:)` and
`functionCallCompleted(_:status:steps:)`.

> **Since: 0.5.0** — send IDs, scheduling and discard callbacks, default implementations

`id` is the send ID defined in `HostRuntime.md#send-ids`; it is 0 for an Emit
that was not queued and for a Publish the Host did not accept. The same section
defines when `MessageDiscarded` occurs; scheduling deadlines are defined in
`HostRuntime.md#delayed-dispatch`, timer names, periods and re-arming in
`HostRuntime.md#named-timers` (**Since: 0.7.0**, as is `HostReset`). Every callback has an empty default
implementation in both ports, so an observer implements only the callbacks it
needs.

An observer is observational only and has no return value. Observer callbacks
must not throw. Throwing is an embedding-contract violation, is not converted to
a GES diagnostic, and lies outside Host state/recovery guarantees. This differs
deliberately from publish-sink exceptions, which the Host contains as specified
above.

### Opcode instrumentation

> **Since: 0.4.0** (renamed in 0.5.0)

`WithProfiler` / `withProfiler` selects an optional synchronous
`IGesProfiler` / `GesProfiler` factory. The Host calls
`CreateProgramProfiler(program)` / `createProgramProfiler(program)` once per linked
load instance, before execution. The result implements
`IGesProgramProfiler` / `GesProgramProfiler` and remains
host-specific; no instrumentation state enters the immutable Program. Repeated
loads, including identical Programs or module names, receive separate collectors.
The factory can retain collectors for reporting after detach.

The VM announces sequential loop phases through `PhaseStarting(phase)` /
`phaseStarting(phase)`: StateCheck, BudgetCheck, SliceCheck, Fetch, and Advance
(Swift lower camel case). These respectively check processing state, budget
exhaustion, the reserved slice count, fetch/increment the instruction pointer,
and advance the completed-opcode count. Checks short-circuit in that order;
a terminal loop attempt may therefore have no instruction. Execute begins through
`InstructionStarting`, not a separate PhaseStarting callback. It includes opcode
dispatch, synchronous callbacks and any fault handling before FinishSlice.

The VM calls `InstructionStarting(address)` / `instructionStarting(address)` once
before executing each fetched opcode, with its zero-based address before jumps or
calls change the instruction pointer. This counts **instruction starts**, including
an opcode that later fails; it need not equal ExecutionResult's completed-opcode
counter after a fault. `FinishSlice()` / `finishSlice()` closes the last interval
on completion, pause, limit or error. It can occur without an instruction and must
clear pending timing. A resumed slice starts a fresh interval. Initializations use
the same instrumentation; native message handlers do not.

Callbacks are observational, synchronous and serialized with the owning Host;
they must not throw, mutate execution, or reenter any Host. A shared factory across
Hosts requires embedding-provided serialization. Violations are outside execution
and recovery guarantees. Timing, storage and report generation belong to the
embedding, not to the portable runtime. No clock access, source mapping or
profiling allocation occurs when instrumentation is omitted. The C# loop uses six optional callback checks per completed instruction, checks on the terminal loop attempt, and a finish check
per slice. Swift selects a specialized instrumented or uninstrumented loop once
per slice, sharing the opcode implementation.

A phase-based timer ends the previous phase at callback entry, updates its
preallocated counters, and starts the next interval after bookkeeping. It flushes
the last phase at FinishSlice. Pre-execution phases are attributed to the following
instruction; terminal checks without an instruction remain in phase totals only. This excludes bookkeeping and time outside slices,
but includes callback/clock overhead, loop transitions, and synchronous work
performed by an instruction. Call instructions measure the call mechanism; callee
opcodes receive their own exclusive measurements. These are instrumented wall-time
observations, not portable timing guarantees or uninstrumented opcode costs.

### Function calls

> **Since: Unreleased**

`FunctionCaller` calls [exported functions](Language.md#exported-functions) without a host, and the `ProgramInstance` of a loaded Program
[through its host](HostRuntime.md#function-calls-of-a-host), as [Host runtime](HostRuntime.md#function-calls) defines:

| Concept | C# | Swift |
| --- | --- | --- |
| create | `new GesFunctionCaller(program, extensionRegistry, externalTypeRegistry, limits, seed)` | `GesFunctionCaller(program:extensionRegistry:externalTypeRegistry:limits:seed:)` |
| prepare | `Prepare(name, labels, stepLimit)`; a null or empty label is `_` | `prepare(_:labels:stepLimit:)` |
| prepare through a host | `GesProgramInstance.PrepareFunction(name, labels, stepLimit, seed)` | `GesProgramInstance.prepareFunction(_:labels:stepLimit:seed:)` |
| call with 0 to 6 arguments | `Call(a, b, stepLimit, context)`, each argument by `in` | `call(_:_:stepLimit:context:)` |
| argument buffer | `Arguments[index]`, `Arguments.Clear()`, `CallWithArguments(stepLimit, context)` | `arguments[index]`, `arguments.clear()`, `callWithArguments(stepLimit:context:)` |
| receiver of messages | `IGesMessageReceiver` with `Emit(message)` and `Publish(message)` | protocol `GesMessageReceiver` with `emit(_:)` and `publish(_:)`, which may throw |

Everything but the Program and the name is optional. `Context` implements `MessageReceiver`. `PreparedFunction.Function` is the `ExportedFunction` it calls.

```csharp
var caller = new GesFunctionCaller(program);
var damage = caller.Prepare("damage", ["base", null, "range"]);
var result = damage.Call(GesValue.GesInteger(20), GesValue.GesInteger(8), GesValue.GesInteger(3));
if (result.IsCompleted) Apply(result.Value);
```

```swift
let caller = try GesFunctionCaller(program: program)
let damage = try caller.prepare("damage", labels: ["base", "_", "range"])
let result = try damage.call(.integer(20), .integer(8), .integer(3))
if result.isCompleted { apply(result.value) }
```

```csharp
var absorb = instance.PrepareFunction("absorb", [null, "damage"]);
var result = absorb.Call(GesValue.GesHandle(unit), GesValue.GesInteger(30));
```

```swift
let absorb = try instance.prepareFunction("absorb", labels: ["_", "damage"])
let result = try absorb.call(.handle(unit), .integer(30))
```

`FunctionResult` is a value with `Status` (`FunctionStatus`: `Completed`, `Failed`, `Rejected`, `LimitReached`, `Faulted`,
`Refused`), `IsCompleted`, `Value`, `Failure`, `Diagnostic`, `Reason` and `Steps`. `Value` is Nothing unless the call completed, and `Failure` unless
it failed. `Reason` is the `GesTransactionReason` of a rejected call and `None` for every other.

`Prepare` fails with the dynamic link error. A number of arguments other than that of the labels, a step limit that is not positive
and a context for a function a host prepared are invalid arguments: `ArgumentException` and `ArgumentOutOfRangeException` in C#, `GesApiError.invalidArgument` in Swift. An
argument that holds a handle with a ref throws the wire error `wire.unresolvedRef`. A position outside the argument buffer is an index error. Nothing else of a call is thrown but what
the receiver throws.

After warmup a call allocates nothing itself, in Swift no argument array either; values the function creates, messages it sends and transactions it commits may
allocate.

### ExecutionResult

> **Since: 0.2.0 — Waiting result**

`ExecutionResult` is an allocation-free value containing state, opcodes executed,
logical messages processed, messages emitted, messages published, and an optional
first diagnostic. Counters cover only the current pump call. The executed opcodes include those beyond the frame's budget that
[ended a transaction block](HostRuntime.md#frames-and-transaction-blocks) *(Since: Unreleased)*.

The states are:

- `Paused`: a script handler remains resumable because ExecuteFrame exhausted
  its scheduler opcode budget, never inside a transaction block;
- `Completed`: the pump reached idle without a stopping limit/error;
- `Waiting`: no runnable work remains but delayed messages are pending; the caller may wait for `NextMessageDelay` and pump again;
- `RuntimeLimitReached`: a configured safety limit stopped the pump;
- `RuntimeError`: at least one runtime diagnostic occurred during the pump; the
  Host still completes the remaining captured dispatch work unless another
  stopping limit is reached.

The Host remains reusable after a limit or runtime error as specified by
HostRuntime. Native callbacks are atomic and do not consume scheduler opcodes.

## Random generator API

`RandomGenerator` is mutable identity-owned state. `Create()` chooses a
nondeterministic seed; `FromSeed(Int64)` uses the exact portable seed;
`FromSequence(values)` copies a finite-length Binary64 sequence and continues
with a private generator after exhaustion. The 32-bit seed overload is an exact widening
convenience.

`FromEntropy(bytes)` folds a non-empty byte span into a deterministic seed with
the portable, endian-neutral mixing function, so identical bytes reproduce a run
across ports; it equals `FromSeed(SeedFromEntropy(bytes))`. `SeedFromEntropy(bytes)`
exposes that fold so one derived seed can configure several generators or hosts.
Acquiring default entropy for `Create()` and the seedless host builder is
platform-specific and outside the deterministic contract. The exact mixing
function and known-answer vectors are in [Determinism](Semantics/Determinism.md).

`NextInclusiveInteger(first, second)` samples uniformly over the inclusive
signed-64 range after ordering the bounds. `NextFloat(first, second)` uses a
`[0,1)` source and Binary64 scaling; final rounding may produce the upper bound.
Equal and NaN bounds consume no stream value. Exact transitions and known-answer
vectors are in [Determinism](Semantics/Determinism.md).

`Push(seed)` starts a child scope from that seed. `Push()` clones the current
stream into a child scope. `Pop()` restores the parent stream. The Boolean result
reports whether the requested transition was accepted. Host-owned generators
add private runtime boundary and fault-gate behavior from HostRuntime. Runtime
markers are deliberately not public API; only Host can fence callbacks.

A RandomGenerator is not thread-safe. A Host never accepts a live generator from
outside, preventing cross-Host random-state interference.

## Extension API

### ExtensionRegistry and references

`ExtensionReference` is immutable normalized `(extensionName, functionName,
orderedArgumentLabels)` data with a canonical SignatureId. It copies labels;
neither caller-owned input nor a returned collection view may change them.
Collection adapters must not expose mutable backing storage, and label
enumeration must remain consistent with SignatureId for the reference lifetime.
**Since: Unreleased:** `extensionName` is the whole namespace, which may have
several segments, as in `navigation.core`; `functionName` is one segment. In
Swift the reference is `Sendable`.

`ExtensionRegistry.Resolve(reference) -> Optional<ExtensionFunction>` is called
during Host.Load, not for each invocation. Absence causes a stable link failure.
The registry must resolve equal references consistently during one Load and must
not depend on culture or reflection in portable Core.

**Since: Unreleased:** `ExtensionRegistry.References -> Optional<List<ExtensionReference>>`
(C# `References`, Swift `references`) lists the functions the registry resolves, in no particular
order. It has a default, absence, which says that the registry cannot list them, so a handwritten
registry needs nothing new; an empty list says that there are none. Only the
[registry check](#registry-check) reads it, never Load or a call. An implementation declares the
member with exactly its type: a property of another type compiles beside the default and leaves it
in place. A registry in front of another one lists the members of both, or gives absence when the
other cannot list its own; the Bridge registries do so, and list a signature that both have once.
`GesGeometryLibrary` and `GesHostLibrary` list what the registry behind them lists, without what
they do not pass on: the functions the geometry library answers itself, and the namespace `host`
with those below it. Their own functions belong to GES and are not listed. Without a registry
behind them their list is empty, as is that of a host without extensions.

`ExtensionFunction.Invoke(call)` is a synchronous trusted callback. Host/VM
establishes a random boundary before invoking it and restores that boundary
after return, including imbalance and limit handling.

### Registry check

> **Since: Unreleased**

`SchemaSet.CheckExtensions(registry, namespaces)` compares the [extensions a schema set
declares](Schemas.md#extensions) with a registry, for a test of the embedding. No Host, Load or
compiler calls it. An extension is identified by its SignatureId: namespace, name and ordered
labels.

- **`Missing`** is a declaration of the given namespaces that `Resolve` does not find. Every
  declaration is resolved once.
- **`Undeclared`** is a member the registry lists that no declaration of the given namespaces
  covers, also when another namespace of the set declares it: a registry that must offer
  `navigation` alone shows that it offers `arena` too. A registry that cannot list its members has
  none.
- The two are independent. A member that is listed but not resolved is still missing, or
  undeclared; one that resolves but is not listed is neither. A member listed twice is one issue.
- `namespaces` names those the registry is to implement; none means all that the set declares.
  Each is the exact name, such as `navigation.core`, without `:`, and covers neither the
  namespaces below it nor those above it. One given twice counts once. A name the set declares
  nothing in is an invalid argument: the empty text, a misspelled one, one that only stands above
  a declared namespace, and `host` with everything below it, which no schema declares.
- The issues are the missing ones in source order, then the undeclared ones by SignatureId in
  ascending order of Unicode scalars.
- An exception or error of the registry propagates.

Argument and result types are not compared, because a registry knows no types, nor whether a member
is a predicate. What a Bridge gives a function by itself, such as the random generator, is no
argument: neither the declaration nor the registry's list names it.

`SchemaSet.CheckExternalTypes(registry, types)` compares the [external types a schema set
declares](Schemas.md#external-types) with an [external-type registry](#runtime-bindings) in the same
way. An issue names the type and, where it is about one, the constructor and the field or argument.

- **`Missing`** is a declared constructor that `Resolve` does not find, or a declared field that the
  listed definition of the type lacks. A type that the registry does not list and of which it resolves
  no constructor is one issue without either.
- **`Undeclared`** is a listed type, or a field or constructor of a listed type, that no declaration
  has. A listed type outside `types` is undeclared as a whole.
- **`Different`** is a listed field, or an argument of a resolved constructor, whose type fits no
  alternative of its declaration. A definition that names a kind fits a type of that kind. Its unit
  must be that of the declaration; a definition without a unit accepts every unit, so it fits all of
  them and [`unit`](Schemas.md#the-unit-word), and one with a unit never fits `unit`. A definition
  that names a type fits the external type, schema, tag set or named type of that name, the union of
  a named type included, and the built-in type of that name. Flags are a Map. `optional`, `integer`,
  the tags of a closed Tag and the elements of a List are not compared, since a definition has no word for them.
- A registry that cannot list its types is checked for the declared constructors and their arguments only.
  A type that is resolved but not listed, as those of `GesGeometryLibrary`, is too.
- `types` names those the registry is to implement, with or without `:`; none means all that the
  set declares. A name without an external type is an invalid argument.
- The issues are the missing and different ones in source order, for each type its fields and then its
  constructors, then the undeclared ones in ascending order of Unicode scalars of `Type`, `Type.field`
  and `Type(labels)`. An exception or error of the registry propagates.

| Concept | C# | Swift |
| --- | --- | --- |
| check | `IReadOnlyList<GesExtensionIssue> GesSchemaSet.CheckExtensions(IGesExtensionRegistry registry, params string[] namespaces)`, `ArgumentException` for an unknown namespace | `func checkExtensions(_ registry: any GesExtensionRegistry, namespaces: [String] = []) throws -> [GesExtensionIssue]` of `GesSchemaSet`, `GesApiError.invalidArgument` for an unknown namespace |
| issue | `readonly struct GesExtensionIssue` with `Kind` and `Reference`; `enum GesExtensionIssueKind { Missing, Undeclared }` | `struct GesExtensionIssue` with `kind` and `reference`; `enum GesExtensionIssueKind` with `missing` and `undeclared` |
| list | `IReadOnlyList<GesExtensionReference>? IGesExtensionRegistry.References`, a default interface member | `var references: [GesExtensionReference]? { get }` of `GesExtensionRegistry`, with a default |
| check of types | `IReadOnlyList<GesExternalTypeIssue> GesSchemaSet.CheckExternalTypes(IGesExternalTypeRegistry registry, params string[] types)`, `ArgumentException` for an unknown type | `func checkExternalTypes(_ registry: any GesExternalTypeRegistry, types: [String] = []) throws -> [GesExternalTypeIssue]` of `GesSchemaSet`, `GesApiError.invalidArgument` for an unknown type |
| issue of a type | `readonly struct GesExternalTypeIssue` with `Kind`, `TypeName`, `FieldName`, empty without one, and `Constructor` (`GesExternalTypeConstructorReference?`); `enum GesExternalTypeIssueKind { Missing, Undeclared, Different }` | `struct GesExternalTypeIssue` with `kind`, `typeName`, `fieldName`, `constructor`; `enum GesExternalTypeIssueKind` with `missing`, `undeclared` and `different` |
| list of types | `IReadOnlyList<GesExternalTypeDefinition>? IGesExternalTypeRegistry.Types`, a default interface member | `var types: [GesExternalTypeDefinition]? { get }` of `GesExternalTypeRegistry`, with a default |

### ExtensionCall

ExtensionCall is a reusable call-scoped mutable adapter. During Invoke it exposes
borrowed ordered `Arguments`, Host `Context`, `Random`, and `RuntimeLimits`.
Exactly one result may be selected through `SetNothing`, `SetValue`,
`SetBoolean`, `SetInteger`, `SetFloat`, `SetPercentage`, `SetText`, `SetTag`, or
`SetFailure(tag, details)` (Swift `setFailure(_:details:)`), which gives a [failure](#failure-values) (*Since: Unreleased*);
the last setter call is the effective result. Omitting a result produces Nothing.

The callback must not retain the call, arguments, Context, or borrowed values.
An argument view borrowed from the VM's registers ends with its call: reading a
retained view afterwards fails instead of returning another handler's register
contents (C# throws `InvalidOperationException`; Swift reports `count` 0 and
`nothing` for every index). The extension result is written to its destination
register once the callback returns, so a destination that is also an argument
keeps the argument's value while the callback reads it.
Setters are invalid outside an active invocation. Implementations should reuse
the adapter and must not allocate it per hot-path invocation after warmup.
Invoke may throw `ExtensionFaultException` or an unanticipated exception; see
"Diagnostics and failure transport" for the resulting contract.

## External-type API

### Type definitions

`ExternalTypeDefinition` is immutable normalized data containing a type name,
ordered unique fields, and ordered unique constructor signatures.
`ExternalTypeFieldDefinition` and `ExternalTypeParameterDefinition` each contain
a normalized name and exactly one portable type description: builtin kind plus
unit, or custom type name. `ExternalTypeConstructorDefinition` contains type name,
ordered unique parameters, and derived SignatureId.

A Vector or Point declaration without a unit constraint preserves the supplied
spatial value's unit, and a Number declaration (`Float` without a unit, or with
the unit none) preserves a Quantity's unit while it makes the value binary64. An
explicit non-none unit overrides that unit without rescaling components. This
applies equally to constructor arguments, direct field reads, and fields
materialized by conversion to Map. A missing unit constraint must never silently
strip an existing unit.

Constructor arguments and field values follow their declared builtin type before
a constructor or script sees them. This applies equally to direct field reads
and fields materialized by conversion to Map, so a field declared
`Float<Watt>` reads an integer `3` as `3W` and a Tag field reads Text `'turret'`
as `#turret`. A field declared with a custom type name keeps its value.
Nothing stays Nothing under every declared type, for constructor arguments and
field values alike; it is never converted into a value of that type, such as
the Tag `#nothing`, Text `nothing` or Boolean `false`. A Tag value keeps its name
under a Tag declaration. A [failure](Language.md#declared-types-and-failures) as a constructor argument is the result of the script's
call, and the constructor is not called (*Since: Unreleased*).

Construction copies sequences and rejects null entries, duplicate fields,
duplicate constructor signatures, duplicate parameter labels, constructors for
another type, and constructor parameters that are not declared fields.
The resulting field, constructor, and parameter views must not expose mutable
backing storage through collection adapters or auxiliary collection APIs.

### Runtime bindings

`ExternalTypeConstructorReference` is immutable normalized type name plus ordered
argument labels and canonical SignatureId. It copies labels and exposes only
immutable views, so caller mutations and collection adapters cannot change the
reference or make its labels disagree with SignatureId. `CreateSignatureId` is
a pure canonical formatter.

`ExternalTypeRegistry.Resolve(reference) -> Optional<ExternalTypeConstructor>`
runs during Host.Load. Absence or a returned constructor whose `Definition`
does not exactly match the import causes a stable link failure.

**Since: Unreleased:** `ExternalTypeRegistry.Types -> Optional<List<ExternalTypeDefinition>>` lists the
types the registry offers, in no particular order, under the rules of `ExtensionRegistry.References`:
its default is absence, which says that the registry cannot list them, and only the [registry
check](#registry-check) reads it. A registry in front of another one lists the types of both, or
gives absence when the other cannot. The Bridge registries list their types. `GesGeometryLibrary` lists what
the registry behind it lists, without the types it answers itself.

`ExternalTypeConstructor.Invoke(call)` is synchronous. The call exposes borrowed
ordered Arguments. `SetExternalValue(value)` accepts only the expected declared
type; mismatch becomes a runtime diagnostic and Nothing. `SetNothing()` rejects
construction without throwing a script exception. Omitting a result also yields
Nothing. The call object and arguments must not be retained.

`ExternalValue.Definition` identifies the declarative type; it is immutable, and all values
of a type should share one. `GetField(name)`
returns a Value or absence. It must be synchronous and deterministic for an
immutable logical external value during one handler; between handlers its fields may
change. The runtime keeps no field value: a script's field read runs that field's
getter and no other, and each conversion to Map, JSON or schema encoding runs all of
them again, in declaration order. The first failing declared field therefore decides the
failure, and a field without a value is left out. Platform object identity, reflection, and lifetime management are adapter
responsibilities.

## Handle API

> **Since: 0.7.0**

[Handles](Language.md#handles) refer to objects outside the host. Their types come from schema sources; the compiler
receives the declarations, the host one resolver per type that reads state. Contract:
[Host runtime](HostRuntime.md#handles).

| Concept | C# | Swift |
| --- | --- | --- |
| handle value | `sealed class GesHandle` with `TypeName`, `Id`, `Version`, `Ref`, `Part`, `HasPart`, `IsKeyed`, `HasVersion`, `Projection` (the projection name or empty), `static Create(typeName, id)`, `Create(typeName, id, version)`, `CreateAttached(typeName, root, part)`, `CreateKeyed(typeName, root, part, version)`, `WithVersion(version)`, `WithProjection(projection)`, `static Parse(text)`, `ToString()`; `IEquatable<GesHandle>`, `IComparable<GesHandle>` | `final class GesHandle` with `typeName`, `id`, `version`, `ref`, `part`, `hasPart`, `isKeyed`, `hasVersion`, `projection`, `init(typeName:id:version:)`, `init(typeName:attachedTo:part:)`, `init(typeName:keyedBy:part:version:)`, `withVersion(_:)`, `withProjection(_:)`, `init(parsing:) throws`, `description`; `Hashable`, `Comparable`, `Sendable` |
| value | `GesValue.GesHandle(handle)`, `ValueKind == GesBytecodeTypeKind.Handle`, `Handle` (null for another kind) | `GesValue.handle(_:)`, `kind == .handle`, `handleValue` |
| fixed hashes | `readonly struct GesHash20`, `GesHash32` with `static Parse(hex)`, `FromBytes(span)`, `CopyTo(span)`, `ToString()` (lowercase hex), equality and order by bytes | `struct GesHash20`, `GesHash32` with `init?(hex:)`, `init?(bytes:)`, `bytes`, `description`, `Hashable`, `Comparable`, `Sendable`, `Codable` |
| handle type | `sealed class GesHandleType` with `Name`, `StateName`, `Id` and `Part` (`GesHandleKey` or null), `Version` (`GesHandleVersionKind`), `Root` (`GesHandleType` or null), `IsKeyed`, `HasState`, `Projections` (the [projections](Schemas.md#projections) of the state schema, `IReadOnlyList<GesSchema>` in name order), `Hash`, `LinkHash`, `ExtensionHash` *(Since: Unreleased)*, `CanonicalForm`, and *(Since: 0.7.0)* the [change policy](Schemas.md#handles) `Conflicts` (`GesConflictPolicy`: `Reject`, `Keep`), `MaxConflicts` (the `max` of `conflicts keep`, 64 by default, 0 for `Reject`) and `ForbidsOverwrite`, and the [removal policy](Schemas.md#handles) `OnRemove` (`GesRemovePolicy`: `Keep`, `Cascade`, `Restrict`; `Cascade` for an attached type) | `final class GesHandleType` with `name`, `stateName`, `id`, `part`, `version`, `root`, `isKeyed`, `hasState`, `projections`, `hash`, `linkHash`, `extensionHash`, `canonicalForm`, `conflicts` (`GesConflictPolicy`: `.reject`, `.keep`), `maxConflicts`, `forbidsOverwrite`, `onRemove` (`GesRemovePolicy`: `.keep`, `.cascade`, `.restrict`) |
| id of a value *(Since: 0.7.0)* | `GesHandle GesHandleType.CreateHandle(GesValue value)`, `GesValue GesHandleType.IdValue(GesHandle handle)`, both throwing `ArgumentException` | `GesHandleType.handle(_:) throws -> GesHandle`, `idValue(_:) throws -> GesValue`, both throwing `GesApiError.invalidArgument` |
| key description | `readonly struct GesHandleKey` with `IsText`, `Minimum`, `Maximum` (integer) or `MaxLength` (Text), and *(Since: 0.7.0)* `Takes(GesValue)`, whether a value is a key of this form | `struct GesHandleKey` with `isText`, `minimum`, `maximum`, `maxLength`, `takes(_:)` |
| version kinds | `enum GesHandleVersionKind { None, Revision, Sha1, Sha256, GesHash }` | `enum GesHandleVersionKind` with the same cases |
| from schemas | `GesSchemaSet.HandleTypes`, `HandleType(name)` | `GesSchemaSet.handleTypes`, `handleType(_:)` |
| compiler *(Since: Unreleased)* | `GesProgramBuilder.WithSchemas(schemas)` and `WithImports("@Name", ...)`, see [imports](#imports) | `withSchemas(_:open:)`, `withImports(_:)` |
| [access marks](#access-marks) *(Since: Unreleased)* | `GesProgramBuilder.WithHandleAccess(access, params names)` with `enum GesHandleAccess { Unknown, Writable, AcceptsChanges, ReadOnly, Cached }` | `withHandleAccess(_:for:)`, `enum GesHandleAccess` with `unknown`, `writable`, `acceptsChanges`, `readOnly`, `cached` |
| enumerable types | `GesProgramBuilder.WithEnumerableHandleTypes(names)`, `Warnings` (`IReadOnlyList<GesDiagnostic>`) *Since: 0.7.0.* | `withEnumerableHandleTypes(_:)`, `warnings` |
| resolver | `interface IGesHandleResolver` with `Resolve(GesHandleResolveCall call)` and `ResolveRef(GesHandle handle)` returning a version `GesValue`, `ResolveMany(GesHandleResolveBatch batch)`, `Handles(GesHandle? root)` returning `IReadOnlyList<GesHandle>?`, `Enumerate(GesHandle? root)` returning `IEnumerable<(GesHandle Handle, GesValue State)>?`, `HasViews` and `Handles(GesHandle? root, string projection)` for [several views](HostRuntime.md#several-views) *(Since: 0.7.0)*, `Authority` returning `GesHandleAuthority`, `Contains(GesHandle handle)` returning `bool?` and `ResolveCurrent(GesHandleResolveBatch batch, IGesHandleWaiter waiter)`, all but the first two with a default implementation | `protocol GesHandleResolver` with `resolve(_:) throws`, `resolveRef(_:) throws -> GesValue`, `resolveMany(_:) throws`, `handles(root:) throws -> [GesHandle]?`, `enumerate(root:) throws -> GesHandleEnumeration?` (a struct over a throwing `next()`, made from a closure or a `Sequence` of entries), `hasViews` and `handles(root:projection:) throws -> [GesHandle]?` *(Since: 0.7.0)*, `authority`, `contains(_:) throws -> Bool?` and `resolveCurrent(_:waiter:) throws`, all but the first two with a default implementation in a protocol extension |
| authority | `enum GesHandleAuthority` with `Authoritative` and `Cache` | `enum GesHandleAuthority` with `authoritative` and `cache` |
| waiter | `interface IGesHandleWaiter` with `Arrived()` | `protocol GesHandleWaiter: AnyObject` with `arrived()` |
| resolve call | `sealed class GesHandleResolveCall` with `Handle`, `HandleType`, `Projection` (`GesSchema` or null), `Party` (0 for the local host), `Repeated`, `SetState(record)`, `SetState(record, version)`, `SetState(model)`, `SetState(model, version)`, `Model` (`IGesModel` or null), `HeldVersion`, `PartyValues` (a Map, empty without party values), `SetUnchanged()`, `Unchanged`, a public constructor `(handle, handleType, projection = null, party = 0, heldVersion = default, partyValues = default)` for native callers, `SetDocument(text)`, `SetDocument(text, version)`, `SetMissing()`, `SetNotVisible()`, `SetPending()` | `final class GesHandleResolveCall` with `handle`, `handleType`, `projection`, `party`, `isRepeated`, `setState(_:version:)` for a Record or a `GesModel`, `model(as:)`, `heldVersion`, `partyValues`, `setUnchanged()`, `isUnchanged`, `init(handle:handleType:projection:party:heldVersion:partyValues:)`, `setDocument(_:version:)`, `setMissing()`, `setNotVisible()`, `setPending()` |
| model | `interface IGesModel` with `SchemaName`, `SchemaHash`, `ToGesValue()` and `ToStoredValue()`, which generated models with values implement *Since: 0.7.0.* | `protocol GesModel` with `static var schemaName`, `static var schemaHash`, `toGesValue()`, `toStoredValue()` and `init(gesValue:) throws(GesWireError)` |
| message model | `interface IGesMessageModel` with `MessageName`, `SchemaHash` and `ToMessage()`, which generated [message models](Schemas.md#generic-code-over-models) implement *Since: 0.7.0.* | `protocol GesMessageModel` with `static var messageName`, `static var schemaHash`, `init(message:) throws(GesWireError)` and `toMessage()` |
| model readers | `abstract class GesModelReader<TModel>` with `SchemaName`, `SchemaHash` and `Read(GesValue)`, and `abstract class GesMessageModelReader<TModel>` with `MessageName`, `SchemaHash` and `Read(GameEventScriptMessage)`, both with a protected constructor `(name, schemaHash)`; every generated model declares its own as the static field `ModelReader`, since a C# interface cannot require a static member here *Since: 0.7.0.* | the protocols' initializers |
| resolve batch | `sealed class GesHandleResolveBatch` with `Count` and `this[index]` returning a `GesHandleResolveCall` | `final class GesHandleResolveBatch` with `count` and `subscript(_:)` |
| host builder | `WithHandleResolver(type, resolver)` | `withHandleResolver(_:for:)` |
| refs | `GameEventScriptHost.ResolveRef(handle)` returning `GesHandle?` | `GameEventScriptHost.resolveRef(_:) throws -> GesHandle?` |
| content hash | `static GesSchemaValues.ContentHash(handleType, state)` returning `GesHash32`; throws `GesWireException` (`wire.typeMismatch`, `wire.missingField`) for a state the state schema does not accept | `GesSchemaValues.contentHash(_:state:) throws` returning `GesHash32` |
| projections | `static GesSchemaValues.Project(projection, state)` returning the Record of the projection, or Nothing for a state outside a filtered projection; `ContentHash(handleType, projection, state)` returning `GesHash32?` for the version of a projected handle, null outside the filter | `GesSchemaValues.project(_:state:) throws`, `contentHash(_:projection:state:) throws` returning `GesHash32?` |

- `GesHandle` is immutable. `Id` and `Part` are an integer Number or a Text; `Version` is an integer Number for a
  revision, Bytes for a hash, and Nothing without one; `Ref` is a Tag or Text from a document, otherwise Nothing; a
  handle carries at most one of version and ref. An attached handle's `Id`, `Version` and `Ref` are its root's and `Part` is
  its part; `CreateAttached` takes them from a root handle. A keyed handle's `Id` is its root's id, `Part` its
  part (Nothing for a part-less keyed type) and `Version` its own; `CreateKeyed` takes the id from a root handle
  and ignores the root's version. `IsKeyed` tells the two apart; that of a handle type is also set for a [lease type](Schemas.md#leases). `HasPart` is set for every handle with a root. A handle names no root type, because its text form does
  not: the compiler supplies the root type of `h.root` from the schema set. The factories check the text form's rules, that an integer id fits Int64,
  and that a version is an integer or 20 or 32 bytes; they do not consult a declaration. Equality, hashing and order
  follow [Language](Language.md#handles) and ignore version and ref.
- `Parse` reads the [text form](Language.md#handle-text-form), refs included, and throws `ArgumentException`
  (Swift `GesApiError.invalidArgument`) for anything else; `ToString` writes the canonical form.
- `GesHandleType` is the declarative description of one `handle` declaration of a schema set; `Hash` is its
  [canonical hash](Schemas.md#canonical-form) and `LinkHash` the link hash that also covers the state schema's hash.
  A [stateless](Schemas.md#handles) type has `HasState` false, an empty `StateName` and its `Hash` as `LinkHash`.
  Neither covers [added fields](Schemas.md#added-fields) of the state, which `ExtensionHash` shows.
  [Imports](Language.md#imports) make their names and state schemas known to the compiler, those of the host and those of the sources
  alike (*Since: Unreleased*); a name the compilation uses that nothing imports is `validate.unknownHandleType`. The Program keeps only the
  name and link hash.
- `CreateHandle` makes the handle of an [id of several values](Schemas.md#ids-of-several-values) from a List, or from a Map or a
  Record of the id's schema: it fills in the default of a field that is missing or `nothing`, rounds each number to its step, sorts every List, drops its repeats and
  writes the canonical text. `IdValue` reads that text back as the List or the Record, whose absent optional fields are
  `nothing`. For a Number or Text id both take and give that value. A type with a root and without a part uses the root's
  id; of a type with a part `CreateHandle` is an invalid argument, and the part's handle comes from `CreateKeyed` or
  `CreateAttached` of the root's. A value the id does not take, a field the schema does not have and a handle of another type or
  with a text that is no id are invalid arguments. The `Id` of such a type is a `GesHandleKey` with `IsText` and the longest canonical
  text as `MaxLength`; its `Takes` holds only for the canonical text of a value, for another key an integer Number in the range
  or a Text of at most `MaxLength` UTF-8 bytes. [Generated handles](Schemas.md#ids-of-several-values) of such a type hold the
  canonical text as `IdText` and convert through these members.
- `WithHandleResolver` registers one resolver per type; a type that already has a source is an invalid argument
  ([handle sources](#handle-sources)). Load links
  against these registrations as [Host runtime](HostRuntime.md#handles) describes. A resolver call is synchronous, and
  neither the call nor its arguments may be retained. `SetState` takes a Record of the state schema or a generated
  [model](HostRuntime.md#model-answers), `SetDocument`
  `.gesd` text; the version is an integer Number or Bytes. A version other than Nothing for a type without
  `versioned by` is an invalid argument at the call (C# `ArgumentException`, Swift `GesApiError.invalidArgument`,
  [versions](HostRuntime.md#handles)) *(Since: 0.7.0)*. Not calling any of the three, calling two of them, or
  throwing ends the read as `runtime.invalidHandleState` or `runtime.handleResolveFailed`; a fatal runtime failure
  (C# `GesFatalRuntimeException`, Swift `GesFatalRuntimeError`) propagates unchanged, as for extensions.
- A resolver's `ResolveRef` returns the version of the ref's current object, or Nothing when it knows no such ref. Its
  default implementation, for resolvers of types without refs, throws `InvalidOperationException` (Swift
  `GesApiError.invalidOperation`) naming the type; the host reports that as a resolver failure.
- `Projection` names the [projection](Schemas.md#projections) a script reads through, null (Swift nil) for the full
  view; a resolver may set the full state or the projection's state, the host [narrows](HostRuntime.md#handles) a full
  state. `Party` names the asking party, 0 for the local host and otherwise the network party a projection is assigned
  to. `SetNotVisible()` answers that the party may not see the object; the read behaves like a missing state.
  `WithProjection` returns a handle that reads through a projection; `Projection` is part of neither equality, order,
  hash nor text form.
- `Authority`, `Contains` and `ResolveCurrent` follow [resolver authority](HostRuntime.md#resolver-authority) and
  [resolved arguments](HostRuntime.md#resolved-arguments). `ResolveCurrent` may answer a call with `SetPending()`
  (Swift `setPending()`) and keep the waiter until the answer arrives; its default calls `ResolveMany`. *Since: 0.7.0.*
- `ResolveMany` receives the uncached handles of one type and projection of a List in the current message, the read
  handle first; its default calls `Resolve` for each call in order. Every call of the batch follows the rules of a
  single call; an exception ends only the read of the first handle, the others stay unresolved.
- `Handles` lists the objects of a type for a [store read](Language.md#stores): with a null root (Swift nil) all of
  them, with a root the parts of that root. Its default returns null (Swift nil), so the type is not enumerable and a
  store read yields Nothing. `GesStore` lists all its entries and no parts. The host checks the list as
  [Host runtime](HostRuntime.md#stores) describes. *Since: 0.7.0.*
- `Enumerate` lists the same objects with their full states in ascending key order, for a read of states without one
  resolve call per object; its default returns null (Swift nil), and the host lists through `Handles`. The host takes
  the entries one at a time, shares one enumeration among the reads of a type and root and disposes the enumerator
  (Swift: releases the `GesHandleEnumeration`) when it completes, fails, the last lazy read ends early or the
  invocation ends. Swift's `GesHandleEnumeration` wraps a throwing `next()`, made from a closure or a `Sequence`, so
  a source can fail mid-way like a C# enumerator. `GesStore` enumerates unless it is a view of a network cache. The host checks the entries as
  [Host runtime](HostRuntime.md#stores) describes. *Since: 0.7.0.*
- `WithEnumerableHandleTypes` names the handle types whose resolver lists its objects; a store read of another type
  compiles with the warning `validate.handleTypeNotEnumerable` in `Warnings`, which hold the warnings of the last
  `Validate` or `Compile` call. Without the call every type counts as enumerable. *Since: 0.7.0.*
- The host's `ResolveRef` returns the handle with the version the type's resolver returns for its ref, the handle itself
  if it carries none, and null (Swift nil) when the resolver returns Nothing. A type without a resolver, a resolver
  result that is not a valid version, and a resolver failure throw `GesHandleException` (Swift `GesHandleError`) with
  the stable code `runtime.handleResolveFailed`; a fatal runtime failure propagates unchanged.
- `Receive` and a native handler's `Emit` and `Publish` throw `GesWireException` (Swift: the methods are
  `throws(GesWireError)`) with `wire.unresolvedRef` and the path `Message.label` (the index for an unlabeled argument)
  for a message whose argument holds a handle with a ref, as [Host runtime](HostRuntime.md#handles) requires.

### Handle sources

> **Since: 0.7.0**

[Sources](HostRuntime.md#sources) decide which external handle types a host [owns](Language.md#ownership).

| Concept | C# | Swift |
| --- | --- | --- |
| host's own storage | `GesHostBuilder.WithHandleStorage(type)` | `withHandleStorage(_:) throws` |
| writable source | `GesHostBuilder.WithHandleSource(type, source)` with `interface IGesHandleSource : IGesHandleResolver` and `Commit(IReadOnlyList<GesHandleChange> changes)` | `withHandleSource(_:for:) throws` with `protocol GesHandleSource: GesHandleResolver` and `commit(_:) throws` |
| change | `readonly struct GesHandleChange` with `Kind`, `Handle`, `State`, `Projection` (the [view](HostRuntime.md#several-views) the entry changed in, *Since: 0.7.0*) and the constructors `(kind, handle)`, `(kind, handle, state)` and `(kind, handle, state, projection)`; `enum GesHandleChangeKind { Created, Changed, Removed }` | `struct GesHandleChange` with `kind`, `handle`, `state`, `projection`, `init(kind:handle:state:projection:)`; `enum GesHandleChangeKind` with `created`, `changed`, `removed` |
| reports | `GameEventScriptHost.ReportChanges(changes)` | `reportChanges(_:) throws` |
| watches | `IGesHandleResolver.WatchesChanged(host)` (default nothing), `GameEventScriptHost.IsWatched(typeName)`, `WatchedHandles(typeName)` returning `IReadOnlyList<GesHandle>?` | `watchesChanged(_:) throws` (default nothing), `isWatched(_:)`, `watchedHandles(_:)` returning `[GesHandle]?` |
| store listener *(Since: 0.7.0)* | `GesHostBuilder.WithStoreListener(type, listener)` with `interface IGesStoreListener { void StoreChanged(typeName, created, changed, removed) }` ([store listeners](HostRuntime.md#store-listeners)) | `withStoreListener(_:for:) throws` with `protocol GesStoreListener` and `storeChanged(_:created:changed:removed:) throws` |
| commit writer *(Since: Unreleased)* | `GesHostBuilder.WithCommitWriter(writer, keepsTexts = true)` with `interface IGesCommitWriter { void Write(GesStorageCommit commit) }` ([commit writer](HostRuntime.md#commit-writer)) | `withCommitWriter(_:keepsTexts: = true) throws` with `protocol GesCommitWriter: AnyObject` and `write(_:) throws` |
| commit *(Since: Unreleased)* | `sealed class GesStorageCommit` with `Host`, `Kind`, `TransactionId`, `Author`, `Types` (`IReadOnlyList<string>`), `Changes` (`IReadOnlyList<GesCommitChange>`), `PrintStores(types = null, format = null)` and `byte[] PrintStoresUtf8(types = null, format = null)`; `enum GesStorageCommitKind { Block, ChangeRequest, Compensation, Load }` | `final class GesStorageCommit` with `host`, `kind`, `transactionId`, `author`, `types` (`[String]`), `changes` (`[GesCommitChange]`), `printStores(_:format:) throws` and `printStoresUtf8(_:format:) throws -> [UInt8]`; `enum GesStorageCommitKind` with `block`, `changeRequest`, `compensation`, `load` |
| committed change *(Since: Unreleased)* | `readonly struct GesCommitChange` with `Kind` (`GesHandleChangeKind`), `Handle`, `State` and `Revision` (`long`) | `struct GesCommitChange` with `kind`, `handle`, `state`, `revision` (`Int64`) |
| host library | `static class GesHostLibrary` with `Namespace`, `Types`, `Extensions(next)` | `enum GesHostLibrary` with `namespace`, `types`, `extensions(next:)` |

- A type takes one registration: `WithHandleResolver`, `WithHandleStorage` and `WithHandleSource` throw
  `ArgumentException` (Swift `GesApiError.invalidArgument`) for a type that already has one, an internal type, the
  type `Transaction`, and, for the latter two, a stateless type. `WithHandleStorage` also refuses SHA versions,
  `WithHandleSource` a source whose `Authority` is not `Authoritative`.
- `Commit` receives the changes of one committed block for the source's type in key order, valid only during the call,
  each with its normalized state (Nothing for `Removed`). Throwing rejects the block with `#sourceFailed` and changes nothing.
  A `GesFatalRuntimeException` (Swift `GesFatalRuntimeError`) propagates, as from a [commit writer](HostRuntime.md#commit-writer).
- `ReportChanges` copies one batch and ignores versions, refs and projections of its handles; an empty batch does
  nothing. A change of a type without a native source (the host's own storage included) and a change without a handle
  are invalid arguments. A report state is always Nothing: the host reads the new states from the source.
- `WatchedHandles` lists the watched entries and roots distinct and in key order, empty when nothing is watched and
  null (Swift nil) when a send or a store subscription watches the whole store. `IsWatched` and `WatchedHandles` count
  the subscriptions of the host's own types like watches. A throwing `WatchesChanged` is reported to the observer.
- `WithStoreListener` takes several listeners per type the host owns, called in registration order, and throws
  `ArgumentException` (Swift `GesApiError.invalidArgument`) for the same listener object twice for one type, the type
  `Transaction`, and a type with a change route or a cache resolver; `WithChangeRoute` and `WithHandleResolver` with a
  cache resolver refuse a type with a listener. The key lists are valid only during the call. A throwing listener is
  reported to the observer as `runtime.storeListenerFailure`, leaves the commit in place, and the next listener is still
  called. `Reset()` without the storage reports the emptied entries as removed.
- `WithCommitWriter` takes one writer for the types of `WithHandleStorage`; a second registration, the same object included,
  throws `ArgumentException` (Swift `GesApiError.invalidArgument`), and a builder without such a type accepts it. `keepsTexts` says whether the prints of a commit keep the
  [texts of the entries](HostRuntime.md#commit-writer), which changes no text. The commit is
  valid only during `Write`: afterwards its members and, in C#, the lists it gave throw `InvalidOperationException`; in Swift its
  properties trap, `printStores` and `printStoresUtf8` throw `GesApiError.invalidOperation`, and the arrays may be kept. `PrintStores` of the
  commit throws the same `GesDocumentException` (Swift `GesDocumentError`) as the host's for a document over its limits. `PrintStoresUtf8`
  gives the UTF-8 bytes of the text `PrintStores` gives for the same arguments, without a byte order mark, and throws the same errors; the
  bytes belong to the caller. During `Write`, and during the
  `Commit` of a native source, `ExecuteFrame`, `RunToCompletion`, `Start`, `Reset`, `LoadStores`, `PrintStores` and
  `SnapshotStores` of the host are refused like in its other callbacks.
- `GesHostLibrary` offers `:host.storage()` ([Language](Language.md#standard-host-library)): `Extensions` goes to the host
  in front of its own registry. The compiler knows the library by an import of the module [`ges.host`](Schemas.md#modules-of-ges) (*Since: Unreleased*);
  without it a `host` call is `validate.undeclaredExtension`. The Bridge extension registries reject an extension in the
  namespace `host` or one below it, such as `host.time`, at registration with `ArgumentException` (Swift
  `GesApiError.invalidArgument`), and `Extensions` never asks the registry behind it for one.
- `GesHandleAccess` marks what the compiler assumes of the given types: `ReadOnly` makes a block that writes one
  `validate.invalidVerb`; `Writable`, `AcceptsChanges` and `Unknown` compile it, and the host decides at commit, where a
  block on an `AcceptsChanges` type sends a [change request](#change-requests).
  `Cached` marks a cache of another host's store: a block that writes it is `validate.invalidVerb` and a change request
  handler for it `validate.invalidChangeRequestHandler`.

### Reading the storage

> **Since: 0.7.0**

[Reading the storage](HostRuntime.md#reading-the-storage) of the types a host stores itself.

| Concept | C# | Swift |
| --- | --- | --- |
| resolver | `IGesHandleResolver GameEventScriptHost.StorageResolver(GesHandleType type)` | `storageResolver(_:) throws(GesApiError) -> any GesHandleResolver` |
| one entry | `GesStoredEntry? StoredState(GesHandle handle)` | `storedState(_:) throws(GesApiError) -> GesStoredEntry?` |
| entries | `IEnumerable<GesStoredEntry> StoredEntries(GesHandleType type, GesHandle? root = null)` | `storedEntries(_:root:) throws(GesApiError) -> GesStoredEntries` |
| entry | `readonly struct GesStoredEntry` with `Handle`, `State` | `struct GesStoredEntry` with `handle`, `state` |
| sequence | — | `struct GesStoredEntries: Sequence` with `Iterator` |

- A type without `WithHandleStorage` in the host is `ArgumentException` (Swift `GesApiError.invalidArgument`); a null
  type or handle is `ArgumentNullException`.
- Going on with an enumeration after its type changed throws `InvalidOperationException`; the Swift iterator traps.

### Change requests

> **Since: 0.7.0**

[Change requests](HostRuntime.md#change-requests) let another party write the types a host owns.

| Concept | C# | Swift |
| --- | --- | --- |
| request | `sealed class GesChangeRequest(author, transaction, operations, overwrite = false, key = default)` with `Author`, `Transaction`, `Operations`, `Overwrite`, `Key` (Nothing for none; an invalid key throws `ArgumentException`) | `struct GesChangeRequest` with `init(author:transaction:operations:overwrite:key:) throws` (overwrite defaults to false, key to nil), `author`, `transaction`, `operations`, `overwrite`, `key` (`GesValue?`) |
| operation | `sealed class GesChangeOperation(verb, typeName, entry, path, operand, base = null, projection = "")` with the same properties, `Path` (`string?`) naming the [place in the state](HostRuntime.md#change-paths), such as `card.bio` or `tags[2]`, null for the whole entry, `Projection` naming the [view](Network.md#rights-to-change) the operation goes through, empty for none *(Since: 0.7.0)*; `enum GesChangeVerb { Set, Add, Subtract, Scale, Raise, Lower, Append, RemoveFirst, Remove, RemoveAll }` | `struct GesChangeOperation` with `init(verb:typeName:entry:path:operand:base:projection:) throws` and `path` (`String?`) (operand defaults to Nothing, base defaults to nil, projection to `""`); `enum GesChangeVerb` with the lower-camel-case cases |
| base *(Since: 0.7.0)* | `sealed class GesChangeBase : IEquatable<GesChangeBase>` with static `Absent`, `FromBytes(ReadOnlySpan<byte>)` (at most `MaxBytes` = 8, else `ArgumentException`), `FromHash(ulong)`, `Kind` (`GesChangeBaseKind`: `Absent`, `Bytes`, `Hash`), `Bytes` and `Hash` ([change bases](HostRuntime.md#change-bases)); static `Of(GesHandleType type, GesValue state, string? path = null)` computes a base from a read state as a host does, `null` where none exists, `ArgumentException` for a text that is no change path, a type without state or a whole-entry base of a Record of another type or of a Map or Record that lacks a stored field other than an optional one | `struct GesChangeBase: Hashable, Sendable` with static `absent`, `init(bytes:) throws` (at most `maxBytes` = 8), `init(hash:)`, `kind` (`GesChangeBaseKind`: `.absent`, `.bytes`, `.hash`), `bytes` and `hash`; `init?(of:state:path:) throws` (path defaults to nil) computes a base, nil where none exists, `GesApiError.invalidArgument` for the argument errors of C# |
| check *(Since: 0.7.0)* | `static class GesChangeCheck` with `Check(GesChangeRequest request, IGesChangeReader reader)` returning `GesChangeCheckResult` ([change checks](HostRuntime.md#change-checks)); `interface IGesChangeReader { GesHandleType? HandleType(string typeName); IGesHandleResolver Resolver(GesHandleType type); }`; `sealed class GesChangeCheckResult` with `Accepted`, `Reason`, `Changes` (`IReadOnlyList<GesChangeEntry>`) and `Issues` (`IReadOnlyList<GesChangeIssue>`); `ArgumentNullException` for a null argument, `InvalidOperationException` for a reader that answers a type of another name or no resolver, `GesFatalRuntimeException` from a failing resolver | `enum GesChangeCheck` with `static check(_:reader:) throws -> GesChangeCheckResult`; `protocol GesChangeReader` with `handleType(_:) -> GesHandleType?` and `resolver(for:) -> any GesHandleResolver`; `struct GesChangeCheckResult` with `accepted`, `reason`, `changes` (`[GesChangeEntry]`) and `issues` (`[GesChangeIssue]`); `GesApiError.invalidOperation` for a reader that answers a type of another name, a `GesFatalRuntimeError` from a failing resolver |
| submit | `GameEventScriptHost.SubmitChangeRequest(request, sink)` with `interface IGesChangeAnswerSink { ChangeAnswered(request, answer) }` | `submitChangeRequest(_:sink:)` with `protocol GesChangeAnswerSink` and `changeAnswered(_:answer:)` |
| answer | `sealed class GesChangeAnswer` with `TransactionId`, `Status`, `Reason`, `Detail`, `Conflicts` (the [parked conflicts](HostRuntime.md#parked-conflicts), 0 unless `Conflict`), `Issues`; `enum GesChangeStatus { Applied, Rejected }` | `struct GesChangeAnswer` with `transactionId`, `status`, `reason`, `detail`, `conflicts`, `issues`; `enum GesChangeStatus` with `applied`, `rejected` |
| issue *(Since: 0.7.0)* | `readonly struct GesChangeIssue(int operation, string? detail = null) : IEquatable<GesChangeIssue>` with `Operation` and `Detail` ([answer issues](HostRuntime.md#answer-issues)); `ArgumentOutOfRangeException` for a negative operation, `ArgumentException` for a detail that is no tag name | `struct GesChangeIssue: Hashable, Sendable` with `init(operation:detail:) throws` (detail defaults to nil), `operation`, `detail`; `GesApiError.invalidArgument` for the argument errors of C# |
| issue at a place *(Since: 0.7.0)* | `readonly struct GesChangePlaceIssue(GesHandle entry, string? path = null, string? detail = null) : IEquatable<GesChangePlaceIssue>` with `Entry`, `Path` (null for the whole entry) and `Detail`; `GesChangeRequest.IssuesAt(IReadOnlyList<GesChangePlaceIssue> places)` returning the `IReadOnlyList<GesChangeIssue>` they concern ([issues at places](HostRuntime.md#issues-at-places)), for `Reject(reason, detail, issues)` or `AnswerChange`; `ArgumentNullException` for a null entry or list, `ArgumentException` for a path that is no [change path](HostRuntime.md#change-paths), a detail that is no tag name, a default place and a place on an entry no operation is on | `struct GesChangePlaceIssue: Hashable, Sendable` with `init(entry:path:detail:) throws(GesApiError)` (path and detail default to nil), `entry`, `path`, `detail`; `GesChangeRequest.issues(at:) throws(GesApiError) -> [GesChangeIssue]`; `GesApiError.invalidArgument` for the argument errors of C# |
| decision | `sealed class GesChangeDecision` with `Accept`, `Reject(reason, detail = null, issues = null)`, `Accepted`, `Reason`, `Detail`, `Issues` | `struct GesChangeDecision` with `accept`, `reject(_:detail:issues:) throws`, `accepted`, `reason`, `detail`, `issues` |
| validator | `GesHostBuilder.WithChangeValidator(type, validator)` with `interface IGesChangeValidator { GesChangeDecision? Validate(typeName, request) }` | `withChangeValidator(_:for:) throws` with `protocol GesChangeValidator` and `validate(_:request:) throws -> GesChangeDecision?` |
| participant | `GesHostBuilder.WithChangeParticipant(type, participant)` with `interface IGesChangeParticipant { GesChangeDecision? Decide(proposal) }` | `withChangeParticipant(_:for:) throws` with `protocol GesChangeParticipant` and `decide(_:) throws -> GesChangeDecision?` |
| proposal | `sealed class GesChangeProposal` with `TransactionId`, `Author`, `Transaction`, `Request`, `Changes`; `sealed class GesChangeEntry` with `Entry`, `Current`, `Proposed`, `Fields` | `struct GesChangeProposal` with `transactionId`, `author`, `transaction`, `request`, `changes`; `struct GesChangeEntry` with `entry`, `current`, `proposed`, `fields` |
| later answer | `GameEventScriptHost.AnswerChangeRequest(transactionId, decision)` returning `bool`; `ArgumentException` for an issue whose operation the pending request does not have | `answerChangeRequest(_:decision:) throws -> Bool` |
| timeout | `GesHostBuilder.WithChangeRequestTimeout(microseconds)` | `withChangeRequestTimeout(_:)` |
| pending limit | `GesRuntimeLimits.MaxPendingTransactions`, 64 by default | `maxPendingTransactions` |
| route | `GesHostBuilder.WithChangeRoute(type, route)` with `interface IGesChangeRoute { void Send(transactionId, key, operations, overwrite) }` (key Nothing for none) | `withChangeRoute(_:for:) throws` with `protocol GesChangeRoute` and `send(_:key:operations:overwrite:) throws` (key nil for none) |
| owner's answer | `GameEventScriptHost.ReceiveChangeAnswer(transactionId, reason, detail = null, conflicts = 0, issues = null)` returning `bool` | `receiveChangeAnswer(_:reason:detail:conflicts:issues:) throws -> Bool` (issues default to empty) |
| compensation window | `GesHostBuilder.WithCompensationWindow(microseconds)` (0 or less, the default, keeps nothing) | `withCompensationWindow(_:)` |
| compensation images | `GesRuntimeLimits.MaxCompensationImages`, 4096 by default | `maxCompensationImages` |
| compensation request | `sealed class GesCompensationRequest(author, transaction, typeName, projection = "")` with `Author`, `Transaction`, `TypeName`, `Projection` | `struct GesCompensationRequest` with `init(author:transaction:typeName:projection:) throws` (projection defaults to `""`), `author`, `transaction`, `typeName`, `projection` |
| compensate | `GameEventScriptHost.CompensateChangeRequest(request, sink)` with `interface IGesCompensationSink { CompensationAnswered(request, reason) }` | `compensateChangeRequest(_:sink:)` with `protocol GesCompensationSink` and `compensationAnswered(_:reason:)` |
| send compensation | `IGesChangeRoute.Compensate(transactionId, typeName)` | `GesChangeRoute.compensate(_:typeName:) throws` |
| subscription *(Since: 0.7.0)* | `IGesChangeRoute.Subscribe(target)` returning `bool`, `Unsubscribe(target)` and `SubscribesStore(typeName, projection)` returning `bool` for a [static subscription](HostRuntime.md#subscriptions) ([subscriptions](HostRuntime.md#subscriptions)); `CanSubscribe(target)` returning `bool`, true by default, whether `Subscribe` would accept the target now, for a [function call](HostRuntime.md#what-a-call-holds) (*Since: Unreleased*); `HasViews(typeName)` returning `bool` and `ReadView(typeName, projection)` returning `string?`, both with a default implementation ([several views](HostRuntime.md#several-views)); `sealed class GesSubscriptionTarget : IEquatable<GesSubscriptionTarget>` with static `ForStore(typeName, projection = "")`, `ForHandle(handle, root, projection = "")`, `TypeName`, `Kind` (`GesSubscriptionKind`: `Store`, `Root`, `Entry`), `Handle` (null for a store) and `Projection`, the name of the [view](Network.md#choosing-a-view), empty when it names none | `GesChangeRoute.subscribe(_:) throws -> Bool`, `unsubscribe(_:) throws` and `subscribesStore(_:projection:) throws -> Bool`; `canSubscribe(_:) throws -> Bool`, true by default; `hasViews(_:) throws -> Bool` and `readView(_:projection:) throws -> String?`, both with a default implementation; `struct GesSubscriptionTarget: Hashable, Sendable` with static `forStore(_:projection:)`, `forHandle(_:root:projection:)`, `typeName`, `kind` (`GesSubscriptionKind`: `.store`, `.root`, `.entry`), `handle` (nil for a store) and `projection` |
| owner's compensation answer | `GameEventScriptHost.ReceiveCompensationAnswer(transactionId, reason)` returning `bool` | `receiveCompensationAnswer(_:reason:) -> Bool` |
| failed compensation | `IGesRuntimeObserver.CompensationFailed(id, part, reason)` (part 0 in this version) | `compensationFailed(id:part:reason:)` |
| accepted subscription *(Since: 0.7.0)* | `GameEventScriptHost.AcceptSubscription(target)` returning `bool` ([subscriptions](HostRuntime.md#subscriptions)) | `acceptSubscription(_:) -> Bool` |
| refused subscription *(Since: 0.7.0)* | `GameEventScriptHost.RefuseSubscription(target, reason)` returning `bool`, `enum GesSubscriptionRefusal { Limit, Missing, NotEnumerable, NotShared }`, `IGesRuntimeObserver.SubscriptionRefused(target, reason)` ([subscriptions](HostRuntime.md#subscriptions)) | `refuseSubscription(_:reason:) -> Bool`, `enum GesSubscriptionRefusal` (`.limit`, `.missing`, `.notEnumerable`, `.notShared`), `subscriptionRefused(_:reason:)` |
| removal rule without effect *(Since: 0.7.0)* | `IGesRuntimeObserver.RootRuleInactive(typeName, rootName)` ([entries and their root](HostRuntime.md#entries-and-their-root)) | `rootRuleInactive(_:rootName:)` |

- An operation's constructor throws `ArgumentException` (Swift `GesApiError.invalidArgument`) for a text that is
  no [change path](HostRuntime.md#change-paths) and an entry or path that does not fit the verb: every verb but `RemoveAll`
  names an entry of the type, `RemoveAll` none or a root handle; field verbs need a path, `Remove` and `RemoveAll` take
  none, and the path of `Append` and `RemoveFirst` ends at a List, not at an element. A request needs
  a positive author and transaction and at least one operation.
- A Program's [change request handlers](Language.md#change-requests) need no API: the host runs them after the record
  rules, and `Load` fails with `link.invalidChangeRequestHandler` (`DiagnosticCodes.LinkInvalidChangeRequestHandler`,
  Swift `GesDiagnosticCodes.linkInvalidChangeRequestHandler`) without an owned source that takes change requests. Their
  binding kind is `BinaryBindKind.ChangeRequestHandler` (`0x14`, Swift `.changeRequestHandler`).
- `WithChangeValidator` requires an owned source of the type registered before: the host's storage, a writable source
  or an authoritative resolver. `WithChangeParticipant` requires an authoritative read-only resolver with a state. Both
  refuse a second registration for a type.
- `WithChangeRoute` takes an external handle type with a state other than `Transaction` and refuses a type this builder
  already gave an owned source, and a second route for a type; `AddSource` and the resolver registrations refuse an
  owned source of a routed type. A route's operations list is valid only during `Send`. `ReceiveChangeAnswer` throws
  `ArgumentException` (Swift `GesApiError.invalidArgument`) for an undefined reason, a detail beside `None` or that
  is no tag name, a negative conflict count or one beside another reason than `Conflict`, or issues beside `None` or not in strictly ascending operation order, and returns false for an id that is no pending transaction of a route.
- `Reject` accepts only `NoRight` and `Refused`, a detail that is a tag name without `#` and issues in strictly ascending
  operation order. A null (Swift nil) decision of a validator, a throwing validator, a throwing participant and a
  validator's or participant's decision with an issue for an operation the request does not have reject with
  `Undecided`; a null decision of a participant leaves the request pending.
- `GesTransactionReason` adds `NoRight` (9), `Refused` (10), `Undecided` (11), `OwnerLimit` (12), `Unreachable` (13),
  `PendingLimit` (14), `Conflict` (15), `OverwriteForbidden` (16), `MissingRoot` (17), and for [compensation](HostRuntime.md#compensation)
  answers only `Expired` (18), `NotFound` (19) and `NotCompensable` (20). `Leased` (21) is a change request reason again
  ([leases](HostRuntime.md#leases)).
- `CompensateChangeRequest` answers `OwnerLimit` before it returns when the queue is full; otherwise the sink receives
  the answer once during `ExecuteFrame`, and a repeat answers the first result. `ReceiveCompensationAnswer` throws
  `ArgumentException` for an undefined reason, which a Swift enum cannot hold, and returns false for an id whose
  compensation the host does not await. A route's `Compensate` is called once; a throwing call fails the compensation
  with `Unreachable`. A network connection's `CompensationAnswers` sink throws `ArgumentException` for a reason that answers no
  compensation; Swift's non-throwing `compensationAnswers` stops a Debug build with an assertion and drops the answer in
  Release.

### Leases

> **Since: 0.7.0**

An owner keeps the [leases](HostRuntime.md#leases) of one [lease type](Schemas.md#leases) in `GesLeases`, with or without a host; a network
connection or server end [enforces them](Network.md#leases) on its clients, and a [host](HostRuntime.md#leases-in-a-host) on the requests it decides.

| Concept | C# | Swift |
| --- | --- | --- |
| leases | `sealed class GesLeases(type, clock, policy, maxPerSession = 16)` with `Type`; `ArgumentException` for a type that is no lease type, `ArgumentOutOfRangeException` for a limit below 1 | `final class GesLeases` with `init(type:clock:policy:maxPerSession:) throws` (limit defaults to 16), `type` |
| sessions | `OpenSession()` returning `long`, `Suspend(session)`, `Resume(session)`, `Close(session)` | `openSession() -> Int64`, `suspend(_:)`, `resume(_:)`, `close(_:)` |
| request | `Request(request, session, partyValues = default)` returning `GesChangeDecision` ([lease requests](HostRuntime.md#lease-requests)); `ArgumentException` for a request without an operation on the lease type or a session that is not open, `InvalidOperationException` from the policy or a listener | `request(_:session:partyValues:) throws -> GesChangeDecision` (party values default to Nothing) |
| questions | `Check(request, session)` returning `IReadOnlyList<GesChangeIssue>`, `MayChange(entry, session)` returning `bool` ([lease checks](HostRuntime.md#lease-checks)), `Holder(entry)` returning `GesLeaseHolder?` | `check(_:session:) -> [GesChangeIssue]`, `mayChange(_:session:) -> Bool`, `holder(of:) -> GesLeaseHolder?` |
| ends | `Release(entry)` returning `bool`, `Release(where)` with a `Func<GesLeaseHolder, bool>` and `ReleaseSession(session)`, both returning the number of leases ended, `Removed(entries)` | `release(_:) -> Bool`, `release(where:) rethrows -> Int`, `releaseSession(_:) -> Int`, `removed(_:)` |
| time | `Advance()`, `NextDeadline` (`long.MaxValue` without one) | `advance()`, `nextDeadline` (`Int64.max` without one) |
| readers | `Resolver` (`IGesHandleResolver`), `Attach(listener)` and `Detach(listener)` with an `IGesStoreListener` ([lease readers](HostRuntime.md#lease-readers)) | `resolver`, `attach(_:)`, `detach(_:)` with a `GesStoreListener` |
| host | `GesHostBuilder.WithLeases(leases)`; `ArgumentException` for a lease type that has a source or a change route, and from `WithChangeValidator` and `WithChangeParticipant` for a type with leases | `withLeases(_:) throws` |
| sender's session | `GesChangeRequest.WithLeaseSession(leaseType, session)` returning a copy, `LeaseSession(leaseType)` returning `long`, 0 for none; `ArgumentOutOfRangeException` for a negative number, `ArgumentException` for a type that is no lease type | `withLeaseSession(_:for:) throws -> GesChangeRequest`, `leaseSession(for:) -> Int64` |
| policy | `interface IGesLeasePolicy { GesLeaseDecision Decide(GesLeaseRequest request); void Failed(Exception exception) }` ([lease policy](HostRuntime.md#lease-policy)); `Failed` does nothing by default | `protocol GesLeasePolicy` with `decide(_:) throws -> GesLeaseDecision` and `failed(_:)`, which does nothing by default |
| wanted lease | `sealed class GesLeaseRequest` with `Entry`, `Session`, `Party`, `PartyValues`, `IdleMicroseconds`, `TakeOver`, `Holder` | `struct GesLeaseRequest` with the same properties in camel case |
| decision | `sealed class GesLeaseDecision` with `Grant(state, idleMicroseconds = long.MaxValue, graceMicroseconds = long.MaxValue)`, `Leased`, `Refuse(detail = null)`; `ArgumentException` for a detail that is no tag name | `struct GesLeaseDecision` with `grant(_:idleMicroseconds:graceMicroseconds:)`, `leased`, `refuse(detail:) throws` |
| holder | `sealed class GesLeaseHolder` with `Entry`, `Session`, `State`, `Suspended` | `struct GesLeaseHolder` with the same properties in camel case |

The entry of a `GesLeaseRequest` or `GesLeaseHolder` is a handle of the leased type. A listener stays attached, and is retained,
until `Detach`; attaching it again or detaching another one does nothing. A client shows a lease with
[`GesLeaseView`](Network.md#lease-views) of the Network package.

## Tag sets

> **Since: 0.7.0**

These types exist in Swift only. A generated Swift tag enum has its text as raw value, so a host's own sets of tags need a
type of their own. C# needs none: its enums are
numbers in declared order, and a `ulong` with the bits `1UL << (int)tag` is the set.

- `protocol GesTag: Hashable, CaseIterable, Sendable` has `var ordinal: UInt8 { get }`, the tag's place from 0 to 63, different for
  every tag. Generated tag enums and message set `Member` enums of at most 64 cases adopt it
  ([ordinals](Schemas.md#model-types)); a larger one does not, so a `GesTagSet` of it does not compile.
- `@frozen struct GesTagSet<Tag: GesTag>: SetAlgebra, Hashable, Sendable` is one `UInt64`, in which bit `i` stands for the tag of ordinal
  `i`: a trivial value without references that never allocates. It is created empty, from an array literal or from any
  sequence of tags, such as a `Set<Tag>`, and gives its members as `tags: Set<Tag>`, which allocates. `contains`, `insert`, `update`,
  `remove`, `union`, `intersection`, `symmetricDifference`, their `form` variants and the rest of `SetAlgebra` behave as
  those of `Set<Tag>`.
- Creating a set with, or inserting, a tag whose ordinal is above 63 fails a precondition: it is a programming error that only a
  hand-written `GesTag` can make. `contains` gives false and `remove` nil for such a tag.
- The bits follow the declared order and change with it. The set has no coding and does not expose them; store or send `tags`.

## Diagnostics and failure transport

`Diagnostic` is immutable structured data containing phase, stable ASCII code,
human message, optional symbol and symbol kind, optional SourceLocation,
optional program/handler identity, and optional technical details.
`SourceLocation` contains optional source ID, source/module names, and one-based
Unicode-scalar line/column bounds. Missing context is explicit absence.

Diagnostic phases are Parse, Validate, Compile, Decode, Link, and Runtime.
`SymbolKind` classifies unknown, type, predicate, function, handler, message,
variable, and global definition. `Severity` (`enum GesDiagnosticSeverity { Error = 1, Warning = 2 }`, *Since: Unreleased*) is Warning
only for a finding of a script's validation that does not fail it. `DiagnosticCodes` exposes stable named constants;
`Decode(formatErrorCode)` maps a `.gesb` format failure to its stable decode code.

`CompileException`, `DynamicLinkException`, `ProgramFormatException`, and the
abstract fatal-runtime base are C# failure transports carrying diagnostics. A failing
external field getter read directly through a Value or a schema encoding surfaces through
that base, and a host's own subclass keeps its diagnostic at every runtime boundary.
`DynamicLinkException` carries the ordered `Diagnostics` of a link failure, one
per call site of a failed import, and `Diagnostic` as their first one; see
[Diagnostics](Diagnostics.md#link-call-sites). A
language may use thrown errors or result unions. Callers must be able to inspect
the same structured portable fields without parsing text. Runtime diagnostics
normally flow through Observer and ExecutionResult rather than escaping callbacks;
the fatal-runtime base is for trusted native integration and does not define a
script-visible exception mechanism.

`ExtensionFaultException` extends the fatal-runtime base. An extension function,
external-type constructor, or `ExternalValue.GetField` implementation
constructs and throws it to deliberately report a defined failure with a
caller-chosen code, message, and optional symbol; the code must not use the
reserved `runtime.` prefix owned by `DiagnosticCodes`. The C# constructor rejects
null codes or messages, and empty or whitespace-only codes. An optional inner cause
may be supplied; it is never part of the diagnostic's normative phase, code, or
message, only of its non-normative technical details. Any other exception from
the same three boundaries is unanticipated and is reported instead with the
matching `runtime.extensionCallFailed`, `runtime.externalConstructorFailed`, or
`runtime.externalFieldAccessFailed` code. Both outcomes end only the current
handler with a diagnosable runtime error; the host remains reusable, and neither
outcome evaluates to Nothing.

Native handlers may also use this failure transport; their unexpected exceptions
use `runtime.nativeHandlerFailure`, as defined in [Diagnostics](Diagnostics.md).

C# Reflection adapters forward the original exception thrown by an attributed
constructor, factory method, or property getter. Wrappers introduced by the
Bridge's own Reflection invocation must not change whether the callback reports
a deliberate or unexpected fault. This guarantee does not unwrap exceptions
originating inside application code: if a callback uses its own Reflection call
and lets a `TargetInvocationException` escape, that wrapper is the unexpected
exception reported at the callback boundary, even if its inner cause is an
`ExtensionFaultException`. The cause remains available in technical details.

## Conformance parser API

The independent Python runner owns Markdown parsing and normalized test inputs.
See [MarkdownFormat.md](Conformance/MarkdownFormat.md).

## Conformance runner API

The runner owns assertions and communicates with implementation adapters through
the [V1 process protocol](Conformance/PythonRunner.md). There is no public C#
Conformance library API.

## Conformance writer API

Reports and Received Markdown are produced by the independent runner. Their
contracts remain in [Runner.md](Conformance/Runner.md).

## Language-binding requirements

### C# and Unity

`GameEventScript.Runtime` supplies Runtime. The optional
`GameEventScript.Compiler` package supplies `GesProgramBuilder`,
`GesCompileOptions`, and `GesCompileException` in the
`GameEventScript.Api` namespace. Applications compile through
`new GesProgramBuilder()`, construct hosts through
`GameEventScriptHost.CreateBuilder()`, and load precompiled Programs through
the Reader.

Package and assembly identities use `GameEventScript.Runtime`,
`GameEventScript.Compiler`, `GameEventScript.CSharpBridge`,
`GameEventScript.Syntax`, and `GameEventScript.Generator`. Their shared C# namespace root is
`GameEventScript`; the module name does not add another namespace layer to
the public `GameEventScript.Api` contracts.

`GameEventScript.CSharpBridge` depends only on Runtime and must not pull in
Compiler or Conformance, directly or transitively. It supplies:

- `GesBridgeValueConversion.GesMap(entries)` and
  `GesBridgeValueConversion.GesRecord(typeName, fields)` snapshot dictionary
  entries and delegate to the portable ordered value factories. Null or empty
  dictionaries mean no entries; dictionary enumeration order does not determine
  the resulting canonical key order;
- tuple/dictionary message and Context conveniences (`GesBridgeMessage`,
  `GesBridgeHostExtensions`, `GesBridgeContextExtensions`);
- delegate adapters `GesBridgeMessageHandler` and `GesBridgePublishSink`;
- Reflection/attribute registries `GesBridgeExtensionRegistry.Create(types)` (or
  `CreateBuilder()` for incremental registration and a fallback registry) and
  `GesBridgeExternalTypeRegistry.Create(types)`;
- an optional lock-based automatic `GesBridgeHostRunner` with the ownership-transfer and
  scheduling rules in [HostRuntime](HostRuntime.md#c-automatic-runner).

Bridge types use the `GesBridge` prefix in both languages. A role present in both
bridges has the same type name (`GesBridgeHostRunner`, `GesBridgeExtensionRegistry`,
`GesBridgeExternalTypeRegistry`, `GesBridgeMessageHandler`, `GesBridgePublishSink`,
`GesBridgeValueConversion`); Reflection-specific C# types and Swift descriptor
types exist in one bridge only.

Source-file reading belongs to the CLI or embedding. The compiler accepts
`AddScript(text, sourceName)`; CSharpBridge has no compiler-builder extensions.

These adapters must delegate to the portable semantics. Unity consumes the C#
DLL and may choose main-thread/manual pumping instead of the automatic runner.

### Swift

`GesValue`, `GameEventScriptMessage` and `GesMessageSignature`
retain immutable public value semantics. Read-only properties may use shared
immutable backing storage; copying a value and replacing a VM register never
mutates another copy. Native register layout is an implementation detail and
does not define binary or JSON encoding.

Swift message arguments retain ordered signature labels and values in separate
immutable arrays. Their `Iterator` yields `GesMessageArgument` pairs
without creating an intermediate pair array. Returned arrays retain Swift
copy-on-write semantics; caller mutations cannot change a message.

The Swift mapping separates the `GameEventScriptSyntax`, `GameEventScriptRuntime`,
`GameEventScriptCompiler`, `GameEventScriptGenerator` and `GameEventScriptConformance` SwiftPM packages, with the
dependencies of the diagram above; Conformance depends on Runtime and Compiler. Runtime has no
dependency on Compiler, a test framework, or Conformance.

`GesProgramBuilder.addScript(_:sourceName:)` accepts source text and assigns
an independent source ID to each addition, even when diagnostic names repeat.
The builder supports `withDebugInfo`, `withProgramVersion`, `withSchemas` and
`withImports`. `validate()` returns the findings, and `compile(options:)` or `compile(_:options:)` a reusable immutable
Program; repeated compilation does not mutate earlier results. A supplied
`GesCompileOptions` overrides the builder's options for that call.
`GesDebugInfoOptions` independently selects symbols, source maps,
and source archives; `.all` is the default and `.none` omits all three. Unknown
option bits are invalid public arguments. Source diagnostics are thrown as
`GesCompileError` with ordered `GesDiagnostic` values.
Compiler internals and the compiler-only Runtime SPI are not public embedding APIs.

Runtime exposes `GesValue`, `GesQuantityUnit`, immutable range descriptors, messages,
signatures, Program data and codecs, `GameEventScriptHost`, Context, lifecycle
handles, random generators, diagnostics, and the extension/external-type
protocols. `GameEventScriptHost.makeBuilder()` provides the same mutable
configuration workflow as C#, including seed, entropy, sequence, limits, observer,
sink and registries. Every `build()` creates an independent Host; the Host
initializer is internal. `GesProgramBuilder()` or
`GameEventScriptProgram.makeBuilder()` creates a compiler builder. `load`, `start`, `reset`, `isReady`, `subscribe`, `receive`, `executeFrame`,
`runToCompletion` and `pendingTimers` retain the host contracts above. The mutable VM is host-private.

`GesValue` and `GameEventScriptMessage` are deliberately not `Sendable`. A value
may hold an External value, which is a live object of one host whose getters
read mutable embedding state on every access (see the External types section).
Declaring them `Sendable` would
promise a thread safety that the embedding's objects cannot give. To forward a
published Message to a host in another isolation domain, send its
`json()` snapshot and rebuild it there with `GameEventScriptMessage(json:)`:
the snapshot turns External values into Record snapshots and is plain text.
The C# port has no compile-time equivalent; the same rule applies to its
objects.

`GameEventScriptProgram` is a `final`, `Sendable` reference type. Passing it to
multiple hosts shares one immutable instance rather than copying the Program
structure. Host-specific links and execution state remain outside that instance.
The Program exposes the same segments as C# (`metadata`, `stringConstants`,
`uint16IndexLists`, `bindings`, `code`, optional `debugSymbols`, `sourceMap`,
`sourceArchive` and `buildMetadata`). Swift segments are immutable value types
that also conform to `RandomAccessCollection` over their entries; their native
Array views (`slices`, `data`, `entries`, `instructions`, `symbols`, `sources`)
use copy-on-write storage, so callers cannot mutate a Program through them. Int64,
UInt64, UInt16, and Double retain their specified transport widths. Instructions
expose numeric words and payload bits, independently of Swift enum memory layout.
`GameEventScriptProgram.read(_:options:)` and the Program members `encode()`,
`encodedSize()`, `write(into:)`, `validate()` and `dump(includeInstructionAddresses:)`
are synchronous and accept/return memory.
Reader options retain the three portable retention modes and bounded read limits.

Invalid public construction uses structured `throws` errors. Signature message
creation returns an optional for mismatched arity. Decode failures use
`GesProgramFormatError`; linking uses `GesDynamicLinkError`, whose
`diagnostics` lists every link diagnostic and `diagnostic` their first;
execution results carry `GesDiagnostic`. Explicit callback faults use
`GesExtensionFaultError`; unexpected errors receive the owning runtime
boundary's stable classification. Every failure that ends a handler conforms to
`GesFatalRuntimeError`, the counterpart of the C# fatal-runtime base, under the same rules. Call objects and borrowed argument views must
not outlive their synchronous callback.

Strict value equality and hashing preserve kind, unit, and Unicode-scalar
identity. `materializedMap()` does not perform a source-language cast. The random
generator has seed, sequence, and entropy initializers; each Host constructs its own
generator.

Swift Conformance uses the independent Python runner and an internal executable
adapter. The adapter returns raw compiler/runtime observations and optional
profile measurements, without parsing Markdown or evaluating expectations.
`ges-conformance-probe` provides codec exchange and binary-fuzz entry points.
Neither executable is a public library API. Runtime-only verification supplies
hash-bound C# Programs to the adapter and reports their compiler identity separately.

#### Native Swift adapters

The optional `GameEventScriptSwiftBridge` library depends on Runtime and an internal
compile-time macro target. Only that macro target depends on SwiftSyntax; the
generated bindings have no SwiftSyntax runtime dependency.
Compiler and Runtime must not acquire a Bridge dependency. Its native tests may
use a separate compiler consumer, but the Bridge product has no Compiler or
Conformance dependency. These adapters do not add portable Core capabilities.

Closure-based native handlers, publish sinks and extension functions delegate
to the Runtime protocols. They preserve ordered signatures, tags, lifecycle,
synchronous argument borrowing and the existing callback error classifications.
Extension registries reject duplicate signatures and optionally resolve missing
signatures through an explicit fallback registry. Dictionary message binding
requires a known signature with exclusively named parameters and exactly one
value for each normalized label. Ordered tuple inputs support positional labels.

`GesBridgeValueConvertible` defines explicit native conversion.
Built-in conformances cover Boolean, Text, signed and unsigned fixed-width Swift
integers, Float/Double, Optional, Array, String-keyed Dictionary and GesValue, and the date and time types
`GesInstant`, `GesDateTime`, `GesDate`, `GesTime`, `GesYearWeek`, `GesYearMonth` and `GesDuration`, each from its own
kind only (*Since: 0.7.0*); `@GesField` infers their type names.
`[UInt8]` converts to and from Bytes rather than a List, as C# `byte[]` does in
extension parameters, results and external fields.
Native decoding checks kind and units, rejects fractional or out-of-range integer
conversion and floating-point precision loss. These conversions do not invoke
source-language casts. Native integer encoding and decoding are bounded by both
Int64 and the requested Swift integer type. Floating-point encoding uses the portable value factory's
NaN, infinity, zero and integral-storage normalization. Nothing represents nil;
GesValue conversion is identity. Collection conversions recurse and preserve
canonical GES ordering. Dictionary decoding rejects distinct scalar keys that
Swift String equality would merge; encoding preserves only keys present in the
input dictionary. Native failures use `GesBridgeConversionError`.

`GesBridgeTypeBinding<Root>` exposes only its declared KeyPath/getter fields
and constructor closures. Constructor parameter labels refer to declared fields
and inherit their type definitions. Call arguments follow the constructor's
declared parameter order. A type-erased binding supplies a validated type definition
and an executable constructor to the registry. Programs contain only
the declarative transport data. Wrapped class roots preserve native identity;
struct roots follow Swift value semantics. Unwrapping requires the exact binding
descriptor that created the external value. Runtime field coercion and map
materialization retain the external-value contract above.

> **Since: 0.2.0 — Swift binding macros and unit conversion helpers** (renamed in 0.5.0)

`@GesType` generates a throwing static `createGesType()` factory on a nongeneric
struct or final class. Each invocation creates a distinct descriptor; callers
retain and reuse it for registry construction, wrapping and unwrapping. The
optional type name defaults to the Swift name. `@GesField` exposes only the
annotated stored or computed instance property, using its name unless overridden.
Fields require explicit Swift type annotations. Standard numeric types infer
Number, Bool infers Boolean, String infers Text, Array infers List and Dictionary
infers Map, and each date and time type its own type name, as `GesDate` infers Date (*Since: 0.7.0*);
Optional delegates to its wrapped type. Aliases, custom convertible
types and GesValue require explicit `typeName`. Swift compiler type checking
still requires the existing strict value-conversion conformances.

`@GesField(unit:)` may instead declare a numeric quantity in any `GesQuantityUnit`
other than `.none`, for example `@GesField(unit: .meterPerSecond)`. It cannot be combined with `typeName` or a nonnumeric field. Encoding
attaches the explicit unit to a native numeric magnitude; constructor decoding
checks the exact unit before stripping it and invoking strict native conversion.
Nothing retains existing Optional/NaN semantics. No magnitude scaling, truncation
or implicit reinterpretation of an already unit-bearing value occurs. These
operations are also exposed by `GesBridgeValueConversion.encode(_:unit:)` and
`decode(_:as:unit:)`; `.none` delegates to the ordinary strict conversion.

`@GesConstruct` exposes a synchronous, nonfailable initializer or static factory
returning the annotated type. Throwing callbacks preserve normal classification.
Each parameter maps first by external label to an exposed field, otherwise by
internal name to an annotated Swift property. Declaration order defines the
callback's argument order. Defaults do not add overloads; unmarked constructors
remain unavailable to scripts. Async, variadic, inout, ownership-qualified and
generic constructors are rejected. Conditional `#if` field/constructor declarations
require manual bindings. Annotation misuse is a Swift compile error;
portable descriptor name/signature validation still occurs when the throwing
factory executes. Manual descriptors remain available for foreign/generic types
and throwing getters. Macro expansion adds no GES syntax or portable behavior.

The C# `GesBridgeExternalTypeRegistry.Create(types)` reads `[GesType]`, `[GesField]`, `[GesConstruct]` and `[GesParam]`
through Reflection and decides each member's conversion from its CLR type at registration, as the Swift macros and type
checker do at compile time. A field may hold `GesValue`, `bool`, `string`, `byte[]`, `double`, `float`, `long`, `int`,
`short`, `byte`, `GesPoint`, `GesVector`, `GesBox`, `GesPoly`, `GesDisc` (with the declared unit), `GesInstant`, `GesDateTime`,
`GesDate`, `GesTime`, `GesYearWeek`, `GesYearMonth`, `GesDuration` (each from its own kind only; *Since: 0.7.0*), a Message, a Handler signature, a
nullable form of a value type, or a class with `[GesType]`; a constructor parameter the same types except Message and
Handler signature. Any other type, such as `decimal` or an enum, and an external class that the same registry does not
register fail `Create` with `ArgumentException`. A constructor argument converts strictly as for
extensions below; one that does not, such as `2.7` for an `int` or a value outside its range, is a fault of the call
(`runtime.externalConstructorFailed`), as a throwing Swift conversion is. The runtime has already constructed nothing
for a `nothing` argument without calling the constructor. A factory may return an instance of a derived class, which
takes the binding of its nearest registered base class.

> **Since: 0.5.0** — extensions declared with macros and attributes

`@GesExtension(namespace)` on an enum, struct or final class generates `gesExtensions()`, the `GesBridgeExtension` list of
its methods marked `@GesFunction(name, unit:, units:)` or `@GesPredicate(name, units:)`, for a `GesBridgeExtensionRegistry`.
The C# Bridge reads the same declarations from `[GesExtension]`, `[GesFunction]`, `[GesPredicate]` and `[GesParam]` through
Reflection, and both follow one set of rules:

- **Signature.** The namespace comes from the type's annotation, may have several segments as in `navigation.core`
  (**Since: Unreleased**), and the name from the function's, by default the Swift
  method name. Swift takes the argument labels from the Swift labels, `_` for an unlabeled argument; C# from each
  `[GesParam(name, ...)]`. A predicate has one parameter, a `Bool`/`bool` or optional Boolean result, and is registered with
  one unlabeled argument, as `value is :namespace.name` calls it. The generated or reflected signatures and the code cannot
  drift apart.
- **Conversion.** An argument converts strictly to the parameter's type, in both bridges alike: an integer only from an
  Integer or an integral Float in its range, a binary64 only from a Float or an Integer it represents exactly, a Boolean
  only from a Boolean, and Nothing only to an Optional (C# nullable value type), which receives nil or null; neither a
  Boolean nor a Percentage converts to a number. The types are numbers, Booleans, Text, `GesPoint`, `GesVector`,
  `GesBox`, `GesPoly` and `GesDisc`, the date and time types `GesInstant`, `GesDateTime`, `GesDate`, `GesTime`,
  `GesYearWeek`, `GesYearMonth` and `GesDuration`, each from its own kind only (*Since: 0.7.0*), Optionals (C# nullable value types), and in Swift every `GesBridgeValueConvertible`; a `GesValue`
  parameter receives the raw argument. A declared parameter unit (Swift `units: ["distance": .meter]`, since Swift has no
  attributes on parameters; C# `[GesParam(name, kind, unit)]`) must match exactly and is removed; without one the argument
  must be unitless. The result converts back; a declared result unit (`unit:`, C# `[GesFunction(name, kind, unit)]` or
  `[GesFunction(name, unit)]`) is attached to a numeric, spatial or shape result, and an absent Optional or null result is
  `nothing`.
- **Random generator.** A function may take the host's random generator: a parameter of type `GesRandomGenerator`
  receives the call's generator (Swift `call.random`, C# `GesExtensionCall.Random`) instead of an argument. It is no script
  argument: it has no label, does not count toward the signature's labels or arity, takes no unit (Swift `units:`) and no
  `[GesParam]`, and does not count toward the C# limit of four script parameters. A function has at most one, in any
  position; a second one is a macro diagnostic (Swift) or fails registration (C#). A predicate takes none. Draws advance the
  host's stream and follow its random scopes, so seeded runs stay deterministic. `@GesFunction func spawnSpots(count: Int,
  margin: Double, spacing: Double, random: GesRandomGenerator) -> GesValue?` registers
  `:arena.spawnSpots(count:margin:spacing:)` with three script parameters. The Swift macro recognizes the parameter by its
  written type, `GesRandomGenerator` or `GameEventScriptRuntime.GesRandomGenerator`, not through a type alias. A C#
  method may still take a leading `GesExtensionCall` for the whole call context.
- **Failures.** An argument that does not convert, or another argument count, gives `nothing`, as GES operations do for a
  domain failure, or the first [failure](#failure-values) among the arguments (*Since: Unreleased*); an error the method throws stays an extension fault (`runtime.extensionCallFailed`, or the declared fault).
- **Instances.** Instance methods need an instance: Swift generates an instance `gesExtensions()` that also lists the static
  ones, and C# registers them with `GesBridgeExtensionRegistryBuilder.AddInstance(instance)`. The registry retains the
  instance (Swift copies a struct and references a class) and calls the methods on it, so a host can expose game state.
- **Purity.** GES has no purity contract for host calls, so these functions are effectful like every extension; no
  annotation claims otherwise.

The macros need approval in Xcode like the type macros; command-line builds pass `-skipMacroValidation`. Hosts that write
closures keep working unchanged. C# registration uses Reflection, so IL2CPP code stripping must preserve the annotated
types (a `link.xml` entry or `[Preserve]`). It also builds its typed adapters with `MakeGenericType` over value types,
which needs generic sharing for value types at run time: IL2CPP with full generic sharing (Unity 2022 and later) or a
JIT; NativeAOT and older IL2CPP versions are not supported. A C# attributed function takes at most four script
parameters; a longer one fails at registration, while Swift has no such limit. A
[source generator](../BACKLOG.md#language) would remove both limits.

`GesBridgeHostRunner` is an optional synchronized embedding adapter.
The Swift runner exists only where Dispatch is available; on WASI an embedding pumps the Host itself.
It takes exclusive ownership through Swift 6 sending parameters and serializes
Host access and lifecycle operations with one recursive lock. Transferred Host,
callback and external-value state must not be accessed outside that ownership
domain. Its explicit `start()` runs the initial group synchronously. Accepted
receives and later loads schedule work on a shared serial background dispatcher,
as in the C# bridge. An already ready transferred Host schedules preexisting work;
a loading Host waits for Start. Immutable Programs remain reusable without exclusive
ownership transfer. Recursive receives only enqueue; recursive pumping fails.
`runToCompletion()` can drain a ready Host synchronously under the same gate.
Automatic pumps continue scheduling while ready queued work remains.
`lastResult` is a synchronized snapshot of the most recent completed pump.
`isReady` reports the startup barrier; a registration's `startResult` reports its
instance initialization. Both runners return a runner-owned `GesBridgeHostRunnerRegistration` from loading and
subscribing (C# `RegistrationId`, `IsAttached`, `StartResult`, `Detach()`), never the host's own handles, whose
methods would bypass the lock. The registration of a program prepares functions as a `GesBridgeFunction` (*Since: Unreleased*), whose
`Call(arguments, stepLimit)` (Swift `call(_:stepLimit:)`, `call(arguments:stepLimit:)`) takes the lock and schedules a pump for what the call sent. Both subscribe by exact signature with optional tag filters, and C# also by name and
labels. Runner-owned handles use stable registration IDs, retain their runner and detach
idempotently under its lock. A pending delayed wake-up also retains its runner, so delayed work is delivered after
the last outside reference is gone, as immediate work is. Closing rejects further work, detaches owned
registrations and releases the Host; an already executing pump may finish.
Blocking on another caller while inside a callback is outside this contract.

### TypeScript

> **Since: 0.7.0** — prepared for npm, not published

The TypeScript port is a client subset for browsers and Node.js 20 or later: it holds values
and messages and runs the client end of a [network](#network) session, but has no compiler,
VM, host, literal parsing, document reading, external values, GES encryption, datagram
transport, server role or stores the client owns with objects. Its two packages are ES
modules with type declarations, an `exports` map and `"sideEffects": false` (the runtime
lists only its entry point `time`, whose import enables computed fields over date and time values), at the shared
release version; `@gameeventscript/network` depends only on `@gameeventscript/runtime` of
the same version, and neither has another dependency. Generated schema code imports only
these two packages ([TypeScript code](Schemas.md#typescript)).

Names follow the C# and Swift ports: an exported type carries the name of the C# type of the
same concept, members are lower camel case like Swift's, factories are static members, and
`scripts/verify-port-names.py` checks every exported name against the C# types, with an
allowlist for TypeScript-only names and their rationale. Exact Int64 numbers and 64-bit wire
values are `bigint`, binary64 numbers `number`; times are microseconds as `number` from a
`GesClock`.

| Concept | `@gameeventscript/runtime` | `@gameeventscript/network` |
| --- | --- | --- |
| values | `GesValue` with static factories (`GesValue.integer(5n)`), `equals` and `hashCode`; `GesValueMap`, `GesHandle`, `GesTypeReference` (a List type has `kind` `list`, `element`, `max` and `isExact`), `GesHandlerSet`, geometry `GesVector`, `GesPoint`, `GesBox`, `GesDisc`, `GesPoly`, ranges `GesIntegerRange`, `GesFloatRange`, the data-only `GesSeries`; `GesQuantityUnit`, `GesQuantityUnits` | |
| messages | `GameEventScriptMessage(name, arguments, tags)`, `GesMessageArgument`, `GesMessageArguments`, `GesMessageSignature`; no [message derivation](#message-derivation), as a client receives messages decoded | |
| JSON | `GameEventScriptMessage.toJson()`/`fromJson(text)`, `GesValue.toJson()`/`fromJson(text)` ([message/value JSON V1](MessageFormat.md)); `GesValueJson.read(text)` and `decode(node)` for documents that embed value objects | |
| schema wire | `GesBitWriter`, `GesBitReader` (binary64 fields through `writeBinary64`/`readBinary64` as `number`), `GesWireRules`, `GesSchemaDelta`, `GesSchemaValues`; `GesSchemaLayout` reads the [generation layout](Schemas.md#generation-layout) or the [model layout](Schemas.md#model-layout), binds `GesBoundSchema` of schemas, messages and message sets and adds computed fields with `withComputedFields(value)` | `GesBoundNetwork.fromLayout`/`fromLayoutText` with `routes` and `stores` |
| schema values | `GesSchemaValues.decode(schema, bytes)` turns a full record into a Record, a message into a `GameEventScriptMessage` value and a message set into the Message of its member (with the set's parameters, a Message of the set's name with the argument `message`); entry point `@gameeventscript/runtime/encode`: `GesSchemaEncoder.encode(schema, value)` and `encodeInto(schema, value, buffer)`, and `GesSchemaEncoder.trimText(text)`, a Text without the [white space at both ends](Schemas.md#untrimmed-text) as C# `GesSchemaValues.TrimText` gives it | |
| change bases | the type `GesChangeBase` (`absent`, `bytes` or `hash`); entry point `@gameeventscript/runtime/encode`: `GesChangeBase.of(layout, typeName, state, path)`, the base of a read state as C# `GesChangeBase.Of` computes it, `undefined` where none exists, `GesApiError` for its argument errors and for a layout without the handle type or its state schema ([change bases](HostRuntime.md#change-bases)) | `GesChangeOperation.base` takes it; its optional `path` names the [place in the state](HostRuntime.md#change-paths) that the verb changes, checked by `requestChange`, its `projection` names another [view](Network.md#rights-to-change) than that of the cache whose `requestChange` sends it, and the first operation must belong to this cache |
| sessions | `GesClock`, `GesSystemClock`, `GesVirtualClock` | `GesNetworkClientEnd(network, connector, options, token, clock, reconnect)` with `poll(handler)`, `send`, `publish`, the tick members, `cancel`, `close` and `release`; with a `GesNetworkReconnect` (`new GesNetworkReconnect(options)` over `GesNetworkReconnectOptions`, `GesApiError` outside the [ranges](Network.md#reconnecting); the client has no test key seed, so the jitter is drawn from `crypto.getRandomValues`) also `reconnect`, `isReconnecting`, `reconnectAttempt`, `setToken(token)` and the end events `reconnecting` and `reconnected`, whose `resumed` tells a [resumed](Network.md#resuming) session when the policy's `resume` (true by default) asked for one *(Since: 0.7.0)*; `GesNetworkConnection` (client only), `GesNetworkOptions`, `GesNetworkCodes`, events and enums as string unions |
| transports | | `GesNetworkWebSocketConnector(url)` over the global `WebSocket` (binary messages, no subprotocol), `GesNetworkMessageConnector` over any `GesNetworkMessageTransport`, `GesNetworkMemoryTransport.pair()` |
| stores | | `GesNetworkConnection.store(type, projection = "")` returning a `GesNetworkCache`, one per [view](Network.md#choosing-a-view), `readStore(handle)` returning the cache of the view a handle [reads](Network.md#reading-handles) or `undefined`, `resolve(handles, projection = "")`, `subscribeStore(target)` and `unsubscribeStore(target)`; `GesStaticStore.read(json, layout?)` over a [store export](Documents.md#store-exports); both are a `GesStoreSource` of `GesStoreEntry` values (`id`, `handle`, `value`, `entryHash`, `nativeVersion`, `encoded`; `entryHash` is the [entry hash](Schemas.md#entry-deltas) in a cache and the export's content hash in a static store) with `GesSubscriptionTarget` (`store(type, projection = "")`, `root(handle, projection = "")`, `entry(handle, projection = "")` and the member `projection`) and `GesStoreEvent`, whose `updated` event lists its `removed` and `evicted` entries as `GesStoreRemoval` with a `GesStoreRemovalReason` string union, and whose `changeAnswered` event carries `issues` as `GesChangeIssue` objects `{ operation, detail }`, the detail `""` for none ([answer issues](HostRuntime.md#answer-issues)) ([removal reasons](Network.md#removal-reasons)), and whose `subscriptionRefused` event carries a `GesSubscriptionRefusal` string union `"limit" \| "missing" \| "notEnumerable" \| "notShared"` |
| handle ids *(Since: 0.7.0)* | entry point `@gameeventscript/runtime/handle-id`: `createHandle(type, value)` and `idValue(type, handle)` over a `GesLayoutHandleType` of `GesSchemaLayout.handleType(name)`, as C# `GesHandleType.CreateHandle` and `IdValue` for an [id of several values](Schemas.md#ids-of-several-values), whose form the layout carries; `GesApiError` for a value the id does not take and for a handle of another type or with a text that is no id. The base runtime takes a received id as its Text; only these functions and [generated handles](Schemas.md#ids-of-several-values) check its spelling | |
| leases *(Since: 0.7.0)* | | entry point `@gameeventscript/network/lease`: `new GesLeaseView(connection, leaseType, entry)` with the type's name and a handle of the leased entry or its lease, `GesApiError` for a type without a store here or that cannot be a lease type and for an entry of another type; `lease`, `state` (`GesLeaseViewState`: `"unknown" \| "mine" \| "other" \| "free"`), `holder`, `lostReason` (`GesLeaseLostReason`: `"takenOver" \| "ended" \| "session" \| "refused"`, or `undefined`), `refusal`, `refusalDetail`, `onChange`, `acquire(idleMicroseconds)`, `takeOver(idleMicroseconds)`, `acted()`, `release()` and `detach()` ([lease views](Network.md#lease-views)). The layout does not tell a lease type from another keyed type without a part |
| date and time *(Since: 0.7.0)* | the seven [date and time values](#date-and-time-values) `GesInstant` (`epochMilliseconds`), `GesDateTime` (`millisecondCount`, `date`, `time`), `GesDate` (`dayCount`, `year`, `month`, `day`), `GesTime` (`millisecondOfDay`, `hour`, `minute`, `second`, `millisecond`), `GesYearWeek` (`weekCount`), `GesYearMonth` (`monthCount`, `year`, `month`) and `GesDuration` (`months`, `days`, `milliseconds`, `isExact`, `isCalendar`), each immutable with a constructor from its count, zero by default, `GesApiError` for a value outside its range, `equals`, `hashCode`, `compareTo` (not `GesDuration`), `toString()` and `toJSON()` with the [extended text](Semantics/Time.md#writing) and a static `parse(text)` that takes only that canonical text and gives `undefined` otherwise; `GesValue.date(value)` and the other factories, `dateValue` and the other accessors; entry point `@gameeventscript/runtime/time`: `readInstant`, `readDateTime`, `readDate`, `readTime`, `readYearWeek`, `readYearMonth` and `readDuration` read every [text form](Semantics/Time.md#reading) as C# `Parse` does; `dateFrom`, `dateTimeFrom`, `timeFrom`, `yearWeekFrom`, `yearMonthFrom` and `durationFrom` make a value of an object of its parts (the shape of a `Temporal.PlainDate` and its siblings, a Duration with years and weeks), `GesApiError` for parts that give none; `weekday`, `dayOfYear`, `yearWeekOf`, `weekYear`, `week`, `start`, `end` and `days` give the calendar parts of C#'s `GesDate`, `GesYearWeek` and `GesYearMonth` and a month's first and last day; importing the entry point lets `GesSchemaValues.decode` derive [computed fields over date and time values](Schemas.md#computed-date-and-time), which give a `TypeError` without it; `add`, `subtract`, `multiply`, `negate`, `abs`, `at`, `compare`, `min`, `max` and `clamp` follow the [arithmetic](Semantics/Time.md#arithmetic) and [comparison](Semantics/Time.md#comparison), `undefined` where the virtual machine gives `nothing`. The core leaves construction from parts, the ISO week and the full reader to that entry point, so a client that only shows values stays within its size budget | |
| errors | `GesError`, the base class of every thrown port error; `GesApiError` and `GesMessageError` with a `reason`, `GesMessageFormatError` and `GesWireError` with a stable `code` | `GesStoreError` with a stable `code` such as `store.readOnly` |

`GesSchemaValues` and `GesSchemaEncoder` follow C# `GesSchemaValues.Decode`/`Encode` with the
[value path](Schemas.md#record-values) of `GesSchemaWriter`: the same bytes, Nothing for an absent optional
field or argument, the same `wire.*` codes and paths, and the encoder's own entry point keeps it out of a client
that only receives. Decoding derives the [computed fields](Schemas.md#computed-fields) of every Record, nested ones
first, from the checked expressions the generation layout carries, with the virtual machine's exact Int64 and binary64
rules, as C# `GesSchemaValues.Decode` does; `decodeState` leaves them out. `GesSchemaLayout.withComputedFields(value)` adds
them to a value of stored fields, and a `GesNetworkCache` entry and, with a layout, `GesStaticStore.read(json, layout)`
hold them too, while content hashes cover only the stored fields. *Since: 0.7.0 — computed fields in the TypeScript
client.* `GesSchemaLayout.parse` also reads a [model layout](Schemas.md#model-layout) (`isModel` true), which carries the
same expressions, so `withComputedFields` and `GesStaticStore.read(json, layout)` derive the same fields from it; binding,
handle types and networks need a generation layout and fail on a model layout with `GesApiError`. *Since: 0.7.0 —
model layouts in the TypeScript client.* Date and time fields decode to and encode from their values, Durations as the
parts their form holds, with the C# codes and paths; value JSON writes `{"type":"Date","value":"2026-12-16"}` and reads
only the canonical text, any other `message.invalidValue`. *Since: 0.7.0 — date and time in the TypeScript client.* Box, Disc and Poly fields, stored or computed, decode with `GesApiError` and encode with `wire.typeMismatch`.
`GesSchemaLayout.network(name)` also reads a network's [party values](Network.md#party-values) as `parties` (each
`name` and canonical `type`, empty without any) and each owner's [visibility rule](Network.md#visibility-rules) as
`visible`, its canonical prefix form, empty without one; the client sets no party values and applies no rule, which
generated code tests with `<Network>.is<Type>Visible` ([generated visibility
rules](Schemas.md#generated-visibility-rules)). *Since: 0.7.0 — party values in the layout reader.*
A network that lists several [views](Network.md#owns-blocks) of a handle type gives `stores` in the layout reader
(`GesLayoutStore`, empty otherwise) and one `GesNetworkStore` per view in `GesBoundNetwork.stores`, with `projection`,
`readBy` and `hidesVersion`; `findStore(type, view)` and `readStore(handle)` choose among them. Decoded handles then carry the
projection of their field. On a `GesNetworkCache` a target that names no view means the view of the cache, and one that
names another view is answered false; `GesNetworkConnection.subscribeStore(target)` takes the view from the target and
refuses one the network does not list, or an [attached type](Network.md#attached-types) without a line, with a
`subscriptionRefused` event of the route -1 and the refusal `notShared`, without a frame. `store` and `resolve` fail there with `GesApiError`. *Since: 0.7.0 — several views in the TypeScript
client.*
`GesSchemaLayout.handleType(name)` reports the [named type](Schemas.md#declarations) an `id` or `part` is written as in
`GesLayoutHandleKey.named`, without `:`, empty for one written in place. *Since: 0.7.0 — named handle ids.*

API misuse throws `GesApiError`; invalid input data throws the error with the stable code of
its format. Every operation is synchronous apart from the transport's own events, which the
client end takes in `poll`. Nothing in either package keeps global state or runs on import.

### Portable language mappings

Ports should prefer native immutable collection views, nullable/optional result
types, and their standard error transport. They must retain:

- ordered message arguments and stable signature IDs;
- exact fixed-width integer/Binary64 values and `.gesb` IDs;
- one serial, non-thread-affine Host execution domain;
- synchronous callbacks and explicit outer synchronization;
- idempotent lifecycle handles and enqueue-time snapshots;
- declarative external types and extensions in schemas, separate from executable runtime registries;
- fileless byte/text codec and Conformance operations;
- identical diagnostics, result states, ordering, and canonical writer output.

An actor, coroutine, executor, or mutex wrapper is an embedding adapter. It must
not become hidden scheduling inside portable Host operations.

## Completeness map

The following map assigns every exported C# reference type to exactly one
conceptual public family and owning section. Every public constructor, method,
property, field, and event inherits the assignment of its declaring type. The
approved C# API snapshot fixes the concrete reference-binding spellings and
members; reviewing a snapshot change therefore also requires reviewing the
corresponding row below. Numeric enum members and individual normalized
Conformance fields are owned by their linked format specifications rather than
duplicated as a second source of truth here.

| Public family | Owning section |
| --- | --- |
| Builder, CompileOptions, CompileException | Compiler API |
| Program, all segment/entry/view types, instruction and ID types | Program and bytecode data API |
| BinaryFormat constants, Reader, read options/limits/retention, Writer, Validator, format error, Dumper | Program codec, validation, and dump API |
| Message, MessageArgument(s), MessageSignature, MessageTags | Message and value API |
| Value, ValueSlice, ValueArguments, ValueMap, integer/float range | Message and value API |
| HostBuilder, RuntimeLimits, Host, StartResult/State, Instance, Subscription | Host construction and lifecycle API |
| Context, NativeMessageHandler, PublishSink/Result, Observer, ExecutionResult/State | Context, messaging, and execution results |
| ExportedFunction, FunctionNeeds/Cause/Reason | Program and bytecode data API |
| FunctionCaller, PreparedFunction, FunctionArguments, FunctionResult/Status, MessageReceiver | Context, messaging, and execution results |
| RandomGenerator | Random generator API |
| ExtensionReference, ExtensionRegistry/Function, ExtensionCall | Extension API |
| External definitions, constructor reference/registry/call, ExternalValue | External-type API |
| Diagnostic, codes/phase/symbol/location and failure transports | Diagnostics and failure transport |
| CSharpBridge reflection, delegate, dictionary, and automatic-runner adapters | Language-binding requirements; non-portable |

The portable public API is limited to the families above. VM execution state,
compiler trees, filesystem services, network clients, task schedulers, and
reflection objects remain private or embedding-specific.

## Monotonic scheduling API

> **Since: 0.2.0** (renamed in 0.5.0)

C# `IGesClock.ElapsedMicroseconds` and Swift
`GesClock.elapsedMicroseconds` provide a borrowed monotonic Int64
microsecond source. Host builders accept `WithClock` / `withClock`; absent an
injected source, each host uses an independent origin on the system monotonic
clock. A shared injected clock is read serially by its embedding.

> **Since: 0.6.0** — public clocks

C# `GesSystemClock` and Swift `GesSystemClock` measure the system monotonic clock from
their creation without allocating; one instance can serve hosts and network ends that
share a timeline. C# `GesVirtualClock` and Swift `GesVirtualClock` move only through
`Advance(microseconds)` / `advance(by:)`, start at zero or at an explicit nonnegative
time, and reject a negative amount or Int64 overflow (C# `ArgumentOutOfRangeException`,
Swift `GesApiError.invalidArgument`) without changing the time.

Host `NextMessageDelay` / `nextMessageDelay` returns optional remaining Int64
microseconds without pumping. `Waiting` / `waiting` extends execution results
when only delayed work remains. The authoritative timing and lifecycle rules
are in HostRuntime. C# and Swift automatic runners arm wake-ups outside Runtime,
reschedule when new work arrives and cancel wake-ups when closed/disposed.

## Wall clock API

> **Since: 0.7.0**

C# `IGesWallClock.UnixMilliseconds` and Swift `GesWallClock.unixMilliseconds` provide a borrowed Int64 count of whole
milliseconds since 1970-01-01T00:00Z, negative before it, which may jump and go back. Host builders accept
`WithWallClock` / `withWallClock`; without one a host uses C# `GesSystemWallClock` / Swift `GesSystemWallClock`, which
read the system's time without allocating. C# `GesVirtualWallClock` and Swift `GesVirtualWallClock` hold a time that
only setting `UnixMilliseconds` / `unixMilliseconds` changes, zero or an explicit start by default, and may go back.
A host reads its wall clock serially, at most once per logical message
([HostRuntime](HostRuntime.md#wall-clock)); a clock shared between hosts is read serially by its embedding.

## Explicit product JSON codec

> **Since: 0.5.0**

Message and value JSON are members of the types they encode: C#
`message.ToJson()`/`GameEventScriptMessage.FromJson(json)` and
`value.ToJson()`/`GesValue.FromJson(json)`; Swift `message.json()`/
`GameEventScriptMessage(json:)` and `value.json()`/`GesValue(json:)`. These Runtime-only APIs are synchronous, fileless and Host
independent. They implement [MessageFormat](MessageFormat.md), including ordered
arguments, numeric normalization, limits, data-only reconstruction and explicit
external-to-Record export. Encoding may propagate external getter failures.
Local message publication never implicitly invokes these APIs.

`ConstructData` (0xDE) and `SplitText` (0xDF) extend the public opcode registry.
Integral Binary64 range factory inputs normalize to the exact integer range model;
see [Language](Language.md#range). API names that accept Binary64 describe their
input representation, not a promise of unnormalized internal storage.

## Idle duration API

> **Since: 0.3.0** (renamed in 0.5.0)

The C# Host and `GesBridgeHostRunner` expose `long? IdleDurationMicroseconds`; the Swift Host
and `GesBridgeHostRunner` expose `Int64? idleDurationMicroseconds`. These are read-only
observations using the configured monotonic clock. Their lifecycle, reset and
absence rules are owned by [Host Runtime](HostRuntime.md#idle-duration-observation).
Runner reads are serialized through the ownership gate; a disposed/closed runner
returns no value. Reading does not schedule work or produce notifications.

### Compound collection instruction identifiers

> **Since: 0.4.0** — Cartesian opcode

The public bytecode opcode enumeration assigns `Cartesian` the stable value
0xE0. Its operands and reserved fields are owned by [Bytecode](Bytecode.md).
Iterator modes and component output reuse existing instruction words and the
UInt16 list pool; no mutable iterator is added to the portable Program API.

*Since: 0.7.0* — per-opcode `Modifiers`. Every bit of `Modifiers` is defined per opcode, such as the Numeric flag of `Add` or the unit field of `LoadInteger`;
bits an opcode does not define are zero. The layouts are owned by [Bytecode](Bytecode.md#modifiers); interpret the byte
by opcode.
