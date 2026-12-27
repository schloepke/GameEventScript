# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import copy
import unittest

from core.corpus import InvalidDocument
from checks.numeric_checks import equal
from checks.runtime_checks import value


class ComposedValueTests(unittest.TestCase):
    def test_spatial_kind_units_and_tolerance(self):
        vector = {'type': ':Vector', 'x': '1', 'y': '2', 'z': '3', 'unit': ':meter'}
        ulp = {'mode': 'ulp', 'maxUlps': 1}
        self.assertEqual(value(vector), value({**vector, 'unit': 'm'}))
        self.assertTrue(equal(vector, {**vector, 'x': '1.0000000000000002'}, ulp))
        for replacement in [{'type': ':Point'}, {'unit': ':second'}, {'x': '4'}, {'y': '3', 'z': '2'}]:
            self.assertFalse(equal(vector, {**vector, **replacement}, ulp))
        self.assertTrue(equal({**vector, 'y': 'NaN'}, {'type': ':Nothing'}, ulp))

    def test_range_storage_and_components_remain_exact(self):
        integer = {'type': ':Range.int64', 'from': '9007199254740993', 'to': '9007199254740995', 'step': '1'}
        self.assertEqual(integer, value(integer))
        loose = {'mode': 'ulp', 'maxUlps': 4096}
        self.assertFalse(equal(integer, {**integer, 'from': '9007199254740992'}, loose))
        self.assertFalse(equal(integer, {**integer, 'type': ':Range.binary64'}, loose))
        floating = {'type': ':Range.binary64', 'from': '1.5', 'to': '3.5', 'step': '0.5'}
        self.assertTrue(equal(floating, {**floating, 'from': '1.5000000000000002'}, loose))
        self.assertFalse(equal(floating, {**floating, 'step': '-0.5'}, loose))
        self.assertTrue(equal({**floating, 'step': 'NaN'}, {'type': ':Nothing'}, loose))

    def test_records_last_entry_wins_and_unicode_keys(self):
        one, two = {'type': ':Number.int64', 'value': '1'}, {'type': ':Number.int64', 'value': '2'}
        raw = {'type': ':Box', 'entries': [{'key': 'é', 'value': one}, {'key': 'a', 'value': one},
                                         {'key': 'e\u0301', 'value': one}, {'key': 'a', 'value': two}]}
        normalized = value(raw)
        self.assertEqual(['a', 'e\u0301', 'é'], [entry['key'] for entry in normalized['entries']])
        self.assertEqual(two, normalized['entries'][0]['value'])
        exact = {'mode': 'exact'}
        self.assertFalse(equal(normalized, {**normalized, 'type': ':OtherBox'}, exact))
        self.assertFalse(equal(normalized, {**normalized, 'type': ':Map'}, exact))

    def test_nested_messages_preserve_signature_order_and_tags(self):
        record = {'type': ':Box', 'entries': [{'key': 'v', 'value': {'type': ':Number.int64', 'value': '1'}}]}
        raw = {'type': ':Message', 'message': {'name': 'Send', 'tags': ['one'], 'args': [
            {'name': 'a', 'value': record}, {'name': 'b', 'value': {'type': ':List', 'items': [record]}}]}}
        expected = value(raw)
        for mutate in [lambda m: m['args'].reverse(), lambda m: m.update(tags=['two']), lambda m: m.update(name='Other')]:
            observed = copy.deepcopy(expected)
            mutate(observed['message'])
            self.assertFalse(equal(expected, observed, {'mode': 'exact'}))

    def test_geometry_shapes_hold_unitless_points_and_one_unit(self):
        point = {'type': ':Point', 'x': '1', 'y': '2', 'z': '0'}
        box = {'type': ':Box', 'lower': point, 'upper': {**point, 'x': '3'}, 'unit': ':meter'}
        self.assertEqual(value(box), value({**box, 'unit': 'm'}))
        ulp = {'mode': 'ulp', 'maxUlps': 1}
        self.assertTrue(equal(value(box), value({**box, 'upper': {**point, 'x': '3.0000000000000004'}}), ulp))
        self.assertFalse(equal(value(box), value({**box, 'unit': ':second'}), ulp))
        poly = {'type': ':Poly', 'points': [point, point]}
        self.assertEqual(poly, value(poly))
        self.assertFalse(equal(value(poly), value({**poly, 'points': [point]}), ulp))
        disc = {'type': ':Disc', 'center': point, 'radius': '2', 'unit': ':meter'}
        self.assertEqual(value(disc), value({**disc, 'unit': 'm'}))
        self.assertTrue(equal(value(disc), value({**disc, 'radius': '2.0000000000000004'}), ulp))
        self.assertFalse(equal(value(disc), value({**disc, 'radius': '3'}), ulp))
        self.assertFalse(equal(value(disc), value({**disc, 'center': {**point, 'x': '3'}}), ulp))
        for raw in [{**box, 'lower': {**point, 'unit': ':meter'}}, {**box, 'lower': {**point, 'type': ':Vector'}},
                    {'type': ':Box', 'lower': point}, {**poly, 'points': point}, {**poly, 'extra': True},
                    {'type': ':Disc', 'center': point}, {**disc, 'radius': 2}, {**disc, 'center': {**point, 'unit': ':meter'}}]:
            with self.assertRaises(InvalidDocument):
                value(raw)

    def test_failures_keep_their_reason_and_only_a_plain_nothing_leaves_it_open(self):
        details = {'type': ':Map', 'entries': [{'key': 'cell', 'value': {'type': ':Number.int64', 'value': '3'}}]}
        failure = {'type': ':Failure', 'tag': 'blocked', 'details': details}
        exact = {'mode': 'exact'}
        self.assertEqual(failure, value(failure))
        self.assertTrue(equal(value(failure), value(failure), exact))
        self.assertTrue(equal({'type': ':Nothing'}, value(failure), exact))
        for other in [{'type': ':Nothing'}, {'type': ':Failure', 'tag': 'blocked'}, {**failure, 'tag': 'gone'}]:
            self.assertFalse(equal(value(failure), value(other), exact))
        for raw in [{'type': ':Failure'}, {'type': ':Failure', 'tag': '#blocked'}, {'type': ':Failure', 'tag': 'a', 'details': {'type': ':Nothing'}},
                    {'type': ':Failure', 'tag': 'a', 'details': {'type': ':List', 'items': []}}, {**failure, 'reason': 'x'}]:
            with self.assertRaises(InvalidDocument):
                value(raw)

    def test_invalid_composite_fields_rejected(self):
        for raw in [{'type': ':Vector', 'x': '1', 'y': '2'},
                    {'type': ':Point', 'x': '1', 'y': '2', 'z': '3', 'unit': 'lb'},
                    {'type': ':Range.int64', 'from': '1.5', 'to': '2', 'step': '1'},
                    {'type': ':Range.binary64', 'from': '1', 'to': '2', 'step': 1},
                    {'type': ':Box', 'entries': [], 'extra': True},
                    {'type': ':Message', 'message': {'name': 'Send', 'args': [{}]}}]:
            with self.assertRaises(InvalidDocument):
                value(raw)


if __name__ == '__main__':
    unittest.main()
