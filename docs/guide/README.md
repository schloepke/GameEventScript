<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Game Event Script guides

This directory contains non-normative learning material: introductions, tutorials, recipes, examples, and integration guidance.

Guides optimize for understanding and may omit edge cases. Exact behavior is defined only by the documents linked from the [documentation index](../README.md). A guide must not introduce syntax, API behavior, or runtime guarantees that are absent from the owning specification.

## Start here

- [Learn Game Event Script](Language.md): run a script, work with values and
  collections, and connect message-driven rules.
- [Embed GES in C#](CSharp.md): install packages, compile a rule, receive its
  output and manage the host lifecycle.
- [Embed GES in Swift](Swift.md): add SwiftPM products, run the same rule and
  bind native data.

These guides track the development checkout. Unreleased features are marked;
consult the [changelog](../../CHANGELOG.md) when targeting a published release.

## Data files and schemas

> **Since: 0.5.0**

- [GES documents](../../specs/Documents.md) (`.gesd`) hold configuration and content
  written like GES literals. The [C#](CSharp.md#read-data-documents) and
  [Swift](Swift.md#read-data-documents) guides show how to read them.
- [Describe data with schemas](Schemas.md) (`.gess`) builds a data format step by step: ranges and
  steps, messages and message sets, binding, the hash and document checks.
- [Connect a client and a server](Network.md) declares a `network`, connects two sides in one
  process and over TCP or WebSocket, and sends records between them.
- [Refer to host objects with handles](Handles.md) (**Since: Unreleased**) declares handle types in a schema, uses
  them in scripts, resolves their state in C# and Swift, and writes them in documents and with refs.
- [Keep and change state with stores](Stores.md) (**Since: Unreleased**) declares internal stores, changes them
  with transactions, reacts to changes and takes change requests from other hosts.
- [Build a project with a build file](Build.md) (**Since: Unreleased**) writes the generate, check and compile
  commands of a project into `build.gesd` and runs them in order with `ges build`;
  `ges launch` starts a server and its client together.

## Instruction-level experiments

- [Inline assembly](InlineAssembly.md): explicit instructions, register scopes,
  symbolic calls and the runnable experiment.

## Distribution

- [Platform support and release evidence](distribution/Platforms.md) distinguishes
  Conformance, package consumption and native CLI verification by target.
- [Library packages and releases](distribution/Packages.md) describes public
  NuGet/SwiftPM products, Xcode consumption and the shared release procedure.
- [C# distribution](distribution/CSharp.md) describes reproducible NuGet,
  symbol, and DLL artifacts, the Unity DLL path, and the guarded release
  workflow.
- [CLI tool](../../implementation/csharp/GameEventScript.Tool/README.md)
  describes the current `dotnet ges` entry point and local .NET tool installation.

The [Swift CLI guide](../../implementation/swift/GameEventScriptTool/README.md)
describes the native `ges` command, installation and terminal console.

## Clean build outputs

```sh
./scripts/clean.sh --dry-run          # Preview directories and file-data sizes.
./scripts/clean.sh                   # Delete all known repository build outputs.
./scripts/clean.sh --artifacts-only   # Delete only artifacts (also accepts --dry-run).
./scripts/clean.sh --stale --dry-run  # Preview stale items below artifacts.
./scripts/clean.sh --stale            # Delete only stale items below artifacts.
./scripts/clean.sh --budget           # Size of artifacts and its largest folders.
```

The script requires Python 3 and works from any directory. It removes `artifacts`,
root-level `bin`/`obj`/`TestResults`/`.build`, C# `bin`/`obj`/`TestResults` directories,
SwiftPM `.build` directories, and the `bin`/`obj`/`TestResults`/`.build` directories below `examples`. The examples
build into `artifacts`; a `.build` there holds the index an editor creates when it opens an example package. This includes generated packages, reports,
benchmark runs, local tool installations and Xcode outputs stored under `artifacts`.
Build and test scripts recreate their outputs on the next run.

Tracked content makes cleanup fail before any deletion. Symbolic output-directory
links are skipped, and links inside deleted outputs are never followed. Sources,
Conformance fixtures/references, Git data, `.swiftpm`/IDE configuration, global
package caches and tools installed outside this repository remain intact. Stop
running builds, tests and Xcode indexing before cleaning. If a directory becomes
nonempty during deletion, cleanup retries up to three times. Persistent failures
are reported with a nonzero exit status after the other output directories have
been processed; they are never counted as successfully removed. Verify cleanup safety with
`python3 scripts/test-clean.py`; these tests use disposable directories.

`scripts/artifacts_layout.py` lists every folder below `artifacts` that a current script, build, test or workflow
writes, with its owners and kind (reusable build cache, latest output, disposable workspace, release output, design
notes). `--stale` removes what that list does not name and the retained verification workspaces older than seven days
(`--max-age-days`); unlisted items changed within the last 24 hours (`--grace-hours`) are listed, not removed. Release
outputs and `artifacts/design` are never touched. `scripts/verify.sh full` (and `pr`, `ci`) removes stale items before
its checks; `fast` only warns. Every tier ends with the size of `artifacts` and warns above
`GES_ARTIFACTS_BUDGET_GB` (default 10).
