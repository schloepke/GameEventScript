<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Game Event Script CLI

For prebuilt downloads without a development SDK, see
[standalone CLI distribution](../../../docs/guide/distribution/Tools.md).
The instructions below build and install from a repository checkout.

`GameEventScript.Tool` is a separate .NET console application packaged as
a .NET tool with command name `dotnet-ges`, invoked as `dotnet ges`. It targets
.NET 8 and references the portable Syntax, Runtime, Compiler, C# bridge and Generator. Terminal and filesystem integration
belong to this application or the C# adapters; the libraries do not depend on
the tool.

The entry point supports the commands `compile`, `check`, `run`, `dump`, `bench`,
`document`, `store`, `schema`, `build`, `launch` and `lsp` (for example `dotnet ges compile`),
plus `dotnet ges --help`, `dotnet ges -h` and `dotnet ges --version`. `run --interactive` opens an event console. No arguments
display help. NuGet tools are available starting with 0.3.0.
See [CLI installation](../../../docs/guide/distribution/Tools.md) for the portable
`GameEventScript.Tool` and native `GameEventScript.Tool.Aot` packages.

## Install locally as a native executable

```sh
./scripts/install-csharp-tool.sh --aot
# Or select an installation directory:
./scripts/install-csharp-tool.sh --aot --tool-path "$HOME/.local/bin"
```

This builds for the current macOS or Linux host (x64/ARM64; Linux requires a
compatible glibc environment) and installs `dotnet-ges`. The default destination
is `$HOME/.dotnet/tools`, matching the ordinary .NET tool installation. Add the
selected directory to `PATH`. Invoke `dotnet-ges` directly without .NET, or
`dotnet ges` when the .NET SDK is installed.

Run the same command again to update. Without `--aot`, the script installs the
ordinary .NET tool instead. Both directions prepare and check the replacement
before removing the previous installation. Native ownership is tracked with a
SHA-256 marker; modified or unrelated executables are not replaced. Do not run
concurrent installations into the same directory.

`./scripts/uninstall-csharp-tool.sh` detects either installation mode; pass the
same `--tool-path` when using a custom directory. Removing a native installation
does not require the .NET SDK. Native builds require the SDK and the platform's
native AOT compiler/linker prerequisites. Windows installation through this shell
script is not supported in AOT mode.

## Native AOT verification

Native publishing is opt-in and requires the .NET SDK and native AOT prerequisites
for the target platform. From the repository root, for example on Apple Silicon:

```sh
dotnet publish implementation/csharp/GameEventScript.Tool/src/GameEventScript.Tool.csproj -c Release -r osx-arm64 -p:GesPublishAot=true -o artifacts/csharp/aot/osx-arm64
python3 scripts/test-cli-aot.py artifacts/csharp/aot/osx-arm64/GameEventScript.Tool
python3 scripts/test-cli-delayed.py artifacts/csharp/aot/osx-arm64/GameEventScript.Tool
```

`GesPublishAot` enables AOT only in the executable project and disables tool
packing for that publish. Do not pass a global `PublishAot=true` to the project
graph: the portable libraries target .NET Standard. Ordinary tool installation
and archive distribution are unchanged. The resulting native executable needs
no installed .NET runtime. Build and verify each target on a supported build host;
a successful macOS ARM64 check does not verify Windows or Linux.

The CLI uses generated JSON metadata and disables reflection-based JSON
serialization in ordinary builds too, so process tests cover the same restriction.
The AOT smoke check exercises compilation, binary loading/dumping, interactive
inspection, escaped verbose text, delayed delivery and script exit codes.

## Compile scripts

```sh
dotnet ges compile game.ges
dotnet ges compile game.ges -o artifacts/game.gesb
dotnet ges compile game.ges --output artifacts/game.gesb --no-debug
dotnet ges compile handlers.ges definitions.ges -o artifacts/game.gesb
dotnet ges compile "scripts/*.ges" -o artifacts/game.gesb --verbose
dotnet ges compile game.ges --quiet
dotnet ges compile game.ges --schema catalog.gess
dotnet ges compile --help
```

The command compiles one or more UTF-8 source files together using the existing
compiler and writes one canonical `.gesb` V1 file. An optional initial UTF-8 BOM is
accepted; invalid UTF-8 is rejected. Paths are relative to the working directory.
Each supplied source path is retained as its source name in diagnostics and
debug metadata. All sources share one compilation: constants, functions, and
other definitions can be referenced across files. The compiler's existing
module rules apply, including agreement of explicit module identifiers.

Explicit inputs retain their argument order. A file-name wildcard such as
`"scripts/*.ges"` or `"part?.ges"` expands at its argument position, with matches
sorted in Unicode scalar order. Wildcards in directory components and
recursive `**` patterns are rejected; unmatched patterns are errors. Quote a
pattern to have the CLI expand it. If the shell expands it first, the CLI keeps
the order supplied by the shell. Matching uses the platform's file-name rules.
Repeated normalized absolute paths are included once, retaining their first
spelling and position; comparison ignores case on Windows. Symbolic-link aliases
are not resolved for deduplication.

For a single resolved input, omitting `-o` or `--output` uses the source path with
its extension replaced by `.gesb`. Multiple inputs require an explicit output
path. Output directories are created as needed. Output must differ from every
input path. A successful compilation replaces an existing output
file. Compilation and encoding finish before writing; a temporary file in the
output directory is then moved into place, so compilation failures do not
truncate an existing output.

Debug symbols, source maps, and the source archive are included by default.
`--no-debug` omits all three. Program version remains the compiler default `0`.
External types come from [imports](#imports).

### Handle types

> **Since: 0.7.0**

`--schema <file.gess>` loads a schema set and declares its handle types
(`handle @Name of ...`, see the [handles guide](../../../docs/guide/Handles.md))
to the compilation, so sources may use `@Name` in parameters, `is @Name` and handle
fields. The option is repeatable and available for `compile`, `check` and `run`;
`document check` uses it to check documents against their schemas.
File-name patterns expand as for sources. All given files are read as one
strict UTF-8 schema set before any source is compiled; schema errors are reported
as `ges schema check` reports them, one line for each, for example `catalog.gess(3,1): error schema.syntax: …`,
and exits with code `1`. Without the option, a source naming a handle type fails with
`validate.unknownHandleType`. The compiled Program records the HandleType imports,
which `dump` lists.

### Imports

> **Since: Unreleased**

Sources know external types, handle types, messages and extension functions from the schemas of `--schema`, which they or the command line
[import](../../../specs/Language.md#imports). A call of an extension no import brings is the error
[`validate.undeclaredExtension`](../../../specs/Language.md#undeclared-extensions). Two more options of `compile`, `check` and `run` take imports in the
same spelling, without the word `import`. Both are repeatable; quote them for the shell:

```sh
dotnet ges check drones/*.ges --schema contract.gess --import '@Target' --import 'inbound DamageEvents leading (drone)'
dotnet ges check drones/*.ges --schema contract.gess --open engine.perception --open 'inbound DamageEvents'
dotnet ges run shapes.ges --import ges.geometry
```

- `--import` imports what it names for every source. Without it, `--schema` imports every handle type, external type and extension namespace of
  the set, what a host registers, but no message of the set, since the CLI does not know its direction; with it, only what the
  options name. The messages of `run` come on top without `--import`, see [checked messages](#checked-messages). `--import ''` imports nothing, so the sources know what they import themselves.
- The [modules of GES](../../../specs/Schemas.md#modules-of-ges), `ges.geometry` and `ges.host`, need no `--schema`, whether a source or `--import` names them.
  Without an import, also without `--schema`, the sources do not know `:Box`, `:HostStorage`, `:geometry.area` or `:host.now()`.
- `--import` and `--open` take the name of a [set of imports](../../../specs/Schemas.md#sets-of-imports) of the schemas too: `--import DroneScripts` imports and opens
  what its `imports` block says, unless `--open` replaces the latter. An error in the block is reported in the schema file; `schema check` finds it without a script.
- `--open` needs `--schema` and lists what the sources may import themselves ([what is open](../../../specs/Language.md#what-is-open)). Without it everything is open, or
  what the sets of `--import` open.
  `--open ''` opens nothing. What `--schema` or `--import` imports is known to the sources whatever is open.

An error in one is reported at `imports(N,column)` or `open(N,column)`, `N` being its place among the options of that name. No registry is
needed to check imports. `run` applies the options to every compilation of the session, as `--schema`: console input, `:load`, `:reload`,
edited drafts and scenarios too.

### Checked messages

> **Since: Unreleased**

`compile`, `check` and `run` judge every handler and every send against the messages that schemas declare and imports bring
([message checks](../../../specs/Language.md#message-checks)). `--messages <level>` says what a finding is:

| Level | Meaning |
| --- | --- |
| `off` | messages are not checked |
| `warn` | the default: a handler no message reaches and a send nothing takes is a warning |
| `error` | both are errors, also in programs with `parse`, and a send whose message the compiler cannot tell is a warning |

```sh
dotnet ges check game.ges --messages off
dotnet ges check drones/*.ges --schema contract.gess --import DroneScripts --messages error
```

- `run` sends `Main(args)` and takes `ConsoleOut`, `ConsoleErr` and `ErrorCode`. The CLI declares them in its module
  [`ges.cli`](../../../specs/Schemas.md#the-module-of-the-clis) and imports them as `inbound Main from ges.cli` and `outbound Console by name from ges.cli`: for `run` always,
  for `compile` and `check` without `--import`. With `--import`, also with `--import ''`, these two know only what the options name.
- After warnings about messages a line on stderr names the option, unless `--messages` is given or `--quiet`.
- `--scenario` and `--interactive` exchange further messages, so nothing is judged there and `--messages` is an error (`cli.usage`), as it
  is with another value or given twice. Neither the console with `:load`, `:reload` and drafts nor `document check --program` and `schema check` judge messages.
- A `.gesb` file is not judged again.

Options may appear before, between, or after source paths. Use `--` before a source
name beginning with `-`, or prefix it with `./`. For output paths beginning with
`-`, use `./` so they cannot be mistaken for an option.

The default success summary on stdout includes the resolved source list, output
path, module, number of handlers, file size in bytes, included debug sections,
and elapsed time. The duration covers source expansion, reading, compilation,
encoding, and writing; it excludes process startup and printing the report.

`--verbose` / `-v` additionally reports the binary format version, bytecode
instruction count and size, required registers and call stack depth, message
bindings, the exported functions with what a call of each needs (Since: Unreleased), required extension signatures, and required external type signatures.
Handler counts include exact-signature and message-name handlers. Outbound
bindings describe compiled message signatures, not the number of runtime emits.
All counts and dependencies come from the final optimized Program. Bytecode
size counts the V1 instruction data at 16 bytes per instruction, excluding the
section header and instruction-count field. Total file size includes all sections.

`--quiet` / `-q` suppresses success output but still reports errors and warnings. Quiet and
verbose cannot be combined. Verbosity and timing do not change the output bytes.

Compiler diagnostics go to stderr with their stable code and, when available,
source path, line, and column, for example `game.ges(2,10): error parse.syntax: …`.
Every error of all sources is reported, and the warnings among them in the same [order](../../../specs/Diagnostics.md#order-of-the-findings), also with `--quiet`, as
`path(line,column): warning code: message`; warnings alone change neither the exit code nor
stdout (Since: Unreleased). `check` and `run` print the same lines. `--ranges` of `compile` and `check` also prints where each
finding ends, `game.ges(2,10,2,14): error …` (Since: Unreleased).
They include the findings of the [message checks](#checked-messages).
File failures use `cli.io`, invalid UTF-8 uses `cli.invalidEncoding`, and compile
argument errors use `cli.usage`.

| Exit code | Meaning |
| --- | --- |
| `0` | Success, help, or version output |
| `1` | Compilation, decoding, linking, runtime, runtime-limit, or file I/O failure |
| `2` | Invalid command or arguments |
| `0`–`255` | For a completed `run`, the script-selected ErrorCode (default `0`), unless a CLI failure overrides it |

## Check sources

```sh
dotnet ges check game.ges
dotnet ges check handlers.ges definitions.ges
dotnet ges check "scripts/*.ges" --verbose
dotnet ges check game.ges --quiet
dotnet ges check game.ges --schema catalog.gess
dotnet ges check --help
```

`check` runs the same complete compiler pipeline as `compile`: the validation that finds every error of the sources and,
when it finds none, optimization and the validation of the Program, which find what passes a limit of the whole Program and wrong inline assembly. It does not encode or write a
`.gesb` file, load a host, or execute initialization or other handlers. Existing
files remain untouched. This command accepts source text, not `.gesb` input.

Source ordering, wildcard expansion, deduplication, strict UTF-8 decoding, source
names, `--schema`, and compiler diagnostics follow `compile`. Multiple sources do not need an
output path. `--output` and `--no-debug` are not check options. The default success
report lists sources, module, and elapsed time; `--verbose` adds the same Program
details as `compile`, and `--quiet` suppresses success output but not
[warnings](#compile-scripts).

Checking verifies the source and Program contract; it does not establish that a
particular host can satisfy extension imports or runtime resource requirements.
Like `compile`, it knows extensions and external types from schemas only and resolves no
handle state. Use `run` to also
perform linking and execution in the CLI's host.

## Run a program

```sh
dotnet ges run game.ges
dotnet ges run handlers.ges definitions.ges
dotnet ges run game.ges --arg hello --arg world --seed 42
dotnet ges run --color game.ges --args 12 Hello 34
dotnet ges run game.ges --args 12 Hello 34 --color
dotnet ges run --color game.ges -- 12 Hello 34
dotnet ges run script1.gesb script2.gesb
dotnet ges run "programs/*.gesb" --arg hello
dotnet ges run game.ges --scenario scenario.ges --seed 42
dotnet ges run script1.gesb script2.gesb --scenario scenario.ges
dotnet ges run game.ges --schema catalog.gess
dotnet ges run --interactive --color
dotnet ges run game.ges --interactive --color
dotnet ges run script1.gesb script2.gesb --interactive --verbose
dotnet ges run game.ges --max-messages 1000 --max-steps 200000
dotnet ges run --help
```

`run` compiles one or more source files together in memory, or reads and validates
one or more `.gesb` files. Each binary is loaded as an independent Program into
one shared host in input order. The `.gesb` extension is recognized without regard
to case; other input paths are treated as source text. Mixing binary and source
inputs is a usage error. File-name wildcard expansion, ordering, and path
deduplication follow `compile`, including for binaries. No binary is written and
input files are not modified.

All inputs are compiled/decoded and linked before any script runs. Every Program
is loaded at normal priority; input order defines registration order and queued
initialization order. Programs can therefore send messages to handlers from later
inputs, including during initialization. Constants and functions are scoped to
their compiled Program; binary composition does not merge compilation scopes.

### Main and console endpoints

By default, the CLI calls Host.Start for the complete initial group, then drains
its queued ordinary messages and sends exactly one untagged `Main(args)` message.
An initial failure prevents Main and discards that group's queued outputs. All matching
handlers in all loaded Programs receive that same logical message, in the host's
normal dispatch order. A helper Program need not declare Main. At least one
handler must match: an exact `Main(args)` handler or a message-name Main handler,
without required tags. Otherwise `cli.missingMain` is reported before any
initialization executes. An `undeliverable` handler does not count as an entry
point. No interactive fallback is started implicitly.

`args` is always a List of Text values, in command-line order. No implicit literal
conversion is applied: `12`, `true`, and `[1, 2]` remain Text. Use `parse arg` or
`arg as :Number` in the script when conversion is needed. Without arguments the
List is empty. The three forms may be combined:

| Form | Behavior |
| --- | --- |
| `--arg <text>` | Append exactly one Text value, even if it looks like an option; repeat as needed |
| `--args <text> ...` | Append one or more Text values until the next option, then resume ordinary CLI parsing |
| `-- <text> ...` | Append all remaining tokens as Text values, without any further option or file interpretation |

`--args` accepts negative values such as `-12`, `-.5`, and `-1e3` (without converting
them), and a lone `-`. Other tokens beginning with a dash start option parsing;
unknown options such as `--colro` are errors. Use `--arg --color` or `-- --color`
to pass an option-looking value literally. After an option ends an `--args` group,
use another `--args` to begin a new group. Empty strings are valid arguments when
supplied as a shell argument (`""` or `''`); a bare `--args` with no values is an error.
A trailing `--` with no values is allowed for Main.

For `run`, `--` introduces Main arguments rather than program paths. Prefix a
program path beginning with a dash with `./`, for example `./-game.ges`.
All argument forms are available only in Main mode, not with `--scenario` or
`--interactive`. `--help`/`-h` is also accepted among run options, but is forwarded
as data after `--` or as the value of `--arg`.

The CLI subscribes three native handlers before loading any Program:

| Message | CLI behavior |
| --- | --- |
| `ConsoleOut(...)` | Concatenate all argument values in order without separators, followed by a newline, to stdout |
| `ConsoleErr(...)` | Write the same representation to stderr |
| `ErrorCode(code)` | Set the script's final process exit code; does not terminate execution |

For example:

```ges
on Main(args) {
    emit ConsoleOut("Arguments: ", args)
    emit ConsoleOut("Hello ", 12)
    emit ConsoleErr("Problem found: ", #invalid)
    emit ErrorCode(code: 7)
}
```

```sh
dotnet ges run game.ges --arg hello --arg world > results.txt
```

The file receives the ConsoleOut lines; ConsoleErr remains on stderr. Both console
endpoints accept any number and kind of arguments. Argument labels are allowed
and ignored for display; their values retain their order. With no arguments the
endpoint writes an empty line. Neither endpoint inserts spaces or other separators
between arguments; include these explicitly in Text values. For example,
`ConsoleOut("f(", 12, ") = ", 24)` prints `f(12) = 24` followed by a newline.
Root Text values remain unquoted; other values use
the existing GES text representation. Text may contain newlines. This is
human-readable output, not a framed serialization format.

`ErrorCode(7)` and `ErrorCode(code: 7)` are equivalent. Exactly one argument is
required, unlabeled or labeled `code`. Its value must be a unitless Number with
an integer value from `0` to `255`, or `nothing`. The default code is `0` (success);
nonzero codes indicate script-defined failures. `nothing` resets it to `0`.
Invalid arguments report `cli.errorCodeArgument` and make the run fail.
The last **delivered** ErrorCode message wins, across all Programs and inputs.
Setting a code does not cancel handlers, stop the queue, or exit an interactive
session. Compile, decode, link, runtime, runtime-limit, interactive-input, and
I/O failures always produce CLI failure code `1`, regardless of the script code.
CLI usage errors still return `2`. Codes `1` and `2` selected by a script are also
valid, so diagnostics distinguish them from CLI failures.

These are ordinary message handlers, not new language syntax or reserved language
names. They are available during initialization, Main, scenarios, and interactive
input. FIFO delivery applies; publishing also reaches each native handler exactly
once. ConsoleErr alone does not change the exit code, and tags do not implicitly
set it. Use separate ConsoleErr and ErrorCode messages when reporting a failure.

### Color output and editing

`--color` explicitly enables ANSI colors, including when output is redirected.
Without it, output contains no CLI-added ANSI codes. An existing `NO_COLOR`
environment variable disables colors even with this option.

ConsoleOut leaves root Text untouched and colors Number/Percentage/Quantity
values blue. Structured values receive syntax colors (for example, nested strings
green and tags cyan). ConsoleErr colors its entire line red. In interactive mode,
`--verbose` event traces (emit, publish, and dispatch) appear yellow with `--color`.
Outside interactive mode, traces remain plain. Error diagnostics and status
messages retain their plain representation.

With `--interactive`, when stdin, stdout, and stderr are terminals, the
line editor supports cursor editing and session
history with Up/Down, and Ctrl+N to insert a newline; Enter submits the entire input.
These editing features also work without colors. `--color` additionally enables
live syntax highlighting; `NO_COLOR` disables colors without disabling editing.
The editor uses a tab width of four columns.
Its cursor follows PrettyPrompt's character widths, which may misplace it after
characters outside the Basic Multilingual Plane, such as mathematical letters.
Shift+Enter and Alt/Option+Enter also insert a newline if the terminal reports
the modifier. Ghostty's default Shift+Enter encoding is recognized without a
custom keybinding. The editor decodes both the extended xterm and CSI-u forms
of Shift/Alt+Enter. In Warp, configure Option as Meta to use Option+Enter.
Some terminals send the same input for modified Enter as for ordinary Enter,
which submits immediately. Use Ctrl+N in those terminals.
Ctrl+C cancels the current input, and Ctrl+D on empty input exits. Prompts and
rendered input use stderr. Redirected streams fall back to the normal line reader;
script output can still be colored with `--color`.

The CLI-only editor uses [PrettyPrompt](https://github.com/waf/PrettyPrompt/tree/v4.1.1).
Highlighting uses the Syntax module's GES and GESA highlighter and tolerates incomplete input;
compilation remains the authority for valid GES. Runtime and Compiler acquire no
terminal dependencies. Dependency licenses and source links are included in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

The process finishes when initialization and Main processing complete or a runtime
boundary stops execution. `--scenario` and `--interactive` replace Main; they are
mutually exclusive and cannot be combined with Main argument options.

### Trigger events with a scenario

For example, `game.ges` can contain:

```ges
module game

on Start(value) {
    emit ConsoleOut(value: value + 1)
}
```

Create `scenario.ges` using ordinary GES syntax:

```ges
module scenario

on initialization {
    emit Start(value: 41)
}
```

Run them with:

```sh
dotnet ges run game.ges --scenario scenario.ges --seed 42
```

Stdout contains:

```text
42
```

A completion summary is written to stderr. Use `--quiet` / `-q` to omit that
summary while retaining ConsoleOut, ConsoleErr, warnings and errors. Sources that
`run` compiles print their compiler warnings before anything runs; `--scenario`
and `--interactive` print none (Since: Unreleased). `--verbose` / `-v`
additionally traces emits, publishes, and handler entry on stderr. Quiet and
verbose cannot be combined.

The scenario is a separate Program, so it may use its own module, constants, and
functions. Those definitions are not shared with the main compilation; Programs
communicate through messages. Repeat `--scenario` to compile multiple scenario
source files together into that one Program; file-name patterns and deduplication
also apply within the scenario group. A scenario must be source text.

The scenario is loaded after all input Programs, before execution starts. Its
initialization is queued after theirs; later messages use the normal FIFO host
queue and handler registration order. Scenario handlers can therefore observe
messages emitted by any input Program's initialization. Several emits inside a scenario
handler enqueue several messages; they do not synchronously finish each message
before the next emit. Scenarios can send subsequent events from response handlers
when that sequencing is needed. Scenario events are ordinary GES emits, not
separate native `Host.Receive` calls. No automatic Main message is sent in this mode.

### Interactive event console

```sh
dotnet ges run --interactive --color
dotnet ges run game.ges --interactive --color
dotnet ges run script1.gesb script2.gesb --interactive --seed 42
```

Initial program files are optional in interactive mode. A session started with
`dotnet ges run --interactive` can load them later with `:load`.

After initialization drains, the CLI reads one line of ordinary GES handler-body
statements at a time. For example:

```text
ges> :help
ges> :load "programs/game.gesb"
ges> emit Start(value: 41)
42
ges> emit ConsoleOut(value: [1, 2, 3])
[1, 2, 3]
ges> :quit
```

Each line is compiled with the existing compiler inside a temporary
`on initialization` handler, loaded into the same host, and pumped before the next
line is read. The temporary Program is then detached. The main Programs and random
generator persist; local variables and declarations from an input do not. Plain or redirected
input must fit on one line, optionally using braces and semicolons. The colored
terminal editor also accepts multiline input using Ctrl+N between lines and Enter
to submit the complete input. For example, type `if true {`, press Ctrl+N, type
`emit ConsoleOut("Hello")`, press Ctrl+N, type `}`, then press Enter. Additional
handler declarations outside the generated initialization handler are rejected.
Use `emit ConsoleOut(expression)` to display an expression result; a bare
expression retains ordinary GES expression-statement semantics.

Interactive commands are:

| Command | Behavior |
| --- | --- |
| `:help` | Show commands, message examples, Text conversion, editing keys, and session behavior |
| `:help load` | Show loading details and path examples |
| `:help list`, `:help handler`, `:help dump`, `:help source` | Show inspection behavior and program selection details |
| `:help unload`, `:help unloadAll`, `:help reload` | Show removal and fresh-host reload behavior |
| `:unload <module\|ID>` | Detach one persistent Program |
| `:unloadAll` | Detach all Programs, keeping native console handlers |
| `:reload` | Re-read active Programs and initialize them together on a fresh host |
| `:load <file>` | Add one `.ges` or `.gesb` Program and immediately pump its initialization |
| `:list` | List persistent program instances with their `ID`, module, version, files, and registered script-handler count |
| `:handler` | List registered script and native handlers, their argument signatures, and required/excluded tags |
| `:dump <module>` | Show the GESA dump of the loaded Program with that exact module name |
| `:dump @<ID>` | Select a Program by session ID, including anonymous or duplicate modules |
| `:source <module\|ID>` | Show only embedded source documents, each with a filename heading |
| `:show <file>` | Show a `.ges`, `.gesa`, `.gesd` or `.gess` file highlighted and mark its errors, without loading it |
| `:quit` | End the session, discarding scheduled delayed messages; EOF also exits after delivering them, as a batch `run` does |

Help, prompts, and load/unload/reload reports go to stderr. Prompts and the introductory message
appear only when stdin is a terminal; redirected UTF-8 input is accepted without
prompts, including an optional initial BOM. `--quiet` suppresses load/unload/reload reports and
the final summary, while explicitly requested help remains visible.

Inspection output also goes to stderr and remains visible with `--quiet`.
Help, lists, dumps, and source displays have a blank line before and after their output.
For example:

```text
ges> :list

Loaded programs (1):
  1  game.combat  version=0  handlers=2
      files: "game.gesb"

ges> :handler

Registered handlers (5):
  native  ConsoleOut(...) [name-only]
  native  ConsoleErr(...) [name-only]
  native  ErrorCode(...) [name-only]
  1  game.combat  Main(args) [signature]
  1  game.combat  Hit(damage) [signature] matching #enemy without #silent

ges> :dump game.combat
ges> :dump 1
ges> :source game.combat
ges> :source 1
```

IDs are stable within a session and assigned in successful load order. Jointly
compiled source files form one Program; each binary and each `:load` creates its
own entry. Repeated loads are shown separately. Sources without a module
declaration retain their compiler-generated `anonymous.*` module name and can
also be selected by ID. A duplicate module name makes `:dump` or `:source`
report the matching IDs instead of choosing one. Unknown modules and invalid
arguments reject the command, allow further input, and make the final exit code 1.

`:handler` lists the native console subscriptions first, followed by script
handlers in program-load and binding order. `[signature]` matches the displayed
ordered argument labels, including `_` for unlabeled arguments; `(...) [name-only]`
accepts any argument signature. The list excludes initialization handlers, which
already ran once and are not registered for later messages, as well as functions,
predicates, outbound message bindings, and detached temporary console inputs.

These commands inspect the loaded session without executing handlers, pumping
messages, or consuming random values. `:dump` uses the same GESA dumper as
`dotnet ges dump` on the Program already in memory; it does not reload the file or need
the original sources. Embedded source/debug information is included when present.

`:source` reads only the loaded Program's source archive, in archive order. It shows
the original source text, including comments, with a `// Source: "filename"` heading
for each document. It does not show bytecode, bindings, or other dump segments.
Without an embedded archive (for example, a binary compiled with `--no-debug`),
it prints a notice and leaves the session successful. It never re-reads files or
reconstructs source from bytecode.

With `--color`, `:source` highlights GES, and `:dump` highlights GESA directives,
opcodes, registers, and operands while using GES colors for embedded source blocks
and source lines. Coloring also works with redirected output; `NO_COLOR` disables
it. Terminal source/dump displays expand tabs to four-column stops before adding
colors. Redirected output preserves the original tab characters; otherwise the
displayed text is unchanged apart from ANSI color codes.

`:load` uses the entire remainder of its line as one file path, relative to the
process working directory. Optional surrounding single/double quotes are removed;
double that surrounding quote to represent it within the path. Backslashes are
literal, so Windows paths do not require escape sequences. There is no shell
expansion, wildcard expansion, or multiple-file form. To load combined source
files, compile them together first and load their resulting `.gesb`.

Sources use the same compiler and strict UTF-8 decoding as `run`; binaries use
the complete Reader/validator. A load is additive: its handlers stay active for
subsequent inputs, previously loaded Programs remain available, and loading the
same file again adds another independent instance. Functions and constants remain
scoped to their compiled Program. Initialization may send messages to the existing
Programs, but `Main` is not automatically invoked. To invoke it explicitly:

```ges
emit Main(args: ["12", "Hello"])
```

A read, compile, decode, or link failure rejects the new load before its handlers
are registered or initialization runs. Existing Programs remain usable. Invalid
commands, syntax/link errors, and failed loads allow another input but make the
session's final exit code `1`. A runtime error, output failure, or runtime limit,
including during loaded initialization, ends the session immediately after the
pump returns; pending work is not resumed. No automatic replacement or unload is
performed by `:load`.

### Unloading and reloading Programs

```text
ges> :unload game.combat
ges> :unload 2
ges> :reload
ges> :unloadAll
```

`:unload <module|ID>` detaches one Program and removes its inventory entry.
Selection follows the same exact-module and `ID` rules as `:dump`; a duplicate
module name requires an ID. Its handlers no longer receive messages. `:unloadAll`
detaches every persistent Program. Both leave ConsoleOut, ConsoleErr, and ErrorCode
available, and preserve the host's random state and script exit code. Removed IDs
are never reused within the session, including after `:unloadAll` or `:reload`.
Neither command deletes files.

`:reload` creates a fresh host and re-reads the original files of all **currently
active** Programs in load order. Jointly compiled source files remain one group;
separate binaries and additive loads remain separate instances. Each active `ID`
is preserved. The command does not rescan wildcard patterns, reload detached
Programs, or call Main. All replacement Programs are linked before initialization
starts, so initialization emits can reach the entire group. Initialization and its
emitted messages are then pumped before the next console input.

The replacement host uses the original limits and seed options. A fixed `--seed`
restarts its sequence; without one, the new host obtains a fresh seed. The script
exit code resets to zero, unless initialization sets it again. Console subscriptions
are registered once on the new host. Use `:unloadAll` followed by `:reload` to start
with an empty fresh host. Both commands accept no arguments.

Read, compile, decode, or link failures during preparation leave the **entire**
previous session active; no replacement initialization runs before preparation
succeeds. Runtime errors, output failures, or limits during replacement execution
end the session, as for `:load`. Rejected console inputs still make the final exit
status `1`, even after a later successful reload. The final run summary accumulates
execution counters across successful reloads.

### Output, limits, and host configuration

Only ConsoleOut values go to stdout. General event traces are shown on stderr with
`--verbose`, retaining argument order and tags. `[not queued]` indicates an emit
or publish had no local enqueue; that alone is not an error. `#<id>` shows the
host-local send ID, so `dispatch #<id>` lines match the `emit #<id>` or
`publish #<id>` that caused them; an emit that was not queued shows none. A
delayed send adds `schedule #<id> emit|publish <message> at <time>`, showing its
deadline as local wall-clock time (`HH:mm:ss.fff`, preceded by the date when it
is not today), measured from the session start; `discard #<id>` reports a
message removed before it was dispatched, for example after a failed
initialization. `:edit` and `:reload` replace the host instead of clearing it, so
the queued messages they drop print no `discard` lines. No outbound sink is
configured, so publications only reach local subscribers. Nothing is sent to an
external service. Root Text arguments in verbose traces use JSON quotes; both CLIs escape only quotes, backslashes and
control characters, so Unicode text stays readable, as do the paths of `:list`, `:source` and `:show`; other values
use the existing GES text representation. Trace rendering is distinct
from ConsoleOut and ConsoleErr output and defines no portable serialization format.

`--seed` accepts a signed decimal Int64. The same seed and programs reproduce the
host's random sequence. Without it, the normal host seed generation applies.
All Programs, the scenario, and interactive inputs share this host's random generator.

Runtime limits remain active. `--max-messages` sets `MaxProcessedMessagesPerRun`
(default 64) per pump, including initialization and native console messages.
The initial Start phase, its subsequent ordinary-message drain, Main, and each
interactive input are separate pumps; their message-processing limits reset
independently. A scenario joins the initial Start group after the input Programs.
The run summary includes work from both Start and ordinary pumping. `--max-steps` sets
`MaxExecutionSteps` per handler (default 100,000). Both options require positive
Int32 values; all other limits retain their Runtime defaults. Reaching a limit
reports `cli.runtimeLimit` with the limit name and value and exits with code `1`.
The CLI does not automatically resume past a safety boundary or drain a cyclic
message chain indefinitely. Already printed events are not rolled back.

Only the three native CLI handlers, the [geometry library](../../../specs/PublicApi.md#geometry-library) and the
[standard host library](../../../specs/Language.md#standard-host-library) are registered (the libraries Since: Unreleased, also for `bench`
and the console); no custom extensions, external types or handle resolvers are. Programs requiring unavailable
imports fail during linking with the existing `link.*` diagnostic.

`--schema <file.gess>` (repeatable, see [Handle types](#handle-types)) declares
handle types to every compilation of the session: the input sources, scenarios,
interactive input, `:load`, `:reload` and the rebuilds of `:edit`. With the option,
every HandleType import of a binary input (also through `:load` and `:reload`) must
name a handle type of the schemas and match it as the runtime link compares them;
otherwise loading fails with `link.mismatchedHandleType`. Without the option binary
imports are not checked. `:reload` reads the schema files again; if they fail to
read or parse, or a Program no longer compiles or links against them, the old
session continues with the old schemas. The rebuilds of `:edit` keep the schemas
of the last start or reload. A Program may pass, compare
and test handles, but one that reads handle state (fields of a handle, `exists`)
fails to load with `link.missingHandleResolver`, because the CLI registers no resolver. Diagnostics go to stderr with stable
codes and available source, Program, handler, symbol, or binary context. A runtime
diagnostic makes the process fail even if the host subsequently becomes idle;
normal host behavior may still execute sibling handlers before returning.

## Dump a binary

```sh
dotnet ges dump artifacts/game.gesb
dotnet ges dump artifacts/game.gesb --addresses
dotnet ges dump artifacts/game.gesb -o artifacts/game.gesa
dotnet ges dump artifacts/game.gesb > artifacts/game.gesa
dotnet ges dump --help
```

The command reads and fully validates one `.gesb` file with the existing Reader,
then uses the portable `Program.Dump` to produce the
[GESA representation](../../../specs/AssemblerFormat.md). It uses embedded
debug information when present and also works with binaries compiled using
`--no-debug`. Original source files, extension implementations, and host bindings
are not needed. The binary is not executed or modified.

Without `-o` or `--output`, stdout contains only GESA text, suitable for piping
or redirection. `--addresses` adds the existing zero-based instruction address
prefixes such as `@0000`; the default omits these prefixes. File and stdout
output use UTF-8 without a BOM and retain the dumper's line endings.
When stdout is a terminal, tabs are displayed at four-column stops. Files and
redirected stdout retain the original tab characters.

An explicit output path creates parent directories as needed and replaces an
existing file only after decoding and dump generation succeed, using the same
temporary-file replacement as `compile`. It prints a short success message on
stdout instead of the dump. Input and output paths must differ. Prefer `-o` when
preserving a previous dump on failure matters: shell redirection truncates its
destination before the tool starts.

Options may appear before or after the binary path. Use `--` or a `./` prefix
for input names beginning with `-`; use `./` for such output names. The command
accepts one binary and does not expand wildcard patterns.

Malformed or unsupported binaries return exit code `1` and report a stable
`decode.*` code on stderr, with byte offset, section type, and entry index when
provided by the Reader. File errors use `cli.io`, and invalid arguments use
`cli.usage` with exit code `2`. Failed decoding produces no dump text.

## Format files

> **Since: Unreleased**

```sh
dotnet ges format scripts schemas data/drive.gesd
dotnet ges format --check .
dotnet ges format scripts --indent-size 2 --max-line-length 140
```

`format` lays out scripts (`.ges`), schemas (`.gess`) and documents (`.gesd`) in place, files or whole directories. It changes only white space and
line breaks; comments and the line breaks of the author stay. Only files that change are written. `--check` writes nothing, names each
file that is not formatted and returns `1` if there is one. A file with syntax errors stays as it is, and its errors are reported.
Settings come from `.editorconfig` files; an option comes before them. [Layout](../../../specs/Layout.md) owns the rules, the settings and
the command.

## Check and format GES documents

```sh
dotnet ges document check data/drive.gesd data/weapons.gesd
dotnet ges document check data/*.gesd --schema schemas/*.gess
dotnet ges document check content/hulls.gesd content/units.gesd --schema units.gess
dotnet ges document check content/all.gesd --schema units.gess --store @Hull
dotnet ges document check saves/tides.gesd --program tides.ges
dotnet ges document format data/drive.gesd
dotnet ges document format data/drive.gesd --color
dotnet ges document format data/drive.gesd -o data/drive.gesd.new
dotnet ges document format views/main.gesd --schema schemas/ui-view.gess
dotnet ges document format views/main.gesd --schema schemas/ui-view.gess --blocks
dotnet ges document --help
```

`document check` reads each [GES document](../../../specs/Documents.md) with the
strict document rules and reports every error of each invalid file as
`path(line,column): error document.code: message` on stderr, continuing with the
next file ([All errors](../../../specs/Documents.md#all-errors), at most 100 of a file and a line for the rest; *Since: Unreleased*, before, the first). It prints a short success report on stdout unless `-q` is given and
returns `1` if any document is invalid. `document format` prints one document in
its [layout](../../../specs/Layout.md), which keeps comments, line breaks and the order of entries. `--color` highlights terminal output unless `NO_COLOR`
is set. `-o` writes a UTF-8 file instead, replacing an existing one only after
successful reading; input and output must differ. Schema references are kept,
but schema files are not read without `--schema`. With `--schema`, `document format`
checks a document with a header against its schema first.
`--blocks` (with `--schema` or a built-in schema) prints the document anew in the
[recommended layout](../../../specs/Documents.md#recommended-layout), which reads back to an equal document, and writes the records of schemas with a
[block form](../../../specs/Schemas.md#block-forms) as blocks wherever reading the block back gives the same
record, which converts a view written as nested Maps into blocks once. It refuses a document with comments (`format.comment`), which would be lost.
Invalid arguments use `cli.usage` with exit code `2`.

> **Since: 0.7.0** — `document check --schema`

`document check --schema <file.gess>` reads the given schema files as one strict
UTF-8 schema set before any document; the option is repeatable and file-name
patterns expand as for sources. Schema errors are reported as `ges schema check`
reports them and exit with code `1`. Each readable document with a header is then
checked against its schema as [schema document checking](../../../specs/Schemas.md#document-checking)
describes, so, for example, a version or ref in an unpinned handle field fails with
`document.unexpectedVersion`. `:Schema(:Name)` names a schema of the set;
`:Schema('file.gess')` names a file relative to the document, which must be one of
the given files. Errors with a position use `path(line,column): error code: message`;
errors without one, such as `schema.unknownName` for a schema the set does not
hold, use `path: error code: message`. Documents without a header are only read.

`--param name=literal` (repeatable, Since: 0.7.0) binds a parameter of the schemas of `--schema`, such as
`--param worldWidth=2000m`; the checks then test the bounds that name it, which they skip without a value. A source of
`--schema` must declare the parameter (`error build.unknownParameter: No source of --schema declares the parameter
'x'.`) with a literal of its kind and unit (`error build.parameterType`, as for
[`build --param`](../../../specs/Build.md#running-a-build)); both exit with code `2` before any document is read, as
does `--param` without `--schema` or not written `name=literal` (`cli.usage`).

> **Since: 0.7.0** — built-in schemas

The CLI knows GES's own schemas, today the [build file](../../../specs/Build.md) schema `:GesBuild`. A header that
names one is checked against it without `--schema`, so `dotnet ges document check build.gesd` checks a build file;
`document format --blocks` and the console's `:show` use them too. A schema of `--schema` with the same name comes
first. `dotnet ges schema builtin` lists the built-in schemas and `dotnet ges schema builtin GesBuild` prints the source,
as `ges.cli`, `ges.geometry` and `ges.host` print those of the [modules](../../../specs/Schemas.md#modules-of-ges) that scripts import (Since: Unreleased).
Only GES's own schemas may declare names that begin with `Ges` and an uppercase letter (`schema.reservedName`); the
CLI reads a `.gess` file as GES's own when its text is a source it embeds. See
[Built-in schemas](../../../specs/Build.md#built-in-schemas).

> **Since: 0.7.0** — store files, `document check --store` and `--program`

A document whose header is `:Store(@Type, ...)` is a [store file](../../../specs/Documents.md#stores)
and requires `--schema` or `--program`. `document check` reads all given store files together
as the roots of one store read: without `--store` every handle type their headers
name, in the order the types first appear; with `--store @Type` (repeatable) only
the named types, each of which every given store file must hold, so one type can
be read from a file of several types. Root names are the paths as given, and
imports stay within each root's directory. Entries may pin the entries of every
type of the read; a pin into a type that is not read is `store.invalidPin`. Every
store error is reported as `path(line,column): error store.code: message`, an
unknown reference with a suggested id; a file that cannot be read is
`store.importMissing`. An error about a [name in another entry](../../../specs/Schemas.md#names-in-another-entry) or a
[restricted handle](../../../specs/Schemas.md#restricted-handles) is followed by `path(line,column): note: The entry is declared here.` with the place of that entry. A valid read prints `Checked store @Type: N entries.` per
type unless `-q` is given. A type that neither the schemas nor the Programs
declare is `schema.unknownName`.

`--program <file>` (repeatable) reads the internal stores of a Program: source
files are compiled together with the handle types of `--schema`, `.gesb` files
are read and loaded in order, and both kinds cannot be mixed. An internal type
such a Program declares with `handle @X of :R ...` is read as its host loads it
([loading stores](../../../specs/HostRuntime.md#loading-stores)): ids must lie in
the declared range, and the record constructor fills omitted defaults and checks
the field rules. Compile and link errors are reported as for `compile`.

A document whose header names the state of a type the check reads as a store, such as a loadout
`:Schema(:Composition)` beside the store of `@Composition`, is read after the stores as a
[state document](../../../specs/Documents.md#state-documents) (Since: 0.7.0): its references, such as
`[use: @chassis.rover.basic]`, name entries of the stores read, its own type's included, as those of a root entry do,
and each error is reported at its position in the document, an unknown reference with a suggested id. When the stores
have errors, such documents are not read. Without a store of its type in the check, the document is checked against
its schema alone, where a reference is `document.invalidHandle`.

> **Since: Unreleased** — limits of large files

Store files, the files they import and state documents may be as large as a host with default limits loads them: 16,777,216
characters and 1,048,576 items ([store document limits](../../../specs/HostRuntime.md#store-document-limits)). A document is a
state document when its header names the state of a handle type that `--schema` or `--program` declares, with or without the
store of its type in the check. Every other document keeps the limits of `GesDocument.Parse`, 1,048,576 characters and 65,536 items,
so an application can read what the check accepts. The error `document.limitExceeded` names the limit that applied.
`:show` and the check of `document format` take every document up to the larger limits. There is no option for hosts with higher ones.

In the event console, `:show <file>` displays a `.ges`, `.gesa`, `.gesd` or `.gess` file
on stderr, highlighted with `--color`, and lists each error below the text with
its line, column and code, followed by the line and a caret marker. It neither
loads the file nor fails the session.


## Export stores

> **Since: 0.7.0**

```bash
dotnet ges store export fleet.gesd crew.gesd --schema stores.gess --schema crew.gess -o stores.json
dotnet ges store export fleet.gesd --schema stores.gess --store @Hull --format json
```

`store export` reads the given store files as the roots of one store read, exactly as
`document check` reads them, and writes their entries as a
[store export](../../../specs/Documents.md#store-exports): one JSON document with a store
per handle type in code-point order of the type names, each holding its entries in id
order with the handle and its version, the state as a value JSON V1 value object and the
content hash of the state. `--schema` is required and repeatable; `--store @Type`
(repeatable) limits the export to the named types, otherwise every type the headers name
is exported. `--format json` is the default and the only format. The document is compact
JSON followed by a line feed, so the C# and Swift CLIs write the same bytes. Without
`-o` it goes to stdout; with `-o` an existing file is replaced only after a successful
read and `Exported N stores with M entries -> path.` is printed. Store errors are
reported as for `document check` and exit with code `1`, and so does an entry whose state exceeds the
[limits of value JSON](../../../specs/MessageFormat.md#limits-and-failures), such as 65,536 values, which each state keeps:
`error message.resourceLimit: The entry @Unit:b cannot be written as value JSON V1.` A file without a `:Store(...)`
header is a usage error. Internal types of a Program never leave their host, so there
is no `--program`. The TypeScript client reads the export with `GesStaticStore`
([implementation/typescript/README.md](../../typescript/README.md)).

## Run a build file

> **Since: 0.7.0**

```bash
dotnet ges build
dotnet ges build verify programs --keep-going
dotnet ges build game/build.gesd --check
dotnet ges build --plan dist --param worldWidth=2km
dotnet ges build dist --set godot=/opt/godot/Godot_mono
dotnet ges build dist --force
```

`build` reads a [build file](../../../specs/Build.md) (`build.gesd` in the current directory unless an argument ends
in `.gesd`), checks it against the built-in schema `:GesBuild` and the build validation, selects the named targets and
steps (the target `default` without names, else every step) with everything they depend on, and runs its steps in
dependency order in this process through the commands they name: `schema generate`, `schema layout`, `schema hash`,
`schema check`, `document check`, `check`, `compile` and `store export`. A `run` step starts its program without a
shell, in its `directory` with its `environment` entries, and prints each output line as `<step> | <line>` on the
stream the program wrote it to; another exit code than 0 fails it. A `copy` step copies files into a folder, keeping
their permissions and writing only what changed, and with `clean` removes what no copy into that folder copies. A `headers` step checks that
files hold the lines of a header, such as a license, with `tracked: true` only the files that git tracks
([Headers steps](../../../specs/Build.md#headers-steps), Since: Unreleased). Paths
in the file are relative to it and printed relative to the current directory. A step writes a file only when its
content changes. A step whose arguments, input files and output files, and the CLI itself, are unchanged since its last
successful run prints `<kind> <name>: up to date.` instead of running, and the summary counts it (`0 steps done, 10 up
to date`); the keys live in `.ges-build/state.json` beside the build file, which carries its own `.gitignore`. A key holds the inputs
as they were before the step ran, so an input saved while it runs runs it again; each record rereads the state and
changes only its step, so concurrent builds of one file keep each other's steps. A `run` step runs every
time unless it declares `inputs`, and a step whose commands printed warnings runs again with every build until they are
repaired (Since: Unreleased). `imports` and `open` of a `scripts` or `compile` step are the options `--import` and `--open` of
[its commands](../../../specs/Build.md#imports-of-scripts) (Since: Unreleased); an error in one is printed once per step, an error of a schema once per build.
`--force` runs every step; `--check` and `--plan` ignore the keys
([Incremental builds](../../../specs/Build.md#incremental-builds)).

```text
Build build.gesd, target dist: 10 steps.
schemas check: 2 schemas checked.
generate wire: 2 files written to out/Wire.
generate clientWire: out/client/Pose.ts unchanged.
compile programs: 2 files written to out/programs.
Built target dist: 10 steps done (0.2 s).
```

`--check` writes nothing, compares what each step would write with its files (`error cli.outdated: ...`) and implies
`--keep-going`; `--plan` prints the equivalent `ges` command lines instead of running them; `--keep-going` continues
with the steps that do not depend on a failed one; `--param [set.]name=literal` overrides a set parameter. `run` steps
do not run under `--check` unless they say `checks: true`. Texts and paths name variables as `{name}`: `--set
name=value` comes first, then the variable's environment variable, the gitignored `build.local.gesd`
(`:Schema(:GesBuild_Local)`) beside the build file, its value for this system and its default; `{system}`,
`{architecture}`, `{exe}` and `{root}` are built in. Errors of the file are `build.*` codes at their line and column;
a failed or outdated build ends with `error build.stepFailed` on stderr. Exit codes: `0` success, `1` document,
validation or step errors, `2` usage errors, unknown targets, wrong `--param` values and `--set` of undeclared
variables, `130` after Ctrl-C, which also kills the running program. `--watch` keeps running after the build: every
250 ms it compares the steps' input files and the build file (expanding the file lists again when a directory of a
watched file changed and at least every 2 s), and 200 ms after the last change it builds the changed
steps and those that depend on them again (`watch: src/a.txt changed, rebuilding.`, `watch: waiting for changes.`); a
failed build keeps watching, a changed build file is read again, and one with errors leaves the previous in use; only
Ctrl-C ends it, with `130`. It does not go with `--check` or `--plan`. Both CLIs print the same
text; `scripts/test-cli-build.py` checks them against shared expectations. The codes, the output and the step
commands are specified in [Running a build](../../../specs/Build.md#running-a-build).

```bash
dotnet ges launch
dotnet ges launch local --port 47100 --trace -- --fullscreen
dotnet ges launch dev --no-build
dotnet ges launch local --plan
dotnet ges launch dev --watch
```

`launch` builds a [launch's](../../../specs/Build.md#launches) target as `build` does, skipping the steps that are up
to date unless `--force` is given, and not at all with `--no-build`, then starts its processes together, each as a `run` step does in a process group of its own, and prints each output
line as `<process> | <line>` on the stream it was written to. Without a name it lists the launches with their options.
The launch's parameters follow its name (`--port 47100` or `--port=47100`, a flag as `--trace`) and are replaced as
`{port}` in the processes' texts. A `.gesd` argument right after `--name` is the value of the parameter `name` when the
build file is otherwise known, from another `.gesd` argument or `build.gesd` in the current directory; without either,
or after a flag, it is the build file (see [Command line](../../../specs/Build.md#command-line)); an argument that is exactly an empty parameter is left out. Arguments after `--` go to
the process marked `rest`, otherwise to the first. When one process ends, or on Ctrl-C or SIGTERM, every process group
receives SIGINT, after 5 s SIGTERM and after another 5 s SIGKILL (a second Ctrl-C kills at once); on Windows the
processes share the console and their process trees are killed. Exit codes: the ended process's exit code (`1` if a
signal ended it, with `error build.processEnded` for any failure), `1` for errors of the file, the build or a program
that cannot start, `2` for usage errors and unknown launches (`build.unknownLaunch`), `130` after Ctrl-C and `143`
after SIGTERM. `--plan` prints the build's plan and each process's command line. `--watch` (not with `--plan` or
`--no-build`) keeps the launch running and builds again as `build --watch` does; a process restarts
(`process server: restarting.`, stopped as above, then started again) when a step of its `restart` changed its output,
a failed build restarts nothing, and a process that ends is reported while the others keep running; only Ctrl-C (`130`)
or SIGTERM (`143`) end it ([Watching](../../../specs/Build.md#watching)).

## Language server

> **Since: Unreleased**

`dotnet ges lsp` is the language server for editors. An editor starts it and talks to it over standard input and
output; it takes no other options than `--help` and `--stdio`, which changes nothing. It finds the `build.gesd` that
checks an open file and shows the findings of `dotnet ges build --check` while you type, also in texts that are not
saved. It completes names, shows their declarations and finds their definitions and uses in scripts, schemas and documents.
It writes no file and starts no program.

[Editor setup](../../../docs/guide/Editors.md) shows the configuration of editors.
[Language server](../../../specs/LanguageServer.md) owns the contract. `python3 scripts/test-lsp.py` checks the server
against the build; `--project <folder>` does so for a project of your own, which it only reads.

## Check GES schemas and read binary data

```sh
dotnet ges schema check bot.gess
dotnet ges schema format bot.gess
dotnet ges schema hash bot.gess --root Bot --param worldWidth=5000m --param worldHeight=5km
dotnet ges schema canonical bot.gess --root Bot
dotnet ges schema dump bot.gess --root Bot --param worldWidth=5000m --param worldHeight=5km --data data.bin
dotnet ges schema dump bot.gess --root Bot --param worldWidth=5000m --param worldHeight=5km --data delta.bin --baseline record.bin
dotnet ges schema layout world.gess --root Bot --root Fleet --param worldWidth=2000m -o wire.layout.json
dotnet ges schema generate world.gess --root Bot --param worldWidth=2000m --language csharp --namespace Game.Net -o Bot.g.cs
dotnet ges schema generate world.gess panels.gess --wire world --param worldWidth=2000m --language csharp -o Wire.g.cs
dotnet ges schema generate world.gess view.gess --model view --language csharp --namespace Game.Model -o Model.g.cs
dotnet ges schema generate world.gess panels.gess --wire world --param worldWidth=2000m --language csharp --namespace Game.Net -d Generated/Net
dotnet ges schema generate world.gess view.gess --model view --language csharp --namespace Game.Model -d Generated/Model --split file --check
dotnet ges schema generate map.gess --wire map --language csharp --namespace Game.Net --models Game.Model -o MapWire.g.cs
dotnet ges schema generate network.gess --root Game --param worldSize=2km --language typescript -o game.ts
```

`check` and every other command that reads schemas report every error of every file, one line for each, without those that only follow from another; `format`
prints the source in its [layout](../../../specs/Layout.md) and reports only syntax errors, because it checks no other rule ([Source errors](../../../specs/Schemas.md#source-errors)). *Since: Unreleased;* before, the first error only.

`generate` writes C# or Swift types that write and read the records of the roots without allocating, or
TypeScript modules for browser and Node clients (Since: 0.7.0; both CLIs write identical text, see
[TypeScript](../../../specs/Schemas.md#typescript)), whose models always convert to GES values and whose wire code
rejects `--values` and `--models`; TypeScript rejects `--documents`, `--stores`, `--use-models` and schema sets
and exports every type, so `--access` there only prints `warning cli.ignoredAccess: --access has no effect for TypeScript,
whose generated modules export every type.`; TypeScript wire code for a network whose client owns stores prints
`schema: warning generate.clientOwnedStore: ...`, since the TypeScript client answers those stores as an owner without
objects (both warnings go to stderr and keep the exit code 0);
`--values` adds the conversion to and from GES values and messages, `--checked-exclusivity` keeps the
dynamic exclusivity checks of generated Swift classes, `--message-suffix <text>` names every generated message type
`<Name><text>` (such as `MoveMessage`) in wire and model code so that a message may share its name with a schema, and `--check` fails when the file of `-o` differs
from the generated code. `-d <dir>` (`--out-dir`) writes one file per declaration, or per schema file with
`--split file`, into a directory that `generate` owns: a manifest `.ges-generated.json` lists the files, a later run
removes the ones no longer generated and leaves other files alone with a warning, and `--check` fails for every
changed, missing and surplus file.
`--models <namespace>` lets wire code share the packed types of model code generated into that namespace (`""` for
the global one) and convert each wire record with a model directly to and from it (`ToModel()`, `CopyFrom(model)`); it is
a usage error with `--model`. The models need another namespace than the wire code (`generate.nameCollision` otherwise),
and the same `--access` or a broader one, since the conversion uses the models' types in members of the wire code's
access. Swift declares each namespace component as an enum: wire code extends the components it shares with the models'
namespace, and `--extend-namespace <A>` makes any Swift generation extend the leading part `A` of its namespace, which another
generation of the module declares (`--namespace Game.Panels --extend-namespace Game` beside `Game.World`, or `Game` for both
when two generations share `Game`); C# merges namespaces, so a C# run rejects it. A packed wire root that the models declare gets
its wire members as `<Name>Wire` in the wire namespace: C# extension methods, Swift static members such as
`Wire.MapPointWire.encoded(point)`.

`--wire <group>` takes the roots that the schemas mark `wire(group)`, and `--model <group>` generates plain
model types of the schemas marked `model(group)`, which are never encoded; `--values` converts them to and from the plain values that wire records read and write, and
`--documents` adds `FromDocument` (Swift `init(document:)`) per root and a `Document` type (`ModelDocument` without a namespace) that reads GES document
text by its `:Schema(:Name)` header, checked against the embedded schemas, with errors at their line, column and field path.
`--stores` (Since: 0.7.0) includes `--documents` and adds a typed store `<Name>Store` per handle type whose state
is a model root, whose id is Text and that has no root: it reads store documents, offers entries by id, module and
handle and resolves the handle type for a host. See [Model stores](../../../specs/Schemas.md#model-stores).
Models of `open` schemas (Since: Unreleased) keep the fields that other sources add in `AddedFields` (Swift `addedFields`), and their documents
and stores take the schema set to read and write with. See
[Models of open schemas](../../../specs/Schemas.md#models-of-open-schemas).
`--schemas <Name>` generates one public schema set type `Name` that embeds the sources once and holds their hash, the
parameters, `Bind`, `BindNetwork`, `ReadDocument` and, per network, `Bound`; conversions and documents of the generation
use it. `--use-schemas <A.Name>` uses the set of another generation instead, such as models beside wire code, and
`--import <Module>` adds a Swift import line, for a set in another module. See
[Schema sets](../../../specs/Schemas.md#schema-sets).
`--use-models <group>=<A.B>` lets a model generation use the types that the model generation of `group` declared in the
namespace `A.B` for the parts both lay out alike, so a value of one generation stands in a field of the other;
`<group>=` uses models at the module's top level. The option is repeatable; each part comes from the first named
generation that declares it, so a generation that uses another one's models follows it. See
[Shared models](../../../specs/Schemas.md#shared-models).

`layout` prints the language-neutral generation layout of one or more roots, or of every
declaration that can be a root with `--all-roots` (not an abstract schema, nor one whose dependent fields look up an
anchor that only an enclosing record holds; the declarations that hold it reach it), as JSON, and with `--model` the model layout; a type that several roots share appears once. `hash` prints the schema hash and, with parameters, the binding hash. `dump` lists each field of
binary data with its bit offset, width and value, and ends with the first error; with `--baseline`
the data is a delta against that full record. Formatting drops
comments, so input and output must differ. See [GES schemas](../../../specs/Schemas.md).

## Run from the repository

From the repository root, using the SDK pinned in `global.json` and the .NET 8
runtime:

```sh
dotnet run --project implementation/csharp/GameEventScript.Tool/src --configuration Release -- --help
```

## Install or update from the repository

On macOS or Linux, run this from the repository root:

```sh
./scripts/install-csharp-tool.sh
dotnet ges --help
```

Run the same script again after pulling or editing the source to update the
installation. It builds the entire C# solution in Release configuration, then
packages the tool and installs it for the current user. A build or packaging
failure stops before installation. The script does not run the test suite.

Each invocation creates a unique local prerelease version derived from the
project version, without changing the project file. This ensures that repeated
builds include the current source even when the project version is unchanged.
The script deliberately replaces an installed version with the current checkout,
including when the installed version is newer. Installation uses only the
freshly built package directory; temporary packages are removed afterwards.

An existing `StepH.GameEventScript.Tool` installation in the selected scope is
replaced by `GameEventScript.Tool`. The script first builds and packs the new
tool, then verifies it in a temporary installation before removing the old
package. Subsequent invocations update the new package normally.

The package installs the command `dotnet-ges`, which the .NET CLI resolves as
`dotnet ges`. Updating an existing `GameEventScript.Tool` installation replaces
its old `ges` command automatically; no manual uninstall is needed. The package
ID stays `GameEventScript.Tool`. Direct invocation as `dotnet-ges` also works.

The script can also be invoked by its absolute path from any working directory.
To install or update in a separate directory instead of globally:

```sh
./scripts/install-csharp-tool.sh --tool-path ./artifacts/csharp/tool/install
./artifacts/csharp/tool/install/dotnet-ges --version
```

Relative installation paths are resolved against the caller's working directory.
For global use, ensure that `$HOME/.dotnet/tools` is on `PATH`. With
`--tool-path`, add that directory to `PATH` to use `dotnet ges`, or invoke
`dotnet-ges` by its path as shown above.

## Uninstall from the repository

Remove the global C# `dotnet ges` installation for the current user:

```sh
./scripts/uninstall-csharp-tool.sh
```

For an installation made with `--tool-path`, select the same directory:

```sh
./scripts/uninstall-csharp-tool.sh --tool-path ./artifacts/csharp/tool/install
```

Relative paths are resolved against the caller's working directory, exactly as
with the installer. The script removes `GameEventScript.Tool` and any remaining
legacy `StepH.GameEventScript.Tool` from the selected scope. Other tools and the
installation directory remain intact. An absent GES installation is a successful
no-op; lookup or uninstall errors still fail. No build, package creation, or
network download is required.

## Pack and install manually

```sh
dotnet pack implementation/csharp/GameEventScript.Tool/src --configuration Release -p:Version=0.3.0
dotnet tool install GameEventScript.Tool --version 0.3.0 --add-source ./artifacts/csharp/tool/packages --tool-path ./artifacts/csharp/tool/install
./artifacts/csharp/tool/install/dotnet-ges --help
```

On Windows the installed command is `dotnet-ges.exe`. Build intermediates, binaries,
and packages for this tool are written below `artifacts/csharp/tool`. This local
tool package is separate from the seven libraries produced by the existing
library release and reproducibility scripts.

For project-local use, install into a .NET tool manifest instead of supplying
`--tool-path`. The invocation is then `dotnet ges --help` or
`dotnet tool run dotnet-ges --help`. Global installations also support
`dotnet ges --help` when the tool directory is on `PATH`.

The tool is licensed under Apache-2.0; the package includes the full license.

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

## Opcode profiling

> **Since: 0.5.0**

Pass `--profile report.md` to `run` to collect opcode, source-line and instruction
measurements:

```sh
dotnet ges run game.ges --profile artifacts/profiles/source.md
dotnet ges run game.gesb --profile artifacts/profiles/bytecode.md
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

`bench` measures the steady state of a compiled program inside one process, the same way in both CLIs, so the Swift
runtime, the .NET JIT and .NET NativeAOT can be compared. It is the contract for both implementations:

```sh
dotnet ges bench workload.gesb [--entry <name>] [--warmup <count>] [--iterations <count>] [--min-time <ms>]
                               [--fresh-instance] [--gc-between] [--per-iteration] [--json]
                               [--seed <integer>] [--max-messages <count>] [--max-steps <count>]
ges bench workload.gesb ...
```

- **Input.** Only a compiled `.gesb`; `bench` never compiles. A source file is a usage error.
- **Load.** Reading, decoding and validating the binary, building the Host, linking and the initialization of `Start`
  are timed once as the load time. The Host has the console endpoints of `run`, but they record messages instead of
  writing them, and the limits of `run` (`--max-messages`, `--max-steps`, `--seed` as there).
- **Entry.** One run sends the entry message, by default `Main`, and pumps the Host until it is idle. The message is
  `<entry>(args: [])` when the program handles `<entry>(args)`, otherwise `<entry>()`; a program with neither fails with
  `cli.missingEntry`. A run must not leave delayed messages: waiting would measure sleep, not execution.
- **Warm-up.** `--warmup` untimed runs, by default 50. With `--min-time <ms>`, warm-up continues after that count until
  that much time has passed, which lets the .NET JIT reach its optimized tiers; the output reports the runs done.
- **Measurement.** `--iterations` timed runs, by default 50, each timed with the platform's monotonic high-resolution
  clock (.NET `Stopwatch.GetTimestamp`, Swift `DispatchTime.uptimeNanoseconds`). Only sending and pumping are timed;
  recording a console message stores the message, and everything else, such as the checksum, happens between runs.
- **Fresh instance.** With `--fresh-instance`, every run gets a new Host and instance; creating it is timed separately
  and reported as its median, never as part of a run.
- **Checksum.** After each timed run, the CLI folds the recorded messages into an FNV-1a 64 hash, in order, as one
  UTF-8 line each: the message name, `:` and its arguments' texts joined without separator, as `run` prints them
  (`ErrorCode:7`). The hash over all timed runs, 16 lowercase hexadecimal digits, shows that runtimes compute the same.
- **Failures.** A runtime error, a reached limit, a remaining delayed message or a nonzero `ErrorCode` fails the
  benchmark with exit code 1 and `error cli.benchFailed: <warm-up|iteration> <n>: <reason>`; usage errors exit 2.
- **Statistics.** Milliseconds per run: minimum, median, mean, 95th percentile, maximum and the sample standard
  deviation (n - 1; 0 for one run). Median and p95 interpolate linearly between the closest ranks of the sorted
  samples, at position `(n - 1) * q`.
- **Memory.** .NET reports the bytes allocated on the measuring thread per timed run (mean of
  `GC.GetAllocatedBytesForCurrentThread` differences) and the Gen0, Gen1 and Gen2 collections over the timed phase.
  `--gc-between` runs `GC.Collect`, `GC.WaitForPendingFinalizers` and `GC.Collect` before each run, untimed. Swift uses
  reference counting and has no such counters: it reports them as absent and accepts `--gc-between` without effect.

The text output, on stdout:

```text
Benchmark: workload.gesb, entry Main
Runtime: dotnet-jit 8.0.22 (macos arm64)
Tiering: TieredCompilation=true, TieredPGO=true, ReadyToRun=false
Load: 41.210 ms
Warm-up: 50 runs
Iterations: 50
Time per run (ms): min 9.812, median 10.044, mean 10.101, p95 10.733, max 11.020, stddev 0.231
Allocated per run: 2148760 bytes; collections gen0 41, gen1 0, gen2 0
Checksum: 9d2c4b1f0a8e7d36
```

Swift and NativeAOT print `Tiering: n/a`, Swift `Allocated per run: n/a`. `--fresh-instance` adds
`Instance creation (median): <ms> ms` after the load line, and `--per-iteration` lists `Run <n>: <ms> ms` for every
timed run before the statistics, which shows JIT tiering over time.

`--json` prints one JSON object instead, with these members in this order: `runtime` (`swift`, `dotnet-jit` or
`dotnet-aot`; .NET is AOT when `RuntimeFeature.IsDynamicCodeSupported` is false), `runtimeVersion`, `os` (`macos`,
`linux` or `windows`), `arch` (`arm64` or `x64`), `script`, `entry`, `freshInstance`, `loadMs`, `instanceMedianMs`,
`warmup`, `iterations`, `minMs`, `medianMs`, `meanMs`, `p95Ms`, `maxMs`, `stddevMs`, `allocatedBytesPerIteration`,
`gen0Collections`, `gen1Collections`, `gen2Collections`, `tieredCompilation`, `tieredPgo`, `readyToRun`, `checksum`, and
with `--per-iteration` `samplesMs`. Times are milliseconds with six decimals. Absent values are `null`: the memory
counters on Swift, the tiering settings on Swift and NativeAOT, `instanceMedianMs` without `--fresh-instance`. .NET reads
the tiering settings from the `DOTNET_TieredCompilation`, `DOTNET_TieredPGO` and `DOTNET_ReadyToRun` variables and the
runtime configuration, and `readyToRun` also requires that the Runtime assembly contains precompiled code.

**Steady state and cold start.** `bench` answers how fast a long-running client executes a warmed-up program. A
process started per measurement, as Hyperfine does, measures process start plus the first run instead: under the .NET
JIT that first run executes the Runtime's own code unoptimized. Use Hyperfine for cold start and `bench` for steady
state; [the compute benchmark](../../../examples/compute-benchmark/Benchmarks.md) shows both, and
`scripts/bench-compare.py` compares the Swift CLI and four .NET configurations in one table.
