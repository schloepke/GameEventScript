<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Platform support and release evidence

For 0.6.0, support is scoped to the product and verification level below.
The tables describe the configured checks, not a claim that an unreleased
candidate has already passed them. A release must retain successful evidence
for its exact source commit before claiming the corresponding support.

**Conformance** verifies the shared language/runtime contract. **Consumer**
checks build and run applications using the distributed packages. **CLI** checks
execute the relocated tool on its native platform. A CLI smoke test or a
successful library build is not full Conformance on that platform.

## Libraries and development toolchains

| Product | Declared package contract | CI host and toolchain | Verification |
| --- | --- | --- | --- |
| C# Runtime, Compiler, CSharpBridge, Syntax, Generator, Network, Network.Sockets | .NET Standard 2.1; Network.Sockets .NET 8 | Linux x64, `ubuntu-latest`; SDK **10.0.404**, .NET **8.0.x** runtime | Full C# Conformance and native tests, allocation gate, .NET 8 package consumers, reproducibility: [C# CI](../../../.github/workflows/csharp-ci.yml), job `verify` |
| Swift Runtime, Compiler, SwiftBridge, Syntax, Generator, Network, NetworkSockets | Swift tools **6.1**; root package declares macOS **10.15**, iOS **13**, tvOS **13**, watchOS **6** | macOS ARM64, `macos-15`; runner-provided Swift/Xcode, exact Swift identity recorded in the job log | Native Swift Conformance, C# binary interoperability, native tests and API checks: [Swift CI](../../../.github/workflows/swift-ci.yml), parallel jobs `native-packages` and `native-conformance`; fresh tagged package consumers and root tests: job `distribution` |
| Swift Runtime, Compiler, Generator, Syntax, SwiftBridge, Network, NetworkSockets, CLI on Linux | Swift tools **6.1** | Linux x64, digest-pinned `swift:6.4.0-jammy` container, the image of the static Linux CLI | Native Swift Conformance of the supported corpus, Syntax, Generator, SwiftBridge, Network and NetworkSockets tests, CLI process and terminal checks, WASI and Android builds of the root package: Swift CI job `linux` |
| Swift libraries at the minimum toolchain | Swift tools **6.1** | Linux x64, digest-pinned `swift:6.1` and `swift:6.2` containers | Syntax tests, Debug builds of every library package and a consumer of the root package that imports every product: Swift CI job `linux-minimum` |

The pinned .NET SDK is defined in [global.json](../../../global.json).
Swift's package tools version is a manifest requirement, not a claim that every
product is tested with every Swift compiler from 6.1 onward. The Apple deployment
targets likewise do not mean that tests run on macOS 10.15 or on iOS, tvOS or watchOS. The local Runtime,
Compiler and Syntax packages have no explicit Apple platform floor;
the public root package contains the Bridge, while the CLI is a separate package. See
[Package.swift](../../../Package.swift) for the actual distribution contract.

The complete Swift corpus is checked on macOS ARM64 and Linux x64; the cross-port comparisons, which need the C#
tools, run on macOS. The complete C# corpus is checked on Linux x64. Other hosts below have narrower package/CLI
verification. Swift Package Index results are additional build observations,
not substitutes for these checks. Unity, iOS, Android, Windows Swift and other
embeddings have no dedicated full Conformance jobs and are not independently
qualified by this matrix. Portability of the core does not establish those
platforms' integration, threading, AOT or deployment behavior.

## Standalone CLI downloads

These archives include their runtime requirements and do not require an installed
Swift or .NET SDK. The [CLI distribution workflow](../../../.github/workflows/cli-distribution.yml)
builds each target and executes its relocated archive before the `verify` job
accepts the complete set.

| Implementation / target | Native verification host | Build toolchain |
| --- | --- | --- |
| C# `win-x64` | `windows-2022` | .NET SDK 10.0.404 |
| C# `win-arm64` | `windows-11-arm` | .NET SDK 10.0.404 |
| Swift `osx-x64` | `macos-15-intel` | Runner-provided Swift/Xcode |
| Swift `osx-arm64` | `macos-15` | Runner-provided Swift/Xcode |
| Swift `linux-x64` | Plain Ubuntu 22.04 x64 container on `ubuntu-22.04` | Swift **6.4.0**, matching Static Linux SDK |
| Swift `linux-arm64` | Plain Ubuntu 22.04 ARM64 container on `ubuntu-22.04-arm` | Swift **6.4.0**, matching Static Linux SDK |

The Linux compiler container and SDK are pinned by digest/checksum in the
workflow. Linux smoke checks run without Swift or .NET installed. The supported
macOS download baseline is macOS 15; package deployment targets do not lower
that tested download baseline. Other Linux distributions are not verified by
these Ubuntu checks. Archive safety, complete target coverage and revision-bound
verification receipts are enforced by the distribution scripts; publication is
a separate guarded step. See [CLI downloads](Tools.md).

## NuGet CLI tools

The portable `GameEventScript.Tool` targets .NET 8. The AOT tool family supplies
six native RIDs; installation uses .NET SDK 10 or newer. Its native package
checks are separate from the standalone downloads above.

| Package target | Native package consumption host |
| --- | --- |
| Portable tool | `ubuntu-22.04` x64 |
| `win-x64` | `windows-2022` |
| `win-arm64` | `windows-11-arm` |
| `linux-x64` | `ubuntu-22.04` |
| `linux-arm64` | `ubuntu-22.04-arm` |
| `osx-x64` | `macos-15-intel` |
| `osx-arm64` | `macos-15` |

[C# Tool Packages](../../../.github/workflows/csharp-tool-packages.yml) uses
SDK 10.0.404 and .NET 8.0.x, builds and consumes each target in job `package`,
and validates the complete release set in `verify`. Linux AOT targets are glibc
targets, not musl/Alpine targets. Native package consumption is not a full corpus
run on every RID.

## WebAssembly

The [Website workflow](../../../.github/workflows/website.yml), job `card-game`,
builds and tests the Card Lab with pinned Swift **6.4.0** and its matching WASM
SDK, plus Node **24**. Pins live in
[setup-wasm.py](../../../examples/card-game/scripts/setup-wasm.py); CI passes
`--download`, while local builds may use an installed toolchain with its matching SDK.
This verifies the Card Lab's embedding and WASM execution, not every browser.

> **Since: 0.6.0** — WASI builds of the root package

Every library product of the root SwiftPM package builds for WASI. Swift CI job
`linux` installs the same pinned SDK into its `swift:6.4.0-jammy` container and
builds the root package with [build-swift-wasm.py](../../../scripts/build-swift-wasm.py);
locally the script uses an installed Swift.org toolchain with its matching Wasm SDK.
It is a build check: only the Card Lab executes GES under Wasm. WASI has no threads
or Dispatch, so `GesBridgeHostRunner` is absent there and an embedding pumps the
Host itself. SwiftNIO SSL does not build for WASI, so `GameEventScriptNetworkSockets`
is empty there; the Network session core and its simulator are available. Safari/Chrome UI checks performed locally are
not an automated browser support matrix. There is no distributed WASM CLI.

The Swift Package Index also built 0.6.0 for Wasm successfully. wasm32 has a 32-bit `Int`. After 0.6.0, a quantity
factor beyond Int32 briefly broke the Syntax build for Wasm in development; it is fixed, and a one-off run of the
supported corpus through a wasm32 Conformance adapter passes after the 32-bit fixes listed in the
[changelog](../../../CHANGELOG.md). That run is not a CI job; CI only builds for WASI.

## Apple platforms other than macOS

> **Since: Unreleased** — declared iOS, tvOS and watchOS minimums

The root package and the local SwiftBridge and NetworkSockets packages declare iOS **13**, tvOS **13** and watchOS **6**
beside macOS **10.15**; visionOS uses the default of SwiftPM and Xcode. `GameEventScriptNetworkSockets` uses Swift
Concurrency (`Task`, `CheckedContinuation`, `withTaskCancellationHandler`), which these versions introduce. No CI job
builds or tests these platforms, and no Conformance runs on them; the distribution job only checks the declared set.

0.6.0 declared only macOS 10.15. The Swift Package Index reported failed iOS, tvOS and watchOS builds of 0.6.0 with
Swift 6.2 and 6.3 (Xcode 26), only in `GameEventScriptNetworkSockets`, with errors such as `'Task' is only available in
iOS 13.0 or newer`: without a declaration Xcode 26 builds for its toolchain minimums iOS 12, tvOS 12 and watchOS 5.
Its Swift 6.4 (Xcode 27) builds and those for visionOS, Linux, Wasm and Android succeeded. 0.6.0 stays as released;
building it for these platforms needs Xcode 27 or newer.

Locally, with Xcode 27.3, every library product of the root package builds with `xcodebuild` for generic iOS, tvOS and
watchOS (arm64 and arm64_32). Xcode 27 supports no deployment target below iOS 15, tvOS 15 and watchOS 9 and raises
lower declarations to these, so the Xcode 26 failure cannot be reproduced with it; `swift build --triple
arm64-apple-ios12.0` sets the deployment target itself and fails with Xcode 27's supported-range error. Apple Watch's
arm64_32 has a 32-bit `Int` like wasm32, so the 32-bit fixes apply there too.

## Android

> **Since: 0.6.0** — Android builds of the root package

Every library product of the root SwiftPM package, including `GameEventScriptNetworkSockets`,
builds for Android with the Swift SDK for Android of the exact toolchain version and an
Android NDK r27 or newer. Swift CI job `linux` installs the pinned 6.4.0 SDK and NDK
**r30** into its `swift:6.4.0-jammy` container and builds the root package for
`aarch64`, `x86_64` and `armv7` at API level 23 with
[build-swift-android.py](../../../scripts/build-swift-android.py). Locally the script uses
an installed Swift.org toolchain with its matching SDK and, when the SDK is not set up yet,
links `ANDROID_NDK_HOME` or the newest NDK of the Android SDK (for example Android
Studio's). It is a build check: no test runs on an Android device or emulator.

## Release qualification

For each release candidate, record the revision, workflow run links, actual
toolchain versions and any limitations in the release validation evidence:

1. Require successful **C# CI / verify** and a full **Swift CI / verify** run on main for the release commit
   (the publication jobs check this themselves through `scripts/require-verified-release.py`),
   including `native-packages`, `native-conformance`, `distribution`, `linux` and `linux-minimum`. A documentation-only
   skipped native run does not qualify a release; dispatch Swift CI manually to
   force the full checks.
2. Run **C# Release Candidate** with publication disabled. Its package and
   [release-upgrade checks](../../../conformance/cross-language/ReleaseUpgrade.md)
   must succeed. Require all native **C# Tool Packages** targets and their
   aggregate `verify` result.
3. Run **CLI Distribution** with the intended version and publication disabled;
   require its complete `verify` result. Require **Website / card-game** for the
   Card Lab shipped from the same revision.
4. Require the separate [performance and allocation evidence](Performance.md)
   for both implementations; hosted correctness checks do not replace measured
   regression checks.
5. Review this matrix against the manifests, pinned SDKs and workflow matrices.
   Add a corresponding build-and-execute job before declaring a new target
   supported. Record moving runner/toolchain versions rather than treating a
   runner label as a compiler pin. Missing, cancelled or failed required evidence
   blocks the corresponding release claim.

Path-filtered PR jobs may not run on every commit. Dispatch the affected
workflows on the final candidate when evidence is absent; previous-revision
success is not sufficient. These requirements reuse existing checks and add no
native Swift work to ordinary PR CI. Performance measurements use separate,
hardware-matched profiles and do not expand this platform support matrix.
