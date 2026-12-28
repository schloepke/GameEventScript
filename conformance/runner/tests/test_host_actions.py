# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import unittest
from types import SimpleNamespace
from core.corpus import InvalidDocument
from runtime.host_actions import actions, compare, prepare


class HostActionTests(unittest.TestCase):
    def test_expectations_never_cross_transport(self):
        raw = [{'loadProgram': 'late', 'expectError': {'phase': 'link', 'code': 'link.test'}},
               {'detachProgram': 'main', 'expectResult': False}]
        self.assertEqual([{'operation': 'loadProgram', 'target': 'late'},
                          {'operation': 'detachProgram', 'target': 'main'}], actions(raw, {'main', 'late'}, ['late'], set()))

    def test_invalid_actions_and_references(self):
        for raw in ({}, {'loadProgram': 'main'}, {'detachProgram': 'missing'},
                    {'subscribeHandler': 'missing'}, {'detachProgram': 'main', 'expectResult': 1},
                    {'loadProgram': 'late', 'expectResult': True, 'expectError': {'phase': 'link', 'code': 'link.test'}},
                    {'detachProgram': 'main', 'expectError': {'phase': 'link', 'code': 'link.test'}},
                    {'loadProgram': 'late', 'expectError': {'phase': 'runtime', 'code': 'test.fault'}}):
            with self.subTest(raw=raw), self.assertRaises(InvalidDocument):
                actions([raw], {'main', 'late'}, ['late'], {'native'})
        case = SimpleNamespace(sources=[{'program': 'main'}], metadata={'stepActions': {'missing': []}}, steps=[])
        with self.assertRaises(InvalidDocument):
            prepare(case, [])

    def test_report_changes_takes_one_batch(self):
        batch = [{'handle': '@Target:3', 'kind': 'changed', 'record': ":Record('Contact', [strength: 9])"},
                 {'handle': '@Target:4', 'kind': 'removed'}, {'handle': '@Target:4', 'kind': 'removed', 'projection': 'Named'}]
        self.assertEqual([{'operation': 'reportChanges', 'target': batch}],
                         actions([{'reportChanges': batch, 'expectResult': True}], {'main'}, [], set()))
        for broken in ([], 'batch', [{'handle': '@Target:3', 'kind': 'changed'}],
                       [{'handle': '@Target:3', 'kind': 'removed', 'record': ':Record()'}],
                       [{'handle': 'Target:3', 'kind': 'created', 'record': 'x'}],
                       [{'handle': '@Target:3', 'kind': 'moved', 'record': 'x'}],
                       [{'handle': '@Target:3', 'kind': 'created', 'record': 1}],
                       [{'handle': '@Target:3', 'kind': 'created', 'record': 'x', 'extra': 1}],
                       [{'handle': '@Target:3', 'kind': 'removed', 'projection': ':Named'}]):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([{'reportChanges': broken}], {'main'}, [], set())

    def test_accept_subscription_takes_a_target_and_its_initial_state(self):
        for accepted in ({'target': '@Target', 'fill': []}, {'target': '@Target', 'fill': [], 'projection': 'Named'},
                         {'target': '@Target:4', 'fill': [{'handle': '@Target:4', 'record': ":Record('Contact', [strength: 9])"}]}):
            self.assertEqual([{'operation': 'acceptSubscription', 'target': accepted}],
                             actions([{'acceptSubscription': accepted, 'expectResult': True}], {'main'}, [], set()))
        for broken in ('@Target', {'target': '@Target'}, {'fill': []}, {'target': 'Target', 'fill': []},
                       {'target': '@target', 'fill': []}, {'target': '@Target', 'fill': {}},
                       {'target': '@Target', 'fill': [{'handle': '@Target:4'}]},
                       {'target': '@Target', 'fill': [{'handle': 'Target:4', 'record': 'x'}]},
                       {'target': '@Target', 'fill': [{'handle': '@Target:4', 'record': 1}]},
                       {'target': '@Target', 'fill': [], 'extra': 1}, {'target': '@Target', 'fill': [], 'projection': ''}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([{'acceptSubscription': broken}], {'main'}, [], set())

    def test_lease_takes_one_step_without_a_clock(self):
        self.assertEqual([{'operation': 'lease', 'target': {'action': 'open', 'target': True}}],
                         actions([{'lease': {'open': True}, 'expectResult': True}], {'main'}, [], set()))
        self.assertEqual({'action': 'advance', 'target': 0}, actions([{'lease': {'advance': 0}}], {'main'}, [], set())[0]['target'])
        for broken in ('open', {}, {'open': True, 'close': 1}, {'clock': 5}, {'advance': 5}, {'advanceMicroseconds': 5}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([{'lease': broken}], {'main'}, [], set())

    def test_only_a_submitted_request_names_a_session(self):
        request = {'author': 2, 'transaction': 1, 'session': 3, 'operations': [{'verb': 'remove', 'type': 'Target', 'entry': '@Target:1'}]}
        self.assertEqual(request, actions([{'submitChangeRequest': request}], {'main'}, [], set())[0]['target'])
        for operation, broken in (('checkChangeRequest', request), ('submitChangeRequest', {**request, 'session': -1}), ('submitChangeRequest', {**request, 'session': '3'})):
            with self.subTest(operation=operation, broken=broken), self.assertRaises(InvalidDocument):
                actions([{operation: broken}], {'main'}, [], set())

    def test_load_stores_takes_a_document_and_types(self):
        load = {'document': ':Store of @Unit\n', 'types': ['Unit']}
        self.assertEqual([{'operation': 'loadStores', 'target': load}],
                         actions([{'loadStores': load, 'expectResult': True}], {'main'}, [], set()))
        failing = {'loadStores': {'document': 'x'}, 'expectError': {'phase': 'store', 'code': 'store.typeNotInHeader'}}
        self.assertEqual(1, len(actions([failing], {'main'}, [], set())))
        for broken in ({'loadStores': 'text'}, {'loadStores': {}}, {'loadStores': {'document': 1}},
                       {'loadStores': {'document': 'x', 'types': 'Unit'}},
                       {'loadStores': {'document': 'x', 'types': ['Unit', 'Unit']}},
                       {'loadStores': {'document': 'x', 'types': ['']}},
                       {'loadStores': {'document': 'x', 'extra': 1}},
                       {'loadStores': {'document': 'x'}, 'expectError': {'phase': 'link', 'code': 'link.test'}}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([broken], {'main'}, [], set())

    def test_print_stores_takes_types_and_a_load_the_printed_text(self):
        for target in ({}, {'types': ['Unit', 'Part']}, {'blocks': True}, {'committed': True}):
            self.assertEqual([{'operation': 'printStores', 'target': target}],
                             actions([{'printStores': target, 'expectResult': True}], {'main'}, [], set()))
        load = {'printed': True, 'types': ['Unit']}
        self.assertEqual([{'operation': 'loadStores', 'target': load}], actions([{'loadStores': load}], {'main'}, [], set()))
        for broken in ({'printStores': 'host'}, {'printStores': {'types': ['Unit', 'Unit']}}, {'printStores': {'extra': 1}}, {'printStores': {'blocks': False}},
                       {'printStores': {'committed': False}}, {'printStores': {'committed': True, 'types': ['Unit']}},
                       {'loadStores': {'printed': True, 'blocks': True}},
                       {'printStores': {}, 'expectError': {'phase': 'link', 'code': 'link.test'}},
                       {'loadStores': {'printed': False}}, {'loadStores': {'printed': True, 'document': 'x'}}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([broken], {'main'}, [], set())
        refused = {'printStores': {}, 'expectError': {'phase': 'store', 'code': 'document.limitExceeded', 'line': 1, 'column': 1}}
        self.assertEqual([{'operation': 'printStores', 'target': {}}], actions([refused], {'main'}, [], set()))

    def test_measurements_give_counts_of_a_document_or_the_printed_text(self):
        usage = {'scalars': 3, 'items': 1, 'percent': 50}
        for target in ({'document': 'a:1'}, {'printed': True}):
            self.assertEqual([{'operation': 'measureDocument', 'target': target}],
                             actions([{'measureDocument': target, 'expectResult': usage}], {'main'}, [], set()))
        refused = {'measureDocument': {'document': 'a'}, 'expectError': {'phase': 'store', 'code': 'document.missingColon', 'line': 1, 'column': 2}}
        self.assertEqual([{'operation': 'measureDocument', 'target': {'document': 'a'}}], actions([refused], {'main'}, [], set()))
        for target in ({}, {'document': 'a:1', 'printed': True}, {'printed': False}, {'document': 1}, {'printed': True, 'types': ['Unit']}):
            with self.subTest(target=target), self.assertRaises(InvalidDocument):
                actions([{'measureDocument': target}], {'main'}, [], set())
        for expected in (True, {}, {'scalars': 3, 'items': 1}, {**usage, 'depth': 1}, {**usage, 'items': True}, {**usage, 'items': -1}, {**usage, 'percent': 2**31}):
            with self.subTest(expected=expected), self.assertRaises(InvalidDocument):
                actions([{'measureDocument': {'printed': True}, 'expectResult': expected}], {'main'}, [], set())
        with self.assertRaises(InvalidDocument):
            actions([{'printStores': {}, 'expectResult': usage}], {'main'}, [], set())

    def test_store_document_limits_are_optional_integers(self):
        for target in ({}, {'scalars': 60}, {'scalars': 0, 'items': -1}):
            self.assertEqual([{'operation': 'setStoreDocumentLimits', 'target': {'scalars': target.get('scalars'), 'items': target.get('items')}}],
                             actions([{'setStoreDocumentLimits': target, 'expectResult': True}], {'main'}, [], set()))
        for broken in ('60', {'scalars': '60'}, {'items': True}, {'items': 2**31}, {'depth': 1}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([{'setStoreDocumentLimits': broken}], {'main'}, [], set())

    def test_wants_message_and_handler_revision_take_a_message_and_the_host(self):
        raw = [{'wantsMessage': {'name': 'Sensed', 'tags': ['#radar', 'sonar']}, 'expectResult': True},
               {'wantsMessage': {'name': 'initialization'}, 'expectResult': False},
               {'handlerRevisionChanged': 'host', 'expectResult': False}]
        self.assertEqual([{'operation': 'wantsMessage', 'target': {'name': 'Sensed', 'tags': ['#radar', 'sonar']}},
                          {'operation': 'wantsMessage', 'target': {'name': 'initialization', 'tags': []}},
                          {'operation': 'handlerRevisionChanged', 'target': 'host'}], actions(raw, {'main'}, [], set()))
        for broken in ({'wantsMessage': 'Sensed'}, {'wantsMessage': {}}, {'wantsMessage': {'name': ''}},
                       {'wantsMessage': {'name': ' Sensed'}}, {'wantsMessage': {'name': 'sensed'}},
                       {'wantsMessage': {'name': 'Sensed_x'}}, {'wantsMessage': {'name': 'Sensed', 'tags': '#radar'}},
                       {'wantsMessage': {'name': 'Sensed', 'tags': ['#Radar']}}, {'wantsMessage': {'name': 'Sensed', 'tags': ['##radar']}},
                       {'wantsMessage': {'name': 'Sensed', 'tags': [1]}}, {'wantsMessage': {'name': 'Sensed', 'extra': 1}},
                       {'wantsMessage': {'name': 'Sensed'}, 'expectResult': 'yes'},
                       {'wantsMessage': {'name': 'Sensed'}, 'expectError': {'phase': 'link', 'code': 'link.test'}},
                       {'handlerRevisionChanged': 'main'}, {'handlerRevisionChanged': {}},
                       {'handlerRevisionChanged': 'host', 'expectError': {'phase': 'link', 'code': 'link.test'}}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([broken], {'main'}, [], set())

    def test_a_function_call_gets_its_defaults(self):
        empty = {'program': 'main', 'labels': [], 'args': [], 'stepLimit': None, 'callLimit': None, 'seed': None, 'steps': False}
        raw = [{'callFunction': {'name': 'one'}, 'expectResult': 'completed 1'},
               {'callFunction': {'program': 'late', 'name': 'add', 'labels': ['_'], 'args': ['1'], 'stepLimit': 5, 'callLimit': 3, 'seed': -7, 'steps': True}}]
        self.assertEqual([{'operation': 'callFunction', 'target': {**empty, 'name': 'one'}},
                          {'operation': 'callFunction', 'target': {'program': 'late', 'name': 'add', 'labels': ['_'], 'args': ['1'], 'stepLimit': 5, 'callLimit': 3,
                                                                   'seed': '-7', 'steps': True}}], actions(raw, {'main'}, ['late'], set()))
        for broken in ({}, {'name': ''}, {'name': 'f', 'program': 'other'}, {'name': 'f', 'labels': 'x'}, {'name': 'f', 'args': [1]}, {'name': 'f', 'stepLimit': 0},
                       {'name': 'f', 'callLimit': '3'}, {'name': 'f', 'seed': 2**63}, {'name': 'f', 'steps': 1}, {'name': 'f', 'extra': 1}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([{'callFunction': broken}], {'main'}, [], set())
        for expected in (True, '', 1):
            with self.subTest(expected=expected), self.assertRaises(InvalidDocument):
                actions([{'callFunction': {'name': 'f'}, 'expectResult': expected}], {'main'}, [], set())

    def test_expect_errors_lists_every_diagnostic_in_order(self):
        first = {'phase': 'link', 'code': 'link.test', 'line': 1}
        second = {'phase': 'link', 'code': 'link.test', 'line': 2}
        raw = {'loadProgram': 'late', 'expectErrors': [first, second]}
        self.assertEqual([{'operation': 'loadProgram', 'target': 'late'}], actions([raw], {'late'}, ['late'], set()))
        absent = {'loadProgram': 'late', 'expectErrors': [{'phase': 'link', 'code': 'link.test', 'sourceName': None, 'column': None}]}
        self.assertEqual(1, len(actions([absent], {'late'}, ['late'], set())))
        for broken in ({'loadProgram': 'late', 'expectErrors': []}, {'loadProgram': 'late', 'expectErrors': first},
                       {'loadProgram': 'late', 'expectError': first, 'expectErrors': [first]}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([broken], {'late'}, ['late'], set())
        case = SimpleNamespace(metadata={'stepActions': {'run': [raw]}})
        mismatches = []
        def check(path, expected, actual):
            if expected != actual:
                mismatches.append(path)
        def run(*errors):
            mismatches.clear()
            compare(case, [{'origin': 'step/run', 'results': [{'result': None, 'errors': list(errors)}]}], 'run', check)
            return list(mismatches)
        self.assertEqual([], run(first, second))
        self.assertEqual(['/actions/0/0/errors/count'], run(first))
        self.assertEqual(['/actions/0/0/errors/0/line', '/actions/0/0/errors/1/line'], run(second, first))

    def test_missing_wrong_and_duplicate_action_results(self):
        case = SimpleNamespace(metadata={'stepActions': {'run': [{'detachProgram': 'main', 'expectResult': False}]}})
        mismatches = []
        def check(path, expected, actual):
            if expected != actual:
                mismatches.append(path)
        compare(case, [], 'run', check)
        self.assertTrue(mismatches)
        invocation = {'origin': 'step/run', 'results': [{'result': True, 'errors': []}]}
        mismatches.clear()
        compare(case, [invocation], 'run', check)
        self.assertEqual(['/actions/0/0/result'], mismatches)
        for observed in ([invocation, invocation], [{'origin': 'native/missing', 'results': []}],
                         [{'origin': 'step/run', 'results': []}]):
            with self.assertRaises(InvalidDocument):
                compare(case, observed, 'run', check)
