# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""GES schemas: source and binding errors, canonical form and hash, exact bytes, decoding and document checks."""
import re
from core.corpus import InvalidDocument, closed
from checks.runtime_checks import value
from checks.value_api_checks import input_value, literal_text
from checks import document_api_checks, handle_ids, lease_checks, numeric_checks
from checks.document_api_checks import print_format
from checks.lifecycle_checks import document_limits

HEX = re.compile(r'(?:[0-9a-f]{2})*')
HASH = re.compile(r'[0-9a-f]{16}')
CONTENT_HASH = re.compile(r'[0-9a-f]{64}')
IMPORT_CODE = re.compile(r'validate\.[a-zA-Z]+')
SCHEMA_CODE = re.compile(r'schema\.[a-zA-Z]+')
WIRE_CODE = re.compile(r'wire\.[a-zA-Z]+')
DOCUMENT_CODE = re.compile(r'(document|schema)\.[a-zA-Z]+')
READ_DOCUMENT_CODE = re.compile(r'(document|wire)\.[a-zA-Z]+')
NUMERIC_PARAMETERS = {':Number.int64', ':Number.binary64', ':Quantity.int64', ':Quantity.binary64'}
# A change base in its text form (specs/HostRuntime.md#change-bases): absent, at most 8 encoded bytes, a 64-bit hash, no
# base, or an argument the function rejects.
CHANGE_BASE = re.compile(r'absent|none|invalidArgument|bytes:(?:[0-9a-f]{2}){0,8}|hash:[0-9a-f]{16}')
# The identity of an extension (specs/PublicApi.md#extensionregistry-and-references) and an issue of a registry check.
EXTENSION_SIGNATURE = re.compile(r'[a-z][A-Za-z0-9]*(?:\.[a-z][A-Za-z0-9]*)+\((?:(?:_|[a-z][A-Za-z0-9]*)(?:,(?:_|[a-z][A-Za-z0-9]*))*)?\)')
MODULE = re.compile(r'[a-z][a-z0-9]*(?:\.[a-z][a-z0-9]*)*')
EXTENSION_ISSUE = re.compile(r'(?:missing|undeclared) ' + EXTENSION_SIGNATURE.pattern)
# An external type or one of its constructors, and an issue of the check of a registry's types.
EXTERNAL_TYPE = re.compile(r'[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*')
EXTERNAL_CONSTRUCTOR = re.compile(EXTERNAL_TYPE.pattern + r'\((?:[a-z][A-Za-z0-9]*(?:,[a-z][A-Za-z0-9]*)*)?\)')
EXTERNAL_ISSUE = re.compile(r'(?:missing|undeclared|different) (?:' + EXTERNAL_CONSTRUCTOR.pattern + '|' + EXTERNAL_TYPE.pattern + r')(?:\.[a-z][A-Za-z0-9]*)?')


def text(raw, label):
    if not isinstance(raw, str):
        raise InvalidDocument('Expected text: ' + label)
    return raw


def hexadecimal(raw):
    if not isinstance(raw, str) or not HEX.fullmatch(raw):
        raise InvalidDocument('Expected lowercase hexadecimal bytes')
    return raw


def delta_input(raw, name):
    closed(raw, {name, 'baseline'}, 'delta input')
    if set(raw) != {name, 'baseline'}:
        raise InvalidDocument('A delta input requires its bytes and a baseline')
    return {name: hexadecimal(raw[name]), 'baseline': hexadecimal(raw['baseline'])}


def positive(raw):
    if type(raw) is not int or raw < 0 or raw >= 2**31:
        raise InvalidDocument('Expected a small nonnegative integer')
    return raw


def positioned(raw, pattern, located=False):
    """A code with an optional position; a schema error may also name its source and the other location of a conflict."""
    closed(raw, {'code', 'line', 'column', 'source', 'other'} if located else {'code', 'line', 'column'}, 'schema error')
    if not isinstance(raw.get('code'), str) or not pattern.fullmatch(raw['code']):
        raise InvalidDocument('Invalid schema error code')
    location(raw)
    if 'other' in raw:
        closed(raw['other'], {'source', 'line', 'column'}, 'other location')
        if set(raw['other']) != {'source', 'line', 'column'}:
            raise InvalidDocument('An other location has a source, a line and a column')
        location(raw['other'])
    return raw


def error_list(raw, pattern=SCHEMA_CODE):
    """Every error of the sources in order, each with its whole place."""
    if not isinstance(raw, list) or not raw and pattern is SCHEMA_CODE:
        raise InvalidDocument('Errors are a list of at least one')
    for entry in raw:
        if not isinstance(entry, dict) or set(entry) - {'other'} != {'code', 'source', 'line', 'column', 'endLine', 'endColumn'}:
            raise InvalidDocument('Each of the errors has a code, source, line, column, endLine and endColumn')
        if any(type(entry[key]) is not int or entry[key] < 1 for key in ('endLine', 'endColumn')) or (entry['endLine'], entry['endColumn']) < (entry['line'], entry['column']):
            raise InvalidDocument('Invalid end of a schema error')
        positioned({key: item for key, item in entry.items() if key not in ('endLine', 'endColumn')}, pattern, located=True)


def location(raw):
    for key in ('line', 'column'):
        if key in raw and (type(raw[key]) is not int or raw[key] < 0):
            raise InvalidDocument('Invalid schema error position')
    if 'source' in raw and (not isinstance(raw['source'], str) or not raw['source']):
        raise InvalidDocument('Invalid schema error source')


def wire_error(raw):
    closed(raw, {'code', 'path'}, 'wire error')
    if not isinstance(raw.get('code'), str) or not WIRE_CODE.fullmatch(raw['code']):
        raise InvalidDocument('Invalid wire error code')
    if 'path' in raw and not isinstance(raw['path'], str):
        raise InvalidDocument('Invalid wire error path')
    return raw


def is_record(raw):
    return isinstance(raw, dict) and isinstance(raw.get('type'), str) and raw['type'].startswith(':') and raw['type'] != ':Map' and isinstance(raw.get('entries'), list) \
        and all(isinstance(entry, dict) and isinstance(entry.get('key'), str) and 'value' in entry for entry in raw['entries'])


def external_inputs(raw):
    """Only Records can be exposed as adapter-owned external values, because they carry the type name and the fields."""
    if 'encodeExternal' in raw and (raw['encodeExternal'] is not True or not is_record(raw.get('encode'))):
        raise InvalidDocument('An external encoding wraps a Record')
    if 'baselineExternal' in raw and (raw['baselineExternal'] is not True or not is_record(raw.get('baseline'))):
        raise InvalidDocument('An external baseline wraps a Record')
    if 'externalFields' in raw or 'failingField' in raw:
        if not is_record(raw.get('encode')):
            raise InvalidDocument('External fields belong to a Record')
        entries = {entry['key']: entry['value'] for entry in raw['encode']['entries']}
    if 'externalFields' in raw:
        names = raw['externalFields']
        if not isinstance(names, list) or not names or not all(isinstance(name, str) and is_record(entries.get(name)) for name in names):
            raise InvalidDocument('External fields name Record fields')
    if 'failingField' in raw and ('encodeExternal' not in raw or not isinstance(raw['failingField'], str) or raw['failingField'] not in entries):
        raise InvalidDocument('A failing field belongs to an external encoding')
    if 'baselineFailingField' in raw and ('baselineExternal' not in raw or raw['baselineFailingField'] not in [entry['key'] for entry in raw['baseline']['entries']]):
        raise InvalidDocument('A failing baseline field belongs to an external baseline')
    if 'failingCode' in raw and ('failingField' not in raw and 'baselineFailingField' not in raw or not isinstance(raw['failingCode'], str) or not raw['failingCode'].strip() or raw['failingCode'].startswith('runtime.')):
        raise InvalidDocument('A failing code is the code of a deliberate fault on a failing field')


def visible_input(raw):
    """A visibility test of a network store: the store's handle type, an entry's full state and handle, and party values."""
    closed(raw, {'store', 'state', 'self', 'party'}, 'visibility test')
    if not {'store', 'state', 'self'} <= set(raw):
        raise InvalidDocument('A visibility test has a store, a state and self')
    self_value = input_value(raw['self'])
    if self_value.get('type') != ':Handle':
        raise InvalidDocument('self is a handle')
    return {
        'store': text(raw['store'], 'store'),
        'state': input_value(raw['state']),
        'self': self_value,
        'party': input_value(raw['party']) if 'party' in raw else None,
    }


def ids_input(raw):
    """Values and texts of an id: each value becomes a handle's id, each text is read back as the id's value."""
    closed(raw, {'values', 'texts'}, 'id input')
    values, texts = raw.get('values', []), raw.get('texts', [])
    if not isinstance(values, list) or not isinstance(texts, list) or not values and not texts:
        raise InvalidDocument('Ids list values or texts')
    return {'values': [input_value(item) for item in values], 'texts': [text(item, 'id text') for item in texts]}


def ids_result(raw, request):
    closed(raw, {'values', 'texts'}, 'id result')
    values, texts = raw.get('values', []), raw.get('texts', [])
    if not isinstance(values, list) or not isinstance(texts, list) or (len(values), len(texts)) != (len(request['values']), len(request['texts'])):
        raise InvalidDocument('An id result has one entry per value and text')
    for item in values:
        if item is not None and not isinstance(item, str) and type(item) is not int:
            raise InvalidDocument('An id is a Text, a Number or null for a refused value')
    return values, [None if item is None else value(item) for item in texts]


def change_base_input(raw):
    closed(raw, {'state', 'path'}, 'change base input')
    if 'state' not in raw:
        raise InvalidDocument('A change base needs the state the writer read')
    if 'path' in raw and not isinstance(raw['path'], str):
        raise InvalidDocument('A change base path is a text')
    return {'state': input_value(raw['state']), 'path': raw.get('path')}


def extension_checks(raw):
    """Scripted registries that a set is checked against: what each resolves and lists, the libraries in front of it, outermost
    first, and the namespaces. Without `resolves` no registry stands behind the libraries; without `lists` it cannot list."""
    if not isinstance(raw, list) or not raw:
        raise InvalidDocument('Extension checks are a list')
    checks = []
    for entry in raw:
        closed(entry, {'resolves', 'lists', 'behind', 'namespaces'}, 'extension check')
        for key in ('resolves', 'lists'):
            values = entry.get(key, [])
            if not isinstance(values, list) or any(not isinstance(value, str) or not EXTENSION_SIGNATURE.fullmatch(value) for value in values):
                raise InvalidDocument('A scripted registry holds signatures such as a.b.f(x,_)')
        libraries = entry.get('behind', [])
        if not isinstance(libraries, list) or any(library not in ('host', 'geometry') for library in libraries):
            raise InvalidDocument('A scripted registry stands behind the libraries host and geometry')
        if 'resolves' not in entry and ('lists' in entry or not libraries):
            raise InvalidDocument('Only a library can stand without a registry')
        namespaces = entry.get('namespaces', [])
        if not isinstance(namespaces, list) or any(not isinstance(name, str) for name in namespaces):
            raise InvalidDocument('Checked namespaces are texts')
        checks.append({'resolves': entry.get('resolves'), 'lists': entry.get('lists'), 'behind': libraries, 'namespaces': namespaces})
    return checks


def message_checks(raw):
    """The messages, all of the root, whose issues the message check lists."""
    messages = raw['checkMessages']
    if 'root' not in raw or not isinstance(messages, list) or not messages:
        raise InvalidDocument('A message check requires a root and messages')
    prepared = [input_value(message) for message in messages]
    if any(message.get('type') != ':Message' for message in prepared):
        raise InvalidDocument('A message check takes messages')
    return prepared


def message_issue(raw):
    """An issue with its wire path, which an expectation leaves out where it is the place without its indexes."""
    if not isinstance(raw, dict) or not {'code', 'place'} <= set(raw) <= {'code', 'place', 'path'} or not all(isinstance(entry, str) for entry in raw.values()) \
            or not WIRE_CODE.fullmatch(raw['code']):
        raise InvalidDocument('A message issue has a wire code, a place and optionally its path')
    return {'path': re.sub(r'\[[0-9]+\]', '[]', raw['place']), **raw}


def external_definition(raw):
    closed(raw, {'name', 'fields', 'constructors'}, 'external definition')
    fields = raw.get('fields', {})
    constructors = raw.get('constructors', [])
    if not isinstance(raw.get('name'), str) or not EXTERNAL_TYPE.fullmatch(raw['name']) or not isinstance(constructors, list):
        raise InvalidDocument('An external definition has a type name, fields and constructors')
    for group in (fields, *constructors):
        if not isinstance(group, dict) or any(not isinstance(name, str) or not isinstance(kind, str) for name, kind in group.items()):
            raise InvalidDocument('Fields and constructors of an external definition map names to types')
    return {'name': raw['name'], 'fields': fields, 'constructors': constructors}


def external_checks(raw):
    """Scripted registries of external types that a set is checked against: their definitions, whether they can list, the constructors
    they do not resolve, the types they do not list, whether the geometry library stands in front, and the checked types."""
    if not isinstance(raw, list) or not raw:
        raise InvalidDocument('External type checks are a list')
    checks = []
    for entry in raw:
        closed(entry, {'registry', 'lists', 'unresolved', 'hidden', 'behind', 'types'}, 'external type check')
        if not isinstance(entry.get('registry'), list):
            raise InvalidDocument('An external type check has a registry')
        for key in ('lists', 'behind'):
            if not isinstance(entry.get(key, False), bool):
                raise InvalidDocument('lists and behind are flags')
        for key, pattern in (('unresolved', EXTERNAL_CONSTRUCTOR), ('hidden', EXTERNAL_TYPE), ('types', None)):
            values = entry.get(key, [])
            if not isinstance(values, list) or any(not isinstance(value, str) or pattern is not None and not pattern.fullmatch(value) for value in values):
                raise InvalidDocument(f'{key} of an external type check is a list of names')
        checks.append({'registry': [external_definition(item) for item in entry['registry']], 'lists': entry.get('lists', True), 'unresolved': entry.get('unresolved', []),
                       'hidden': entry.get('hidden', []), 'behind': entry.get('behind', False), 'types': entry.get('types', [])})
    return checks


def prepare(case):
    if case.sources or case.steps or case.assembler is not None:
        raise InvalidDocument('Schema API requires no GES source, Steps or assembler')
    numeric_checks.options(case)
    raw = case.metadata.get('schemaApi')
    closed(raw, {'sources', 'root', 'parameters', 'bind', 'encode', 'encodeExternal', 'baselineExternal', 'externalFields', 'failingField', 'baselineFailingField', 'failingCode', 'encodeBuffer', 'baseline', 'decode', 'decodeLimit', 'key', 'complete', 'dump', 'dumpBaseline', 'deltaEncode', 'deltaDecode', 'describe', 'extensions', 'externals', 'importSets', 'modules', 'checkExtensions', 'checkExternalTypes', 'checkImportSets', 'checkMessages', 'format', 'document', 'readDocument', 'network', 'handle', 'contentHash', 'changeBase', 'store', 'visible', 'leases', 'ids'}, 'schema API input')
    sources = raw.get('sources')
    if not isinstance(sources, list) or not sources or any(not isinstance(s, str) for s in sources):
        raise InvalidDocument('Schema API requires source texts')
    parameters = raw.get('parameters', {})
    closed(parameters, set(parameters), 'schema parameters')
    if any(not isinstance(v, str) and (not isinstance(v, dict) or v.get('type') not in NUMERIC_PARAMETERS) for v in parameters.values()):
        raise InvalidDocument('Schema parameters are literals or numeric values')
    if 'bind' in raw and type(raw['bind']) is not bool:
        raise InvalidDocument('Invalid bind flag')
    if 'describe' in raw and (raw['describe'] is not True or 'root' not in raw):
        raise InvalidDocument('A description requires a root')
    for flag in ('extensions', 'externals', 'importSets', 'modules', 'checkImportSets', 'format'):
        if flag in raw and raw[flag] is not True:
            raise InvalidDocument('The extensions, externals, importSets, modules, checkImportSets and format flags are true or absent')
    if ('encode' in raw or 'decode' in raw or 'key' in raw or 'complete' in raw or 'dump' in raw or 'deltaEncode' in raw or 'deltaDecode' in raw) and 'root' not in raw:
        raise InvalidDocument('Encoding requires a root')
    external_inputs(raw)
    if 'encodeBuffer' in raw and 'baseline' in raw:
        raise InvalidDocument('A buffer size belongs to a full encoding, because the Swift delta API takes none')
    if 'baseline' in raw and 'encode' not in raw and 'decode' not in raw:
        raise InvalidDocument('A baseline requires encoding or decoding')
    if 'dumpBaseline' in raw and 'dump' not in raw:
        raise InvalidDocument('A dump baseline requires a dump')
    if 'contentHash' in raw and 'handle' not in raw:
        raise InvalidDocument('A content hash requires a handle type')
    if 'visible' in raw and 'network' not in raw:
        raise InvalidDocument('A visibility test requires a network')
    if 'leases' in raw and 'handle' not in raw:
        raise InvalidDocument('A lease script requires a handle type')
    if 'ids' in raw and 'handle' not in raw:
        raise InvalidDocument('Ids require a handle type')
    if 'changeBase' in raw and not {'handle', 'network', 'root'} <= set(raw):
        raise InvalidDocument('A change base requires a handle type, and a network and the state as the roots of the layout a client binds')
    request = {
        'sources': sources,
        'root': text(raw['root'], 'root') if 'root' in raw else None,
        'parameters': [{'name': k, 'literal': parameters[k]} if isinstance(parameters[k], str) else {'name': k, 'value': input_value(parameters[k])} for k in sorted(parameters)],
        'bind': raw.get('bind', 'document' not in raw and 'readDocument' not in raw and 'root' in raw),
        'encode': input_value(raw['encode']) if 'encode' in raw else None,
        'encodeExternal': raw.get('encodeExternal', False),
        'baselineExternal': raw.get('baselineExternal', False),
        'externalFields': raw.get('externalFields', []),
        'failingField': raw.get('failingField'),
        'baselineFailingField': raw.get('baselineFailingField'),
        'failingCode': raw.get('failingCode'),
        'encodeBuffer': positive(raw['encodeBuffer']) if 'encodeBuffer' in raw else None,
        'baseline': input_value(raw['baseline']) if 'baseline' in raw else None,
        'decode': hexadecimal(raw['decode']) if 'decode' in raw else None,
        'decodeLimit': positive(raw['decodeLimit']) if 'decodeLimit' in raw else None,
        'key': hexadecimal(raw['key']) if 'key' in raw else None,
        'complete': input_value(raw['complete']) if 'complete' in raw else None,
        'dump': hexadecimal(raw['dump']) if 'dump' in raw else None,
        'dumpBaseline': hexadecimal(raw['dumpBaseline']) if 'dumpBaseline' in raw else None,
        'deltaEncode': delta_input(raw['deltaEncode'], 'record') if 'deltaEncode' in raw else None,
        'deltaDecode': delta_input(raw['deltaDecode'], 'delta') if 'deltaDecode' in raw else None,
        'describe': raw.get('describe', False),
        'extensions': raw.get('extensions', False),
        'externals': raw.get('externals', False),
        'importSets': raw.get('importSets', False),
        'modules': raw.get('modules', False),
        'checkExtensions': extension_checks(raw['checkExtensions']) if 'checkExtensions' in raw else None,
        'checkExternalTypes': external_checks(raw['checkExternalTypes']) if 'checkExternalTypes' in raw else None,
        'checkImportSets': raw.get('checkImportSets', False),
        'checkMessages': message_checks(raw) if 'checkMessages' in raw else None,
        'format': raw.get('format', False),
        'document': text(raw['document'], 'document') if 'document' in raw else None,
        'readDocument': read_document(raw['readDocument']) if 'readDocument' in raw else None,
        'network': text(raw['network'], 'network') if 'network' in raw else None,
        'handle': text(raw['handle'], 'handle') if 'handle' in raw else None,
        'contentHash': input_value(raw['contentHash']) if 'contentHash' in raw else None,
        'changeBase': change_base_input(raw['changeBase']) if 'changeBase' in raw else None,
        'store': store_input(raw['store']) if 'store' in raw else None,
        'visible': visible_input(raw['visible']) if 'visible' in raw else None,
        'leases': lease_checks.prepare(raw['leases']) if 'leases' in raw else None,
        'ids': ids_input(raw['ids']) if 'ids' in raw else None,
    }
    closed(case.expected, {'gesBlock', 'schema'}, 'schema expectation')
    expected = case.expected.get('schema')
    closed(expected, {'error', 'errors', 'canonical', 'hash', 'bindingHash', 'maxByteCount', 'encoded', 'decoded', 'deltaEncoded', 'deltaDecoded', 'key', 'completed', 'dump', 'description', 'extensions', 'externals', 'importSets', 'modules', 'extensionIssues', 'externalIssues', 'importSetIssues', 'messageIssues', 'formatted', 'document', 'readDocument', 'network', 'handle', 'contentHash', 'changeBase', 'store', 'visible', 'leases', 'ids'}, 'schema result')
    if not expected:
        raise InvalidDocument('Schema expectation requires a result')
    if 'error' in expected:
        if set(expected) != {'error'}:
            raise InvalidDocument('A schema error stands alone')
        positioned(expected['error'], SCHEMA_CODE, located=True)
    if 'errors' in expected:
        if set(expected) != {'errors'}:
            raise InvalidDocument('The errors of the sources stand alone')
        error_list(expected['errors'])
    if 'canonical' in expected:
        text(expected['canonical'], 'canonical')
    if 'network' in expected:
        if request['network'] is None:
            raise InvalidDocument('A network expectation requires a network')
        closed(expected['network'], {'canonical', 'hash'}, 'network result')
        if set(expected['network']) != {'canonical', 'hash'}:
            raise InvalidDocument('A network result has a canonical form and a hash')
        text(expected['network']['canonical'], 'network canonical')
        if not isinstance(expected['network']['hash'], str) or not HASH.fullmatch(expected['network']['hash']):
            raise InvalidDocument('Invalid hash')
    if ('leases' in expected) != (request['leases'] is not None):
        raise InvalidDocument('A lease script expects exactly its trace')
    if ('ids' in expected) != (request['ids'] is not None):
        raise InvalidDocument('Ids expect exactly their results')
    if 'ids' in expected:
        ids_result(expected['ids'], request['ids'])
    if 'leases' in expected:
        lease_checks.trace(expected['leases'])
    if 'visible' in expected and (request['visible'] is None or type(expected['visible']) is not bool):
        raise InvalidDocument('A visibility expectation is a Boolean and requires a visibility test')
    if 'handle' in expected:
        if request['handle'] is None:
            raise InvalidDocument('A handle expectation requires a handle type')
        if not isinstance(expected['handle'], dict) or set(expected['handle']) - {'changes', 'onRemove', 'lease', 'extensionHash'} != {'canonical', 'hash'}:
            raise InvalidDocument('A handle result has a canonical form, a hash and optionally the owner\'s change and removal policies and the times of a lease type')
        if expected['handle'].get('onRemove', 'cascade') not in ('cascade', 'restrict'):
            raise InvalidDocument('A removal policy is cascade or restrict; keep is not written')
        if 'lease' in expected['handle']:
            lease = expected['handle']['lease']
            if not isinstance(lease, dict) or set(lease) != {'idle', 'grace'} or any(type(time) is not int or time < 0 for time in lease.values()):
                raise InvalidDocument('A lease has its idle and grace times in microseconds')
        if 'changes' in expected['handle']:
            changes = expected['handle']['changes']
            if not isinstance(changes, dict) or set(changes) != {'conflicts', 'maxConflicts', 'forbidsOverwrite'} \
                    or changes['conflicts'] not in ('keep', 'reject') or type(changes['maxConflicts']) is not int \
                    or not isinstance(changes['forbidsOverwrite'], bool):
                raise InvalidDocument('A change policy has conflicts, maxConflicts and forbidsOverwrite')
        text(expected['handle']['canonical'], 'handle canonical')
        if not isinstance(expected['handle']['hash'], str) or not HASH.fullmatch(expected['handle']['hash']):
            raise InvalidDocument('Invalid hash')
    if 'contentHash' in expected:
        if request['contentHash'] is None:
            raise InvalidDocument('A content hash expectation requires a state')
        wanted = expected['contentHash']
        if isinstance(wanted, dict):
            closed(wanted, {'error'}, 'content hash result')
            wire_error(wanted['error'])
        elif not isinstance(wanted, str) or not CONTENT_HASH.fullmatch(wanted):
            raise InvalidDocument('A content hash is 64 lowercase hexadecimal digits or an error')
    if 'changeBase' in expected:
        if request['changeBase'] is None:
            raise InvalidDocument('A change base expectation requires a change base input')
        if not isinstance(expected['changeBase'], str) or not CHANGE_BASE.fullmatch(expected['changeBase']):
            raise InvalidDocument('A change base is absent, bytes:<hex>, hash:<16 hex digits>, none or invalidArgument')
    for key in ('hash', 'bindingHash'):
        if key in expected and (not isinstance(expected[key], str) or not HASH.fullmatch(expected[key])):
            raise InvalidDocument('Invalid hash')
    if 'maxByteCount' in expected:
        positive(expected['maxByteCount'])
    if 'encoded' in expected:
        if request['encode'] is None:
            raise InvalidDocument('An encoding expectation requires encode')
        closed(expected['encoded'], {'bytes', 'error', 'failure'}, 'encoding result')
        if len(expected['encoded']) != 1:
            raise InvalidDocument('An encoding has bytes, an error or a failure')
        if 'bytes' in expected['encoded']:
            hexadecimal(expected['encoded']['bytes'])
        elif 'failure' in expected['encoded']:
            if not isinstance(expected['encoded']['failure'], str) or 'failingField' not in raw and 'baselineFailingField' not in raw:
                raise InvalidDocument('A getter failure requires a failing field')
        else:
            wire_error(expected['encoded']['error'])
    if 'deltaEncoded' in expected:
        if request['deltaEncode'] is None:
            raise InvalidDocument('A delta expectation requires deltaEncode')
        closed(expected['deltaEncoded'], {'bytes', 'error'}, 'delta result')
        if len(expected['deltaEncoded']) != 1:
            raise InvalidDocument('A delta has bytes or an error')
        if 'bytes' in expected['deltaEncoded']:
            hexadecimal(expected['deltaEncoded']['bytes'])
        else:
            wire_error(expected['deltaEncoded']['error'])
    if 'deltaDecoded' in expected:
        if request['deltaDecode'] is None:
            raise InvalidDocument('A delta expectation requires deltaDecode')
        closed(expected['deltaDecoded'], {'record', 'deltaByteCount', 'error'}, 'delta result')
        if 'error' in expected['deltaDecoded']:
            if len(expected['deltaDecoded']) != 1:
                raise InvalidDocument('A delta result has a record or an error')
            wire_error(expected['deltaDecoded']['error'])
        elif set(expected['deltaDecoded']) != {'record', 'deltaByteCount'}:
            raise InvalidDocument('A delta result has a record and its size')
        else:
            hexadecimal(expected['deltaDecoded']['record'])
    if 'decoded' in expected:
        if request['decode'] is None:
            raise InvalidDocument('A decoding expectation requires decode')
        closed(expected['decoded'], {'value', 'byteCount', 'error', 'failure'}, 'decoding result')
        if 'failure' in expected['decoded']:
            if len(expected['decoded']) != 1 or not isinstance(expected['decoded']['failure'], str) or 'baselineFailingField' not in raw:
                raise InvalidDocument('A decoding failure stands alone and requires a failing baseline field')
        elif 'error' in expected['decoded']:
            if len(expected['decoded']) != 1:
                raise InvalidDocument('A decoding error stands alone')
            wire_error(expected['decoded']['error'])
        else:
            value(expected['decoded']['value'])
            positive(expected['decoded']['byteCount'])
    if 'key' in expected and (type(expected['key']) is not int or request['key'] is None):
        raise InvalidDocument('A key expectation requires key data')
    if 'completed' in expected:
        if request['complete'] is None:
            raise InvalidDocument('A completion expectation requires a message to complete')
        closed(expected['completed'], {'value', 'bytes', 'error'}, 'completion result')
        if 'error' in expected['completed']:
            if len(expected['completed']) != 1:
                raise InvalidDocument('A completion error stands alone')
            wire_error(expected['completed']['error'])
        elif set(expected['completed']) != {'value', 'bytes'}:
            raise InvalidDocument('A completion has the completed message and its strict encoding')
        else:
            value(expected['completed']['value'])
            hexadecimal(expected['completed']['bytes'])
    if 'description' in expected and not request['describe']:
        raise InvalidDocument('A description expectation requires describe')
    if not {'error', 'errors'} & set(expected) and (('extensions' in expected) != request['extensions'] or ('externals' in expected) != request['externals'] or ('importSets' in expected) != request['importSets'] or ('modules' in expected) != request['modules'] or ('importSetIssues' in expected) != request['checkImportSets'] or ('formatted' in expected) != request['format']):
        raise InvalidDocument('The extensions, externals, importSets, modules, checkImportSets and format flags expect exactly their results')
    if 'importSetIssues' in expected:
        error_list(expected['importSetIssues'], IMPORT_CODE)
    if 'modules' in expected:
        modules = expected['modules']
        closed(modules, {'names', 'declarations'}, 'modules')
        if set(modules) != {'names', 'declarations'} or not isinstance(modules['names'], list) or not isinstance(modules['declarations'], dict) \
                or any(not isinstance(name, str) or not MODULE.fullmatch(name) for name in modules['names']):
            raise InvalidDocument('Modules have their names and the module of every declaration')
        if any(module != '' and module not in modules['names'] for module in modules['declarations'].values()):
            raise InvalidDocument('A declaration stands in one of the modules or in none')
    if 'extensions' in expected and (not isinstance(expected['extensions'], list) or not all(isinstance(entry, dict) and 'signature' in entry for entry in expected['extensions'])):
        raise InvalidDocument('Extensions are listed with at least their signature')
    if 'externals' in expected and (not isinstance(expected['externals'], list) or not all(isinstance(entry, dict) and 'name' in entry for entry in expected['externals'])):
        raise InvalidDocument('External types are listed with at least their name')
    if 'importSets' in expected and (not isinstance(expected['importSets'], list) or any(
            not isinstance(entry, dict) or set(entry) != {'module', 'name', 'imports', 'open'} or not all(isinstance(entry[key], str) for key in ('module', 'name'))
            or not all(isinstance(entry[key], list) and all(isinstance(line, str) for line in entry[key]) for key in ('imports', 'open')) for entry in expected['importSets'])):
        raise InvalidDocument('Sets of imports are listed with their module, name, imports and what they open')
    if not {'error', 'errors'} & set(expected) and ('externalIssues' in expected) != (request['checkExternalTypes'] is not None):
        raise InvalidDocument('External type checks expect exactly their issues')
    if 'externalIssues' in expected:
        issues = expected['externalIssues']
        if not isinstance(issues, list) or len(issues) != len(request['checkExternalTypes']):
            raise InvalidDocument('Every external type check has its issues')
        if any(entry != 'invalidArgument' and not (isinstance(entry, list) and all(isinstance(issue, str) and EXTERNAL_ISSUE.fullmatch(issue) for issue in entry)) for entry in issues):
            raise InvalidDocument('An external type check gives a list of missing, undeclared or different names, or invalidArgument')
    if not {'error', 'errors'} & set(expected) and ('extensionIssues' in expected) != (request['checkExtensions'] is not None):
        raise InvalidDocument('Extension checks expect exactly their issues')
    if 'extensionIssues' in expected:
        issues = expected['extensionIssues']
        if not isinstance(issues, list) or len(issues) != len(request['checkExtensions']):
            raise InvalidDocument('Every extension check has its issues')
        if any(entry != 'invalidArgument' and not (isinstance(entry, list) and all(isinstance(issue, str) and EXTENSION_ISSUE.fullmatch(issue) for issue in entry)) for entry in issues):
            raise InvalidDocument('An extension check gives a list of missing or undeclared signatures, or invalidArgument')
    if not {'error', 'errors'} & set(expected) and ('messageIssues' in expected) != (request['checkMessages'] is not None):
        raise InvalidDocument('Message checks expect exactly their issues')
    if 'messageIssues' in expected:
        lists = expected['messageIssues']
        if not isinstance(lists, list) or len(lists) != len(request['checkMessages']) or any(not isinstance(issues, list) for issues in lists):
            raise InvalidDocument('Every checked message has its issues')
        for issues in lists:
            for issue in issues:
                message_issue(issue)
    if 'formatted' in expected and (not isinstance(expected['formatted'], list) or [type(item) for item in expected['formatted']] != [str] * len(sources)):
        raise InvalidDocument('Every source has its formatted text')
    if 'dump' in expected:
        if request['dump'] is None:
            raise InvalidDocument('A dump expectation requires dump data')
        closed(expected['dump'], {'text', 'valid'}, 'dump result')
        if set(expected['dump']) != {'text', 'valid'} or not isinstance(expected['dump']['text'], str) or type(expected['dump']['valid']) is not bool:
            raise InvalidDocument('A dump has its text and validity')
    if 'document' in expected:
        if request['document'] is None:
            raise InvalidDocument('A document expectation requires a document')
        closed(expected['document'], {'ok', 'error', 'errors'}, 'document check result')
        if 'error' in expected['document'] or 'errors' in expected['document']:
            if 'ok' in expected['document']:
                raise InvalidDocument('A document check is ok or has an error')
            if 'error' in expected['document']:
                positioned(expected['document']['error'], DOCUMENT_CODE)
            if 'errors' in expected['document']:
                document_api_checks.validation(expected['document']['errors'])
        elif expected['document'].get('ok') is not True:
            raise InvalidDocument('A document check is ok or has an error')
    if 'readDocument' in expected:
        if request['readDocument'] is None:
            raise InvalidDocument('A read document expectation requires a document to read')
        wanted = expected['readDocument']
        if 'error' in wanted:
            closed(wanted, {'error'}, 'read document result')
            closed(wanted['error'], {'code', 'line', 'column', 'path'}, 'read document error')
            positioned({key: v for key, v in wanted['error'].items() if key != 'path'}, READ_DOCUMENT_CODE)
            if not isinstance(wanted['error'].get('path', ''), str):
                raise InvalidDocument('A read document error path is text')
        else:
            closed(wanted, {'schema', 'value', 'printed'}, 'read document result')
            text(wanted.get('schema'), 'read document schema')
            value(wanted['value'])
            if ('printed' in wanted) != (request['readDocument']['print'] is not None):
                raise InvalidDocument('A printed read document expects exactly its printed text')
            if 'printed' in wanted and not isinstance(wanted['printed'], str):
                raise InvalidDocument('A printed read document is text')
    if 'store' in expected:
        if request['store'] is None:
            raise InvalidDocument('A store expectation requires a store')
        store_result(expected['store'])
        if ('state' in expected['store']) != (request['store']['state'] is not None) and 'errors' not in expected['store'] \
                or 'state' in expected['store'] and {'sources', 'indexes'} & set(expected['store']):
            raise InvalidDocument('A state document expects its state or errors')
        if set(expected['store'].get('indexes', {})) != set(request['store']['index']) and 'entries' in expected['store']:
            raise InvalidDocument('Store indexes expect exactly the requested projections')
        printing = request['store']['print'] or request['store']['create'] is not None
        if request['store']['format'] is not None and not printing:
            raise InvalidDocument('A store print format requires printing')
        printed = 'printed' in expected['store'] or 'printFailure' in expected['store']
        if printed and not printing or printing and not printed and 'errors' not in expected['store'] and 'failure' not in expected['store']:
            raise InvalidDocument('A printed store expects exactly the printed text or its failure')
        if 'printFailure' in expected['store'] and request['store']['create'] is None:
            raise InvalidDocument('Only created stores fail to print')
    return request


STORE_CODE = re.compile(r'(store|document|schema|wire)\.[a-zA-Z]+')
STORE_NAME = re.compile(r'[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*')


def store_root(raw, label):
    closed(raw, {'name', 'path'}, label)
    return {'name': text(raw.get('name'), label + ' name'), 'path': text(raw.get('path'), label + ' path')}


def revision(raw, label):
    if isinstance(raw, bool) or not isinstance(raw, int) or raw < 0:
        raise InvalidDocument(label + ' is a revision, an integer from 0')
    return raw


# Stores read in order from one file table; each depends on every store before it. A store reads one `type` or several
# `types` together, from named roots or sources:
# root handles with the paths of their root files; for sources, the table's root is the root handle's id, a file answers
# with its own `version`, else the root handle's, else `latest`. `print` prints the stores of the last read as one store
# document without a host; `create` instead creates stores from handles and states and prints them, and needs no read.
# `format` gives the layout options of either print. `state` reads a state document of a handle type alone, against every
# store read before (specs/Documents.md#state-documents).
def store_input(raw):
    closed(raw, {'files', 'stores', 'latest', 'index', 'print', 'create', 'format', 'state', 'limits'}, 'store input')
    state = None
    if 'state' in raw:
        closed(raw['state'], {'type', 'text'}, 'state document')
        if not isinstance(raw['state'].get('type'), str) or not STORE_NAME.fullmatch(raw['state']['type']):
            raise InvalidDocument('A state document names its handle type')
        state = {'type': raw['state']['type'], 'text': literal_text(raw['state'].get('text', None))}
        if raw.get('print') or 'create' in raw:
            raise InvalidDocument('A state document is read without printing')
    if 'print' in raw and raw['print'] is not True:
        raise InvalidDocument('A store print flag is true')
    if 'print' in raw and 'create' in raw:
        raise InvalidDocument('A store input prints its read stores or the created ones')
    create = [store_create(store) for store in raw['create']] if isinstance(raw.get('create'), list) else None
    if 'create' in raw and create is None:
        raise InvalidDocument('Created stores are a list')
    index = raw.get('index', [])
    if not isinstance(index, list) or any(not isinstance(name, str) or not name for name in index) or len(set(index)) != len(index):
        raise InvalidDocument('A store index names distinct projections')
    latest = revision(raw['latest'], 'The latest store revision') if 'latest' in raw else None
    files = raw.get('files')
    if not isinstance(files, list):
        raise InvalidDocument('A store input has a file table')
    table = []
    for entry in files:
        closed(entry, {'root', 'path', 'text', 'version'}, 'store file')
        if not all(isinstance(entry.get(key), str) for key in ('root', 'path')) or 'text' not in entry:
            raise InvalidDocument('A store file has a root, a path and a text')
        if any(seen['root'] == entry['root'] and seen['path'] == entry['path'] for seen in table):
            raise InvalidDocument('A store file appears once')
        version = revision(entry['version'], 'A store file version') if 'version' in entry else None
        table.append({'root': entry['root'], 'path': entry['path'], 'text': literal_text(entry['text']), 'version': version})
    stores = raw.get('stores')
    if not isinstance(stores, list) or not stores and create is None:
        raise InvalidDocument('A store input reads at least one store')
    read = []
    for store in stores:
        closed(store, {'type', 'types', 'roots', 'sources'}, 'store')
        if ('type' in store) == ('types' in store):
            raise InvalidDocument('A store reads either one type or a list of types')
        names = [store['type']] if 'type' in store else store['types']
        if not isinstance(names, list) or not names or any(
                not isinstance(name, str) or not STORE_NAME.fullmatch(name) for name in names) or len(set(names)) != len(names) or any(
                name in seen['types'] for seen in read for name in names):
            raise InvalidDocument('Each store reads a distinct handle type')
        if ('roots' in store) == ('sources' in store):
            raise InvalidDocument('A store reads either named roots or sources')
        if 'sources' in store:
            sources = store['sources']
            if not isinstance(sources, list):
                raise InvalidDocument('A store has a list of sources')
            read.append({'types': names, 'roots': None, 'sources': [store_source(source) for source in sources]})
            continue
        roots = store.get('roots')
        if not isinstance(roots, list):
            raise InvalidDocument('A store has a list of roots')
        read.append({'types': names, 'roots': [store_root(root, 'store root') for root in roots], 'sources': None})
    return {'files': table, 'stores': read, 'latest': latest, 'index': index, 'print': raw.get('print', False), 'create': create,
            'format': print_format(raw['format']) if 'format' in raw else None, 'state': state,
            'limits': document_limits(raw['limits']) if 'limits' in raw else None}


# A store created from entries: its handle type and each entry's handle text and state.
def store_create(raw):
    closed(raw, {'type', 'entries'}, 'created store')
    if not isinstance(raw.get('type'), str) or not STORE_NAME.fullmatch(raw['type']):
        raise InvalidDocument('A created store names its handle type')
    entries = raw.get('entries')
    if not isinstance(entries, list):
        raise InvalidDocument('A created store has a list of entries')
    created = []
    for entry in entries:
        closed(entry, {'handle', 'state'}, 'created entry')
        if not isinstance(entry.get('handle'), str) or not entry['handle'].startswith('@') or 'state' not in entry:
            raise InvalidDocument('A created entry has a handle and a state')
        created.append({'handle': entry['handle'], 'state': input_value(entry['state'])})
    return {'type': raw['type'], 'entries': created}


# A root handle with the path of its root file.
def store_source(raw):
    closed(raw, {'handle', 'path'}, 'store source')
    handle = text(raw.get('handle'), 'store source handle')
    if not handle.startswith('@'):
        raise InvalidDocument('A store source has a root handle')
    return {'handle': handle, 'path': text(raw.get('path'), 'store source path')}


def store_location(raw, label, positioned_required):
    closed(raw, {'root', 'path', 'line', 'column'}, label)
    text(raw.get('root'), label + ' root')
    if not isinstance(raw.get('path'), str):
        raise InvalidDocument('A store location has a path')
    for key in ('line', 'column'):
        if key in raw:
            positive(raw[key])
        elif positioned_required:
            raise InvalidDocument('A store location has a line and a column')


# Entries of the last read, of each of its types in requested order and sorted by id within it, with the sources of its last
# type, or the errors of the first store that could not be read, in report order, or the code of a resolver failure; with
# a state document, its state or its errors.
def store_result(raw):
    closed(raw, {'entries', 'sources', 'indexes', 'errors', 'failure', 'printed', 'printFailure', 'state'}, 'store result')
    extra = {'sources', 'indexes', 'printed', 'printFailure'}
    printed = 'printed' in raw or 'printFailure' in raw
    if len(set(raw) - extra) != (0 if printed and 'entries' not in raw else 1) or {'sources', 'indexes'} & set(raw) and 'entries' not in raw \
            or printed and ('errors' in raw or 'failure' in raw):
        raise InvalidDocument('A store result has entries, errors or a failure')
    if 'printed' in raw and 'printFailure' in raw:
        raise InvalidDocument('A store prints or fails to print')
    if 'printed' in raw and not isinstance(raw['printed'], str):
        raise InvalidDocument('A printed store is text')
    if 'printFailure' in raw and raw['printFailure'] != 'invalidArgument':
        raise InvalidDocument('A store print fails with invalidArgument')
    if 'indexes' in raw and (not isinstance(raw['indexes'], dict) or any(
            not isinstance(handles, list) or any(not isinstance(handle, str) for handle in handles) for handles in raw['indexes'].values())):
        raise InvalidDocument('Store indexes map projections to lists of handles')
    if 'failure' in raw:
        if raw['failure'] not in ('runtime.handleResolveFailed', 'runtime.handleVersionMismatch'):
            raise InvalidDocument('A store failure is a handle resolution code')
        return
    if 'state' in raw:
        value(raw['state'])
        return
    if 'sources' in raw and (not isinstance(raw['sources'], list) or any(not isinstance(source, str) for source in raw['sources'])):
        raise InvalidDocument('Store sources are a list of handles')
    if 'entries' in raw:
        if not isinstance(raw['entries'], list):
            raise InvalidDocument('Store entries are a list')
        for entry in raw['entries']:
            closed(entry, {'id', 'handle', 'origin', 'value'}, 'store entry')
            text(entry.get('id'), 'store id')
            text(entry.get('handle'), 'store handle')
            store_location(entry.get('origin'), 'store origin', True)
            value(entry['value'])
        groups = []
        for entry in raw['entries']:
            name = entry['handle'][1:].split(':', 1)[0]
            if not groups or groups[-1][0] != name:
                if any(seen == name for seen, _ in groups):
                    raise InvalidDocument('Store entries of one type are adjacent')
                groups.append((name, []))
            groups[-1][1].append(entry['id'])
        if any(ids != sorted(ids) for _, ids in groups):
            raise InvalidDocument('Store entries are sorted by id within their type')
        return
    if 'errors' not in raw:
        return
    errors = raw['errors']
    if not isinstance(errors, list) or not errors:
        raise InvalidDocument('Store errors are a nonempty list')
    for error in errors:
        closed(error, {'code', 'location', 'fieldPath', 'other', 'suggestion'}, 'store error')
        if not isinstance(error.get('code'), str) or not STORE_CODE.fullmatch(error['code']):
            raise InvalidDocument('Invalid store error code')
        store_location(error.get('location'), 'store error location', False)
        if 'other' in error:
            store_location(error['other'], 'store error other', False)
        if 'fieldPath' in error and not isinstance(error['fieldPath'], str):
            raise InvalidDocument('A store error fieldPath is text')
        # `null` requires that the error carries no suggestion; without the key it is not compared.
        if error.get('suggestion') is not None and not isinstance(error['suggestion'], str):
            raise InvalidDocument('A store error suggestion is text or null')


def compare_store(wanted, seen, options):
    if not isinstance(seen, dict):
        return False
    if 'failure' in wanted:
        return seen.get('failure') == wanted['failure']
    if 'sources' in wanted and seen.get('sources') != wanted['sources']:
        return False
    if 'indexes' in wanted and seen.get('indexes') != wanted['indexes']:
        return False
    for key in ('printed', 'printFailure'):
        if key in wanted and seen.get(key) != wanted[key]:
            return False
    if 'state' in wanted:
        return 'state' in seen and numeric_checks.equal(value(wanted['state']), input_value(seen['state']), options)
    if 'entries' not in wanted and 'errors' not in wanted:
        return True
    if 'errors' in wanted:
        errors = seen.get('errors')
        return isinstance(errors, list) and len(errors) == len(wanted['errors']) \
            and all(contains(expected, actual) for expected, actual in zip(wanted['errors'], errors))
    entries = seen.get('entries')
    if not isinstance(entries, list) or len(entries) != len(wanted['entries']):
        return False
    for expected, actual in zip(wanted['entries'], entries):
        if not isinstance(actual, dict) or any(actual.get(key) != expected[key] for key in ('id', 'handle', 'origin')) or 'value' not in actual \
                or not numeric_checks.equal(value(expected['value']), input_value(actual['value']), options):
            return False
    return True


# A document read against the schema its header names; `print` also prints its value with these layout options, as a
# generated model prints its document, and reads the printed text back.
def read_document(raw):
    closed(raw, {'text', 'expected', 'print'}, 'read document input')
    names = raw.get('expected')
    if not isinstance(names, list) or not names or any(not isinstance(name, str) for name in names):
        raise InvalidDocument('A read document names the expected schemas')
    return {'text': text(raw.get('text'), 'read document text'), 'expected': names, 'print': print_format(raw['print']) if 'print' in raw else None}


# The printed text is the expected one and reads back to the expected value.
def printed_reads_back(wanted, seen, case):
    reread = seen.get('reread')
    return seen.get('printed') == wanted['printed'] and isinstance(reread, dict) and reread.get('schema') == wanted['schema'] \
        and 'value' in reread and numeric_checks.equal(value(wanted['value']), input_value(reread['value']), numeric_checks.options(case))


def contains(expected, actual):
    return isinstance(actual, dict) and all(actual.get(k) == v for k, v in expected.items())


# Inputs that a value codec over a layout-bound type does not answer: external values, a buffer or byte limit, a baseline.
CODEC_EXCLUDED = {'encodeExternal', 'baselineExternal', 'externalFields', 'failingField', 'baselineFailingField', 'failingCode',
                  'encodeBuffer', 'baseline', 'decodeLimit'}
GEOMETRY = re.compile(r':(?:Box|Disc|Poly)\b')


def codec_case(case, computed=False):
    """Whether the value codec of a type bound from a generation layout answers a schemaApi case (capability schema-values):
    its sources bind and its root encodes or decodes without the excluded inputs or Box, Disc or Poly types, whose values only
    a host holds. A decoded value with computed fields counts only with `computed` (capability schema-computed), whose
    environment derives them from the expressions the layout carries. Only `encoded` and `decoded` are compared."""
    raw = case.metadata.get('schemaApi')
    expected = case.expected.get('schema')
    if not isinstance(raw, dict) or not isinstance(expected, dict) or {'error', 'errors'} & set(expected) or 'root' not in raw:
        return False
    if not {'encoded', 'decoded'} & set(expected) or CODEC_EXCLUDED & set(raw):
        return False
    if not raw.get('bind', 'document' not in raw and 'readDocument' not in raw):
        return False
    sources = [source for source in raw.get('sources', []) if isinstance(source, str)]
    if any(GEOMETRY.search(source) for source in sources):
        return False
    # A client takes a received id of several values as the Text it is; only the owner refuses another spelling.
    if handle_ids.holds_values(sources) and any(isinstance(expected.get(key), dict) and 'error' in expected[key] for key in ('encoded', 'decoded')):
        return False
    return computed or not computed_case(case)


def ids_case(case):
    """Whether a layout-bound client answers a schemaApi case with its handle id functions (capability schema-values): the
    case turns values into ids and texts into values for a handle type, which a layout reaching that type describes."""
    raw = case.metadata.get('schemaApi')
    expected = case.expected.get('schema')
    return isinstance(raw, dict) and isinstance(expected, dict) and 'ids' in raw and 'ids' in expected


def change_base_case(case):
    """Whether a layout-bound client answers a schemaApi case with its change base function (capability change-bases): the
    case computes a base, which is all that is compared, from the layout of its network and state roots. A state with added
    fields has no layout (specs/Schemas.md#added-fields)."""
    raw = case.metadata.get('schemaApi')
    expected = case.expected.get('schema')
    return isinstance(raw, dict) and isinstance(expected, dict) and 'changeBase' in raw and 'changeBase' in expected and not any('extend schema :' in source for source in raw['sources'])


def client_missing(case, capabilities):
    """The capability a client without schema sources lacks for a schemaApi case, or None when it answers it: change-bases
    for a change base, schema-values for a codec or ids case and schema-computed for one that decodes computed fields;
    schema-api for every other case."""
    if change_base_case(case):
        return None if 'change-bases' in capabilities else 'change-bases'
    if ids_case(case):
        return None if 'schema-values' in capabilities else 'schema-values'
    if 'schema-values' in capabilities and codec_case(case, 'schema-computed' in capabilities):
        return None
    if codec_case(case, True):
        return 'schema-values' if 'schema-values' not in capabilities else 'schema-computed'
    return 'schema-api'


def computed_case(case):
    """Whether a schemaApi case decodes a value whose schemas declare computed fields."""
    expected = case.expected.get('schema')
    sources = case.metadata.get('schemaApi', {}).get('sources', [])
    return isinstance(expected, dict) and 'decoded' in expected and any(isinstance(source, str) and 'computed by' in source for source in sources)


def compare(case, observed, codec=False):
    closed(observed, {'status', 'detail', 'schema'}, 'schema API observation')
    if observed.get('status') == 'error':
        if set(observed) - {'status', 'detail'} or not isinstance(observed.get('detail', ''), str):
            raise InvalidDocument('Invalid schema API error')
        return 'error', []
    if set(observed) != {'status', 'schema'} or observed['status'] != 'ok':
        raise InvalidDocument('Invalid schema API outcome')
    actual = observed['schema']
    closed(actual, {'error', 'errors', 'syntaxErrors', 'canonical', 'hash', 'bindingHash', 'maxByteCount', 'encoded', 'decoded', 'deltaEncoded', 'deltaDecoded', 'key', 'completed', 'dump', 'description', 'extensions', 'externals', 'importSets', 'modules', 'extensionIssues', 'externalIssues', 'importSetIssues', 'messageIssues', 'formatted', 'document', 'readDocument', 'network', 'handle', 'contentHash', 'changeBase', 'store', 'visible', 'leases', 'ids'}, 'schema observation')
    expected = case.expected['schema']
    if codec:
        expected = {key: expected[key] for key in ('encoded', 'decoded', 'changeBase', 'ids') if key in expected}
    differences = []
    def differ(path, wanted, seen):
        differences.append({'path': '/schema/' + path, 'expected': wanted, 'actual': seen})
    if 'error' in expected:
        # Exactly this error and no other, so that every case also finds one that only follows from it.
        errors = actual.get('errors')
        if not contains(expected['error'], actual.get('error')) or not isinstance(errors, list) or len(errors) != 1:
            differ('error', expected['error'], errors if isinstance(errors, list) else actual)
        return ('passed', []) if not differences else ('failed', differences)
    if 'errors' in expected:
        if actual.get('errors') != expected['errors']:
            differ('errors', expected['errors'], actual.get('errors'))
        return ('passed', []) if not differences else ('failed', differences)
    if 'error' in actual:
        differ('error', None, actual['error'])
        return 'failed', differences
    for key in ('canonical', 'hash', 'bindingHash', 'maxByteCount', 'key', 'dump', 'description', 'importSets', 'modules', 'extensionIssues', 'externalIssues', 'importSetIssues', 'formatted', 'network', 'handle', 'visible', 'changeBase', 'leases'):
        if key in expected and actual.get(key) != expected[key]:
            differ(key, expected[key], actual.get(key))
    # Each extension and external type in declared order; an expectation may leave out keys of an entry, but no entry.
    for key in ('extensions', 'externals'):
        if key not in expected:
            continue
        seen = actual.get(key)
        if not isinstance(seen, list) or len(seen) != len(expected[key]) or not all(contains(wanted, item) for wanted, item in zip(expected[key], seen)):
            differ(key, expected[key], seen)
    if 'messageIssues' in expected:
        seen = actual.get('messageIssues')
        wanted = [[message_issue(issue) for issue in issues] for issues in expected['messageIssues']]
        if seen != wanted:
            differ('messageIssues', wanted, seen)
    if 'contentHash' in expected:
        seen = actual.get('contentHash')
        wanted = expected['contentHash']
        if isinstance(wanted, dict):
            if not isinstance(seen, dict) or not contains(wanted['error'], seen.get('error')):
                differ('contentHash', wanted, seen)
        elif seen != wanted:
            differ('contentHash', wanted, seen)
    for key in ('encoded', 'deltaEncoded', 'deltaDecoded'):
        if key not in expected:
            continue
        seen = actual.get(key)
        wanted = expected[key]
        if 'error' in wanted:
            if not isinstance(seen, dict) or not contains(wanted['error'], seen.get('error')):
                differ(key, wanted, seen)
        elif seen != wanted:
            differ(key, wanted, seen)
    if 'decoded' in expected:
        seen = actual.get('decoded')
        wanted = expected['decoded']
        if 'error' in wanted:
            if not isinstance(seen, dict) or not contains(wanted['error'], seen.get('error')):
                differ('decoded', wanted, seen)
        elif 'failure' in wanted:
            if seen != wanted:
                differ('decoded', wanted, seen)
        elif not isinstance(seen, dict) or 'value' not in seen or seen.get('byteCount') != wanted['byteCount'] \
                or not numeric_checks.equal(value(wanted['value']), input_value(seen['value']), numeric_checks.options(case)):
            differ('decoded', wanted, seen)
    if 'completed' in expected:
        seen = actual.get('completed')
        wanted = expected['completed']
        if 'error' in wanted:
            if not isinstance(seen, dict) or not contains(wanted['error'], seen.get('error')):
                differ('completed', wanted, seen)
        elif not isinstance(seen, dict) or 'value' not in seen or seen.get('bytes') != wanted['bytes'] \
                or not numeric_checks.equal(value(wanted['value']), input_value(seen['value']), numeric_checks.options(case)):
            differ('completed', wanted, seen)
    if 'ids' in expected:
        wanted = expected['ids']
        seen = actual.get('ids')
        closed(seen, {'values', 'texts'}, 'id observation')
        for name in ('values', 'texts'):
            if len(wanted.get(name, [])) != len(seen[name]):
                differ(f'ids/{name}/length', len(wanted.get(name, [])), len(seen[name]))
        for index, (want, got) in enumerate(zip(wanted.get('values', []), seen['values'])):
            if type(want) is not type(got) or want != got:
                differ(f'ids/values/{index}', want, got)
        for index, (want, got) in enumerate(zip(wanted.get('texts', []), seen['texts'])):
            if (want is None) != (got is None) or want is not None and not numeric_checks.equal(value(want), input_value(got), numeric_checks.options(case)):
                differ(f'ids/texts/{index}', want, got)
    if 'document' in expected:
        seen = actual.get('document')
        wanted = expected['document']
        if 'error' in wanted or 'errors' in wanted:
            # Without a list the document has the thrown error and no other, so that each such case finds an error that only follows from it.
            first = wanted.get('error') or {key: item for key, item in wanted['errors'][0].items() if key in ('code', 'line', 'column')}
            if not isinstance(seen, dict) or seen.keys() != {'error', 'errors'} or not contains(first, seen['error']):
                differ('document', wanted, seen)
            else:
                errors = document_api_checks.validation(seen['errors'], observed=True)
                if not (document_api_checks.same_errors(wanted['errors'], errors) if 'errors' in wanted else document_api_checks.only(seen['error'], errors)):
                    differ('document/errors', wanted.get('errors', [wanted.get('error')]), errors)
        elif seen != {'ok': True}:
            differ('document', wanted, seen)
    if 'readDocument' in expected:
        seen = actual.get('readDocument')
        wanted = expected['readDocument']
        if 'error' in wanted:
            if not isinstance(seen, dict) or not contains({'path': '', **wanted['error']}, seen.get('error')):
                differ('readDocument', wanted, seen)
        elif not isinstance(seen, dict) or seen.get('schema') != wanted['schema'] or 'value' not in seen \
                or not numeric_checks.equal(value(wanted['value']), input_value(seen['value']), numeric_checks.options(case)):
            differ('readDocument', wanted, seen)
        elif 'printed' in wanted and not printed_reads_back(wanted, seen, case):
            differ('readDocument', wanted, seen)
    if 'store' in expected and not compare_store(expected['store'], actual.get('store'), numeric_checks.options(case)):
        differ('store', expected['store'], actual.get('store'))
    return ('passed', []) if not differences else ('failed', differences)
