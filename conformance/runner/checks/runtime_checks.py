# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Runtime-step protocol and exact typed value oracle."""
import re
from runtime import random_config
from runtime import native_handlers
from runtime import host_actions
from checks import lifecycle_checks
from checks import trace_checks
from checks import change_checks
from core.corpus import InvalidDocument, closed
from checks.compiler_checks import exact, diagnostic
from checks import numeric_checks as numeric

LIMITS = {'maxProcessedMessagesPerRun', 'maxQueuedMessages', 'maxExecutionSteps', 'maxRegisterValues',
          'maxLoopIterations', 'maxCallDepth', 'maxRandomScopeDepth', 'maxRangeItems',
          'maxGeneratedCollectionItems', 'maxValueDepth', 'maxDiceCount', 'maxDiceSides', 'maxNamedTimers',
          'maxPendingTransactions', 'maxTransactionLog', 'maxIdempotencyKeys', 'maxIdempotencyKeysPerParty',
          'idempotencyWindowMicroseconds', 'maxCompensationImages'}


_DATE = r'[0-9]{4}-[0-9]{2}-[0-9]{2}'
_TIME = r'[0-9]{2}:[0-9]{2}(?::[0-9]{2}(?:\.[0-9]{3})?)?'
# The canonical text of each date and time transport type; the adapter's runtime decides whether a value exists.
TEMPORAL_TEXT = {
    ':Instant': _DATE + 'T' + _TIME + 'Z',
    ':DateTime': _DATE + 'T' + _TIME,
    ':Date': _DATE,
    ':Time': _TIME,
    ':YearWeek': r'[0-9]{4}-W[0-9]{2}',
    ':YearMonth': r'[0-9]{4}-[0-9]{2}',
    ':Duration': r'-?P(?=[0-9T])(?:[0-9]+Y)?(?:[0-9]+M)?(?:[0-9]+D)?(?:T(?=[0-9])(?:[0-9]+H)?(?:[0-9]+M)?(?:[0-9]+(?:\.[0-9]{1,3})?S)?)?',
}


def value(raw):
    if not isinstance(raw, dict):
        raise InvalidDocument('Expected typed value')
    kind = raw.get('type')
    if kind in (':Vector', ':Point'):
        if set(raw) not in ({'type', 'x', 'y', 'z'}, {'type', 'x', 'y', 'z', 'unit'}):
            raise InvalidDocument('Invalid spatial value fields')
        for axis in ('x', 'y', 'z'):
            numeric.number(raw[axis])
        result = dict(raw)
        if 'unit' in raw:
            if not isinstance(raw['unit'], str) or raw['unit'] not in numeric.UNITS:
                raise InvalidDocument('Invalid spatial unit')
            result['unit'] = numeric.UNITS[raw['unit']]
        return result
    if kind in (':Box', ':Poly', ':Disc') and 'entries' not in raw:
        # A shape of the geometry library: unitless Points and the unit of the whole shape. A Record of that name has entries.
        shape = {'type', 'lower', 'upper'} if kind == ':Box' else {'type', 'points'} if kind == ':Poly' else {'type', 'center', 'radius'}
        if set(raw) not in (shape, shape | {'unit'}):
            raise InvalidDocument('Invalid geometry value fields')
        if kind == ':Disc':
            numeric.number(raw['radius'])
        points = [raw['lower'], raw['upper']] if kind == ':Box' else [raw['center']] if kind == ':Disc' else raw['points']
        if not isinstance(points, list):
            raise InvalidDocument('Invalid polygon points')
        checked = []
        for point in points:
            if not isinstance(point, dict) or point.get('type') != ':Point' or 'unit' in point:
                raise InvalidDocument('A geometry point is a unitless :Point')
            checked.append(value(point))
        result = dict(raw)
        if kind == ':Box':
            result['lower'], result['upper'] = checked
        elif kind == ':Disc':
            result['center'] = checked[0]
        else:
            result['points'] = checked
        if 'unit' in raw:
            if not isinstance(raw['unit'], str) or raw['unit'] not in numeric.UNITS:
                raise InvalidDocument('Invalid geometry unit')
            result['unit'] = numeric.UNITS[raw['unit']]
        return result
    if kind in (':Range.int64', ':Range.binary64'):
        if set(raw) != {'type', 'from', 'to', 'step'}:
            raise InvalidDocument('Invalid range fields')
        result = dict(raw)
        for key in ('from', 'to', 'step'):
            if kind == ':Range.int64':
                result[key] = value({'type': ':Number.int64', 'value': raw[key]})['value']
            else:
                numeric.number(raw[key])
        return result
    if kind == ':Message':
        if set(raw) != {'type', 'message'}:
            raise InvalidDocument('Invalid message value fields')
        return {'type': kind, 'message': message(raw['message'])}
    custom = isinstance(kind, str) and re.fullmatch(r':[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*', kind) and 'entries' in raw and kind != ':Map'
    if custom:
        # An input Record may name the form an adapter builds it in: `lazy` (a lazy Record whose source reads the entries
        # on demand, with `absent` naming declared fields without a value) or `external` (an external value whose
        # definition has the Record's type name and fields).
        if set(raw) - {'form', 'absent'} != {'type', 'entries'} or raw.get('form', 'lazy') not in ('lazy', 'external') \
                or ('absent' in raw and (raw.get('form') != 'lazy' or not isinstance(raw['absent'], list)
                                         or not all(isinstance(name, str) for name in raw['absent']))):
            raise InvalidDocument('Invalid record fields')
        result = {'type': kind, 'entries': value({'type': ':Map', 'entries': raw['entries']})['entries']}
        if 'form' in raw:
            result['form'] = raw['form']
        if 'absent' in raw:
            names = [entry['key'] for entry in raw['entries']] + raw['absent']
            if len(set(names)) != len(names):
                raise InvalidDocument('An absent field repeats a field name')
            result['absent'] = list(raw['absent'])
        return result

    if kind == ':Failure':
        # A Nothing with a reason: a tag name and optionally a Map or a Record as details.
        if set(raw) - {'details'} != {'type', 'tag'} or not isinstance(raw['tag'], str) or not re.fullmatch(r'[a-z][A-Za-z0-9]*', raw['tag']):
            raise InvalidDocument('Invalid failure transport')
        result = {'type': kind, 'tag': raw['tag']}
        if 'details' in raw:
            result['details'] = value(raw['details'])
            if 'entries' not in result['details']:
                raise InvalidDocument('Failure details are a Map or a Record')
        return result

    field = {':Nothing': None, ':Text': 'value', ':Boolean': 'value', ':Number.int64': 'value',
             ':List': 'items', ':Map': 'entries', ':Tag': 'value', ':Dice': 'rolls', ':Bytes': 'value',
             ':Number.binary64': 'value', ':Quantity.int64': 'value', ':Quantity.binary64': 'value', ':Percentage': 'value',
             ':Handle': 'value', ':Type': 'value', ':HandlerSet': 'value', ':Handler': 'value',
             **{kind: 'value' for kind in TEMPORAL_TEXT}}.get(kind, 'unsupported')
    if field == 'unsupported':
        raise InvalidDocument('Unsupported runtime value type: ' + str(kind))
    fields = ({'type', field} if field else {'type'}) | ({'unit'} if kind.startswith(':Quantity.') else set())
    if set(raw) != fields:
        raise InvalidDocument('Invalid typed value fields')
    result = dict(raw)
    if kind.startswith(':Quantity.'):
        if not isinstance(raw['unit'], str) or raw['unit'] not in numeric.UNITS:
            raise InvalidDocument('Invalid quantity unit')
        result['unit'] = numeric.UNITS[raw['unit']]
    if kind in numeric.FLOAT_TYPES:
        numeric.number(raw['value'])
    elif kind in (':Number.int64', ':Quantity.int64'):
        text = raw['value']
        if not isinstance(text, str) or not re.fullmatch(r'[+-]?[0-9]+', text) or not -(2**63) <= int(text) < 2**63:
            raise InvalidDocument('Invalid Int64 transport')
        result['value'] = str(int(text))
    elif kind == ':Boolean' and type(raw['value']) is bool:
        result['value'] = 'true' if raw['value'] else 'false'
    elif kind in (':Text', ':Tag', ':Boolean'):
        if not isinstance(raw['value'], str) or (kind == ':Boolean' and raw['value'] not in ('true', 'false')):
            raise InvalidDocument('Invalid scalar transport')
    elif kind == ':Handle':
        # The canonical text form. Document values keep a ref (~#tag, ~'text') as read; the host boundary rejects it.
        if not isinstance(raw['value'], str) or not re.fullmatch(r'@[A-Z][A-Za-z0-9]*(?:_[A-Z][A-Za-z0-9]*)*:.+', raw['value'], re.S):
            raise InvalidDocument('Invalid handle transport')
    elif kind == ':Type':
        # The canonical text of the type reference, such as :Quantity(m/s), @Drone(:View) or the List type
        # :List(:Actor) max 3, whose only whitespace is the single space around its bound.
        if not isinstance(raw['value'], str) or not re.fullmatch(r'[:@][A-Z](?:[^\s]| (?:max|exactly) (?=[1-9]))*', raw['value']):
            raise InvalidDocument('Invalid type transport')
    elif kind == ':Handler':
        # The text form, such as :Handler(SetLevel(level)).
        if not isinstance(raw['value'], str) or not re.fullmatch(r':Handler\(.*\)', raw['value'], re.S):
            raise InvalidDocument('Invalid handler transport')
    elif kind in TEMPORAL_TEXT:
        # The canonical extended ISO 8601 text, such as 2026-12-16 or P1DT2H (specs/Semantics/Time.md#text-forms).
        if not isinstance(raw['value'], str) or not re.fullmatch(TEMPORAL_TEXT[kind], raw['value']):
            raise InvalidDocument('Invalid date or time transport')
    elif kind == ':HandlerSet':
        # The text form, such as :HandlerSet(SetLevel(level), Stop()).
        if not isinstance(raw['value'], str) or not re.fullmatch(r':HandlerSet\(.*\)', raw['value'], re.S):
            raise InvalidDocument('Invalid handler set transport')
    elif kind == ':Bytes':
        if not isinstance(raw['value'], str) or not re.fullmatch(r'(?:[0-9a-f]{2})*', raw['value']):
            raise InvalidDocument('Invalid bytes transport')
    elif kind == ':Dice':
        if not isinstance(raw['rolls'], list) or any(type(x) is not int or not 0 < x < 2**31 for x in raw['rolls']):
            raise InvalidDocument('Invalid dice rolls')
    elif kind == ':List':
        if not isinstance(raw['items'], list):
            raise InvalidDocument('Invalid list transport')
        result['items'] = [value(x) for x in raw['items']]
    elif kind == ':Map':
        if not isinstance(raw['entries'], list):
            raise InvalidDocument('Invalid map transport')
        entries = {}
        handles = []
        for item in raw['entries']:
            closed(item, {'key', 'handle', 'value'}, 'map entry')
            if 'handle' in item:
                # A handle key, in its text form; expectations write handle keys in handle order after the Text keys.
                if 'key' in item:
                    raise InvalidDocument('A map entry has a key or a handle')
                key = value({'type': ':Handle', 'value': item['handle']})['value']
                handles.append({'handle': key, 'value': value(item.get('value'))})
                continue
            key = item.get('key')
            if not isinstance(key, str):
                raise InvalidDocument('Invalid map key')
            entries[key] = value(item.get('value'))
        result['entries'] = [{'key': key, 'value': entries[key]} for key in sorted(entries)] + handles
    return result


def message(raw):
    closed(raw, {'name', 'args', 'tags'}, 'message')
    if not isinstance(raw.get('name'), str) or not raw['name']:
        raise InvalidDocument('Missing message name')
    args, tags = raw.get('args', []), raw.get('tags', [])
    if not isinstance(args, list) or not isinstance(tags, list) or any(not isinstance(x, str) for x in tags):
        raise InvalidDocument('Invalid message arguments/tags')
    result = []
    for arg in args:
        closed(arg, {'name', 'value'}, 'argument')
        if not isinstance(arg.get('name'), str):
            raise InvalidDocument('Invalid argument name')
        result.append({'name': arg['name'], 'value': value(arg.get('value'))})
    return {'name': raw['name'], 'tags': tags, 'args': result}


def limit(raw, expectation=False):
    if expectation and isinstance(raw, dict) and set(raw) == {'any'} and raw['any'] is True:
        return raw
    closed(raw, {'name', 'limit'}, 'runtime limit')
    if not raw or (not expectation and set(raw) != {'name', 'limit'}):
        raise InvalidDocument('Incomplete runtime limit')
    if 'name' in raw and (not isinstance(raw['name'], str) or not raw['name']):
        raise InvalidDocument('Invalid runtime limit name')
    if 'limit' in raw and (type(raw['limit']) is not int or not -(2**31) <= raw['limit'] < 2**31):
        raise InvalidDocument('Invalid runtime limit value')
    return raw


def host_count(case):
    count = case.metadata.get('hostCount', 1)
    if type(count) is not int or not 1 <= count <= 256:
        raise InvalidDocument('hostCount must be between 1 and 256')
    return count


def rejection(raw, expectation=False):
    """Why Receive rejected a step's input before enqueuing it: a wire code and the argument path."""
    closed(raw, {'phase', 'code', 'path'}, 'input rejection')
    if raw.get('phase') != 'wire' or not isinstance(raw.get('code'), str) or not raw['code'].startswith('wire.'):
        raise InvalidDocument('An input rejection has the wire phase and a wire code')
    if ('path' in raw or not expectation) and not isinstance(raw.get('path'), str):
        raise InvalidDocument('An input rejection path is text')
    return raw


def route(raw):
    """The ordered route a step receives its input on (specs/HostRuntime.md#resolved-arguments)."""
    closed(raw, {'source', 'route', 'latest'}, 'step route')
    if raw.keys() != {'source', 'route', 'latest'}:
        raise InvalidDocument('A step route has source, route and latest')
    if type(raw['source']) is not int or not -2**53 < raw['source'] < 2**53 or type(raw['route']) is not int or not -2**31 <= raw['route'] < 2**31:
        raise InvalidDocument('Invalid step route')
    if type(raw['latest']) is not bool:
        raise InvalidDocument('Invalid step route')
    return raw


def frame_opcodes(raw):
    """The opcodes each frame of a step reports, in frame order."""
    if not isinstance(raw, list) or any(type(item) is not int or item < 0 for item in raw):
        raise InvalidDocument('Frame opcodes are a list of counts')
    return raw


def phase_expectation(case, exp, initialization=False):
    allowed = {'local', 'outbound', 'runtimeLimits', 'diagnostics', 'hostReady', 'programStarts', 'idleDurationMicroseconds', 'pendingTimers', 'trace',
               *change_checks.FIELDS}
    allowed |= {'pump'} if initialization else {'input', 'accepted', 'paused', 'waiting', 'rejection', 'frameOpcodes'}
    closed(exp, allowed, 'supported runtime expectation')
    if 'rejection' in exp:
        rejection(exp['rejection'], expectation=True)
        if exp.get('accepted', True):
            raise InvalidDocument('A rejected input is not accepted')
    lifecycle_checks.validate(case, exp)
    change_checks.validate(exp, value)
    if 'trace' in exp:
        trace_checks.normalize(exp['trace'], message, limit, expectation=True)
    diagnostics = exp.get('diagnostics', [])
    if not isinstance(diagnostics, list):
        raise InvalidDocument('Expected diagnostic sequence')
    for item in diagnostics:
        diagnostic(item, expectation=True, phases=('runtime',))
    input_value = exp.get('input', {})
    closed(input_value, {'args', 'tags', 'route'}, 'step input')
    if 'route' in input_value:
        route(input_value['route'])
    for key in ('accepted', 'paused', 'waiting'):
        if key in exp and type(exp[key]) is not bool:
            raise InvalidDocument('Expected Boolean step constraint')
    if 'frameOpcodes' in exp:
        frame_opcodes(exp['frameOpcodes'])
    for key in ('local', 'outbound'):
        if not isinstance(exp.get(key, []), list):
            raise InvalidDocument('Expected message sequence')
        for item in exp.get(key, []):
            message(item)
    constraints = exp.get('runtimeLimits', {})
    closed(constraints, {'include', 'exclude'}, 'limit constraints')
    for items in constraints.values():
        if not isinstance(items, list):
            raise InvalidDocument('Expected limit sequence')
        for item in items:
            limit(item, expectation=True)

    return input_value


def prepare(case):
    numeric.options(case)
    publish_sink = case.metadata.get('publishSink', 'accept')
    if publish_sink not in ('accept', 'absent', 'reject', 'throw'):
        raise InvalidDocument('Unknown publish sink mode')
    initialization = case.expected.get('initialization', {})
    phase_expectation(case, initialization, initialization=True)
    initialization_pump = initialization.get('pump', 'completion')
    if initialization_pump not in ('start', 'completion'):
        raise InvalidDocument('Invalid initialization pump')
    limits = case.metadata.get('runtimeLimits', {})
    closed(limits, LIMITS, 'supported runtime limits')
    for name, number in limits.items():
        if type(number) is not int or not (0 if name == 'maxCompensationImages' else 1) <= number < 2**31:
            raise InvalidDocument('Invalid runtime limit')
    if limits.get('maxRandomScopeDepth', 0) > 65535:
        raise InvalidDocument('Random scope depth exceeds portable bound')
    expected = case.expected.get('steps', {})
    if set(expected) - {s['step'] for s in case.steps}:
        raise InvalidDocument('Unknown runtime step')
    steps = []
    for step in case.steps:
        if step['pump'] not in ('completion', 'enqueue', 'frame', 'frames'):
            raise InvalidDocument('Unknown pump mode')
        try:
            budget = int(step['budget']) if step['pump'] in ('frame', 'frames') else None
        except (ValueError, TypeError, KeyError) as error:
            raise InvalidDocument('Invalid frame budget') from error
        if budget is not None and not 0 < budget < 2**31:
            raise InvalidDocument('Invalid frame budget')
        exp = expected.get(step['step'], {})
        input_value = phase_expectation(case, exp)
        if 'frameOpcodes' in exp and budget is None:
            raise InvalidDocument('Only a step that pumps frames reports frame opcodes')
        sent = {key: item for key, item in input_value.items() if key != 'route'}
        steps.append({'id': step['step'], 'input': message({'name': step['receive'], **sent}),
                      'pump': step['pump'], 'budget': budget, 'route': input_value.get('route')})
    native = native_handlers.prepare(case.metadata, message)
    lifecycle = host_actions.prepare(case, native)
    return {**lifecycle, 'publishSink': publish_sink, 'initializationPump': initialization_pump, 'limits': limits, 'steps': steps, 'random': random_config.prepare(case.metadata), 'hostCount': host_count(case),
            'nativeHandlers': native}


def compare(case, actual):
    closed(actual, {'hosts'}, 'runtime observations')
    hosts = actual.get('hosts')
    if not isinstance(hosts, list) or len(hosts) != host_count(case):
        raise InvalidDocument('Missing or extra host observations')
    differences = []
    for index, host in enumerate(hosts):
        for difference in compare_host(case, host):
            differences.append({**difference, 'path': '/hosts/' + str(index) + difference['path']})
    return differences


def compare_host(case, actual):
    closed(actual, {'initialization', 'steps', 'resolvedRefs'}, 'runtime observations')
    steps = actual.get('steps')
    if not isinstance(steps, dict) or set(steps) != {s['step'] for s in case.steps}:
        raise InvalidDocument('Missing or extra runtime steps')
    differences = []
    comparison = numeric.options(case)

    def check(path, expected, observed):
        if not numeric.equal(expected, observed, comparison):
            differences.append({'path': path, 'expected': expected, 'actual': observed})

    def channels(path, exp, obs, initialization=False, step=None):
        fields = {'local', 'outbound', 'diagnostics', 'runtimeLimits'} if initialization else {
            'local', 'outbound', 'diagnostics', 'runtimeLimits', 'accepted', 'paused', 'waiting', 'rejection', 'frameOpcodes'}
        fields.update({'trace', 'actions', 'hostReady', 'programStarts', 'idleDurationMicroseconds', 'pendingTimers', *change_checks.FIELDS})
        closed(obs, fields, 'runtime phase')
        if set(obs) != fields:
            raise InvalidDocument('Incomplete runtime observations')
        for key in fields - {'local', 'outbound', 'diagnostics', 'runtimeLimits', 'actions', 'programStarts', 'idleDurationMicroseconds', 'pendingTimers', 'trace', 'rejection', 'frameOpcodes',
                             *change_checks.FIELDS}:
            if type(obs[key]) is not bool:
                raise InvalidDocument('Invalid runtime state')
        observed_trace = trace_checks.normalize(obs['trace'], message, limit)
        if 'trace' in exp:
            trace_checks.compare(trace_checks.normalize(exp['trace'], message, limit, expectation=True), observed_trace,
                                 lambda suffix, expected, actual: check(path + suffix, expected, actual))
        lifecycle_checks.compare(case, exp, obs, lambda suffix, expected, actual: check(path + suffix, expected, actual))
        host_actions.compare(case, obs['actions'], step, lambda suffix, expected, actual: check(path + suffix, expected, actual))
        change_checks.compare(exp, obs, value, lambda suffix, expected, actual: check(path + suffix, expected, actual))
        for key in ('local', 'outbound'):
            if not isinstance(obs[key], list):
                raise InvalidDocument('Invalid observed channel')
            check(path + '/' + key, [message(m) for m in exp.get(key, [])], [message(m) for m in obs[key]])
        if not isinstance(obs['diagnostics'], list):
            raise InvalidDocument('Invalid runtime diagnostics')
        for item in obs['diagnostics']:
            diagnostic(item, phases=('runtime',))
        expected_diagnostics = exp.get('diagnostics', [])
        check(path + '/diagnostics/count', len(expected_diagnostics), len(obs['diagnostics']))
        for index, (expected, observed) in enumerate(zip(expected_diagnostics, obs['diagnostics'])):
            for key, val in expected.items():
                check(path + '/diagnostics/' + str(index) + '/' + key, val, observed.get(key))
        if not isinstance(obs['runtimeLimits'], list):
            raise InvalidDocument('Invalid runtime limit observations')
        limits = [limit(x) for x in obs['runtimeLimits']]
        constraints = exp.get('runtimeLimits', {})
        cursor = 0
        for item in constraints.get('include', []):
            match = next((i for i in range(cursor, len(limits)) if (item.get('any') is True or all(exact(limits[i].get(k), v) for k, v in item.items()))), None)
            check(path + '/runtimeLimits/include', True, match is not None)
            if match is not None:
                cursor = match + 1
        for item in constraints.get('exclude', []):
            check(path + '/runtimeLimits/exclude', False, any((item.get('any') is True or all(exact(x.get(k), v) for k, v in item.items())) for x in limits))
        if not initialization:
            check(path + '/accepted', exp.get('accepted', True), obs['accepted'])
            observed_rejection = None if obs['rejection'] is None else rejection(obs['rejection'])
            expected_rejection = exp.get('rejection')
            if expected_rejection is None or observed_rejection is None:
                check(path + '/rejection', expected_rejection, observed_rejection)
            else:
                for key, item in expected_rejection.items():
                    check(path + '/rejection/' + key, item, observed_rejection.get(key))
            frame_opcodes(obs['frameOpcodes'])
            for key in ('paused', 'waiting', 'frameOpcodes'):
                if key in exp:
                    check(path + '/' + key, exp[key], obs[key])

    channels('/initialization', case.expected.get('initialization', {}), actual.get('initialization'), True)
    for step in case.steps:
        key = step['step']
        channels('/steps/' + key, case.expected.get('steps', {}).get(key, {}), steps[key], step=key)
    return differences
