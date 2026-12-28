# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Lifecycle fixture inputs and independent action-result assertions."""
import re

from core.corpus import InvalidDocument, closed
from checks.compiler_checks import LINK_NULLABLE, diagnostic
from checks.lifecycle_checks import document_limits, duration
from checks import change_checks, lease_checks
from runtime.native_handlers import tags as tag_names

OPERATIONS = {'loadProgram', 'detachProgram', 'subscribeHandler', 'unsubscribeHandler', 'advanceMicroseconds', 'resetHost', 'startHost', 'setStorageLimit', 'setStoreDocumentLimits', 'reportChanges', 'acceptSubscription', 'loadStores', 'printStores', 'measureDocument', 'submitChangeRequest', 'checkChangeRequest', 'answerChangeRequest', 'receiveChangeAnswer', 'compensateChangeRequest', 'receiveCompensationAnswer', 'wantsMessage', 'handlerRevisionChanged', 'lease', 'callFunction'}
CHANGE_KINDS = ('created', 'changed', 'removed')
# A Program load fails while linking; a store load or a measurement while reading the document, a store print because the host could
# not load it.
ERROR_PHASES = {'loadProgram': ('link',), 'loadStores': ('store',), 'printStores': ('store',), 'measureDocument': ('store',)}
TYPE = re.compile(r'@[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*')
HANDLE = re.compile(r'@[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*:.+', re.S)
# A message name as Wants takes it: an ordinary name, or a system endpoint name, which Wants answers with false.
MESSAGE = re.compile(r'[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*|initialization|undeliverable')


def actions(raw, programs, deferred, handlers):
    if not isinstance(raw, list):
        raise InvalidDocument('Expected host action sequence')
    result = []
    for action in raw:
        closed(action, OPERATIONS | {'expectResult', 'expectError', 'expectErrors'}, 'host action')
        operations = OPERATIONS & action.keys()
        if len(operations) != 1:
            raise InvalidDocument('Exactly one host action required')
        operation = next(iter(operations))
        target = action[operation]
        targets = deferred if operation == 'loadProgram' else programs if operation == 'detachProgram' else handlers
        if operation in ('advanceMicroseconds', 'setStorageLimit'):
            # A storage limit is a nonnegative Int64 byte count like a duration; 0 means no limit.
            duration(target)
        elif operation == 'setStoreDocumentLimits':
            target = document_limits(target)
        elif operation == 'reportChanges':
            changes(target)
        elif operation == 'acceptSubscription':
            accepted(target)
        elif operation == 'loadStores':
            stores(target)
        elif operation == 'printStores':
            printed(target)
        elif operation == 'measureDocument':
            document(target, 'measurement')
        elif operation in ('submitChangeRequest', 'checkChangeRequest'):
            change_checks.request(target, session=operation == 'submitChangeRequest')
        elif operation == 'lease':
            # One step on the host's leases as in a schemaApi case. Only advanceMicroseconds moves time.
            target = lease_checks.step(target)
            if target['action'] == 'clock' or target['action'] == 'advance' and target['target'] != 0:
                raise InvalidDocument('advanceMicroseconds moves the clock of the leases')
        elif operation == 'answerChangeRequest':
            change_checks.answer_action(target)
        elif operation == 'receiveChangeAnswer':
            change_checks.receive_action(target)
        elif operation == 'compensateChangeRequest':
            change_checks.compensate_action(target)
        elif operation == 'receiveCompensationAnswer':
            change_checks.compensation_answer_action(target)
        elif operation == 'wantsMessage':
            target = wanted(target)
        elif operation == 'callFunction':
            target = called(target, programs | set(deferred))
        elif operation in ('resetHost', 'startHost', 'handlerRevisionChanged'):
            # The host itself is the only target. A reset or start reports whether the host accepted the call; a revision
            # check whether HandlerRevision changed since the previous check, or since the host was built.
            if target != 'host':
                raise InvalidDocument('Host actions target host')
        elif not isinstance(target, str) or target not in targets:
            raise InvalidDocument('Unknown host action target')
        if 'expectResult' in action:
            action_result(operation, action['expectResult'])
        # `expectError` constrains the first diagnostic; `expectErrors` lists every diagnostic in order.
        if 'expectError' in action or 'expectErrors' in action:
            if operation not in ERROR_PHASES or 'expectResult' in action or ('expectError' in action and 'expectErrors' in action):
                raise InvalidDocument('Only loads, store prints and measurements support an exclusive error expectation')
            expected = action['expectErrors'] if 'expectErrors' in action else [action['expectError']]
            if not isinstance(expected, list) or not expected:
                raise InvalidDocument('Expected load diagnostics')
            for item in expected:
                diagnostic(item, expectation=True, phases=ERROR_PHASES[operation], nullable=LINK_NULLABLE)
        result.append({'operation': operation, 'target': target})
    return result


def action_result(operation, value):
    # A measurement gives the exact counts of a text and the percentage of the limits they use, a function call the line
    # `completed <value>` or how else it ended, every other action a Boolean.
    if operation == 'callFunction':
        from checks import function_checks  # Imports the limits of runtime_checks, which imports this module.
        function_checks.text(value, 'A function result')
        return
    if operation != 'measureDocument':
        if type(value) is not bool:
            raise InvalidDocument('Expected Boolean action result')
        return
    closed(value, {'scalars', 'items', 'percent'}, 'document usage')
    if len(value) != 3 or any(type(count) is not int or not 0 <= count < 2**31 for count in value.values()):
        raise InvalidDocument('A document usage has its scalars, items and percent')


def called(raw, programs):
    # A call of an exported function through the host, prepared at the first call of the same program, name, labels, step limit
    # and seed. `callLimit` is the limit of this call alone and `steps` adds the executed steps to the result.
    from checks import function_checks
    closed(raw, {'program', 'name', 'labels', 'args', 'stepLimit', 'callLimit', 'seed', 'steps'}, 'function call')
    program = raw.get('program', 'main')
    if program not in programs:
        raise InvalidDocument('A called function names its program')
    labels = raw.get('labels', [])
    if not isinstance(labels, list) or any(not isinstance(item, str) for item in labels):
        raise InvalidDocument('Labels are a list of text')
    args = function_checks.literals(raw.get('args', []), 'Arguments')
    seed = raw.get('seed')
    if seed is not None and (type(seed) is not int or not -2**63 <= seed < 2**63):
        raise InvalidDocument('A seed is an Int64')
    limits = {key: None if key not in raw else function_checks.number(raw[key], 'A step limit', 1) for key in ('stepLimit', 'callLimit')}
    return {'program': program, 'name': function_checks.text(raw.get('name'), 'A function name'), 'labels': labels, 'args': args, **limits,
            'seed': None if seed is None else str(seed), 'steps': function_checks.flag(raw, 'steps')}


def wanted(raw):
    # The message a Wants call asks about: its name and its tags as given, with or without `#`; no tags by default.
    closed(raw, {'name', 'tags'}, 'wanted message')
    if not isinstance(raw.get('name'), str) or not MESSAGE.fullmatch(raw['name']):
        raise InvalidDocument('A wanted message names a message')
    return {'name': raw['name'], 'tags': tag_names(raw.get('tags', []))}


def stores(raw):
    # A store document to load, or the scenario's last printed text, and, optionally, the handle types it replaces;
    # without them the header's types.
    document(raw, 'store load', {'types'})
    type_names(raw)


def document(raw, name, more=frozenset()):
    # A document text, or the scenario's last printed one.
    closed(raw, {'document', 'printed'} | more, name)
    if ('document' in raw) == ('printed' in raw):
        raise InvalidDocument(f'A {name} names its document text or the printed text')
    if 'document' in raw and not isinstance(raw['document'], str):
        raise InvalidDocument(f'A {name} names its document text')
    if 'printed' in raw and raw['printed'] is not True:
        raise InvalidDocument(f'A {name} of the printed text sets printed to true')


def printed(raw):
    # The handle types to print in section order; without them every type the host owns. `blocks` writes the records of
    # state schemas with a block form as blocks. `committed` instead compares the print with the one the commit writer made of
    # the last commit before it counted.
    closed(raw, {'types', 'blocks', 'committed'}, 'store print')
    if 'committed' in raw and (raw['committed'] is not True or len(raw) > 1):
        raise InvalidDocument('A store print is compared with the last commit when only committed is true')
    if 'blocks' in raw and raw['blocks'] is not True:
        raise InvalidDocument('A store print writes blocks when blocks is true')
    type_names(raw)


def type_names(raw):
    if 'types' in raw:
        types = raw['types']
        if not isinstance(types, list) or any(not isinstance(t, str) or not t for t in types) or len(set(types)) != len(types):
            raise InvalidDocument('A store action lists distinct type names')


def projection(raw):
    # The view of a type with several, named by its projection without `:`; left out for the full state.
    if 'projection' in raw and (not isinstance(raw['projection'], str) or not TYPE.fullmatch('@' + raw['projection'])):
        raise InvalidDocument('A view is named by its projection without :')


def changes(raw):
    # One reported batch: each change names a handle, its kind and, unless it removes the entry, the new state as a record
    # literal the source answers from then on.
    if not isinstance(raw, list) or not raw:
        raise InvalidDocument('Expected a non-empty batch of reported changes')
    for change in raw:
        closed(change, {'handle', 'kind', 'record', 'projection'}, 'reported change')
        projection(change)
        if not isinstance(change.get('handle'), str) or not HANDLE.fullmatch(change['handle']):
            raise InvalidDocument('A reported change names a handle in its text form')
        if change.get('kind') not in CHANGE_KINDS:
            raise InvalidDocument('A reported change is created, changed or removed')
        if (change['kind'] == 'removed') == ('record' in change) or ('record' in change and not isinstance(change['record'], str)):
            raise InvalidDocument('A created or changed entry reports its record text, a removed one none')


def accepted(raw):
    # An accepted subscription: its target, `@Type` for a store, `root <handle>` for a root's parts or a handle text, and the initial state the cache applied
    # before the answer, without reporting it, as handles with record literals.
    closed(raw, {'target', 'fill', 'projection'}, 'accepted subscription')
    projection(raw)
    target = raw.get('target')
    if isinstance(target, str) and target.startswith('root '):
        target = target[5:]
    if not isinstance(target, str) or not (HANDLE.fullmatch(target) or TYPE.fullmatch(target)):
        raise InvalidDocument('An accepted subscription names a store, a root or a handle')
    fill = raw.get('fill')
    if not isinstance(fill, list):
        raise InvalidDocument('An accepted subscription lists its initial state')
    for entry in fill:
        closed(entry, {'handle', 'record'}, 'initial state')
        if not isinstance(entry.get('handle'), str) or not HANDLE.fullmatch(entry['handle']) or not isinstance(entry.get('record'), str):
            raise InvalidDocument('An initial state names a handle and its record text')


def prepare(case, native):
    programs = {s['program'] for s in case.sources}
    deferred = case.metadata.get('deferredPrograms', [])
    if not isinstance(deferred, list) or any(not isinstance(p, str) or p not in programs for p in deferred) or len(set(deferred)) != len(deferred):
        raise InvalidDocument('Invalid deferred Programs')
    handlers = {h['id'] for h in native}
    for definition, authored in zip(native, case.metadata.get('nativeHandlers', [])):
        definition['actions'] = actions(authored.get('actions', []), programs, deferred, handlers)
    steps = case.metadata.get('stepActions', {})
    closed(steps, {s['step'] for s in case.steps}, 'step action IDs')
    return {'deferredPrograms': deferred, 'stepActions': {
        key: actions(value, programs, deferred, handlers) for key, value in steps.items()}}


def compare(case, observed, step, check):
    if not isinstance(observed, list):
        raise InvalidDocument('Expected action invocation sequence')
    definitions = {('native/' + h.get('id', f'native-{i + 1:04}')): h.get('actions', [])
                   for i, h in enumerate(case.metadata.get('nativeHandlers', []))}
    if step is not None:
        definitions['step/' + step] = case.metadata.get('stepActions', {}).get(step, [])
    mandatory = bool(step is not None and definitions['step/' + step])
    check('/actions/stepInvocation', mandatory, bool(observed and observed[0].get('origin') == 'step/' + str(step)))
    seen_step = False
    for call_index, call in enumerate(observed):
        closed(call, {'origin', 'results'}, 'action invocation')
        origin = call.get('origin')
        if not isinstance(origin, str) or origin not in definitions:
            raise InvalidDocument('Unknown action origin')
        if origin.startswith('step/'):
            if seen_step or call_index != 0:
                raise InvalidDocument('Duplicate or misplaced step actions')
            seen_step = True
        expected = definitions[origin]
        results = call.get('results')
        if not isinstance(results, list) or len(results) != len(expected) or not expected:
            raise InvalidDocument('Incomplete action results')
        for index, (action, result) in enumerate(zip(expected, results)):
            closed(result, {'result', 'errors'}, 'action result')
            if set(result) != {'result', 'errors'}:
                raise InvalidDocument('Incomplete action result')
            errors = result['errors']
            if not isinstance(errors, list):
                raise InvalidDocument('Expected action diagnostics')
            path = '/actions/' + str(call_index) + '/' + str(index)
            if not errors:
                action_result(next(iter(OPERATIONS & action.keys())), result['result'])
                check(path + '/error', action.get('expectError', action.get('expectErrors')), None)
                if 'expectResult' in action:
                    check(path + '/result', action['expectResult'], result['result'])
            else:
                for error in errors:
                    diagnostic(error, phases=('link', 'store'))
                if result['result'] is not None:
                    raise InvalidDocument('Error action has a result')
                if 'expectErrors' in action:
                    expected_errors = action['expectErrors']
                    check(path + '/errors/count', len(expected_errors), len(errors))
                    for position, (expectation, error) in enumerate(zip(expected_errors, errors)):
                        for key, value in expectation.items():
                            check(path + '/errors/' + str(position) + '/' + key, value, error.get(key))
                elif 'expectError' in action:
                    for key, value in action['expectError'].items():
                        check(path + '/error/' + key, value, errors[0].get(key))
                else:
                    check(path + '/error', None, errors[0])
