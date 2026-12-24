# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import unittest
from checks import change_checks
from core.corpus import InvalidDocument
from runtime.host_actions import actions


def identity(raw):
    return raw


class ChangeCheckTests(unittest.TestCase):
    def test_decisions_take_plain_words_or_a_rejection(self):
        self.assertEqual({'Target': 'accept', 'Peer': {'reject': 'refused', 'detail': 'tooFast'}},
                         change_checks.decisions({'Target': 'accept', 'Peer': {'reject': 'refused', 'detail': 'tooFast'}},
                                                 change_checks.VALIDATOR_DECISIONS, 'validators'))
        for broken in ([], {'@Target': 'accept'}, {'target': 'accept'}, {'Target': 'later'}, {'Target': {'reject': 'none'}},
                       {'Target': {'reject': 'refused', 'detail': 'Too fast'}}, {'Target': {'reject': 'refused', 'extra': 1}}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.decisions(broken, change_checks.VALIDATOR_DECISIONS, 'validators')
        self.assertEqual('later', change_checks.decision('later', change_checks.PARTICIPANT_DECISIONS, 'participant'))

    def test_submit_and_answer_actions(self):
        request = {'author': 2, 'transaction': 11,
                   'operations': [{'verb': 'set', 'type': 'Target', 'entry': '@Target:3', 'path': 'strength', 'value': '7'},
                                  {'verb': 'removeAll', 'type': 'Target'}]}
        answer = {'id': 1, 'decision': {'reject': 'refused'}}
        self.assertEqual([{'operation': 'submitChangeRequest', 'target': request},
                          {'operation': 'answerChangeRequest', 'target': answer}],
                         actions([{'submitChangeRequest': request, 'expectResult': True},
                                  {'answerChangeRequest': answer, 'expectResult': False}], {'main'}, [], set()))
        for broken in ({'submitChangeRequest': {'author': 2, 'transaction': 1, 'operations': []}},
                       {'submitChangeRequest': {'author': 0, 'transaction': 1, 'operations': request['operations']}},
                       {'submitChangeRequest': {'author': 2, 'transaction': 1, 'operations': [{'verb': 'move', 'type': 'Target'}]}},
                       {'submitChangeRequest': {'author': 2, 'transaction': 1, 'operations': [{'verb': 'set', 'type': '@Target'}]}},
                       {'submitChangeRequest': {'author': 2, 'transaction': 1,
                                                'operations': [{'verb': 'set', 'type': 'Target', 'path': 'tags[0]'}]}},
                       {'submitChangeRequest': {'author': 2, 'transaction': 1,
                                                'operations': [{'verb': 'set', 'type': 'Target', 'value': 7}]}},
                       {'answerChangeRequest': {'id': 1, 'decision': 'later'}},
                       {'answerChangeRequest': {'id': -1, 'decision': 'accept'}}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                actions([broken], {'main'}, [], set())

    def test_paths_have_one_spelling_and_below_an_element_every_verb_a_base(self):
        for path, verb in (('card.bio', 'set'), ('tags[2]', 'set'), ('steps[3].badges[12]', 'add'), ('steps[3].tags', 'append')):
            change_checks.operation({'verb': verb, 'type': 'Target', 'entry': '@Target:3', 'path': path, 'value': '1', 'base': 'absent'})
        for path, verb in (('', 'set'), ('tags[01]', 'set'), ('tags[1][2]', 'set'), ('card.', 'set'), ('[1]', 'set'), ('Card', 'set'),
                           ('card.level', 'add'), ('tags[2]', 'add')):
            with self.subTest(path=path, verb=verb), self.assertRaises(InvalidDocument):
                change_checks.operation({'verb': verb, 'type': 'Target', 'entry': '@Target:3', 'path': path, 'value': '1', 'base': 'absent'})

    def test_answers_carry_a_reason_exactly_when_rejected(self):
        valid = [{'id': 0, 'author': 2, 'transaction': 1, 'status': 'rejected', 'reason': 'ownerLimit'},
                 {'id': 1, 'author': 2, 'transaction': 2, 'status': 'rejected', 'reason': 'refused', 'detail': 'tooFast'},
                 {'id': 2, 'author': 2, 'transaction': 3, 'status': 'applied'}]
        change_checks.validate({'changeAnswers': valid}, identity)
        for broken in ([{'id': 1, 'author': 2, 'transaction': 1, 'status': 'applied', 'reason': 'refused'}],
                       [{'id': 1, 'author': 2, 'transaction': 1, 'status': 'rejected'}],
                       [{'id': 1, 'author': 2, 'transaction': 1, 'status': 'applied', 'detail': 'tag'}],
                       [{'id': 1, 'author': 2, 'transaction': 1, 'status': 'pending'}]):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.validate({'changeAnswers': broken}, identity)

    def test_issues_name_ascending_operations_of_rejections(self):
        issues = [{'operation': 0, 'detail': 'nameEmpty'}, {'operation': 2}]
        self.assertEqual({'reject': 'refused', 'issues': issues},
                         change_checks.decision({'reject': 'refused', 'issues': issues}, change_checks.VALIDATOR_DECISIONS, 'validator'))
        change_checks.validate({'changeAnswers': [{'id': 1, 'author': 2, 'transaction': 1, 'status': 'rejected', 'reason': 'refused',
                                                   'issues': issues}],
                                'changeChecks': [{'status': 'rejected', 'reason': 'conflict', 'entries': [], 'issues': issues}]}, identity)
        for broken in ([], [{'operation': 1}, {'operation': 1}], [{'operation': 2}, {'operation': 0}], [{'operation': -1}],
                       [{'operation': 0, 'detail': 'Bad'}], [{'operation': 0, 'extra': 1}], [{'detail': 'a'}], {'operation': 0}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.issues(broken, 'answer')
        for broken in ({'changeAnswers': [{'id': 1, 'author': 2, 'transaction': 1, 'status': 'applied', 'issues': issues}]},
                       {'changeChecks': [{'status': 'accepted', 'entries': [], 'issues': issues}]}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.validate(broken, identity)

    def test_native_decisions_name_issues_at_places(self):
        places = [{'entry': '@Target:3', 'path': 'card.displayName', 'detail': 'empty'}, {'entry': '@Target:3'}]
        decided = change_checks.decisions({'Target': {'reject': 'refused', 'issues': places}}, change_checks.VALIDATOR_DECISIONS, 'validators')
        self.assertEqual(places, decided['Target']['issues'])
        for broken in ([{'entry': 'Target:3'}], [{'entry': '@Target:3', 'path': 'tags[0]'}], [{'entry': '@Target:3', 'detail': 'Bad'}],
                       [{'entry': '@Target:3', 'operation': 0}], [{'entry': '@Target:3'}, {'operation': 0}]):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.decisions({'Target': {'reject': 'refused', 'issues': broken}}, change_checks.VALIDATOR_DECISIONS, 'validators')
        # Answers and checks keep naming operations.
        with self.assertRaises(InvalidDocument):
            change_checks.issues(places, 'answer')

    def test_proposals_list_entries_with_distinct_fields(self):
        entry = {'entry': '@Target:3', 'current': 'a', 'proposed': 'b', 'fields': ['strength']}
        change_checks.validate({'changeProposals': [{'id': 1, 'author': 4, 'transaction': 9, 'entries': [entry]}]}, identity)
        for broken in ({'id': 1, 'author': 4, 'transaction': 9, 'entries': []},
                       {'id': 0, 'author': 4, 'transaction': 9, 'entries': [entry]},
                       {'id': 1, 'author': 4, 'transaction': 9, 'entries': [dict(entry, fields=['a', 'a'])]},
                       {'id': 1, 'author': 4, 'transaction': 9, 'entries': [{'entry': '@Target:3', 'current': 'a', 'fields': []}]}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.validate({'changeProposals': [broken]}, identity)

    def test_checks_carry_a_reason_or_entries(self):
        entry = {'entry': '@Target:3', 'current': 'a', 'proposed': 'b', 'fields': ['strength']}
        change_checks.validate({'changeChecks': [{'status': 'accepted', 'entries': [entry]}, {'status': 'accepted', 'entries': []},
                                                 {'status': 'rejected', 'reason': 'conflict', 'entries': []}]}, identity)
        for broken in ({'status': 'accepted', 'reason': 'conflict', 'entries': []},
                       {'status': 'rejected', 'entries': []},
                       {'status': 'rejected', 'reason': 'conflict', 'entries': [entry]},
                       {'status': 'rejected', 'reason': 'later', 'entries': []},
                       {'status': 'applied', 'entries': []},
                       {'status': 'accepted'},
                       {'status': 'accepted', 'entries': [], 'extra': 1}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.validate({'changeChecks': [broken]}, identity)
        self.assertEqual([{'operation': 'checkChangeRequest', 'target': {'author': 2, 'transaction': 1, 'operations': [
            {'verb': 'removeAll', 'type': 'Target'}]}}],
            actions([{'checkChangeRequest': {'author': 2, 'transaction': 1, 'operations': [{'verb': 'removeAll', 'type': 'Target'}]},
                      'expectResult': True}], {'main'}, [], set()))

    def test_routes_and_sends(self):
        self.assertEqual({'Target': 'north'}, change_checks.routes({'Target': 'north'}))
        for broken in ([], {'@Target': 'north'}, {'Target': 'North'}, {'Target': 3}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.routes(broken)
        sent = {'id': 2, 'route': 'north', 'operations': [{'verb': 'set', 'type': 'Target', 'entry': '@Target:3', 'path': 'strength', 'value': 7},
                                                          {'verb': 'remove', 'type': 'Target', 'projection': 'Named', 'entry': '@Target:4'}]}
        change_checks.validate({'changeSends': [sent]}, identity)
        for broken in (dict(sent, id=0), dict(sent, route='North'), dict(sent, operations=[]),
                       dict(sent, operations=[{'verb': 'set', 'type': 'Target', 'entry': '@Target:3'}]),
                       dict(sent, operations=[{'verb': 'remove', 'type': 'Target', 'entry': '@Target:3', 'value': 1}]),
                       dict(sent, operations=[{'verb': 'remove', 'type': 'Target', 'projection': ':Named', 'entry': '@Target:3'}])):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.validate({'changeSends': [broken]}, identity)
        self.assertEqual({'reject': 'unreachable'}, change_checks.receive_action({'id': 2, 'decision': {'reject': 'unreachable'}}))
        with self.assertRaises(InvalidDocument):
            change_checks.receive_action({'id': 2, 'decision': 'later'})

    def test_bases_and_overwrite(self):
        for raw in ('absent', 'bytes:', 'bytes:2a', 'bytes:0102030405060708', 'hash:c78c9e1549f60040'):
            with self.subTest(raw=raw):
                change_checks.request({'author': 2, 'transaction': 1, 'operations': [{'verb': 'set', 'type': 'Target', 'base': raw}]})
        change_checks.request({'author': 2, 'transaction': 1, 'overwrite': True, 'operations': [{'verb': 'remove', 'type': 'Target'}]})
        for broken in ({'verb': 'set', 'type': 'Target', 'base': 'bytes:010203040506070809'},
                       {'verb': 'set', 'type': 'Target', 'base': 'bytes:2A'},
                       {'verb': 'set', 'type': 'Target', 'base': 'hash:c78c'},
                       {'verb': 'set', 'type': 'Target', 'base': 'none'},
                       {'verb': 'add', 'type': 'Target', 'base': 'absent'}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.request({'author': 2, 'transaction': 1, 'operations': [broken]})
        with self.assertRaises(InvalidDocument):
            change_checks.request({'author': 2, 'transaction': 1, 'overwrite': False, 'operations': [{'verb': 'remove', 'type': 'Target'}]})
        sent = {'id': 2, 'route': 'north', 'overwrite': True, 'operations': [{'verb': 'remove', 'type': 'Target', 'entry': '@Target:4', 'base': 'absent'}]}
        change_checks.validate({'changeSends': [sent]}, identity)
        with self.assertRaises(InvalidDocument):
            change_checks.validate({'changeSends': [dict(sent, overwrite=False)]}, identity)

    def test_keys(self):
        change_checks.request({'author': 2, 'transaction': 1, 'key': "'order-1'", 'operations': [{'verb': 'remove', 'type': 'Target'}]})
        for broken in ('', 7, None):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.request({'author': 2, 'transaction': 1, 'key': broken, 'operations': [{'verb': 'remove', 'type': 'Target'}]})
        sent = {'id': 2, 'route': 'north', 'key': {'type': ':Text', 'value': 'order-1'},
                'operations': [{'verb': 'remove', 'type': 'Target', 'entry': '@Target:4'}]}
        self.assertEqual([sent], change_checks.sends([sent], identity))

    def test_compare_checks_only_expected_channels(self):
        seen = []
        observation = {'changeAnswers': [{'id': 1, 'author': 2, 'transaction': 1, 'status': 'applied'}], 'changeProposals': [], 'changeChecks': [], 'changeSends': [], 'compensations': [], 'subscriptions': [], 'storeChanges': [], 'sourceWatches': [], 'rootRules': [], 'loadOrphans': [], 'leases': [], 'commits': []}
        change_checks.compare({}, observation, identity, lambda *args: seen.append(args))
        self.assertEqual([], seen)
        change_checks.compare({'changeAnswers': []}, observation, identity, lambda *args: seen.append(args))
        self.assertEqual([('/changeAnswers', [], observation['changeAnswers'])], seen)
        with self.assertRaises(InvalidDocument):
            change_checks.compare({}, {'changeAnswers': None, 'changeProposals': [], 'changeChecks': [], 'changeSends': [], 'compensations': [], 'subscriptions': [], 'storeChanges': [], 'sourceWatches': [], 'rootRules': [], 'loadOrphans': [], 'leases': [], 'commits': []}, identity, lambda *args: None)


    def test_root_rules_and_load_orphans(self):
        rules = [{'type': 'Badge', 'root': 'Account'}]
        orphans = [{'entry': '@Badge:1:2', 'line': 3, 'column': 5}, {'entry': '@Badge:1:3'}]
        self.assertEqual(rules, change_checks.root_rules(rules))
        self.assertEqual(orphans, change_checks.load_orphans(orphans))
        for broken in ({'type': 'Badge'}, {'type': '@Badge', 'root': 'Account'}, {'type': 'Badge', 'root': 'Account', 'id': 1}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.root_rules([broken])
        for broken in ({'entry': 'Badge:1'}, {'entry': '@Badge:1', 'line': 3}, {'entry': '@Badge:1', 'line': 0, 'column': 1}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.load_orphans([broken])

    def test_subscriptions(self):
        items = [{'event': 'subscribe', 'route': 'owner', 'type': 'Unit', 'target': '@Unit'},
                 {'event': 'unsubscribe', 'route': 'owner', 'type': 'Unit', 'target': '@Unit:3'},
                 {'event': 'subscribe', 'route': 'owner', 'type': 'Unit', 'target': '@Unit:3(:Named)'},
                 {'event': 'refuse', 'route': 'owner', 'type': 'Unit', 'target': '@Unit(:Named)'}]
        self.assertEqual(items, change_checks.subscriptions(items))
        for broken in ({'event': 'watch', 'route': 'owner', 'type': 'Unit', 'target': '@Unit'},
                       {'event': 'subscribe', 'route': 'Owner', 'type': 'Unit', 'target': '@Unit'},
                       {'event': 'subscribe', 'route': 'owner', 'type': 'Unit', 'target': '@Other:3'},
                       {'event': 'subscribe', 'route': 'owner', 'type': 'Unit', 'target': '@Other(:Named)'},
                       {'event': 'subscribe', 'route': 'owner', 'type': 'Unit', 'target': '@Unit(Named)'},
                       {'event': 'subscribe', 'route': 'owner', 'type': 'Unit', 'target': '@Unit', 'id': 1}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.subscriptions([broken])
        with self.assertRaises(InvalidDocument):
            change_checks.subscriptions(None)

    def test_store_changes_and_source_watches(self):
        changes = [{'type': 'Unit', 'created': ['@Unit:1'], 'changed': [], 'removed': ['@Unit:2']}]
        self.assertEqual(changes, change_checks.store_changes(changes))
        for broken in ({'type': 'Unit', 'created': [], 'changed': []},
                       {'type': '@Unit', 'created': [], 'changed': [], 'removed': []},
                       {'type': 'Unit', 'created': ['@Other:1'], 'changed': [], 'removed': []},
                       {'type': 'Unit', 'created': 'x', 'changed': [], 'removed': []}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.store_changes([broken])
        watches = [{'type': 'Unit', 'watched': True, 'handles': None}, {'type': 'Unit', 'watched': False, 'handles': []},
                   {'type': 'Unit', 'watched': True, 'handles': ['@Unit:3']}]
        self.assertEqual(watches, change_checks.source_watches(watches))
        for broken in ({'type': 'Unit', 'watched': 1, 'handles': None}, {'type': 'Unit', 'watched': True},
                       {'type': 'Unit', 'watched': True, 'handles': ['@Other:3']}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.source_watches([broken])
        with self.assertRaises(InvalidDocument):
            change_checks.store_changes(None)

    def test_commits(self):
        change = {'kind': 'changed', 'entry': '@Unit:1', 'state': {'type': ':Unit', 'entries': []}, 'revision': 3}
        removal = {'kind': 'removed', 'entry': '@Unit:2', 'state': {'type': ':Nothing'}, 'revision': 0}
        commit = {'kind': 'block', 'id': 1, 'author': 0, 'types': ['Unit'], 'changes': [change, removal]}
        self.assertEqual([commit], change_checks.commits([commit], identity))
        for broken in ({'kind': 'reset'}, {'id': 0}, {'author': -1}, {'types': []}, {'types': ['@Unit']}, {'types': ['Unit', 'Unit']}, {'changes': []}, {'document': ''},
                       {'changes': [{**change, 'kind': 'removed'}]}, {'changes': [{**removal, 'kind': 'created'}]}, {'changes': [{**change, 'entry': 'Unit:1'}]},
                       {'changes': [{**change, 'revision': -1}]}, {'changes': [{'kind': 'changed', 'entry': '@Unit:1', 'revision': 3}]}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.commits([{**commit, **broken}], identity)
        with self.assertRaises(InvalidDocument):
            change_checks.commits(None, identity)

    def test_compensations_and_actions(self):
        items = [{'event': 'compensate', 'id': 3, 'route': 'owner', 'type': 'Unit'},
                 {'event': 'answered', 'author': 2, 'transaction': 7},
                 {'event': 'answered', 'author': 2, 'transaction': 8, 'reason': 'expired'},
                 {'event': 'failed', 'id': 3, 'reason': 'conflict'}]
        self.assertEqual(items, change_checks.compensations(items))
        for broken in ({'event': 'failed', 'id': 3}, {'event': 'failed', 'id': 3, 'reason': 'refused'},
                       {'event': 'answered', 'author': 2, 'transaction': 7, 'status': 'applied'}, {'event': 'other'}):
            with self.subTest(broken=broken), self.assertRaises(InvalidDocument):
                change_checks.compensations([broken])
        change_checks.compensate_action({'author': 2, 'transaction': 7, 'type': 'Unit'})
        change_checks.compensation_answer_action({'id': 3})
        change_checks.compensation_answer_action({'id': 3, 'reason': 'notFound'})
        with self.assertRaises(InvalidDocument):
            change_checks.compensate_action({'author': 2, 'transaction': 7, 'type': '@Unit'})
        with self.assertRaises(InvalidDocument):
            change_checks.compensation_answer_action({'id': 3, 'reason': 'none'})


if __name__ == '__main__':
    unittest.main()
