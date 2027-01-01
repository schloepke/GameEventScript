<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Game Event Script backlog

This is the canonical list of intentionally deferred or upcoming project work.
The backlog is informative: an entry is implemented only when the user makes it
part of the current task.

When an item is completed, remove it from this file in the same change and
record the resulting contract in the owning specification. Keep detailed design
decisions in specifications or dedicated plans and keep only a concise pointer
here.

## Bytecode and portable format

- Before 1.0, evaluate and select the instruction format using measured C# and
  Swift results: either retain fixed 16-byte instructions, optionally with
  constant pools, or use an 8-byte base word with zero to three additional
  8-byte payload words (8/16/24/32-byte instructions, with a two-bit payload
  count). Evaluate constant pools and directly addressed constants alongside
  both layouts. Compare execution time, runtime allocations, register pressure,
  resident Program memory and encoded code size on representative workloads;
  payload words are data, not separately budgeted opcodes. Implement and verify
  the selected changes before 1.0, or explicitly retain the current layout with
  the evidence and future binary compatibility implications recorded. Review
  addressing, validation, public Program/codec APIs and fixtures as part of any
  redesign. The format review is required for 1.0; a redesign is not predetermined.
  Tracked as a 1.0.0 prerequisite in [issue #32](https://github.com/schloepke/GameEventScript/issues/32).
- Stabilize the next bytecode and binary boundary with canonical fixtures before
  making it the input to additional runtimes.
- Evaluate a central tabular opcode/format definition using the existing C# and
  Swift descriptions and the mechanical `scripts/verify-swift-bytecode.py` gate.
  If generation is beneficial, generate checked-in language sources and
  documentation and verify their freshness in CI. Normal product and IDE builds
  must never require the generator.
  This also serves a later goal for the modules: Syntax depends on nothing, the
  Compiler on Syntax only instead of on Runtime, and Runtime on as little as
  possible. Compiler and Runtime then need the program format in common, either
  from a small bytecode module or from such a generated definition.
- Specify and implement optional `.gesb` compression codecs separately; V1 only
  reserves the codec bits and emits known sections uncompressed.
- Specify signatures, certificates or keys, trust policy and rollback behavior
  separately; V1 only reserves the security section range and provides no
  authenticity guarantee.
- Replace the closed UnitId list with dimension-vector units (exponents of the
  SI base dimensions plus angle) at the next `.gesb` format change, once the
  UnitId space is full. UnitIds 51 to 63 are free; the vector form
  would also allow combinations the list rejects, such as `J/(kg·m²)`, and keep
  torque distinct from energy without special rules. Update Bytecode, Language,
  both unit tables, the schema wire format and the Swift macro mirror together.
  The unit field holds six UnitId bits of the opcode-defined `Modifiers`
  byte; the unit opcodes define no flags, so the field can grow into the
  remaining two bits.

## Language

- Check Programs more closely against the schemas they are compiled from. Schemas are
  the source of all declarations; there is no declaration module in script source.
  Scripts import them ([imports](specs/Language.md#imports)), an extension call without a
  declaration is an [error](specs/Language.md#undeclared-extensions), and the compiler warns
  about handlers and sends that do not fit them
  ([message checks](specs/Language.md#message-checks)). Open steps:
  - check the types of arguments and results against imported messages and
    [extension declarations](specs/Schemas.md#extensions);
  - use imported schemas as the source of record shapes, so the compiler checks
    field names, Tag sets and `:Flags` members (for example a misspelled
    `#enmy`);
  - let `Host.Load` check the declarations a Program used against the registry
    and extensions.
  With imported schemas, scripts also see tag sets and message sets by name: a
  `:TagSet` value kind beside `:Type` and `:HandlerSet` would carry a tag set as
  an enum type (`:Type(:Severity)`, `tone is :Severity`), and `m is
  GeneratorActions` would test a message against a message set. Importing script
  modules with code is out of scope.
- Offer a C# incremental source generator for `[GesExtension]` and `[GesType]` declarations, so that
  Unity IL2CPP builds need neither Reflection nor `link.xml` entries for annotated types, with the
  same rules as the Reflection registries and the Swift macros. Generated adapters would also lift the
  four-parameter limit of attributed functions and the need for value-type generic sharing at run time
  (`MakeGenericType`), which excludes NativeAOT and IL2CPP before Unity 2022 (specs/PublicApi.md).
- Bind selected schema parameters of generated code at run time: `ges schema generate
  --dynamic-param name` would turn only the constants that depend on the named parameters into
  fields of a generated binding value, created from `GesSchemaParameters` and checked against the
  layout; every other constant stays a literal. The `depends` lists of the generation layout
  (specs/Schemas.md#generation-layout) already name those constants. Measure the price against
  the interpreted writer and reader before adopting it; build it only on real demand.
- Continue GES network (specs/Network.md) after the session milestone, each step with spec, Conformance and both
  ports green:
  - path MTU discovery for datagrams: probe larger packets than the default 1200 bytes and fall back on loss, as in
    RFC 8899 (DPLPMTUD);
  - resume a transfer after a dropped connection, using its hash as the transfer's identity; a resumed session
    (specs/Network.md#resuming) sends an unfinished transfer again from offset 0 today;
  - coalesce what queues for a suspended client (specs/Network.md#resuming): pushes of the same entry and change
    answers queue live today, in exact order, bounded by the send queue; mark entries dirty and re-test them at the
    resumption instead, as a party change does, only if measurements with long resume windows show the queue as the
    limit, and without breaking the order of a commit's `pushed` frame before later messages;
  - a second cipher suite with P-256 ECDH and AES-256-GCM for platforms with hardware AES and certified P-256, chosen
    in the handshake; test `AesGcm` and `ECDiffieHellman` on .NET for iOS first;
  - signed server keys, so a client trusts a signing key instead of pinning each server's key, with rotation;
  - an observation hook for sent and received packets and events, and replay of a recorded session;
  - benchmarks with 64 subscribers, a World of about 33 KB and deltas of about 100 bytes.
  - models for network routes whose root is a message or message set: `--models` generates typed ends over wire
    types only; a model end would convert each event's wire value into the model.
  - send [added fields](specs/Schemas.md#added-fields) of open schemas: the schema hash leaves them out, so the handshake
    would compare the `ExtensionHash` of both sets, and records, deltas, change bases and store entries would carry the fields after the
    declared ones. Today a schema with them is `schema.notEncodable` and a value or model with one `wire.typeMismatch`;
  - trusted proxies beyond `X-Forwarded-For` (specs/Network.md#trusted-proxies): the WebSocket listener reads only
    that header; the `Forwarded` header and the PROXY protocol for TCP listeners are deferred until a deployment needs
    them.
  - pausing resolvers: a resolver call never pauses the handler today (specs/HostRuntime.md#handles); resolution could
    pause it like a frame, for owners that answer asynchronously.
  - party visibility follow-ups (specs/Network.md#party-values, #visibility-rules; deferred by the accepted design):
    handlers that run for a party: set the VM party from the message's source, so that reads of owned types apply that
    connection's visibility rule (the state cache keys by party already) (Q14); party values that are Lists (sets of
    handles such as "what my sensors have seen", "my squad"), Records, Text or unions, with membership operators in rules
    (Q2); rules on handle declarations and projections; a shared or per-party cached index
    instead of filtering every answer (Q10); rejecting change requests to invisible entries at the GES level; and a rule
    analysis, with a declaration of the party values each resolver reads, that limits the re-test after a party change
    (today every owned store) to the stores and entries whose answer can change.
- Extend packed schemas (specs/Schemas.md#packed-schemas): `optional` fields as a presence bit, spatial fields with
  fixed axes, computed fields over the word, and a block copy of a List of packed records between the bit reader or
  writer and an array of words when the bit position is byte-aligned, which needs new public bit-primitive API. Also a
  raw-word conversion for scripts that pass packed records on without reading their fields.
- Add schema elapsed-time references to the performance corpus: writer, reader and value path
  on Bot-sized records, with budgets per measured profile.
- Run the schema byte and vector suites, generated schema code (`ges schema generate --language csharp`)
  and an allocation measurement in a real Unity project: an IL2CPP player on arm64 and x64 and Mono
  in the editor, with the Generator DLL set in an `Editor` folder.
- Explore computed handler bindings, for example `on Main(value computed by
  parseArguments(input: args), context) { ... }`. The message signature remains
  `Main(args, context)`, while only `value` and `context` are visible in the body.
  Permit only a direct function or Record constructor call with simple input
  parameters; operators, pipelines and nested calls belong inside that function
  or Record. Input names define the message arguments in order, independently
  of the called function's argument labels. Transformation is local to each
  handler and must not change the arguments delivered to other receivers.
  Finalize duplicate-name, positional-argument and result semantics before
  implementing compiler lowering and shared Conformance coverage.
- Add constructor-only Record inputs using `parameter` inside the existing
  field list, for example `record :Arguments as { parameter input: :List,
  name: :Text, parsed: :List computed by input[:select x => parse x when x is
  :Text otherwise x] }`. Parameters participate in constructor argument order,
  labels and type conversion, but are available only during construction and
  are not stored as Record fields. Ordinary fields remain stored constructor
  inputs; computed fields remain stored derived values. Preserve declaration
  order and the existing `_` convention for positional arguments. Avoid redundant
  moves or casts for direct field initialization; verify the generated bytecode.
  Finalize the contract and implement it in C# and Swift with shared Conformance
  coverage and editor grammar updates when this work is scheduled.
- Reconstruction of executable host-bound values is deferred
  and is not required for 1.0. Revisit only for a demonstrated application need;
  portable literals and JSON already reconstruct data, and external snapshots
  become Records. See the [language scope review](docs/guide/distribution/Packages.md#language-scope-review-for-10).
- A portable per-value size limit (Text scalars and List, Dice and Bytes items) checked by concatenation and
  conversion to Text, so that a host can run untrusted Programs without an outside memory bound. Runtime limits
  bound work and nesting today, not memory (specs/HostRuntime.md#memory).
- Sagas: transaction blocks across several owners (step 5 phase D2–D4, drafted in phase D; D1, the compensation of
  single change requests, is done). Until then such a block stays `#severalSources`, and a block on a read-only source
  with a participant stays `#readOnly`. Agreed answers: a part for the host's own native participant counts as a
  remote part (Q1, D3, Doctrine's model); compensation inverts only exact Int64 `add`/`subtract` of a whole field and
  restores the before-image after a revision check otherwise, no `scale` inverse (Q2); a saga settles at its first
  failure, `on failure of`/`on result of` fire once then, and `compensated` (false until every applied part
  confirmed, false for good if one failed) with `CompensationFailed(id, part, reason)` reports the rest (Q3); the host
  orders a non-compensable part last and more than one is `#severalSources` (Q4); compensation is always exempt from the
  storage limit (Q5); a compensation is sent once and its silence or a lost connection reported `#unreachable`, never
  retried (Q6); no `parts` field on `@Transaction` (Q7); the conservative warning `validate.sagaKeepType` for a block
  that writes a `conflicts keep` type together with another type (Q8). Scope: parts, their order and settlement, keys
  sent with every part, the own part's compensation (its before-images kept until the saga settles), participant parts
  and `IGesCompensatingParticipant` (a participant without it cannot be compensated), participant late acceptance, the
  warning, and cross-port frame and after-load cases.
- Date and time follow-ups that UI-6 left out (specs/Semantics/Time.md): time zone names and zone-aware conversion;
  intervals, recurring intervals, ISO 8601-2, expanded years and month-day values; a literal syntax; `step`, `key`,
  handle ids and store keys of these types; arithmetic in computed fields and computed fields of a date or time type;
  `scale` on Durations, Duration division, date ranges and iterating a month; a typed check of script operators;
  folding temporal constants and `constant $x be` with a date; leap seconds and sub-millisecond resolution; Durations
  in the lease protocol; C# `DateOnly`/`TimeOnly` overloads once a library targets .NET 6+. The TypeScript client
  keeps parts, arithmetic and temporal computed evaluation in `@gameeventscript/runtime/time`, because the
  runtime + network client gate had about 100 bytes left after UI-6.
- `min of` and `max of` over Vectors or Points of different units choose by unit ID in both ports, while the reasons table
  (specs/Language.md#reasons-of-ges) suggests `#invalidMath` for units that do not fit; decide and align.
- `:Range(true, 3)` is `#invalidCast` in both ports, while `from true to 3` accepts the Boolean as 1; decide and align.

## Language ports and distribution

- Implement the Kotlin port using the shared corpus and binary fixtures.
- Add further Swift performance profiles when supported CI hardware/toolchains
  are available. The initial Swift 6.4/macOS 27/Apple M3 Max profile is measured;
  keep timing regression runs separate from ordinary portable Conformance CI.
- Reduce Swift text-conversion temporary allocations when profiling justifies it;
  preserve the independently measured zero-allocation dispatch contract.
- Implement Go and Rust as additional planned language ports, preserving the
  same portable Core, `.gesb` format, and shared Markdown Conformance contracts.
- Consider a GES-to-JavaScript transpiler that turns a Program into a
  JavaScript module with a small runtime for host, queue and values, verified
  against the shared Markdown Conformance; it must keep the VM's deterministic
  ordering, randomness and exact Int64 semantics.
- Add Godot support for schemas: a GDExtension that does wire, delta and
  document encoding natively (built on the Rust port, or on the C# port for
  Godot .NET projects, which can use the generated C# code directly), plus
  GDScript model generation (`ges schema generate --language gdscript --model`)
  with typed classes the extension fills. GDScript runs as interpreted bytecode,
  so a pure GDScript wire codec remains an optional later fallback for low
  rates; it would need byte-identical goldens like the other languages.
- Add an independent CI job with build, unit tests, strict shared Conformance,
  canonical `.gesb` fixtures and cross-language result comparison for every new
  implementation. A future C runtime additionally requires sanitizer jobs.
- Consider a `Sendable` Swift message snapshot type for forwarding between
  isolation domains without the JSON text round trip. `GesValue` and
  `GameEventScriptMessage` stay non-`Sendable` because External values are live
  host objects (specs/PublicApi.md#swift).
- Add Maven publication with the real Kotlin implementation; do not introduce
  empty package scaffolds.
- Consider a C runtime and optional thin C++ facade when gaming adoption or a
  later enterprise/embedded position justifies the native maintenance cost.
- A portable standard-extension library is not required for the 1.0 language
  baseline. Define one only after its contracts and shared Conformance cases
  exist; keep language-specific extensions with their implementations until then.
  The geometry library (`GesGeometryLibrary`, specs/PublicApi.md#geometry-library) is the first
  such library; follow its pattern of overlays in front of the host's own registries.

## Developer tooling

- Give every implementation a CLI that also contains the Conformance runner, written in its own language, so that one
  tool per port runs the corpus, benchmarks, generation and the comparisons, and no Python is needed for them. Each CLI
  speaks the adapter protocol (`ges conformance adapter`) and runs the corpus against itself or another CLI
  (`ges conformance run --adapter <command>`), so runners and implementations combine freely. Decide first:
  - how verdicts stay independent of the implementation under test: every runner checks every other port's CLI, and all
    runners must report the same verdicts for the corpus and for a set of deliberately wrong adapters;
  - the alternative of one independent runner, as today, shipped as a separate CLI tool that drives the CLIs of all
    ports; it keeps one verdict for all, and the ports' CLIs then only need the adapter;
  - whether the Python runner stays as the reference until then, and what it does afterwards;
  - how the corpus parser and case kinds stay equal across ports;
  - whether the runner belongs to the released CLI or to a development build, by its size;
  - what a client-only port such as TypeScript offers, which has no CLI today;
  - the rule in AGENTS.md that the CLIs do not depend on Conformance, which this changes.
- `ges build` and `ges launch` (approved design, [Build](specs/Build.md)): the build file, its validation, the steps,
  launches, incremental builds and `--watch` with `restart` handling exist.
  Later: schema library modules (NuGet/SwiftPM/npm packages with `.gess` files and generated code, Runtime-only
  dependencies, plugging into the CLI registry as one more provider), a comment-keeping formatter and a `format` step,
  named variants and `--jobs`.

- `ges store export --computed`: write each Record's computed fields next to its stored ones, as decoding derives
  them, for readers without a GES runtime (layout-aware readers keep replacing keys of the same names, layout-free
  readers read them as written). Deferred: the C# and Swift Runtimes derive computed fields only while decoding bits
  and in the VM, so both need a new value-level derivation over a schema set, and Box, Disc and Poly results would make
  an export the TypeScript client cannot read without a rule for them; the TypeScript client derives the fields from a
  generation or model layout already, which covers the known reader.

- Configure Developer ID signing/notarization and Windows Authenticode signing before
  promising platform-verified publisher identity.
- Consider optional NuGet author signing when an independent publisher signature
  is needed. Current publication uses Trusted Publishing and NuGet.org repository
  signing; author signing is not a prerequisite for releases. It requires a
  trusted code-signing certificate, secure signing infrastructure and verification
  after reproducible package preparation.

## Unity and editor integration

- Validate the separately staged C# DLL distribution in a real Unity project and
  add Compile- and PlayMode-smoke tests when extracting a Unity package. Public
  NuGet consumption has already been exercised in Battle Club on physical iOS
  (IL2CPP) and Android devices; that does not verify the staged DLL import path.
- Develop Unity editor integration, prepared MonoBehaviours and an installable
  Unity package in a real Unity project before extracting reusable integration
  sources into this monorepo.
- Consider reusable Unity editor hot-reload integration when extracting the
  editor package. Existing CLI `:reload` and the consuming Swift application's
  editor already reload programs through the existing host lifecycle. Keep file watching, threading and Unity dependencies in adapters.
- Check whether IL2CPP contracts the C# Runtime's floating arithmetic, and keep products out of sums where it does. The VM
  computes `number + percentage` as `a + a * b`, distances as sums of squares and floating Range elements as `from + i * step`
  in single expressions, which a C++ compiler under `-ffp-contract=on` may fuse into one rounding, unlike .NET and Swift;
  specs/Semantics/Determinism.md requires separate operations. Generated computed-field code already avoids the shape
  (specs/Schemas.md#tools); measure on a device build before changing the hot path.
- Add a GES Language Server (`ges lsp` over stdio) for intelligent editor support beyond the
  syntax-only completions: completion of visible bindings, `$constants`, message argument labels,
  record fields, the project's records, functions and predicates and `.gess` names; live diagnostics;
  hover; go-to-definition; and semantic tokens. Build it on the Syntax parser's lossless tree, name
  roles and visibility, and `GesScriptValidator` for everything wrong with a script, so VS Code, Sublime LSP,
  Neovim and other LSP clients share one implementation. Start in one CLI port and reach parity in
  the other; replace the AGENTS.md rule that completion is syntax-only without a Language Server.
- After the Kotlin port is stable, build a dedicated IntelliJ plugin with native
  `.ges`/`.gesa` support beyond portable TextMate highlighting and `.region`
  folding. Keep the portable dump and TextMate bundles free of IntelliJ-specific
  markers in the meantime.

## Performance and optimizer follow-ups

- Check resolved handle states with a schema validator in the resolve path instead of the document round trip. Each
  Record or document answer is printed to a document, read back, checked against the schema, normalized and projected
  (`GesHandleStates.Check` in both ports); model answers are trusted and stay lazy. Measured per BotCard-like answer
  (12 fields): C# 2.3 µs and 4.3 KB, Swift 12.5 µs and 57 allocations; with `hash(#ges)` versions, whose content hash
  now streams without text, C# 3.9 µs and 4.5 KB, Swift 20 µs and 66 allocations. A network owner runs it once per
  change and resolver group, not per connection. A validator that walks the Record against the bound schema could
  check, normalize and project in one pass. First establish how much resolving matters on real hot paths (bot scripts,
  store reads) before choosing the design. The projection-keyed cache and `ResolveMany` already serve several views
  and batches with one resolve; Swift's link-hash projections and handle context in `runSlice` cost nothing measurable.

- Lazy decode of received store entries: a receiver's cache (C#, Swift, TypeScript) decodes every entry it applies,
  after checking the entry hash over the rebuilt record. Per BotCard-like entry the decode is now most of the apply:
  C# 0.82 of 1.10 µs and 2.5 of 2.8 KB, Swift 3.1 of 3.8 µs and 19 of 23 allocations. Keeping the record bytes and
  giving a lazy Record over them that decodes on the first read would make entries that nobody reads before the next
  change free. Deferred because the entry hash already removed about 93 % of the Swift receiver's cost; measure with a
  client that subscribes many frequently changing entries first.

- Lazy rule scope for filtered projections and visibility rules: the rule of a filtered projection (`StateScope`)
  builds the map of a lazy handle state (uncharged) before it decides, so a filtered view of a lazy model answer costs
  the full conversion; unfiltered projections are lazy. A network owner's visibility rule likewise reads the full
  state, once per change and group of party values. A rule scope that reads fields by index through the Record's
  shape would keep both lazy. The public `GesSchemaValues.Project` (Swift `project(_:state:)`) also still returns an
  eager Record. Deferred until an embedding uses filtered views or visibility rules on hot paths.

- Lazy model values beyond Lists of lazy Records (Doctrine-2, deferred): a lazy Record reads its handle and nested fields
  at creation to compute its nesting word (`ReadsAtCreation`), so every nested lazy Record of a model state is created
  with the state, only without converting its fields. A shape that declares a static nesting word (public API on
  `GesRecordShape`) would create nothing until it is read; estimated another 20–25 % of a Swift nested-field read, and
  more for bots that run a list operator over every element. Decide with Doctrine's think-phase share. Records in Maps,
  unions and handle Maps of model values stay eager (none on Doctrine's hot path). A lazy List value kind (built element
  by element, `[:count]` without building the List) would touch every List operation in both VMs; a List of lazy
  Records already counts without converting an element.

- Handle refs and `@Root`: `Receive`, `Emit`, `Publish` and callback results check every argument for a handle with a
  ref by walking Lists, Maps, Records and Messages (`HoldsRef`, O(n) per value), and each `.@Root` read allocates a new
  root handle. Give composite values a cached "may contain a ref" flag, set when a handle with a ref enters them, so the
  check stops at values without one, and measure whether caching root handles pays off. Deferred because both costs only
  arise with handles and the flag touches every collection constructor in both ports.

- Scope-based register reuse for named locals: today every `let`, loop and `if let` binding pins its own register for the
  whole routine, so the frame grows with the number of bindings rather than with the values live at once (a generated
  handler with about 1,300 bindings exceeds the default 512 registers). Give named registers intervals from their first
  write to the end of their scope, extended across loop back edges, allocate them with the temporaries' linear scan in
  both compilers, keep debug symbols per range, and measure the performance corpus. Deferred because it changes every
  bytecode snapshot and should land with the instruction-format review before 1.0.

- Investigate the Swift/C# execution-time gap observed with release 0.3.0 on
  the same machine and the same precompiled `compute-benchmark.gesb`. User
  measurements with `hyperfine -w 10 -r 100` reported mean elapsed times of
  76.5 ms for locally built Swift, 86.8 ms for the Homebrew Swift binary, and
  33.9 ms for the directly invoked .NET AOT CLI (`dotnet-ges`). These are
  end-to-end observations, not isolated VM timings or general language claims.
  Update 2026-11 (M3 Max): VM computation has since reached parity: `ges bench`
  of the same `compute-benchmark.gesb` takes a median 15.5 ms per run in Swift
  and 17.8 ms in C# (JIT). The remaining gap is the per-message host path. In an
  in-process harness, `Receive` plus `RunToCompletion` of a handler that only
  emits one message without recipients costs about 155 ns in C# and 800 ns in
  Swift, and handle-resolving handlers keep that factor of about 5 with equal
  allocations. Of the Swift samples of that loop, about 31% are retain/release,
  18% dynamic exclusivity checks (`swift_beginAccess`/`endAccess` on Host and VM
  class properties; the Runtime package does not disable them), 7% malloc/free
  and 5% hashing/dictionary lookups, plus a clock read per message. With handles,
  String scalar operations (`UnicodeScalarView` distance/equality,
  `GesText.isUpperName`, small-string appends) are added. Separate startup, loading/validation and execution using native harnesses
  that load once and execute repeatedly; verify matching results and executed
  opcode counts. Profile Swift dispatch, register access, value copies, ARC and
  temporary allocations against C# before selecting optimizations. Record exact
  hardware, toolchains and build flags; investigate local/CI Swift build
  differences separately. Preserve language semantics and shared Conformance,
  and qualify improvements with the existing performance/allocation gates.
  Deferred analysis only; no optimization or toolchain migration is scheduled.
- In a more mature multi-runtime state, design a benchmark system with
  representative multi-program workloads, separated
  compile/load/message/VM measurements, native harnesses per language and a
  documented build-host/toolchain calibration index instead of comparing raw
  timings from unrelated machines. Existing C# and Swift profile measurements
  remain implementation regression gates, not cross-platform performance promises.
- Warm the elapsed-time cases of the C# performance gate (`scripts/test-csharp-performance.sh`) up until the .NET JIT has
  reached its last tier, for example for 1 to 2 seconds per case, and calibrate their references again. Their small fixed
  warm-up counts end while the tiers still change, so a case falls into one of two time groups by chance and the gate
  fails at random (mixed pipelines 72 to 84 or 96 to 121 ms; 78 to 83 ms without `TieredPGO`, which is slower once
  warm). Allocation budgets are not affected.
- Improve CFG/liveness-based register allocation and reuse of non-overlapping
  locals.
- Measure whether the bytecode optimizer passes produce meaningful changes with
  the compiler's direct register assignments.
- Revisit Message/Emit allocation only when measurements show a material hot-path
  benefit.
- Revisit a more VM-near extension-call model if boxing at the extension boundary
  becomes material again.
- Precompute constant approximations (`ln`, `exp`, non-integer powers) once at
  program load on the target platform, for example as values in
  `GesLinkedProgram`, instead of evaluating them on every execution. The
  compiler would mark such constant expressions instead of folding them; this
  touches bytecode and `.gesb`. Pursue only if run-time evaluation of constant
  approximations becomes measurable.
- Make all Swift library modules (Runtime, Compiler, Syntax, and the
  Bridge where possible) build for WASI, with a CI gate that builds them.
  Syntax, Runtime and Compiler import no Foundation, which
  `scripts/verify-swift-portable-imports.py` enforces.
- Let the Compiler's program-wide validation rules read a source-neutral
  declaration set built from each source's syntax tree and from the imported
  external types, instead of the semantic tree, so that external declarations and
  source declarations are checked by the same rules.
- Generate the TextMate editor bundles from the Syntax module's token and node
  classification instead of maintaining the grammars separately.
- Reduce library and binary size without noticeable performance loss now that
  the C#/Swift port convergence is complete. Its first phase grew the
  release Swift `ges` binary by about 175 KB (3.35 → 3.52 MB, `__TEXT` +16 KB)
  and its peak resident memory by about 110 KiB (+1.5%) on the compute
  benchmark, while instructions grew only 0.14%. Likely contributors are the
  new Program segment types with `RandomAccessCollection` conformances and the
  generated `GesDiagnosticCodes`. Measure per-module size contributions in both
  ports first; for context, the Lua runtime peaks at about 1.9 MiB on the same
  benchmark versus 7.8 MiB for Swift `ges`.
