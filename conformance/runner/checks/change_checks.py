# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Change requests to an owner host and from a writer host: scripted native decisions and routes, the submit, check and
answer actions and the observed proposals, checks, answers and sends (specs/Conformance/MarkdownFormat.md#ordered-steps)."""
import re

from core.corpus import InvalidDocument, closed

VERBS = ('set', 'add', 'subtract', 'scale', 'raise', 'lower', 'append', 'removeFirst', 'remove', 'removeAll')
# The rejection reasons of the transaction log (specs/Language.md#transactions); `none` is no rejection.
REASONS = ('storageLimit', 'indexOutOfBounds', 'typeMismatch', 'fieldRule', 'notOwned', 'readOnly', 'sourceFailed',
           'severalSources', 'noRight', 'refused', 'undecided', 'ownerLimit', 'unreachable', 'pendingLimit', 'conflict', 'overwriteForbidden', 'missingRoot', 'leased', 'documentLimit', 'failedValue')
TYPE_NAME = re.compile(r'[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*\Z')
STORE = re.compile(r'@[A-Z][A-Za-z0-9_]*(?:\(:[A-Z][A-Za-z0-9_]*\))?\Z')
HANDLE = re.compile(r'@[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*:.+', re.S)
TAG = re.compile(r'[a-z][A-Za-z0-9]*\Z')
# Validators decide accept, reject, undecided (no decision) or fail (throw); participants accept, reject, decide later or fail.
VALIDATOR_DECISIONS = ('accept', 'undecided', 'fail')
PARTICIPANT_DECISIONS = ('accept', 'later', 'fail')
# The observation fields of one runtime phase.
FIELDS = ('changeAnswers', 'changeProposals', 'changeChecks', 'changeSends', 'compensations', 'subscriptions', 'storeChanges', 'sourceWatches', 'rootRules', 'loadOrphans', 'leases', 'commits')
COMMIT_KINDS = ('block', 'changeRequest', 'compensation', 'load')
# The reasons a compensation fails with (specs/HostRuntime.md#compensation); `none` is a compensated request.
COMPENSATION_REASONS = ('conflict', 'expired', 'notFound', 'notCompensable', 'unreachable', 'ownerLimit')
# Verbs whose operation carries an operand.
OPERAND_VERBS = ('set', 'add', 'subtract', 'scale', 'raise', 'lower', 'append')
# Verbs whose operation may carry a base (specs/HostRuntime.md#change-bases).
BASE_VERBS = ('set', 'removeFirst', 'remove')
# A path (specs/HostRuntime.md#change-paths), up to its number of parts; below a List element every verb may carry a base.
CHANGE_PATH = re.compile(r'(?:(?:^|\.)[a-z][A-Za-z0-9]*(?:\[[1-9][0-9]*\])?)+\Z')
BELOW_ELEMENT = re.compile(r'[^\[]*\[[0-9]+\]\.')
# A base: `absent`, up to 8 bytes as `bytes:` and lowercase hex, or the 64-bit hash as `hash:` and 16 lowercase hex digits.
BASE = re.compile(r'absent\Z|bytes:(?:[0-9a-f]{2}){0,8}\Z|hash:[0-9a-f]{16}\Z')


def base(raw, verb, path, label):
    if not isinstance(raw, str) or not BASE.fullmatch(raw):
        raise InvalidDocument(label + ' base is absent, bytes:<hex of at most 8 bytes> or hash:<16 hex digits>')
    if verb not in BASE_VERBS and not (isinstance(path, str) and BELOW_ELEMENT.match(path)):
        raise InvalidDocument(label + ' has a base only with set, removeFirst or remove, or below a List element')


def issues(raw, label, places=False):
    """The issues of a rejection (specs/HostRuntime.md#answer-issues): a nonempty list of `{ operation: n, detail: tag }`, the
    0-based operation positions strictly ascending and the detail optional. A scripted native decision may name them instead
    at places, `{ entry: handle, path: change path, detail: tag }` with the path optional, which the adapter maps through
    the request's IssuesAt (specs/HostRuntime.md#issues-at-places)."""
    if not isinstance(raw, list) or not raw:
        raise InvalidDocument(label + ' issues are a nonempty list')
    if places and all(isinstance(item, dict) and 'entry' in item for item in raw):
        for item in raw:
            closed(item, {'entry', 'path', 'detail'}, label + ' issue at a place')
            if not isinstance(item['entry'], str) or not HANDLE.fullmatch(item['entry']):
                raise InvalidDocument(label + ' issue at a place names its entry as a handle in its text form')
            if 'path' in item and (not isinstance(item['path'], str) or not CHANGE_PATH.fullmatch(item['path'])):
                raise InvalidDocument(label + ' issue at a place names fields and one-based elements')
            if 'detail' in item and (not isinstance(item['detail'], str) or not TAG.fullmatch(item['detail'])):
                raise InvalidDocument(label + ' issue names its detail as a tag name')
        return raw
    previous = -1
    for item in raw:
        closed(item, {'operation', 'detail'}, label + ' issue')
        integer(item.get('operation'), label + ' issue operation', 0)
        if item['operation'] <= previous:
            raise InvalidDocument(label + ' issues name their operations in strictly ascending order')
        previous = item['operation']
        if 'detail' in item and (not isinstance(item['detail'], str) or not TAG.fullmatch(item['detail'])):
            raise InvalidDocument(label + ' issue names its detail as a tag name')
    return raw


def decision(raw, plain, label, conflicts=False, places=False):
    """One scripted decision: one of the plain words or `{ reject: reason, detail: tag, issues: [...] }`; a received answer
    may add the conflicts the owner parked, `{ reject: conflict, conflicts: n }`."""
    if isinstance(raw, str):
        if raw not in plain:
            raise InvalidDocument(label + ' decides ' + ', '.join(plain) + ' or a rejection')
        return raw
    closed(raw, {'reject', 'detail', 'issues', 'conflicts'} if conflicts else {'reject', 'detail', 'issues'}, label)
    if 'issues' in raw:
        issues(raw['issues'], label, places)
    if 'conflicts' in raw:
        integer(raw['conflicts'], label + ' conflicts', 1)
        if raw.get('reject') != 'conflict':
            raise InvalidDocument(label + ' counts conflicts only with the reason conflict')
    if raw.get('reject') not in REASONS:
        raise InvalidDocument(label + ' rejects with a transaction reason')
    if 'detail' in raw and (not isinstance(raw['detail'], str) or not TAG.fullmatch(raw['detail'])):
        raise InvalidDocument(label + ' names its detail as a tag name')
    return dict(raw)


def decisions(raw, plain, label):
    if not isinstance(raw, dict) or any(not isinstance(name, str) or not TYPE_NAME.fullmatch(name) for name in raw):
        raise InvalidDocument(label + ' map handle types without @ to decisions')
    return {name: decision(item, plain, label, places=True) for name, item in raw.items()}


def integer(raw, label, minimum):
    if type(raw) is not int or not minimum <= raw < 2**53:
        raise InvalidDocument(label + ' is an integer of at least ' + str(minimum))


def operation(raw):
    closed(raw, {'verb', 'type', 'entry', 'path', 'value', 'base'}, 'change operation')
    if raw.get('verb') not in VERBS:
        raise InvalidDocument('A change operation has a verb of ' + ', '.join(VERBS))
    if not isinstance(raw.get('type'), str) or not TYPE_NAME.fullmatch(raw['type']):
        raise InvalidDocument('A change operation names a handle type without @')
    if 'entry' in raw and (not isinstance(raw['entry'], str) or not HANDLE.fullmatch(raw['entry'])):
        raise InvalidDocument('A change operation entry is a handle in its text form')
    if 'path' in raw and (not isinstance(raw['path'], str) or not CHANGE_PATH.fullmatch(raw['path'])):
        raise InvalidDocument('A change operation path names fields and one-based elements')
    if 'value' in raw and not isinstance(raw['value'], str):
        raise InvalidDocument('A change operation value is a strict literal text')
    if 'base' in raw:
        base(raw['base'], raw['verb'], raw.get('path'), 'A change operation')


def request(raw, session=False):
    """A submitted request: the author's party, its transaction id, an optional idempotency key as a strict literal text, whether it overwrites and the operations in block order; one a host decides may name its session in the host's leases."""
    closed(raw, {'author', 'transaction', 'key', 'overwrite', 'operations'} | ({'session'} if session else set()), 'change request')
    if 'session' in raw:
        integer(raw['session'], 'A change request session', 0)
    if 'key' in raw and (not isinstance(raw['key'], str) or not raw['key']):
        raise InvalidDocument('A change request key is a strict literal text')
    if 'overwrite' in raw and raw['overwrite'] is not True:
        raise InvalidDocument('A change request overwrite is true when given')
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
    return decision(raw.get('decision'), ('accept',), 'A received change answer', True)


def compensate_action(raw):
    """An owner compensates a request it applied: the author's party, the author's transaction id and the handle type
    without @ of its first operation."""
    closed(raw, {'author', 'transaction', 'type'}, 'compensation request')
    integer(raw.get('author'), 'A compensation request author', 1)
    integer(raw.get('transaction'), 'A compensation request transaction', 1)
    if not isinstance(raw.get('type'), str) or not TYPE_NAME.fullmatch(raw['type']):
        raise InvalidDocument('A compensation request names a handle type without @')


def compensation_answer_action(raw):
    """The owner's answer to a sent compensation: the writer's transaction id and, unless it compensated, the reason."""
    closed(raw, {'id', 'reason'}, 'received compensation answer')
    integer(raw.get('id'), 'A received compensation answer id', 0)
    if 'reason' in raw and raw['reason'] not in COMPENSATION_REASONS:
        raise InvalidDocument('A received compensation answer has a compensation reason')


def compensations(raw):
    """The compensations of one phase in order: `compensate` sends on a route, `answered` answers of the owner and
    `failed` reports of the observer."""
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a compensation sequence')
    for item in raw:
        event = item.get('event') if isinstance(item, dict) else None
        if event == 'compensate':
            closed(item, {'event', 'id', 'route', 'type'}, 'compensation send')
            integer(item.get('id'), 'A compensation send id', 1)
            if not isinstance(item.get('route'), str) or not TAG.fullmatch(item['route']):
                raise InvalidDocument('A compensation send names its route')
            if not isinstance(item.get('type'), str) or not TYPE_NAME.fullmatch(item['type']):
                raise InvalidDocument('A compensation send names a handle type without @')
        elif event == 'answered':
            closed(item, {'event', 'author', 'transaction', 'reason'}, 'compensation answer')
            integer(item.get('author'), 'A compensation answer author', 1)
            integer(item.get('transaction'), 'A compensation answer transaction', 1)
            if 'reason' in item and item['reason'] not in COMPENSATION_REASONS:
                raise InvalidDocument('A compensation answer has a compensation reason')
        elif event == 'failed':
            closed(item, {'event', 'id', 'reason'}, 'compensation failure')
            integer(item.get('id'), 'A compensation failure id', 1)
            if item.get('reason') not in COMPENSATION_REASONS:
                raise InvalidDocument('A compensation failure has a compensation reason')
        else:
            raise InvalidDocument('A compensation is a compensate, answered or failed event')
    return raw


def root_rules(raw):
    """The removal rules the observer heard have no effect, in report order: the keyed type and its root, without @."""
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a root rule sequence')
    for item in raw:
        closed(item, {'type', 'root'}, 'root rule')
        if any(not isinstance(item.get(key), str) or not TYPE_NAME.fullmatch(item[key]) for key in ('type', 'root')):
            raise InvalidDocument('A root rule names a keyed type and its root without @')
    return raw


def load_orphans(raw):
    """The entries the phase's rejected loads would have left without their root, in handle order: the handle and, for an
    entry of the document, its position."""
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a load orphan sequence')
    for item in raw:
        closed(item, {'entry', 'line', 'column'}, 'load orphan')
        if not isinstance(item.get('entry'), str) or not item['entry'].startswith('@'):
            raise InvalidDocument('A load orphan names a handle in its text form')
        if ('line' in item) != ('column' in item):
            raise InvalidDocument('A load orphan of the document has a line and a column')
        for key in ('line', 'column'):
            if key in item:
                integer(item[key], 'A load orphan ' + key, 1)
    return raw


def subscriptions(raw):
    """The subscriptions the host passed to its routes during one phase, in call order
    (specs/HostRuntime.md#subscriptions): `subscribe`, `unsubscribe` or `refuse` for a view the route does not
    list, the route's name, the handle type without @ and the target, `@X` for a whole store or a handle's text form, with
    `(:P)` when it names a view."""
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a subscription sequence')
    for item in raw:
        closed(item, {'event', 'route', 'type', 'target'}, 'subscription')
        if item.get('event') not in ('subscribe', 'unsubscribe', 'refuse'):
            raise InvalidDocument('A subscription event is subscribe, unsubscribe or refuse')
        if not isinstance(item.get('route'), str) or not TAG.fullmatch(item['route']):
            raise InvalidDocument('A subscription names its route')
        if not isinstance(item.get('type'), str) or not TYPE_NAME.fullmatch(item['type']):
            raise InvalidDocument('A subscription names a handle type without @')
        target = item.get('target')
        if not isinstance(target, str) or not (STORE.fullmatch(target) and target[1:].split('(')[0] == item['type'] or HANDLE.fullmatch(target) and target.startswith('@' + item['type'] + ':')):
            raise InvalidDocument('A subscription target is the store @' + item['type'] + ' or one of its handles in text form')
    return raw


def handle_texts(raw, type_name, label):
    if not isinstance(raw, list) or any(not isinstance(text, str) or not HANDLE.fullmatch(text) or not text.startswith('@' + type_name + ':') for text in raw):
        raise InvalidDocument(label + ' lists handles of @' + type_name + ' in their text form')


def store_changes(raw):
    """The calls of the host's store listeners during one phase, in call order (specs/HostRuntime.md#store-listeners): the
    handle type without @ and the created, changed and removed entries in application order."""
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a store change sequence')
    for item in raw:
        closed(item, {'type', 'created', 'changed', 'removed'}, 'store change')
        if item.keys() != {'type', 'created', 'changed', 'removed'}:
            raise InvalidDocument('A store change has type, created, changed and removed')
        if not isinstance(item['type'], str) or not TYPE_NAME.fullmatch(item['type']):
            raise InvalidDocument('A store change names a handle type without @')
        for key in ('created', 'changed', 'removed'):
            handle_texts(item[key], item['type'], 'A store change ' + key)
    return raw


def source_watches(raw):
    """What the scripted native sources read when their watches changed during one phase, in call order
    (specs/HostRuntime.md#sources): the handle type without @, `IsWatched` and `WatchedHandles`, null for the whole store."""
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a source watch sequence')
    for item in raw:
        closed(item, {'type', 'watched', 'handles'}, 'source watch')
        if item.keys() != {'type', 'watched', 'handles'}:
            raise InvalidDocument('A source watch has type, watched and handles')
        if not isinstance(item['type'], str) or not TYPE_NAME.fullmatch(item['type']):
            raise InvalidDocument('A source watch names a handle type without @')
        if not isinstance(item['watched'], bool):
            raise InvalidDocument('A source watch tells whether the type is watched')
        if item['handles'] is not None:
            handle_texts(item['handles'], item['type'], 'A source watch')
    return raw


def sends(raw, value):
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a change send sequence')
    result = []
    for item in raw:
        closed(item, {'id', 'route', 'key', 'overwrite', 'operations'}, 'change send')
        if 'overwrite' in item and item['overwrite'] is not True:
            raise InvalidDocument('A change send overwrite is true when given')
        integer(item.get('id'), 'A change send id', 1)
        if not isinstance(item.get('route'), str) or not TAG.fullmatch(item['route']):
            raise InvalidDocument('A change send names its route')
        operations = item.get('operations')
        if not isinstance(operations, list) or not operations:
            raise InvalidDocument('A change send has operations')
        normalized = []
        for raw_operation in operations:
            closed(raw_operation, {'verb', 'type', 'projection', 'entry', 'path', 'value', 'base'}, 'sent change operation')
            if 'projection' in raw_operation and (not isinstance(raw_operation['projection'], str) or not TYPE_NAME.fullmatch(raw_operation['projection'])):
                raise InvalidDocument('A sent operation names its view without :')
            operation({key: item for key, item in raw_operation.items() if key not in ('value', 'projection')})
            if ('value' in raw_operation) != (raw_operation['verb'] in OPERAND_VERBS):
                raise InvalidDocument('A sent operation has a value exactly when its verb takes an operand')
            normalized.append({key: value(item) if key == 'value' else item for key, item in raw_operation.items()})
        sent = {'id': item['id'], 'route': item['route'], 'operations': normalized}
        if 'key' in item:
            sent['key'] = value(item['key'])
        if item.get('overwrite'):
            sent['overwrite'] = True
        result.append(sent)
    return result


def answers(raw, expectation):
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a change answer sequence')
    for item in raw:
        closed(item, {'id', 'author', 'transaction', 'status', 'reason', 'detail', 'conflicts', 'issues'}, 'change answer')
        for key, minimum in (('id', 0), ('author', 1), ('transaction', 1)):
            integer(item.get(key), 'A change answer ' + key, minimum)
        if item.get('status') not in ('applied', 'rejected'):
            raise InvalidDocument('A change answer is applied or rejected')
        if ('reason' in item) != (item['status'] == 'rejected') or item.get('reason', 'refused') not in REASONS:
            raise InvalidDocument('A rejected change answer, and only it, has a reason')
        if 'detail' in item and (item['status'] != 'rejected' or not isinstance(item['detail'], str) or not TAG.fullmatch(item['detail'])):
            raise InvalidDocument('Only a rejected change answer has a detail tag')
        if 'conflicts' in item:
            # The conflicts the owner parked the request with (specs/HostRuntime.md#parked-conflicts).
            integer(item['conflicts'], 'A change answer conflicts', 1)
            if item.get('reason') != 'conflict':
                raise InvalidDocument('Only a change answer rejected with conflict counts conflicts')
        if 'issues' in item:
            issues(item['issues'], 'A change answer')
            if item['status'] != 'rejected':
                raise InvalidDocument('Only a rejected change answer has issues')
    return raw


def entries(raw, value, label, nonempty):
    """The proposed entries of a proposal or a check: the entry's handle text, its current and proposed value and the
    changed field paths."""
    if not isinstance(raw, list) or (nonempty and not raw):
        raise InvalidDocument(label + ' has entries')
    normalized = []
    for entry in raw:
        closed(entry, {'entry', 'current', 'proposed', 'fields'}, 'proposed entry')
        if entry.keys() != {'entry', 'current', 'proposed', 'fields'}:
            raise InvalidDocument('A proposed entry has entry, current, proposed and fields')
        if not isinstance(entry['entry'], str) or not HANDLE.fullmatch(entry['entry']):
            raise InvalidDocument('A proposed entry names a handle in its text form')
        fields = entry['fields']
        if not isinstance(fields, list) or any(not isinstance(f, str) or not f for f in fields) or len(set(fields)) != len(fields):
            raise InvalidDocument('A proposed entry lists distinct changed field paths')
        normalized.append({'entry': entry['entry'], 'current': value(entry['current']), 'proposed': value(entry['proposed']), 'fields': list(fields)})
    return normalized


def checks(raw, value):
    """The results of the change check action in order (specs/HostRuntime.md#change-checks): `accepted` with the entries
    the request changes, or `rejected` with the reason, its issues when it has any and no entries."""
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a change check sequence')
    result = []
    for item in raw:
        closed(item, {'status', 'reason', 'issues', 'entries'}, 'change check')
        if 'issues' in item:
            issues(item['issues'], 'A change check')
            if item.get('status') != 'rejected':
                raise InvalidDocument('Only a rejected change check has issues')
        if item.get('status') not in ('accepted', 'rejected'):
            raise InvalidDocument('A change check is accepted or rejected')
        if ('reason' in item) != (item['status'] == 'rejected') or item.get('reason', 'conflict') not in REASONS:
            raise InvalidDocument('A rejected change check, and only it, has a reason')
        normalized = entries(item.get('entries'), value, 'A change check', False)
        if item['status'] == 'rejected' and normalized:
            raise InvalidDocument('A rejected change check has no entries')
        result.append({'status': item['status'], **({'reason': item['reason']} if 'reason' in item else {}),
                       **({'issues': item['issues']} if 'issues' in item else {}), 'entries': normalized})
    return result


def proposals(raw, value):
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a change proposal sequence')
    result = []
    for item in raw:
        closed(item, {'id', 'author', 'transaction', 'entries'}, 'change proposal')
        for key, minimum in (('id', 1), ('author', 1), ('transaction', 1)):
            integer(item.get(key), 'A change proposal ' + key, minimum)
        normalized = entries(item.get('entries'), value, 'A change proposal', True)
        result.append({'id': item['id'], 'author': item['author'], 'transaction': item['transaction'], 'entries': normalized})
    return result


def lease_lines(raw):
    """What the leases of a host trace in one phase (specs/Conformance/MarkdownFormat.md#schemaapi)."""
    if not isinstance(raw, list) or any(not isinstance(line, str) for line in raw):
        raise InvalidDocument('Expected the lines the leases trace')
    return raw


def commits(raw, value):
    """The calls of the host's commit writer during one phase, in call order (specs/HostRuntime.md#commit-writer): the kind, the
    id and the author of the transaction, the types with changes and the changes in application order, each with the new
    state, Nothing for a removal, and the revision it takes."""
    if not isinstance(raw, list):
        raise InvalidDocument('Expected a commit sequence')
    result = []
    for item in raw:
        closed(item, {'kind', 'id', 'author', 'types', 'changes'}, 'commit')
        if item.keys() != {'kind', 'id', 'author', 'types', 'changes'}:
            raise InvalidDocument('A commit has kind, id, author, types and changes')
        if item['kind'] not in COMMIT_KINDS:
            raise InvalidDocument('A commit is a block, changeRequest, compensation or load')
        integer(item['id'], 'A commit id', 1)
        integer(item['author'], 'A commit author', 0)
        types = item['types']
        if not isinstance(types, list) or not types or any(not isinstance(name, str) or not TYPE_NAME.fullmatch(name) for name in types) or len(set(types)) != len(types):
            raise InvalidDocument('A commit names distinct handle types without @')
        if not isinstance(item['changes'], list) or not item['changes']:
            raise InvalidDocument('A commit has changes')
        changes = []
        for change in item['changes']:
            closed(change, {'kind', 'entry', 'state', 'revision'}, 'committed change')
            if change.keys() != {'kind', 'entry', 'state', 'revision'}:
                raise InvalidDocument('A committed change has kind, entry, state and revision')
            if change['kind'] not in ('created', 'changed', 'removed'):
                raise InvalidDocument('A committed change is created, changed or removed')
            if not isinstance(change['entry'], str) or not HANDLE.fullmatch(change['entry']):
                raise InvalidDocument('A committed change names a handle in its text form')
            integer(change['revision'], 'A committed change revision', 0)
            state = value(change['state'])
            if (state['type'] == ':Nothing') != (change['kind'] == 'removed'):
                raise InvalidDocument('A removed entry, and only it, has no state')
            changes.append({'kind': change['kind'], 'entry': change['entry'], 'state': state, 'revision': change['revision']})
        result.append({'kind': item['kind'], 'id': item['id'], 'author': item['author'], 'types': list(types), 'changes': changes})
    return result


def validate(exp, value):
    if 'changeAnswers' in exp:
        answers(exp['changeAnswers'], True)
    if 'changeProposals' in exp:
        proposals(exp['changeProposals'], value)
    if 'changeChecks' in exp:
        checks(exp['changeChecks'], value)
    if 'changeSends' in exp:
        sends(exp['changeSends'], value)
    if 'compensations' in exp:
        compensations(exp['compensations'])
    if 'subscriptions' in exp:
        subscriptions(exp['subscriptions'])
    if 'storeChanges' in exp:
        store_changes(exp['storeChanges'])
    if 'sourceWatches' in exp:
        source_watches(exp['sourceWatches'])
    if 'rootRules' in exp:
        root_rules(exp['rootRules'])
    if 'loadOrphans' in exp:
        load_orphans(exp['loadOrphans'])
    if 'leases' in exp:
        lease_lines(exp['leases'])
    if 'commits' in exp:
        commits(exp['commits'], value)


def compare(exp, obs, value, check):
    """The answers, proposals, checks, sends, compensations, subscriptions, store changes, source watches,
    inactive root rules, load orphans, lease lines and commits of one phase, in the order the host gave them; an expectation without
    them checks none."""
    observed_answers = answers(obs.get('changeAnswers'), False)
    observed_proposals = proposals(obs.get('changeProposals'), value)
    observed_checks = checks(obs.get('changeChecks'), value)
    observed_sends = sends(obs.get('changeSends'), value)
    observed_compensations = compensations(obs.get('compensations'))
    observed_subscriptions = subscriptions(obs.get('subscriptions'))
    observed_store_changes = store_changes(obs.get('storeChanges'))
    observed_source_watches = source_watches(obs.get('sourceWatches'))
    observed_root_rules = root_rules(obs.get('rootRules'))
    observed_load_orphans = load_orphans(obs.get('loadOrphans'))
    observed_leases = lease_lines(obs.get('leases'))
    observed_commits = commits(obs.get('commits'), value)
    if 'changeAnswers' in exp:
        check('/changeAnswers', exp['changeAnswers'], observed_answers)
    if 'changeProposals' in exp:
        check('/changeProposals', proposals(exp['changeProposals'], value), observed_proposals)
    if 'changeChecks' in exp:
        check('/changeChecks', checks(exp['changeChecks'], value), observed_checks)
    if 'changeSends' in exp:
        check('/changeSends', sends(exp['changeSends'], value), observed_sends)
    if 'compensations' in exp:
        check('/compensations', exp['compensations'], observed_compensations)
    if 'subscriptions' in exp:
        check('/subscriptions', exp['subscriptions'], observed_subscriptions)
    if 'storeChanges' in exp:
        check('/storeChanges', exp['storeChanges'], observed_store_changes)
    if 'sourceWatches' in exp:
        check('/sourceWatches', exp['sourceWatches'], observed_source_watches)
    if 'rootRules' in exp:
        check('/rootRules', exp['rootRules'], observed_root_rules)
    if 'loadOrphans' in exp:
        check('/loadOrphans', exp['loadOrphans'], observed_load_orphans)
    if 'leases' in exp:
        check('/leases', exp['leases'], observed_leases)
    if 'commits' in exp:
        check('/commits', commits(exp['commits'], value), observed_commits)
