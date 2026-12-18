#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Per-step wall times of the verification scripts (used through scripts/step-timing.sh).

`begin <directory> <name>` starts an empty record `<directory>/<name>-timing.tsv` and prints its path; `now` prints the
current time; `record <file> <start> <status> <group> <label>` appends one finished step; `report <file> <status>`
prints the steps sorted by start with the total and writes the table beside the record as `<name>-timing.txt`.
Timing never changes what runs: errors here are reported and ignored by the shell helper.
"""

from pathlib import Path
import sys
import time

# Labels starting with these words compile; every other step runs or tests. `dotnet run` and `swift test` without
# a separate build step report compilation and execution together.
COMPILE_PREFIXES = ("swift build", "dotnet build", "tsc", "esbuild")


def refuse_symlink(path: Path) -> None:
    if path.is_symlink():
        raise SystemExit(f"Refusing symlinked timing path: {path}")


def begin(directory: str, name: str) -> None:
    logs = Path(directory)
    refuse_symlink(logs)
    logs.mkdir(parents=True, exist_ok=True)
    records = logs / f"{name}-timing.tsv"
    refuse_symlink(records)
    records.write_text(f"#begin\t{time.time():.3f}\n", encoding="utf-8")
    print(records)


def record(file: str, start: str, status: str, group: str, label: str) -> None:
    path = Path(file)
    refuse_symlink(path)
    label = label.replace("\t", " ").replace("\n", " ")
    with path.open("a", encoding="utf-8") as output:
        output.write(f"{start}\t{time.time():.3f}\t{status}\t{group}\t{label}\n")


def read(path: Path):
    begun = None
    steps = []
    for line in path.read_text(encoding="utf-8").splitlines():
        fields = line.split("\t")
        if fields[0] == "#begin":
            begun = float(fields[1])
        elif len(fields) == 5:
            steps.append((float(fields[0]), float(fields[1]), int(fields[2]), fields[3], fields[4]))
    steps.sort(key=lambda step: step[0])
    return begun if begun is not None else (steps[0][0] if steps else time.time()), steps


def minutes(seconds: float) -> str:
    return f"{seconds:8.1f} s" if seconds < 60 else f"{seconds:8.1f} s ({seconds / 60:.1f} min)"


def report(file: str, status: str) -> None:
    path = Path(file)
    begun, steps = read(path)
    total = time.time() - begun
    width = max([len(step[3]) for step in steps] + [5])
    lines = [f"Step timing of {path.name.removesuffix('-timing.tsv')} (exit {status})",
             f"{'start':>9}  {'time':>9}  {'group':<{width}}  step"]
    for start, end, code, group, label in steps:
        # A nonzero exit is not always a failure: the TypeScript script accepts runner exit 3 after checking the skips.
        status_text = f"  (exit {code})" if code else ""
        lines.append(f"{start - begun:8.1f}s  {end - start:8.1f}s  {group:<{width}}  {label}{status_text}")
    groups = {}
    for start, end, _, group, label in steps:
        compile_time, other, first, last = groups.get(group, (0.0, 0.0, start, end))
        if label.startswith(COMPILE_PREFIXES):
            compile_time += end - start
        else:
            other += end - start
        groups[group] = (compile_time, other, min(first, start), max(last, end))
    lines.append("")
    for group, (compile_time, other, first, last) in groups.items():
        # Groups that run in parallel (test-swift.sh without a part) overlap, so each also shows its own wall span.
        lines.append(f"{group or 'steps'}: {minutes(compile_time + other)}  (compile {compile_time:.1f} s, "
                     f"test/run {other:.1f} s; wall {first - begun:.1f}–{last - begun:.1f} s)")
    measured = sum(end - start for start, end, *_ in steps)
    lines.append(f"Total: {minutes(total)} wall, {measured:.1f} s in {len(steps)} timed steps")
    text = "\n".join(lines) + "\n"
    print(text, end="", file=sys.stderr)
    table = path.with_name(path.name.removesuffix(".tsv") + ".txt")
    refuse_symlink(table)
    table.write_text(text, encoding="utf-8")
    print(f"Step timing written to {table}", file=sys.stderr)


def main(arguments) -> None:
    command = arguments[0] if arguments else ""
    if command == "now" and len(arguments) == 1:
        print(f"{time.time():.3f}")
    elif command == "begin" and len(arguments) == 3:
        begin(*arguments[1:])
    elif command == "record" and len(arguments) == 6:
        record(*arguments[1:])
    elif command == "report" and len(arguments) == 3:
        report(*arguments[1:])
    else:
        raise SystemExit("usage: step_timing.py now | begin DIR NAME | record FILE START STATUS GROUP LABEL"
                         " | report FILE STATUS")


if __name__ == "__main__":
    main(sys.argv[1:])
