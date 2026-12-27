# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Binary64 transport and bit/ULP comparisons, independent of GES implementations."""
import math
import re
import struct
from core.corpus import InvalidDocument, closed
from checks.compiler_checks import exact

FLOAT_TYPES = {':Number.binary64', ':Quantity.binary64', ':Percentage'}
# Each unit is written by its symbol, ASCII spelling, portable name or `:name`; all normalize to `:name`.
UNIT_SPELLINGS = {
    'degree': ('°', 'deg'), 'meter': ('m',), 'second': ('s',), 'meterPerSecond': ('m/s',),
    'meterPerSecondSquared': ('m/s²', 'm/s^2'), 'kilogram': ('kg',), 'newton': ('N',), 'joule': ('J',),
    'watt': ('W',), 'volt': ('V',), 'ampere': ('A',), 'hertz': ('Hz',), 'squareMeter': ('m²', 'm^2'),
    'cubicMeter': ('m³', 'm^3'), 'wattPerSquareMeter': ('W/m²', 'W/m^2'), 'kelvin': ('K',),
    'degreePerSecond': ('°/s', 'deg/s'), 'decibel': ('dB',),
    'wattPerKelvin': ('W/K',), 'joulePerKelvin': ('J/K',),
    'pascal': ('Pa',), 'kilogramPerCubicMeter': ('kg/m³', 'kg/m^3'), 'joulePerKilogram': ('J/kg',),
    'joulePerKilogramKelvin': ('J/(kg·K)', 'J/(kg*K)'), 'newtonMeter': ('N·m', 'N*m', 'Nm'),
    'kilogramSquareMeter': ('kg·m²', 'kg*m²', 'kg·m^2', 'kg*m^2'), 'degreePerSecondSquared': ('°/s²', '°/s^2', 'deg/s²', 'deg/s^2'),
    'kilogramPerSecond': ('kg/s',), 'ohm': ('Ω', '\u2126', 'ohm'), 'coulomb': ('C',),
    'byte': ('B',),
    'bytePerSecond': ('B/s',),
    'displayPoint': ('dp',),
    'em': ('em',),
    'newtonSecond': ('N·s', 'N*s', 'Ns',),
    'newtonPerMeter': ('N/m',),
    'newtonSecondPerMeter': ('N·s/m', 'N*s/m', 'Ns/m',),
    'cubicMeterPerSecond': ('m³/s', 'm^3/s',),
    'kilogramPerSquareMeter': ('kg/m²', 'kg/m^2',),
    'decibelPerMeter': ('dB/m',),
    'farad': ('F',),
    'lux': ('lx',),
    'lumen': ('lm',),
    'tesla': ('T',),
    'wattPerMeterKelvin': ('W/(m·K)', 'W/(m*K)',),
    'joulePerSquareMeter': ('J/m²', 'J/m^2',),
    'henry': ('H',),
    'sievert': ('Sv',),
    'character': ('ch',),
    'meterPerWatt': ('m/W',),
}
UNITS = {spelling: ':' + name for name, spellings in UNIT_SPELLINGS.items() for spelling in (name, ':' + name, *spellings)}


def number(text):
    if not isinstance(text, str):
        raise InvalidDocument('Binary64 transport requires a string')
    if text in ('NaN', 'Infinity', '-Infinity'):
        return float(text)
    if not re.fullmatch(r'[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?', text):
        raise InvalidDocument('Invalid Binary64 text')
    result = float(text)
    if not math.isfinite(result):
        raise InvalidDocument('Binary64 decimal overflow; use explicit Infinity')
    return result


def options(case):
    comparison = case.metadata.get('comparison', {})
    closed(comparison, {'binary64'}, 'comparison')
    config = comparison.get('binary64', {'mode': 'exact'})
    closed(config, {'mode', 'maxUlps'}, 'binary64 comparison')
    mode = config.get('mode')
    if mode == 'exact':
        if set(config) != {'mode'}:
            raise InvalidDocument('Exact comparison cannot specify maxUlps')
    elif mode == 'ulp':
        count = config.get('maxUlps')
        if type(count) is not int or not 0 <= count < 2**64:
            raise InvalidDocument('Invalid ULP tolerance')
    else:
        raise InvalidDocument('Invalid Binary64 comparison mode')
    return config


def bits(value):
    return struct.unpack('>Q', struct.pack('>d', value))[0]


def ordered(value):
    word = bits(value)
    return (~word & (2**64 - 1)) if word >> 63 else word | (1 << 63)


def floating_equal(left, right, config):
    if math.isnan(left) or math.isnan(right):
        return math.isnan(left) and math.isnan(right)
    if config['mode'] == 'exact':
        return bits(left) == bits(right)
    if left == right:
        return True
    if math.isinf(left) or math.isinf(right):
        return False
    return abs(ordered(left) - ordered(right)) <= config['maxUlps']


def is_nothing(seen):
    """Whether an observed value is Nothing; an expected plain Nothing leaves the reason of a failure open, as `=` does."""
    return isinstance(seen, dict) and seen.get('type') in (':Nothing', ':Failure')


def equal(left, right, config):
    if isinstance(left, dict):
        kind = left.get('type')
        if left == {'type': ':Nothing'}:
            return is_nothing(right)
        fields = (('value',) if kind in FLOAT_TYPES else ('x', 'y', 'z') if kind in (':Vector', ':Point') else ('from', 'to', 'step') if kind == ':Range.binary64'
                  else ('radius',) if kind == ':Disc' and 'entries' not in left else ())
        if fields:
            numbers = [number(left[field]) for field in fields]
            # The shared corpus uses NaN as the expected spelling of invalid mathematics.
            if any(math.isnan(x) for x in numbers):
                return is_nothing(right)
            if not isinstance(right, dict) or left.keys() != right.keys():
                return False
            return (all(equal(v, right[k], config) for k, v in left.items() if k not in fields)
                    and all(floating_equal(x, number(right[field]), config) for field, x in zip(fields, numbers)))
    if isinstance(left, dict):
        return isinstance(right, dict) and left.keys() == right.keys() and all(equal(v, right[k], config) for k, v in left.items())
    if isinstance(left, list):
        return isinstance(right, list) and len(left) == len(right) and all(equal(a, b, config) for a, b in zip(left, right))
    return exact(left, right)


def canonical_text(value):
    """Finite metric/Conformance number spelling, independent of product text formatting."""
    value = float(value)
    if not math.isfinite(value):
        raise InvalidDocument('Non-finite metric')
    if value == 0:
        return '0'
    mantissa, separator, exponent = repr(value).partition('e')
    if mantissa.endswith('.0'):
        mantissa = mantissa[:-2]
    return mantissa + ('e' + str(int(exponent)) if separator else '')


def validate_authored(node):
    """Validate canonical numeric payloads, leaving Text and opaque JSON untouched."""
    if isinstance(node, list):
        for item in node:
            validate_authored(item)
    elif isinstance(node, dict):
        kind = node.get('type')
        fields = (('value',) if kind in FLOAT_TYPES | {':Number.int64', ':Quantity.int64'} else
                  ('x', 'y', 'z') if kind in (':Vector', ':Point') else
                  ('from', 'to', 'step') if kind in (':Range.int64', ':Range.binary64') else
                  ('radius',) if kind == ':Disc' and 'entries' not in node else ())
        for field in fields:
            text = node.get(field)
            if not isinstance(text, str):
                raise InvalidDocument('Numeric payload must be canonical text')
            if kind in (':Number.int64', ':Quantity.int64', ':Range.int64'):
                valid = re.fullmatch(r'0|-?[1-9][0-9]*', text) and -(2**63) <= int(text) < 2**63
            else:
                valid = text in ('NaN', 'Infinity', '-Infinity') or canonical_text(number(text)) == text
            if not valid:
                raise InvalidDocument('Noncanonical authored numeric payload')
        for item in node.values():
            validate_authored(item)
