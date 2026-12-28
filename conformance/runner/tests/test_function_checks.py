# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import copy
import unittest
from pathlib import Path
from core.corpus import InvalidDocument, read_corpus
from checks.function_checks import compare, prepare
from core.runner import requests


class FunctionChecksTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cases = read_corpus([Path(__file__).resolve().parents[3] / 'conformance/suites/api/function-calls.md'])
        cls.cases = {c.id.rsplit('/', 1)[-1]: c for c in cases}

    def with_steps(self, *steps, **changes):
        case = copy.deepcopy(self.cases['call-computes'])
        case.metadata['functionApi'] = {'steps': list(steps), **changes}
        return case

    def test_the_corpus_inputs_reach_the_adapter_without_expectations(self):
        request = requests(list(self.cases.values()))['cases']
        self.assertEqual(29, len(request))
        for case in request:
            self.assertEqual({'id', 'kind', 'sources', 'compile', 'requires', 'api'} | ({'handles'} if 'handles' in case else set()), set(case))
            self.assertEqual({'seed', 'limits', 'steps'}, set(case['api']))
            self.assertEqual(['function-calls'], case['requires']['optional'])
        undeclared = copy.deepcopy(self.cases['call-computes'])
        del undeclared.metadata['requires']
        with self.assertRaises(InvalidDocument):
            requests([undeclared])

    def test_a_call_through_a_host_names_the_capability(self):
        path = Path(__file__).resolve().parents[3] / 'conformance/suites/runtime/function-calls.md'
        cases = {c.id.rsplit('/', 1)[-1]: c for c in read_corpus([path])}
        for name in ('function-call-changes-a-store', 'function-call-refused'):
            case = copy.deepcopy(cases[name])
            self.assertEqual(['function-calls'], requests([case])['cases'][0]['requires']['optional'])
            del case.metadata['requires']
            with self.assertRaises(InvalidDocument):
                requests([case])

    def test_steps_get_their_defaults(self):
        steps = prepare(self.with_steps({'exports': True}, {'prepare': {'name': 'f'}}, {'call': {'function': 'f'}}, {'call': {'function': 'f', 'set': [{'index': 1, 'value': '2'}]}}, seed=-3))
        self.assertEqual('-3', steps['seed'])
        self.assertEqual({'id': 'f', 'name': 'f', 'labels': [], 'stepLimit': None}, steps['steps'][1]['target'])
        self.assertEqual({'function': 'f', 'args': [], 'set': [], 'clear': False, 'receiver': False, 'stepLimit': None, 'steps': False}, steps['steps'][2]['target'])
        self.assertIsNone(steps['steps'][3]['target']['args'])

    def test_malformed_inputs_are_rejected(self):
        for step in ({}, {'exports': False}, {'other': True}, {'prepare': {}}, {'prepare': {'name': 'f', 'labels': 'x'}}, {'prepare': {'name': 'f', 'stepLimit': -2}}, {'call': {}},
                     {'call': {'function': 'f', 'args': [1]}}, {'call': {'function': 'f', 'args': ['1'] * 7}}, {'call': {'function': 'f', 'args': [], 'clear': True}},
                     {'call': {'function': 'f', 'receiver': 1}}, {'call': {'function': 'f', 'set': [{'index': -1, 'value': '1'}]}}, {'host': {'function': 'f', 'message': 'Go'}},
                     {'exports': True, 'call': {'function': 'f'}}):
            with self.assertRaises(InvalidDocument, msg=step):
                prepare(self.with_steps(step))
        for changes in ({'seed': 2 ** 63}, {'seed': '1'}, {'other': 1}):
            with self.assertRaises(InvalidDocument):
                prepare(self.with_steps({'exports': True}, **changes))
        with self.assertRaises(InvalidDocument):
            prepare(self.with_steps())

    def test_every_line_counts(self):
        case = self.cases['call-computes']
        lines = list(case.expected['functions'])
        self.assertEqual('passed', compare(case, {'status': 'ok', 'functions': lines})[0])
        for wrong in (lines[:-1], [*lines, 'no exports'], lines[::-1]):
            self.assertEqual('failed', compare(case, {'status': 'ok', 'functions': wrong})[0])
        self.assertEqual('error', compare(case, {'status': 'error', 'detail': 'x'})[0])
        for wrong in ({'status': 'ok'}, {'status': 'ok', 'functions': []}, {'status': 'ok', 'functions': [1]}, {'status': 'other', 'functions': lines}, {'status': 'error', 'functions': lines}):
            with self.assertRaises(InvalidDocument):
                compare(case, wrong)


if __name__ == '__main__':
    unittest.main()
