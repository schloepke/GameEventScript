#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Check `ges build` of the CLIs against the shared expectations of specs/Build.md.

Each case copies a project into a disposable workspace below artifacts/cli/build-tests, runs a sequence of `build`
commands (with file edits between them) and compares every command's stdout, stderr and exit code with the expected
text: durations read `(T)` and `dotnet ges` reads `ges`, nothing else is normalized. With both CLIs, the files each
case leaves must also be equal, except the compiled Programs, whose BuildMetadata names the producing CLI.
`--self-test` qualifies the comparison with negative controls and runs no CLI.

Usage: test-cli-build.py [--swift <ges>] [--csharp <dotnet-ges.dll>] [--self-test]
"""
import argparse
from pathlib import Path
import re
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "scripts"))
from verification_workspace import verification_workspace  # noqa: E402

GAME = ROOT / "implementation/schemas/build/fixtures/projects/game"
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

UNSUPPORTED = HEADER + """:Schema(:GesBuild)
steps: [
  scripts #bots, files: ['bot.ges']
  run #bundle, program: 'npm', arguments: ['run', 'build'], after: [bots]
]
"""

GAME_PLAN = """ges schema check schemas/World.gess schemas/Crew.gess -q
ges schema generate schemas/World.gess --wire world --param worldWidth=500m --language csharp --namespace Game.Wire --values --message-suffix Message --schemas Schemas -d out/Wire --split file
ges schema generate schemas/World.gess --model view --language csharp --namespace Game.Model --message-suffix Message --use-schemas Game.Wire.Schemas -d out/Model --split file
ges schema generate schemas/World.gess --root Pose --param worldWidth=500m --language typescript --message-suffix Message -o out/client/Pose.ts
ges schema layout schemas/World.gess --model view -o out/types.json
ges schema hash schemas/World.gess --root Pose --param worldWidth=500m > out/pose.hash
ges document check data/crew.gesd data/status.gesd --schema schemas/World.gess --schema schemas/Crew.gess -q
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
ges document check 'doctrine/Content/**/*.gesd' 'doctrine/Games/**/*.gesd' 'doctrine/Bots/**/*.gesd' --schema 'doctrine/Contract/Schemas/*.gess' --schema 'doctrine/Contract/Schemas/Core/*.gess' --schema 'doctrine/Contract/Schemas/Modules/*.gess' -q
ges check 'doctrine/Bots/**/*.ges' --schema 'doctrine/Contract/Schemas/*.gess' --schema 'doctrine/Contract/Schemas/Core/*.gess' --schema 'doctrine/Contract/Schemas/Modules/*.gess' -q
ges check 'doctrine/Games/**/*.ges' --schema 'doctrine/Contract/Schemas/*.gess' --schema 'doctrine/Contract/Schemas/Core/*.gess' --schema 'doctrine/Contract/Schemas/Modules/*.gess' -q
"""

PROTOTYPE_PLAN = """ges schema generate prototype/schemas/Account.gess prototype/schemas/Workflow.gess prototype/schemas/Server.gess --root Account --language swift --namespace Wire --values --models Model --schemas Schemas -o prototype/server/Sources/AccountServer/Generated/Wire.swift
ges schema generate prototype/schemas/Account.gess prototype/schemas/Workflow.gess prototype/schemas/Server.gess --model view --language swift --namespace Model --values --stores --use-schemas Wire.Schemas -o prototype/server/Sources/AccountServer/Generated/ViewModel.swift
ges schema generate prototype/schemas/Account.gess prototype/schemas/Workflow.gess prototype/schemas/Server.gess --model server --language swift --namespace ServerModel --values --stores --use-models view=Model --use-schemas Wire.Schemas -o prototype/server/Sources/AccountServer/Generated/ServerModel.swift
ges schema generate prototype/schemas/Account.gess prototype/schemas/Workflow.gess --root Account --language typescript -o prototype/client/src/generated/Account.ts
ges schema layout prototype/schemas/Account.gess prototype/schemas/Workflow.gess ui-view.gess ui-theme.gess ui-keys.gess prototype/schemas/Display.gess prototype/schemas/Strings.gess --model view -o prototype/ui/export/types.json
ges store export 'prototype/ui/views/*.gesd' prototype/ui/themes.gesd prototype/ui/strings.gesd prototype/ui/keys.gesd --schema prototype/schemas/Account.gess --schema prototype/schemas/Workflow.gess --schema ui-view.gess --schema ui-theme.gess --schema ui-keys.gess --schema prototype/schemas/Display.gess --schema prototype/schemas/Strings.gess -o prototype/ui/export/ui.json
ges document check prototype/server/workflows.gesd --schema prototype/schemas/Account.gess --schema prototype/schemas/Workflow.gess --schema prototype/schemas/Server.gess -q
"""

# Each case: a name, the project (a fixture directory or files), the directory the commands run in, and its commands:
# (arguments, exit code, stdout, stderr), or ("write", path, text) / ("remove", path) to change the project in between.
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
        (["dist"], 0, """Build build.gesd, target dist: 10 steps.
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
schemas check: 2 schemas checked.
""", """data/status.gesd(5,8): error document.outOfRange: The document breaks its schema (document.outOfRange) at line 5, column 8.
documents data: failed.
build.gesd: error build.stepFailed: Build failed: 1 step failed (documents data), 2 steps not run.
"""),
        (["verify", "programs", "--keep-going"], 1, """Build build.gesd, target verify, step programs: 4 steps.
schemas check: 2 schemas checked.
scripts bots: 2 programs checked.
compile programs: out/programs unchanged (2 files).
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
    ("unsupported", {"build.gesd": UNSUPPORTED, "bot.ges": BOT}, ".", [
        ([], 1, "", "build.gesd(6,3): error build.unsupported: run bundle: run steps are not supported yet; this version runs the CLI's own steps only.\n"),
        (["bots"], 0, """Build build.gesd, step bots: 1 step.
scripts bots: 1 program checked.
Built step bots: 1 step done (T).
""", ""),
    ]),
    ("doctrine", {"doctrine/build.gesd": (FIXTURES / "doctrine-build.gesd").read_text(encoding="utf-8"),
                  "prototype/build.gesd": (FIXTURES / "prototype-build.gesd").read_text(encoding="utf-8")}, ".", [
        (["doctrine/build.gesd", "--plan", "contract", "check"], 0, DOCTRINE_PLAN, ""),
        (["prototype/build.gesd", "--plan", "client", "server", "serverData"], 0, PROTOTYPE_PLAN, ""),
    ]),
    ("document", {"build.gesd": HEADER + ":Schema(:GesBuild)\nsteps: [x]\n"}, ".", [
        ([], 1, "", "build.gesd(4,9): error document.unknownName: The document breaks its schema (document.unknownName) at line 4, column 9: "
         ":GesBuild_Generate has no block 'x'.\n"),
    ]),
]

DURATION = re.compile(r"\(\d+\.\d s\)")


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
    """The files below a directory by relative path, compiled Programs only by presence."""
    files = {}
    for path in sorted(directory.rglob("*")):
        if path.is_file():
            relative = path.relative_to(directory).as_posix()
            files[relative] = None if path.suffix == ".gesb" else path.read_bytes()
    return files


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
    observations = []
    for step in steps:
        if step[0] == "write":
            (root / step[1]).parent.mkdir(parents=True, exist_ok=True)
            (root / step[1]).write_text(step[2], encoding="utf-8")
        elif step[0] == "remove":
            (root / step[1]).unlink()
        else:
            result = subprocess.run([*command, "build", *step[0]], cwd=(root / where).resolve(), capture_output=True, text=True,
                                    encoding="utf-8", timeout=300)
            observations.append((step, (result.returncode, normalize(result.stdout), normalize(result.stderr))))
    return observations, tree(root)


def check(commands, workspace):
    problems = []
    results = {}
    for cli, command in commands.items():
        for case in CASES:
            observations, files = run_case(command, case, workspace / cli)
            results.setdefault(case[0], {})[cli] = (observations, files)
            for index, (step, actual) in enumerate(observations):
                problems += compare(f"{cli} {case[0]}", index, step[0], step[1:], actual)
    if len(commands) == 2:
        for name, by_cli in results.items():
            (swift_observations, swift_files), (csharp_observations, csharp_files) = by_cli["swift"], by_cli["csharp"]
            for index, ((step, swift), (_, csharp)) in enumerate(zip(swift_observations, csharp_observations)):
                problems += compare(f"swift/csharp {name}", index, step[0], csharp, swift)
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
    print(f"ges build follows its contract in {', '.join(commands)}: {len(CASES)} cases.")


if __name__ == "__main__":
    main()
