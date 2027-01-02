<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Portable Conformance Coverage

This is the normative coverage index from behavior to stable Conformance
Markdown case IDs. Keep IDs stable. A language-specific test may be removed or
reduced only after the behavior it protects has a passing portable case listed
here. Add or update this matrix in the same change as new portable behavior.

## Portable semantic coverage

| Behavior | Stable portable case IDs |
| --- | --- |
| Compilation reports every diagnostic of the failing phase in order: parse recovery at declarations, statements, nested blocks and the end of input, stopping after the first failing source; complete validation in the program-wide and per-module order | all `compile.diagnostic-collection` cases |
| Imports: what each form brings, joint sources, standard imports, `partial`, `leading` and `by name`, what is open, contextual words, syntax recovery, every import error with its place and without hints to closed names, schema types without a handle type, and equal bytes by every route with the two handle-type exceptions; no case has an extension registry | all `compile.imports` cases |
| External types from schemas and the modules `ges.geometry` and `ges.host`: what each import brings, constructors, `open`, name clashes, equal Programs by every route, linking and execution | all `compile.external-types` cases |
| Message checks: handlers no message reaches and sends nothing takes, each with its places and symbols, its exemptions, `partial`, `leading` and `by name`, sent names followed to their literal or to the tests that guard them, the label rule of the lenient read, programs without imports, messages that may arise unseen, joint sources and order; texts are compared between the ports by `compare-compiler-output.py` and pinned by native tests | all `compile.import-warnings` cases |
| Levels of the message checks: nothing, warnings and errors with the same places and order, programs that parse, unfollowed sends in each form, findings beside other errors and syntax errors, closed declarations | all `compile.message-strictness` cases |
| Undeclared extensions: calls, tests with `is` and inline assembly without an imported declaration, with and without schemas and imports, labels, namespaces, joint sources, what is closed, the modules of GES, the order beside other errors and a failed import | all `compile.undeclared-extensions` cases |
| Record fields are unique and typed by built-in types, program records or configured external types; `:Integer`/`:Float` are never types, while casts and checks may name later-bound custom types | `compile.build-errors/record-duplicate-field`, `record-unknown-field-type`, `integer-and-float-are-not-types`; `compile.bytecode-lowering/nested-records-and-later-bound-types` |
| Weighted choice predicates and weights cannot resolve each other's sibling binding | `compile.build-errors/choose-sibling-scope-predicate`, `choose-sibling-scope-weight` |
| CreateMap returns Nothing for mismatched key/value counts without reading unstaged registers, clears staging, and permits subsequent valid construction | `program.binary-format/valid-map-stage-count-mismatch` |
| Stack-safe compiler resource analysis for deep acyclic calls within portable limits | `compile.deep-call-graph/ten-thousand-calls` |
| Enclosing selector bindings retain their value across nested projection/aggregation iterations, including fused projections and binary roundtrips | `runtime.atomic.iterator-core/nested-projection-capture`, `triple-projection-capture`, `nested-aggregation-capture`, `fused-projection-capture` |
| Duplicate typed local parameters are diagnosed independently of call/declaration order and source boundaries | `compile.build-errors/duplicate-typed-parameters-forward`, `duplicate-typed-parameters-backward`, `duplicate-typed-parameters-cross-source` |
| Choice counts accept the signed-immediate maximum and reject larger counts without truncation in deterministic, random, and weighted variants | `runtime.atomic.iterator-core/choose-maximum-count`; `compile.build-errors/choose-count-{first,random,weighted}-{32768,65537}` |
| Quoted text cannot substitute for grammar tokens; numeric constant signs reject nonnumeric literals | `compile.lexical-boundaries/quoted-be`, `quoted-parameter-open`, `quoted-infix`, `quoted-emit`, `negative-text-constant`, `negative-tag-constant`, `negative-boolean-constant`, `negative-nothing-constant`; positive controls: `negative-numeric-constants`, `keyword-text-values` |
| Expression bindings retain ancestor visibility in functions, generators, nested selectors, fields, tags, seeds, and weights; siblings may reuse names | `compile.lexical-boundaries/function-parameter-shadow`, `generated-local-shadow`, `nested-selector-shadow`, `nested-generator-shadow`, `record-field-shadow`, `message-tag-shadow`, `random-seed-shadow`, `nested-weight-shadow`, `sibling-selector-scopes` |
| List subtraction removes one matching Nothing element, with ordinary scalar propagation unchanged | `runtime.atomic.collection-nothing/literal`, `dynamic` |
| Unconstrained external Vector/Point declarations preserve constructor and getter units | `runtime.atomic.external-spatial-units/fields`, `map` |
| External constructor and field failures preserve stable diagnostics, abort only the current handler, and keep the Host reusable | `runtime.external-callback-failures/constructor-unexpected`, `constructor-declared-context`, `field-unexpected`, `field-declared-context` |
| Diagnostic context is filled only when absent and caller-supplied fields are preserved independently | `runtime.external-callback-failures/constructor-declared-context`, `field-declared-context`, `runtime.host-dispatch/native-declared-fault-context`, `native-supplied-fault-context` |
| Shared exact decimal decoding for compiler literals, constants, Number/Percentage casts, exponent/separator grammar, units, ties, underflow and overflow | `runtime.text-literal-conversion/numeric-text-grammar`, `invalid-number-text-and-fallback`, `exact-decimal-boundaries`, `compiler-literal-01` through `compiler-literal-07`, `percentage-literal-overflow` |
| Uniform Percentage ratios and exact numeric/Text/parse roundtrips without a fixed decimal spelling | `runtime.text-literal-conversion/uniform-percentage-ratios`, `percentage-exact-roundtrips`, `number-quantity-text-roundtrips`, `nested-data-roundtrips` |
| Complete literal recognition, unchanged original-Text fallback, quoted and nested Text, prefix precedence and independent truth casts | `runtime.text-literal-conversion/literal-recognition-and-exact-fallback`, `parse-non-text`, `root-and-nested-text-formatting`, `prefix-precedence`, `text-truth-view-stays-independent` |
| Deterministic Dice result literals, descending duplicate-preserving order, source and parsed text roundtrips, nested values, exact parse bounds, and unchanged random consumption | all `runtime.dice-literals` cases, including `source-values`, `text-roundtrips`, `parse-valid`, `parse-invalid`, `depth-*`, `items-*`, `nested-items-*`, and `source-rejects-*` |
| Constructor-shaped Vector/Point text, positional and labeled numeric components, exact binary64/unit roundtrips, nested data, fallback, and shared depth/item bounds | all `runtime.spatial-literals` cases: `vector-*` and `point-*` |
| Exact input-scalar, container-depth, aggregate-item and duplicate-key bounds, with handler recovery after exhaustion | all `runtime.text-literal-conversion/parse-depth-*`, `parse-limit-recovery`, `input-*`, `items-*`, `duplicate-items-*`, and `nested-items-*` cases |
| GES documents: bracket-free roots, schema headers, separators, comments, strictness, error codes and positions, shared literal limits, and cross-implementation print/read roundtrips | all `api.documents` cases; `scripts/test-document-roundtrip.py` exchanges printed documents between C# and Swift |
| ParseLiteral canonical binary encoding, Strict flag, operand validation and reserved opcode rejection | `program.binary-format/valid-parse-literal`, `program.binary-format/valid-parse-literal-strict`, all six `program.binary-format/invalid-parse-*` cases, `program.binary-format/invalid-reserved-opcode-f5`, `compile.program-dumps/parse-literal`, `compile.program-dumps/parse-literal-strict` |
| Subscriptions: operand forms, invalid operands, placement, cached marks, host-wide counting of route calls, duplicates, owned-store no-op, missing or failing routes, release on detach and cache watches covered by a subscription | all `compile.subscriptions` and `runtime.subscriptions` cases |
| Reader and canonical writer validate deep acyclic graphs and reject deep cycles within V1 limits without ending the embedding process | all four `program.call-graph-depth` cases: shallow/deep valid chains and invalid cycles, with deep fixtures containing 21,845 routines and 65,535 instructions |
| Exact folded and runtime `div`, `mod`, and `rem` above 2^53, with negative operands, Int64 limits, quantities, zero divisors, and binary roundtrip | all 38 `runtime.numeric.integer-precision` cases |
| Number cast Int64 and Quantity identity, including explicit dynamic random seeds and parent-stream restoration | `runtime.numeric.number-casts/identity-*`, `runtime.numeric.number-casts/random-seed-*`, each with `direct` and `binary` variants |
| Folded and runtime text conversion of signed infinity, NaN, invalid text, and finite numbers | `runtime.numeric.number-casts/text-*`, each with `direct` and `binary` variants |
| Conformance comparison rejects wrong numeric storage and infinite units, recursively, in exact and ULP modes | all 48 `api.conformance-comparison` cases, including exact Int64 range fields, nested records/messages, NaN, duplicate keys, and positive tolerance controls |
| Binary resources cover executable call depth, live caller frames, staging, record creation/casts, and each individual handler; control-flow joins require balanced frame/stage lengths | `program.binary-format/valid-direct-call`, `program.binary-format/valid-nested-call`, `program.binary-format/underdeclared-depth-direct-call`, `program.binary-format/underdeclared-depth-nested-call`, `program.binary-format/underdeclared-registers-direct-call`, `program.binary-format/underdeclared-registers-nested-call`, and all 13 `program.binary-format/*-resource-*` cases |
| Exactly reaching the processed-message limit while draining all work emits no limit observation, for native/script handlers and completion/frame pumps | the eight `runtime.host-observer/processed-limit-{script,native}-{completion,frame}-{1,2}` cases; below-limit control: `runtime.host-observer/processed-limit-below-script-completion`; stop/resume controls: `runtime.host-observer/emit-and-runtime-limit-order` and the three `runtime.host-observer/processed-limit-pending-*` cases |
| Message normalization, signature construction and matching | `api.messages/case-0001` through `api.messages/case-0012`, `api.messages/signature-equality`, `api.messages/signature-create-message` |
| Signature, Message and Handler equality/hash contracts | `api.messages/signature-equality`, `api.messages/signature-parameter-inequality`, `api.messages/signature-arity-inequality`, `api.messages/message-equality`, `api.messages/message-argument-inequality`, `api.messages/message-tag-inequality`, `api.messages/unlabeled-message-equality`, `api.messages/handler-equality`, `api.messages/handler-inequality` |
| Explicit ordered arguments and rejection of unordered/duplicate forms | `api.messages/case-0001`, `api.messages/case-0004`, `api.messages/case-0005`, `api.messages/case-0006` |
| Public Value kinds, readers, flags and equality/hash | `api.values/primitives`, `api.values/measured-float`, `api.values/percentage`, `api.values/vector`, `api.values/point`, `api.values/text`, `api.values/tag-case-sensitive`, `api.values/nan-is-nothing` |
| Value container ordering, duplicate keys and defensive copies | `api.values/list-defensive-copy`, `api.values/dice-defensive-copy`, `api.values/map-ordering-and-copy`, `api.values/record` |
| Integer/float Range storage and Message values | `api.values/integer-range`, `api.values/float-range`, `api.values/message-value` |
| List, Map, Vector, Point, Dice and Range construction | `runtime.atomic.create-values/case-0002` through `runtime.atomic.create-values/case-0007` |
| Record and external-value construction | `runtime.atomic.custom-types/case-0001`, `runtime.atomic.custom-types/case-0003` |
| Collection/member/index semantics and canonical map-key spellings | `runtime.atomic.member-index-access/case-0008` through `runtime.atomic.member-index-access/case-0016`, `compile.syntax-errors/case-0042` |
| Random known-answer vectors, non-consuming bounds, valid nested streams, explicit dynamic-seed conversion, invalid-seed parent restoration, and cleanup after runtime limits | `runtime.atomic.random/case-0002` through `runtime.atomic.random/case-0007`, `runtime.random-dice-ranges/case-0005`, `runtime.random-dice-ranges/case-0018`, `compile.build-errors/case-0038`, `compile.build-errors/case-0039`, `compile.bytecode-lowering/case-0012` |
| Quantity application, checks, and unit removal through `:Quantity(none)` | `runtime.types-and-values.numeric-and-units/case-0036` |
| Compiler handler/program resource metadata | `compile.binary-compiler/case-0001`, `api.messages/case-0007` |
| Loop-invariant constant loads and arithmetic move in front of their loop, including out of nested loops, while random draws, messages and loop-dependent values stay inside and results are unchanged | all four `compile.loop-invariants` cases |
| Direct recursive call rejection | `compile.build-errors/case-0001` |
| Callable overload identity by ordered labels, without type dispatch | `runtime.predicates-functions/case-0010`, `compile.build-errors/case-0049` |
| Exported functions: who may call them, `Needs` with its first cause, calls without a host, statuses, limits, held-back messages, random states | `compile.exported-functions/*`, `api.function-calls/*` |
| Help while writing in scripts, documents and schemas: completion, hover, definition, uses | `editing.completion/*`, `editing.names/*`, `editing.documents/*`, `editing.schemas/*` |
| Layout of scripts, schemas and documents: lines, spaces, comments at every place and in columns, settings, long lines, sources with errors | `formatting.scripts/*`, `formatting.schemas/*`, `formatting.documents/*`, `formatting.settings/*` |
| Exported functions called through a host: one transaction of several blocks, undo, held sends, timers and subscriptions with their answers, refusals, random states, clocks, observer | `runtime.function-calls/*` |
| Predicate/function name separation and ambiguous predicate shorthand | `compile.build-errors/case-0021`, `compile.build-errors/case-0050` |
| No lexical shadowing, with sibling branch-name reuse | `compile.build-errors/case-0051` through `compile.build-errors/case-0053`, `runtime.control-flow/case-0013` |
| Indirect cyclic call graph rejection at the untrusted `.gesb` boundary | `program.binary-format/invalid-indirect-call-cycle` |
| Native-only Host | `runtime.host-lifecycle/native-only` |
| Same immutable Program in independent Hosts | `runtime.host-lifecycle/shared-program-multiple-hosts` |
| Multiple Programs and deterministic load order | `runtime.host-dispatch/case-0007` |
| VM reset between handlers/messages | `runtime.host-lifecycle/vm-reset-between-handlers` |
| Receive, local Emit and local-plus-outbound Publish | `runtime.atomic.external-access/case-0008`, `runtime.publish-tags/case-0001` |
| Publish with absent, accepting, rejecting and throwing sink | `runtime.host-observer/publish-without-sink`, `runtime.host-observer/publish-accepted`, `runtime.host-observer/publish-rejected`, `runtime.host-observer/publish-sink-exception` |
| Full Publish result | the four `runtime.host-observer/publish-*` cases |
| Ordered Emit/Publish/Dispatch/limit/diagnostic observer events | `runtime.host-observer/publish-sink-exception`, `runtime.host-observer/emit-and-runtime-limit-order` |
| Load/Detach/Subscribe/Unsubscribe during dispatch | `runtime.host-lifecycle/detach-unsubscribe-snapshot`, `runtime.host-lifecycle/load-subscribe-after-dispatch` |
| Idempotent Subscription/Instance handle results | `runtime.host-lifecycle/subscription-handle-state`, `runtime.host-lifecycle/instance-handle-state` |
| Enqueue-time subscription snapshot | `runtime.host-lifecycle/detach-unsubscribe-snapshot` |
| Initialization once per instance, initial Start barrier, failure cancellation and load/queue ordering | `runtime.host-startup/*`, `runtime.host-dispatch/case-0008`, `runtime.host-lifecycle/load-subscribe-after-dispatch`, `runtime.host-lifecycle/initialization-queue-order` |
| Loading while a handler is paused preserves VM state | `runtime.host-lifecycle/load-while-paused` |
| Native message-name matching | `runtime.host-lifecycle/native-message-name-subscription` |
| `Wants` by name and tag filters (script, native, `undeliverable`, system names, readiness, pending and failed later loads, captured deliveries) and `HandlerRevision` changes | `runtime.host-wants/*` |
| Native handlers are atomic under frame budgets | `runtime.host-lifecycle/native-handler-frame-atomicity` |
| Queue limits count logical messages and preserve observer order | `runtime.control-flow/case-0006`, `runtime.host-observer/queue-limit-observer-order` |
| Runtime limits reset per script handler | `runtime.host-lifecycle/runtime-limits-per-handler` |
| Pause/resume under frame budget | `runtime.host-dispatch/case-0009` |
| Frames that run over their budget to end a transaction block: reported steps, budgets at the block's edges, following handlers and messages, called functions, lazy Record charges, the step limit and faults inside a block | `runtime.transaction-frames/*` |
| External types without Reflection | `runtime.atomic.custom-types/case-0003` |
| Missing and mismatched external runtime constructors at each call site | `compile.external-type-linking/missing-runtime-constructor`, `compile.external-type-linking/mismatched-runtime-constructor` |
| Missing extension call sites with and without SourceArchive or SourceMap | `compile.extension-linking/missing-extension-call-sites`, `compile.extension-linking/missing-extension-lines-only`, `compile.extension-linking/missing-extension-without-debug-info` |
| Every link diagnostic of a failed load inside a host scenario, which continues afterwards | `runtime.host-load-limits/missing-extension-lists-call-sites` |
| Schema source and binding errors, canonical form and hash, exact bytes, quantization and wrapping vectors, keys, unions, messages, wire errors and document checks | `api.schemas/*` |
| Bare names without a visible binding, including selector pattern values, and resolving bindings | `compile.lexical-boundaries/unresolved-variable-reports-each-bare-name`, `compile.lexical-boundaries/bindings-and-later-declarations-resolve` |
| Canonical binding, message-name and embedded-source dumps | `compile.program-dumps/compact-bindings`, `compile.program-dumps/message-name-and-source` |
| Canonical GESA binary64 immediates: exponent spelling, decimal/scientific boundaries, exact significant digits, zero, subnormal/normal limits, infinity, Percentage ratios and staged operands | Binary fixtures: `compile.program-dumps/float-exponents`, `float-notation-boundaries`, `float-extremes`, `float-staging`; native compiler: `float-source` |
| Nested extension namespaces: call positions, selector words, malformed names, link failures, `host`, dump and import names | `runtime.extensions-sequences/nested-extension-calls`, `selector-word-namespaces`, `compile.syntax-errors/malformed-nested-extension-names`, `compile.extension-linking/missing-nested-extension`, `compile.ownership/nested-host-functions`, `compile.program-dumps/nested-extension-names`, `program.binary-format/valid-nested-extension` |
| Registry check of declared extensions: missing and undeclared members, order, namespaces, registries that cannot list, the libraries of GES | `api.extension-check/*` |
| All errors of schema sources: reading on after a syntax error, every part of a declaration, rules beside syntax errors, what hides what, names in broken text, incomplete declarations, duplicates, cycles, places and order | `api.schema-all-errors/*`; `scripts/test-hidden-findings.py --schemas` breaks the schemas of the corpus, `--mutants` changes them at up to four places and compares the ports |
| All errors of a document and of the files of a store: reading on after an error, checks beside errors, unions, what follows from another error, places, order and limit | `api.document-errors/*`; every other case with `error` has this error alone; `scripts/test-hidden-findings.py --documents` breaks the documents of the corpus at one place, with `--mutants` it changes them at up to four places and compares the ports |
| Sets of imports: entries, commas and lines, the word `open`, names, inclusion and cycles, spelling, formatting, unchanged hashes | `api.schema-import-sets/*` |
| Check of sets of imports: unknown names, errors in included sets once, order, modules of GES and of the CLIs | `api.schema-import-sets/check-*` |
| Sets of imports in a compilation: what they bring and open, an open list of the host, errors located in the schema, a script that names one, equal bytes | `compile.import-sets/*` |
| External types of schemas: grammar, fields, constructors, the word `unit`, spatial types of a union told apart by unit, names, places without an encoding, formatting, unchanged hashes; the check of registries for missing, undeclared and different members | `api.schema-externals/*` |
| Message check: the codes and places of every type kind, labels, unions, defaults, free data, sets with parameters, the order and the limit of the issues | `api.message-check/*` |
| Modules of schema sources: place, name, reserved names, the module of every declaration, formatting, unchanged forms, hashes and bytes | `api.schema-modules/*` |
| Added fields: declaration errors, hashes and extension hash, documents, encoding, content hash and bases; Programs and hosts with different sets, transactions and routed changes | `api.schema-added-fields/*`, `runtime.added-fields/*`, `compile.ownership/added-field-verb`, `added-field-declared-verb` |
| Fixed extension environment (`echo`, `fail`, `floor`, navigation) | `runtime.atomic.external-access/case-0010`, `runtime.atomic.control-flow/case-0002`, `runtime.extensions-sequences/case-0001` |

The complete portable `.gesb` fixture manifest is
`program.binary-format`, `program.call-graph-depth`, and the four binary-backed
GESA cases in `compile.program-dumps`. It covers canonical and noncanonical valid Programs,
opaque optional data, stable structural errors, stable semantic validation
errors, bounded resource resolution, rewrite identity, runtime execution, and
canonical dumps of identical Program data across implementations.

Cross-language acceptance, corpus identity and shared parser bootstrap fixtures
are defined in
[Cross-language acceptance](CrossLanguageAcceptance.md). The comparison is keyed exclusively by the
stable IDs in this coverage index and the executable corpus.

## Intentionally language-specific coverage

Shared allocation workloads live in all 16 `performance.low-allocation` cases.
They pair exact and message-name dispatch, counting-observer off/on, completion
with one handler and frames with two handlers, and 1000/2000 iterations. Their
zero bound exercises the existing warmed allocation contract. Native adapters
provide the measurements; a correctness-only corpus pass does not qualify an
allocation profile. The C# managed-thread evidence does not qualify other heaps
or other language runtimes.

The ten `performance.text-conversion` cases pair N/2N dynamic Number/Percentage
casts, numeric literal parsing, plain-Text fallback, and Percentage formatting
followed by parsing. They require zero managed allocation for the reading paths
and a separate bounded budget for formatting. These budgets are C# profile
properties; their portable scripts and correctness expectations can be reused
by other platforms with independently qualified budgets.

The following tests remain implementation tests even when the underlying
semantics also has a portable case:

- C# public API snapshots;
- Reflection, attributes and CLR conversion adapters;
- C# auto-runner synchronization and threading, including takeover of queued or
  paused work and disposal before the initial pump;
- internal builder/rewriter structure and optimizer pass tests;
- concrete C# struct layouts and defensive-array implementation checks;
- mutation attempts through C# collection interfaces on public message tags,
  signature parameters, and argument-label views;
- C# allocation measurements and platform/runtime benchmark profiles.

These tests must not become required behavior for other language ports.
The test-project structure and retention rule are documented in the
[C# test README](../../implementation/csharp/verification/README.md).

## Explicit data and product transport

- `runtime.explicit-data/*` owns portable checks for constructor forms, Range
  normalization, lazy Series, Record reconstruction versus constructor execution,
  full recognition before side effects, opcode-budget resumption and text splitting.
- `api.product-json/*` owns product JSON encoding/decoding, canonical numeric
  payloads, ordered arguments, recursive values and stable format errors.
- `program.binary-format/data-*`, `program.binary-format/split-*` and
  `compile.program-dumps/explicit-data-opcodes` pin new instruction encoding,
  operand validation and portable GESA output.
- The [product JSON integration gate](../../conformance/cross-language/MessageJsonRoundtrip.md)
  exchanges actual C# and Swift output using the same Markdown oracles.
