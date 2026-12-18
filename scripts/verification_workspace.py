# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Disposable verification builds with retained diagnostics, and reusable build caches."""

from contextlib import contextmanager
import os
from pathlib import Path
import shutil
import sys
import tempfile


@contextmanager
def verification_workspace(parent: Path, prefix: str):
    """Keep failed workspaces; retain only top-level logs after successful checks.

    Each invocation builds in isolation. Successful logs overwrite the same names
    in latest-logs, so normal repeated verification does not retain build trees.
    Existing workspaces (including another running check) are never removed.
    """
    parent.mkdir(parents=True, exist_ok=True)
    workspace = Path(tempfile.mkdtemp(prefix=prefix, dir=parent))
    try:
        yield workspace
        logs = parent / "latest-logs"
        if logs.is_symlink():
            raise RuntimeError(f"Refusing symlinked log directory: {logs}")
        logs.mkdir(exist_ok=True)
        for source in workspace.glob("*.log"):
            destination = logs / source.name
            if source.is_symlink() or destination.is_symlink():
                raise RuntimeError(f"Refusing symlinked verification log: {source.name}")
            shutil.copy2(source, destination)
        shutil.rmtree(workspace)
    except BaseException:
        print(f"Verification workspace retained for diagnosis: {workspace}", file=sys.stderr)
        raise
    print(f"Verification build files removed. Latest logs: {logs}")


def sync_build_inputs(source: Path, cache: Path, keep=()):
    """Mirror freshly generated build inputs into a reusable build cache; returns the number of files written.

    A file is written only when its bytes differ, so incremental builds in the cache recompile exactly what the
    generation changed; files and directories the generation no longer writes are removed. `keep` names paths
    relative to `cache` that hold build outputs and stay untouched. Symlinks are refused on both sides and never
    traversed, so the mirror cannot write or delete outside the cache.
    """
    for root in (source, cache):
        if root.is_symlink():
            raise RuntimeError(f"Refusing symlinked build cache path: {root}")
    kept = {Path(path) for path in keep}
    wanted = set()
    written = 0
    for directory, directories, files in os.walk(source):
        relative = Path(directory).relative_to(source)
        for name in directories + files:
            if (Path(directory) / name).is_symlink():
                raise RuntimeError(f"Refusing symlinked build input: {relative / name}")
        for name in files:
            path = relative / name
            wanted.add(path)
            content = (source / path).read_bytes()
            target = cache / path
            if target.is_symlink():
                raise RuntimeError(f"Refusing symlinked build cache file: {path}")
            if target.is_file() and target.read_bytes() == content:
                continue
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(content)
            written += 1
    cache.mkdir(parents=True, exist_ok=True)
    stale_files, directories_seen = [], []
    for directory, directories, files in os.walk(cache):
        relative = Path(directory).relative_to(cache)
        for name in directories + files:
            if (Path(directory) / name).is_symlink():
                raise RuntimeError(f"Refusing symlinked build cache entry: {relative / name}")
        directories[:] = [name for name in directories if relative / name not in kept]
        directories_seen.extend(relative / name for name in directories)
        stale_files.extend(relative / name for name in files if relative / name not in wanted and relative / name not in kept)
    for path in stale_files:
        (cache / path).unlink()
    for path in reversed(directories_seen):
        if not any((cache / path).iterdir()):
            (cache / path).rmdir()
    return written
