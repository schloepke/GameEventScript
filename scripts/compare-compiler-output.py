#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Compile every source program of the shared corpus with the C# and Swift CLIs and compare the .gesb bytes.

Both compilers must produce byte-identical Programs for the same sources and debug options. Only the
BuildMetadata section differs by design, because it names the producing implementation; every other section
is compared byte for byte. The findings of a program, errors and warnings in one list, must match in order, severity, source,
start, end and code (specs/Diagnostics.md#order-of-the-findings), whether both compile or both reject it; the texts of warnings and
of undeclared extensions and unknown messages must match too. A rejection counts only when the CLI exits with 1 and reports
compiler errors; a crash, timeout, CLI error, silent failure or a violated invariant of the compiler is a process failure and always a difference.
A program that only one compiler accepts, that compiles to different bytes or sections in a different order,
or whose findings differ, is a difference. Checked-in example binaries must also match
a fresh C# compilation of their source without debug information. Differences are ratcheted against
scripts/compiler-output-baseline.txt: a new or resolved difference fails until the baseline is regenerated
with --update-baseline. The handle types and schemas of a case reach both CLIs as --schema, --import and --open. A case without
either imports the declarations of the Conformance environment, and it and a case with handle types the modules that GES ships, as in
the adapters. `messages` of its compile options reaches them as --messages; without it messages are judged as warnings, so that their
texts are compared for the whole corpus. What the CLIs have no option for, the access marks and enumerable types of a case, is not compared: the summary counts
the programs whose expected outcome depends on it. --limits adds generated programs just below and just above each numeric limit of the format
(specs/BinaryFormat.md#numeric-limits), whose expected outcome stands here, and dumps the largest with both CLIs; it also compiles one program
with every expression form and body at the nesting limit (nesting_sources.py), in Swift on a stack of 512 KB. Reports and workspaces stay below artifacts/compiler-comparison.
"""

import argparse
import importlib.util
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "scripts"))
import nesting_sources  # noqa: E402

WORK = ROOT / "artifacts" / "compiler-comparison"
SWIFT_CLI = ROOT / "artifacts/swift/packages/debug/ges"
CSHARP_CLI = ROOT / "artifacts/csharp/tool/bin/Release/net8.0/GameEventScript.Tool.dll"
BASELINE = ROOT / "scripts" / "compiler-output-baseline.txt"
SECTION_NAMES = {0: "header", 0x01: "metadata", 0x02: "strings", 0x03: "indexLists", 0x04: "bindings", 0x10: "code",
                 0x20: "debugSymbols", 0x21: "sourceMap", 0x22: "sourceArchive"}


BUILD_METADATA = 0x0030


def sections(data):
    """Section type and raw bytes in file order; the header's FileSize is excluded, as it covers BuildMetadata."""
    if data[:4] != b"GESB" or len(data) < 16:
        raise ValueError("not a .gesb file")
    result = [(0, data[:12])]
    offset = struct.unpack_from("<I", data, 8)[0]
    while offset < len(data):
        kind, _, _, _, length = struct.unpack_from("<HHHHI", data, offset)
        result.append((kind, data[offset:offset + 12 + length]))
        offset += 12 + length
    return result


def comparable(data):
    """Every section except the implementation-specific BuildMetadata."""
    return [section for section in sections(data) if section[0] != BUILD_METADATA]


def differing_sections(left, right):
    """Names of the comparable sections whose bytes differ or that only one Program contains, plus sectionOrder
    when the sections both contain appear in a different order or a different number of times."""
    first, second = comparable(left), comparable(right)
    a, b = dict(first), dict(second)
    names = {SECTION_NAMES.get(kind, f"0x{kind:04x}") for kind in set(a) | set(b) if a.get(kind) != b.get(kind)}
    shared = set(a) & set(b)
    if [kind for kind, _ in first if kind in shared] != [kind for kind, _ in second if kind in shared]:
        names.add("sectionOrder")
    return sorted(names)


def programs(requests):
    """Unique (sources, debug) programs of the corpus, each with the first case ID that uses it."""
    unique = {}
    for case in requests["cases"]:
        if case.get("kind") in ("editing", "formatting"):
            continue  # Texts that somebody is writing or formats; the mutants compare broken sources.
        groups = {}
        for source in case.get("sources", []):
            groups.setdefault(source.get("program", "main"), []).append((source["name"], source["text"]))
        debug = bool((case.get("compile") or {}).get("debugInfo", ["debugSymbols"]))
        for name, sources in groups.items():
            program = {"case": case["id"], "program": name, "sources": sources, "debug": debug, "rejects": case.get("kind") == "compileError"}
            program["setup"] = case_setup(case)
            if "messages" in (case.get("compile") or {}):
                program["messages"] = case["compile"]["messages"]
            unique.setdefault(program_key(program), program)
    return unique


# What a case without schemas of its own compiles with (specs/Conformance/Environment.md), and the modules that GES ships.
ENVIRONMENT = ROOT / "conformance/fixtures/Environment/environment.gess"
MODULES = ["ges.geometry", "ges.host"]
HANDLE_TYPE = re.compile(r"^\s*(?:\w+\s+)*?handle\s+@(\w+)", re.M)


def case_setup(case):
    """What a case gives its compiler beside the sources. `marks` holds what no CLI option expresses."""
    handles = case.get("handles")
    if handles:
        if case.get("schemas") or case.get("imports"):
            raise ValueError(f"{case['id']}: handles beside an import setup have no equal CLI options")
        marks = {field: handles[field] for field in ("access", "enumerable") if handles.get(field)}
        types = ["@" + name for text in handles["schemas"] for name in HANDLE_TYPE.findall(text)]
        return {"schemas": handles["schemas"], "imports": types + MODULES, "open": None} | ({"marks": marks} if marks else {})
    if case.get("schemas") or case.get("imports"):
        return {"schemas": case.get("schemas") or [], "imports": case["imports"], "open": case.get("open")}
    return {"schemas": [ENVIRONMENT.read_text(encoding="utf-8")], "imports": ["conformance.environment"] + MODULES, "open": None}


def uncovered(program, result):
    """Why the run of a program does not show what its case compiles, although both CLIs agree, or None."""
    marks = program.get("setup", {}).get("marks", {})
    if "enumerable" in marks:
        return "warnings of enumerable types"
    if "access" in marks and program["rejects"]:
        return "rejection with access marks"
    if result["verdict"] == "both-rejected" and not program["rejects"]:
        return "unexpected rejection"
    return "rejection without an option" if result["verdict"] == "identical" and program["rejects"] else None


def coverage(unique, results):
    """Records why a result is uncovered and sums up how many programs had a setup and how many remain uncovered."""
    reasons = {}
    for program, result in zip(unique.values(), results):
        result["uncovered"] = uncovered(program, result)
        if result["uncovered"]:
            reasons[result["uncovered"]] = reasons.get(result["uncovered"], 0) + 1
    detail = ", ".join(f"{reason} {count}" for reason, count in sorted(reasons.items()))
    environment = sum(program["setup"]["imports"][:1] == ["conformance.environment"] for program in unique.values())
    return f"{len(unique) - environment} programs with a setup of their own; {sum(reasons.values())} programs not covered as their case sets them up" + (f": {detail}" if detail else "")


def program_key(program):
    """Identity of what is compiled: the sources, the debug option and, where it has them, the import setup and how messages are judged."""
    parts = [program["sources"], program["debug"]] + [program[part] for part in ("setup", "messages") if part in program]
    return hashlib.sha256(json.dumps(parts).encode("utf-8")).hexdigest()


def import_arguments(program, directory):
    """The --schema, --import and --open options of a case's import setup, whose schemas are written to the directory."""
    setup = program.get("setup")
    if setup is None:
        return []
    arguments = []
    for index, text in enumerate(setup["schemas"], 1):
        (directory / f"schemas-{index}.gess").write_text(text, encoding="utf-8")
        arguments += ["--schema", f"schemas-{index}.gess"]
    # An empty text imports nothing; without the option every handle type would be imported.
    for text in setup["imports"] or [""]:
        arguments += ["--import", text]
    if setup["open"] is not None:
        # An empty text opens nothing.
        for text in setup["open"] or [""]:
            arguments += ["--open", text]
    return arguments


# One finding of the CLI with --ranges: source, (line,column,endLine,endColumn) where it has a place, severity, code and text. Both CLIs
# append context of their own to a text: the position in C#, the program or symbol in Swift.
FINDING = re.compile(r"^(?P<source>.*?)(?:\((?P<start>\d+,\d*),(?P<end>\d*,\d*)\))?: (?P<severity>error|warning) (?P<code>[a-z]+\.[A-Za-z0-9.]+): "
                     r"(?P<text>.*?)(?: \(line \d+, col \d+\)| \[[a-z]+=[^\]]*\])?\r?$", re.M)


SUGGESTING = ("validate.undeclaredExtension", "validate.unreachableHandler", "validate.undeliverableSend")


def findings(stderr):
    """Ordered (source, start, end, severity, code) of every reported finding. The texts are those of each implementation, except of a
    warning, of an undeclared extension and of a message nobody sends or takes, whose closest declaration both ports have to find: these
    stand behind the code."""
    return [(Path(m["source"]).name, m["start"], m["end"], m["severity"],
             f"{m['code']}: {m['text']}" if m["severity"] == "warning" or m["code"] in SUGGESTING else m["code"])
            for m in FINDING.finditer(stderr)]


COMPILER_PHASES = ("parse.", "validate.", "compile.")
INVARIANT = "compile.invariantViolation"
TIMEOUT_SECONDS = 60


def outcome(returncode, output, found):
    """Classifies one compiler run: ("compiled", output), ("rejected", findings) for a regular compiler rejection,
    or ("failed", reason) for anything else, such as a crash, a CLI error, a rejection without compiler errors or a
    violated invariant, so that two failing processes never count as agreeing rejections."""
    if returncode == 0:
        return ("compiled", output) if output is not None else ("failed", "exit 0 without output")
    errors = [item[4] for item in found if item[3] == "error"]
    if returncode == 1 and errors and all(code.startswith(COMPILER_PHASES) and code != INVARIANT for code in errors):
        return "rejected", found
    codes = ",".join(errors) or "no compiler errors"
    return "failed", f"exit {returncode}: {codes}"


def compile_with(command, directory, program, label):
    """Compile one program and classify the run (see outcome)."""
    output = directory / f"{label}.gesb"
    arguments = [*command, "compile", *[source for source, _ in program["sources"]], "-o", str(output), "-q", "--ranges"]
    if not program["debug"]:
        arguments.append("--no-debug")
    arguments += import_arguments(program, directory)
    if "messages" in program:
        arguments += ["--messages", program["messages"]]
    try:
        result = subprocess.run(arguments, cwd=directory, capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
    except subprocess.TimeoutExpired:
        return "failed", f"timeout after {TIMEOUT_SECONDS}s"
    report = result.stderr.decode("utf-8", errors="replace")
    found = findings(report)
    return outcome(result.returncode, (output.read_bytes(), found) if output.exists() else None, found)


def compare(key, program, csharp, swift):
    directory = WORK / "programs" / (key if key.startswith("limit-") else key[:16])
    if directory.exists():
        shutil.rmtree(directory)
    directory.mkdir(parents=True)
    for name, text in program["sources"]:
        (directory / name).write_text(text, encoding="utf-8")
    (left_kind, left), (right_kind, right) = compile_with(csharp, directory, program, "csharp"), compile_with(swift, directory, program, "swift")
    verdict = run_verdict(left_kind, left, right_kind, right)
    if verdict in ("identical", "both-rejected"):
        shutil.rmtree(directory)
    shown = {"csharp": left[1] if left_kind == "compiled" else left, "swift": right[1] if right_kind == "compiled" else right}
    details = shown if verdict in ("diagnostics", "positions", "warnings") or verdict.endswith("failed") else None
    return {"case": program["case"], "program": program["program"], "debug": program["debug"], "verdict": verdict, "workspace": str(directory),
            "diagnostics": details, "rejection": left if left_kind == "rejected" else [],
            "warnings": len(left[1]) if left_kind == "compiled" else 0}


def run_verdict(left_kind, left, right_kind, right):
    """Verdict for the C# (left) and Swift (right) outcomes of one program."""
    if "failed" in (left_kind, right_kind):
        return "both-failed" if left_kind == right_kind else ("csharp-failed" if left_kind == "failed" else "swift-failed")
    if left_kind == right_kind == "rejected":
        return rejection_verdict(left, right)
    if left_kind != right_kind:
        return "csharp-only" if right_kind == "rejected" else "swift-only"
    differing = differing_sections(left[0], right[0])
    if differing:
        return "different:" + ",".join(differing)
    return "identical" if left[1] == right[1] else "warnings"


def rejection_verdict(left, right):
    """Both compilers rejected the program: equal ordered findings agree; otherwise severities and codes or only positions differ."""
    if left == right:
        return "both-rejected"
    return "diagnostics" if [item[3:] for item in left] != [item[3:] for item in right] else "positions"


def baseline_line(result):
    return "\t".join([result["case"], result["program"], "debug" if result["debug"] else "nodebug", result["verdict"]])


def ratchet(results, baseline):
    """(new differences, resolved baseline entries) of this run."""
    current = {baseline_line(result) for result in results if result["verdict"] not in ("identical", "both-rejected")}
    return sorted(current - baseline), sorted(baseline - current)


def differing(line):
    """Program key and differing section names of a baseline line."""
    case, program, debug, verdict = line.split("\t")
    names = set(verdict.split(":", 1)[1].split(",")) if verdict.startswith("different:") else {verdict}
    return (case, program, debug), names


def regressions(new, resolved):
    """New lines that are not a strict improvement of the resolved line for the same program."""
    previous = dict(differing(line) for line in resolved)
    return [line for line in new if not (lambda key, names: key in previous and names < previous[key])(*differing(line))]


def warned(results):
    """How many warnings of how many programs were compared."""
    counts = [result["warnings"] for result in results if result["warnings"]]
    return f"{sum(counts)} warnings in {len(counts)} compiled programs"


def summarize(results):
    counts = {}
    for result in results:
        counts[result["verdict"]] = counts.get(result["verdict"], 0) + 1
    return counts


def example_programs(root):
    """Tracked example binaries with their single source; untracked local compilations are not examples."""
    tracked = subprocess.run(["git", "ls-files", "-z", "--", "examples/*.gesb"], cwd=root, capture_output=True, check=True).stdout.decode("utf-8").split("\0")
    binaries = [root / name for name in sorted(tracked) if name]
    return [(path, path.with_suffix(".ges")) for path in binaries if path.with_suffix(".ges").exists()]


def stale_examples(examples, compile_source, root=ROOT):
    """Example binaries whose comparable sections differ from compiling their source again; BuildMetadata is ignored,
    so binaries written before it existed stay current. `compile_source` returns the bytes, or None and the reason."""
    stale = []
    for binary, source in examples:
        fresh, reason = compile_source(source)
        differing = differing_sections(binary.read_bytes(), fresh) if fresh is not None else [f"compile failed ({reason})"]
        if differing:
            stale.append(f"{binary.relative_to(root).as_posix()}: {','.join(differing)}")
    return stale


def compile_example(command, source):
    output = WORK / "examples" / (source.stem + ".gesb")
    output.parent.mkdir(parents=True, exist_ok=True)
    result = subprocess.run([*command, "compile", source.name, "-o", str(output), "-q", "--no-debug"], cwd=source.parent,
                            capture_output=True, check=False, timeout=TIMEOUT_SECONDS)
    if result.returncode == 0 and output.exists():
        return output.read_bytes(), None
    lines = result.stderr.decode("utf-8", errors="replace").strip().splitlines()
    return None, lines[-1] if lines else f"exit {result.returncode}"


def report_stale_examples(args):
    """Reports tracked example binaries that no longer match their source; 1 when any is stale."""
    stale = stale_examples(example_programs(ROOT), lambda source: compile_example(["dotnet", str(args.csharp)], source), ROOT)
    for line in stale:
        print(f"stale example binary: {line}")
    if stale:
        print("Recompile each listed example with `dotnet ges compile <source> -o <binary> --no-debug`.")
        return 1
    return 0


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--swift", type=Path, default=SWIFT_CLI, help="Swift ges executable")
    parser.add_argument("--csharp", type=Path, default=CSHARP_CLI, help="C# GameEventScript.Tool.dll")
    parser.add_argument("--kind", default="supported", help="Corpus kind filter passed to the runner")
    parser.add_argument("--update-baseline", action="store_true", help="Record the current differences as the baseline")
    parser.add_argument("--mutants", type=int, default=0,
                        help="Also compile this many seeded mutants of single-source corpus programs; every one must compile or fail alike")
    parser.add_argument("--limits", action="store_true", help="Also compile the generated programs at the numeric limits of the format")
    args = parser.parse_args(argv)
    for path in (args.swift, args.csharp):
        if not path.exists():
            parser.error(f"missing compiler CLI {path}; build both tools first")
    WORK.mkdir(parents=True, exist_ok=True)
    requests_path = WORK / "requests.json"
    subprocess.run([sys.executable, "conformance/runner/main.py", "requests", "--kind", args.kind, "--output", str(requests_path)],
                   cwd=ROOT, check=True, stdout=subprocess.DEVNULL)
    unique = programs(json.loads(requests_path.read_text(encoding="utf-8")))
    with ThreadPoolExecutor(max_workers=os.cpu_count() or 4) as pool:
        results = list(pool.map(lambda item: compare(item[0], item[1], ["dotnet", str(args.csharp)], [str(args.swift)]), unique.items()))
    counts = summarize(results)
    covered = coverage(unique, results)
    (WORK / "report.json").write_text(json.dumps({"counts": counts, "results": results}, indent=1) + "\n", encoding="utf-8")
    identical = counts.get("identical", 0)
    rejected = counts.get("both-rejected", 0)
    print(f"{len(results)} programs: identical {identical}, both rejected {rejected}, different {len(results) - identical - rejected}; {warned(results)}")
    print(covered)
    lines = BASELINE.read_text(encoding="utf-8").splitlines() if BASELINE.exists() else []
    baseline = {line for line in lines if line and not line.startswith("#")}
    if args.update_baseline:
        current = sorted({baseline_line(result) for result in results if result["verdict"] not in ("identical", "both-rejected")})
        BASELINE.write_text("# case\tprogram\tdebug\tverdict; regenerate with scripts/compare-compiler-output.py --update-baseline\n"
                            + "".join(line + "\n" for line in current), encoding="utf-8")
        print(f"Wrote {len(current)} baseline entries to {BASELINE}")
        return report_stale_examples(args)
    new, resolved = ratchet(results, baseline)
    worse = set(regressions(new, resolved))
    for line in new:
        print(f"{'new difference' if line in worse else 'improved difference'}: {line}")
    for line in resolved:
        print(f"resolved difference still in baseline: {line}")
    if new or resolved:
        print(f"{len(worse)} new or worse, {len(new) - len(worse)} improved, {len(resolved)} baseline entries changed.")
    if new or resolved:
        print("Fix the compiler, or run scripts/compare-compiler-output.py --update-baseline after a deliberate change.")
    else:
        print(f"Compiler output verified ({len(baseline)} baselined differences remain).")
    examples = report_stale_examples(args)
    mutants = compare_mutants(unique, results, args) if args.mutants else 0
    limits = compare_limits(args) if args.limits else 0
    return 1 if new or resolved or mutants or limits else examples


def limit_programs():
    """(name, source, line and column of the expected numericLimitExceeded or None) of programs on both sides of each limit.
    Every source starts with a small handler, whose code is the last in the Program: handlers stand in the order of their names."""
    start = "module limits\n\non First(x) {\n  emit B(x)\n}\n\n"  # 3 instructions
    program, last, here = (1, 1), (3, 1), (7, 1)

    def handler(body, parameters="x"):
        return f"on A({parameters}) {{\n{body}}}\n"

    def arguments(count, prefix="_ p"):
        return ", ".join(f"{prefix}{index}" for index in range(count))

    def lets(count):
        return "".join(f"  let v{index} be 1\n" for index in range(count))

    def pairs(count):  # sends whose two labels and two registers are a pair of 300 each, so few texts and many lists
        return handler("".join(f"  emit B(a{index // 300}: p{index // 300}, b{index % 300}: p{index % 300})\n" for index in range(count)), arguments(300, "p"))

    def texts(count):
        return handler("".join(f"  emit B{index}(a{index}: x)\n" for index in range(count)))

    def called(count):
        return handler("  emit B(h(p0))\n", arguments(40000)) + f"function h(_ x) {{\n{lets(count)}  return x\n}}\n"

    def symbols(count):
        return handler("", arguments(count)) + f"on C({arguments(count)}) {{\n}}\n"

    def store(body, bound=1):
        return f"record :S as {{ items: :List(:Number) max {bound} }}\nhandle @X of :S with id :Number integer between 1 and 10\n" + handler(body)

    def append(bound):
        return store("  transaction {\n    append x to @X(1).items\n  }\n", bound)

    def watch(index):
        return store("  emit on change of @X(1) as w B(" + "".join(f"a{argument}: 1, " for argument in range(index)) + "c: w)\n")

    handles = "record :S as { v: :Number }\n" + "".join(f"handle @X{index} of :S with id :Number integer between 1 and 10\n" for index in range(33000))
    comparison = "  if x + 1 > 3 { emit B(x) }\n"  # 7 instructions before the optimizer, 6 after it
    cases = [
        ("instructions", handler("  emit B(x)\n" * 65530), None), ("instructions-above", handler("  emit B(x)\n" * 65531), last),
        ("optimized", handler(comparison * 10921), None), ("optimized-above", handler(comparison * 10922), last),
        ("registers", handler("", arguments(65535)), None), ("registers-above", handler("", arguments(65536)), here),
        ("locals", handler(lets(32767)), None), ("locals-above", handler(lets(32768)), here),
        ("called-registers", called(25533), None), ("called-registers-above", called(25534), here),
        ("symbols", symbols(32767), None), ("symbols-above", symbols(32768), (9, 1)),
        ("bindings-above", handles + pairs(32600), program),
        ("texts", texts(32764), None), ("texts-above", texts(32765), program),
        ("lists", pairs(32765), None), ("lists-above", pairs(32766), here),
        ("append-bound", append(65535), None), ("append-bound-above", append(65536), (11, 5)),
        ("watch-argument", watch(254), None), ("watch-argument-above", watch(255), (10, 3)),
    ]
    return [(name, start + source, position) for name, source, position in cases] + [("nesting", nesting_sources.program(), None)]


# The limits that one declaration or statement alone passes, which the validation reports.
VALIDATED_LIMITS = ("append-bound-above", "watch-argument-above")


def limit_failure(name, position, result):
    """Why a limit program is wrong, or None: both compilers must agree, and on the expected outcome."""
    if result["verdict"] not in ("identical", "both-rejected"):
        return f"{result['verdict']} {result['workspace']}"
    code = ("validate" if name in VALIDATED_LIMITS else "compile") + ".numericLimitExceeded"
    expected = [] if position is None else [("limit.ges", f"{position[0]},{position[1]}", "error", code)]
    found = [(source, start, severity, code) for source, start, _, severity, code in result["rejection"]]
    return None if found == expected else f"expected {expected or 'a Program'}, got {result['rejection'] or 'a Program'}"


# The limit programs whose GESA text both CLIs must also print alike in time: many lines, locals and symbols.
DUMPED_LIMITS = ("locals", "texts")


def dump_failure(args, source):
    """Why the dump of a limit program is wrong, or None. A dump whose time grows with the square of the program, as both did,
    runs into the timeout."""
    directory = WORK / "programs" / f"dump-{hashlib.sha256(source.encode('utf-8')).hexdigest()[:16]}"
    shutil.rmtree(directory, ignore_errors=True)
    directory.mkdir(parents=True)
    (directory / "limit.ges").write_text(source, encoding="utf-8")
    csharp = ["dotnet", str(args.csharp)]
    try:
        subprocess.run([*csharp, "compile", "limit.ges", "-q", "--messages", "off"], cwd=directory, check=True, capture_output=True, timeout=TIMEOUT_SECONDS)
        texts = [subprocess.run([*command, "dump", "limit.gesb"], cwd=directory, check=True, capture_output=True, timeout=TIMEOUT_SECONDS).stdout
                 for command in (csharp, [str(args.swift)])]
    except subprocess.SubprocessError as error:
        return f"dump: {error}"
    if texts[0] != texts[1] or not texts[0]:
        return f"the dumps of both CLIs differ {directory}"
    shutil.rmtree(directory)
    return None


def compare_limits(args):
    """Both compilers must give identical bytes just below each numeric limit and the expected diagnostic just above it, and
    both CLIs the same dump of the largest programs."""
    def run(case):
        name, source, position = case
        # A source at the nesting limit compiles on the stack of a Swift concurrency thread.
        swift = ["/bin/sh", "-c", 'ulimit -s 512; exec "$@"', "sh", str(args.swift)] if name == "nesting" else [str(args.swift)]
        # Without debug symbols, whose limit the names of so many arguments would pass first.
        debug = not name.startswith("registers")
        result = compare(f"limit-{name}", {"case": f"limit/{name}", "program": "main", "sources": [("limit.ges", source)], "debug": debug, "messages": "off"},
                         ["dotnet", str(args.csharp)], swift)
        return name, limit_failure(name, position, result) or (dump_failure(args, source) if name in DUMPED_LIMITS else None)

    cases = limit_programs()
    with ThreadPoolExecutor(max_workers=os.cpu_count() or 4) as pool:
        failures = [(name, failure) for name, failure in pool.map(run, cases) if failure]
    for name, failure in failures:
        print(f"limit {name}: {failure}")
    print(f"{len(cases)} limit programs: {len(cases) - len(failures)} as expected, {len(failures)} wrong.")
    return 1 if failures else 0


EXTENSION_NAME = re.compile(r"(?<![\w:])(:[a-z][a-z0-9]*(?:\.[A-Za-z][A-Za-z0-9]*)+)(\(\s*[a-z_]\w*:)?")


def mutate_extension(text, rng):
    """Changes the name or the first label of one extension call, test or import: a letter, a segment, or the name of another call of the
    source, so that the finding of a call no declaration has, its closest declaration and its place are compared."""
    found = list(EXTENSION_NAME.finditer(text))
    match = rng.choice(found)
    name, label = match.group(1), match.group(2) or ""
    segments = name[1:].split(".")
    place = rng.randrange(len(segments))
    kind = rng.randrange(6 if label else 5)
    if kind == 0:
        at = rng.randrange(len(segments[place])) + 1
        segments[place] = segments[place][:at] + rng.choice("aexz") + segments[place][at:]
    elif kind == 1 and len(segments[place]) > 1:
        segments[place] = segments[place][:-1]
    elif kind == 2:
        segments.insert(place, rng.choice(["core", "deep", segments[place]]))
    elif kind == 3 and len(segments) > 2:
        del segments[place]
    elif kind == 5:
        label = label[:-1] + "x:"
    else:
        segments = rng.choice(found).group(1)[1:].split(".")
    return text[:match.start()] + ":" + ".".join(segments) + label + text[match.end():]


def compare_mutants(unique, results, args):
    """Seeded mutants of single-source programs, made by the syntax roundtrip's mutation, must compile to identical bytes and warnings
    or be rejected with the same complete list of findings in both ports. A fifth more come from the programs with warnings, which few others keep,
    and another fifth from the programs of several sources, each of which is mutated, so that several break at once. A last fifth changes
    only the name or a label of an extension.
    They are not baselined: a difference fails at once."""
    import random
    spec = importlib.util.spec_from_file_location("syntax_roundtrip", ROOT / "scripts" / "test-syntax-roundtrip.py")
    roundtrip = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(roundtrip)
    rng = random.Random(roundtrip.MUTATION_SEED)
    originals = [program for _, program in sorted(unique.items()) if len(program["sources"]) == 1]
    mutants = {}
    warned_cases = {(result["case"], result["program"], result["debug"]) for result in results if result["warnings"]}
    warning = [program for program in originals if (program["case"], program["program"], program["debug"]) in warned_cases]
    joint = [program for _, program in sorted(unique.items()) if len(program["sources"]) > 1]
    chosen = [rng.choice(originals) for _ in range(args.mutants)]
    for group in (warning, joint):
        chosen += [rng.choice(group) for _ in range(args.mutants // 5 if group else 0)]
    for index, program in enumerate(chosen):
        sources = [(name, roundtrip.mutate(text, rng)) for name, text in program["sources"]]
        mutant = {"case": f"mutant/{index:05d}", "program": "main", "sources": sources, "debug": program["debug"]}
        if "setup" in program:
            mutant["setup"] = program["setup"]
        # The strict level reports more, and all of it beside the syntax errors.
        if index % 2:
            mutant["messages"] = "error"
        mutants[program_key(mutant)] = mutant
    extended = [program for _, program in sorted(unique.items()) if any(EXTENSION_NAME.search(text) for _, text in program["sources"])]
    for index in range(args.mutants // 5 if extended else 0):
        program = rng.choice(extended)
        place = rng.choice([place for place, (_, text) in enumerate(program["sources"]) if EXTENSION_NAME.search(text)])
        mutant = dict(program, case=f"mutant/extension-{index:05d}", program="main",
                      sources=[(name, mutate_extension(text, rng) if at == place else text) for at, (name, text) in enumerate(program["sources"])])
        mutants[program_key(mutant)] = mutant
    with ThreadPoolExecutor(max_workers=os.cpu_count() or 4) as pool:
        results = list(pool.map(lambda item: compare(item[0], item[1], ["dotnet", str(args.csharp)], [str(args.swift)]), mutants.items()))
    different = [result for result in results if result["verdict"] not in ("identical", "both-rejected")]
    for result in different[:40]:
        print(f"mutant difference: {result['case']} {result['verdict']} {result['workspace']}")
    undeclared = sum(any(code.startswith("validate.undeclaredExtension") for *_, code in result["rejection"]) for result in results)
    broken = sum(len({source for source, _, _, _, code in result["rejection"] if code.startswith("parse.")}) > 1 for result in results)
    print(f"{len(results)} mutants, {broken} with syntax errors in several sources, {undeclared} with undeclared extensions: {len(results) - len(different)} agree, {len(different)} differ; {warned(results)}.")
    return 1 if different else 0


if __name__ == "__main__":
    sys.exit(main())
