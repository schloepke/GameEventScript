# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import copy
import unittest
from pathlib import Path
from core.corpus import InvalidDocument, read_corpus
from checks.schema_api_checks import SCHEMA_CODE, DOCUMENT_CODE, compare, positioned, prepare


class SchemaApiExternalInputTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cases = read_corpus(sorted((Path(__file__).resolve().parents[3] / 'conformance/suites').rglob('*.md')))
        cls.cases = {c.id.rsplit('/', 1)[-1]: c for c in cases if c.kind == 'schemaApi'}

    def case(self, name, **changes):
        case = copy.deepcopy(self.cases[name])
        case.metadata['schemaApi'].update(changes)
        return case

    def test_the_corpus_inputs_reach_the_adapter(self):
        request = prepare(self.cases['external-value-getter-failure'])
        self.assertTrue(request['encodeExternal'])
        self.assertEqual('a', request['failingField'])
        self.assertEqual(['pos'], prepare(self.cases['external-value-nested'])['externalFields'])
        self.assertTrue(prepare(self.cases['external-baseline-delta'])['baselineExternal'])

    def test_a_schema_error_may_name_its_source_and_the_other_declaration(self):
        other = {'source': 'schema0.gess', 'line': 1, 'column': 1}
        positioned({'code': 'schema.duplicateName', 'source': 'schema1.gess', 'other': other}, SCHEMA_CODE, located=True)
        for wrong in [{'source': 'schema0.gess'}, {**other, 'path': 'x'}, {**other, 'line': -1}, {**other, 'source': ''}]:
            with self.assertRaises(InvalidDocument):
                positioned({'code': 'schema.duplicateName', 'other': wrong}, SCHEMA_CODE, located=True)
        with self.assertRaises(InvalidDocument):
            positioned({'code': 'document.syntax', 'source': 'a.gesd'}, DOCUMENT_CODE)
        case = self.cases['error-shared-constant-twice']
        error = case.expected['schema']['error']
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {'error': {**error, 'message': 'extra'}}})[0])
        moved = {**error, 'other': {**error['other'], 'line': 2}}
        self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'error': moved}})[0])
        self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'error': {k: v for k, v in error.items() if k != 'other'}}})[0])

    def test_only_records_can_be_external(self):
        number = {'type': ':Number.int64', 'value': '7'}
        bare_map = {'type': ':Map', 'entries': []}
        for encode in (number, bare_map, {'type': ':List', 'items': []}, 'text', None):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('external-value', encode=encode))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('external-value', encodeExternal=False))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('external-baseline-delta', baseline=number))

    def test_malformed_entries_are_document_errors(self):
        for entries in (['x'], [{'value': 1}], [{'key': [], 'value': 1}], [{'key': 'a'}], 'x'):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('external-value', encode={'type': ':Hit', 'entries': entries}))
            with self.assertRaises(InvalidDocument):
                prepare(self.case('external-value-getter-failure', encode={'type': ':Hit', 'entries': entries}))

    def test_a_failing_code_is_a_deliberate_fault_on_a_failing_field(self):
        self.assertEqual('probe.fault', prepare(self.cases['external-value-getter-fault'])['failingCode'])
        for code in (1, '', ' ', 'runtime.fault'):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('external-value-getter-fault', failingCode=code))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('external-value', failingCode='probe.fault'))

    def test_a_failing_baseline_field_belongs_to_an_external_baseline(self):
        request = prepare(self.cases['external-baseline-getter-failure'])
        self.assertEqual('x', request['baselineFailingField'])
        with self.assertRaises(InvalidDocument):
            prepare(self.case('external-baseline-getter-failure', baselineFailingField='missing'))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('external-value-delta', baselineFailingField='x'))
        case = self.case('external-baseline-delta')
        case.expected['schema']['decoded'] = {'failure': 'runtime.externalFieldAccessFailed'}
        with self.assertRaises(InvalidDocument):
            prepare(case)
        case = self.cases['external-baseline-getter-failure']
        failure = {'failure': 'runtime.externalFieldAccessFailed'}
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {'encoded': failure, 'decoded': failure}})[0])
        self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'encoded': failure, 'decoded': {'failure': 'runtime.other'}}})[0])
        self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'encoded': failure, 'decoded': {'value': {'type': ':Nothing'}, 'byteCount': 2}}})[0])

    def test_a_buffer_size_belongs_to_a_full_encoding(self):
        self.assertEqual(4, prepare(self.case('external-value', encodeBuffer=4))['encodeBuffer'])
        with self.assertRaises(InvalidDocument):
            prepare(self.case('external-value-delta', encodeBuffer=4))

    def test_external_fields_name_record_fields(self):
        for names in ([], ['missing'], 'pos', [1]):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('external-value-nested', externalFields=names))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('external-value', externalFields=['a']))

    def test_a_failing_field_belongs_to_an_external_encoding(self):
        with self.assertRaises(InvalidDocument):
            prepare(self.case('external-value-getter-failure', failingField='missing'))
        case = self.case('record-next-to-external', failingField='a')
        with self.assertRaises(InvalidDocument):
            prepare(case)
        case = self.case('external-value')
        case.expected['schema']['encoded'] = {'failure': 'runtime.externalFieldAccessFailed'}
        with self.assertRaises(InvalidDocument):
            prepare(case)

    def test_a_failure_is_compared_by_its_code(self):
        case = self.cases['external-value-getter-failure']
        seen = lambda encoded: {'status': 'ok', 'schema': {'encoded': encoded}}
        self.assertEqual('passed', compare(case, seen({'failure': 'runtime.externalFieldAccessFailed'}))[0])
        self.assertEqual('failed', compare(case, seen({'failure': 'runtime.other'}))[0])
        self.assertEqual('failed', compare(case, seen({'bytes': '07'}))[0])

    def store_case(self, name, change=None, expected=None):
        case = copy.deepcopy(self.cases[name])
        if change:
            change(case.metadata['schemaApi']['store'])
        if expected is not None:
            case.expected['schema']['store'] = expected
        return case

    def test_store_sources_reach_the_adapter_with_versions(self):
        request = prepare(self.cases['store-handle-roots'])['store']
        self.assertEqual(3, request['latest'])
        self.assertEqual([{'handle': '@Repository:content~7', 'path': 'units.gesd'}, {'handle': '@Repository:mod', 'path': 'mod.gesd'}],
                         request['stores'][0]['sources'])
        self.assertIsNone(request['stores'][0]['roots'])
        self.assertIsNone(request['files'][0]['version'])
        self.assertEqual(4, prepare(self.cases['store-handle-version-mismatch'])['store']['files'][0]['version'])
        named = prepare(self.cases['store-entries'])['store']
        self.assertIsNone(named['latest'])
        self.assertIsNone(named['stores'][0]['sources'])

    def test_malformed_handle_setups_are_document_errors(self):
        def both(store):
            store['stores'][0]['roots'] = []
        changes = [both, lambda c: c.update(refs={'#main': 7}), lambda c: c.update(latest=True),
                   lambda c: c['files'][0].update(version='4'), lambda c: c['stores'][0].update(sources=[{'handle': 'units.gesd', 'path': 'a'}]),
                   lambda c: c['stores'][0].update(sources=[{'handle': '@Repository:mod'}]),
                   lambda c: c['stores'][0].update(sources='@Repository:mod'), lambda c: c['stores'][0].pop('sources')]
        for change in changes:
            with self.assertRaises(InvalidDocument):
                prepare(self.store_case('store-handle-roots', change))
        for expected in ({'failure': 'store.importMissing'}, {'failure': 'runtime.handleVersionMismatch', 'entries': []},
                         {'sources': []}, {'errors': [{'code': 'store.importMissing', 'location': {'root': 'a', 'path': 'b'}}], 'sources': []}):
            with self.assertRaises(InvalidDocument):
                prepare(self.store_case('store-handle-roots', expected=expected))

    def test_sources_and_failures_are_compared(self):
        case = self.cases['store-handle-roots']
        wanted = dict(case.expected['schema']['store'])
        seen = lambda store: {'status': 'ok', 'schema': {'store': store}}
        self.assertEqual('passed', compare(case, seen(copy.deepcopy(wanted)))[0])
        self.assertEqual('failed', compare(case, seen({**copy.deepcopy(wanted), 'sources': ['@UnitFiles:content~7/units.gesd']}))[0])
        mismatch = self.cases['store-handle-version-mismatch']
        self.assertEqual('passed', compare(mismatch, seen({'failure': 'runtime.handleVersionMismatch'}))[0])
        self.assertEqual('failed', compare(mismatch, seen({'failure': 'runtime.handleResolveFailed'}))[0])
        self.assertEqual('failed', compare(mismatch, seen({'entries': []}))[0])

    def test_printed_stores_are_requested_and_compared(self):
        printed = prepare(self.cases['store-print'])['store']
        self.assertTrue(printed['print'])
        self.assertIsNone(printed['create'])
        created = prepare(self.cases['store-print-created'])['store']
        self.assertFalse(created['print'])
        self.assertEqual(['Target', 'Hull', 'Unit'], [store['type'] for store in created['create']])
        self.assertEqual({'handle': '@Target:10', 'state': created['create'][0]['entries'][0]['state']}, created['create'][0]['entries'][0])
        self.assertFalse(prepare(self.cases['store-entries'])['store']['print'])
        for change in (lambda c: c.update(print=False), lambda c: c.update(create=[]), lambda c: c.update(stores=[]),
                       lambda c: c.update(create=[{'type': 'unit', 'entries': []}])):
            with self.assertRaises(InvalidDocument):
                prepare(self.store_case('store-print', change))
        for change in (lambda c: c.update(create={}), lambda c: c['create'][0]['entries'][0].pop('state'),
                       lambda c: c['create'][0]['entries'][0].update(handle='Target:10'), lambda c: c['create'][0].update(extra=1)):
            with self.assertRaises(InvalidDocument):
                prepare(self.store_case('store-print-created', change))
        for name, expected in (('store-print', {'entries': []}), ('store-print', {'printFailure': 'invalidArgument'}),
                               ('store-print-created', {'printed': 1}), ('store-print-created', {'printed': '', 'printFailure': 'invalidArgument'}),
                               ('store-print-created', {'printFailure': 'other'}), ('store-entries', {'entries': [], 'printed': ''})):
            with self.assertRaises(InvalidDocument):
                prepare(self.store_case(name, expected=expected))
        seen = lambda store: {'status': 'ok', 'schema': {'store': store}}
        case = self.cases['store-print']
        text = case.expected['schema']['store']['printed']
        self.assertEqual('passed', compare(case, seen({'entries': [], 'printed': text}))[0])
        self.assertEqual('failed', compare(case, seen({'entries': [], 'printed': text + '\n'}))[0])
        invalid = self.cases['store-print-created-invalid']
        self.assertEqual('passed', compare(invalid, seen({'entries': [], 'printFailure': 'invalidArgument'}))[0])
        self.assertEqual('failed', compare(invalid, seen({'entries': [], 'printed': ''}))[0])

    def test_projection_indexes_are_requested_and_compared(self):
        case = self.cases['store-projection-index']
        self.assertEqual(['UnitDisplay', 'UnitLabel'], prepare(case)['store']['index'])
        self.assertEqual([], prepare(self.cases['store-entries'])['store']['index'])
        for index in ('UnitDisplay', [''], ['A', 'A'], [7]):
            with self.assertRaises(InvalidDocument):
                prepare(self.store_case('store-projection-index', lambda c: c.update(index=index)))
        wanted = copy.deepcopy(case.expected['schema']['store'])
        for expected in ({**wanted, 'indexes': {'UnitDisplay': wanted['indexes']['UnitDisplay']}},
                         {**wanted, 'indexes': {'UnitDisplay': 'x', 'UnitLabel': []}},
                         {'indexes': wanted['indexes'], 'failure': 'store.importMissing'}):
            with self.assertRaises(InvalidDocument):
                prepare(self.store_case('store-projection-index', expected=expected))
        seen = lambda store: {'status': 'ok', 'schema': {'store': store}}
        self.assertEqual('passed', compare(case, seen(copy.deepcopy(wanted)))[0])
        swapped = copy.deepcopy(wanted)
        swapped['indexes']['UnitLabel'] = list(reversed(swapped['indexes']['UnitLabel']))
        self.assertEqual('failed', compare(case, seen(swapped))[0])


if __name__ == '__main__':
    unittest.main()
