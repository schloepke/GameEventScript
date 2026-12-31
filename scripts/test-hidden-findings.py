#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Break valid corpus programs at one place and require that nothing wrong is reported beside the syntax error.

The compiler validates a source with syntax errors too and leaves out what a syntax error could explain
(specs/Diagnostics.md#hidden-findings). This check takes programs of the corpus that compile, removes a bracket or another token,
or misspells a keyword, and compiles the result. The program is right except for this place, so every error or
warning beside the syntax errors that the unbroken program does not have is wrong: it would vanish with the repair. With both ports the
complete lists must agree too. Messages are judged at the strictest level, which finds the most. A misspelled keyword that reads like a variable is rightly reported as one. Breaks that leave no syntax error are not judged.
"""

import argparse
import copy
import json
from pathlib import Path
import random
import re
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / "artifacts" / "hidden-findings"
ADAPTERS = {
    "csharp": ["dotnet", str(ROOT / "artifacts/csharp/conformance-adapter/bin/Release/net10.0/GameEventScript.ConformanceAdapter.dll")],
    "swift": [str(ROOT / "artifacts/swift/conformance/release/ges-conformance-adapter")],
}
SEED = 20261231
COMPILES = ("scriptApi", "bytecode", "compileMetadata", "bytecodeSnapshot", "functionApi")
TOKEN = re.compile(r"//[^\n]*|\"(?:[^\"\\]|\\.)*\"|[@:#$]?[A-Za-z_][A-Za-z0-9_]*|\d+(?:\.\d+)?|=>|<=|>=|!=|\S")
KEYWORDS = {"module", "import", "on", "function", "predicate", "record", "constant", "handle", "export", "let", "be", "if", "else", "when", "otherwise", "foreach", "in", "while", "emit", "publish", "return",
            "transaction", "is", "as", "and", "or", "not", "with", "where", "accept", "refuse", "roll", "random", "parse", "after", "to", "from", "of"}
BATCH = 5000


def programs(cases):
    """The programs of the corpus that compile, each once: a case with the sources of one program."""
    unique = {}
    for case in cases:
        if case["kind"] not in COMPILES:
            continue
        groups = {}
        for source in case.get("sources") or []:
            groups.setdefault(source.get("program", "main"), []).append(source)
        for sources in groups.values():
            kept = {key: copy.deepcopy(case[key]) for key in ("compile", "requires", "schemas", "imports", "open", "handles") if key in case}
            kept["sources"] = [dict(source, program="main") for source in sources]
            unique.setdefault(json.dumps(kept, sort_keys=True), kept)
    return [unique[key] for key in sorted(unique)]


def broken(text, rng):
    """The text with one break, and what it was; None when it has no token."""
    found = [match for match in TOKEN.finditer(text) if not match.group().startswith("//")]
    if not found:
        return None
    kind = rng.randrange(4)
    brackets = [match for match in found if match.group() in "(){}[]"]
    keywords = [match for match in found if match.group() in KEYWORDS]
    if kind in (0, 1) and brackets:
        match = rng.choice(brackets)
        return text[:match.start()] + text[match.end():], f"without '{match.group()}' at {match.start()}"
    if kind == 2 and keywords:
        match = rng.choice(keywords)
        at = match.start() + rng.randrange(len(match.group()))
        return text[:at] + text[at + 1:], f"misspelled '{match.group()}' as '{text[match.start():at]}{text[at + 1:match.end()]}' at {match.start()}"
    match = rng.choice(found)
    return text[:match.start()] + text[match.end():], f"without '{match.group()}' at {match.start()}"


def breaks(valid, count):
    """(case, original) pairs: seeded breaks, each of one source of one program."""
    rng = random.Random(SEED)
    result = []
    while len(result) < count:
        original = rng.randrange(len(valid))
        case = copy.deepcopy(valid[original])
        source = rng.choice(case["sources"])
        change = broken(source["text"], rng)
        if change is None:
            continue
        source["text"], case["break"] = change
        result.append((case, original))
    return result


def observe(command, cases, kind):
    """The observation of each case."""
    result = []
    for start in range(0, len(cases), BATCH):
        batch = [{key: value for key, value in case.items() if key != "break"} | {"id": f"hidden/case-{start + index:05d}", "kind": kind} for index, case in enumerate(cases[start:start + BATCH])]
        request = json.dumps({"formatVersion": 1, "requestDigest": "0" * 64, "cases": batch}).encode("utf-8")
        run = subprocess.run(command, input=request, capture_output=True, check=False, timeout=600)
        if run.returncode != 0:
            raise SystemExit(f"adapter failed: {run.stderr.decode('utf-8', errors='replace')[-2000:]}")
        observations = json.loads(run.stdout)["observations"]
        result += [observations[case["id"]] for case in batch]
    return result


def result(observation):
    """What both ports must agree on: the status and the findings, not the adapter's own words beside them."""
    return observation["status"], observation.get("diagnostics", [])


def name(finding):
    return finding["code"], finding.get("symbol")


def wrong_findings(found, original):
    """The findings beside a syntax error that the unbroken program does not have; None without a syntax error."""
    if not any(item["phase"] == "parse" for item in found):
        return None
    known = {name(item) for item in original}
    return [item for item in found if item["phase"] != "parse" and name(item) not in known]


def self_test():
    parse, missing = {"phase": "parse", "code": "parse.syntax", "symbol": None}, {"phase": "validate", "code": "validate.missingCallable", "symbol": "f"}
    assert wrong_findings([missing], []) is None
    assert wrong_findings([parse, missing], []) == [missing]
    assert wrong_findings([parse, missing], [missing]) == []
    rng = random.Random(1)
    text = "on A() { emit B() }"
    assert all(broken(text, rng)[0] != text for _ in range(50)) and broken("// nothing", rng) is None
    print("Controls passed.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", action="append", choices=sorted(ADAPTERS), help="Port to check; repeat to compare both. Default: csharp")
    parser.add_argument("--breaks", type=int, default=2000)
    parser.add_argument("--shown", type=int, default=20)
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return 0
    WORK.mkdir(parents=True, exist_ok=True)
    requests = WORK / "requests.json"
    subprocess.run([sys.executable, "conformance/runner/main.py", "requests", "--kind", "supported", "--output", str(requests)], cwd=ROOT, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    valid = programs(json.loads(requests.read_text(encoding="utf-8"))["cases"])
    ports = args.port or ["csharp"]
    originals = observe(ADAPTERS[ports[0]], valid, "bytecode")
    valid = [case for case, observed in zip(valid, originals) if observed["status"] == "ok"]
    for case in valid:
        case["compile"] = dict(case["compile"], messages="error")
    rejected, compiled = (observe(ADAPTERS[ports[0]], valid, kind) for kind in ("compileError", "bytecode"))
    valid = [(case, first.get("diagnostics") or second.get("warnings", [])) for case, first, second in zip(valid, rejected, compiled)]
    cases = breaks([case for case, _ in valid], args.breaks)
    observed = {port: observe(ADAPTERS[port], [case for case, _ in cases], "compileError") for port in ports}
    failures = []
    judged = 0
    for index, (case, original) in enumerate(cases):
        first = observed[ports[0]][index]
        if any(result(observed[port][index]) != result(first) for port in ports[1:]):
            failures.append(dict(case, wrong="the ports differ", observed={port: observed[port][index] for port in ports}))
            continue
        if first["status"] == "error":
            failures.append(dict(case, wrong=first.get("detail")))
            continue
        wrong = wrong_findings(first.get("diagnostics", []), valid[original][1])
        judged += wrong is not None
        if wrong and not any(item["code"] == "validate.unresolvedVariable" and f"as '{item['symbol']}'" in case["break"] for item in wrong):
            failures.append(dict(case, wrong=wrong, observed=first["diagnostics"]))
    (WORK / "failures.json").write_text(json.dumps(failures, indent=1) + "\n", encoding="utf-8")
    for failure in failures[:args.shown]:
        wrong = failure["wrong"]
        print(f"--- {failure['break']}: " + (wrong if isinstance(wrong, str) else ", ".join(f"{item['code']} {item.get('symbol')} ({item.get('line')},{item.get('column')})" for item in wrong)))
    counts = {}
    for failure in failures:
        for item in failure["wrong"] if isinstance(failure["wrong"], list) else [{"code": "difference or error"}]:
            counts[item["code"]] = counts.get(item["code"], 0) + 1
    print(f"{len(cases)} breaks of {len(valid)} valid programs, {judged} with a syntax error: {len(failures)} with a wrong finding" + (f" {counts}; see {WORK / 'failures.json'}" if failures else "."))
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
