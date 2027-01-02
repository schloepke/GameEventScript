# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import copy
import re
import unittest
from pathlib import Path
from core.corpus import InvalidDocument, read_corpus
from checks.schema_api_checks import SCHEMA_CODE, DOCUMENT_CODE, change_base_case, client_missing, codec_case, compare, computed_case, ids_case, positioned, prepare
from core.runner import requests, verify


class SchemaApiExternalInputTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cases = read_corpus(sorted((Path(__file__).resolve().parents[3] / 'conformance/suites').rglob('*.md')))
        cls.cases = {c.id.rsplit('/', 1)[-1]: c for c in cases if c.kind == 'schemaApi'}

    def case(self, name, **changes):
        case = copy.deepcopy(self.cases[name])
        case.metadata['schemaApi'].update(changes)
        return case

    def refuses(self, case, expected):
        broken = copy.deepcopy(case)
        broken.expected['schema'] = expected
        with self.assertRaises(InvalidDocument):
            prepare(broken)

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

        def verdict(seen, errors):
            return compare(case, {'status': 'ok', 'schema': {'error': seen, 'errors': errors}})[0]

        self.assertEqual('passed', verdict({**error, 'message': 'extra'}, [error]))
        self.assertEqual('failed', verdict({**error, 'other': {**error['other'], 'line': 2}}, [error]))
        self.assertEqual('failed', verdict({k: v for k, v in error.items() if k != 'other'}, [error]))
        # `error` is the only error of the sources, so one that follows from it fails the case.
        for errors in ([error, error], [], None):
            self.assertEqual('failed', verdict(error, errors))

    def test_the_errors_of_a_document_are_one_complete_list(self):
        case = self.cases['check-parts']
        errors = [dict(item, phase=item.get('phase', 'document')) for item in case.expected['schema']['document']['errors']]
        first = {key: errors[0][key] for key in ('code', 'line', 'column')}

        def verdict(listed, error=first):
            return compare(case, {'status': 'ok', 'schema': {'document': {'error': error, 'errors': listed}}})[0]

        self.assertEqual('passed', verdict(errors))
        for listed in (errors[1:], errors[::-1], [*errors, errors[-1]]):
            self.assertEqual('failed', verdict(listed))
        self.assertEqual('failed', verdict(errors, dict(first, column=99)))
        self.refuses(case, {'document': {'ok': True, 'errors': errors}})
        self.refuses(case, {'document': {'errors': []}})

    def test_all_errors_are_compared_as_one_complete_list(self):
        case = self.cases['all-errors-files']
        errors = case.expected['schema']['errors']
        observed = {'error': {'code': 'ignored'}, 'errors': errors}
        self.assertEqual(('passed', []), compare(case, {'status': 'ok', 'schema': observed}))
        for wrong in (None, errors[:1], errors + errors[-1:], list(reversed(errors)), [{**errors[0], 'endColumn': 1}, *errors[1:]], [{**errors[0], 'other': {}}, *errors[1:]]):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {**observed, 'errors': wrong}})[0])
        self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'hash': '0'}})[0])
        first = errors[0]
        for broken in ([], {}, [{key: item for key, item in first.items() if key != 'endLine'}], [{**first, 'message': 'x'}], [{**first, 'endColumn': 0}],
                       [{**first, 'endColumn': first['column'] - 1}], [{**first, 'code': 'document.syntax'}]):
            self.refuses(case, {'errors': broken})
        self.refuses(case, {'errors': errors, 'hash': '0000000000000000'})

    def test_modules_are_compared(self):
        case = self.cases['module-every-kind']
        modules = case.expected['schema']['modules']
        self.assertTrue(prepare(case)['modules'])
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {'modules': modules}})[0])
        first = next(iter(modules['declarations']))
        for wrong in (None, {**modules, 'names': []}, {**modules, 'declarations': {}}, {**modules, 'declarations': {**modules['declarations'], first: ''}}):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'modules': wrong}})[0])
        # A flag without its result and a flag other than true are no valid case.
        for changes in ({'modules': 1}, {'modules': False}):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('module-every-kind', **changes))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('extension-format', modules=True))

    def test_import_sets_are_compared(self):
        case = next(case for case in self.cases.values() if case.expected['schema'].get('importSets'))
        sets = case.expected['schema']['importSets']
        self.assertTrue(prepare(case)['importSets'])
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {**case.expected['schema'], 'importSets': sets}})[0])
        for wrong in (None, [], [{**sets[0], 'open': ['engine.nowhere']}, *sets[1:]]):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {**case.expected['schema'], 'importSets': wrong}})[0])
        for flag in (1, False):
            with self.assertRaises(InvalidDocument):
                prepare(self.case(case.metadata['id'], importSets=flag))

    def test_errors_in_sets_of_imports_are_compared(self):
        case = self.cases['check-errors']
        issues = case.expected['schema']['importSetIssues']
        self.assertTrue(prepare(case)['checkImportSets'])
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {'importSetIssues': issues}})[0])
        for wrong in (None, [], issues[1:], [issues[1], issues[0], *issues[2:]], [{**issues[0], 'endColumn': 9}, *issues[1:]]):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'importSetIssues': wrong}})[0])
        self.assertEqual('failed', compare(self.cases['check-sound'], {'status': 'ok', 'schema': {'importSetIssues': issues[:1]}})[0])
        with self.assertRaises(InvalidDocument):
            prepare(self.case('check-errors', checkImportSets=1))
        for changed in (None, [{**issues[0], 'code': 'schema.syntax'}], [{'code': 'validate.unknownImport'}]):
            case = self.case('check-errors')
            case.expected['schema'] = {} if changed is None else {'importSetIssues': changed}
            with self.assertRaises(InvalidDocument):
                prepare(case)

    def test_extensions_and_formatted_texts_are_compared(self):
        case = self.cases['extension-model']
        listed = case.expected['schema']['extensions']
        self.assertTrue(prepare(case)['extensions'])
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {'extensions': listed}})[0])
        for wrong in (None, listed[:-1], [*listed, listed[0]], [listed[1], listed[0], *listed[2:]], [{**listed[0], 'name': 'other'}, *listed[1:]]):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'extensions': wrong}})[0])
        case = self.cases['extension-format']
        self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'formatted': ['']}})[0])
        # A flag without its result, a result without its flag, and a flag other than true are no valid case.
        for changes in ({'extensions': True}, {'format': 1}, {'format': False}):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('extension-format', **changes))

    def test_external_types_are_compared_and_need_their_capability(self):
        case = self.cases['external-model']
        listed = case.expected['schema']['externals']
        self.assertTrue(prepare(case)['externals'])
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {**case.expected['schema'], 'externals': listed}})[0])
        for wrong in (None, listed[:-1], [*listed, listed[0]], [{**listed[0], 'name': 'Other'}, *listed[1:]]):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {**case.expected['schema'], 'externals': wrong}})[0])
        # A flag without its result and a flag other than true are no valid case.
        for name, changes in (('extension-format', {'externals': True}), ('external-model', {'externals': 1}), ('external-model', {'externals': False})):
            with self.assertRaises(InvalidDocument):
                prepare(self.case(name, **changes))
        self.assertEqual(['external-declarations'], requests([case])['cases'][0]['requires']['optional'])
        undeclared = copy.deepcopy(case)
        del undeclared.metadata['requires']
        with self.assertRaises(InvalidDocument):
            requests([undeclared])

    def test_external_type_checks_are_compared(self):
        case = self.cases['external-check-different']
        issues = case.expected['schema']['externalIssues']
        checks = prepare(case)['checkExternalTypes']
        self.assertEqual({'registry', 'lists', 'unresolved', 'hidden', 'behind', 'types'}, set(checks[0]))
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {'externalIssues': issues}})[0])
        for wrong in (None, issues[:-1], [*issues, []], ['invalidArgument', *issues[1:]]):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'externalIssues': wrong}})[0])
        definition = {'name': 'Arc', 'fields': {'a': 'Text'}, 'constructors': [{'a': 'Text'}]}
        for wrong in ([], [{}], [{'registry': [{**definition, 'name': 'arc'}]}], [{'registry': [{**definition, 'fields': ['a']}]}], [{'registry': [{**definition, 'other': 1}]}],
                      [{'registry': [definition], 'lists': 1}], [{'registry': [definition], 'unresolved': ['Arc']}], [{'registry': [definition], 'hidden': 'Arc'}], [{'registry': [definition], 'types': [1]}]):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('external-check-different', checkExternalTypes=wrong))
        changed = copy.deepcopy(case)
        changed.expected['schema']['externalIssues'][0] = ['gone Arc']
        with self.assertRaises(InvalidDocument):
            prepare(changed)
        undeclared = copy.deepcopy(case)
        del undeclared.metadata['requires']
        with self.assertRaises(InvalidDocument):
            requests([undeclared])

    def test_registry_checks_are_compared_and_need_their_capability(self):
        case = self.cases['given-namespaces']
        issues = case.expected['schema']['extensionIssues']
        checks = prepare(case)['checkExtensions']
        self.assertEqual({'resolves', 'lists', 'behind', 'namespaces'}, set(checks[0]))
        self.assertEqual({'resolves': None, 'lists': None, 'behind': ['host'], 'namespaces': ['arena']}, prepare(self.cases['host-library'])['checkExtensions'][3])
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {'extensionIssues': issues}})[0])
        for wrong in (None, issues[:-1], [issues[0], issues[1][::-1], *issues[2:]], ['invalidArgument', *issues[1:]]):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'extensionIssues': wrong}})[0])
        for wrong in ([], [{'resolves': ['f()']}], [{'lists': []}], [{}], [{'resolves': [], 'behind': ['other']}], [{'resolves': [], 'namespaces': 'arena'}], [{'resolves': []}]):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('given-namespaces', checkExtensions=wrong))
        changed = copy.deepcopy(case)
        changed.expected['schema']['extensionIssues'][0] = ['gone arena.size()']
        with self.assertRaises(InvalidDocument):
            prepare(changed)
        self.assertEqual(['extension-check'], requests([case])['cases'][0]['requires']['optional'])
        undeclared = copy.deepcopy(case)
        del undeclared.metadata['requires']
        with self.assertRaises(InvalidDocument):
            requests([undeclared])

    def test_message_checks_are_compared_and_need_their_capability(self):
        case = self.cases['places']
        self.assertEqual({':Message'}, {message['type'] for message in prepare(case)['checkMessages']})
        # An observation always has the path, which an expectation leaves out where it is the place without its numbers.
        full = [[{'path': re.sub(r'\[[0-9]+\]', '[]', issue['place']), **issue} for issue in issues] for issues in case.expected['schema']['messageIssues']]
        self.assertEqual('entries[].level', full[1][0]['path'])
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {'messageIssues': full}})[0])
        first = full[1][0]
        for wrong in ({**first, 'code': 'wire.tooLong'}, {**first, 'place': 'entries[1].level'}, {**first, 'path': 'entries[2].level'}):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'messageIssues': [full[0], [wrong, *full[1][1:]], *full[2:]]}})[0])
        for wrong in (None, full[:-1], [full[0], full[1][::-1], *full[2:]], [[], [], [], []]):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'messageIssues': wrong}})[0])
        for wrong in ([], {}, [{'type': ':Number.int64', 'value': '1'}]):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('places', checkMessages=wrong))
        for wrong in ({'code': 'wire.tooLong'}, {'code': 'runtime.x', 'place': 'a'}, {'code': 'wire.tooLong', 'place': 'a', 'detail': 'at most 3'}):
            changed = copy.deepcopy(case)
            changed.expected['schema']['messageIssues'][0] = [wrong]
            with self.assertRaises(InvalidDocument):
                prepare(changed)
        self.assertEqual(['message-check'], requests([case])['cases'][0]['requires']['optional'])
        undeclared = copy.deepcopy(case)
        del undeclared.metadata['requires']
        with self.assertRaises(InvalidDocument):
            requests([undeclared])

    def test_ids_are_compared_one_by_one(self):
        source = 'schema :S as { n: :Number }\nhandle @P of :S with id :List(:Text max 3) max 2\n'
        case = self.case('handle-id-message')
        texts = {'type': ':List', 'items': [{'type': ':Text', 'value': 'a'}]}
        case.metadata['schemaApi'] = {'sources': [source], 'handle': 'P', 'ids': {'values': [texts, {'type': ':Number.int64', 'value': '1'}], 'texts': ['["a"]', '[ ]']}}
        case.expected['schema'] = {'ids': {'values': ['["a"]', None], 'texts': [texts, None]}}
        self.assertEqual(2, len(prepare(case)['ids']['values']))
        self.assertFalse(codec_case(case))

        def verdict(values, read):
            return compare(case, {'status': 'ok', 'schema': {'ids': {'values': values, 'texts': read}}})[0]

        self.assertEqual('passed', verdict(['["a"]', None], [texts, None]))
        for wrong in ((['["b"]', None], [texts, None]), (['["a"]', '[]'], [texts, None]), (['["a"]', None], [None, None]), (['["a"]', None], [texts, texts]), (['["a"]'], [texts, None])):
            with self.subTest(wrong=wrong):
                self.assertEqual('failed', verdict(*wrong))
        for change in ({'handle': None}, {'ids': {}}, {'ids': {'values': [1], 'other': []}}, {'ids': {'texts': [1]}}, {'ids': {'values': [1]}}):
            changed = copy.deepcopy(case)
            changed.metadata['schemaApi'].update(change)
            if change == {'handle': None}:
                del changed.metadata['schemaApi']['handle']
            with self.subTest(change=change), self.assertRaises(InvalidDocument):
                prepare(changed)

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

    def test_a_state_document_is_read_against_the_stores_and_compared_by_value(self):
        request = prepare(self.cases['store-state-document'])['store']
        self.assertEqual('Unit', request['state']['type'])
        self.assertIsNone(prepare(self.cases['store-entries'])['store']['state'])
        for change in (lambda store: store['state'].update(type='unit'), lambda store: store['state'].update(extra=1),
                       lambda store: store.update(print=True)):
            with self.assertRaises(InvalidDocument):
                prepare(self.store_case('store-state-document', change))
        with self.assertRaises(InvalidDocument):
            prepare(self.store_case('store-entries', expected={'state': {'type': ':Text', 'value': 'x'}}))
        case = self.cases['store-state-document']
        wanted = case.expected['schema']['store']['state']
        seen = lambda store: {'status': 'ok', 'schema': {'store': store}}
        self.assertEqual('passed', compare(case, seen({'state': wanted}))[0])
        self.assertEqual('failed', compare(case, seen({'state': {'type': ':Text', 'value': 'x'}}))[0])
        self.assertEqual('failed', compare(case, seen({'entries': []}))[0])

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

    def test_visibility_tests_are_requested_and_compared(self):
        case = self.cases['network-visibility-private-owner']
        request = prepare(case)['visible']
        self.assertEqual('Profile', request['store'])
        self.assertEqual(':Handle', request['self']['type'])
        self.assertIsNotNone(request['party'])
        self.assertIsNone(prepare(self.cases['network-visibility-public-unset'])['visible']['party'])
        raw = case.metadata['schemaApi']['visible']
        for wrong in ({**raw, 'extra': 1}, {k: v for k, v in raw.items() if k != 'self'}, {**raw, 'self': raw['state']}, 'x'):
            with self.assertRaises(InvalidDocument):
                prepare(self.case('network-visibility-private-owner', visible=wrong))
        without_network = copy.deepcopy(case)
        del without_network.metadata['schemaApi']['network']
        with self.assertRaises(InvalidDocument):
            prepare(without_network)
        for expected in ('true', 1, None):
            wrong = copy.deepcopy(case)
            wrong.expected['schema']['visible'] = expected
            with self.assertRaises(InvalidDocument):
                prepare(wrong)
        seen = lambda visible: {'status': 'ok', 'schema': {**copy.deepcopy(case.expected['schema']), 'visible': visible}}
        self.assertEqual('passed', compare(case, seen(True))[0])
        self.assertEqual('failed', compare(case, seen(False))[0])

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

    def test_printed_documents_and_store_formats_are_requested_and_compared(self):
        case = self.cases['blocks-print-view']
        self.assertEqual({'blocks': True}, prepare(case)['readDocument']['print'])
        self.assertIsNone(prepare(self.cases['blocks-view-blocks'])['readDocument']['print'])
        self.assertEqual({'blocks': True}, prepare(self.cases['blocks-print-store'])['store']['format'])
        self.assertIsNone(prepare(self.cases['blocks-print-store-off'])['store']['format'])
        wanted = case.expected['schema']['readDocument']
        good = {'schema': wanted['schema'], 'value': wanted['value'], 'printed': wanted['printed'], 'reread': {'schema': wanted['schema'], 'value': wanted['value']}}
        seen = lambda read: {'status': 'ok', 'schema': {'readDocument': read}}
        self.assertEqual('passed', compare(case, seen(good))[0])
        for change in ({'printed': wanted['printed'] + '\n'}, {'reread': {'error': {'code': 'document.unknownName', 'line': 1, 'column': 1, 'path': ''}}},
                       {'reread': {'schema': wanted['schema'], 'value': {'type': ':Map', 'entries': []}}}):
            self.assertEqual('failed', compare(case, seen({**good, **change}))[0], change)
        broken = copy.deepcopy(case)
        broken.expected['schema']['readDocument'].pop('printed')
        with self.assertRaises(InvalidDocument):
            prepare(broken)
        broken = copy.deepcopy(self.cases['blocks-view-blocks'])
        broken.expected['schema']['readDocument']['printed'] = ''
        with self.assertRaises(InvalidDocument):
            prepare(broken)
        broken = copy.deepcopy(case)
        broken.metadata['schemaApi']['readDocument']['print'] = {'blocks': 'yes'}
        with self.assertRaises(InvalidDocument):
            prepare(broken)
        for change in (lambda c: c.update(format={'blocks': 1}), lambda c: c.update(format={'width': 3}), lambda c: c.pop('print')):
            with self.assertRaises(InvalidDocument):
                prepare(self.store_case('blocks-print-store', change))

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





class SchemaValuesCodecTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cases = read_corpus(sorted((Path(__file__).resolve().parents[3] / 'conformance/suites').rglob('*.md')))
        cls.cases = [c for c in cases if c.kind == 'schemaApi']
        cls.named = {c.id.rsplit('/', 1)[-1]: c for c in cls.cases}

    def observations(self, cases, capabilities, observe):
        return {'formatVersion': 1, 'requestDigest': requests(cases)['requestDigest'],
                'implementation': {'id': 'test-fixture', 'version': '1'}, 'capabilities': capabilities,
                'observations': {case.id: observe(case) for case in cases}}

    def test_codec_cases_are_root_encodings_and_decodings_without_host_inputs(self):
        selected = [case for case in self.cases if codec_case(case)]
        self.assertGreater(len(selected), 150)
        self.assertTrue(codec_case(self.named['encode-recursive-union']))
        for name in ('external-value', 'external-baseline-delta', 'error-shared-constant-twice'):
            self.assertFalse(codec_case(self.named[name]), name)
        for case in selected:
            raw = case.metadata['schemaApi']
            self.assertNotIn('error', case.expected['schema'], case.id)
            self.assertFalse(any(':Box' in source or ':Disc' in source or ':Poly' in source for source in raw.get('sources', [])), case.id)

    def test_ids_of_several_values_reach_a_layout_bound_client(self):
        # The conversions of ids and the codec cases whose sources hold such ids, apart from the owner's refusals, need only
        # schema-values.
        self.assertTrue(ids_case(self.named['id-set-text']))
        self.assertFalse(ids_case(self.named['wire-encode']))
        self.assertEqual('schema-values', client_missing(self.named['id-set-text'], []))
        self.assertIsNone(client_missing(self.named['id-record'], ['schema-values']))
        self.assertTrue(codec_case(self.named['wire-encode']))
        self.assertTrue(codec_case(self.named['wire-decode']))
        self.assertFalse(codec_case(self.named['wire-decode-order']))

    def test_decodings_with_computed_fields_need_schema_computed(self):
        # Without schema-computed a decoding with computed fields is no codec case; with it, it is, unless geometry excludes it.
        computed = [case for case in self.cases if computed_case(case)]
        self.assertTrue(computed_case(self.named['doctrine-decode-8']))
        self.assertFalse(computed_case(self.named['encode-recursive-union']))
        self.assertTrue(all(not codec_case(case) for case in computed))
        selected = [case for case in computed if codec_case(case, computed=True)]
        self.assertGreater(len(selected), 25)
        self.assertTrue(codec_case(self.named['doctrine-decode-2'], computed=True))
        self.assertFalse(codec_case(self.named['box-forms'], computed=True))
        def observe(case):
            return {'status': 'ok', 'schema': {key: case.expected['schema'][key] for key in ('encoded', 'decoded')}}
        cases = [self.named['doctrine-decode-2'], self.named['doctrine-decode-8']]
        # schema-values alone skips them for schema-computed; with it they are compared.
        result = verify(cases, self.observations(cases, ['schema-values'], observe))
        self.assertEqual({'passed': 0, 'failed': 0, 'error': 0, 'skipped': 2}, result['summary'])
        self.assertTrue(all(r['missing'] == ['schema-computed'] for r in result['results']))
        result = verify(cases, self.observations(cases, ['schema-values', 'schema-computed'], observe))
        self.assertEqual({'passed': 2, 'failed': 0, 'error': 0, 'skipped': 0}, result['summary'])
        def wrong(case):
            observation = observe(case)
            observation['schema']['decoded'] = {**observation['schema']['decoded'], 'byteCount': 0}
            return observation
        self.assertEqual(2, verify(cases, self.observations(cases, ['schema-values', 'schema-computed'], wrong))['summary']['failed'])

    def test_a_codec_environment_is_compared_on_encoding_and_decoding_and_skips_the_rest(self):
        # Encodings echo exactly; an expected decoding may hold only part of a Record, so it is no observation.
        codec = [case for case in self.cases if codec_case(case) and 'decoded' not in case.expected['schema']][:20]
        # A registry or message check names an optional capability of its own, which would be reported in place of schema-api.
        other = [case for case in self.cases if not codec_case(case) and not change_base_case(case) and not {'checkExtensions', 'checkExternalTypes', 'externals', 'checkMessages'} & set(case.metadata['schemaApi'])][:20]
        cases = codec + other
        def observe(case):
            schema = {key: case.expected['schema'][key] for key in ('encoded', 'decoded') if key in case.expected['schema']}
            return {'status': 'ok', 'schema': schema}
        result = verify(cases, self.observations(cases, ['schema-values'], observe))
        self.assertEqual({'passed': 20, 'failed': 0, 'error': 0, 'skipped': 20}, result['summary'])
        skipped = [r for r in result['results'] if r['status'] == 'skipped']
        self.assertTrue(all(r['missing'] == ['schema-api'] for r in skipped))
        # A wrong encoding fails; without either capability every schemaApi case is a missing core capability.
        encoded = next(case for case in codec if 'encoded' in case.expected['schema'])
        def wrong(case):
            observation = observe(case)
            if case is encoded:
                observation['schema']['encoded'] = {**observation['schema']['encoded'], 'bytes': 'ff'}
            return observation
        self.assertEqual(1, verify(codec, self.observations(codec, ['schema-values'], wrong))['summary']['failed'])
        self.assertEqual(len(codec), verify(codec, self.observations(codec, [], observe))['summary']['error'])


class ChangeBaseTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cases = read_corpus(sorted((Path(__file__).resolve().parents[3] / 'conformance/suites').rglob('*.md')))
        cls.cases = [c for c in cases if c.kind == 'schemaApi']
        cls.named = {c.id: c for c in cls.cases}

    def case(self, name):
        return copy.deepcopy(self.named['api.change-bases/' + name])

    def observations(self, cases, capabilities, observe):
        return {'formatVersion': 1, 'requestDigest': requests(cases)['requestDigest'],
                'implementation': {'id': 'test-fixture', 'version': '1'}, 'capabilities': capabilities,
                'observations': {case.id: observe(case) for case in cases}}

    def test_a_change_base_reaches_the_adapter_with_its_defaults(self):
        request = prepare(self.case('element'))
        self.assertEqual('tags[2]', request['changeBase']['path'])
        request = prepare(self.case('entry-long'))
        self.assertIsNone(request['changeBase']['path'])

    def test_a_change_base_needs_its_layout_roots_and_a_valid_expectation(self):
        for key in ('handle', 'network', 'root'):
            case = self.case('field-integer')
            del case.metadata['schemaApi'][key]
            with self.assertRaises(InvalidDocument, msg=key):
                prepare(case)
        for wanted in ('bytes:abc', 'bytes:' + '00' * 9, 'hash:00', 'conflict', 7):
            case = self.case('field-integer')
            case.expected['schema']['changeBase'] = wanted
            with self.assertRaises(InvalidDocument, msg=wanted):
                prepare(case)
        case = self.case('field-integer')
        case.metadata['schemaApi']['changeBase']['path'] = 1
        with self.assertRaises(InvalidDocument):
            prepare(case)
        case = self.case('field-integer')
        del case.metadata['schemaApi']['changeBase']
        with self.assertRaises(InvalidDocument):
            prepare(case)

    def test_change_bases_answer_only_the_change_base_cases(self):
        bases = [case for case in self.cases if change_base_case(case)]
        self.assertEqual(90, len(bases))
        self.assertTrue(all(not codec_case(case, computed=True) for case in bases))
        # A state with added fields has no layout, so only a port that reads schemas answers its base.
        added = [case for case in self.cases if 'changeBase' in case.metadata['schemaApi'] and not change_base_case(case) and 'changeBase' in case.expected['schema']]
        self.assertEqual(3, len(added))
        self.assertEqual({'schema-api'}, {client_missing(case, ['change-bases', 'schema-values']) for case in added})
        codec = [case for case in self.cases if codec_case(case) and 'decoded' not in case.expected['schema']][:3]
        cases = bases + codec
        def observe(case):
            return {'status': 'ok', 'schema': {key: case.expected['schema'][key] for key in ('encoded', 'changeBase') if key in case.expected['schema']}}
        result = verify(cases, self.observations(cases, ['change-bases'], observe))
        self.assertEqual({'passed': 90, 'failed': 0, 'error': 0, 'skipped': 3}, result['summary'])
        self.assertTrue(all(r['missing'] == ['schema-values'] for r in result['results'] if r['status'] == 'skipped'))
        # Without change-bases a codec environment skips them; a wrong base fails.
        result = verify(cases, self.observations(cases, ['schema-values'], observe))
        self.assertEqual({'passed': 3, 'failed': 0, 'error': 0, 'skipped': 90}, result['summary'])
        self.assertTrue(all(r['missing'] == ['change-bases'] for r in result['results'] if r['status'] == 'skipped'))
        def wrong(case):
            return {'status': 'ok', 'schema': {'changeBase': 'none' if case.expected['schema']['changeBase'] != 'none' else 'absent'}}
        self.assertEqual(90, verify(bases, self.observations(bases, ['change-bases'], wrong))['summary']['failed'])
        # An environment with schema-api compares the base as well.
        self.assertEqual(90, verify(bases, self.observations(bases, ['schema-api'], wrong))['summary']['failed'])


if __name__ == '__main__':
    unittest.main()
