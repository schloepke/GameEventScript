// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;

namespace GameEventScript.Tests.Native.Network;

// The states of a latest topic a server end publishes to many clients, each through its connection: publishing plus the poll
// that sends, with the states and deltas shared between the clients (GesNetworkStateShare) and with every connection encoding
// for itself. The records hold items of about 24 bytes, 5 % of which change per state, and none comes back. Rows: every client the same state;
// every client a state of its own, which shares nothing; the same with a difference the sampled words miss; 66 states in turn;
// small records of equal length in 32 groups; the clients confirm four different bases. Times are medians and printed, not
// asserted. Mirrors the Swift tests (NetworkTopicBenchmarkTests).
[TestClass]
[DoNotParallelize]
public sealed class GesNetworkTopicBenchmarkTests
{
    private static readonly (string Name, int Clients, int Bytes, int Groups, bool Hidden, int Bases)[] Cases =
    [
        ("one client", 1, 1024, 1, false, 1),
        ("one client", 1, 8192, 1, false, 1),
        ("one state", 64, 1024, 1, false, 1),
        ("one state", 64, 8192, 1, false, 1),
        ("one state", 64, 32_768, 1, false, 1),
        ("one state", 1000, 1024, 1, false, 1),
        ("four bases", 64, 8192, 1, false, 4),
        ("66 states", 132, 1024, 66, false, 1),
        ("small groups", 64, 27, 32, false, 1),
        ("own states", 64, 8192, 64, false, 1),
        ("own, unseen by samples", 64, 8192, 64, true, 1),
    ];

    [TestMethod]
    [TestCategory("Performance")]
    public void TopicStateCost()
    {
        // Tiered compilation settles before anything is timed.
        for (var pass = 0; pass < 6; pass++)
        {
            Measure(16, new TopicRecords(4096, 5, 100, 1), 4, false, 2, true, 60);
            Measure(16, new TopicRecords(4096, 5, 100, 1), 4, false, 2, false, 60);
        }

        var lines = new List<string>();
        foreach (var (name, clients, bytes, groups, hidden, bases) in Cases)
        {
            var rounds = Math.Clamp(3_000_000 / (clients * bytes), 10, 200);
            var records = new TopicRecords(bytes, 5, rounds + 40, 1);
            var alone = Measure(clients, records, groups, hidden, bases, false, rounds);
            var shared = Measure(clients, records, groups, hidden, bases, true, rounds);
            lines.Add($"{name,-22} {clients,4} clients {bytes,6} bytes: shared {shared:0.0} µs ({shared / clients:0.00} µs/client), per connection {alone:0.0} µs, factor {alone / shared:0.00}");
        }

        Console.WriteLine("States of a latest topic (C#), publish and poll per state:\n" + string.Join('\n', lines));
    }

    private static double Measure(int clients, TopicRecords records, int groups, bool hidden, int bases, bool shares, int rounds)
    {
        using var session = new TopicSession(clients, bases, shares);
        var own = new byte[groups][];
        var times = new List<double>();
        for (var round = 0; round < rounds + bases + 6; round++)
        {
            var state = session.Next();
            for (var group = 0; group < groups; group++) own[group] = groups == 1 ? records[state] : records.Own(state, group, hidden);
            var start = Stopwatch.GetTimestamp();
            for (var client = 0; client < clients; client++) session.End.Connection(client).Publish(TopicSimulation.World, own[client % groups]);
            session.Poll();
            if (round >= bases + 6) times.Add((Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency);
            session.Deliver();
        }

        times.Sort();
        return times[times.Count / 2];
    }
}
