#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Check the editor help of GameEventScript.Editing on the texts of the corpus.

1. For every script without errors the names that its expressions read and call must have the same declaration in the editor's query and in
   the binder's semantic tree.
2. Scripts, schemas and documents broken at one place (`--mutants`) are asked around that place: no request fails, and no answer lies
   outside the texts."""

import argparse
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "conformance/runner"))

from core.corpus import read_corpus  # noqa: E402
from core.runner import requests, supported  # noqa: E402

ADAPTER = ["dotnet", str(ROOT / "artifacts/csharp/conformance-adapter/bin/Release/net10.0/GameEventScript.ConformanceAdapter.dll")]
KINDS = {"scriptApi", "compileError", "compileMetadata", "bytecode", "bytecodeSnapshot", "functionApi", "loadError"}


def adapter(arguments, request):
    completed = subprocess.run([*ADAPTER, *arguments], input=json.dumps(request), capture_output=True, text=True, check=False)
    if completed.returncode != 0:
        raise SystemExit(f"The adapter failed: {completed.stderr.strip()}")
    return json.loads(completed.stdout)["editing"]


def texts_of_schemas(case):
    """A schema case as texts that an editor has open: its schemas and the documents it checks."""
    api = case["api"]
    documents = [api[name] for name in ("document", "readDocument") if isinstance(api[name], str) and api[name]]
    return {"id": case["id"], "kind": "editing", "sources": [], "compile": case["compile"], "requires": {"core": [], "optional": []},
            "schemas": [source if isinstance(source, str) else source["text"] for source in api["sources"]], "imports": [], "open": None,
            "api": {"documents": [{"name": f"document-{index + 1}.gesd", "text": text} for index, text in enumerate(documents)], "questions": []}}


def report(problems, text):
    for problem in problems[:60]:
        print(problem, file=sys.stderr)
    if problems:
        raise SystemExit(f"{len(problems)} {text}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--mutants", type=int, default=2000, help="how many broken texts to ask about, 0 for none")
    options = parser.parse_args()
    corpus = [case for case in read_corpus(sorted((ROOT / "conformance/suites").rglob("*.md"))) if supported(case)]
    request = requests([case for case in corpus if case.sources and case.kind in KINDS])
    found = adapter(["--editing-names"], request)
    report(found["problems"], f"of {found['names']} names have another declaration than the binder gives.")
    print(f"{found['names']} names of {found['sources']} scripts have the declaration that the binder gives.")
    if options.mutants == 0:
        return
    request = requests([case for case in corpus if case.kind in KINDS and case.sources or case.kind in ("schemaApi", "editing")])
    request["cases"] = [texts_of_schemas(case) if case["kind"] == "schemaApi" else case for case in request["cases"]]
    found = adapter(["--editing-mutants", str(options.mutants)], request)
    report(found["problems"], f"problems in {found['sources']} broken texts.")
    print(f"{found['places']} places of {found['sources']} broken texts have answers inside the texts ({found['completions']} completions, {found['hovers']} hovers, "
          f"{found['definitions']} definitions), the slowest in {found['slowestMilliseconds']:.0f} ms.")


if __name__ == "__main__":
    main()
