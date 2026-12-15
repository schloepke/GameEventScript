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

## Run programs and copy files

A `run` step starts any program, without a shell: the program and each argument are separate texts, so nothing is split
or quoted. Its output appears line by line behind the step's name:

```gesd
steps: [
  run #server, program: 'swift', arguments: ['build', '--product', 'Server', '--configuration', 'release'],
    after: [wire], inputs: ['Package.swift', 'Server/**/*.swift'], outputs: ['.build/release/Server']
  copy #dist, files: ['.build/release/Server'], folder: 'dist/server-{system}-{architecture}', clean: true
  copy #content, files: ['Content/**'], exclude: ['**/.DS_Store'], base: '.', folder: 'dist/server-{system}-{architecture}'
]
```

```text
run server: swift build --product Server --configuration release
server | Building for production...
server | Build complete! (41.20s)
run server: done.
copy dist: 1 file copied to dist/server-macos-arm64.
copy content: 12 files copied to dist/server-macos-arm64.
```

A program that ends with another exit code than 0 fails the step. `directory` sets its working directory and
`environment: ['PORT=5173']` adds environment variables. `ges build --check` skips `run` steps, because a program may
write anything; give a step that only checks `checks: true` to run it there too.

`copy` writes only the files whose bytes or permissions changed, so the server binary stays executable. `clean: true`
removes what no `copy` step into the folder copies, so a file deleted from `Content` disappears from `dist` too; it only
cleans folders inside the project. `copy` and `run` show up in `--plan` as well.

## Values that differ per machine

`{system}`, `{architecture}`, `{exe}` and `{root}` stand for the system (`macos`, `linux`, `windows`), the architecture
(`arm64`, `x64`), `.exe` on Windows and the build file's directory. Declare your own variables for paths that differ
between machines:

```gesd
variables: [
  variable #godot, environment: 'GODOT', macos: '/Applications/Godot_mono.app/Contents/MacOS/Godot',
    windows: 'Godot_mono.exe'
]
steps: [
  run #export, program: '{godot}', arguments: ['--headless', '--export-release', 'macOS', 'dist/Game.zip'], systems: [#macos]
]
```

A machine where the default does not fit sets the environment variable `GODOT`, passes `--set godot=/opt/godot/Godot`,
or keeps the value in `build.local.gesd` beside the build file, which you add to `.gitignore`:

```gesd
:Schema(:GesBuild_Local)
variables: [godot: '/opt/godot/Godot_mono']
```

A variable without a value only fails a build that runs a step that uses it: a Linux CI machine never needs `{godot}`
for a step that runs on macOS only. Write `{{` and `}}` for a literal brace.

Ctrl-C stops the build and the program it runs. `ges launch` is described in the specification but not available yet.
