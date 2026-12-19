#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Safety and scope checks for the repository cleanup script, using disposable trees."""

from pathlib import Path
import errno
import os
import tempfile
import time
import sys
import shutil
import unittest
from unittest.mock import patch

sys.dont_write_bytecode = True
from clean import budget, clean, clean_stale
import clean as clean_module


class CleanTests(unittest.TestCase):
    def setUp(self):
        self.workspace = tempfile.TemporaryDirectory()
        self.addCleanup(self.workspace.cleanup)
        self.root = Path(self.workspace.name) / "repository"
        self.root.mkdir()
        self.write("AGENTS.md")
        self.write("implementation/csharp/GameEventScript.Runtime/src/Runtime.cs")
        self.write("implementation/swift/Runtime/Sources/Runtime.swift")
        self.output = []

    def write(self, path, content="data"):
        target = self.root / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(content)
        return target

    def run_clean(self, **options):
        return clean(self.root, tracked=options.pop("tracked", set()), report=self.output.append, **options)

    def test_removes_only_build_outputs_and_is_idempotent(self):
        outputs = [
            "artifacts/release/package.nupkg", "bin/local.dll", "obj/project.assets.json",
            "TestResults/results.trx", "implementation/csharp/GameEventScript.Runtime/src/bin/Release/a.dll",
            "implementation/csharp/GameEventScript.Runtime/tests/obj/cache", "implementation/csharp/GameEventScript.Runtime/tests/TestResults/log",
            "implementation/swift/Runtime/.build/release/library", ".build/cache",
            "examples/card-game/swift/.build/index-build/cache", "examples/tool/csharp/bin/Debug/a.dll",
        ]
        kept = [
            "conformance/fixtures/canonical.gesb", "implementation/swift/Runtime/.swiftpm/configuration",
            "examples/card-game/swift/Sources/Game/main.swift", "examples/card-game/web/node_modules/pkg/.build/cache",
            "docs/example.ges", ".git/config", "implementation/csharp/GameEventScript.Runtime/src/Runtime.cs",
        ]
        for path in outputs + kept:
            self.write(path)
        self.assertEqual(len(self.run_clean()), 11)
        for path in outputs:
            self.assertFalse((self.root / path).exists(), path)
        for path in kept:
            self.assertTrue((self.root / path).exists(), path)
        self.assertEqual(self.run_clean(), [])

    def test_dry_run_does_not_delete(self):
        item = self.write("artifacts/cache")
        self.assertEqual(self.run_clean(dry_run=True), [self.root / "artifacts"])
        self.assertTrue(item.exists())
        self.assertTrue(any("Would remove:" in line for line in self.output))

    def test_artifacts_only_leaves_other_outputs(self):
        self.write("artifacts/cache")
        item = self.write("implementation/csharp/bin/cache")
        self.run_clean(artifacts_only=True)
        self.assertTrue(item.exists())
        self.assertFalse((self.root / "artifacts").exists())

    def test_symlinks_never_delete_external_content(self):
        external = Path(self.workspace.name) / "external"
        external.mkdir()
        sentinel = external / "keep"
        sentinel.write_text("keep")
        (self.root / "artifacts").symlink_to(external, target_is_directory=True)
        (self.root / "implementation/csharp/bin").symlink_to(external, target_is_directory=True)
        (self.root / "implementation/swift/Linked").symlink_to(external, target_is_directory=True)
        self.run_clean()
        self.assertTrue(sentinel.exists())
        self.assertTrue((self.root / "artifacts").is_symlink())
        (self.root / "artifacts").unlink()
        self.write("artifacts/cache")
        (self.root / "artifacts/link").symlink_to(external, target_is_directory=True)
        (self.root / "artifacts/file").symlink_to(sentinel)
        self.run_clean()
        self.assertTrue(sentinel.exists())
        self.assertFalse((self.root / "artifacts").exists())

    def test_symlinked_language_directory_is_not_walked(self):
        external = Path(self.workspace.name) / "external"
        (external / "bin").mkdir(parents=True)
        sentinel = external / "bin/keep"
        sentinel.write_text("keep")
        shutil.rmtree(self.root / "implementation/csharp")
        (self.root / "implementation/csharp").symlink_to(external, target_is_directory=True)
        self.run_clean()
        self.assertTrue(sentinel.exists())

    def test_tracked_content_prevents_all_deletion(self):
        artifact = self.write("artifacts/cache")
        tracked = self.write("implementation/csharp/bin/source.cs")
        with self.assertRaisesRegex(RuntimeError, "Refusing to delete tracked content"):
            self.run_clean(tracked={"implementation/csharp/bin/source.cs"})
        self.assertTrue(artifact.exists())
        self.assertTrue(tracked.exists())

    def test_retries_directory_repopulated_during_deletion(self):
        index = self.write("artifacts/swift/xcode/Index.noindex/DataStore/v5/old").parent
        original = os.rmdir
        writes = []

        def remove(path, *args, **kwargs):
            if Path(path).name == "v5" and not writes:
                (index / "new").write_text("indexer output")
                writes.append(path)
            return original(path, *args, **kwargs)

        with patch("clean.os.rmdir", side_effect=remove):
            self.run_clean()
        self.assertEqual(len(writes), 1)
        self.assertFalse((self.root / "artifacts").exists())

    def test_persistent_writer_is_bounded_and_other_outputs_are_cleaned(self):
        index = self.write("artifacts/swift/xcode/Index.noindex/DataStore/v5/old").parent
        self.write("bin/output")
        original = os.rmdir
        writes = []

        def remove(path, *args, **kwargs):
            if Path(path).name == "v5":
                (index / "new").write_text("indexer output")
                writes.append(path)
            return original(path, *args, **kwargs)

        with patch("clean.os.rmdir", side_effect=remove):
            with self.assertRaisesRegex(RuntimeError, "Xcode"):
                self.run_clean()
        self.assertEqual(len(writes), 3)
        self.assertTrue(index.exists())
        self.assertFalse((self.root / "bin").exists())
        self.assertTrue(any("Removed 1 directories" in line for line in self.output))

    def test_permission_errors_are_not_retried_or_reported_as_success(self):
        self.write("artifacts/cache")
        error = PermissionError(errno.EACCES, "Permission denied", "artifacts/cache")
        with patch("clean.shutil.rmtree", side_effect=error) as remove:
            with self.assertRaisesRegex(RuntimeError, "Permission denied"):
                self.run_clean()
        self.assertEqual(remove.call_count, 1)
        self.assertTrue((self.root / "artifacts/cache").exists())

    def test_retry_does_not_follow_replaced_output_symlink(self):
        self.write("artifacts/cache")
        external = Path(self.workspace.name) / "external"
        external.mkdir()
        sentinel = external / "keep"
        sentinel.write_text("keep")
        original = shutil.rmtree
        calls = []

        def remove(path):
            calls.append(path)
            if len(calls) == 1:
                original(path)
                path.symlink_to(external, target_is_directory=True)
                raise OSError(errno.ENOTEMPTY, "Directory not empty", str(path))
            return original(path)

        with patch("clean.shutil.rmtree", side_effect=remove):
            with self.assertRaises(RuntimeError):
                self.run_clean()
        self.assertEqual(len(calls), 2)
        self.assertEqual(sentinel.read_text(), "keep")
        self.assertTrue((self.root / "artifacts").is_symlink())


DAY = 86400


class StaleTests(unittest.TestCase):
    """`clean.sh --stale`: removes what scripts/artifacts_layout.py does not list, and old retained workspaces."""

    def setUp(self):
        self.workspace = tempfile.TemporaryDirectory()
        self.addCleanup(self.workspace.cleanup)
        self.root = Path(self.workspace.name) / "repository"
        self.root.mkdir()
        self.write("AGENTS.md")
        self.write("implementation/swift/Runtime/Sources/Runtime.swift")
        self.output = []
        self.later = time.time() + 30 * DAY  # everything written now counts as 30 days old

    def write(self, path, content="data"):
        target = self.root / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(content)
        return target

    def stale(self, **options):
        options.setdefault("now", self.later)
        return clean_stale(self.root, tracked=options.pop("tracked", set()), report=self.output.append, **options)

    def exists(self, path):
        return os.path.lexists(self.root / "artifacts" / path)

    def test_removes_unlisted_items_and_keeps_listed_ones(self):
        kept = ["design/draft.md", "swift/packages/debug/ges", "swift/conformance/release/adapter", "csharp/packages/1.0.0/a.nupkg",
                "csharp/dll/1.0.0/a.dll", "cli/1.2.3/ges.tar.gz", "verify/latest-logs/summary.txt", "generated-schemas-build/x",
                "typescript/schema-requests.json", ".DS_Store", "swift/.DS_Store"]
        stale = ["perf14/build/a.o", "st.log", "swift/generator-debug/debug/a.o", "swift/syntax/release/a.o",
                 "typescript/csharp-supported.json", "csharp/old-exporter/bin/a.dll"]
        for path in kept + stale:
            self.write("artifacts/" + path)
        removed = self.stale()
        expected = ["perf14", "st.log", "swift/generator-debug", "swift/syntax", "typescript/csharp-supported.json",
                    "csharp/old-exporter"]
        self.assertEqual(sorted(self.root / "artifacts" / path for path in expected), sorted(removed))
        for path in kept:
            self.assertTrue(self.exists(path), path)
        for path in stale:
            self.assertFalse(self.exists(path), path)
        self.assertTrue(any("Removed 6 stale items" in line for line in self.output))
        self.assertEqual([], self.stale())

    def test_dry_run_and_warning_delete_nothing(self):
        self.write("artifacts/perf13/a.o")
        self.assertEqual([self.root / "artifacts/perf13"], self.stale(dry_run=True))
        self.assertTrue(any(line.startswith("Would remove: artifacts/perf13") for line in self.output))
        self.output.clear()
        self.assertEqual([self.root / "artifacts/perf13"], self.stale(warn_only=True))
        self.assertTrue(self.output[0].startswith("warning: 1 stale items"))
        self.assertTrue(self.exists("perf13/a.o"))
        self.output.clear()
        self.write("artifacts/verify/latest-logs/a")
        shutil.rmtree(self.root / "artifacts/perf13")
        self.assertEqual([], self.stale(warn_only=True))
        self.assertEqual([], self.output)

    def test_recent_unlisted_items_are_listed_not_removed(self):
        self.write("artifacts/probe/a.ges")
        old = self.write("artifacts/old/a.ges")
        os.utime(old, (time.time() - 3 * DAY, time.time() - 3 * DAY))
        removed = self.stale(now=time.time())
        self.assertEqual([self.root / "artifacts/old"], removed)
        self.assertTrue(self.exists("probe/a.ges"))
        self.assertTrue(any(line.startswith("Keep (changed within 24 h") and "artifacts/probe" in line for line in self.output))
        # A file browser's .DS_Store does not make an old tree recent.
        os.utime(self.write("artifacts/probe/a.ges"), (time.time() - 3 * DAY, time.time() - 3 * DAY))
        self.write("artifacts/probe/.DS_Store")
        self.assertEqual([self.root / "artifacts/probe"], self.stale(now=time.time()))

    def test_old_retained_workspaces_are_removed(self):
        failed = self.write("artifacts/swift-package/release consumer abc/build/a.o")
        recent = self.write("artifacts/swift-package/release consumer def/build/a.o")
        logs = self.write("artifacts/swift-package/latest-logs/consumer.log")
        upgrade = self.write("artifacts/release-upgrade/swift/upgrade xyz/a.log")
        build = self.write("artifacts/cli/build-tests/build-123/a")
        old = time.time() - 10 * DAY
        for path in (failed, logs, upgrade, build):
            os.utime(path, (old, old))
        removed = self.stale(now=time.time())
        self.assertEqual(sorted([failed.parents[1], upgrade.parent, build.parent]), sorted(removed))
        self.assertTrue(recent.exists())
        self.assertTrue(logs.exists())
        self.assertTrue(any("workspace older than 7 days" in line for line in self.output))

    def test_symlinks_are_skipped_and_never_traversed(self):
        external = Path(self.workspace.name) / "external"
        external.mkdir()
        sentinel = external / "keep"
        sentinel.write_text("keep")
        self.write("artifacts/old/a")
        (self.root / "artifacts/old/link").symlink_to(external, target_is_directory=True)
        (self.root / "artifacts/unlisted-link").symlink_to(external, target_is_directory=True)
        (self.root / "artifacts/swift").mkdir()
        (self.root / "artifacts/swift/linked").symlink_to(external, target_is_directory=True)
        (self.root / "artifacts/typescript").symlink_to(external, target_is_directory=True)
        (self.root / "artifacts/swift-package").mkdir()
        (self.root / "artifacts/swift-package/release consumer x").symlink_to(external, target_is_directory=True)
        self.assertEqual([self.root / "artifacts/old"], self.stale())
        self.assertEqual("keep", sentinel.read_text())
        for path in ("unlisted-link", "swift/linked", "typescript", "swift-package/release consumer x"):
            self.assertTrue((self.root / "artifacts" / path).is_symlink(), path)
        shutil.rmtree(self.root / "artifacts")
        (self.root / "artifacts").symlink_to(external, target_is_directory=True)
        (external / "perf13").mkdir()
        self.assertEqual([], self.stale())
        self.assertTrue((external / "perf13").exists())

    def test_tracked_content_prevents_all_deletion(self):
        self.write("artifacts/perf13/a.o")
        self.write("artifacts/old/tracked.txt")
        with self.assertRaisesRegex(RuntimeError, "Refusing to delete tracked content"):
            self.stale(tracked={"artifacts/old/tracked.txt"})
        self.assertTrue(self.exists("perf13/a.o"))
        self.assertTrue(self.exists("old/tracked.txt"))

    def test_budget_reports_the_largest_folders(self):
        self.write("artifacts/swift/packages/a", "x" * 300000)
        self.write("artifacts/perf13/a", "x" * 100000)
        self.assertTrue(budget(self.root, limit_gb=1, report=self.output.append))
        self.assertTrue(self.output[0].startswith("artifacts uses"))
        self.assertIn("artifacts/swift/packages", self.output[1])
        self.output.clear()
        self.assertFalse(budget(self.root, limit_gb=0.0001, report=self.output.append))
        self.assertTrue(self.output[0].startswith("warning: artifacts uses"))

    def test_items_removed_during_the_scan_are_skipped(self):
        self.write("artifacts/perf13/a.o")
        self.write("artifacts/old/a.o")
        vanished = self.root / "artifacts/old"
        original = clean_module.size_and_newest

        def remove_first(path):
            if Path(path) == vanished:
                shutil.rmtree(vanished)  # a concurrent build removes it after iterdir listed it
            return original(path)

        with patch("clean.size_and_newest", side_effect=remove_first):
            self.assertEqual([self.root / "artifacts/perf13"], self.stale())
        self.assertFalse(self.exists("perf13"))

    def test_an_invalid_budget_warns_and_keeps_the_default(self):
        for text, expected, warns in (("", 10.0, False), ("2.5", 2.5, False), ("10GB", 10.0, True), ("-1", 10.0, True),
                                      ("nan", 10.0, True)):
            self.output.clear()
            with patch.dict(os.environ, {"GES_ARTIFACTS_BUDGET_GB": text}):
                self.assertEqual(expected, clean_module.budget_limit(self.output.append), text)
            self.assertEqual(warns, bool(self.output), text)


if __name__ == "__main__":
    unittest.main()
