// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// Party values and visibility rules at the owner (specs/Network.md#party-values, #visibility-rules): the connection's
// values, their lifetime, the usage error from inside a resolver, the server end, and the allocation-free rule test. The
// observable session behavior is covered by the network.stores and network.subscriptions conformance suites.
[TestClass]
public sealed class GesNetworkPartyTests
{
    private const string Source = """
        schema :ProfileCard as { isPublic: :Boolean, team: :Tag(#red, #blue) }
        schema :Profile as { name: :Text max 16, level: :Number integer between 0 and 9, card: :ProfileCard, rank: :Number computed by level * 2 }
        handle @Profile of :Profile with id :Text max 32
        wire schema :Note as { value: :Number integer between 0 and 9 }
        network :Account as {
          party viewer: @Profile
          party level: :Number integer between 0 and 99
          server sends :Note reliable
          server owns @Profile visible where card.isPublic or self = party.viewer or rank > 16
        }
        """;

    private static GesBoundNetwork Network() => GesSchemaSet.Parse(Source).Network("Account").Bind();

    private static GesHandleType Profile(GesBoundNetwork network) => network.Stores[0].Type;

    private static GesValue State(string name, bool isPublic) => GesValue.GesRecord("Profile", ("name", GesValue.GesText(name)), ("level", GesValue.GesInteger(name.Length - 1)),
        ("card", GesValue.GesRecord("ProfileCard", ("isPublic", GesValue.GesBoolean(isPublic)), ("team", GesValue.GesTag("red")))));

    private static GesValue Viewer(string id) => GesValue.GesMap(("viewer", GesValue.GesHandle(GesHandle.Create("Profile", GesValue.GesText(id)))));

    // A resolver that runs an action inside its call and answers every handle with a private profile.
    private sealed class Calling(Action action) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call)
        {
            action();
            call.SetState(State((string)call.Handle.Id.AsText(), false));
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => null;
    }

    // A resolver that runs an action inside its listing call and lists one profile.
    private sealed class Listing(Action action) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call) => call.SetState(State((string)call.Handle.Id.AsText(), true));

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root)
        {
            action();
            return [GesHandle.Create("Profile", GesValue.GesText("ann"))];
        }
    }

    [TestMethod]
    public void PartyValuesAreCheckedKeptWithoutVersionAndForgottenOnClose()
    {
        var connection = GesNetworkConnection.CreateServer(Network(), 0, new GesNetworkOptions { ServerSecurity = GesNetworkServerSecurity.None });
        Assert.AreEqual(0, connection.Party.AsMap()!.Length);
        var versioned = GesHandle.Create("Profile", GesValue.GesText("ann")).WithVersion(GesValue.GesInteger(4));
        connection.SetParty(GesValue.GesMap(("viewer", GesValue.GesHandle(versioned)), ("level", GesValue.GesInteger(3))));
        var party = connection.Party.AsMap()!;
        Assert.AreEqual(2, party.Length);
        Assert.IsFalse(party.Get("viewer")!.Value.Handle!.HasVersion, "A handle is kept as its identity.");
        Assert.ThrowsExactly<ArgumentException>(() => connection.SetParty(GesValue.GesMap(("level", GesValue.GesInteger(100)))));
        Assert.ThrowsExactly<ArgumentException>(() => connection.SetParty(GesValue.GesText("viewer")));
        Assert.AreEqual(2, connection.Party.AsMap()!.Length, "A rejected call changes nothing.");
        connection.SetParty(GesValue.GesMap(("level", GesValue.GesNothing())));
        Assert.AreEqual(0, connection.Party.AsMap()!.Length, "A nothing value leaves the value absent.");
        connection.SetParty(Viewer("ann"));
        connection.Close("bye");
        Assert.AreEqual(0, connection.Party.AsMap()!.Length, "A closed connection forgets its values.");
        connection.SetParty(Viewer("bob"));
        Assert.AreEqual(0, connection.Party.AsMap()!.Length, "After close the call has no effect.");
    }

    [TestMethod]
    public void SetPartyFromInsideAResolverIsAUsageError()
    {
        var network = Network();
        using var pair = GesNetworkPair.Synchronous(network, "t"u8);
        var server = pair.Server.Connection(0);
        Exception? failure = null;
        server.Own(Profile(network), new Calling(() =>
        {
            try
            {
                server.SetParty(Viewer("ann"));
            }
            catch (InvalidOperationException exception)
            {
                failure = exception;
            }
        }));
        pair.Client.Connection.Resolve([GesHandle.Create("Profile", GesValue.GesText("ann"))]);
        for (var round = 0; round < 4; round++) pair.Advance(1000);
        Assert.IsInstanceOfType<InvalidOperationException>(failure);
        Assert.AreEqual(0, server.Party.AsMap()!.Length);
    }

    [TestMethod]
    public void SetPartyFromInsideAListingIsAUsageError()
    {
        var network = Network();
        using var pair = GesNetworkPair.Synchronous(network, "t"u8);
        var server = pair.Server.Connection(0);
        Exception? failure = null;
        server.Own(Profile(network), new Listing(() =>
        {
            try
            {
                server.SetParty(Viewer("ann"));
            }
            catch (InvalidOperationException exception)
            {
                failure = exception;
            }
        }));
        Assert.AreEqual(GesNetworkSendStatus.Queued, pair.Client.Connection.Fetch(Profile(network), ""));
        for (var round = 0; round < 4; round++) pair.Advance(1000);
        Assert.IsInstanceOfType<InvalidOperationException>(failure);
        Assert.AreEqual(0, server.Party.AsMap()!.Length);
    }

    [TestMethod]
    public void ServerEndSetsThePartyOfOneClient()
    {
        using var pair = GesNetworkPair.Synchronous(Network(), "t"u8);
        pair.Server.SetParty(0, Viewer("ann"));
        Assert.AreEqual(1, pair.Server.Connection(0).Party.AsMap()!.Length);
        pair.Server.SetParty(0, default);
        Assert.AreEqual(0, pair.Server.Connection(0).Party.AsMap()!.Length);
        Assert.ThrowsExactly<ArgumentException>(() => pair.Server.SetParty(5, default));
    }

    [TestMethod]
    public void ResolverReadsThePartyValuesOfTheCall()
    {
        var network = Network();
        var store = network.Stores[0];
        var call = new GesHandleResolveCall(GesHandle.Create("Profile", GesValue.GesText("ann")), store.Type, partyValues: Viewer("ann"));
        Assert.AreEqual(1, call.PartyValues.AsMap()!.Length);
        call = new GesHandleResolveCall(GesHandle.Create("Profile", GesValue.GesText("ann")), store.Type);
        Assert.AreEqual(0, call.PartyValues.AsMap()!.Length, "Without party values the call passes an empty Map.");
        Assert.IsTrue(GesSchemaValues.IsVisible(store, State("bob", true), GesHandle.Create("Profile", GesValue.GesText("bob"))));
        Assert.IsFalse(GesSchemaValues.IsVisible(store, State("ann", false), GesHandle.Create("Profile", GesValue.GesText("ann"))));
        Assert.IsTrue(GesSchemaValues.IsVisible(store, State("ann", false), GesHandle.Create("Profile", GesValue.GesText("ann")), Viewer("ann")));
        Assert.IsTrue(GesSchemaValues.IsVisible(store, State("abcdefghij", false), GesHandle.Create("Profile", GesValue.GesText("x"))), "The rule reads a computed field: level 9 gives rank 18.");
        Assert.ThrowsExactly<ArgumentException>(() => GesSchemaValues.IsVisible(store, State("ann", false), GesHandle.Create("Profile", GesValue.GesText("ann")), GesValue.GesMap(("guest", GesValue.GesBoolean(true)))));
    }

    [TestMethod]
    [TestCategory("Allocation")]
    [DoNotParallelize]
    public void WarmedVisibilityRuleAllocatesNothing()
    {
        var store = Network().Stores[0];
        var rule = store.Visibility!;
        var stateSchema = store.Type.Resolved.State!;
        var party = Viewer("ann").AsMap();
        var states = new[] { State("ann", false), State("bob", true), State("cid", false), State("abcdefghij", false) };
        var handles = states.Select(state => GesHandle.Create("Profile", state.AsMap()!.Get("name")!.Value)).ToArray();
        var scope = new GesSchemaValues.StateScope();
        var visible = 0;
        void Round()
        {
            for (var index = 0; index < states.Length; index++)
                if (GesSchemaValues.Visible(rule, stateSchema, states[index], handles[index], party, scope)) visible++;
        }

        Round();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 1000; round++) Round();
        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.AreEqual(3 * 1001, visible, "ann to its viewer, the public bob and the rank of the long name.");
    }

    [TestMethod]
    [TestCategory("Allocation")]
    [DoNotParallelize]
    public void WarmedMetaMembersAllocateNothing()
    {
        var network = GesSchemaSet.Parse("""
            schema :Open as { open: :Boolean, peer: @Slot }
            wire schema :Note as { value: :Number integer between 0 and 9 }
            handle @Guild with id :Number integer between 0 and 999
            handle @Slot of :Open keyed by @Guild with part :Number integer between 0 and 9
            network :Game as {
              party guild: @Guild
              party slot: @Slot
              server sends :Note reliable
              server owns @Slot visible where self.@root = party.guild and self.@part < 5 or self.@root.@id > party.slot.@root.@id + 100 or
                peer.@root <> party.slot.@root and open
            }
            """).Network("Game").Bind();
        var store = network.Stores[0];
        GesHandle Guild(long id) => GesHandle.Create("Guild", GesValue.GesInteger(id));
        GesHandle Slot(long id, long part) => GesHandle.CreateKeyed("Slot", Guild(id), GesValue.GesInteger(part));
        var party = GesValue.GesMap(("guild", GesValue.GesHandle(Guild(7))), ("slot", GesValue.GesHandle(Slot(3, 1)))).AsMap();
        var state = GesValue.GesRecord("Open", ("open", GesValue.GesBoolean(true)), ("peer", GesValue.GesHandle(Slot(3, 9))));
        var handles = new[] { Slot(7, 4), Slot(7, 5), Slot(8, 4), Slot(104, 0) };
        var scope = new GesSchemaValues.StateScope();
        var visible = 0;
        void Round()
        {
            foreach (var handle in handles)
                if (GesSchemaValues.Visible(store.Visibility!, store.Type.Resolved.State!, state, handle, party, scope)) visible++;
        }

        Round();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 1000; round++) Round();
        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.AreEqual(2 * 1001, visible, "Part 4 of the guild and the guild whose id is large enough.");
    }
}
