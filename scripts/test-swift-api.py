#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Regression checks for the Swift symbol-graph documentation gate."""

import importlib.util
from pathlib import Path
import sys
import unittest
import tempfile
from unittest.mock import patch
from types import SimpleNamespace


sys.dont_write_bytecode = True
SPEC = importlib.util.spec_from_file_location("swift_api", Path(__file__).with_name("verify-swift-api.py"))
API = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(API)
BYTECODE_SPEC = importlib.util.spec_from_file_location("swift_bytecode", Path(__file__).with_name("verify-swift-bytecode.py"))
BYTECODE = importlib.util.module_from_spec(BYTECODE_SPEC)
BYTECODE_SPEC.loader.exec_module(BYTECODE)


def symbol(name, *, kind="swift.method", comment=None, access="public", authored=True):
    value = {"pathComponents": ["Example", name], "accessLevel": access, "kind": {"identifier": kind}}
    if authored:
        value["location"] = {"uri": "file:///repo/Example.swift", "position": {"line": 4, "character": 0}}
    if comment is not None:
        value["docComment"] = comment
    return value


class SwiftDocumentationTests(unittest.TestCase):
    def issues(self, *symbols):
        return API.documentation_issues("ExampleModule", [{"symbols": list(symbols)}])

    def test_undocumented_cases_and_protocol_requirements_are_checked(self):
        issues = self.issues(symbol("ready", kind="swift.enum.case"), symbol("handle()"))
        self.assertEqual(2, len(issues))
        self.assertTrue(all("Example.swift:5:" in issue for issue in issues))
        self.assertTrue(any("Example.ready" in issue for issue in issues))

    def test_empty_or_inherited_documentation_is_not_a_local_contract(self):
        self.assertEqual(1, len(self.issues(symbol("empty", comment={"lines": [{"text": "  "}]}))))
        inherited = {"module": "Swift", "lines": [{"text": "A textual representation of this instance."}]}
        self.assertEqual(1, len(self.issues(symbol("description", comment=inherited))))

    def test_local_documentation_passes_with_or_without_explicit_module(self):
        for module in (None, "ExampleModule"):
            comment = {"lines": [{"text": "Canonical GES text, with unquoted root Text."}]}
            if module:
                comment["module"] = module
            self.assertEqual([], self.issues(symbol("description", comment=comment)))

    def test_synthesized_and_nonpublic_members_are_excluded(self):
        self.assertEqual([], self.issues(symbol("synthesized", authored=False), symbol("private", access="internal")))

    def test_open_members_and_duplicate_graph_entries(self):
        member = symbol("overridable()", access="open")
        self.assertEqual(1, len(self.issues(member, member)))

    def test_module_search_paths_support_both_build_layouts(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            self.assertEqual(["-I", str(root)], API.module_search_arguments(root))
            modules = root / "Modules"
            modules.mkdir()
            self.assertEqual(["-I", str(modules)], API.module_search_arguments(root))
            self.assertNotIn(str(root), API.module_search_arguments(root))
            (root / "Modules-tool").mkdir()
            self.assertNotIn(str(root / "Modules-tool"), API.module_search_arguments(root))

    def test_reused_builds_are_refreshed_once_and_graphs_stay_independent(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            commands = []

            def run(arguments, **kwargs):
                commands.append(arguments)
                if "-output-dir" in arguments:
                    module = arguments[arguments.index("-module-name") + 1]
                    export = Path(arguments[arguments.index("-output-dir") + 1])
                    (export / (module + ".symbols.json")).write_text('{"fresh": true}')
                return SimpleNamespace(returncode=0)

            with (patch.object(API, "ARTIFACTS", root),
                  patch.object(API.subprocess, "run", side_effect=run),
                  patch.object(API.swift_toolchains, "toolchain_tool", return_value="swift-symbolgraph-extract"),
                  patch.object(API.subprocess, "check_output", side_effect=lambda args, **kwargs:
                               '{"target":{"triple":"arm64-apple-macosx15.0"}}' if "-print-target-info" in args else str(root))):
                builds = {}
                for package in API.PACKAGES:
                    export = root / "symbolgraphs" / package
                    export.mkdir(parents=True)
                    (export / (package + "@Old.symbols.json")).write_text('{"stale": true}')
                    self.assertEqual([{"fresh": True}], API.dump_graphs("swift", package, True, builds))
                build_commands = [c for c in commands if "build" in c]
                # One build each for Syntax, SwiftBridge, Generator, Network and NetworkSockets, and one CLI build
                # for Runtime and Compiler.
                self.assertEqual(6, len(build_commands))
                self.assertTrue(all("--build-tests" not in c for c in build_commands))
                self.assertTrue(all("--disable-build-manifest-caching" in c for c in build_commands))
                # The packages part of test-swift.sh builds all of them in Debug, so CI extracts in that job.
                configurations = {c[c.index("--package-path") + 1].rsplit("/", 1)[-1]: c[c.index("--configuration") + 1] for c in build_commands}
                self.assertEqual({"GameEventScriptSyntax": "debug", "GameEventScriptSwiftBridge": "debug", "GameEventScriptGenerator": "debug",
                                  "GameEventScriptNetwork": "debug", "GameEventScriptNetworkSockets": "debug",
                                  "GameEventScriptTool": "debug"}, configurations)
                self.assertEqual(len(API.PACKAGES), sum("-output-dir" in c for c in commands))
                self.assertNotIn("GameEventScriptConformance", API.PACKAGES)

    def test_extractor_failure_exposes_tool_diagnostic(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)

            def build(arguments, **kwargs):
                failed = "-output-dir" in arguments
                if failed:
                    kwargs["stdout"].write("error: missing required module Dependency\n")
                return SimpleNamespace(returncode=1 if failed else 0)

            with (patch.object(API, "ARTIFACTS", root),
                  patch.object(API.subprocess, "run", side_effect=build),
                  patch.object(API.swift_toolchains, "toolchain_tool", return_value="swift-symbolgraph-extract"),
                  patch.object(API.subprocess, "check_output", side_effect=lambda args, **kwargs:
                               '{"target":{"triple":"arm64-apple-macosx15.0"}}' if "-print-target-info" in args else str(root))):
                with self.assertRaisesRegex(RuntimeError, "missing required module Dependency"):
                    API.dump_graphs("swift", "Example")

    def test_only_explicit_symbol_exports_are_loaded(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)

            def build(arguments, **kwargs):
                if "-output-dir" in arguments:
                    for folder, content in (
                        ("", '{"export": true}'),
                        ("out/Products/Debug/Example.symbolgraphs", '{"intermediate": true}'),
                    ):
                        path = root / "symbolgraphs" / "Example" / folder
                        path.mkdir(parents=True, exist_ok=True)
                        (path / "Example.symbols.json").write_text(content)
                        (path / "Example@Swift.symbols.json").write_text(content)
                return SimpleNamespace(returncode=0)

            with (patch.object(API, "ARTIFACTS", root),
                  patch.object(API.subprocess, "run", side_effect=build),
                  patch.object(API.swift_toolchains, "toolchain_tool", return_value="swift-symbolgraph-extract"),
                  patch.object(API.subprocess, "check_output", side_effect=lambda args, **kwargs:
                               '{"target":{"triple":"arm64-apple-macosx26.0"}}' if "-print-target-info" in args else str(root))):
                self.assertEqual([{"export": True}, {"export": True}], API.dump_graphs("swift", "Example"))

    def test_bytecode_documentation_does_not_change_numeric_registry(self):
        text = """
        public enum Example: UInt8 {
            /// Produces { left, right }; example: case fake = 0xff
            case zip = 0xb7
            /// The next instruction after the example.
            case keys = 0xb8
        }
        """
        self.assertEqual({"zip": 0xb7, "keys": 0xb8}, BYTECODE.enum_values(text, "Example", True))


if __name__ == "__main__":
    unittest.main()
