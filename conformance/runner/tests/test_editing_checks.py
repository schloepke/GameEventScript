# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import copy
import unittest
from pathlib import Path
from core.corpus import InvalidDocument, read_corpus
from checks.editing_checks import compare, prepare
from core.runner import requests, verify
from main import incomplete

SUITES = Path(__file__).resolve().parents[3] / 'conformance/suites/editing'


class EditingChecksTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.cases = {case.id.split('/', 1)[1]: case for case in read_corpus(sorted(SUITES.glob('*.md')))}

    def editable(self, questions, answers, source='let a be 1\nlet b be a\n'):
        case = copy.deepcopy(self.cases['names-in-scope'])
        case.sources[0]['text'] = source
        case.metadata['editing'] = {'questions': questions}
        case.expected = {'gesBlock': 'expect', 'answers': answers}
        return case

    def item(self, label, **fields):
        return {'label': label, 'insert': label, 'snippet': None, 'detail': None, 'kind': 'variable', **fields}

    def test_a_run_is_complete_without_the_capabilities_that_an_environment_omits(self):
        passed, skipped = {'status': 'passed'}, {'status': 'skipped', 'missingCapabilities': ['editing']}
        self.assertFalse(incomplete({'cases': [passed]}, []))
        self.assertTrue(incomplete({'cases': [passed, skipped]}, []))
        self.assertFalse(incomplete({'cases': [passed, skipped]}, ['editing']))
        self.assertTrue(incomplete({'cases': [{'status': 'skipped', 'missingCapabilities': ['editing', 'temporal']}]}, ['editing']))
        self.assertTrue(incomplete({'cases': [{'status': 'skipped'}]}, ['editing']))

    def test_the_corpus_inputs_reach_the_adapter_without_expectations(self):
        request = requests(list(self.cases.values()))['cases']
        self.assertEqual(62, len(request))
        for case in request:
            self.assertEqual({'id', 'kind', 'sources', 'compile', 'requires', 'api', 'schemas', 'imports', 'open'}, set(case) | {'schemas', 'imports', 'open'})
            self.assertEqual({'documents', 'questions'}, set(case['api']))
            self.assertEqual(['editing'], case['requires']['optional'])
        undeclared = copy.deepcopy(self.cases['names-in-scope'])
        del undeclared.metadata['requires']
        with self.assertRaises(InvalidDocument):
            requests([undeclared])

    def test_a_port_without_the_capability_skips_the_cases(self):
        case = self.cases['names-in-scope']
        request = requests([case])
        observed = {'formatVersion': 1, 'requestDigest': request['requestDigest'], 'implementation': {'id': 'fixture', 'version': '1'}, 'capabilities': ['compiler'], 'observations': {}}
        self.assertEqual('skipped', verify([case], observed)['results'][0]['status'])

    def test_a_place_is_an_offset_in_utf16_units(self):
        name = self.cases['names-in-scope'].sources[0]['name']
        case = self.editable([{'hover': 'be |a'}, {'completion': '|let b', 'in': name}], [{'none': True}, {'items': []}], 'let \U0001F600 be 1\nlet b be a\n')
        self.assertEqual([{'ask': 'hover', 'source': name, 'offset': 21}, {'ask': 'completion', 'source': name, 'offset': 12}], prepare(case)['questions'])

    def test_malformed_inputs_are_rejected(self):
        for question in ({}, {'hover': 'be a'}, {'hover': 'b|e |a'}, {'hover': '|'}, {'hover': 'l|et'}, {'hover': 'nowhe|re'}, {'hover': 1}, {'hover': 'be |a', 'uses': 'be |a'}, {'hover': 'be |a', 'in': 'other'}, {'rename': 'be |a'}):
            with self.assertRaises(InvalidDocument, msg=question):
                prepare(self.editable([question], [{'none': True}]))
        for answers in ([], [{'none': True}] * 2, [{}], [{'none': False}], [{'none': True, 'text': 'a'}], [{'items': []}], [{'text': 1}]):
            with self.assertRaises(InvalidDocument, msg=answers):
                prepare(self.editable([{'hover': 'be |a'}], answers))
        for answer in ({'items': 'a'}, {'has': [1]}, {'inserts': ['a']}, {'replaces': 1}, {'places': []}):
            with self.assertRaises(InvalidDocument, msg=answer):
                prepare(self.editable([{'completion': 'be |a'}], [answer]))

    def test_a_completion_compares_what_the_answer_names(self):
        observed = {'status': 'ok', 'answers': [{'replaces': 'a', 'items': [self.item('a'), self.item('b', snippet='b(${1:x})')]}]}
        for answer, status in (({'items': ['a', 'b']}, 'passed'), ({'items': ['b', 'a']}, 'failed'), ({'items': ['a']}, 'failed'), ({'first': ['a']}, 'passed'), ({'first': ['b']}, 'failed'), ({'has': ['b']}, 'passed'),
                               ({'has': ['c']}, 'failed'), ({'lacks': ['c']}, 'passed'), ({'lacks': ['b']}, 'failed'), ({'replaces': 'a'}, 'passed'), ({'replaces': ''}, 'failed'), ({'snippets': {'b': 'b(${1:x})'}}, 'passed'),
                               ({'snippets': {'a': 'a'}}, 'failed'), ({'kinds': {'a': 'variable'}}, 'passed'), ({'inserts': {'c': 'c'}}, 'failed')):
            self.assertEqual(status, compare(self.editable([{'completion': 'be |a'}], [answer]), observed)[0], answer)
        twice = {'status': 'ok', 'answers': [{'replaces': '', 'items': [self.item('a'), self.item('a')]}]}
        self.assertEqual('failed', compare(self.editable([{'completion': 'be |a'}], [{'has': ['a']}]), twice)[0])

    def test_hovers_and_places(self):
        hover = {'text': 'let a be 1', 'type': ':Number', 'owner': None, 'comment': None}
        for answer, actual, status in (({'text': 'let a be 1'}, hover, 'passed'), ({'text': 'let a be 1', 'type': ':Text'}, hover, 'failed'), ({'comment': 'x'}, hover, 'failed'), ({'none': True}, None, 'passed'), ({'none': True}, hover, 'failed'),
                                       ({'text': 'a'}, None, 'failed')):
            self.assertEqual(status, compare(self.editable([{'hover': 'be |a'}], [answer]), {'status': 'ok', 'answers': [actual]})[0], answer)
        for places, status in ((['script.ges:1:5'], 'passed'), ([], 'failed'), (['script.ges:1:5', 'script.ges:2:1'], 'failed')):
            self.assertEqual(status, compare(self.editable([{'definition': 'be |a'}], [{'places': ['script.ges:1:5']}]), {'status': 'ok', 'answers': [places]})[0], places)

    def test_malformed_observations_are_rejected(self):
        case = self.editable([{'completion': 'be |a'}], [{'items': []}])
        self.assertEqual('error', compare(case, {'status': 'error', 'detail': 'x'})[0])
        for observed in ({'status': 'ok'}, {'status': 'ok', 'answers': []}, {'status': 'other', 'answers': [None]}, {'status': 'ok', 'answers': [{'items': []}]}, {'status': 'ok', 'answers': [{'replaces': '', 'items': [{'label': 'a'}]}]},
                         {'status': 'ok', 'answers': [{'replaces': '', 'items': [self.item('a', kind='other')]}]}):
            with self.assertRaises(InvalidDocument, msg=observed):
                compare(case, observed)


if __name__ == '__main__':
    unittest.main()
