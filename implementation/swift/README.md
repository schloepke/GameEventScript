<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Swift implementation

[Generated Swift API reference](../../docs/guide/api/Swift.md)


| SwiftPM package / import | Responsibility | Dependencies |
| --- | --- | --- |
| `GameEventScriptRuntime` | Immutable values and Programs, `.gesb` codecs/validation, GESA dumping, Host, VM, random streams, extensions and external types, GES documents and schemas | Syntax, Swift standard library and platform math library |
| `GameEventScriptCompiler` | Binding of the Syntax tree, validation across sources, lowering, optimization, register allocation, immutable Programs and debug sections | Runtime and Syntax |
| [`GameEventScriptSwiftBridge`](GameEventScriptSwiftBridge/README.md) | Native closure adapters, typed value conversion, KeyPath/external-type bindings and an optional synchronized Host runner | Runtime; Foundation for the runner |
| [`GameEventScriptSyntax`](GameEventScriptSyntax/README.md) | GES lexer, parser and single-source validator, document and schema readers, linking of schema sets, highlighting of whole documents with UTF-16 spans and ANSI rendering | Swift standard library |
| `GameEventScriptEditing` | The [layout](../../specs/Layout.md) of scripts, schemas and documents behind `ges format`; internal, no library product | Syntax and Swift standard library |
| [`GameEventScriptGenerator`](GameEventScriptGenerator/README.md) | Generation layout and typed C#, Swift and TypeScript code for `.gess` schemas, used at build time | Runtime, Syntax and Swift standard library |
| `GameEventScriptNetwork` | Portable, synchronous network sessions over the routes of a `.gess` `network` declaration, with a deterministic simulated network | Runtime and Swift standard library |
| `GameEventScriptNetworkSockets` | TCP, WebSocket and UDP transports for Network sessions; empty on WASI | Runtime, Network, SwiftNIO and SwiftNIO SSL |
| `GameEventScriptConformance` | Internal observation adapter, codec probes and native implementation tests | Runtime and Compiler |
| `GameEventScriptTool` / `ges` executable | Compile/check/run/dump/bench, `document`, `store`, `schema`, `format`, `build` and `launch` commands, interactive console, filesystem and terminal adapters | Runtime, Compiler, Syntax, Editing, Generator, Foundation and POSIX |

Runtime and Compiler APIs are synchronous, fileless, and independent of a test framework.
The optional SwiftBridge macro target uses the official swift-syntax build dependency.
The independent [Python runner](../../conformance/runner/README.md) owns Markdown,
assertions and reports. `ges-conformance-adapter` executes requests against Swift
and returns raw observations; `ges-conformance-probe` supports codec interoperability.
Both executables are internal tooling. There is no Swift Conformance library product.
Compiler depends only on Runtime and Syntax. The [native Swift `ges` CLI](GameEventScriptTool/README.md)
is the user-facing tool.

## Build and verify

For application dependencies, use the repository-root SwiftPM package. It exposes
Runtime, Compiler, SwiftBridge, Syntax, Generator, Network and NetworkSockets as seven selectable
library products with one shared version; only NetworkSockets depends on SwiftNIO. The packages below this directory remain local development entry
points; Editing, CLI and Conformance are internal to the repository distribution.
See the [package release guide](../../docs/guide/distribution/Packages.md) for
Xcode installation, tagged consumer verification and release preparation.

The root package also reuses the native SwiftBridge, bridge-macro and Syntax
test targets. From the repository root, run
`swift test --scratch-path artifacts/swift/root-tests --disable-build-manifest-caching --configuration release`.
These tests are visible to SwiftPM and Swift Package Index without becoming
library products. Full language/host Conformance runs through Python and the internal Swift adapter.

### Xcode workspace

[`GameEventScript.xcworkspace`](GameEventScript.xcworkspace) opens Runtime,
Compiler, SwiftBridge, Syntax, Conformance and the CLI together. The workspace references the local
SwiftPM packages directly; their `Package.swift` manifests remain the build configuration.
There are no duplicate `.xcodeproj` targets or source lists to maintain.

Open it from the repository root:

```bash
./scripts/open-swift-xcode.sh
```

The launcher configures this workspace's local Xcode preferences so Derived Data
and build products stay below `artifacts/swift/xcode`, then opens Xcode. It preserves
other preferences and does not change global Xcode settings. These user settings
are ignored by Git; the workspace and shared test scheme are tracked. After the
first setup, the workspace can also be opened directly in Finder.

Select **My Mac** and one of the `GameEventScriptRuntime`,
`GameEventScriptCompiler`, `GameEventScriptSwiftBridge`, `GameEventScriptSyntax`, `GameEventScriptConformance` or `GameEventScriptTool`
schemes to build with **Cmd+B**. The shared `GameEventScriptTool` scheme builds the
`ges` executable: **Cmd+R** launches it with `--help`, **Cmd+U** runs its native CLI
tests, and Profile uses the Release executable. Change CLI arguments under
**Product → Scheme → Edit Scheme → Run → Arguments**. For relative input paths,
set the working directory under **Run → Options** or pass absolute paths.
SwiftPM is the CLI's build system; its executable package is not a public library
dependency. The shared `GameEventScriptConformance`
scheme runs the native Compiler, register and Bridge integration tests with **Cmd+U** in Debug. The
`GameEventScriptSwiftBridge` scheme runs its native tests independently.
Before the first full test run, execute
`./scripts/test-swift.sh` once to prepare the C#-compiled interoperability fixtures
in `artifacts/swift/runtime-fixtures`; refresh them after corpus changes.
The `ges-conformance-adapter` executable is also available as a scheme; Python
starts it using the JSON observation protocol. Performance measurements continue to use the
separate Release script and calibrated profile.

For a headless Xcode test run:

```bash
./scripts/open-swift-xcode.sh --configure-only
xcodebuild -workspace implementation/swift/GameEventScript.xcworkspace \
  -scheme GameEventScriptConformance -destination 'platform=macOS' \
  -derivedDataPath artifacts/swift/xcode -parallel-testing-enabled NO test
```

### SwiftPM verification

The root distribution and the local SwiftBridge and NetworkSockets packages explicitly require macOS 10.15 for
SwiftSyntax and iOS 13, tvOS 13 and watchOS 6 for the Swift Concurrency of the socket transports.
The separate Conformance package
requires macOS 10.15.4 or newer for the executable adapters' throwing Foundation
file-handle I/O; the CLI package requires macOS 13, the target of the SDK's Swift
runtime libraries. The standalone Runtime, Compiler and Syntax packages
do not inherit these package requirements.

All entry points are in the repository's `scripts` directory and can also be
invoked by absolute path from another working directory:

| Command | Purpose |
| --- | --- |
| `./scripts/clean.sh [--dry-run] [--artifacts-only \| --stale]` | Remove repository build outputs, or only stale items below `artifacts`; preview with `--dry-run` ([scope](../../docs/guide/README.md#clean-build-outputs)) |
| `./scripts/build-swift.sh` | Build every SwiftPM package in Release in one shared scratch path; no .NET dependency |
| `./scripts/build-swift.sh --configuration debug` | Build the same packages in Debug |
| `./scripts/format-swift.sh` | Check 250-column formatting and one blank line around callable/type declarations |
| `./scripts/format-swift.sh --fix` | Apply formatting to manifests, Sources, Tests and the spacing helper |
| `python3 scripts/test-swift-spacing.py` | Verify syntax-aware declaration spacing and preservation of comments/strings |
| `./scripts/test-swift-tool.sh` | Verify CLI adapters, real process I/O and terminal editing without .NET |
| `./scripts/test-swift-bridge.sh` | Verify native Swift adapters and Compiler/Runtime binding integration without .NET |
| `./scripts/install-swift-tool.sh` | Build the CLI package and install/update the native `ges` CLI |
| `./scripts/uninstall-swift-tool.sh` | Remove the owned Swift CLI installation |
| `./scripts/test-swift.sh` | Export C# interoperability fixtures, run native tests, strict shared Conformance and bidirectional numeric text roundtrips |
| `python3 scripts/test-number-text-roundtrip.py` | Verify exact C# ↔ Swift Number/Quantity/Percentage text exchange with deterministic inputs |
| `./scripts/test-swift-performance.sh` | Verify the calibrated Release performance profile |
| `python3 scripts/verify-swift-api.py` | Verify approved public API snapshots and public Swift documentation |
| `python3 scripts/test-swift-api.py` | Verify the documentation gate's positive and negative controls |
| `python3 scripts/test-swift-incremental.py` | Verify added/renamed/removed dependency sources and unchanged-build object reuse |
| `python3 scripts/verify-swift-dependencies.py` | Verify direct target dependencies for imports, including native tests |
| `python3 scripts/verify-swift-bytecode.py` | Verify the shared opcode/operand registry |
| `./scripts/open-swift-xcode.sh` | Configure local build paths and open the Xcode workspace |

Isolated package-consumer, incremental-build and CLI process checks delete their
temporary build trees after success. The latest logs remain in `latest-logs` under
`artifacts/swift-package`, `artifacts/swift-incremental-tests` and
`artifacts/swift/tool-process-tests`, respectively. Failed or interrupted checks
print and retain their workspace for diagnosis. Existing workspaces and reusable
build caches are not automatically deleted.

`test-swift.sh` builds the Debug packages (Syntax, SwiftBridge, Generator, Network,
NetworkSockets and the CLI) in one shared scratch path, `artifacts/swift/packages`, so their
common dependencies compile once; each package resolves only from its `Package.resolved`
(`--disable-automatic-resolution`), because automatic resolution would remove the other
packages' checkouts there and rebuild them. A package that reaches a remote dependency resolves
once while its ignored `Package.resolved` is missing; after a dependency change, run
`swift package resolve` in that package. The Release Conformance package uses
`artifacts/swift/conformance`, shared with the existing test scripts, and its Debug
stack-depth test `artifacts/swift/conformance-debug`, so neither configuration discards the
other's build. Without an argument `test-swift.sh` runs its `packages` and `conformance`
parts in parallel with a log each in `artifacts/swift/latest-logs`, after building both CLIs
once. Other scripts use `artifacts/swift/runtime`, `compiler`, `swiftbridge` and `tool`. Build and
format scripts discover local packages from their manifests, so added packages
participate without duplicating source lists. Formatting excludes generated
artifacts and Xcode's user state. Public SwiftPM consumption uses the root
package and a published version tag. The CLI installer defaults to `$HOME/.local/bin` and supports `--tool-path DIRECTORY`;
see the [CLI guide](GameEventScriptTool/README.md) for installation and updates.

Build/test scripts use the toolchain’s default build system (Swift Build with
Swift 6.4), without changing the public packages’ minimum tool versions.
They regenerate the SwiftPM build plan with
`--disable-build-manifest-caching`. This ensures new, renamed or removed files in
local dependency packages are discovered, including a new Runtime file while
building Compiler. Swift Build (Swift 6.4) discovers them without the option too, but the
native build system of Swift 6.1 and 6.2 does not, and the option costs no measurable time. Compiled objects and module caches remain incremental; no
Clean is performed during installation. Use the same option for manual native
SwiftPM builds after source-structure changes. The incremental CI test exercises
these changes in disposable packages and verifies object reuse on an unchanged build.

Swift CI skips native verification only when all changes are confined to the
website, guides or the explicit root documentation allowlist. Specifications,
Conformance cases, implementation files, scripts, manifests, workflows and unknown
paths still require every check. Manual workflow runs always verify everything;
the required `verify` check fails if change selection fails. Run
`python3 scripts/test-ci-swift-scope.py` to exercise these selection rules.

Local-package and API build directories are cached by OS, architecture, Swift/Xcode
toolchain and build configuration. Tests and symbol extraction still execute on
cache hits. The tagged distribution consumers, root distribution tests and
incremental-build controls always use fresh isolated workspaces. The first run
after a cache miss remains a full build; subsequent runs can reuse dependencies.
Newer revisions cancel obsolete CI runs for the same branch or pull request.

Use Swift 6.1 or newer. The repository-wide verification entry point is
`scripts/verify.sh fast|full|pr|ci`; `full`, required before every commit, runs the
Swift checks below together with the other ports. The complete Swift verification
script additionally uses .NET 10 for independent cross-language binary inputs:

```bash
./scripts/test-swift.sh
python3 scripts/verify-swift-api.py
```

The script checks the explicit opcode/operand registry against C#, builds Swift
in Release, compiles the original Markdown sources natively, and runs the strict
Conformance report. Separately it exports C#-compiled binary inputs and verifies
them against the same Markdown expectations in the Swift Runtime. Those manifests
include both binary SHA-256 and complete Markdown-document SHA-256; no expected
results are exported from C#. Neither Compiler nor Runtime depends on .NET.

Every authored public declaration has a `///` documentation comment, including
properties, initializers, enum cases, protocol requirements and bridge extensions.
These comments are available in Xcode Quick Help and Swift symbol graphs. The API
gate rejects missing or empty comments and comments merely inherited from another
module for handwritten implementations. Compiler-synthesized members are excluded.

The API gate compares all seven library packages' declared exported symbols with
`api/*.approved.txt`. Update snapshots explicitly after reviewing API changes:

```bash
python3 scripts/verify-swift-api.py --update
```

`scripts/test-swift.sh` requires, in Release:

- every supported shared Markdown case to pass with native Swift compilation,
  including expected compilation failures, bytecode constraints, metadata cases
  and source-based GESA snapshots;
- every shared binary case, including canonical runtime-segment comparisons
  against Swift compiler output, malformed inputs, rewrites, fixture execution
  and GESA snapshots of identical binary inputs;
- the performance scenarios to run correctly; measuring them is opt-in. The
  Swift 6.4/macOS 27/Apple M3 Max profile measures cumulative allocations and
  elapsed time, and every warmed dispatch variant must stay at zero allocations.
  See [Performance.md](Performance.md) for scope, references and reproduction;
- independent Runtime verification with C#-compiled inputs, reported separately;
- the native Conformance/adapter/bootstrap tests, including the Markdown bootstrap
  fixtures, compiler ownership/options and resource-limit failure paths.

The [CapabilityMatrix](../../conformance/cross-language/CapabilityMatrix.md)
records the exact corpus identity and report locations.

Run all correctness cases with native Swift compilation, without .NET:

```bash
swift build --package-path implementation/swift/GameEventScriptConformance \
  --scratch-path artifacts/swift/conformance --disable-build-manifest-caching -c release
python3 conformance/runner/main.py run --kind supported --omits editing \
  --output artifacts/swift/conformance-results/ConformanceResults.json \
  --adapter artifacts/swift/conformance/release/ges-conformance-adapter
```

Python writes the canonical `ConformanceResults.json` report. The full test script
also checks all performance scenarios' behavior with native compilation,
without measuring them, in `PerformanceCorrectness.json`. This preserves the old
native compiler corpus coverage on every CI host.
After exporting C# inputs, `python3 scripts/test-swift-runtime.py` verifies their
binary and source-document hashes and writes `RuntimeResults.json`, explicitly
identifying C# compiler inputs. No native compiler fallback is allowed in that run.
Adapter transport tests live in `GameEventScriptConformance/adapter/tests`.
Generated inputs, reports and build products stay under ignored `artifacts`.

## Compile source text

Add `GameEventScriptCompiler` as a local SwiftPM dependency/product in the same
way as Runtime below. The builder accepts texts and optional diagnostic source
names; it performs no file I/O:

```swift
import GameEventScriptCompiler
import GameEventScriptRuntime

let program = try GesProgramBuilder()
    .addScript("""
        module example
        function double(_ value as :Number) be value + value
        on Main(args) { emit ConsoleOut(double(21)) }
        """, sourceName: "example.ges")
    .compile()
let bytes = try program.encode()
// The embedding can save bytes, or load program directly into a Host.
```

Repeated `addScript` calls compile sources jointly. `compile()` can be repeated;
previously returned Programs remain immutable. Debug symbols, source maps and
source archives are included by default. Use `.withDebugInfo(.none)` for compact
output, `.withProgramVersion(...)` to set the portable version, and
`.withSchemas(...)` with `.withImports(...)` for the external types, extensions, handle types and messages
of [schemas](../../specs/PublicApi.md#imports). Runtime bindings remain separate. `GesCompileError.diagnostics` exposes stable phase,
code, symbol and source location. Invalid public options throw API errors.

## Consume the Runtime

Add the package to a local SwiftPM consumer:

```swift
.package(path: "/path/to/GameEventScript/implementation/swift/GameEventScriptRuntime")
```

Add its product to the consuming target:

```swift
.product(name: "GameEventScriptRuntime", package: "GameEventScriptRuntime")
```

Load bytes supplied by the embedding and execute messages:

```swift
import GameEventScriptRuntime

final class Output: GesNativeMessageHandler {
    func handle(_ message: GameEventScriptMessage, context: GesContext) throws {
        // Deliver message.arguments to your product; Runtime performs no I/O.
    }
}

func execute(_ bytes: [UInt8]) throws -> (start: GesStartResult, execution: GesExecutionResult?) {
    let program = try GameEventScriptProgram.read(bytes)
    let host = try GameEventScriptHost.makeBuilder().withRandomSeed(123).build()
    let output = try GesMessageSignature(name: "Done", parameters: ["value"])
    _ = try host.subscribe(output, handler: Output())
    let instance = try host.load(program)
    defer { instance.detach() }
    let startup = try host.start()
    guard host.isReady else { return (startup, nil) }
    try host.receive(GameEventScriptMessage(name: "Start", arguments: [
        GesMessageArgument(name: "value", value: .integer(42))
    ]))
    let result = try host.runToCompletion()
    return (startup, result)
}
```

`executeFrame(opcodeBudget:)` allows bounded stepping and resumption; a frame runs over its budget only to end a
`transaction` block, and its result reports what it executed. The host
retains subscriptions and loaded Programs until explicitly detached; discarding
a handle does not unsubscribe it. Enqueue-time snapshots and dispatch ordering
match the shared Host contract. Configure through `GameEventScriptHost.makeBuilder()`, then build, load all Programs and call
`start()`. Start runs only the initial group; its emitted messages wait for normal
pumping. A later Load with initialization has a pending instance `startResult` until its queued init
finishes. A failed late init removes that instance, its outputs and captured
deliveries without resetting host readiness. See [Host runtime](../../specs/HostRuntime.md) for the full contract.

Programs and collections use immutable Swift value semantics and copy-on-write
storage. Unicode-scalar identity, exact Int64 ranges, Binary64 values, units, and
ordered argument labels follow the shared specifications. VM entry reads
arguments by index; frame/register storage and callback objects are reused.
Callbacks and argument borrows are synchronous and must not be retained.

Runtime sources follow the C# grouping within one unchanged SwiftPM target:

- `Api` contains host/context APIs, diagnostics, messages, extension contracts,
  external type descriptors, random streams, profiling and the immutable Program
  API. `Api/Program` retains the `Binary`, `Bytecode` and `Validation` subfolders.
- `Runtime/Values` contains the shared value representation, maps, numeric/text
  helpers, iterators, builders and borrowed value arguments.
- `Runtime/Vm` contains the virtual machine, linked programs, register outputs and
  literal evaluation. The context calls the existing Host queue operations directly.
- `Runtime/Vm/Opcodes` groups opcode extensions by `Core`, `Math` and
  `Collections`, with one file per opcode entry point and shared algorithms in
  their `Support` subfolders. Simple instructions remain in the inline dispatch
  in `Runtime/Vm/VirtualMachineDispatch.swift`; typed register writes remain in
  `Runtime/Vm/VirtualMachine.swift`.

The context retains a weak reference to its owning Host. No closure delegates, wrapper
objects or argument copies are introduced; register writes and budget checks
retain their direct paths. The folders do not define separate packages or alter
public module names or APIs.

Public SwiftPM consumption uses one repository-root Git dependency after a
version tag has been published; no Swift registry upload is required. See the
[Swift embedding guide](../../docs/guide/Swift.md#add-the-package). The individual
packages can also be consumed by local path for development.

## Native Swift integration

The optional [SwiftBridge guide](GameEventScriptSwiftBridge/README.md) provides
examples for closure subscriptions, ordered message arguments, strict native
value conversion, extension registries, KeyPath-based external types and the
synchronized Host runner. Its library uses Runtime plus an internal SwiftSyntax-based build-time macro target; compiler stores
use Runtime's declarative interfaces. Existing portable protocols remain usable
without any Bridge dependency.

### Declaration spacing

Swift formatting uses a 250-character target width and respects existing line
breaks. Deliberately multiline function bodies remain multiline; compact bodies
may stay on one line. This also preserves existing breaks elsewhere.
`lineBreakBeforeEachArgument` places each parameter/argument on its own line
when a list wraps; fitting lists may remain on one line. Functions, methods, initializers, deinitializers,
subscripts and type declarations (including extensions) are separated from
neighbouring items by exactly one blank line. Documentation comments and
attributes stay with their declaration; no blank line is inserted immediately
after an opening brace. Consecutive stored properties remain grouped.

`swift-format` controls wrapping and maximum blank lines. The formatting script
also uses the active toolchain’s SwiftParser/SwiftSyntax modules to enforce
declaration spacing without rewriting string contents. Its compiled helper is
cached under `artifacts/swift/formatting`; it adds no package dependency. Both
formatting and the helper’s regression controls run in Swift CI.

## Explicit message JSON exchange

The Runtime provides explicit JSON members for optional product transport:
`message.ToJson()`/`GameEventScriptMessage.FromJson(json)` in C#, or
`message.json()`/`GameEventScriptMessage(json:)` in Swift; `GesValue` offers the
same pair for a standalone value. Decoding reconstructs immutable data and never runs Record or
native constructors. External objects export as typed Record snapshots. Local
Publish does not serialize; configure encoding explicitly at your I/O boundary.
The [message format](../../specs/MessageFormat.md) defines the envelope and errors.

The CI API gate uses `python3 scripts/verify-swift-api.py --reuse-local-builds`
after `test-swift.sh`. SwiftPM refreshes the existing Release conformance, Bridge and
Syntax builds before fresh symbol extraction; approved snapshots and
documentation checks are unchanged. Without this option, the API gate retains
its independent per-package Debug builds.

Swift CI runs isolated tagged-package consumers in parallel with native tests,
Conformance and API verification. The required `verify` job aggregates native,
distribution and Linux Syntax results and rejects failed scope selection or
unexpected skipped jobs. Clean consumer build directories remain uncached.

Known Card Lab browser assets can skip native Swift CI because the Website
workflow still builds and tests the native example and WASM application. New
files, build scripts, package manifests and Swift sources require full native
verification; manual workflow runs always select every check.

The shared verification script also runs bounded, deterministic `.gesb` reader
mutations through the existing C# and Swift adapters without additional builds.
See [Binary reader fuzzing](../../conformance/cross-language/BinaryReaderFuzz.md)
for seeds, resource limits, watchdogs and failure reproduction.

Generated valid-program [roundtrip properties](../../conformance/cross-language/BinaryRoundtripProperties.md)
use the same already-built probes. An independent V1 encoder checks exact field
preservation and canonicalization, followed by actual C# ↔ Swift binary exchange.
