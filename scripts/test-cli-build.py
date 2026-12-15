#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Check `ges build` and `ges launch` of the CLIs against the shared expectations of specs/Build.md.

Each case copies a project into a disposable workspace below artifacts/cli/build-tests, runs a sequence of `build` or
`launch` commands (with file edits, environment changes and interrupts between them) and compares every command's stdout,
stderr and exit code with the expected text: durations read `(T)` and `dotnet ges` reads `ges`, nothing else is normalized;
expectations write this system and architecture as `<system>` and `<architecture>`. Run steps and launched processes start
`python3` from PATH; the cases' launched processes order their output through files, and the interrupt checks also that no
process the CLI started is left.
With both CLIs, the files each case leaves must also be equal, except the compiled Programs, whose BuildMetadata names the
producing CLI, and the build states, whose keys name it. `--self-test` qualifies the comparison with negative controls and runs no CLI. POSIX only (the interrupt
uses SIGINT).

Usage: test-cli-build.py [--swift <ges>] [--csharp <dotnet-ges.dll>] [--self-test]
"""
import argparse
import os
from pathlib import Path
import platform
import re
import shutil
import signal
import subprocess
import sys

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "scripts"))
from verification_workspace import verification_workspace  # noqa: E402

GAME = ROOT / "implementation/schemas/build/fixtures/projects/game"
SYSTEM = "macos" if sys.platform == "darwin" else "linux"
ARCHITECTURE = {"arm64": "arm64", "aarch64": "arm64", "x86_64": "x64", "amd64": "x64"}.get(platform.machine().lower(), platform.machine().lower())
FIXTURES = ROOT / "implementation/schemas/build/fixtures"
HEADER = "// Copyright 2026 Stephan Schlöpke\n// SPDX-License-Identifier: Apache-2.0\n"

# A build file whose validation fails in every way the build validation knows.
INVALID = HEADER + """:Schema(:GesBuild)
sets: [
  set #a, files: ['a.gess'], with: [b]
  set #b, files: ['a.gess'], with: [a]
]
steps: [
  generate #g, set: a, wire: 'w', model: 'm', language: #csharp
  generate #h, set: a, roots: ['X'], language: #swift, output: 'out/x.swift', folder: 'out/x', after: [h]
  compile #c, files: ['*.ges'], output: 'out/c.gesb'
  layout #l, set: a, allRoots: true, output: 'out/x.swift'
  scripts #s, files: ['*.ges'], after: [t]
  scripts #t, files: ['*.ges'], after: [s]
  generate #m, set: a, model: 'm', language: #csharp, checkedExclusivity: true, useSchemas: l, folder: 'out/m'
]
targets: [target #s { g }]
"""

# Parameters of the sets: one undeclared, one of the wrong kind.
PARAMETERS = HEADER + """:Schema(:GesBuild)
sets: [set #world, files: ['World.gess'], parameters: [width: 'wide', height: 2m]]
steps: [
  layout #types, set: world, allRoots: true, output: 'out/types.json'
]
"""

PARAMETERS_OK = HEADER + """:Schema(:GesBuild)
sets: [set #world, files: ['World.gess'], parameters: [width: 40m]]
steps: [
  layout #types, set: world, allRoots: true, output: 'out/types.json'
]
"""

WORLD = HEADER + """parameter width: :Quantity(m)
schema :Pose as { x: :Quantity(m) between 0m and width step 1m }
"""

# Files that match nothing, a failing step and its dependents, an unsupported step.
FAILURES = HEADER + """:Schema(:GesBuild)
sets: [set #broken, files: ['Broken.gess']]
steps: [
  schemas #check, set: broken
  hash #pin, set: broken, root: 'Pose', output: 'out/pose.hash'
  scripts #bots, files: ['bots/*.ges', [optional: 'local/*.ges']]
  scripts #missing, files: ['missing/*.ges']
  compile #programs, files: ['bots/*.ges'], exclude: ['bots/*.ges'], folder: 'out/programs'
]
targets: [target #default { check, bots }]
"""

BROKEN = HEADER + "schema :Pose as { x: :Nmber }\n"

BOT = HEADER + """module bot
on Main(args) {
    emit ConsoleOut("bot")
}
"""

# Run steps (output lines on their streams, `\r\n` and a last line without `\n`, directory and environment, exit codes, a
# program not on PATH, checks under --check, systems) and a copy step with exclude and clean into a folder named by a
# variable.
RUN = HEADER + """:Schema(:GesBuild)
variables: [variable #greeting, environment: 'GES_BUILD_TEST_GREETING', default: 'hello']
steps: [
  run #lines, program: 'python3', arguments: ['-c',
    'import sys; [print(a) for a in sys.argv[1:]]; print("one" + chr(13)); sys.stdout.write("two"); sys.stderr.write("warn" + chr(10))',
    '{greeting}', '{{greeting}}']
  run #where, program: 'python3', arguments: ['-c', 'import os; print(os.path.basename(os.getcwd()), os.environ["GES_BUILD_TEST_VALUE"])'],
    directory: 'tools', environment: ['GES_BUILD_TEST_VALUE={greeting} there']
  run #fail, program: 'python3', arguments: ['-c', 'import sys; sys.exit(3)']
  run #missing, program: 'no-such-program-for-ges-build'
  run #checked, program: 'python3', arguments: ['-c', 'print("checked")'], checks: true
  copy #dist, files: ['content/**', 'bin/tool.sh'], exclude: ['**/*.tmp'], folder: 'out/{system}', clean: true, after: [lines]
  run #windows, program: 'cmd.exe', systems: [#windows]
]
targets: [target #default { lines, where, dist }]
"""

RUN_FILES = {"build.gesd": RUN, "tools/readme.txt": "tools\n", "content/a.txt": "a\n", "content/sub/b.txt": "b\n",
             "content/skip.tmp": "skip\n", "bin/tool.sh": "#!/bin/sh\necho tool\n"}

LINES_COMMAND = """python3 -c 'import sys; [print(a) for a in sys.argv[1:]]; print("one" + chr(13)); sys.stdout.write("two"); \
sys.stderr.write("warn" + chr(10))' hello '{greeting}'"""
WHERE_COMMAND = "python3 -c 'import os; print(os.path.basename(os.getcwd()), os.environ[\"GES_BUILD_TEST_VALUE\"])'"

# Variables: validation (a built-in name, an unknown name), a missing value, and the precedence --set, environment,
# build.local.gesd, default; build.local.gesd errors.
VARIABLES_INVALID = HEADER + """:Schema(:GesBuild)
variables: [variable #tool, environment: 'GES_BUILD_TEST_TOOL', default: '{other}', variable #system]
steps: [run #show, program: '{tool}', arguments: ['{unknown}', '{{unknown}}', '{tool']]
"""

VARIABLES = HEADER + """:Schema(:GesBuild)
variables: [
  variable #tool, environment: 'GES_BUILD_TEST_TOOL'
  variable #mode, default: 'debug'
]
steps: [run #show, program: 'python3', arguments: ['-c', 'import sys; print(" ".join(sys.argv[1:]))', '{tool}', '{mode}', '[{exe}]']]
"""

SHOW_COMMAND = "python3 -c 'import sys; print(\" \".join(sys.argv[1:]))'"

# Ctrl-C while a run step's program runs: the CLI ends it, removes the temporary folder of the compile step before it and
# exits with 130 without a message.
INTERRUPT = HEADER + """:Schema(:GesBuild)
steps: [
  compile #programs, files: ['bot.ges'], folder: 'out'
  run #slow, program: 'python3', after: [programs],
    arguments: ['-c', 'import os, time; open("pid", "w").write(str(os.getpid())); print("ready", flush=True); time.sleep(60)']
]
"""

# Launches: a server that runs until SIGINT and a client that ends once the server listens, with parameters, a flag, a
# variable, the rest of the command line and a process of another system; a launch whose build fails, one whose program is
# missing, and one that SIGINT stops (a process with a child of its own, one that only SIGTERM stops).
# Incremental builds: a second build is up to date; a changed input, a hand-edited or deleted output, a changed variable or
# parameter run the steps it concerns again; a run step without inputs always runs; --force runs everything; a damaged
# state builds everything; a failed step forgets its key; --check and --plan ignore the state; a launch builds the same way.
INCREMENTAL = HEADER + """:Schema(:GesBuild)
variables: [variable #mode, default: 'debug']
sets: [set #world, files: ['World.gess'], parameters: [width: 40m]]
steps: [
  layout #types, set: world, allRoots: true, output: 'out/types.json'
  compile #programs, files: ['bots/*.ges'], folder: 'out/programs'
  run #bundle, program: 'python3', arguments: ['bundle.py', '{mode}'], inputs: ['out/types.json', 'bundle.py'], outputs: ['out/bundle.txt']
  run #always, program: 'python3', arguments: ['-c', 'print("always")']
  copy #dist, files: ['out/bundle.txt'], base: 'out', folder: 'dist'
]
targets: [target #default { types, programs, bundle, dist }]
launches: [
  launch #show, build: default {
    process #shown, program: 'python3', arguments: ['-c', 'print(open("dist/bundle.txt").read().strip())']
  }
]
"""

BUNDLE = """import sys
types = open("out/types.json", encoding="utf-8").read()
open("out/bundle.txt", "w", encoding="utf-8").write(f"{sys.argv[1]} {len(types)}\\n")
print("bundled", sys.argv[1])
"""

INCREMENTAL_FILES = {"build.gesd": INCREMENTAL, "World.gess": WORLD, "bots/bot.ges": BOT, "bundle.py": BUNDLE}

LAUNCH = HEADER + """:Schema(:GesBuild)
variables: [variable #greeting, default: 'hello']
steps: [
  run #prepare, program: 'python3', arguments: ['-c', 'print("prepared")']
  run #broken, program: 'python3', arguments: ['-c', 'import sys; sys.exit(2)']
]
targets: [
  target #play { prepare }
  target #bad { broken }
]
launches: [
  launch #pair, build: play, parameters: [[name: #port, default: '4000'], [name: #mode], [name: #verbose, kind: #flag, value: '--verbose']] {
    process #server, program: 'python3', arguments: ['server.py', '{port}', '{verbose}', '{greeting}']
    process #client, program: 'python3', arguments: ['client.py', '--mode={mode}'], environment: ['CLIENT_PORT={port}'], rest: true
    process #other, program: 'tool.exe', systems: [#windows]
  }
  launch #broken, build: bad {
    process #never, program: 'python3', arguments: ['-c', 'print("never")']
  }
  launch #lost {
    process #missing, program: 'ges-launch-no-such-program'
  }
  launch #stay {
    process #keeper, program: 'python3', arguments: ['keeper.py']
    process #stubborn, program: 'python3', arguments: ['stubborn.py']
  }
]
"""
SERVER = """import os, signal, sys, time
def stop(*_):
    os.remove("server.ready")
    print("server stopping", flush=True)
    sys.exit(0)
signal.signal(signal.SIGINT, stop)
time.sleep(0.2)
print("server listening on " + " ".join(sys.argv[1:]), flush=True)
open("server.ready", "w").close()
while True:
    time.sleep(0.05)
"""
CLIENT = """import os, sys, time
while not os.path.exists("server.ready"):
    time.sleep(0.02)
print("client " + " ".join(sys.argv[1:]) + " port " + os.environ.get("CLIENT_PORT", "-"), flush=True)
print("client warns", file=sys.stderr, flush=True)
sys.exit(3 if "--fail" in sys.argv else 0)
"""
KEEPER = """import os, signal, subprocess, sys, time
def stop(*_):
    os.remove("keeper.ready")
    print("keeper stopping", flush=True)
    sys.exit(0)
signal.signal(signal.SIGINT, stop)
child = subprocess.Popen(["sleep", "60"])
open("pid", "w").write(str(child.pid))
print("keeper ready", flush=True)
open("keeper.ready", "w").close()
while True:
    time.sleep(0.05)
"""
STUBBORN = """import os, signal, sys, time
signal.signal(signal.SIGINT, signal.SIG_IGN)
def stop(*_):
    print("stubborn terminated", flush=True)
    sys.exit(0)
signal.signal(signal.SIGTERM, stop)
while not os.path.exists("keeper.ready"):
    time.sleep(0.02)
print("stubborn ready", flush=True)
while True:
    time.sleep(0.05)
"""
LAUNCH_FILES = {"build.gesd": LAUNCH, "server.py": SERVER, "client.py": CLIENT, "keeper.py": KEEPER, "stubborn.py": STUBBORN}

# Launches whose validation fails in every way the launch validation knows.
LAUNCH_INVALID = HEADER + """:Schema(:GesBuild)
variables: [variable #tool, default: 'x']
steps: []
launches: [
  launch #a, parameters: [[name: #plan], [name: #tool], [name: #p], [name: #p], [name: #f, kind: #flag], [name: #g, kind: #flag, value: 'x', default: 'y'], [name: #q, value: 'v'], [name: #r, default: '{p}']] {
    process #one, program: '{nope}', arguments: ['{p}', '{f}'], rest: true, environment: ['X={p}', 'Y']
    process #one, program: 'x', rest: true
  }
]
"""

GAME_PLAN = """ges schema check schemas/World.gess schemas/Crew.gess -q
ges schema generate schemas/World.gess --wire world --param worldWidth=500m --language csharp --namespace Game.Wire --values --message-suffix Message --schemas Schemas -d out/Wire --split file
ges schema generate schemas/World.gess --model view --language csharp --namespace Game.Model --message-suffix Message --use-schemas Game.Wire.Schemas -d out/Model --split file
ges schema generate schemas/World.gess --root Pose --param worldWidth=500m --language typescript --message-suffix Message -o out/client/Pose.ts
ges schema layout schemas/World.gess --model view -o out/types.json
ges schema hash schemas/World.gess --root Pose --param worldWidth=500m > out/pose.hash
ges document check data/crew.gesd data/status.gesd --schema schemas/World.gess --schema schemas/Crew.gess --param worldWidth=500m -q
ges check scripts/bots/guard.ges -q
ges check scripts/bots/scout.ges -q
ges compile scripts/bots/guard.ges --no-debug -q -o out/programs/bots/guard.gesb
ges compile scripts/bots/scout.ges --no-debug -q -o out/programs/bots/scout.gesb
ges store export data/crew.gesd --schema schemas/World.gess --schema schemas/Crew.gess -o out/crew.json
"""

# Doctrine's two build files, which validate and plan without their projects: patterns that match nothing yet are printed
# as written.
DOCTRINE_PLAN = """ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --root Game --param worldHeight=2000m --param worldWidth=2000m --language swift --namespace Wire --values --message-suffix Message --models Model --schemas Schemas -d doctrine/Server/Simulation/Generated/Wire --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model view --language swift --namespace Model --values --message-suffix Message --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/Model --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model data --language swift --namespace Documents --message-suffix Message --stores --use-models view=Model --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/Documents --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model commands --language swift --namespace Commands --values --message-suffix Message --use-models view=Model --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/Commands --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model events --language swift --namespace Events --values --message-suffix Message --use-models view=Model --use-models data=Documents --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/Events --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model user --language swift --namespace User --message-suffix Message --documents --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/User --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --root Game --param worldHeight=2000m --param worldWidth=2000m --language csharp --namespace Contract.Wire --values --message-suffix Message --models Contract.Model --schemas Schemas -d doctrine/Clients/Godot/Generated/Wire --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model view --language csharp --namespace Contract.Model --values --message-suffix Message --use-schemas Contract.Wire.Schemas -d doctrine/Clients/Godot/Generated/Model --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model user --language csharp --namespace Contract.User --message-suffix Message --documents --use-schemas Contract.Wire.Schemas -d doctrine/Clients/Godot/Generated/User --split file
ges document check 'doctrine/Content/**/*.gesd' 'doctrine/Games/**/*.gesd' 'doctrine/Bots/**/*.gesd' --schema 'doctrine/Contract/Schemas/*.gess' --schema 'doctrine/Contract/Schemas/Core/*.gess' --schema 'doctrine/Contract/Schemas/Modules/*.gess' --param worldHeight=2000m --param worldWidth=2000m -q
ges check 'doctrine/Bots/**/*.ges' --schema 'doctrine/Contract/Schemas/*.gess' --schema 'doctrine/Contract/Schemas/Core/*.gess' --schema 'doctrine/Contract/Schemas/Modules/*.gess' -q
ges check 'doctrine/Games/**/*.ges' --schema 'doctrine/Contract/Schemas/*.gess' --schema 'doctrine/Contract/Schemas/Core/*.gess' --schema 'doctrine/Contract/Schemas/Modules/*.gess' -q
"""

# The server distribution: the generations, the release build and two copies into one folder named by the built-in variables.
DOCTRINE_SERVER_PLAN = """ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --root Game --param worldHeight=2000m --param worldWidth=2000m --language swift --namespace Wire --values --message-suffix Message --models Model --schemas Schemas -d doctrine/Server/Simulation/Generated/Wire --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model view --language swift --namespace Model --values --message-suffix Message --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/Model --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model data --language swift --namespace Documents --message-suffix Message --stores --use-models view=Model --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/Documents --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model commands --language swift --namespace Commands --values --message-suffix Message --use-models view=Model --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/Commands --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model events --language swift --namespace Events --values --message-suffix Message --use-models view=Model --use-models data=Documents --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/Events --split file
ges schema generate 'doctrine/Contract/Schemas/*.gess' 'doctrine/Contract/Schemas/Core/*.gess' 'doctrine/Contract/Schemas/Modules/*.gess' --model user --language swift --namespace User --message-suffix Message --documents --use-schemas Wire.Schemas -d doctrine/Server/Simulation/Generated/User --split file
(cd doctrine && swift build --product DoctrineServer --configuration release)
copy serverBinary: doctrine/.build/release/DoctrineServer into doctrine/Distribution/DoctrineServer-<system>-<architecture>, cleaning it.
copy serverContent: 'doctrine/Content/**' 'doctrine/Games/**' 'doctrine/Bots/**' except 'doctrine/**/*.swift' 'doctrine/**/.DS_Store' below doctrine into doctrine/Distribution/DoctrineServer-<system>-<architecture>.
"""

PROTOTYPE_PLAN = """ges schema generate prototype/schemas/Account.gess prototype/schemas/Workflow.gess prototype/schemas/Server.gess --root Account --language swift --namespace Wire --values --models Model --schemas Schemas -o prototype/server/Sources/AccountServer/Generated/Wire.swift
ges schema generate prototype/schemas/Account.gess prototype/schemas/Workflow.gess prototype/schemas/Server.gess --model view --language swift --namespace Model --values --stores --use-schemas Wire.Schemas -o prototype/server/Sources/AccountServer/Generated/ViewModel.swift
ges schema generate prototype/schemas/Account.gess prototype/schemas/Workflow.gess prototype/schemas/Server.gess --model server --language swift --namespace ServerModel --values --stores --use-models view=Model --use-schemas Wire.Schemas -o prototype/server/Sources/AccountServer/Generated/ServerModel.swift
ges schema generate prototype/schemas/Account.gess prototype/schemas/Workflow.gess --root Account --language typescript -o prototype/client/src/generated/Account.ts
ges schema layout prototype/schemas/Account.gess prototype/schemas/Workflow.gess ui-view.gess ui-theme.gess ui-keys.gess prototype/schemas/Display.gess prototype/schemas/Strings.gess --model view -o prototype/ui/export/types.json
ges store export 'prototype/ui/views/*.gesd' prototype/ui/themes.gesd prototype/ui/strings.gesd prototype/ui/keys.gesd --schema prototype/schemas/Account.gess --schema prototype/schemas/Workflow.gess --schema ui-view.gess --schema ui-theme.gess --schema ui-keys.gess --schema prototype/schemas/Display.gess --schema prototype/schemas/Strings.gess -o prototype/ui/export/ui.json
ges document check prototype/server/workflows.gesd --schema prototype/schemas/Account.gess --schema prototype/schemas/Workflow.gess --schema prototype/schemas/Server.gess -q
"""

# Each case: a name, the project (a fixture directory or files; `.sh` files become executable), the directory the commands
# run in, and its commands: (arguments, exit code, stdout, stderr), or ("write", path, text) / ("remove", path) to change
# the project in between, ("environment", {name: value or None}) for the commands that follow, ("executable", path) to
# require a file's executable permission, or ("interrupt", arguments, line, exit code, stdout, stderr) to send SIGINT once
# stdout printed the line. Arguments that begin with "launch" run `ges launch`, all others `ges build`.
CASES = [
    ("game", GAME, ".", [
        (["--plan", "dist"], 0, GAME_PLAN, ""),
        (["dist"], 0, """Build build.gesd, target dist: 10 steps.
schemas check: 2 schemas checked.
generate wire: 2 files written to out/Wire.
generate view: 2 files written to out/Model.
generate clientWire: out/client/Pose.ts written.
layout types: out/types.json written.
hash pin: out/pose.hash written.
documents data: 2 documents checked.
scripts bots: 2 programs checked.
compile programs: 2 files written to out/programs.
export crew: out/crew.json written.
Built target dist: 10 steps done (T).
""", ""),
        (["dist", "--check"], 0, """Check build.gesd, target dist: 10 steps.
schemas check: 2 schemas checked.
generate wire: out/Wire unchanged (2 files).
generate view: out/Model unchanged (2 files).
generate clientWire: out/client/Pose.ts unchanged.
layout types: out/types.json unchanged.
hash pin: out/pose.hash unchanged.
documents data: 2 documents checked.
scripts bots: 2 programs checked.
compile programs: out/programs unchanged (2 files).
export crew: out/crew.json unchanged.
Checked target dist: 10 steps done (T).
""", ""),
        ("write", "out/types.json", "{}\n"),
        ("write", "out/Wire/Extra.cs", "// stale\n"),
        ("remove", "out/pose.hash"),
        (["--check", "dist"], 1, """Check build.gesd, target dist: 10 steps.
schemas check: 2 schemas checked.
generate view: out/Model unchanged (2 files).
generate clientWire: out/client/Pose.ts unchanged.
documents data: 2 documents checked.
scripts bots: 2 programs checked.
compile programs: out/programs unchanged (2 files).
export crew: out/crew.json unchanged.
""", """generate wire: outdated (1 file).
error cli.outdated: out/Wire/Extra.cs is not generated.
layout types: outdated (1 file).
error cli.outdated: out/types.json differs from the output of layout types.
hash pin: outdated (1 file).
error cli.outdated: out/pose.hash does not exist.
build.gesd: error build.stepFailed: Check failed: 3 steps outdated (generate wire, layout types, hash pin).
"""),
        (["dist", "--force"], 0, """Build build.gesd, target dist: 10 steps.
schemas check: 2 schemas checked.
generate wire: out/Wire unchanged (2 files).
generate view: out/Model unchanged (2 files).
generate clientWire: out/client/Pose.ts unchanged.
layout types: out/types.json written.
hash pin: out/pose.hash written.
documents data: 2 documents checked.
scripts bots: 2 programs checked.
compile programs: out/programs unchanged (2 files).
export crew: out/crew.json unchanged.
Built target dist: 10 steps done (T).
""", "warning cli.unowned: out/Wire/Extra.cs is not generated and was left alone.\n"),
        ("remove", "out/Wire/Extra.cs"),
        ("write", "data/status.gesd", HEADER + ":Schema(:Status)\nname: 'ready'\nlevel: 150%\n"),
        (["verify", "programs"], 1, """Build build.gesd, target verify, step programs: 4 steps.
schemas check: up to date.
""", """data/status.gesd(5,8): error document.outOfRange: The document breaks its schema (document.outOfRange) at line 5, column 8.
documents data: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (documents data), 2 steps not run.
"""),
        (["verify", "programs", "--keep-going"], 1, """Build build.gesd, target verify, step programs: 4 steps.
schemas check: up to date.
scripts bots: up to date.
compile programs: up to date.
""", """data/status.gesd(5,8): error document.outOfRange: The document breaks its schema (document.outOfRange) at line 5, column 8.
documents data: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (documents data).
"""),
        (["--plan", "default", "--param", "worldWidth=2km"], 0, """ges schema generate schemas/World.gess --wire world --param worldWidth=2km --language csharp --namespace Game.Wire --values --message-suffix Message --schemas Schemas -d out/Wire --split file
ges schema generate schemas/World.gess --model view --language csharp --namespace Game.Model --message-suffix Message --use-schemas Game.Wire.Schemas -d out/Model --split file
ges schema generate schemas/World.gess --root Pose --param worldWidth=2km --language typescript --message-suffix Message -o out/client/Pose.ts
""", ""),
        (["--plan", "bundle"], 0, "skip run bundle: only on windows.\n", ""),
        (["nowhere"], 2, "", "error build.unknownTarget: build.gesd declares no target or step 'nowhere'.\n"),
        (["--param", "worldWidth=3"], 2, "", "error build.parameterType: 'worldWidth' is declared :Quantity(m) in schemas/World.gess; this is a Number.\n"),
        (["--param", "depth=3m"], 2, "", "error build.unknownParameter: No set of the selected steps declares the parameter 'depth'.\n"),
        (["--param", "space.worldWidth=3m"], 2, "", "error build.unknownParameter: build.gesd declares no set 'space'.\n"),
        (["--check", "--plan"], 2, "", "error cli.usage: --check runs the steps and --plan prints them; give one of them. Run 'ges build --help' for usage.\n"),
        (["--fast"], 2, "", "error cli.usage: Unknown build option '--fast'. Run 'ges build --help' for usage.\n"),
        (["other.gesd"], 1, "", "other.gesd: error build.notFound: The build file does not exist.\n"),
    ]),
    ("outside", GAME, "..", [
        (["game/build.gesd", "--plan", "clientWire"], 0,
         "ges schema generate game/schemas/World.gess --root Pose --param worldWidth=500m --language typescript --message-suffix Message -o game/out/client/Pose.ts\n", ""),
        (["game/build.gesd", "verify"], 0, """Build game/build.gesd, target verify: 3 steps.
schemas check: 2 schemas checked.
documents data: 2 documents checked.
scripts bots: 2 programs checked.
Built target verify: 3 steps done (T).
""", ""),
    ]),
    ("invalid", {"build.gesd": INVALID, "a.gess": WORLD}, ".", [
        ([], 1, "", """build.gesd(6,37): error build.cycle: The sets a, b and a build on each other.
build.gesd(9,3): error build.invalidStep: generate g writes nowhere; give output or folder.
build.gesd(9,42): error build.invalidStep: generate g gives both wire and model; give one of roots, allRoots, wire and model.
build.gesd(10,87): error build.invalidStep: generate h gives both output and folder; give one of them.
build.gesd(10,104): error build.cycle: The step h depends on itself.
build.gesd(11,3): error build.invalidStep: compile c compiles one Program per file; give folder, or together with output.
build.gesd(12,46): error build.outputConflict: layout l writes 'out/x.swift', which generate h writes too.
build.gesd(14,41): error build.cycle: The steps s, t and s depend on each other.
build.gesd(15,75): error build.invalidStep: generate m: checkedExclusivity concerns wire code, not model.
build.gesd(15,93): error build.invalidReference: useSchemas names layout l, which is no generate step.
build.gesd(17,18): error build.duplicateName: 's' names the step scripts s and a target; steps and targets share one name space.
"""),
    ]),
    ("parameters", {"build.gesd": PARAMETERS, "World.gess": WORLD}, ".", [
        ([], 1, "", """build.gesd(4,63): error build.parameterType: 'width' is declared :Quantity(m) in World.gess; this is a Text.
build.gesd(4,79): error build.unknownParameter: No source of the set world declares the parameter 'height'.
"""),
        ("write", "build.gesd", PARAMETERS_OK),
        (["--param", "width=12%"], 2, "", "error build.parameterType: 'width' is declared :Quantity(m) in World.gess; this is a Percentage.\n"),
        ([], 0, """Build build.gesd, all steps: 1 step.
layout types: out/types.json written.
Built all steps: 1 step done (T).
""", ""),
    ]),
    ("failures", {"build.gesd": FAILURES, "Broken.gess": BROKEN, "bots/bot.ges": BOT}, ".", [
        ([], 1, "Build build.gesd, target default: 2 steps.\n", """Broken.gess(3,22): error schema.unknownName: Schema 'Nmber' is not declared.
schemas check: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (schemas check), 1 step not run.
"""),
        (["--keep-going", "pin", "missing", "programs", "bots"], 1, """Build build.gesd, step pin, step missing, step programs, step bots: 4 steps.
scripts bots: 1 program checked.
""", """Broken.gess(3,22): error schema.unknownName: Schema 'Nmber' is not declared.
hash pin: failed.
build.gesd(9,29): error build.noMatch: 'missing/*.ges' matches no file; write [optional: 'missing/*.ges'] if it may be missing.
scripts missing: failed.
build.gesd(10,29): error build.noMatch: The files of compile programs match no file that exclude leaves.
compile programs: failed.
build.gesd: error build.stepFailed: Build failed: 3 steps failed (hash pin, scripts missing, compile programs).
"""),
        (["--plan", "missing", "bots"], 0, "ges check bots/bot.ges -q\nges check 'missing/*.ges' -q\n", ""),
    ]),
    ("run", RUN_FILES, ".", [
        ([], 0, f"""Build build.gesd, target default: 3 steps.
run lines: {LINES_COMMAND}
lines | hello
lines | {{greeting}}
lines | one
lines | two
run lines: done.
run where: {WHERE_COMMAND}
where | tools hello there
run where: done.
copy dist: 3 files copied to out/<system>.
Built target default: 3 steps done (T).
""", "lines | warn\n"),
        ("executable", "out/<system>/tool.sh"),
        (["--check"], 0, """Check build.gesd, target default: 3 steps.
skip run lines: not run with --check.
skip run where: not run with --check.
copy dist: out/<system> unchanged (3 files).
Checked target default: 1 step done, 2 skipped (T).
""", ""),
        ("write", "out/<system>/stale.txt", "stale\n"),
        ("write", "content/a.txt", "changed\n"),
        (["dist", "--check"], 1, "Check build.gesd, step dist: 2 steps.\nskip run lines: not run with --check.\n", """copy dist: outdated (2 files).
error cli.outdated: out/<system>/a.txt differs from content/a.txt.
error cli.outdated: out/<system>/stale.txt is not copied.
build.gesd: error build.stepFailed: Check failed: 1 step outdated (copy dist).
"""),
        ("environment", {"GES_BUILD_TEST_GREETING": "hi"}),
        (["dist", "where"], 0, f"""Build build.gesd, step dist, step where: 3 steps.
run lines: {LINES_COMMAND.replace("hello", "hi")}
lines | hi
lines | {{greeting}}
lines | one
lines | two
run lines: done.
run where: {WHERE_COMMAND}
where | tools hi there
run where: done.
copy dist: 1 file copied to out/<system>, 1 removed.
Built step dist, step where: 3 steps done (T).
""", "lines | warn\n"),
        ("environment", {"GES_BUILD_TEST_GREETING": None}),
        (["fail", "missing", "checked", "--keep-going"], 1, """Build build.gesd, step fail, step missing, step checked: 3 steps.
run fail: python3 -c 'import sys; sys.exit(3)'
run checked: python3 -c 'print("checked")'
checked | checked
run checked: done.
""", """run fail: failed with exit code 3.
build.gesd(12,26): error build.programNotFound: run missing: 'no-such-program-for-ges-build' is no program on PATH.
run missing: failed.
build.gesd: error build.stepFailed: Build failed: 2 steps failed (run fail, run missing).
"""),
        (["checked", "where", "--check"], 0, """Check build.gesd, step checked, step where: 2 steps.
skip run where: not run with --check.
run checked: python3 -c 'print("checked")'
checked | checked
run checked: done.
Checked step checked, step where: 1 step done, 1 skipped (T).
""", ""),
        (["--plan", "where", "dist", "windows", "--set", "greeting=yo"], 0, f"""{LINES_COMMAND.replace("hello", "yo")}
(cd tools && GES_BUILD_TEST_VALUE='yo there' {WHERE_COMMAND})
copy dist: 'content/**' bin/tool.sh except '**/*.tmp' into out/<system>, cleaning it.
skip run windows: only on windows.
""", ""),
    ]),
    ("variables", {"build.gesd": VARIABLES_INVALID}, ".", [
        ([], 1, "", """build.gesd(4,94): error build.duplicateName: 'system' is a built-in variable.
build.gesd(5,51): error build.unknownVariable: 'unknown' names no variable; declare it under variables.
"""),
        ("write", "build.gesd", VARIABLES),
        (["--plan"], 1, "", "build.gesd(8,103): error build.missingVariable: 'tool' has no value on <system>; set GES_BUILD_TEST_TOOL, "
         "add it to build.local.gesd or pass --set tool=….\n"),
        (["--set", "tool=cli"], 0, f"""Build build.gesd, all steps: 1 step.
run show: {SHOW_COMMAND} cli debug '[]'
show | cli debug []
run show: done.
Built all steps: 1 step done (T).
""", ""),
        ("write", "build.local.gesd", HEADER + ":Schema(:GesBuild_Local)\nvariables: [tool: 'local', mode: 'release']\n"),
        (["--plan"], 0, f"{SHOW_COMMAND} local release '[]'\n", ""),
        ("environment", {"GES_BUILD_TEST_TOOL": "environment"}),
        (["--plan"], 0, f"{SHOW_COMMAND} environment release '[]'\n", ""),
        (["--plan", "--set", "tool=set", "--set", "mode=fast"], 0, f"{SHOW_COMMAND} set fast '[]'\n", ""),
        ("environment", {"GES_BUILD_TEST_TOOL": " "}),
        (["--plan"], 0, f"{SHOW_COMMAND} local release '[]'\n", ""),
        ("environment", {"GES_BUILD_TEST_TOOL": None}),
        ("write", "build.local.gesd", HEADER + ":Schema(:GesBuild_Local)\nvariables: [tool: 3, other: 'x', system: 'y']\n"),
        (["--plan"], 1, "", """build.local.gesd(4,19): error build.variableType: The variable 'tool' takes a Text; write its value in quotes.
build.local.gesd(4,22): error build.unknownVariable: The build file declares no variable 'other'.
build.local.gesd(4,34): error build.unknownVariable: The build file declares no variable 'system'.
"""),
        ("write", "build.local.gesd", HEADER + ":Schema(:GesBuild)\nsteps: []\n"),
        (["--plan"], 1, "", None),
        ("remove", "build.local.gesd"),
        (["--plan", "--set", "nope=1"], 2, "", "error build.unknownVariable: build.gesd declares no variable 'nope'.\n"),
        (["--plan", "--set", "system=1"], 2, "", "error build.unknownVariable: build.gesd declares no variable 'system'.\n"),
        (["--set", "tool"], 2, "", "error cli.usage: A variable is written name=value. Run 'ges build --help' for usage.\n"),
    ]),
    ("interrupt", {"build.gesd": INTERRUPT, "bot.ges": BOT}, ".", [
        ("interrupt", ["build", "slow"], "slow | ready\n", 130, """Build build.gesd, step slow: 2 steps.
compile programs: 1 file written to out.
run slow: python3 -c 'import os, time; open("pid", "w").write(str(os.getpid())); print("ready", flush=True); time.sleep(60)'
slow | ready
""", ""),
    ]),
    ("doctrine", {"doctrine/build.gesd": (FIXTURES / "doctrine-build.gesd").read_text(encoding="utf-8"),
                  "prototype/build.gesd": (FIXTURES / "prototype-build.gesd").read_text(encoding="utf-8")}, ".", [
        (["doctrine/build.gesd", "--plan", "contract", "check"], 0, DOCTRINE_PLAN, ""),
        (["doctrine/build.gesd", "--plan", "serverContent"], 0, DOCTRINE_SERVER_PLAN, ""),
        (["prototype/build.gesd", "--plan", "client", "server", "serverData"], 0, PROTOTYPE_PLAN, ""),
        (["launch", "doctrine/build.gesd"], 0, """Launches in doctrine/build.gesd:
  server: builds contract, starts server.
  dist [--address <value>]: builds dist, starts client (only on macos).
  local: builds play, starts server, client (only on macos).
""", ""),
        (["launch", "doctrine/build.gesd", "server", "--plan"], 0, "\n".join(DOCTRINE_PLAN.splitlines()[:9]) + """
process server: (cd doctrine && swift run DoctrineServer)
""", ""),
        (["launch", "prototype/build.gesd"], 0, "Launches in prototype/build.gesd:\n  dev: builds all, starts server, client.\n", ""),
        (["launch", "prototype/build.gesd", "dev", "--plan", "--no-build"], 0, """process server: (cd prototype/server && swift run prototype-server --port 47200)
process client: (cd prototype/client && PORT=5173 node build.mjs --serve)
""", ""),
    ]),
    ("incremental", INCREMENTAL_FILES, ".", [
        ([], 0, """Build build.gesd, target default: 4 steps.
layout types: out/types.json written.
compile programs: 1 file written to out/programs.
run bundle: python3 bundle.py debug
bundle | bundled debug
run bundle: done.
copy dist: 1 file copied to dist.
Built target default: 4 steps done (T).
""", ""),
        ([], 0, """Build build.gesd, target default: 4 steps.
layout types: up to date.
compile programs: up to date.
run bundle: up to date.
copy dist: up to date.
Built target default: 0 steps done, 4 up to date (T).
""", ""),
        ("write", "bots/bot.ges", BOT.replace('"bot"', '"bot 2"')),
        ([], 0, """Build build.gesd, target default: 4 steps.
layout types: up to date.
compile programs: 1 file written to out/programs.
run bundle: up to date.
copy dist: up to date.
Built target default: 1 step done, 3 up to date (T).
""", ""),
        ("write", "out/bundle.txt", "edited\n"),
        ([], 0, """Build build.gesd, target default: 4 steps.
layout types: up to date.
compile programs: up to date.
run bundle: python3 bundle.py debug
bundle | bundled debug
run bundle: done.
copy dist: up to date.
Built target default: 1 step done, 3 up to date (T).
""", ""),
        ("remove", "dist/bundle.txt"),
        ([], 0, """Build build.gesd, target default: 4 steps.
layout types: up to date.
compile programs: up to date.
run bundle: up to date.
copy dist: 1 file copied to dist.
Built target default: 1 step done, 3 up to date (T).
""", ""),
        (["--set", "mode=release"], 0, """Build build.gesd, target default: 4 steps.
layout types: up to date.
compile programs: up to date.
run bundle: python3 bundle.py release
bundle | bundled release
run bundle: done.
copy dist: 1 file copied to dist.
Built target default: 2 steps done, 2 up to date (T).
""", ""),
        (["--param", "width=50m"], 0, """Build build.gesd, target default: 4 steps.
layout types: out/types.json written.
compile programs: up to date.
run bundle: python3 bundle.py debug
bundle | bundled debug
run bundle: done.
copy dist: 1 file copied to dist.
Built target default: 3 steps done, 1 up to date (T).
""", ""),
        (["always", "types"], 0, """Build build.gesd, step always, step types: 2 steps.
layout types: out/types.json written.
run always: python3 -c 'print("always")'
always | always
run always: done.
Built step always, step types: 2 steps done (T).
""", ""),
        (["--force", "types", "always"], 0, """Build build.gesd, step types, step always: 2 steps.
layout types: out/types.json unchanged.
run always: python3 -c 'print("always")'
always | always
run always: done.
Built step types, step always: 2 steps done (T).
""", ""),
        ("write", ".ges-build/state.json", "{damaged"),
        ([], 0, """Build build.gesd, target default: 4 steps.
layout types: out/types.json unchanged.
compile programs: out/programs unchanged (1 file).
run bundle: python3 bundle.py debug
bundle | bundled debug
run bundle: done.
copy dist: dist unchanged (1 file).
Built target default: 4 steps done (T).
""", ""),
        ("write", "World.gess", WORLD.replace("step 1m }", "step 1m, y: :Nmber }")),
        ([], 1, """Build build.gesd, target default: 4 steps.
""", """World.gess(4,68): error schema.unknownName: Schema 'Nmber' is not declared.
layout types: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (layout types), 3 steps not run.
"""),
        ("write", "World.gess", WORLD),
        ([], 0, """Build build.gesd, target default: 4 steps.
layout types: out/types.json unchanged.
compile programs: up to date.
run bundle: up to date.
copy dist: up to date.
Built target default: 1 step done, 3 up to date (T).
""", ""),
        ("write", "out/types.json", "{}\n"),
        (["--check"], 1, """Check build.gesd, target default: 4 steps.
compile programs: out/programs unchanged (1 file).
skip run bundle: not run with --check.
copy dist: dist unchanged (1 file).
""", """layout types: outdated (1 file).
error cli.outdated: out/types.json differs from the output of layout types.
build.gesd: error build.stepFailed: Check failed: 1 step outdated (layout types).
"""),
        (["--plan", "bundle"], 0, """ges schema layout World.gess --all-roots --param width=40m -o out/types.json
python3 bundle.py debug
""", ""),
        (["launch", "show"], 0, """Build build.gesd, target default: 4 steps.
layout types: out/types.json written.
compile programs: up to date.
run bundle: up to date.
copy dist: up to date.
Built target default: 1 step done, 3 up to date (T).
Launch build.gesd, show: 1 process.
process shown: python3 -c 'print(open("dist/bundle.txt").read().strip())'
shown | debug 1171
process shown: ended with exit code 0.
""", ""),
        (["launch", "show", "--force"], 0, """Build build.gesd, target default: 4 steps.
layout types: out/types.json unchanged.
compile programs: out/programs unchanged (1 file).
run bundle: python3 bundle.py debug
bundle | bundled debug
run bundle: done.
copy dist: dist unchanged (1 file).
Built target default: 4 steps done (T).
Launch build.gesd, show: 1 process.
process shown: python3 -c 'print(open("dist/bundle.txt").read().strip())'
shown | debug 1171
process shown: ended with exit code 0.
""", ""),
    ]),
    ("launch", LAUNCH_FILES, ".", [
        (["launch"], 0, """Launches in build.gesd:
  pair [--port <value>] --mode <value> [--verbose]: builds play, starts server, client, other (only on windows).
  broken: builds bad, starts never.
  lost: starts missing.
  stay: starts keeper, stubborn.
""", ""),
        (["launch", "pair", "--plan", "--mode", "m"], 0, """python3 -c 'print("prepared")'
process server: python3 server.py 4000 hello
process client: CLIENT_PORT=4000 python3 client.py --mode=m
skip process other: only on windows.
""", ""),
        (["launch", "pair", "--mode", "fast", "--verbose", "--", "--fail"], 3, """Build build.gesd, target play: 1 step.
run prepare: python3 -c 'print("prepared")'
prepare | prepared
run prepare: done.
Built target play: 1 step done (T).
Launch build.gesd, pair: 2 processes.
process server: python3 server.py 4000 --verbose hello
process client: python3 client.py --mode=fast --fail
skip process other: only on windows.
server | server listening on 4000 --verbose hello
client | client --mode=fast --fail port 4000
server | server stopping
process server: stopped.
""", """client | client warns
process client: ended with exit code 3.
build.gesd: error build.processEnded: Launch pair stopped: process client ended with exit code 3.
"""),
        (["launch", "pair", "--no-build", "--mode=slow", "--port", "5", "--set", "greeting=hi"], 0, """Launch build.gesd, pair: 2 processes.
process server: python3 server.py 5 hi
process client: python3 client.py --mode=slow
skip process other: only on windows.
server | server listening on 5 hi
client | client --mode=slow port 5
process client: ended with exit code 0.
server | server stopping
process server: stopped.
""", "client | client warns\n"),
        (["launch", "broken"], 1, """Build build.gesd, target bad: 1 step.
run broken: python3 -c 'import sys; sys.exit(2)'
""", """run broken: failed with exit code 2.
build.gesd: error build.stepFailed: Build failed: 1 step failed (run broken).
"""),
        (["launch", "lost"], 1, "", "build.gesd(23,32): error build.programNotFound: process missing: 'ges-launch-no-such-program' is no program on PATH.\n"),
        (["launch", "nope"], 2, "", "error build.unknownLaunch: build.gesd declares no launch 'nope'.\n"),
        (["launch", "pair"], 2, "", "error cli.usage: The launch pair needs --mode <value>. Run 'ges launch --help' for usage.\n"),
        (["launch", "pair", "--mode"], 2, "", "error cli.usage: Specify a value after --mode. Run 'ges launch --help' for usage.\n"),
        (["launch", "pair", "--mode", "a", "--mode", "b"], 2, "", "error cli.usage: --mode is given twice. Run 'ges launch --help' for usage.\n"),
        (["launch", "pair", "--mode", "a", "--nope"], 2, "", "error cli.usage: The launch pair has no parameter 'nope'. Run 'ges launch --help' for usage.\n"),
        (["launch", "pair", "--verbose=1", "--mode", "a"], 2, "", "error cli.usage: The flag --verbose takes no value. Run 'ges launch --help' for usage.\n"),
        (["launch", "pair", "--mode", "a", "stray"], 2, "",
         "error cli.usage: Unexpected argument 'stray'; arguments for the processes follow --. Run 'ges launch --help' for usage.\n"),
        (["launch", "--mode", "a"], 2, "", "error cli.usage: Give the launch's name before its option '--mode'. Run 'ges launch --help' for usage.\n"),
        (["launch", "pair", "--watch"], 2, "", "error cli.usage: --watch is not available yet; launch without it. Run 'ges launch --help' for usage.\n"),
        # A .gesd argument after a parameter is its value when build.gesd here or another argument gives the build file; after
        # a flag it is the build file.
        (["launch", "pair", "--plan", "--no-build", "--mode", "config.gesd"], 0, """process server: python3 server.py 4000 hello
process client: CLIENT_PORT=4000 python3 client.py --mode=config.gesd
skip process other: only on windows.
""", ""),
        (["launch", "pair", "--plan", "--no-build", "--mode", "a.gesd", "--port", "b.gesd", "build.gesd"], 0, """process server: python3 server.py b.gesd hello
process client: CLIENT_PORT=b.gesd python3 client.py --mode=a.gesd
skip process other: only on windows.
""", ""),
        (["launch", "pair", "--plan", "--no-build", "--mode", "m", "--verbose", "build.gesd"], 0, """process server: python3 server.py 4000 --verbose hello
process client: CLIENT_PORT=4000 python3 client.py --mode=m
skip process other: only on windows.
""", ""),
        (["launch", "build.gesd", "pair", "--mode", "m", "--verbose", "other.gesd"], 2, "",
         "error cli.usage: Specify one build file. Run 'ges launch --help' for usage.\n"),
        ("interrupt", ["launch", "stay"], "stubborn | stubborn ready\n", 130, """Launch build.gesd, stay: 2 processes.
process keeper: python3 keeper.py
process stubborn: python3 stubborn.py
keeper | keeper ready
stubborn | stubborn ready
keeper | keeper stopping
stubborn | stubborn terminated
process keeper: stopped.
process stubborn: stopped.
""", ""),
    ]),
    # Without build.gesd here, the one .gesd argument after a parameter stays the build file.
    ("launch-gesd", {"sub/" + path: text for path, text in LAUNCH_FILES.items()}, ".", [
        (["launch", "pair", "--plan", "--no-build", "--mode", "sub/build.gesd"], 2, "",
         "error cli.usage: Specify a value after --mode. Run 'ges launch --help' for usage.\n"),
        (["launch", "pair", "--plan", "--no-build", "--verbose", "sub/build.gesd", "--mode", "m"], 0, """process server: (cd sub && python3 server.py 4000 --verbose hello)
process client: (cd sub && CLIENT_PORT=4000 python3 client.py --mode=m)
skip process other: only on windows.
""", ""),
        (["launch", "pair", "--plan", "--no-build", "--mode", "a.gesd", "--port", "sub/build.gesd"], 2, "",
         "error cli.usage: Specify one build file. Run 'ges launch --help' for usage.\n"),
        (["launch", "sub/build.gesd", "pair", "--plan", "--no-build", "--mode", "m.gesd"], 0, """process server: (cd sub && python3 server.py 4000 hello)
process client: (cd sub && CLIENT_PORT=4000 python3 client.py --mode=m.gesd)
skip process other: only on windows.
""", ""),
    ]),
    ("launch-validation", {"build.gesd": LAUNCH_INVALID}, ".", [
        (["launch", "a"], 1, "", """build.gesd(7,34): error build.duplicateName: 'plan' is an option of ges launch.
build.gesd(7,49): error build.duplicateName: 'tool' names a variable; a parameter of the launch a takes a name of its own.
build.gesd(7,76): error build.duplicateName: The launch a declares the parameter 'p' twice.
build.gesd(7,88): error build.invalidStep: The flag f of the launch a gives no value; give the text it inserts.
build.gesd(7,151): error build.invalidStep: The flag g of the launch a takes a value, not a default.
build.gesd(7,175): error build.invalidStep: The parameter q of the launch a takes a default, not a value; a flag inserts a value.
build.gesd(7,201): error build.unknownVariable: 'p' names no variable; declare it under variables.
build.gesd(8,28): error build.unknownVariable: 'nope' names no variable; declare it under variables.
build.gesd(8,100): error build.invalidStep: The process one of the launch a: the environment entry 'Y' is written NAME=value.
build.gesd(9,13): error build.duplicateName: The launch a declares the process 'one' twice.
build.gesd(9,39): error build.invalidStep: The launch a gives the rest of the command line to one and one; mark one process.
"""),
    ]),
    ("document", {"build.gesd": HEADER + ":Schema(:GesBuild)\nsteps: [x]\n"}, ".", [
        ([], 1, "", "build.gesd(4,9): error document.unknownName: The document breaks its schema (document.unknownName) at line 4, column 9: "
         ":GesBuild_Generate has no block 'x'.\n"),
    ]),
]

DURATION = re.compile(r"\(\d+\.\d s\)")


def local(text):
    """An expectation with this system and architecture for `<system>` and `<architecture>`."""
    return None if text is None else text.replace("<system>", SYSTEM).replace("<architecture>", ARCHITECTURE)


def normalize(text):
    """Durations read (T) and the C# command name reads like the Swift one; nothing else changes."""
    return DURATION.sub("(T)", text).replace("dotnet ges", "ges")


def compare(case, index, arguments, expected, actual):
    """The differences of one command's observation from the expectation; None expectations are not compared."""
    problems = []
    for label, wanted, got in zip(("exit code", "stdout", "stderr"), expected, actual):
        if wanted is not None and wanted != got:
            problems.append(f"{case}[{index}] {' '.join(arguments) or '(no arguments)'}: {label} differs.\n"
                            f"--- expected\n{wanted}\n--- actual\n{got}")
    return problems


def tree(directory):
    """The files below a directory by relative path, compiled Programs and build states only by presence: the keys of a
    build state name the CLI that built."""
    files = {}
    for path in sorted(directory.rglob("*")):
        if path.is_file():
            relative = path.relative_to(directory).as_posix()
            by_presence = path.suffix == ".gesb" or relative.endswith(".ges-build/state.json")
            files[relative] = None if by_presence else path.read_bytes()
    return files


def arguments(words):
    """The CLI arguments of a command: `launch` commands as written, all others after `build`."""
    return words if words[:1] == ["launch"] else ["build", *words]


def run_case(command, case, workspace):
    """Runs one case in a fresh copy of its project; the observations and the files it leaves."""
    name, project, where, steps = case
    root = workspace / name / "game"
    if isinstance(project, Path):
        shutil.copytree(project, root, ignore=shutil.ignore_patterns("out"))
    else:
        for relative, text in project.items():
            (root / relative).parent.mkdir(parents=True, exist_ok=True)
            (root / relative).write_text(text, encoding="utf-8")
            if relative.endswith(".sh"):
                (root / relative).chmod(0o755)
    environment = dict(os.environ)
    for variable in ("GES_BUILD_TEST_GREETING", "GES_BUILD_TEST_TOOL"):
        environment.pop(variable, None)
    observations = []
    for step in steps:
        if step[0] == "write":
            (root / local(step[1])).parent.mkdir(parents=True, exist_ok=True)
            (root / local(step[1])).write_text(step[2], encoding="utf-8")
        elif step[0] == "remove":
            (root / local(step[1])).unlink()
        elif step[0] == "environment":
            for variable, value in step[1].items():
                if value is None:
                    environment.pop(variable, None)
                else:
                    environment[variable] = value
        elif step[0] == "executable":
            executable = os.access(root / local(step[1]), os.X_OK)
            observations.append((step, (0 if executable else 1, "", "")))
        elif step[0] == "interrupt":
            observations.append((step, interrupt(command, step, (root / where).resolve(), environment, workspace)))
        else:
            result = subprocess.run([*command, *arguments(step[0])], cwd=(root / where).resolve(), capture_output=True, text=True,
                                    encoding="utf-8", timeout=300, env=environment)
            observations.append((step, (result.returncode, normalize(result.stdout), normalize(result.stderr))))
    return observations, tree(root)


def interrupt(command, step, directory, environment, workspace):
    """Sends SIGINT once stdout printed the line; stderr also reports a program that still runs or a temporary folder left."""
    _, arguments, line, *_ = step
    temporary = workspace / ("tmp-" + directory.parent.name)
    temporary.mkdir(parents=True, exist_ok=True)
    process = subprocess.Popen([*command, *arguments], cwd=directory, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                               text=True, encoding="utf-8", env={**environment, "TMPDIR": str(temporary) + "/"})
    printed = ""
    for text in process.stdout:
        printed += text
        if text == line:
            break
    process.send_signal(signal.SIGINT)
    try:
        rest, error = process.communicate(timeout=60)
    except subprocess.TimeoutExpired:
        process.kill()
        rest, error = process.communicate()
    pid = directory / "pid"
    if pid.exists():
        try:
            os.kill(int(pid.read_text()), 0)
            error += "The program still runs.\n"
            os.kill(int(pid.read_text()), signal.SIGKILL)
        except ProcessLookupError:
            pass
        pid.unlink()
    if any(path.name.startswith("ges-build-") for path in temporary.iterdir()):
        error += "A temporary folder is left.\n"
    return process.returncode, normalize(printed + rest), normalize(error)


def check(commands, workspace):
    problems = []
    results = {}
    for cli, command in commands.items():
        for case in CASES:
            observations, files = run_case(command, case, workspace / cli)
            results.setdefault(case[0], {})[cli] = (observations, files)
            for index, (step, actual) in enumerate(observations):
                if step[0] == "executable":
                    expected = (0, "", "")
                elif step[0] == "interrupt":
                    expected = (step[3], local(step[4]), local(step[5]))
                else:
                    expected = (step[1], local(step[2]), local(step[3]))
                problems += compare(f"{cli} {case[0]}", index, step[0] if isinstance(step[0], list) else [step[0]], expected, actual)
    if len(commands) == 2:
        for name, by_cli in results.items():
            (swift_observations, swift_files), (csharp_observations, csharp_files) = by_cli["swift"], by_cli["csharp"]
            for index, ((step, swift), (_, csharp)) in enumerate(zip(swift_observations, csharp_observations)):
                problems += compare(f"swift/csharp {name}", index, step[0] if isinstance(step[0], list) else [step[0]], csharp, swift)
            if swift_files != csharp_files:
                differing = sorted(path for path in set(swift_files) | set(csharp_files) if swift_files.get(path, 0) != csharp_files.get(path, 0))
                problems.append(f"swift/csharp {name}: the projects differ after the build: {', '.join(differing)}")
    return problems


def self_test():
    """Negative controls: every kind of difference is reported, and normalization hides only durations and the command name."""
    expected = (0, "Built target default: 1 step done (T).\n", "")
    assert not compare("control", 0, [], expected, (0, normalize("Built target default: 1 step done (12.3 s).\n"), ""))
    assert compare("control", 0, [], expected, (1, expected[1], ""))
    assert compare("control", 0, [], expected, (0, normalize("Built target default: 1 step done (12 s).\n"), ""))
    assert compare("control", 0, [], expected, (0, expected[1], "warning\n"))
    assert compare("control", 0, [], expected, (0, expected[1].replace("default", "Default"), ""))
    assert not compare("control", 0, [], (2, None, None), (2, "anything", "anything"))
    assert normalize("Run 'dotnet ges build --help'") == "Run 'ges build --help'"
    assert normalize("(1.0 s) (1.0s) (1 s)") == "(T) (1.0s) (1 s)"
    # A case with an expectation it does not meet fails through the same comparison as the real runs.
    fake = Path(sys.executable)
    script = "import sys; print('Build build.gesd, all steps: 0 steps.'); sys.exit(0)"
    case = ("control", {"build.gesd": ""}, ".", [(["-c", script], 1, "", "")])
    with verification_workspace(ROOT / "artifacts/cli/build-tests", "self-test-") as workspace:
        observations, _ = run_case([str(fake)], case, workspace)
        # The fake receives `build` before its arguments, so Python reports a missing file; the observation still differs.
        assert compare("control", 0, [], case[3][0][1:], observations[0][1])
        left = workspace / "left"
        right = workspace / "right"
        for directory, text in ((left, "a"), (right, "b")):
            directory.mkdir()
            (directory / "file.txt").write_text(text, encoding="utf-8")
            (directory / "program.gesb").write_text(text, encoding="utf-8")
        assert tree(left) != tree(right)
        (right / "file.txt").write_text("a", encoding="utf-8")
        assert tree(left) == tree(right), "Compiled Programs are compared by presence only."
        for directory, text in ((left, "a"), (right, "b")):
            (directory / ".ges-build").mkdir()
            (directory / ".ges-build/state.json").write_text(text, encoding="utf-8")
            (directory / ".ges-build/.gitignore").write_text(text, encoding="utf-8")
        assert tree(left) != tree(right), "Only the state itself is compared by presence."
        (right / ".ges-build/.gitignore").write_text("a", encoding="utf-8")
        assert tree(left) == tree(right), "Build states are compared by presence only."
        (right / ".ges-build/state.json").unlink()
        assert tree(left) != tree(right), "A missing build state differs."
    print("test-cli-build self-test passed.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--swift", type=Path)
    parser.add_argument("--csharp", type=Path)
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return
    commands = {}
    if args.swift:
        commands["swift"] = [str(args.swift.resolve())]
    if args.csharp:
        commands["csharp"] = ["dotnet", str(args.csharp.resolve())]
    if not commands:
        raise SystemExit("Give --swift, --csharp or both.")
    with verification_workspace(ROOT / "artifacts/cli/build-tests", "build-") as workspace:
        problems = check(commands, workspace)
        if problems:
            raise SystemExit("\n\n".join(problems))
    print(f"ges build and ges launch follow their contract in {', '.join(commands)}: {len(CASES)} cases.")


if __name__ == "__main__":
    main()
