#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Keeps the owner list of `artifacts` (scripts/artifacts_layout.py) complete and its scanner honest.

The repository scan finds every `artifacts/...` path that scripts, workflows, projects and tests name; each must belong
to a listed entry. Each listed entry must be named by the scan or by one of its owners, whose files must exist.
"""

from pathlib import Path
import sys
import unittest

sys.dont_write_bytecode = True
import artifacts_layout  # noqa: E402

ROOT = Path(__file__).resolve().parents[1]


class LayoutTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.scanned = artifacts_layout.scan(ROOT)

    def test_every_written_folder_is_listed(self):
        missing = {path: sorted(files) for path, files in self.scanned.items() if artifacts_layout.classify(path) is None}
        self.assertEqual({}, missing, "artifacts paths named by these files are missing from scripts/artifacts_layout.py")

    def test_every_listed_folder_has_a_writer(self):
        found = {artifacts_layout.classify(path) for path in self.scanned}
        unowned = []
        for item in artifacts_layout.entries():
            if item.children:
                continue
            for owner in item.owners:
                self.assertTrue((ROOT / owner).exists(), f"{item.path}: owner {owner} does not exist")
            if item in found:
                continue
            evidence = item.evidence or item.name
            texts = []
            for owner in item.owners:
                path = ROOT / owner
                files = sorted(path.rglob("*")) if path.is_dir() else [path]
                texts += [file.read_text(encoding="utf-8", errors="replace") for file in files if file.is_file()]
            if not any(evidence in text for text in texts):
                unowned.append(item.path)
        self.assertEqual([], unowned, "listed in scripts/artifacts_layout.py, but no owner names them")

    def test_entries_are_well_formed(self):
        paths = [item.path for item in artifacts_layout.entries()]
        self.assertEqual(len(paths), len(set(paths)), "duplicate entries")
        for item in artifacts_layout.LAYOUT:
            self.assertNotIn("/", item.path)
            for child in item.children:
                self.assertEqual(child.path.split("/")[0], item.path, child.path)
                self.assertEqual(child.path.count("/"), 1, child.path)
                self.assertFalse(child.children)
        for item in artifacts_layout.entries():
            self.assertIn(item.kind, artifacts_layout.KINDS, item.path)
            if not item.children:
                self.assertTrue(item.owners, f"{item.path} has no owner")
            if item.kind == "workspace" and item.workspaces:
                self.assertFalse(item.keep, item.path)
        layout = {item.path: item for item in artifacts_layout.entries()}
        # Design drafts and release outputs survive every cleanup of stale items.
        self.assertTrue(layout["design"].keep)
        for path in ("csharp/packages", "csharp/dll", "csharp/tool-packages", "cli/release"):
            self.assertTrue(layout[path].keep, path)
            self.assertEqual("release", layout[path].kind, path)

    def test_classify(self):
        self.assertEqual("swift/packages", artifacts_layout.classify("swift/packages/debug/ges").path)
        self.assertEqual("cli/[0-9]*", artifacts_layout.classify("cli/0.0.0-local").path)
        self.assertEqual("design", artifacts_layout.classify("design/notes.md").path)
        self.assertEqual("swift", artifacts_layout.classify("swift").path)
        self.assertIsNone(artifacts_layout.classify("swift/generator-debug"))
        self.assertIsNone(artifacts_layout.classify("perf14"))

    def test_scanner_finds_written_paths(self):
        text = '''
WORK = ROOT / "artifacts/bench-new"
OUT = ROOT / "artifacts" / "swift" / "new-tree"
scratch="$ges_root/artifacts/swift/linux-new"
python3 x.py --out "$scratch/inner"
base = ROOT / 'artifacts/card-game'
other = base / 'new-cache'
Path.Combine(Root, "artifacts", "csharp", "new-tests", Guid.NewGuid())
dynamic="$ges_root/artifacts/swift/$component"
echo "$dynamic/never"
path: artifacts/release-upgrade/${{ matrix.language }}/**/*.log
'''
        found = {"/".join(segments) for segments in artifacts_layout.references_in(text)}
        for path in ("bench-new", "swift/new-tree", "swift/linux-new", "swift/linux-new/inner", "card-game",
                     "card-game/new-cache", "csharp/new-tests", "swift", "release-upgrade"):
            self.assertIn(path, found)
        self.assertNotIn("swift/never", found)
        self.assertFalse(any("$" in path or "{" in path for path in found))


if __name__ == "__main__":
    unittest.main()
