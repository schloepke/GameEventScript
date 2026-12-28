# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Ordered observer callback assertions independent of the host implementation."""
from core.corpus import InvalidDocument, closed
from checks.compiler_checks import diagnostic
from checks.lifecycle_checks import timer_name
from checks.change_checks import REASONS

STATUSES = ('completed', 'failed', 'rejected', 'limitReached', 'faulted', 'refused')


def normalize(events, message, limit, expectation=False):
    if not isinstance(events, list):
        raise InvalidDocument('Expected observer trace sequence')
    result = []
    for item in events:
        if not isinstance(item, dict):
            raise InvalidDocument('Expected observer event')
        event = item.get('event')
        fields = {'emit': {'message', 'id', 'accepted'}, 'publish': {'message', 'id', 'result'},
                  'dispatchStarted': {'message', 'id', 'signatureId'}, 'dispatchCompleted': {'message', 'id', 'signatureId'},
                  'dispatchSkipped': {'message', 'id', 'signatureId', 'argument'},
                  'runtimeLimit': {'runtimeLimit'}, 'diagnostic': {'diagnostic'},
                  'scheduled': {'message', 'id', 'deadline', 'publish'}, 'discarded': {'id'}, 'reset': set(),
                  # Transactions are traced only for a function call.
                  'functionStarted': {'function'}, 'functionCompleted': {'function', 'status', 'steps'},
                  'transactionCommitted': {'id', 'delta'}, 'transactionRejected': {'id', 'reason'}}
        if not isinstance(event, str) or event not in fields:
            raise InvalidDocument('Unknown observer event')
        allowed = fields[event] | {'event'}
        # A named send also reports its timer name and repeat period; an unnamed one reports neither.
        if event == 'scheduled' and ('name' in item or 'period' in item):
            allowed |= {'name', 'period'}
        closed(item, allowed, 'observer event')
        if item.keys() != allowed:
            raise InvalidDocument('Incomplete observer event')
        if 'name' in item and not timer_name(item['name']):
            raise InvalidDocument('Invalid timer name')
        normalized = dict(item)
        if 'message' in item:
            normalized['message'] = message(item['message'])
        if event == 'emit' and type(item['accepted']) is not bool:
            raise InvalidDocument('Invalid emit acceptance')
        if event == 'publish':
            flags = item['result']
            keys = {'localAccepted', 'outboundAttempted', 'outboundAccepted', 'anyAccepted'}
            closed(flags, keys, 'publish result')
            if flags.keys() != keys or any(type(flag) is not bool for flag in flags.values()):
                raise InvalidDocument('Incomplete publish result')
            if (flags['outboundAccepted'] and not flags['outboundAttempted']) or flags['anyAccepted'] != (flags['localAccepted'] or flags['outboundAccepted']):
                raise InvalidDocument('Inconsistent publish result')
        # Send IDs and absolute deadlines are exact whole numbers, transported as decimal text; send ID 0 means none.
        for key in ('id', 'deadline', 'period'):
            if key in item and (not isinstance(item[key], str) or not (item[key].isascii() and item[key].isdigit())):
                raise InvalidDocument('Invalid send ' + key)
        # Only an emit or publish may lack a send ID; every other event names a queued or processed send.
        if 'id' in item and item['id'] == '0' and event not in ('emit', 'publish', 'transactionRejected'):
            raise InvalidDocument('Send ID required')
        if event == 'scheduled' and type(item['publish']) is not bool:
            raise InvalidDocument('Invalid scheduling publish flag')
        if event.startswith('dispatch') and (not isinstance(item['signatureId'], str) or not item['signatureId']):
            raise InvalidDocument('Dispatch signature required')
        # A skip names the zero-based position of the first missing or failed resolved argument.
        if event == 'dispatchSkipped' and (type(item['argument']) is not int or item['argument'] < 0):
            raise InvalidDocument('Invalid skipped argument')
        if event.startswith('function') and (not isinstance(item['function'], str) or not item['function']):
            raise InvalidDocument('Function signature required')
        if event == 'functionCompleted' and (item['status'] not in STATUSES or type(item['steps']) is not int or item['steps'] < 0):
            raise InvalidDocument('Invalid end of a function call')
        if event == 'transactionCommitted' and type(item['delta']) is not int:
            raise InvalidDocument('Invalid byte change of a commit')
        if event == 'transactionRejected' and item['reason'] not in REASONS:
            raise InvalidDocument('Invalid rejection reason')
        if event == 'diagnostic':
            diagnostic(item['diagnostic'], expectation=expectation, phases=('runtime',))
        if event == 'runtimeLimit':
            limit(item['runtimeLimit'], expectation=expectation)
        result.append(normalized)
    return result


def compare(expected, observed, check):
    check('/trace/count', len(expected), len(observed))
    for index, (wanted, actual) in enumerate(zip(expected, observed)):
        path = '/trace/' + str(index)
        check(path + '/event', wanted['event'], actual['event'])
        if wanted['event'] != actual['event']:
            continue
        if wanted['event'] in ('diagnostic', 'runtimeLimit'):
            field = wanted['event']
            if wanted[field].get('any') is True:
                continue
            for key, value in wanted[field].items():
                check(path + '/' + field + '/' + key, value, actual[field].get(key))
        else:
            check(path, wanted, actual)
