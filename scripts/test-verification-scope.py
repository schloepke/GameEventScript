#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Controls for the path map of scripts/verification_scope.py and the selection of `scripts/verify.sh fast`.

Coverage: every tracked file matches an explicit rule (an unknown path selects everything); every check the map names
is a fast check of verify.sh and every fast check is reachable; the declared module dependencies contain those of the
Swift package manifests and the C# project references, and every package and project belongs to a module. Explicit
cases pin the selection of typical changes, among them a Network-only change.
"""

import importlib.util
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest

sys.dont_write_bytecode = True

ROOT = Path(__file__).resolve().parents[1]
VERIFY = ROOT / "scripts/verify.sh"
spec = importlib.util.spec_from_file_location("verification_scope", ROOT / "scripts/verification_scope.py")
scope = importlib.util.module_from_spec(spec)
spec.loader.exec_module(scope)

SWIFT_DEBUG = {f"Swift Debug {package}" for package in scope.SWIFT_DEBUG_PACKAGES}
CSHARP = set(scope.CSHARP)
CSHARP_DEBUG = set(scope.CSHARP_DEBUG)
CSHARP_CORPUS = set(scope.CSHARP_CORPUS)
SWIFT_CORPUS = set(scope.SWIFT_CORPUS)
TYPESCRIPT = set(scope.TYPESCRIPT)


def fast_plan(changed=None, *arguments):
    """{name: state} of `verify.sh --list fast`, with GES_VERIFY_CHANGED_FILES set to `changed` if given."""
    environment = dict(os.environ)
    environment.pop("GES_VERIFY_CHANGED_FILES", None)
    if changed is not None:
        environment["GES_VERIFY_CHANGED_FILES"] = "\n".join(changed)
    completed = subprocess.run(["bash", str(VERIFY), "--list", *arguments, "fast"], cwd=ROOT, check=True,
                               capture_output=True, text=True, env=environment)
    plan = {}
    for line in completed.stdout.splitlines():
        state, name = line.split("\t")[:2]
        plan[name] = state
    return plan, completed.stderr


def selected(*paths):
    checks, _ = scope.select(list(paths))
    return checks


def tracked_files():
    output = subprocess.check_output(["git", "ls-files", "-z"], cwd=ROOT)
    return [path for path in output.decode("utf-8", errors="surrogateescape").split("\0") if path]


class Coverage(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        plan, _ = fast_plan(None, "--all")
        cls.fast = {name for name, state in plan.items() if state == "run"}

    def test_every_tracked_file_matches_an_explicit_rule(self):
        unmatched = [path for path in tracked_files() if scope.rule_for(path) is scope.DEFAULT]
        self.assertEqual([], unmatched)

    def test_unknown_and_shared_inputs_select_everything(self):
        for path in ("new-directory/input", "specs/Language.md", "conformance/suites/runtime/new.md",
                     "conformance/runner/main.py", "scripts/verify.sh", "scripts/verification_scope.py",
                     ".github/workflows/swift-ci.yml", "Package.swift", "GameEventScript.sln", "global.json",
                     "examples/cli-example/example.ges", "implementation/new-port/source.kt"):
            with self.subTest(path=path):
                self.assertEqual(scope.EVERYTHING, selected(path))
                self.assertEqual(scope.EVERYTHING, selected("docs/README.md", path))
                self.assertTrue(scope.requires_swift([path]))
        self.assertEqual(scope.EVERYTHING, selected())

    def test_the_map_names_exactly_the_fast_checks(self):
        names = set(scope.named_checks())
        self.assertEqual(set(), names - self.fast, "the map names checks verify.sh fast does not plan")
        self.assertEqual(set(), self.fast - names, "fast checks no rule selects")
        self.assertEqual(SWIFT_DEBUG, {name for name in self.fast if name.startswith("Swift Debug ")})

    def test_module_dependencies_contain_the_package_and_project_references(self):
        modules = {(module.port, module.name): module for module in scope.MODULES}
        swift = ROOT / "implementation/swift"
        for manifest in sorted(swift.glob("GameEventScript*/Package.swift")):
            name = manifest.parent.name.removeprefix("GameEventScript")
            with self.subTest(package=manifest.parent.name):
                self.assertIn(("swift", name), modules)
                references = set(re.findall(r'\.package\(path: "\.\./GameEventScript(\w+)"\)', manifest.read_text()))
                self.assertLessEqual(references, set(modules["swift", name].dependencies))
        csharp = ROOT / "implementation/csharp"
        prefixes = sorted((module.prefix, module) for module in scope.MODULES if module.port == "csharp")

        def owner(path):
            relative = path.relative_to(ROOT).as_posix()
            matching = [module for prefix, module in prefixes if relative.startswith(prefix)]
            return max(matching, key=lambda module: len(module.prefix)) if matching else None

        for project in sorted(csharp.glob("GameEventScript.*/*/*.csproj")):
            if project.parent.name == "tests":
                continue  # test projects build into the one solution-wide C# test check
            module = owner(project)
            with self.subTest(project=project.name):
                self.assertIsNotNone(module)
                references = {owner((project.parent / reference).resolve()).name
                              for reference in re.findall(r'ProjectReference Include="([^"]+)"', project.read_text())}
                self.assertLessEqual(references - {module.name}, set(module.dependencies))
                # Shared sources compiled from another module's directory.
                for source in re.findall(r'Compile Include="([^"]+)"', project.read_text()):
                    source_owner = owner((project.parent / source).resolve())
                    if source_owner is not module:
                        self.assertIn(source_owner.name, module.dependencies)

    def test_module_dependencies_name_modules_of_their_port(self):
        names = {(module.port, module.name) for module in scope.MODULES}
        for module in scope.MODULES:
            for dependency in module.dependencies:
                self.assertIn((module.port, dependency), names, module.name)


class Selection(unittest.TestCase):
    def assertSelects(self, checks, included=(), excluded=()):
        self.assertNotEqual(scope.EVERYTHING, checks)
        self.assertLessEqual(set(scope.ALWAYS), set(checks))
        self.assertEqual(set(), set(included) - set(checks), "missing")
        self.assertEqual(set(), set(excluded) & set(checks), "unexpected")

    def test_a_network_only_change(self):
        paths = ("implementation/csharp/GameEventScript.Network/src/GesNetworkSession.cs",
                 "implementation/csharp/GameEventScript.Network.Sockets/tests/GesSocketTests.cs",
                 "implementation/swift/GameEventScriptNetwork/Sources/GameEventScriptNetwork/Session.swift",
                 "implementation/swift/GameEventScriptNetworkSockets/Sources/GameEventScriptNetworkSockets/Sockets.swift",
                 "implementation/typescript/packages/network/src/session.ts")
        # The Swift and C# corpora contain the network suites; TypeScript replays C# network recordings.
        self.assertSelects(selected(*paths),
                           CSHARP | CSHARP_CORPUS | TYPESCRIPT | SWIFT_CORPUS | {"Swift Debug Network", "Swift Debug NetworkSockets"},
                           {"Swift Debug Syntax", "Swift Debug SwiftBridge", "Swift Debug Generator", "Swift Debug Tool",
                            "runtime codes", "Swift bytecode registry", "Swift parser tokens", "terminal widths"})
        self.assertSelects(selected(paths[2]), {"Swift Debug Network", "Swift Debug NetworkSockets"} | SWIFT_CORPUS,
                           CSHARP | TYPESCRIPT)
        self.assertSelects(selected(paths[4]), TYPESCRIPT, CSHARP | SWIFT_DEBUG | SWIFT_CORPUS)
        self.assertSelects(selected(paths[1]), CSHARP, CSHARP_DEBUG | CSHARP_CORPUS | TYPESCRIPT | SWIFT_DEBUG | SWIFT_CORPUS)

    def test_a_syntax_change_selects_every_dependent_in_both_ports(self):
        self.assertSelects(selected("implementation/csharp/GameEventScript.Syntax/src/Parsing/GesSyntaxParser.cs"),
                           CSHARP | CSHARP_CORPUS | TYPESCRIPT | {"Swift parser tokens", "terminal widths"},
                           SWIFT_DEBUG | SWIFT_CORPUS)
        self.assertSelects(selected("implementation/swift/GameEventScriptSyntax/Sources/GameEventScriptSyntax/Lexer.swift"),
                           SWIFT_DEBUG | SWIFT_CORPUS | {"Swift parser tokens", "Swift portable imports", "runtime codes",
                                                         "terminal widths"},
                           CSHARP | TYPESCRIPT)

    def test_a_runtime_change_selects_the_corpus(self):
        self.assertSelects(selected("implementation/csharp/GameEventScript.Runtime/src/Api/GesValue.cs"),
                           CSHARP | CSHARP_DEBUG | CSHARP_CORPUS | TYPESCRIPT | {"runtime codes", "Swift bytecode registry"},
                           SWIFT_DEBUG | SWIFT_CORPUS)
        self.assertSelects(selected("implementation/swift/GameEventScriptRuntime/Sources/GameEventScriptRuntime/Value.swift"),
                           SWIFT_CORPUS | (SWIFT_DEBUG - {"Swift Debug Syntax", "Swift Debug Editing"}) | {"runtime codes", "Swift bytecode registry"},
                           CSHARP | TYPESCRIPT | {"Swift Debug Syntax", "Swift Debug Editing"})

    def test_a_compiler_change(self):
        self.assertSelects(selected("implementation/swift/GameEventScriptCompiler/Sources/GameEventScriptCompiler/Binder.swift"),
                           SWIFT_CORPUS | {"Swift Debug Tool"},
                           CSHARP | TYPESCRIPT | {"Swift Debug Network", "Swift Debug Generator", "Swift Debug SwiftBridge"})
        self.assertSelects(selected("implementation/csharp/GameEventScript.Compiler/src/GesCompiler.cs"),
                           CSHARP | CSHARP_DEBUG | CSHARP_CORPUS | TYPESCRIPT, SWIFT_DEBUG | SWIFT_CORPUS)

    def test_a_formatter_change(self):
        self.assertSelects(selected("implementation/swift/GameEventScriptEditing/Sources/GameEventScriptEditing/Layout.swift"),
                           {"Swift Debug Editing", "Swift Debug Tool", "Swift portable imports"} | SWIFT_CORPUS, CSHARP | TYPESCRIPT)
        self.assertSelects(selected("implementation/csharp/GameEventScript.Editing/src/GesLayout.cs"),
                           CSHARP | CSHARP_CORPUS | {"C# formatter (texts and mangled texts)"}, SWIFT_DEBUG | SWIFT_CORPUS)

    def test_a_schema_generator_change_selects_the_generated_schema_checks(self):
        # Fast checks the generated goldens through the Generator tests and the CLIs; the cross-port generation
        # comparisons belong to test-swift.sh in full, which Swift CI runs.
        self.assertSelects(selected("implementation/swift/GameEventScriptGenerator/Sources/GameEventScriptGenerator/Emitter.swift"),
                           {"Swift Debug Generator", "Swift Debug Tool"}, CSHARP | TYPESCRIPT | SWIFT_CORPUS)
        self.assertSelects(selected("implementation/csharp/GameEventScript.Generator/src/GesSchemaGenerator.cs"),
                           CSHARP | TYPESCRIPT | {"terminal widths"}, CSHARP_CORPUS | SWIFT_DEBUG | SWIFT_CORPUS)
        self.assertSelects(selected("implementation/typescript/Generated/Fleet.ts"), TYPESCRIPT, CSHARP | SWIFT_DEBUG)
        self.assertSelects(selected("implementation/schemas/build/GesBuild.gess"), CSHARP | {"Swift Debug Tool"})
        for path in ("implementation/swift/GameEventScriptGenerator/Sources/GameEventScriptGenerator/Emitter.swift",
                     "implementation/typescript/Generated/Fleet.ts", "implementation/schemas/build/GesBuild.gess"):
            self.assertTrue(scope.requires_swift([path]), path)

    def test_conformance_adapters_and_shared_fixtures(self):
        self.assertSelects(selected("implementation/csharp/GameEventScript.Conformance/fixtures/GameEventScriptConformanceChangeOwner.cs"),
                           CSHARP | CSHARP_CORPUS | TYPESCRIPT, SWIFT_DEBUG | SWIFT_CORPUS)
        self.assertSelects(selected("implementation/csharp/GameEventScript.Conformance/adapter/Program.cs"),
                           CSHARP | CSHARP_CORPUS, TYPESCRIPT | SWIFT_CORPUS)
        self.assertSelects(selected("implementation/swift/GameEventScriptConformance/Sources/Adapter/main.swift"),
                           SWIFT_CORPUS, CSHARP | SWIFT_DEBUG | TYPESCRIPT)

    def test_a_typescript_change_selects_only_typescript(self):
        self.assertSelects(selected("implementation/typescript/packages/runtime/src/value.ts", "implementation/typescript/package.json"),
                           TYPESCRIPT | {"port names"}, CSHARP | CSHARP_CORPUS | SWIFT_DEBUG | SWIFT_CORPUS)
        self.assertTrue(scope.requires_swift(["implementation/typescript/packages/runtime/src/value.ts"]))

    def test_documentation_and_website(self):
        docs = ("docs/guide/Build.md", "README.md", "CHANGELOG.md", "docs/development/Release040Review.md")
        self.assertSelects(selected(*docs), CSHARP, CSHARP_CORPUS | TYPESCRIPT | SWIFT_DEBUG | SWIFT_CORPUS)
        self.assertFalse(scope.requires_swift(list(docs)))
        self.assertEqual(set(scope.ALWAYS), set(selected("website/src/pages/index.astro", "examples/card-game/web/app.mjs")))
        self.assertTrue(scope.requires_swift(["docs/guide/Swift.md"]))
        self.assertSelects(selected("tools/editors/TextMate/GES.tmLanguage.json"), CSHARP, SWIFT_DEBUG | TYPESCRIPT)


class Command(unittest.TestCase):
    def test_verify_lists_the_selection_and_why(self):
        plan, report = fast_plan(["implementation/swift/GameEventScriptNetwork/Sources/GameEventScriptNetwork/Session.swift"])
        running = {name for name, state in plan.items() if state == "run"}
        self.assertEqual(set(selected("implementation/swift/GameEventScriptNetwork/Sources/GameEventScriptNetwork/Session.swift")),
                         running)
        self.assertIn("Selection by 1 changed file from GES_VERIFY_CHANGED_FILES", report)
        self.assertIn("GameEventScriptNetwork/Sources/GameEventScriptNetwork/Session.swift (swift Network: ", report)
        everything, report = fast_plan(["specs/Language.md", "README.md"])
        all_checks, _ = fast_plan(None, "--all")
        self.assertEqual(all_checks, everything)
        self.assertIn("specs/Language.md (specifications: every check)", report)
        # The other tiers ignore the changed files.
        environment = dict(os.environ, GES_VERIFY_CHANGED_FILES="README.md")
        full = subprocess.run(["bash", str(VERIFY), "--list", "full"], cwd=ROOT, check=True, capture_output=True,
                              text=True, env=environment).stdout
        self.assertIn("run\tC# corpus and allocation gate", full)
        self.assertIn("run\tSwift (test-swift.sh)", full)

    def test_changed_files_since_a_base_include_uncommitted_and_untracked_files(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)

            def git(*args):
                return subprocess.check_output(["git", *args], cwd=root, stderr=subprocess.DEVNULL, text=True).strip()

            def commit():
                git("add", ".")
                git("-c", "user.name=Scope test", "-c", "user.email=test@example.invalid",
                    "-c", "commit.gpgsign=false", "commit", "-m", "fixture")
                return git("rev-parse", "HEAD")

            git("init")
            (root / ".gitignore").write_text("ignored/\n")
            (root / "kept.txt").write_text("kept")
            (root / "moved.txt").write_text("moved")
            base = commit()
            (root / "docs").mkdir()
            (root / "moved.txt").rename(root / "docs/moved.txt")
            (root / "committed.txt").write_text("committed")
            commit()
            (root / "kept.txt").write_text("changed")
            (root / "untracked.txt").write_text("new")
            (root / "ignored").mkdir()
            (root / "ignored/output").write_text("ignored")
            paths, description = scope.changed_files(root, base)
            self.assertEqual(["committed.txt", "docs/moved.txt", "kept.txt", "moved.txt", "untracked.txt"], paths)
            self.assertIn(f"since {base}", description)
            with self.assertRaises(subprocess.CalledProcessError):
                scope.changed_files(root, "missing-ref")
            # Without an upstream branch or origin/main there is no default base; the command then selects everything.
            with self.assertRaises(subprocess.CalledProcessError):
                scope.changed_files(root)
            # By default the base is the merge base with the upstream branch: only the work not yet pushed.
            git("branch", "pushed", base)
            git("branch", "--set-upstream-to=pushed")
            paths, description = scope.changed_files(root)
            self.assertEqual(["committed.txt", "docs/moved.txt", "kept.txt", "moved.txt", "untracked.txt"], paths)
            self.assertIn("with pushed", description)
            git("branch", "-f", "pushed", "HEAD")
            paths, _ = scope.changed_files(root)
            self.assertEqual(["kept.txt", "untracked.txt"], paths)

    def test_select_command(self):
        def run(*arguments, changed=None):
            environment = dict(os.environ)
            environment.pop("GES_VERIFY_CHANGED_FILES", None)
            if changed is not None:
                environment["GES_VERIFY_CHANGED_FILES"] = changed
            return subprocess.run([sys.executable, str(ROOT / "scripts/verification_scope.py"), *arguments], cwd=ROOT,
                                  capture_output=True, text=True, env=environment)

        completed = run("select", changed="README.md\n\nwebsite/package.json\n")
        self.assertEqual(0, completed.returncode)
        lines = completed.stdout.splitlines()
        self.assertEqual("mode\tselected", lines[0])
        self.assertEqual({f"check\t{name}" for name in selected("README.md", "website/package.json")},
                         {line for line in lines if line.startswith("check\t")})
        self.assertIn("note\tSelection by 2 changed files from GES_VERIFY_CHANGED_FILES:", lines)
        self.assertEqual("mode\tall", run("select", "--all").stdout.splitlines()[0])
        self.assertEqual("mode\tall", run("select", changed="").stdout.splitlines()[0])
        for arguments in ((), ("choose",), ("select", "--changed-since"), ("select", "--all", "--changed-since", "HEAD")):
            self.assertEqual(2, run(*arguments).returncode, arguments)
        self.assertEqual(2, run("select", "--changed-since", "no-such-revision").returncode)


if __name__ == "__main__":
    unittest.main()
