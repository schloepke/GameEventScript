#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Remove only known repository build outputs, without following symlinks.

Without options it removes all build outputs (`--artifacts-only`: only `artifacts`). `--stale` removes only what the
owner list scripts/artifacts_layout.py does not name below `artifacts`, plus retained verification workspaces older
than `--max-age-days`; unlisted items changed within `--grace-hours` are listed, not removed, since a person or a
running script may still use them. `--budget` reports the size of `artifacts` and its largest folders and warns above
GES_ARTIFACTS_BUDGET_GB (default 10).
"""

import argparse
import errno
import fnmatch
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time

sys.dont_write_bytecode = True
import artifacts_layout  # noqa: E402

DEFAULT_BUDGET_GB = 10.0
DEFAULT_MAX_AGE_DAYS = 7
DEFAULT_GRACE_HOURS = 24


def tracked_paths(root):
    """Protect versioned content; source archives without Git metadata are supported."""
    if not (root / ".git").exists():
        return set()
    result = subprocess.run(
        ["git", "-C", str(root), "ls-files", "--cached", "-z"],
        check=True, capture_output=True,
    )
    return {os.fsdecode(path) for path in result.stdout.split(b"\0") if path}


def targets(root, artifacts_only, report):
    candidates = []

    def add(path):
        if path.is_symlink():
            report(f"Skip symbolic link: {path.relative_to(root)}")
        elif path.is_dir():
            candidates.append(path)

    add(root / "artifacts")
    if not artifacts_only:
        for name in ("bin", "obj", "TestResults", ".build"):
            add(root / name)
        # The examples build into artifacts, but an editor that opens one of their packages indexes it in its own .build.
        for parent, base, names in (
            ("implementation", "csharp", {"bin", "obj", "TestResults"}),
            ("implementation", "swift", {".build"}),
            ("examples", "", {"bin", "obj", "TestResults", ".build"}),
        ):
            if (root / parent).is_symlink():
                report(f"Skip symbolic link: {parent}")
                continue
            start = root / parent / base if base else root / parent
            if start.is_symlink():
                report(f"Skip symbolic link: {start.relative_to(root)}")
                continue
            for directory, children, _ in os.walk(start, followlinks=False):
                for name in list(children):
                    path = Path(directory) / name
                    if name in names:
                        add(path)
                        children.remove(name)
                    elif path.is_symlink() or name in (".git", "node_modules"):
                        children.remove(name)
    return sorted(candidates)


def logical_size(path):
    """Count file bytes without traversing any directory or file symlink."""
    return size_and_newest(path)[0]


def size_and_newest(path):
    """File bytes and the newest file modification time below `path`, never through a symlink. Directory times are
    ignored, since a file browser that writes .DS_Store changes them; an empty tree has its own time. Raises
    FileNotFoundError when `path` itself no longer exists; files that vanish below it are skipped."""
    path = Path(path)
    status = path.lstat()
    if not path.is_dir() or path.is_symlink():
        return (0 if path.is_symlink() else status.st_size), status.st_mtime
    size, newest = 0, None
    for directory, children, files in os.walk(path, followlinks=False):
        children[:] = [name for name in children if not (Path(directory) / name).is_symlink()]
        for name in files:
            if name in artifacts_layout.SYSTEM_NAMES:
                continue
            item = Path(directory) / name
            try:
                item_status = item.lstat()
            except FileNotFoundError:
                continue
            newest = item_status.st_mtime if newest is None else max(newest, item_status.st_mtime)
            if not item.is_symlink():
                size += item_status.st_size
    return size, (status.st_mtime if newest is None else newest)


def remove_tree(path, report):
    """Retry concurrent directory writes without following links or hiding failures."""
    attempts = 3
    for attempt in range(attempts):
        try:
            shutil.rmtree(path)
            return
        except FileNotFoundError:
            if not os.path.lexists(path):
                return
            raise
        except OSError as error:
            if error.errno not in (errno.ENOTEMPTY, errno.EEXIST):
                raise
            if attempt + 1 == attempts:
                raise RuntimeError(
                    f"Directory remained nonempty after {attempts} attempts: {error}. "
                    "Close Xcode or stop active build/indexing processes and run clean again."
                ) from error
            report(f"Directory changed during cleanup; retry {attempt + 2}/{attempts}: {path}")
            time.sleep(0.1)


def clean(root, *, dry_run=False, artifacts_only=False, tracked=None, report=print):
    if not (root / "AGENTS.md").is_file() or not (root / "implementation").is_dir():
        raise RuntimeError("Not a GameEventScript workspace (AGENTS.md/implementation missing).")
    paths = targets(root, artifacts_only, report)
    tracked = tracked_paths(root) if tracked is None else tracked
    for path in paths:
        relative = path.relative_to(root).as_posix()
        if any(name == relative or name.startswith(relative + "/") for name in tracked):
            raise RuntimeError(f"Refusing to delete tracked content below {relative}; no directories removed.")
    sizes = [logical_size(path) for path in paths]
    removed, errors = [], []
    removed_size = 0
    for path, size in zip(paths, sizes):
        report(f"{'Would remove' if dry_run else 'Remove'}: {path.relative_to(root)} ({size / 1048576:.1f} MiB)")
        if not dry_run:
            try:
                remove_tree(path, report)
            except (OSError, RuntimeError) as error:
                errors.append(f"{path.relative_to(root)}: {error}")
                continue
        removed.append(path)
        removed_size += size
    action = "Would remove" if dry_run else "Removed"
    report(f"{action} {len(removed)} directories, {removed_size / 1048576:.1f} MiB of file data.")
    if errors:
        raise RuntimeError("Could not completely remove:\n" + "\n".join(errors))
    return removed


def matching(directory, pattern):
    """Paths below `directory` that match a `/`-separated fnmatch pattern, never entering a symlink."""
    current = [directory]
    for segment in pattern.split("/"):
        following = []
        for parent in current:
            if parent.is_symlink() or not parent.is_dir():
                continue
            try:
                children = list(parent.iterdir())
            except FileNotFoundError:
                continue  # removed by a concurrent build since it was listed
            following += sorted(child for child in children if fnmatch.fnmatchcase(child.name, segment))
        current = following
    return current


def stale_items(root, *, max_age_days=DEFAULT_MAX_AGE_DAYS, grace_hours=DEFAULT_GRACE_HOURS, now=None, report=print):
    """The stale items below artifacts as (path, size, reason) and the recent unlisted items that are only listed."""
    artifacts = root / "artifacts"
    now = time.time() if now is None else now
    stale, recent = [], []
    if artifacts.is_symlink():
        report("Skip symbolic link: artifacts")
        return stale, recent
    if not artifacts.is_dir():
        return stale, recent

    def consider(path, owner_hint):
        if path.name in artifacts_layout.SYSTEM_NAMES:
            return
        if path.is_symlink():
            report(f"Skip symbolic link: {path.relative_to(root)}")
            return
        try:
            size, newest = size_and_newest(path)
        except FileNotFoundError:
            return  # removed by a concurrent build since it was listed
        if now - newest < grace_hours * 3600:
            recent.append((path, size, owner_hint))
        else:
            stale.append((path, size, owner_hint))

    def workspaces(item, directory):
        for pattern in item.workspaces:
            for path in matching(directory, pattern):
                if path.is_symlink() or not path.is_dir():
                    continue
                try:
                    size, newest = size_and_newest(path)
                except FileNotFoundError:
                    continue
                if now - newest >= max_age_days * 86400:
                    stale.append((path, size, f"workspace older than {max_age_days} days"))

    for child in sorted(artifacts.iterdir()):
        item = artifacts_layout.match(child.name, artifacts_layout.LAYOUT)
        if item is None:
            consider(child, "not in the owner list")
        elif item.keep:
            continue
        elif child.is_symlink():
            report(f"Skip symbolic link: {child.relative_to(root)}")
        elif item.children and child.is_dir():
            try:
                grandchildren = sorted(child.iterdir())
            except FileNotFoundError:
                continue
            for grandchild in grandchildren:
                owned = artifacts_layout.match(grandchild.name, item.children)
                if owned is None:
                    consider(grandchild, f"not in the owner list of {item.name}")
                elif not owned.keep and owned.workspaces and not grandchild.is_symlink():
                    workspaces(owned, grandchild)
        elif item.workspaces and child.is_dir():
            workspaces(item, child)
    return stale, recent


def clean_stale(root, *, dry_run=False, max_age_days=DEFAULT_MAX_AGE_DAYS, grace_hours=DEFAULT_GRACE_HOURS, tracked=None,
                now=None, warn_only=False, report=print):
    """Remove the stale items below artifacts (see stale_items); returns the removed (or, dry, removable) paths."""
    if not (root / "AGENTS.md").is_file() or not (root / "implementation").is_dir():
        raise RuntimeError("Not a GameEventScript workspace (AGENTS.md/implementation missing).")
    stale, recent = stale_items(root, max_age_days=max_age_days, grace_hours=grace_hours, now=now, report=report)
    tracked = tracked_paths(root) if tracked is None else tracked
    for path, _, _ in stale:
        relative = path.relative_to(root).as_posix()
        if any(name == relative or name.startswith(relative + "/") for name in tracked):
            raise RuntimeError(f"Refusing to delete tracked content below {relative}; nothing removed.")
    dry_run = dry_run or warn_only
    if warn_only:
        if stale:
            total = sum(size for _, size, _ in stale)
            report(f"warning: {len(stale)} stale items below artifacts ({total / 1048576:.1f} MiB); "
                   "scripts/clean.sh --stale removes them (scripts/verify.sh full does it first):")
            for path, size, reason in stale:
                report(f"  {path.relative_to(root)} ({size / 1048576:.1f} MiB, {reason})")
        return [path for path, _, _ in stale]
    removed, errors, removed_size = [], [], 0
    for path, size, reason in stale:
        report(f"{'Would remove' if dry_run else 'Remove'}: {path.relative_to(root)} ({size / 1048576:.1f} MiB, {reason})")
        if not dry_run:
            try:
                if path.is_dir() and not path.is_symlink():
                    remove_tree(path, report)
                else:
                    path.unlink()
            except (OSError, RuntimeError) as error:
                errors.append(f"{path.relative_to(root)}: {error}")
                continue
        removed.append(path)
        removed_size += size
    for path, size, reason in recent:
        report(f"Keep (changed within {grace_hours:g} h, {reason}): {path.relative_to(root)} ({size / 1048576:.1f} MiB)")
    action = "Would remove" if dry_run else "Removed"
    report(f"{action} {len(removed)} stale items, {removed_size / 1048576:.1f} MiB of file data.")
    if errors:
        raise RuntimeError("Could not completely remove:\n" + "\n".join(errors))
    return removed


def disk_usage(path):
    """Allocated bytes of a path as `du` counts them, without following symlinks."""
    result = subprocess.run(["du", "-sk", str(path)], capture_output=True, text=True, check=False)
    try:
        return int(result.stdout.split()[0]) * 1024
    except (IndexError, ValueError):
        return 0


def budget_limit(report=print):
    """The budget in GB from GES_ARTIFACTS_BUDGET_GB; a value that is no positive number warns and keeps the default."""
    text = os.environ.get("GES_ARTIFACTS_BUDGET_GB", "").strip()
    if not text:
        return DEFAULT_BUDGET_GB
    try:
        value = float(text)
    except ValueError:
        value = None
    if value is None or not value > 0 or value == float("inf"):
        report(f"warning: GES_ARTIFACTS_BUDGET_GB={text!r} is no positive number of GB; using {DEFAULT_BUDGET_GB:g}")
        return DEFAULT_BUDGET_GB
    return value


def budget(root, *, limit_gb=None, top=8, report=print):
    """Report the size of artifacts and its largest folders; returns True when it is within the budget."""
    if limit_gb is None:
        limit_gb = budget_limit(report)
    artifacts = root / "artifacts"
    if artifacts.is_symlink() or not artifacts.is_dir():
        return True
    sizes = []
    for child in artifacts.iterdir():
        if child.is_symlink() or child.name in artifacts_layout.SYSTEM_NAMES:
            continue
        item = artifacts_layout.match(child.name, artifacts_layout.LAYOUT)
        if item is not None and item.children and child.is_dir():
            sizes += [(grandchild, disk_usage(grandchild)) for grandchild in child.iterdir()
                      if not grandchild.is_symlink() and grandchild.name not in artifacts_layout.SYSTEM_NAMES]
        else:
            sizes.append((child, disk_usage(child)))
    total = sum(size for _, size in sizes)
    within = total <= limit_gb * 1024 ** 3
    prefix = "artifacts" if within else "warning: artifacts"
    report(f"{prefix} uses {total / 1024 ** 3:.1f} GB ({'within' if within else 'above'} the budget of {limit_gb:g} GB, "
           "GES_ARTIFACTS_BUDGET_GB); largest folders:")
    for path, size in sorted(sizes, key=lambda item: -item[1])[:top]:
        report(f"  {size / 1024 ** 3:6.2f} GB  {path.relative_to(root)}")
    return within


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--dry-run", action="store_true", help="List directories and sizes without deleting anything.")
    parser.add_argument("--artifacts-only", action="store_true", help="Remove only the repository's artifacts directory.")
    parser.add_argument("--stale", action="store_true",
                        help="Remove only stale items below artifacts: unlisted in scripts/artifacts_layout.py, or old workspaces.")
    parser.add_argument("--warn", action="store_true", help="With --stale: delete nothing, print a warning if anything is stale.")
    parser.add_argument("--max-age-days", type=float, default=DEFAULT_MAX_AGE_DAYS,
                        help=f"With --stale: age of retained workspaces to remove (default {DEFAULT_MAX_AGE_DAYS}).")
    parser.add_argument("--grace-hours", type=float, default=DEFAULT_GRACE_HOURS,
                        help=f"With --stale: keep unlisted items changed within this time (default {DEFAULT_GRACE_HOURS}).")
    parser.add_argument("--budget", action="store_true",
                        help="Report the size of artifacts and its largest folders; warn above GES_ARTIFACTS_BUDGET_GB.")
    args = parser.parse_args()
    if (args.warn or args.max_age_days != DEFAULT_MAX_AGE_DAYS or args.grace_hours != DEFAULT_GRACE_HOURS) and not args.stale:
        parser.error("--warn, --max-age-days and --grace-hours require --stale")
    if args.stale and args.artifacts_only:
        parser.error("--stale and --artifacts-only exclude each other")
    root = Path(__file__).resolve().parent.parent
    try:
        if args.budget:
            budget(root)
            if not args.stale:
                return 0
        if args.stale:
            clean_stale(root, dry_run=args.dry_run, max_age_days=args.max_age_days, grace_hours=args.grace_hours,
                        warn_only=args.warn)
        else:
            clean(root, dry_run=args.dry_run, artifacts_only=args.artifacts_only)
    except (OSError, RuntimeError, subprocess.CalledProcessError) as error:
        print(f"Clean failed: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
