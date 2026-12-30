# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Single-Program source execution using the shared runtime observation oracle."""
from core.corpus import InvalidDocument, closed
from checks import handle_setup, runtime_checks


def prepare(case):
    closed(case.metadata, {'gesBlock', 'id', 'kind', 'level', 'categories', 'tags', 'requires',
                           'sources', 'compile', 'runtimeLimits', 'comparison', 'random', 'hostCount', 'nativeHandlers', 'stepActions', 'deferredPrograms', 'publishSink', 'handles', 'schemas', 'imports', 'open'}, 'supported script metadata')
    closed(case.expected, {'gesBlock', 'steps', 'initialization', 'resolvedRefs'}, 'supported script expectation')
    if (not case.sources and not case.metadata.get('nativeHandlers')):
        raise InvalidDocument('Script execution requires source Programs or native handlers')
    return runtime_checks.prepare(case)


def compare(case, observed):
    closed(observed, {'status', 'detail', 'runtime'}, 'script observation')
    if observed.get('status') == 'error':
        if 'runtime' in observed or not isinstance(observed.get('detail', ''), str):
            raise InvalidDocument('Invalid script execution error')
        return 'error', []
    if observed.get('status') != 'ok':
        raise InvalidDocument('Invalid script observation status')
    differences = runtime_checks.compare(case, observed.get('runtime'))
    for host in observed['runtime']['hosts']:
        if 'resolvedRefs' not in host:
            raise InvalidDocument('Missing resolved ref observations')
    handle_setup.compare(case, observed['runtime']['hosts'],
                           lambda path, expected, actual: None if expected == actual else differences.append({'path': path, 'expected': expected, 'actual': actual}))
    return ('failed' if differences else 'passed'), differences
