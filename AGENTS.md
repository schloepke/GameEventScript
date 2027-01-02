<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Agent handover

## Workspace

- Repository root: the directory containing this file.
- Portable C# Runtime: `implementation/csharp/GameEventScript.Runtime/src`.
- Portable C# Compiler: `implementation/csharp/GameEventScript.Compiler/src`.
- C# adapters: `implementation/csharp/GameEventScript.CSharpBridge/src`.
- C# schema code Generator: `implementation/csharp/GameEventScript.Generator/src`.
- Independent Python Conformance runner: `conformance/runner`.
- Internal C# Conformance adapter: `implementation/csharp/GameEventScript.Conformance/adapter`.
- C# Syntax module (lexer, parser, schema sets, script validation, highlighter): `implementation/csharp/GameEventScript.Syntax`.
- Swift Syntax module, with the same parts: `implementation/swift/GameEventScriptSyntax`.
- Help for editors and the formatter: C# `implementation/csharp/GameEventScript.Editing`, Swift `implementation/swift/GameEventScriptEditing`
  (formatter only, until the Swift CLI has a language server). Internal modules, in no package.
- C# CLI tool: `implementation/csharp/GameEventScript.Tool/src`.
- Language server of the C# CLI (`dotnet ges lsp`): `implementation/csharp/GameEventScript.Tool/src/Lsp`. Contract: `specs/LanguageServer.md`.
- C# native tests: each module’s `tests` directory; shared test support and
  repository/distribution gates: `implementation/csharp/verification`.
- Swift Runtime package: `implementation/swift/GameEventScriptRuntime`.
- Swift Compiler package: `implementation/swift/GameEventScriptCompiler`.
- Swift schema code Generator package: `implementation/swift/GameEventScriptGenerator`.
- Network session core: C# `implementation/csharp/GameEventScript.Network/src`, Swift
  `implementation/swift/GameEventScriptNetwork`; socket transports: C#
  `implementation/csharp/GameEventScript.Network.Sockets/src`, Swift
  `implementation/swift/GameEventScriptNetworkSockets`. Contract: `specs/Network.md`.
- Swift native adapters: `implementation/swift/GameEventScriptSwiftBridge`.
- Swift CLI package and `ges` executable: `implementation/swift/GameEventScriptTool`.
- TypeScript client port (npm workspaces `@gameeventscript/runtime`, `@gameeventscript/network`,
  conformance adapter): `implementation/typescript`.
- Swift Conformance package and adapter: `implementation/swift/GameEventScriptConformance`.
- Shared executable corpus and fixtures: `conformance`.
- Normative language-neutral specifications: `specs`.
- Documentation entry point: `docs/README.md`.
- Deferred work: `BACKLOG.md`.

Standard verification runs in tiers through one entry point; each tier contains
the one before. Times are incremental (M3 Max); the first run in a fresh checkout
compiles everything: `test-swift.sh` alone takes about 11 min, `full` an estimated 20 min.

```bash
scripts/verify.sh fast   # while working: docs only ~20 s, one port's module ~20–50 s, Runtime or everything ~2 min
scripts/verify.sh full   # once per phase or change before its commit, 51 checks, about 17–19 min
scripts/verify.sh pr     # before opening or updating a pull request: full plus the Website workflow, about 2 min more
scripts/verify.sh ci     # release, packaging, Linux or Docker changes and before a release
```

- Run `fast` as often as useful; it selects its checks by the changed files and
  builds incrementally.
- Run `full` exactly once per phase or change, before its commit; never repeat it
  for review follow-ups. After review fixes run `fast` plus the checks it skips
  that the fixes touch (for example `./scripts/test-swift.sh packages`,
  `./scripts/format-swift.sh`, `verify-swift-api.py --reuse-local-builds` or a
  changed script's controls), then commit; only when the fixes together touch more
  than one port or module, run `full` once more after the last fix.
- Run `pr` before opening or updating a pull request.
- Run `ci` only when release, packaging, Linux or Docker paths change, or before a
  release. It adds about 5 GB of Linux, Wasm/Android and release trees, so the
  10 GB budget warning follows; `clean.sh --stale` keeps these listed caches, so remove
  `artifacts/swift/{linux,linux-build,wasm,android}` by hand when the space is needed.

What each tier runs:

- `full` runs everything C# CI, the native Swift CI jobs and TypeScript CI run,
  and the cheap controls of the other workflows, one check at a time (dotnet test
  never beside another build; `test-swift.sh` runs its two parts in parallel
  itself). Its core:

  ```bash
  dotnet format GameEventScript.sln --verify-no-changes
  dotnet test GameEventScript.sln --configuration Release --no-build --filter "TestCategory!=Performance|TestCategory=Allocation"
  sh scripts/test-csharp-debug.sh
  sh scripts/test-csharp-conformance.sh
  python3 -m unittest discover -s conformance/runner -p 'test_*.py'
  GES_CSHARP_ADAPTER="$PWD/artifacts/csharp/conformance-adapter/bin/Release/net10.0/GameEventScript.ConformanceAdapter.dll" python3 -m unittest discover -s implementation/csharp/GameEventScript.Conformance/adapter/tests -p 'test_*.py'
  ./scripts/test-swift.sh
  sh scripts/test-typescript.sh
  ./scripts/format-swift.sh
  python3 scripts/verify-swift-api.py --reuse-local-builds
  ```

  plus the gates (license headers, port names, runtime codes, Swift dependencies,
  editor bundles, the `--self-test` and control scripts), the C# adapter format,
  performance-scenario and CLI process checks, and both guide examples.
- `fast` keeps the C# Release build, tests and corpus, the C# tests that check in
  Debug (`artifacts/csharp/debug-tests`), the Swift Debug packages
  with their unit tests, the Swift corpus through a Debug adapter
  (`artifacts/swift/conformance-debug`), TypeScript and the cheap gates. It skips
  `test-swift.sh` (Release Conformance, mutants, fuzzing, cross-port generation and
  roundtrips), formatting, the API gate, the runner, adapter and CLI process tests,
  the guide examples and the controls, and names every skipped check. It runs `test-lsp.py --quick` (about 10 s) for changes of the C# Tool and what it
  builds on, and `test-editing.py` (about 15 s) for changes of Syntax, Editing and the adapter. It runs
  only the checks its changed files select: those differing between the merge
  base of HEAD with its upstream branch, that is the work not yet pushed (without
  an upstream `origin/main`; or `--changed-since REV`), and the working tree,
  plus untracked files; `--all` disables the selection, `GES_VERIFY_CHANGED_FILES`
  (one path per line) replaces the files. It prints which files drove the selection and the checks it skipped. Specs, corpus, scripts,
  workflows, build files, unknown paths and an empty change set select everything;
  `full`, `pr` and `ci` always run everything.
- `pr` adds the Website workflow: both API references, the card game (native
  tests, Wasm build with the installed Swift.org Wasm SDK, browser tests), the
  website controls and `npm ci` + `npm run build` in `website`. Nothing is published.
- `ci` adds the C# release dry run and reproducibility, the C# tool packages
  (portable and this machine's RID), the Swift CLI archive of this machine, the
  tagged SwiftPM consumers, the release upgrade checks, the Wasm and Android
  library builds with the installed SDKs, and the Linux jobs through
  `docker run --rm --pull never` with the locally present `swift:6.4.0-jammy`,
  `swift:6.1` and `swift:6.2` images (tags in place of CI's digests). CI-only:
  the other platforms' CLI archives and tool packages (Windows, Intel macOS, static
  Linux), `publish-csharp-tools.py`, `collect-cli-release.py`, the publication
  scripts (`publish-website.py`, `publish-csharp-packages.sh`),
  `require-verified-release.py`, the CI scope and result jobs (`ci-swift-scope.py`,
  `ci-swift-result.py`; their controls run in `full`), the Wasm/Android SDK
  installation inside the Linux image, TypeScript on a second Node version, and
  the profile-matched performance gates (`test-csharp-performance.sh`,
  `test-swift-performance.sh`, `test-release-performance.py`).

A tier stops at the first failing check (`--keep-going` runs the rest), exits 1
when a check failed, prints one timing table of every step (also in
`artifacts/verify/latest-logs/verify-<tier>-timing.txt`) and then a summary of each
check, the failures and the skipped checks (`verify-<tier>-summary.txt`).
`--list` prints a tier's plan without running it; `python3 scripts/test-verify.py`
checks from these plans that each tier contains the one before, that `full` runs
the commands above and that every workflow script runs in its tier or is CI-only.
`scripts/verification_scope.py` is the one map from repository paths to the fast
checks they affect and to the Swift CI scope; implementation modules select their
own checks and those of their dependents in the same port.
`python3 scripts/test-verification-scope.py` requires every tracked file to match a
rule, the map's checks to equal the fast plan, the module dependencies to contain
the Package.swift and C# project references, and pins typical selections.

## Working rules

- Before creating a new Git branch, ask the user unless they explicitly requested
  that branch. Check for and use the user's existing task branch first; do not
  create a separate branch automatically.
- When the user explicitly asks for analysis only, do not modify files.
- Before the first public 1.0 release, implement the current contract directly;
  add compatibility APIs only when the user explicitly requires them.
- Behavior, data formats, concepts and names are shared by all ports; the means behind
  them are each port's own. Language neutrality of behavior and data is complete: every
  port with a Compiler accepts the same sources and emits the same Program, every port
  with a VM runs what another one compiled, and specs, corpus and roundtrips decide. No
  language feature may show in a result, an error code, an order, a byte or a limit.
- Shared architecture is what the ports must have in common to be comparable: the
  register VM model and its opcodes, the compiler phases and their output, the Program
  and wire formats, the validators and the layers. C# is the reference for these and for
  behavior; a deviation there needs a rationale. Everything below is free: each port uses
  the full power of its language where that is measurably faster, smaller or simpler,
  such as `ref`/`in`/`out`, `ref struct`, spans, pooled arrays, struct generics and
  function pointers in C#, or ownership, borrowing, manual buffers and specialization in
  Swift. A port does not give up speed because another language lacks the feature. Unsafe
  code stays internal, keeps every bound check that untrusted input needs, and carries its
  measured benefit in a short comment.
- Optimize for performance first, then for library/binary size. Hot-path code
  duplication is acceptable when it is measurably faster. Size reductions through
  reuse or consolidation are welcome at any time, provided they do not noticeably
  reduce performance (before/after comparison on the affected workloads;
  zero-allocation paths stay at zero). This is an implementation detail per port,
  not an architecture rule. Simplification is a goal of its own: remove code, layers
  and duplicates that no measurement or rule needs.
- Opcode handlers are `Execute<OpCode>` members of `GesVirtualMachine`, callable
  only from dispatch (C# `private` in the partial class; Swift `internal`,
  enforced by the port gate). Trivial opcodes may stay in dispatch. Do not add
  inlining attributes by default; keep one only with a measured benefit and a
  short rationale comment.
- Keep Reflection, Attributes, `System.Type`, delegate-based adapters,
  unordered public dictionary-input adapters, locks, threads, Tasks, and other
  CLR conveniences in `CSharpBridge`. Reflection is slower and breaks under AOT and
  IL2CPP; where the Bridge offers it, prefer generated or explicitly registered code
  beside it.
- Portable Core, API, Runtime, Compiler, and Conformance code must remain
  synchronous and free of filesystem, network, thread, and async dependencies.
- `Try...(..., out ...)` is allowed in C#, also in the public API, where failing is an
  ordinary outcome and an exception would cost; Swift gives an optional for it. The
  throwing form stays where the reason of the failure matters.
- Use `rg` for source and file searches.
- Only the API edge types `GameEventScriptHost`, `GameEventScriptProgram` and
  `GameEventScriptMessage` use the `GameEventScript` prefix: a Program runs in a
  Host and receives Messages. All other library types, public or internal, use
  `Ges`; Bridge types use `GesBridge`. Nested, private/fileprivate, executable
  and test types are exempt. Abbreviations are written as words (`Ges`, `Vm`,
  never `GES`/`VM`).
- Ports provide the same functionality, concepts and structure so a developer
  can move between them easily, while each port follows its language's API
  design guidelines and feels native, because most users work with one port in
  their own language. Idioms may change spelling and mechanics, never the
  primary concepts: every port uses the same edge types and roles (for example a
  Host, not a Runner in one port and a Host in another).
- Corresponding types use identical names in the C# and Swift ports, apart from
  the language-idiomatic mappings in `implementation/PortConventions.md` (for example
  `Exception`/`Error`, `CreateBuilder()`/`makeBuilder()`). C# files are named after
  their main type or summarize their content (partial classes append an aspect,
  e.g. `GesBinaryBuilderOpcodes.cs`); Swift file names are free. CLI and
  Conformance adapter concepts keep the C# names in both ports.
- `python3 scripts/verify-port-names.py` enforces the prefix, abbreviation,
  parity and opcode-handler rules against the ratchet baseline
  `scripts/port-names-baseline.txt`; a new or resolved difference fails until
  the baseline is regenerated with `--update-baseline`. It also checks the
  explicit exports of both TypeScript package indexes against C# type names,
  apart from its rationale-bearing `TYPESCRIPT_ONLY` list. `AHEAD` names the
  module in which one port has more types (Editing: C# has the help for editors);
  files with a type of both ports need full parity. Its controls are
  `python3 scripts/test-port-names.py`; C# CI runs both.
- Preserve unrelated user changes and never revert them without an explicit
  request.

Handwritten C# follows `implementation/csharp/CodeStyle.md` and the root
`.editorconfig`.

Every public C# type and member requires valid XML documentation. Missing or
malformed XML documentation is a build error and must not be hidden with
`#pragma`.

Every authored public Swift declaration requires meaningful `///` documentation,
including enum cases, protocol requirements and bridge extensions. Document
lifetimes, failure behavior and conversion guarantees where relevant. The Swift
symbol-graph API gate rejects missing/empty comments and comments merely inherited
from another module; compiler-synthesized members are exempt.

Licensing follows `LICENSING.md`. Use exactly `Copyright 2026 Stephan Schlöpke`
and `SPDX-License-Identifier: Apache-2.0`, retain third-party notices, and honor
the documented generated, strict-format, and binary exclusions. The C# repository
test checks C#, Markdown, project and workflow headers; `python3 scripts/verify-license-headers.py`
(qualified by `--self-test`) checks Swift, C, Python, GES and web sources, and both CIs run it.

`scripts/clean.sh --dry-run` previews repository build-output cleanup;
`--artifacts-only` limits it to `artifacts`. It retains tracked files, skips
symlinked output directories and never traverses symlinks. Safety tests use
`python3 scripts/test-clean.py` with disposable workspaces.
`scripts/artifacts_layout.py` is the owner list of `artifacts`: every folder a current
script, build, test or workflow writes, its owners, kind and cleanup. A script that
writes a new folder adds it there; `python3 scripts/test-artifacts-layout.py` scans
scripts, workflows, projects and tests for `artifacts/...` paths and fails on unlisted
or ownerless folders (C# CI and `verify.sh full`). `clean.sh --stale [--dry-run]`
removes unlisted items (those changed within 24 h are only listed) and retained
workspaces older than seven days; it never touches `artifacts/design` or release
outputs. `verify.sh full|pr|ci` runs it first, `fast` only warns; every tier ends
with `clean.sh --budget`, a warning above `GES_ARTIFACTS_BUDGET_GB` (default 10).

Successful isolated Swift package, incremental-build and CLI process checks remove
their temporary build trees and overwrite their top-level logs in `latest-logs`
under the respective artifacts directory. Failed/interrupted workspaces remain
for diagnosis; existing workspaces and reusable build caches are not pruned.
Use `scripts/verification_workspace.py` for this lifecycle and verify it with
`python3 scripts/test-verification-workspace.py`.

Generated DLLs, NuGet packages, symbols, reports, and release candidates belong
only below the ignored `artifacts` directory. The release dry run must never
publish.

## Change synchronization

- Observable behavior changes update the implementation, shared Markdown
  Conformance cases, and the owning normative specification together.
- Source-syntax changes additionally update both TextMate grammars under
  `tools/editors`.
- Public API changes additionally update XML documentation,
  `specs/PublicApi.md`, and the approved API snapshot.
- Bytecode or `.gesb` changes additionally update the owning specification,
  validators, canonical and invalid fixtures, Golden bytes, affected GESA
  snapshots, and the VS Code viewer's `gesb-reader.js`.
- New portable behavior belongs in Markdown Conformance. Native C# tests are
  reserved for implementation details, adapters, repository gates, bootstrap
  behavior, and performance/allocation properties that cannot use the portable
  corpus as their sole oracle.
- Conformance assertions use stable phase/code and structured context, never
  English diagnostic text or implementation-only AST/optimizer shapes.
- `python3 scripts/verify-runtime-codes.py` requires every `runtime.*` code literal
  of both Runtimes in the other port and in `specs/Diagnostics.md` (`--self-test`
  qualifies it); C# CI runs both.

## Program, bytecode, and binary

`GameEventScriptProgram` is the immutable reusable Compiler result and the
portable parsed representation of `.gesb` V1. Its complete object graph may
contain only data that round-trips losslessly and language-neutrally through
`.gesb`. It never contains host bindings, registries, delegates, Reflection
objects, runtime caches, AST nodes, VM state, queues, or random state.

Compiler, Reader, Writer, and `Host.Load` share the complete Program validator.
Known Program data is defensively copied and exposed through immutable views or
read-only spans. Host-specific indexes, resolved extensions/types, and other
execution caches belong to `GesLinkedProgram`.

Bytecode instructions use explicit numeric words and payload bits. CLR struct
layout never defines `.gesb` encoding. The binary format is canonical Little
Endian and known V1 sections are uncompressed. Compilation includes
DebugSymbols, SourceMap, and SourceArchive by default; size-sensitive builds
opt out with `GesDebugInfoOptions.None`.

The normative owners are `specs/ProgramModel.md`, `specs/Bytecode.md`,
`specs/BinaryFormat.md`, and `specs/AssemblerFormat.md`.

## Language and compiler

The separate Compiler package depends only on Runtime and Syntax; Runtime depends
only on Syntax, which depends on no GES module. Runtime and CSharpBridge
must never depend on Compiler or Conformance. Shared value semantics, runtime
literal parsing, Program data and codecs remain in Runtime. Source-file I/O
belongs to the CLI or embedding; the portable compiler accepts source text.

- Source types use PascalCase, optionally as `_`-joined segments, for example
  `:Number`, `:Quantity(m)`, `:Unit` and `:Unit_Weapon`. Extension namespaces and functions remain lowercase, for example
  `:math.distance` or `:navigation.core.distance`.
- Quantity units form a closed set with stable UnitIds (specs/Bytecode.md) and
  one central table per port in the Syntax module (C# `GesQuantityUnits`, Swift
  `QuantityUnits.swift`) for symbols, prefixed literal spellings and the
  product/quotient derivation table. Runtime depends on Syntax for this table and
  the text and name rules; Swift Runtime re-exports `GesQuantityUnit` and other
  modules reach Syntax internals through `@_spi(Syntax)`. Lexer, `parse`, constant folding and the VM all read that table; the
  Swift `@GesField` macro mirrors the unit names because it cannot import the
  runtime. Integer division, percentages and points keep derivation-free rules.
- The lexer lives in the Syntax module of both ports and is lossless: each token
  carries `FullStart`/`Start`/`End` offsets, and its leading trivia holds inline
  whitespace, `//` comments and a leading BOM, so the tokens reproduce the source
  exactly. The binder reads numeric token values (C# `GesTokenValues`). `python3
  scripts/test-syntax-roundtrip.py` checks coverage on every corpus source and
  equal token streams of both ports; `test-swift.sh` runs it, C# CI with
  `--port csharp`.
- The parser (`GesSyntaxParser`) also lives in Syntax. It builds the lossless
  syntax tree with error nodes and reports `parse.syntax` and
  `parse.sourceNestingExceeded` diagnostics; every expression is a node with its
  operands as children, which also keeps its nesting depth, diagnostic range and
  literal shape. A declaration or statement with a syntax error
  becomes one error node from its start through the recovery point; a
  nesting-limit stop turns the innermost open statement and the rest of the
  source into one. The parser also records each name token's role and each
  expression node's diagnostic range. `GesSyntaxValidator` checks the rules of
  one source on that tree (spelling, repeated parameters, arguments, fields and
  bindings, shadowing, bare names without a visible binding or module
  declaration as `validate.unresolvedVariable`, system endpoints, removed
  types); `GesAstValidator`, also in Syntax, has the rules that need other sources
  or the imports.
  `--trees` checks token coverage, nesting and identical trees, roles and
  ranges, error nodes included, for every source in both ports; `--mutants N`
  adds seeded broken variants of the corpus sources (`test-swift.sh` uses 3000).
- Everything that finds an error of a script stands in Syntax: `GesSyntaxBinder`, the semantic tree, `GesImportResolver`, `GesAstValidator`,
  `GesImportCheck`, `GesFindings` and `GesSchemaLibrary`. `GesScriptValidator` runs it without a Compiler, `GesProgramBuilder` is a facade over one, and
  lowering takes tree and resolution from the `GesScriptValidation`. Syntax names no value, opcode or bytecode number: the tree has `GesWatchKind` and
  (C#) `GesSeriesKind`, which lowering translates, and constants are `GesConstant`. `GesConstantFolding` and `GesTemporalConstants` evaluate them for
  validation and optimizer alike and must give what the VM gives (`GesConstantAgreementTests`, Swift `ConstantAgreementTests`, on random values). The
  adapters compare `GesScriptValidator` with the builder for every compiled case of the corpus; the stack tests at the nesting limits also run on the
  validator alone (`GesScriptValidatorTests`, Swift `ScriptValidatorTests`).
- The binder reads each node's tokens in parser order, also of a tree with errors: it skips error nodes and puts a `GesErrorStatementNode` (Swift
  `.error`) into a declaration whose blocks may be other ones, so that no rule about its end judges it.
- `GesProgramBuilder.Validate` finds everything that is wrong with a script (specs/Diagnostics.md#compiler-diagnostic-collection): syntax, imports,
  declarations, calls, types, messages, limits of one statement and call cycles (`GesCallGraph`). `Compile(validation)` binds and resolves nothing again;
  lowering reports only limits of the whole Program and inline assembly, and everything else it cannot do is `compile.invariantViolation`, a defect. A
  new error of a source is a `validate.*` in the validator, never a throw in lowering.
- `GesFindings` collects all findings, sorts them into the one order and leaves out what another error may have caused
  (specs/Diagnostics.md#hidden-findings). A new "not found" finding passes its `GesMissing` kind; a rule that needs all statements of a declaration asks
  for the error statement; a value of an unresolved type is `Open` and is judged by no rule. The text of an ending such as the closest name is a closure,
  made in the final order. `python3 scripts/test-hidden-findings.py` breaks valid corpus programs and requires that nothing wrong is reported beside the
  syntax error (`--port csharp --port swift` compares both); run it after each change of a rule, the parser's recovery or a finding.
- The diagnostic types (`GesDiagnostic`, its codes, phases, severity, symbol kinds, `GesSourceLocation`), `GesMessageSignature` and `GesHandleAccess` stand
  in Syntax in both ports; Swift Runtime re-exports them. What of them needs values is an extension member in Runtime.
- Module identifiers are dot-separated lowercase components with optional
  digits.
- `import` (specs/Language.md#imports) names schema declarations of the one set of `WithSchemas`; `GesImportResolver` (Swift `ImportResolver.swift`)
  resolves the `open` list, the standard imports, then the sources into validator tables. Only handle types, the fields of schema
  types and the names of external types reach lowering, handle types in the order of the set, so every route to the same types gives the same bytes. A diagnostic of a script's import never names
  a declaration that is not open: anything it lists goes through `IsVisible`. A case's `schemas`, `imports` and `open` have to reach every consumer of
  the corpus: runner, both adapters, `compare-compiler-output.py` and the C# fixture exporter (`prepare-runtime-fixtures.py`). `compile/imports.md`
  owns the behavior; `GesImportTests` and `ImportTests` own what only the API shows. `GesSchemaSet.FindExternal` and `GesResolvedExternal` (Swift
  `reachedTypes(from:)`, `scriptFields(of:_:)`) give the resolver what an external type reaches and its script fields.
  Handle types, external types and extensions reach a compilation only through imports of its one schema set or the shipped modules (`WithSchemas`,
  `WithImports` or a source's `import`). There is no catalog and no other source of declarations.
  `WithHandleAccess` marks them by name; a mark of a type that is not imported has no effect and must never show in a diagnostic.
  What a failed import could have brought hides the findings about it (`Hidden` of `GesFindings`). An import error that an
  unreadable text of these lists could cause is left out (`unread` in `GesImportResolver`).
- A set of imports (`imports Name { ... }` in a schema, specs/Schemas.md#sets-of-imports) is only a name for texts of the host: `GesImportResolver`
  resolves its entries as standard or open imports, so calls, warnings and bytes see nothing new, and `ResolveSet` locates errors in the schema. A list
  of the host for `open` is final (`_isOpenFinal`, Swift `isOpenFinal`); only without one do the sets decide. A script that names a set learns that it
  is one only where the host uses it or everything is open.
- Every compiler ships the schema modules `ges.geometry` and `ges.host` (specs/Schemas.md#modules-of-ges). Their sources stand in
  `implementation/schemas/library`; the C# test `TheShippedModulesAreCurrent` writes them as constants into both Syntax modules with
  `GES_UPDATE_BUILTIN_SCHEMAS=1`. `GesSchemaLibrary` parses them once, in a static initializer instead of a lock, and only when a name is not found in
  the compilation's set or an import, hint or warning needs them. They are no part of the set and obey `open`. A change of `GesGeometryLibrary` or
  `GesHostLibrary` changes them too: `GesSchemaLibraryTests` (Swift `SchemaLibraryTests`) compare names, fields, constructors, kinds and units.
  `ges.cli` (`implementation/schemas/cli/Cli.gess`) is a module of the CLIs alone: `ToolCliSchema` embeds it in both (written by the C# Tool test
  `TheEmbeddedCliModuleIsCurrent` with the same variable), and the internal `WithHostSchemas` (Swift `@_spi(Tool) withHostSchemas`) gives it to the builder
  as a second set behind that of `WithSchemas`.
- An extension call, `x is :a.b` or `CallExternal` in inline assembly without an imported declaration is the error `validate.undeclaredExtension`
  (specs/Language.md#undeclared-extensions), with or without imports. `GesImportCheck.CallJudge` finds them
  from `GesExchangeNotes`; a new form that calls an extension must note it. The text names the closest declaration, and a
  declaration that is not open reads like none. A malformed or repeated name or label is reported once, not also as undeclared.
- Message checks (specs/Language.md#message-checks): the binder notes every message and handler literal, send and extension call in
  `GesExchangeNotes` while binding; `GesImportCheck` (Swift `ImportCheck.swift`) judges handlers and sends, also beside errors, with the two codes
  `validate.unreachableHandler` and `validate.undeliverableSend`. A followed name is judged at its literal (`Known`, `EndDeclaration`), a name tested by an
  enclosing `if` at the tests that prove its signature (`EnterGuard`, `Proved`; specs/Language.md#guarded-sends); the finding of a guard covers the whole
  test (`Place`), while the SourceMap keeps the range of the name. A new form that builds or sends a message must note its literal, a followed name or an
  unfollowed send (`Unfollowed`), or call `HideMessages`, because a wrong finding is worse than a missing one. Sends use `GesSchemaLabels.Completes`, the
  rule of the lenient read. `by name` of an outbound import (`IsByName`) switches off the check of the labels only.
  They are judged in every program, also without an import. `GesMessageStrictness` (`WithMessageStrictness`, Swift `withMessageStrictness`) only chooses the
  severity; `Off` computes nothing, `Error` also judges handlers beside `parse` and reports each unfollowed send as the warning
  `validate.unfollowedSend`. The level never reaches a byte, a place or an order.
  A name is suggested only when it differs in at most half of the longer name (`GesNameDistance.Closest`). Only the first 100 findings of a compilation may
  look for it (`MaySearch` of the resolver, Swift `maySearch`, also for import errors), because each search compares a name with all others, so findings get
  their texts in report order.
- `constant $name be LITERAL` declares a program-wide compile-time scalar.
  Constants are inlined and do not enter Program segments or runtime state.
- `if let name be expression; condition; let other be expression` short-circuits left to right;
  header and then body share one local scope; else has a separate sibling scope.
  Braced and unbraced bodies have identical scope boundaries; no branch binding escapes.
- `[:fold acc be seed, item => expression]` and `[:reduce acc, item => expression]`
  lower to ordinary iterator loops and an internal accumulator, without new opcodes.
- Both compilers hoist pure, total loop-invariant loads and arithmetic in front of
  single-entry loops between their two cleanup rounds (C# `LoopInvariantHoistingPass`,
  Swift `hoistLoopInvariants`). Keep their positive opcode list, placement and position
  relocation identical; `compile.loop-invariants` snapshots both outputs.
- Local declarations use only `let name be expression`. Conversions belong to
  the expression, for example `let value be input as :Number`.
- Only variable bindings may use a canonical `_number` suffix. Type and message
  names join uppercase-starting segments with single `_`, such as `:Unit_Weapon`
  and `Unit_Fire`; the `_` forms no hierarchy. Other names may contain digits
  without underscores according to their owning grammar.
- Calls are acyclic. Callable overload identity is name plus ordered external
  argument labels, never declared types. Functions and predicates cannot share
  a base name.
- Functions and predicates have `be expression` or a block whose `return` gives the result; both
  ports lower `be e` as `return e`. A return emits one `RandomPop` per `random with` open in its
  routine, because the VM restores no random scope on return; every new early exit must do the same.
  Functions, predicates and record fields have no effects (`validate.functionEffect`, owned by the
  Syntax validator; the Program validator checks the bytecode of these routines and all they reach).
  `return` is a word only at the start of a statement. See `specs/Language.md#return`.
- Exported functions (`export function`, specs/Language.md#exported-functions) are entry points of
  the application; `validate.exportedCall` keeps scripts from calling them.
  `GesFunctionNeedsAnalysis` derives `Needs`, its first cause and the reached imports from the code;
  they are never stored in `.gesb`, so a new opcode that needs a context or host must be added there
  in both ports. `GesFunctionCaller` runs them without a host (specs/HostRuntime.md#function-calls):
  one `GesFunctionMachine` per caller, a `GesContext` whose sends `GesFunctionSends` holds until the
  function completed, and no allocation or Swift argument array per warmed call. What only a host
  knows goes through `RequireHost` in the VM and ends the call instead of reading as missing. The
  suite `api/function-calls.md` (capability `function-calls`, which the TypeScript client omits)
  owns the behavior; `GesFunctionCallerTests` and `FunctionCallerTests` own allocation and print the
  call benchmark.
- A failure (specs/Language.md#failures) is a Nothing with its tag's word in the numeric word; the
  object holds a long tag or the details. `IsNothing` stays true, and equality, order and hashes
  ignore the reason. Lists, Maps, Records and Messages mark a failure inside with a bit beside
  `holdsHandleBit`. An operation that gives Nothing because an operand is Nothing must hand that
  operand on, the first failure from the left (`SetNothing(index, in a, in b)`, Swift
  `setNothing(_:_:_:)`, `handOn`); any other Nothing stays plain. A new opcode or selector follows
  this and gets a case in `runtime/failures.md`. Both VMs recognize the compilers' `LoadNothing` of
  invalid sources (specs/Bytecode.md#failures-of-invalid-sources), so a change of that lowering
  changes `GesVirtualMachineFailures.cs` and `VirtualMachineFailures.swift` too. The cast of a
  declared type keeps a failure whatever the type: `Cast` carries `KeepFailure` (0x20) for Boolean,
  Text, List, Map and Dice, set by `EmitDeclaredCastInto` (Swift `cast(isDeclared:)`); casts written
  with `as` and those of transaction verbs never carry it. States hold
  failures only where the type has the `:Failure` alternative; elsewhere verbs reject them with
  `#failedValue` before every other check. `Failure` is opcode 0xF4.
- GES's own reasons (`#invalidMath`, `#invalidText`, `#invalidCast`,
  specs/Language.md#reasons-of-ges) are set only where the VM writes a register (C#
  `GesVirtualMachineFailures.cs`, Swift `VirtualMachineFailures.swift`: `SetInvalidMath`,
  `SetMathFloat`, `SetInvalidCast`). The static value helpers, native APIs, schemas and computed
  fields keep a plain Nothing. The optimizers never fold an operation whose result is a reason of
  GES. A new operation decides its reason in that spec table and in the
  `reasons-*` cases of `runtime/failures.md`.
- Lexical bindings cannot shadow visible ancestor bindings. Sibling scopes may
  independently reuse a name.
- Values and bindings are immutable. The only script-changeable state is the
  internal stores a Program declares with `handle @X of :R with id ...` or
  `keyed by @Root [with part ...]`, which the host keeps and only a `transaction`
  block changes (`specs/Language.md#internal-stores`). The embedding owns all
  other mutation and persistence, including effects performed by native handlers
  and extensions; no automatic rollback of external effects is promised. See
  `specs/Language.md#state-ownership`.
- `transaction` is a keyword; `handle` and the verbs `set`, `add`, `subtract`,
  `scale`, `raise`, `lower`, `append`, `remove` are contextual (a verb starts a
  statement only when an operand follows on its line). A block stages its verbs,
  reads the pre-block state, cannot send, cancel or nest, and commits all or
  nothing; `let t be transaction { ... }` binds its `@Transaction` log entry.
  `GesSyntaxValidator` owns verb/block placement, `GesAstValidator` paths
  and handle use. Opcodes `0xE4..0xED` and `0xF3` (`TransactionPath`, a verb at a
  place inside a field), the StoreType binding (0x23) and
  `[:argmax]`, `[:argmin]`, `@X[:bytes]`, `@X[:entryBytes]` belong to it; see
  `specs/Language.md#transactions` and `specs/Bytecode.md#transactions`.
- Series are limited to the built-in Fibonacci and factorial sequences. Custom
  native Series bindings are not planned; do not add a registry or callback API
  for them.
- `:Dice[...]` is a deterministic literal of positive Int32 numeric rolls;
  `parse` recognizes the same data form and `as :Text` writes it in descending
  dice order. `:Dice(values)` remains a cast, and `roll dice NdM` draws random.
- Explicit data forms add Number with unit, Range, built-in Series, Handler,
  Message and Record constructors without removing existing literals. `parse`
  recognizes complete input before executing known current-Program Record
  constructors on the normal VM stack; external constructors are never resolved.
- `:Record("Type", fields)` reconstructs immutable data without a constructor.
  Message/value JSON (`ToJson`/`FromJson`, Swift `json()`/`init(json:)`) is an explicit Runtime-only V1 codec; external
  exports become Record snapshots. Local Publish retains direct value delivery.
- `parse strict` shares recognition and limits with `parse` but yields Nothing
  instead of the original Text (ParseLiteral Strict flag `0x40`). The data-only
  API `GesValue.ParseLiteral`/`ParseLiteralStrict` (Swift `init(literal:)`/
  `init?(strictLiteral:)`) never resolves Program Record constructors and throws
  `GesLiteralLimit...` on limits instead of exhausting a handler.
- GES documents (`.gesd`, specs/Documents.md) use the literal syntax of `parse`
  with comments, line-break separators, duplicate-key errors and `document.*` error
  codes with line/column. The Syntax module's `GesDocumentReader` reads them into
  a node tree and reports reading errors; Runtime builds the values and keeps
  construction errors and the Range total (specs/Syntax.md#documents). The number
  grammar (`GesNumberLiteral`) and form parameters (`GesLiteralForms`) live in
  Syntax and serve `parse` too, whose parser has no document mode. `GesDocument` holds a Map or Record root and an
  optional schema reference; schemas are references only. Reading is normative
  per port; printed layout is not, only the print/read roundtrip.
  `python3 scripts/test-document-roundtrip.py` exchanges printed documents
  between C# and Swift; `test-swift.sh` runs it.
- A document is read and checked twice where all its errors are asked for (specs/Documents.md#all-errors): the ordinary pass ends at the first error and
  knows nothing of the other; only when it fails, `ValidateDocument`, `GesDocument.Validate` and `GesStore.Read` run the collecting one. So a sound document
  pays nothing, and a new check must give the same verdict in both.
  - **Reading.** `GesDocumentReader.ReadAll`/`ReadStoreAll` (`GesDocumentReaderRecovery.cs`, Swift `DocumentRecovery.swift`) matches all brackets first, goes on with
    `Recover` and `RecoverPart`, leaves error nodes, and marks containers that may lack something as `Broken`. A new container has to call `Recover` at its failed entries and
    `Contained` at its end. Text with brackets that do not match gives one error, or two if the first is one of a value.
  - **Check.** `GesSchemaDocumentErrors.cs` (Swift `SchemaDocumentErrors.swift`) holds what only the collecting check needs. A check of one part passes its failure to `Past` (Swift `part`),
    which notes it, marks the value unknown and goes on; `_findings` is null in the ordinary pass. A new rule asks `IsUnknown` before it judges a value, `IsBroken` before it
    misses something and `IsOpen` before it depends on another field. A new kind of alternative says in `Takes` which form it takes.
  - **Identity.** C# keeps sets of nodes, Swift sets of their start offsets, because its nodes are enums. Values that a form constructs share its start, so a Swift form is noted with
    `construct`, and nothing below it is marked alone.
  - **Speed.** The collections of the reader exist twice (`ReadAllOf`, Swift `allOfList`/`allOfMap`) and an unsure answer of a union is a class of its own, because shared code or a
    field more cost the ordinary pass 3 to 5 % or memory.
  - **Stores.** `GesStore` repeats the read with `Reading(behind:)`; what hides unknown references is `IsIncomplete` of a type. At most 100 errors per file, `document.moreErrors` counts the rest.
  - **Tests.** A corpus case with `error` has this error and no other; `errors` is the complete list with ranges (`api/document-errors.md`). After a change of the reader, the recovery or the check run
    `python3 scripts/test-hidden-findings.py --documents --port csharp --port swift --breaks 60000` and the same with `--mutants 60000`; `test-swift.sh` and C# CI run both with smaller numbers.
- `[:split on separator]` returns Nothing for empty pieces; whitespace mode
  collapses the specified Unicode White_Space set. No CSV interpretation.
- Integral Int64-representable Range components normalize to exact integer
  ranges, including floating API inputs. Ranges and built-in Series remain lazy.
- Vector/Point text uses `:Vector(x: ..., y: ..., z: ...)` and `:Point(...)`.
  `parse` recognizes numeric positional components or a labeled run without gaps
  with matching units and preserves kind, binary64 components, and unit on
  roundtrip. Source uses the same run rule, rejects the literals `true` and `false`
  as components and alone may lift a Vector or Point in positional form.

The Syntax module's tokens, tree, roles, fragments and validation split are
owned by `specs/Syntax.md`. The complete language contract is `specs/Language.md`; text and number details
are owned by `specs/Semantics/Text.md` and `specs/Semantics/Numbers.md`.

## Schemas

`.gess` files (specs/Schemas.md) describe data formats. The Syntax module reads their declarations, highlights them and links a set: its `Api/Schema`
folder checks the rules, resolves references, binds parameters and computes the canonical form and FNV-1a 64 hash (`GesSchemaSet`, `GesSchemaBinder`,
`GesHandleType`, `GesNetwork`, `GesIdForm`, the check of computed fields). The `Api/Schema` folder of Runtime holds the allocation-free `GesSchemaWriter`
and `GesSchemaReader`, delta, dump, trim, the document check, the evaluation of computed fields and the registry checks. What of a linked type needs a value or
a registry is an extension member there (C# `GesHandleTypeValues`, `GesSchemaDocuments`, `GesRegistryChecks`; Swift extensions). A result that Runtime
keeps on a linked object stands in an untyped slot of it, filled atomically (C# `Volatile` on `object?`, Swift `GesCacheSlot`), because Syntax cannot
name its type and hosts on other threads share the set. `GesSchema` is the
immutable description of one declaration with its fields; binding turns it into the flat layout of `GesBoundSchema`. Apart from `GesSchemaValues`, which converts
Records and Messages and builds the value of each record default once, on first use (C# `RecordDefault`, Swift `map` of `GesResolvedRecord`), neither
folder uses `GesValue` or the VM, which a repository test enforces for both ports;
the form of an id of several values (`GesIdForm`, specs/Schemas.md#ids-of-several-values) checks texts in Syntax without a value, while its conversion of
values stands in Runtime (C# `GesIdFormValues.cs`, Swift `IdFormValues.swift`);
the document check leaves the construction of explicit forms to Runtime's document reading.

The document check (C# `GesSchemaDocumentCheck`) returns success or failure in C# and throws nothing for a valid document; a failure keeps
its place and the parts of its text (`FailureDetail`), which are written only when it is reported. Swift throws. `GesUnionChoices` holds the
alternatives a check chose as a tree of places; the check, `DocumentShapes` and `GesStateNormalizer` (Runtime/Vm) share it, and a path is
written only for an error. `GesDocumentReadCostTests` bounds exceptions and bytes of valid documents.

All errors of a schema set are reported at once (specs/Schemas.md#source-errors), in `GesSchemaException.Diagnostics` and `GesSchemaSet.Validate` (Swift `GesSchemaError.diagnostics`,
`validate(sources:)`), in the phase `Schema`; the other members of the exception describe the first. Loading has three steps: read all sources, link them and collect findings in
`GesSchemaFindings`, and only without a finding compute canonical forms, hashes and the public objects. So no check of a source may stand in the third step or read what it makes.

- **Reading.** `GesSchemaReaderRecovery.cs` (Swift `SchemaReaderRecovery.swift`) goes on behind an error: `NextEntry` in a list, `NextDeclaration` outside. A new list needs an `EntryKind` and adds an entry only
  behind `EndEntry`; a new kind of declaration has to be known to `AtDeclaration` and its keyword to `AddSchemaKeyword` of `GesHiddenNames`. The C# reader and the parser of imports throw nothing, because an
  exception costs about 50 µs on .NET 8: `Fail` keeps the first error of an entry and moves to the end of the text, so loops test `_failed`. Swift throws.
- **Rules.** Each part of specs/Schemas.md#parts-of-a-declaration is a call of `Check` (Swift `check`) that catches its error. A new rule stands in the part it judges, a new part also in that table. A part that
  needs a broken one throws `GesSchemaException.Hidden()` (Swift `GesSchemaHidden`) and reports nothing. "Not declared" goes through `Missing`, "no such field" through `MissingField`, which know what broken text may
  declare; a rule about a whole declaration asks for `IsIncomplete` first. A check that catches an error puts back what it had set.
- **Sets of imports.** What they name is checked only by `CheckImportSets` on a loaded set; the overload with host schemas is for the CLIs, which add `ges.cli`.
- **Tests.** A corpus case with `error` has this error and no other; `errors` and `importSetIssues` are complete lists with ranges. After a change of a rule, the recovery or a finding run
  `python3 scripts/test-hidden-findings.py --schemas --port csharp --port swift --breaks 60000`, which breaks each set at one place and requires nothing wrong beside the syntax error, and the same script with
  `--mutants 30000` in place of `--schemas --breaks 60000`, which compares both ports after up to four changes. `test-swift.sh` runs both with smaller numbers.

`external :Name as { fields, constructor (...) }` (specs/Schemas.md#external-types; `GesSchemaExternals.cs`, Swift `SchemaExternals.swift`)
describes types of the application. Like an `extension` block it enters no canonical form, hash, layout or generated code, and `Host.Load` does not
read it. `external`, `constructor` and `unit` are contextual words. An external type stands only in these two kinds of blocks: a new place that names
a type must call `RefuseExternal` (Swift `refuseExternal`). Only there `unit` is a unit and unions tell spatial types apart by unit. Only GES's own
sources may declare `:Box`, `:Poly` and `:Disc`. `GesSchemaSet.CheckExternalTypes` (specs/PublicApi.md#registry-check, capability
`external-declarations`, which the TypeScript client omits) compares them with a registry; one that wraps another passes on `Types` (Swift `types`),
null when the other cannot list.
`GesImportSyntax.Parse` also reads the entries of an `imports` block, with places in the schema, so an entry and a text of the host have one grammar;
the schema reader (`ReadImports`, `ImportEnd`) only finds where an entry ends. `imports` and `open` are contextual words. A set of imports enters no
canonical form, hash, layout or generated code; its cycles are found at load, its unknown names only when a compilation uses it.
`open schema` and `extend schema :Name with { ... }` (specs/Schemas.md#added-fields): a resolved declaration has `Declared`, `Added` and
`Fields` (both). Names in schema sources, canonical forms and hashes use `Declared`; values, documents and scripts use `Fields`;
`ExtensionHash` covers the added ones. `GesSchemaBinder.RefuseAddedFields` is the only place that refuses a schema with them, `RefuseAdded` a
value. `ReachesOpen` keeps all other paths free of the work. Generated models hold added fields in `AddedFields`/`addedFields`; code of
schemas that are not open must stay unchanged.
Unity receives it as a precompiled assembly, so it stays within the `netstandard2.1` API: no
`BitOperations`, `Unsafe`, `UInt128` or runtime code generation, and the hot path has no
`init` setters, Reflection or `unsafe` in its API. Quantization formulas use no addition next to a
multiplication, so that no compiler can fuse them. Bytes stay byte-identical between the ports;
`python3 scripts/test-schema-roundtrip.py` compares real bytes, hashes and fuzzed decoding
against an independent oracle, and `test-swift.sh` runs it. `GesSchemaDelta` converts between full records and deltas on bytes, comparing wire
values; a baseline is the last full record the other side holds, and writer and reader only lend it their bit access.
Writer and reader build on the public `GesBitWriter`, `GesBitReader` and `GesWireRules`, which generated
schema code calls with constants. The separate Generator package (C# `GameEventScript.Generator`, Swift
`GameEventScriptGenerator`) depends only on Syntax and Runtime, which it reads through `InternalsVisibleTo`
and `@_spi(Syntax)`, the SPI of everything other modules need of the linked set; Runtime and Compiler never depend on it, so games never ship it. It is a public
NuGet package and SwiftPM product for build integrations (specs/PublicApi.md#schema-code-generation). It computes the
language-neutral generation layout (specs/Schemas.md#generation-layout) behind `ges schema layout`, and both
ports hold the C# and the Swift emitter behind `ges schema generate`, so every CLI writes every language.
`python3 scripts/compare-schema-generation.py` requires identical layouts and generated code from both CLIs for
every corpus schema, and `python3 scripts/test-generated-schemas.py` compiles the generated code of the corpus
schemas as C# 9 and Swift 6 with warnings as errors and checks the corpus bytes, codes and paths; `--self-test`
qualifies each, and `test-swift.sh` runs them. It and `schema_generated_parties.py` regenerate every source each run
and build in a reusable cache beside it (`artifacts/generated-schemas-build`, `<work>-build`) that receives only the
generated files whose bytes changed (`verification_workspace.sync_build_inputs`). Checked-in goldens of
`conformance/fixtures/SchemaGeneration/fleet.gess` (C# `Generator/tests/Generated`, Swift Conformance tests) feed
both allocation gates; the C# test and `compare-schema-generation.py` require them current. Generated Swift classes
mark stored properties `@exclusivity(unchecked)` unless `--checked-exclusivity`; `scripts/schema_generated_parties.py`
generates with the checks for the roundtrip, so overlapping accesses in generated code trap there. `--out-dir` writes split output
(one file per declaration or per source, a shared `_<Namespace>` file and the manifest `.ges-generated.json`, specs/Schemas.md#split-output);
the Generator only returns the files (`GenerateFiles`, `GenerateModelFiles`), while the CLI owns the directory, its cleanup and
`--check`. `compare-schema-generation.py` compares and `test-generated-schemas.py` compiles the split role fixture. Computed fields
(`computed by`, specs/Schemas.md#computed-fields) follow the VM exactly: C# `GesSchemaComputed` and Swift `SchemaComputed.swift`
evaluate them in the value path. Binding marks which reads `has value` guards and rejects a required field that may be absent
(`schema.computedMayBeAbsent`). The generators analyze each field's ranges (`GesComputedEmitterStatic`, Swift
`ComputedEmitterStatic.swift`) and emit plain binary64/Boolean code where the bits provably match, else the dynamic form over the
helper library `GesComputedLibrary` (templates identical in both ports); the goldens of `computed.gess` pin both forms, the
harness of `test-generated-schemas.py` checks the generated properties, and `scripts/test-computed-fields.py` runs every corpus
record with computed fields as a script record on both VMs.
`compare-schema-generation.py` also ratchets a digest of every output against `scripts/schema-generation-baseline.txt`
(`--update-baseline` after a deliberate change), so a change of existing generated code is visible. A recursive List
(`:List(:Self) max n depth d`, specs/Schemas.md#recursion) unrolls per level at binding; only the recursive schema's
generated methods take a level and order its deeper paths last, and every schema without one must generate unchanged
code. `conformance/fixtures/SchemaGeneration/tree.gess` has checked-in goldens (`TreeWire`, `TreeModel`) and native tests
in both ports. `:Box` binds as two Point corners, `:Poly` as a List of Points and `:Disc` as a centre Point and a radius
(specs/Schemas.md#geometry); generated wire code holds `GesBox`, `GesDisc` and a Poly's reusable Points with a `GesPoly`
view, models `GesBox`, `GesPoly` and `GesDisc`, and
`conformance/fixtures/SchemaGeneration/geometry.gess` has goldens (`GeometryWire`, `GeometryModel`) and native tests in both
ports.

`:Failure`, `:Failure(#a, #b)` and `:Failure(#a, #b) with :Details` (specs/Schemas.md#failures) are alternatives of a
union only; the closed form is a tag node, with details a group of tag and optional record, the open form has no
encoding. `ReachesFailure` of a declaration keeps every other path free of the work. Without the alternative a failure
is a plain nothing (`WithoutFailures`, `GesSchemaValues.KeptFailures`). Code that asks whether a state changed compares
with `EqualsWithReasons`, never with `=`: revisions, deltas, change bases, content hashes, kept texts and
`GesStatePlan`. Generated models hold the tag enum or `GesModelFailure`; `failures.gess` has goldens and native tests in
all three languages.

`GesSchemaValues.CheckMessage` (`GesSchemaMessageCheck`, Swift `SchemaMessageCheck.swift`; specs/Schemas.md#message-check) walks the
resolved types, not a bound layout. A first pass allocates nothing and stops at the first misfit; only then a second one collects up to
100 issues. Its first issue must be exactly the error with which encoding refuses the completed message, so a change to the encoder's
order, codes or paths, or a new type kind, changes the check too; `GesSchemaMessageCheckTests` (Swift `SchemaMessageCheckTests`) compare
both on random messages. `Detail` never holds a value of the message and is equal in both ports. Capability `message-check`, which the
TypeScript client omits.

Connections send topic states from the `GesNetworkStateShare` of their server end (Swift `StateShare.swift`): a state is immutable, found
again by its bytes and holds its deltas per base, so each is encoded once; a connection without a server end has a share that keeps nothing.
How many states a route keeps follows the end's client count (`Fit`, Swift `fit`), one for a single client. Holds are counted by hand in
both ports: every field that keeps a state takes it with `Put`/`Hold` and lets it go with `Drop`/`Release`, and a closed session releases
all. Debug builds assert that no pooled state is used. Nothing per client may enter a state or delta; the mode byte stays in the message.
`GesNetworkTopicSharingTests` (Swift `NetworkTopicSharingTests`, in Conformance) compare the packets with checked-in digests, which change
only with the wire format.

`trim text from client` of a network and `untrimmed` of a Text (specs/Network.md#trimmed-text, specs/Schemas.md#untrimmed-text) are
contextual words in hashes and layouts only; they change no encoding. White space is the one list of specs/Semantics/Text.md#white-space
(C# `GesDataConstruction.IsWhitespace`, Swift `GesTextSplit.whitespace`, TypeScript in `encode.ts`), never a platform's trim.
The server's connection trims client messages after the protocol is done with their bytes (`AddMessage`, `TrimTransfer`) and change
operands when it reads them, over `GesSchemaTrim` for bytes and `GesChangeTrim` for values: a scan without allocation or exceptions looks for white
space, and only a hit is written again by validated copies; an invalid payload stays unchanged. The scan skips nodes by the binder's
`Trimmed` marks, so a new node kind has to set them.

`module engine.damage` as the first declaration of a `.gess` source (specs/Schemas.md#schema-modules) says where its declarations come from and is no
namespace: it enters no canonical form, hash, layout or generated type, only the text a generated schema set embeds. `Module` of schemas, handle
types, networks and extension declarations is public; the internal `GesSchemaSet.TypeModule` (Swift `typeModule(of:)`) also answers for tag sets and
named types. Names follow the script's `module`, so no segment is a GES keyword; `ges` and everything below it is reserved. A new kind of declaration
has to name its module too.

Names that begin with `Ges` and an uppercase letter belong to GES's own schemas (`schema.reservedName` elsewhere,
specs/Schemas.md#reserved-names); only the internal C# `GesSchemaSet.ParseBuiltin` and Swift `@_spi(Builtin)
init(builtinSources:)` read such sets, and the generators reject only the runtime names of their explicit list, which
`TheRuntimeNamesCoverTheCheckedInGeneratedCode` in both Generator test projects keeps complete. The build schema
(specs/Build.md) lives in `implementation/schemas/build/GesBuild.gess`; both CLIs embed its generated models under
`Generated/Build` and resolve built-in schemas through `ToolBuiltinSchemas` (`--schema` first, then the providers) in `document check`,
`document format` and `:show`; `ges schema builtin` lists or prints them.
The Tool tests `TheEmbeddedBuildModelsAreCurrent` require them current and regenerate them with
`GES_UPDATE_BUILTIN_SCHEMAS=1`; `compare-schema-generation.py` checks both CLIs.

## Host and runtime

`GameEventScriptHost` is the autonomous serial execution unit. It may contain
only native handlers or any number of additively loaded Programs.

- Build creates a loading host. Register all initial Programs and native handlers,
  then call Start. Start runs initializations in Load order without ordinary
  message dispatch; the host becomes IsReady only if the complete group succeeds.
- Load on a ready host queues per-instance initialization in the normal FIFO.
  Instance.StartResult is absent while pending and retained after completion/failure.
  Failed init removes registrations, cancels captured deliveries to that instance,
  and discards its staged outputs. Other recipients and the ready host continue.
- Init emits retain enqueue order and wait for success; outbound publication waits for initial-group
  or later-instance success. PublishResult.OutboundDeferred reports staging.
  Ordinary Detach keeps its captured-snapshot semantics. See specs/HostRuntime.md.
- Call-based link errors (a missing extension, a missing or mismatched external
  type constructor) name the call and yield one diagnostic per call site,
  located through the SourceMap and SourceArchive
  (`GesDynamicLinkException.Diagnostics`, Swift
  `GesDynamicLinkError.diagnostics`); without a SourceMap one unlocated
  diagnostic remains. See specs/Diagnostics.md#link-call-sites.
- Native `Subscribe` returns an idempotently detachable
  `GesSubscription`.
- Instance and subscription handles use stable host-local registration IDs and
  store no detach/unsubscribe closures.
- Each host owns one `GesContext`, one logical-message ring queue,
  one random generator, and at most one lazily created reusable `GesVirtualMachine`.
- `GesVirtualMachine` owns the resumable execution state and executes it through
  its `Begin`/`RunSlice` methods. Program-specific dynamic links live in
  `GesLinkedProgram`.
- One logical message and all captured handlers complete before the next
  message. Script handlers may pause across frames; native handlers are atomic.
- `Receive` and `Emit` enqueue locally. `Publish` enqueues locally and then calls
  one optional synchronous `IGesPublishSink`.
- Result-bearing sends use EmitInstant/EmitAfter/PublishInstant/PublishAfter with
  WithTags/Indirect flags; the original eight statement opcodes retain their encoding.
  Time quantities round upward to whole microseconds against an injectable monotonic clock.
  Future-only work returns Waiting; portable pumps never sleep. Delayed publications
  reach the sink only when due. Equal deadlines preserve enqueue order.
- Subscription snapshots are captured when a message is enqueued. Lifecycle
  changes affect subsequently enqueued messages. A delayed emit without
  recipients is not scheduled; it behaves like the instant emit.
- Every queued or processed send carries a host-local send ID in its pending
  queue entry, never in the immutable Message. Observer callbacks report it from
  emit, publish or `MessageScheduled` to each dispatch or `MessageDiscarded`;
  0 means no ID. Every observer callback has an empty default in both ports.
  See specs/HostRuntime.md#send-ids.
- Dispatch order is descending priority followed by registration order.
- Core is threadless and unsynchronized. A host is serial but not thread-affine:
  one caller at a time is required, while a paused handler may resume on another
  thread after an embedding-provided happens-before handoff.
- Internal stores live in the host, shared by name between its Programs; a
  differing redeclaration or a resolver of the same name is
  `link.mismatchedStoreType`, and a failed Load forgets the stores it
  created. A commit checks the record rules and the logical-byte limit
  (`WithStorageLimit`, `StorageLimit`) and rejects the whole block with a
  `GesTransactionReason`; the bounded transaction log (`MaxTransactionLog`)
  backs `@Transaction`. Internal handles never leave the host
  (`runtime.internalHandleOutbound`). `Reset(keepStorage)` chooses whether
  stores survive. See `specs/HostRuntime.md#storage`.
- A handler never pauses inside a `transaction` block (`specs/HostRuntime.md#frames-and-transaction-blocks`): when a slice ends
  with a block open, the host runs further slices with the rest of the handler's limit (`EndNextSliceWithBlock`), which end with
  the block (`EndBlock`) through the budget's `Interrupted`. The VM loop has no test for it; keep it that way, a check in the loop
  cost C# compute about 2 %. `ExecutedOpcodes` includes the overrun and nothing is carried over. An open block between frames
  remains only after an observer exception.
- Calls of exported functions through a host (`GameEventScriptHostCalls.cs`, Swift `HostCalls.swift`) run on a machine of their
  own and are one transaction: `GesStorageCalls.cs`/`StorageCalls.swift` keep the rows of accepted blocks staged with a savepoint
  per block, and `GameEventScriptHostHolding.cs`/`HostHolding.swift` hold sends, timers, subscriptions and requests until the
  commit. A new effect of scripts must be held there and answer as if it had been done. Whatever calls the application outside a
  pump counts in `_operationDepth`, so that a call is refused. A handler's block pays only the `InCall` checks. See
  `specs/HostRuntime.md#function-calls-of-a-host`.
- `GesStatePlan` (C# `GesStatePlan.cs`, Swift `StatePlan.swift`) is a handle type's state schema as flat tables: one walk checks and
  normalizes a state, keeps parts already in normal form and takes over what the entry's state before the change shares. It must give
  exactly what `FullyChecked` gives (`GesSchemaValueCheck`, `DocumentShapes`, `NormalizeState`), which stays the authority for every state
  that does not fit; `ThePlanAgreesWithTheFullCheck` in both ports compares them on random states. Only the host's own storage passes an
  earlier state, because a source's model answers are not checked. A pending row caches its slot, whether it writes, its Record and state;
  whatever changes a row calls `Touch` first.
- A commit writer (`WithCommitWriter`) hears each transaction of the host's own `WithHandleStorage` types at the end of `GesStorage.Commit`:
  every check stands before the call, and everything a commit moves (key, log, entries, revisions, listeners) after it. Its calls and
  a native source's `Commit` run between `BeginStorageCallback` and `EndStorageCallback`. `commit.PrintStores` and the host's
  `PrintStores` share one path. `PrintStoresUtf8` of a commit (Swift `printStoresUtf8`) takes the same path and gives exactly the
  UTF-8 bytes of that text; limits count scalars, never bytes. C# keeps entry texts in the form of the last call (`GesEntryText`
  holds a String or a `byte[]`, part of the store's key beside format and level), Swift shares its Strings. Kept arrays never leave
  the host. See `specs/HostRuntime.md#commit-writer`.
- A host's `StoreDocumentLimits` (`GesDocumentLimits`) bound what it loads and prints; no print of a host or commit returns a text over
  them. `Finish(limits)` of the store writer lets a text through by cheap upper bounds (scalars, items, value nesting 30) and otherwise
  asks the reader, so the count exists once. A new item kind of `GesDocumentReader` or a new printed form must keep the bounds;
  `GesStoreDocumentLimitTests` (Swift `StoreDocumentLimitTests`) compare them with the reader on random stores. Only `WriteCommit` turns
  a document limit error that leaves a commit writer, as a refused print throws it, into `#documentLimit`; a native source's `Commit`
  stays `#sourceFailed`. `GesDocumentLimits.Measure` (Swift `measure`) counts a text exactly by letting `GesDocumentReader.CountItems`
  read it; the bound of the print check is never shown to users. The CLIs read store files and state documents with
  `GesDocumentLimits.Stores`; `document check` keeps `Default` for every other document (`specs/Documents.md#limits`).
  See `specs/HostRuntime.md#store-document-limits`.
- A commit print keeps each entry's text in its store (`GesEntryText`); whatever changes what an entry prints must go through the
  store's `Write`. Debug builds print kept texts again (`GesKeptTextTests`, Swift `KeptTextTests`).
- A `GesChangeBase` made by `Of` remembers type, path and state object; the check of the host's own storage only ever accepts by that
  identity, and a miss is encoded and compared. Swift remembers only objects marked `isStored`, the mark of `InternalStore.markState`.
  `InternalStore.markState` gives the mark to the states the host hands out, but not to a script's own reads, whose bases are
  therefore encoded and compared.
  Types with free data are excluded. `GesChangeBaseOriginTests` (Swift `ChangeBaseOriginTests`) compare with bases rebuilt from
  their bytes.
- Entries of attached types and of `keyed by` types with `on remove cascade`/`restrict` are tied to their root where the host's own
  storage keeps both (`GesStorage.LinkRoot`, `RootStore`/`Dependents`): checked and cascaded at the end of a commit, never by a load;
  the clause is owner policy outside every hash. See `specs/HostRuntime.md#entries-and-their-root`.
- `GesLeases` keeps the leases of one lease type (`leases @Root`) for its owner, without host or network: sessions, requests,
  deadlines on an injected clock, the application's `IGesLeasePolicy`, readers through a resolver and store listeners, and the check
  behind `#leased`. Every member applies due deadlines first; the policy and listeners may call back with everything but a request.
  See `specs/HostRuntime.md#leases`; the native tests of both ports compare it with the same random model. Connections enforce them
  (`GesNetworkConnectionLeases.cs`, Swift `ConnectionLeases.swift`; `specs/Network.md#leases`): a `GesNetworkLeaseFeed` per end or lone
  connection is the store's source and listener, and holds changes back while a connection resolves. The client's `GesLeaseView`
  stands in Network (Swift `LeaseView.swift`; TypeScript in its own entry point `@gameeventscript/network/lease`, outside the size gates).
  A host with `WithLeases` (`GameEventScriptHostLeases.cs`, Swift `HostLeases.swift`) reads them without advancing, ends due ones at
  frame starts and message boundaries only, queues their changes as reports and checks each request between route and validators.
- Optional C# synchronization and automatic pumping live in
  `CSharpBridge/src/GesBridgeHostRunner.cs`.

Hot-path VM mutation goes through `GesVirtualMachine.Set...` methods. Read-only register
borrows are accepted. Never hold a mutable destination reference across an
operation that may grow or replace register storage.

The normative host state machine and limits are defined in
`specs/HostRuntime.md`; deterministic ordering and equality are defined in
`specs/Semantics/Determinism.md`.

## Randomness

Each host creates and exclusively owns its random generator from an optional
seed or copied start sequence. Mutable generators are never shared between
hosts. Sequence exhaustion continues with the host's private PRNG.

Random scopes and boundary markers belong to the host generator. Native,
extension, and script-handler boundaries restore leaked or faulted scopes.
`MaxRandomScopeDepth` allows exactly that many regular scopes plus one internal
overpush gate, without exception-based normal control flow.

A statically unknown `random with` seed requires an explicit `as :Number`
conversion. An invalid runtime seed executes against a copied state whose
consumption cannot advance the restored parent stream.

## Messages, extensions, and external types

Message arguments are ordered `GesMessageArgument` values. Argument
order and labels define the signature. Core has no tuple or dictionary message factory;
C# conveniences live in `CSharpBridge`, and dictionary binding requires a known
signature.

`initialization` and `undeliverable` are entry points only the host uses: handlers and
signatures may name them, but no Message can be constructed with those names and the
Program validator rejects outbound bindings and message shapes with them, so sending
needs no check.
Lowercase names in source are variables or calls of functions and predicates.
A tag carries a word (C# `GesNameWord`, Swift `NameWord.swift`): up to ten characters packed into 60 bits, whose integer order is
that of the texts, a longer name a hash with the top bit set, whose equality the texts confirm. Both ports compute the same words
(the vectors in `GesTagNameTests` and `TagNameTests`), no specification mentions them, and nothing may let one reach bytes, text,
order or a result. Swift Tag values with a packed word hold no object. `GesTagName` is the public form, without the word.
Reads by name of a Map or a Record that holds its fields remember per instruction where they found their last key (`KeyPlace`,
Swift `keyPlaces`, of `GesLinkedProgram`): a position, never a map or key array, which each map confirms with its own key there
(`GesValueMap.IndexOfKey`). Maps of one literal share a `GesMapKeys` with the words of their keys when all are packed names, which
Tags and constant names search instead of the texts. Neither shows in a result (`GesNamedReadTests`, Swift `NamedReadTests`). The
Swift host finds handlers and `wants` answers in its own table by name (`GesHandlerTable`), because a Dictionary's SipHash costs a
name more than the rest of the lookup; C# keeps its dictionaries, where one group per name measured no gain.
`GesMessageTags` holds delivery tags checked once; `WithTags(GesMessageTags)`, `WithLeadingArgument` and
`GesMessageSignature.CreateMessage(values, tags)` (Swift `makeMessage(_:tags:)`) derive messages without checking
again what is already checked, and give exactly the ordinary message (specs/PublicApi.md#message-derivation;
`conformance/suites/api/message-derivation.md`, capability `message-derivation`, which the TypeScript client omits).

Portable native handlers implement `IGesNativeMessageHandler`.
Extension namespaces have one or more dotted segments: a call takes the longest dotted path, whose last segment is the function, and an import
stores that path as one text. Only `GesExtensionReference.FromImport` (Swift `fromImport`) splits it, at the last dot; `host`, `geometry`
and every namespace below them belong to GES (`GesReferenceNames` in Syntax, which `GesHostLibrary.Owns` and `GesGeometryLibrary.Owns`, Swift `owns`, ask). `extension` blocks of schemas (specs/Schemas.md#extensions; `GesSchemaExtensions.cs`,
Swift `SchemaExtensions.swift`) declare functions and predicates. `extension`, `function` and `predicate` are contextual words there. A block enters
no canonical form, hash, layout or generated code; the generators skip it. The compiler accepts only calls of imported declarations, but checks no
argument types; `Host.Load` does not read declarations. An embedding's tests compare them with its registry through `GesSchemaSet.CheckExtensions`
(specs/PublicApi.md#registry-check, capability `extension-check`, which the TypeScript client omits). A registry that wraps another one must
implement `References` (Swift `references`) for both, null when the other cannot list; without it the check finds missing functions only.
Extensions receive the host's `GesContext`. The compiler knows external types
from `external` declarations of schemas, a host from its registry of `GesExternalTypeDefinition`s; values are portable
`IGesExternalValue` instances. CLR objects and Reflection-backed
implementations remain in `CSharpBridge`.
The runtime keeps no external field values, because they may change between handlers: a
field read runs one getter, materializing runs all of them, and `AsMap` runs none.
An external value never passes `as`, `is` or a parameter hint of a Record type the Program
knows (script record, internal store record, schema type of its handle types).

Lazy Records (`GesValue.GesRecord(IGesRecordSource)`, Swift `GesValue.record(_:)`) wrap an
immutable source snapshot behind a shared `GesRecordShape` and are otherwise ordinary Records
(specs/PublicApi.md#lazy-records). A script member read uses the field index that
`GesLinkedProgram` caches per string constant and shape, without bytecode changes; a
whole-record use builds and keeps the full map, and when a script handler builds it the host's
budget charges one step per declared field through the VM loop's single per-instruction check
(C# `Interrupted`, Swift `interrupted`; specs/HostRuntime.md#lazy-records). Handle scans read
only Handle and Nested fields.

A lazy Record a model answer gives stays lazy as a handle state: the VM targets it at its host's budget when it enters the
invocation cache, reads constant handle members by the same index cache, and suspends charging
(`SuspendCharges`/`suspendCharges`) around the host's own checks, hashes and projections. Unfiltered projections of a lazy
state are lazy Records over it (`GesProjectedRecordPlan`, Swift `ProjectedRecord.swift`), planned per host in the VM's
`GesProjectedRecordPlans`, which its resolve calls carry, because schema declarations are shared between hosts on other
threads. Scripted conformance resolvers answer `model` literals as lazy Records (`runtime/lazy-handle-states.md`).

Generated models give their values as lazy Records (specs/Schemas.md#lazy-model-values): every model schema of a `--values`
generation has a `<Schema>__Source` snapshot, `ToGesValue()`/`toGesValue()` calls the values code's `LazyValue`/`lazyValue`,
which evaluates computed fields once and gives the eager `Value(record, false)` when a computed field or a kept `:Nothing`
entry gives nothing (`GesModelPlanner.ChecksLazy`); nested records and `ToStoredValue()` stay eager. Both generator ports emit
it for both languages; `GesLazyModelValueTests`/`GeneratedLazyModelValueTests` compare lazy with eager.

Message models and sets with parameters adopt `IGesMessageModel` (Swift `GesMessageModel`) under their declared name, schema
models with values `IGesModel`/`GesModel` (specs/Schemas.md#generic-code-over-models). Generic C# takes the generated static
`ModelReader` (`GesMessageModelReader<T>`, `GesModelReader<T>`), since static interface members need .NET 7; Swift requires the
initializers. `GesModelReaderTests`/`GeneratedModelProtocolTests` run generic code over every checked-in message model.
Generated Swift tag enums and model set `Member` enums hash their `ordinal`, not their text, and adopt `GesTag` up to 64 cases, so
`GesTagSet` holds a set of them in one word (Swift only; `GeneratedTagEnumTests`, `TagSetTests`).

## Conformance and verification

The authoritative executable corpus lives under `conformance`. Markdown is the
only authoring format. The implementation-independent parser and runner live in `conformance/runner`
and use only the Python standard library. The internal C# executable adapter
returns observations; expectations and verdicts remain in Python. No legacy C#
Conformance library remains. Run `python3 conformance/runner/main.py run --kind supported`
with `--adapter dotnet artifacts/csharp/conformance-adapter/bin/Release/net10.0/GameEventScript.ConformanceAdapter.dll`
after building that adapter. Swift uses the same command with
`--adapter artifacts/swift/conformance/release/ges-conformance-adapter`.
The Swift development package contains executable adapters/probes and native tests,
not a portable Conformance library.

Cases without `schemas`, `imports`, `open` and `handles` import `conformance/fixtures/Environment/environment.gess`, `ges.geometry` and `ges.host`;
cases with `handles` their handle types and the two modules; other cases exactly what they say
(specs/Conformance/Environment.md#declarations-for-the-compiler). `compare-compiler-output.py` and the C# fixture exporter follow the same rule, so a
new external type or extension of the environment is declared in this file and implemented in both registries.
`compile.messages` (`off`, `warn`, `error`, absent for the default of the compiler) is the level of a case and reaches the runner, both adapters,
`compare-compiler-output.py` and the fixture exporter. A case that pins `warnings` without testing messages takes `off`.
`examples/card-game/environment/board.gess` declares the functions of `:board` and every message between the board and a script (`BoardEvents`,
`BoardCommands`), which its set of imports `CardRules` brings; `BoardSchema.source` holds the same text for the Wasm build, which reads no files, and a
native test compares both and the registry. All games compile at `error` without a finding, which the native tests require. The board subscribes to the
members of `BoardCommands` and checks the labels of each with `GesSchemaValues.completeMessage`, so a new message of the board is declared there and gets
a case in `CardGame.handle`.

Conformance distinguishes exact numeric storage with `:Number.int64` and
`:Number.binary64`, including corresponding Quantity and Range variants. These
are transport variants, not source type names.

The C# CI gate verifies formatting, non-performance tests, the independent
zero-allocation hot path, release artifact consumption, and byte-identical
package reproduction. Performance references are regression gates for the
current C# implementation, not cross-platform benchmark claims.

Every non-performance test, including the independent zero-allocation hot path,
must pass in Release (`--filter "TestCategory!=Performance|TestCategory=Allocation"`;
`fast` and `full` run it). `scripts/test-csharp-debug.sh` also runs `GesKeptTextTests` and
`GesChangeBaseOriginTests`, except for their allocation tests, in Debug, where the Runtime compares
kept texts and accepted change bases with fresh ones; `fast`, `full` and C# CI run it.

Elapsed-time benchmarks are a separate, profile-matched performance gate. Test
and case counts are not recorded here; the runner's own tests pin the corpus
case counts, so adding a case updates them in the same change.

## Package distribution

Public NuGet distribution consists of Runtime, Compiler, CSharpBridge, Syntax, Generator,
Network and Network.Sockets (net8.0 only; not in the Unity DLL set),
with one release version and canonical packages below
`artifacts/csharp/packages/<version>`. Conformance is not packable.
`GameEventScript.Editing` is not packable either; its DLL is part of the tool packages only. CLI NuGet
packages are `GameEventScript.Tool` and `GameEventScript.Tool.Aot` plus six RID
implementation packages. `pack-csharp-tool.py` builds and consumes them locally;
`csharp_tool_packages.py` owns the release allowlist. The C# Release Candidate
workflow requires all native package checks before publication; upload native
dependencies before the AOT pointer. Never publish from preparation/PR jobs. DLL distribution also excludes
Conformance; its `generator` set (Syntax, Runtime, Generator) is for build tools such as a
Unity `Editor` folder. Keep the explicit upload allowlist in
`scripts/publish-csharp-packages.sh`; its fake-client tests never publish.

The root `Package.swift` is the public SwiftPM entry point with seven library
products: GameEventScriptRuntime, GameEventScriptCompiler,
GameEventScriptSwiftBridge, GameEventScriptSyntax, GameEventScriptGenerator,
GameEventScriptNetwork and GameEventScriptNetworkSockets. Network depends on Runtime and Syntax directly, in
C# too, whose Network.Sockets also declares Syntax. Only NetworkSockets depends on
SwiftNIO (swift-nio, swift-nio-ssl). They use existing sources and share a Git tag/version;
local development packages remain separate. CLI and TerminalSupport belong only to the
separate GameEventScriptTool package; Conformance remains internal.
The root package requires macOS 10.15 for the SwiftSyntax macro dependency and iOS 13, tvOS 13 and watchOS 6 for
the Swift Concurrency of NetworkSockets; `test-swift-package.py` requires exactly this set. Three root test targets reuse the existing SwiftBridge,
bridge-macro and Syntax test directories; never duplicate their sources
or add test products. `python3 scripts/test-swift-package.py` checks tagged Git
consumption, the product/dependency graph, the root tests and Runtime-only builds in disposable
repositories under artifacts, without changing this repository's tags.
It also rejects test-only modules compiled by library consumers. Its isolated
fixture includes the shared highlighting Markdown, without a Conformance dependency.

Publication is manual and requires a matching version tag, verified NuGet and
SwiftPM consumers, and the protected `nuget` environment. Publication jobs also run
`scripts/require-verified-release.py`, which requires the tagged commit on main with
successful C# CI and Swift CI runs. A rerun resumes an interrupted publication:
`scripts/nuget_publication.py` and `collect-cli-release.py` skip what is already
published with identical contents and fail on differing contents. Preparing or checking
packages never publishes. See `docs/guide/distribution/Packages.md` for the
release procedure and required account configuration.

## Swift port

The separate Swift Runtime package implements Program validation, `.gesb` V1
Reader/Writer, GESA dumping, serial host lifecycle, the register VM, private
random streams/scopes, extensions/external types, and runtime literal parsing.
Runtime remains independent of Conformance and Compiler. The separate
`implementation/swift/GameEventScriptCompiler` package depends only on Runtime and Syntax
and implements lowering, optimization, register allocation and Program generation
from a validation of Syntax. Conformance depends on both packages.
There is no extra Core package. File I/O belongs to the executable adapter/tests.

Every Swift target, including executable and test targets, declares a direct
target/product dependency for each repository module it imports. Transitive
availability alone is insufficient for reliable native incremental builds.
`python3 scripts/verify-swift-dependencies.py` checks imports against SwiftPM's
target/source descriptions; Swift CI runs this gate.

Swift Host and Program expose makeBuilder() conveniences matching the C#
CreateBuilder() workflow; builders are also created directly, and the Swift Host
initializer is internal. Swift collections use immutable value semantics and copy-on-write storage.
Text and map-key equality/order use Unicode scalars, not Swift String's
canonical equivalence. Keep Int64 and Binary64 storage separate. Register storage
follows the C# architecture: one numeric word, an optional
object reference, kind, unit and cached flags. Typed setters mutate these fields
in the register array; do not replace this with nested associated-value enums.
`GesVirtualMachine` owns that array as one manually allocated buffer (`GesRegisterFile`),
the Swift counterpart of C#'s in-place `ref` register access: elements are
addressed through its base pointer, without per-access exclusivity or copy-on-write
checks. Only the VM mutates registers, serially; callbacks use the VM's
accessors. Storage moves only in `ensureRegisterCapacity`, between instructions. Handler entry
prewarms the Program requirement, so only dynamic literal parsing grows during
execution. Access registers through `registers[...]` each time; never keep a view
or pointer across an operation that may grow storage.
Immutable Message and Handler payloads are shared by reference behind read-only
Swift value APIs. VM entry borrows arguments by index rather than allocating an
argument array. Mutable callback arguments are borrowed only
for the synchronous invocation.
`GesSchemaSet.Names` owns a set's resolved declarations and handles; resolved types name them `unowned`, so every object
that keeps a declaration, handle or type beyond a call also holds `Names`. Runtime's slots on declarations and types never hold `Names` themselves.
A `var` of a class that Runtime reads from Syntax on a hot path has a storage of its own, `@exclusivity(unchecked) @usableFromInline var _name`, and an
SPI property with an `@inlinable` getter over it: a plain SPI `var` pays the exclusivity check of every read across the modules, and the attribute alone
does not cross them. What only an error path needs, such as `GesSchemaField.wirePath`, is inlined always, because the optimizer leaves a call there that
costs the hot path registers.

The recursive Swift parser and compiler passes keep payload-free dispatchers and
one function per form: Debug builds reserve stack for every local and case
binding of a function on each call. Their few `@inline(never)` attributes carry
measured rationales. `CompilerStackDepthTests` compiles sources at the nesting
limits on a 512 KB thread, the stack of Swift concurrency tasks.

`./scripts/build-swift.sh` builds all SwiftPM packages in Release in one shared scratch
path (`artifacts/swift/release`) without .NET; `--configuration debug` selects Debug. `./scripts/format-swift.sh`
checks the formatter configuration; `--fix` applies formatting. Swift uses a
250-character target width and respects existing line breaks, including deliberately
multiline function bodies. Parameter/argument lists
that need wrapping use one parameter/argument per line (`lineBreakBeforeEachArgument`);
short lists may stay on one line. Exactly one blank line
separates callable/type declarations from neighbouring items, before any attached
documentation or attributes; none is added just inside an opening brace. The
SwiftSyntax helper in `scripts/SwiftDeclarationSpacing.swift` enforces this in
addition to swift-format. Swift CI requires both the formatting gate and its
regression controls (`python3 scripts/test-swift-spacing.py`).
SwiftPM commands use the toolchain’s default build system; do not force the
deprecated `native` backend. Public package minimum tool versions remain independent
of the repository build toolchain. Build/test commands use `--disable-build-manifest-caching` to
rediscover added, renamed and removed sources in local dependency packages.
This regenerates build planning, not compiled objects. Swift Build (6.4) needs it
not, but the native build system (Swift 6.1/6.2) does, and it costs no measurable time. Keep the same option in
new native SwiftPM entry points. `python3 scripts/test-swift-incremental.py`
verifies source discovery and unchanged-build object reuse through the build script.
`verify.sh full` runs `./scripts/test-swift.sh` and `python3 scripts/verify-swift-api.py --reuse-local-builds`;
run them directly to check only the Swift port.
`./scripts/test-swift-linux.sh` runs the Swift port on Linux without .NET (package tests, the supported corpus,
CLI process checks); Swift CI runs it in the digest-pinned `swift:6.4.0-jammy` release image.
`./scripts/build-swift-linux.sh` builds every library package and a disposable consumer of the root package with
the running toolchain; Swift CI runs it with the declared minimum Swift 6.1 and with `swift:6.2`, whose type checker
rejects long expressions earlier (split such expressions into typed locals). Docker reproduces each locally, e.g.
`docker run --rm -v "$PWD":/ges -w /ges swift:6.2 ./scripts/build-swift-linux.sh`.
The API snapshot gate invokes the official symbol-graph extractor directly with
explicit options, taken from the toolchain of the building `swift` (swiftly or Xcode;
`swift_toolchains.toolchain_tool`), never from `xcrun` first; Swift Build’s intermediate graphs are not snapshot inputs.
DocC consumes only explicit `dump-symbol-graph` exports, including extension blocks.
Swift CI uses `scripts/ci-swift-scope.py` to skip native checks only for known
website/guide-only changes (the `swift_ci=False` rules of `scripts/verification_scope.py`);
specs, corpus, scripts and unknown paths run all gates.
The required `verify` check must remain present and fail on scope-selection errors.
Manual runs always verify everything. Stable local/API SwiftPM build directories
may be cached by toolchain and build configuration, but tests must still execute;
tagged-consumer and incremental-build controls retain fresh isolated workspaces.
Verify scope selection with `python3 scripts/test-ci-swift-scope.py`.
The test script uses .NET 10 to export C#-compiled binary inputs below
`artifacts/swift/runtime-fixtures`, then verifies Swift in Release against the
original Markdown expectations. The manifest binds each input to its binary
and complete source-document SHA-256. No expected result is exported from C#.
`verify-swift-bytecode.py` checks the explicit enum and operand registry against
C#; ordinary package builds do not generate source.
`verify-swift-parser-tokens.py` checks the keyword tokens Swift accepts as argument
labels and extension names against C#; its controls are `test-swift-parser-tokens.py`.
Both compilers must emit byte-identical Programs, including debug sections; only
BuildMetadata names the producing implementation. `python3 scripts/compare-compiler-output.py`
compiles every corpus program with both CLIs, requires equal complete lists of findings with severity, start and end, and equal texts of warnings and
undeclared extensions, counts a `compile.invariantViolation` as a crash, checks that checked-in `examples/**/*.gesb` match a
fresh C# compilation without debug information, and ratchets the remaining differences
against `scripts/compiler-output-baseline.txt` (`--update-baseline` after a deliberate
change); `--mutants N` also compiles seeded broken variants of single-source programs, which must agree without a
baseline (`test-swift.sh` uses 1500), a fifth as many of joint programs with every source mutated, and another fifth of variants that change only the
name or first label of an extension; every second mutant compiles at `error`. `--limits` compiles generated sources on both sides of each numeric limit (specs/BinaryFormat.md#numeric-limits)
and compares the dumps of two of them; its controls are `python3 scripts/test-compiler-output-controls.py`.
`test-syntax-roundtrip.py --nesting N` and `compare-compiler-output.py --limits` nest every expression form of `scripts/nesting_sources.py` in every place around the nesting limit; a new form, place or body is added there.
The full Swift test script runs both. `python3 scripts/test-constructor-forms.py` runs a matrix of
type-constructor forms through both CLIs as source, `parse`, `parse strict` and document
and requires equal values, codes and first positions; the corpus owns the expected
results (`--self-test` qualifies the comparison).

`scripts/test-swift.sh` requires every supported shared Markdown case to pass with
native Swift compilation, checks the performance scenarios for correctness without
measuring them, and runs the native Conformance, SwiftBridge and CLI tests. The
Syntax, SwiftBridge, Generator and CLI packages build and test in Debug, which
compiles several times faster; the Conformance package and its adapter stay in
Release (only `CompilerStackDepthTests` and `StoreChainTests`, whose frames are larger in Debug, and `NetworkTopicSharingTests`,
`KeptTextTests` and `ChangeBaseOriginTests`, whose code checks itself there, also run in Debug),
and the comparison scripts use the Debug `ges`. Its `packages` part (Debug
packages, CLI and the cross-port checks of both CLIs) and `conformance` part (Release
adapter, corpus and adapter-based cross-port checks) run as the parallel Swift CI jobs
`native-packages` and `native-conformance`; without an argument both run in parallel after shared steps
build both CLIs and install the TypeScript tools (`npm ci` when missing), with a log each in
`artifacts/swift/latest-logs`, and neither part writes a build directory the other uses. The Debug packages share
the scratch path `artifacts/swift/packages` and resolve only from their `Package.resolved`
(`--disable-automatic-resolution`, which keeps the other packages' checkouts; a package that reaches a remote
dependency resolves once while its ignored `Package.resolved` is missing, and after a dependency change
`swift package resolve` updates it); the Debug stack-depth test of
Conformance builds in `artifacts/swift/conformance-debug`, apart from the Release build. Runtime
verification with C#-compiled Programs is a separate report; calibrated performance
measurement is opt-in.

`python3 scripts/test-number-text-roundtrip.py` builds the executable adapters and
checks actual C# ↔ Swift numeric text exchange using fixed random bits and edge
cases. `test-swift.sh` runs it with `--skip-build`. It compares exact canonical
Number/Quantity/Percentage identities, including kind and unit, rather than text
spelling or approximate equality. Negative controls qualify the comparator;
reports live under `artifacts/swift/number-text-roundtrip`. See
`conformance/cross-language/NumberTextRoundtrip.md`.

`python3 scripts/test-message-json-roundtrip.py` exchanges actual C# and Swift
product JSON using independent canonical expectations from `api/product-json.md`.
The full Swift script includes this check; reports live below
`artifacts/swift/message-json-roundtrip`. See `specs/MessageFormat.md`.

`scripts/test-swift-performance.sh` verifies the measured
`swift-6.4-release-macos27-arm64-m3max` profile. Five samples per workload use
median elapsed time and maximum cumulative requested libmalloc bytes on the
calling thread. Sixteen warmed dispatch cases measure zero bytes and allocation
counts. The native C instrumentation is an executable-only target; portable
libraries remain independent of measurement instrumentation. Controls qualify the counter before
measurement. Hardware/toolchain mismatches and failed controls are errors.
Baseline calibration and received Markdown preparation never overwrite corpus
references automatically; see `implementation/swift/Performance.md`.

Swift adapter observations and profile measurements use the same Python runner
as C#. Performance is opt-in; the adapter owns native instrumentation and Python
owns metric validation and budget comparisons. The separate codec probe supports
cross-language exchange. Native compilation itself needs no .NET.
Build products, symbol graphs, generated binary inputs and reports belong under
ignored `artifacts`. Public Swift API changes update `specs/PublicApi.md` and
`implementation/swift/api`. The separate `GameEventScriptTool` package implements
the native Swift `ges` CLI; it depends on Runtime and Compiler, never Conformance.
Filesystem/console I/O and POSIX terminal editing remain in that
executable package. Syntax has no Runtime/Compiler dependency. Syntax, Runtime,
Compiler and Generator import no Foundation: `python3 scripts/verify-swift-portable-imports.py`
allows only these modules and the platform C library (controls:
`python3 scripts/test-swift-portable-imports.py`); Swift CI runs both. Both CLIs delegate highlighting to the Syntax module, which classifies GES
from the syntax tree (token kinds, parser roles, owning nodes) and GESA with a small
line lexer, and GES documents token by token with the document reader's first
error; it parses editor fragments with top-level statements, while its
diagnostics are those of a source. `Highlight(validation, sourceName)` shows the findings of a validation instead, with their severity; cases with a
`validation` object in `SyntaxHighlighting.md` test it. It takes a `GesScriptValidation` for `.ges` and a `GesSchemaValidation` for `.gess`. UTF-16 spans with categories and diagnostics are
specified in specs/SyntaxHighlighting.md and share Markdown cases under
conformance/highlighting; `test-syntax-roundtrip.py --trees` also requires equal
fragment trees and highlighting in both ports. `scripts/test-swift-tool.sh` verifies
CLI adapters and real process/PTY behavior without .NET; the full Swift test script
includes it. TextMate grammars serve only the editor bundles.
`install-swift-tool.sh` builds and installs/updates `ges` in `$HOME/.local/bin`
or a selected `--tool-path`; the matching uninstall script removes only its
owned binary. The C# `dotnet ges` and Swift `ges` commands can coexist.

`GameEventScriptSwiftBridge` is an optional Runtime-based package for closure
handlers/publish sinks/extensions, strict native value conversions and explicit
KeyPath/getter/constructor bindings. Do not add a Compiler or Conformance
dependency to it. Its internal `GameEventScriptSwiftBridgeMacros` target depends on
SwiftSyntax at build time and generates the existing descriptors for `@GesType`,
`@GesField` and `@GesConstruct`; it is not a separate public library product.
Keep the root distribution and local Bridge manifests aligned, including the
explicit macOS 10.15 minimum required by SwiftSyntax and the iOS 13, tvOS 13 and watchOS 6 minimums
(NetworkSockets declares the same set). Macro diagnostics
and native conversion tests belong in the Bridge package. Compiler integration tests live in Conformance's native test
target; native Bridge tests live in the Bridge package. Run
`scripts/test-swift-bridge.sh` without .NET, or the full `scripts/test-swift.sh`.
The API gate and Xcode workspace include the Bridge.

Native conversion must reject numeric truncation, unit/kind loss and Swift
Dictionary collisions between scalar-distinct GES keys. Ordered message pairs
preserve signature labels; dictionary input requires an existing named signature.
External descriptor instances own executable bindings; Programs retain only
declarative data. The optional Swift Host runner takes exclusive ownership via
`sending` and uses a recursive lock. Both bridges wait for explicit Start on a
loading host, then schedule ordinary work on a shared background dispatcher.
Wrapping an already ready host schedules its pending work immediately. Runner lifecycle handles use its gate; raw Host
or callback state must not be accessed outside the transferred ownership domain.

## TypeScript client

`implementation/typescript` is a client-only port (no Compiler, VM or host): the value
model and V1 value/message JSON, bit reader/writer, wire rules, schema deltas and the schema value
codec (`GesSchemaValues.decode` of records, messages and message sets, deriving computed fields from the layout's
expressions in `computed.ts`; the encoder `GesSchemaEncoder`
in the entry point `@gameeventscript/runtime/encode`, byte-identical to C#, beside `GesChangeBase.of`) (`@gameeventscript/runtime`), and the client end of a network session over the message
transport/WebSocket with security none, reconnecting and resuming, client stores (`GesNetworkCache`) and the
read-only `GesStaticStore` over `ges store export` output (`@gameeventscript/network`).
ESM, strict, ES2022, no runtime dependencies; dev dependencies are pinned in the lockfile.
Int64 is `bigint`, binary64 `number`. Deflate is a port of the C# codec for byte identity.
Both generators write TypeScript (`ges schema generate --language typescript`) byte-identical,
compared by `compare-schema-generation.py`; goldens live in `implementation/typescript/Generated`.
Network conformance replays server recordings from the C# fixture exporter
(`scripts/prepare-network-fixtures.py`) against the real client; the `schemaApi` codec cases
(optional capabilities `schema-values` and `schema-computed`) and change bases (`change-bases`) bind generation layouts the exporter writes
(`scripts/prepare-schema-fixtures.py`); Markdown stays the oracle.
`bash scripts/test-typescript.sh` builds, tests, runs the corpus, stages the npm packages
(`scripts/stage-typescript-packages.py`, never publishes; manifests stay `private`) and gates
bundle sizes min+gzip (runtime ≤ 32 KiB, runtime + network client ≤ 61 KiB, runtime + network client + encoder ≤ 66 KiB;
runtime + encoder and runtime + time are printed; the client gates grew by 2 KiB for reconnecting and resuming, which the client end drives,
the client's by 1 KiB for several views of a handle type and all three by 2 KiB for date and time values, the client's another 2 KiB of headroom for fixes after 0.7.0). TypeScript CI runs it on Node 20 and 22. Public API: `specs/PublicApi.md#typescript`.

## CLI

Standalone CLI downloads are built by `scripts/package-cli.py`, verified by
`scripts/verify-cli-archive.py` and collected by `scripts/collect-cli-release.py`.
C# archives target Windows only, include the .NET runtime and use `dotnet-ges`.
Swift archives target macOS/Linux and use `ges`. NuGet tools retain all six RIDs.
The Homebrew tap schloepke/homebrew-gameeventscript selects the four Swift archives;
update its formula version, URLs and hashes separately after release publication.
Windows C# uses ZIP; macOS/Linux use tar.gz. Both architectures are independently
verified. Swift Linux uses the pinned Swift 6.4.0 Static SDK; maintain its license
texts under `tools/distribution/licenses` together with SDK upgrades. Swift release
version injection changes only an isolated source copy; local builds say development.
The CLI Distribution workflow builds targets in parallel and never publishes on PRs.
Publishing requires the matching tag, a complete clean-source verification set,
the `cli-release` environment and an existing GitHub release. Never overwrite assets.
Preparing archives does not publish. Run `python3 scripts/test-cli-distribution.py`.
See `docs/guide/distribution/Tools.md`; all output stays below `artifacts/cli`.

The C# `dotnet ges` and Swift `ges` tools provide `compile`, `check`, `run`, `dump` and
`bench`. `bench` measures a compiled program's steady state in process with identical flags, statistics, text and JSON
in both CLIs (contract: the C# CLI README, In-process benchmark); `python3 scripts/test-cli-bench.py` checks the
contract and equal checksums, and `python3 scripts/bench-compare.py` compares the Swift CLI with four .NET
configurations (JIT, JIT without tiering, ReadyToRun, NativeAOT) in one table. The C# NuGet package remains `GameEventScript.Tool`; the installed command is
`dotnet-ges`, resolved by `dotnet ges` when the tool directory is on `PATH`.
`build` runs the steps of a `build.gesd` (specs/Build.md#running-a-build) in dependency order: the CLI steps in
process, `run` steps as child processes (C# `Process`, Swift `posix_spawn` in TerminalSupport's `BuildProcess.c`, own
process group, killed on SIGINT with exit 130) and `copy` steps, with `--check`, `--plan`, `--keep-going`, `--param`,
`--set` and `{variables}` (`build.local.gesd`); a step whose SHA-256 key (CLI version, resolved arguments, input and
output file hashes) is unchanged prints `up to date`, keys in canonical `.ges-build/state.json` beside the build file
(C# `BuildState`, Swift `BuildState.swift` over the Runtime's SHA-256), `--force` runs everything, `--check`/`--plan`
ignore the state; processes, signals and file I/O stay in the CLIs. Both CLIs print identical text, checked by
`python3 scripts/test-cli-build.py` (`--self-test`) against shared expectations and the fixture project under
`implementation/schemas/build/fixtures/projects`. `launch` builds a launch's target, then runs its processes together
in process groups of their own (C# `LaunchProcess` over libc `posix_spawn`, Swift `BuildProcess.c`) and stops them all
when one ends or on SIGINT/SIGTERM (SIGINT, SIGTERM after 5 s, SIGKILL after another 5 s); the same script checks it. `--watch`
(specs/Build.md#watching) polls the selected steps' inputs and the build file every 250 ms (C# `BuildWatch.cs`, Swift
`BuildWatch.swift`; no file-system events), rebuilds the affected steps 200 ms after the last change, reloads a changed
build file (keeping the previous one while it has errors) and, for a launch, restarts the processes whose `restart`
steps changed their output; the same script checks it with timed file edits.
`imports` and `open` of `scripts` and `compile` steps (specs/Build.md#imports-of-scripts) become `--import` and `--open` of the step's commands, which
puts them into `--plan` and the key; an empty List is the option with an empty text. `BuildFile` checks only `set` and unusable entries, the compiler
the rest. A build prints compile errors without the context Swift's `check` appends (`ToolIO.errorContext`), and an
error at `imports` or `open` once per step, at a schema once per build (`_schemaErrors` of `BuildCommand`, cleared for each round of `--watch`).
`headers` steps (specs/Build.md#headers-steps) only check files. With `tracked` they run `git -c core.fsmonitor=false ls-files -z` with
`GIT_NO_LAZY_FETCH=1` and `GIT_ALLOW_PROTOCOL=none`; without these variables git starts transports that a foreign repository configures. Any other git
command of the CLIs needs the same proof as the case `headers-foreign` of `test-cli-build.py`.
`ges schema check` uses `CheckImportSets`.
`dotnet ges lsp` shows in editors what `ges build --check` reports (specs/LanguageServer.md) and has no rule of its own: a finding of it
always comes from the code that the commands use. Therefore finding and printing are apart in the C# tool: `BuildReading`, `BuildInputs`
(`CheckPlan`), `ToolDocumentChecks`, `ToolSchemas`, `ToolStores` and `CompileReport.Check` return `ToolFinding`s and read through `ToolFiles`, which the
server replaces by the texts of the editor (`LspFiles`); the commands print them. A new check of a command goes into this shared
code, never into a command or into `Lsp`. The server starts no process, opens no connection and writes no file
(`TheServerOnlyReads`), and nothing but the protocol reaches its standard output. It keeps a result while neither its question nor a text it read
changes (`LspMemo`), and the last build file and schemas without errors. `GesSchemaSet.FindAlone` gives the findings of a schema file in no set; only
the C# Syntax module has it, Swift gets it with its server. `python3 scripts/test-lsp.py` requires equal findings of server and build for
the projects of `test-cli-build.py` and seeded broken variants, equal findings after typing and in a fresh server, no crash on mutants,
and runs the packaged VS Code client against the server; `--project DIR --variants N` does the comparison for another project, `--self-test`
qualifies it. Run it after each change of a command's check, a build step or the server.
Help while writing (specs/LanguageServer.md#help-while-writing) lives in `GameEventScript.Editing`, which depends on Syntax only, does no I/O and has no
public type; JSON-RPC, files and the choice of the checks stay in the tool (`LspHelp`, `LspServerHelp`). It has one query: a name of a text has a key of its
declaration (`GesScriptModel`, `GesSchemaIndex`, `GesDocumentModel`), and hover, definition and uses only ask for keys. No answer is better than a wrong one.
Syntax keeps trees, notes and resolver of a validation only with the internal `KeepAnalysis`; no host sets it. What `open` forbids goes through
`VisibleNames` of the resolver and must never show. `python3 scripts/test-editing.py` requires for every name of every valid corpus script the declaration
the binder gives, and asks broken texts (`--mutants N`) for answers outside the text. A change of scopes or name roles in the binder therefore
changes `GesScriptText` too. Completion is pinned by `conformance/suites/editing` (kind and capability `editing`, which Swift and TypeScript omit); after a
change of it insert each offered name at its place and check that no finding about it appears, also in a real project.

`GesSourceFormatter` in Editing (specs/Layout.md) is the one formatter of `.ges`, `.gess` and `.gesd`, behind `ges format`, `schema format`, `document format` without
`--blocks` and the language server. It works on tokens and changes only white space and line breaks. `GesLayoutSource` gives each token a kind, flags and its breaks;
`GesLayout` decides about white space from these alone; then the result is read again and compared, and a difference is refused (`format.changedSource`), never written.
A new form of a language needs the kinds of its words in `GesLayoutSource` and a case with a comment at each place in `conformance/suites/formatting`. A line break carries meaning:
with a maximum, a break gets its decision, and one that the parser does not take is dropped. `python3 scripts/test-format-roundtrip.py` formats all corpus sources and seeded mangled
ones (`--mutants N`) and requires equal tokens, comments, Programs, values and canonical forms, idempotence and equal bytes of both ports; `python3 scripts/test-cli-format.py`
checks the command and `.editorconfig` in both CLIs. `.editorconfig` is read by the tools (`EditorConfig`), and only its standard keys count; no key of our own.
`GesDocument.Print` and `document format --blocks` print values anew and are not the formatter.
Neither the repository's corpus nor its examples are formatted on purpose.

The language server writes no file: formatting, the quick fix for `build.missingHeader` and `ges/header` are edits that the client makes. `tracked: true` steps count for new
files only, because only git can tell their files.

With `--schema` and without `--import`, `check`, `compile`, `run`, the console with `:load`, `:reload` and drafts, `--scenario` and build steps import
all handle types, external types and extension namespaces of the set, but no messages, because their direction is unknown, and no set of imports.
`check` and `compile` without `--import`, and `run` always, also import `inbound Main` and `outbound Console by name` from `ges.cli` (`CliImports` of
`ToolSchemas`). Without `--schema` nothing else is imported; a script imports `ges.geometry` or `ges.host` itself, or `--import` does, which needs no `--schema` for the
modules of GES; `--open` does. `bench` reads only `.gesb` files and compiles nothing. Hosts of the CLIs come from `ToolSchemas.HostBuilder` (Swift
`ToolFiles.hostBuilder`), which registers the geometry and the host library, so that `run` loads what `check` accepts.
`--messages off|warn|error` of `check`, `compile` and `run`, and `messages` of `scripts` and `compile` steps and of `defaults` in build files set the level. The
option is passed to a step's command only where the file gives a level. The console, `:load`, `:reload`, drafts, `--scenario` and `document check --program` compile with `Off`. After findings about messages at a level nobody chose, a note on stderr names the option, once per command or
build, not with `--quiet`.
`check` uses the complete compiler pipeline without writing a binary or executing
handlers.
`check`, `compile` and `run` print compiler warnings to stderr, also with `--quiet`; a build step that printed warnings is not recorded as up to date.
`document check` reads `.gesd` files and reports the first error of each
as `path(line,column): error document.code: message`, with `--schema` also against
the schema each header names (`--param name=literal` binds its parameters, checked like `build --param`); a document
of the state of a type the check reads as a store is read after the stores with `GesStore.ReadState`, its references
naming their entries; `document format` prints the
recommended layout (`--color`, `-o`).
`run` accepts jointly compiled sources or multiple `.gesb` files loaded in input
order. All Programs are loaded into one host before execution. By default it
drains initialization and then sends one `Main(args)` message, with a List of Text
values from `--arg`, `--args`, or the remainder after `--`. No implicit parsing
is applied. Batch execution waits for delayed work; interactive input pumps due work
while preserving the current prompt and unfinished input, and the end of console input waits for delayed work too
(`:quit` discards it). `--args` stops at the next option; `--` stops option parsing entirely.
`--scenario` replaces Main with a separately compiled GES scenario; `--interactive` replaces it with an explicit event console.
Those modes are mutually exclusive. Missing Main must not implicitly start a REPL.

The CLI registers native `ConsoleOut(...)`, `ConsoleErr(...)`, and `ErrorCode(code)`
handlers. ConsoleOut and ConsoleErr write ordered argument values to stdout and
stderr, respectively, concatenated without separators and followed by a newline.
ErrorCode sets a final script exit code from 0 to 255;
`nothing` resets it to 0. Last delivery wins; setting a code does not stop execution.
CLI/runtime errors and limits override the script code with failure code 1.
Diagnostics, status, and optional verbose event traces use stderr. No outbound
publish sink is configured, and no extension or type registry but those of the geometry and host libraries.

`--color` opts into ANSI output and interactive input highlighting; `NO_COLOR`
disables it. Interactive verbose event traces are yellow when color is enabled.
Live editing and Up/Down history work with or without `--color`.
Live editing requires terminal input/output streams; redirected input
uses the plain line reader. Terminal editing and its dependencies belong only to
the CLI. Highlighting uses the Syntax highlighter for GES and GESA. The editor uses Ctrl+N
for a newline and Enter to submit; Shift/Alt+Enter depend on terminal modifier reporting.
The CLI decodes Ghostty's extended xterm and CSI-u Shift/Alt+Enter sequences before
the editor reads them; unrecognized or incomplete input remains unchanged at that boundary.
Interactive input uses the existing compiler with a temporary initialization handler; each input is pumped
and its Program detached. Local bindings do not persist between inputs.
`:help` documents console commands; `:help load` details additive loading. `:load <file>` adds one source or binary
Program and runs its initialization without calling Main. Failed read/compile/
decode/link operations preserve the existing session; runtime errors or limits
end it. An interactive session may start without initial program files.
`:list` lists persistent loaded Programs with stable CLI-local IDs. `:handler`
lists registered script and native handlers, excluding completed initialization
and detached temporary inputs. `:dump <module|ID>` uses the loaded Program's GESA
dump; `:source <module|ID>` shows only embedded source documents, with a successful
notice if no source archive is present. Both support syntax colors via `--color`.
`:show <file>` highlights a `.ges`, `.gesa`, `.gesd` or `.gess` file by extension and lists
its errors with a caret line, without loading it or failing the session.
Both CLIs measure terminal columns per grapheme cluster with one table generated by
`python3 scripts/generate-terminal-widths.py` (C# `ToolTextWidths.cs`, Swift
`ToolTextWidths.swift`), not libc `wcwidth`. C# clusters follow Swift Characters: they add
the Indic conjunct rule GB9c that .NET lacks and join attaching and prepended scalars newer
than .NET's Unicode data, from attacher, prepend, control, linker, consonant and extender
data the generator takes from Swift's segmentation (so generation needs Swift) and the
Swift tests verify from their own generated `ToolTextClusters.swift` when the running Swift
runtime has the same Unicode version (on macOS it belongs to the OS); others skip visibly. `--check` requires identical tables and, with a
matching Python Unicode version, current widths. Only the C# PrettyPrompt line editor keeps
PrettyPrompt's own widths, which count each UTF-16 unit outside the BMP as a column.
The editor and terminal source/dump displays use four-column tab stops. Tab
expansion is presentation-only; redirected output and saved GESA retain tabs.
Duplicate/anonymous modules can be selected by ID. These inspection commands
write to stderr without executing handlers or re-reading files. Their inventory
belongs to the CLI and records only successful persistent loads/subscriptions.

`:unload <module|ID>` detaches one Program; `:unloadAll` detaches all Programs.
Native console handlers, random state and script exit code remain. `:reload`
re-reads active Programs in their original source groups/load order on a fresh
host, preserving active IDs and never reusing detached IDs. It initializes the
complete group without calling Main, restarts a fixed seed and resets script exit
code. Preparation failures preserve the old session; runtime failures end it.
`:help reload` documents the lifecycle commands; `--quiet` hides their success reports.

Keep command parsing, file I/O, console observation, and process integration in
the tool. C# CLI adapter tests belong in `implementation/csharp/GameEventScript.Tool/tests`; Swift adapters are tested in
`GameEventScriptTool/Tests` and `scripts/test-swift-tool.py`. Portable language
and host semantics remain covered by shared Markdown. The command contract and examples
are documented in `implementation/csharp/GameEventScript.Tool/README.md`;
Swift installation and verification are documented in
`implementation/swift/GameEventScriptTool/README.md`.

## Documentation and backlog

The static English website lives in `website`; canonical learning material stays
in `docs/guide` and normative references stay in `specs`. `npm ci` followed by
`npm run build` in `website` imports those documents and checks generated links.
Generate public C#/Swift API references first with
`python3 scripts/build-api-docs.py --language csharp` and `--language swift`.
Website preparation rejects missing/stale references using source revision and
input hashes; its failure controls are `python3 scripts/test-api-docs.py`.
Only Runtime, Compiler, Bridge, Syntax, Generator, Network and Network Sockets appear in DocFX/DocC output.
Swift graphs come from `swift-symbolgraph-extract` per module, never `dump-symbol-graph`, which
fails on SwiftNIO SSL's C headers.
Transport Swift API output and the final website between CI jobs as tar archives;
DocC filenames contain colons rejected by GitHub's individual-file artifact upload.
Swift symbol extraction includes extension blocks; staging also checks public
Bridge extension pages. Static asset copies and archives omit OS metadata, and
both the final website check and publisher reject it; verify with
`python3 scripts/test-website-assets.py`.
`.spi.yml` points SPI to our self-hosted documentation entry page.
Output and generated Markdown belong under `artifacts/website`. The website is
intended for existing static hosting at gameeventscript.org; builds never deploy.
Pixel-Duo brand sources and exploratory designs live under `website/brand`.
Only the selected logo and favicon belong in public output. Private brand
boards and ZIPs export to `artifacts/website/brand`, never `dist` or `public`.
Use Mermaid in canonical Markdown for state transitions and branching flows;
retain precise conditions and exceptional cases in text or tables. Each diagram
has an accessible title and description and a readable source fallback.
The Website workflow publishes successful main builds to the independent `site`
output branch; the hosting provider pulls that branch. `scripts/publish-website.py`
uses normal fast-forward pushes and a separate Git index. The publication job
uses `--notify-host` and the `WEBSITE_DEPLOY_WEBHOOK` Actions secret to request a
hosting pull only after a changed build is pushed successfully. Never log or
commit this URL; local tests mock HTTP and must not contact the live webhook.
Never merge `site`
into source branches or populate it with repository sources. Its tests use local
disposable remotes: `python3 scripts/test-publish-website.py`.
`python3 scripts/test-guide-examples.py` verifies the introductory C#, Swift and
GES examples against the checkout (`--language csharp` or `swift` selects one).
Keep development documentation and unreleased functionality visibly distinguished
from published packages. See `website/README.md` for preview and upload steps.
Use `> **Since: 0.1.0**` or `> **Since: Unreleased**` as informative availability
notes in owning specs and relevant explanations. Document-level notes establish
a baseline; specific feature notes override it. Qualify mixed sections with
` — feature name`. Mark the version of the currently described behavior, without
preserving obsolete contracts or building a compatibility matrix. A note gives the
version in which the feature arrived, also where the section uses later names; a
rename is a CHANGELOG matter and appears in the note only when the old name was
public in a release, briefly: `> **Since: 0.2.0** (renamed in 0.5.0)`. Verify release
claims against tags; update applicable Unreleased notes during release preparation.

Maintain `CHANGELOG.md` under `Unreleased` for user-visible features, fixes and
breaking changes. `Fixed` and `Changed` list only changes to behavior a release
shipped (verify against the tags); a change to an unreleased feature updates that
feature's `Added` entry to the final behavior instead. At release preparation, move those entries into a versioned,
dated section and use them as the basis for GitHub release notes. Deferred ideas
remain in `BACKLOG.md`, not the changelog.

`docs/README.md` is the canonical documentation index. Every document listed as
a specification there is normative. Normative documents describe only current
behavior and define each rule in exactly one owning document.

`BACKLOG.md` is the only list of deferred project work. Consult it when changing
adjacent architecture, implement an entry only when the user makes it part of
the current task, and remove the entry in the completing change.


## Editor package generation

`python3 scripts/sync-editor-bundles.py` derives Sublime GES/GESA/GESD/GESS grammars from
canonical TextMate JSON and generates TextMate commands and both editors’ snippets.
`tools/editors/support` owns completion data and adapter sources. Use `--check`
and `python3 scripts/test-editor-bundles.py` to verify generated assets and adapters;
installed bat/batcat adds isolated syntax-engine smoke tests. CLI actions require
`ges` on the editor PATH.
The bundled snippets and completions stay syntax-only. Everything that needs names belongs to the language server, whose findings are always those of
the build. The VS Code extension starts it (`language-server.js`, `vscode-languageclient` pinned by the lockfile; `.vscodeignore` lists
what of the packages is shipped, because a pattern with `!` always wins there). `ges.cliPath` has the scope `machine`, so that no workspace chooses the
program. `scripts/test-vscode-extension.cjs` tests it with a simulated server. Website downloads include the Sublime package for editors and bat.
The VS Code extension opens `.gesb` files in a scriptless read-only viewer (`gesb-reader.js`,
`gesb-viewer.js`) that shows structure without validating or decoding instructions;
`scripts/test-vscode-gesb.cjs` covers it.


CLI editor drafts live in `RunWorkspace`, outside the portable Host. `:edit`
opens scratch ID 0; positive IDs select loaded source programs, with an optional
one-based source index for joint compilations. GES_EDITOR, then VISUAL, then EDITOR selects the editor (blank values are skipped);
the default is nano on macOS/Linux and notepad.exe on Windows. The editor edits a temporary
file; only `:save` writes originals, checking external changes first. A successful
edit rebuilds the host from in-memory drafts and existing unedited Programs;
compile/link failure preserves the host and failed draft. Scratch save assigns a
fresh positive ID. Explicit `:reload` rereads clean file-backed drafts and preserves
unsaved drafts; preparation failure leaves both the host and draft baselines unchanged.
Clearing an applied scratch replaces its old program and handlers. `:source`/`:dump` default to scratch, with a stale-dump notice.
`:quit`/terminal EOF protects dirty drafts; `:quit!` discards explicitly. Redirected
EOF with dirty drafts fails. The process-level regression runner is
`python3 scripts/test-cli-editor.py <executable> [prefix arguments ...]`.
