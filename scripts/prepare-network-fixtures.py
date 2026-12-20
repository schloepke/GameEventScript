#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Prepare the networkApi requests whose server side the C# fixture exporter records for a client-only port.

The independent corpus parser prepares each case as the runner sends it. Only cases without the optional network
capabilities a client port lacks (network-datagram, network-encryption, network-client-stores) are recorded; a client
port skips the others. Cases whose network lists several views (network-store-views) are recorded with their layout.
Cases with a server end (network-server-end), resuming servers (network-resume) and leases (network-leases) are recorded
with the server end and its leases, which the replay stands in for.
Cases with ids of several values (network-id-values) are recorded like any other; the client takes such ids as Text.
With --check, it instead verifies that an exported fixture directory records exactly these cases and their current
Markdown documents (manifest SHA-256), so that a stale export fails before the replay.
"""
import argparse
import json
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'conformance/runner'))
from checks import network_checks
from core.corpus import read_corpus


# The capabilities whose cases a client port runs: those of the server side, which the recording replays, the views
# of a handle type, which the client reads from the layout, and ids of several values, which it takes as their Text.
REPLAYED = {'network-server-end', 'network-resume', 'network-store-views', 'network-leases', 'network-id-values'}


def prepare(corpus):
    cases = read_corpus(sorted(Path(corpus).rglob('*.md')))
    requests = []
    for case in cases:
        if case.kind != 'networkApi':
            continue
        api = network_checks.prepare(case)
        if network_checks.needed_capabilities(api) - REPLAYED:
            continue
        requests.append(dict(id=case.id, api=api, documentSha256=case.document.digest.upper()))
    return requests


def check(corpus, directory):
    expected = [(request['id'], request['documentSha256']) for request in prepare(corpus)]
    rows = (Path(directory) / 'manifest.tsv').read_text(encoding='utf-8').splitlines()
    if not rows or rows[0] != 'GES-NETWORK-FIXTURES-V1':
        return 'unknown manifest header'
    recorded = [(row.split('\t')[0], row.split('\t')[2]) for row in rows[1:]]
    if recorded != expected:
        stale = sorted(set(recorded) ^ set(expected))
        return 'stale network fixtures: ' + ', '.join(case for case, _ in stale[:5])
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
