<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GES build files

> **Since: Unreleased**

This document owns GES build files: [GES documents](Documents.md) with the header `:Schema(:GesBuild)` that describe
how a project generates schema code, checks documents, compiles scripts, runs external programs and launches its
processes. It also owns the built-in schemas of the CLIs, through which a build file is checked without `--schema`.

A build file is ordinary document data. Its schema is [`implementation/schemas/build/GesBuild.gess`](../implementation/schemas/build/GesBuild.gess),
which is normative: every field, constraint and default stated there belongs to this contract. This document explains
the rules that the schema expresses and those that it cannot. `ges build` runs a build file's steps
([Running a build](#running-a-build)); `ges launch` is not available yet.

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
`documents`, `scripts`, `compile`, `export`, `run` and `copy`, whose head words select the alternative. Every step takes
`after`, steps that must run first, and `systems`, the systems (`#macos`, `#linux`, `#windows`) on which it runs; a step
without `systems` runs on every system.

| Step | Does |
| --- | --- |
| `generate` | generates code of a set, as `ges schema generate`: `language`, `namespace`, the root selection (`roots`, `allRoots`, `wire`, `model`), the generation options and `output` or `folder` |
| `layout` | writes the generation layout of a set, as `ges schema layout` |
| `hash` | writes the hash of one `root` of a set |
| `schemas` | checks a set |
| `documents` | checks documents, against `set` and optionally `stores` |
| `scripts` | checks GES scripts, each file alone or `together` |
| `compile` | compiles GES scripts to `.gesb`, `debug` information by default |
| `export` | exports store documents of a set as `ges store export` does |
| `run` | runs an external `program` with `arguments` in `directory`, with `inputs` and `outputs` for incremental builds; `checks` makes it run under `--check` |
| `copy` | copies `files` from `base` into `folder`, optionally emptying it first (`clean`) |

`sets` name schema sets: `files`, the `with` sets they extend and `parameters`, a Map of the set's
[parameters](Schemas.md#set-parameters). `defaults.generate` holds generation options that every `generate` step takes
unless it gives its own; targets have no defaults, so a step's output never depends on the selected target. A `target` lists the steps it builds in its
block body and `includes` other targets. A `launch` names the target it `build`s first, its `parameters` and the
`process` blocks it starts, each with `program`, `arguments`, `directory`, `environment`, `systems`, whether it takes
the `rest` of the command line and the steps whose changes `restart` it.

`variables` declare per-machine values: `variable #godot, environment: 'GODOT', macos: '/Applications/Godot.app'`.
`:GesBuild_Local`, a Map of variable values, is the schema of an optional local file beside a build file
([Variables](#variables)).

### Paths and file lists

`:GesBuild_Path` is a path with `/` separators, relative unless a variable such as `{root}` makes it absolute, at most
256 characters; `:GesBuild_Text` is a text of at most
1024 characters. File lists (`files`, `inputs`) hold `:GesBuild_Input`, either a path or the marker
`[optional: 'path']`, a `:GesBuild_Optional` record. A path that matches no file will be an error when the build runs;
the marker states that the entry may match nothing, such as a file that only exists after a first run. The marker is
written as a Map because a block cannot stand inside the List of a labelled value.

Paths are relative to the build file's directory and normalized lexically: empty and `.` segments vanish, `..` removes
the segment before it and may lead outside the directory. A segment of a file-list entry may hold the wildcards `*`, any
run of characters, and `?`, one Unicode scalar; the whole segment `**` matches any number of directories. Names
compare case-sensitively by Unicode scalars, on every file system. An entry without wildcards names one file, which must
exist. Expansion walks the directory before the first wildcard segment, never follows symbolic links, matches names
that begin with `.` like any other, and returns the files in ordinal order of their UTF-16 paths; each file is taken
once, in the order of the entries, and `exclude` patterns remove files from the result. An entry that matches nothing is
`build.noMatch` unless it is optional, and so is a `files` list that `exclude` empties.

### Variables

> **Since: Unreleased**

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
`build.unknownVariable` at the text that names it; a launch's texts also know its parameters, which `ges launch`
replaces. A variable without a value is an error only when a step that runs uses it, through its own texts or the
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

> **Since: Unreleased**

```text
ges build [<build.gesd>] [<target|step> ...] [--check | --plan] [--keep-going]
          [--param [<set>.]<name>=<literal> ...] [--set <name>=<value> ...]
```

The build file is the argument that ends in `.gesd`, otherwise `build.gesd` in the current directory. Both CLIs run it
the same way and print the same text, except for durations; `dotnet ges` prints `ges` in its plan too.

1. **Reading.** The document check against `:GesBuild` runs first and reports its first error as `ges document check`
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
   segment. Steps run in dependency order, among the steps that are ready the earliest in the file first.
5. **Parameters.** The parameters of every set a selected step uses must be declared by a source of the set
   (`build.unknownParameter`), with a literal of the declared kind and unit (`build.parameterType`): `:Number`,
   `:Percentage` or `:Quantity(unit)`. A set's values extend those of the sets it builds on. `--param name=literal`
   overrides the value in every selected set whose sources declare it, `--param set.name=literal` in that set alone; a
   name that no such set declares, an unknown set or a literal of the wrong kind exits with code 2. A step passes only
   the values that its roots reach; model code takes none.
6. **Steps.** Each CLI step runs in process as the CLI command its kind names, on the paths of its files relative to the
   current directory; `run` and `copy` steps follow [their own rules](#run-steps). A step with `systems` that excludes
   this system prints `skip <kind> <name>: only on <systems>.` and counts as skipped.

| Step | Runs |
| --- | --- |
| `generate` | `schema generate` on the sources of `set` with the root selection, the options of the step over `defaults.generate`, `--use-schemas` of the `useSchemas` step's namespace and set, one `--use-models <model>=<namespace>` per `useModels` step in the order written, and `-o output`, or `-d folder` with `--split` |
| `layout` | `schema layout`, printed into `output` |
| `hash` | `schema hash --root root`, printed into `output` |
| `schemas` | `schema check` |
| `documents` | `document check` on `files` with `--schema` of the set's sources and `--store` of `stores` |
| `scripts` | `check` on each file, or on all `together` |
| `compile` | `compile` of each file into `folder`, keeping its path below the directory before the pattern's first wildcard segment, with `.gesb` instead of its extension; with `together`, one Program into `output`; `--no-debug` when `debug` is false |
| `export` | `store export` into `output` |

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
<folder>[, cleaning it].`

### Run steps

> **Since: Unreleased**

A `run` step starts `program` with `arguments` without a shell, so no argument is split, expanded or quoted. Its working
directory is `directory`, by default the build file's directory; one that does not exist is `build.noMatch`. Its
environment is the CLI's with the `environment` entries, each written `NAME=value` (else `build.invalidStep`), set over
it. Standard input reads the null device. A `program` with a directory separator is a path relative to the working
directory; a bare name is the first executable file of that name in the directories of `PATH`, on Windows with each
extension of `PATHEXT`; none is `build.programNotFound` at `program`. On Windows a `.cmd` or `.bat` program runs
through `cmd.exe`, which interprets `"&|<>^%` in its arguments whatever their quoting; an argument with one of them is
`build.unsafeArgument`. The `inputs` must match files as every file list does (`build.noMatch`); they and `outputs`
order the build, while `ges build` checks neither what the program reads nor what it writes, and `outputs` take part in
no `build.outputConflict`.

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
only when its bytes or its permissions differ, and takes the permissions of its source, so an executable stays
executable; symbolic links are never followed. With `clean`, the files and symbolic links in `folder` that no `copy`
step into the same folder that runs here copies are removed, and then the directories that this left empty; the folder
must lie inside the build file's directory and may not be that directory itself (`build.unsafeClean`). Several `copy`
steps may write into one folder, which no other kind of step may write into. The step prints
`copy <name>: N files copied to <folder>[, K removed].` or `copy <name>: <folder> unchanged (N files).`; under `--check`
it reports changed and missing files and, with `clean`, the files it would remove (`error cli.outdated: <file> is not
copied.`).

Ctrl-C (SIGINT) ends the build at once: the CLI kills the running program with everything it started, removes its
temporary folder and exits with code 130 without a message.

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

The header names what was selected (`target dist`, `step pin`, or `all steps`); `--check` says `Check` and `Checked`.
A step line reports what the step did: `N schemas checked`, `N documents checked`, `N programs checked`,
`N files checked as one program`, `<file> written` or `unchanged`, or for a folder `N files written to <folder>[, K removed]`
or `<folder> unchanged (N files)`, counted over the files of its generation manifest. A failing step prints the
diagnostics of its commands and `<kind> <name>: failed.`; the steps that depend on it do not run, and without
`--keep-going` neither does any later step. An outdated step prints `<kind> <name>: outdated (N files).` and the
`cli.outdated` lines; it blocks no other step. A failed build ends with

```text
build.gesd: error build.stepFailed: Check failed: 1 step outdated (layout types), 1 step failed (documents data), 2 steps not run.
```

### Codes and exit codes

| Code | Reported for |
| --- | --- |
| `build.notFound` | a build file that does not exist |
| `build.duplicateName` | a target named like a step, a built-in variable name (`system`, `architecture`, `exe`, `root`), a launch parameter named `no-build`, `watch` or `help` or declared twice, a process declared twice in a launch |
| `build.unknownVariable` | a `{name}` that no variable declares, a `build.local.gesd` entry or a `--set` (exit code 2) for a name that is no declared variable |
| `build.missingVariable` | a variable without a value that a step that runs uses |
| `build.variableType` | a `build.local.gesd` value that is no Text |
| `build.invalidStep` | a step whose fields do not fit: not exactly one of `roots`, `allRoots`, `wire` and `model` (`generate`, `layout`); not exactly one of `output` and `folder` (`generate`); `split` with `output`; `documents`, `stores`, `bindings` or `useModels` without `model`; `checkedExclusivity` or `models` with `model`; `extendNamespace` or `imports` for another language than Swift; both `schemaSet` and `useSchemas`; `compile` without `folder`, or with `together` and without `output`; an `environment` entry not written `NAME=value` |
| `build.invalidReference` | `useSchemas` naming no `generate` step with a `schemaSet` of the same language, `useModels` naming no `generate` step with `model` of the same language |
| `build.cycle` | a cycle of step dependencies, of sets through `with` or of targets through `includes`, at the reference that closes it |
| `build.outputConflict` | two steps writing the same file, or one writing into the `folder` of another, at the later step's output; copy steps may share folders, `run` outputs are not checked; two files of one step on one path |
| `build.unsafeClean` | a `copy` with `clean` into the build file's directory or outside it |
| `build.unknownTarget` | a name that is neither a target nor a step |
| `build.unknownParameter` | a parameter that no source of its set declares, or a `--param` that no selected set declares |
| `build.parameterType` | a parameter value of another kind or unit than its declaration |
| `build.noMatch` | a file-list entry that matches nothing, a `files` list that `exclude` empties, a `run` directory that does not exist |
| `build.programNotFound` | a `run` program that does not exist, is not executable or is not on `PATH`, or that does not start |
| `build.unsafeArgument` | on Windows, an argument with `"&\|<>^%` for a `.cmd` or `.bat` program |
| `build.stepFailed` | the summary of a build in which a step failed or, with `--check`, was outdated |

| Exit code | Meaning |
| --- | --- |
| 0 | every selected step is done or skipped, or the plan was printed |
| 1 | a document or validation error, a failed or outdated step, a missing build file |
| 2 | a usage error (`cli.usage`), an unknown target or step, a wrong `--param`, a `--set` of no declared variable |
| 130 | interrupted by SIGINT (Ctrl+C), which ends the CLI and the running program at once |

## Built-in schemas

> **Since: Unreleased**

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
An unknown name is `schema.unknownName` with exit code 1.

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
