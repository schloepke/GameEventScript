// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using GameEventScript.Api;
using GameEventScript.Network;

namespace GameEventScript.Tests.Native.Network;

[TestClass]
public sealed class GesNetworkAddressTests
{
    [TestMethod]
    [DataRow("203.0.113.7", "203.0.113.7")]
    [DataRow("203.0.113.7:4711", "203.0.113.7:4711")]
    [DataRow("0.0.0.0", "0.0.0.0")]
    [DataRow("255.255.255.255:65535", "255.255.255.255:65535")]
    [DataRow("203.0.113.7:0", "203.0.113.7")]
    [DataRow("::", "::")]
    [DataRow("::1", "::1")]
    [DataRow("1::", "1::")]
    [DataRow("[::1]", "::1")]
    [DataRow("[2001:DB8::1]:4711", "[2001:db8::1]:4711")]
    [DataRow("2001:0db8:0000:0000:0000:0000:0000:0001", "2001:db8::1")]
    [DataRow("2001:db8:0:1:1:1:1:1", "2001:db8:0:1:1:1:1:1")]
    [DataRow("2001:db8::1:1:1:1:1", "2001:db8:0:1:1:1:1:1")]
    [DataRow("2001:0:0:1:0:0:0:1", "2001:0:0:1::1")]
    [DataRow("2001:db8:0:0:1:0:0:1", "2001:db8::1:0:0:1")]
    [DataRow("1:2:3:4:5:6:0:0", "1:2:3:4:5:6::")]
    [DataRow("1:2:3:4:5:6:7:8", "1:2:3:4:5:6:7:8")]
    [DataRow("::ffff:203.0.113.7", "203.0.113.7")]
    [DataRow("::FFFF:cb00:7107", "203.0.113.7")]
    [DataRow("[::ffff:203.0.113.7]:80", "203.0.113.7:80")]
    [DataRow("64:ff9b::192.0.2.33", "64:ff9b::c000:221")]
    [DataRow("1:2:3:4:5:6:1.2.3.4", "1:2:3:4:5:6:102:304")]
    public void TextIsReadAndWritten(string text, string canonical)
    {
        var address = GesNetworkAddress.Parse(text);
        Assert.AreEqual(canonical, address.ToString());
        Assert.AreEqual(address, GesNetworkAddress.Parse(canonical));
        Assert.AreEqual(address, new GesNetworkAddress(address.Bytes.ToArray(), address.Port));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow(" 203.0.113.7")]
    [DataRow("203.0.113.7 ")]
    [DataRow("203.0.113")]
    [DataRow("203.0.113.7.1")]
    [DataRow("203.0.113.07")]
    [DataRow("203.0.113.256")]
    [DataRow("203.0.113.")]
    [DataRow("203.0.113.+7")]
    [DataRow("203.0.113.7:")]
    [DataRow("203.0.113.7:080")]
    [DataRow("203.0.113.7:65536")]
    [DataRow("203.0.113.7:-1")]
    [DataRow("[203.0.113.7]")]
    [DataRow("203.0.113.0/24")]
    [DataRow("0x7f.0.0.1")]
    [DataRow("٢٠٣.0.113.7")]
    [DataRow(":")]
    [DataRow(":::")]
    [DataRow(":1")]
    [DataRow(":1:2:3:4:5:6:7")]
    [DataRow("1:2:3:4:5:6:7:")]
    [DataRow("1:2:3:4:5:6:7")]
    [DataRow("1:2:3:4:5:6:7:8:9")]
    [DataRow("1:2:3:4::5:6:7:8")]
    [DataRow("1::2::3")]
    [DataRow("12345::")]
    [DataRow("g::")]
    [DataRow("fe80::1%en0")]
    [DataRow("1:2:3:4:5:6:7:1.2.3.4")]
    [DataRow("1.2.3.4::")]
    [DataRow("::1.2.3")]
    [DataRow("[::1")]
    [DataRow("::1]")]
    [DataRow("[::1]80")]
    [DataRow("[::1]:")]
    [DataRow("[ ::1]")]
    [DataRow("localhost")]
    [DataRow("unknown")]
    public void OtherTextIsNoAddress(string text) => Assert.ThrowsExactly<FormatException>(() => GesNetworkAddress.Parse(text));

    [TestMethod]
    public void AddressesCompareByValue()
    {
        var address = new GesNetworkAddress([203, 0, 113, 7], 4711);
        Assert.IsTrue(address.IsIPv4);
        Assert.AreEqual(4711, address.Port);
        CollectionAssert.AreEqual(new byte[] { 203, 0, 113, 7 }, address.Bytes.ToArray());
        Assert.AreEqual(address.GetHashCode(), GesNetworkAddress.Parse("[::ffff:203.0.113.7]:4711").GetHashCode());
        Assert.IsTrue(address == GesNetworkAddress.Parse("203.0.113.7:4711"));
        Assert.IsTrue(address != address.WithoutPort);
        Assert.AreEqual(GesNetworkAddress.Parse("203.0.113.7"), address.WithoutPort);
        Assert.AreNotEqual(GesNetworkAddress.Parse("0.0.0.1"), GesNetworkAddress.Parse("::1"));
        Assert.AreEqual(GesNetworkAddress.Parse("0.0.0.0"), default);
        Assert.IsFalse(GesNetworkAddress.Parse("::1").IsIPv4);
        Assert.HasCount(16, GesNetworkAddress.Parse("::1").Bytes);
        Assert.ThrowsExactly<ArgumentException>(() => new GesNetworkAddress([1, 2, 3]));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkAddress([1, 2, 3, 4], 65536));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GesNetworkAddress([1, 2, 3, 4], -1));
        Assert.ThrowsExactly<ArgumentNullException>(() => GesNetworkAddress.Parse(null!));
    }

    [TestMethod]
    [DataRow("203.0.113.7:4711", 0, "0.0.0.0")]
    [DataRow("203.0.113.7:4711", 8, "203.0.0.0")]
    [DataRow("203.0.113.7:4711", 30, "203.0.113.4")]
    [DataRow("203.0.113.7:4711", 32, "203.0.113.7")]
    [DataRow("[2001:db8:1:2:3:4:5:6]:80", 0, "::")]
    [DataRow("[2001:db8:1:2:3:4:5:6]:80", 1, "::")]
    [DataRow("[2001:db8:1:2:3:4:5:6]:80", 48, "2001:db8:1::")]
    [DataRow("[2001:db8:1:2:3:4:5:6]:80", 64, "2001:db8:1:2::")]
    [DataRow("[2001:db8:1:2:3:4:5:6]:80", 65, "2001:db8:1:2::")]
    [DataRow("[2001:db8:1:2:3:4:5:6]:80", 127, "2001:db8:1:2:3:4:5:6")]
    [DataRow("[2001:db8:1:2:3:4:5:6]:80", 128, "2001:db8:1:2:3:4:5:6")]
    public void ANetworkKeepsTheFirstBits(string text, int length, string network)
    {
        var address = GesNetworkAddress.Parse(text);
        Assert.AreEqual(network, address.Prefix(length).ToString());
        Assert.IsTrue(address.IsIn(GesNetworkAddress.Parse(network), length));
        Assert.IsTrue(address.IsIn(address, length));
    }

    [TestMethod]
    public void AddressesOutsideANetworkAreNotInIt()
    {
        var address = GesNetworkAddress.Parse("10.1.2.3");
        Assert.IsFalse(address.IsIn(GesNetworkAddress.Parse("10.1.2.2"), 32));
        Assert.IsFalse(address.IsIn(GesNetworkAddress.Parse("11.0.0.0"), 8));
        Assert.IsFalse(address.IsIn(GesNetworkAddress.Parse("::"), 0));
        Assert.IsFalse(GesNetworkAddress.Parse("::1").IsIn(GesNetworkAddress.Parse("0.0.0.0"), 0));
        Assert.IsFalse(GesNetworkAddress.Parse("2001:db8::1").IsIn(GesNetworkAddress.Parse("2001:db8::"), 128));
        foreach (var length in new[] { -1, 33 })
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => address.Prefix(length));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => address.IsIn(address, length));
        }

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GesNetworkAddress.Parse("::1").Prefix(129));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GesNetworkAddress.Parse("::1").IsIn(address, 33));
    }

    private const string Source = """
        wire schema :State as { v: :Number integer between 0 and 255 }
        network :Game as { server publishes :State reliable }
        """;

    // Gives the links of another acceptor an address each, or none.
    private sealed class Addressed(IGesNetworkAcceptor inner, params GesNetworkAddress?[] addresses) : IGesNetworkAcceptor
    {
        private int _next;

        internal IGesNetworkLink? Last { get; private set; }

        public IGesNetworkLink? Accept(long now) => inner.Accept(now) is { } link ? Last = new Link(link, addresses[_next++]) : null;

        public void Dispose() => inner.Dispose();

        private sealed class Link(IGesNetworkLink inner, GesNetworkAddress? address) : IGesNetworkLink
        {
            public GesNetworkConnection Connection => inner.Connection;

            public GesNetworkAddress? RemoteAddress => address;

            public void Receive(long now) => inner.Receive(now);

            public void Transmit() => inner.Transmit();

            public void Dispose() => inner.Dispose();
        }
    }

    // Records each event with its address and with the address the end gives while the handler runs.
    private sealed class Recorder(bool resumes = false) : IGesNetworkEndHandler
    {
        internal readonly List<string> Events = [];
        internal GesNetworkServerEnd? End;

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (End is not { } end || networkEvent.Client < 0) return;
            Events.Add($"{networkEvent.Kind} {networkEvent.Client} {networkEvent.RemoteAddress?.ToString() ?? "none"} {end.RemoteAddress(networkEvent.Client)?.ToString() ?? "none"}");
            if (resumes && networkEvent is { Kind: GesNetworkEndEventKind.Connecting, Previous: >= 0 }) end.Resume(networkEvent.Client, networkEvent.Previous);
        }
    }

    private static void Run(GesNetworkClientEnd client, GesNetworkServerEnd server, Recorder events, Func<bool> done)
    {
        var none = new Recorder();
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            client.Poll(ref none);
            server.Poll(ref events);
            if (done()) return;
            Thread.Yield();
        }

        Assert.Fail(string.Create(CultureInfo.InvariantCulture, $"Not done in time: {string.Join(", ", events.Events)}."));
    }

    [TestMethod]
    public void AServerEndReportsTheAddressOfItsClients()
    {
        var network = GesSchemaSet.Parse(Source).Network("Game").Bind();
        var reconnect = new GesNetworkReconnect(firstDelayMicroseconds: 1000, factorPercent: 100, maxDelayMicroseconds: 1000, jitterPercent: 0);
        var options = GesNetworkOptions.InProcess();
        options.ResumeWindowMicroseconds = 60_000_000;
        using var pair = GesNetworkPair.Realtime(network, "t"u8, options, reconnect);
        using var server = new GesNetworkServerEnd(
            network, new Addressed(pair.Server.Acceptor, GesNetworkAddress.Parse("203.0.113.7:1000"), GesNetworkAddress.Parse("198.51.100.2:2000")), new GesSystemClock());
        var events = new Recorder(resumes: true) { End = server };

        Run(pair.Client, server, events, () => events.Events.Count == 2);
        // A client end reconnects once it reported its first connection.
        var none = new Recorder();
        pair.Client.Poll(ref none);
        Assert.AreEqual("203.0.113.7:1000", server.RemoteAddress(0).ToString());
        pair.DropTransport();
        Run(pair.Client, server, events, () => events.Events.Count == 5);
        Assert.AreEqual("198.51.100.2:2000", server.RemoteAddress(0).ToString());
        Assert.ThrowsExactly<ArgumentException>(() => server.RemoteAddress(1));
        server.Close(0, "bye");
        Run(pair.Client, server, events, () => server.ClientCount == 0);
        Assert.ThrowsExactly<ArgumentException>(() => server.RemoteAddress(0));
        CollectionAssert.AreEqual(
            new[]
            {
                "Connecting 0 203.0.113.7:1000 203.0.113.7:1000",
                "ClientConnected 0 203.0.113.7:1000 203.0.113.7:1000",
                "ClientSuspended 0 none 203.0.113.7:1000",
                "Connecting 1 198.51.100.2:2000 198.51.100.2:2000",
                "ClientResumed 0 198.51.100.2:2000 198.51.100.2:2000",
                "ClientDisconnected 0 none 198.51.100.2:2000",
            },
            events.Events);
    }

    [TestMethod]
    public void ATransportWithoutAnAddressReportsNone()
    {
        using var pair = GesNetworkPair.Synchronous(GesSchemaSet.Parse(Source).Network("Game").Bind(), "t"u8);
        var events = new Recorder { End = pair.Server };
        pair.Server.Poll(ref events);
        CollectionAssert.AreEqual(new[] { "ClientConnected 0 none none" }, events.Events);
    }
}
