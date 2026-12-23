// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;

namespace GameEventScript.Tests.Native.Network;

// A server end that publishes topic states to many clients over simulated transports with delay, jitter, loss, a stalled
// direction and drops, all from one seed. Every packet the server and a client write for each other enters that client's
// digest. Mirrors the Swift tests (TopicSimulation).
internal sealed class TopicSimulation : IGesNetworkAcceptor, IGesNetworkEndHandler, IDisposable
{
    internal const int World = 0;
    internal const int Sensors = 1;
    internal const int Match = 2;
    internal const int Aim = 3;
    internal const int Track = 4;
    internal const int Log = 5;
    internal const ulong Seed = 0xCBF29CE484222325;

    internal const string Source = """
        schema :Item as {
          id: :Number integer between 0 and 65535 key
          x: :Quantity(m) between 0m and 655.35m step 1cm delta within 1.27m
          y: :Quantity(m) between 0m and 655.35m step 1cm delta within 1.27m
          altitude: :Quantity(m) between 0m and 655.35m step 1cm delta within 1.27m
          heading: :Quantity(°) wrapping between 0° and 360° step 0.1° delta within 8°
          speed: :Number integer between 0 and 65535
          alive: :Boolean
          health: :Number integer between 0 and 1023
          target: :Number integer between 0 and 65535 optional
          sounds: :List(:Number integer between 0 and 65535) max 16
        }
        wire schema :World as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Sensors as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Match as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Aim as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Track as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        wire schema :Log as { tick: :Number integer between 0 and 65535, items: :List(:Item) max 2048 }
        network :Game as {
          server publishes :World latest
          server publishes :Sensors latest
          server publishes :Match reliable
          client publishes :Aim latest
          client publishes :Track latest
          client publishes :Log reliable
        }
        """;

    private static readonly GesBoundNetwork Network = GesSchemaSet.Parse(Source).Network("Game").Bind();

    private readonly GesNetworkOptions _serverOptions;
    private readonly GesNetworkOptions _clientOptions;
    private readonly GesVirtualClock _clock = new();
    private readonly Queue<Link> _accepting = new();
    private readonly HashSet<string> _published = [];
    private TopicRandom _random = new(7);

    internal TopicSimulation(GesNetworkTransport transport = GesNetworkTransport.Stream, bool encrypted = false, long? baseline = null, long budget = 0, int packet = 0, bool shares = true)
    {
        GesNetworkOptions Options() => new() { Transport = transport, MaxBaselineBytes = baseline, MaxPacketBytes = packet, TimeoutMicroseconds = 3_000_000, InsecureTestKeySeed = 77 };
        _serverOptions = Options();
        _serverOptions.ServerSecurity = encrypted ? GesNetworkServerSecurity.Key(GesNetworkKey.FromPrivateKey(Enumerable.Repeat((byte)9, 32).ToArray())) : GesNetworkServerSecurity.None;
        _serverOptions.ResumeWindowMicroseconds = 2_000_000;
        _serverOptions.SendBudgetBytesPerSecond = budget;
        _clientOptions = Options();
        _clientOptions.ClientSecurity = encrypted ? GesNetworkClientSecurity.Development : GesNetworkClientSecurity.None;
        End = new GesNetworkServerEnd(Network, this, _clock) { SharesStates = shares };
    }

    internal GesNetworkServerEnd End { get; }

    internal List<Client> Clients { get; } = [];

    // The ids of the connected clients in the order they connected.
    internal List<int> Ids { get; } = [];

    internal int Resumed { get; private set; }

    // The received states that nobody published.
    internal int Foreign { get; private set; }

    // The states the server received.
    internal int ServerStates { get; private set; }

    internal string Digest()
    {
        var total = Seed;
        foreach (var client in Clients) Fnv(ref total, BitConverter.GetBytes(client.Digest));
        return total.ToString("x");
    }

    internal static void Fnv(ref ulong hash, ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes) hash = (hash ^ value) * 0x100000001B3;
    }

    internal Client Add(long delay = 0, long jitter = 0, int lossPerMille = 0, bool resume = true)
    {
        var client = new Client(this, delay, jitter, lossPerMille);
        var options = _clientOptions.Copy();
        options.InsecureTestKeySeed = (ulong)(1000 + Clients.Count);
        client.End = new GesNetworkClientEnd(Network, client, options, default, _clock, reconnect: new GesNetworkReconnect(30_000, jitterPercent: 0, resume: resume));
        Clients.Add(client);
        return client;
    }

    // Publishes to every client at once, or to one.
    internal void Publish(int route, byte[] record, int client = -1)
    {
        _published.Add(Convert.ToBase64String(record));
        if (client < 0) End.Publish(route, record);
        else End.Connection(client).Publish(route, record);
    }

    // Publishes a state of a client's own topic.
    internal void PublishFrom(Client client, int route, byte[] record)
    {
        _published.Add(Convert.ToBase64String(record));
        client.End.Publish(route, record);
    }

    // Runs steps of about a millisecond.
    internal void Run(int steps = 16)
    {
        var handler = this;
        for (var step = 0; step < steps; step++)
        {
            _clock.Advance(1041);
            End.Poll(ref handler);
            foreach (var client in Clients) client.End.Poll(ref client.Events);
        }
    }

    public IGesNetworkLink? Accept(long now) => _accepting.Count == 0 ? null : _accepting.Dequeue();

    public void Handle(GesNetworkEndEvent networkEvent)
    {
        switch (networkEvent.Kind)
        {
            case GesNetworkEndEventKind.Connecting when networkEvent.Previous >= 0 && networkEvent.Previous % 4 != 1:
                End.Resume(networkEvent.Client, networkEvent.Previous);
                break;
            case GesNetworkEndEventKind.ClientConnected:
                Ids.Add(networkEvent.Client);
                break;
            case GesNetworkEndEventKind.Message:
                ServerStates++;
                if (!_published.Contains(Convert.ToBase64String(networkEvent.Payload))) Foreign++;
                break;
            case GesNetworkEndEventKind.ClientResumed:
                Resumed++;
                break;
            case GesNetworkEndEventKind.ClientDisconnected:
                Ids.Remove(networkEvent.Client);
                break;
        }
    }

    public void Dispose()
    {
    }

    internal sealed class Received(TopicSimulation simulation) : IGesNetworkEndHandler
    {
        internal int States;

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind != GesNetworkEndEventKind.Message) return;
            States++;
            if (!simulation._published.Contains(Convert.ToBase64String(networkEvent.Payload))) simulation.Foreign++;
        }
    }

    internal sealed class Client(TopicSimulation simulation, long delay, long jitter, int lossPerMille) : IGesNetworkConnector
    {
        internal readonly TopicSimulation Simulation = simulation;
        internal readonly long Delay = delay;
        internal readonly long Jitter = jitter;
        internal readonly int LossPerMille = lossPerMille;
        internal Received Events = new(simulation);
        internal GesNetworkClientEnd End = null!;
        internal ulong Digest = Seed;

        // The server's packets stay in the connection while the client is stalled.
        internal bool Stalled;
        private Link? _link;

        public GesNetworkTransport Transport => Simulation._serverOptions.Transport;

        public IGesNetworkLink Connect(GesNetworkConnection connection)
        {
            var server = new Link(this, GesNetworkConnection.CreateServer(Network, Simulation._clock.ElapsedMicroseconds, Simulation._serverOptions), true);
            _link = new Link(this, connection, false) { Peer = server };
            server.Peer = _link;
            Simulation._accepting.Enqueue(server);
            return _link;
        }

        internal void Drop()
        {
            _link!.End();
            _link.Peer!.End();
        }
    }

    internal sealed class Link(Client client, GesNetworkConnection connection, bool server) : IGesNetworkLink
    {
        private readonly List<(long Due, byte[] Bytes)> _flights = [];
        private readonly byte[] _packet = new byte[connection.MaxPacketBytes + 3];
        private long _last;
        private bool _ended;
        private bool _closed;
        internal Link? Peer;

        public GesNetworkConnection Connection => connection;

        internal void End()
        {
            if (_ended) return;
            _ended = true;
            _flights.Clear();
            connection.TransportClosed();
        }

        public void Receive(long now)
        {
            if (_ended) return;
            now = Math.Max(now, connection.Now);
            while (_flights.Count > 0 && _flights[0].Due <= now && connection.CanReceive)
            {
                var bytes = _flights[0].Bytes;
                _flights.RemoveAt(0);
                connection.Receive(bytes, now);
            }

            connection.Advance(now);
        }

        public void Transmit()
        {
            if (_ended || _closed || (server && client.Stalled)) return;
            var simulation = client.Simulation;
            int length;
            while ((length = connection.Transmit(_packet)) > 0)
            {
                Fnv(ref client.Digest, _packet.AsSpan(0, length));
                if (client.LossPerMille > 0 && simulation._random.Below(1000) < client.LossPerMille) continue;
                var due = simulation._clock.ElapsedMicroseconds + client.Delay + (client.Jitter > 0 ? simulation._random.Below((int)client.Jitter) : 0);
                if (Peer is not { _ended: false } peer) continue;
                if (connection.Transport != GesNetworkTransport.Datagram) due = Math.Max(due, peer._last);
                peer._last = due;
                var at = peer._flights.FindIndex(flight => flight.Due > due);
                peer._flights.Insert(at < 0 ? peer._flights.Count : at, (due, _packet.AsSpan(0, length).ToArray()));
            }
        }

        public void Dispose() => _closed = true;
    }
}

// The numbers of the simulation and its records, the same in both ports.
internal struct TopicRandom(ulong seed)
{
    private ulong _state = seed;

    internal ulong Next()
    {
        _state += 0x9E3779B97F4A7C15;
        var value = _state;
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EB;
        return value ^ (value >> 31);
    }

    internal int Below(int bound) => (int)(Next() % (ulong)bound);
}

// Records of about a number of bytes; a percentage of their items changes from one state to the next.
internal sealed class TopicRecords
{
    private readonly List<byte[]> _states = [];

    // The bit of the last value of the last item, and that of an item at 95 % of the record, which no spread sample sees.
    private long _tail;
    private long _hidden;

    internal TopicRecords(int bytes, int percent, int states, ulong seed)
    {
        var count = Math.Max(1, (bytes * 8 - 28) / 189);
        var random = new TopicRandom(seed);
        var items = new int[count][];
        for (var item = 0; item < count; item++)
            items[item] = [20000 + random.Below(20000), 20000 + random.Below(20000), 10000 + random.Below(9999), random.Below(3600), random.Below(5000), random.Below(1000), random.Below(60000)];
        for (var state = 0; state < states; state++)
        {
            foreach (var item in items)
            {
                if (state == 0 || random.Below(100) >= percent) continue;
                item[0] += random.Below(41) - 20;
                item[1] += random.Below(41) - 20;
                item[3] = (item[3] + random.Below(21) + 3590) % 3600;
                item[4] = random.Below(5000);
                item[6] = random.Below(60000);
            }

            _states.Add(Encode(items, state));
        }
    }

    // The record of a state number; the numbers run to the end and back, so that neighbours differ by one step.
    internal byte[] this[int state]
    {
        get
        {
            var period = Math.Max(1, 2 * (_states.Count - 1));
            var at = state % period;
            return _states[at < _states.Count ? at : period - at];
        }
    }

    // A copy with a value of its own at the end, or where samples miss it: equal lengths, one difference.
    internal byte[] Own(int state, int value, bool hidden = false)
    {
        var record = (byte[])this[state].Clone();
        SetOwn(record, value, hidden);
        return record;
    }

    internal void SetOwn(byte[] record, int value, bool hidden = false)
    {
        for (var bit = 0; bit < 16; bit++)
        {
            var at = (hidden ? _hidden : _tail) + bit;
            var mask = (byte)(1 << (int)(at & 7));
            if ((value >> bit & 1) == 1) record[at >> 3] |= mask;
            else record[at >> 3] &= (byte)~mask;
        }
    }

    private byte[] Encode(int[][] items, int state)
    {
        var buffer = new byte[items.Length * 24 + 64];
        var writer = new GesBitWriter(buffer);
        writer.Write((ulong)state, 16);
        writer.Write((ulong)items.Length, 12);
        for (var index = 0; index < items.Length; index++)
        {
            var item = items[index];
            writer.Write((ulong)(index * 7), 16);
            writer.Write((ulong)item[0], 16);
            writer.Write((ulong)item[1], 16);
            writer.Write((ulong)item[2], 16);
            writer.Write((ulong)item[3], 12);
            writer.Write((ulong)item[4], 16);
            writer.Write(1, 1);
            writer.Write((ulong)item[5], 10);
            writer.Write(1, 1);
            writer.Write((ulong)index, 16);
            writer.Write(4, 5);
            writer.Write((ulong)item[6], 16);
            writer.Write((ulong)(item[6] / 2), 16);
            writer.Write(77, 16);
            _tail = writer.BitPosition;
            if (index == items.Length * 95 / 100) _hidden = _tail;
            writer.Write(88, 16);
        }

        return buffer.AsSpan(0, writer.Finish()).ToArray();
    }
}
