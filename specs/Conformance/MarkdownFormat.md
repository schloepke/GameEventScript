<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Conformance Markdown format specification

This document is the normative authoring-format specification for portable Game
Event Script conformance suites. The key words **must**, **must not**,
**required**, **should**, and **may** are to be interpreted as normative
requirements.

The format is intended to be implemented independently in C#, Swift, Kotlin,
Go, Rust, C++, and other ports. It is deliberately a small structural Markdown
scanner plus a strict YAML subset. It is not CommonMark plus full YAML.

Conformance Markdown is test data. It is not the product message/wire format.

## Encoding and logical lines

- A document is strict UTF-8. An optional UTF-8 BOM is recognized only at byte
  offset zero and is not part of the document content. The same byte sequence
  elsewhere represents the ordinary Unicode scalar U+FEFF and is retained,
  including inside a GES source payload.
- `LF`, `CRLF`, and `CR` are recognized as logical line endings. A parser
  interprets all three as `LF`; other Unicode line separators are ordinary text.
- Source ranges are offsets and lengths into the original UTF-8 byte sequence,
  excluding an optional BOM. This permits a received writer to preserve all
  unrelated bytes exactly.
- Line and column diagnostics are one-based Unicode-scalar positions. A tab is
  one scalar for column counting.
- Structural markers are recognized only at column zero and only outside a
  fenced block. Their ASCII spelling and case are exact.
- A document containing invalid UTF-8, an unclosed recognized fence, or a NUL
  byte is invalid.

## Structural Markdown profile

Only the following Markdown structures carry V1 semantics:

- the YAML frontmatter at the beginning of the file;
- headings whose line starts exactly with `## Test: `;
- the reserved heading `## Fixtures` before the first test;
- the exact heading `### Steps` inside a test;
- fenced blocks with one of the recognized info strings below;
- the pipe table immediately following `### Steps`.

All other headings, paragraphs, lists, block quotes, callouts, and code blocks
are prose. They are retained by the source document but ignored by the parser.
An unrecognized fenced block whose info string starts with `ges` inside a test
is an error, because it is likely a misspelled semantic block.

### Canonical human-readable layout

Normative suites in the checked-in corpus must use a single H1 display title
immediately followed by this caution callout:

```markdown
> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.
```

A short suite-level explanation follows the callout. Every test must be
preceded by a `---` thematic break, followed by its `## Test: ` heading and a
short prose explanation of the behavior under test. Semantic blocks use these
H3 display headings:

| Heading | Content that follows |
| --- | --- |
| `### Case description` | the `gesBlock: case` YAML fence |
| `### Source code under test` | one or more `ges` source fences |
| `### Steps` | the executable Steps table |
| `### Expectation` | the `gesBlock: expect` YAML fence |
| `### Expected Game Event Script Assembler` | the `gesa` snapshot fence |

Except for the already semantic `### Steps` heading, these presentation
elements remain nonsemantic in V1. A conforming parser must derive behavior from
the semantic fences and Steps table rather than from prose or presentation
headings.

### Frontmatter

After the optional BOM, the first logical line must be exactly `---`. The next
line that is exactly `---` closes the frontmatter. `...` is not a closing
marker. The content between the markers is one YAML-subset mapping. No content
may precede the opening marker.

### Test boundaries

A line of the form

```text
## Test: Display title
```

starts a test. The title is trimmed of surrounding ASCII space and tab and must
not be empty. It is a display value only. It may change without changing test
identity.

The test continues up to, but does not include, the next `## Test: ` heading or
the end of the document. Other H2 headings do not end the test. A suite must
contain at least one test.

### Fixtures

`## Fixtures` may occur at most once and only before the first test. Everything
from that heading to the first test is nonnormative documentation, including
tables and recognized-looking code examples. A V1 parser must not materialize,
resolve, substitute, or execute these values.

A future matrix feature must use a new explicitly versioned construct. No later
format version may silently reinterpret a V1 `## Fixtures` section as executable
data.

### Fenced blocks

A semantic fence inside a test starts with exactly three backticks at column
zero, followed by one of these exact info strings, and ends with exactly three
backticks at column zero:

| Info string | Meaning | Cardinality |
| --- | --- | --- |
| `yaml` with `gesBlock: case` | Case metadata and execution configuration | exactly one per test |
| `ges` | One GES source input | kind-dependent |
| `yaml` with `gesBlock: expect` | Structured expectations | zero or one, kind-dependent |
| `gesa` | Expected Game Event Script Assembler dump | exactly one for `bytecodeSnapshot`; optional for a valid `programBinary` |

Opening or closing fences may not have trailing whitespace. Semantic fences may
not be indented or nested. The payload is the sequence of logical content lines
joined by `LF`; the structural line ending immediately before the closing fence
is not part of the payload. An author can represent a terminal payload newline
by leaving an additional empty content line before the closing fence.

GES source and GESA payloads are passed on with logical `LF` line endings. Every
exact `yaml` fence inside a test is semantic, uses the YAML subset below, and
must contain exactly one root discriminator named `gesBlock`. Its value is
exactly `case` or `expect`. Additional fence text such as `yaml ges-case` is not
part of V1 and is rejected as an unknown semantic fence. YAML fences outside a
test, including those under `## Fixtures`, remain ordinary documentation.

## Portable YAML subset

The frontmatter, semantic `yaml` blocks, and YAML flow values all use the same
restricted YAML 1.2-inspired profile.

### Supported forms

- one root mapping;
- block mappings and block sequences using exactly two spaces per indentation
  level;
- flow mappings `{ key: value }` and flow sequences `[value, value]` on one
  logical line;
- plain, single-quoted, and double-quoted scalar values;
- comments beginning with `#` outside quotes when `#` is the first non-space
  character or is preceded by whitespace;
- lowercase `null`, `true`, and `false`;
- signed base-10 integers with grammar `-?(0|[1-9][0-9]*)`;
- finite decimal values with JSON number grammar. A decimal token is retained
  losslessly until its schema field converts it to Int64, UInt64, or Binary64.

Block mapping keys must be a plain token matching
`[A-Za-z][A-Za-z0-9_.-]*` or a quoted string. Keys are case-sensitive. Duplicate
keys are invalid after quoted-string decoding. Tabs are invalid in indentation.
Trailing whitespace has no meaning.

Double-quoted strings support the JSON escapes `\"`, `\\`, `\/`, `\b`, `\f`,
`\n`, `\r`, `\t`, and `\uXXXX`; a valid surrogate pair represents one Unicode
scalar and an unpaired surrogate is invalid. A single quote inside a
single-quoted string is written as `''`. Plain strings must be quoted when they
would otherwise be resolved as null, boolean, or number. Values beginning with
`#`, `&`, `*`, `!`, `%`, `@`, or a backtick must be quoted.

### Explicitly unsupported forms

Anchors, aliases, merge keys, tags, directives, block scalars (`|` and `>`),
complex keys, explicit `?` keys, multiple YAML documents, implicit dates,
sexagesimal numbers, non-decimal integers, `.nan`, `.inf`, and implementation-
specific scalar resolution are invalid. A parser must report them; it must not
silently accept a larger host-library YAML dialect.

Schema mappings are closed. An unknown property is an error unless this
specification explicitly declares it open. Property names are always matched
case-sensitively.

The mappings keyed by declared IDs or canonical names are intentionally open:
step expectations by Step ID, performance profiles by Profile ID, metrics by
Metric ID, and opcode `counts`/`minimumCounts` by canonical opcode name. Their
keys and values are still fully validated by the enclosing schema.

## IDs, suite frontmatter, and inheritance

An ID component matches:

```text
[a-z][a-z0-9]*(?:[.-][a-z0-9]+)*
```

`suiteId` and each case-local `id` use this grammar. The full case ID is
`suiteId + "/" + case.id`. Suite IDs must be unique in a corpus and case IDs
must be unique in a suite. IDs are never derived from a path, heading, title, or
testframework method.

The frontmatter root supports these fields:

| Field | Type | Required | Meaning |
| --- | --- | --- | --- |
| `formatVersion` | integer | yes | must be `1` |
| `suiteId` | string | yes | stable suite identity |
| `title` | string | no | display title; otherwise `suiteId` |
| `kind` | test-kind string | no | default test kind |
| `level` | `atomic` or `scenario` | no | default level |
| `categories` | ID sequence | no | default runner/framework categories |
| `tags` | string sequence | no | default tags |
| `requires` | capability requirement | no | default capabilities |
| `compile` | compile options | no | default compile options |
| `runtimeLimits` | runtime-limit mapping | no | default runtime limits |
| `comparison` | comparison options | no | default value comparison |

The same defaultable fields may occur in the `gesBlock: case` mapping. Resolution
follows these rules:

- a test scalar replaces the suite scalar;
- `compile`, `runtimeLimits`, and `comparison` are overlaid by field, with test
  fields replacing fields of the same name;
- suite categories/tags followed by test categories/tags are concatenated and
  then de-duplicated by exact ordinal spelling while retaining first occurrence;
- core and optional capability lists are combined and de-duplicated in the same
  way;
- all other case fields are never inherited.

`level` must resolve to a value; it is never inferred from a directory. `kind`
must also resolve to a supported value.

A capability requirement has this shape:

```yaml
requires:
  core: [compiler, host, vm, external-types]
  optional: []
```

Core capabilities required by a test kind are added implicitly and cannot be
downgraded to optional. Capability behavior is defined by
[Runner](Runner.md).

## Case metadata

Every test contains exactly one `yaml` root mapping whose first-class
discriminator is `gesBlock: case`. It supports:

| Field | Type | Required | Meaning |
| --- | --- | --- | --- |
| `gesBlock` | `case` | yes | identifies this YAML block as case metadata |
| `id` | ID | yes | stable local identity |
| `kind` | test-kind string | inherited | kind override |
| `level` | level string | inherited | level override |
| `categories` | ID sequence | no | additional categories |
| `tags` | string sequence | no | additional tags |
| `requires` | capability requirement | no | additional requirements |
| `compile` | mapping | no | compile options |
| `runtimeLimits` | mapping | no | host runtime-limit overrides |
| `comparison` | mapping | no | value comparison override |
| `sources` | source descriptor sequence | conditional | names and program grouping |
| `random` | mapping | no | deterministic random configuration |
| `publishSink` | `accept`, `absent`, `reject`, or `throw` | no | configured publish-sink behavior; default `accept` |
| `externalTypeRegistry` | `environment`, `absent`, or `mismatch` | no | runtime registry used for External-Type link tests; default `environment` |
| `hostCount` | positive integer | no | run the same compiled Programs and expectations independently in this many Hosts; default `1` |
| `deferredPrograms` | ID sequence | no | source-program groups loaded only by a native host action |
| `nativeHandlers` | sequence | no | declarative portable native handlers |
| `handles` | mapping | no | [handle setup](#handle-setup) and scripted resolver answers |
| `schemas`, `imports`, `open` | string sequences | no | [import setup](#import-setup) of the compiler |
| `stepActions` | mapping | no | ordered host actions performed immediately before a named step's Receive |
| `messageApi` | mapping | `messageApi` only | signature and message input |
| `valueApi` | mapping | `valueApi` only | portable value construction, comparison, copy, literal parsing or Text trimming input |
| `schemaApi` | mapping | `schemaApi` only | Schema sources, a root, parameters and what to encode, decode or check |
| `networkApi` | mapping | `networkApi` only | Schema sources, a network, connection options and scripted session steps |
| `functionApi` | mapping | `functionApi` only | A random seed and the scripted calls of exported functions |
| `editing` | mapping | `editing` only | Documents and the questions about places of the texts |
| `formatting` | mapping | `formatting` only | The language, settings and text of a layout |
| `documentApi` | mapping | `documentApi` only | GES document text or root value, with optional printing |
| `binaryFixture` | mapping | `programBinary` only | immutable `.gesb` fixture manifest entry |
| `performance` | mapping | `performance` only | workload configuration |

Compile options are:

```yaml
compile:
  debugInfo: [debugSymbols, sourceMap, sourceArchive]
  binaryRoundTrip: false
  messages: warn
```

`debugInfo` is a sequence containing each listed value at most once. An empty
sequence means no debug segments. Its default is all three values.
`binaryRoundTrip` defaults to `false`; when true, the compiled program is
written as canonical `.gesb`, read again, and only then used by the test.
Enabling it implicitly requires the core capability `program-binary`.
`messages` is `off`, `warn` or `error`, the level of the [message checks](../Language.md#message-checks) for every
compilation of the case (Since: Unreleased). Its default is `warn`, that of the compiler; the adapter gets the field only when the case has it.
A case that pins `warnings` and does not test messages takes `off`; one that does not compare warnings needs no level.

`runtimeLimits` uses the exact portable names `maxProcessedMessagesPerRun`,
`maxQueuedMessages`, `maxExecutionSteps`, `maxRegisterValues`,
`maxLoopIterations`, `maxCallDepth`, `maxRandomScopeDepth`, `maxRangeItems`,
`maxGeneratedCollectionItems`, `maxValueDepth`, `maxDiceCount`, `maxDiceSides`,
`maxNamedTimers`, `maxPendingTransactions`, `maxTransactionLog`, `maxIdempotencyKeys`, `maxIdempotencyKeysPerParty`,
`maxCompensationImages` and `idempotencyWindowMicroseconds`, the host's idempotency window (**Since: 0.7.0**). Values
are positive integers; `maxCompensationImages` may also be 0, which disables its bound.
Omitted fields use Core defaults.

`comparison` is:

```yaml
comparison:
  binary64:
    mode: exact
```

or:

```yaml
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
```

Exact comparison is the default. ULP mode is allowed only where platform math
or another documented operation requires it. Kind, unit, integer, text,
boolean, tag, ordering, and structure remain exact in both modes.

`random` contains exactly one of `seed` (signed Int64), `sequence` (a
non-empty sequence of canonical Binary64 strings), or `entropy` (a non-empty
string of uppercase hexadecimal byte pairs without separators or a prefix).
For example, `random: { entropy: "0001FF" }` supplies the three ordered bytes
`00`, `01`, and `FF` to the host builder's entropy configuration. The runner
must exercise that configuration path instead of replacing the bytes with a
precomputed seed. Seed derivation follows
[Entropy-to-seed mixing](../Semantics/Determinism.md#entropy-to-seed-mixing).
Invalid entropy encodings and combined random configurations are rejected with
`conformance.schema.invalidValue`.

Tests that execute a random operation must supply deterministic random
configuration. V1 test kinds do not support expectations based on
nondeterministic behavior; fixed entropy input never acquires platform entropy.

### Sources and programs

The order of `ges` fences is compiler input order. If `sources` is absent,
exactly one `ges` fence is required and receives source name
`<suiteId>.<caseId>.ges` and program ID `main`.

If `sources` is present, it must contain exactly one descriptor per `ges` fence:

```yaml
sources:
  - name: rules.ges
    program: rules
  - name: helpers.ges
    program: rules
  - name: opponent.ges
    program: opponent
```

`name` is a non-empty portable source name, not a path to open. `program` is an
ID and defaults to `main`. Sources with the same program ID are added to one
compiler builder in descriptor order. Programs are loaded into the host in the
order their ID first occurs. Interleaving descriptors for different programs is
valid but should be avoided for readability.

No parser or runner opens a source path. For `programBinary`, source fences are
provenance: they record the logical compiler input named by the manifest but are
not compiled or substituted by the runner. External binary bytes use only the
resource-resolver contract defined below.

### Binary fixture manifest entries

Each `programBinary` test contains exactly one `binaryFixture` mapping:

```yaml
binaryFixture:
  id: gesb-v1-valid-runtime
  resourceId: gesb-v1.valid-runtime
  relativePath: GesbV1/valid-runtime.gesb
  sha256: 594808EB171F039AF2182A22360C39183CC4960412EF3D76B97E3632603EECF8
  compilerId: steph.ges.compiler.csharp
  compilerVersion: 0.1.0
  programVersion: 42
  compareCompiledRuntime: true
  derivation: optional human-readable transformation description
```

`id` and `resourceId` are stable portable IDs. `resourceId` is the only value
given to the injected resolver. `relativePath` is packaging metadata using
forward slashes; it must be relative, contain no empty, `.` or `..` component,
and is never opened by the parser or runner. `sha256` is exactly 64 uppercase
hexadecimal digits and identifies the complete resource bytes. Compiler ID and
version, resolved `compile` options, source fences, and the required
`programVersion` record reproducible provenance. `compareCompiledRuntime`
defaults to false; when true it requires source and `compiler`, compiles exactly
one source Program group with the recorded ProgramVersion, and compares only
the canonical Required Runtime sections. BuildMetadata and optional debug/source
sections therefore may differ between language compilers. `derivation` is used
only when helpful to explain a deliberately altered fixture and is
non-executable.

### Declarative native handlers

The V1 shape preserves portable host-dispatch cases and supports a closed set of
host-lifecycle actions:

```yaml
nativeHandlers:
  - id: notify-handler
    message: Notify
    parameters: [playerId, count]
    messageName: false
    priority: 0
    initiallySubscribed: true
    throw: false
    actions:
      - loadProgram: deferred-rules
      - subscribeHandler: late-handler
    emit:
      - name: ExternalSeen
        forwardArguments: true
```

`message` is required. `messageName: true` selects name-only matching and then
`parameters` must be empty; its default is false. `id` defaults to the stable metadata-order name
`native-0001`, `native-0002`, and so on. `parameters` defaults to an empty
ordered sequence, `priority` to zero, `initiallySubscribed` to true, `throw` to
false, and `actions`/`emit` to empty. An emit entry requires `name` and exactly
one of `forwardArguments: true` or an ordered `args` sequence.

> **Since: 0.7.0** — native tag filters

The optional `matchingTags` and `withoutTags` lists, empty by default, give the
subscription's tag filters as the host's `Subscribe` and `SubscribeMessageName`
take them: a message must carry every `matchingTags` tag and none of the
`withoutTags` tags. Each entry is a tag name, with or without a leading `#`
(quote `"#radar"` in YAML).

An optional `faultCode` string selects a deliberate native-handler runtime fault
with that caller-chosen diagnostic code, for example `faultCode: test.nativeFault`.
It is absent by default, must not be empty or whitespace-only, must not start
with `runtime.`, and cannot accompany `throw: true`. Both failure modes abort
before actions or emits: `throw: true` raises an unanticipated platform exception,
while `faultCode` reports a deliberate diagnostic using the platform's failure
transport (`GesExtensionFaultException` in C#). The Host supplies
the active handler context as defined in [Diagnostics](../Diagnostics.md).

With `faultCode`, an optional `faultContext` mapping accepts only `programName`
and `handlerName`, each a string or null. An omitted or null field is absent in
the diagnostic supplied by the native fixture; the Host then fills available
context. Supplied strings must be preserved. `faultContext` without `faultCode`
is invalid. This is portable diagnostic input, not an exception-class selector.

Each action mapping contains exactly one of `loadProgram`, `detachProgram`,
`subscribeHandler`, or `unsubscribeHandler`, plus an optional boolean
`expectResult` or diagnostic `expectError` or `expectErrors`. Its operation value
is an existing program or native-handler ID of the appropriate kind. Only a program listed in
`deferredPrograms` may be a `loadProgram` target. Actions execute in metadata
order before emits. `expectResult` compares the portable boolean operation
result, only for `measureDocument` below a map of numbers and for `callFunction` a line of text. Repeated detach/unsubscribe operations return false after the first
state change; load/subscribe ensure the target is active and return true.

Of these four, only `loadProgram` accepts `expectError` and `expectErrors`, which are mutually
exclusive with `expectResult`. It uses the structured diagnostic fields described below,
requires `phase: link` and a `code`, and may constrain context such as
`programName`:

```yaml
stepActions:
  rejected:
    - loadProgram: deferred-rules
      expectError:
        phase: link
        code: link.initializationQueueFull
        programName: rules
```

`expectError` constrains the first diagnostic of the failure; `expectErrors`,
exclusive with it, is a non-empty list that matches every diagnostic in order.
The runner requires the load to fail with that diagnostic, handles the expected
failure, and continues subsequent actions and steps. Successful loading or a
different diagnostic fails the assertion. The diagnostic is an action result,
not a RuntimeError observer callback. The same rules apply to actions inside a
native handler. The set remains closed and declarative; arbitrary native code
is not test data.

A `scriptApi` case with at least one native handler may have no GES source and
thereby defines a native-only Host. `hostCount` is between 1 and 256
(default 1); every Host loads the same immutable compiled Program objects,
but owns independent Context, queue, random generator and VM state. Expectations
are compared independently for every Host. This option is intended for Program
reuse and isolation tests, not performance measurement.

`publishSink` configures the fixed test sink. `absent` installs no sink;
`accept` records the call and returns true; `reject` records the call and returns
false; `throw` records the call and throws a platform exception which the Host
must convert to the portable `runtime.publishSinkFailure` diagnostic. Outbound
messages record calls handed to the sink, regardless of acceptance.

`externalTypeRegistry` leaves the runner environment's registry unchanged for
`environment`, installs no runtime registry for `absent`, and installs a fixed
constructor with a deliberately different definition for `mismatch`. The
compiler still has the environment's [declarations](Environment.md#declarations-for-the-compiler) in all three modes.

`stepActions` is a mapping from an existing Step ID to the same ordered,
closed host-action sequence used by native handlers. These actions execute
immediately before that step's `Receive`. This makes enqueue/load ordering and
changes while a VM is paused expressible without embedding test callbacks.

> **Since: 0.7.0** — host reset actions

`resetHost: host` calls the host's reset and `startHost: host` calls Start; the
target is always the literal `host`. Both are allowed in `stepActions` and
native-handler actions and accept `expectResult`. Reset reports true, or false
when the host rejects it (for example while it is pumping, which is always the
case inside a native handler). Start reports whether the host is ready afterwards,
and false when the call is rejected.

> **Since: 0.7.0** — wanted message actions

`wantsMessage: { name: Sensed, tags: ["#radar"] }` asks the host's
[`Wants`](../HostRuntime.md#message-semantics) whether a current registration could take a message of that name and
those tags; its target is a map instead of a string, with the message `name` and the optional `tags`, a list of tag
names given with or without `#` and passed as given, empty by default. The name may be a system endpoint name, which
`Wants` answers with false. `handlerRevisionChanged: host` reports whether the host's `HandlerRevision` changed since
the previous `handlerRevisionChanged` action of the scenario, or since the host was built; the target is always the
literal `host`. Both are allowed in `stepActions` and native-handler actions and accept `expectResult`.

> **Since: Unreleased** — function call action

`callFunction: { name: absorb, labels: ["_", damage], args: ["@Unit:1", "4"] }` calls an exported function
[through the host](../HostRuntime.md#function-calls-of-a-host). Its target names the function by `name` and `labels`, by default none, of
`program`, by default `main`, and passes `args`, written as for [`functionApi`](#functionapi). The function is prepared at the first call with the
same program, signature, `stepLimit` and `seed` (an Int64), both optional; `callLimit` is the step limit of this call alone. `expectResult` is the line
`completed <value>`, `failed #<tag> [<details>]`, `rejected #<reason>`, `limitReached <code> <limit>`, `faulted <code>` or `refused <code>`,
with ` after <n> steps` at its end when the target has `steps: true`. The action is allowed in `stepActions` and native-handler actions, and its
cases name the optional capability `function-calls`.

> **Since: 0.7.0** — storage limit action

`setStorageLimit: "4096"` sets the host's [storage limit](../HostRuntime.md#storage) in logical bytes; its argument is a
canonical nonnegative Int64 decimal string, and `"0"` removes the limit. It is allowed in `stepActions` and native-handler
actions, accepts `expectResult` and reports true.

> **Since: 0.7.0** — reported changes action

`reportChanges` reports one batch of changes of native sources to the host, as an embedding's
[`ReportChanges`](../HostRuntime.md#deferred-sends) call does. Its target is a nonempty list of changes instead of a
string; each change is `{ handle: "@Target:3", kind: changed, record: "..." }` with `kind` one of `created`, `changed`
or `removed`, and `record` a strict literal of the new state, required unless the kind is `removed`, where it is absent.
For a type with `views` of the handle setup the optional `projection` names the view the entry changed in, left out for the
full state, and the record is the view's.
The adapter's scripted resolver and source answer later reads with the reported states. It is allowed in `stepActions`
and native-handler actions, accepts `expectResult` and reports true; the batch is applied when the host's next pump
starts, so all its changes fire each watcher at most once.

> **Since: 0.7.0** — accepted subscription action

`acceptSubscription` reports an owner's acceptance of a subscription, as a network connection's call of
[`AcceptSubscription`](../HostRuntime.md#subscriptions) does. Its target is a map: `target` names the subscription as
`@Target` for a store, as `root @Ship:1` for the parts of a root, written as the part type's handle without a part, or
as a handle text for an entry, and `fill` lists the initial state the cache applied before the answer as
`{ handle: "@Target:3", record: "..." }` with `record` a strict literal. The optional `projection` names the view of the target
and of the filled states. The adapter's cache resolver then holds those
handles and answers later reads with their states without reporting changes, and the host takes the membership of
covered filtered watches from them. It is allowed in `stepActions` and native-handler actions, accepts `expectResult`
and reports the host's result.

> **Since: 0.7.0** — store load action

`loadStores` loads a store document into the host's stores, as an embedding's
[`LoadStores`](../HostRuntime.md#loading-stores) call does. Its target is a map instead of a string:
`{ document: "...", types: [Unit, Player] }` with `document` the document text and the optional `types` a list of
distinct handle type names without `@`; without `types` the header's types are loaded. It is allowed in `stepActions`
and native-handler actions. With `expectResult` it reports true when the load's transaction committed and false when
the transaction was rejected or the host refused the call (always the case inside a native handler). A document that
cannot be read reports its diagnostics in phase `store` instead, with `code`, `line` and `column`; `expectError` and
`expectErrors` constrain them exactly as for `loadProgram`.

> **Since: 0.7.0** — store print action

`printStores` prints the host's owned stores as an embedding's
[`PrintStores`](../HostRuntime.md#printing-stores) call does and keeps the text in the scenario; the printed layout is
not observed. Its target is a map with the optional `types`, a list of distinct handle type names without `@`, and the
optional `blocks: true`, which prints with the blocks layout option:
`printStores: {}` prints the types of the host's own storage. With `expectResult` it reports true when the host printed and false when it
refused the call: a type it does not own, or a call inside a native handler. `loadStores: { printed: true }` (with
optional `types`) loads the text of the scenario's last successful print, or an empty text before any.

*Since: Unreleased —* `printStores: { committed: true }`, without other members, prints the types of the host's own storage and
reports true when the text is the one the [commit writer](../HostRuntime.md#commit-writer) of the [handle setup](#handle-setup) got from
its last commit's `PrintStores` during the call; it reports false before any commit.

*Since: Unreleased —* a print that the host could not load ([store document limits](../HostRuntime.md#store-document-limits)) reports
the diagnostic of its `document.limitExceeded` in phase `store` with `code`, `line` and `column`, which `expectError` and
`expectErrors` constrain as for `loadStores`.

> **Since: Unreleased** — document measurement action

`measureDocument` measures a text with the host's current [store document limits](../HostRuntime.md#store-document-limits), as an
embedding's `Measure` call does. Its target has either `document`, the text, or `printed: true`, the text of the scenario's last
successful print or an empty text before any. Its `expectResult` is a map with exactly `scalars`, `items` and `percent`, nonnegative Int32
integers; an expectation for a printed text would depend on its layout, which is not observed. A text that is no readable document
reports the diagnostic of its reading error in phase `store`, which `expectError` and `expectErrors` constrain as for `loadStores`.
It is allowed in `stepActions` and native-handler actions.

> **Since: Unreleased** — store document limits action

`setStoreDocumentLimits: { scalars: 60, items: 4 }` sets the host's
[store document limits](../HostRuntime.md#store-document-limits), which apply to its next load or print. Both members are optional
Int32 integers: a member left out is the limit of every document, and 0 or less is no limit. It is allowed in `stepActions` and
native-handler actions, accepts `expectResult` and reports true.

> **Since: 0.7.0** — change request actions

`submitChangeRequest` submits a [change request](../HostRuntime.md#change-requests) to the host as its owner, as an
embedding's `SubmitChangeRequest` call does, with the adapter's recording answer sink. Its target is a map:
`{ author: 2, transaction: 11, operations: [...] }` with `author` (a positive party id), `transaction` (the author's
positive transaction id) and a nonempty `operations` list in block order. Each operation has `verb`, one of `set`, `add`,
`subtract`, `scale`, `raise`, `lower`, `append`, `removeFirst`, `remove` and `removeAll`, and `type`, a handle type name
without `@`; optionally `entry` (a handle's text form), `path` (a [change path](../HostRuntime.md#change-paths) such as `"tags[2]"`) and
`value` (a strict literal of the operand) and, on `set`, `removeFirst` and `remove` or below a List element, `base`, the operation's
[base](../HostRuntime.md#change-bases) as `absent`, `bytes:<hex>` (at most 8 bytes in lowercase hexadecimal, possibly
none) or `hash:<16 hex digits>`. The map may add `overwrite: true` for a `transaction overwrite` block. It reports true; the host answers at its next pump, or at once when its queue
is full.

`checkChangeRequest` checks a request of the same form with the public [change check](../HostRuntime.md#change-checks)
against the types the handle setup registers with the host, as an embedding's `GesChangeCheck.Check` call does: each
store, source and resolver of the setup, with its scripted answers, reads the committed entries. It runs at once,
changes nothing, records its result in `changeChecks` and reports true.

`answerChangeRequest` answers a request a participant left pending, as `AnswerChangeRequest` does. Its target is
`{ id: 1, decision: accept }`: the owner's transaction id and either `accept` or `{ reject: refused, detail: tag }`,
which may add `issues` (see below). An
accepting answer makes the scripted participant write the proposed states and report them as `reportChanges` does. It
reports whether the request was pending.

`receiveChangeAnswer` gives the host the owner's answer to a request it sent through a route, as `ReceiveChangeAnswer`
does. Its target is `{ id: 1, decision: accept }`: the host's own transaction id of the sent block and either `accept`
or `{ reject: reason, detail: tag }` with any [transaction reason](../Language.md#transactions); a `conflict` rejection
may add `conflicts: n`, the positive number of conflicts the owner parked, and any rejection `issues`, a nonempty list of
`{ operation: n, detail: tag }` [issues](../HostRuntime.md#answer-issues) with strictly ascending 0-based operation
positions and an optional detail. It reports whether
the host still waited for that answer.

`compensateChangeRequest` asks the host as owner to [compensate](../HostRuntime.md#compensation) a request it applied,
as `CompensateChangeRequest` does, with the adapter's recording compensation sink. Its target is
`{ author: 2, transaction: 11, type: Unit }`: the author's party, the author's transaction id and the type of the
request's first operation without `@`. It reports true. `receiveCompensationAnswer` gives the host the owner's answer to
a compensation it sent through a route, as `ReceiveCompensationAnswer` does. Its target is `{ id: 1 }` for a compensated
request or `{ id: 1, reason: conflict }` with `conflict`, `expired`, `notFound`, `notCompensable`, `unreachable` or
`ownerLimit`; it reports whether the host awaited that answer. All five actions are allowed in `stepActions` and native-handler actions and
accept `expectResult`.

> **Since: 0.7.0** — lease action

`lease` runs one step of a [`schemaApi` case with leases](#schemaapi) on the `leases` of the handle setup and reports true; its
`advance` is only `0`, since `advanceMicroseconds` moves the clock. `submitChangeRequest` may add `session`, the number of the author's session in these leases, which the request
[names](../HostRuntime.md#leases-in-a-host); 0 or none is no session. The observation `leases` of a phase is the list of lines the steps, the policy and the
listener traced in it.

## Ordered steps

Runtime and performance tests express chronological input in exactly one table
under an exact `### Steps` heading. After optional blank lines, its header and
delimiter are exactly:

```text
| step | receive | pump | budget |
| --- | --- | --- | --- |
```

Each following nonblank pipe-table row has four cells:

- `step` is an ID unique within the case;
- `receive` is the exact incoming message name;
- `pump` is `completion`, `frames`, `enqueue`, or `frame`;
- `budget` is empty for `completion` and `enqueue`, and a positive UInt32 for
  `frames` and `frame`.

Cells are trimmed of surrounding ASCII space and tab. Backslash escapes, inline
Markdown, multiline cells, and additional columns are not supported. A table
ends at the first blank or non-table line. At least one row is required whenever
the test kind requires steps.

For `completion`, the runner calls the synchronous run-to-completion operation
once. For `frames`, it repeatedly executes frames of the specified budget until
the host is idle or reports a runtime limit. The expectation records whether at
least one frame returned `paused`. `enqueue` performs no pump after `Receive`.
`frame` performs exactly one `ExecuteFrame(budget)` call and records whether
that result was paused. Both record the opcodes each frame reports.

The corresponding `yaml` block with `gesBlock: expect` keys its detailed input
and outputs by step ID:

```yaml
gesBlock: expect
steps:
  add:
    input:
      tags: []
      args:
        - name: value
          value: { type: ":Number.int64", value: "7" }
    accepted: true
    local:
      - name: Done
        args:
          - name: result
            value: { type: ":Number.int64", value: "12" }
    outbound: []
    paused: false
    runtimeLimits:
      include: []
      exclude: []
    diagnostics: []
    trace:
      - event: publish
        message: { name: Remote }
        result: { localAccepted: true, outboundAttempted: true, outboundAccepted: false, anyAccepted: true }
```

`input.tags` and `input.args` default to empty. `accepted` defaults to true;
`local`, `outbound`, runtime-limit lists, and diagnostics default to empty.
`paused` is optional and is not compared when absent. `frameOpcodes` (**Since: Unreleased**) is optional too: the list of the executed
opcodes that each frame of a `frames` or `frame` step reports, in frame order, such as `[1, 14, 1, 0]`; the last frame may
only complete the message. A step expectation key
must name a table row, and every table row may have at most one expectation
entry. Message lists and argument lists are order-sensitive. `local` observes
both Emit and the local half of Publish; `outbound` observes messages handed to
the configured publish sink in call order.

**Input rejection** (**Since: 0.7.0**). A step whose Receive throws instead of enqueuing its input, such as an argument holding a handle with an unresolved
ref, expects `accepted: false` and a `rejection` with `phase: wire`, the stable `wire.*` `code` and optionally the
argument `path` as the error reports it (`Message.label`, or the index of an unlabeled argument):

```yaml
seen:
  accepted: false
  rejection: { phase: wire, code: wire.unresolvedRef, path: Seen.drone }
```

`rejection` defaults to none; a step that is rejected without expecting it, or expected to be rejected without it,
fails. A rejection requires `accepted: false`. The input is not enqueued, so the step's pump sees only earlier work.

Each `runtimeLimits.include` or `.exclude` entry may constrain `name`,
`detailContains`, and `limit`; at least one field is required. The explicit
wildcard `{ any: true }` may be used alone, most commonly in `exclude`, to match
every runtime-limit observation. Each diagnostics
entry uses the portable diagnostic expectation shape from the error kinds
below, except that `phase` and `code` remain required. Entries and observations
are compared in order; exclusions must not occur anywhere in the observation
sequence.

`trace` is optional. When absent, observer callback order is not compared. When
present, including as `[]`, it is an exact ordered expectation over all observer
callbacks in that channel interval. Supported event shapes are:

```yaml
trace:
  - event: emit
    message: { name: Local }
    id: "2"
    accepted: true
  - event: publish
    message: { name: Remote }
    id: "3"
    result:
      localAccepted: true
      outboundAttempted: true
      outboundAccepted: false
      anyAccepted: true
  - event: dispatchStarted
    message: { name: Start }
    id: "1"
    signatureId: "Start()"
  - event: dispatchCompleted
    message: { name: Start }
    id: "1"
    signatureId: "Start()"
  - event: runtimeLimit
    runtimeLimit: { name: MaxLoopIterations, limit: 10 }
  - event: diagnostic
    diagnostic: { phase: runtime, code: runtime.publishSinkFailure }
  - event: scheduled
    message: { name: Later }
    id: "4"
    deadline: "1000000"
    publish: false
  - event: discarded
    id: "4"
  - event: scheduled
    message: { name: Beat }
    id: "5"
    deadline: "2000000"
    publish: false
    name: "'beat'"
    period: "1000000"
  - event: reset
```

Emit requires the complete `accepted` flag. Publish trace assertions require the four final-delivery fields shown above; `outboundAccepted` implies
`outboundAttempted`, and `anyAccepted` must equal `localAccepted OR
outboundAccepted`. Dispatch events require the exact dispatched message and
signature ID. Runtime-limit and diagnostic constraints use the same shapes as
their standalone expectation lists. Emit, publish, dispatch, `scheduled` and
`discarded` events require the send ID as an exact unsigned ASCII decimal
string; only emit and publish may use `"0"` for a send without an ID. `scheduled`
also requires the absolute deadline in the same form, the exact message and the
Boolean `publish` flag. A `scheduled` event of a
[named timer](../HostRuntime.md#named-timers) additionally carries both its
nonempty `name` and its `period` in microseconds as decimal text (`"0"` for a
one-shot timer); an unnamed delayed send carries neither. `reset` has no fields
and marks a host reset (**Since: 0.7.0** — named timers and reset).

**Since: Unreleased** — a function call through the host gives `functionStarted` with the signature in `function`, and `functionCompleted` with
`function`, the `status` (`completed`, `failed`, `rejected`, `limitReached`, `faulted`) and the integer `steps`. Between them stand its transactions,
which no other trace shows: `transactionCommitted` with `id` and the integer `delta` of the logical bytes, and `transactionRejected` with `id`, `"0"` for one of
an undone call, and `reason`.

Message/value comparison uses the case's ordinary Binary64 comparison mode.

An optional top-level `initialization` expectation has `local`, `outbound`,
`runtimeLimits`, `diagnostics`, and optional exact `trace` with the same meanings.
It describes startup after all initial programs and native handlers are installed
and before the first step. Absent channel, runtime-limit and diagnostic expectations
are empty; absent trace and lifecycle fields make no corresponding assertion.

### Host startup observations

For runtime cases, `initialization.pump` is `completion` by default: the runner
calls Start and, on success, drains ordinary messages. `pump: start` compares
immediately after Start without draining. A failed Start is never pumped; later
step inputs are rejected and no script code is executed.

Initialization and step expectations may contain `hostReady: true|false` and
`programStarts`, a mapping from loaded program IDs to `pending`, `ready`,
`runtimeError` or `runtimeLimitReached`. Missing handles fail the assertion.
These assertions inspect the portable Host/Instance API. Init emit observations
remain attempted emits, including discarded attempts; assert downstream handler
output to prove delivery. Deferred publications are observed upon commitment.

Initialization and step observations may also assert `idleDurationMicroseconds`:
a quoted canonical nonnegative Int64 string, or `"none"` when no idle phase exists.
Omission makes no assertion. The virtual clock starts at zero and existing
`advanceMicroseconds` actions advance it without pumping, enabling exact elapsed
time assertions without wall-clock sleeps.

> **Since: 0.7.0** — pending timers

Initialization and step expectations may assert `pendingTimers`, the exact
ordered list of the host's pending named timers. Each entry has exactly the
fields `name`, `deadline` and `period` (decimal microsecond text; period `"0"`
for a one-shot timer), `message` (the message name), `program` (a loaded program
ID) and Boolean `publish`. Omission makes no assertion.
A timer `name` here and in `scheduled` events is a handle's text form, such as `"@Target:3"`, or a
nonempty Text name as a single-quoted text literal with doubled quotes, such as `"'beat'"`, so a handle and a
Text of the same spelling stay distinct.

> **Since: 0.7.0** — change requests

Initialization and step expectations may assert `changeAnswers`, `changeProposals`, `changeChecks` and `changeSends`, the
[change request](../HostRuntime.md#change-requests) answers the adapter's sink received, the proposals its
participants were asked to decide and the results of its change checks during that phase, in order. An answer has `id` (the owner's transaction id, 0 for
a request answered before it got one), `author`, `transaction`, `status` (`applied` or `rejected`) and, exactly when
rejected, `reason`, a [transaction reason](../Language.md#transactions) tag, with an optional `detail` tag and,
for a request parked with `conflict`, `conflicts`, the positive number of [parked conflicts](../HostRuntime.md#parked-conflicts),
and `issues`, exactly when the rejection carries [issues](../HostRuntime.md#answer-issues), in the form of
`receiveChangeAnswer`. A
proposal has `id`, `author`, `transaction` and a nonempty `entries` list; each entry has `entry` (a handle's text
form), `current` and `proposed` (records, or `{ type: ":Nothing" }` for an absent entry, in the
[portable value shape](#portable-message-and-value-shape)) and `fields`, the distinct [paths](../HostRuntime.md#change-paths) the request changes,
empty for a created or removed entry. A send is one request the host sent through a route:
`id` (the host's transaction id), `route` (the route's name) and a nonempty `operations` list in block order, each with
`verb`, `type` and the optional `entry` and `path` of a submitted operation, `projection` exactly when it names a
view, and `value`, the operand in the
portable value shape, exactly for `set`, `add`, `subtract`, `scale`, `raise`, `lower` and `append`, and `base` in the
text form of `submitChangeRequest` exactly when the operation carries one; `overwrite: true` appears exactly for an
overwrite block. A change check is one result of `checkChangeRequest`: `status` (`accepted` or `rejected`), exactly
when rejected `reason`, a transaction reason tag, and `issues` exactly when it carries any, and `entries` in the form of
a proposal's, empty when rejected or when the request changes nothing. They may also assert `compensations`, the
[compensation](../HostRuntime.md#compensation) events of the phase in order: `{ event: compensate, id, route, type }`
for a compensation the host sent through a route, `{ event: answered, author, transaction }` with an optional `reason`
for an answer its compensation sink received, and `{ event: failed, id, reason }` for an observer's
`CompensationFailed`; a reason is one of those of `receiveCompensationAnswer`. They may assert `subscriptions`, the
[subscriptions](../HostRuntime.md#subscriptions) the host passed to its routes in call order, each
`{ event: subscribe | unsubscribe | refuse, route, type, target }` with the handle type without `@` and the target `@Type` for
the whole store or a handle's text form, followed by `(:P)` when it names a view; `refuse` is a subscribe call for a view
the type's `views` do not list, which the route answers with false; `storeChanges`, the calls of the adapter's
[store listeners](../HostRuntime.md#store-listeners) in call order, each `{ type, created, changed, removed }` with
the entries' handle text forms in application order; and `sourceWatches`, what a scripted source read in each
`WatchesChanged` call, `{ type, watched, handles }` with `IsWatched` and `WatchedHandles` (null for the whole
store); `rootRules`, the [removal rules without effect](../HostRuntime.md#entries-and-their-root) the observer heard, each
`{ type, root }` without `@`, which a start reports in its own phase; and `loadOrphans`, the entries the phase's rejected
[store loads](../HostRuntime.md#loading-stores) would have left without their root, in handle order, each `{ entry }` with
the handle's text form and, for an entry of the document, `line` and `column`; and `commits` (*Since: Unreleased*), the calls of
the [commit writer](../HostRuntime.md#commit-writer) in order, those that throw included, each `{ kind, id, author, types, changes }`
with the kind `block`, `changeRequest`, `compensation` or `load`, the transaction id, the author, the changed types without `@`
and the changes in application order, each `{ kind, entry, state, revision }` with the kind `created`, `changed` or `removed`,
the handle's text form, the state as a value (`{ type: ":Nothing" }` for a removal) and the revision. Omission makes no assertion.

### Import setup

> **Since: Unreleased**

Three fields of a `scriptApi`, `compileError`, `loadError`, `compileMetadata`, `bytecode`, `bytecodeSnapshot`, `functionApi` or `editing` case say what its
[imports](../Language.md#imports) name and what the host imports. They need no `handles` mapping and no registry:

```yaml
schemas: ["module engine.damage\nmessage Hit(part: :Tag, _ damage: :Number)\n"]
imports: ["inbound Hit leading (drone)"]
open: ["engine.damage"]
```

| Field | Value | Meaning |
| --- | --- | --- |
| `schemas` | non-empty sequence of strings | the [schema](../Schemas.md) sources of the set the compiler gets, named `schemas-1.gess`, `schemas-2.gess` and so on; absent means no set |
| `imports` | sequence of strings | the [standard imports](../Language.md#imports-of-the-host), in order; default none |
| `open` | sequence of strings | what the sources may import; absent opens everything, `[]` nothing; needs `schemas` |

Such a case gets nothing else, not the [environment's declarations](Environment.md#declarations-for-the-compiler) either; the [modules of GES](../Schemas.md#modules-of-ges) need no
`schemas`. A case with one of the fields passes all three to the adapter, an absent `schemas` or `open` as null. All programs of the case are compiled with them. Beside a
`handles` mapping, whose schemas are the compiler's one set, a case has no `schemas` and no `open`.

### Handle setup

> **Since: 0.7.0**

A `handles` mapping declares the [handle types](../Language.md#handles) of a `scriptApi`, `compileError`,
`loadError`, `compileMetadata`, `bytecode` or `bytecodeSnapshot` case and how the host resolves their state:

```yaml
handles:
  schemas: ["schema :DroneState as { altitude: :Number integer between 0 and 1000 }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255\n"]
  resolvers: [Drone]
  answers:
    - handle: "@Drone:7"
      document: "{ altitude: 120 }"
    - handle: "@Drone:7"
      record: ":DroneState(altitude: 130)"
    - handle: "@Drone:8"
      missing: true
    - handle: "@Drone:9"
      fail: true
```

| Field | Value | Required | Meaning |
| --- | --- | --- | --- |
| `schemas` | non-empty sequence of strings | yes | [Schema](../Schemas.md) sources of the compiler's one set; every handle type of it is a [standard import](../Language.md#imports-of-the-host), beside the [modules of GES](Environment.md#declarations-for-the-compiler) |
| `hostSchemas` | non-empty sequence of strings | no | sources of the host's handle types; default `schemas` |
| `resolvers` | sequence of distinct type names without `@` | no | host types that get a resolver; omitted means every host type, `[]` none |
| `answers` | sequence | no | scripted resolver answers for states and refs; only `scriptApi` cases |
| `resolveRefs` | sequence of handle text forms | no | handles the runner resolves through the host's `ResolveRef` after Start, in order; only `scriptApi` cases |
| `stores` | mapping | no | [stores](../Documents.md#stores) the host reads from files and registers as their types' resolvers; only `scriptApi` cases |
| `lists` | sequence | no | handles the scripted resolvers list for [store reads](../Language.md#stores); only `scriptApi` cases |
| `enumerable` | sequence of distinct type names without `@` | no | the types the compiler is told enumerate; omitted means the compiler is not told and does not warn |
| `caches` | sequence of distinct type names without `@` | no | resolvers that are [caches](../HostRuntime.md#handles), not authoritative; only `scriptApi` cases |
| `views` | mapping of type names without `@` to mappings of at least two view names without `:` to mappings of handle text forms to strict record literals | no | the [several views](../HostRuntime.md#several-views) of a type in `caches` and `routes`, each a projection or the state schema for the full state, with the entries its cache holds; its resolver and route report `HasViews`, and a projection without a view of its own reads none; default none; only `scriptApi` cases |
| `held` | sequence of distinct handle text forms | no | handles the cache resolvers report as held; requires `caches`; only `scriptApi` cases |
| `sources` | sequence of distinct type names without `@` | no | types whose resolver is a writable [source](../HostRuntime.md#sources) that keeps committed states; not in `caches`; only `scriptApi` cases |
| `storage` | sequence of distinct type names without `@` | no | types the [host's own storage](../HostRuntime.md#storage) keeps, empty at the start; without a resolver in `resolvers`, not in `sources`, `caches` or `routes`; only `scriptApi` cases (Since: 0.7.0) |
| `streams` | sequence of distinct type names without `@` | no | scripted resolvers and sources that also [enumerate](../HostRuntime.md#stores) their listed handles in key order with their states, reading each state as the host takes it: a committed or reported state, else the next `record` answer; a `missing` answer skips the handle and any other answer fails; not in `caches`; only `scriptApi` cases |
| `access` | mapping of type names without `@` to `writable`, `acceptsChanges`, `readOnly` or `cached` | no | the [access marks](../Language.md#ownership) the compiler is told; unmarked types are unknown |
| `validators` | mapping of type names without `@` to decisions | no | native [change validators](../HostRuntime.md#change-requests): `accept`, `undecided` (no decision), `fail` (throws) or `{ reject, detail, issues }`; only `scriptApi` cases |
| `participants` | mapping of type names without `@` to decisions | no | native change participants of read-only types: `accept`, `later` (leaves the request pending), `fail` or `{ reject, detail, issues }`; only `scriptApi` cases |
| `changeTimeoutMicroseconds` | canonical nonnegative Int64 decimal string | no | how long a request stays pending; default `"0"`, no timeout; only `scriptApi` cases |
| `compensationWindowMicroseconds` | canonical nonnegative Int64 decimal string | no | the host's [compensation window](../HostRuntime.md#compensation); default `"0"`, keeps nothing; only `scriptApi` cases |
| `leases` | a mapping with a lease `type` without `@`, an optional `maxPerSession` and the `policy` of a [`schemaApi` case with leases](#schemaapi) | no | the host's [leases](../HostRuntime.md#leases-in-a-host) of that type, its only source, with the case's clock and session numbers of its own; only `scriptApi` cases |
| `routes` | mapping of type names without `@` to route names | no | change routes of types another host owns: the adapter's route records each send under its name, a route named `fail` throws, and a route named `subscribed` keeps the whole store of its types current like a [static subscription](../Network.md#static-subscriptions), so it covers every watch; a routed type keeps a resolver only as a cache (`caches`) and has no source, validator or participant; only `scriptApi` cases |
| `listeners` | mapping of type names without `@` to `record`, `fail` or a non-empty list of them | no | [store listeners](../HostRuntime.md#store-listeners) of owned types, one per mode in list order: `record` records each call as a `storeChanges` item, `fail` also throws; not for routed or cached types; only `scriptApi` cases |
| `commitWriter` | non-empty sequence of `write` and `fail` | no | the host's [commit writer](../HostRuntime.md#commit-writer), what it does in each call, the last mode repeating: `write` records the call as a `commits` item and returns, `fail` records it and throws; requires the optional capability `commit-writer`; only `scriptApi` cases (*Since: Unreleased*) |
| `storeDocumentLimits` | mapping with any of `scalars` and `items` | no | the builder's [store document limits](../HostRuntime.md#store-document-limits), read as for the action `setStoreDocumentLimits`; without the field the host has its defaults; only `scriptApi` cases (*Since: Unreleased*) |

The `issues` of a validator's or participant's decision are either `{ operation, detail }` items or `{ entry, path,
detail }` items: issues at [places](../HostRuntime.md#issues-at-places), `entry` a handle text and `path` a
[change path](../HostRuntime.md#change-paths) (absent for the whole entry), which the adapter maps through the request's
`IssuesAt` (Swift `issues(at:)`) when it decides; one list uses one form.

Each answer names one object by the handle's text form and has exactly one of `document` (GES document text, read
against the state schema), `record` (a data literal of the state record), `model` (a data literal of the state as the
host keeps it, defaults and computed fields included; the adapter answers a [model](../HostRuntime.md#model-answers) of
the schema the literal names, whose value is a [lazy Record](../PublicApi.md#lazy-records) of the literal's fields, each of
the kind a `form: lazy` input Record gives it; a case with a `model` answer requires the optional capability
`lazy-records`; Since: 0.7.0), `missing: true` (the object does not
exist), `notVisible: true` (the reading party may not see the object, `SetNotVisible`; Since: 0.7.0),
`unchanged: true` (the answer the asker holds is still current, [`SetUnchanged`](../HostRuntime.md#unchanged-answers);
Since: 0.7.0), `fail: true` (the resolver throws), `pending: true` (a cache answers a current read as pending and reports the arrival
before the next step) and `stalled: true` (like `pending`, but the arrival is never reported). A `document`, `record` or
`model` answer may pass a `version` in the [portable value shape](#portable-message-and-value-shape), a `:Number.int64` or
`:Bytes`; the other answers have none. The
answers of one object are used in authored order, one per resolve call, and the last one repeats; a read of an
object without an answer fails like `fail`.

An answer with `ref` instead of `handle` scripts a [ref](../HostRuntime.md#handles) resolution: `ref` is the text
form of a handle that carries a ref, such as `"@Unit:7~#live"` or, for an attached type, `"@RepoFile:repo~'main'/a.txt"`,
and the answer has exactly one of `version` (the version the resolver returns, a `:Number.int64` or `:Bytes` in the
portable value shape), `missing: true` (the resolver knows no such ref and returns Nothing) and `fail: true` (the
resolver throws). A ref answer is used for every resolution of that text form; a ref without an answer fails like
`fail`.

```yaml
handles:
  answers:
    - ref: "@Unit:7~#live"
      version: { type: ":Number.int64", value: "5" }
  resolveRefs: ["@Unit:7~#live", "@Unit:7~#gone"]
```

After Start and the initialization pump, and before the first step, each host resolves every `resolveRefs` entry in
order through its `ResolveRef` (Swift `resolveRef`). A case with `resolveRefs` has a top-level `resolvedRefs`
expectation with one entry per resolved handle, in the same order, naming it in `ref` and holding exactly one of
`value`, the returned handle or `{ type: ":Nothing" }` for no handle, and `error`, a failure as `phase: runtime`, its
`code` and optionally its `symbol`:

```yaml
gesBlock: expect
resolvedRefs:
  - ref: "@Unit:7~#live"
    value: { type: ":Handle", value: "@Unit:7~5" }
  - ref: "@Unit:7~#gone"
    error: { phase: runtime, code: runtime.handleResolveFailed }
```

`resolvedRefs` without `resolveRefs` is invalid. Every host of the case reports the same entries.

`stores` has the shape of a [`schemaApi` store input](#schemaapi) without `index`, `print` and `create`: `files` and `stores`, optionally
`refs`, `latest` and `limits`. The host reads them against `hostSchemas` and registers each store as the resolver of its type;
the other selected types get scripted resolvers. A type with a store has no answers or listing.

Each `lists` entry names a `type` without `@`, an optional `root` (the text form of a root handle) and `handles`, the
text forms the scripted resolver lists for every object of the type, or for the parts of that root, in authored order.
A listing is unique per type and root. A scripted resolver without a listing for a type and root does not enumerate,
so its store reads yield `nothing`:

```yaml
handles:
  lists:
    - type: "Ship"
      root: "@Fleet:1"
      handles: ["@Ship:1/7", "@Ship:1/3"]
  enumerable: [Ship]
```

A step input may carry a handle with a ref. Receive rejects it before enqueuing anything, so the step expects
`accepted: false` and a `rejection`, as the input rejection of [ordered steps](#ordered-steps) describes.

## Portable message and value shape

A message is:

```yaml
name: Done
tags: [combat]
args:
  - name: result
    value: { type: ":Number.int64", value: "12" }
```

`name` is required; `tags` and `args` default to empty. Arguments are always an
ordered sequence. A mapping keyed by argument name is invalid.

Values use the existing portable conformance shape:

| `type` | Additional fields |
| --- | --- |
| `:Nothing` | none |
| `:Text`, `:Tag` | `value` string |
| `:Boolean` | `value` boolean |
| `:Number.int64` | canonical signed-Int64 `value` string |
| `:Number.binary64` | canonical Binary64 `value` string |
| `:Quantity.int64` | canonical signed-Int64 `value` string and required `unit` |
| `:Quantity.binary64` | canonical Binary64 `value` string and required `unit` |
| `:Percentage` | canonical Binary64 ratio `value` string |
| `:Vector`, `:Point` | Binary64 strings `x`, `y`, `z`; optional `unit` |
| `:List` | ordered `items` value sequence |
| `:Map` | `entries`, an ordered sequence of `{ key, value }` |
| `:Dice` | ordered Int32 `rolls` |
| `:Bytes` | `value`: lowercase hexadecimal Text with two digits per byte |
| `:Range.int64`, `:Range.binary64` | numeric strings `from`, `to`, `step`; the variant fixes all three storage kinds |
| `:Message` | nested `message` |
| `:Instant`, `:DateTime`, `:Date`, `:Time`, `:YearWeek`, `:YearMonth`, `:Duration` | `value`: the canonical [extended ISO text](../Semantics/Time.md#writing) (*Since: 0.7.0*) |
| any declared custom type | ordered `entries` sequence; optional `form` (*Since: 0.7.0*) |

*Since: 0.7.0:* An input Record may name its `form`. `form: lazy` makes the adapter build a
[lazy Record](../PublicApi.md#lazy-records) over a source of the entries in their given order, followed by the
declared but absent fields that the optional `absent` list names; each field's kind follows its value (a List, Map,
Record or Message is nested, a handle a handle, Nothing, Boolean and numbers plain, everything else and every absent
field cached). `form: external` makes it wrap the eager Record as an external value whose definition has the Record's
type name and fields. A case whose input names a form declares `requires: { optional: [lazy-records] }` or
`[external-values]` respectively, otherwise the document is invalid. Outputs never carry a form: a lazy Record reads
back as its eager Record.

The `.int64` and `.binary64` suffixes are exact conformance transport variants,
not GES source type names. Source uses `:Number`, `:Quantity(unit)`, and `:Range`.
There is no separate `rangeKind` field.

Numeric strings and special values follow [Number semantics](../Semantics/Numbers.md).
Message names, argument names, tags, units, and custom types follow the portable
Core contracts. Map/record semantic comparison follows
[Determinism](../Semantics/Determinism.md). Duplicate construction keys use
last-entry-wins semantics before scalar-ordinal key sorting.

## Expectation fields by test kind

Supported V1 kinds are `scriptApi`, `compileError`, `loadError`, `messageApi`,
`valueApi`, `documentApi`, `schemaApi`, `networkApi`, `functionApi`, `editing`, `formatting`, `compileMetadata`, `bytecode`,
`performance`, and `bytecodeSnapshot`, and `programBinary`. A kind's
required core capabilities are additive to explicit `requires.core`.

The presence of `nativeHandlers` implicitly requires `native-handlers`.
`compile.binaryRoundTrip: true` implicitly requires `program-binary`. Source
that uses an external type must explicitly require `external-types`; the runner
does not infer capabilities by parsing GES source.

### `scriptApi`

The source-backed form requires `compiler`, `host`, `vm`, `observer`, and
`publish-sink`; it requires at least one source and either a Steps table or an
explicit `initialization` expectation. It uses the common step expectation
shape above.

The native-only form with no source instead requires only `host`, `observer`
and the implicitly added `native-handlers` capability. It does not require a
compiler, VM or publish sink because the closed V1 native actions can only emit
locally. It still requires Steps or an explicit initialization expectation.

### `compileError` and `loadError`

`compileError` requires `compiler`; `loadError` requires `compiler`, `host`, and
`vm`. Each requires source and a `yaml` block with `gesBlock: expect` containing:

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.missingCallable
  symbol: missing
  symbolKind: function
  sourceName: sample.ges
  line: 3
  column: 7
  endLine: 3
  endColumn: 14
  programName: Sample
  handlerName: Start
```

`phase` and `code` are required. Other fields are optional exact constraints.
For `programName` and `handlerName`, and in a link expectation also for
`sourceName`, `line`, `column`, `endLine` and `endColumn`, an explicit YAML null
requires that the observed field be absent; omitting the key leaves that field
unconstrained.
Human-readable messages and technical details cannot be expectations. The
diagnostic contract is [Diagnostics](../Diagnostics.md).

A `compileError` or `loadError` expectation may instead contain `errors`, a
non-empty ordered list of the same constraint objects. It describes the complete
diagnostic list:
the observed diagnostics must have the same count and order, and each must match
its constraint. `error` and `errors` cannot be combined.

Both describe the errors only. A `compileError` expectation may add [`warnings`](#bytecode), the ordered sequence of the warnings the compiler
reports beside them (Since: Unreleased). The observation of a failed compilation is one list, whose diagnostics carry a `severity`, `error` or `warning`; the runner also checks that
it follows the [order of the findings](../Diagnostics.md#order-of-the-findings).

### `messageApi`

Requires `message-api` and no GES source. The `gesBlock: case` mapping contains:

```yaml
gesBlock: case
messageApi:
  signature:
    name: Start
    parameters: [a, b]
  message:
    name: Start
    args: []
  compareSignature: { name: Start, parameters: [a, b] }
  compareMessage: { name: Start, args: [] }
  compareConformanceMessage: { name: Start, args: [] }
  compareHandler: { name: Start, parameters: [a, b] }
  createArguments: []
```

For the single negative shape test `args` may instead be a mapping. The mapping
is retained as ordered source data in the normalized model, but it is never
accepted as message arguments. This form is valid only when the expectation is
exactly `error: invalidArgumentsShape`; every constructible message continues
to require an ordered argument sequence.

Its expectation contains at least one of:

```yaml
message:
  name: Start
  signatureId: "Start(a,b)"
  messageSignatureId: "Start()"
  matches: false
  argumentCount: 0
  signatureEquals: true
  signatureHashEquals: true
  messageEquals: true
  messageHashEquals: true
  conformanceEquals: true
  handlerEquals: true
  handlerHashEquals: true
  createdMessageSignatureId: "Start(a,b)"
  error: duplicateArgumentName
```

If `error` is present, successful construction fails the case and the other
fields must be absent. Message error codes are stable ASCII identifiers.

`compareConformanceMessage` and `message.conformanceEquals` must occur together.
The former is an expected transport message; `messageApi.message` is constructed
through the public API and supplies the actual message. The runner applies the
same comparison operation used for runtime message expectations, under the
case's `comparison` options, and asserts its boolean result. The expected
transport's numeric storage variants and units remain exact, including inside
containers and at infinity. A false expectation is a negative conformance
comparison test, not a request to treat a failed case as passing. This pair is
unavailable with an `error` expectation.

> **Since: 0.7.0** — `derive`

`messageApi.derive` derives a message from checked parts
([message derivation](../PublicApi.md#message-derivation)) and requires the
optional capability `message-derivation`:

```yaml
  derive:
    tags: ["#radio", urgent]
    leading: { name: bot, value: { type: ":Number.int64", value: "7" } }
    arguments: [{ type: ":Text", value: "nose" }]
```

The adapter first creates the checked tags of `tags` (absent means none). With
`leading` it adds that argument in front of `message`'s arguments; with
`arguments` it binds those values to `signature`; with neither, `tags` is required
and merged into `message`. `leading` and `arguments` exclude each other. The
expectation then holds `derivedSignatureId` and `derivedTags` (the derived
message's signature ID and tags in order) and, against `compareMessage`,
`derivedEquals`, `derivedHashEquals` and `derivedJsonEquals` (equal product JSON
text). A failing derivation is `derivedError` alone: `invalidTag` (tag creation),
`invalidArgument` (an invalid leading label), `duplicateArgumentName` (a leading
label the message has) or `noMessage` (no message bound, as for a wrong number of
values or a system endpoint). Derived results require `derive`; the comparisons
require `compareMessage`.

### `valueApi`

Requires `value-api` and no GES source. `valueApi.value` is constructed through
the portable public value API. Optional `equalTo` and `notEqualTo` values test
semantic equality. `mutateSourceAfterCreate: true` mutates source arrays after
construction to verify defensive storage.

```yaml
valueApi:
  value:
    type: ":List"
    items: [{ type: ":Number.int64", value: "1" }]
  equalTo:
    type: ":List"
    items: [{ type: ":Number.int64", value: "1" }]
  mutateSourceAfterCreate: true
```

The expectation requires `normalized` and may constrain flags, boolean
conversion, length, custom type name, equality and the equal-value hash
invariant.

```yaml
value:
  normalized:
    type: ":List"
    items: [{ type: ":Number.int64", value: "1" }]
  hasValue: true
  length: 1
  equal: true
  equalHash: true
```

> **Since: 0.5.0** — member access input

Alternatively, `valueApi.access` reads members and traverses a Map or Record, and
allows no other `valueApi` field. It holds either `value` or `external`, an
adapter-owned external value that counts its field reads: `counting` declares the field `x`
and returns the number of reads, `typed` declares `power: Float<Watt>` and returns the
integer 3, `failing` declares `x`, whose getter raises an unanticipated platform failure, `faulting`
declares `x`, whose getter raises a deliberate fault with the code `probe.fault`, `ordered`
declares `z` and then `a`, whose getters raise deliberate faults with the codes `probe.z` and
`probe.a`, and `sparse` declares `c`, `b` and `a`, of which `c` returns 1, `b` no value and `a` 3.
`fromEntries: true` builds the outer `value` through the ordered-entries factory
instead of the parallel one. `members` lists name paths, each read link by link.
The expectation `access` may constrain `normalized`, `members` (one value per path),
`traversal` (the entries in order, `null` when the value is no Map or Record) and
`externalFieldReads`, and also `asMapPresent` and `hostObject` (whether `AsMap` and
`ExternalValue` return something). `readFields` lists names read with `ReadField`,
`materialize` counts `MaterializedMap` calls, `toJson: true` calls the value's JSON
serialization once and `toMessageJson: true` that of a message with the value as its argument;
the expectations `readFields` (one value or `null` each), `materialized` (one entry list or
`null` each), `json` and `messageJson` (the text) report them, or `{ failure: code }` for a
getter failure. The expectation `length` reports the value's `Length`, read first.
A case with `external` declares `requires: { optional: [external-values] }`; without it the
document is invalid.

```yaml
valueApi:
  access:
    fromEntries: true
    value:
      type: ":Map"
      entries:
        - { key: a, value: { type: ":Number.int64", value: "1" } }
    members: [[a], [missing]]
```

```yaml
access:
  members:
    - { type: ":Number.int64", value: "1" }
    - { type: ":Nothing" }
  traversal:
    - { key: a, value: { type: ":Number.int64", value: "1" } }
```

> **Since: 0.5.0** — literal parsing input

Alternatively, `valueApi.literal` parses `text` through the public literal
parsing API, with `mode` `lenient` or `strict`, and allows no other `valueApi`
field. Its expectation is a `literal` mapping with exactly one outcome: the
recognized `value`, `unrecognized: true` (strict mode only), or the reported
`limit` with its stable `name` and numeric `limit`. For limit-sized inputs,
`text` may instead be a mapping with a non-empty `repeat` Text, a positive
`count`, and optional `prefix` and `suffix` Text; the runner sends `prefix`,
`count` copies of `repeat` and `suffix` as one Text of at most 2,097,152
Unicode scalars, so adapters always receive plain Text. The `text` of a file and of the state document in a [store
input](#schemaapi) may be such a mapping as well. A `literal` case declares
`requires: { optional: [literal-parsing] }`; without it the document is invalid.

```yaml
valueApi:
  literal:
    text: "[1, 2"
    mode: strict
```

```yaml
literal:
  unrecognized: true
```

> **Since: 0.7.0** — Text trimming input

Alternatively, `valueApi.trimText` is a non-empty list of Texts, each passed to
`TrimText` ([Schemas](../Schemas.md#untrimmed-text)), and allows no other `valueApi`
field. The expectation `trimmed` lists the results in the same order.

```yaml
valueApi:
  trimText: ["  Hornet ", "Iron  Wolf"]
```

```yaml
trimmed: ["Hornet", "Iron  Wolf"]
```

### `schemaApi`

> **Since: 0.5.0**

Requires `schema-api` and no GES source. `schemaApi.sources` lists schema source texts, named
`schema0.gess` and so on; `root` names a declaration and `parameters` maps parameter names to
literals or to Int64 or Binary64 Number or Quantity values in the `valueApi.value` transport. `encode` holds a value with the `valueApi.value` transport, which `encodeExternal: true` wraps as an adapter-owned external value when it is a Record, with the getter of `failingField` raising an unanticipated platform failure or, with `failingCode`, a deliberate fault with that code, which `encoded` reports as `{ failure: code }`, and of which `externalFields` lists the Record fields to wrap in the same way, `baselineExternal: true` to wrap the Record in `baseline` as well, with the getter of `baselineFailingField` failing in the same way, which `encoded` and `decoded` report, `encodeBuffer` an optional
buffer size without a `baseline`, `baseline` a value with the same transport that makes `encode` and `decode` work on
deltas against it, `decode` lowercase hexadecimal bytes, `decodeLimit` an optional byte limit, `key`
bytes whose key is read, `dump` bytes to dump, `dumpBaseline` the full record that makes `dump` read a delta, `deltaEncode` the bytes of `record` and `baseline` and `deltaDecode` those of `delta` and `baseline` for `GesSchemaDelta`, `describe: true` to observe the root's description, `document` a document text to check, and `network` the name of a [network](../Network.md#declaration) to bind with the same parameters. `bind` overrides whether the
root is bound, which by default holds for a root without a document. The expectation `schema`
contains any of `error` (`code` with optional `line` and `column`; it stands alone), `canonical`,
`hash`, `bindingHash`, `maxByteCount`, `encoded` (`bytes` or `error` with `code` and optional
`path`), `decoded` (`value` and `byteCount`, or `error`), `deltaEncoded` (`bytes` or `error`), `deltaDecoded` (`record` and `deltaByteCount`, or `error`), `key`, `dump` (`text` and `valid`), `description`, `document` (`ok: true`, or
`error` and `errors` as for [`documentApi`](#documentapi)) and `network` (`canonical` and `hash` of the bound network). The contract is [GES schemas](../Schemas.md);
networks are owned by [GES network](../Network.md), *since 0.6.0*.

*Since: Unreleased —* all errors. In place of `error`, the expectation `errors` is the complete list of the [errors of the sources](../Schemas.md#source-errors) in
order, each with `code`, `source`, `line`, `column`, `endLine`, `endColumn` and, where the error has one, `other`. It stands alone too and is compared exactly. `error`
compares only the fields it gives, and requires that the sources have this error and no other, so that each such case also finds an error that only follows from it.

*Since: Unreleased —* extensions. `extensions: true` observes what the [extension blocks](../Schemas.md#extensions) of all sources
declare; its expectation `extensions` lists them in order, each a mapping with its `signature` and any of `namespace`, `name`,
`predicate`, `optional`, `arguments` and `result`, the last two as in a `description`.

*Since: Unreleased —* external types. `externals: true` observes what the [`external` blocks](../Schemas.md#external-types) of all
sources declare and requires the optional capability `external-declarations`. Its expectation `externals` lists them in order, each with
its `name` and any of `fields` and `constructors`; a constructor has its `signature` and `arguments`, and fields and arguments are written as in a
`description`. A type with the word `unit` has `freeUnit: true`, and one of the kind `External` its name in `external`.

*Since: Unreleased —* sets of imports. `importSets: true` observes the [sets of imports](../Schemas.md#sets-of-imports) of all sources; its expectation
`importSets` lists them in order, each with exactly `module`, `name`, `imports` and `open`. `checkImportSets: true` [checks what they
name](../Schemas.md#check-of-sets-of-imports); its expectation `importSetIssues` is the complete list, each with exactly `code`, `source`, `line`, `column`, `endLine` and
`endColumn`, and empty when nothing is wrong.

*Since: Unreleased —* modules. `modules: true` observes the [modules](../Schemas.md#schema-modules) of the set. Its expectation
`modules` has `names`, the modules in order, and `declarations`, the module or an empty text for each schema `:Name`, message or
message set `Name()`, handle type `@Name`, network `:Name`, external type `:Name` and extension signature `:namespace.name(labels)`.

*Since: Unreleased —* `checkExtensions` lists [registry checks](../PublicApi.md#registry-check) of the set and requires the optional
capability `extension-check`. Each check is a mapping: `resolves` holds the signatures a scripted registry resolves, such as
`navigation.core.bearing(from,_)`, and `lists` those it lists; without `lists` it cannot list. `behind` names the libraries of GES
in front of it, `host` and `geometry`, the outermost first; without `resolves` they have no registry behind them. `namespaces` are
those given to the check, by default none. The expectation `extensionIssues` has one entry per check: the list of its issues in
order, each `missing` or `undeclared` with a space and the signature, or `invalidArgument`.

*Since: Unreleased —* `checkExternalTypes` lists checks of [external types](../PublicApi.md#registry-check) and requires
`external-declarations`. Each check is a mapping: `registry` lists the definitions of a scripted registry, each with a `name`, `fields`, a
mapping of field names to types such as `Number`, `Quantity(m)` or `Route`, and `constructors`, a list of such mappings of arguments. `lists: false`
makes a registry that cannot list, `unresolved` names signatures it does not resolve and `hidden` types it does not list. `behind: true` puts it behind
the geometry library of GES, and `types` are those given to the check, by default none. The expectation `externalIssues` has one entry per check: its
issues in order, each `missing`, `undeclared` or `different` with a space and `Type`, `Type.field`, `Type(labels)` or
`Type(labels).argument`, or `invalidArgument`.

*Since: Unreleased —* `checkMessages` lists messages in the `valueApi.value` transport, which the [message
check](../Schemas.md#message-check) compares with the message or message set `root` under the case's `parameters`; it requires the
optional capability `message-check` and no binding. The expectation `messageIssues` has one list per message: its issues in order,
each with `code` and `place`, and with `path` only where that is not the place without its indexes. Details are not observed, as
their wording is no portable result.

*Since: Unreleased —* added fields. A `description` has `open: true` for an open schema, `extensionHash` where it is not 0, and
`addedBy` (`source`, `line` and `column`) on each [added field](../Schemas.md#added-fields); the expectation `handle` has the
`extensionHash` of the state in the same way.

*Since: 0.7.0 —* `handle` names a handle type, whose expectation `handle` holds its `canonical` form and `hash` and, where
its declaration has them, the owner's `changes` (`conflicts`, `maxConflicts`, `forbidsOverwrite`), `onRemove` (`cascade` or
`restrict`) and the `lease` times (`idle` and `grace`) in microseconds.

*Since: 0.7.0 —* ids. `ids` lists `values` in the `valueApi.value` transport and `texts` for the id of the type `handle` or of its
root. Its expectation `ids` holds, in their order, the id each value gives a handle, a Text or an integer, and the value each text
stands for; `null` is one the type refuses ([ids of several values](../Schemas.md#ids-of-several-values)).

*Since: 0.7.0 —* printing. `readDocument` (`text`, `expected` schema names) reads a document as a generated model
does; its optional `print`, `true` or a print-format mapping as for `documentApi`, also prints the read value with
`GesSchemaDocument.Print` and those layout options. Its expectation then holds `printed`, the exact text, and the printed
text must read back to the expected `value`. A store input's optional `format` is such a mapping for its `print` or
`create` print.

*Since: Unreleased —* a store input's optional `limits`, a mapping with any of `scalars` and `items` as for the action
`setStoreDocumentLimits`, are the limits of each of its files and of its state document. An expected store error's
`suggestion: null` requires an error without a suggestion; without the key the suggestion is not compared.

*Since: 0.7.0 —* visibility rules. `visible` tests the [visibility rule](../Network.md#visibility-rules) of a
store of `network`: `store` names its handle type without `@`, `state` is an entry's full state and `self` its
`:Handle`, both in the `valueApi.value` transport, and the optional `party` holds the party values as a Map or Record;
without it no party value is set. The expectation `visible` is the Boolean the rule gives, true where the store's
owner shows the entry.

*Since: 0.7.0 —* leases. `leases` drives a [`GesLeases`](../HostRuntime.md#leases) object of the lease type `handle`
with a virtual clock from 0 and one attached listener: `maxPerSession` optionally sets its limit, and `policy` lists the answers of its policy in
the order it is asked, each `{ grant: literal }` with the granted record as a strict data literal and optional `idle` and `grace`
microseconds, `{ leased: true }`, `{ refuse: true }` or `{ refuse: detail }`, or `{ fail: true }` for a policy that throws. Each
item of `steps` has one action: `open: true`; `suspend`, `resume`, `close` and `releaseSession` with a session number;
`request` and `check` with a `session`, an optional `author` (default: the session, at least 1), an optional
`overwrite: true` and `operations` as in `submitChangeRequest`; `mayChange` with `entry` and `session`; `holder` and `release` with an entry's handle text;
`removed` with a list of them; `clock`, which only moves the clock on by microseconds, and `advance`, which then also calls the object; and `entries: true` and
`next: true`, which read the entries of the resolver and the next deadline. The expectation `leases` is the exact list of lines these trace in order:

| Line | Traced by |
| --- | --- |
| `session N` | `open` |
| `accepted` or `rejected reason [detail]` with `, operation detail` per issue | `request` |
| `passes` or `fails` with `, operation detail` per issue | `check` |
| `may change` or `may not change` | `mayChange` |
| `holder entry session N [suspended] record` or `holder none` | `holder` |
| `released N`, the number of leases ended | `release`, `releaseSession` |
| `entries handle …` or `entries none`, `next microseconds` or `next none` | `entries`, `next` |
| `asked entry session N party N idle microseconds [overwrite] [held by N]` | the policy |
| `failed code` or `failed` for an error without a code | the policy's `Failed` |
| `created handle …`, `changed handle …`, `removed handle …` | the listener |

### `networkApi`

> **Since: 0.6.0**

Requires `network-api` and no GES source. `networkApi.sources` lists schema source texts as in
`schemaApi`, `clientSources` optionally different texts for the client, and `network` the
[network](../Network.md#declaration) both sides bind. `options` and `clientOptions` (default: the
server's) set the connection options by their portable names (`transport` is `message`, `stream` or
`datagram`, `deflateTransfers` is a Boolean, `clientSecurity` is `none`, `development` or `pinned` and
`serverSecurity` `none` or `key`, both defaulting to `none` in the corpus, `key` is the server's private key
and present exactly with `serverSecurity: key`, `serverPublicKey` is the client's pinned key and present
exactly with `clientSecurity: pinned`, both as 64 lowercase hexadecimal digits, `testKeySeed` is the
[insecure test seed](../Network.md#ephemeral-keys), the others are integers), and `token` is the client's token
as lowercase hexadecimal. `link` is `loopback` (default), `none`, or a simulated link with `seed`,
`latencyMicroseconds`, `jitterMicroseconds` and optionally `lossPerMille`, `duplicatePerMille` and
`reorder`; with a link, packets travel through the seeded [simulator](../Network.md#simulated-network),
without one only `transmit`, `deliver` and `receive` move them.

`steps` is a list of mappings with exactly one action each: `advance: now` advances both sides (or
the link), `accept: true` and `refuse: detail` decide on the server, `close` takes `side` and
`detail`, `send` and `publish` take `side`, `route` and `payload`, `subscribe` and `unsubscribe`
take `side` and `route`, `cancel` takes `side`, `route`, the transfer `id` and an optional `code`,
`receive` takes `side` and hexadecimal `bytes`, `deliver` takes `side` and the `packets` of the other
side's last `transmit` by index, `transmit: side` and `transportClosed: side` act on one side,
`budget` takes `side` and `bytesPerSecond`, `beginTick: side` and `endTick: side` open and close a
[tick](../Network.md#ticks), `include` takes `side` and `route`, and `cookie` checks `bytes` or the client's last
transmitted `packet` at an [address validation gate](../Network.md#address-validation) with `key`,
`windowMicroseconds`, `now` and `address`. The [store](../Network.md#stores) steps take `side` and a handle `type`:
`own` gives the side the `objects` it owns (each an `id`, an optional `part`, a `state` literal and an optional `revision`
or `visible: false`, or *Since: 0.7.0:* `visibleIf` naming a Boolean [party value](../Network.md#party-values),
whose resolver answers the object `notVisible` unless the call's party values hold it `true`; with `unchanged: true` its resolver answers
[`unchanged`](../HostRuntime.md#unchanged-answers) while the held version is an object's `revision` and traces `<side>
unchanged <id>` after the step), `fetch` asks for one `module`'s index, `resolve` asks for the `handles` (each a `type`, an `id` and
an optional `part`; the id is the root's for a type with a root), `read` reads the side's cache and `list` lists its
handles, of one `root` handle when given. *Since: 0.7.0:* `compensate` sends the
[compensation](../HostRuntime.md#compensation) of the side's `transaction` on the channel of the store of `type`, and
`compensationAnswer` answers the last compensation the side received with `reason`, `compensated` or a compensation
reason; they trace `<side> compensationRequested <route> <author> <transaction> <type>` and `<side>
compensationAnswered <route> <transaction> compensated|<reason>`. *Since: 0.7.0:* `setParty` sets the
[party values](../Network.md#party-values) of the side's connection from the GES [document](../Documents.md) text
`values`, whose root entries name them, or clears them without `values`, and traces `<side> setParty`; an `own` step
with `traceParty: true` gives a resolver that traces `<side> partyValues <id> <value JSON>` with the party values of
each resolve call after the step. *Since: 0.7.0:* an `own` step with `decide: host` also registers the objects of the
type with the side's owner host without a Program (specs/HostRuntime.md#change-checks), behind the same resolver and with
an accepting participant; each change request the side's connection reports is submitted to that host with the
connection's answer sink and the host is pumped once, and the participant traces each proposed entry as `<side> proposal
<id>[ <part>] <proposed value JSON> <field paths joined by ,>|-`. That host is also the one `Own` receives, so it answers for the
[keys](../Network.md#rights-to-change) it knows, and an operation of a change request may name a view with `projection`.
*Since: 0.7.0:* `fetch`, `resolve`, `read`,
`storeSubscribe` and `storeUnsubscribe` may name a [view](../Network.md#choosing-a-view) with `projection`, which trace lines
write as `<type>(:<view>)`; an object of `own` and `storeChanged` with `count`, 1 to 1000, stands for that many objects with
consecutive ids from its integer `id`; and an `own` step with `traceResolve: true` traces each resolve call after the step as
`<side> resolves <id> full|<projection>[ held]`, `held` when the call passes a held version. A payload is lowercase hexadecimal or a mapping of `length`
and `seed` whose byte *i* is (*i* + `seed`) mod 251.

*Since: 0.7.0:* `leases` creates the server's [leases](../Network.md#leases) of the lease type `type`, with the optional
`maxPerSession` and `policy` of a [`schemaApi` case with leases](#schemaapi), and hands them to the case's server end or, without
one, to its connection with a session opened for the client. `lease` is one step of such a case on these leases, mostly for another
session; its `advance` is only `0`, since the `advance` steps of the case move the clock. Each line such a step, the policy or
the listener traces follows `lease`.

*Since: 0.7.0:* `leaseView: {view, type, entry}` creates a [lease view](../Network.md#lease-views) of the client under the name
`view`, with the lease type's name and a handle as `"@Workflow:1"`; `leaseView: {view, call}` calls it with `acquire`, `takeOver`, `acted`,
`release` or `detach`, the first two with an optional `idle` in microseconds. Creating traces `client view <view> <state>`, followed as they apply by
the holder's record as value JSON, ` lost <reason>` and ` refused <reason>[ <detail>]`; a call traces `client view <view> <call> true|false`, `detach` without
a value. Each change a view reports is traced as the same state line after the client's events of the step.

*Since: 0.7.0:* `serverEnd: {subscribeAll: true|false}` hands the server connection to a
[server end](../Network.md#ends) created with that `subscribeAll`, in a case with `link: none`. The end accepts the client
after its `connecting` event and serves the server's `send` and `publish` (to every client), `subscribe` and `unsubscribe`
(of that client), `unpublish` (`side` and `route`, only in such a case), `beginTick`, `include`, `endTick` and `close`
steps; `transmit`, `receive`, `transportClosed` and `advance` keep moving the connection's packets and time. Such a case
uses no other steps. With `values: true` the end is polled with its [decoding poll](../Network.md#decoded-messages), and a
message is traced as `server message <route> <value JSON>`, its value as canonical [product JSON](../MessageFormat.md). The end's events are traced as the server connection's: `connecting`, `connected` for
`clientConnected`, `closed` for `clientDisconnected`, `message`, `tick`, `progress` and `cancelled`, and the store and
change events as a connection's; `received` adds no line.

*Since: 0.7.0:* A case with both `serverEnd` and `clientEnd` may use any `link` and every step but `accept`,
`refuse` and `cookie`. `serverEnd` may add `maxSuspended`, the server end's bound on suspended clients, and `resume:
true`, which resumes the previous client in every `connecting` event that names one
([resuming](../Network.md#resuming)); the server's options may set `resumeWindowMicroseconds`. Such an end traces
`server connecting <bytes> previous <id>` when the `hello` presented a resume key, `server suspended <code> peer|local
"<detail>"` for `clientSuspended` and `server resumed <security>` for `clientResumed`. After a resumption the server's
API steps and the final `server` mapping act on the resumed connection, while `transmit`, `deliver`, `receive` and
`transportClosed` act on the connection of the latest attempt, whose transport carries it. A server end that rejects
`maxSuspended` gives the standalone error `invalidArgument`.

*Since: 0.7.0:* `clientEnd: {}` or `clientEnd: {reconnect: {...}}` hands the client connection to a
[client end](../Network.md#ends) whose connector returns links that move no packets, with a
[reconnect policy](../Network.md#reconnecting) of the given `firstDelayMicroseconds`, `factorPercent`,
`maxDelayMicroseconds`, `maxAttempts`, `jitterPercent` and `resume` (the others at their defaults); its clock is the
time of the last `advance`. The end serves the client's `send`, `publish`, `beginTick`, `include`, `endTick` and `close`
steps and is polled after every step; its events are traced as the client connection's, `connected` for `connected`,
`closed` for `disconnected`, and `<side> reconnecting <attempt> <delay> <code> peer|local "<detail>"` and `<side>
reconnected new|resumed <security>` for its reconnect events. Each later attempt of the connector connects the client to
a new server connection created at the attempt's time (over a new link when the case has one), which a server end
accepts; the packets of earlier `transmit` steps are gone. A `close` step of the server may set `reconnect: true` to close
with `network.restarting`. `dropTransport: true` ends the transport of both sides at once: the link loses its packets
under way, or without a link both connections see the end of the transport, and the packets of earlier `transmit` steps
are gone.

The adapter records a trace: `<side> send <status>` and `<side> publish <status>` for each send,
`<side> cancel true|false` for each cancel, `<side> endTick <status>` for each closed tick, `<side> packet <bytes>` for each transmitted packet,
`cookie accept|retry <hex>|drop` for each cookie step, `<side> fetch <status>` and `<side> resolve <status>` for each
store call, `<side> cache <type> <count>` followed by `<side> entry <id> [<part>] <version> <json>` for each entry read,
`<side> list <count>` followed by `<side> listed <id> [<part>]` for each listed handle, `<side> error invalidOperation|invalidArgument`
for a rejected call, and after every step the events of the client and then of the server as
`<side> connecting <bytes>`, `<side> connected`, `<side> message <route> <bytes>`, `<side> store <index>` when the cache of the store with that index changes, `<side> tick <number>`, `<side> progress
<route> <id> <bytes>/<total>`, `<side> cancelled <route> <id> <code> peer|local` and `<side> closed
<code> peer|local "<detail>"`, followed by ` cause` when the event carries a local cause. Bytes print as `-` when empty, as hexadecimal up to 32 bytes (512 for a
packet), and otherwise as `<length>:<FNV-1a 64 hex>`. The expectation `network` holds the exact `trace` and
optional `client` and `server` mappings with any of `state`, `security` (`none`, `encrypted` or
`verified`), `roundTripMicroseconds`,
`queuedSendBytes` and `pendingReceiveBytes`, or a standalone `error` with the `code` of a schema error
or `invalidArgument` for options the connection rejects.

*Since: 0.7.0:* A case declares in `requires: { optional: [...] }` exactly the optional capabilities its session
needs beyond a client over a stream or message transport that receives stores, otherwise the document is invalid:
`network-datagram` when either side's `transport` is `datagram` or a step is `cookie`, `network-encryption` when a side
sets a `clientSecurity` other than `none`, `serverSecurity: key` or a `testKeySeed`, and `network-client-stores` when a
client step is `own`, `storeChanged`, `answer`, `compensationAnswer` or `setParty`, which need a client that owns stores with objects,
`network-server-end` when the case has `serverEnd`, `network-resume` when the server's options set
`resumeWindowMicroseconds` above 0 or `serverEnd` sets `maxSuspended` or `resume`, `network-store-views` when a source
has an `owns` route with a [block](../Network.md#owns-blocks), `network-leases` when a step is `leases`, `lease` or `leaseView`, and
`network-id-values` when a source declares a handle type with an [id of several values](../Schemas.md#ids-of-several-values), whose
`id` in a step may be such a value in the `valueApi.value` transport instead of its text, and beside it
`network-id-spelling` when a client step names a handle of such sources by the Text of its id (`id` of a handle, entry or
operation entry, or `root`), which a client that does not check the spelling would send to the owner.
A store the client owns without an `own` step answers as an owner without objects. A client port without these
features, such as the TypeScript client, skips exactly those cases; one that replays a recorded server, as the
TypeScript client does, may run the server-side `network-server-end`, `network-resume` and `network-leases` cases against it, and
the `network-id-values` cases, whose ids it takes as their Text.

```yaml
networkApi:
  sources: ["wire messages Commands as (Move)\nmessage Move(x: :Number integer between 0 and 255)\nnetwork :Game as {\n  client sends Commands reliable\n}\n"]
  network: Game
  steps:
    - advance: 0
    - accept: true
```

### `documentApi`

> **Since: 0.5.0**

Requires `document-api` and no GES source. `documentApi.text` reads
[GES document](../Documents.md) text through the public document API; it may use
the same repeated-text mapping as `valueApi.literal.text`. Alternatively,
`documentApi.value` builds a document from a value with the `valueApi.value`
encoding and an optional `schema` mapping with `kind` (`type` or `file`) and
`name`. An optional `print` is `true` or a mapping of `indentation`, `lineWidth`,
`prefixedUnits` and `blocks` (a Boolean that printing without a schema ignores); a document built from a value requires it. Printing reads
the printed text back with the same implementation.

The expectation is a `document` mapping with exactly one outcome: the expected
root `value` with an optional `schema`, an `error` with `code` (without the
`document.` prefix), `line`, `column` and, for `limitExceeded` only, `limitName`
and `limit`, and `errors`, or `rejected: true` for a value that cannot be a document. An error
expectation reads text without printing. A value expectation must hold for the
read document and for the printed-and-reread document; printed text itself is
never compared, because document layout is not normative.

*Since: Unreleased —* all errors. `error` is the error reading ends with, and `errors` the complete list of a [validation](../Documents.md#all-errors) in order, each
with `code` in full, `line`, `column`, `endLine` and `endColumn`, all four absent for an error without a place, and optionally `phase` (`document` or `schema`).
Without `errors`, the document has this error and no other. Without `error`, reading ends with the first of `errors`. The `document` expectation of a `schemaApi` case
has the same two members, whose `error` has its full code.

```yaml
documentApi:
  text: "a: 1\na: 2"
```

```yaml
document:
  error: { code: duplicateKey, line: 2, column: 1 }
```

### `functionApi`

> **Since: Unreleased**

Requires `compiler` and one Program; its cases name the optional capability `function-calls`. A
[caller](../HostRuntime.md#function-calls) is made from the Program with the extensions and external types of the
[environment](Environment.md), the `runtimeLimits` of the case and `functionApi.seed`, an Int64, or a random one. `functionApi.steps` are
mappings with one action each:

| Action | Fields | Meaning |
| --- | --- | --- |
| `exports` | `true` | lists the exported functions |
| `prepare` | `name`, `labels`, `id`, `stepLimit` | prepares a function, which later steps name by `id`, by default its name |
| `call` | `function`, `args` or `set` and `clear`, `receiver`, `stepLimit`, `steps` | calls it with up to six `args`, or with its argument buffer after `clear: true` and `set`, a sequence of mappings of `index` and `value`; `receiver: true` passes a receiver of messages, `steps: true` reports the steps |
| `host` | `function`, `message`, `value`, `queue`, `publishSink` | loads the Program into a host, optionally with a queue limit and a sink, and sends it the message with one argument `value`; the extension `lent.call(_)`, which only exists there, calls the function with the context of the calling script |

Arguments are data literals, handles in their text form or `nothing`. A step limit of 0 or -1 is possible, which the port
has to refuse.

The expectation `functions` is the sequence of trace lines, one for each of these:

```text
<signature> needs Nothing|Context|Host [for <cause> [<symbol>] at <source>:<line>:<column>] [calls <signature> ...]
no exports
prepared <signature>
error <code> <symbol> [at <source>:<line>:<column>]
error stepLimit | error argumentCount
completed <value> | failed #<tag> [<details>] | limitReached <code> <limit> | faulted <code> | refused <code>
emit <message> | publish <message>
emitted <message> queued|dropped | published <message> queued|dropped [outbound]
```

A `prepare` that fails gives one `error` line for each diagnostic. The status line of a call ends with ` after <n> steps` where the
case asks for them, and the messages its receiver got follow it. In a `host` step the lines are in the order in which they
happen, those of the host from its observer.

```yaml
functionApi:
  steps:
    - {"prepare": {"name": "damage", "labels": ["base", "_"]}}
    - {"call": {"function": "damage", "args": ["20", "8"]}}
```

```yaml
functions:
  - "prepared damage(base,_)"
  - "completed 12"
```

### `editing`

> **Since: Unreleased**

An `editing` case asks for [help while writing](../LanguageServer.md#help-while-writing) at places of its texts. It requires the optional capability
`editing` and takes the [import setup](#import-setup). The texts are its sources, which count as one program, its `schemas` and `editing.documents`:

```yaml
editing:
  documents:
    - { name: view.gesd, text: ":Schema(:View)\ntitle: 1\n" }
  questions:
    - completion: "emit Fi|"
    - hover: "ti|tle"
      in: view.gesd
```

A question has one of the keys `completion`, `hover`, `definition` and `uses`. Its value is an extract of a text that stands there exactly once, with one `|` at the
place. `in` names the text, by default the first one: sources, then `schemas-1.gess` and so on, then documents. A source may have errors, and the
case never compiles.

The `expect` block has one entry in `answers` for each question:

| Question | Field | Meaning |
| --- | --- | --- |
| `completion` | `replaces` | the written text that an item replaces |
| | `items`, `first` | the labels of the whole list, or of its start, in order |
| | `has`, `lacks` | labels that are in the list, or are not |
| | `inserts`, `snippets`, `details`, `kinds` | texts by label; the kinds are `keyword`, `variable`, `constant`, `function`, `predicate`, `message`, `label`, `field`, `type`, `handle`, `tag`, `module`, `extension` and `set` |
| `hover` | `none: true` | there is no answer |
| | `text`, `type`, `owner`, `comment` | the declaration, its type, what it belongs to and the comment above it |
| `definition`, `uses` | `places` | all places as `name:line:column`, with ` declaration` behind that of the declaration among `uses`. A source of GES has its URI as name |

Each list of a completion holds a label at most once.

### `formatting`

> **Since: Unreleased**

A `formatting` case lays a text out ([Layout](../Layout.md)). It requires the optional capability `formatting`.

```yaml
formatting: {"language": "gess", "options": {"indentSize": 4}}
```

| Field | Meaning |
| --- | --- |
| `language` | `ges`, `gess` or `gesd` |
| `options` | The [settings](../Layout.md#settings) that differ from the defaults: `indentStyle`, `indentSize`, `tabWidth`, `maxLineLength`, `endOfLine` and `insertFinalNewline` |
| `text` | The text, where a source block cannot hold it, such as one with tabs or other line ends |

Without `text`, the text is the first source block of the case. The `expect` block has one of:

| Field | Meaning |
| --- | --- |
| `formatted: true` | The result is the second source block, which differs from the first |
| `formatted: false` | The text is laid out already and stays as it is |
| `formatted` with a text | The result |
| `errors` | The complete list of errors in order, each with `code`, `line` and `column`; there is no result |

The runner also formats each expected result again and requires that it stays as it is. Texts are compared exactly.

### `compileMetadata`

Requires `compiler` and source. Its expectation contains one or more of:

```yaml
metadata:
  messageDefinitions:
    - name: Start
      count: 1
      signatureIds: ["Start(value)"]
  programResources:
    requiredRegisterCount: 7
    requiredCallStackDepth: 2
  handlerResources:
    - name: Start
      signatureId: "Start(value)"
      requiredRegisterCount: 7
      requiredCallStackDepth: 2
```

Every present property is an exact constraint. Sequence order is significant
where the underlying program contract defines order.

### `bytecode`

Requires `compiler` and source. Its expectation is:

```yaml
opcodes:
  contains: [Multiply, EmitMessage]
  excludes: [Move]
  counts: { RandomTake: 1 }
  minimumCounts: { PropertyAccess: 7 }
```

At least one constraint is required. Opcode names are exact canonical names.
`contains` means count greater than zero; `excludes` means zero.

A `bytecode` or `compileMetadata` expectation may add `warnings`, the ordered sequence of the compiler's warnings
(Since: 0.7.0), each with the fields of a [`compileError` error](#compileerror-and-loaderror). It must match in
length and order; `warnings: []` requires none. Without `warnings` the compiler's warnings are not compared.

### `bytecodeSnapshot`

Requires `compiler`, the optional capability `bytecode-snapshot`, and source. It
has exactly one `gesa` block and no `gesBlock: expect` block. The compiler's
canonical dumper output and the block payload are normalized to logical `LF`
and compared byte-for-byte as UTF-8. No whitespace, address, symbol,
source-comment, or metadata field is ignored.

### `programBinary`

Requires `program-binary`, one `binaryFixture` mapping, and one binary
expectation. Source fences are optional provenance and are never compiled.
`compile.binaryRoundTrip` is invalid because the input is already binary.

A case with `binary.outcome: valid` may also contain one `gesa` block. This
implicitly requires the optional capability `bytecode-snapshot`. After reading
and validating the fixture, the runner compares its dump with the block using
the same exact, LF-normalized UTF-8 comparison as `bytecodeSnapshot`. It never
substitutes compiler output for the fixture. This form isolates portable dump
formatting from legal differences in compiler optimization. Error outcomes
cannot contain a `gesa` block.

```yaml
binary:
  outcome: valid
  rewriteByteExact: true
  rewriteSha256: 594808EB171F039AF2182A22360C39183CC4960412EF3D76B97E3632603EECF8
  moduleName: BinaryFixture
  requiredRegisterCount: 3
  requiredCallStackDepth: 0
  opaqueSectionCount: 0
```

`outcome` is exactly `valid`, `readError`, or `validationError`. Read errors
cover header, framing, section representation, strict UTF-8, and bounded table
materialization (`GesProgramFormatErrorCode` 1 through 21).
Validation errors cover cross-reference, opcode/operand, call-graph, resource,
and debug/source invariants (codes 22 through 38). Error outcomes require the
canonical `errorCode` name and may constrain `byteOffset`, `sectionType`, and
`entryIndex`; they reject all success fields.

A valid outcome may constrain the fields above. `rewriteByteExact` compares the
fixture with a fresh canonical writer result, while `rewriteSha256` identifies
that result independently of whether the input order was canonical. The
fixture's `programVersion` is always compared. When BuildMetadata is present,
its compiler identity is compared with the manifest; runtime behavior never
depends on it.

A valid case may contain Steps and ordinary step expectations. That form also
requires `host`, `vm`, `observer`, and `publish-sink`; the parsed fixture Program
is loaded and executed instead of compiling the provenance source. Error cases
cannot contain Steps. Initialization expectations are valid only together with
Steps.

### `performance`

Requires the same core capabilities as `scriptApi` plus the optional capability
`performance`. It uses ordinary sources, steps, and correctness expectations.
Its case metadata additionally contains:

```yaml
performance:
  iterations: 1000
  warmupIterations: 10
  compileWarmupIterations: 3
  observeRuntime: true
```

All counts are non-negative UInt32 and `iterations` is positive.
`observeRuntime` is an optional Boolean, defaulting to true. It controls only
measured execution: true installs a counting runtime observer whose callbacks
do not allocate; false installs no runtime observer. The separate correctness
execution still observes the complete declared outputs and traces. A provider
that cannot honor the requested observer configuration reports an error.
The expectation adds profile-specific baselines:

```yaml
performance:
  profiles:
    csharp-dotnet-release-macos-arm64:
      metrics:
        run.per-invoke-elapsed:
          reference: 0.002669
          unit: ms
          toleranceRelative: 0.20
          toleranceAbsolute: 0.001
        run.per-invoke-allocated:
          reference: 0.172
          maximum: 0.172
          unit: KiB
```

Profile IDs use the normal ID grammar. Metric IDs use the same grammar with
additional dot-separated components. V1 performance metrics are lower-is-better.
Units are `ns`, `us`, `ms`, `s`, `B`, `KiB`, `count`, or those units followed
by `/iteration`. One `KiB` is exactly 1024 bytes.

`reference` is required and is the value updated in received output. At least
one of `maximum`, `toleranceRelative`, or `toleranceAbsolute` is required.
Relative tolerance is a non-negative ratio, not a percentage. The permitted
upper bound is the smallest supplied bound among `maximum`,
`reference * (1 + toleranceRelative)`, and
`reference + toleranceAbsolute`. A measured value at or below the bound passes;
an improvement never fails. All values are finite non-negative Binary64 values.

Workload and correctness are shared across ports. Profiles and their baselines
may be language-, runtime-, configuration-, OS-, and architecture-specific.

The `performance.low-allocation` suite exercises the warmed allocation contract
owned by [Public API](../PublicApi.md#allocation-contract). Its `run.allocated`
metric counts cumulative allocated bytes across all measured iterations; a
zero maximum allows no tolerance or rounding of a positive count to zero.
Reusing inputs and avoiding new payloads isolates dispatch and VM work.
Paired 1000/2000-iteration cases test recurring allocation, with completion,
frame pause/resume, exact/message-name matching, and observer off/on.
Measurement coverage is qualified separately from semantic correctness, as
defined in [Runner](Runner.md#performance). Nonzero payload-allocation budgets
remain profile-specific and do not define portable object sizes.

## Normalized immutable document model

Parsing and schema validation produce one immutable normalized document with:

- format version and one suite with resolved defaults;
- cases in document order, each with stable local and full ID, display title,
  resolved kind, level, categories, tags, capabilities, options, source inputs,
  steps, and typed expectations;
- messages and values in their explicit portable ordered forms;
- original UTF-8 source ranges for the frontmatter, every test, every semantic
  block, each performance `reference` scalar, and the `gesa` payload.

The normalized model contains no Markdown AST, YAML AST, filesystem path,
testframework object, executable delegate, or platform exception. All exposed
collections are immutable snapshots. Parsers may retain the original document
bytes only as an explicit immutable source-document value used for received
output.

## Invalid documents and versioning

Structural, YAML, schema, duplicate-ID, cross-reference, and kind/cardinality
violations are errors. The parser returns no executable partial document.
Diagnostics have stable codes, original UTF-8 byte ranges, and line/column
locations. At minimum, implementations distinguish:

- `conformance.markdown.invalidUtf8`,
  `conformance.markdown.missingFrontmatter`,
  `conformance.markdown.unterminatedFrontmatter`,
  `conformance.markdown.invalidTestHeading`,
  `conformance.markdown.unterminatedFence`,
  `conformance.markdown.unknownSemanticFence`, and
  `conformance.markdown.invalidStepsTable`;
- `conformance.yaml.syntax`, `conformance.yaml.unsupportedFeature`,
  `conformance.yaml.duplicateKey`, `conformance.yaml.invalidScalar`, and
  `conformance.yaml.limitExceeded`;
- `conformance.schema.unknownField`, `conformance.schema.missingField`,
  `conformance.schema.invalidValue`, `conformance.schema.duplicateId`,
  `conformance.schema.unknownReference`,
  `conformance.schema.invalidCardinality`, `conformance.schema.unknownKind`,
  and `conformance.schema.unsupportedVersion`.

Format version 1 is closed. A parser that does not support the declared version
must reject the document. New fields or semantics require an explicitly
documented compatible revision strategy or a new format version; they must not
be inferred from prose.

## Minimal example

````markdown
---
formatVersion: 1
suiteId: runtime.math
title: Runtime math
kind: scriptApi
level: atomic
categories: [conformance]
tags: [runtime, math]
requires:
  core: [compiler, host, vm]
---

# Runtime math

## Test: Integer addition

```yaml
gesBlock: case
id: integer-add
```

```ges
on Start(value) {
  let result be value + 5
  emit Done(result: result)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| add | Start | completion | |

```yaml
gesBlock: expect
steps:
  add:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "7" }
    local:
      - name: Done
        args:
          - name: result
            value: { type: ":Number.int64", value: "12" }
```
````

## Virtual time actions

> **Since: 0.2.0**

Runtime cases use a virtual microsecond clock initially at zero. A host action
`advanceMicroseconds: "200000"` advances it without pumping; its argument is a
canonical nonnegative Int64 decimal string. Overflow returns false without
changing time. The action can appear in stepActions or native-handler actions
and supports expectResult. Unlike lifecycle actions, its argument is a duration,
not a program/subscription ID. Subsequent completion/frame steps release due work.

Step expectations may include `waiting: true|false`, asserting whether the last
pump returned Waiting. An enqueue-only step has no Waiting result. Frames stop
on Waiting instead of spinning. Tests must assert downstream emissions or trace
entries to distinguish acceptance from actual delayed delivery.

### Product JSON message API checks

> **Since: 0.2.0**

`messageApi` optionally accepts `json` (a complete product message envelope) and
`roundTripJson` (Boolean, default false). `json` replaces the ordinary message
fixture before checks. `roundTripJson` serializes and deserializes the message
before the existing signature, equality and structured message assertions.
The existing signature and message metadata remain required. The expectation
`message.json` optionally asserts the exact canonical serialized envelope;
`message.error` can assert the stable `message.*` codec failures. This exercises
the independent product codec, never the Conformance value transport.
