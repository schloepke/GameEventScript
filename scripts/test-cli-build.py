#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Check `ges build` and `ges launch` of the CLIs against the shared expectations of specs/Build.md.

Each case copies a project into a disposable workspace below artifacts/cli/build-tests, runs a sequence of `build` or
`launch` commands (with file edits, symbolic links, environment changes and interrupts between them, and builds started
together) and compares every command's stdout, stderr and exit code with the expected text: durations read `(T)` and `dotnet ges` reads `ges`, nothing else is normalized;
expectations write this system and architecture as `<system>` and `<architecture>`. Run steps and launched processes start
`python3` from PATH; the cases' launched processes order their output through files, and the interrupt checks also that no
process the CLI started is left. The lines of different processes may interleave (specs/Build.md#starting), so the output of
a launch is compared as the CLI's own lines in order and each process's lines in order; a process's lines must also precede
the line that reports its end. Watch sessions start a command with --watch, change files whenever the CLI printed the lines
they wait for, then send SIGINT and require exit code 130 and no process left that wrote a `.pid` file. The cases of `headers`
steps run `git` from PATH on repositories of their own, without the configuration of the user and the system.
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
import threading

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

SCHEMA_ERRORS = HEADER + """:Schema(:GesBuild)
sets: [
  set #world, files: ['W*.gess', 'Crew.gess']
  set #crew, files: ['Crew.gess']
]
steps: [
  schemas #check, set: world
  layout #types, set: world, allRoots: true, output: 'out/types.json'
  schemas #alone, set: crew
  scripts #bots, files: ['bot.ges'], set: world
  documents #notes, files: ['note.gesd'], set: world
  compile #programs, files: ['bot.ges'], set: world, folder: 'programs'
]
"""
SCHEMA_ERRORS_WORLD = HEADER + "schema :Pose as {\n  x :Number\n  y: :Nmber\n  z: :Number betwen 1 and 2\n}\nschema :Note as { n: :Number }\n"
SCHEMA_ERRORS_CREW = HEADER + "schema :Crew as { a: :Pose, b: :Pos }\n"
SCHEMA_ERRORS_FOUND = """World.gess(4,6): error schema.syntax: Expected ':'.
World.gess(5,6): error schema.unknownName: Schema 'Nmber' is not declared.
World.gess(6,14): error schema.syntax: Expected a comma, a line break or '}'.
Crew.gess(3,32): error schema.unknownName: Schema 'Pos' is not declared.
"""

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

# File names in scalar order (specs/Semantics/Determinism.md#text-order): U+FF01 before U+1F600, which UTF-16 code units
# would put first, in the expanded sources of a plan and the outdated files of a check.
ORDER = HEADER + """:Schema(:GesBuild)
steps: [
  compile #programs, files: ['bots/*.ges'], folder: 'out'
  copy #dist, files: ['content/*.txt'], folder: 'dist'
]
"""

ORDER_FILES = {"build.gesd": ORDER, **{f"bots/{name}.ges": BOT for name in ("😀", "z", "！")},
               **{f"content/{name}.txt": name + "\n" for name in ("😀", "z", "！")}}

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

# Warnings: a step whose commands printed warnings succeeds and runs again with every build until they are repaired, while a
# step without warnings is up to date; --check prints them too, --plan runs nothing.
WARNED = HEADER + """:Schema(:GesBuild)
sets: [set #world, files: ['Target.gess']]
steps: [
  scripts #check, files: ['Changes.ges', 'Quiet.ges'], set: world
  compile #programs, files: ['Changes.ges'], set: world, output: 'out/changes.gesb', together: true
  scripts #quiet, files: ['Quiet.ges'], set: world
]
"""

CHANGES = HEADER + """module changes

on changeRequest(request) for @Target {
  accept
  reject
}
"""

WARNED_FILES = {"build.gesd": WARNED, "Changes.ges": CHANGES, "Quiet.ges": BOT,
                "Target.gess": HEADER + "schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 9\n"}

WARNING = "Changes.ges(7,3): warning validate.unreachableStatement: No path reaches this statement after 'accept'.\n"

# Imports: `imports` and `open` of a check and a compilation, in the spelling of --import and --open. The handler of scout.ges
# misses the argument `force`, so its step warns and repeats until it is repaired; an error in a list is reported once
# however many files the step checks; an empty list imports or opens nothing.
IMPORTS = HEADER + """:Schema(:GesBuild)
variables: [variable #first, default: 'drone']
sets: [set #contract, files: ['Perception.gess', 'Damage.gess']]
steps: [
  scripts #drones, set: contract, files: ['drones/*.ges'],
    imports: ['@Target', 'inbound DamageEvents leading ({first})', 'outbound Ping'], open: ['inbound Seen']
  compile #guard, set: contract, files: ['drones/guard.ges'], folder: 'out', imports: [], open: [], messages: #off
]
targets: [target #default { drones, guard }]
launches: [
  launch #play, build: default {
    process #shown, program: 'python3', arguments: ['-c', 'print("played")']
  }
]
"""

IMPORTS_WRONG = HEADER + """:Schema(:GesBuild)
defaults: [messages: #off]
sets: [set #contract, files: ['Perception.gess', 'Damage.gess']]
steps: [
  scripts #lists, set: contract, files: ['drones/*.ges'], imports: ['@Target', ':Nothere'], open: ['Seen']
  scripts #none, set: contract, files: ['named/*.ges'], imports: []
  scripts #all, set: contract, files: ['named/*.ges']
  scripts #closed, set: contract, files: ['drones/scout.ges'], imports: ['@Target'], open: []
]
"""

IMPORTS_INVALID = HEADER + """:Schema(:GesBuild)
variables: [variable #blank, default: ' ', variable #unset]
sets: [set #contract, files: ['Perception.gess']]
steps: [
  scripts #a, files: ['drones/*.ges'], imports: ['@Target'], open: []
  compile #b, set: contract, files: ['drones/*.ges'], folder: 'out', imports: ['{blank}', '-q'], open: ['{other}']
  scripts #c, set: contract, files: ['drones/*.ges'], open: ['{unset}']
]
"""

IMPORTS_SCOUT = HEADER + """module scout
import inbound Seen

on Hit(drone, part) {
  publish Ping(bearing: 3)
}

on Seen(target) {
  publish Ping()
}
"""

IMPORTS_FILES = {
    "build.gesd": IMPORTS,
    "Perception.gess": HEADER + """module engine.perception
schema :Contact as { label: :Text max 16 }
handle @Target of :Contact with id :Number integer between 0 and 9
message Seen(target: @Target)
message Ping(bearing: :Number optional)
""",
    "Damage.gess": HEADER + """module engine.damage
message Hit(part: :Text, force: :Number)
messages DamageEvents as (Hit)
""",
    "drones/scout.ges": IMPORTS_SCOUT,
    "drones/guard.ges": HEADER + "module guard\n\non Hit(drone, part, force) {\n  publish Ping(bearing: force)\n}\n",
    "named/named.ges": HEADER + "module named\n\non Look(at as @Target) {\n  emit ConsoleOut(at)\n}\n",
}

# What a build says once when a step without a level of its own had a finding about its messages.
MESSAGE_NOTE = ("note: Messages are checked against what schemas declare and imports bring. "
                "'messages: #off' in a step or in defaults turns that off.\n")

IMPORT_WARNING = ("drones/scout.ges(6,1): warning validate.unreachableHandler: No message reaches the handler Hit(drone, part). "
                  "The closest is Hit(drone, part, force).\n" + MESSAGE_NOTE)

IMPORT_OPTIONS = ("--schema Perception.gess --schema Damage.gess --import @Target --import 'inbound DamageEvents leading (drone)' "
                  "--import 'outbound Ping' --open 'inbound Seen' -q")

# A set of imports of the schemas in place of the lists: it gives the same bytes, opens what it says and is checked with the schemas.
IMPORT_SETS = HEADER + """:Schema(:GesBuild)
sets: [set #contract, files: ['Perception.gess', 'Damage.gess', 'Scripts.gess']]
steps: [
  schemas #contracts, set: contract
  scripts #drones, set: contract, files: ['drones/*.ges'], imports: ['DroneScripts']
  compile #guard, set: contract, files: ['drones/guard.ges'], folder: 'out', imports: ['DroneScripts']
]
"""

SCRIPT_SETS = HEADER + """module engine.scripts
imports Common { @Target from engine.perception }
imports DroneScripts {
  Common
  inbound DamageEvents leading (drone), outbound Ping
  open inbound Seen
}
"""

IMPORTS_WRITTEN_OUT = "imports: ['@Target', 'inbound DamageEvents leading (drone)', 'outbound Ping'], open: ['inbound Seen']"

# `imports` without `set` names the modules that GES ships. A step with a set and without `imports` imports its handle types, external
# types and extension namespaces.
SHIPPED = HEADER + """:Schema(:GesBuild)
defaults: [messages: #off]
sets: [set #game, files: ['Game.gess']]
steps: [
  scripts #clock, files: ['clock.ges'], imports: ['ges.host']
  scripts #none, files: ['clock.ges'], imports: ['ges.geometry']
  compile #program, files: ['own.ges'], folder: 'out'
  scripts #everything, set: game, files: ['route.ges']
  scripts #nothing, set: game, files: ['route.ges'], imports: []
]
"""

SHIPPED_CLOCK = "on Go { emit Out(time: :host.now()) }\n"

SHIPPED_FILES = {"build.gesd": SHIPPED, "clock.ges": HEADER + SHIPPED_CLOCK, "own.ges": HEADER + "import :host\n" + SHIPPED_CLOCK,
                 "Game.gess": HEADER + "external :Route as { length: :Number }\nextension :nav { function route(goal: :Number) → :Route }\n",
                 "route.ges": HEADER + "on Go(goal) { emit Out(near: (:nav.route(goal: goal) as :Route).length) }\n"}

# The level of the message checks: that of the step, else that of the defaults, else none given, which is `warn`. `Main` and ConsoleOut are
# known without `imports`; a level changes the key of its step but no byte of its output.
MESSAGES = HEADER + """:Schema(:GesBuild)
defaults: [messages: #error]
steps: [
  scripts #strict, files: ['bot.ges']
  scripts #loose, files: ['lost.ges'], messages: #warn
  compile #quiet, files: ['lost.ges'], folder: 'out', messages: #off
  scripts #fails, files: ['lost.ges']
]
targets: [target #default { strict, loose, quiet }]
"""

MESSAGES_FILES = {"build.gesd": MESSAGES, "bot.ges": BOT, "lost.ges": HEADER + "on Main(args) { emit Lost() }\n"}

LOST = ("lost.ges(3,22): {} validate.undeliverableSend: Nothing takes the message Lost(). "
        "This program does not handle it; if the host takes it, a schema declares it and an outbound import brings it.\n")

# Headers: the lines once each, in order, within the first lines, anywhere in a line, behind a BOM and with every line end;
# one finding per file in scalar order, whatever the entry; a changed line, `within` or file checks again.
LICENSE = ["Copyright 2026 Ada", "SPDX-License-Identifier: MIT"]
LICENSED = "".join(f"// {line}\n" for line in LICENSE)

HEADERS = HEADER + """:Schema(:GesBuild)
variables: [variable #owner, default: 'Ada']
steps: [
  headers #license, lines: ['Copyright 2026 {owner}', 'SPDX-License-Identifier: MIT'],
    files: ['src/**/*.ts', 'src/**/*.py', [optional: 'src/*.css']], exclude: ['src/generated/**'], within: 3
  headers #first, lines: ['Ada'], files: ['src/a.ts'], within: 1, after: [license]
]
"""

HEADERS_FILES = {
    "build.gesd": HEADERS, "src/a.ts": LICENSED + "export const a = 1\n", "src/b.py": "#!/usr/bin/env python3\n" + LICENSED.replace("//", "#"),
    "src/sub/crlf.ts": LICENSED.replace("\n", "\r\n").encode(), "src/cr.ts": LICENSED.replace("\n", "\r").encode(),
    "src/bom.ts": "\ufeff" + LICENSED, "src/apart.ts": f"/* {LICENSE[0]}\n\n * {LICENSE[1]} */", "src/generated/g.ts": "const g = 1\n",
}

HEADERS_BROKEN = {
    "src/a.ts": "\n\n" + LICENSED, "src/swapped.py": f"# {LICENSE[1]}\n# {LICENSE[0]}\n", "src/double.ts": LICENSED + "// " + LICENSE[0] + "\n",
    "src/one.ts": f"// {LICENSE[0]}, {LICENSE[1]}\n", "src/empty.py": "", "src/bytes.ts": LICENSED.encode() + b"// \xff\n",
    "src/utf16.ts": LICENSED.encode("utf-16"), "src/sub/other.ts": LICENSED.replace("Ada", "ada"),
}

HEADERS_FOUND = """src/a.ts: error build.missingHeader: 'SPDX-License-Identifier: MIT' is missing in the first 3 lines.
src/bytes.ts: error cli.invalidEncoding: Expected valid UTF-8.
src/double.ts: error build.missingHeader: The header lines do not stand once each and in order in the first 3 lines.
src/empty.py: error build.missingHeader: 'Copyright 2026 Ada' is missing in the first 3 lines.
src/one.ts: error build.missingHeader: The header lines do not stand once each and in order in the first 3 lines.
src/sub/other.ts: error build.missingHeader: 'Copyright 2026 Ada' is missing in the first 3 lines.
src/swapped.py: error build.missingHeader: The header lines do not stand once each and in order in the first 3 lines.
src/utf16.ts: error cli.invalidEncoding: Expected valid UTF-8.
headers license: failed.
"""

HEADERS_ORDER = HEADER + """:Schema(:GesBuild)
steps: [
  run #write, program: 'python3', arguments: ['-c', 'print()'], outputs: ['out/gen/**', 'out/two.ts']
  headers #all, lines: ['Ada'], files: ['**/*.ts'], exclude: ['**/gen/*', 'out/two.js']
  headers #own, lines: ['Ada'], files: ['**/*.ts'], exclude: ['**/gen/**', 'out/two.ts']
]
"""

HEADERS_INVALID = HEADER + """:Schema(:GesBuild)
variables: [variable #blank, default: ' ', variable #unset]
steps: [
  headers #a, lines: [], files: ['*.ts']
  headers #b, lines: ['x', '{blank}', 'y
z'], files: ['*.ts'], within: 2
  headers #c, lines: ['1', '2', '3', '4', '5', '6', '7'], files: ['*.ts']
  headers #d, lines: ['{other}'], files: ['*.ts']
]
"""

HEADERS_UNSET = HEADER + """:Schema(:GesBuild)
variables: [variable #unset]
steps: [
  headers #license, lines: ['{unset}'], files: ['*.none']
  headers #none, lines: ['x'], files: ['*.none', [optional: '*.maybe']]
  headers #excluded, lines: ['x'], files: ['*.gesd'], exclude: ['build.*']
]
"""

# With `tracked` only the files of the repository that exist count, with every name; in a folder of a repository only its own.
TRACKED = HEADER + """:Schema(:GesBuild)
steps: [
  headers #license, lines: ['Copyright 2026 Ada', 'SPDX-License-Identifier: MIT'], files: ['**/*.ts', [optional: '{root}/**/*.py']],
    exclude: ['old/**'], tracked: true
]
"""

TRACKED_FILES = {
    "sub/build.gesd": TRACKED, "sub/a.ts": LICENSED, "sub/old/o.ts": "const o = 1\n", "sub/deep/ü 'q' \\ \t$(x);.ts": LICENSED,
    "sub/deep/line\nbreak.ts": LICENSED, "sub/-x.ts": LICENSED, "sub/gone.ts": "const gone = 1\n", "sub/p\\q.py": LICENSED, "above.ts": "const above = 1\n",
}

GIT_NOTE = "note: 'tracked: true' needs git and a repository; without them every matching file is checked.\n"

# A repository whose configuration names a program wherever git may start one: the file system monitor, the pager, hooks, filters
# and the transports of a partial clone, from which git fetches the tree that its sparse index lacks.
FOREIGN_FILES = {"build.gesd": TRACKED, "a/a.ts": LICENSED, "b/b.ts": LICENSED, ".gitattributes": "*.ts filter=trap diff=trap\n"}

# A copy step and a run step that read their input through a symbolic link: the link counts as the file it points to.
LINKED = HEADER + """:Schema(:GesBuild)
steps: [
  copy #dist, files: ['linked.txt'], folder: 'dist'
  run #show, program: 'python3', arguments: ['show.py'], inputs: ['linked.txt']
]
"""

LINKED_FILES = {"build.gesd": LINKED, "real.txt": "one\n", "show.py": HEADER.replace("//", "#") + "print(open('linked.txt').read().strip())\n"}

# Watching the same steps with the link's target in another directory: the watch sees the file the link points to, so a
# changed target, a retargeted link, a target removed, one restored and its changed permissions each start one round; the
# copy takes the permissions of the target, not of the link.
LINKED_WATCH_FILES = {**{name: text for name, text in LINKED_FILES.items() if name != "real.txt"},
                      "real/one.txt": "one\n", "real/two.txt": "other\n"}
LINKED_ROUND = """watch: linked.txt changed, rebuilding.
Build build.gesd, all steps: 2 steps.
copy dist: 1 file copied to dist.
run show: python3 show.py
show | {}
run show: done.
Built all steps: 2 steps done (T).
watch: waiting for changes.
"""

# Builds of one build file running at the same time, each recording a step of its own.
PARALLEL_STEPS = [f"s{index:02}" for index in range(12)]

PARALLEL = HEADER + ":Schema(:GesBuild)\nsteps: [\n" + "".join(
    f"  run #{step}, program: 'python3', arguments: ['-c', 'print(\"{step}\")'], inputs: ['in.txt']\n" for step in PARALLEL_STEPS) + "]\n"


def parallel_build(step):
    """The command of one of the parallel builds and its expectation."""
    return ([step], 0, f"""Build build.gesd, step {step}: 1 step.
run {step}: python3 -c 'print("{step}")'
{step} | {step}
run {step}: done.
Built step {step}: 1 step done (T).
""", "")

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

# Watching a build: a change rebuilds the steps that read the file and those that depend on them; a failed build keeps
# watching and builds its steps again with the next change; a build file with errors keeps the previous one; a changed build
# file builds every selected step, skipping those that are up to date.
WATCH = HEADER + """:Schema(:GesBuild)
steps: [
  run #bundle, program: 'python3', arguments: ['bundle.py'], inputs: ['src/*.txt', 'bundle.py'], outputs: ['out/bundle.txt']
  copy #dist, files: ['out/bundle.txt'], base: 'out', folder: 'dist'
  run #notes, program: 'python3', arguments: ['-c', 'print(open("notes.txt").read().strip())'], inputs: ['notes.txt']
]
"""
WATCH_BUNDLE = """import glob, os, sys
parts = [open(path, encoding="utf-8").read().strip() for path in sorted(glob.glob("src/*.txt"))]
if "fail" in parts:
    print("cannot bundle", file=sys.stderr)
    sys.exit(1)
os.makedirs("out", exist_ok=True)
open("out/bundle.txt", "w", encoding="utf-8").write(" ".join(parts) + "\\n")
print("bundled", len(parts))
"""
WATCH_FILES = {"build.gesd": WATCH, "bundle.py": WATCH_BUNDLE, "src/a.txt": "alpha\n", "notes.txt": "first\n"}
BROKEN_BUILD = HEADER + ":Schema(:GesBuild)\nsteps: [x]\n"
BROKEN_ERROR = ("build.gesd(4,9): error document.unknownName: The document breaks its schema (document.unknownName) at line 4, column 9: "
                ":GesBuild_Generate has no block 'x'.\n")

# Watching a launch: a process restarts when a step of its `restart` changed its output, or when a changed build file changes
# its command; a process that ends keeps the others running and starts again with its restart step; a failed build restarts
# nothing; SIGINT stops the processes that run.
LAUNCH_WATCH = HEADER + """:Schema(:GesBuild)
steps: [
  run #config, program: 'python3', arguments: ['config.py'], inputs: ['config.txt'], outputs: ['out/config.txt']
  copy #assets, files: ['assets.txt'], folder: 'out/assets'
]
targets: [target #all { config, assets }]
launches: [
  launch #dev, build: all {
    process #server, program: 'python3', arguments: ['server.py'], restart: [config]
    process #viewer, program: 'python3', arguments: ['viewer.py', 'v1']
    process #once, program: 'python3', arguments: ['once.py'], restart: [assets]
  }
]
"""
WATCH_CONFIG = """import os, sys
text = open("config.txt", encoding="utf-8").read().strip()
if text == "bad":
    print("bad config", file=sys.stderr)
    sys.exit(1)
os.makedirs("out", exist_ok=True)
open("out/config.txt", "w", encoding="utf-8").write(text + "\\n")
"""
WATCH_SERVER = """import os, signal, sys, time
def stop(*_):
    print("{name} stopping", flush=True)
    sys.exit(0)
signal.signal(signal.SIGINT, stop)
open("{name}.pid", "w").write(str(os.getpid()))
print("{name} " + {text}, flush=True)
while True:
    time.sleep(0.05)
"""
LAUNCH_WATCH_FILES = {
    "build.gesd": LAUNCH_WATCH, "config.py": WATCH_CONFIG, "config.txt": "a\n", "assets.txt": "x\n",
    "server.py": WATCH_SERVER.replace("{name}", "server").replace("{text}", 'open("out/config.txt").read().strip()'),
    "viewer.py": WATCH_SERVER.replace("{name}", "viewer").replace("{text}", "sys.argv[1]"),
    "once.py": 'print("once " + open("out/assets/assets.txt").read().strip())\n',
}

GAME_PLAN = """ges schema check schemas/World.gess schemas/Crew.gess -q
ges schema generate schemas/World.gess --wire world --param worldWidth=500m --language csharp --namespace Game.Wire --values --message-suffix Message --schemas Schemas -d out/Wire --split file
ges schema generate schemas/World.gess --model view --language csharp --namespace Game.Model --message-suffix Message --use-schemas Game.Wire.Schemas -d out/Model --split file
ges schema generate schemas/World.gess --root Pose --param worldWidth=500m --language typescript --message-suffix Message -o out/client/Pose.ts
ges schema layout schemas/World.gess --model view -o out/types.json
ges schema hash schemas/World.gess --root Pose --param worldWidth=500m > out/pose.hash
ges document check data/crew.gesd data/status.gesd --schema schemas/World.gess --schema schemas/Crew.gess --param worldWidth=500m -q
ges check scripts/bots/guard.ges --schema schemas/World.gess --schema schemas/Crew.gess --import @Crew --import 'inbound Main from ges.cli' --import 'outbound Console by name from ges.cli' --open '' -q
ges check scripts/bots/scout.ges --schema schemas/World.gess --schema schemas/Crew.gess --import @Crew --import 'inbound Main from ges.cli' --import 'outbound Console by name from ges.cli' --open '' -q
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

# Views that fill the slots of other views: a change of only the component's file runs the checks of the views again, whose
# errors name both files.
NAMES_SCHEMA = """tags :Kind as (#view, #fill, #row)
schema :View as { slots: :List(:Slot) max 8 default [], body: :Node }
schema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }
schema :Node as {
  kind: :Kind block word
  view: @View optional
  slot: :Tag max 32 optional
  children: :List(:Node) max 16 depth 8
    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)
    optional
    block body
}
handle @View of :View with id :Text max 32
schema :Route as { view: @View in :Page }
handle @Route of :Route with id :Text max 32
projection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0
"""
NAMES_CARD = ":Store(@View)\ncard: [slots: [[name: #body], [name: #aside, optional: true]], body: row]\n"
NAMES = {
    "ui.gess": NAMES_SCHEMA,
    "ui/components.gesd": NAMES_CARD,
    "ui/views.gesd": ":Store(@View)\nhome: [body: view view: @card { row, fill slot: #aside }]\n",
    "ui/routes.gesd": ":Store(@Route)\nhome: [view: @home]\n",
    "build.gesd": """:Schema(:GesBuild)
sets: [set #ui, files: ['ui.gess']]
steps: [
  documents #views, set: ui, files: ['ui/*.gesd']
  export #json, set: ui, files: ['ui/*.gesd'], output: 'out/ui.json'
]
""",
}
# A store file, a state document it imports and an ordinary document just above the limits of other documents.
LONG = " " * 1_048_576
LONG_STORE = ":Store(@Item)\na: [n: 1]\nb: import 'state.gesd'\n"
LONG_FILES = {
    "items.gess": "schema :Item as { n: :Number }\nhandle @Item of :Item with id :Text max 8\nschema :Note as { n: :Number }\n",
    "store.gesd": LONG_STORE + LONG,
    "state.gesd": ":Schema(:Item)\nn: 2\n" + LONG,
    "note.gesd": ":Schema(:Note)\nn: 3\n" + LONG,
    "build.gesd": """:Schema(:GesBuild)
sets: [set #items, files: ['items.gess']]
steps: [
  documents #stores, set: items, files: ['store.gesd', 'state.gesd']
  export #json, set: items, files: ['store.gesd'], output: 'items.json'
  documents #notes, set: items, files: ['note.gesd']
]
""",
}
# A route whose view needs a slot filled fails the rule of its projection.
NAMES_ROUTE_ERROR = """ui/routes.gesd(3,14): error document.invalidEntry: Invalid GES document (document.invalidEntry) at line 3, column 14, \
field 'view': @View:card is no :Page.
ui/components.gesd(2,1): note: The entry is declared here.
"""
NAMES_ERROR = """ui/views.gesd(2,49): error document.unknownName: Invalid GES document (document.unknownName) at line 2, column 49, \
field 'body.children[].slot': @View:card declares no '#aside' in 'slots' (#body).
ui/components.gesd(2,1): note: The entry is declared here.
"""

# Each case: a name, the project (a fixture directory or files; `.sh` files become executable), the directory the
# commands run in, and its commands: (arguments, exit code, stdout, stderr), or ("write", path, text) / ("remove", path)
# / ("link", path, target) to change the project in between, ("environment", {name: value or None}) for the commands
# that follow, ("executable", path[, flag]) to require a file's executable permission (or with False its absence),
# ("interrupt", arguments, line, exit code, stdout, stderr) to send SIGINT once stdout printed the line, or ("watch",
# arguments, actions, stdout, stderr) to run a command until SIGINT, which must end it with 130, while its actions
# ("wait", line[, count]) wait until stdout or stderr printed the line count times (default 1) and ("write", path,
# text), ("chmod", path, mode), ("remove", path) and ("link", path, target) change the project. Arguments that begin
# with "launch" run `ges launch`, all others `ges build`.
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
    ("names", NAMES, ".", [
        ([], 0, """Build build.gesd, all steps: 2 steps.
documents views: 3 documents checked.
export json: out/ui.json written.
Built all steps: 2 steps done (T).
""", ""),
        ([], 0, """Build build.gesd, all steps: 2 steps.
documents views: up to date.
export json: up to date.
Built all steps: 0 steps done, 2 up to date (T).
""", ""),
        ("write", "ui/components.gesd", NAMES_CARD.replace(", [name: #aside, optional: true]", "")),
        (["--keep-going"], 1, "Build build.gesd, all steps: 2 steps.\n", NAMES_ERROR + "documents views: failed.\n" + NAMES_ERROR + """export json: failed.
build.gesd: error build.stepFailed: Build failed: 2 steps failed (documents views, export json).
"""),
        ("write", "ui/components.gesd", NAMES_CARD),
        ([], 0, """Build build.gesd, all steps: 2 steps.
documents views: 3 documents checked.
export json: out/ui.json unchanged.
Built all steps: 2 steps done (T).
""", ""),
        ("write", "ui/routes.gesd", NAMES["ui/routes.gesd"] + "card: [view: @card]\n"),
        (["--keep-going"], 1, "Build build.gesd, all steps: 2 steps.\n", NAMES_ROUTE_ERROR + "documents views: failed.\n" + NAMES_ROUTE_ERROR + """export json: failed.
build.gesd: error build.stepFailed: Build failed: 2 steps failed (documents views, export json).
"""),
    ]),
    ("long", LONG_FILES, ".", [
        (["--keep-going"], 1, """Build build.gesd, all steps: 3 steps.
documents stores: 2 documents checked.
export json: items.json written.
""", """note.gesd(1,1): error document.limitExceeded: The document exceeds MaxLiteralInputScalars (1048576).
documents notes: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (documents notes).
"""),
        (["stores", "json"], 0, """Build build.gesd, step stores, step json: 2 steps.
documents stores: up to date.
export json: up to date.
Built step stores, step json: 0 steps done, 2 up to date (T).
""", ""),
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
    # Every error of a schema stands once in a build, at the first step that reads it; the next build lists it again.
    ("schema-errors", {"build.gesd": SCHEMA_ERRORS, "World.gess": SCHEMA_ERRORS_WORLD, "Crew.gess": SCHEMA_ERRORS_CREW, "bot.ges": BOT, "note.gesd": ":Schema(:Note)\nn: 1\n"}, ".", [
        (["--keep-going"], 1, "Build build.gesd, all steps: 6 steps.\n", SCHEMA_ERRORS_FOUND + """schemas check: failed.
layout types: failed.
Crew.gess(3,22): error schema.unknownName: Schema 'Pose' is not declared.
schemas alone: failed.
scripts bots: failed.
documents notes: failed.
compile programs: failed.
build.gesd: error build.stepFailed: Build failed: 6 steps failed (schemas check, layout types, schemas alone, scripts bots, documents notes, compile programs).
"""),
        ([], 1, "Build build.gesd, all steps: 6 steps.\n", SCHEMA_ERRORS_FOUND + """schemas check: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (schemas check), 5 steps not run.
"""),
        # The step with fewer schemas finds one more, and only that one.
        ("write", "World.gess", SCHEMA_ERRORS_WORLD.replace("x :Number", "x: :Number").replace("betwen", "between")),
        (["--keep-going", "check", "types", "alone", "bots"], 1, "Build build.gesd, step check, step types, step alone, step bots: 4 steps.\n", """World.gess(5,6): error schema.unknownName: Schema 'Nmber' is not declared.
Crew.gess(3,32): error schema.unknownName: Schema 'Pos' is not declared.
schemas check: failed.
layout types: failed.
Crew.gess(3,22): error schema.unknownName: Schema 'Pose' is not declared.
schemas alone: failed.
scripts bots: failed.
build.gesd: error build.stepFailed: Build failed: 4 steps failed (schemas check, layout types, schemas alone, scripts bots).
"""),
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
    ("order", ORDER_FILES, ".", [
        (["--plan"], 0, """ges compile bots/z.ges -q -o out/z.gesb
ges compile 'bots/！.ges' -q -o 'out/！.gesb'
ges compile 'bots/😀.ges' -q -o 'out/😀.gesb'
copy dist: 'content/*.txt' into dist.
""", ""),
        ([], 0, """Build build.gesd, all steps: 2 steps.
compile programs: 3 files written to out.
copy dist: 3 files copied to dist.
Built all steps: 2 steps done (T).
""", ""),
        ("write", "dist/😀.txt", "changed\n"),
        ("write", "dist/！.txt", "changed\n"),
        (["dist", "--check"], 1, "Check build.gesd, step dist: 1 step.\n", """copy dist: outdated (2 files).
error cli.outdated: dist/！.txt differs from content/！.txt.
error cli.outdated: dist/😀.txt differs from content/😀.txt.
build.gesd: error build.stepFailed: Check failed: 1 step outdated (copy dist).
"""),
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
    ("imports", IMPORTS_FILES, ".", [
        (["--plan"], 0, f"""ges check drones/guard.ges {IMPORT_OPTIONS}
ges check drones/scout.ges {IMPORT_OPTIONS}
ges compile drones/guard.ges --schema Perception.gess --schema Damage.gess --import '' --open '' --messages off -q -o out/guard.gesb
""", ""),
        ([], 0, """Build build.gesd, target default: 2 steps.
scripts drones: 2 programs checked.
compile guard: 1 file written to out.
Built target default: 2 steps done (T).
""", IMPORT_WARNING),
        ([], 0, """Build build.gesd, target default: 2 steps.
scripts drones: 2 programs checked.
compile guard: up to date.
Built target default: 1 step done, 1 up to date (T).
""", IMPORT_WARNING),
        (["--check"], 0, """Check build.gesd, target default: 2 steps.
scripts drones: 2 programs checked.
compile guard: out unchanged (1 file).
Checked target default: 2 steps done (T).
""", IMPORT_WARNING),
        ("write", "drones/scout.ges", IMPORTS_SCOUT.replace("(drone, part)", "(drone, part, force)")),
        ([], 0, """Build build.gesd, target default: 2 steps.
scripts drones: 2 programs checked.
compile guard: up to date.
Built target default: 1 step done, 1 up to date (T).
""", ""),
        ([], 0, """Build build.gesd, target default: 2 steps.
scripts drones: up to date.
compile guard: up to date.
Built target default: 0 steps done, 2 up to date (T).
""", ""),
        # Another value of a variable, another `open` and another `imports` each make a key of their own.
        (["drones", "--set", "first=unit"], 0, """Build build.gesd, step drones: 1 step.
scripts drones: 2 programs checked.
Built step drones: 1 step done (T).
""", """drones/guard.ges(5,1): warning validate.unreachableHandler: No message reaches the handler Hit(drone, part, force). The closest is Hit(unit, part, force).
drones/scout.ges(6,1): warning validate.unreachableHandler: No message reaches the handler Hit(drone, part, force). The closest is Hit(unit, part, force).
""" + MESSAGE_NOTE),
        (["drones"], 0, """Build build.gesd, step drones: 1 step.
scripts drones: 2 programs checked.
Built step drones: 1 step done (T).
""", ""),
        ("write", "build.gesd", IMPORTS.replace("open: ['inbound Seen']", "open: ['inbound Seen', ':Contact']").replace("imports: [], open: [], messages: #off", "imports: ['@Target'], open: [], messages: #off")),
        ([], 0, """Build build.gesd, target default: 2 steps.
scripts drones: 2 programs checked.
compile guard: out unchanged (1 file).
Built target default: 2 steps done (T).
""", ""),
        (["launch", "play"], 0, """Build build.gesd, target default: 2 steps.
scripts drones: up to date.
compile guard: up to date.
Built target default: 0 steps done, 2 up to date (T).
Launch build.gesd, play: 1 process.
process shown: python3 -c 'print("played")'
shown | played
process shown: ended with exit code 0.
""", ""),
        ("watch", ["drones", "--watch"], [("wait", "watch: waiting for changes."),
                                          ("write", "build.gesd", IMPORTS.replace("'outbound Ping'", "'outbound Ping', ':Contact'")),
                                          ("wait", "watch: waiting for changes.", 2)], """Build build.gesd, step drones: 1 step.
scripts drones: up to date.
Built step drones: 0 steps done, 1 up to date (T).
watch: waiting for changes.
watch: build.gesd changed, reloading.
Build build.gesd, step drones: 1 step.
scripts drones: 2 programs checked.
Built step drones: 1 step done (T).
watch: waiting for changes.
""", ""),
    ]),
    ("import-errors", {**IMPORTS_FILES, "build.gesd": IMPORTS_WRONG}, ".", [
        (["--keep-going"], 1, """Build build.gesd, all steps: 4 steps.
scripts all: 1 program checked.
""", """open(1,1): error validate.invalidImport: A message is imported with its direction: 'inbound Seen' or 'outbound Seen'.
imports(2,1): error validate.unknownImport: The schemas have no type :Nothere.
drones/scout.ges(4,16): error validate.importNotOpen: The host does not open 'inbound Seen' to scripts.
scripts lists: failed.
named/named.ges(5,9): error validate.unknownHandleType: Handle type '@Target' is not declared.
scripts none: failed.
drones/scout.ges(4,16): error validate.importNotOpen: The host does not open 'inbound Seen' to scripts.
scripts closed: failed.
build.gesd: error build.stepFailed: Build failed: 3 steps failed (scripts lists, scripts none, scripts closed).
"""),
        ("write", "build.gesd", IMPORTS_INVALID),
        ([], 1, "", """build.gesd(7,68): error build.invalidStep: scripts a: open limits what a set opens and needs set.
build.gesd(8,80): error build.invalidStep: compile b: the imports entry ' ' is no import.
build.gesd(8,91): error build.invalidStep: compile b: the imports entry '-q' is no import.
build.gesd(8,105): error build.unknownVariable: 'other' names no variable; declare it under variables.
"""),
        ("write", "build.gesd", IMPORTS_INVALID.replace("  scripts #a,", "  scripts #a, set: contract,").replace("'{blank}', '-q'", "").replace("'{other}'", "")),
        (["c"], 1, "", """build.gesd(9,62): error build.missingVariable: 'unset' has no value on <system>; add it to build.local.gesd or pass --set unset=….
"""),
    ]),
    ("import-sets", {**IMPORTS_FILES, "Scripts.gess": SCRIPT_SETS, "build.gesd": IMPORT_SETS.replace("imports: ['DroneScripts']", IMPORTS_WRITTEN_OUT)}, ".", [
        ([], 0, """Build build.gesd, all steps: 3 steps.
schemas contracts: 3 schemas checked.
scripts drones: 2 programs checked.
compile guard: 1 file written to out.
Built all steps: 3 steps done (T).
""", IMPORT_WARNING),
        ("write", "build.gesd", IMPORT_SETS),
        (["--plan", "guard"], 0, "ges compile drones/guard.ges --schema Perception.gess --schema Damage.gess --schema Scripts.gess --import DroneScripts -q -o out/guard.gesb\n", ""),
        ([], 0, """Build build.gesd, all steps: 3 steps.
schemas contracts: up to date.
scripts drones: 2 programs checked.
compile guard: out unchanged (1 file).
Built all steps: 2 steps done, 1 up to date (T).
""", IMPORT_WARNING),
        # An `open` of the step replaces what the set opens.
        ("write", "build.gesd", IMPORT_SETS.replace("imports: ['DroneScripts']", "imports: ['DroneScripts'], open: []")),
        (["drones"], 1, "Build build.gesd, step drones: 1 step.\n", """drones/scout.ges(4,16): error validate.importNotOpen: The host does not open 'inbound Seen' to scripts.
scripts drones: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (scripts drones).
"""),
        ("write", "build.gesd", IMPORT_SETS),
        ("write", "Scripts.gess", SCRIPT_SETS.replace("@Target", "@Targe").replace("inbound Seen", "engine.nowhere")),
        (["--keep-going"], 1, "Build build.gesd, all steps: 3 steps.\n", """Scripts.gess(4,18): error validate.unknownImport: engine.perception has no handle type @Targe. The closest is @Target.
Scripts.gess(8,8): error validate.unknownImport: The schemas have no module engine.nowhere.
schemas contracts: failed.
drones/scout.ges(4,16): error validate.importNotOpen: The host does not open 'inbound Seen' to scripts.
scripts drones: failed.
compile guard: failed.
build.gesd: error build.stepFailed: Build failed: 3 steps failed (schemas contracts, scripts drones, compile guard).
"""),
    ]),
    ("shipped-modules", SHIPPED_FILES, ".", [
        (["--plan"], 0, """ges check clock.ges --import ges.host --messages off -q
ges check clock.ges --import ges.geometry --messages off -q
ges compile own.ges --messages off -q -o out/own.gesb
ges check route.ges --schema Game.gess --messages off -q
ges check route.ges --schema Game.gess --import '' --messages off -q
""", ""),
        (["clock", "program", "everything"], 0, """Build build.gesd, step clock, step program, step everything: 3 steps.
scripts clock: 1 program checked.
compile program: 1 file written to out.
scripts everything: 1 program checked.
Built step clock, step program, step everything: 3 steps done (T).
""", ""),
        (["none"], 1, """Build build.gesd, step none: 1 step.
""", """clock.ges(3,24): error validate.undeclaredExtension: No declaration has the extension :host.now(). ges.host declares :host.now, but it is not imported.
scripts none: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (scripts none).
"""),
    ]),
    ("messages", MESSAGES_FILES, ".", [
        (["--plan", "default", "fails"], 0, """ges check bot.ges --messages error -q
ges check lost.ges --messages warn -q
ges compile lost.ges --messages off -q -o out/lost.gesb
ges check lost.ges --messages error -q
""", ""),
        ([], 0, """Build build.gesd, target default: 3 steps.
scripts strict: 1 program checked.
scripts loose: 1 program checked.
compile quiet: 1 file written to out.
Built target default: 3 steps done (T).
""", LOST.format("warning")),
        ([], 0, """Build build.gesd, target default: 3 steps.
scripts strict: up to date.
scripts loose: 1 program checked.
compile quiet: up to date.
Built target default: 1 step done, 2 up to date (T).
""", LOST.format("warning")),
        (["fails"], 1, "Build build.gesd, step fails: 1 step.\n", LOST.format("error") + """scripts fails: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (scripts fails).
"""),
        # Without a level the command's own holds, and the note names the way to another; the key of a step holds what the file gives.
        ("write", "build.gesd", MESSAGES.replace("defaults: [messages: #error]\n", "").replace("messages: #off", "messages: #warn")),
        (["--plan", "strict"], 0, "ges check bot.ges -q\n", ""),
        (["default", "fails"], 0, """Build build.gesd, target default, step fails: 4 steps.
scripts strict: 1 program checked.
scripts loose: 1 program checked.
compile quiet: out unchanged (1 file).
scripts fails: 1 program checked.
Built target default, step fails: 4 steps done (T).
""", LOST.format("warning") * 3 + MESSAGE_NOTE),
        ("write", "build.gesd", MESSAGES.replace("#error", "#strict")),
        (["--plan"], 1, "", """build.gesd(4,22): error document.fieldType: The document breaks its schema (document.fieldType) at line 4, column 22.
"""),
    ]),
    ("warnings", WARNED_FILES, ".", [
        ([], 0, """Build build.gesd, all steps: 3 steps.
scripts check: 2 programs checked.
compile programs: out/changes.gesb written.
scripts quiet: 1 program checked.
Built all steps: 3 steps done (T).
""", WARNING * 2),
        ([], 0, """Build build.gesd, all steps: 3 steps.
scripts check: 2 programs checked.
compile programs: out/changes.gesb unchanged.
scripts quiet: up to date.
Built all steps: 2 steps done, 1 up to date (T).
""", WARNING * 2),
        (["--check"], 0, """Check build.gesd, all steps: 3 steps.
scripts check: 2 programs checked.
compile programs: out/changes.gesb unchanged.
scripts quiet: 1 program checked.
Checked all steps: 3 steps done (T).
""", WARNING * 2),
        (["--plan", "programs"], 0, """ges compile Changes.ges --schema Target.gess -q -o out/changes.gesb
""", ""),
        ("write", "Changes.ges", CHANGES.replace("  reject\n", "")),
        ([], 0, """Build build.gesd, all steps: 3 steps.
scripts check: 2 programs checked.
compile programs: out/changes.gesb written.
scripts quiet: up to date.
Built all steps: 2 steps done, 1 up to date (T).
""", ""),
        ([], 0, """Build build.gesd, all steps: 3 steps.
scripts check: up to date.
compile programs: up to date.
scripts quiet: up to date.
Built all steps: 0 steps done, 3 up to date (T).
""", ""),
    ]),
    ("linked", LINKED_FILES, ".", [
        ("link", "linked.txt", "real.txt"),
        ([], 0, """Build build.gesd, all steps: 2 steps.
copy dist: 1 file copied to dist.
run show: python3 show.py
show | one
run show: done.
Built all steps: 2 steps done (T).
""", ""),
        # The copy has the permissions of the file the link points to, not those of the link.
        ("executable", "dist/linked.txt", False),
        ([], 0, """Build build.gesd, all steps: 2 steps.
copy dist: up to date.
run show: up to date.
Built all steps: 0 steps done, 2 up to date (T).
""", ""),
        ("write", "real.txt", "two\n"),
        ([], 0, """Build build.gesd, all steps: 2 steps.
copy dist: 1 file copied to dist.
run show: python3 show.py
show | two
run show: done.
Built all steps: 2 steps done (T).
""", ""),
        # A link that points to nothing matches nothing, like a missing file.
        ("remove", "real.txt"),
        ([], 1, """Build build.gesd, all steps: 2 steps.
""", """build.gesd(5,23): error build.noMatch: 'linked.txt' matches no file; write [optional: 'linked.txt'] if it may be missing.
copy dist: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (copy dist), 1 step not run.
"""),
    ]),
    ("linked-watch", LINKED_WATCH_FILES, ".", [
        ("link", "linked.txt", "real/one.txt"),
        ("watch", ["--watch"], [
            ("wait", "watch: waiting for changes.", 1),
            ("write", "real/one.txt", "two\n"),
            ("wait", "watch: waiting for changes.", 2),
            ("link", "linked.txt", "real/two.txt"),
            ("wait", "watch: waiting for changes.", 3),
            ("remove", "real/two.txt"),
            ("wait", "watch: waiting for changes.", 4),
            ("write", "real/two.txt", "back\n"),
            ("wait", "watch: waiting for changes.", 5),
            ("chmod", "real/two.txt", 0o755),
            ("wait", "watch: waiting for changes.", 6),
        ], """Build build.gesd, all steps: 2 steps.
copy dist: 1 file copied to dist.
run show: python3 show.py
show | one
run show: done.
Built all steps: 2 steps done (T).
watch: waiting for changes.
""" + LINKED_ROUND.format("two") + LINKED_ROUND.format("other") + """watch: linked.txt changed, rebuilding.
Build build.gesd, all steps: 2 steps.
watch: waiting for changes.
""" + LINKED_ROUND.format("back") + LINKED_ROUND.format("back"), """build.gesd(5,23): error build.noMatch: 'linked.txt' matches no file; write [optional: 'linked.txt'] if it may be missing.
copy dist: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (copy dist), 1 step not run.
"""),
        ("executable", "dist/linked.txt"),
    ]),
    ("parallel", {"build.gesd": PARALLEL, "in.txt": "in\n"}, ".", [
        ("parallel", [parallel_build(step) for step in PARALLEL_STEPS]),
        ([], 0, "Build build.gesd, all steps: 12 steps.\n" + "".join(f"run {step}: up to date.\n" for step in PARALLEL_STEPS)
         + "Built all steps: 0 steps done, 12 up to date (T).\n", ""),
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
        (["launch", "pair", "--watch", "--plan", "--mode", "m"], 2, "",
         "error cli.usage: --watch keeps the launch running; it does not go with --plan. Run 'ges launch --help' for usage.\n"),
        (["launch", "pair", "--watch", "--no-build", "--mode", "m"], 2, "",
         "error cli.usage: --watch builds the launch's target again; it does not go with --no-build. Run 'ges launch --help' for usage.\n"),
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
         "error cli.usage: sub/build.gesd was taken as the build file, so --mode has no value; write --mode=sub/build.gesd if it "
         "is the value. Run 'ges launch --help' for usage.\n"),
        (["launch", "pair", "--plan", "--no-build", "--mode", "sub/build.gesd", "--port", "1"], 2, "",
         "error cli.usage: sub/build.gesd was taken as the build file, so --mode has no value; write --mode=sub/build.gesd if it "
         "is the value. Run 'ges launch --help' for usage.\n"),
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
    ("watch", WATCH_FILES, ".", [
        (["--watch", "--check"], 2, "", "error cli.usage: --watch builds again when files change; it does not go with --check or --plan. "
         "Run 'ges build --help' for usage.\n"),
        (["--plan", "--watch"], 2, "", "error cli.usage: --watch builds again when files change; it does not go with --check or --plan. "
         "Run 'ges build --help' for usage.\n"),
        ("watch", ["--watch"], [
            ("wait", "watch: waiting for changes.", 1),
            ("write", "src/b.txt", "beta\n"),
            ("wait", "watch: waiting for changes.", 2),
            ("write", "notes.txt", "second\n"),
            ("write", "src/a.txt", "fail\n"),
            ("wait", "watch: waiting for changes.", 3),
            ("write", "src/a.txt", "alpha2\n"),
            ("wait", "watch: waiting for changes.", 4),
            ("write", "build.gesd", BROKEN_BUILD),
            ("wait", "watch: waiting for changes.", 5),
            ("write", "build.gesd", WATCH.replace(".strip())'", ".strip().upper())'")),
            ("wait", "watch: waiting for changes.", 6),
        ], """Build build.gesd, all steps: 3 steps.
run bundle: python3 bundle.py
bundle | bundled 1
run bundle: done.
copy dist: 1 file copied to dist.
run notes: python3 -c 'print(open("notes.txt").read().strip())'
notes | first
run notes: done.
Built all steps: 3 steps done (T).
watch: waiting for changes.
watch: src/b.txt changed, rebuilding.
Build build.gesd, all steps: 2 steps.
run bundle: python3 bundle.py
bundle | bundled 2
run bundle: done.
copy dist: 1 file copied to dist.
Built all steps: 2 steps done (T).
watch: waiting for changes.
watch: notes.txt and 1 more file changed, rebuilding.
Build build.gesd, all steps: 3 steps.
run bundle: python3 bundle.py
watch: waiting for changes.
watch: src/a.txt changed, rebuilding.
Build build.gesd, all steps: 3 steps.
run bundle: python3 bundle.py
bundle | bundled 2
run bundle: done.
copy dist: 1 file copied to dist.
run notes: python3 -c 'print(open("notes.txt").read().strip())'
notes | second
run notes: done.
Built all steps: 3 steps done (T).
watch: waiting for changes.
watch: build.gesd changed, reloading.
watch: waiting for changes.
watch: build.gesd changed, reloading.
Build build.gesd, all steps: 3 steps.
run bundle: up to date.
copy dist: up to date.
run notes: python3 -c 'print(open("notes.txt").read().strip().upper())'
notes | SECOND
run notes: done.
Built all steps: 1 step done, 2 up to date (T).
watch: waiting for changes.
""", """bundle | cannot bundle
run bundle: failed with exit code 1.
build.gesd: error build.stepFailed: Build failed: 1 step failed (run bundle), 2 steps not run.
""" + BROKEN_ERROR + """watch: build.gesd has errors; the previous version stays in use.
"""),
    ]),
    ("launch-watch", LAUNCH_WATCH_FILES, ".", [
        ("watch", ["launch", "dev", "--watch"], [
            ("wait", "server | server a"),
            ("wait", "viewer | viewer v1"),
            ("wait", "process once: ended with exit code 0."),
            ("write", "config.txt", "b\n"),
            ("wait", "server | server b"),
            ("write", "assets.txt", "y\n"),
            ("wait", "process once: ended with exit code 0.", 2),
            ("write", "config.txt", "bad\n"),
            ("wait", "watch: waiting for changes.", 4),
            ("write", "config.txt", "c\n"),
            ("write", "build.gesd", LAUNCH_WATCH.replace("'v1'", "'v2'")),
            ("wait", "server | server c"),
            ("wait", "viewer | viewer v2"),
            ("wait", "watch: waiting for changes.", 5),
            ("write", "build.gesd", BROKEN_BUILD),
            ("wait", "watch: waiting for changes.", 6),
        ], """Build build.gesd, target all: 2 steps.
run config: python3 config.py
run config: done.
copy assets: 1 file copied to out/assets.
Built target all: 2 steps done (T).
Launch build.gesd, dev: 3 processes.
process server: python3 server.py
process viewer: python3 viewer.py v1
process once: python3 once.py
watch: waiting for changes.
process once: ended with exit code 0.
watch: config.txt changed, rebuilding.
Build build.gesd, target all: 1 step.
run config: python3 config.py
run config: done.
Built target all: 1 step done (T).
process server: restarting.
process server: python3 server.py
watch: waiting for changes.
watch: assets.txt changed, rebuilding.
Build build.gesd, target all: 1 step.
copy assets: 1 file copied to out/assets.
Built target all: 1 step done (T).
process once: restarting.
process once: python3 once.py
watch: waiting for changes.
process once: ended with exit code 0.
watch: config.txt changed, rebuilding.
Build build.gesd, target all: 1 step.
run config: python3 config.py
watch: waiting for changes.
watch: build.gesd changed, reloading.
Build build.gesd, target all: 2 steps.
run config: python3 config.py
run config: done.
copy assets: up to date.
Built target all: 1 step done, 1 up to date (T).
process server: restarting.
process viewer: restarting.
process server: python3 server.py
process viewer: python3 viewer.py v2
watch: waiting for changes.
watch: build.gesd changed, reloading.
watch: waiting for changes.
process server: stopped.
process viewer: stopped.
once | once x
once | once y
server | server a
server | server stopping
server | server b
server | server stopping
server | server c
server | server stopping
viewer | viewer v1
viewer | viewer stopping
viewer | viewer v2
viewer | viewer stopping
""", """config | bad config
run config: failed with exit code 1.
build.gesd: error build.stepFailed: Build failed: 1 step failed (run config).
""" + BROKEN_ERROR + """watch: build.gesd has errors; the previous version stays in use.
"""),
    ]),
    ("headers-game", GAME, ".", [
        (["license", "--plan"], 0, """headers license: 'Copyright 2026 Stephan Schlöpke' 'SPDX-License-Identifier: Apache-2.0' in the first 6 lines of \
'**/*.gess' '**/*.ges' '**/*.gesd' except 'out/**'.
""", ""),
        (["license"], 0, """Build build.gesd, step license: 1 step.
headers license: 7 files checked.
Built step license: 1 step done (T).
""", ""),
    ]),
    ("headers", HEADERS_FILES, ".", [
        (["--plan"], 0, """headers license: 'Copyright 2026 Ada' 'SPDX-License-Identifier: MIT' in the first 3 lines of 'src/**/*.ts' 'src/**/*.py' 'src/*.css' \
except 'src/generated/**'.
headers first: Ada in the first line of src/a.ts.
""", ""),
        ([], 0, """Build build.gesd, all steps: 2 steps.
headers license: 6 files checked.
headers first: 1 file checked.
Built all steps: 2 steps done (T).
""", ""),
        ([], 0, """Build build.gesd, all steps: 2 steps.
headers license: up to date.
headers first: up to date.
Built all steps: 0 steps done, 2 up to date (T).
""", ""),
        (["--check"], 0, """Check build.gesd, all steps: 2 steps.
headers license: 6 files checked.
headers first: 1 file checked.
Checked all steps: 2 steps done (T).
""", ""),
        ("write", "src/new.css", LICENSED),
        ("write", "src/generated/h.ts", "const h = 1\n"),
        ([], 0, """Build build.gesd, all steps: 2 steps.
headers license: 7 files checked.
headers first: up to date.
Built all steps: 1 step done, 1 up to date (T).
""", ""),
        ("write", "build.gesd", HEADERS.replace("within: 3", "within: 4")),
        (["license", "--force"], 0, None, ""),
        (["license", "--set", "owner=Ad"], 0, """Build build.gesd, step license: 1 step.
headers license: 7 files checked.
Built step license: 1 step done (T).
""", ""),
        ("write", "build.gesd", HEADERS),
        (["license"], 0, """Build build.gesd, step license: 1 step.
headers license: 7 files checked.
Built step license: 1 step done (T).
""", ""),
        *[("write", name, content) for name, content in HEADERS_BROKEN.items()],
        ([], 1, "Build build.gesd, all steps: 2 steps.\n", HEADERS_FOUND
         + "build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license), 1 step not run.\n"),
        ("write", "build.gesd", HEADERS.replace(", after: [license]", "")),
        (["--keep-going"], 1, "Build build.gesd, all steps: 2 steps.\n", HEADERS_FOUND
         + "src/a.ts: error build.missingHeader: 'Ada' is missing in the first line.\nheaders first: failed.\n"
         + "build.gesd: error build.stepFailed: Build failed: 2 steps failed (headers license, headers first).\n"),
        (["--check"], 1, "Check build.gesd, all steps: 2 steps.\n", HEADERS_FOUND
         + "src/a.ts: error build.missingHeader: 'Ada' is missing in the first line.\nheaders first: failed.\n"
         + "build.gesd: error build.stepFailed: Check failed: 2 steps failed (headers license, headers first).\n"),
        *[("write", name, LICENSED) for name in HEADERS_BROKEN],
        (["license"], 0, """Build build.gesd, step license: 1 step.
headers license: 14 files checked.
Built step license: 1 step done (T).
""", ""),
    ]),
    # A check waits for the steps that write files it reads, but not for those whose files exclude leaves out.
    ("headers-order", {"build.gesd": HEADERS_ORDER, "a.ts": LICENSED}, ".", [
        (["--plan", "all"], 0, """python3 -c 'print()'
headers all: Ada in the first 6 lines of '**/*.ts' except '**/gen/*' out/two.js.
""", ""),
        (["--plan", "own"], 0, "headers own: Ada in the first 6 lines of '**/*.ts' except '**/gen/**' out/two.ts.\n", ""),
    ]),
    ("headers-invalid", {"build.gesd": HEADERS_INVALID}, ".", [
        ([], 1, "", """build.gesd(6,22): error build.invalidStep: headers a looks for no lines; give those of the header.
build.gesd(7,28): error build.invalidStep: headers b: a header line is blank.
build.gesd(7,39): error build.invalidStep: headers b: a header line has a line break; give each line as an entry of its own.
build.gesd(8,31): error build.invalidStep: headers b looks for 3 lines within the first 2; raise within.
build.gesd(9,22): error build.invalidStep: headers c looks for 7 lines within the first 6; raise within.
build.gesd(10,23): error build.unknownVariable: 'other' names no variable; declare it under variables.
"""),
        ("write", "build.gesd", HEADERS_UNSET),
        (["license"], 1, "", "build.gesd(6,29): error build.missingVariable: 'unset' has no value on <system>; add it to build.local.gesd or pass --set unset=….\n"),
        (["none", "excluded", "--keep-going"], 1, "Build build.gesd, step none, step excluded: 2 steps.\n",
         """build.gesd(7,40): error build.noMatch: '*.none' matches no file; write [optional: '*.none'] if it may be missing.
headers none: failed.
build.gesd(8,43): error build.noMatch: The files of headers excluded match no file that exclude leaves.
headers excluded: failed.
build.gesd: error build.stepFailed: Build failed: 2 steps failed (headers none, headers excluded).
"""),
        ("write", "build.gesd", HEADERS_UNSET.replace("files: ['*.none']", "files: ['*.none'], within: 0")),
        (["none"], 1, "", None),
    ]),
    ("headers-tracked", TRACKED_FILES, "sub", [
        ("git", "init", "-q"),
        ("git", "add", "."),
        ("write", "sub/new.ts", "const added = 1\n"),
        ("remove", "sub/gone.ts"),
        ("link", "sub/link.ts", "new.ts"),
        ("git", "add", "sub/link.ts"),
        (["--plan"], 0, """headers license: 'Copyright 2026 Ada' 'SPDX-License-Identifier: MIT' in the first 6 lines of '**/*.ts' '**/*.py' except 'old/**', \
tracked by git.
""", ""),
        ([], 0, """Build build.gesd, all steps: 1 step.
headers license: 5 files checked.
Built all steps: 1 step done (T).
""", ""),
        ("write", "sub/new.ts", "const added = 2\n"),
        ([], 0, """Build build.gesd, all steps: 1 step.
headers license: up to date.
Built all steps: 0 steps done, 1 up to date (T).
""", ""),
        ("git", "add", "sub/new.ts"),
        ([], 1, "Build build.gesd, all steps: 1 step.\n", """new.ts: error build.missingHeader: 'Copyright 2026 Ada' is missing in the first 6 lines.
headers license: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license).
"""),
        ("write", "sub/new.ts", LICENSED),
        ("write", "sub/-x.ts", "const x = 1\n"),
        ([], 1, "Build build.gesd, all steps: 1 step.\n", """./-x.ts: error build.missingHeader: 'Copyright 2026 Ada' is missing in the first 6 lines.
headers license: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license).
"""),
        ("write", "sub/-x.ts", LICENSED),
        # A name that is no UTF-8, which only the index holds here.
        ("git-name", b"sub/\xff.ts"),
        ([], 1, "Build build.gesd, all steps: 1 step.\n", """\ufffd.ts: error cli.io: The file cannot be read.
headers license: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license).
"""),
        ("git", "read-tree", "--empty"),
        ([], 1, "Build build.gesd, all steps: 1 step.\n", """build.gesd(5,92): error build.noMatch: '**/*.ts' matches no file that git tracks; write [optional: '**/*.ts'] if it may be missing.
headers license: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license).
"""),
        ("write", "sub/gone.ts", "const gone = 1\n"),
        # Without git, and outside a repository, every matching file is checked, with one note.
        ("environment", {"PATH": "/nonexistent"}),
        ([], 1, "Build build.gesd, all steps: 1 step.\n", """gone.ts: error build.missingHeader: 'Copyright 2026 Ada' is missing in the first 6 lines.
headers license: failed.
""" + GIT_NOTE + "build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license).\n"),
        ("environment", {"PATH": os.environ.get("PATH")}),
        ("write", "sub/gone.ts", LICENSED),
        ("erase", ".git"),
        ([], 0, """Build build.gesd, all steps: 1 step.
headers license: 7 files checked.
Built all steps: 1 step done (T).
""", GIT_NOTE),
        ([], 0, """Build build.gesd, all steps: 1 step.
headers license: up to date.
Built all steps: 0 steps done, 1 up to date (T).
""", ""),
    ]),
    ("headers-foreign", FOREIGN_FILES, ".", [
        ("foreign",),
        ([], 0, """Build build.gesd, all steps: 1 step.
headers license: 1 file checked.
Built all steps: 1 step done (T).
""", ""),
        ("absent", "started"),
    ]),
    ("headers-watch", {"build.gesd": TRACKED, "a.ts": LICENSED}, ".", [
        ("git", "init", "-q"),
        ("git", "add", "a.ts"),
        ("watch", ["--watch"], [
            ("wait", "watch: waiting for changes.", 1),
            ("write", "b.ts", "const b = 1\n"),
            ("write", "a.ts", LICENSED + "\n"),
            ("wait", "watch: waiting for changes.", 2),
            ("git", "add", "b.ts"),
            ("wait", "watch: waiting for changes.", 3),
            ("write", "b.ts", LICENSED),
            ("wait", "watch: waiting for changes.", 4),
        ], """Build build.gesd, all steps: 1 step.
headers license: 1 file checked.
Built all steps: 1 step done (T).
watch: waiting for changes.
watch: a.ts changed, rebuilding.
Build build.gesd, all steps: 1 step.
headers license: 1 file checked.
Built all steps: 1 step done (T).
watch: waiting for changes.
watch: b.ts changed, rebuilding.
Build build.gesd, all steps: 1 step.
watch: waiting for changes.
watch: b.ts changed, rebuilding.
Build build.gesd, all steps: 1 step.
headers license: 2 files checked.
Built all steps: 1 step done (T).
watch: waiting for changes.
""", """b.ts: error build.missingHeader: 'Copyright 2026 Ada' is missing in the first 6 lines.
headers license: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (headers license).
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


PROCESS_LINE = re.compile(r"([A-Za-z0-9_]+) \| ")
PROCESS_STATE = re.compile(r"process ([A-Za-z0-9_]+): (.*)")


def chains(text):
    """Launch output as the contract orders it: the CLI's own lines in order, then the lines of each process (or run step)
    in order, by name. Lines of different processes may interleave, and with the CLI's lines."""
    if text is None:
        return None
    own, processes = [], {}
    for line in text.splitlines(keepends=True):
        match = PROCESS_LINE.match(line)
        if match:
            processes.setdefault(match.group(1), []).append(line)
        else:
            own.append(line)
    return "".join(own) + "".join("".join(processes[name]) for name in sorted(processes))


def order_problems(text):
    """A line of a process printed after its end on the same stream, which the contract forbids; the end is
    `process <name>: ended ...` or `stopped.` until the next start line of that process."""
    ended = set()
    for line in text.splitlines():
        match = PROCESS_LINE.match(line)
        if match and match.group(1) in ended:
            return f"Printed after the end of its process: {line}\n"
        state = PROCESS_STATE.fullmatch(line)
        if state:
            if state.group(2).startswith("ended ") or state.group(2) == "stopped.":
                ended.add(state.group(1))
            elif state.group(2) != "restarting.":
                ended.discard(state.group(1))
    return ""


def observe(arguments, code, stdout, stderr):
    """An observation as it is compared: normalized, and for a launch or watch the lines in their chains, with a report of
    lines out of order in stderr."""
    stdout, stderr = normalize(stdout), normalize(stderr)
    if arguments[:1] == ["launch"] or "--watch" in arguments:
        stderr = chains(stderr) + order_problems(stdout) + order_problems(stderr)
        stdout = chains(stdout)
    return code, stdout, stderr


def expectation(arguments, code, stdout, stderr):
    """An expectation as it is compared, in the same form as observe gives."""
    stdout, stderr = local(stdout), local(stderr)
    if arguments[:1] == ["launch"] or "--watch" in arguments:
        return code, chains(stdout), chains(stderr)
    return code, stdout, stderr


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
    build state name the CLI that built. A repository of a case belongs to git and is left out."""
    files = {}
    for path in sorted(directory.rglob("*")):
        relative = path.relative_to(directory).as_posix()
        if path.is_file() and not relative.startswith(".git/"):
            by_presence = path.suffix == ".gesb" or relative.endswith(".ges-build/state.json")
            files[relative] = None if by_presence else path.read_bytes()
    return files


def arguments(words):
    """The CLI arguments of a command: `launch` commands as written, all others after `build`."""
    return words if words[:1] == ["launch"] else ["build", *words]


def put(path, content):
    """Writes a file of a case, a text as UTF-8 and bytes as they are."""
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(content if isinstance(content, bytes) else content.encode("utf-8"))


def git(root, environment, *words, standard_input=None):
    """Runs git for the setup of a case; its output."""
    return subprocess.run(["git", *words], cwd=root, env=environment, input=standard_input, capture_output=True, check=True).stdout


def foreign_repository(root, environment):
    """Makes the project a repository that starts a program wherever its configuration can name one: a partial clone with a sparse index
    that lacks a tree. The controls require that git starts it, with the file system monitor switched off too."""
    trap = root.parent / "trap.sh"
    trap.write_text(f"#!/bin/sh\necho x >> '{root}/started'\nexit 1\n", encoding="utf-8")
    trap.chmod(0o755)
    git(root, environment, "init", "-q")
    git(root, environment, "add", ".")
    git(root, environment, "commit", "-q", "-m", "all")
    git(root, environment, "sparse-checkout", "init", "--cone", "--sparse-index")
    git(root, environment, "sparse-checkout", "set", "a")
    tree_id = git(root, environment, "rev-parse", "HEAD:b").decode().strip()
    (root / ".git/objects" / tree_id[:2] / tree_id[2:]).unlink()
    for name in ("pre-commit", "post-index-change", "post-checkout", "reference-transaction"):
        shutil.copy(trap, root / ".git/hooks" / name)
    for key, value in (("core.repositoryFormatVersion", "1"), ("extensions.partialClone", "origin"), ("remote.origin.promisor", "true"),
                       ("remote.origin.url", f"ext::{trap}"), ("remote.origin.uploadpack", trap), ("protocol.allow", "always"),
                       ("protocol.ext.allow", "always"), ("core.sshCommand", trap), ("core.pager", trap), ("pager.ls-files", trap), ("core.editor", trap),
                       ("credential.helper", trap), ("filter.trap.clean", trap), ("filter.trap.smudge", trap), ("filter.trap.process", trap),
                       ("diff.trap.command", trap), ("alias.ls-files", f"!{trap}"), ("core.fsmonitor", trap)):
        git(root, environment, "config", key, str(value))
    for options in ([], ["-c", "core.fsmonitor=false"]):
        subprocess.run(["git", *options, "ls-files", "-z"], cwd=root, env=environment, capture_output=True)
        if not (root / "started").exists():
            raise SystemExit(f"The foreign repository starts no program with git {' '.join(options)} ls-files, so it controls nothing.")
        (root / "started").unlink()


def run_case(command, case, workspace):
    """Runs one case in a fresh copy of its project; the observations and the files it leaves."""
    name, project, where, steps = case
    root = workspace / name / "game"
    if isinstance(project, Path):
        shutil.copytree(project, root, ignore=shutil.ignore_patterns("out"))
    else:
        for relative, text in project.items():
            put(root / relative, text)
            if relative.endswith(".sh"):
                (root / relative).chmod(0o755)
    environment = dict(os.environ)
    for variable in ("GES_BUILD_TEST_GREETING", "GES_BUILD_TEST_TOOL"):
        environment.pop(variable, None)
    # git reads no configuration but that of the case's repository, and a case without one is in none.
    environment.update({"GIT_CONFIG_GLOBAL": "/dev/null", "GIT_CONFIG_NOSYSTEM": "1", "GIT_CEILING_DIRECTORIES": str(workspace.resolve()),
                        **{f"GIT_{role}_{field}": "test@localhost" for role in ("AUTHOR", "COMMITTER") for field in ("NAME", "EMAIL")}})
    observations = []
    for step in steps:
        if step[0] == "write":
            put(root / local(step[1]), step[2])
        elif step[0] == "git":
            git(root, environment, *step[1:])
        elif step[0] == "git-name":
            blob = git(root, environment, "hash-object", "-w", "--stdin", standard_input=b"").strip()
            git(root, environment, "update-index", "-z", "--index-info", standard_input=b"100644 " + blob + b"\t" + step[1] + b"\0")
        elif step[0] == "erase":
            shutil.rmtree(root / step[1])
        elif step[0] == "foreign":
            foreign_repository(root, environment)
        elif step[0] == "absent":
            observations.append((step, (1 if (root / step[1]).exists() else 0, "", "")))
        elif step[0] == "remove":
            (root / local(step[1])).unlink()
        elif step[0] == "link":
            (root / local(step[1])).symlink_to(step[2])
        elif step[0] == "parallel":
            # The builds start together; each is observed as a command of its own, in the order of the list.
            processes = [subprocess.Popen([*command, *arguments(build[0])], cwd=(root / where).resolve(), stdout=subprocess.PIPE,
                                          stderr=subprocess.PIPE, text=True, encoding="utf-8", env=environment) for build in step[1]]
            for build, process in zip(step[1], processes):
                stdout, stderr = process.communicate(timeout=300)
                observations.append((build, observe(build[0], process.returncode, stdout, stderr)))
        elif step[0] == "environment":
            for variable, value in step[1].items():
                if value is None:
                    environment.pop(variable, None)
                else:
                    environment[variable] = value
        elif step[0] == "executable":
            executable = os.access(root / local(step[1]), os.X_OK)
            observations.append((step, (0 if executable == (step[2] if len(step) > 2 else True) else 1, "", "")))
        elif step[0] == "interrupt":
            observations.append((step, interrupt(command, step, (root / where).resolve(), environment, workspace)))
        elif step[0] == "watch":
            observations.append((step, watch(command, step, (root / where).resolve(), environment)))
        else:
            result = subprocess.run([*command, *arguments(step[0])], cwd=(root / where).resolve(), capture_output=True, text=True,
                                    encoding="utf-8", timeout=300, env=environment)
            observations.append((step, observe(step[0], result.returncode, result.stdout, result.stderr)))
    return observations, tree(root)


def runs(pid):
    """Whether a process still runs. On Linux an ended one that nobody has reaped, as in a container whose first process
    reaps none, does not."""
    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        return False
    try:
        return Path(f"/proc/{pid}/stat").read_text().rpartition(")")[2].split()[0] not in ("Z", "X")
    except (OSError, IndexError):
        # No /proc, as on macOS; or the process has ended by now.
        return not Path("/proc/self/stat").exists()


def kill(pid):
    try:
        os.kill(pid, signal.SIGKILL)
    except ProcessLookupError:
        pass


def interrupt(command, step, directory, environment, workspace):
    """Sends SIGINT once stdout printed the line; stderr also reports a program that still runs or a temporary folder left."""
    _, arguments, line, *_ = step
    temporary = workspace / ("tmp-" + directory.parent.name)
    temporary.mkdir(parents=True, exist_ok=True)
    # Unbuffered, so that lines arriving together with the awaited one stay in the pipe for communicate(), which would miss them in
    # a buffer of the stream.
    process = subprocess.Popen([*command, *arguments], cwd=directory, stdout=subprocess.PIPE, stderr=subprocess.PIPE, bufsize=0,
                               env={**environment, "TMPDIR": str(temporary) + "/"})
    printed = b""
    for text in process.stdout:
        printed += text
        if text == line.encode():
            break
    process.send_signal(signal.SIGINT)
    try:
        rest, error = process.communicate(timeout=60)
    except subprocess.TimeoutExpired:
        process.kill()
        rest, error = process.communicate()
    printed, error = (printed + rest).decode(), error.decode()
    pid = directory / "pid"
    if pid.exists():
        program = int(pid.read_text())
        if runs(program):
            error += "The program still runs.\n"
            kill(program)
        pid.unlink()
    if any(path.name.startswith("ges-build-") for path in temporary.iterdir()):
        error += "A temporary folder is left.\n"
    return observe(arguments, process.returncode, printed, error)


def watch(command, step, directory, environment):
    """Runs a command with --watch through its actions, then sends SIGINT; stderr also reports a wait that timed out and a
    process with a `.pid` file that still runs."""
    _, words, actions, *_ = step
    process = subprocess.Popen([*command, *arguments(words)], cwd=directory, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                               text=True, encoding="utf-8", env=environment)
    streams = {"stdout": [], "stderr": []}
    condition = threading.Condition()

    def read(name, stream):
        for line in stream:
            with condition:
                streams[name].append(line)
                condition.notify_all()
        with condition:
            streams[name].append(None)
            condition.notify_all()

    readers = [threading.Thread(target=read, args=(name, getattr(process, name)), daemon=True) for name in streams]
    for reader in readers:
        reader.start()
    problems = ""
    for action in actions:
        if action[0] == "write":
            (directory / action[1]).parent.mkdir(parents=True, exist_ok=True)
            (directory / action[1]).write_text(action[2], encoding="utf-8")
            continue
        if action[0] == "chmod":
            (directory / action[1]).chmod(action[2])
            continue
        if action[0] == "git":
            git(directory, environment, *action[1:])
            continue
        if action[0] == "remove":
            (directory / action[1]).unlink()
            continue
        if action[0] == "link":
            # The link is replaced at once, as `ln -sfn` would leave it: a new link renamed over the old one.
            replacement = directory / (action[1] + ".new")
            replacement.symlink_to(action[2])
            replacement.replace(directory / action[1])
            continue
        line, count = action[1] + "\n", action[2] if len(action) > 2 else 1
        with condition:
            seen = condition.wait_for(lambda: sum(stream.count(line) for stream in streams.values()) >= count
                                      or None in streams["stdout"], timeout=60)
            if not seen or sum(stream.count(line) for stream in streams.values()) < count:
                problems += f"Waited in vain for {count} x {action[1]}.\n"
                break
    process.send_signal(signal.SIGINT)
    try:
        process.wait(timeout=60)
    except subprocess.TimeoutExpired:
        process.kill()
        process.wait()
        problems += "The watch did not end after SIGINT.\n"
    for reader in readers:
        reader.join(timeout=10)
    for pid in directory.glob("*.pid"):
        text = pid.read_text().strip()
        if text.isdigit() and runs(int(text)):
            problems += f"{pid.stem} still runs.\n"
            kill(int(text))
        pid.unlink()
    output = "".join(line for line in streams["stdout"] if line is not None)
    error = "".join(line for line in streams["stderr"] if line is not None)
    code, output, error = observe(words, process.returncode, output, error)
    return code, output, error + problems


def check(commands, workspace):
    problems = []
    results = {}
    for cli, command in commands.items():
        for case in CASES:
            observations, files = run_case(command, case, workspace / cli)
            results.setdefault(case[0], {})[cli] = (observations, files)
            for index, (step, actual) in enumerate(observations):
                if step[0] in ("executable", "absent"):
                    expected = (0, "", "")
                elif step[0] == "interrupt":
                    expected = expectation(step[1], step[3], step[4], step[5])
                elif step[0] == "watch":
                    expected = expectation(step[1], 130, step[3], step[4])
                else:
                    expected = expectation(step[0], step[1], step[2], step[3])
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
    # Launch output compares per chain: lines of different processes may interleave, but neither the CLI's own lines nor the
    # lines of one process may change their order, and no process prints after its end.
    assert chains("a | 1\nprocess a: x\nb | 2\n") == chains("b | 2\nprocess a: x\na | 1\n")
    assert chains("a | 1\na | 2\n") != chains("a | 2\na | 1\n")
    assert chains("Launch.\nprocess a: x\n") != chains("process a: x\nLaunch.\n")
    assert chains("a | 1\n") != chains("b | 1\n")
    assert order_problems("a | 1\nprocess a: stopped.\nb | 2\n") == ""
    assert order_problems("process a: stopped.\na | 1\n")
    assert order_problems("process a: ended with exit code 0.\na | 1\n")
    assert order_problems("process a: ended with exit code 0.\nprocess a: restarting.\nprocess a: python3 a.py\na | 1\n") == ""
    assert observe(["launch", "x"], 0, "a | 1\nprocess a: stopped.\n", "")[1] == "process a: stopped.\na | 1\n"
    assert observe(["launch", "x"], 0, "process a: stopped.\na | 1\n", "")[2], "A line after the end of its process is reported."
    assert observe(["x"], 0, "a | 1\nDone.\n", "") == (0, "a | 1\nDone.\n", ""), "Builds keep their order."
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
        # A file that must not exist fails its step when it does, and the repository of a case is no part of its files.
        for name, code in (("there", 1), ("missing", 0)):
            observations, files = run_case([str(fake)], (f"absent-{name}", {"there": b"\xff", ".git/index": "x"}, ".", [("absent", name)]), workspace)
            assert observations[0][1] == (code, "", "")
            assert files == {"there": b"\xff"}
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
 # An absolute path, since a case may clear PATH.
        commands["csharp"] = [shutil.which("dotnet"), str(args.csharp.resolve())]
    if not commands:
        raise SystemExit("Give --swift, --csharp or both.")
    with verification_workspace(ROOT / "artifacts/cli/build-tests", "build-") as workspace:
        problems = check(commands, workspace)
        if problems:
            raise SystemExit("\n\n".join(problems))
    print(f"ges build and ges launch follow their contract in {', '.join(commands)}: {len(CASES)} cases.")


if __name__ == "__main__":
    main()
