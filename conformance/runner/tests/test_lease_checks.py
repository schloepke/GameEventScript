# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import copy
import unittest
from pathlib import Path
from core.corpus import InvalidDocument, read_corpus
from checks import lease_checks
from checks.schema_api_checks import compare, prepare

SUITE = Path(__file__).resolve().parents[3] / 'conformance/suites/api/leases.md'
STEP = {'request': {'session': 1, 'operations': [{'verb': 'set', 'type': 'WorkflowLease', 'entry': '@WorkflowLease:w1'}]}}


class LeaseCheckTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.cases = {c.id.rsplit('/', 1)[-1]: c for c in read_corpus([SUITE])}

    def test_a_script_reaches_the_adapter_completely(self):
        self.assertEqual({'maxPerSession': None, 'policy': [], 'steps': [
            {'action': 'open', 'target': True},
            {'action': 'request', 'target': {'session': 1, 'request': {'author': 1, 'transaction': 1, 'operations': STEP['request']['operations']}}}]},
            lease_checks.prepare({'steps': [{'open': True}, STEP]}))
        checked = lease_checks.prepare({'steps': [{'check': dict(STEP['request'], session=0, author=4, overwrite=True)}]})['steps'][0]['target']
        self.assertEqual((0, 4, True), (checked['session'], checked['request']['author'], checked['request']['overwrite']))
        self.assertEqual(2, prepare(self.cases['lease-limit'])['leases']['maxPerSession'])

    def test_malformed_scripts_are_document_errors(self):
        for step in ({}, {'open': False}, {'open': True, 'next': True}, {'wait': 1}, {'suspend': -1}, {'close': True}, {'holder': 'w1'},
                     {'removed': []}, {'removed': ['w1']}, {'mayChange': {'entry': '@Workflow:w1'}}, {'request': {'session': 1, 'operations': []}},
                     {'request': {'operations': STEP['request']['operations']}}, {'check': dict(STEP['request'], transaction=2)}, 'open'):
            with self.subTest(step=step), self.assertRaises(InvalidDocument):
                lease_checks.prepare({'steps': [step]})
        for answer in ({}, {'grant': ''}, {'leased': False}, {'leased': True, 'idle': 1}, {'grant': '1', 'refuse': True}, {'refuse': 'Not a tag'},
                       {'grant': '1', 'grace': '1'}, {'fail': 1}, 'leased'):
            with self.subTest(answer=answer), self.assertRaises(InvalidDocument):
                lease_checks.prepare({'policy': [answer], 'steps': [{'open': True}]})
        for script in ({}, {'steps': []}, {'steps': [{'open': True}], 'maxPerSession': 0}, {'steps': [{'open': True}], 'clock': 1}):
            with self.subTest(script=script), self.assertRaises(InvalidDocument):
                lease_checks.prepare(script)

    def test_the_trace_is_compared_exactly(self):
        case = self.cases['lease-acquire']
        trace = case.expected['schema']['leases']
        self.assertEqual('passed', compare(case, {'status': 'ok', 'schema': {'leases': trace}})[0])
        for wrong in (trace[:-1], trace + ['next none'], [], None):
            with self.subTest(wrong=wrong):
                self.assertEqual('failed', compare(case, {'status': 'ok', 'schema': {'leases': wrong}})[0])
        for change in (lambda c: c.expected['schema'].pop('leases'), lambda c: c.expected['schema'].update(leases='session 1'),
                       lambda c: c.metadata['schemaApi'].pop('leases'), lambda c: c.metadata['schemaApi'].pop('handle')):
            broken = copy.deepcopy(case)
            change(broken)
            with self.assertRaises(InvalidDocument):
                prepare(broken)


if __name__ == '__main__':
    unittest.main()
