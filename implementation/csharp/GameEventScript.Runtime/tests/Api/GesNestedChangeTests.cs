// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Api;

// Change requests at nested places (specs/HostRuntime.md#change-paths). Markdown Conformance (runtime.change-paths) owns the
// outcomes; these tests keep the rules that hold for every request, on random ones, and that no state is changed in place.
[TestClass]
public sealed class GesNestedChangeTests
{
    private const string Schemas = "schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 99 default 5, tags: :List(:Text max 4) max 3 default [] }\n"
        + "schema :Step as { name: :Text max 8, locked: :Boolean default false, card: :Card optional }\n"
        + "schema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 99 default 0 }\n"
        + "handle @Flow of :Flow with id :Number integer between 0 and 9 without overwrite\n";

    private static readonly GesHandleType Flow = GesSchemaSet.Parse([new GesSchemaSource("flow.gess", Schemas)]).HandleTypes.Single();
    private static readonly GesHandle Entry = GesHandle.Create("Flow", GesValue.GesInteger(1));

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NestedWritesLeaveTheReadStateAlone(bool lazy)
    {
        const string text = ":Record(\"Flow\", [card: :Record(\"Card\", [bio: \"a\", points: 7, tags: [\"x\"]]), steps: [:Record(\"Step\", [name: \"A\"]), :Record(\"Step\", [name: \"B\"])], wins: 1])";
        var state = Literal(text);
        if (lazy) state = Lazy(state);
        var result = GesChangeCheck.Check(Request(state,
            (GesChangeVerb.Set, "card.tags[1]", GesValue.GesText("y")),
            (GesChangeVerb.Append, "card.tags", GesValue.GesText("z")),
            (GesChangeVerb.Add, "card.points", GesValue.GesInteger(1)),
            (GesChangeVerb.Set, "steps[2].card.bio", GesValue.GesText("b"))), new Reader(state));

        Assert.AreEqual(GesTransactionReason.None, result.Reason);
        Assert.IsTrue(state.EqualsValue(Literal(text)));
        Assert.IsTrue(result.Changes[0].Proposed.EqualsValue(Literal(":Record(\"Flow\", [card: :Record(\"Card\", [bio: \"a\", points: 8, tags: [\"y\", \"z\"]]), steps: [:Record(\"Step\", [locked: false, name: \"A\"]), "
            + ":Record(\"Step\", [card: :Record(\"Card\", [bio: \"b\", points: 5, tags: []]), locked: false, name: \"B\"])], wins: 1])")));
    }

    // Two requests of verbs that carry a base, from one read state, that both pass in either order leave the same state, and a request below an element
    // never changes an element that differs from the one its author read.
    [TestMethod]
    public void RandomRequestsFromOneStateCommute()
    {
        var random = new Random(4711);
        int both = 0, moved = 0;
        for (var round = 0; round < 4000; round++)
        {
            var read = State(random);
            var first = Operations(random);
            var second = Operations(random);
            var one = Apply(Apply(read, read, first), read, second);
            var other = Apply(Apply(read, read, second), read, first);
            if (one is { } left && other is { } right)
            {
                both++;
                Assert.IsTrue(left.EqualsValue(right), $"round {round}: {left} and {right}");
            }

            var owner = State(random);
            var index = random.Next(1, 4);
            if (Apply(owner, read, [(GesChangeVerb.Set, $"steps[{index}].locked", GesValue.GesBoolean(true))]) is null) continue;
            moved++;
            Assert.IsTrue(Step(owner, index).EqualsValue(Step(read, index)), $"round {round}");
        }

        Assert.IsGreaterThan(500, both);
        Assert.IsGreaterThan(100, moved);
    }

    private static GesValue Step(in GesValue state, int index) => state.AsMap()!.Get("steps")!.Value.AsList()[index - 1];

    private static GesValue? Apply(GesValue? owner, in GesValue read, (GesChangeVerb, string, GesValue)[] operations)
    {
        if (owner is not { } state) return null;
        var result = GesChangeCheck.Check(Request(read, operations), new Reader(state));
        if (!result.Accepted) return null;
        return result.Changes.Count == 0 ? state : result.Changes[0].Proposed;
    }

    private static (GesChangeVerb, string, GesValue)[] Operations(Random random)
    {
        var operations = new (GesChangeVerb, string, GesValue)[random.Next(1, 3)];
        for (var at = 0; at < operations.Length; at++)
        {
            var step = random.Next(1, 4);
            operations[at] = random.Next(8) switch
            {
                0 => (GesChangeVerb.Set, "card.bio", Word(random)),
                1 => (GesChangeVerb.Set, "card.points", GesValue.GesInteger(random.Next(4))),
                2 => (GesChangeVerb.Set, "card", Card(random)),
                3 => (GesChangeVerb.Set, $"steps[{step}].name", Word(random)),
                4 => (GesChangeVerb.Set, $"steps[{step}].card.points", GesValue.GesInteger(random.Next(9))),
                5 => (GesChangeVerb.Set, $"steps[{step}]", NewStep(random)),
                6 => (GesChangeVerb.RemoveFirst, "steps", default),
                _ => (GesChangeVerb.Set, "card.tags[1]", Word(random)),
            };
        }

        return operations;
    }

    private static GesValue Word(Random random) => GesValue.GesText(((char)('a' + random.Next(3))).ToString());

    private static GesValue Card(Random random) => GesValue.GesRecord("Card", ("bio", Word(random)), ("points", GesValue.GesInteger(random.Next(3))), ("tags", GesValue.GesList([Word(random)])));

    private static GesValue NewStep(Random random) => random.Next(2) == 0
        ? GesValue.GesRecord("Step", ("locked", GesValue.GesBoolean(false)), ("name", Word(random)))
        : GesValue.GesRecord("Step", ("card", Card(random)), ("locked", GesValue.GesBoolean(false)), ("name", Word(random)));

    private static GesValue State(Random random)
    {
        var steps = GesValue.GesList([NewStep(random), NewStep(random), NewStep(random)]);
        return random.Next(4) == 0
            ? GesValue.GesRecord("Flow", ("steps", steps), ("wins", GesValue.GesInteger(0)))
            : GesValue.GesRecord("Flow", ("card", Card(random)), ("steps", steps), ("wins", GesValue.GesInteger(0)));
    }

    // Operations with the bases a writer who read the state sends: none where an earlier operation replaced the place.
    private static GesChangeRequest Request(in GesValue read, params (GesChangeVerb Verb, string Path, GesValue Operand)[] operations)
    {
        var sent = new List<GesChangeOperation>();
        foreach (var (verb, path, operand) in operations)
        {
            var below = path.Contains("].", StringComparison.Ordinal);
            var carries = verb is GesChangeVerb.Set or GesChangeVerb.RemoveFirst || below;
            sent.Add(new GesChangeOperation(verb, "Flow", Entry, path, operand, carries ? GesChangeBase.Of(Flow, read, path) : null));
        }

        return new GesChangeRequest(2, 1, sent);
    }

    private static GesValue Literal(string text) => GesValue.ParseLiteral(text);

    private static GesValue Lazy(in GesValue value)
    {
        if (value.ValueKind == GesBytecodeTypeKind.List)
        {
            var items = value.AsList();
            return GesValue.GesList([.. Enumerable.Range(0, items.Length).Select(at => Lazy(items[at]))]);
        }

        if (value.CustomTypeName is not { } name) return value;
        var fields = value.AsMap()!;
        return GesValue.GesRecord(new Source(name, [.. Enumerable.Range(0, fields.Length).Select(at => (fields.KeyAt(at), Lazy(fields.ValueAt(at))))]));
    }

    private sealed class Source(string name, (string Name, GesValue Value)[] fields) : IGesRecordSource
    {
        public GesRecordShape Shape { get; } = new(name, fields.Select(field => field.Name).ToArray(),
            fields.Select(field => field.Value.ValueKind is GesBytecodeTypeKind.List or GesBytecodeTypeKind.Custom ? GesRecordFieldKind.Nested : GesRecordFieldKind.Cached).ToArray());

        public int PresentFieldCount => fields.Length;

        public GesValue Field(int index) => fields[index].Value;
    }

    private sealed class Reader(GesValue state) : IGesChangeReader, IGesHandleResolver
    {
        public GesHandleAuthority Authority => GesHandleAuthority.Authoritative;

        public GesHandleType? HandleType(string typeName) => Flow;

        public IGesHandleResolver Resolver(GesHandleType handleType) => this;

        public void Resolve(GesHandleResolveCall call) => call.SetState(state);
    }
}
