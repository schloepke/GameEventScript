# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
"""Controls for the per-case handle setup (specs/Conformance/MarkdownFormat.md#handle-setup)."""
import copy
from pathlib import Path
import unittest

from checks import handle_setup
from core.corpus import InvalidDocument, read_corpus
from core.runner import case_request

ROOT = Path(__file__).resolve().parents[3]


class HandleSetupTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cases = read_corpus([ROOT / 'conformance/suites/runtime/handles.md', ROOT / 'conformance/suites/compile/handles.md'])
        cls.script = next(case for case in cases if case.kind == 'scriptApi' and case.metadata['handles'].get('answers'))
        cls.compile = next(case for case in cases if case.kind == 'compileError' and 'handles' in case.metadata)
        cls.refs = next(case for case in cases if case.metadata.get('handles', {}).get('resolveRefs'))

    def with_setup(self, case, **changes):
        case = copy.deepcopy(case)
        case.metadata['handles'] = {**case.metadata['handles'], **changes}
        return case

    def test_corpus_setups_normalize_with_defaults(self):
        setup = handle_setup.prepare(self.script)
        self.assertEqual({'schemas', 'hostSchemas', 'resolvers', 'answers', 'refAnswers', 'resolveRefs', 'stores', 'lists', 'enumerable', 'streams', 'caches', 'views', 'held', 'access', 'sources', 'storage', 'validators', 'participants', 'changeTimeoutMicroseconds', 'compensationWindowMicroseconds', 'routes', 'listeners', 'leases', 'commitWriter', 'storeDocumentLimits'}, set(setup))
        self.assertTrue(setup['answers'])
        for answer in setup['answers']:
            self.assertEqual({'handle', 'answer', 'text', 'version'}, set(answer))
        defaulted = handle_setup.prepare(self.with_setup(self.compile, resolvers=None))
        self.assertEqual(defaulted['schemas'], defaulted['hostSchemas'])
        self.assertIsNone(defaulted['resolvers'])
        self.assertEqual([], defaulted['answers'])
        self.assertEqual([], defaulted['refAnswers'])
        self.assertEqual([], defaulted['resolveRefs'])
        self.assertIsNone(defaulted['stores'])
        self.assertEqual([], defaulted['lists'])
        self.assertIsNone(defaulted['enumerable'])
        self.assertEqual([], defaulted['caches'])
        self.assertEqual([], defaulted['held'])
        self.assertEqual({}, defaulted['views'])

    def test_views_belong_to_cached_and_routed_types(self):
        views = {'Drone': {'Full': {'@Drone:1': ":Record('Full', [])"}, 'Named': {}}}
        base = {'caches': ['Drone'], 'routes': {'Drone': 'owner'}}
        self.assertEqual(views, handle_setup.prepare(self.with_setup(self.script, **base, views=views))['views'])
        invalid = [
            {'views': views, 'caches': ['Drone']},
            {'views': views},
            {**base, 'views': ['Drone']},
            {**base, 'views': {'Drone': {'Full': {}}}},
            {**base, 'views': {'Drone': {'Full': {}, ':Named': {}}}},
            {**base, 'views': {'Drone': {'Full': {'@Fleet:1': 'x'}, 'Named': {}}}},
            {**base, 'views': {'Drone': {'Full': {'@Drone:1': 1}, 'Named': {}}}},
        ]
        for changes in invalid:
            with self.subTest(changes=changes), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(self.script, **changes))

    def test_store_listeners(self):
        setup = handle_setup.prepare(self.with_setup(self.script, listeners={'Drone': 'record', 'Fleet': ['fail', 'record']}))
        # A single mode is one listener; adapters always receive the list.
        self.assertEqual({'Drone': ['record'], 'Fleet': ['fail', 'record']}, setup['listeners'])
        self.assertEqual({}, handle_setup.prepare(self.script)['listeners'])
        invalid = [
            (self.script, {'listeners': ['Drone']}),
            (self.script, {'listeners': {'@Drone': 'record'}}),
            (self.script, {'listeners': {'Drone': 'throw'}}),
            (self.script, {'listeners': {'Drone': []}}),
            (self.script, {'listeners': {'Drone': ['record', 'throw']}}),
            (self.script, {'listeners': {'Drone': 'record'}, 'caches': ['Drone']}),
            (self.script, {'listeners': {'Drone': 'record'}, 'routes': {'Drone': 'owner'}}),
            (self.compile, {'listeners': {'Drone': 'record'}}),
        ]
        for case, changes in invalid:
            with self.subTest(changes=changes), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(case, **changes))

    def test_commit_writer(self):
        self.assertEqual(['write', 'fail'], handle_setup.prepare(self.with_setup(self.script, commitWriter=['write', 'fail']))['commitWriter'])
        self.assertIsNone(handle_setup.prepare(self.script)['commitWriter'])
        for case, writer in ((self.script, []), (self.script, 'write'), (self.script, None), (self.script, ['throw']), (self.compile, ['write'])):
            with self.subTest(writer=writer), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(case, commitWriter=writer))
        case = self.with_setup(self.script, commitWriter=['write'])
        with self.assertRaisesRegex(InvalidDocument, 'commit-writer'):
            case_request(case, None)
        case.metadata['requires'] = {'optional': ['commit-writer']}
        self.assertEqual(['commit-writer'], case_request(case, None)['requires']['optional'])

    def test_store_document_limits(self):
        self.assertIsNone(handle_setup.prepare(self.script)['storeDocumentLimits'])
        for limits in ({}, {'scalars': 60}, {'scalars': 0, 'items': -1}):
            normalized = handle_setup.prepare(self.with_setup(self.script, storeDocumentLimits=limits))['storeDocumentLimits']
            self.assertEqual({'scalars': limits.get('scalars'), 'items': limits.get('items')}, normalized)
        for case, limits in ((self.script, None), (self.script, 60), (self.script, {'scalars': '60'}), (self.script, {'items': True}), (self.script, {'items': 2**31}),
                             (self.script, {'depth': 4}), (self.compile, {'scalars': 60})):
            with self.subTest(limits=limits), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(case, storeDocumentLimits=limits))

    def test_host_leases(self):
        leases = {'type': 'TargetLease', 'policy': [{'grant': ':Record("Editor", [])'}]}
        normalized = handle_setup.prepare(self.with_setup(self.script, leases=leases))['leases']
        self.assertEqual(('TargetLease', [{'grant': ':Record("Editor", [])'}]), (normalized['type'], normalized['policy']))
        self.assertIsNone(handle_setup.prepare(self.script)['leases'])
        for broken in ('TargetLease', {'policy': []}, {'type': '@TargetLease', 'policy': []}, {'type': 'TargetLease', 'policy': [{'grant': 1}]},
                       {'type': 'TargetLease', 'policy': [], 'steps': []}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(self.script, leases=broken))
        for other in ({'storage': ['TargetLease']}, {'sources': ['TargetLease']}, {'routes': {'TargetLease': 'north'}}, {'validators': {'TargetLease': 'accept'}}):
            with self.subTest(other=other), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(self.script, leases=leases, **other))

    def test_cache_resolvers_and_held_handles(self):
        setup = handle_setup.prepare(self.with_setup(self.script, caches=['Drone'], held=['@Drone:7~3']))
        self.assertEqual(['Drone'], setup['caches'])
        self.assertEqual(['@Drone:7~3'], setup['held'])
        invalid = [
            (self.script, {'caches': ['Drone', 'Drone']}),
            (self.script, {'held': ['@Drone:7']}),
            (self.script, {'caches': ['Drone'], 'held': ['Drone:7']}),
            (self.script, {'caches': ['Drone'], 'held': ['@Drone:7', '@Drone:7']}),
            (self.compile, {'caches': ['Drone']}),
        ]
        for case, changes in invalid:
            with self.subTest(changes=changes), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(case, **changes))

    def test_store_listings_and_enumerable_types(self):
        store = {'files': [{'root': 'base', 'path': 'a.gesd', 'text': 'x: 1'}], 'stores': [{'type': 'Item', 'roots': [{'name': 'base', 'path': ''}]}]}
        listing = {'type': 'Drone', 'handles': ['@Drone:7']}
        setup = handle_setup.prepare(self.with_setup(self.script, stores=store, lists=[listing, {**listing, 'root': '@Fleet:1'}], enumerable=['Drone', 'Item'], streams=['Drone']))
        self.assertEqual(['Drone'], setup['streams'])
        self.assertEqual(['Item'], [name for item in setup['stores']['stores'] for name in item['types']])
        self.assertNotIn('index', setup['stores'])
        self.assertEqual([{'type': 'Drone', 'root': None, 'handles': ['@Drone:7']}, {'type': 'Drone', 'root': '@Fleet:1', 'handles': ['@Drone:7']}], setup['lists'])
        self.assertEqual(['Drone', 'Item'], setup['enumerable'])
        invalid = [
            (self.script, {'stores': {**store, 'index': ['Kind']}}),
            (self.script, {'stores': {**store, 'stores': []}}),
            (self.script, {'lists': [listing, listing]}),
            (self.script, {'lists': [{**listing, 'type': '@Drone'}]}),
            (self.script, {'lists': [{**listing, 'root': 'Fleet:1'}]}),
            (self.script, {'lists': [{**listing, 'handles': 'Drone:7'}]}),
            (self.script, {'lists': [{'type': 'Item', 'handles': []}], 'stores': store}),
            (self.script, {'enumerable': ['Drone', 'Drone']}),
            (self.script, {'streams': ['Drone', 'Drone']}),
            (self.script, {'streams': ['@Drone']}),
            (self.script, {'streams': ['Drone'], 'caches': ['Drone']}),
            (self.script, {'streams': ['Item'], 'stores': store}),
            (self.script, {'storage': ['Drone', 'Drone']}),
            (self.script, {'storage': ['Drone'], 'caches': ['Drone']}),
            (self.script, {'storage': ['Drone'], 'sources': ['Drone']}),
            (self.compile, {'storage': ['Drone']}),
            (self.compile, {'streams': ['Drone']}),
            (self.compile, {'lists': [listing]}),
            (self.compile, {'stores': store}),
        ]
        for case, changes in invalid:
            with self.subTest(changes=changes), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(case, **changes))
        handle_setup.prepare(self.with_setup(self.compile, enumerable=['Drone']))

    def test_invalid_setups_are_rejected(self):
        answer = {'handle': '@Drone:7', 'document': '{ altitude: 1 }'}
        invalid = [
            (self.script, {'schemas': []}),
            (self.script, {'schemas': [1]}),
            (self.script, {'resolvers': ['@Drone']}),
            (self.script, {'resolvers': ['Drone', 'Drone']}),
            (self.script, {'unknown': True}),
            (self.script, {'answers': [{'handle': 'Drone:7', 'missing': True}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'missing': True, 'fail': True}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'missing': False}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'notVisible': False}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'notVisible': True, 'missing': True}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'notVisible': True, 'version': {'type': ':Number.int64', 'value': '1'}}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'unchanged': True, 'version': {'type': ':Number.int64', 'value': '1'}}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'fail': True, 'version': {'type': ':Number.int64', 'value': '1'}}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'stalled': False}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'stalled': True, 'pending': True}]}),
            (self.script, {'answers': [{'handle': '@Drone:7', 'stalled': True, 'version': {'type': ':Number.int64', 'value': '1'}}]}),
            (self.script, {'answers': [{**answer, 'version': {'type': ':Text', 'value': '1'}}]}),
            (self.compile, {'answers': [answer]}),
            (self.compile, {'resolveRefs': ['@Drone:7~#live']}),
            (self.script, {'answers': [{'ref': '@Drone:7', 'missing': True}]}),
            (self.script, {'answers': [{'ref': '@Drone:7~#live', 'missing': True, 'fail': True}]}),
            (self.script, {'answers': [{'ref': '@Drone:7~#live', 'fail': False}]}),
            (self.script, {'answers': [{'ref': '@Drone:7~#live'}]}),
            (self.script, {'answers': [{'ref': '@Drone:7~#live', 'version': {'type': ':Text', 'value': '1'}}]}),
            (self.script, {'answers': [{'ref': '@Drone:7~#live', 'document': 'a: 1'}]}),
            (self.script, {'resolveRefs': '@Drone:7~#live'}),
            (self.script, {'resolveRefs': ['Drone:7']}),
        ]
        for case, changes in invalid:
            with self.subTest(changes=changes), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(case, **changes))

    def test_model_answer(self):
        case = self.with_setup(self.script, answers=[{'handle': '@Drone:7', 'model': ':Record("DroneState", [altitude: 1])'}])
        self.assertEqual({'handle': '@Drone:7', 'answer': 'model', 'text': ':Record("DroneState", [altitude: 1])', 'version': None}, handle_setup.prepare(case)['answers'][0])
        for raw in ({'handle': '@Drone:7', 'model': True}, {'handle': '@Drone:7', 'model': 'x', 'record': 'x'}):
            with self.subTest(raw=raw), self.assertRaises(InvalidDocument):
                handle_setup.prepare(self.with_setup(self.script, answers=[raw]))

    def test_stalled_answer(self):
        case = self.with_setup(self.script, answers=[{'handle': '@Drone:7', 'stalled': True}])
        self.assertEqual({'handle': '@Drone:7', 'answer': 'stalled', 'text': None, 'version': None}, handle_setup.prepare(case)['answers'][0])

    def test_unchanged_answer(self):
        case = self.with_setup(self.script, answers=[{'handle': '@Drone:7', 'unchanged': True}])
        self.assertEqual({'handle': '@Drone:7', 'answer': 'unchanged', 'text': None, 'version': None}, handle_setup.prepare(case)['answers'][0])

    def test_not_visible_answer(self):
        case = self.with_setup(self.script, answers=[{'handle': '@Drone:7', 'notVisible': True}])
        answer = handle_setup.prepare(case)['answers'][0]
        self.assertEqual({'handle': '@Drone:7', 'answer': 'notVisible', 'text': None, 'version': None}, answer)

    def test_ref_answers_and_resolved_refs(self):
        setup = handle_setup.prepare(self.refs)
        self.assertTrue(setup['refAnswers'])
        self.assertEqual({'missing', 'fail', 'version'}, {item['answer'] for item in setup['refAnswers']})
        for item in setup['refAnswers']:
            self.assertEqual({'ref', 'answer', 'version'}, set(item))
        self.assertEqual(self.refs.metadata['handles']['resolveRefs'], setup['resolveRefs'])
        refs = setup['resolveRefs']
        invalid = [
            None,
            [],
            [{'ref': 'other', 'value': {'type': ':Nothing'}}] + [{'ref': ref, 'value': {'type': ':Nothing'}} for ref in refs[1:]],
            [{'ref': ref} for ref in refs],
            [{'ref': ref, 'value': {'type': ':Nothing'}, 'error': {'phase': 'runtime', 'code': 'runtime.x'}} for ref in refs],
            [{'ref': ref, 'value': {'type': ':Text', 'value': 'x'}} for ref in refs],
            [{'ref': ref, 'error': {'phase': 'wire', 'code': 'runtime.x'}} for ref in refs],
            [{'ref': ref, 'error': {'phase': 'runtime', 'code': 'wire.x'}} for ref in refs],
        ]
        for expected in invalid:
            case = copy.deepcopy(self.refs)
            case.expected['resolvedRefs'] = expected
            with self.subTest(expected=expected), self.assertRaises(InvalidDocument):
                handle_setup.prepare(case)
        without = copy.deepcopy(self.script)
        without.expected = {**(without.expected or {}), 'resolvedRefs': []}
        with self.assertRaises(InvalidDocument):
            handle_setup.prepare(without)

    def test_resolved_refs_compare_per_host(self):
        expected = self.refs.expected['resolvedRefs']
        observed = []
        for item in expected:
            if 'value' in item:
                observed.append(copy.deepcopy(item))
            else:
                observed.append({'ref': item['ref'], 'error': {'phase': 'runtime', 'code': item['error']['code'], 'symbol': item['ref']}})
        mismatches = []
        handle_setup.compare(self.refs, [{'resolvedRefs': observed}], lambda path, exp, obs: mismatches.append(path) if exp != obs else None)
        self.assertEqual([], mismatches)
        value = next(index for index, item in enumerate(observed) if 'value' in item)
        error = next(index for index, item in enumerate(observed) if 'error' in item)
        changed = copy.deepcopy(observed)
        changed[value]['value'] = {'type': ':Nothing'}
        changed[error]['error']['code'] = 'runtime.other'
        handle_setup.compare(self.refs, [{'resolvedRefs': observed}, {'resolvedRefs': changed}],
                               lambda path, exp, obs: mismatches.append(path) if exp != obs else None)
        self.assertEqual(['/hosts/1/resolvedRefs/%d/value' % value, '/hosts/1/resolvedRefs/%d/error/code' % error], mismatches)
        missing_symbol = copy.deepcopy(observed)
        del missing_symbol[error]['error']['symbol']
        with self.assertRaises(InvalidDocument):
            handle_setup.compare(self.refs, [{'resolvedRefs': missing_symbol}], lambda *_: None)
        with self.assertRaises(InvalidDocument):
            handle_setup.compare(self.refs, [{'resolvedRefs': observed[:-1]}], lambda *_: None)

    def test_setup_belongs_to_compiler_loading_and_script_cases(self):
        case = copy.deepcopy(self.compile)
        case.kind = 'valueApi'
        with self.assertRaises(InvalidDocument):
            handle_setup.prepare(case)


if __name__ == '__main__':
    unittest.main()
