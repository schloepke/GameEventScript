# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Exported functions called without a script: the scripted calls of a functionApi case and the observed trace lines
(specs/Conformance/MarkdownFormat.md#functionapi)."""
from core.corpus import InvalidDocument, closed
from checks.compiler_checks import exact
from checks.runtime_checks import LIMITS

INT64 = 2 ** 63


def text(raw, label):
    if not isinstance(raw, str) or not raw:
        raise InvalidDocument(label + ' is text')
    return raw


def number(raw, label, minimum, maximum=2 ** 31 - 1):
    if type(raw) is not int or not minimum <= raw <= maximum:
        raise InvalidDocument(label + ' is out of range')
    return raw


def flag(raw, name):
    value = raw.get(name, False)
    if type(value) is not bool:
        raise InvalidDocument(name + ' is Boolean')
    return value


def literals(raw, label):
    if not isinstance(raw, list) or any(not isinstance(item, str) or not item for item in raw):
        raise InvalidDocument(label + ' are a list of data literals')
    return raw


def limit(raw):
    # 0 and negative limits stay possible: the port must refuse them.
    return None if 'stepLimit' not in raw else number(raw['stepLimit'], 'A step limit', -1)


def step(raw):
    if not isinstance(raw, dict) or len(raw) != 1:
        raise InvalidDocument('A function step has one action')
    name, body = next(iter(raw.items()))
    if name == 'exports':
        if body is not True:
            raise InvalidDocument('A step without a target is true')
        target = None
    elif name == 'prepare':
        closed(body, {'id', 'name', 'labels', 'stepLimit'}, 'function preparation')
        labels = body.get('labels', [])
        if not isinstance(labels, list) or any(not isinstance(item, str) for item in labels):
            raise InvalidDocument('Labels are a list of text')
        target = {'id': text(body.get('id', body.get('name')), 'A function id'), 'name': text(body.get('name'), 'A function name'),
                  'labels': labels, 'stepLimit': limit(body)}
    elif name == 'call':
        closed(body, {'function', 'args', 'set', 'clear', 'receiver', 'stepLimit', 'steps'}, 'function call')
        # `args` are passed by the call itself; `set` changes some places of the argument buffer, which passes them all.
        buffered = 'set' in body or 'clear' in body
        if buffered and 'args' in body:
            raise InvalidDocument('A call passes arguments or uses the argument buffer')
        places = body.get('set', [])
        if not isinstance(places, list):
            raise InvalidDocument('The changed arguments are a list')
        for place in places:
            closed(place, {'index', 'value'}, 'changed argument')
            number(place.get('index'), 'An argument index', 0, 65534)
            text(place.get('value'), 'An argument')
        args = literals(body.get('args', []), 'Arguments')
        if len(args) > 6:
            raise InvalidDocument('A call passes at most six arguments; use the argument buffer')
        target = {'function': text(body.get('function'), 'A function id'), 'args': None if buffered else args, 'set': list(places),
                  'clear': flag(body, 'clear'), 'receiver': flag(body, 'receiver'), 'stepLimit': limit(body), 'steps': flag(body, 'steps')}
    elif name == 'host':
        closed(body, {'function', 'message', 'value', 'queue', 'publishSink'}, 'host step')
        target = {'function': text(body.get('function'), 'A function id'), 'message': text(body.get('message'), 'A message name'),
                  'value': text(body.get('value'), 'An argument'), 'queue': number(body.get('queue', 0), 'A queue limit', 0),
                  'publishSink': flag(body, 'publishSink')}
    else:
        raise InvalidDocument('Unknown function step')
    return {'action': name, 'target': target}


def prepare(case):
    if case.steps or case.assembler is not None:
        raise InvalidDocument('Function API requires no Steps or assembler')
    if not case.sources or len({source['program'] for source in case.sources}) != 1:
        raise InvalidDocument('Function API requires one Program')
    raw = case.metadata.get('functionApi')
    closed(raw, {'seed', 'steps'}, 'function API input')
    seed = raw.get('seed')
    if seed is not None and (type(seed) is not int or not -INT64 <= seed < INT64):
        raise InvalidDocument('A seed is an Int64')
    limits = case.metadata.get('runtimeLimits', {})
    closed(limits, LIMITS, 'runtime limits')
    for value in limits.values():
        number(value, 'A runtime limit', 1)
    steps = raw.get('steps')
    if not isinstance(steps, list) or not steps:
        raise InvalidDocument('Function API has steps')
    closed(case.expected, {'gesBlock', 'functions'}, 'function API expectation')
    trace(case.expected.get('functions'))
    return {'seed': None if seed is None else str(seed), 'limits': dict(limits), 'steps': [step(item) for item in steps]}


def trace(raw):
    if not isinstance(raw, list) or not raw or any(not isinstance(line, str) or not line for line in raw):
        raise InvalidDocument('A function trace is a list of lines')
    return raw


def compare(case, observed):
    closed(observed, {'status', 'detail', 'functions'}, 'function API observation')
    if observed.get('status') == 'error':
        if set(observed) - {'status', 'detail'} or not isinstance(observed.get('detail', ''), str):
            raise InvalidDocument('Invalid API error observation')
        return 'error', []
    if set(observed) != {'status', 'functions'} or observed['status'] != 'ok':
        raise InvalidDocument('Invalid function API outcome')
    actual = trace(observed['functions'])
    expected = list(case.expected['functions'])
    return ('passed', []) if exact(expected, actual) else ('failed', [{'path': '/functions', 'expected': expected, 'actual': actual}])
