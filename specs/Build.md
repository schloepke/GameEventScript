<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GES build files

> **Since: 0.7.0**

This document owns GES build files: [GES documents](Documents.md) with the header `:Schema(:GesBuild)` that describe
how a project generates schema code, checks documents, compiles scripts, runs external programs and launches its
processes. It also owns the built-in schemas of the CLIs, through which a build file is checked without `--schema`.

A build file is ordinary document data. Its schema is [`implementation/schemas/build/GesBuild.gess`](../implementation/schemas/build/GesBuild.gess),
which is normative: every field, constraint and default stated there belongs to this contract. This document explains
the rules that the schema expresses and those that it cannot. `ges build` runs a build file's steps
([Running a build](#running-a-build)); `ges launch` builds a launch's target and runs its processes together
([Launches](#launches)).

```gesd
:Schema(:GesBuild)
sets: [
  set #wire, files: ['schemas/Account.gess']
]
steps: [
  generate #clientWire, set: wire, roots: ['Account'], language: #typescript, output: 'client/src/Account.ts'
  documents #data, set: wire, files: ['data/*.gesd', [optional: 'data/local.gesd']]
  run #bundle, program: 'npm', arguments: ['run', 'build'], directory: 'client', after: [clientWire]
]
targets: [
  target #default {
    clientWire
    bundle
  }
]
```

## Schema

The root `:GesBuild` holds lists of `variables`, `sets`, `steps`, `targets` and `launches` and the file-level
`defaults`. Each list entry is a record with a key `name`, an open `:Tag` of at most 32 characters, which its block word
introduces: `set #wire`, `generate #clientWire`, `target #default`. Names are unique per list, `steps` across all of
its kinds, and other entries refer to them by bare name, checked by [`name in`](Schemas.md#dependent-fields) against
the List they name (`document.unknownName`, `document.duplicateName`):

| Type | Refers to |
| --- | --- |
| `:GesBuild_StepRef` | an entry of `steps` |
| `:GesBuild_TargetRef` | an entry of `targets` |
| `:GesBuild_SetRef` | an entry of `sets` |

`steps` is a List of the union `:GesBuild_Step` of the step kinds `generate`, `layout`, `hash`, `schemas`,
`documents`, `scripts`, `compile`, `export`, `run`, `copy` and `headers`, whose head words select the alternative. Every step takes
`after`, steps that must run first, and `systems`, the systems (`#macos`, `#linux`, `#windows`) on which it runs; a step
without `systems` runs on every system.

| Step | Does |
| --- | --- |
| `generate` | generates code of a set, as `ges schema generate`: `language`, `namespace`, the root selection (`roots`, `allRoots`, `wire`, `model`), the generation options and `output` or `folder` |
| `layout` | writes the generation layout of a set, as `ges schema layout` |
| `hash` | writes the hash of one `root` of a set |
| `schemas` | checks a set |
| `documents` | checks documents, against `set` and optionally `stores` |
| `scripts` | checks GES scripts, each file alone or `together`, against the declarations of `set` ([Imports of scripts](#imports-of-scripts)) |
| `compile` | compiles GES scripts to `.gesb`, `debug` information by default, against `set` as `scripts` does |
| `export` | exports store documents of a set as `ges store export` does |
| `run` | runs an external `program` with `arguments` in `directory`, with `inputs` and `outputs` for incremental builds; `checks` makes it run under `--check` |
| `copy` | copies `files` from `base` into `folder`, optionally emptying it first (`clean`) |
| `headers` | checks that `files` hold the `lines` of a header, such as a license ([Headers steps](#headers-steps), *Since: Unreleased*) |

`sets` name schema sets: `files`, the `with` sets they extend and `parameters`, a Map of the set's
[parameters](Schemas.md#set-parameters). `defaults.generate` holds generation options that every `generate` step takes
unless it gives its own; targets have no defaults, so a step's output never depends on the selected target. A `target` lists the steps it builds in its
block body and `includes` other targets. A `launch` names the target it `build`s first, its `parameters` (a
`parameter` with an optional `default`, or a `flag` with the `value` it inserts) and the `process` blocks it starts, each
with `program`, `arguments`, `directory`, `environment`, `systems`, whether it takes the `rest` of the command line and
the steps whose changed output `restart`s it under `ges launch --watch` ([Watching](#watching)).

`variables` declare per-machine values: `variable #godot, environment: 'GODOT', macos: '/Applications/Godot.app'`.
`defaults.messages` is the [level of the message checks](#checked-messages) of every `scripts` and `compile` step that gives none.

`:GesBuild_Local`, a Map of variable values, is the schema of an optional local file beside a build file
([Variables](#variables)).

### Imports of scripts

> **Since: Unreleased**

A `scripts` or `compile` step gives its sources declarations of its `set` and of the [modules of GES](Schemas.md#modules-of-ges). Two optional Lists of at most 64 texts choose which, each
entry spelled as an [`import`](Language.md#imports) without that word:

```gesd
scripts #drones, set: contract, files: ['Drones/**/*.ges'],
  imports: ['@Target', 'inbound DamageEvents leading (drone)', 'outbound LocomotionCommands'],
  open: ['engine.perception', ':navigation.core']
```

| Field | Absent | `[]` | With entries |
| --- | --- | --- | --- |
| `imports`, the [standard imports](Language.md#imports-of-the-host) of every source | every handle type, external type and extension namespace of the set, without its messages, and the messages of `ges run` | nothing | just what the entries name |
| `open`, what a source may [import itself](Language.md#what-is-open) | everything, or what the [sets of imports](Language.md#sets-of-imports) in `imports` open | nothing | just what the entries name |

- An entry may name a [set of imports](Schemas.md#sets-of-imports) of the schemas, as in `imports: ['DroneScripts']`; without `open` the set says what is open.
- They are the options `--import` and `--open` of `ges check` and `ges compile`, one per entry in their order; an empty List is the option with
  an empty text, `--import ''` or `--open ''`.
- `imports` without `set` names the modules of GES, such as `'ges.geometry'`, and the [module of the CLIs](Schemas.md#the-module-of-the-clis), `ges.cli`. `open` without `set`, and an entry that is blank or begins with `-`, is `build.invalidStep`. Entries are `:GesBuild_Text`, so they may name
  [variables](#variables).
- What an entry names is checked when the step runs, by the compiler. An error in one is reported at source `imports` or `open` with its place in
  the List as the line, once per step however many files the step checks, before the line `<kind> <name>: failed.` that names the step:

  ```text
  imports(2,1): error validate.unknownImport: The schemas have no type :Nothere.
  scripts drones: failed.
  ```

  One in an entry of a set of imports names the schema source instead, such as `Contract/Scripts.gess(4,3)`, and stands [once in a build](#running-a-build).

- A call of an extension that no import brings is the error [`validate.undeclaredExtension`](Language.md#undeclared-extensions).
- Messages of the set reach a script only by an import with their direction, and the [message checks](#checked-messages) judge handlers and
  sends against what is imported. Without `imports` these are the messages `ges run` exchanges with every program, such as `Main(args)` and
  `ConsoleOut`; a step with `imports` that needs them names them, as in `'inbound Main from ges.cli'` and `'outbound Console by name from ges.cli'`.

The field `imports` of a `generate` step is another: it names Swift modules.

### Checked messages

> **Since: Unreleased**

`messages` of a `scripts` or `compile` step is the level of the [message checks](Language.md#message-checks), `#off`, `#warn` or `#error`, and
`defaults.messages` the level of the steps that give none. Without both it is the one of the CLI, `#warn`:

```gesd
defaults: [messages: #error]
steps: [
  scripts #drones, set: contract, files: ['Drones/**/*.ges'], together: true, imports: ['DroneScripts']
  scripts #sketches, files: ['Sketches/*.ges'], messages: #off
]
```

- It is the option `--messages` of `ges check` and `ges compile`, which `--plan` shows and the key of the step holds only where the file gives a level.
- A step with warnings runs again with every build until they are repaired ([Incremental builds](#incremental-builds)); at `#error` it fails.
- Files that send to each other are judged apart unless `together` is true, so each needs an import of what the other sends or takes.
- A build in which steps without a level warn of messages says once, before its summary, how to turn that off.

### Paths and file lists

`:GesBuild_Path` is a path with `/` separators, relative unless a variable such as `{root}` makes it absolute, at most
256 characters; `:GesBuild_Text` is a text of at most
1024 characters. File lists (`files`, `inputs`) hold `:GesBuild_Input`, either a path or the marker
`[optional: 'path']`, a `:GesBuild_Optional` record. A path that matches no file is an error when the build runs;
the marker states that the entry may match nothing, such as a file that only exists after a first run. The marker is
written as a Map because a block cannot stand inside the List of a labelled value.

Paths are relative to the build file's directory and normalized lexically: empty and `.` segments vanish, `..` removes
the segment before it and may lead outside the directory. A segment of a file-list entry may hold the wildcards `*`, any
run of characters, and `?`, one Unicode scalar; the whole segment `**` matches any number of directories. Names
compare case-sensitively by Unicode scalars, on every file system. An entry without wildcards names one file, which must
exist. Expansion walks the directory before the first wildcard segment, never follows symbolic links, matches names
that begin with `.` like any other, and returns the files in [scalar order](Semantics/Determinism.md#text-order) of their paths; each file is taken
once, in the order of the entries, and `exclude` patterns remove files from the result. An entry that matches nothing is
`build.noMatch` unless it is optional, and so is a `files` list that `exclude` empties.

### Variables

> **Since: 0.7.0**

Every `:GesBuild_Text` and `:GesBuild_Path` of a build file may name a variable as `{name}`: the paths and texts of
sets, steps and launches, file-list entries and `exclude` patterns included, but not the values of variables, which are
taken as written, nor other texts such as namespaces. `{{` and `}}` write one brace; a `{` that no name and `}` follow is
an ordinary character. A document never reads the environment; `ges build` replaces the names after reading it. A
variable's value is the first of

1. `--set name=value`;
2. the environment variable that `environment` names, unless it is unset or blank;
3. the entry `name` of `build.local.gesd` beside the build file;
4. the value for this system: `macos`, `linux` or `windows`;
5. `default`.

The built-in variables are `{system}` (`macos`, `linux` or `windows`), `{architecture}` (the architecture of the
running CLI in the spelling of .NET runtime identifiers: `arm64` or `x64`), `{exe}` (`.exe` on Windows, empty
elsewhere) and `{root}` (the absolute directory of the build file, with `/` separators); a declaration may not take
their names (`build.duplicateName`), nor may `--set` or `build.local.gesd` give them. A name that is no variable is
`build.unknownVariable` at the text that names it; the texts of a launch's processes also know its parameters, which
`ges launch` replaces ([Launches](#launches)). A variable without a value is an error only when a step that runs uses it, through its own texts or the
sources of its set: `build.missingVariable` at the text, for instance

```text
build.gesd(40,22): error build.missingVariable: 'godot' has no value on linux; set GODOT, add it to build.local.gesd or pass --set godot=….
```

A step that its `systems` skip and a `run` step that `--check` skips use nothing, so a Godot path is never needed on a
Linux CI machine.

`build.local.gesd` is a document `:Schema(:GesBuild_Local)` whose `variables` Map gives Text values by variable name:

```gesd
:Schema(:GesBuild_Local)
variables: [godot: '/opt/godot/Godot_mono']
```

It belongs to one machine, so projects list it in `.gitignore`. Its document errors stop the build as those of the build
file do; a name that the build file declares no variable for is `build.unknownVariable` and a value that is no Text
`build.variableType`, at its position in `build.local.gesd`.

## Running a build

> **Since: 0.7.0**

```text
ges build [<build.gesd>] [<target|step> ...] [--check | --plan | --watch] [--keep-going] [--force]
          [--param [<set>.]<name>=<literal> ...] [--set <name>=<value> ...]
```

The build file is the argument that ends in `.gesd`, otherwise `build.gesd` in the current directory. Both CLIs run it
the same way and print the same text, except for durations; `dotnet ges` prints `ges` in its plan too.

1. **Reading.** The document check against `:GesBuild` runs first and reports [its errors](Documents.md#all-errors) as `ges document check`
   does: `path(line,column): error document.code: message`.
2. **Validation.** Then `build.local.gesd` is read, the variables are replaced, and the build validation reports every
   error below, in file order, as `path(line,column): error build.code: message`, followed by those of
   `build.local.gesd`. Any error of these stages stops the build before a step runs. A `--set` for a name that is no
   declared variable exits with code 2.
3. **Selection.** Each name is looked up as a target, then as a step: a target selects its members and those of the
   targets it includes, a step itself. Without names the target `default` is built, or every step if there is none. The
   selection grows by everything its steps depend on. Every variable without a value that a selected step uses is
   `build.missingVariable`, unless the step does not run here.
4. **Order.** A step depends on the steps of its `after`, `useSchemas` and `useModels`, and on every other step that
   writes a file one of its inputs matches: a source of its set or of the sets that set builds on, or an entry of its
   `files` or `inputs`; a pattern that could match inside a step's `folder` counts, and so does a pattern that could
   match an entry of a `run` step's `outputs`, an entry with wildcards counting as the folder before its first wildcard
   segment. A `headers` step does not depend on a step whose files its `exclude` leaves out
   ([Headers steps](#headers-steps)). Steps run in dependency order, among the steps that are ready the earliest in the file first.
5. **Parameters.** The parameters of every set a selected step uses must be declared by a source of the set
   (`build.unknownParameter`), with a literal of the declared kind and unit (`build.parameterType`): `:Number`,
   `:Percentage` or `:Quantity(unit)`. A set's values extend those of the sets it builds on. `--param name=literal`
   overrides the value in every selected set whose sources declare it, `--param set.name=literal` in that set alone; a
   name that no such set declares, an unknown set or a literal of the wrong kind exits with code 2. A `generate`,
   `layout` or `hash` step passes only the values that its roots reach, model code none; a `documents` step passes
   every value of its set. `ges document check --param name=literal` checks its values against the sources of
   `--schema` with the same codes and exit code.
6. **Steps.** Each CLI step runs in process as the CLI command its kind names, on the paths of its files relative to the
   current directory; `run` and `copy` steps follow [their own rules](#run-steps), and so do
   [`headers` steps](#headers-steps). A step with `systems` that excludes
   this system prints `skip <kind> <name>: only on <systems>.` and counts as skipped. A step whose key is unchanged since
   its last successful run prints `<kind> <name>: up to date.` instead of running ([Incremental builds](#incremental-builds)).

| Step | Runs |
| --- | --- |
| `generate` | `schema generate` on the sources of `set` with the root selection, the options of the step over `defaults.generate`, `--use-schemas` of the `useSchemas` step's namespace and set, one `--use-models <model>=<namespace>` per `useModels` step in the order written, and `-o output`, or `-d folder` with `--split` |
| `layout` | `schema layout`, printed into `output` |
| `hash` | `schema hash --root root`, printed into `output` |
| `schemas` | `schema check` |
| `documents` | `document check` on `files` with `--schema` of the set's sources, `--param` of every parameter value of the set and `--store` of `stores`; store files and state documents have the [limits of a host's stores](Documents.md#limits), other documents their own |
| `scripts` | `check` on each file, or on all `together`, with `--schema` of the set's sources, `--import` and `--open` of [`imports` and `open`](#imports-of-scripts) and `--messages` of the [level](#checked-messages) |
| `compile` | with the same options, `compile` of each file into `folder`, keeping its path below the directory before the pattern's first wildcard segment, with `.gesb` instead of its extension; with `together`, one Program into `output`; `--no-debug` when `debug` is false |
| `export` | `store export` into `output`, with the limits of a host's stores |

A default that does not concern a step's language or code kind, such as `access` for TypeScript, is not passed; the same
option written on the step itself is `build.invalidStep`.

A step writes a file only when its content changes. `--check` writes nothing: every step runs its checks and compares
what it would write with the files, reporting each difference as `error cli.outdated: …`; outdated files fail the
build, and `--check` implies `--keep-going`. A `run` step does not run under `--check` and prints
`skip run <name>: not run with --check.`, unless it says `checks: true`. `--plan` runs nothing and prints each step as
the `ges` commands it runs, one line each, with an output that a command prints redirected by `-o` or, for `schema
hash`, `>`; arguments are quoted for a POSIX shell, and an entry that matches nothing yet is printed as written. A `run`
step prints as a shell runs it, its `environment` entries before the program, in `(cd <directory> && …)` when its
directory is not the current one; a `copy` step prints `copy <name>: <files> [except <patterns>] [below <base>] into
<folder>[, cleaning it].`, and a `headers` step
`headers <name>: <lines> in the first <within> lines of <files> [except <patterns>][, tracked by git].`

### Run steps

> **Since: 0.7.0**

A `run` step starts `program` with `arguments` without a shell, so no argument is split, expanded or quoted. Its working
directory is `directory`, by default the build file's directory; one that does not exist is `build.noMatch`. Its
environment is the CLI's with the `environment` entries, each written `NAME=value` (else `build.invalidStep`), set over
it. Standard input reads the null device. A `program` with a directory separator is a path relative to the working
directory; a bare name is the first executable file of that name in the directories of `PATH`, on Windows with each
extension of `PATHEXT`; none is `build.programNotFound` at `program`. On Windows a `.cmd` or `.bat` program runs
through `cmd.exe`, which interprets `"&|<>^%` in its arguments whatever their quoting; an argument with one of them is
`build.unsafeArgument`. The `inputs` must match files as every file list does (`build.noMatch`); they and `outputs`
order the build and make up the step's key ([Incremental builds](#incremental-builds)), while `ges build` checks
neither what the program reads nor what it writes, and `outputs` take part in no `build.outputConflict`.

The step prints `run <name>: <program and arguments>` before the program starts. Each line the program writes is
printed with `<name> | ` before it on the stream it was written to, as soon as it ends: lines end at `\n`, one `\r`
before it is removed, the bytes are read as UTF-8 with replacement characters, and a last line without `\n` is printed
when the program ends. An exit code of 0 prints `run <name>: done.`; any other prints
`run <name>: failed with exit code N.` and fails the step; a program ended by a signal reports 128 plus the signal.

```text
run server: swift build --product DoctrineServer --configuration release
server | Building for production...
server | Build complete! (41.20s)
run server: done.
```

A `copy` step copies every file of `files`, less those of `exclude` and those inside its own `folder`, into `folder`.
Each file keeps its path below `base`, or without `base` below the directory before its pattern's first wildcard
segment; a file outside `base` is `build.invalidStep`, two files on one path `build.outputConflict`. A file is written
only when its bytes or its permissions differ, and takes the permissions of its source (of the file a source named as a
symbolic link points to), so an executable stays executable; symbolic links are never followed. With `clean`, the files
and symbolic links in `folder` that no `copy` step into the same folder that runs here copies are removed, and then the
directories that this left empty; the folder must lie inside the build file's directory and may not be that directory
itself (`build.unsafeClean`). Several `copy` steps may write into one folder, which no other kind of step may write
into. The step prints `copy <name>: N files copied to <folder>[, K removed].` or
`copy <name>: <folder> unchanged (N files).`; under `--check` it reports changed and missing files and, with `clean`, the files it would remove (`error cli.outdated: <file> is not
copied.`).

### Headers steps

> **Since: Unreleased**

A `headers` step checks that files of any kind hold a header, such as a copyright and a license identifier:

```gesd
headers #license, lines: ['Copyright 2026 Ada Lovelace', 'SPDX-License-Identifier: Apache-2.0'],
  files: ['**/*.swift', '**/*.py', '**/*.ges'], exclude: ['**/Generated/**'], tracked: true
```

| Field | Meaning |
| --- | --- |
| `lines` | 1 to 16 texts, the lines of the header in their order |
| `files`, `exclude` | the files, as [every file list](#paths-and-file-lists) |
| `within` | how many lines from the start of a file may hold the header, 1 to 100, by default 6 |
| `tracked` | takes only the files that git tracks, by default false |

Of the first `within` lines of a file, those that hold any of `lines` must be as many as `lines` has, the first of them
with the first text, and so on. So the header stands there once, in order. A text matches anywhere in a line, byte for
byte: comment signs do not matter, and a shebang, a prolog or a byte order mark may come first. Other lines may stand
between. Lines end at `\n`, `\r\n` or `\r`. The whole file must be UTF-8.

Every file that fails gets one line on standard error, in scalar order of the paths. Then the step prints
`headers <name>: failed.` and fails, also under `--check`, where it runs as always. Without a finding it prints
`headers <name>: N files checked.` It never changes a file.

```text
src/main.swift: error build.missingHeader: 'SPDX-License-Identifier: Apache-2.0' is missing in the first 6 lines.
src/tool.py: error build.missingHeader: The header lines do not stand once each and in order in the first 6 lines.
src/old.py: error cli.invalidEncoding: Expected valid UTF-8.
```

`cli.io` reports a file that cannot be read. No `lines`, a blank one, one with a line break and more `lines` than `within`
are `build.invalidStep`.

The step runs after the steps that write files its entries may match. It does not wait for those whose output an
`exclude` pattern leaves out, a folder by a pattern that ends in `**`. So a check of `**/*.swift` without the generated
folders generates nothing first.

With `tracked: true` the step asks git once for its list and matches the entries against it. Paths that git lists are
those below the build file's directory.

- An entry that matches no file of the list is `build.noMatch` unless it is optional.
- A file that git tracks but that was deleted counts as missing, so it is no finding. A symbolic link counts only where an
  entry without wildcards names it.
- Without git on `PATH`, or where git finds no repository or refuses it, every matching file is checked. The build then
  says once, before its summary:
  `note: 'tracked: true' needs git and a repository; without them every matching file is checked.`
- The command is `git -c core.fsmonitor=false ls-files -z`, started without a shell in the build file's directory, with
  `GIT_NO_LAZY_FETCH=1` and `GIT_ALLOW_PROTOCOL=none` in its environment. So git starts no program that the configuration
  of the repository names: no file system monitor, and no transport to fetch objects that a partial clone lacks.
- `--plan` does not start git.

Ctrl-C (SIGINT) ends the build at once: the CLI kills the running program with everything it started, removes its
temporary folder and exits with code 130 without a message.

### Incremental builds

> **Since: 0.7.0**

`ges build`, and `ges launch` when it builds, skip a step whose key equals the key of its last successful run: the step
prints `<kind> <name>: up to date.` and counts as done for the steps that depend on it. A step's key is a SHA-256 digest
over

- the CLI, its version as `--version` prints it, and an identity of the program files it runs from: the SHA-256 digest
  of each GameEventScript assembly of `dotnet ges` (of its executable when it is a native build), and of the `ges`
  executable, which on Linux may be the build ID its linker derived from the content. So every new version, each of the
  two CLIs and a rebuilt CLI with an unchanged version (a local development build) build with keys of their own. The
  CLI computes the identity once, when the first key needs it; a CLI that cannot read its own files computes no keys,
  and every step runs;
- the step's kind, name and resolved arguments, with its parameters (also those of `--param`) and variables (also those
  of `--set`): for a CLI step the arguments of the commands it runs, as `--plan` prints them but with paths relative to
  the build file, and the files they write; for a `run` step its program, arguments, directory and `environment`
  entries; for a `copy` step its folder, `clean` and each file with its destination; for a `headers` step its `lines`, `within` and `tracked`;
- its input files in scalar order of their paths, each with its content hash and permissions: the sources of its set
  and of the sets that set builds on, for a `generate` step also those of its `useSchemas` and `useModels` steps; the
  files of `files` less `exclude`; a `run` step's `inputs`; a `copy` step's files; the files that a `headers`
  step selects, so a file that git starts to track counts too;
- its output files with the same: an `output`; the files of a generated `folder` that its manifest lists, and the
  manifest; the programs of a `compile` folder; the destinations of a `copy` step and, with `clean`, the files in its
  folder that it would remove; the entries of a `run` step's `outputs` as written, and the files they name: an entry
  with wildcards the files it matches, a directory every file below it but a `.ges-build` folder. A missing file counts
  as missing.

An input file that an entry names as a symbolic link (wildcards never reach one) counts as the file it points to, with
that file's content hash and permissions, because the step reads that file: a changed target runs the step again. A link
that points to no file matches nothing, as a missing file does. An output that is a symbolic link, and a symbolic link
inside an output directory, counts with the path it points to, never followed.

So a changed or added source, a hand-edited or deleted output and a changed parameter or variable run the step again,
and a step that reads another step's outputs runs again when that step changed them. A key covers what the step
declares: files that a `run` program reads without listing them in `inputs` do not count. A `run` step without `inputs`
has no key and always runs. A step whose key cannot be computed, because an entry matches nothing or a file cannot be
read, runs and reports its error.

After each step that runs, the build records its key, or forgets the step when it failed, printed warnings or has no key; a step that does
not run (selected out, skipped for its system or blocked by a failure) keeps its entry. The recorded key holds the
arguments and input files as they were before the step ran, and the output files as they are after it: an input that
changes while the step runs (by hand, by another program or by the step itself) runs the step again in the next build or
`--watch` round. `--force` runs every selected step and records its key. `--check` and `--plan` neither read nor write
the keys: `--check` always compares every step.

> **Since: Unreleased** — steps with warnings

A CLI step that succeeds although its commands print warnings, such as those of the
[compiler](Diagnostics.md#stable-codes) for `scripts` and `compile` steps or those of `schema generate`, prints
them on standard error in front of its line and counts as done, but is not recorded. So it runs again with every build,
and its warnings return until they are repaired. A step that depends on it is up to date as long as the files it reads are
unchanged. The output of a `run` step's program never counts as warnings.

The keys live in `.ges-build/state.json` beside the build file, which is written atomically after each step that changes
it, so that an interrupted build keeps the keys of the steps it finished. Before writing, the CLI takes an exclusive lock
on `.ges-build/state.lock` (`flock` on macOS and Linux, a share lock on Windows), reads the state again and changes only
the entry of that step, keeping the other entries of a state in canonical form as they are then, and holds the lock until
the new state replaced the old one, so that builds of one build file running at the same time, also of both CLIs, keep
each other's steps; when two of them record the same step, the last writer wins. The lock file stays and counts as no
input or output of any step. Beside it the CLI writes `.ges-build/.gitignore` with `*`, which keeps the folder out of version
control. The state is canonical JSON: an object `steps` with one entry per step name in scalar order, each a key of 64
lowercase hexadecimal digits, and `version` 1, without spaces, ending with a line break:

```json
{"steps":{"types":"444a1013…","wire":"5896029b…"},"version":1}
```

A state that is not exactly in this form, of another version included, counts as empty as a whole, so that every step
runs; the entries of steps that the build file no longer declares are dropped. A state that cannot be written prints
`warning cli.io: <path> cannot be written; the steps it misses run again.` once, and the build goes on.

### Output

Standard output carries the header, a line per step and the summary; standard error carries diagnostics, the lines of
outdated files and the failure summary:

```text
Build build.gesd, target dist: 10 steps.
schemas check: 2 schemas checked.
generate wire: 2 files written to out/Wire.
generate clientWire: out/client/Pose.ts unchanged.
compile programs: 2 files written to out/programs.
Built target dist: 10 steps done (0.2 s).
```

A second build without changes prints `<kind> <name>: up to date.` per step and
`Built target dist: 0 steps done, 10 up to date (0.1 s).`; the summary counts the steps that ran (`done`), were up to date
and were skipped (`, K skipped`), each part only when it is not zero, apart from `done`.
The header names what was selected (`target dist`, `step pin`, or `all steps`); `--check` says `Check` and `Checked`.
A step line reports what the step did: `N schemas checked`, `N documents checked`, `N programs checked`,
`N files checked as one program`, `N files checked` for `headers`, `<file> written` or `unchanged`, or for a folder `N files written to <folder>[, K removed]`
or `<folder> unchanged (N files)`, counted over the files of its generation manifest. A failing step prints the
diagnostics of its commands and `<kind> <name>: failed.`; an error at a place in a schema stands once in a build, at the first step
that finds it, and another step that fails for it prints only its own line (*Since: Unreleased*). The steps that depend on a failed step do not run, and without
`--keep-going` neither does any later step. An outdated step prints `<kind> <name>: outdated (N files).` and the
`cli.outdated` lines; it blocks no other step. A failed build ends with

```text
build.gesd: error build.stepFailed: Check failed: 1 step outdated (layout types), 1 step failed (documents data), 2 steps not run.
```

### Codes and exit codes

| Code | Reported for |
| --- | --- |
| `build.notFound` | a build file that does not exist |
| `build.duplicateName` | a target named like a step, a built-in variable name (`system`, `architecture`, `exe`, `root`), a launch parameter named like an option of `ges launch` (`no-build`, `watch`, `help`, `set`, `plan`, `force`) or a variable, or declared twice, a process declared twice in a launch |
| `build.unknownVariable` | a `{name}` that no variable declares, a `build.local.gesd` entry or a `--set` (exit code 2) for a name that is no declared variable |
| `build.missingVariable` | a variable without a value that a step that runs uses |
| `build.variableType` | a `build.local.gesd` value that is no Text |
| `build.invalidStep` | a step whose fields do not fit: not exactly one of `roots`, `allRoots`, `wire` and `model` (`generate`, `layout`); not exactly one of `output` and `folder` (`generate`); `split` with `output`; `documents`, `stores` or `useModels` without `model`; `checkedExclusivity` or `models` with `model`; `extendNamespace` or `imports` for another language than Swift; both `schemaSet` and `useSchemas`; `compile` without `folder`, or with `together` and without `output`; `imports` or `open` of a `scripts` or `compile` step without `set`, or with an entry that is no import; `headers` without `lines`, with a blank one, one with a line break or more of them than `within`; an `environment` entry not written `NAME=value`; a launch `flag` without `value` or with `default`, a launch `parameter` with `value`, more than one process of a launch with `rest` |
| `build.invalidReference` | `useSchemas` naming no `generate` step with a `schemaSet` of the same language, `useModels` naming no `generate` step with `model` of the same language |
| `build.cycle` | a cycle of step dependencies, of sets through `with` or of targets through `includes`, at the reference that closes it |
| `build.outputConflict` | two steps writing the same file, or one writing into the `folder` of another, at the later step's output; copy steps may share folders, `run` outputs are not checked; two files of one step on one path |
| `build.unsafeClean` | a `copy` with `clean` into the build file's directory or outside it |
| `build.unknownTarget` | a name that is neither a target nor a step |
| `build.unknownParameter` | a parameter that no source of its set declares, or a `--param` that no selected set declares (in `ges document check`: no source of `--schema`) |
| `build.parameterType` | a parameter value of another kind or unit than its declaration, here or in `ges document check --param` |
| `build.missingHeader` | a file that does not hold the lines of a `headers` step |
| `build.noMatch` | a file-list entry that matches nothing, a `files` list that `exclude` empties, a `run` directory that does not exist |
| `build.programNotFound` | a `run` program that does not exist, is not executable or is not on `PATH`, or that does not start |
| `build.unsafeArgument` | on Windows, an argument with `"&\|<>^%` for a `.cmd` or `.bat` program |
| `build.stepFailed` | the summary of a build in which a step failed or, with `--check`, was outdated |
| `build.unknownLaunch` | a `ges launch` name that is no launch (exit code 2) |
| `build.processEnded` | the summary of a launch whose process ended with another exit code than 0 or through a signal |

| Exit code | Meaning |
| --- | --- |
| 0 | every selected step is done or skipped, or the plan was printed |
| 1 | a document or validation error, a failed or outdated step, a missing build file |
| 2 | a usage error (`cli.usage`), an unknown target or step, a wrong `--param`, a `--set` of no declared variable |
| 130 | interrupted by SIGINT (Ctrl+C), which ends the CLI and the running program at once; the only end of `--watch` |

## Launches

> **Since: 0.7.0**

```text
ges launch [<name>] [<build.gesd>] [--no-build | --watch] [--force] [--plan] [--set <name>=<value> ...]
           [--<parameter> <value> | --<parameter>=<value> | --<flag> ...] [-- <argument> ...]
```

`ges launch` reads and validates the build file as `ges build` does (stages 1 and 2 of
[Running a build](#running-a-build)), including `--set`. Without a name it lists the launches, one line each with their
options (a parameter with a default in brackets), the target they build and the processes they start:

```text
Launches in build.gesd:
  server: builds contract, starts server.
  dist [--address <value>]: builds dist, starts client (only on macos).
```

A name that is no launch is `build.unknownLaunch` with exit code 2.

### Command line

The build file is the argument that ends in `.gesd`, otherwise `build.gesd` in the current directory. `--no-build`,
`--watch`, `--force`, `--plan`, `--set` and `--help` may stand anywhere before `--`; the first other argument is the launch's
name, and the launch's parameters follow it: `--name value` or `--name=value` for a parameter, `--name` for a flag. An argument that
ends in `.gesd` and directly follows an option `--name` without `=` is the value of `name` when `name` is a parameter,
not a flag, of the selected launch and the build file is otherwise determined: by another `.gesd` argument that follows
no such option, or by `build.gesd` in the current directory. Otherwise it is the build file: when nothing else determines
one (then exactly one such argument may stand), and after a flag or a name that is no parameter of the launch, the
`--name` before it then standing alone. When that `--name` is a parameter of the launch, it has no value, which is a usage
error that names the build file it became:
`<x.gesd> was taken as the build file, so --<name> has no value; write --<name>=<x.gesd> if it is the value.`
Two build files are a usage error (`Specify one build file.`). `--name=value`
always gives a parameter its value. Every argument after `--` is passed on as written. A usage error (`cli.usage`, exit code 2) is an option before the name,
an argument that is no option, an unknown parameter, a parameter given twice, a flag with a value, a parameter without its
value, a parameter without `default` that is not given, and `--watch` with `--plan` or `--no-build`
([Watching](#watching)).

### Parameters

A `parameter` takes the text the command line gives, as written, otherwise its `default`; a `flag` takes its `value`
when it is given, otherwise the empty text. The texts of `default` and `value` name variables only; the texts of a
process (`program`, `arguments`, `directory`, `environment`) name variables and the launch's parameters as `{name}`. An
argument that is exactly `{name}` of a parameter whose value is empty is left out, so that a flag inserts or omits an
argument:

```gesd
launch #server, build: contract, parameters: [[name: #port, default: '47000'], [name: #trace, kind: #flag, value: '--trace']] {
  process #server, program: 'swift', arguments: ['run', 'Server', '--port', '{port}', '{trace}']
}
```

`ges launch server --port 47100` runs `swift run Server --port 47100`, `ges launch server --trace` runs
`swift run Server --port 47000 --trace`. A parameter's name is no option of `ges launch` (`no-build`, `watch`, `help`,
`set`, `plan`, `force`) and no variable's name (`build.duplicateName`).

### Starting

1. Unless `--no-build` is given, the launch first builds its `build` target as `ges build <target>` does, with its
   output, skipping the steps that are up to date ([Incremental builds](#incremental-builds)) unless `--force` is
   given; a failed build ends the launch with exit code 1 before any process starts (under `--watch` it keeps
   watching, [Restarting processes](#restarting-processes)). A variable without a value that a
   selected step or a process that runs here uses is `build.missingVariable`.
2. The processes whose `systems` include this system are checked as `run` steps are: a missing `directory`
   (`build.noMatch`), a program that is not found (`build.programNotFound`), unsafe arguments on Windows
   (`build.unsafeArgument`). Programs are resolved after the build, so a launch may start what its build made. Any
   error starts no process.
3. The launch prints `Launch <file>, <name>: N processes.` and starts the processes in file order, each after the line
   `process <name>: <program and arguments>`; a process of another system prints
   `skip process <name>: only on <systems>.`
4. Each process runs as a `run` step does: without a shell, in its `directory` (by default the build file's), with its
   `environment` entries over the CLI's environment and standard input from the null device. The arguments after `--`
   follow the arguments of the process marked `rest`, otherwise those of the first process that runs here. Each line of
   its output is printed with `<name> | ` before it, on the stream it was written to, as for `run` steps. The processes
   run concurrently, so the lines of different processes interleave with each other and with the CLI's own lines in
   whatever order they arrive, even when one process waits for another; only the lines of one process keep their order
   on each stream, and they come before the line that reports its end.

On macOS and Linux each process runs in a process group of its own, so that the terminal's Ctrl-C reaches only the CLI,
which forwards it, and a signal reaches everything the process started. On Windows the processes share the CLI's
console, which gives each of them Ctrl-C.

`--plan` runs nothing: it prints the build's plan (unless `--no-build`), then each process as `process <name>: ` and
the line a shell would run, as a `run` step prints in a plan, and the `skip` lines.

### Stopping

A launch runs until one of its processes ends, or until the CLI receives Ctrl-C (SIGINT) or SIGTERM; under `--watch`
only the signals end it ([Restarting processes](#restarting-processes)). Then it stops every
process together: each process group receives SIGINT, the groups that still run SIGTERM after 5 s and SIGKILL after
another 5 s; a second Ctrl-C sends SIGKILL at once. The group of a process that ended receives them too, since it may
hold what that process started, until the CLI sees it empty: from then on its id may name another process group, so the
CLI never signals it again. Ended processes that nobody has reaped, as in a container whose first process reaps none, do
not keep a group. The launch waits until every process and the other members of its group have ended (after
SIGKILL only for the processes) and at most 1 s more for their output. On Windows the processes receive no signal: after
a Ctrl-C they have 10 s before their process trees are killed, and when a process ends, the trees of the others are
killed at once.

The process that ended prints `process <name>: ended with exit code N.`, on standard output for 0 and on standard error
otherwise, or `process <name>: ended by signal S.` on standard error, once its output has ended; then each other process
prints `process <name>: stopped.` in file order. A launch whose process ended with another exit code than 0 or through a
signal ends with

```text
build.gesd: error build.processEnded: Launch local stopped: process server ended with exit code 3.
```

```text
Launch build.gesd, local: 2 processes.
process server: swift run DoctrineServer
process client: /Applications/Godot_mono.app/Contents/MacOS/Godot --path Clients/Godot -- --connect 127.0.0.1:47000
server | Listening on 127.0.0.1:47000
client | Godot Engine v4.3.stable.mono.official
process client: ended with exit code 0.
server | Stopping
process server: stopped.
```

| Exit code | Meaning |
| --- | --- |
| 0 | the process that ended exited with 0, no process runs on this system, or the launches or the plan were printed |
| N | the process that ended exited with N |
| 1 | a signal ended the process; a document or validation error, a failed build, a process that cannot start |
| 2 | a usage error (`cli.usage`), an unknown launch, a `--set` of no declared variable |
| 130 | stopped by SIGINT (Ctrl+C) |
| 143 | stopped by SIGTERM |

## Watching

> **Since: 0.7.0**

`ges build --watch` and `ges launch --watch` keep running after the first build and build again when files change, until
SIGINT (or, for a launch, SIGTERM). `ges build --watch` does not go with `--check` or `--plan`, `ges launch --watch` not
with `--plan` or `--no-build`; each is a usage error (`cli.usage`, exit code 2).

### Watched files

The watch covers the input files of the selected steps that run here (for a launch, the steps of its `build` target):
the sources of a step's set and of the sets it builds on, for a `generate` step also those of its `useSchemas` and
`useModels` steps; the files of `files` less `exclude`; a `run` step's `inputs`; a `copy` step's files; the files that a `headers` step
selects, with `tracked` by asking git again. Each entry is
expanded again when a directory that holds a watched file, or one of its parents up to the build file's directory,
changed its modification time, and at least every 2 s, so a new file that an entry matches and a removed one count as
changes; the polls between compare the files of the last expansion. Files that a selected step writes are not watched:
an `output`, anything inside a `folder`, an entry of a `run` step's `outputs` (a file it names, or the files below it,
or the files a pattern with wildcards matches), and nothing in `.ges-build`. So a build's own outputs never start
another build, and a step that reads another step's outputs builds again as that step's dependent. A `run` step without
`inputs` has nothing to watch. The build file and `build.local.gesd` beside it are watched too.

Both CLIs poll: every 250 ms they check whether those directories changed and compare each watched file's size,
modification time and permissions with the previous poll and, when size or time differ, its SHA-256, so that a file
written with the same content is no change. A changed hash, changed permissions, a new file and a removed file are
changes; a file that cannot be read counts as missing. An input named as a symbolic link is watched as the file it
finally points to, as its key counts it ([Incremental builds](#incremental-builds)): a changed target and a link pointed
to another file are changes, and a link that points to nothing counts as a removed file. A change settles once 200 ms
pass without another; the changes until then form one round. Changes made while a round builds or restarts are found by
the next poll and form the next round. Polling needs no file-system events and behaves alike on every system.

### Rounds

A settled change prints the first changed file in scalar order, as the CLI shows paths, and the number of the others:

```text
watch: notes.txt and 1 more file changed, rebuilding.
```

The round builds the steps that read a changed file, the steps that depend on them, and, after a failed round, the steps
of that round again, in build order, with the usual header, step lines and summary; the header keeps the title of the
selection and counts these steps (`Build build.gesd, target default: 2 steps.`). Steps that are up to date print so
([Incremental builds](#incremental-builds)). A failed build prints its errors and keeps watching. After the first build
and after each round, a launch after starting or restarting its processes, the CLI prints `watch: waiting for changes.`
on standard output.

A change of the build file or of `build.local.gesd` prints `watch: build.gesd changed, reloading.` and reads the file
again with the same command line, through stages 1 to 3 and the parameters of [Running a build](#running-a-build) or, for
a launch, [Parameters](#parameters); then the whole selection builds, skipping what is up to date. A file with errors
prints them as at the start, then on standard error

```text
watch: build.gesd has errors; the previous version stays in use.
```

and the previous file, selection and processes stay until the next change.

`ges build --watch` ends only through SIGINT, at once and with exit code 130 as an interrupted build does: a running
program is killed with everything it started.

### Restarting processes

`ges launch --watch` builds its target and starts its processes as [Starting](#starting) describes; when that first build
fails or a program is missing, it keeps watching and starts the processes after the next successful build. After each
later successful build a process restarts when one of its `restart` steps changed its output in that build, or in a
failed build since the process last started. A step changed its output when it ran, was not up to date, and the files it
writes differ afterwards: its `output`, the files in its `folder`, the entries of a `run` step's `outputs`; a `run` step
without `outputs` that ran counts as changed, while `schemas`, `documents`, `scripts` and `headers` steps write nothing and restart
no process. After a reload a process also restarts when its program, arguments, directory or environment changed; a
process the file no longer declares stops and prints `process <name>: stopped.`, and a new one starts. A failed build
restarts nothing, and the processes keep running.

Each process to restart prints `process <name>: restarting.`; they stop together as in [Stopping](#stopping) (SIGINT,
SIGTERM after 5 s, SIGKILL after another 5 s), and then start again in file order, each after its
`process <name>: <program and arguments>` line. Under `--watch` a process that ends by itself prints
`process <name>: ended with exit code N.` (or `ended by signal S.`) as usual, but the others keep running and no
`build.processEnded` follows; it starts again when a step of its `restart` changes its output. SIGINT and SIGTERM stop
every process as [Stopping](#stopping) describes, printing `process <name>: stopped.` for each that still ran, and end
the launch with 130 or 143; a build that runs then is cancelled first, its program killed with everything it started.

```text
watch: waiting for changes.
watch: Contract/Schemas/Unit.gess changed, rebuilding.
Build build.gesd, target local: 2 steps.
generate serverWire: 1 file written to Server/Generated/Wire.
export views: Views/export/ui.json written.
Built target local: 2 steps done (0.4 s).
process server: restarting.
server | Stopping
process server: swift run DoctrineServer
watch: waiting for changes.
```

## Built-in schemas

> **Since: 0.7.0**

The CLIs embed GES's own schemas, today only `:GesBuild` with its `:GesBuild_…` types, as generated models whose
schema set holds the source text. A document header `:Schema(:Name)` resolves:

1. from the schema set of `--schema`, if it declares the name;
2. otherwise from the built-in schemas, an ordered list of providers, each a name and its embedded set. A name that two
   providers declare is `schema.ambiguousName`.

A name that neither declares behaves as before: with `--schema` it is `schema.unknownName`, without it the document is
only read. `document check`, `document format` (also with `--blocks`) and the console's `:show` use the built-in
schemas, so `ges document check build.gesd` checks a build file without `--schema`. A later schema library becomes one
more provider without changing this resolution.

`ges schema builtin` lists the providers by name; `ges schema builtin <Name>` prints the source of the provider of that
name, or of the provider that declares the schema `Name`, so that other tools can generate their own models from it.
An unknown name is `schema.unknownName` with exit code 1. The list also has the [modules](Schemas.md#modules-of-ges) for scripts, `ges.cli`, `ges.geometry` and
`ges.host` (*Since: Unreleased*). They describe no documents, so a header never names one of their types.

### GES's own sources

Only GES's own schemas may declare [reserved names](Schemas.md#reserved-names), which begin with `Ges` and an
uppercase letter. The Runtime reads a schema set as GES's own only through an internal entry point (C#
`GesSchemaSet.ParseBuiltin`, Swift `@_spi(Builtin) GesSchemaSet(builtinSources:)`), which the code generated for a
built-in set calls; no public API or CLI option selects it. A CLI reads sources from files as GES's own when every
source's text, with CRLF read as LF, equals an embedded source of a provider. So `ges schema check GesBuild.gess` and
`--schema GesBuild.gess` accept the shipped file, while any changed copy is checked as a foreign schema and reports
`schema.reservedName`.

The generated models live in `implementation/csharp/GameEventScript.Tool/src/Generated/Build` and
`implementation/swift/GameEventScriptTool/Sources/GameEventScriptTool/Generated/Build`, generated with

```text
ges schema generate GesBuild.gess --model build --documents --schemas GesBuildSchemas --access internal \
  --language csharp --namespace GameEventScript.Tool.Build -d <C# folder> --split file
ges schema generate GesBuild.gess --model build --documents --schemas GesBuildSchemas --access internal \
  --language swift --namespace Build -d <Swift folder> --split file
```

A native test in each CLI's test project generates both folders in process and requires them current;
`scripts/compare-schema-generation.py` requires both CLIs to find them current. After a change of `GesBuild.gess` the
CLIs no longer recognize the changed source as their own, so the folders are regenerated by running the C# Tool test
`TheEmbeddedBuildModelsAreCurrent` or the Swift Tool test `testTheEmbeddedBuildModelsAreCurrent` with
`GES_UPDATE_BUILTIN_SCHEMAS=1`.
