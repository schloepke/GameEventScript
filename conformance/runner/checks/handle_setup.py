# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""The per-case handle setup and scripted resolver answers (specs/Conformance/MarkdownFormat.md#handle-setup)."""
import re

from core.corpus import InvalidDocument, closed
from checks import change_checks, lease_checks, runtime_checks, schema_api_checks
from checks.lifecycle_checks import document_limits, duration

KINDS = {'scriptApi', 'loadError', 'compileError', 'compileMetadata', 'bytecode', 'bytecodeSnapshot', 'functionApi'}
ANSWERS = ('document', 'record', 'model', 'missing', 'notVisible', 'unchanged', 'fail', 'pending', 'stalled')
REF_ANSWERS = ('version', 'missing', 'fail')
TYPE_NAME = re.compile(r'[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*\Z')
HANDLE = re.compile(r'@[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*:.+', re.S)
# A ref follows `~` as a tag or a quoted Text (specs/Documents.md#handles).
REF = re.compile(r"[^~]*~(?:#|')", re.S)


def texts(raw, label):
    if not isinstance(raw, list) or not raw or any(not isinstance(text, str) for text in raw):
        raise InvalidDocument('Expected a non-empty list of schema texts: ' + label)
    return list(raw)


def answer(raw):
    closed(raw, {'handle', 'version', *ANSWERS}, 'handle answer')
    if not isinstance(raw.get('handle'), str) or not HANDLE.fullmatch(raw['handle']):
        raise InvalidDocument('A handle answer names a handle in its text form')
    kinds = [key for key in ANSWERS if key in raw]
    if len(kinds) != 1:
        raise InvalidDocument('A handle answer has exactly one of document, record, model, missing, notVisible, unchanged, fail, pending and stalled')
    kind = kinds[0]
    if kind in ('missing', 'notVisible', 'unchanged', 'fail', 'pending', 'stalled'):
        if raw[kind] is not True:
            raise InvalidDocument('missing, notVisible, unchanged, fail, pending and stalled are written as true')
        if kind != 'missing' and 'version' in raw:
            raise InvalidDocument('A failing, not visible, unchanged, pending or stalled answer has no version')
        text = None
    elif not isinstance(raw[kind], str):
        raise InvalidDocument('A document, record or model answer is text')
    else:
        text = raw[kind]
    return {'handle': raw['handle'], 'answer': kind, 'text': text, 'version': version(raw['version']) if 'version' in raw else None}


def version(raw):
    result = runtime_checks.value(raw)
    if result['type'] not in (':Number.int64', ':Bytes'):
        raise InvalidDocument('A passed version is an integer Number or Bytes')
    return result


def ref_answer(raw):
    closed(raw, {'ref', *REF_ANSWERS}, 'ref answer')
    if not isinstance(raw.get('ref'), str) or not HANDLE.fullmatch(raw['ref']) or not REF.match(raw['ref']):
        raise InvalidDocument('A ref answer names a handle with a ref in its text form')
    kinds = [key for key in REF_ANSWERS if key in raw]
    if len(kinds) != 1:
        raise InvalidDocument('A ref answer has exactly one of version, missing and fail')
    if kinds[0] != 'version' and raw[kinds[0]] is not True:
        raise InvalidDocument('missing and fail are written as true')
    return {'ref': raw['ref'], 'answer': kinds[0], 'version': version(raw['version']) if kinds[0] == 'version' else None}


def store_setup(raw):
    """The host's stores, read from a file table like a schema API store input without projections or printing."""
    if isinstance(raw, dict) and 'index' in raw:
        raise InvalidDocument('A host store reads no projections')
    if isinstance(raw, dict) and ('print' in raw or 'create' in raw):
        raise InvalidDocument('A host store prints nothing')
    result = schema_api_checks.store_input(raw)
    for key in ('index', 'print', 'create'):
        del result[key]
    return result


def listing(raw):
    """One scripted listing: the handles a resolver lists for its type, or for one root's parts."""
    closed(raw, {'type', 'root', 'handles'}, 'handle listing')
    if not isinstance(raw.get('type'), str) or not TYPE_NAME.fullmatch(raw['type']):
        raise InvalidDocument('A listing names a handle type without @')
    root = raw.get('root')
    if root is not None and (not isinstance(root, str) or not HANDLE.fullmatch(root)):
        raise InvalidDocument('A listing root is a handle in its text form')
    handles = raw.get('handles')
    if not isinstance(handles, list) or any(not isinstance(text, str) or not HANDLE.fullmatch(text) for text in handles):
        raise InvalidDocument('A listing has a list of handles in their text form')
    return {'type': raw['type'], 'root': root, 'handles': list(handles)}


def view_setup(raw, caches, routes):
    """The views of cached and routed types: by type name and view, a projection or the state schema, the entries the view's
    cache holds as handle texts with record literals (specs/HostRuntime.md#several-views)."""
    if not isinstance(raw, dict):
        raise InvalidDocument('views map handle types without @ to their views')
    for name, views in raw.items():
        if name not in caches or name not in routes:
            raise InvalidDocument('Only a cached and routed type has several views')
        if not isinstance(views, dict) or len(views) < 2 or any(not isinstance(view, str) or not TYPE_NAME.fullmatch(view) for view in views):
            raise InvalidDocument('A type has at least two views, each named by its schema without :')
        for entries in views.values():
            if not isinstance(entries, dict) or any(not isinstance(text, str) or not HANDLE.fullmatch(text) or not text.startswith('@' + name + ':') or not isinstance(record, str)
                                                    for text, record in entries.items()):
                raise InvalidDocument('A view maps handles of its type to record texts')
    return {name: {view: dict(entries) for view, entries in views.items()} for name, views in raw.items()}


def lease_setup(raw):
    """The leases the host enforces: their lease type, the limit per session and the answers of the policy in order."""
    closed(raw, {'type', 'maxPerSession', 'policy'}, 'host leases')
    if not isinstance(raw.get('type'), str) or not TYPE_NAME.fullmatch(raw['type']):
        raise InvalidDocument('Host leases name a lease type without @')
    return {'type': raw['type'], **lease_checks.setup(raw)}


ACCESS = {'writable', 'acceptsChanges', 'readOnly', 'cached'}
# A store listener records each call; a failing one throws after recording. A type may have several.
LISTENERS = ('record', 'fail')
# A commit writer records each call and then returns or throws.
COMMIT_WRITES = ('write', 'fail')


def names(raw, label):
    if not isinstance(raw, list) or any(not isinstance(name, str) or not TYPE_NAME.fullmatch(name) for name in raw) or len(set(raw)) != len(raw):
        raise InvalidDocument(label + ' name distinct handle types without @')
    return list(raw)


def prepare(case):
    """The normalized setup of a case, or None. Every field is present in the request."""
    raw = case.metadata.get('handles')
    if raw is None:
        return None
    if case.kind not in KINDS:
        raise InvalidDocument('A handle setup belongs to compiler, loading and script cases')
    closed(raw, {'schemas', 'hostSchemas', 'resolvers', 'answers', 'resolveRefs', 'stores', 'lists', 'enumerable', 'caches', 'views', 'held', 'access', 'sources', 'storage',
                 'streams', 'validators', 'participants', 'changeTimeoutMicroseconds', 'compensationWindowMicroseconds', 'routes',
                 'listeners', 'leases', 'commitWriter', 'storeDocumentLimits'}, 'handle setup')
    schemas = texts(raw.get('schemas'), 'schemas')
    host = texts(raw['hostSchemas'], 'hostSchemas') if 'hostSchemas' in raw else schemas
    resolvers = raw.get('resolvers')
    if resolvers is not None:
        names(resolvers, 'Resolvers')
    enumerable = names(raw['enumerable'], 'Enumerable types') if 'enumerable' in raw else None
    caches = names(raw['caches'], 'Cache types') if 'caches' in raw else []
    access = raw.get('access', {})
    if not isinstance(access, dict) or any(not isinstance(name, str) or not TYPE_NAME.fullmatch(name) or mark not in ACCESS for name, mark in access.items()):
        raise InvalidDocument('access maps handle types without @ to writable, acceptsChanges, readOnly or cached')
    sources = names(raw['sources'], 'Source types') if 'sources' in raw else []
    if set(sources) & set(caches):
        raise InvalidDocument('A writable source is authoritative, not a cache')
    storage = names(raw['storage'], 'Storage types') if 'storage' in raw else []
    if set(storage) & (set(sources) | set(caches) | set(resolvers or [])):
        raise InvalidDocument("The host's own storage needs no resolver or source")
    streams = names(raw['streams'], 'Streaming types') if 'streams' in raw else []
    if set(streams) & set(caches):
        raise InvalidDocument('A streaming resolver is authoritative, not a cache')
    held = raw.get('held', [])
    if not isinstance(held, list) or any(not isinstance(text, str) or not HANDLE.fullmatch(text) for text in held) or len(set(held)) != len(held):
        raise InvalidDocument('held lists distinct handles in their text form')
    if held and not caches:
        raise InvalidDocument('Only a cache resolver holds handles')
    stores = store_setup(raw['stores']) if 'stores' in raw else None
    lists = raw.get('lists', [])
    if not isinstance(lists, list):
        raise InvalidDocument('Handle listings form a list')
    lists = [listing(item) for item in lists]
    if len({(item['type'], item['root']) for item in lists}) != len(lists):
        raise InvalidDocument('One listing per type and root')
    if stores is not None and set(sources) & {name for store in stores['stores'] for name in store['types']}:
        raise InvalidDocument('A store read from files is no writable source')
    if stores is not None and set(streams) & {name for store in stores['stores'] for name in store['types']}:
        raise InvalidDocument('A store read from files enumerates on its own')
    if stores is not None and any(item['type'] in {name for store in stores['stores'] for name in store['types']} for item in lists):
        raise InvalidDocument('A store lists its own handles')
    answers = raw.get('answers', [])
    if not isinstance(answers, list):
        raise InvalidDocument('Handle answers form a list')
    refs = raw.get('resolveRefs', [])
    if not isinstance(refs, list) or any(not isinstance(text, str) or not HANDLE.fullmatch(text) for text in refs):
        raise InvalidDocument('resolveRefs lists handles in their text form')
    validators = change_checks.decisions(raw.get('validators', {}), change_checks.VALIDATOR_DECISIONS, 'validators')
    participants = change_checks.decisions(raw.get('participants', {}), change_checks.PARTICIPANT_DECISIONS, 'participants')
    timeout = raw.get('changeTimeoutMicroseconds', '0')
    duration(timeout)
    window = raw.get('compensationWindowMicroseconds', '0')
    duration(window)
    routes = change_checks.routes(raw.get('routes', {}))
    if set(routes) & (set(sources) | set(storage) | set(validators) | set(participants)):
        raise InvalidDocument('A routed type is owned by another host')
    views = view_setup(raw.get('views', {}), caches, routes)
    listeners = raw.get('listeners', {})
    if not isinstance(listeners, dict) or any(not isinstance(name, str) or not TYPE_NAME.fullmatch(name) for name in listeners):
        raise InvalidDocument('listeners map handle types without @ to record or fail')
    # A type takes one listener or several in registration order; adapters receive a list.
    listeners = {name: [modes] if isinstance(modes, str) else modes for name, modes in listeners.items()}
    if any(not isinstance(modes, list) or not modes or any(mode not in LISTENERS for mode in modes) for modes in listeners.values()):
        raise InvalidDocument('listeners map handle types without @ to record or fail, or to a non-empty list of them')
    if set(listeners) & (set(routes) | set(caches)):
        raise InvalidDocument('A store listener belongs to a type the host owns')
    # What the commit writer does in its calls in order; the last one repeats.
    writer = raw.get('commitWriter')
    if 'commitWriter' in raw and (not isinstance(writer, list) or not writer or any(mode not in COMMIT_WRITES for mode in writer)):
        raise InvalidDocument('commitWriter is a non-empty list of write and fail')
    limits = document_limits(raw['storeDocumentLimits']) if 'storeDocumentLimits' in raw else None
    leases = lease_setup(raw['leases']) if 'leases' in raw else None
    if leases is not None and leases['type'] in set(sources) | set(storage) | set(caches) | set(routes) | set(validators) | set(participants):
        raise InvalidDocument('The leases are the only source of their type and decide its requests')
    if (case.kind != 'scriptApi') and (answers or refs or lists or stores is not None or caches or views or held or sources or storage or streams or validators or participants or routes or listeners or leases or writer or limits
                                       or 'changeTimeoutMicroseconds' in raw or 'compensationWindowMicroseconds' in raw):
        raise InvalidDocument('Only script cases answer state reads, list handles, read stores, resolve refs, declare caches, sources, storage or streams and decide or route change requests, listen to stores, write commits or limit store documents')
    expected = (case.expected or {}).get('resolvedRefs')
    if refs:
        resolved_refs(expected, refs)
    elif expected is not None:
        raise InvalidDocument('resolvedRefs needs handles.resolveRefs')
    return {'schemas': schemas, 'hostSchemas': host, 'resolvers': resolvers,
            'answers': [answer(item) for item in answers if 'ref' not in item],
            'refAnswers': [ref_answer(item) for item in answers if 'ref' in item], 'resolveRefs': list(refs),
            'stores': stores, 'lists': lists, 'enumerable': enumerable, 'caches': caches, 'views': views, 'held': list(held),
            'access': dict(access), 'sources': sources, 'storage': storage, 'streams': streams, 'validators': validators, 'participants': participants,
            'changeTimeoutMicroseconds': timeout, 'compensationWindowMicroseconds': window, 'routes': routes,
            'listeners': dict(listeners), 'leases': leases, 'commitWriter': writer, 'storeDocumentLimits': limits}


def outcome(raw, refs, index, expectation):
    """One resolved ref: the returned handle or Nothing, or the failure."""
    closed(raw, {'ref', 'value', 'error'}, 'resolved ref')
    if raw.get('ref') != refs[index]:
        raise InvalidDocument('resolvedRefs follow handles.resolveRefs in order')
    if ('value' in raw) == ('error' in raw):
        raise InvalidDocument('A resolved ref has exactly one of value and error')
    if 'value' in raw:
        result = runtime_checks.value(raw['value'])
        if result['type'] not in (':Handle', ':Nothing'):
            raise InvalidDocument('A resolved ref is a handle or Nothing')
        return {'ref': raw['ref'], 'value': result}
    error = raw['error']
    closed(error, {'phase', 'code', 'symbol'}, 'ref error')
    if error.get('phase') != 'runtime' or not isinstance(error.get('code'), str) or not error['code'].startswith('runtime.'):
        raise InvalidDocument('A ref error has the runtime phase and a runtime code')
    if ('symbol' in error or not expectation) and not isinstance(error.get('symbol'), str):
        raise InvalidDocument('A ref error symbol is text')
    return {'ref': raw['ref'], 'error': dict(error)}


def resolved_refs(raw, refs, expectation=True):
    if not isinstance(raw, list) or len(raw) != len(refs):
        raise InvalidDocument('resolvedRefs has one entry per handles.resolveRefs entry')
    return [outcome(item, refs, index, expectation) for index, item in enumerate(raw)]


def compare(case, hosts, check):
    """Compares each host's resolved refs with the expectation; a script case without refs observes none."""
    refs = case.metadata.get('handles', {}).get('resolveRefs', [])
    expected = resolved_refs(case.expected['resolvedRefs'], refs) if refs else []
    for host_index, host in enumerate(hosts):
        observed = resolved_refs(host.get('resolvedRefs'), refs, expectation=False)
        for index, (exp, obs) in enumerate(zip(expected, observed)):
            path = '/hosts/' + str(host_index) + '/resolvedRefs/' + str(index)
            if 'value' in exp:
                check(path + '/value', exp['value'], obs.get('value'))
            else:
                for key, item in exp['error'].items():
                    check(path + '/error/' + key, item, obs.get('error', {}).get(key))
