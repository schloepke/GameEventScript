<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GES build files

> **Since: Unreleased**

This document owns GES build files: [GES documents](Documents.md) with the header `:Schema(:GesBuild)` that describe
how a project generates schema code, checks documents, compiles scripts, runs external programs and launches its
processes. It also owns the built-in schemas of the CLIs, through which a build file is checked without `--schema`.

A build file is ordinary document data. Its schema is [`implementation/schemas/build/GesBuild.gess`](../implementation/schemas/build/GesBuild.gess),
which is normative: every field, constraint and default stated there belongs to this contract. This document explains
the rules that the schema expresses and those that it cannot. Executing a build file, `ges build` and `ges launch`, is
not available yet; until then the CLIs check and format build files.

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
