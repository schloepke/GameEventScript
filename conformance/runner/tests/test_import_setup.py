# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
from types import SimpleNamespace
import unittest

from checks.import_setup import prepare
from core.corpus import InvalidDocument


def case(kind='compileError', **metadata):
    return SimpleNamespace(id='suite/case', kind=kind, metadata=metadata)


class ImportSetupTests(unittest.TestCase):
    def test_all_three_fields_are_present_once_one_is(self):
        self.assertIsNone(prepare(case()))
        self.assertEqual({'schemas': None, 'imports': [':A'], 'open': None}, prepare(case(imports=[':A'])))
        self.assertEqual({'schemas': ['x'], 'imports': [], 'open': []}, prepare(case(schemas=['x'], open=[])))

    def test_invalid_setups_are_rejected(self):
        for metadata in ({'schemas': []}, {'schemas': 'x'}, {'imports': [1]}, {'open': []}, {'imports': None}):
            with self.assertRaises(InvalidDocument, msg=str(metadata)):
                prepare(case(**metadata))
        with self.assertRaises(InvalidDocument):
            prepare(case(kind='valueApi', imports=[]))
        with self.assertRaises(InvalidDocument):
            prepare(case(schemas=['x'], handles={'schemas': ['y']}))


if __name__ == '__main__':
    unittest.main()
