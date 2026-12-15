<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Build a project with a build file

> **Since: Unreleased**

A project that generates schema code, checks documents and compiles scripts runs the same `ges` commands again and
again. A build file writes them down once, and `ges build` runs them in the right order. The exact rules are in the
[build file specification](../../specs/Build.md).

## A first build file

Put `build.gesd` beside your sources. It is a GES document of the built-in schema `:GesBuild`, so
`ges document check build.gesd` checks it without `--schema`:

```gesd
:Schema(:GesBuild)
sets: [
  set #world, files: ['schemas/World.gess'], parameters: [worldWidth: 500m]
]
defaults: [generate: [split: #file]]
steps: [
  schemas #check, set: world
  generate #wire, set: world, wire: 'world', language: #csharp, namespace: 'Game.Wire', folder: 'out/Wire'
  generate #clientWire, set: world, roots: ['Pose'], language: #typescript, output: 'out/client/Pose.ts'
  documents #data, set: world, files: ['data/*.gesd', [optional: 'data/local.gesd']]
  compile #programs, files: ['scripts/**/*.ges'], folder: 'out/programs'
]
targets: [
  target #default { wire, clientWire }
  target #verify { check, data }
]
```

A **set** names schema sources and the values of their parameters. A **step** is one command: `generate` code,
write a `layout` or `hash`, check `schemas`, `documents` or `scripts`, `compile` scripts or `export` stores. A
**target** groups steps; `ges build` without names builds the target `default`.

## Run it

```text
$ ges build
Build build.gesd, target default: 2 steps.
generate wire: 1 file written to out/Wire.
generate clientWire: out/client/Pose.ts written.
Built target default: 2 steps done (0.1 s).
```

Name targets or steps to build them instead: `ges build verify programs`. The build adds everything they depend on:
the steps in `after`, and any step that writes a file another step reads. Steps run in that order, otherwise in file
order. A step writes a file only when its content changes, so a second run reports `unchanged`.

Three options help around the build:

- `ges build --plan` prints the `ges` commands the steps would run, one per line, for a script or a review.
- `ges build --check` writes nothing and fails when a generated file is outdated, for example in CI.
- `ges build --param worldWidth=2km` overrides a set parameter for this run.

After a failed step the build stops, unless you pass `--keep-going`; steps that need the failed one never run. Every
problem in the build file itself, such as a step that writes where another writes or a cycle of `after`, is reported
with its line and column before any step runs.

## File lists

`files` entries are paths relative to the build file. `*` and `?` match within one name, `**` matches any number of
directories, so `scripts/**/*.ges` takes every script below `scripts`. An entry that matches nothing is an error, so a
typo cannot hide a file; write `[optional: 'path']` for a file that may be missing. `compile` keeps each script's path
below the pattern's fixed directory: `scripts/bots/scout.ges` becomes `out/programs/bots/scout.gesb`.

`run` and `copy` steps, machine `variables` and `ges launch` are described in the specification but not available
yet.
