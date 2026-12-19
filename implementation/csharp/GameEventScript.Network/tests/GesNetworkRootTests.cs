// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// The entries of a removed root where the corpus would need 64 KiB of frames or a state no call can produce: the removal of
// its attached entries over several pages, the removal of its keyed entries that comes with the same commit, and an entry
// that lost its root before the commit (specs/HostRuntime.md#entries-and-their-root, specs/Network.md#attached-types).
[TestClass]
public sealed class GesNetworkRootTests
{
    private const int Seats = 500;

    private const string Source = """
        schema :Account as { name: :Text max 16 }
        schema :Item as { label: :Text max 16 }
        handle @Account of :Account with id :Number integer between 0 and 999
        handle @Seat of :Item attached to @Account with part :Text max 240
        handle @Inventory of :Item keyed by @Account on remove cascade
        wire schema :Tick as { v: :Number integer between 0 and 255 }
        network :Game as {
          server publishes :Tick latest
          server owns @Account {
            as @Account
            attached @Seat
          }
          server owns @Inventory
        }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse(Source);

    private static readonly GesHandle First = GesHandle.Create("Account", GesValue.GesInteger(1));

    [TestMethod]
    public void RemovingARootRemovesItsEntriesOverSeveralPages()
    {
        var options = GesNetworkOptions.InProcess();
        options.DeflateTransfers = false;
        using var pair = GesNetworkPair.Synchronous(Set.Network("Game").Bind(), "t"u8, options);
        var host = Host(pair.Server.StoreListener);
        var document = new StringBuilder(":Store(@Account, @Seat, @Inventory)\n@Account {\n  1: [name: 'one']\n  2: [name: 'two']\n}\n@Seat {\n");
        for (var seat = 0; seat < Seats; seat++) document.Append($"  1/'{Part(seat)}': [label: 'a']\n");
        document.Append($"  2/'{Part(0)}': [label: 'b']\n}}\n@Inventory {{\n  1: [label: 'sword']\n  2: [label: 'bow']\n}}\n");
        Assert.IsTrue(host.LoadStores(document.ToString()).IsCommitted);
        var server = new Changes();
        var client = new Changes();
        Poll();
        var owner = pair.Server.Connection(0);
        foreach (var type in Set.HandleTypes) owner.Own(type, host.Storage.Store(type.Name)!);
        Assert.IsTrue(pair.Client.Connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Seat")));
        Assert.IsTrue(pair.Client.Connection.ChangeRoute.Subscribe(GesSubscriptionTarget.ForStore("Inventory")));
        Poll();
        Assert.HasCount(Seats + 1, Store("Seat").Entries);
        client.Removed.Clear();

        var answers = new Answers();
        host.SubmitChangeRequest(new GesChangeRequest(1, 1, [new GesChangeOperation(GesChangeVerb.Remove, "Account", First, null, 0, default)]), answers);
        host.ExecuteFrame(10_000);
        Assert.AreEqual(GesTransactionReason.None, answers.Last!.Reason);
        Assert.IsGreaterThan(65536L, owner.QueuedSendBytes, "The removals take more than one frame.");
        Poll();

        Assert.AreEqual($"Inventory 1, Seat {Seats}", string.Join(", ", client.Removed.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => $"{item.Key} {item.Value}")));
        Assert.AreEqual($"@Seat:2/{Part(0)}", Store("Seat").Entries.Single().Handle.ToString());
        Assert.AreEqual("@Inventory:2", Store("Inventory").Entries.Single().Handle.ToString());

        GesStore Store(string name) => pair.Client.Connection.Store(Set.HandleTypes.Single(type => type.Name == name));

        void Poll()
        {
            for (var round = 0; round < 4; round++)
            {
                pair.Client.Poll(ref client);
                pair.Server.Poll(ref server);
            }

            pair.Client.Poll(ref client);
        }
    }

    [TestMethod]
    public void AnEntryThatLostItsRootBeforeTheCommitMayChangeAndGo()
    {
        var host = Host(null);
        Assert.IsTrue(host.LoadStores(":Store(@Account, @Inventory)\n@Account {\n  1: [name: 'one']\n}\n@Inventory {\n  1: [label: 'sword']\n}\n").IsCommitted);
        // No call leaves such an entry behind, so the root disappears beneath the storage.
        var accounts = host.Storage.Store("Account")!;
        accounts.Remove(accounts.Find(First));
        var inventory = GesHandle.Create("Inventory", First.Id);

        Assert.AreEqual(GesTransactionReason.None, Decide(1, Label("bow")));
        Assert.AreEqual(GesTransactionReason.None, Decide(2, new(GesChangeVerb.Remove, "Inventory", inventory, null, 0, default), Label("new")));
        Assert.AreEqual(GesTransactionReason.None, Decide(3, new GesChangeOperation(GesChangeVerb.Remove, "Inventory", inventory, null, 0, default)));
        // Once it is gone, creating it again needs the root.
        Assert.AreEqual(GesTransactionReason.MissingRoot, Decide(4, Label("last")));

        GesChangeOperation Label(string label) => new(GesChangeVerb.Set, "Inventory", inventory, "label", 0, GesValue.GesText(label));

        GesTransactionReason Decide(long transaction, params GesChangeOperation[] operations)
        {
            var answers = new Answers();
            host.SubmitChangeRequest(new GesChangeRequest(1, transaction, operations), answers);
            host.ExecuteFrame(10_000);
            return answers.Last!.Reason;
        }
    }

    private static string Part(int seat) => $"{seat:D3}" + new string((char)('a' + seat % 26), 220);

    private static GameEventScriptHost Host(IGesStoreListener? listener)
    {
        var builder = GameEventScriptHost.CreateBuilder();
        foreach (var type in Set.HandleTypes)
        {
            builder.WithHandleStorage(type);
            if (listener is not null) builder.WithStoreListener(type.Name, listener);
        }

        var host = builder.Build();
        host.Start();
        return host;
    }

    private sealed class Answers : IGesChangeAnswerSink
    {
        internal GesChangeAnswer? Last { get; private set; }

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer) => Last = answer;
    }

    // The entries an end heard as removed, by type.
    private sealed class Changes : IGesNetworkEndHandler
    {
        internal Dictionary<string, int> Removed { get; } = [];

        public void Handle(GesNetworkEndEvent networkEvent)
        {
            if (networkEvent.Kind != GesNetworkEndEventKind.StoreUpdated) return;
            foreach (var removal in networkEvent.Removed) Removed[removal.Handle.TypeName] = Removed.GetValueOrDefault(removal.Handle.TypeName) + 1;
        }
    }
}
