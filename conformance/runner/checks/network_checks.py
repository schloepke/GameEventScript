# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""GES network sessions: scripted steps over two connections and exact traces of events and packets."""
import re
from core.corpus import InvalidDocument, closed
from checks import change_checks, handle_ids, lease_checks
from checks.value_api_checks import input_value

HEX = re.compile(r'(?:[0-9a-f]{2})*')
# An owns line with a block of views (specs/Network.md#owns-blocks).
OWNS_BLOCK = re.compile(r'\bowns\s+@\w+\s*\{')
SIDES = ('client', 'server')
STATES = {'hello', 'awaitHello', 'awaitAccept', 'connected', 'closed', 'suspended'}
OPTIONS = {'transport', 'maxPacketBytes', 'maxPendingReceiveBytes', 'maxFramesPerSecond', 'maxSendQueueBytes',
           'timeoutMicroseconds', 'keepaliveMicroseconds', 'ackDelayMicroseconds', 'sendBudgetBytesPerSecond', 'maxBaselineBytes',
           'maxTransferBytes', 'maxStoreBytes', 'maxSubscriptions', 'maxSubscribedBytes', 'resumeWindowMicroseconds', 'deflateTransfers', 'clientSecurity', 'serverSecurity', 'key', 'serverPublicKey', 'testKeySeed'}
# The corpus default: a case states the security it tests, while the API requires one on each side.
DEFAULT_SECURITY = 'none'
SECURITY = ('none', 'encrypted', 'verified')
CLIENT_SECURITY = ('none', 'development', 'pinned')
SERVER_SECURITY = ('none', 'key')
STEPS = {'advance', 'accept', 'refuse', 'close', 'send', 'receive', 'transmit', 'transportClosed', 'budget',
         'publish', 'subscribe', 'unsubscribe', 'deliver', 'cookie', 'cancel', 'beginTick', 'include', 'endTick',
         'own', 'fetch', 'resolve', 'read', 'list', 'change', 'answer', 'compensate', 'compensationAnswer',
         'storeSubscribe', 'storeUnsubscribe', 'storeChanged', 'unpublish', 'setParty', 'leases', 'lease', 'leaseView', 'dropTransport'}
TRANSPORTS = ('message', 'stream', 'datagram')
LINK_FIELDS = {'seed', 'latencyMicroseconds', 'jitterMicroseconds', 'lossPerMille', 'duplicatePerMille', 'reorder'}
SIDE_FIELDS = {'state', 'security', 'roundTripMicroseconds', 'queuedSendBytes', 'pendingReceiveBytes'}
TEXT_SIDE_FIELDS = {'state', 'security'}
MAX_TIME = 2**62
NETWORK_CAPABILITIES = ('network-datagram', 'network-encryption', 'network-client-stores', 'network-server-end', 'network-resume',
                        'network-store-views', 'network-leases', 'network-id-values', 'network-id-spelling')
# The store steps of an owner: on the client side they need a client that owns stores with objects.
OWNER_STEPS = {'own', 'storeChanged', 'answer', 'compensationAnswer', 'setParty'}
# The steps of a case whose server connection belongs to a server end: the end accepts and serves the topic steps.
SERVER_END_STEPS = {'advance', 'close', 'send', 'publish', 'subscribe', 'unsubscribe', 'unpublish', 'receive', 'transmit',
                    'transportClosed', 'beginTick', 'include', 'endTick', 'dropTransport'}
# The reconnect policy of a client end (specs/Network.md#reconnecting); an adapter passes the given fields and defaults the others.
RECONNECT_FIELDS = {'firstDelayMicroseconds', 'factorPercent', 'maxDelayMicroseconds', 'maxAttempts', 'jitterPercent', 'resume'}


def integer(raw, label, low=0, high=MAX_TIME):
    if type(raw) is not int or not low <= raw <= high:
        raise InvalidDocument('Expected an integer: ' + label)
    return raw


def text(raw, label):
    if not isinstance(raw, str):
        raise InvalidDocument('Expected text: ' + label)
    return raw


def hexadecimal(raw, label):
    if not isinstance(raw, str) or not HEX.fullmatch(raw):
        raise InvalidDocument('Expected lowercase hexadecimal bytes: ' + label)
    return raw


def key(raw, label):
    """A handle id or part: Text or an integer, or the value of an id of several values."""
    return handle_ids.key(raw, label, input_value)


def side(raw):
    if raw not in SIDES:
        raise InvalidDocument('Expected client or server')
    return raw


def owned_objects(objects):
    if not isinstance(objects, list):
        raise InvalidDocument('An own step lists objects')
    result = []
    for item in objects:
        closed(item, {'id', 'part', 'state', 'revision', 'visible', 'visibleIf', 'count'}, 'owned object')
        key(item.get('id'), 'object id')
        if 'part' in item:
            key(item['part'], 'object part')
        text(item.get('state'), 'object state')
        if 'revision' in item:
            integer(item['revision'], 'revision', -2**63, 2**63 - 1)
        if 'visible' in item and type(item['visible']) is not bool:
            raise InvalidDocument('visible is true or false')
        if 'visibleIf' in item:
            text(item['visibleIf'], 'visibleIf party value')
        if 'count' not in item:
            result.append(item)
            continue
        # The same object under `count` consecutive integer ids, which the adapter receives as single objects.
        first = integer(item['id'], 'object id', -2**63, 2**63 - 1)
        single = {name: value for name, value in item.items() if name != 'count'}
        result.extend({**single, 'id': first + offset} for offset in range(integer(item['count'], 'object count', 1, 1000)))
    return result


def view(value, result):
    """The optional view a step names: a projection, or the state schema for the full state."""
    if 'projection' in value:
        result['projection'] = text(value['projection'], 'projection')
    return result


def sources(raw, label):
    if not isinstance(raw, list) or not raw or any(not isinstance(item, str) for item in raw):
        raise InvalidDocument('Expected schema sources: ' + label)
    return raw


def options(raw):
    closed(raw, OPTIONS, 'network options')
    result = dict(raw)
    if 'transport' in result and result['transport'] not in TRANSPORTS:
        raise InvalidDocument('A transport is message, stream or datagram')
    if 'deflateTransfers' in result and type(result['deflateTransfers']) is not bool:
        raise InvalidDocument('deflateTransfers is true or false')
    result.setdefault('clientSecurity', DEFAULT_SECURITY)
    result.setdefault('serverSecurity', DEFAULT_SECURITY)
    if result['clientSecurity'] not in CLIENT_SECURITY:
        raise InvalidDocument('A client security is none, development or pinned')
    if result['serverSecurity'] not in SERVER_SECURITY:
        raise InvalidDocument('A server security is none or key')
    if ('serverPublicKey' in result) != (result['clientSecurity'] == 'pinned'):
        raise InvalidDocument('A pinned client security and only it has a serverPublicKey')
    if ('key' in result) != (result['serverSecurity'] == 'key'):
        raise InvalidDocument('A key server security and only it has a key')
    for key in ('key', 'serverPublicKey'):
        if key in result and len(hexadecimal(result[key], key)) != 64:
            raise InvalidDocument('A key holds 32 bytes: ' + key)
    if 'testKeySeed' in result:
        integer(result['testKeySeed'], 'testKeySeed', 0, 2**64 - 1)
    for key in OPTIONS - {'transport', 'deflateTransfers', 'clientSecurity', 'serverSecurity', 'key', 'serverPublicKey', 'testKeySeed'}:
        if key in result:
            integer(result[key], key, 0, 2**53)
    return result


def payload(raw):
    """A payload is hexadecimal bytes or a generated run whose byte i is (i + seed) mod 251."""
    if isinstance(raw, str):
        return {'hex': hexadecimal(raw, 'payload')}
    closed(raw, {'length', 'seed'}, 'generated payload')
    return {'length': integer(raw.get('length'), 'payload length', 0, 1 << 20), 'seed': integer(raw.get('seed', 0), 'payload seed', 0, 250)}


def lease_view(value):
    """Creates a lease view of the client by name, or calls one; its changes trace as "client view name state ..." after the client's events."""
    closed(value, {'view', 'type', 'entry'} if 'type' in value else {'view', 'call', 'idle'}, 'leaseView step')
    result = {'action': 'leaseView', 'side': 'client', 'view': text(value.get('view'), 'view name')}
    if 'type' in value:
        return {**result, 'type': text(value['type'], 'lease type'), 'entry': lease_checks.handle(value.get('entry'))}
    if value.get('call') not in ('acquire', 'takeOver', 'acted', 'release', 'detach'):
        raise InvalidDocument('A lease view is called with acquire, takeOver, acted, release or detach')
    result['call'] = value['call']
    if 'idle' in value:
        if value['call'] not in ('acquire', 'takeOver'):
            raise InvalidDocument('Only a request to take a lease has an idle time')
        result['idle'] = integer(value['idle'], 'idle time', 0)
    return result


def step(raw):
    if not isinstance(raw, dict) or len(raw) != 1 or set(raw) - STEPS:
        raise InvalidDocument('A network step has exactly one known action')
    (name, value), = raw.items()
    if name == 'advance':
        return {'action': name, 'now': integer(value, 'advance')}
    if name == 'accept':
        if value is not True:
            raise InvalidDocument('accept: true')
        return {'action': name}
    if name == 'refuse':
        return {'action': name, 'detail': text(value, 'refuse detail')}
    if name in ('transmit', 'transportClosed', 'beginTick', 'endTick'):
        return {'action': name, 'side': side(value)}
    if name == 'dropTransport':
        # Ends the transport between the sides at once: packets on their way are lost and both connections see its end.
        if value is not True:
            raise InvalidDocument('dropTransport: true')
        return {'action': name}
    if name == 'deliver':
        # Passes packets of the other side's last transmit step, by index, in the listed order.
        closed(value, {'side', 'packets'}, 'deliver step')
        packets = value.get('packets')
        if not isinstance(packets, list) or any(type(index) is not int or not 0 <= index < 1024 for index in packets):
            raise InvalidDocument('A deliver step lists packet indexes')
        return {'action': name, 'side': side(value.get('side')), 'packets': packets}
    if name == 'cookie':
        # Checks a datagram at an address validation gate: hexadecimal bytes or a packet of the client's last transmit.
        closed(value, {'key', 'windowMicroseconds', 'now', 'address', 'bytes', 'packet'}, 'cookie step')
        result = {'action': name, 'key': hexadecimal(value.get('key'), 'cookie key'),
                  'windowMicroseconds': integer(value.get('windowMicroseconds'), 'cookie window', 0),
                  'now': integer(value.get('now'), 'cookie time', -MAX_TIME),
                  'address': hexadecimal(value.get('address'), 'cookie address')}
        if ('bytes' in value) == ('packet' in value):
            raise InvalidDocument('A cookie step has bytes or a packet')
        if 'bytes' in value:
            result['bytes'] = hexadecimal(value['bytes'], 'cookie bytes')
        else:
            result['packet'] = integer(value['packet'], 'cookie packet', 0, 1023)
        return result
    if name == 'cancel':
        # Cancels a transfer by its id; code is the one the peer receives.
        closed(value, {'side', 'route', 'id', 'code'}, 'cancel step')
        result = {'action': name, 'side': side(value.get('side')), 'route': integer(value.get('route'), 'route', -1, 1 << 20),
                  'id': integer(value.get('id'), 'transfer id', -1, 1 << 20)}
        if 'code' in value:
            result['code'] = text(value['code'], 'cancel code')
        return result
    if name == 'leases':
        # The leases of a lease type with their scripted policy at the server: its end enforces them, or without an end its
        # connection with a session opened for the client. Policy and listener trace as in a schemaApi case, after "lease".
        closed(value, {'type', 'maxPerSession', 'policy'}, 'leases step')
        return {'action': name, 'type': text(value.get('type'), 'lease type'), **lease_checks.setup(value)}
    if name == 'lease':
        # One step on these leases as in a schemaApi case, such as those of another session. Only advance steps move time.
        prepared = lease_checks.step(value)
        if prepared['action'] == 'clock' or prepared['action'] == 'advance' and prepared['target'] != 0:
            raise InvalidDocument('The advance steps of a network case move the clock of its leases')
        return {'action': name, 'step': prepared}
    if name == 'leaseView':
        return lease_view(value)
    if name == 'own':
        # Registers an owner's objects of a store: GES literal states, a revision for revision types, invisible objects.
        # An owner that is not enumerable cannot list its entries. One that answers unchanged does so while the held version
        # is the object's revision and traces "side unchanged id".
        # One that traces its resolve calls logs "side resolves id full|projection[ held]" for each.
        # One that traces party values logs "side partyValues id json" for each resolve call.
        # One with decide: host decides the change requests its connection reports with an owner host without a Program
        # behind the same objects, whose participant traces "side proposal id[ part] json fields|-" and accepts.
        closed(value, {'side', 'type', 'objects', 'party', 'enumerable', 'unchanged', 'traceParty', 'traceResolve', 'decide'}, 'own step')
        result = {'action': name, 'side': side(value.get('side')), 'type': text(value.get('type'), 'handle type'), 'objects': owned_objects(value.get('objects'))}
        if 'party' in value:
            # The party of the resolve calls and, for a store that accepts changes, the author of the other side's requests.
            result['party'] = integer(value['party'], 'party', -2**31, 2**31 - 1)
        if 'enumerable' in value:
            if type(value['enumerable']) is not bool:
                raise InvalidDocument('enumerable is true or false')
            result['enumerable'] = value['enumerable']
        if 'unchanged' in value:
            if type(value['unchanged']) is not bool:
                raise InvalidDocument('unchanged is true or false')
            result['unchanged'] = value['unchanged']
        if 'decide' in value:
            if value['decide'] != 'host':
                raise InvalidDocument('decide is host')
            result['decide'] = value['decide']
        if 'traceParty' in value:
            if type(value['traceParty']) is not bool:
                raise InvalidDocument('traceParty is true or false')
            result['traceParty'] = value['traceParty']
        if 'traceResolve' in value:
            if type(value['traceResolve']) is not bool:
                raise InvalidDocument('traceResolve is true or false')
            result['traceResolve'] = value['traceResolve']
        return result
    if name == 'setParty':
        # Sets the party values of the side's connection from GES document text, or clears them without values.
        closed(value, {'side', 'values'}, 'setParty step')
        result = {'action': name, 'side': side(value.get('side'))}
        if 'values' in value:
            result['values'] = text(value['values'], 'party values')
        return result
    if name in ('storeSubscribe', 'storeUnsubscribe'):
        # A store subscription through the side's change route: the whole store, a root's parts or one entry.
        closed(value, {'side', 'type', 'projection', 'root', 'handle'}, name + ' step')
        result = view(value, {'action': name, 'side': side(value.get('side')), 'type': text(value.get('type'), 'handle type')})
        if 'root' in value and 'handle' in value:
            raise InvalidDocument('A subscription step names a root or a handle')
        if 'root' in value:
            result['root'] = key(value['root'], 'root id')
        if 'handle' in value:
            closed(value['handle'], {'id', 'part'}, 'subscribed handle')
            key(value['handle'].get('id'), 'handle id')
            if 'part' in value['handle']:
                key(value['handle']['part'], 'handle part')
            result['handle'] = value['handle']
        return result
    if name == 'storeChanged':
        # A commit of the owner's store: objects set and handles removed, reported to the side's store listener.
        closed(value, {'side', 'type', 'set', 'remove'}, 'storeChanged step')
        result = {'action': name, 'side': side(value.get('side')), 'type': text(value.get('type'), 'handle type')}
        if 'set' in value:
            result['set'] = owned_objects(value['set'])
        if 'remove' in value:
            if not isinstance(value['remove'], list):
                raise InvalidDocument('A storeChanged step lists removed handles')
            for item in value['remove']:
                closed(item, {'id', 'part'}, 'removed handle')
                key(item.get('id'), 'handle id')
                if 'part' in item:
                    key(item['part'], 'handle part')
            result['remove'] = value['remove']
        return result
    if name == 'fetch':
        closed(value, {'side', 'type', 'projection', 'module'}, 'fetch step')
        return view(value, {'action': name, 'side': side(value.get('side')), 'type': text(value.get('type'), 'handle type'),
                            'module': text(value.get('module', ''), 'module')})
    if name == 'resolve':
        closed(value, {'side', 'handles', 'projection'}, 'resolve step')
        handles = value.get('handles')
        if not isinstance(handles, list):
            raise InvalidDocument('A resolve step lists handles')
        for item in handles:
            closed(item, {'type', 'id', 'part'}, 'handle')
            text(item.get('type'), 'handle type')
            key(item.get('id'), 'handle id')
            if 'part' in item:
                key(item['part'], 'handle part')
        return view(value, {'action': name, 'side': side(value.get('side')), 'handles': handles})
    if name == 'read':
        closed(value, {'side', 'type', 'projection'}, 'read step')
        return view(value, {'action': name, 'side': side(value.get('side')), 'type': text(value.get('type'), 'handle type')})
    if name == 'list':
        closed(value, {'side', 'type', 'root'}, 'list step')
        result = {'action': name, 'side': side(value.get('side')), 'type': text(value.get('type'), 'handle type')}
        if 'root' in value:
            closed(value['root'], {'type', 'id'}, 'root handle')
            text(value['root'].get('type'), 'handle type')
            key(value['root'].get('id'), 'handle id')
            result['root'] = value['root']
        return result
    if name == 'change':
        # Sends a change request through the side's change route: operations with a GES literal operand.
        closed(value, {'side', 'transaction', 'key', 'overwrite', 'operations'}, 'change step')
        if 'key' in value:
            text(value['key'], 'change key')
        if 'overwrite' in value and value['overwrite'] is not True:
            raise InvalidDocument('A change step overwrite is true when given')
        operations = value.get('operations')
        if not isinstance(operations, list):
            raise InvalidDocument('A change step lists operations')
        for item in operations:
            closed(item, {'verb', 'type', 'projection', 'entry', 'path', 'operand', 'base'}, 'change operation')
            view(item, {})
            text(item.get('verb'), 'change verb')
            text(item.get('type'), 'handle type')
            if 'entry' in item:
                closed(item['entry'], {'type', 'id', 'part'}, 'entry handle')
                text(item['entry'].get('type'), 'handle type')
                key(item['entry'].get('id'), 'handle id')
                if 'part' in item['entry']:
                    key(item['entry']['part'], 'handle part')
            if 'path' in item and not isinstance(item['path'], str):
                # Any text, since an adapter refuses one that is no path.
                raise InvalidDocument('A change path is a text')
            if 'operand' in item:
                text(item['operand'], 'change operand')
            if 'base' in item:
                change_checks.base(item['base'], item['verb'], item.get('path'), 'A change operation')
        return {'action': name, 'side': side(value.get('side')), 'transaction': integer(value.get('transaction'), 'transaction', -2**63, 2**63 - 1),
                'operations': operations, **({'overwrite': True} if value.get('overwrite') else {}), **({'key': value['key']} if 'key' in value else {})}
    if name == 'answer':
        # Answers the last change request the side received: applied or a rejection reason, with an optional detail tag.
        closed(value, {'side', 'reason', 'detail', 'conflicts', 'issues'}, 'answer step')
        result = {'action': name, 'side': side(value.get('side')), 'reason': text(value.get('reason'), 'answer reason')}
        if 'detail' in value:
            result['detail'] = text(value['detail'], 'answer detail')
        if 'conflicts' in value:
            result['conflicts'] = integer(value['conflicts'], 'answer conflicts', 0, 2**31 - 1)
        if 'issues' in value:
            # The issues of the answer: operation positions and optional detail texts, which the side's AnswerChange checks.
            if not isinstance(value['issues'], list):
                raise InvalidDocument('answer issues are a list')
            result['issues'] = []
            for item in value['issues']:
                closed(item, {'operation', 'detail'}, 'answer issue')
                issue = {'operation': integer(item.get('operation'), 'answer issue operation', 0, 2**31 - 1)}
                if 'detail' in item:
                    issue['detail'] = text(item['detail'], 'answer issue detail')
                result['issues'].append(issue)
        return result
    if name == 'compensate':
        # Sends the compensation of a request the side sent, on the channel of the named store.
        closed(value, {'side', 'transaction', 'type'}, 'compensate step')
        return {'action': name, 'side': side(value.get('side')), 'transaction': integer(value.get('transaction'), 'transaction', -2**63, 2**63 - 1),
                'type': text(value.get('type'), 'handle type')}
    if name == 'compensationAnswer':
        # Answers the last compensation the side received: compensated or a reason.
        closed(value, {'side', 'reason'}, 'compensation answer step')
        return {'action': name, 'side': side(value.get('side')), 'reason': text(value.get('reason'), 'compensation reason')}
    closed(value, {'side', 'detail', 'reconnect', 'route', 'payload', 'count', 'bytes', 'bytesPerSecond'}, name + ' step')
    result = {'action': name, 'side': side(value.get('side'))}
    if name == 'close':
        # reconnect asks the client to connect again: the server closes with network.restarting.
        closed(value, {'side', 'detail', 'reconnect'}, 'close step')
        result['detail'] = text(value.get('detail', ''), 'close detail')
        if 'reconnect' in value:
            if type(value['reconnect']) is not bool:
                raise InvalidDocument('reconnect is true or false')
            result['reconnect'] = value['reconnect']
    elif name in ('send', 'publish'):
        # count repeats the call; the trace then holds each run of equal results once, as "status xN".
        closed(value, {'side', 'route', 'payload', 'count'}, name + ' step')
        result['route'] = integer(value.get('route'), 'route', -1, 1 << 20)
        result['payload'] = payload(value.get('payload'))
        if 'count' in value:
            result['count'] = integer(value['count'], name + ' count', 1, 1 << 20)
    elif name in ('subscribe', 'unsubscribe', 'include', 'unpublish'):
        closed(value, {'side', 'route'}, name + ' step')
        result['route'] = integer(value.get('route'), 'route', -1, 1 << 20)
    elif name == 'receive':
        closed(value, {'side', 'bytes'}, 'receive step')
        result['bytes'] = hexadecimal(value.get('bytes'), 'received bytes')
    else:
        closed(value, {'side', 'bytesPerSecond'}, 'budget step')
        result['bytesPerSecond'] = integer(value.get('bytesPerSecond'), 'budget', -1, 2**53)
    return result


def prepare(case):
    if case.steps or case.assembler is not None or case.sources:
        raise InvalidDocument('A network case holds its schema sources in networkApi')
    raw = case.metadata.get('networkApi')
    closed(raw, {'sources', 'clientSources', 'network', 'options', 'clientOptions', 'token', 'link', 'steps', 'serverEnd', 'clientEnd'}, 'network input')
    link = raw.get('link', 'loopback')
    if link not in ('loopback', 'none'):
        closed(link, LINK_FIELDS, 'simulated link')
        reorder = link.get('reorder', False)
        if type(reorder) is not bool:
            raise InvalidDocument('reorder is true or false')
        link = {'seed': integer(link.get('seed', 0), 'seed', -2**63, 2**63 - 1),
                'latencyMicroseconds': integer(link.get('latencyMicroseconds', 0), 'latency'),
                'jitterMicroseconds': integer(link.get('jitterMicroseconds', 0), 'jitter'),
                'lossPerMille': integer(link.get('lossPerMille', 0), 'loss', -1, 1001),
                'duplicatePerMille': integer(link.get('duplicatePerMille', 0), 'duplicates', -1, 1001),
                'reorder': reorder}
    steps = raw.get('steps')
    if not isinstance(steps, list) or not steps:
        raise InvalidDocument('A network case has steps')
    server_sources = sources(raw.get('sources'), 'sources')
    request = {
        'sources': server_sources,
        'clientSources': sources(raw['clientSources'], 'client sources') if 'clientSources' in raw else server_sources,
        'network': text(raw.get('network'), 'network'),
        'options': options(raw.get('options', {})),
        'token': hexadecimal(raw.get('token', ''), 'token'),
        'link': link,
        'steps': [handle_ids.normalized(step(item), input_value) for item in steps],
    }
    request['clientOptions'] = options(raw['clientOptions']) if 'clientOptions' in raw else request['options']
    if 'serverEnd' in raw:
        # The server connection belongs to a server end, which accepts the client and serves the server's topic steps. With
        # maxSuspended the end keeps at most that many suspended clients; with resume its handler resumes every connecting
        # client whose hello presented a resume key (specs/Network.md#resuming). With values the end decodes its messages and
        # the trace holds their values (specs/Network.md#decoded-messages).
        closed(raw['serverEnd'], {'subscribeAll', 'maxSuspended', 'resume', 'values'}, 'server end')
        if type(raw['serverEnd'].get('subscribeAll')) is not bool:
            raise InvalidDocument('subscribeAll is true or false')
        request['serverEnd'] = {'subscribeAll': raw['serverEnd']['subscribeAll']}
        if 'maxSuspended' in raw['serverEnd']:
            request['serverEnd']['maxSuspended'] = integer(raw['serverEnd']['maxSuspended'], 'maxSuspended', -1, 2**31 - 1)
        for field in ('resume', 'values'):
            if field in raw['serverEnd']:
                if type(raw['serverEnd'][field]) is not bool:
                    raise InvalidDocument(f'{field} is true or false')
                request['serverEnd'][field] = raw['serverEnd'][field]
        if 'clientEnd' in raw:
            # Both ends: the link moves the packets, the server end accepts every client and the case's steps serve both.
            if any(item['action'] in ('accept', 'refuse', 'cookie') for item in request['steps']):
                raise InvalidDocument('A case with both ends leaves accepting to the server end')
        else:
            if link != 'none':
                raise InvalidDocument('A server end case moves its packets by steps: link none')
            if any(item['action'] not in SERVER_END_STEPS or item['action'] in ('unpublish',) and item['side'] != 'server' for item in request['steps']):
                raise InvalidDocument('A server end case uses only the session and topic steps')
    elif any(item['action'] == 'unpublish' for item in request['steps']):
        raise InvalidDocument('An unpublish step needs a server end')
    if 'clientEnd' in raw:
        # The client connection belongs to a client end, polled after each step, which serves the client's send, publish,
        # tick and close steps and reports its events; each later attempt of its connector opens a new server connection.
        closed(raw['clientEnd'], {'reconnect'}, 'client end')
        request['clientEnd'] = {}
        if 'reconnect' in raw['clientEnd']:
            reconnect = raw['clientEnd']['reconnect']
            closed(reconnect, RECONNECT_FIELDS, 'reconnect policy')
            for field in RECONNECT_FIELDS - {'resume'}:
                if field in reconnect:
                    integer(reconnect[field], field, -MAX_TIME, MAX_TIME)
            if 'resume' in reconnect and type(reconnect['resume']) is not bool:
                raise InvalidDocument('resume is true or false')
            request['clientEnd']['reconnect'] = dict(reconnect)
    if any(item['action'] == 'close' and item.get('reconnect') and item['side'] != 'server' for item in request['steps']):
        raise InvalidDocument('Only the server closes with reconnect')
    require_capabilities(case, request)
    closed(case.expected, {'gesBlock', 'network'}, 'network expectation')
    expected = case.expected.get('network')
    closed(expected, {'error', 'trace', 'client', 'server'}, 'network result')
    if 'error' in expected:
        if set(expected) != {'error'} or not isinstance(expected['error'], dict):
            raise InvalidDocument('A setup error stands alone')
        closed(expected['error'], {'code'}, 'network setup error')
        text(expected['error'].get('code'), 'setup error code')
    elif 'trace' not in expected:
        raise InvalidDocument('A network expectation has a trace or a setup error')
    if 'trace' in expected and (not isinstance(expected['trace'], list) or any(not isinstance(line, str) for line in expected['trace'])):
        raise InvalidDocument('A trace is a list of lines')
    for name in SIDES:
        if name in expected:
            side_result(expected[name])
    return request


def needed_capabilities(request):
    """The optional capabilities a session needs beyond a client over a stream or message transport that only receives stores
    and a single server connection."""
    sides = (request['options'], request['clientOptions'])
    needed = set()
    if any(side.get('transport') == 'datagram' for side in sides) or any(item['action'] == 'cookie' for item in request['steps']):
        needed.add('network-datagram')
    if any(side['clientSecurity'] != 'none' or side['serverSecurity'] == 'key' or 'testKeySeed' in side for side in sides):
        needed.add('network-encryption')
    if any(item['action'] in OWNER_STEPS and item.get('side') == 'client' for item in request['steps']):
        needed.add('network-client-stores')
    if 'serverEnd' in request:
        needed.add('network-server-end')
    if request['options'].get('resumeWindowMicroseconds', 0) > 0 or {'maxSuspended', 'resume'} & set(request.get('serverEnd', {})):
        needed.add('network-resume')
    if any(item['action'] in ('leases', 'lease', 'leaseView') for item in request['steps']):
        needed.add('network-leases')
    if any(OWNS_BLOCK.search(source) for source in request['sources'] + request['clientSources']):
        needed.add('network-store-views')
    if handle_ids.holds_values(request['sources'] + request['clientSources']):
        needed.add('network-id-values')
        if any(item.get('side') == 'client' and text_ids(item) for item in request['steps']):
            needed.add('network-id-spelling')
    return needed


def text_ids(item):
    """Whether a step names a handle by the Text of its id, which a client that checks the spelling of an id of several values
    refuses unless it is canonical; a value in the valueApi transport is always turned into the canonical text."""
    handles = list(item.get('handles') or []) + [item[key] for key in ('handle', 'entry', 'root') if isinstance(item.get(key), dict)]
    handles += [operation['entry'] for operation in item.get('operations') or [] if isinstance(operation, dict) and isinstance(operation.get('entry'), dict)]
    return isinstance(item.get('root'), str) or any(isinstance(handle.get('id'), str) for handle in handles if isinstance(handle, dict))


def require_capabilities(case, request):
    """A case declares exactly the optional network capabilities it needs, so a client adapter skips only those."""
    requires = case.metadata.get('requires', {})
    declared = set(requires.get('optional') or []) if isinstance(requires, dict) else set()
    needed = needed_capabilities(request)
    declared &= set(NETWORK_CAPABILITIES)
    if needed - declared:
        raise InvalidDocument('This network case requires the optional capabilities ' + ', '.join(sorted(needed - declared)))
    if declared - needed:
        raise InvalidDocument('This network case declares capabilities it does not need: ' + ', '.join(sorted(declared - needed)))


def side_result(raw):
    closed(raw, SIDE_FIELDS, 'connection result')
    if 'state' in raw and raw['state'] not in STATES:
        raise InvalidDocument('Unknown connection state')
    if 'security' in raw and raw['security'] not in SECURITY:
        raise InvalidDocument('Unknown security level')
    for key in SIDE_FIELDS - TEXT_SIDE_FIELDS:
        if key in raw:
            integer(raw[key], key, -1)
    return raw


def compare(case, observed):
    closed(observed, {'status', 'detail', 'network'}, 'network observation')
    if observed.get('status') == 'error':
        if set(observed) - {'status', 'detail'} or not isinstance(observed.get('detail', ''), str):
            raise InvalidDocument('Invalid network error')
        return 'error', []
    if set(observed) != {'status', 'network'} or observed['status'] != 'ok':
        raise InvalidDocument('Invalid network outcome')
    actual = observed['network']
    closed(actual, {'error', 'trace', 'client', 'server'}, 'network observation')
    expected = case.expected['network']
    if 'error' in actual:
        if set(actual) != {'error'} or not isinstance(actual['error'], dict) or not isinstance(actual['error'].get('code'), str):
            raise InvalidDocument('Invalid network setup error')
    else:
        if set(actual) != {'trace', 'client', 'server'} or not isinstance(actual['trace'], list) or any(not isinstance(line, str) for line in actual['trace']):
            raise InvalidDocument('Incomplete network observation')
        for name in SIDES:
            side_result(actual[name])
            if set(actual[name]) != SIDE_FIELDS:
                raise InvalidDocument('Incomplete connection observation')
    differences = []
    if 'error' in expected or 'error' in actual:
        if expected.get('error') != actual.get('error'):
            differences.append({'path': '/network/error', 'expected': expected.get('error'), 'actual': actual.get('error')})
        return ('passed', []) if not differences else ('failed', differences)
    if actual['trace'] != expected['trace']:
        differences.append({'path': '/network/trace', 'expected': expected['trace'], 'actual': actual['trace']})
    for name in SIDES:
        for key, wanted in expected.get(name, {}).items():
            if actual[name].get(key) != wanted:
                differences.append({'path': f'/network/{name}/{key}', 'expected': wanted, 'actual': actual[name].get(key)})
    return ('passed', []) if not differences else ('failed', differences)
