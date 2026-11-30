# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Change requests to an owner host and from a writer host: scripted native decisions and routes, the submit and answer
actions and the observed proposals, answers and sends (specs/Conformance/MarkdownFormat.md#change-requests)."""
import re

from core.corpus import InvalidDocument, closed

VERBS = ('set', 'add', 'subtract', 'scale', 'raise', 'lower', 'append', 'removeFirst', 'remove', 'removeAll')
# The rejection reasons of the transaction log (specs/Language.md#transaction-log); `none` is no rejection.
REASONS = ('storageLimit', 'indexOutOfBounds', 'typeMismatch', 'fieldRule', 'notOwned', 'readOnly', 'sourceFailed',
           'severalSources', 'noRight', 'refused', 'undecided', 'ownerLimit', 'unreachable', 'pendingLimit')
TYPE_NAME = re.compile(r'[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*\Z')
HANDLE = re.compile(r'@[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*:.+', re.S)
TAG = re.compile(r'[a-z][A-Za-z0-9]*\Z')
# Validators decide accept, reject, undecided (no decision) or fail (throw); participants accept, reject, decide later or fail.
VALIDATOR_DECISIONS = ('accept', 'undecided', 'fail')
PARTICIPANT_DECISIONS = ('accept', 'later', 'fail')
# The observation fields of one runtime phase.
FIELDS = ('changeAnswers', 'changeProposals', 'changeSends')
# Verbs whose operation carries an operand.
OPERAND_VERBS = ('set', 'add', 'subtract', 'scale', 'raise', 'lower', 'append')


def decision(raw, plain, label):
    """One scripted decision: one of the plain words or `{ reject: reason, detail: tag }`."""
    if isinstance(raw, str):
        if raw not in plain:
            raise InvalidDocument(label + ' decides ' + ', '.join(plain) + ' or a rejection')
        return raw
    closed(raw, {'reject', 'detail'}, label)
    if raw.get('reject') not in REASONS:
        raise InvalidDocument(label + ' rejects with a transaction reason')
    if 'detail' in raw and (not isinstance(raw['detail'], str) or not TAG.fullmatch(raw['detail'])):
        raise InvalidDocument(label + ' names its detail as a tag name')
    return dict(raw)


def decisions(raw, plain, label):
    if not isinstance(raw, dict) or any(not isinstance(name, str) or not TYPE_NAME.fullmatch(name) for name in raw):
        raise InvalidDocument(label + ' map handle types without @ to decisions')
    return {name: decision(item, plain, label) for name, item in raw.items()}


def integer(raw, label, minimum):
    if type(raw) is not int or not minimum <= raw < 2**53:
        raise InvalidDocument(label + ' is an integer of at least ' + str(minimum))


def operation(raw):
    closed(raw, {'verb', 'type', 'entry', 'field', 'index', 'value'}, 'change operation')
    if raw.get('verb') not in VERBS:
        raise InvalidDocument('A change operation has a verb of ' + ', '.join(VERBS))
    if not isinstance(raw.get('type'), str) or not TYPE_NAME.fullmatch(raw['type']):
        raise InvalidDocument('A change operation names a handle type without @')
    if 'entry' in raw and (not isinstance(raw['entry'], str) or not HANDLE.fullmatch(raw['entry'])):
        raise InvalidDocument('A change operation entry is a handle in its text form')
    if 'field' in raw and (not isinstance(raw['field'], str) or not raw['field']):
        raise InvalidDocument('A change operation field is a name')
    if 'index' in raw:
        integer(raw['index'], 'A change operation index', 1)
    if 'value' in raw and not isinstance(raw['value'], str):
        raise InvalidDocument('A change operation value is a strict literal text')


def request(raw):
    """A submitted request: the author's party, its transaction id and the operations in block order."""
    closed(raw, {'author', 'transaction', 'operations'}, 'change request')
    integer(raw.get('author'), 'A change request author', 1)
    integer(raw.get('transaction'), 'A change request transaction', 1)
    operations = raw.get('operations')
    if not isinstance(operations, list) or not operations:
        raise InvalidDocument('A change request has operations')
    for item in operations:
        operation(item)


def answer_action(raw):
    """A later answer: the owner's transaction id and an accept or reject decision."""
    closed(raw, {'id', 'decision'}, 'change answer')
    integer(raw.get('id'), 'A change answer id', 0)
    item = decision(raw.get('decision'), ('accept',), 'A change answer')
    return item


def routes(raw):
    """The routes of a writer host: handle types without @ mapped to route names; a route named `fail` throws."""
    if not isinstance(raw, dict) or any(not isinstance(name, str) or not TYPE_NAME.fullmatch(name) or not isinstance(route, str) or not TAG.fullmatch(route)
                                        for name, route in raw.items()):
        raise InvalidDocument('routes map handle types without @ to route names')
    return dict(raw)


def receive_action(raw):
    """The owner's answer to a sent request: the writer's transaction id and `accept` or a rejection with any reason."""
    closed(raw, {'id', 'decision'}, 'received change answer')
    integer(raw.get('id'), 'A received change answer id', 0)
    return decision(raw.get('decision'), ('accept',), 'A received change answer')


def sends(raw, value):
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a change send sequence')
    result = []
    for item in raw:
        closed(item, {'id', 'route', 'operations'}, 'change send')
        integer(item.get('id'), 'A change send id', 1)
        if not isinstance(item.get('route'), str) or not TAG.fullmatch(item['route']):
            raise InvalidDocument('A change send names its route')
        operations = item.get('operations')
        if not isinstance(operations, list) or not operations:
            raise InvalidDocument('A change send has operations')
        normalized = []
        for raw_operation in operations:
            closed(raw_operation, {'verb', 'type', 'entry', 'field', 'index', 'value'}, 'sent change operation')
            operation({key: item for key, item in raw_operation.items() if key != 'value'})
            if ('value' in raw_operation) != (raw_operation['verb'] in OPERAND_VERBS):
                raise InvalidDocument('A sent operation has a value exactly when its verb takes an operand')
            normalized.append({key: value(item) if key == 'value' else item for key, item in raw_operation.items()})
        result.append({'id': item['id'], 'route': item['route'], 'operations': normalized})
    return result


def answers(raw, expectation):
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a change answer sequence')
    for item in raw:
        closed(item, {'id', 'author', 'transaction', 'status', 'reason', 'detail'}, 'change answer')
        for key, minimum in (('id', 0), ('author', 1), ('transaction', 1)):
            integer(item.get(key), 'A change answer ' + key, minimum)
        if item.get('status') not in ('applied', 'rejected'):
            raise InvalidDocument('A change answer is applied or rejected')
        if ('reason' in item) != (item['status'] == 'rejected') or item.get('reason', 'refused') not in REASONS:
            raise InvalidDocument('A rejected change answer, and only it, has a reason')
        if 'detail' in item and (item['status'] != 'rejected' or not isinstance(item['detail'], str) or not TAG.fullmatch(item['detail'])):
            raise InvalidDocument('Only a rejected change answer has a detail tag')
    return raw


def proposals(raw, value):
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a change proposal sequence')
    result = []
    for item in raw:
        closed(item, {'id', 'author', 'transaction', 'entries'}, 'change proposal')
        for key, minimum in (('id', 1), ('author', 1), ('transaction', 1)):
            integer(item.get(key), 'A change proposal ' + key, minimum)
        entries = item.get('entries')
        if not isinstance(entries, list) or not entries:
            raise InvalidDocument('A change proposal has entries')
        normalized = []
        for entry in entries:
            closed(entry, {'entry', 'current', 'proposed', 'fields'}, 'proposed entry')
            if entry.keys() != {'entry', 'current', 'proposed', 'fields'}:
                raise InvalidDocument('A proposed entry has entry, current, proposed and fields')
            if not isinstance(entry['entry'], str) or not HANDLE.fullmatch(entry['entry']):
                raise InvalidDocument('A proposed entry names a handle in its text form')
            fields = entry['fields']
            if not isinstance(fields, list) or any(not isinstance(f, str) or not f for f in fields) or len(set(fields)) != len(fields):
                raise InvalidDocument('A proposed entry lists distinct changed field paths')
            normalized.append({'entry': entry['entry'], 'current': value(entry['current']), 'proposed': value(entry['proposed']), 'fields': list(fields)})
        result.append({'id': item['id'], 'author': item['author'], 'transaction': item['transaction'], 'entries': normalized})
    return result


def validate(exp, value):
    if 'changeAnswers' in exp:
        answers(exp['changeAnswers'], True)
    if 'changeProposals' in exp:
        proposals(exp['changeProposals'], value)
    if 'changeSends' in exp:
        sends(exp['changeSends'], value)


def compare(exp, obs, value, check):
    """The answers, proposals and sends of one phase, in the order the host gave them; an expectation without them checks
    none."""
    observed_answers = answers(obs.get('changeAnswers'), False)
    observed_proposals = proposals(obs.get('changeProposals'), value)
    observed_sends = sends(obs.get('changeSends'), value)
    if 'changeAnswers' in exp:
        check('/changeAnswers', exp['changeAnswers'], observed_answers)
    if 'changeProposals' in exp:
        check('/changeProposals', proposals(exp['changeProposals'], value), observed_proposals)
    if 'changeSends' in exp:
        check('/changeSends', sends(exp['changeSends'], value), observed_sends)
