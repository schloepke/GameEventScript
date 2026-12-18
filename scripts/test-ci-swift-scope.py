#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Exercise CI scope selection, including complete PR diffs and source removals."""

import importlib.util
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

sys.dont_write_bytecode = True

spec = importlib.util.spec_from_file_location("scope", Path(__file__).with_name("ci-swift-scope.py"))
scope = importlib.util.module_from_spec(spec)
spec.loader.exec_module(scope)


class ScopeTests(unittest.TestCase):
    def test_only_known_documentation_can_skip(self):
        self.assertFalse(scope.requires_swift(["docs/guide/swift.md", "website/src/page.astro", "README.md", ".spi.yml"]))
        # A guide whose examples the Swift tools run is verified like code.
        for guide in ("docs/guide/Swift.md", "docs/guide/Schemas.md", "docs/guide/Language.md"):
            self.assertTrue(scope.requires_swift(["README.md", guide]))
        for path in ["Package.swift", "implementation/swift/Runtime.swift", "implementation/csharp/Value.cs",
                     "conformance/case.md", "specs/HostRuntime.md", "scripts/test-swift.sh",
                     ".github/workflows/swift-ci.yml", "tools/editors/grammar.json", "new-directory/input"]:
            with self.subTest(path=path):
                self.assertTrue(scope.requires_swift(["README.md", path]))

    def test_typescript_changes_run_the_swift_gates(self):
        # test-swift.sh compiles generated TypeScript against the client packages and compares both generators' TypeScript
        # output with the goldens under implementation/typescript/Generated, so the TypeScript port is no skip input.
        for path in ("implementation/typescript/packages/runtime/src/value.ts", "implementation/typescript/Generated/Fleet.ts",
                     "implementation/typescript/package.json", "implementation/typescript/README.md",
                     "scripts/test-typescript.sh", ".github/workflows/typescript-ci.yml"):
            with self.subTest(path=path):
                self.assertTrue(scope.requires_swift(["README.md", path]))

    def test_known_card_web_assets_skip_but_unknown_and_build_inputs_do_not(self):
        for path in scope.CARD_WEB_FILES:
            self.assertFalse(scope.requires_swift([path, "README.md"]))
        for path in ("examples/card-game/web/new.mjs", "examples/card-game/web/Native.swift",
                     "examples/card-game/web/package.json", "examples/card-game/scripts/build.py",
                     "examples/card-game/Sources/Board.swift", "examples/card-game/Package.swift",
                     "examples/card-game/scripts/test-worker-dispatch.mjs", ".github/workflows/website.yml"):
            with self.subTest(path=path):
                self.assertTrue(scope.requires_swift(["examples/card-game/web/app.mjs", path]))

    def test_the_decision_comes_from_the_shared_map(self):
        # The rule as it stood before the map, applied to every tracked file and to the known skip inputs: the shared
        # map of scripts/verification_scope.py must keep the decision path by path.
        def previous(path):
            return path in scope.GUIDE_EXAMPLES or (path not in scope.DOC_FILES and path not in scope.CARD_WEB_FILES
                                                    and not path.startswith(("docs/", "website/")))

        root = Path(__file__).resolve().parent.parent
        tracked = subprocess.check_output(["git", "ls-files", "-z"], cwd=root).decode().split("\0")
        for path in [path for path in tracked if path] + sorted(scope.DOC_FILES | scope.CARD_WEB_FILES):
            with self.subTest(path=path):
                self.assertEqual(previous(path), scope.requires_swift([path]))
        self.assertIs(scope.requires_swift, scope.verification_scope.requires_swift)

    def test_manual_and_initial_push_are_full(self):
        self.assertIsNone(scope.changed_paths("workflow_dispatch", {}))
        self.assertIsNone(scope.changed_paths("push", {"before": "0" * 40}))

    def test_complete_pr_and_renamed_source(self):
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
            (root / "source.swift").write_text("original")
            base = commit()
            (root / "source.swift").write_text("changed")
            previous = commit()
            (root / "README.md").write_text("guide")
            head = commit()
            pr = {"pull_request": {"base": {"sha": base}, "head": {"sha": head}}}
            self.assertTrue(scope.requires_swift(scope.changed_paths("pull_request", pr, root)))
            push = {"before": previous, "after": head}
            self.assertFalse(scope.requires_swift(scope.changed_paths("push", push, root)))
            (root / "docs").mkdir()
            (root / "source.swift").rename(root / "docs/old.swift")
            moved = commit()
            paths = scope.changed_paths("push", {"before": head, "after": moved}, root)
            self.assertIn("source.swift", paths)
            self.assertTrue(scope.requires_swift(paths))
            with self.assertRaises(subprocess.CalledProcessError):
                scope.changed_paths("push", {"before": "missing-ref", "after": moved}, root)


if __name__ == "__main__":
    unittest.main()
