# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import copy
import unittest
from pathlib import Path
from core.corpus import InvalidDocument, read_corpus
from checks.formatting_checks import compare, prepare
from core.runner import requests

SUITES = Path(__file__).resolve().parents[3] / 'conformance/suites/formatting'
NO_OPTIONS = {'indentStyle': None, 'endOfLine': None, 'indentSize': None, 'tabWidth': None, 'maxLineLength': None, 'insertFinalNewline': None}


class FormattingChecksTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.cases = {case.id: case for case in read_corpus(sorted(SUITES.glob('*.md')))}

    def case(self, text='a', expected=None, **formatting):
        case = copy.deepcopy(self.cases['formatting.documents/empty'])
        case.metadata['formatting'] = {'language': 'gesd', 'text': text, **formatting}
        case.expected = {'gesBlock': 'expect', **({'formatted': 'b'} if expected is None else expected)}
        return case

    def test_the_corpus_sends_both_texts_and_no_expectation(self):
        request = requests(list(self.cases.values()))['cases']
        self.assertEqual(65, len(request))
        for case in request:
            self.assertEqual(['formatting'], case['requires']['optional'])
            self.assertEqual([], case['sources'])
            self.assertEqual({'language', 'options', 'texts'}, set(case['api']))
        blocks = {case['id']: case['api'] for case in request}['formatting.scripts/blocks']
        self.assertEqual(('ges', NO_OPTIONS, 2), (blocks['language'], blocks['options'], len(blocks['texts'])))
        self.assertTrue(all(text.endswith('}\n') for text in blocks['texts']))
        undeclared = copy.deepcopy(self.cases['formatting.scripts/blocks'])
        del undeclared.metadata['requires']
        with self.assertRaises(InvalidDocument):
            requests([undeclared])

    def test_what_a_case_expects(self):
        self.assertEqual(['a', 'b'], prepare(self.case())['texts'])
        self.assertEqual(['a'], prepare(self.case(expected={'formatted': False}))['texts'])
        self.assertEqual(['a'], prepare(self.case(expected={'errors': [{'code': 'x', 'line': 1, 'column': 1}]}))['texts'])
        for expected in ({}, {'formatted': True}, {'formatted': 1}, {'formatted': False, 'errors': [{'code': 'x', 'line': 1, 'column': 1}]}, {'errors': []}, {'errors': [{'code': 'x'}]}, {'errors': [{'code': 'x', 'line': 0, 'column': 1}]}):
            with self.assertRaises(InvalidDocument, msg=expected):
                prepare(self.case(expected=expected))
        same = copy.deepcopy(self.cases['formatting.scripts/blocks'])
        same.sources[1]['text'] = same.sources[0]['text']
        with self.assertRaises(InvalidDocument):
            prepare(same)

    def test_options_are_checked(self):
        self.assertEqual({**NO_OPTIONS, 'indentSize': 3, 'insertFinalNewline': False}, prepare(self.case(options={'indentSize': 3, 'insertFinalNewline': False}))['options'])
        for options in ({'indentSize': 0}, {'indentSize': True}, {'indentStyle': 'tabs'}, {'endOfLine': '\n'}, {'insertFinalNewline': 'no'}, {'width': 1}):
            with self.assertRaises(InvalidDocument, msg=options):
                prepare(self.case(options=options))
        with self.assertRaises(InvalidDocument):
            prepare(self.case(language='gesa'))

    def test_both_results_have_to_be_the_expected_text(self):
        case = self.case()
        for texts, status in ((['b', 'b'], 'passed'), (['b', 'c'], 'failed'), (['a', 'b'], 'failed')):
            self.assertEqual(status, compare(case, {'status': 'ok', 'results': [{'text': text} for text in texts]})[0])
        errors = [{'code': 'x', 'line': 1, 'column': 2}]
        broken = self.case(expected={'errors': errors})
        self.assertEqual('passed', compare(broken, {'status': 'ok', 'results': [{'errors': errors}]})[0])
        self.assertEqual('failed', compare(broken, {'status': 'ok', 'results': [{'errors': errors * 2}]})[0])
        self.assertEqual('failed', compare(broken, {'status': 'ok', 'results': [{'text': 'a'}]})[0])
        self.assertEqual('error', compare(case, {'status': 'error', 'detail': ''})[0])
        for observed in ({'status': 'ok', 'results': []}, {'status': 'ok', 'results': [{}, {}]}, {'status': 'ok', 'results': [{'text': 1}, {'text': 'b'}]}, {'status': 'ok'}):
            with self.assertRaises(InvalidDocument, msg=observed):
                compare(case, observed)


if __name__ == '__main__':
    unittest.main()
