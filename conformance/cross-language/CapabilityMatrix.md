<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Cross-language capability matrix

This matrix records implementations for the exact shared corpus identified by
their attached result artifacts. A check means the capability passed all cases
that require it. A circle means that no accepted result exists yet. Unity uses
the C# DLL and is not a separate language implementation; its arrow does not
claim that Unity integration testing has already been completed. The Swift column uses strict native compilation and execution results; separate
Runtime checks also verify interoperability with C# compiler output.

| Class | Capability | C#/.NET reference | Unity via C# DLL | Swift | TypeScript client | Kotlin | Go | Rust | C++ |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Core | `compiler` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Core | `program-binary` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Core | `host` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Core | `vm` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Core | `message-api` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Core | `value-api` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Core | `document-api` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Core | `schema-api` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Core | `network-api` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Core | `external-types` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Core | `native-handlers` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Core | `publish-sink` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Core | `observer` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `performance` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `bytecode-snapshot` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `literal-parsing` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `external-values` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `network-datagram` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `network-encryption` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `network-client-stores` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `network-server-end` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Optional | `network-resume` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Optional | `network-store-views` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Optional | `network-leases` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Optional | `network-id-values` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Optional | `network-id-spelling` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `schema-values` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Optional | `schema-computed` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Optional | `change-bases` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Optional | `lazy-records` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `message-derivation` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `temporal` | ✅ | ↪ | ✅ | ✅ | ○ | ○ | ○ | ○ |
| Optional | `commit-writer` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `extension-check` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `external-declarations` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `function-calls` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `message-check` | ✅ | ↪ | ✅ | — | ○ | ○ | ○ | ○ |
| Optional | `editing` | ✅ | ↪ | — | — | ○ | ○ | ○ | ○ |

The TypeScript column is the client subset in `implementation/typescript`: a dash
marks a capability outside it, which its adapter does not advertise, so the runner
selects none of its cases. It advertises `value-api`, `message-api`, `network-api`,
`network-server-end`, `network-resume`, `network-store-views`, `network-leases`, `network-id-values`, `schema-values`,
`schema-computed`, `change-bases` and `temporal` and omits the optional
capabilities its client deliberately lacks; the two network capabilities belong to the server side, which a server end
recorded from C# stands in for, while the client presents and resumes its sessions itself. Verified on 2026-12-21 (Node.js 26, macOS arm64) with `scripts/test-typescript.sh`: `valueApi` 86
cases, 33 passed and 53 skipped for `literal-parsing` (34), `external-values` (14) and `lazy-records` (5);
`messageApi` 199 cases, 180 passed and 19 skipped for `message-derivation` (19) and `lazy-records` (2); `networkApi` 343 cases against a server recorded from C#, 311
passed and 32 skipped for `network-datagram` (15), `network-encryption` (17), `network-client-stores` (3) and `network-id-spelling` (1); `schemaApi` 2,111 cases, the
347 codec, change base and date and time codec cases passed against generation layouts exported from C# and 1,764
skipped for `schema-api` (1,763) and `lazy-records` (1). No case failed or ended with an error. C# and Swift answer the codec
and change base cases through `schema-api`, which contains them.

Required Core support may never be represented by a skipped case. A port may
omit an optional capability during development, but it must then advertise that
omission and skip exactly the affected cases with the stable runner code. The
checked-in C# reference is the initial all-capabilities reference.

Swift was verified on 2026-09-23 (Release, Swift 6.4, macOS arm64) against
96 documents and 1,679 cases with corpus SHA-256
`882A371D19AC9D218713FA04D1EBCC8E32CCBA40E16F65AC85D444D3249713C6`.
The hardware-independent native report passes **1,648 cases**, with **zero errors
or failures** and **31 optional performance measurements skipped**. The last
calibrated performance run passed all 31 measured workloads. All Core capabilities and the
optional GESA snapshots pass. The test adapter also executes those 31 scenarios'
behavior through native compilation, giving **1,679/1,679 behavior checks**.
Compiler coverage includes 172 expected compilation failures, 15 bytecode
constraint cases, three metadata cases, eleven source-based GESA snapshots and canonical runtime
segment comparisons against shared binary fixtures. Four additional GESA snapshots
compare dumps of identical binary fixtures, independently of compiler optimization.

Separate Runtime verification passes **1,363/1,363** cases:

| Scope | Passed | Input / oracle |
| --- | ---: | --- |
| Script scenarios | 1,246 | C#-compiled `.gesb`; original Markdown runtime assertions |
| Expected link errors | 4 | C#-compiled `.gesb`; original Markdown diagnostics |
| Binary codecs, validation, fixture execution and fixture GESA snapshots | 71 | Shared canonical/invalid binaries and Markdown |
| GESA dumps | 11 | C#-compiled Programs; shared GESA snapshots |
| Performance-scenario behavior | 31 | Runtime correctness only; no measurement/profile acceptance |

Runtime-only verification covers host dispatch/lifecycle, VM behavior, extensions,
external callbacks, observer traces, limits, and private random state. The
measured Swift profile is `swift-6.4-release-macos27-arm64-m3max`, qualified on
Apple M3 Max/Swift 6.4 in Release, calibrated on macOS 26.6.2 and kept for the
same machine on macOS 27.0.1. All sixteen warmed dispatch cases
measure zero cumulative requested bytes and zero allocation events. Text and
payload budgets are profile-specific; C# numbers are not transferred to Swift.
The [performance guide](../../implementation/swift/Performance.md) defines scope
and calibration. The three portable library packages and the optional SwiftBridge
have separate approved public API snapshots.

The generated [performance baseline matrix](../../artifacts/conformance/PerformanceMatrix.md)
shows C# and Swift references per case in separate time and allocation tables,
with normalized units and explicit gaps where a profile has no measurement.
Refresh it from the shared corpus using
`ruby --disable-gems scripts/write-performance-matrix.rb`.

The [Swift verification script](../../scripts/test-swift.sh) uses the independent
Python runner and internal Swift adapter. It emits the
[strict result](../../artifacts/swift/conformance-results/ConformanceResults.json)
and separate [Runtime JSON](../../artifacts/swift/conformance-results/RuntimeResults.json)
with C# compiler inputs. Generated inputs and reports remain below ignored
`artifacts`. Swift CI attaches these reports as its `swift-conformance` artifact.
The profile-matched [measured full report](../../artifacts/swift/measured-conformance/ConformanceResults.json)
retains instrumentation evidence and is produced separately by selecting
`--performance-profile swift-6.4-release-macos27-arm64-m3max` in the Python runner.
Ordinary verification selects all correctness cases; measured performance remains
a separate profile-specific gate. See [Swift performance](../../implementation/swift/Performance.md).

The [native Swift CLI](../../implementation/swift/GameEventScriptTool/README.md)
provides `ges compile/check/run/dump`, the `document` and `schema` commands and the
interactive event console. CLI
argument/file/terminal adapters are verified separately by
`scripts/test-swift-tool.sh`; they do not introduce additional Core capabilities
or change the shared corpus counts above. C# and Swift CLI binaries can execute
each other's `.gesb` output.

The optional [SwiftBridge](../../implementation/swift/GameEventScriptSwiftBridge/README.md)
adds native Swift adapters on top of the existing Runtime protocols. Its native
tests and Compiler/Runtime integration tests run through `scripts/test-swift-bridge.sh`
and the full Swift CI script. These adapter checks do not add Core capabilities
or alter the shared corpus counts.
