#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Check the formatter of both ports on the scripts, schemas and documents of the corpus and the examples.

1. Every text without errors is formatted, with the default settings and with others. Its words, literals and comments stay the same and in
   order, which this script reads on its own, and formatting the result again changes nothing.
2. `--mutants N` more texts come from these with random white space, line breaks and comments at random places. A text that the readers
   still accept must be formatted under the same rules; a formatter that refuses such a text has a defect.
3. The formatted scripts compile to the same bytecode as before, the formatted schemas have the same canonical form and hash, and the
   formatted documents the same value.
4. Both ports give the same bytes and find the same errors at the same places.

`--self-test` breaks correct results and requires each check to find it."""

import argparse
import json
import random
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "conformance/runner"))

from core.corpus import read_corpus  # noqa: E402
from core.runner import requests, supported  # noqa: E402

ADAPTERS = {
    "csharp": ["dotnet", str(ROOT / "artifacts/csharp/conformance-adapter/bin/Release/net10.0/GameEventScript.ConformanceAdapter.dll")],
    "swift": [str(ROOT / "artifacts/swift/conformance/release/ges-conformance-adapter")],
}
DEFAULT = {"indentStyle": None, "indentSize": None, "tabWidth": None, "maxLineLength": None, "endOfLine": None, "insertFinalNewline": None}
SETTINGS = [
    DEFAULT,
    DEFAULT | {"maxLineLength": 60},
    DEFAULT | {"maxLineLength": 20, "indentSize": 3, "endOfLine": "crlf"},
    DEFAULT | {"indentStyle": "tab", "insertFinalNewline": False, "maxLineLength": 100},
]
# The characters of a request to an adapter, which has a limit, and the texts of a case.
BATCH = 8_000_000
TEXTS = 500
TOKEN = re.compile(r'//[^\r\n]*|"(?:[^"]|"")*"|\'(?:[^\']|\'\')*\'|`[^`\r\n]*`|\w+|[^\w\s]')
# A word behind a number needs no space between them: `7mod 3`.
WORD_BEHIND_NUMBER = re.compile(r"(?<=\d)(?=(?:and|or|xor|mod|div|rem|in|is|as|has|default|when|otherwise|of|to|then|for|rolls)\b)")
SCRIPT_KINDS = {"scriptApi", "compileMetadata", "bytecode", "bytecodeSnapshot", "functionApi", "loadError"}


def tokens(text):
    """The words, literals, signs and comments of a text. White space behind a comment does not count."""
    found = []
    for token in TOKEN.findall(text.lstrip("\ufeff")):
        found += [token.rstrip(" \t")] if token.startswith("//") else WORD_BEHIND_NUMBER.split(token) if token[0].isdigit() else [token]
    return found


def observe(port, cases):
    """The observations of some cases by their ids."""
    found, batch, size = {}, [], 0
    for index, case in enumerate(cases):
        batch.append(case)
        size += len(json.dumps(case))
        if size < BATCH and index + 1 < len(cases):
            continue
        run = subprocess.run(ADAPTERS[port], input=json.dumps({"formatVersion": 1, "requestDigest": "0" * 64, "cases": batch}), capture_output=True, text=True, check=False, timeout=600)
        if run.returncode != 0:
            raise SystemExit(f"The {port} adapter failed: {run.stderr.strip()[-2000:]}")
        found |= json.loads(run.stdout)["observations"]
        batch, size = [], 0
    return found


def formatting(identity, language, texts, options):
    return {"id": identity, "kind": "formatting", "sources": [], "compile": {"debugInfo": [], "binaryRoundTrip": False}, "requires": {"core": [], "optional": []},
            "api": {"language": language, "options": options, "texts": texts}}


def format_texts(port, groups):
    """The results of each group of texts, which have one language and one setting."""
    parts = [(index, language, texts[start:start + TEXTS], options) for index, (language, texts, options) in enumerate(groups) for start in range(0, len(texts), TEXTS)]
    found = observe(port, [formatting(f"format/case-{number}", *part[1:]) for number, part in enumerate(parts)])
    results = [[] for _ in groups]
    for number, part in enumerate(parts):
        observation = found[f"format/case-{number}"]
        if observation["status"] != "ok":
            raise SystemExit(f"The {port} formatter failed: {observation}")
        results[part[0]] += observation["results"]
    return results


def corpus_texts(cases):
    """Every text of the corpus, the fixtures and the examples by its language."""
    texts = {"ges": {}, "gess": {}, "gesd": {}}
    for case in cases:
        for source in case["sources"]:
            texts["ges"].setdefault(source["text"])
        for schema in case.get("schemas") or []:
            texts["gess"].setdefault(schema)
        api = case.get("api") or {}
        if case["kind"] == "schemaApi":
            for source in api["sources"]:
                texts["gess"].setdefault(source if isinstance(source, str) else source["text"])
            documents = [api.get("document"), api.get("readDocument")] + [file["text"] for file in (api.get("store") or {}).get("files") or []]
        else:
            documents = [api.get("text")] if case["kind"] == "documentApi" else []
        for document in documents:
            # Some texts only test a limit of the reader, which fewer blanks no longer exceed.
            if isinstance(document, str) and len(document) < 1_000_000:
                texts["gesd"].setdefault(document)
    for folder in ("conformance/fixtures", "examples", "implementation/schemas"):
        for path in sorted((ROOT / folder).rglob("*.ges*")):
            if path.suffix[1:] in texts and "node_modules" not in path.parts and ".build" not in path.parts:
                texts[path.suffix[1:]].setdefault(path.read_text(encoding="utf-8"))
    return {language: list(found) for language, found in texts.items()}


def mangled(text, rng):
    """A text with other white space and more comments at random places between its tokens."""
    places = [match.start() for match in TOKEN.finditer(text)] + [len(text)]
    for count, place in enumerate(sorted((rng.choice(places) for _ in range(rng.randint(1, 6))), reverse=True)):
        gap = len(text[:place].rstrip(" \t"))
        choice = rng.randrange(8)
        if choice == 0:
            text = text[:place] + " " * rng.randint(1, 5) + text[place:]
        elif choice == 1:
            text = text[:gap] + "\t" + text[place:]
        elif choice == 2:
            text = text[:gap] + text[place:]
        elif choice == 3:
            text = text[:place] + "\n" * rng.randint(1, 4) + text[place:]
        elif choice == 4:
            text = text[:place] + "\r\n  " + text[place:]
        elif choice == 5:
            text = text[:place] + "// c" + str(count) + " \n" + text[place:]
        elif choice == 6:
            text = text[:place] + " " * rng.randint(0, 9) + "// c" + str(count) + "\n" + text[place:]
        else:
            end = text.find("\n", place)
            end = len(text) if end < 0 else end
            text = text[:end] + " " * rng.randint(0, 4) + "// c" + str(count) + "\t" + text[end:]
    return text


def problem(text, result, again):
    """What is wrong with the result of formatting a text and the result of formatting that again, or None."""
    if "errors" in result:
        return "the formatter refuses a correct text" if any(error["code"] == "format.changedSource" for error in result["errors"]) else None
    left, right = tokens(text), tokens(result["text"])
    if left != right:
        index = next((index for index, pair in enumerate(zip(left, right)) if pair[0] != pair[1]), min(len(left), len(right)))
        return f"token {index} changes from {left[index:index + 3]} to {right[index:index + 3]}"
    if again != result:
        return "formatting twice gives another text"
    if re.search(r"[ \t](?=[\r\n]|$)", re.sub(r'"(?:[^"]|"")*"|\'(?:[^\']|\'\')*\'', "''", result["text"])) and "//" not in text:
        return "white space stands at the end of a line"
    return None


def check_texts(port, groups):
    """The results of the groups and what is wrong with them."""
    results = format_texts(port, groups)
    repeated = format_texts(port, [(language, [result.get("text", "") for result in group], options) for (language, _, options), group in zip(groups, results)])
    problems = []
    for (language, texts, options), group, again in zip(groups, results, repeated):
        for text, result, second in zip(texts, group, again):
            if (found := problem(text, result, second)) is not None:
                problems.append(f"{port} {language} {json.dumps({key: value for key, value in options.items() if value is not None})}: {found}\n{text}\n---- {result.get('text', result)}")
    return results, problems


def meaning(observation):
    """What an observation says about a program, schema set or document, apart from places in its text."""
    if isinstance(observation, dict):
        return {key: meaning(value) for key, value in observation.items() if key not in ("detail", "warnings", "line", "column", "endLine", "endColumn")}
    return [meaning(value) for value in observation] if isinstance(observation, list) else observation


def check_meaning(port, cases, formatted):
    """Programs, schema sets and documents of the corpus give the same bytecode, canonical form and value when they are formatted."""
    before, after = [], []
    seen = set()
    for case in cases:
        changed = dict(case)
        if case["kind"] in SCRIPT_KINDS:
            # A snapshot has every instruction and constant; debug information names places, which change.
            program = case["sources"][0]["program"] if case["sources"] else None
            sources = [source for source in case["sources"] if source["program"] == program]
            base = {key: case[key] for key in ("handles", "schemas", "imports", "open") if key in case}
            base |= {"kind": "bytecodeSnapshot", "compile": {"debugInfo": [], "binaryRoundTrip": False, "messages": "off"}, "requires": {"core": [], "optional": []}}
            case, changed = base | {"sources": sources}, base | {"sources": [source | {"text": formatted["ges"].get(source["text"], source["text"])} for source in sources]}
            if not sources:
                continue
        elif case["kind"] == "schemaApi":
            api = case["api"]
            changed["api"] = api | {"sources": [formatted["gess"].get(source, source) for source in api["sources"]], "document": formatted["gesd"].get(api["document"], api["document"])}
        elif case["kind"] == "documentApi" and isinstance(case["api"].get("text"), str):
            changed["api"] = case["api"] | {"text": formatted["gesd"].get(case["api"]["text"], case["api"]["text"])}
        else:
            continue
        key = json.dumps({key: value for key, value in case.items() if key != "id"}, sort_keys=True)
        if changed == case or key in seen:
            continue
        seen.add(key)
        identity = f"meaning/case-{len(before)}"
        before.append(case | {"id": identity})
        after.append(changed | {"id": identity})
    left, right = observe(port, before), observe(port, after)
    return len(before), [f"{port}: the formatted text means something else\n{json.dumps(case)[:3000]}\n{str(meaning(left[case['id']]))[:600]}\n{str(meaning(right[case['id']]))[:600]}"
                         for case in after if left[case["id"]]["status"] != "error" and meaning(left[case["id"]]) != meaning(right[case["id"]])]


def differences(groups, results):
    """The texts that two ports format in two ways."""
    (left_port, left), (right_port, right) = results.items()
    return [f"{language}: {left_port} and {right_port} differ\n{text}\n---- {one.get('text', one)}\n---- {other.get('text', other)}"
            for (language, texts, _), ones, others in zip(groups, left, right) for text, one, other in zip(texts, ones, others) if one != other]


def report(problems):
    for found in problems[:20]:
        print(found, file=sys.stderr)
    if problems:
        raise SystemExit(f"{len(problems)} problems of the formatter.")


def self_test():
    text = "on A { // one\n  emit B(x: 1, y: 'a  b')\n}"
    good = {"text": "on A { // one\n    emit B(x: 1, y: 'a  b')\n}\n"}
    wrong = {
        "a lost comment": good["text"].replace(" // one", ""),
        "a changed comment": good["text"].replace("one", "two"),
        "a lost word": good["text"].replace("y: ", ""),
        "two words joined": good["text"].replace("emit B", "emitB"),
        "a changed text": good["text"].replace("a  b", "a b"),
        "another order": good["text"].replace("x: 1, y: 'a  b'", "y: 'a  b', x: 1"),
    }
    failures = [] if problem(text, good, good) is None else ["a correct result"]
    failures += [name for name, result in wrong.items() if problem(text, {"text": result}, {"text": result}) is None]
    if problem(text, good, {"text": good["text"] + "\n"}) is None:
        failures.append("a second change")
    if problem(text, {"errors": [{"code": "format.changedSource", "line": 1, "column": 1}]}, {}) is None:
        failures.append("a refused text")
    if not differences([("ges", [text], DEFAULT)], {"csharp": [[good]], "swift": [[{"text": text}]]}):
        failures.append("a difference of the ports")
    if failures:
        raise SystemExit("The checks judge wrongly: " + ", ".join(failures))
    print(f"The checks accept a correct result and find {len(wrong) + 3} wrong ones.")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--port", choices=sorted(ADAPTERS), action="append", help="a port to check; repeat for several (default: both)")
    parser.add_argument("--mutants", type=int, default=4000, help="how many mangled texts to format, 0 for none")
    parser.add_argument("--seed", type=int, default=1)
    parser.add_argument("--self-test", action="store_true")
    options = parser.parse_args()
    if options.self_test:
        self_test()
        return
    ports = options.port or sorted(ADAPTERS)
    cases = requests([case for case in read_corpus(sorted((ROOT / "conformance/suites").rglob("*.md"))) if supported(case)])["cases"]
    texts = corpus_texts(cases)
    groups = [(language, found, setting) for setting in SETTINGS for language, found in texts.items()]
    plain = len(groups)
    rng = random.Random(options.seed)
    for language, found in texts.items():
        short = [text for text in found if len(text) < 6000]
        for setting in SETTINGS:
            groups.append((language, [mangled(rng.choice(short), rng) for _ in range(options.mutants // 12)], setting))
    results = {}
    for port in ports:
        results[port], problems = check_texts(port, groups)
        report(problems)
        formatted = {language: {text: result["text"] for text, result in zip(found, group) if "text" in result} for (language, found, _), group in zip(groups, results[port])}
        # With the longest lines broken and everything else changed that a setting can change.
        broken = {language: {text: result["text"] for text, result in zip(found, group) if "text" in result} for (language, found, _), group in zip(groups[6:9], results[port][6:9])}
        formatted = {language: {text: result["text"] for text, result in zip(found, group) if "text" in result} for (language, found, _), group in zip(groups[:3], results[port][:3])}
        same = 0
        for version in (formatted, broken):
            count, problems = check_meaning(port, cases, version)
            report(problems)
            same += count
        accepted = sum("text" in result for group in results[port][plain:] for result in group)
        print(f"{port}: {sum(len(found) for found in formatted.values())} of {sum(len(found) for found in texts.values())} texts in {len(SETTINGS)} settings and {accepted} of "
              f"{sum(len(group) for group in results[port][plain:])} mangled texts keep their words and comments and stay as they are when formatted again; {same} programs, schemas and documents mean the same.")
    if len(ports) == 2:
        report(differences(groups, results))
        print("Both ports give the same texts and errors.")


if __name__ == "__main__":
    main()
