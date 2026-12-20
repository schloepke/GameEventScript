#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Prepare the schemaApi requests whose generation layouts the C# fixture exporter writes for a layout-bound client.

The independent corpus parser prepares each case as the runner sends it. Only the codec cases of the schema-values
capability are selected (schema_api_checks.codec_case), with the decodings of computed fields that schema-computed adds,
the handle ids that schema-values also answers (schema_api_checks.ids_case), and the change bases of the change-bases capability (schema_api_checks.change_base_case); a client without schema sources
skips the others. Each request adds its parameters as literals, which the exporter binds. With --check, it instead verifies that an exported fixture
directory holds exactly these cases and their current Markdown documents (manifest SHA-256), so that a stale export fails
before the run.
"""
import argparse
import json
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'conformance/runner'))
from checks import schema_api_checks
from core.corpus import read_corpus


def literal(parameter):
    """A parameter as the literal the exporter binds: a numeric value gives its digits and unit symbol."""
    if 'literal' in parameter:
        return parameter['literal']
    value = parameter['value']
    unit = value.get('unit', '')
    if unit.startswith(':'):
        raise ValueError('A numeric parameter names its unit by symbol: ' + parameter['name'])
    return value['value'] + unit


def prepare(corpus):
    cases = read_corpus(sorted(Path(corpus).rglob('*.md')))
    requests = []
    for case in cases:
        if case.kind != 'schemaApi' or not (schema_api_checks.codec_case(case, computed=True) or schema_api_checks.change_base_case(case) or schema_api_checks.ids_case(case)):
            continue
        api = schema_api_checks.prepare(case)
        parameters = [{'name': parameter['name'], 'literal': literal(parameter)} for parameter in api['parameters']]
        requests.append(dict(id=case.id, api=api, parameters=parameters, documentSha256=case.document.digest.upper()))
    return requests


def check(corpus, directory):
    expected = [(request['id'], request['documentSha256']) for request in prepare(corpus)]
    rows = (Path(directory) / 'manifest.tsv').read_text(encoding='utf-8').splitlines()
    if not rows or rows[0] != 'GES-SCHEMA-FIXTURES-V1':
        return 'unknown manifest header'
    recorded = [(row.split('\t')[0], row.split('\t')[2]) for row in rows[1:]]
    if recorded != expected:
        stale = sorted(set(recorded) ^ set(expected))
        return 'stale schema fixtures: ' + ', '.join(case for case, _ in stale[:5])
    return None


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('corpus', type=Path)
    parser.add_argument('output', type=Path, help='the requests file, or with --check the fixture directory')
    parser.add_argument('--check', action='store_true')
    args = parser.parse_args()
    if args.check:
        problem = check(args.corpus, args.output)
        if problem:
            sys.exit(problem)
        sys.exit(0)
    if 'artifacts' not in args.output.resolve().parts:
        parser.error('Generated requests must be written below artifacts')
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(prepare(args.corpus)), encoding='utf-8')
