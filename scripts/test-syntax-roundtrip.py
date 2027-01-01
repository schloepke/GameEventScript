#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Verify the lossless Syntax lexers of C# and Swift on every corpus source and on synthetic edge cases.

Each port's adapter lexes every source with `--syntax-tokens` and reports kind, offsets and normalized text per token
in Unicode scalars. The tokens of a source must cover it without gaps, leading trivia may only hold inline whitespace,
`//` comments, a leading BOM and line breaks inside parentheses and brackets, and both ports must report identical token streams. Negative controls qualify the
checks before the real observations are judged.

With `--trees`, a port's syntax trees must hold every token exactly once and nest correctly; valid sources must have no
error nodes, and every source must have the same tree in both ports, error nodes included. Both ports must also parse
every source alike as a fragment and highlight it alike, spans and diagnostics included; the shared highlighting cases,
GESA among them, join the corpus sources for this.

With `--mutants N`, N seeded mutants of the GES corpus sources (deleted, duplicated or swapped words, a line break for a
space, a truncation) join the comparison, so both ports must also reject, recover and highlight broken sources alike. A
quarter as many mutants of the corpus schema sources with an `extension`, `external` or `imports` block or a module join too.

With `--nesting N`, each port also compiles the sources of `nesting_sources.py`: every expression form nested in itself to the depths 30 to 34
in every place of an expression, every body in itself and N seeded mixtures. A source must fail with one `parse.sourceNestingExceeded`
exactly if it is deeper than 32, and both ports must find the same in all of them, places included.
"""

import argparse
from concurrent.futures import ThreadPoolExecutor
import copy
import json
import re
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "conformance/runner"))
from core.corpus import read_corpus  # noqa: E402
from core.runner import requests, supported  # noqa: E402
import nesting_sources  # noqa: E402

SWIFT_SCRATCH = ROOT / "artifacts/swift/conformance"
ADAPTERS = {
    "csharp": ["dotnet", str(ROOT / "artifacts/csharp/conformance-adapter/bin/Release/net10.0/GameEventScript.ConformanceAdapter.dll")],
    "swift": [str(SWIFT_SCRATCH / "release/ges-conformance-adapter")],
}
BUILDS = {
    "csharp": ["dotnet", "build", str(ROOT / "implementation/csharp/GameEventScript.Conformance/adapter/GameEventScript.ConformanceAdapter.csproj"),
               "--configuration", "Release", "--nologo", "--verbosity", "quiet"],
    "swift": ["swift", "build", "--package-path", str(ROOT / "implementation/swift/GameEventScriptConformance"), "--scratch-path", str(SWIFT_SCRATCH),
              "--disable-build-manifest-caching", "--configuration", "release", "--product", "ges-conformance-adapter"],
}
SYNTHETIC = [
    "",
    "\ufeff",
    "\ufeffmodule bom\non Start { emit Done }\n",
    "on Start {\r\n  emit Done(value: 1) // trailing comment\r\n}\r\n",
    "  \t// only a comment",
    "on Start { emit Done(value: 'unterminated) }",
    "on Start { emit Done(single: 'C:\\', double: \"path\\\", doubled: 'a\\''b') }",
    "on Start { emit Done(emoji: '😀', math: 2 × 3 ÷ 4 − 1, angle: 90°, root: √4) }",
    "on Start { let x_1 be 10m/s; let bad_01 be 1 }",
    "on Start { emit Done(value: 1 && 2, other: 3 ||| 4, sign: § ) }",
    "on Start {\remit Done\r}",
    "on Start { emit Done(value: 1) }\u000b\u000c",
    # Number suffixes end at a boundary: a word after `%` or a bare `°` makes the whole word illegal.
    "on Start { let abc be 2; let x be 5%abc; let y be 90°x; let z be 5%5; let w be 3%d6 }",
    # Line breaks inside parentheses and brackets are trivia, inside braces separators.
    "function scale(\n  _ value,\n  factor\n) be value * factor\non Main(\n  args\n) {\n  let v be [3, 1][:take highest\n    1]\n  emit Done(value: scale(2,\n    factor: 3), parsed: parse\n    strict)\n}",
    "on Start { emit Done(value: foo(\n }\non Other { emit Done }",
    # Type operations, `has value` and powers take only operators of their own or a looser level after them.
    "on Start(a, c) { let x be a as :Number + 1 }",
    "on Start(a, c) { let x be a is numeric < c }",
    "on Start(a, c) { let x be a has value + 1 }",
    "on Start(a, c) { let x be a²² }",
    "on Start(a, c) { let x be a² ^ c }",
    # A line break after `when` belongs to the choice, not to its condition.
    "on Start(a, b) { let x be 1 when\na <= 0, or 2 when\nb > a + 1,\notherwise\nb * 2 }",
    # A unary intrinsic with a parenthesized operand is a power base; a prefix operation without one takes no power.
    "on Start(a, c) { let x be floor(a) ^ 2; let y be floor (a)²; let z be -√(a) ^ c ^ 2; let w be round half even(a) ^ 2 * c }",
    "on Start(a, c) { let x be floor a ^ 2; let y be 2 ^ floor(a) ^ c; let z be wrap degree\n(a)³; let w be hypot(a, c) ^ 2 }",
    "on Start(a, c) { let x be floor a² ^ 2 }",
    "on Start(a, c) { let x be -a² ^ 2 }",
    "on Start(a, c) { let x be not floor(a)² ^ 2 }",
    "on Start(a, c) { let x be floor(a).y }",
    "on Start(a, c) { let x be a as :Numeric }",
    "on Start(a, c) { let x be a as :Number is numeric in c }",
    # A positional first argument may precede labeled ones.
    "function scale(_ value, factor) be value * factor\non Start { emit Done(value: scale(2, factor: 3)) }",
    # Unparenthesized extension calls take the same operand starts in both ports.
    "on Start(a) { let x be :math.double pi; let y be :math.abs :math.neg a; let z be :m.f floor a; let w be :m.f Msg(a: 1) }",
    # Names in backticks: valid names, keywords and suffixes, invalid content, a line break and an unclosed backtick;
    # contextual words in backticks stay names, and keyword-like field names follow a dot.
    "record :R as { length: :Number, `if`: :Number, e: :Number computed by `e` + e }\non Start(a) { let `x_1` be a.length + a.`if`; let y be ``; let z be `A` + `a b` + `a_01` + `😀` }",
    "on Start(a) { let `from` be roll dice 2`d6`; for v in `from` { emit Done(v: parse `strict`) }; let w be `open\n  emit Done }",
    # Imports end with their line, unless a comma or an open parenthesis stands before the break; a broken one is an error node of its own.
    "module ai\nimport engine.damage, :Size, @Target from engine.unit, inbound // direction\nimport inbound Hit, Miss partial leading (drone, a) from engine; import outbound Order by name\nimport outbound Log by // any\nimport outbound A, B by name from by.name\non Start { emit Done }",
    "import :Size,\n  @Target\nimport inbound Hit leading (\n  drone,\n  by\n)\nimport inbound.core\nimport partial\non inbound(from) { let leading be from }",
    "import\nimport :\nimport Hit from\nimport inbound Hit leading (drone\nimport @Unit partial\nimport outbound A by\nimport outbound B by name partial\nimport outbound C `by` name\nimport by name\nimport `engine`, 5\nimport engine..damage\non Start { emit Done }",
    "on Start { emit Done }\nimport :Size\nimport\nfunction import(x) be x\non Import { import @Unit; let `import` be import }",
]
# Nesting counts inside call arguments, list items and member chains: depth 32 is allowed, 33 exceeds the limit.
for _count in (31, 32):
    _chain = " + ".join(["a"] * _count)
    SYNTHETIC.append("on Start(a) { let x be f(" + _chain + ") }")
    SYNTHETIC.append("on Start(a) { let x be [" + _chain + "] }")
    SYNTHETIC.append("on Start(a) { let x be f(a" + ".x" * (_count - 1) + ") }")
_nested = "a"
for _ in range(3):
    _nested = "f(" + " + ".join([_nested] + ["a"] * 12) + ")"
SYNTHETIC.append("on Start(a) { let x be " + _nested + " }")
# Prefix operations, intrinsics and the powers of parenthesized intrinsics measure alike at the nesting limit: a level of two
# nodes exceeds it at 16 levels, a level of three at 11.
for _count in (10, 11, 15, 16):
    for _open, _close in (("floor(", ") ^ 2"), ("sqrt(", ")²"), ("-sqrt(", ")"), ("-abs(", ")"), ("-floor(", ") ^ 2"), ("-sqrt(", ")²"), ("-(", ") ^ 2"), ("sqrt -(", ")²")):
        SYNTHETIC.append("on Start(a) { let x be " + _open * _count + "a" + _close * _count + " }")


# Names and decoded Text carry their value in the token text; other kinds keep a per-port spelling, such as `\\n` or a
# number without its `%`, and are compared by kind and offsets.
VALUE_KINDS = {"Identifier", "Message", "TypeName", "HandleTypeName", "ConstantReference", "Tag", "Selector", "Text"}


def comparable(stream):
    return [item if item[0] in VALUE_KINDS else item[:4] for item in stream]


def tokens(port, request):
    completed = subprocess.run([*ADAPTERS[port], "--syntax-tokens"], input=json.dumps(request), capture_output=True, text=True, check=False)
    if completed.returncode != 0:
        raise SystemExit(f"{port} adapter failed: {completed.stderr.strip()}")
    return json.loads(completed.stdout)["sources"]


def trivia_problem(text, start):
    position = 0
    while position < len(text):
        if text[position] in " \t":
            position += 1
        elif text.startswith("//", position):
            while position < len(text) and text[position] not in "\r\n":
                position += 1
        elif text[position] == "\ufeff" and start + position == 0:
            position += 1
        elif text[position] in "\r\n":
            # Inside parentheses and brackets a line break is trivia (specs/Language.md#lexical-rules).
            position += 1
        else:
            return f"unexpected trivia {text[position]!r}"
    return None


def coverage_problems(source, stream):
    problems = []
    position = 0
    for index, (kind, full_start, start, end, _) in enumerate(stream):
        if full_start != position or not full_start <= start <= end:
            problems.append(f"token {index} {kind} has offsets {full_start}, {start}, {end} after {position}")
            return problems
        problem = trivia_problem(source[full_start:start], full_start)
        if problem:
            problems.append(f"token {index} {kind}: {problem}")
        position = end
    if not stream or stream[-1][0] != "EndOfFile" or position != len(source):
        problems.append(f"tokens end at {position} of {len(source)} without a final EndOfFile")
    return problems


def compare(sources, observed):
    problems = []
    for key, source in sources.items():
        streams = {port: data.get(key) for port, data in observed.items()}
        for port, stream in streams.items():
            if stream is None:
                problems.append(f"{key}: {port} reported no tokens")
                continue
            problems += [f"{key} ({port}): {problem}" for problem in coverage_problems(source, stream)]
        present = [comparable(stream) for stream in streams.values() if stream is not None]
        if len(present) > 1 and any(stream != present[0] for stream in present[1:]):
            first = next(index for index, pair in enumerate(zip(*present)) if len({json.dumps(item) for item in pair}) > 1) if all(present) else 0
            detail = ", ".join(f"{port}: {stream[first] if first < len(stream) else None}" for port, stream in zip(streams, present))
            problems.append(f"{key}: ports differ at token {first} ({detail})")
    return problems


def trees(port, request):
    completed = subprocess.run([*ADAPTERS[port], "--syntax-trees"], input=json.dumps(request), capture_output=True, text=True, check=False)
    if completed.returncode != 0:
        raise SystemExit(f"{port} adapter failed: {completed.stderr.strip()}")
    return json.loads(completed.stdout)["sources"]


def nested(nodes):
    # Rebuilds [kind, first, end, children] from the flat preorder list without recursion.
    # A node also carries the diagnostic range the parser recorded, or none.
    built = [[kind, first, end, [], tuple(rest[1:3])] for kind, first, end, *rest in nodes]
    for index, (_, _, _, parent, *_) in enumerate(nodes):
        if parent >= 0:
            built[parent][3].append(built[index])
    return built[0]


def node_problems(node, first, end, path):
    kind, start, stop, children, _ = node
    problems = []
    if not first <= start <= stop <= end:
        return [f"{path}/{kind} spans tokens {start}..{stop} outside {first}..{end}"]
    position = start
    for index, child in enumerate(children):
        if child[1] < position:
            problems.append(f"{path}/{kind} child {index} {child[0]} starts at token {child[1]} before {position}")
        problems += node_problems(child, start, stop, f"{path}/{kind}")
        position = max(position, child[2])
    return problems


def error_nodes(node):
    return (node[0] == "Error") + sum(error_nodes(child) for child in node[3])


def shape(node):
    kind, start, stop, children, diagnostic_range = node
    label = kind if diagnostic_range in ((), (-1, -1)) else f"{kind}{list(diagnostic_range)}"
    return [label, start, stop, [shape(child) for child in children]]


def first_difference(left, right, left_port, right_port, path="CompilationUnit"):
    if left[:3] != right[:3]:
        return f"at {path}: {left_port} {left[:3]}, {right_port} {right[:3]}"
    for index, (a, b) in enumerate(zip(left[3], right[3])):
        if a != b:
            return first_difference(a, b, left_port, right_port, f"{path}/{index}:{a[0]}")
    return f"at {path}: {left_port} has {len(left[3])} children, {right_port} {len(right[3])}"


def tree_problems(sources, lexed, parsed, valid):
    problems = []
    for key, source in sources.items():
        shapes, fragments, highlights = {}, {}, {}
        for port, data in parsed.items():
            entry = data.get(key)
            if entry is None:
                problems.append(f"{key}: {port} reported no tree")
                continue
            tokens, root = entry["tokens"], nested(entry["tree"])
            if [token[:4] for token in tokens] != [token[:4] for token in lexed[port][key]]:
                problems.append(f"{key} ({port}): the tree does not hold every lexed token exactly once and in order")
            if root[0] != "CompilationUnit" or root[1] != 0 or root[2] != len(tokens):
                problems.append(f"{key} ({port}): the root {root[0]} spans {root[1]}..{root[2]} of {len(tokens)} tokens")
            problems += [f"{key} ({port}): {problem}" for problem in node_problems(root, 0, len(tokens), "")]
            if key in valid and error_nodes(root):
                problems.append(f"{key} ({port}): a valid source has error nodes")
            shapes[port] = [shape(root), entry.get("roles", [])]
            fragments[port] = [shape(nested(entry["fragmentTree"])), entry["fragmentRoles"]] if "fragmentTree" in entry else None
            highlights[port] = entry.get("highlight")
        # Both parsers share their recovery, so also sources with syntax errors have equal trees.
        if len(shapes) > 1 and len({json.dumps(tree) for tree in shapes.values()}) > 1:
            (port, (tree, roles)), (other, (other_tree, other_roles)) = list(shapes.items())[:2]
            if roles != other_roles:
                index = next(i for i, (a, b) in enumerate(zip(roles + [None], other_roles + [None])) if a != b)
                problems.append(f"{key}: the ports give token {index} different roles: {port} {roles[index:index + 1]}, {other} {other_roles[index:index + 1]}")
            else:
                problems.append(f"{key}: the ports build different trees; {first_difference(tree, other_tree, port, other)}")
        # Fragment parsing, which highlighting uses, and the highlighting itself are equal across ports as well.
        if len(fragments) > 1 and len({json.dumps(fragment) for fragment in fragments.values()}) > 1:
            (port, fragment), (other, other_fragment) = list(fragments.items())[:2]
            problems.append(f"{key}: the ports parse the fragment differently; {port} {json.dumps(fragment)[:300]}, {other} {json.dumps(other_fragment)[:300]}")
        if len(highlights) > 1 and len({json.dumps(highlight, sort_keys=True) for highlight in highlights.values()}) > 1:
            (port, highlight), (other, other_highlight) = list(highlights.items())[:2]
            problems.append(f"{key}: the ports highlight differently; {highlight_difference(highlight, other_highlight, port, other)}")
    return problems


def highlight_difference(left, right, left_port, right_port):
    if left["diagnostics"] != right["diagnostics"]:
        return f"diagnostics {left_port} {left['diagnostics']}, {right_port} {right['diagnostics']}"
    index = next((i for i, (a, b) in enumerate(zip(left["spans"], right["spans"])) if a != b), min(len(left["spans"]), len(right["spans"])))
    return f"span {index}: {left_port} {left['spans'][index:index + 1]}, {right_port} {right['spans'][index:index + 1]}"


MUTATION_SEED = 20261112


def mutate(text, rng):
    """One to three edits of a source: delete, duplicate or swap a word, break a line at a space, or truncate."""
    words = re.split(r"(\s+)", text)
    for _ in range(rng.randint(1, 3)):
        positions = [index for index, word in enumerate(words) if word and not word.isspace()]
        if not positions:
            break
        index = rng.choice(positions)
        edit = rng.randrange(5)
        if edit == 0:
            words[index] = ""
        elif edit == 1:
            words[index] = words[index] + " " + words[index]
        elif edit == 2:
            other = rng.choice(positions)
            words[index], words[other] = words[other], words[index]
        elif edit == 3:
            spaces = [i for i, word in enumerate(words) if word == " "]
            if spaces:
                words[rng.choice(spaces)] = "\n"
        else:
            words = words[:index]
    return "".join(words)


def add_mutants(request, template, count):
    """Seeded mutants of the GES corpus sources: both ports must lex, parse, recover and highlight them alike."""
    import random
    rng = random.Random(MUTATION_SEED)
    originals = [source["text"] for case in request["cases"] for source in case["sources"] if source.get("name", "").endswith(".ges")]
    originals = [text for text in originals if text.strip() and not text.lstrip().startswith(":Schema")]
    for index in range(count):
        case = copy.deepcopy(template)
        case["id"] = f"syntax.mutant/case-{index:05d}"
        case["sources"] = [{"name": "mutant.ges", "program": "main", "text": mutate(rng.choice(originals), rng)}]
        request["cases"].append(case)


def add_schema_mutants(request, template, texts, count):
    """Seeded mutants of the schema sources with an `extension`, `external`, `imports` or `extend schema` block or a module, which both ports must highlight alike."""
    import random
    rng = random.Random(MUTATION_SEED)
    originals = [text for text in texts if "extension :" in text or "external :" in text or "imports " in text or "extend schema :" in text or re.search(r"^\s*module ", text, re.MULTILINE)]
    for index in range(count):
        case = copy.deepcopy(template)
        case["id"] = f"syntax.schema-mutant/case-{index:05d}"
        case["sources"] = [{"name": "mutant.gess", "program": "main", "text": mutate(rng.choice(originals), rng)}]
        request["cases"].append(case)


def controls(sources, observed):
    # Each mutation must be detected, so a passing comparison is meaningful.
    key = next(key for key, source in sources.items() if len(observed[next(iter(observed))].get(key, [])) > 2)
    port = next(iter(observed))
    mutations = [
        lambda stream: stream.pop(1),
        lambda stream: stream.__setitem__(0, [stream[0][0], 0, stream[0][2] + 1, stream[0][3] + 1, stream[0][4]]),
        lambda stream: stream.__setitem__(-1, ["Illegal", *stream[-1][1:]]),
    ]
    if len(observed) > 1:
        value = next(index for index, item in enumerate(observed[port][key]) if item[0] in VALUE_KINDS)
        mutations.append(lambda stream: stream.__setitem__(value, [*stream[value][:4], stream[value][4] + "x"]))
    for mutate in mutations:
        changed = copy.deepcopy(observed)
        mutate(changed[port][key])
        if not compare({key: sources[key]}, changed):
            raise SystemExit("A negative control was not detected by the token checks.")


NESTING_BATCH = 1500


def nesting_findings(port, request, template, sources):
    """The observations of a port for every source, in batches that compile beside each other."""
    def observe(start):
        part = sources[start:start + NESTING_BATCH]
        cases = [dict(template, id=f"syntax.nesting/case-{start + index}", sources=[{"name": "nesting.ges", "program": "main", "text": text}])
                 for index, (_, text, _) in enumerate(part)]
        completed = subprocess.run(ADAPTERS[port], input=json.dumps(dict(request, cases=cases)), capture_output=True, text=True, check=False)
        if completed.returncode != 0:
            raise SystemExit(f"{port} adapter failed: {completed.stderr.strip()}")
        observations = json.loads(completed.stdout)["observations"]
        return [(observations[case["id"]]["status"], [[item["code"], {key: value for key, value in item.items() if key != "code"}] for item in observations[case["id"]].get("diagnostics", [])]) for case in cases]
    with ThreadPoolExecutor(8) as pool:
        return [item for part in pool.map(observe, range(0, len(sources), NESTING_BATCH)) for item in part]


def nesting_problems(sources, found):
    problems = []
    for index, (name, text, depth) in enumerate(sources):
        expected = ["parse.sourceNestingExceeded"] if depth > nesting_sources.LIMIT else []
        for port, observations in found.items():
            status, findings = observations[index]
            codes = [code for code, _ in findings if code.startswith("parse.")]
            if status == "error" or codes != expected:
                problems.append(f"nesting {name}: {port} found {findings or status}, expected {expected or 'no syntax error'}\n{text}")
        if len({json.dumps(observations[index], sort_keys=True) for observations in found.values()}) > 1:
            problems.append(f"nesting {name}: the ports differ; " + ", ".join(f"{port} {observations[index]}" for port, observations in found.items()) + f"\n{text}")
    return problems


def check_nesting(ports, request, template, mixed):
    sources = list(nesting_sources.matrix(mixed))
    found = {port: nesting_findings(port, request, template, sources) for port in ports}
    # A limit counted one level later and, with two ports, a finding at another place must be detected.
    above = next(index for index, (_, _, depth) in enumerate(sources) if depth > nesting_sources.LIMIT)
    port = next(iter(found))
    status, findings = found[port][above]
    wrong = [[status, []]] + ([[status, [(code, None) for code, _ in findings]]] if len(found) > 1 else [])
    for observation in wrong:
        changed = {name: [observations[above]] for name, observations in found.items()} | {port: [observation]}
        if not nesting_problems([sources[above]], changed):
            raise SystemExit("A negative control was not detected by the nesting checks.")
    problems = nesting_problems(sources, found)
    for problem in problems[:20]:
        print(problem)
    if problems:
        raise SystemExit(f"{len(problems)} nesting problems in {len(sources)} sources.")
    print(f"{len(sources)} nested sources meet the nesting limit" + (" identically" if len(ports) > 1 else "") + f" in {' and '.join(ports)}.")


def main():
    # Trees at the portable nesting limits are deeper than Python's default recursion limit.
    sys.setrecursionlimit(20000)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", choices=sorted(ADAPTERS), action="append", help="Port to check; repeat for several (default: both)")
    parser.add_argument("--skip-build", action="store_true", help="Use the existing Release adapters")
    parser.add_argument("--trees", choices=sorted(ADAPTERS), action="append", default=[], help="Also check this port's syntax trees; repeat for several")
    parser.add_argument("--mutants", type=int, default=0, help="Also compare this many seeded mutants of the GES corpus sources")
    parser.add_argument("--nesting", type=int, metavar="N", help="Also check the nesting limit with every form in every place and N seeded mixtures")
    args = parser.parse_args()
    ports = args.port or sorted(ADAPTERS)

    cases = [case for case in read_corpus(sorted((ROOT / "conformance/suites").rglob("*.md"))) if supported(case) and case.sources]
    request = requests(cases)
    template = next(case for case in request["cases"] if case["kind"] == "compileError")
    # Mutants draw from the corpus sources only, so a mutant's text depends on the seed and the corpus alone.
    if args.mutants:
        add_mutants(request, template, args.mutants)
    for index, text in enumerate(SYNTHETIC):
        case = copy.deepcopy(template)
        case["id"] = f"syntax.synthetic/case-{index:02d}"
        case["sources"] = [{"name": "synthetic.ges", "program": "main", "text": text}]
        request["cases"].append(case)
    # The shared highlighting cases, GESA among them, take part in the comparison of highlighting.
    markdown = (ROOT / "conformance/highlighting/SyntaxHighlighting.md").read_text(encoding="utf-8")
    for index, block in enumerate(re.findall(r"```highlight\n(.*?)\n```", markdown, re.S)):
        highlight = json.loads(block)
        case = copy.deepcopy(template)
        case["id"] = f"syntax.highlighting/case-{index:02d}"
        case["sources"] = [{"name": "highlighting." + highlight["language"], "program": "main", "text": highlight["source"]}]
        request["cases"].append(case)
    # The texts of the document cases take part as GES documents.
    documents = [case for case in read_corpus(sorted((ROOT / "conformance/suites").rglob("*.md"))) if case.kind == "documentApi"]
    for document in requests(documents)["cases"]:
        if "text" not in document.get("api", {}):
            continue
        case = copy.deepcopy(template)
        case["id"] = document["id"]
        case["sources"] = [{"name": "document.gesd", "program": "main", "text": document["api"]["text"]}]
        request["cases"].append(case)
    # The schema texts of the corpus and the schema fixtures take part as GES schemas, so both highlighters must agree on them.
    schemas = [case for case in read_corpus(sorted((ROOT / "conformance/suites").rglob("*.md"))) if case.kind == "schemaApi"]
    seen = {}
    for schema in requests(schemas)["cases"]:
        texts = [text for text in schema["api"].get("sources", []) if text not in seen]
        seen.update(dict.fromkeys(texts))
        if texts:
            case = copy.deepcopy(template)
            case["id"] = schema["id"]
            case["sources"] = [{"name": "schema.gess", "program": "main", "text": text} for text in texts]
            request["cases"].append(case)
    add_schema_mutants(request, template, seen, args.mutants // 4)
    for path in sorted((ROOT / "conformance/fixtures").rglob("*.gess")):
        case = copy.deepcopy(template)
        case["id"] = "syntax.schema-fixture/" + path.relative_to(ROOT / "conformance/fixtures").as_posix()
        case["sources"] = [{"name": path.name, "program": "main", "text": path.read_text(encoding="utf-8")}]
        request["cases"].append(case)
    sources = {case["id"] + "#" + str(index): source["text"] for case in request["cases"] for index, source in enumerate(case["sources"])}

    observed = {}
    for port in ports:
        if not args.skip_build:
            subprocess.run(BUILDS[port], check=True, stdout=subprocess.DEVNULL)
        observed[port] = tokens(port, request)
    controls(sources, observed)
    problems = compare(sources, observed)
    # Sources of cases that compile successfully must parse without error nodes.
    valid = {case["id"] + "#" + str(index) for case in request["cases"] if case["kind"] in ("bytecode", "bytecodeSnapshot", "compileMetadata", "scriptApi")
             for index, _ in enumerate(case["sources"])}
    parsed = {port: trees(port, request) for port in args.trees}
    if len(parsed) > 1:
        # A node that one port closes a token later must be detected, so equal trees are meaningful.
        port = next(iter(parsed))
        key = next(key for key, entry in parsed[port].items() if len(entry["tree"]) > 2)
        changed = copy.deepcopy(parsed)
        node = changed[port][key]["tree"][-1]
        node[1] = node[1] - 1 if node[1] > 0 else node[1] + 1
        if not tree_problems({key: sources[key]}, observed, {name: {key: data[key]} for name, data in changed.items()}, valid):
            raise SystemExit("A negative control was not detected by the tree checks.")
        # So must a fragment node closed a token later and a span of another kind.
        for field in ("fragmentTree", "highlight"):
            changed = copy.deepcopy(parsed)
            entry = changed[port][key]
            if field == "highlight":
                span = entry["highlight"]["spans"][0]
                span[0] = "Keyword" if span[0] != "Keyword" else "Plain"
            else:
                node = entry["fragmentTree"][-1]
                node[1] = node[1] - 1 if node[1] > 0 else node[1] + 1
            if not tree_problems({key: sources[key]}, observed, {name: {key: data[key]} for name, data in changed.items()}, valid):
                raise SystemExit(f"A negative control of {field} was not detected by the tree checks.")
    problems += tree_problems(sources, observed, parsed, valid)
    for problem in problems[:40]:
        print(problem)
    if problems:
        raise SystemExit(f"{len(problems)} lossless lexing problems in {len(sources)} sources.")
    print(f"{len(sources)} sources lexed losslessly" + (" and identically by " + " and ".join(ports) if len(ports) > 1 else f" by {ports[0]}") + "."
          + (f" Syntax trees of {' and '.join(args.trees)} hold every token." if args.trees else ""))
    if args.nesting is not None:
        check_nesting(ports, request, template, args.nesting)


if __name__ == "__main__":
    main()
