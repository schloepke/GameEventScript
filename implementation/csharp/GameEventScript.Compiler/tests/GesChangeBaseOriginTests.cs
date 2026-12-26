// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Tests.Native.Compiler;

// A base made from the state object a host stores is accepted without encoding the current value again. It only ever accepts: every
// request answers and changes exactly what it does with the same base made of its bytes or hash (specs/HostRuntime.md#change-bases).
// The same requests without bases stand for a check that accepts every base, and show that the comparison finds one. Mirrors the
// Swift tests (ChangeBaseOriginTests).
[TestClass]
public sealed class GesChangeBaseOriginTests
{
    private const string Schemas = """
        schema :Step as { name: :Text max 16, rank: :Number integer between 0 and 99 default 0 }
        schema :Flow as {
          name: :Text max 40 default 'new'
          points: :Number integer between 0 and 999 default 0
          steps: :List(:Step) max 6 default []
          size: :Number computed by points + 1
        }
        schema :Loose as { points: :Number default 0, free: :List default [] }
        projection :FlowCard of :Flow as { name }
        handle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision
        handle @Kept of :Flow with id :Number integer between 0 and 999 conflicts keep max 1000
        handle @Loose of :Loose with id :Number integer between 0 and 999
        """;

    private static readonly string?[] Paths = [null, "points", "steps", "steps[1]", "steps[2].name"];

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("origin.gess", Schemas)]);

    private static readonly IReadOnlyList<GesHandleType> Types = Set.HandleTypes;

    private static readonly IReadOnlyList<GesHandleType> OtherTypes = GesSchemaSet.Parse([new GesSchemaSource("origin.gess", Schemas)]).HandleTypes;

    private long _transaction;

    [TestMethod]
    [DataRow("Flow")]
    [DataRow("Kept")]
    public void EveryCaseAnswersAsWithABaseOfBytes(string name)
    {
        var type = Types.Single(type => type.Name == name);
        var other = OtherTypes.Single(type => type.Name == name);
        var entry = Id(name, 1);
        foreach (var path in Paths)
        {
            GesChangeBase Of(Side side) => GesChangeBase.Of(type, side.State(entry), path)!;

            Case("current", true, GesTransactionReason.None, Of);
            Case("the Record without computed fields", true, GesTransactionReason.None, side => GesChangeBase.Of(type, side.Host.Storage.Store(name)!.Record(0), path)!);
            Case("after a change of another entry", true, GesTransactionReason.None, side =>
            {
                var made = Of(side);
                side.Set(Id(name, 2), null, Flow("other", 5));
                return made;
            });
            Case("stale", false, GesTransactionReason.Conflict, side =>
            {
                var made = Of(side);
                side.Set(entry, path, Value(path, 7));
                return made;
            });
            Case("changed elsewhere", false, path is null ? GesTransactionReason.Conflict : GesTransactionReason.None, side =>
            {
                var made = Of(side);
                side.Set(entry, "name", GesValue.GesText("elsewhere"));
                return made;
            });
            Case("changed and changed back", false, GesTransactionReason.None, side =>
            {
                var made = Of(side);
                var before = path == "steps[2].name" ? GesValue.GesText("a step1") : GesStatePlaces.Read(type.Resolved.State!, side.State(entry), Place(path));
                side.Set(entry, path, Value(path, 7));
                side.Set(entry, path, Copy(before));
                return made;
            });
            Case("a copy of the state", false, GesTransactionReason.None, side => GesChangeBase.Of(type, Copy(side.State(entry)), path)!);
            Case("a Map of the state", false, GesTransactionReason.None, side => GesChangeBase.Of(type, GesValue.GesMap(Copy(side.State(entry)).AsMap()!), path)!);
            Case("another host", false, GesTransactionReason.None, _ => Of(new Side(Bases.Made)));
            Case("another type object", false, GesTransactionReason.None, side => GesChangeBase.Of(other, side.State(entry), path)!);
            Case("removed", false, GesTransactionReason.Conflict, side =>
            {
                var made = Of(side);
                side.Submit([new(GesChangeVerb.Remove, name, entry, null, default)]);
                return made;
            });
            Case("removed and created again", false, GesTransactionReason.None, side =>
            {
                var made = Of(side);
                var state = Copy(side.State(entry));
                side.Submit([new(GesChangeVerb.Remove, name, entry, null, default)]);
                side.Set(entry, null, state);
                return made;
            });
            Case("reset", false, GesTransactionReason.Conflict, side =>
            {
                var made = Of(side);
                side.Restart(keepStorage: false);
                return made;
            });
            Case("reset and created again", false, GesTransactionReason.None, side =>
            {
                var made = Of(side);
                side.Restart(keepStorage: false);
                side.Fill();
                return made;
            });
            Case("reset that keeps the storage", null, GesTransactionReason.None, side =>
            {
                var made = Of(side);
                side.Restart(keepStorage: true);
                return made;
            });
            Case("the same stores loaded", null, GesTransactionReason.None, side =>
            {
                var made = Of(side);
                Assert.IsTrue(side.Host.LoadStores(side.Host.PrintStores(["Flow", "Kept"])).IsCommitted);
                return made;
            });
            Case("other stores loaded", false, GesTransactionReason.Conflict, side =>
            {
                var made = Of(side);
                Assert.IsTrue(side.Host.LoadStores(":Store(@Flow, @Kept)\n").IsCommitted);
                return made;
            });
            if (path is null) continue;
            Case("the base of another path", false, GesTransactionReason.Conflict, side => GesChangeBase.Of(type, side.State(entry), path == "name" ? "points" : "name")!);
            Case("a state of some fields", false, GesTransactionReason.None, side =>
            {
                var field = path.Split('[')[0];
                return GesChangeBase.Of(type, GesValue.GesRecord("Flow", (field, side.State(entry).AsMap()!.Get(field)!.Value)), path)!;
            });

            void Case(string label, bool? hit, GesTransactionReason expected, Func<Side, GesChangeBase> make) =>
                Compare($"{name} {path} {label}", expected, side =>
                {
                    var made = make(side);
                    if (hit is { } wanted && side.Bases == Bases.Made) Assert.AreEqual(wanted, side.Hits(made, entry, path), $"{name} {path} {label}");
                    return [new(GesChangeVerb.Set, name, entry, path, Value(path, 9), side.Carry(made))];
                });
        }

        // A projection is another object, whose fields have bases and which has none as a whole.
        foreach (var stale in new[] { false, true })
        {
            Compare($"{name} projection {stale}", stale ? GesTransactionReason.Conflict : GesTransactionReason.None, side =>
            {
                var card = GesSchemaValues.Project(Set.Schema("FlowCard"), side.State(entry));
                Assert.ThrowsExactly<ArgumentException>(() => GesChangeBase.Of(type, card));
                var made = GesChangeBase.Of(type, card, "name")!;
                Assert.IsFalse(side.Hits(made, entry, "name"));
                if (stale) side.Set(entry, "name", GesValue.GesText("stale"));
                return [new(GesChangeVerb.Set, name, entry, "name", GesValue.GesText("next"), side.Carry(made))];
            });
        }
    }

    // A base always stands for the committed entry, whatever the request changed before.
    [TestMethod]
    [DataRow("Flow")]
    [DataRow("Kept")]
    public void AnEarlierOperationOfTheRequestChangesNoBase(string name)
    {
        var type = Types.Single(type => type.Name == name);
        var entry = Id(name, 1);
        GesChangeBase Of(Side side, string? path) => side.Carry(GesChangeBase.Of(type, side.State(entry), path)!)!;

        Compare("two places", GesTransactionReason.None, side => [
            new(GesChangeVerb.Set, name, entry, "points", GesValue.GesInteger(3), Of(side, "points")),
            new(GesChangeVerb.Set, name, entry, "steps", Steps(4), Of(side, "steps")),
        ]);
        Compare("the same place twice", GesTransactionReason.None, side => [
            new(GesChangeVerb.Add, name, entry, "points", GesValue.GesInteger(3)),
            new(GesChangeVerb.Set, name, entry, "points", GesValue.GesInteger(4), Of(side, "points")),
            new(GesChangeVerb.Set, name, entry, null, Flow("all", 5), Of(side, null)),
        ]);
        Compare("removed before", GesTransactionReason.None, side => [
            new(GesChangeVerb.Remove, name, entry, null, default, Of(side, null)),
            new(GesChangeVerb.Set, name, entry, null, Flow("again", 5), Of(side, null)),
        ]);
        Compare("one stale", GesTransactionReason.Conflict, side =>
        {
            var points = Of(side, "points");
            side.Set(entry, "points", GesValue.GesInteger(77));
            return [
                new(GesChangeVerb.Set, name, entry, "name", GesValue.GesText("fresh"), Of(side, "name")),
                new(GesChangeVerb.Set, name, entry, "points", GesValue.GesInteger(4), points),
            ];
        });
        Compare("a broken rule after", GesTransactionReason.FieldRule, side => [
            new(GesChangeVerb.Set, name, entry, "name", GesValue.GesText("fresh"), Of(side, "name")),
            new(GesChangeVerb.Set, name, entry, "points", GesValue.GesInteger(5000), Of(side, "points")),
        ]);
    }

    // A source other than the host's own storage may give any object: a base of its state is encoded and compared.
    [TestMethod]
    public void AStateOfANativeSourceIsNeverTaken()
    {
        var type = Types.Single(type => type.Name == "Kept");
        var entry = Id("Kept", 1);
        var source = new Source { States = { [entry] = Flow("source", 1) } };
        var host = GameEventScriptHost.CreateBuilder().WithHandleSource(type, source).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var answers = new Answers();
        foreach (var path in Paths[..3])
        {
            source.States[entry] = Flow("source", 1);
            var made = GesChangeBase.Of(type, source.States[entry], path)!;
            Assert.AreEqual("None", Set());
            // The same object with another state behind the handle.
            source.States[entry] = Flow("changed", 50);
            Assert.AreEqual("Conflict", Set());

            string Set()
            {
                host.SubmitChangeRequest(new GesChangeRequest(1, ++_transaction, [new(GesChangeVerb.Set, "Kept", entry, path, Value(path, 9), made)]), answers);
                host.RunToCompletion();
                return answers.Last!.Reason.ToString();
            }
        }

        // The check without a host reads into a store of its own as well.
        var state = Flow("checked", 1);
        source.States[entry] = state;
        var request = new GesChangeRequest(1, 1, [new(GesChangeVerb.Set, "Kept", entry, null, Flow("next", 2), GesChangeBase.Of(type, state))]);
        Assert.IsTrue(GesChangeCheck.Check(request, source).Accepted);
        source.States[entry] = Flow("checked", 3);
        Assert.AreEqual(GesTransactionReason.Conflict, GesChangeCheck.Check(request, source).Reason);
    }

    // The fields of an external value in free data change under the same Record, so the object proves nothing there.
    [TestMethod]
    public void AStateWithFreeDataIsNeverTaken()
    {
        var type = Types.Single(type => type.Name == "Loose");
        var entry = Id("Loose", 1);
        foreach (var path in new[] { null, "points", "free" })
        {
            var transcripts = new List<string>();
            foreach (var bases in new[] { Bases.Made, Bases.Bytes })
            {
                var probe = new Probe();
                var side = new Side(bases);
                side.Set(entry, null, GesValue.GesRecord("Loose", ("points", GesValue.GesInteger(1)), ("free", GesValue.GesList([GesValue.GesExternal(probe)]))));
                var made = GesChangeBase.Of(type, side.State(entry), path);
                if (made is null) continue;
                Assert.IsFalse(side.Hits(made, entry, path));
                probe.Value = 8;
                side.Submit([new(GesChangeVerb.Set, "Loose", entry, path, path is null ? GesValue.GesRecord("Loose", ("points", GesValue.GesInteger(9))) : path == "free" ? GesValue.GesList([]) : GesValue.GesInteger(9), side.Carry(made))]);
                transcripts.Add(string.Join("\n", side.Heard));
            }

            if (transcripts.Count > 0) Assert.AreEqual(transcripts[1], transcripts[0]);
        }
    }

    // What a base was made from is no part of it.
    [TestMethod]
    public void TheOriginIsNoPartOfTheBase()
    {
        var type = Types.Single(type => type.Name == "Flow");
        var side = new Side(Bases.Made);
        foreach (var path in Paths)
        {
            var made = GesChangeBase.Of(type, side.State(Id("Flow", 1)), path)!;
            var sent = Sent(made);
            Assert.AreEqual(sent, made);
            Assert.AreEqual(made, sent);
            Assert.AreEqual(sent.GetHashCode(), made.GetHashCode());
            Assert.AreEqual(sent.Hash, made.Hash);
            CollectionAssert.AreEqual(sent.Bytes.ToArray(), made.Bytes.ToArray());
            Assert.IsTrue(side.Hits(made, Id("Flow", 1), path));
            Assert.IsFalse(side.Hits(sent, Id("Flow", 1), path));
        }
    }

    // Neither the host nor its transaction log keeps the states of the bases of a settled request.
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ASettledRequestLeavesNoState(bool conflict)
    {
        var side = new Side(Bases.Made);
        var state = Submit();
        for (var later = 6; later < 9; later++) side.Submit([new(GesChangeVerb.Set, "Flow", Id("Flow", 1), null, Flow("later", later))]);
        // An entry keeps its state before a change until the next read, which takes over what is the same.
        Assert.IsNotNull(side.State(Id("Flow", 1)).AsMap());
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.IsFalse(state.IsAlive);
        GC.KeepAlive(side);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        WeakReference Submit()
        {
            var entry = Id("Flow", 1);
            var held = side.State(entry);
            var made = GesChangeBase.Of(Types.Single(type => type.Name == "Flow"), held)!;
            if (conflict) side.Set(entry, "points", GesValue.GesInteger(70));
            side.Submit([new(GesChangeVerb.Set, "Flow", entry, null, Flow("next", 5), made)]);
            Assert.StartsWith(conflict ? "Conflict" : "None", side.Heard[^2]);
            return new WeakReference(held.ObjectValue);
        }
    }

    // Random requests with bases of now and of before, on every path, between loads, resets and removals.
    [TestMethod]
    public void RandomRequestsAnswerAsWithBasesOfBytes()
    {
        foreach (var seed in new uint[] { 0x5EED, 0xC0DE, 0x7A11 })
        {
            var random = new Generator(seed);
            var sides = new[] { new Side(Bases.Made), new Side(Bases.Bytes), new Side(Bases.None) };
            int hits = 0, conflicts = 0, accepted = 0, found = 0;
            var held = sides.Select(_ => new List<(string Type, int Id, string? Path, GesChangeBase Base)>()).ToArray();
            for (var round = 0; round < 1500; round++)
            {
                var kind = random.Next(40);
                var picks = Enumerable.Range(0, 1 + random.Next(4)).Select(_ => (Type: random.Next(2) == 0 ? "Flow" : "Kept", Id: random.Next(3), Path: Paths[random.Next(Paths.Length)], Value: random.Next(4), Verb: random.Next(12), Old: random.Next(3) == 0 ? random.Next(30) : -1)).ToArray();
                for (var index = 0; index < sides.Length; index++)
                {
                    var side = sides[index];
                    side.Heard.Clear();
                    // The side without bases goes on from the state of the others.
                    if (side.Bases == Bases.None) Assert.IsTrue(side.Host.LoadStores(sides[1].Before).IsCommitted);
                    side.Before = side.Host.PrintStores(["Flow", "Kept"]);
                    if (kind == 0)
                    {
                        if (side.Bases != Bases.None) Assert.IsTrue(side.Host.LoadStores(side.Before).IsCommitted);
                        continue;
                    }

                    if (kind == 1)
                    {
                        if (side.Bases != Bases.None) side.Restart(keepStorage: picks[0].Value > 0);
                        continue;
                    }

                    var operations = new List<GesChangeOperation>();
                    foreach (var pick in picks)
                    {
                        var (typeName, id, path) = (pick.Type, pick.Id, pick.Path);
                        GesChangeBase? made;
                        if (pick.Old >= 0 && pick.Old < held[index].Count) (typeName, id, path, made) = held[index][^(pick.Old + 1)];
                        else
                        {
                            var state = side.Host.StoredState(Id(typeName, id))?.State ?? default;
                            made = GesChangeBase.Of(Types.Single(type => type.Name == typeName), state, path);
                            if (made is not null) held[index].Add((typeName, id, path, made));
                        }

                        var entry = Id(typeName, id);
                        if (index == 0 && made is not null && side.Hits(made, entry, path)) hits++;
                        operations.Add(path is null && pick.Verb == 0
                            ? new(GesChangeVerb.Remove, typeName, entry, null, default, side.Carry(made))
                            : new(GesChangeVerb.Set, typeName, entry, path, Value(path, pick.Value), side.Carry(made)));
                    }

                    side.Submit([.. operations]);
                }

                Assert.AreEqual(sides[1].Text, sides[0].Text, $"round {round}");
                if (kind < 2) continue;
                if (sides[1].Text.StartsWith("Conflict", StringComparison.Ordinal)) conflicts++;
                if (sides[1].Text.StartsWith("None", StringComparison.Ordinal)) accepted++;
                if (sides[2].Heard[0] != sides[1].Heard[0]) found++;
            }

            Assert.IsGreaterThan(300, hits);
            Assert.IsGreaterThan(200, conflicts);
            Assert.IsGreaterThan(200, accepted);
            Assert.IsGreaterThan(200, found);
        }
    }

    // One request on three hosts: with the bases as made, with the same bases made of their bytes or hash, and without. The first two
    // agree in everything; one that ends in a conflict does not without bases, so a check that accepts every base fails here.
    private static void Compare(string label, GesTransactionReason expected, Func<Side, GesChangeOperation[]> make)
    {
        var sides = new[] { new Side(Bases.Made), new Side(Bases.Bytes), new Side(Bases.None) };
        foreach (var side in sides)
        {
            var operations = make(side);
            side.Heard.Clear();
            side.Submit(operations);
        }

        Assert.AreEqual(sides[1].Text, sides[0].Text, label);
        Assert.StartsWith(expected.ToString(), sides[1].Text, label);
        if (expected == GesTransactionReason.Conflict) Assert.AreNotEqual(sides[1].Text, sides[2].Text, label);
    }

    private static GesChangePath Place(string? path) => path is null ? default : GesChangePath.Parse(path)!.Value;

    private static GesHandle Id(string type, long id) => GesHandle.Create(type, GesValue.GesInteger(id));

    private static GesValue Step(string name, long rank) => GesValue.GesRecord("Step", ("name", GesValue.GesText(name)), ("rank", GesValue.GesInteger(rank)));

    private static GesValue Steps(long rank) => GesValue.GesList([Step("a", rank), Step("a step" + rank, 2), Step("c", 3)]);

    private static GesValue Flow(string name, long points) =>
        GesValue.GesRecord("Flow", ("name", GesValue.GesText(name)), ("points", GesValue.GesInteger(points)), ("steps", Steps(points % 100)));

    // A value of the place that no other number gives.
    private static GesValue Value(string? path, long number) => path switch
    {
        null => Flow("flow" + number, number),
        "points" => GesValue.GesInteger(number),
        "steps" => Steps(number),
        "steps[1]" => Step("first", number),
        _ => GesValue.GesText("step" + number),
    };

    // An equal value of other objects.
    private static GesValue Copy(GesValue value)
    {
        if (value.Kind == GesBytecodeTypeKind.List)
        {
            var items = new GesValue[value.AsList().Length];
            for (var index = 0; index < items.Length; index++) items[index] = Copy(value.AsList()[index]);
            return GesValue.GesList(items);
        }

        if (value.CustomTypeName is not { } name || value.AsMap() is not { } map) return value;
        return GesValue.GesRecord(name, map.Where(pair => pair.Key != "size").Select(pair => (pair.Key, Copy(pair.Value))).ToArray());
    }

    private static GesChangeBase Sent(GesChangeBase made) => made.Kind switch
    {
        GesChangeBaseKind.Absent => GesChangeBase.Absent,
        GesChangeBaseKind.Bytes => GesChangeBase.FromBytes(made.Bytes),
        _ => GesChangeBase.FromHash(made.Hash),
    };

    private enum Bases
    {
        Made,
        Bytes,
        None,
    }

    private sealed class Side : IGesChangeAnswerSink
    {
        private long _transaction;

        internal Side(Bases bases)
        {
            Bases = bases;
            var builder = GameEventScriptHost.CreateBuilder();
            foreach (var type in Types) builder.WithHandleStorage(type);
            Host = builder.Build();
            Assert.AreEqual(GesStartState.Ready, Host.Start().State);
            Fill();
        }

        internal Bases Bases { get; }

        internal GameEventScriptHost Host { get; }

        internal List<string> Heard { get; } = [];

        internal string Text => string.Join("\n", Heard);

        internal string Before { get; set; } = "";

        internal GesValue State(GesHandle entry) => Host.StoredState(entry)!.Value.State;

        internal GesChangeBase? Carry(GesChangeBase? made) => Bases switch { Bases.Made => made, Bases.Bytes when made is not null => Sent(made), _ => null };

        // Whether the check takes the base for the entry's current value without encoding that.
        internal bool Hits(GesChangeBase made, GesHandle entry, string? path)
        {
            var store = Host.Storage.Store(entry.TypeName)!;
            var slot = store.Find(entry);
            return slot >= 0 && made.IsOfCurrent(store, slot, Place(path));
        }

        internal void Fill()
        {
            Set(Id("Flow", 1), null, Flow("first", 1));
            Set(Id("Kept", 1), null, Flow("first", 1));
        }

        internal void Set(GesHandle entry, string? path, GesValue value)
        {
            Submit([new(GesChangeVerb.Set, entry.TypeName, entry, path, value)]);
            Assert.StartsWith("None", Heard[^2]);
        }

        internal void Submit(GesChangeOperation[] operations)
        {
            Host.SubmitChangeRequest(new GesChangeRequest(1, ++_transaction, operations), this);
            Host.RunToCompletion();
            Heard.Add(Host.PrintStores());
        }

        internal void Restart(bool keepStorage)
        {
            Host.Reset(keepStorage);
            Assert.AreEqual(GesStartState.Ready, Host.Start().State);
        }

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer) =>
            Heard.Add($"{answer.Reason} {answer.Detail} {answer.Conflicts} {string.Join(",", answer.Issues.Select(issue => $"{issue.Operation} {issue.Detail}"))}");
    }

    private sealed class Answers : IGesChangeAnswerSink
    {
        internal GesChangeAnswer? Last { get; private set; }

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer) => Last = answer;
    }

    // Gives its own objects and forgets what a request commits, so that its state is still the object a base was made from.
    private sealed class Source : IGesHandleSource, IGesChangeReader
    {
        internal Dictionary<GesHandle, GesValue> States { get; } = [];

        public void Resolve(GesHandleResolveCall call)
        {
            if (States.TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [.. States.Keys];

        public void Commit(IReadOnlyList<GesHandleChange> changes)
        {
        }

        public GesHandleType? HandleType(string typeName) => Types.FirstOrDefault(type => type.Name == typeName);

        public IGesHandleResolver Resolver(GesHandleType type) => this;
    }

    private sealed class Probe : IGesExternalValue
    {
        internal long Value { get; set; } = 1;

        public GesExternalTypeDefinition Definition { get; } = new("Probe", [new GesExternalTypeFieldDefinition("value", GesBytecodeTypeKind.Float)], []);

        public GesValue? GetField(string fieldName) => GesValue.GesInteger(Value);
    }

    // The same sequence in both ports.
    private sealed class Generator(uint seed)
    {
        private uint _state = seed;

        internal int Next(int bound)
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (int)(_state % (uint)bound);
        }
    }
}
