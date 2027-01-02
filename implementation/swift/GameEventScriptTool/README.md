<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Native Swift CLI

Install the published CLI on macOS 15+ or Linux (ARM64/x64) through Homebrew:

```sh
brew install schloepke/gameeventscript/ges
```

See [CLI installation and downloads](../../../docs/guide/distribution/Tools.md)
for updates, uninstalling and direct release archives. No Swift SDK is needed
for these installations. The build instructions below use a repository checkout.

`GameEventScriptTool` is a separate SwiftPM executable package. It installs `ges`
and depends on the local Syntax, Runtime, Compiler and Generator packages, Foundation, and a small
POSIX terminal adapter. It has no .NET or third-party package dependency.
Runtime and Compiler remain independent of terminal and filesystem services.

## Build, install and update

Use Swift 6.1 or newer on macOS 13 or newer, or on Linux. The CLI package requires
macOS 13, the target the SDK's Swift runtime libraries are built for; this minimum
applies only to the executable package. On macOS, `install-swift-tool.sh` builds for
macOS 15 like the release archives, so the installed `ges` needs macOS 15 or newer.
macOS is verified by the native tests and real pseudoterminal checks; Linux uses
the same POSIX adapter.

From the repository root:

```sh
./scripts/install-swift-tool.sh
ges --version
ges --help
```

The installer builds the CLI package and its dependencies in Release and installs a standalone
executable in `$HOME/.local/bin`. Add that directory to `PATH`. Run the same
script after changing or pulling sources to update it. It does not run tests.
An installation can be relocated without any resource bundle or repository;
the GES/GESA syntax grammars are embedded in the executable. The platform's Swift
runtime libraries are still required where they are not supplied by the OS.

For an isolated installation, including paths with spaces:

```sh
./scripts/install-swift-tool.sh --tool-path ./artifacts/swift/tool/install
./artifacts/swift/tool/install/ges --help
./scripts/uninstall-swift-tool.sh --tool-path ./artifacts/swift/tool/install
```

Relative paths use the caller's working directory. With no options the uninstall
script removes the current user's default installation. An absent installation
is a successful no-op. The scripts retain other tools and the installation
directory. A SHA-256 ownership marker protects an unrelated or modified `ges`
from replacement or removal; the Apache-2.0 license is installed alongside it.
If an older C# tool still owns `ges`, update it with
`./scripts/install-csharp-tool.sh` first, or select a different Swift tool path.
The current tools coexist as `ges` (Swift) and `dotnet ges` (C#). The
[language server](../../../docs/guide/Editors.md) for editors is part of `dotnet ges` only.

Without installing:

```sh
swift run --package-path implementation/swift/GameEventScriptTool \
  --scratch-path artifacts/swift/tool --disable-build-manifest-caching --configuration release ges --help
```

## Commands

The [CLI command contract](../../csharp/GameEventScript.Tool/README.md)
applies to both implementations. Substitute `ges` for `dotnet ges` in its
examples. Diagnostic wording and compiler instruction counts can differ;
stable diagnostic codes, exit statuses and script behavior have the same meaning.

```sh
ges compile game.ges
ges compile handlers.ges definitions.ges -o build/game.gesb --verbose
ges check "scripts/*.ges"
ges dump build/game.gesb --addresses
ges document check data/drive.gesd
ges document check content/hulls.gesd content/units.gesd --schema units.gess
ges document check content/all.gesd --schema units.gess --store @Hull
ges document check saves/tides.gesd --program tides.ges
ges document format data/drive.gesd --color
ges format scripts schemas data
ges format --check .
ges document format views/main.gesd --schema ui-view.gess --blocks
ges store export content/hulls.gesd content/units.gesd --schema units.gess -o stores.json
ges build verify programs --keep-going
ges build --plan dist --param worldWidth=2km
ges launch local --port 47100 -- --fullscreen
ges launch dev --watch
ges schema check bot.gess
ges schema dump bot.gess --root Bot --param worldWidth=5000m --param worldHeight=5km --data data.bin
ges schema dump bot.gess --root Bot --param worldWidth=5000m --param worldHeight=5km --data delta.bin --baseline record.bin
ges schema layout world.gess --root Bot --root Fleet --param worldWidth=2000m -o wire.layout.json
ges schema generate world.gess --root Bot --param worldWidth=2000m --language swift --namespace Wire -o Bot.swift
ges schema generate network.gess --root Game --param worldSize=2km --language typescript -o game.ts
ges run game.ges --args 12 Hello 34
ges run first.gesb second.gesb -- 12 Hello --color
ges run game.ges --scenario scenario.ges --seed 42
ges run game.ges --schema store.gess
ges run --interactive --color
```

`compile` and `check` compile all supplied source documents together, preserving
input order. Filename wildcards expand in scalar order and duplicate paths are
included once. `check` writes no binary and executes no handlers. `compile`
includes debug symbols, source map and source archive unless `--no-debug` is used.
Multiple source files require an explicit output path. Outputs are replaced only
after successful compilation or decoding; output directories are created as needed.

`run` accepts source files or independently loaded `.gesb` files, including files
produced by the C# compiler. It loads every initial Program, calls `start()` for the complete group, then drains
its queued messages before sending `Main(args)`. A failed initial Start discards
queued startup outputs and prevents Main. All arguments from `--arg`, `--args` and
`--` are Text values in one List. `--args` ends at the next option; everything
following `--` is an argument. Missing Main is an error, not an implicit REPL.
`--scenario` replaces Main with a separately compiled scenario. `--interactive`
replaces it with an event console; these modes accept no Main arguments.

The native handlers are `ConsoleOut(...)`, `ConsoleErr(...)` and `ErrorCode(code)`.
Console values concatenate without separators and end with a newline. ErrorCode
accepts 0–255 or `nothing` to reset to zero; the last delivered code wins without
stopping execution. Runtime/CLI failures override it with 1; invalid command-line
usage returns 2. Diagnostics, event traces and run summaries go to stderr.
`compile`, `check` and `run` report every error of all sources on stderr, and the warnings among them in the same
[order](../../../specs/Diagnostics.md#order-of-the-findings) as `path(line,column): warning code: message`, also with `--quiet`; warnings alone leave exit code
and stdout the same, and `--scenario` and `--interactive` print none (Since: Unreleased). `--ranges` of `compile` and `check` also prints where each
finding ends, `path(line,column,endLine,endColumn)` (Since: Unreleased).
They include the findings of the [message checks](../../../specs/Language.md#message-checks), as `--messages off`, `warn` or `error` says ([checked messages](#checked-messages)).
Compilation/check reports and ordinary dumps go to stdout.

`schema generate --language typescript` exports every type, so `--access` there only prints
`warning cli.ignoredAccess: --access has no effect for TypeScript, whose generated modules export every type.` to
stderr. TypeScript wire code for a network whose client owns stores prints `schema: warning generate.clientOwnedStore: ...`
to stderr, since the TypeScript client answers those stores as an owner without objects. Both keep the exit code 0, and
the C# CLI prints the same text.

`document check` reads GES documents and reports [every error](../../../specs/Documents.md#all-errors) of each as
`path(line,column): error document.code: message` (*Since: Unreleased*; before, the first), and with `--schema <file.gess>`
also checks each document against the schema its header names. Store files (`:Store(@Type, ...)` headers, with
`--schema` or `--program`) are read together as the roots of one store read, of every type their headers name or only of
the types of `--store @Type` (repeatable), where a line `path(line,column): note: The entry is declared here.` follows an
error about a [name in another entry](../../../specs/Schemas.md#names-in-another-entry) or a
[restricted handle](../../../specs/Schemas.md#restricted-handles); the internal types of a `--program` Program are read as its host loads them.
A document whose header names the state of a type read as a store is read after the stores as a
[state document](../../../specs/Documents.md#state-documents), its references naming their entries, and `--param
name=literal` binds the parameters of the schemas of `--schema` (Since: 0.7.0). `document format` prints a document in its [layout](../../../specs/Layout.md), which keeps
comments and line breaks, or writes it with `-o`; with `--schema` it first checks a document with a header against its schema. `--blocks` (with `--schema` or a
built-in schema) prints the document anew, with the records of schemas with a block form as blocks wherever they read back as the same records, and refuses one
with comments (`format.comment`). Both behave like
the C# commands documented in the C# CLI README. Store files, the files they import and documents of the state of a handle
type that `--schema` or `--program` declares may be as large as a host with default limits loads them, every other document of
`document check` as large as `GesDocument(parsing:)` reads; `:show` and the check of `document format` take every document up to the larger
limits (Since: Unreleased).

`ges format` lays out scripts, schemas and documents in place, files or whole directories, and `--check` only names those that are not
formatted. Settings come from `.editorconfig` or options such as `--indent-size` ([Layout](../../../specs/Layout.md), Since: Unreleased).

A header that names one of GES's own schemas, today the [build file](../../../specs/Build.md) schema `:GesBuild`, is
checked against it without `--schema` (Since: 0.7.0), so `ges document check build.gesd` checks a build file;
`document format` and the console's `:show` use them too, and a schema of `--schema` with the same name comes first.
`ges schema builtin` lists the built-in schemas and `ges schema builtin GesBuild` prints the source, as `ges.cli`, `ges.geometry` and `ges.host` print those of the
[modules](../../../specs/Schemas.md#modules-of-ges) that scripts import (Since: Unreleased). Only GES's own
schemas may declare names that begin with `Ges` and an uppercase letter (`schema.reservedName`); the CLI reads a `.gess`
file as GES's own when its text is a source it embeds. See [Built-in schemas](../../../specs/Build.md#built-in-schemas).

`build` runs the steps of a [build file](../../../specs/Build.md#running-a-build) in dependency order
(Since: 0.7.0): the CLI steps in process, `run` steps through `posix_spawn` in a process group of their own (Ctrl-C
kills it and exits with 130), `copy` steps and `headers` steps, which check that files hold the lines of a header
([Headers steps](../../../specs/Build.md#headers-steps), Since: Unreleased), with `--check`, `--plan`, `--keep-going`, `--force`, `--param` and
`--set`, `{variables}` from `build.local.gesd`, and skips the steps that are up to date by the keys in
`.ges-build/state.json` ([Incremental builds](../../../specs/Build.md#incremental-builds)), but not one that printed warnings (Since: Unreleased); `imports` and `open` of its `scripts` and `compile` steps
are the options `--import` and `--open` ([imports of scripts](../../../specs/Build.md#imports-of-scripts), Since: Unreleased); it prints the same text as
`dotnet ges build` apart from durations; `python3 scripts/test-cli-build.py --swift artifacts/swift/packages/debug/ges` checks it against the
shared expectations. See the C# CLI README.

`launch` builds a [launch's](../../../specs/Build.md#launches) target incrementally (`--force` runs every step) and
starts its processes together (Since: 0.7.0), each through `posix_spawn` in a process group of its own, with prefixed output lines, parameters, flags and
the rest of the command line (a `.gesd` argument after a parameter is its value when another argument or `build.gesd`
here gives the build file); when one process ends, or on Ctrl-C or SIGTERM, it stops every group with SIGINT, SIGTERM
after 5 s and SIGKILL after another 5 s. It prints the same text and exit codes as `dotnet ges launch`, checked by the
same script.

`store export` reads store files as `document check` does and writes their entries as one
[store export](../../../specs/Documents.md#store-exports) (`--format json`, the default), the same bytes as
`dotnet ges store export`; see the C# CLI README. Each state keeps the limits of value JSON, and an entry over them is reported
by its handle.

### Handle types

> **Since: 0.7.0**

`--schema <file.gess>` loads a schema set and declares its handle types to `compile`, `check` and `run`, as the
[C# CLI's handle types](../../csharp/GameEventScript.Tool/README.md#handle-types) describe: it is repeatable, expands
file-name patterns, reads all files as one schema set and reports schema errors in the `schema check` format, one line for each.
`run` passes the types to every compilation of the session (scenarios, console input, `:load`, `:reload`, `:edit`)
and checks every HandleType import of a binary input against them (`link.mismatchedHandleType`). `:reload` reads the
schema files again and keeps the old session if they fail. The CLI registers no handle resolver, so a Program that reads
handle state fails to load with `link.missingHandleResolver`.

### Imports

> **Since: Unreleased**

Sources may [import](../../../specs/Language.md#imports) declarations of the schemas of `--schema`. `--import '<import>'` gives standard imports and
`--open '<import>'` limits what sources import, for `compile`, `check` and `run`, as the
[C# CLI's imports](../../csharp/GameEventScript.Tool/README.md#imports) describe; an empty text imports or opens nothing, and the name of a
[set of imports](../../../specs/Schemas.md#sets-of-imports), as in `--import DroneScripts`, stands for its block in the schemas. The [modules of GES](../../../specs/Schemas.md#modules-of-ges), `ges.geometry` and `ges.host`,
need no `--schema`, and `run` and `bench` register the libraries behind them:

```sh
ges check drones/*.ges --schema contract.gess --import '@Target' --import 'inbound DamageEvents leading (drone)'
ges run shapes.ges --import ges.geometry
```

### Checked messages

> **Since: Unreleased**

`compile`, `check` and `run` judge handlers and sends against the messages that schemas declare and imports bring; `--messages off` turns that off, `warn` is the
default, and `error` makes the findings errors. The CLI imports `Main(args)`, `ConsoleOut`, `ConsoleErr` and `ErrorCode` from its module `ges.cli` by itself, for `check` and
`compile` only without `--import`. The [C# CLI's checked messages](../../csharp/GameEventScript.Tool/README.md#checked-messages) describe the rest:

```sh
ges check game.ges --messages off
ges check drones/*.ges --schema contract.gess --import DroneScripts --messages error
```

## Event console

Use `:help`, `:help load`, `:help reload` and `:help dump` for details. The console supports
`:load <file>`, `:list`, `:handler`, `:dump <module|ID>`, `:source <module|ID>`,
`:show <file>` (highlight a `.ges`, `.gesa`, `.gesd` or `.gess` file and mark its errors without loading it)
as well as `:unload <module|ID>`, `:unloadAll`, `:reload` and `:quit`. Successful loads retain their handlers and receive stable session
IDs. Each ordinary input executes in a temporary initialization handler and is
then detached; local variables/functions do not persist. Use `:load` for
persistent handler declarations. Recoverable compile/link/load errors leave the
session usable but set its final exit status to 1. Runtime failures end it.

`:unload` detaches one Program; `:unloadAll` detaches every Program. Native console
handlers, random state and script exit code remain. `:reload` re-reads active
Programs from their original files on a fresh host, preserving source groups,
load order and active IDs. It runs initialization again without calling Main,
restarts a configured seed and resets the script exit code. Preparation failures
preserve the old session; runtime failures end it. IDs are never reused. Use
`:unloadAll` followed by `:reload` for an empty fresh host. The full contract is in
the [shared CLI documentation](../../csharp/GameEventScript.Tool/README.md#unloading-and-reloading-programs).

With `--color` and terminal input/output/error streams, the editor offers:

- Live GES syntax coloring; GESA and embedded sources also receive colors.
- Four-column tabs, cursor editing, Up/Down history, Home/End and Ctrl+Left/Right.
- Enter to submit and Ctrl+N for multiline input. Shift/Alt/Option+Enter work
  when the terminal reports modifiers, including Ghostty's extended sequences
  and Warp's Option-as-Meta setting.
- Bracketed paste without submitting pasted newlines, Ctrl+C to cancel the
  current input, and Ctrl+D on empty input to exit.

`NO_COLOR` disables colors and live editing. Redirected input uses strict UTF-8
line reading without prompts, cursor escapes or editing. ConsoleOut preserves
Text and colors numeric values blue; ConsoleErr is red. Verbose interactive
traces are yellow. Terminal settings are restored before execution, on normal
exit, and on termination signals handled by the terminal adapter.

## Verification

```sh
./scripts/test-swift-tool.sh
```

This runs the grammar drift check, native adapter tests and process/pseudoterminal
checks. Tests cover command parsing, atomic files, UTF-8, argument order,
console channels, error codes, additive loading, inspection, multiline editing,
Unicode, history, cancellation, terminal restoration and broken output pipes.
All artifacts remain under `artifacts/swift`. The complete `test-swift.sh` also
runs this gate, then the existing shared Markdown Conformance and interoperability
suites. Portable language behavior continues to use that shared corpus.

Optional direct C#/Swift CLI interoperability verification:

```sh
python3 scripts/test-swift-tool.py artifacts/swift/packages/debug/ges \
  --reference artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll
```

The Xcode workspace includes this executable package and a shared
`GameEventScriptTool` scheme. Select **My Mac** and use **Cmd+B** to build,
**Cmd+R** to launch `ges`, or **Cmd+U** to run the native CLI tests. Run defaults
to `--help`; change arguments under **Product → Scheme → Edit Scheme → Run →
Arguments**, and configure a working directory under **Run → Options** when
using relative file paths. Tests do not inherit the CLI launch arguments.
Use an actual terminal for full interactive terminal editing; Xcode's debug
console is not a terminal replacement. The package is a build/test definition
for the executable, not a published library. The CLI exposes no additional
portable library API.

### Delayed messages

`run` waits for delayed messages and exits only when no work remains. Scripts
that keep scheduling messages can run until interrupted with Ctrl+C. Runtime
pumps themselves never sleep; the command-line adapter waits between pumps.

The event console returns its prompt after current runnable work. While waiting
for input it processes messages as they become due and restores the current
input and cursor after terminal output. Delayed sends use monotonic time, with
durations rounded upward to whole microseconds; actual dispatch also depends on
when the host can pump.

Program selectors accept a module name or a positive numeric session ID, such as
`:source 1`, `:dump 1` and `:unload 1`. The legacy `@1` spelling remains accepted
for compatibility. IDs remain stable across unloading and reloading; they are not
positions in the current list.

## External editing and scratch programs

Edit source drafts without changing original files

  :edit                 Create or reopen scratch 0 in the configured editor.
  :edit 1               Edit a loaded source program; binaries are read-only.
  :edit 1 2             Select source 2 of a jointly compiled program.
  :source [ID|module]   Show the current draft, or embedded source if not edited.
  :dump [ID|module]     Show the last successful compile, with a stale-draft notice.
  :save                 Save all modified file-backed drafts.
  :save 1               Save one program's modified source files.
  :save 0 "file.ges"    Save scratch as a normal program with a fresh positive ID.
  :quit                 Exit only if no unsaved changes remain.
  :quit!                Discard unsaved changes and exit.

:source and :dump without a selector refer to scratch 0. A missing scratch is an
error; :edit creates one. A saved scratch becomes a normal program; the next
:edit creates a new scratch. Module names remain independent of scratch IDs.
:edit reads the editor's temporary file, compiles the draft, then restarts the
host using current memory sources/programs. Initializations run again; queued
messages are discarded and a configured random seed restarts. Preparation errors
keep the running host; initialization/runtime errors end the session. External
effects cannot be rolled back. Main is not called automatically.

Failed drafts remain editable and saveable. :list marks unsaved drafts with *
and drafts not successfully applied with [draft not applied]. :reload preserves
unsaved editor drafts; clean file-backed programs are reread from disk. Save refuses external
file changes and existing scratch destinations. Unload refuses unsaved drafts.
EOF with unsaved drafts reports a failure for redirected input; terminal EOF
keeps the prompt open. Use :quit! to discard explicitly.
EOF waits for scheduled delayed messages before it exits; :quit discards them.
:save writes UTF-8 without a BOM through a symbolic link to its target and keeps the
file permissions.

Editor selection uses GES_EDITOR, then VISUAL, then EDITOR (blank values are skipped).
Without configuration, the default is nano on macOS/Linux and notepad.exe on Windows.
For a GES-only setting, use GES_EDITOR='code --wait' or GES_EDITOR=nano. Command
arguments support quoted paths, without shell expansion. GUI editors must wait
until the file closes. Message pumping pauses while the editor is open. Only
:save writes original files. Errors are red with --color unless NO_COLOR is set.

Both interactive prompts indent continuation lines without adding `...` tokens.

The CLI is built from this separate package; the root SwiftPM package exposes only libraries. See
[SwiftPM source builds and Homebrew installation](../../../docs/guide/distribution/Tools.md).

## Opcode profiling

> **Since: 0.5.0**

Pass `--profile report.md` to `run` to collect opcode, source-line and instruction
measurements:

```sh
ges run game.ges --profile artifacts/profiles/source.md
ges run game.gesb --profile artifacts/profiles/bytecode.md
```

`--profile <report.md>` writes a Markdown file, creating missing directories and
replacing a previous report. It works with source input, multiple binaries and
`--scenario`. Interactive profiling is not supported. Normal script output and
exit codes remain unchanged; the report is also written after a runtime failure
or limit, so it can contain partial execution. An unwritable report is a CLI I/O
failure. Profile paths must end in `.md` and must not name an input file.

The report contains program-instance IDs, all executed opcode kinds, and the top
100 source-line and instruction rows by measured time. Each row shows instruction
starts, total milliseconds, share of measured VM time and mean nanoseconds.
Additional mean-nanosecond columns separate State (processing check), Budget
(exhaustion check), Slice (reserved-count check), Fetch (instruction access and
pointer increment), Execute (dispatch and opcode body), and Advance (completed
counter and loop transition). A Loop phases table includes terminal checks that
never reach an instruction; these are not assigned to an opcode or source line.
Budget reservation and completion outside the loop are excluded.
Source-line counts aggregate opcode starts, not source-statement invocations.
Addresses and instance IDs remain available without debug information; their
source is marked `[unmapped]`. Duplicate modules remain separate instances. A
source map identifies the line containing the start of the mapped source span.

Initialization and synchronous extension calls are included. Compilation, loading,
native message handlers and waits between execution slices are excluded. Script
calls use exclusive accounting: callee instructions receive their own time.

Profiling perturbs execution. Bookkeeping is excluded from timed intervals, but
clock reads and callback transitions remain. Six timed phases mean substantially
more measurement overhead than a single timer per opcode. Tiny phases may be
dominated by that overhead. Compare repeated
profiles on the same machine and use unprofiled benchmarks for overall speed.
A wall-clock-sensitive script may observe different delayed-message readiness
under instrumentation. Counts after an opcode fault can differ from the Host's
completed-opcode counter. The report measures neither allocations nor CPU time.

## In-process benchmark

> **Since: 0.5.0**

`ges bench workload.gesb` measures the steady state of a compiled program inside one process, with the same flags,
statistics, text and JSON output as `dotnet ges bench`. The [C# CLI README](../../csharp/GameEventScript.Tool/README.md#in-process-benchmark)
holds the contract for both. Swift reports the .NET memory counters and tiering settings as absent and accepts
`--gc-between` without effect.
