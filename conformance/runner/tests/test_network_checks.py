# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
import copy
import unittest
from pathlib import Path
from core.corpus import InvalidDocument, read_corpus
from checks.network_checks import compare, prepare, text_ids


class NetworkInputTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cases = read_corpus(sorted((Path(__file__).resolve().parents[3] / 'conformance/suites').rglob('*.md')))
        cls.cases = {c.id.rsplit('/', 1)[-1]: c for c in cases if c.kind == 'networkApi'}

    def case(self, name, optional=None, **changes):
        case = copy.deepcopy(self.cases[name])
        case.metadata['networkApi'].update(changes)
        if optional is not None:
            case.metadata['requires'] = {'optional': list(optional)}
        return case

    def test_defaults_reach_the_adapter(self):
        request = prepare(self.cases['handshake-loopback'])
        self.assertEqual('loopback', request['link'])
        self.assertEqual(request['sources'], request['clientSources'])
        self.assertEqual(request['options'], request['clientOptions'])
        self.assertEqual({'action': 'accept'}, request['steps'][1])
        self.assertEqual({'action': 'send', 'side': 'client', 'route': 0, 'payload': {'hex': '05'}}, request['steps'][3])
        link = prepare(self.cases['simulated-link'])['link']
        self.assertEqual({'seed': 7, 'latencyMicroseconds': 20000, 'jitterMicroseconds': 10000, 'lossPerMille': 0,
                          'duplicatePerMille': 0, 'reorder': False}, link)

    def test_datagram_steps_reach_the_adapter(self):
        key = '00' * 32
        steps = prepare(self.case('handshake-loopback', optional=['network-datagram'], steps=[
            {'deliver': {'side': 'server', 'packets': [1, 0, 0]}},
            {'cookie': {'key': key, 'windowMicroseconds': 10, 'now': -5, 'address': '7f000001', 'packet': 0}},
            {'cookie': {'key': key, 'windowMicroseconds': 10, 'now': 0, 'address': '', 'bytes': '01'}}]))['steps']
        self.assertEqual({'action': 'deliver', 'side': 'server', 'packets': [1, 0, 0]}, steps[0])
        self.assertEqual({'action': 'cookie', 'key': key, 'windowMicroseconds': 10, 'now': -5, 'address': '7f000001', 'packet': 0}, steps[1])
        self.assertEqual('01', steps[2]['bytes'])
        for step in ({'deliver': {'side': 'server'}}, {'deliver': {'side': 'server', 'packets': [-1]}},
                     {'cookie': {'key': key, 'windowMicroseconds': 10, 'now': 0, 'address': ''}},
                     {'cookie': {'key': key, 'windowMicroseconds': 10, 'now': 0, 'address': '', 'bytes': '', 'packet': 0}}):
            with self.assertRaises(InvalidDocument, msg=step):
                prepare(self.case('handshake-loopback', steps=[step]))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('handshake-loopback', link={'seed': 1, 'reorder': 1}))

    def test_topic_steps_reach_the_adapter(self):
        steps = prepare(self.case('handshake-loopback', steps=[
            {'subscribe': {'side': 'server', 'route': 2}},
            {'publish': {'side': 'server', 'route': 2, 'payload': '0500'}},
            {'unsubscribe': {'side': 'server', 'route': 2}}]))['steps']
        self.assertEqual([{'action': 'subscribe', 'side': 'server', 'route': 2},
                          {'action': 'publish', 'side': 'server', 'route': 2, 'payload': {'hex': '0500'}},
                          {'action': 'unsubscribe', 'side': 'server', 'route': 2}], steps)

    def test_server_end_cases_reach_the_adapter(self):
        request = prepare(self.cases['server-end-subscribe-replays'])
        self.assertEqual({'subscribeAll': False}, request['serverEnd'])
        self.assertNotIn('serverEnd', prepare(self.cases['handshake-loopback']))
        self.assertIs(True, prepare(self.cases['decoded-messages'])['serverEnd']['values'])
        steps = prepare(self.case('server-end-unpublished', steps=[{'unpublish': {'side': 'server', 'route': 0}}]))['steps']
        self.assertEqual([{'action': 'unpublish', 'side': 'server', 'route': 0}], steps)
        end = {'subscribeAll': True}
        for changes in ({'serverEnd': {}}, {'serverEnd': {'subscribeAll': 1}}, {'serverEnd': {'subscribeAll': True, 'clients': 2}},
                        {'serverEnd': {'subscribeAll': True, 'values': 1}},
                        {'serverEnd': end, 'link': 'loopback'}, {'serverEnd': end, 'steps': [{'accept': True}]},
                        {'serverEnd': end, 'steps': [{'fetch': {'side': 'client', 'type': 'Unit'}}]},
                        {'serverEnd': end, 'steps': [{'unpublish': {'side': 'client', 'route': 0}}]}):
            with self.subTest(changes=changes), self.assertRaises(InvalidDocument):
                prepare(self.case('server-end-unpublished', **changes))
        # Without a server end, an unpublish step and the capability are document errors.
        with self.assertRaises(InvalidDocument):
            prepare(self.case('handshake-loopback', steps=[{'unpublish': {'side': 'server', 'route': 0}}]))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('server-end-unpublished', optional=[]))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('handshake-loopback', optional=['network-server-end']))

    def test_resume_cases_reach_the_adapter(self):
        request = prepare(self.cases['replay-message'])
        self.assertEqual({'subscribeAll': True, 'resume': True}, request['serverEnd'])
        self.assertIn('clientEnd', request)
        self.assertEqual(10000000, request['options']['resumeWindowMicroseconds'])
        self.assertEqual(0, prepare(self.cases['max-suspended'])['serverEnd']['maxSuspended'])
        # A resume window or a resuming server end needs the capability; a case without them must not claim it.
        optional = list(self.cases['replay-message'].metadata['requires']['optional'])
        without = [name for name in optional if name != 'network-resume']
        with self.assertRaises(InvalidDocument):
            prepare(self.case('replay-message', optional=without))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('server-end-unpublished', optional=['network-server-end', 'network-resume']))
        for end in ({'subscribeAll': True, 'resume': 1}, {'subscribeAll': True, 'maxSuspended': '2'}):
            with self.subTest(end=end), self.assertRaises(InvalidDocument):
                prepare(self.case('replay-message', serverEnd=end))
        # With a client end, a server end may use a link but no accept, refuse or cookie step.
        with self.assertRaises(InvalidDocument):
            prepare(self.case('replay-message', steps=[{'accept': True}]))

    def test_tick_steps_reach_the_adapter(self):
        steps = prepare(self.case('handshake-loopback', steps=[
            {'beginTick': 'server'}, {'include': {'side': 'server', 'route': 1}}, {'endTick': 'server'}]))['steps']
        self.assertEqual([{'action': 'beginTick', 'side': 'server'},
                          {'action': 'include', 'side': 'server', 'route': 1},
                          {'action': 'endTick', 'side': 'server'}], steps)
        for step in ({'beginTick': {'side': 'server'}}, {'include': {'side': 'server'}},
                     {'include': {'side': 'server', 'route': 1, 'payload': '00'}}):
            with self.assertRaises(InvalidDocument, msg=step):
                prepare(self.case('handshake-loopback', steps=[step]))

    def test_transfer_steps_and_options_reach_the_adapter(self):
        request = prepare(self.case('handshake-loopback', options={'maxTransferBytes': 4, 'deflateTransfers': False}, steps=[
            {'cancel': {'side': 'server', 'route': 3, 'id': 0}},
            {'cancel': {'side': 'server', 'route': 3, 'id': 1, 'code': 'game.stale'}}]))
        self.assertEqual({'maxTransferBytes': 4, 'deflateTransfers': False, 'clientSecurity': 'none', 'serverSecurity': 'none'}, request['options'])
        self.assertEqual([{'action': 'cancel', 'side': 'server', 'route': 3, 'id': 0},
                          {'action': 'cancel', 'side': 'server', 'route': 3, 'id': 1, 'code': 'game.stale'}], request['steps'])
        for step in ({'cancel': {'side': 'server', 'route': 3}}, {'cancel': {'side': 'server', 'route': 3, 'id': '0'}},
                     {'cancel': {'side': 'server', 'route': 3, 'id': 0, 'code': 1}},
                     {'cancel': {'side': 'server', 'route': 3, 'id': 0, 'payload': '00'}}):
            with self.assertRaises(InvalidDocument, msg=step):
                prepare(self.case('handshake-loopback', steps=[step]))
        for options in ({'deflateTransfers': 1}, {'maxTransferBytes': True}, {'maxTransferBytes': -1}):
            with self.assertRaises(InvalidDocument, msg=options):
                prepare(self.case('handshake-loopback', options=options))

    def test_security_options_reach_the_adapter(self):
        key = '01' * 32
        request = prepare(self.case('handshake-loopback', optional=['network-encryption'], options={'serverSecurity': 'key', 'key': key, 'testKeySeed': 2 ** 64 - 1},
                                    clientOptions={'clientSecurity': 'pinned', 'serverPublicKey': key, 'testKeySeed': 0}))
        self.assertEqual({'serverSecurity': 'key', 'key': key, 'testKeySeed': 2 ** 64 - 1, 'clientSecurity': 'none'}, request['options'])
        self.assertEqual({'clientSecurity': 'pinned', 'serverPublicKey': key, 'testKeySeed': 0, 'serverSecurity': 'none'}, request['clientOptions'])
        defaults = prepare(self.cases['handshake-loopback'])['options']
        self.assertEqual(('none', 'none'), (defaults['clientSecurity'], defaults['serverSecurity']))
        self.assertEqual('development', prepare(self.case('handshake-loopback', optional=['network-encryption'], clientOptions={'clientSecurity': 'development'}))['clientOptions']['clientSecurity'])
        for options in ({'minimumSecurity': 'none'}, {'clientSecurity': 'verified'}, {'serverSecurity': 'encrypted'}, {'clientSecurity': 1},
                        {'clientSecurity': 'pinned'}, {'serverSecurity': 'key'}, {'key': '01' * 32}, {'serverPublicKey': '01' * 32},
                        {'clientSecurity': 'development', 'serverPublicKey': '01' * 32},
                        {'serverSecurity': 'key', 'key': '01' * 31}, {'serverSecurity': 'key', 'key': 'zz' * 32},
                        {'clientSecurity': 'pinned', 'serverPublicKey': 1}, {'testKeySeed': -1}, {'testKeySeed': 2 ** 64}, {'testKeySeed': True}):
            with self.assertRaises(InvalidDocument, msg=options):
                prepare(self.case('handshake-loopback', options=options))

    def test_store_steps_reach_the_adapter(self):
        request = prepare(self.case('handshake-loopback', options={'maxStoreBytes': 64}, steps=[
            {'own': {'side': 'server', 'type': 'Unit', 'objects': [{'id': 'a.b', 'state': ':Unit(hp: 1)', 'revision': 3},
                                                                    {'id': 4, 'part': 'x', 'state': 'nothing', 'visible': False},
                                                                    {'id': 5, 'state': 'nothing', 'visibleIf': 'admin'}]}},
            {'fetch': {'side': 'client', 'type': 'Unit'}},
            {'resolve': {'side': 'client', 'handles': [{'type': 'Unit', 'id': 'a.b'}, {'type': 'Unit', 'id': -1, 'part': 2}]}},
            {'read': {'side': 'client', 'type': 'Unit'}}]))
        self.assertEqual(64, request['options']['maxStoreBytes'])
        steps = request['steps']
        self.assertEqual('own', steps[0]['action'])
        self.assertEqual(3, len(steps[0]['objects']))
        self.assertEqual('admin', steps[0]['objects'][2]['visibleIf'])
        self.assertEqual({'action': 'fetch', 'side': 'client', 'type': 'Unit', 'module': ''}, steps[1])
        self.assertEqual({'action': 'resolve', 'side': 'client', 'handles': [{'type': 'Unit', 'id': 'a.b'}, {'type': 'Unit', 'id': -1, 'part': 2}]}, steps[2])
        self.assertEqual({'action': 'read', 'side': 'client', 'type': 'Unit'}, steps[3])
        for step in ({'own': {'side': 'server', 'type': 'Unit'}},
                     {'own': {'side': 'server', 'type': 'Unit', 'objects': [{'id': 1}]}},
                     {'own': {'side': 'server', 'type': 'Unit', 'objects': [{'id': 1.5, 'state': 'nothing'}]}},
                     {'own': {'side': 'server', 'type': 'Unit', 'objects': [{'id': 1, 'state': 'nothing', 'visible': 0}]}},
                     {'own': {'side': 'server', 'type': 'Unit', 'objects': [{'id': 1, 'state': 'nothing', 'visibleIf': 1}]}},
                     {'own': {'side': 'server', 'type': 'Unit', 'objects': [{'id': 1, 'state': 'nothing', 'hp': 1}]}},
                     {'fetch': {'side': 'client'}}, {'fetch': {'side': 'client', 'type': 'Unit', 'module': 1}},
                     {'resolve': {'side': 'client'}}, {'resolve': {'side': 'client', 'handles': [{'type': 'Unit'}]}},
                     {'read': {'side': 'client', 'type': 'Unit', 'module': ''}}):
            with self.assertRaises(InvalidDocument, msg=step):
                prepare(self.case('handshake-loopback', steps=[step]))

    def test_change_steps_reach_the_adapter(self):
        operation = {'verb': 'set', 'type': 'Unit', 'entry': {'type': 'Unit', 'id': 1}, 'path': 'hp', 'operand': '2'}
        steps = prepare(self.case('handshake-loopback', steps=[
            {'change': {'side': 'client', 'transaction': 1, 'operations': [operation]}},
            {'answer': {'side': 'server', 'reason': 'refused', 'detail': 'busy'}}]))['steps']
        self.assertEqual({'action': 'change', 'side': 'client', 'transaction': 1, 'operations': [operation]}, steps[0])
        self.assertEqual({'action': 'answer', 'side': 'server', 'reason': 'refused', 'detail': 'busy'}, steps[1])
        viewed = {**operation, 'projection': 'Label'}
        steps = prepare(self.case('handshake-loopback', steps=[{'change': {'side': 'client', 'transaction': 1, 'operations': [viewed]}}]))['steps']
        self.assertEqual([viewed], steps[0]['operations'])
        issues = [{'operation': 0, 'detail': 'nameEmpty'}, {'operation': 1}]
        steps = prepare(self.case('handshake-loopback', steps=[{'answer': {'side': 'server', 'reason': 'refused', 'issues': issues}}]))['steps']
        self.assertEqual({'action': 'answer', 'side': 'server', 'reason': 'refused', 'issues': issues}, steps[0])
        steps = prepare(self.case('handshake-loopback', steps=[
            {'compensate': {'side': 'client', 'transaction': 1, 'type': 'Unit'}},
            {'compensationAnswer': {'side': 'server', 'reason': 'conflict'}}]))['steps']
        self.assertEqual({'action': 'compensate', 'side': 'client', 'transaction': 1, 'type': 'Unit'}, steps[0])
        self.assertEqual({'action': 'compensationAnswer', 'side': 'server', 'reason': 'conflict'}, steps[1])
        for step in ({'change': {'side': 'client', 'transaction': 1}},
                     {'change': {'side': 'client', 'transaction': 1, 'operations': [{'verb': 'set'}]}},
                     {'change': {'side': 'client', 'transaction': 1, 'operations': [{'verb': 'set', 'type': 'Unit', 'operand': 2}]}},
                     {'change': {'side': 'client', 'transaction': 1, 'operations': [{'verb': 'set', 'type': 'Unit', 'path': 1}]}},
                     {'change': {'side': 'client', 'transaction': 1, 'operations': [{'verb': 'set', 'type': 'Unit', 'projection': 1}]}},
                     {'change': {'side': 'client', 'transaction': 1, 'operations': [{'verb': 'set', 'type': 'Unit', 'entry': {'id': 1}}]}},
                     {'change': {'side': 'client', 'transaction': 1.5, 'operations': []}},
                     {'answer': {'side': 'server'}}, {'answer': {'side': 'server', 'reason': 'refused', 'detail': 1}},
                     {'answer': {'side': 'server', 'reason': 'refused', 'issues': {'operation': 0}}},
                     {'answer': {'side': 'server', 'reason': 'refused', 'issues': [{'operation': -1}]}},
                     {'answer': {'side': 'server', 'reason': 'refused', 'issues': [{'operation': 0, 'detail': 1}]}},
                     {'answer': {'side': 'server', 'reason': 'refused', 'issues': [{'operation': 0, 'extra': 1}]}},
                     {'compensate': {'side': 'client', 'transaction': 1}}, {'compensate': {'side': 'client', 'type': 'Unit', 'transaction': 'x'}},
                     {'compensationAnswer': {'side': 'server'}}, {'compensationAnswer': {'side': 'server', 'reason': 'x', 'detail': 'y'}}):
            with self.assertRaises(InvalidDocument, msg=step):
                prepare(self.case('handshake-loopback', steps=[step]))

    def test_subscription_steps_reach_the_adapter(self):
        request = prepare(self.case('handshake-loopback', options={'maxSubscriptions': 2, 'maxSubscribedBytes': 64}, steps=[
            {'own': {'side': 'server', 'type': 'Unit', 'objects': [], 'enumerable': False, 'unchanged': True}},
            {'storeSubscribe': {'side': 'client', 'type': 'Unit'}},
            {'storeSubscribe': {'side': 'client', 'type': 'Slot', 'root': 'a'}},
            {'storeUnsubscribe': {'side': 'client', 'type': 'Slot', 'handle': {'id': 'a', 'part': 1}}},
            {'storeChanged': {'side': 'server', 'type': 'Unit', 'set': [{'id': 'a', 'state': 'nothing'}], 'remove': [{'id': 'b'}]}}]))
        self.assertEqual(2, request['options']['maxSubscriptions'])
        self.assertEqual(64, request['options']['maxSubscribedBytes'])
        steps = request['steps']
        self.assertFalse(steps[0]['enumerable'])
        self.assertTrue(steps[0]['unchanged'])
        self.assertEqual({'action': 'storeSubscribe', 'side': 'client', 'type': 'Unit'}, steps[1])
        self.assertEqual({'action': 'storeSubscribe', 'side': 'client', 'type': 'Slot', 'root': 'a'}, steps[2])
        self.assertEqual({'action': 'storeUnsubscribe', 'side': 'client', 'type': 'Slot', 'handle': {'id': 'a', 'part': 1}}, steps[3])
        self.assertEqual({'action': 'storeChanged', 'side': 'server', 'type': 'Unit', 'set': [{'id': 'a', 'state': 'nothing'}],
                          'remove': [{'id': 'b'}]}, steps[4])
        for step in ({'own': {'side': 'server', 'type': 'Unit', 'objects': [], 'enumerable': 0}},
                     {'own': {'side': 'server', 'type': 'Unit', 'objects': [], 'unchanged': 1}},
                     {'storeSubscribe': {'side': 'client'}}, {'storeSubscribe': {'side': 'client', 'type': 'Unit', 'root': 1.5}},
                     {'storeSubscribe': {'side': 'client', 'type': 'Unit', 'root': 'a', 'handle': {'id': 'a'}}},
                     {'storeUnsubscribe': {'side': 'client', 'type': 'Unit', 'handle': {'id': 'a', 'type': 'Unit'}}},
                     {'storeChanged': {'side': 'server', 'type': 'Unit', 'set': [{'id': 'a'}]}},
                     {'storeChanged': {'side': 'server', 'type': 'Unit', 'remove': 'a'}}):
            with self.assertRaises(InvalidDocument, msg=step):
                prepare(self.case('handshake-loopback', steps=[step]))
        for options in ({'maxSubscriptions': -1}, {'maxSubscribedBytes': 'x'}):
            with self.assertRaises(InvalidDocument, msg=options):
                prepare(self.case('handshake-loopback', options=options))

    def test_party_steps_reach_the_adapter(self):
        steps = prepare(self.case('handshake-loopback', steps=[
            {'own': {'side': 'server', 'type': 'Unit', 'objects': [], 'traceParty': True}},
            {'setParty': {'side': 'server', 'values': 'viewer: @Unit:a'}},
            {'setParty': {'side': 'server'}}]))['steps']
        self.assertTrue(steps[0]['traceParty'])
        self.assertEqual({'action': 'setParty', 'side': 'server', 'values': 'viewer: @Unit:a'}, steps[1])
        self.assertEqual({'action': 'setParty', 'side': 'server'}, steps[2])
        for step in ({'own': {'side': 'server', 'type': 'Unit', 'objects': [], 'traceParty': 1}},
                     {'setParty': {'side': 'server', 'values': 1}}, {'setParty': {'side': 'server', 'party': 'a'}},
                     {'setParty': {'values': 'a: 1'}}):
            with self.assertRaises(InvalidDocument, msg=step):
                prepare(self.case('handshake-loopback', steps=[step]))
        # Party values on the client's connection need a client that owns stores.
        prepare(self.case('handshake-loopback', optional=['network-client-stores'], steps=[{'setParty': {'side': 'client'}}]))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('handshake-loopback', steps=[{'setParty': {'side': 'client'}}]))

    def test_lease_steps_reach_the_adapter(self):
        steps = prepare(self.case('handshake-loopback', optional=['network-leases'], steps=[
            {'leases': {'type': 'WorkflowLease', 'maxPerSession': 2, 'policy': [{'leased': True}]}}, {'lease': {'open': True}},
            {'lease': {'release': '@Workflow:1'}}, {'lease': {'advance': 0}}]))['steps']
        self.assertEqual({'action': 'leases', 'type': 'WorkflowLease', 'maxPerSession': 2, 'policy': [{'leased': True}]}, steps[0])
        self.assertEqual({'action': 'lease', 'step': {'action': 'release', 'target': '@Workflow:1'}}, steps[2])
        self.assertEqual({'action': 'lease', 'step': {'action': 'advance', 'target': 0}}, steps[3])
        for step in ({'leases': {'policy': []}}, {'leases': {'type': 'A', 'policy': [{'grant': 1}]}}, {'leases': {'type': 'A', 'steps': []}},
                     {'lease': {'clock': 1}}, {'lease': {'advance': 1}}, {'lease': {'own': 1}}):
            with self.subTest(step=step), self.assertRaises(InvalidDocument):
                prepare(self.case('handshake-loopback', optional=['network-leases'], steps=[step]))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('handshake-loopback', steps=[{'lease': {'open': True}}]))

    def test_an_owner_host_decides_only_when_asked(self):
        steps = prepare(self.case('handshake-loopback', steps=[
            {'own': {'side': 'server', 'type': 'Unit', 'objects': [], 'decide': 'host'}},
            {'own': {'side': 'server', 'type': 'Unit', 'objects': []}}]))['steps']
        self.assertEqual('host', steps[0]['decide'])
        self.assertNotIn('decide', steps[1])
        for decide in ('participant', True, None):
            with self.assertRaises(InvalidDocument, msg=decide):
                prepare(self.case('handshake-loopback', steps=[{'own': {'side': 'server', 'type': 'Unit', 'objects': [], 'decide': decide}}]))

    def test_cases_declare_exactly_the_optional_capabilities_they_need(self):
        # A client adapter skips only cases that need datagrams, GES encryption or a client that owns stores with
        # objects, so each declares them; a client that receives stores, or owns them without objects, needs nothing.
        self.assertIn('network-datagram', self.cases['datagram-probe'].metadata['requires']['optional'])
        prepare(self.case('handshake-loopback', steps=[{'own': {'side': 'server', 'type': 'Unit', 'objects': []}},
                                                       {'read': {'side': 'client', 'type': 'Unit'}}],
                          sources=['network :N as {\n  server owns @Unit\n  client owns @Target\n}\n']))
        for action in ({'own': {'side': 'client', 'type': 'Unit', 'objects': []}}, {'answer': {'side': 'client', 'reason': 'applied'}},
                       {'compensationAnswer': {'side': 'client', 'reason': 'compensated'}}, {'storeChanged': {'side': 'client', 'type': 'Unit'}}):
            prepare(self.case('handshake-loopback', optional=['network-client-stores'], steps=[action]))
        cases = [
            self.case('handshake-loopback', options={'transport': 'datagram'}),
            self.case('handshake-loopback', clientOptions={'clientSecurity': 'development'}),
            self.case('handshake-loopback', options={'testKeySeed': 1}),
            self.case('handshake-loopback', steps=[{'own': {'side': 'client', 'type': 'Unit', 'objects': []}}]),
            self.case('handshake-loopback', optional=['network-client-stores'], steps=[{'own': {'side': 'server', 'type': 'Unit', 'objects': []}}]),
            self.case('handshake-loopback', optional=['network-datagram']),
            self.case('datagram-probe', optional=[]),
        ]
        for case in cases:
            with self.subTest(case=case.metadata['networkApi']), self.assertRaises(InvalidDocument):
                prepare(case)

    def test_steps_name_views_and_objects_repeat(self):
        steps = prepare(self.case('handshake-loopback', steps=[
            {'own': {'side': 'server', 'type': 'Unit', 'traceResolve': True, 'objects': [{'id': 4, 'count': 2, 'state': '1'}, {'id': 9, 'state': '2'}]}},
            {'storeSubscribe': {'side': 'client', 'type': 'Unit', 'projection': 'Label'}},
            {'fetch': {'side': 'client', 'type': 'Unit', 'projection': 'Label'}},
            {'read': {'side': 'client', 'type': 'Unit'}}]))['steps']
        self.assertTrue(steps[0]['traceResolve'])
        self.assertEqual([4, 5, 9], [item['id'] for item in steps[0]['objects']])
        self.assertTrue(all('count' not in item for item in steps[0]['objects']))
        self.assertEqual(['Label', 'Label'], [step['projection'] for step in steps[1:3]])
        self.assertNotIn('projection', steps[3])
        for step in ({'own': {'side': 'server', 'type': 'Unit', 'traceResolve': 1, 'objects': []}},
                     {'own': {'side': 'server', 'type': 'Unit', 'objects': [{'id': 'a', 'count': 2, 'state': '1'}]}},
                     {'own': {'side': 'server', 'type': 'Unit', 'objects': [{'id': 1, 'count': 0, 'state': '1'}]}},
                     {'own': {'side': 'server', 'type': 'Unit', 'objects': [{'id': 1, 'count': 1001, 'state': '1'}]}},
                     {'list': {'side': 'client', 'type': 'Unit', 'projection': 'Label'}},
                     {'read': {'side': 'client', 'type': 'Unit', 'projection': 1}}):
            with self.subTest(step=step), self.assertRaises(InvalidDocument):
                prepare(self.case('handshake-loopback', steps=[step]))

    def test_owns_blocks_need_store_views(self):
        self.assertEqual(['network-store-views'], self.cases['views-selection'].metadata['requires']['optional'])
        block = ['network :N as {\n  server owns @Unit {\n    as @Unit\n  }\n}\n']
        prepare(self.case('handshake-loopback', optional=['network-store-views'], sources=block))
        for case in (self.case('handshake-loopback', sources=block), self.case('handshake-loopback', optional=['network-store-views'])):
            with self.subTest(case=case.metadata['networkApi']), self.assertRaises(InvalidDocument):
                prepare(case)

    def test_ids_of_several_values_need_their_capability(self):
        self.assertEqual(['network-id-values'], self.cases['set-orders'].metadata['requires']['optional'])
        schemas = 'type :Tags as :List(:Text max 4) max 2\ntype :Id as {}\nschema :S as {{ n: :Number }}\nhandle @P of :S with id :Id\nnetwork :N as {{\n  server owns @P\n}}\n'
        named, plain = [schemas.format(':Tags')], [schemas.format(':Text max 4')]
        prepare(self.case('handshake-loopback', optional=['network-id-values'], sources=named))
        prepare(self.case('handshake-loopback', sources=plain))
        for case in (self.case('handshake-loopback', sources=named), self.case('handshake-loopback', optional=['network-id-values'], sources=plain)):
            with self.subTest(case=case.metadata['networkApi']), self.assertRaises(InvalidDocument):
                prepare(case)

    def test_a_client_that_names_an_id_by_its_text_needs_the_spelling_check(self):
        self.assertEqual(['network-id-values', 'network-id-spelling'], self.cases['other-spelling'].metadata['requires']['optional'])
        self.assertTrue(text_ids({'side': 'client', 'handles': [{'type': 'P', 'id': '["a"]'}]}))
        self.assertTrue(text_ids({'side': 'client', 'type': 'P', 'root': '["a"]'}))
        self.assertTrue(text_ids({'side': 'client', 'operations': [{'entry': {'id': '["a"]'}}]}))
        self.assertFalse(text_ids({'side': 'client', 'handles': [{'type': 'P', 'id': {'type': ':List', 'items': []}}]}))
        self.assertFalse(text_ids({'side': 'client', 'handle': {'id': 7}}))

    def test_client_end_cases_reach_the_adapter(self):
        request = prepare(self.cases['backoff'])
        self.assertEqual({'reconnect': {'firstDelayMicroseconds': 1000, 'factorPercent': 300, 'maxDelayMicroseconds': 5000, 'jitterPercent': 0}},
                         request['clientEnd'])
        self.assertEqual({'action': 'dropTransport'}, request['steps'][3])
        self.assertEqual({}, prepare(self.cases['without-policy'])['clientEnd'])
        self.assertNotIn('clientEnd', prepare(self.cases['handshake-loopback']))
        close = prepare(self.cases['restarting'])['steps'][3]
        self.assertEqual({'action': 'close', 'side': 'server', 'detail': 'update', 'reconnect': True}, close)
        for changes in ({'clientEnd': {'reconnect': {'delay': 1}}}, {'clientEnd': {'policy': {}}}, {'clientEnd': {'reconnect': {'resume': 1}}},
                        {'clientEnd': {'reconnect': {'maxAttempts': '2'}}}, {'steps': [{'dropTransport': 'client'}]},
                        {'steps': [{'close': {'side': 'client', 'detail': '', 'reconnect': True}}]},
                        {'steps': [{'close': {'side': 'server', 'reconnect': 1}}]}):
            with self.subTest(changes=changes), self.assertRaises(InvalidDocument):
                prepare(self.case('without-policy', **changes))

    def test_send_count_reaches_the_adapter(self):
        steps = prepare(self.cases['send-queue-message-limit'])['steps']
        self.assertEqual({'action': 'send', 'side': 'server', 'route': 0, 'payload': {'hex': ''}, 'count': 65537}, steps[3])

    def test_malformed_steps_are_document_errors(self):
        for step in ({}, {'advance': 0, 'accept': True}, {'jump': 1}, {'advance': -1}, {'advance': '1'},
                     {'accept': False}, {'transmit': 'both'}, {'refuse': 1},
                     {'send': {'side': 'client', 'route': 0, 'payload': 'ABC'}},
                     {'send': {'side': 'client', 'route': 0, 'payload': {'length': 2, 'seed': 251}}},
                     {'send': {'side': 'client', 'route': 0, 'payload': '00', 'detail': ''}},
                     {'send': {'side': 'client', 'route': 0, 'payload': '00', 'count': 0}},
                     {'publish': {'side': 'server', 'route': 2, 'payload': '00', 'count': True}},
                     {'close': {'side': 'server', 'count': 2}},
                     {'receive': {'side': 'server', 'bytes': '0g'}},
                     {'budget': {'side': 'server'}},
                     {'publish': {'side': 'server', 'route': 2}},
                     {'subscribe': {'side': 'server', 'route': 2, 'payload': '00'}},
                     {'unsubscribe': {'side': 'server'}}):
            with self.assertRaises(InvalidDocument, msg=step):
                prepare(self.case('handshake-loopback', steps=[step]))
        with self.assertRaises(InvalidDocument):
            prepare(self.case('handshake-loopback', steps=[]))

    def test_malformed_inputs_are_document_errors(self):
        for changes in ({'sources': []}, {'sources': [1]}, {'network': 3}, {'token': 'AB'},
                        {'options': {'transport': 'pipe'}}, {'options': {'unknown': 1}},
                        {'options': {'maxPacketBytes': -1}}, {'link': 'wire'}, {'link': {'seed': 1, 'drop': 0}},
                        {'extra': 1}):
            with self.assertRaises(InvalidDocument, msg=changes):
                prepare(self.case('handshake-loopback', **changes))

    def test_a_setup_error_stands_alone(self):
        case = copy.deepcopy(self.cases['schema-mismatch'])
        prepare(case)
        case = copy.deepcopy(self.cases['invalid-options'])
        case.expected['network']['trace'] = []
        with self.assertRaises(InvalidDocument):
            prepare(case)

    def test_observations_are_compared_exactly(self):
        case = self.cases['handshake-loopback']
        expected = case.expected['network']
        sides = {name: {'state': 'connected', 'security': 'none', 'roundTripMicroseconds': 0, 'queuedSendBytes': 0, 'pendingReceiveBytes': 0}
                 for name in ('client', 'server')}
        observed = {'status': 'ok', 'network': {'trace': list(expected['trace']), **sides}}
        self.assertEqual('passed', compare(case, observed)[0])
        observed['network']['trace'] = expected['trace'][1:]
        verdict, differences = compare(case, observed)
        self.assertEqual('failed', verdict)
        self.assertEqual('/network/trace', differences[0]['path'])
        with self.assertRaises(InvalidDocument):
            compare(case, {'status': 'ok', 'network': {'trace': []}})
        self.assertEqual('error', compare(case, {'status': 'error', 'detail': 'x'})[0])


if __name__ == '__main__':
    unittest.main()
