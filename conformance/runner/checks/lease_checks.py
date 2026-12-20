# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Leases of one lease type without host and network: the scripted policy and steps of a schemaApi case and the observed
trace lines (specs/Conformance/MarkdownFormat.md#schemaapi)."""
from core.corpus import InvalidDocument, closed
from checks import change_checks

# The steps and what each takes: nothing but `true`, an integer from 0, a handle, a list of handles or a mapping.
NUMBER_STEPS = ('suspend', 'resume', 'close', 'releaseSession', 'clock', 'advance')
HANDLE_STEPS = ('holder', 'release')
FLAG_STEPS = ('open', 'entries', 'next')
STEPS = NUMBER_STEPS + HANDLE_STEPS + FLAG_STEPS + ('request', 'check', 'mayChange', 'removed')
# A policy answers with a grant, leaves the lease to its holder, refuses with an optional detail or throws.
ANSWERS = ('grant', 'leased', 'refuse', 'fail')


def handle(raw):
    if not isinstance(raw, str) or not change_checks.HANDLE.match(raw):
        raise InvalidDocument('A lease entry is a handle')
    return raw


def answer(raw):
    closed(raw, set(ANSWERS) | {'idle', 'grace'}, 'lease policy answer')
    kind = [name for name in ANSWERS if name in raw]
    if len(kind) != 1 or ({'idle', 'grace'} & set(raw)) and kind != ['grant']:
        raise InvalidDocument('A lease policy answer is one of ' + ', '.join(ANSWERS) + '; only a grant has times')
    if kind == ['grant'] and (not isinstance(raw['grant'], str) or not raw['grant']):
        raise InvalidDocument('A granted record is a data literal')
    if kind == ['refuse'] and raw['refuse'] is not True and (not isinstance(raw['refuse'], str) or not change_checks.TAG.match(raw['refuse'])):
        raise InvalidDocument('A refusal is true or has a detail tag')
    if kind[0] in ('leased', 'fail') and raw[kind[0]] is not True:
        raise InvalidDocument('A lease policy answer without a value is true')
    for name in ('idle', 'grace'):
        if name in raw and type(raw[name]) is not int:
            raise InvalidDocument('The times of a grant are whole microseconds')
    return raw


def request(raw):
    """A change request of a session, whose author is the session's number unless given."""
    closed(raw, {'session', 'author', 'overwrite', 'operations'}, 'lease request')
    change_checks.integer(raw.get('session'), 'A session', 0)
    body = {'author': raw.get('author', max(1, raw['session'])), 'transaction': 1, 'operations': raw.get('operations')}
    if 'overwrite' in raw:
        body['overwrite'] = raw['overwrite']
    change_checks.request(body)
    return {'session': raw['session'], 'request': body}


def step(raw):
    if not isinstance(raw, dict) or len(raw) != 1 or next(iter(raw)) not in STEPS:
        raise InvalidDocument('A lease step has one action')
    name, target = next(iter(raw.items()))
    if name in NUMBER_STEPS:
        change_checks.integer(target, 'The number of a lease step', 0)
    elif name in HANDLE_STEPS:
        handle(target)
    elif name in FLAG_STEPS:
        if target is not True:
            raise InvalidDocument('A lease step without a target is true')
    elif name == 'removed':
        if not isinstance(target, list) or not target:
            raise InvalidDocument('Removed entries are a list of handles')
        for item in target:
            handle(item)
    elif name == 'mayChange':
        closed(target, {'entry', 'session'}, 'lease question')
        handle(target.get('entry'))
        change_checks.integer(target.get('session'), 'A session', 0)
    else:
        target = request(target)
    return {'action': name, 'target': target}


def setup(raw):
    """The limit per session and the answers of the policy in order."""
    policy = raw.get('policy', [])
    if not isinstance(policy, list):
        raise InvalidDocument('A lease script has a list of policy answers')
    if 'maxPerSession' in raw:
        change_checks.integer(raw['maxPerSession'], 'The leases per session', 1)
    return {'maxPerSession': raw.get('maxPerSession'), 'policy': [answer(item) for item in policy]}


def prepare(raw):
    """The input of an adapter: the limit per session, the answers of the policy in order and the steps."""
    closed(raw, {'maxPerSession', 'policy', 'steps'}, 'lease script')
    steps = raw.get('steps')
    if not isinstance(steps, list) or not steps:
        raise InvalidDocument('A lease script has steps')
    return {**setup(raw), 'steps': [step(item) for item in steps]}


def trace(raw):
    if not isinstance(raw, list) or any(not isinstance(line, str) for line in raw):
        raise InvalidDocument('A lease trace is a list of lines')
    return raw
