// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;

namespace GameEventScript.Tests.Native.Network;

// A server end and its clients over memory links, for the allocation test and the benchmark: a round publishes and polls the
// end, which is what they measure, and then hands the packets over. The server's packets are copied into one buffer per link,
// as a socket would take them. Mirrors the Swift tests (TopicSession).
internal sealed class TopicSession : IGesNetworkAcceptor
{
    private static readonly GesBoundNetwork Network = GesSchemaSet.Parse(TopicSimulation.Source).Network("Game").Bind();

    private readonly GesVirtualClock _clock = new();
    private readonly Queue<Link> _waiting = new();
    private readonly List<Link> _links = [];
    private readonly byte[] _buffer = new byte[70_000];
    private readonly int _bases;
    private int _state;
    private Ignore _ignore;

    // With several bases the clients' acknowledgements arrive up to that many states late.
    internal TopicSession(int clients, int bases = 1, bool shares = true)
    {
        _bases = bases;
        End = new GesNetworkServerEnd(Network, this, _clock) { SharesStates = shares };
        GesNetworkOptions Options() => new() { AckDelayMicroseconds = 0, TimeoutMicroseconds = 0, MaxFramesPerSecond = 1_000_000, MaxBaselineBytes = bases > 1 ? 32 * 33_000 : null };
        var client = Options();
        client.ClientSecurity = GesNetworkClientSecurity.None;
        var server = Options();
        server.ServerSecurity = GesNetworkServerSecurity.None;
        for (var index = 0; index < clients; index++)
        {
            var link = new Link(GesNetworkConnection.CreateServer(Network, 0, server), GesNetworkConnection.CreateClient(Network, default, 0, client));
            _links.Add(link);
            _waiting.Enqueue(link);
        }

        for (var step = 0; step < 6; step++)
        {
            Exchange(0);
            End.Poll(ref _ignore);
        }

        Assert.IsTrue(_links.TrueForAll(link => link.Client.State == GesNetworkState.Connected));
        Assert.AreEqual(clients, End.ClientCount);
    }

    internal GesNetworkServerEnd End { get; }

    // The bytes the server sent.
    internal long Sent => _links.Sum(link => link.Sent);

    // Starts the next state: what the clients sent arrives with the next poll.
    internal int Next()
    {
        _clock.Advance(16_667);
        _state++;
        foreach (var link in _links) link.State = _state;
        return _state;
    }

    internal void Poll() => End.Poll(ref _ignore);

    // Gives the clients what the server sent and takes their packets.
    internal void Deliver() => Exchange(_bases);

    private void Exchange(int bases)
    {
        var now = _clock.ElapsedMicroseconds;
        for (var index = 0; index < _links.Count; index++)
        {
            var link = _links[index];
            var at = 0;
            foreach (var length in link.Lengths)
            {
                link.Client.Receive(link.Out.AsSpan(at, length), now);
                at += length;
            }

            link.Used = 0;
            link.Lengths.Clear();
            link.Client.Advance(now);
            while (link.Client.NextEvent().Kind != GesNetworkEventKind.None)
            {
            }

            int sent;
            while ((sent = link.Client.Transmit(_buffer)) > 0) link.Inbox.Add((bases == 0 ? 0 : _state + index % bases + 1, _buffer.AsSpan(0, sent).ToArray()));
        }
    }

    public IGesNetworkLink? Accept(long now) => _waiting.Count == 0 ? null : _waiting.Dequeue();

    public void Dispose()
    {
    }

    private struct Ignore : IGesNetworkEndHandler
    {
        public readonly void Handle(GesNetworkEndEvent networkEvent)
        {
        }
    }

    private sealed class Link(GesNetworkConnection connection, GesNetworkConnection client) : IGesNetworkLink
    {
        private readonly byte[] _packet = new byte[connection.MaxPacketBytes + 3];
        internal readonly GesNetworkConnection Client = client;
        internal readonly List<int> Lengths = new(256);
        internal readonly List<(int State, byte[] Bytes)> Inbox = new(256);
        internal byte[] Out = new byte[1 << 17];
        internal int Used;
        internal int State;
        internal long Sent;

        public GesNetworkConnection Connection => connection;

        public void Receive(long now)
        {
            var taken = 0;
            while (taken < Inbox.Count && Inbox[taken].State <= State) connection.Receive(Inbox[taken++].Bytes, now);
            if (taken > 0) Inbox.RemoveRange(0, taken);
            connection.Advance(now);
        }

        public void Transmit()
        {
            int length;
            while ((length = connection.Transmit(_packet)) > 0)
            {
                if (Used + length > Out.Length) Array.Resize(ref Out, Out.Length * 2);
                _packet.AsSpan(0, length).CopyTo(Out.AsSpan(Used));
                Used += length;
                Sent += length;
                Lengths.Add(length);
            }
        }

        public void Dispose()
        {
        }
    }
}
