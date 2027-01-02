<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Conformance runner specification

This document defines the normative execution and result contract for the
normalized test model in [Markdown format](MarkdownFormat.md). The authoring parser and
the runner are separate components: parsing never executes a script, and the
runner never interprets Markdown or YAML.

The independent Python implementation and its current coverage boundary are
described in [Python runner](PythonRunner.md). Its compiler verification
does not replace the complete acceptance gates defined here.

The runner API is synchronous, threadless, fileless, networkless, and independent
of MSTest, XCTest, JUnit, or any other test framework.

## Inputs and operations

The runner consumes only fully validated immutable conformance documents and an
explicit immutable environment. It exposes three conceptual operations:

- `RunCase(document, caseId, environment)`;
- `RunDocument(document, environment)`;
- `RunCorpus(documents, environment)`.

`RunCase` does not execute other cases. `RunDocument` runs cases in document
order. `RunCorpus` runs documents in caller-supplied order and cases in document
order. The caller is responsible for deterministic discovery order; the runner
rejects duplicate suite or full case IDs before executing any corpus case.

Every case gets a newly constructed compiler/host/test environment unless its
kind explicitly has no such component. No mutable state, host queue, random
state, registry mutation, performance sample, or observer event crosses a case
boundary. Implementations may cache immutable definitions that cannot affect
observable behavior.

## Conformance environment

An environment contains:

- stable `runnerId` and `runnerVersion` strings;
- an implementation ID and implementation version;
- a set of supported capabilities;
- portable compiler, program reader/writer, host, VM, extension runtime
  registry, and message/value factories as required by the declared capabilities;
- declarative native-handler and publish-sink factories;
- an optional bounded resource resolver;
- an optional performance profile ID and performance measurement provider;
- explicit runner limits.

The performance provider receives the fully normalized case and selected
profile ID after the runner has completed the ordinary correctness execution.
It returns an immutable set of canonical Binary64 metric strings with explicit
units. Measurement mechanics remain implementation-specific; metric validation,
bound calculation, classification, and result construction remain in the
portable runner.

An optional result sink is notified once for every completed case, in execution
order. It does not participate in comparison and receives the same immutable
case result that is retained by the aggregate report.

The runner does not obtain defaults from process culture, current directory,
environment variables, wall-clock time, locale, timezone, or ambient random
state. Adapters may use such inputs to construct an explicit environment, but
they are not hidden runner dependencies.

### Capabilities

Capability IDs use the authoring ID grammar. V1 defines these core IDs:

- `compiler`
- `program-binary`
- `host`
- `vm`
- `message-api`
- `value-api`
- `document-api`
- `schema-api`
- `network-api`
- `external-types`
- `native-handlers`
- `publish-sink`
- `observer`

V1 defines these optional IDs:

- `performance`
- `bytecode-snapshot`
- `literal-parsing`: the public data literal parsing API (`ParseLiteral`, `ParseLiteralStrict`)
- `external-values`: host-defined external values with field getters
- `lazy-records`: [lazy Records](../PublicApi.md#lazy-records) built from record sources (input Records with
  `form: lazy`)
- `message-derivation`: [message derivation](../PublicApi.md#message-derivation) from checked tags, leading
  arguments and held signatures (`messageApi` cases with `derive`)
- `network-datagram`: network sessions over the datagram transport and its address validation
- `network-encryption`: GES encryption of network sessions
- `network-client-stores`: a client that owns network stores with objects: answers their requests, pushes their
  changes and decides change requests and compensations
- `network-server-end`: a server end that owns the server connection of a network session (`serverEnd` cases)
- `network-resume`: a server that keeps and resumes the sessions of reconnecting clients
  ([resuming](../Network.md#resuming))
- `network-store-views`: stores of the [views of an `owns` block](../Network.md#owns-blocks)
- `network-leases`: [leases](../Network.md#leases) enforced at the server and shown by lease views (`leases`,
  `lease` and `leaseView` steps)
- `network-id-values`: stores of types with an [id of several values](../Schemas.md#ids-of-several-values)
- `network-id-spelling`: with `network-id-values`, a client that refuses a handle whose Text spells such an id otherwise
  than canonically, so that resolving or subscribing to it asks the owner for nothing
- `schema-values`: the value codec of schemas bound from a [generation layout](../Schemas.md#generation-layout)
  instead of schema sources (`schemaApi` codec cases)
- `schema-computed`: with `schema-values`, decoding derives [computed fields](../Schemas.md#computed-fields) from the
  expressions of the generation layout (`schemaApi` codec cases that decode computed fields)
- `change-bases`: [change bases](../HostRuntime.md#change-bases) computed from a generation layout instead of schema
  sources (`schemaApi` cases with `changeBase`)
- `temporal`: the seven [date and time](../Semantics/Time.md) types in source, values, product JSON and binaries
  (*Since: 0.7.0*)
- `commit-writer`: the [commit writer](../HostRuntime.md#commit-writer) of a host's own storage (`commitWriter` of the
  handle setup, *Since: Unreleased*)
- `extension-check`: the [registry check](../PublicApi.md#registry-check) of declared extensions (`schemaApi` cases with
  `checkExtensions`, *Since: Unreleased*)
- `external-declarations`: [external types](../Schemas.md#external-types) of schema sources and their [registry
  check](../PublicApi.md#registry-check) (`schemaApi` cases with `externals` or `checkExternalTypes`, *Since: Unreleased*)
- `function-calls`: [calls of exported functions](../HostRuntime.md#function-calls) without a host (the kind `functionApi`) and
  through one (the action `callFunction`, *Since: Unreleased*)
- `message-check`: the [message check](../Schemas.md#message-check) of a message against its schema (`schemaApi` cases with
  `checkMessages`, *Since: Unreleased*)
- `editing`: [help while writing](../LanguageServer.md#help-while-writing) (the kind `editing`, *Since: Unreleased*). Only an
  environment with a language server has it, so the Swift and TypeScript ports omit it
- `formatting`: the [layout](../Layout.md) of sources (the kind `formatting`, *Since: Unreleased*)

A client runtime without a compiler or host, such as the TypeScript port, omits `literal-parsing`,
`external-values`, `lazy-records`, `message-derivation`, `commit-writer`, `extension-check`, `external-declarations`, `function-calls`, `message-check` and `formatting`; its network client without datagrams, GES encryption and stores of its own omits
`network-datagram`, `network-encryption` and `network-client-stores`. It runs `network-server-end` and `network-resume`
cases against a server end recorded from the C# adapter, which stands in for the server it lacks.

> **Since: 0.7.0** — `schema-values`, `schema-computed`, `lazy-records`, `message-derivation`

An environment that advertises `schema-values` without `schema-api` answers the codec cases of `schemaApi`: those
without an expected error that encode or decode their root, bind by default, use none of the inputs `encodeExternal`,
`baselineExternal`, `externalFields`, `failingField`, `baselineFailingField`, `failingCode`, `encodeBuffer`,
`baseline` and `decodeLimit`, declare no Box, Disc or Poly type and, when they expect a decoding, no computed field
unless the environment also advertises `schema-computed`. For these cases `schema-api` counts as present and only
`encoded` and `decoded` are compared; a decoding with computed fields is `skipped` with
`conformance.runner.missingOptionalCapability` and `missing: ["schema-computed"]` without that capability, and every
other `schemaApi` case with `missing: ["schema-api"]`. The adapter binds
each case's root from the generation layout that a schema implementation computed for its sources and parameters, as
the TypeScript port's fixtures do. An environment with `schema-api` answers every case and ignores `schema-values`,
`schema-computed` and `change-bases`.

> **Since: 0.7.0** — `change-bases`

An environment that advertises `change-bases` without `schema-api` likewise answers the `schemaApi` cases that expect a
`changeBase`, and only `changeBase` is compared; without that capability such a case is `skipped` with
`missing: ["change-bases"]`. Such a case names its handle type, a network that reaches it and the state schema as `root`,
whose generation layout the adapter binds. A case whose sources give the state [added fields](../Schemas.md#added-fields) has no layout and
needs `schema-api`. *Since: Unreleased — added fields.*

Kinds add their required capabilities as specified by
[Markdown format](MarkdownFormat.md). If a required core capability is absent, the case is
an `error` with code `conformance.runner.missingCoreCapability`; it is never a
skip. If an explicitly optional capability is absent, the case is `skipped` with
code `conformance.runner.missingOptionalCapability`. An unknown capability ID in
a V1 document is a schema error.

An environment must not advertise a capability and then skip cases requiring
it. Incomplete language ports express honest capability sets; the aggregate
report makes those omissions visible.

### Resource resolver

The optional resource resolver accepts a portable resource ID plus an explicit
maximum byte count and returns immutable bytes or a structured error. It never
receives an instruction to interpret a path or URL. The runner itself never
opens a file, accesses a package resource, or performs network I/O.

The resolver is not used for embedded `ges` or `gesa` blocks. `programBinary`
passes only the declared `resourceId` and `MaxResourceBytes`. A resolver returns
immutable bytes or the structured status `notFound`, `limitExceeded`, or
`error`. The runner independently rejects oversized returned data and verifies
the manifest SHA-256 before decoding it. Resource failures and integrity
mismatches are test-environment errors, never expected format failures.

## Preflight

Before executing the first selected case, the runner validates:

- the normalized model invariant and all IDs/references;
- duplicate IDs in the selected document/corpus;
- that the environment is internally complete for every advertised capability;
- runner limits and resource limits;
- the selected performance profile when performance cases are selected and the
  environment advertises the optional `performance` capability.

An invalid authoring document should already have failed parsing. A forged or
programmatically constructed invalid normalized model still produces `error`,
not an implementation exception escaping the runner.

## Common execution rules

- Case setup, compilation, linking, initialization, steps, and comparison occur
  in that order where applicable.
- Programs are compiled and loaded in the order defined by their source
  descriptors. Native handlers are registered in metadata order.
- Programs listed in `deferredPrograms` are compiled during setup but are not
  loaded until their fixed native `loadProgram` action executes. Native
  lifecycle actions operate only on validated IDs and are idempotent.
- After setup, the runner calls Host.Start. Successful startup is followed by an
  ordinary run-to-completion pump unless `initialization.pump: start` is selected.
  Failed startup is never pumped. Later step receives are rejected on that host.
  Lifecycle observations can assert host readiness and individual StartResults.
- A runtime step first applies its optional ordered `stepActions`, then calls
  `Receive`, records its acceptance, and uses the table's pump mode.
  `completion` makes one run-to-completion call. `frames` repeatedly calls
  `ExecuteFrame(budget)` until idle or runtime-limit state, `frame` calls it
  exactly once, and `enqueue` performs no pump. Frame modes record whether a
  result was paused and the opcodes each frame reports. When an action declares `expectResult`, its boolean result
  is compared before `Receive`.
- A `loadProgram` action may declare `expectError` with a structured link
  diagnostic. The runner compares phase, code, and every specified context
  field, records the diagnostic in the case result, and continues after the
  handled failure. A successful load or mismatched diagnostic is an assertion
  failure. `expectErrors` instead lists every diagnostic of the failure in order.
  Expected action diagnostics do not become runtime observer events.
  Both error and boolean expectations are checked for `stepActions` and actions
  executed inside native handlers.
- Native handlers are atomic according to the portable Host contract.
- Local messages, outbound sink messages, runtime-limit observations, and
  runtime diagnostics are recorded and compared separately. When an expectation
  contains `trace`, every Emit, Publish, DispatchStarted, DispatchCompleted,
  RuntimeLimitReached, RuntimeError, MessageScheduled, and MessageDiscarded
  callback is additionally compared as one exact ordered sequence.
- Any unhandled implementation exception is caught at the runner boundary and
  becomes an `error`. Its platform text may be included as nonnormative technical
  detail but never determines a pass.

The runner uses no parallel execution internally. A testframework adapter may
run independent cases concurrently only when it gives each case an independent
environment and the implementation under test permits it. Performance cases
must not be run concurrently unless their selected profile explicitly permits
that measurement mode.

## Kind execution

### Script API

For a source-backed case, the runner compiles each program once and optionally
performs its requested `.gesb` roundtrip. A native-only case skips compilation
and VM setup entirely. The runner creates the declared number of hosts with the declared runtime
limits, links/loads non-deferred programs, registers initially enabled native
handlers, pumps initialization, and executes the ordered steps. With
`hostCount > 1`, the identical immutable Program objects and the same expected
scenario are used independently for every Host; outputs are never merged.

An absent expected channel means the format-defined empty default, not “do not
compare”. Message name, tags, argument order, argument names, value kinds,
units, and non-Binary64 payloads compare exactly. Maps and records use their
portable semantic equality contract.

### Compile and load errors

`compileError` passes only when compilation fails and at least one emitted
diagnostic matches every present expectation field, including required phase
and code. An ordered `errors` expectation instead requires exactly as many
emitted diagnostics as listed, each matching the constraint at the same
position. Successful compilation fails the case.

`loadError` first requires successful compilation and optional binary roundtrip.
It passes only when `Host.Load` fails with a matching diagnostic, or with the
ordered diagnostics of `errors`, and leaves the new host observably unchanged. A compile failure is an error in the test setup,
not the expected load failure.

Diagnostic message text, exception class names, stack traces, and technical
details are never compared.

### Message API

The runner constructs signatures and messages through public portable message
APIs. When an error is expected, only its stable message error code is compared.
Otherwise every present normalized property expectation is exact. Optional
comparisons cover signature, message and handler equality plus the equal-value
hash invariant; ordered values may also be bound through a signature.

When `compareConformanceMessage` is supplied, the runner compares that transport
expectation against the constructed actual message through the runtime-message
conformance comparison operation. Its result must equal `conformanceEquals`.
This operation uses case comparison options and tests the comparison contract
itself; it must not be replaced by public message equality or by a separate
comparison implementation used only for these tests.

### Value API

The runner constructs a portable value, optionally mutates its source arrays,
then compares its normalized representation, public flags/readers, equality and
equal-value hash invariant. This kind does not compile or execute GES source.

### Compile metadata and bytecode constraints

`compileMetadata` inspects only public portable program metadata. `bytecode`
counts the final optimized instruction stream by canonical opcode name.
Compiler-internal AST, lowering nodes, and native enum ordinal positions are not
observable.

### Bytecode snapshot

`bytecodeSnapshot` compiles with the resolved options and produces the canonical
Game Event Script Assembler dump. Expected and actual text are converted to
strict UTF-8 with logical `LF` and compared byte-for-byte. A mismatch records
both texts and the first differing UTF-8 byte offset.

Build metadata that is intentionally implementation-specific must not appear in
a cross-language snapshot, or the case must declare a capability/profile scope
that makes it non-cross-language. Required runtime segments and canonical
portable dump content remain comparable.

### Program binary

`programBinary` resolves one bounded immutable `.gesb` resource, verifies its
SHA-256, and calls the full Program reader. Structural read errors and semantic
validation errors are classified by the stable format-error ranges specified
in [Markdown format](MarkdownFormat.md) and compared without platform exception text.

For a valid Program the runner compares manifest/build identity and all present
metadata expectations, invokes the canonical writer, and compares requested
byte equality and rewrite SHA-256. An optional `gesa` block additionally checks
the parsed Program's canonical dump using the exact comparison defined for
bytecode snapshots. If Steps are present, it loads that parsed
Program into a fresh Host and executes the ordinary initialization and step
pipeline. Embedded source remains provenance and is never opened or compiled.
The runner never interprets `relativePath`; packaging adapters map resource IDs
to files, package resources, or caller-provided memory.

### Performance

A performance case first performs one ordinary correctness execution. A
correctness mismatch is `failed` and no performance pass may hide it.

The environment's exact performance profile selects one expectation profile.
If the environment advertises `performance` but no matching profile exists, the
case is `error` with `conformance.runner.missingPerformanceProfile`; it is not a
skip. Adapters that do not intend to benchmark omit the optional `performance`
capability and receive a normal skip.

Warmup samples are discarded. Measured samples use the workload counts from the
case and the measurement provider's explicitly documented scopes. Each measured
metric must have exactly the declared unit. Bytes are converted to KiB by
division by 1024, never 1000. Per-iteration metrics divide by the exact measured
iteration count.

For every metric, the permitted upper bound is calculated as defined by the
authoring specification. A value equal to the bound passes. A lower value always
passes. NaN, infinity, a negative measurement, missing metric, additional
unexpected required metric, unit mismatch, or invalid iteration count is an
error rather than a regression failure. A finite value above the bound is a
`failed` result with code `conformance.performance.regression`.

Performance values never affect non-performance cases and are not normative
cross-platform equivalence values.

For warmed zero-allocation workloads, input and observer creation, compilation,
linking, initialization, and declared warmup are outside the measurement.
The measured region includes input enqueueing and the declared pump mode;
`frames` must perform the specified frame budget and resume until completion.
Providers observe completed work and, when enabled, counting-observer callbacks
without allocating in those callbacks. Unsupported modes are errors, never
silently measured as another mode.

Allocation evidence measures cumulative allocations, including objects freed
during the interval; live-heap differences and RSS are not substitutes. Each
sample must satisfy a zero bound. Aggregation uses the maximum allocated value,
independently of elapsed-time selection. Positive escaping-allocation and
nonallocating controls verify the measurement mechanism. A missing or inadequate
counter cannot produce a zero-allocation pass.

Native adapters record measurement provenance alongside the portable result:
runtime and build SDK/compiler identity, versions, build configuration, OS and
architecture, memory management, instrumentation, included/excluded scope,
sample values and coverage gaps. Evidence qualifies only the declared scope;
a managed-thread counter cannot certify native heaps or another runtime.
Every port uses the shared workloads with its own suitable instrumentation.
The test adapter's correctness-only reference echo is explicitly not measured
allocation evidence and must be identified as such in its human-readable report.

## Binary64 comparison

Exact mode compares IEEE-754 Binary64 bits after the portable value
canonicalization rules. Consequently stored zero is canonical positive zero and
invalid scalar NaN is observable as `nothing`, not as a NaN payload.

Expected values are compared directly in their declared transport variants.
They must not pass through implementation value factories that can convert
Binary64 to Int64 or otherwise change their declared type. The `NaN` spelling
of invalid mathematics defined by [Number semantics](../Semantics/Numbers.md)
remains an alias for `nothing`. Units remain exact even for infinities.
Int64 range bounds and steps are compared as Int64 values without conversion to
Binary64; Binary64 ranges require Binary64 storage for all three fields.

ULP mode uses the ordered-bit distance algorithm from
[Number semantics](../Semantics/Numbers.md) and the declared non-negative maximum. The mode
applies recursively to finite Binary64 fields in floats, percentages, vectors,
points, ranges, lists, maps, records, messages, and arguments. Infinities require
the same sign. It never weakens type, unit, ordering, key, or count comparison.

## Status and failure classification

Every selected valid case produces exactly one of:

| Status | Meaning |
| --- | --- |
| `passed` | execution and every expectation matched |
| `failed` | the implementation produced a valid observable result that did not match |
| `skipped` | one or more declared optional capabilities were absent |
| `error` | invalid environment/model, missing core support, or runner/implementation failure prevented a valid comparison |

A status has one of the following stable codes:

- `conformance.passed`;
- `conformance.assertion.mismatch`;
- `conformance.runner.missingOptionalCapability`;
- `conformance.runner.missingCoreCapability`,
  `conformance.runner.invalidEnvironment`, `conformance.runner.invalidModel`,
  `conformance.runner.unhandledException`, and
  `conformance.runner.missingPerformanceProfile`;
- `conformance.compile.expectedError` and
  `conformance.load.expectedError`;
- `conformance.performance.regression`;
- `conformance.resource.unavailable`,
  `conformance.resource.limitExceeded`, and
  `conformance.resource.integrityMismatch`.

`failed` means the test reached its intended assertion boundary. Infrastructure
or malformed-input problems are `error`. Adapters must preserve this distinction
instead of mapping both to an assertion failure internally.

The aggregate status is `error` if any case errored, otherwise `failed` if any
case failed, otherwise `passed` if every selected case passed or skipped. A run
containing only skipped cases has aggregate status `skipped`.

## Case result model

Each immutable case result contains:

- full case ID, suite ID, local case ID, display title, kind, level, categories,
  and tags;
- status and stable code;
- missing optional capabilities for a skip;
- zero or more structured mismatches with a path, expected value, actual value,
  and optional diagnostic/source range;
- ordered portable diagnostics and runtime-limit observations when relevant;
- optional actual GESA text for snapshot mismatch/update;
- optional performance profile, measurements, references, and allowed bounds;
- optional nonnormative technical detail.

Expected/actual values use the same portable message/value shapes as the
authoring format. A mismatch path is a stable JSON-Pointer-like ASCII path such
as `/steps/add/local/0/args/0/value`; it does not contain a translated display
message.

A mismatch has required string fields `path` and `code`, optional `expected`
and `actual` portable nodes, and optional `diagnostic`. A result diagnostic uses
required `phase`, `code`, and `message` plus the optional portable fields from
[Diagnostics](../Diagnostics.md); `technicalDetails` may be emitted only as explicitly
nonnormative detail. A performance result contains `profile` and a metric map;
each metric contains canonical Binary64 strings `measured`, `reference`, and
`allowed`, plus `unit` and a boolean `passed`. Missing capabilities are sorted
ordinally. Null is used only for schema fields explicitly shown as nullable;
absent optional diagnostic fields are omitted.

## Aggregate and canonical JSON result

`RunDocument` and `RunCorpus` return an immutable report containing runner and
implementation identity, the exact advertised capability set, aggregate counts,
aggregate status, and ordered case results.

`ConformanceResults.json` is the normative machine result. Its top-level shape
is:

```json
{
  "schemaVersion": 1,
  "runner": {
    "id": "steph.ges.conformance.python",
    "version": "0.1.0"
  },
  "implementation": {
    "id": "steph.ges.csharp",
    "version": "0.1.0"
  },
  "capabilities": ["compiler", "host", "vm"],
  "performanceProfile": null,
  "status": "passed",
  "summary": {
    "total": 1,
    "passed": 1,
    "failed": 0,
    "skipped": 0,
    "error": 0
  },
  "cases": [
    {
      "id": "runtime.math/integer-add",
      "suiteId": "runtime.math",
      "caseId": "integer-add",
      "title": "Integer addition",
      "kind": "scriptApi",
      "level": "atomic",
      "categories": ["conformance"],
      "tags": ["runtime", "math"],
      "status": "passed",
      "code": "conformance.passed",
      "missingCapabilities": [],
      "mismatches": [],
      "diagnostics": [],
      "runtimeLimits": [],
      "actualAssembler": null,
      "performance": null
    }
  ]
}
```

The writer emits strict UTF-8 JSON, no BOM, `LF`, two-space indentation, and a
terminal `LF`. Object property order is the order shown by the V1 schema.
Capabilities are sorted by Unicode-scalar ordinal order; cases retain execution
order; tags and event sequences retain semantic order. Int64, UInt64, and
Binary64 domain values use canonical strings so a JSON implementation cannot
round them through its default number type. Summary counts are JSON integers.

Every case object contains `runtimeLimits`, `actualAssembler`, and
`performance` at the shown positions. Runtime-limit entries contain `name`,
`detail`, and integer `limit`. `actualAssembler` is either the normalized GESA
text or `null`. Performance is either `null` or an object containing `profile`
and a `metrics` object keyed by metric ID; every metric contains, in order,
`measured`, `reference`, `allowed`, `unit`, and `passed`. Optional mismatch and
diagnostic fields are omitted when absent. Optional nonnormative
`technicalDetails` is the final case property when an adapter provides technical
error detail or when explicitly requested from the runner. Adapter `detail` text
is retained verbatim in this nonnormative field; it never determines a verdict.

The normative result contains no timestamp, hostname, username, absolute path,
wall-clock duration, process ID, random build ID, or stack trace. A tool may
write such data to a separate nonnormative envelope.

Result JSON is an execution/exchange format. It is not an alternative test
authoring format and the runner does not read it as a suite.

## Cross-language comparison

Ports are compared through their full canonical results. The comparison uses
only case identity, kind, level, status, and stable code, and ignores the
implementation identity, diagnostics, assembler text, and profile-local
performance data the full result also carries. `sourceDocuments` identifies the
exact corpus. Corpus identity, parser bootstrap, capability policy, and
acceptance are normatively defined in
[Cross-language acceptance](CrossLanguageAcceptance.md).

## Human-readable Markdown report

`ConformanceReport.md` is generated solely from the structured report. It
contains, in order:

- runner/implementation identity and optional performance profile;
- aggregate status and Passed/Failed/Skipped/Error counts;
- advertised and missing capabilities;
- one summary row per case keyed by full stable ID;
- failure/error sections with structured mismatches and diagnostics;
- a performance table with measured, reference, allowed, and unit values.

The Markdown report is informative. The structured report and canonical JSON
define machine meaning; prose wording and table layout may evolve without a
schema-version change.

## Received Markdown

The received writer accepts the original immutable source document plus a
structured run report. It may update only:

- the scalar token of a selected performance metric's `reference`; and
- the payload range of the selected case's `gesa` block.

It uses the parser's original UTF-8 source ranges. Every byte outside the
replaced ranges is copied exactly, including prose, comments, whitespace,
tables, line endings, BOM presence, tolerances, and maximum values. Replacements
use the original document line-ending style where a style is unambiguous.

Overlapping, missing, stale, or ambiguous ranges are an error. The received
writer returns bytes/text to its caller and never overwrites a source file. A
filesystem or testframework adapter may save `<Suite>.received.md` as an
explicit approval candidate.

The portable writer updates every performance measurement and actual assembler
present in the selected report results for the source suite. A report may be a
whole-corpus report, but matching full/local IDs, title, kind, level, performance
profile, metric set, current reference, and unit must agree with the parsed source.
It reports `conformance.received.invalidReport`,
`conformance.received.missingCase`, `conformance.received.missingRange`,
`conformance.received.staleRange`, or
`conformance.received.overlappingRange` for incompatible reports, missing
ranges, stale range contents, or overlaps. A mixed-line-ending source has no
unambiguous document style; inserted multiline GESA then uses `LF` while all
existing bytes remain untouched.

The independent Python tool retains `sourceDocuments` (suite ID mapped to the
SHA-256 of the document's original bytes) and may retain `measurementEvidence`
alongside the portable report fields. `sourceDocuments` identifies the corpus
and binds Received updates to exact inputs; `measurementEvidence` retains raw
instrumentation controls/samples. Neither becomes an adapter expectation. See [Python runner](PythonRunner.md).

## Adapter responsibilities

A CLI or testframework adapter may discover files, read bytes, provide fixture
resources, choose a performance profile, and write result/report/received
artifacts. It must:

- pass document bytes to the portable parser under explicit limits;
- expose every H2 case as an individually addressable test when the framework
  supports parameterized tests;
- preserve the runner's stable full ID in display/output metadata;
- use the same runner path for individual and aggregate execution;
- avoid replacing skipped/error distinctions with framework-specific guesses;
- never modify the authored suite without a separate explicit approval action;
- retain the full result of a complete corpus run as the comparison and
  diagnostic source;
- compare ports by full stable case ID and corpus identity (`sourceDocuments`),
  never by native testframework names or discovery order.

Framework assertions, reflection-based discovery, environment-variable lookup,
and filesystem paths belong to adapters, not to the portable parser, normalized
model, runner, result writers, or received writer.

Adapters execute crash-sensitive cases under process isolation. Their documented
selection must apply to individual and full-corpus runs, with every case executed
exactly once. The shared `program.call-graph-depth` suite requires this isolation,
including its shallow controls. Its semantic contract remains ordinary
`programBinary` validation and canonical rewriting; no process or stack-setting
fields are added to Markdown.

The worker runs the existing parser and runner for exactly the requested full
case ID. The adapter bounds wall time and captured output and validates one
complete result against the case and input identities before incorporating it
into the corpus report. Process termination, timeout, output overflow, and
missing, malformed, duplicate, or unrelated results fail the case rather than
passing or skipping it. A structured worker failure remains a failure. Native
exit codes and requested thread-stack sizes are technical evidence, never
binary expectations. Process control, timers, threads, and result transport
remain native adapter responsibilities.
