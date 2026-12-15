<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GES build files

> **Since: Unreleased**

This document owns GES build files: [GES documents](Documents.md) with the header `:Schema(:GesBuild)` that describe
how a project generates schema code, checks documents, compiles scripts, runs external programs and launches its
processes. It also owns the built-in schemas of the CLIs, through which a build file is checked without `--schema`.

A build file is ordinary document data. Its schema is [`implementation/schemas/build/GesBuild.gess`](../implementation/schemas/build/GesBuild.gess),
which is normative: every field, constraint and default stated there belongs to this contract. This document explains
the rules that the schema expresses and those that it cannot. `ges build` runs a build file's own CLI steps
([Running a build](#running-a-build)); `run` and `copy` steps, `variables` and `ges launch` are not available yet.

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
`:GesBuild_Local`, a Map of variable values, is the schema of an optional local file beside a build file.

### Paths and file lists

`:GesBuild_Path` is a relative path with `/` separators, at most 256 characters; `:GesBuild_Text` is a text of at most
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

## Running a build

> **Since: Unreleased**

```text
ges build [<build.gesd>] [<target|step> ...] [--check | --plan] [--keep-going] [--param [<set>.]<name>=<literal> ...]
```

The build file is the argument that ends in `.gesd`, otherwise `build.gesd` in the current directory. Both CLIs run it
the same way and print the same text, except for durations; `dotnet ges` prints `ges` in its plan too.

1. **Reading.** The document check against `:GesBuild` runs first and reports its first error as `ges document check`
   does: `path(line,column): error document.code: message`.
2. **Validation.** Then the build validation reports every error below, in file order, as
   `path(line,column): error build.code: message`. Any error of these two stages stops the build before a step runs.
3. **Selection.** Each name is looked up as a target, then as a step: a target selects its members and those of the
   targets it includes, a step itself. Without names the target `default` is built, or every step if there is none. The
   selection grows by everything its steps depend on. A selected `run` or `copy` step that would run on this system is
   `build.unsupported`.
4. **Order.** A step depends on the steps of its `after`, `useSchemas` and `useModels`, and on every other step that
   writes a file one of its inputs matches: a source of its set or of the sets that set builds on, or an entry of its
   `files`; a pattern that could match inside a step's `folder` counts. Steps run in dependency order, among the steps
   that are ready the earliest in the file first.
5. **Parameters.** The parameters of every set a selected step uses must be declared by a source of the set
   (`build.unknownParameter`), with a literal of the declared kind and unit (`build.parameterType`): `:Number`,
   `:Percentage` or `:Quantity(unit)`. A set's values extend those of the sets it builds on. `--param name=literal`
   overrides the value in every selected set whose sources declare it, `--param set.name=literal` in that set alone; a
   name that no such set declares, an unknown set or a literal of the wrong kind exits with code 2. A step passes only
   the values that its roots reach; model code takes none.
6. **Steps.** Each step runs in process as the CLI command its kind names, on the paths of its files relative to the
   current directory. A step with `systems` that excludes this system prints `skip <kind> <name>: only on <systems>.`
   and counts as done.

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
build, and `--check` implies `--keep-going`. `--plan` runs nothing and prints each step as the `ges` commands it runs,
one line each, with an output that a command prints redirected by `-o` or, for `schema hash`, `>`; arguments are quoted
for a POSIX shell, and an entry that matches nothing yet is printed as written.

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
| `build.invalidStep` | a step whose fields do not fit: not exactly one of `roots`, `allRoots`, `wire` and `model` (`generate`, `layout`); not exactly one of `output` and `folder` (`generate`); `split` with `output`; `documents`, `stores`, `bindings` or `useModels` without `model`; `checkedExclusivity` or `models` with `model`; `extendNamespace` or `imports` for another language than Swift; both `schemaSet` and `useSchemas`; `compile` without `folder`, or with `together` and without `output` |
| `build.invalidReference` | `useSchemas` naming no `generate` step with a `schemaSet` of the same language, `useModels` naming no `generate` step with `model` of the same language |
| `build.cycle` | a cycle of step dependencies, of sets through `with` or of targets through `includes`, at the reference that closes it |
| `build.outputConflict` | two steps writing the same file, or one writing into the `folder` of another, at the later step's output |
| `build.unknownTarget` | a name that is neither a target nor a step |
| `build.unknownParameter` | a parameter that no source of its set declares, or a `--param` that no selected set declares |
| `build.parameterType` | a parameter value of another kind or unit than its declaration |
| `build.noMatch` | a file-list entry that matches nothing, or a `files` list that `exclude` empties |
| `build.unsupported` | a selected `run` or `copy` step that would run on this system |
| `build.stepFailed` | the summary of a build in which a step failed or, with `--check`, was outdated |

| Exit code | Meaning |
| --- | --- |
| 0 | every selected step is done or skipped, or the plan was printed |
| 1 | a document or validation error, a failed or outdated step, a missing build file |
| 2 | a usage error (`cli.usage`), an unknown target or step, a wrong `--param` |
| 130 | interrupted by SIGINT (Ctrl+C), which ends the CLI at once |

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
