<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Build a project with a build file

> **Since: 0.7.0**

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
order. A step writes a file only when its content changes.

A second run skips every step whose inputs, outputs and arguments have not changed since it last succeeded:

```text
$ ges build
Build build.gesd, target default: 2 steps.
generate wire: up to date.
generate clientWire: up to date.
Built target default: 0 steps done, 2 up to date (0.0 s).
```

Edit a schema and the steps that read it run again; edit or delete a generated file by hand and its step writes it
again; a file you save while its step runs makes that step run again the next time, and so does every step after you
update or rebuild the CLI. `ges build --force` runs every step anyway. The CLI keeps what it needs in `.ges-build/`
beside the build file, which carries its own `.gitignore`; two builds of the same file at once keep each other's
records.

Four options help around the build:

- `ges build --plan` prints the `ges` commands the steps would run, one per line, for a script or a review.
- `ges build --check` writes nothing and fails when a generated file is outdated, for example in CI. It always
  compares every step, whatever the last build recorded.
- `ges build --param worldWidth=2km` overrides a set parameter for this run. A `documents` step checks its documents
  with the parameters of its set, as `ges document check --param worldWidth=2km` does.
- `ges build --watch` stays running after the build and builds again whenever you save a file a step reads, see
  [Rebuild while you work](#rebuild-while-you-work).

After a failed step the build stops, unless you pass `--keep-going`; steps that need the failed one never run. Every
problem in the build file itself, such as a step that writes where another writes or a cycle of `after`, is reported
with its line and column before any step runs.

## Check scripts against your schemas

> **Since: Unreleased**

A `scripts` or `compile` step with a `set` knows the declarations of its schemas. Give in `imports` what every script of the
step may name, and in `open` what a script may [import](Language.md#import-from-schemas) itself, each written like an import
without the word `import`:

```gesd
sets: [set #contract, files: ['Contract/**/*.gess']]
steps: [
  scripts #drones, set: contract, files: ['Drones/**/*.ges'],
    imports: ['@Target', 'inbound DamageEvents leading (drone)', 'outbound LocomotionCommands'],
    open: ['engine.perception', ':navigation.core']
]
```

Use the same lists as the host that runs the scripts, and the build finds what would never arrive there:

```text
$ ges build drones
Build build.gesd, step drones: 1 step.
Drones/scout.ges(3,1): warning validate.unreachableHandler: No message reaches the handler Hit(drone, part). The closest is Hit(drone, part, force).
scripts drones: 1 program checked.
note: Messages are checked against what schemas declare and imports bring. 'messages: #off' in a step or in defaults turns that off.
Built step drones: 1 step done (0.1 s).
```

A warning does not fail the build, but the step runs again and repeats it until you repair the script. With `messages: #error` the step fails
instead, with `messages: #off` it checks no messages, and `defaults: [messages: #error]` says it for every step. Scripts that send to each other
belong into one step with `together: true`; checked one by one, each misses what the others send. An error in a list
names the list and the place in it, such as `imports(2,1)`, above the line `scripts drones: failed.` An error in a schema stands once in the output,
also when several steps fail for it.

Without `imports` the scripts know every handle type, external type and extension of the set and the messages of `ges run`, without `open` they may import everything. An empty list means
none: with `imports: []` a script knows only what it imports itself, and with `open: []` it can import nothing.

If the schemas have a [set of imports](Language.md#import-from-schemas), its name replaces both lists: `imports: ['CarrierScripts']`.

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

## Check license headers

> **Since: Unreleased**

A `headers` step checks that files hold the lines of a header, such as a license. It works for files of any kind, because
a line may stand behind any comment sign:

```gesd
steps: [
  headers #license, lines: ['Copyright 2026 Ada Lovelace', 'SPDX-License-Identifier: Apache-2.0'],
    files: ['**/*.swift', '**/*.py', '**/*.ges'], exclude: ['**/Generated/**'], tracked: true
]
```

```text
$ ges build license
Build build.gesd, step license: 1 step.
Server/Main.swift: error build.missingHeader: 'SPDX-License-Identifier: Apache-2.0' is missing in the first 6 lines.
headers license: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license).
```

The lines stand once each, in this order, within the first 6 lines of a file; `within: 10` allows more. `tracked: true`
checks only files that git tracks, so build folders and downloaded packages do not count. The step changes no file. See
[Headers steps](../../specs/Build.md#headers-steps).

## Check the format

[`ges format`](Editors.md#format-your-files) needs no step of its own. A `run` step checks that all files are formatted:

```gesd
steps: [
  run #format, program: 'dotnet', arguments: ['ges', 'format', '--check', 'scripts', 'schemas', 'data'],
    inputs: ['scripts/**/*.ges', 'schemas/**/*.gess', 'data/**/*.gesd'], checks: true
]
```

The step fails and names each file that is not formatted. `ges format scripts schemas data` corrects them.

## Skip an expensive program

`ges build` cannot know what a program reads, so a `run` step without `inputs` runs every time. Declare `inputs` and
`outputs`, and the step runs only when one of them changed, or when its program, arguments or environment did. The
server step above recompiles only after a change below `Server` or in `Package.swift`, or when its binary is missing.
A Godot import is a typical candidate:

```gesd
steps: [
  run #import, program: '{godot}', arguments: ['--headless', '--path', 'Clients/Godot', '--import'],
    inputs: ['Clients/Godot/project.godot', 'Clients/Godot/assets/**'], outputs: ['Clients/Godot/.godot/imported']
]
```

```text
$ ges build import
Build build.gesd, step import: 1 step.
run import: up to date.
Built step import: 0 steps done, 1 up to date (0.4 s).
```

List everything the program reads that you change: a file it reads without your listing it does not count. An output
that is a folder counts with every file below it, an entry with wildcards with every file it matches.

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

Ctrl-C stops the build and the program it runs.

## Launch a server and its client

A **launch** builds a target and then starts several programs together, for example a game server and a client that
connects to it. Each program is a `process`, written like a `run` step:

```gesd
launches: [
  launch #local, build: play, parameters: [[name: #port, default: '47000'], [name: #trace, kind: #flag, value: '--trace']] {
    process #server, program: 'swift', arguments: ['run', 'Server', '--port', '{port}', '{trace}']
    process #client, program: '{godot}', arguments: ['--path', 'Clients/Godot', '--', '--connect', '127.0.0.1:{port}'],
      systems: [#macos, #windows], rest: true
  }
]
```

```text
$ ges launch local --port 47100 -- --fullscreen
Build build.gesd, target play: 3 steps.
...
Built target play: 3 steps done (4.2 s).
Launch build.gesd, local: 2 processes.
process server: swift run Server --port 47100
process client: /Applications/Godot_mono.app/Contents/MacOS/Godot --path Clients/Godot -- --connect 127.0.0.1:47100 --fullscreen
server | Listening on 127.0.0.1:47100
client | Godot Engine v4.3.stable.mono.official
```

Each line of output carries the name of the process that wrote it. A `parameter` takes the value you give after its
name, otherwise its default; a `flag` such as `--trace` inserts its `value` and is left out when you do not give it. The
arguments after `--` go to the process marked `rest`. `ges launch` alone lists the launches and their options, and
`--no-build` starts the processes without building first, `--plan` prints what would run.

A parameter's value may itself be a GES document: `ges launch play --map arena.gesd` passes `arena.gesd` to the
parameter `map` as long as `build.gesd` lies in the current directory or the command names the build file too
(`ges launch game/build.gesd play --map arena.gesd`). Without either, the `.gesd` argument is taken for the build file;
write `--map=arena.gesd` to be explicit.

The launch runs until you press Ctrl-C or one of its programs ends, for example when you close the client: then it
stops the others too, first with Ctrl-C's signal, after 5 seconds more firmly. So a server never keeps running behind a
closed client, and everything a program started stops with it. A program that ends with an error makes the launch end
with its exit code.

## Rebuild while you work

`--watch` keeps `ges build` or `ges launch` running and builds again when you change a file:

```text
$ ges build --watch
Build build.gesd, target default: 2 steps.
...
Built target default: 2 steps done (0.3 s).
watch: waiting for changes.
watch: Schemas/World.gess changed, rebuilding.
Build build.gesd, target default: 2 steps.
generate wire: 1 file written to Server/Generated.
generate clientWire: 1 file written to Client/Generated.
Built target default: 2 steps done (0.2 s).
watch: waiting for changes.
```

The CLI looks at the files the steps read four times a second, and for new files at least every two seconds, and builds
once nothing has changed for a moment, only the steps that read a changed file and the steps that depend on them. A
failed build prints its errors and keeps watching, so you fix the file and save again. Saving the build file itself
reads it again; if it has an error, the CLI says so and keeps using the previous version. Press Ctrl-C to stop.

With a launch, `--watch` also restarts programs. List in `restart` the steps whose output a program reads when it
starts:

```gesd
launch #local, build: play {
  process #server, program: 'swift', arguments: ['run', 'Server'], restart: [serverWire]
  process #client, program: 'node', arguments: ['build.mjs', '--serve'], directory: 'client'
}
```

`ges launch local --watch` restarts the server when `serverWire` writes changed code, and leaves the client running,
whose development server reloads by itself. A failed build restarts nothing, so the running server stays up while you
fix the error. A program that ends, such as a closed client, is reported and the others keep running; Ctrl-C stops them
all.

## A development server beside the server

A web client often comes with a development server that rebuilds it on every change. Start both with one launch:

```gesd
launches: [
  launch #dev, build: all {
    process #server, program: 'swift', arguments: ['run', 'prototype-server', '--port', '47200'], directory: 'server'
    process #client, program: 'node', arguments: ['build.mjs', '--serve'], directory: 'client', environment: ['PORT=5173']
  }
]
```

`ges launch dev` builds the target `all`, which generates the server's and the client's schema code, then starts the
server in `server` and the development server in `client`, which finds its port in the environment variable `PORT`.
A process that should not run on every machine says so with `systems`; the launch prints `skip process ...` for it.
