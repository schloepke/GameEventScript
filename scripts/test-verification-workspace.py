#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Check verification cleanup without compilers or repository build products."""

from pathlib import Path
import tempfile
import unittest

import sys

# Keep generated Python bytecode out of the source tree.
sys.dont_write_bytecode = True
import os

from verification_workspace import sync_build_inputs, verification_workspace


class WorkspaceTests(unittest.TestCase):
    def test_success_retains_logs_and_preserves_other_workspaces(self):
        with tempfile.TemporaryDirectory() as temporary:
            parent = Path(temporary)
            previous = parent / 'previous failure'
            previous.mkdir()
            for value in ('first', 'second'):
                with verification_workspace(parent, 'build ') as workspace:
                    (workspace / 'build').mkdir()
                    (workspace / 'build/object.o').write_bytes(b'large build')
                    (workspace / 'check.log').write_text(value)
                self.assertFalse(workspace.exists())
                self.assertEqual((parent / 'latest-logs/check.log').read_text(), value)
            self.assertEqual(set(parent.iterdir()), {previous, parent / 'latest-logs'})

    def test_failure_and_interruption_preserve_diagnostics(self):
        with tempfile.TemporaryDirectory() as temporary:
            for error in (RuntimeError, KeyboardInterrupt):
                with self.assertRaises(error):
                    with verification_workspace(Path(temporary), 'failed ') as workspace:
                        (workspace / 'diagnostic.log').write_text('failure')
                        raise error()
                self.assertEqual((workspace / 'diagnostic.log').read_text(), 'failure')

    def test_log_symlinks_cannot_overwrite_unrelated_files(self):
        with tempfile.TemporaryDirectory() as temporary:
            parent = Path(temporary)
            target = parent / 'unrelated.txt'
            target.write_text('keep')
            logs = parent / 'latest-logs'
            logs.mkdir()
            (logs / 'check.log').symlink_to(target)
            with self.assertRaises(RuntimeError):
                with verification_workspace(parent, 'build ') as workspace:
                    (workspace / 'check.log').write_text('replace')
            self.assertEqual(target.read_text(), 'keep')
            self.assertTrue(workspace.exists())


class BuildCacheTests(unittest.TestCase):
    def test_sync_writes_only_changed_inputs_and_keeps_outputs(self):
        with tempfile.TemporaryDirectory() as temporary:
            parent = Path(temporary)
            source, cache = parent / 'generated', parent / 'cache'
            (source / 'swift/Sources').mkdir(parents=True)
            (source / 'swift/Sources/Same.swift').write_text('same')
            (source / 'swift/Sources/Changed.swift').write_text('new')
            (source / 'swift/Package.swift').write_text('package')
            (cache / 'swift/Sources/Gone').mkdir(parents=True)
            (cache / 'swift/Sources/Gone/Old.swift').write_text('old')
            (cache / 'swift/Sources/Same.swift').write_text('same')
            (cache / 'swift/Sources/Changed.swift').write_text('old')
            (cache / 'swift/.build/release').mkdir(parents=True)
            (cache / 'swift/.build/release/Harness').write_text('binary')
            os.utime(cache / 'swift/Sources/Same.swift', ns=(1, 1))
            self.assertEqual(sync_build_inputs(source / 'swift', cache / 'swift', keep=['.build']), 2)
            self.assertEqual((cache / 'swift/Sources/Same.swift').stat().st_mtime_ns, 1)
            self.assertEqual((cache / 'swift/Sources/Changed.swift').read_text(), 'new')
            self.assertEqual((cache / 'swift/Package.swift').read_text(), 'package')
            self.assertFalse((cache / 'swift/Sources/Gone').exists())
            self.assertEqual((cache / 'swift/.build/release/Harness').read_text(), 'binary')
            self.assertEqual(sync_build_inputs(source / 'swift', cache / 'swift', keep=['.build']), 0)

    def test_sync_replaces_files_and_directories_of_each_other(self):
        with tempfile.TemporaryDirectory() as temporary:
            parent = Path(temporary)
            source, cache = parent / 'generated', parent / 'cache'
            (source / 'Split').mkdir(parents=True)
            (source / 'Split/A.swift').write_text('a')
            (source / 'Joined.swift').write_text('joined')
            (cache / 'Joined.swift').mkdir(parents=True)
            (cache / 'Joined.swift/B.swift').write_text('b')
            (cache / 'Split').write_text('file')
            self.assertEqual(sync_build_inputs(source, cache), 2)
            self.assertEqual((cache / 'Split/A.swift').read_text(), 'a')
            self.assertEqual((cache / 'Joined.swift').read_text(), 'joined')

    def test_sync_refuses_symlinks(self):
        with tempfile.TemporaryDirectory() as temporary:
            parent = Path(temporary)
            outside = parent / 'outside'
            outside.mkdir()
            (outside / 'keep.txt').write_text('keep')
            source, cache = parent / 'generated', parent / 'cache'
            source.mkdir()
            (source / 'a.txt').write_text('a')
            cache.mkdir()
            (cache / 'link').symlink_to(outside, target_is_directory=True)
            with self.assertRaises(RuntimeError):
                sync_build_inputs(source, cache)
            self.assertEqual((outside / 'keep.txt').read_text(), 'keep')
            (cache / 'link').unlink()
            (source / 'link').symlink_to(outside / 'keep.txt')
            with self.assertRaises(RuntimeError):
                sync_build_inputs(source, cache)


if __name__ == '__main__':
    unittest.main()
