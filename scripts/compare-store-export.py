#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Require identical store exports (specs/Documents.md#store-exports) from the C# and Swift CLIs.

Each case of conformance/fixtures/StoreExport runs `ges store export` in both CLIs. Both must write the same bytes, or
fail with the same exit code and the same ordered error codes. The complete export of the fixture must also equal the
checked-in export.json, which the TypeScript client's static store test reads; --update rewrites it from the C# CLI after
a deliberate change. --self-test qualifies the comparison with negative controls.
"""
import argparse
from pathlib import Path
import re
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
SWIFT_CLI = ROOT / "artifacts/swift/packages/debug/ges"
CSHARP_CLI = ROOT / "artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"
FIXTURE = ROOT / "conformance/fixtures/StoreExport"
GOLDEN = FIXTURE / "export.json"
SCHEMAS = ["--schema", "../SchemaGeneration/stores.gess", "--schema", "extra.gess"]
TIMEOUT_SECONDS = 60
CODE = re.compile(r"error ([a-z]+\.[A-Za-z]+)")

# (name, arguments): the complete export first, then selections, failures and usage errors.
CASES = (
    ("all", ["fleet.gesd", "crew.gesd", *SCHEMAS]),
    ("json", ["crew.gesd", "fleet.gesd", *SCHEMAS, "--format", "json"]),
    ("crew", ["crew.gesd", *SCHEMAS]),
    ("slots", ["crew.gesd", *SCHEMAS, "--store", "@Slot", "--store", "@Crew"]),
    ("hulls", ["fleet.gesd", *SCHEMAS, "--store", "@Hull"]),
    ("unpinned", ["fleet.gesd", *SCHEMAS, "--store", "@Unit"]),
    ("unknown-type", ["fleet.gesd", "--schema", "extra.gess"]),
    ("missing-file", ["absent.gesd", *SCHEMAS]),
    ("no-store", ["hulls/heavy.gesd", *SCHEMAS]),
    ("no-schema", ["fleet.gesd"]),
    ("format", ["fleet.gesd", *SCHEMAS, "--format", "binary"]),
    ("program", ["fleet.gesd", *SCHEMAS, "--program", "a.ges"]),
)


def outcome(result):
    """What a run is compared by: the output bytes of a success, or the exit code and ordered error codes of a failure."""
    if result.returncode == 0:
        return ("ok", result.stdout)
    return ("error", result.returncode, tuple(CODE.findall(result.stderr.decode("utf-8", "replace"))))


def difference(csharp, swift):
    """None when both ports agree, otherwise a short description."""
    if csharp == swift:
        return None
    if csharp[0] == "ok" and swift[0] == "ok":
        left, right = csharp[1], swift[1]
        position = next((index for index, (a, b) in enumerate(zip(left, right)) if a != b), min(len(left), len(right)))
        return f"outputs differ at byte {position}: C# {left[position:position + 40]!r}, Swift {right[position:position + 40]!r}"
    return f"C# {csharp if csharp[0] == 'error' else 'succeeds'}, Swift {swift if swift[0] == 'error' else 'succeeds'}"


def run(command, arguments):
    return subprocess.run([*command, "store", "export", *arguments], cwd=FIXTURE, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)


def self_test():
    ok = subprocess.CompletedProcess([], 0, b'{"stores":[],"version":1}\n', b"")
    other = subprocess.CompletedProcess([], 0, b'{"stores":[ ],"version":1}\n', b"")
    failed = subprocess.CompletedProcess([], 1, b"", b"a.gesd(2,1): error store.duplicateId: x\na.gesd(3,1): error store.invalidId: y\n")
    reordered = subprocess.CompletedProcess([], 1, b"", b"a.gesd(3,1): error store.invalidId: y\na.gesd(2,1): error store.duplicateId: x\n")
    usage = subprocess.CompletedProcess([], 2, b"", b"error cli.usage: x\n")
    assert difference(outcome(ok), outcome(ok)) is None
    assert difference(outcome(failed), outcome(failed)) is None
    assert "byte 11" in difference(outcome(ok), outcome(other))
    assert difference(outcome(ok), outcome(failed))
    assert difference(outcome(failed), outcome(reordered))
    assert difference(outcome(failed), outcome(usage))
    shorter = subprocess.CompletedProcess([], 0, b'{"stores":[],"version":1}', b"")
    assert difference(outcome(ok), outcome(shorter))
    assert CASES[0][0] == "all" and GOLDEN.is_file()
    print("Store export comparison controls passed.")


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--csharp", type=Path, default=CSHARP_CLI)
    parser.add_argument("--swift", type=Path, default=SWIFT_CLI)
    parser.add_argument("--update", action="store_true", help="rewrite export.json from the C# CLI")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return
    for path in (args.csharp, args.swift):
        if not path.is_file():
            sys.exit(f"Missing CLI {path}; build both CLIs first (scripts/test-swift.sh builds them).")
    csharp, swift = ["dotnet", str(args.csharp)], [str(args.swift)]
    differences = []
    for name, arguments in CASES:
        runs = [run(command, arguments) for command in (csharp, swift)]
        found = difference(outcome(runs[0]), outcome(runs[1]))
        if found:
            differences.append(f"{name}: {found}")
        if name == "all":
            if runs[0].returncode != 0:
                differences.append(f"all: the C# CLI fails: {runs[0].stderr.decode('utf-8', 'replace').strip()}")
            elif args.update:
                GOLDEN.write_bytes(runs[0].stdout)
            elif GOLDEN.read_bytes() != runs[0].stdout:
                differences.append(f"{GOLDEN.relative_to(ROOT)} is not current; run {Path(__file__).name} --update after a deliberate change")
        elif name in ("json", "crew", "slots", "hulls") and runs[0].returncode != 0:
            differences.append(f"{name}: the C# CLI fails: {runs[0].stderr.decode('utf-8', 'replace').strip()}")
    for line in differences:
        print(line, file=sys.stderr)
    if differences:
        sys.exit(1)
    print(f"Store exports agree in {len(CASES)} cases; {GOLDEN.relative_to(ROOT)} is current.")


if __name__ == "__main__":
    main()
