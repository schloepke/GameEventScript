#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Break valid corpus programs, schemas or documents at one place and require that nothing wrong is reported beside the syntax error.

The compiler validates a source with syntax errors too and leaves out what a syntax error could explain
(specs/Diagnostics.md#hidden-findings). This check takes programs of the corpus that compile, removes a bracket or another token,
or misspells a keyword, and compiles the result. The program is right except for this place, so every error or
warning beside the syntax errors that the unbroken program does not have is wrong: it would vanish with the repair. With both ports the
complete lists must agree too. Messages are judged at the strictest level, which finds the most. A misspelled keyword that reads like a
variable is rightly reported as one. Breaks that leave no syntax error are not judged.

With --schemas it breaks the schema sets of the corpus instead (specs/Schemas.md#hidden-errors), also by a bracket too many, and requires
that one break gives at most two syntax errors. Half of the sets hold an error of a rule already: it has to stay, unless what it is about
may depend on the broken declaration.

With --mutants it changes the schema sets at up to four places, by the same breaks and by changes that often leave the syntax sound, such as
another name, a lost line or a repeated one, and requires of both ports the same answer: the complete list of errors with their ends, or a set
and the errors in its sets of imports. With one port it finds only a crash.

With --documents it breaks the GES documents and store files of the corpus (specs/Documents.md#all-errors), each against its schema where the case
has one, and requires that a break which cannot be read gives at most three errors, all of them of the reading. An error that a document held before
has to stay, unless it stands in the broken part or depends on it. With --mutants too it changes them at up to four places and compares the ports.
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
SCHEMA_KEYWORDS = {"module", "schema", "message", "messages", "projection", "network", "handle", "type", "tags", "constant", "parameter", "extension", "external", "extend", "imports", "wire", "abstract", "open",
                   "shared", "packed", "cached", "keyed", "attached", "leases", "as", "of", "with", "without", "where", "let", "be", "optional", "default", "computed", "by", "between", "and", "step", "delta", "within",
                   "max", "integer", "key", "path", "in", "name", "argument", "client", "server", "sends", "publishes", "owns", "subscribes", "party", "reliable", "latest", "bulk", "function", "predicate", "constructor"}
# The types of GES, which connect no two declarations.
SCHEMA_TYPES = {"Boolean", "Number", "Percentage", "Quantity", "Point", "Vector", "Box", "Poly", "Disc", "Tag", "Text", "Bytes", "Flags", "List", "Map", "Range", "Series", "Dice", "Message", "Handler", "HandlerSet", "Type",
                "Nothing", "Instant", "DateTime", "Date", "Time", "YearWeek", "YearMonth", "Duration", "Failure", "Record"}
# What begins a declaration at the start of a line.
DECLARATION = re.compile(r"^(?:(?:shared|wire|abstract|open|packed|cached|extend)\s+)*(?:module|schema|message|messages|projection|network|handle|type|tags|constant|parameter|extension|external|imports)\b", re.M)
DECLARED = re.compile(r"\b(?:schema|messages?|projection|network|handle|type|tags|external|extension|imports|constant) ?[@:$]?[A-Za-z_]\w*")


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


def breaks(valid, count, seed):
    """(case, original) pairs: seeded breaks, each of one source of one program."""
    rng = random.Random(seed)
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


def schema_sets(cases):
    """The schema sets of the corpus, each once: the sources of a schema case and the schemas of any other one."""
    unique = {}

    def walk(value):
        if isinstance(value, dict):
            for key, item in value.items():
                if key in ("sources", "schemas") and isinstance(item, list) and item and all(isinstance(text, str) for text in item):
                    unique.setdefault(json.dumps(item), item)
                else:
                    walk(item)
        elif isinstance(value, list):
            for item in value:
                walk(item)

    walk(cases)
    return [unique[key] for key in sorted(unique)]


def schema_case(blank, sources):
    return {"sources": [], "compile": blank["compile"], "requires": blank["requires"], "api": dict(blank["api"], sources=sources)}


def blank_schema_case(cases):
    """A schema case that only loads its sources."""
    case = copy.deepcopy(next(case for case in cases if case["kind"] == "schemaApi"))
    case["api"] = {key: [] if key in ("parameters", "externalFields") else False if isinstance(value, bool) else None for key, value in case["api"].items()}
    return case


def broken_schema(text, rng):
    """The text with one break, its place, how many characters it adds, and what it was; None when the text has no token."""
    found = [match for match in TOKEN.finditer(text) if not match.group().startswith("//")]
    if not found:
        return None
    kind = rng.randrange(5)
    if kind == 4:
        bracket, match = rng.choice("(){}[]"), rng.choice(found)
        return text[:match.start()] + bracket + text[match.start():], match.start(), 1, f"with '{bracket}' at {match.start()}"
    brackets = [match for match in found if match.group() in "(){}[]"]
    keywords = [match for match in found if match.group() in SCHEMA_KEYWORDS]
    if kind == 2 and keywords:
        match = rng.choice(keywords)
        at = match.start() + rng.randrange(len(match.group()))
        return text[:at] + text[at + 1:], at, -1, f"misspelled '{match.group()}' as '{text[match.start():at]}{text[at + 1:match.end()]}' at {match.start()}"
    # A space stays, because two names that become one are another mistake, which the text does not show.
    match = rng.choice(brackets if kind < 2 and brackets else found)
    return text[:match.start()] + " " + text[match.end():], match.start(), match.start() - match.end() + 1, f"without '{match.group()}' at {match.start()}"


def own_source(finding):
    """The position of the source of a finding, which the adapters name schema0.gess and so on."""
    return int(finding["source"].removeprefix("schema").removesuffix(".gess"))


LINE_BREAK = re.compile(r"\r\n?|\n")


def offset(text, line, column):
    """The place of a finding in its source."""
    start = 0
    for _ in range(line - 1):
        start = LINE_BREAK.search(text, start).end()
    return start + column - 1


def declared_names(sources):
    return {match.group() for text in sources for match in DECLARED.finditer(text)}


def declarations(sources):
    """Each declaration as source, start, end and the names in it."""
    result = []
    for source, text in enumerate(sources):
        starts = sorted({0} | {match.start() for match in DECLARATION.finditer(text)})
        for start, end in zip(starts, starts[1:] + [len(text)]):
            names = {match.group().lstrip("@:#$") for match in TOKEN.finditer(text, start, end)}
            result.append((source, start, end, {name for name in names if re.match(r"[A-Za-z_]", name) and name not in SCHEMA_KEYWORDS | SCHEMA_TYPES}))
    return result


def may_explain(sources, source, place, finding):
    """Whether the break of a declaration may hide a finding: it stands in the declaration, in the one behind it, which a lost bracket
    swallows, or in one that has a name in common with them, directly or over others. What encloses a record is known only when every
    declaration is, and a name that is missing may be that of a declaration whose own cannot be read."""
    own = own_source(finding)
    at = offset(sources[own], finding["line"], finding["column"])
    if finding["code"] == "schema.unknownName" or finding["code"] == "schema.invalidAnchor" and "enclosing" in sources[own]:
        return True
    name = re.match(r"[:@]\w+", sources[own][at:])
    if name and not any(declared.endswith(" " + name.group()) for declared in declared_names(sources)):
        return True
    found = declarations(sources)
    index = max(index for index, (own, start, _, _) in enumerate(found) if own == source and start <= place)
    reached = {index} | ({index + 1} if index + 1 < len(found) and found[index + 1][0] == source else set())
    names = set().union(*(found[each][3] for each in reached))
    while True:
        more = {each for each, declaration in enumerate(found) if each not in reached and declaration[3] & names}
        if not more:
            break
        reached |= more
        names = names.union(*(found[each][3] for each in more))
    return any(found[each][0] == own and found[each][1] <= at < max(found[each][2], found[each][1] + 1) for each in reached)


def schema_wrongs(sources, known, change, schema):
    """What is wrong with the findings of a broken set: a list of texts; None without a syntax error. `known` are the findings before."""
    if "errors" not in schema:
        return None
    errors, syntax = schema["errors"], schema["syntaxErrors"]
    if syntax == 0:
        return None
    source, place, added = change

    def moved(finding):
        own = own_source(finding)
        at = offset(sources[own], finding["line"], finding["column"])
        return finding["code"], own, at + added if own == source and at >= place else at

    texts = schema["texts"]
    seen = [(item["code"], own_source(item), offset(texts[own_source(item)], item["line"], item["column"])) for item in errors]
    wanted = [moved(item) for item in known]
    wrong = [f"{syntax} syntax errors"] if syntax > 2 else []
    # The adapter tells how many findings are the reader's, and not which: whatever is neither known nor one of them is wrong.
    # A cycle that the break opens may hold another one, and of two declarations with one name the other may count now.
    codes = {item["code"] for item in known}
    fresh = [] if "schema.duplicateName" in codes else [item for item in seen if item not in wanted and not (item[0] == "schema.cycle" and item[0] in codes)]
    if len(fresh) > syntax:
        wrong.append("not a syntax error: " + ", ".join(f"{errors[seen.index(item)]['code']} ({errors[seen.index(item)]['line']},{errors[seen.index(item)]['column']})" for item in fresh))
    wrong += [f"lost {item['code']} {item['source']}({item['line']},{item['column']})" for item, place_then in zip(known, wanted)
              if place_then not in seen and not may_explain(sources, source, place, item)]
    return wrong


def mutant_schema(sources, rng):
    """The sources with one to four changes, and what they were."""
    texts, whats = list(sources), []
    for _ in range(rng.randint(1, 4)):
        source = rng.randrange(len(texts))
        text = texts[source]
        kind = rng.randrange(6)
        if kind < 2:
            change = broken_schema(text, rng)
            if change is not None:
                texts[source] = change[0]
                whats.append(f"source {source} {change[3]}")
            continue
        found = [match for match in TOKEN.finditer(text) if not match.group().startswith("//")]
        lines = text.splitlines(keepends=True)
        if not found or len(text) > 100_000:
            continue
        if kind < 4:
            # A name for a name of the same kind reaches the rules; any other token the reader.
            match = rng.choice(found)
            sigil = re.compile(r"[@:#$]?[A-Za-z_0-9]?")
            others = [item for other in texts for item in TOKEN.findall(other) if kind == 3 or sigil.match(item).group()[:-1] == sigil.match(match.group()).group()[:-1] and item[-1].isalnum() == match.group()[-1].isalnum()]
            word = rng.choice([item for item in others if not item.startswith("//")] or ["x"])
            texts[source] = text[:match.start()] + word + text[match.end():]
            whats.append(f"source {source} '{word}' for '{match.group()}' at {match.start()}")
        else:
            index = rng.randrange(len(lines))
            texts[source] = "".join(lines[:index] + ([] if kind == 4 else [lines[index]] * 2) + lines[index + 1:])
            whats.append(f"source {source} {'without' if kind == 4 else 'twice'} line {index + 1}")
    return texts, whats


def differences(observed):
    """What is wrong with the answers of the ports to one set; empty when they agree."""
    failed = [f"{port}: {found['failed']}" for port, found in observed.items() if "failed" in found]
    found = list(observed.values())
    return failed or ([] if all(other == found[0] for other in found[1:]) else ["the ports differ"])


def check_mutants(args, ports, cases):
    blank = blank_schema_case(cases)
    blank["api"]["checkImportSets"] = True
    rng = random.Random(args.seed)
    sets = schema_sets(cases)
    mutants = [mutant_schema(rng.choice(sets), rng) for _ in range(args.mutants)]
    observed = {port: [item["schema"] if "schema" in item else {"failed": item.get("detail", "error")} for item in observe(ADAPTERS[port], [schema_case(blank, texts) for texts, _ in mutants], "schemaApi")] for port in ports}
    failures = []
    for index, (texts, whats) in enumerate(mutants):
        found = {port: observed[port][index] for port in ports}
        if wrong := differences(found):
            failures.append({"mutant": index, "changes": whats, "wrong": wrong, "sources": texts, "observed": found})
    (WORK / "schema-mutants.json").write_text(json.dumps(failures, indent=1) + "\n", encoding="utf-8")
    for failure in failures[:args.shown]:
        print(f"--- mutant {failure['mutant']}, {'; '.join(failure['changes'])}: {'; '.join(failure['wrong'])}")
    first = observed[ports[0]]
    syntax, rules = (sum("errors" in item and (item["syntaxErrors"] > 0) == wanted for item in first) for wanted in (True, False))
    print(f"{len(mutants)} mutants of {len(sets)} schema sets, {syntax} with a syntax error, {rules} with errors of rules alone, {sum(bool(item.get('importSetIssues')) for item in first)} with errors in sets of imports alone: "
          f"{len(failures)} with a difference or crash" + (f"; see {WORK / 'schema-mutants.json'}" if failures else "."))
    return 1 if failures else 0


def check_schemas(args, ports, cases):
    blank = blank_schema_case(cases)
    rng = random.Random(args.seed)

    def load(port, sets):
        return [item["schema"] if "schema" in item else {"failed": item.get("detail", "error")} for item in observe(ADAPTERS[port], [schema_case(blank, item) for item in sets], "schemaApi")]
    sets = schema_sets(cases)
    loaded = load(ports[0], sets)
    sound = [item for item, found in zip(sets, loaded) if "errors" not in found]
    wrong = [item for item, found in zip(sets, loaded) if found.get("syntaxErrors") == 0]
    # A set with an error alone and beside a sound one, whose names have nothing to do with it.
    pairs = [(rng.choice(sound), rng.choice(wrong)) for _ in range(args.breaks // 4)]
    mixed = wrong + [first + second for first, second in pairs if not declared_names(first) & declared_names(second)]
    mixed = [(item, found["errors"]) for item, found in zip(mixed, load(ports[0], mixed)) if found.get("syntaxErrors") == 0]
    broken_sets = []
    while len(broken_sets) < args.breaks:
        sources, known = (rng.choice(sound), []) if len(broken_sets) % 2 == 0 else rng.choice(mixed)
        source = rng.randrange(len(sources))
        change = broken_schema(sources[source], rng)
        if change is None:
            continue
        text, place, added, what = change
        broken_sets.append((sources, known, (source, place, added), what, sources[:source] + [text] + sources[source + 1:]))
    observed = {port: load(port, [item[4] for item in broken_sets]) for port in ports}
    failures = []
    judged = 0
    for index, (sources, known, change, what, texts) in enumerate(broken_sets):
        first = observed[ports[0]][index]
        failure = {"break": f"source {change[0]} {what}", "sources": texts, "known": known, "observed": {port: observed[port][index] for port in ports}}
        if "failed" in first:
            failures.append(dict(failure, wrong=[str(first["failed"])]))
            continue
        if any(observed[port][index] != first for port in ports[1:]):
            failures.append(dict(failure, wrong=["the ports differ"]))
            continue
        found = schema_wrongs(sources, known, change, dict(first, texts=texts))
        judged += found is not None
        if found:
            failures.append(dict(failure, wrong=found))
    (WORK / "schema-failures.json").write_text(json.dumps(failures, indent=1) + "\n", encoding="utf-8")
    for failure in failures[:args.shown]:
        print(f"--- {failure['break']}: {'; '.join(failure['wrong'])}")
    print(f"{len(broken_sets)} breaks of {len(sound)} sound schema sets and {len(mixed)} with an error, {judged} with a syntax error: {len(failures)} with a wrong finding"
          + (f"; see {WORK / 'schema-failures.json'}" if failures else "."))
    return 1 if failures else 0


# The codes of errors of reading a document; the checks have some of them too, so that only the others tell a check apart.
READING_CODES = {"document." + code for code in ("invalidKey", "missingColon", "duplicateKey", "unquotedText", "unknownUnit", "ambiguousUnit", "invalidLiteral", "unknownType", "unexpectedToken",
                                                 "unclosedBracket", "unclosedText", "invalidSchemaHeader", "misplacedSchemaHeader", "limitExceeded", "invalidHandle")}
# The errors of a value that depend on no other part, except where a type comes from one.
LASTING_CODES = {"document.outOfRange", "document.fieldType", "document.unknownField", "document.unexpectedVersion"}
DOCUMENT_TOKEN = re.compile(r"//[^\n]*|\"(?:[^\"\\\n]|\\.)*\"|'(?:[^'\\\n]|\\.)*'|[@:#]?[A-Za-z_][A-Za-z0-9_.]*|\d+(?:\.\d+)?|→|\.\.|\S")


def documents(cases):
    """The documents of the corpus, each once: cases of one document text alone or against its schemas, and of store files."""
    unique = {}
    blank = blank_schema_case(cases)
    for case in cases:
        if case["kind"] == "documentApi" and isinstance(case["api"].get("text"), str):
            kept = {"kind": "documentApi", "sources": [], "compile": case["compile"], "requires": case["requires"], "api": {"text": case["api"]["text"], "print": None}}
        elif case["kind"] == "schemaApi" and (case["api"].get("document") or case["api"].get("store")):
            keys = ("sources", "root", "parameters", "document") if case["api"].get("document") else ("sources", "store")
            kept = {"kind": "schemaApi", "sources": [], "compile": blank["compile"], "requires": blank["requires"], "api": {**blank["api"], **{key: case["api"][key] for key in keys}}}
        else:
            continue
        # A value that is nested too deep is no JSON of the adapters.
        if document_texts(kept) and all(len(text) < 20_000 and "[" * 16 not in text for text in document_texts(kept)):
            unique.setdefault(json.dumps(kept, sort_keys=True), kept)
    return [unique[key] for key in sorted(unique)]


def document_texts(case):
    api = case["api"]
    if case["kind"] == "documentApi":
        return [api["text"]]
    return [api["document"]] if api.get("document") else [file["text"] for file in api["store"]["files"]]


def with_document_texts(case, texts):
    case = copy.deepcopy(case)
    if case["kind"] == "documentApi":
        case["api"]["text"] = texts[0]
    elif case["api"].get("document"):
        case["api"]["document"] = texts[0]
    else:
        for file, text in zip(case["api"]["store"]["files"], texts):
            file["text"] = text
    return case


def document_errors(case, observation):
    """(file, code, line, column, whether it is known to be of a check) of each error; None where the case has none, a text where it crashed."""
    if observation["status"] != "ok":
        return observation.get("detail", "error")
    if case["kind"] == "documentApi":
        found = observation["document"]["read"]
    else:
        found = observation["schema"].get("document") or observation["schema"].get("store") or {}
    if "errors" not in found:
        return None
    if "error" in found or case["kind"] == "documentApi":
        return [(0, item["code"], item.get("line", 1), item.get("column", 1), item["phase"] == "schema") for item in found["errors"]]
    files = [(file["root"], file["path"]) for file in case["api"]["store"]["files"]]
    return [(files.index((item["location"]["root"], item["location"]["path"])) if (item["location"]["root"], item["location"]["path"]) in files else -1, item["code"], item["location"].get("line", 1),
             item["location"].get("column", 1), item["code"] not in READING_CODES) for item in found["errors"]]


def broken_document(text, rng):
    """The text with one break, its place, how many characters it adds, and what it was; None when the text has no token."""
    found = [match for match in DOCUMENT_TOKEN.finditer(text) if not match.group().startswith("//")]
    if not found:
        return None
    kind = rng.randrange(6)
    marks = [match for match in found if match.group() in "(){}[]:,"]
    texts = [match for match in found if match.group()[0] in "\"'" and len(match.group()) > 1]
    if kind == 5:
        mark, match = rng.choice(["(", ")", "{", "}", "[", "]", ":", ",", "?", "&"]), rng.choice(found)
        return text[:match.start()] + mark + text[match.start():], match.start(), 1, f"with '{mark}' at {match.start()}"
    if kind == 4 and texts:
        match = rng.choice(texts)
        at = rng.choice((match.start(), match.end() - 1))
        return text[:at] + text[at + 1:], at, -1, f"without the quote at {at}"
    match = rng.choice(marks if kind < 3 and marks else found)
    return text[:match.start()] + " " + text[match.end():], match.start(), match.start() - match.end() + 1, f"without '{match.group()}' at {match.start()}"


def document_part(text, at):
    """The entry of the outermost level around a place, by its indentation: from a line that starts at the margin up to the next one."""
    starts = [0] + [match.start() for match in re.finditer(r"^(?=[^\s\]})])", text, re.M) if match.start()]
    start = max(each for each in starts if each <= at)
    return start, min([each for each in starts if each > start] + [len(text)])


def document_wrongs(texts, known, change, broken_texts, found, schemas=""):
    """What is wrong with the errors of broken documents; None where the break can be read. `known` are the errors before."""
    source, place, added = change

    def moved(item):
        at = offset(texts[item[0]], item[2], item[3])
        return item[1], item[0], at + added if item[0] == source and at >= place else at

    seen = [(item[1], item[0], offset(broken_texts[item[0]], item[2], item[3])) for item in found]
    wanted = [moved(item) for item in known]
    fresh = [item for item, key in zip(found, seen) if key not in wanted]
    if not any(item[1] in READING_CODES and not item[4] for item in fresh):
        return None
    codes_before = {item[1] for item in known}
    comma = added == 1 and broken_texts[source][place] == ","
    wrong = [f"{len(fresh)} errors"] if len(fresh) > 3 and not comma else []
    # A comma behind the colon of an entry or in its value leaves it another value, which is another mistake. Of several with one name only the
    # second is an error, which may be another one now.
    if checks := [item for item in fresh if item[4] and item[1] != "store.importMissing" and not comma and not (item[1] in ("document.duplicateArgument", "document.unknownName") and item[1] in codes_before) and "store.duplicateId" not in codes_before]:
        wrong.append("not an error of reading: " + ", ".join(f"{item[1]} ({item[2]},{item[3]})" for item in checks))
    start, end = document_part(texts[source], place)
    # A bracket or a quote may take the rest of the text with it, and without a header nothing is checked.
    lasting = place > texts[source].find(")") and [texts[source].count(mark) for mark in "()[]{}'\""] == [broken_texts[source].count(mark) for mark in "()[]{}'\""]
    codes = LASTING_CODES - ({"document.fieldType", "document.outOfRange"} if re.search(r"type at|value of|type of", schemas) else set())
    for item, key in zip(known, wanted):
        at = offset(texts[item[0]], item[2], item[3])
        if lasting and key not in seen and item[0] == source and not start <= at <= end and item[1] in codes:
            wrong.append(f"lost {item[1]} ({item[2]},{item[3]})")
    return wrong


def mutant_document(texts, rng):
    """The texts with one to four changes, and what they were."""
    texts, whats = list(texts), []
    for _ in range(rng.randint(1, 4)):
        source = rng.randrange(len(texts))
        text = texts[source]
        kind = rng.randrange(6)
        found = [match for match in DOCUMENT_TOKEN.finditer(text) if not match.group().startswith("//")]
        lines = text.splitlines(keepends=True)
        if not found:
            continue
        if kind < 2:
            change = broken_document(text, rng)
            texts[source] = change[0]
            whats.append(f"file {source} {change[3]}")
        elif kind < 4:
            match = rng.choice(found)
            others = [item.group() for item in found if kind == 3 or item.group()[0] == match.group()[0] or item.group()[0].isalpha() == match.group()[0].isalpha()]
            word = rng.choice(others)
            texts[source] = text[:match.start()] + word + text[match.end():]
            whats.append(f"file {source} '{word}' for '{match.group()}' at {match.start()}")
        else:
            index = rng.randrange(len(lines))
            texts[source] = "".join(lines[:index] + ([] if kind == 4 else [lines[index]] * 2) + lines[index + 1:])
            whats.append(f"file {source} {'without' if kind == 4 else 'twice'} line {index + 1}")
    return texts, whats


def observe_documents(port, cases):
    """The observation of each case, which are of two kinds."""
    result = [None] * len(cases)
    for kind in ("documentApi", "schemaApi"):
        places = [index for index, case in enumerate(cases) if case["kind"] == kind]
        for index, observation in zip(places, observe(ADAPTERS[port], [{key: value for key, value in cases[index].items() if key != "kind"} for index in places], kind)):
            result[index] = observation
    return result


def compared(observation):
    """What both ports must agree on: not the value of a document without an error, whose numbers each port writes in its own way."""
    read = (observation.get("document") or {}).get("read")
    return observation if not read or "errors" in read else dict(observation, document=dict(observation["document"], read=dict(read, value=None)))


def check_documents(args, ports, cases):
    rng = random.Random(args.seed)
    found = documents(cases)
    mutants = args.mutants is not None
    before = [document_errors(case, observation) for case, observation in zip(found, observe_documents(ports[0], found))]
    sound = [(case, []) for case, errors in zip(found, before) if errors is None]
    wrong = [(case, errors) for case, errors in zip(found, before) if isinstance(errors, list) and errors and all(item[0] >= 0 and item[4] for item in errors)]
    changed = []
    while len(changed) < (args.mutants if mutants else args.breaks):
        case, known = rng.choice(sound if len(changed) % 3 else wrong)
        texts = document_texts(case)
        if mutants:
            texts, whats = mutant_document(texts, rng)
            changed.append((case, known, None, "; ".join(whats), texts))
            continue
        source = rng.randrange(len(texts))
        change = broken_document(texts[source], rng)
        if change is not None:
            text, place, added, what = change
            changed.append((case, known, (source, place, added), f"file {source} {what}", texts[:source] + [text] + texts[source + 1:]))
    broken_cases = [with_document_texts(case, texts) for case, _, _, _, texts in changed]
    observed = {port: observe_documents(port, broken_cases) for port in ports}
    failures = []
    judged = errors = 0
    for index, (case, known, change, what, texts) in enumerate(changed):
        first = observed[ports[0]][index]
        failure = {"break": what, "case": {key: value for key, value in broken_cases[index]["api"].items() if value}, "known": known, "observed": {port: observed[port][index] for port in ports}}
        # The adapter names an input it does not take, such as a file that became empty, in its own words.
        if any(compared(observed[port][index]) != compared(first) for port in ports[1:]):
            failures.append(dict(failure, wrong=["the ports differ"]))
            continue
        seen = document_errors(case, first)
        if isinstance(seen, str):
            failures.append(dict(failure, wrong=[seen]))
            continue
        errors += seen is not None
        if mutants or seen is None:
            continue
        wrongs = document_wrongs(document_texts(case), known, change, texts, seen, "\n".join(case["api"].get("sources", [])))
        judged += wrongs is not None
        if wrongs:
            failures.append(dict(failure, wrong=wrongs))
    report = WORK / ("document-mutants.json" if mutants else "document-failures.json")
    report.write_text(json.dumps(failures, indent=1) + "\n", encoding="utf-8")
    for failure in failures[:args.shown]:
        print(f"--- {failure['break']}: {'; '.join(failure['wrong'])}")
    print(f"{len(changed)} {'mutants' if mutants else 'breaks'} of {len(sound)} sound documents and {len(wrong)} with an error, {errors} with an error" + ("" if mutants else f", {judged} of them of the reading")
          + f": {len(failures)} with {'a difference or crash' if mutants else 'a wrong finding'}" + (f"; see {report}" if failures else "."))
    return 1 if failures else 0


def document_self_test():
    text = "a: [x: 1\n  y: 2]\nb: 300\nc: [\n  z: 1\n]\n"
    rule, reading = (0, "document.outOfRange", 3, 4, True), (0, "document.missingColon", 1, 5, False)
    at = text.index(": 1")
    change, after = (0, at, 0), [text[:at] + " " + text[at + 1:]]
    # A break that can be read, a right answer, an error that follows, one that is lost, and one that the broken part may hide.
    assert document_wrongs([text], [], change, after, [(0, "document.unknownField", 1, 5, True)]) is None
    assert document_wrongs([text], [rule], change, after, [reading, rule]) == []
    assert document_wrongs([text], [], change, after, [(0, "document.missingField", 1, 4, True), reading]) == ["not an error of reading: document.missingField (1,4)"]
    assert document_wrongs([text], [], change, after, [reading] * 4) == ["4 errors"]
    assert document_wrongs([text], [rule], change, after, [reading]) == ["lost document.outOfRange (3,4)"]
    assert document_wrongs([text], [(0, "document.outOfRange", 2, 6, True)], change, after, [reading]) == []
    assert document_part(text, text.index("z")) == (text.index("c"), len(text))
    rng = random.Random(1)
    assert all(broken_document(text, rng)[0] != text for _ in range(50)) and broken_document("// nothing", rng) is None
    made = [mutant_document([text, text], random.Random(seed)) for seed in range(60)]
    assert made == [mutant_document([text, text], random.Random(seed)) for seed in range(60)] and sum(texts != [text, text] for texts, _ in made) > 40


def schema_self_test():
    def error(code, line, column):
        return {"code": code, "source": "schema0.gess", "line": line, "column": column}

    def judged(sources, known, change, errors, syntax):
        text, place, added, _ = change
        return schema_wrongs(sources, known, (0, place, added), {"errors": errors, "syntaxErrors": syntax, "texts": [text]})

    sources = ["schema :A as { a: :Number }\nschema :B as { a: :A, b: :Text min 1 }\nschema :C as { c: :Number step 0 }\n"]
    syntax, rule = error("schema.syntax", 1, 13), error("schema.invalidStep", 3, 31)
    at = sources[0].index("{")
    change = sources[0][:at] + " " + sources[0][at + 1:], at, 0, "without '{'"
    assert judged(sources, [], change, [], 0) is None
    assert judged(sources, [], change, [syntax], 1) == []
    # A finding that follows from the break, too many syntax errors, and a finding that has nothing to do with the break and is gone.
    assert judged(sources, [], change, [syntax, error("schema.unknownName", 2, 18)], 1) != []
    assert judged(sources, [], change, [syntax] * 3, 3) != []
    assert judged(sources, [rule], change, [syntax, rule], 1) == []
    assert judged(sources, [rule], change, [syntax], 1) == ["lost schema.invalidStep schema0.gess(3,31)"]
    # One in a declaration that names the broken one may be hidden, and one behind the break on its line moves with it.
    assert judged(sources, [error("schema.invalidBound", 2, 31)], change, [syntax], 1) == []
    moved = "  " + sources[0], 0, 2, "with two spaces"
    first = error("schema.invalidStep", 1, 20)
    assert judged(sources, [first], moved, [syntax, dict(first, column=22)], 1) == []
    assert judged(sources, [first], moved, [syntax, first], 1) != []
    rng = random.Random(1)
    assert all(broken_schema(sources[0], rng)[0] != sources[0] for _ in range(50)) and broken_schema("// nothing", rng) is None
    nested = [{"sources": [{"text": "on A() {}"}]}, {"api": {"sources": ["schema :A as {}"]}}, {"schemas": ["schema :A as {}"]}]
    assert schema_sets(nested) == [["schema :A as {}"]]
    # Mutants: the same seed gives the same ones, and each difference of the ports is one, also in an end or a further error.
    made = [mutant_schema(sources, random.Random(seed)) for seed in range(60)]
    assert made == [mutant_schema(sources, random.Random(seed)) for seed in range(60)]
    assert sum(texts != sources for texts, _ in made) > 50 and all(1 <= len(whats) <= 4 for _, whats in made) and mutant_schema(["// nothing"], rng) is not None
    answer = {"errors": [dict(syntax, endLine=1, endColumn=14)], "syntaxErrors": 1}
    assert differences({"csharp": answer, "swift": copy.deepcopy(answer)}) == []
    assert differences({"csharp": answer, "swift": {"errors": [dict(syntax, endLine=1, endColumn=15)], "syntaxErrors": 1}}) == ["the ports differ"]
    assert differences({"csharp": answer, "swift": dict(answer, errors=answer["errors"] * 2)}) == ["the ports differ"]
    assert differences({"csharp": {"importSetIssues": []}, "swift": {"importSetIssues": [rule]}}) == ["the ports differ"]
    assert differences({"csharp": {"failed": "a crash"}}) == ["csharp: a crash"]


def self_test():
    parse, missing = {"phase": "parse", "code": "parse.syntax", "symbol": None}, {"phase": "validate", "code": "validate.missingCallable", "symbol": "f"}
    assert wrong_findings([missing], []) is None
    assert wrong_findings([parse, missing], []) == [missing]
    assert wrong_findings([parse, missing], [missing]) == []
    rng = random.Random(1)
    text = "on A() { emit B() }"
    assert all(broken(text, rng)[0] != text for _ in range(50)) and broken("// nothing", rng) is None
    schema_self_test()
    document_self_test()
    print("Controls passed.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", action="append", choices=sorted(ADAPTERS), help="Port to check; repeat to compare both. Default: csharp")
    parser.add_argument("--schemas", action="store_true", help="Break the schema sets of the corpus instead of its programs.")
    parser.add_argument("--documents", action="store_true", help="Break the documents and store files of the corpus instead of its programs.")
    parser.add_argument("--mutants", type=int, help="Compare this many changed schema sets, or documents with --documents, in both ports instead.")
    parser.add_argument("--seed", type=int, default=SEED)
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
    cases = json.loads(requests.read_text(encoding="utf-8"))["cases"]
    ports = args.port or ["csharp"]
    if args.documents:
        return check_documents(args, ports, cases)
    if args.mutants:
        return check_mutants(args, ports, cases)
    if args.schemas:
        return check_schemas(args, ports, cases)
    valid = programs(cases)
    originals = observe(ADAPTERS[ports[0]], valid, "bytecode")
    valid = [case for case, observed in zip(valid, originals) if observed["status"] == "ok"]
    for case in valid:
        case["compile"] = dict(case["compile"], messages="error")
    rejected, compiled = (observe(ADAPTERS[ports[0]], valid, kind) for kind in ("compileError", "bytecode"))
    valid = [(case, first.get("diagnostics") or second.get("warnings", [])) for case, first, second in zip(valid, rejected, compiled)]
    cases = breaks([case for case, _ in valid], args.breaks, args.seed)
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
