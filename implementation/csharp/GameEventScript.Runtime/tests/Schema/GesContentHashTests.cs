// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Schema;

// The streaming content hash writer against the content hash by its definition (normalize, product JSON tree, text,
// SHA-256): every state the definition hashes gives the same hash without the writer giving up, and every state it rejects
// makes the writer give up, so the public hash reports the same failure. The shared corpus pins the vectors of both ports.
[TestClass]
public sealed class GesContentHashTests
{
    private const string Schemas = """
        schema :Bound as { low: :Number integer between 0 and 9, high: :Number integer between 0 and 9 }
        schema :Ring as { radius: :Quantity(m), label: :Text max 16 optional }
        abstract schema :Named as { name: :Text max 16 }
        schema :Badge as { with :Named, rank: :Number integer between 0 and 9 default 1 }
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        schema :Probe as {
          zeta: :Text max 64
          alpha: :Number
          armed: :Boolean default false
          level: :Number default 3
          copy: :Number default level
          share: :Percentage optional
          spot: :Point(m) optional
          drift: :Vector(m/s) optional
          inner: :Bound optional
          shape: :Bound | :Ring optional
          badge: :Badge optional
          bounds: :List(:Bound) max 8 optional
          nested: :List(:List(:Bound) max 4) max 4 optional
          rings: :Map(@Target → :Ring) max 8 optional
          targets: :Map(@Target → :Bound) max 4 optional
          cells: :List(:Number integer between 0 and 3) exactly 3 default 2
          target: @Target optional
          free: :Text max 999 optional
          more: :Text max 999 optional
        }
        handle @Probed of :Probe with id :Number integer between 0 and 65535 versioned by hash(#ges)
        projection :ProbeView of :Probe as { alpha, inner, rings, free }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse(Schemas);
    private static readonly GesHandleType Probed = Set.HandleType("Probed");

    private static GesValue Text(string text) => GesValue.GesText(text);
    private static GesValue Int(long value, GesQuantityUnit unit = GesQuantityUnit.UnitNone) => GesValue.GesInteger(value, unit);
    private static GesValue Real(double value, GesQuantityUnit unit = GesQuantityUnit.UnitNone) => GesValue.GesFloat(value, unit);
    private static GesValue Bound(long low, long high) => GesValue.GesRecord("Bound", ("low", Int(low)), ("high", Int(high)));
    private static GesHandle Target(long id) => GesHandle.Create("Target", Int(id));

    private static GesValue Probe(params (string, GesValue)[] fields)
        => GesValue.GesRecord("Probe", [("zeta", Text("z")), ("alpha", Int(1)), .. fields]);

    [TestMethod]
    public void TheWriterHashesTheStatesOfTheSchemaAsTheDefinition()
    {
        var states = new List<GesValue>
        {
            Probe(),
            Probe(("armed", GesValue.GesBoolean(true)), ("level", Real(0.1)), ("copy", GesValue.GesNothing())),
            Probe(("share", GesValue.GesPercentage(0.375)), ("spot", GesValue.GesPoint(1e16, 1e17, 1.5e-5, GesQuantityUnit.UnitMeter)),
                ("drift", GesValue.GesVector(-0.0, double.Epsilon, 123456789.125, GesQuantityUnit.UnitMeterPerSecond))),
            Probe(("inner", Bound(1, 2)), ("shape", GesValue.GesRecord("Ring", ("radius", Real(2.5, GesQuantityUnit.UnitMeter)), ("label", Text("o\"k\\")), ("extra", Int(9))))),
            Probe(("shape", Bound(3, 4)), ("badge", GesValue.GesRecord("Badge", ("name", Text("Ann"))))),
            Probe(("inner", GesValue.GesRecord("Named", ("name", Text("abstract")))), ("badge", GesValue.GesRecord("Badge", ("name", Text("B")), ("rank", Int(4))))),
            Probe(("bounds", GesValue.GesList([Bound(1, 2), GesValue.GesMap(("low", Int(5))), GesValue.GesNothing()])),
                ("nested", GesValue.GesList([GesValue.GesList([Bound(0, 1)]), GesValue.GesList([])]))),
            Probe(("rings", GesValue.GesMap(("zz", GesValue.GesRecord("Ring", ("radius", Int(1, GesQuantityUnit.UnitMeter)))), ("Äpfel", GesValue.GesMap(("radius", Int(2, GesQuantityUnit.UnitMeter)))),
                ("a", GesValue.GesRecord("Ring", ("radius", Int(3, GesQuantityUnit.UnitMeter)), ("label", Text("\u0001\u001f\u007f\u2028😀"))))))),
            Probe(("rings", GesValue.GesMapOfKeys([GesValue.GesHandle(Target(3)), Text("text key"), GesValue.GesHandle(Target(1))],
                [GesValue.GesRecord("Ring", ("radius", Int(1, GesQuantityUnit.UnitMeter))), GesValue.GesMap(("radius", Real(0.5, GesQuantityUnit.UnitMeter))), Int(4)]))),
            Probe(("targets", GesValue.GesMapOfKeys([GesValue.GesHandle(Target(9)), GesValue.GesHandle(Target(2))], [Bound(1, 1), Bound(2, 2)]))),
            Probe(("cells", GesValue.GesList([Int(1)])), ("target", GesValue.GesHandle(Target(65535)))),
            Probe(("cells", GesValue.GesList([Int(1), Int(2), Int(3), Int(0)]))),
            Probe(("zeta", Text("𝄞 \t\n\r \" \\ / é ß 漢字"))),
            GesValue.GesMap(("zeta", Text("map")), ("alpha", Real(-1.5e-300)), ("undeclared", Int(4))),
            Probe(("inner", GesValue.GesRecord("Other", ("low", Int(1)), ("high", Int(2))))),
            Probe(("shape", GesValue.GesRecord("Unknown", ("radius", Int(1))))),
        };
        foreach (var value in Values(new Random(7), 400)) states.Add(Probe(("free", value)));
        foreach (var value in Values(new Random(11), 400)) states.Add(Probe(("more", value), ("free", GesValue.GesList([value, value]))));
        var hashed = states.Count(AssertSame);
        // Units without a symbol, which product JSON rejects, make some of them fail.
        Assert.IsGreaterThan(states.Count * 3 / 4, hashed);
        // Values other than Records where only Records fit fail, Records normalize.
        hashed = Values(new Random(13), 300).Select(value => Probe(("shape", value), ("bounds", GesValue.GesList([value])))).Count(AssertSame);
        Assert.IsGreaterThan(10, hashed);
    }

    [TestMethod]
    public void TheWriterReadsLazyRecordsAsTheirFullMaps()
    {
        var bound = Lazy("Bound", ("low", Int(1)), ("high", Int(2)));
        var lazy = Lazy("Probe", ("zeta", Text("lazy")), ("alpha", Real(0.25)), ("level", GesValue.GesNothing()), ("inner", bound),
            ("bounds", GesValue.GesList([bound, Bound(3, 4)])), ("free", Lazy("Loose", ("b", Text("x")), ("a", Int(3)), ("c", GesValue.GesNothing()))),
            ("target", GesValue.GesHandle(Target(4))), ("spot", GesValue.GesPoint(1, 2, 3, GesQuantityUnit.UnitMeter)));
        AssertSame(lazy);
        var hash = GesContentHashWriter.TryHash(Probed.Resolved.State!, lazy, Probed.Declarations);
        // The same state, eager, hashes alike.
        var eager = GesValue.GesRecord("Probe", lazy.AsMap()!.Select(entry => (entry.Key, entry.Value)).ToArray());
        Assert.AreEqual(hash, GesContentHashWriter.TryHash(Probed.Resolved.State!, eager, Probed.Declarations));
    }

    [TestMethod]
    public void ProjectionsHashAsTheDefinition()
    {
        var projection = Set.Schema("ProbeView");
        foreach (var value in Values(new Random(3), 100))
        {
            var state = Probe(("free", value), ("inner", Bound(1, 2)));
            var projected = GesSchemaValues.Project(projection, state);
            var expected = Outcome(() => GesSchemaValues.JsonContentHash(projection.Declaration, projected, Probed.Declarations));
            Assert.AreEqual(expected, Outcome(() => GesSchemaValues.ContentHash(Probed, projection, state)!.Value));
        }
    }

    [TestMethod]
    public void TheWriterGivesUpWhereTheDefinitionFails()
    {
        GesValue[] failing =
        [
            GesValue.GesRecord("Probe", ("alpha", Int(1))),
            Probe(("inner", Int(3))),
            Probe(("free", GesValue.GesRecord("lowercase", ("a", Int(1))))),
            Probe(("free", GesValue.GesInteger(1, (GesQuantityUnit)250))),
            Text("no record"),
        ];
        foreach (var state in failing)
        {
            var expected = Outcome(() => GesSchemaValues.JsonContentHash(Probed.Resolved.State!, state, Probed.Declarations));
            Assert.IsTrue(expected.StartsWith("error ", StringComparison.Ordinal), expected);
            Assert.IsNull(GesContentHashWriter.TryHash(Probed.Resolved.State!, state, Probed.Declarations));
            Assert.AreEqual(expected, Outcome(() => GesSchemaValues.ContentHash(Probed, state)));
        }
    }

    [TestMethod]
    public void TheWriterKeepsTheResourceLimitsOfTheDefinition()
    {
        // JSON values: Dice rolls add one each without a codec value.
        var outcomes = new HashSet<bool>();
        var rolls = 524288 - JsonItems(Probe(("free", GesValue.GesDice([]))));
        for (var count = rolls - 1; count <= rolls + 1; count++) outcomes.Add(AssertSame(Probe(("free", GesValue.GesDice(Enumerable.Repeat(1, count).ToArray())))));
        CollectionAssert.AreEquivalent(new[] { true, false }, outcomes.ToArray());
        // Codec values: the Probe, its six other values and the free List hold 11 before the elements.
        outcomes.Clear();
        for (var count = 65524; count <= 65527; count++) outcomes.Add(AssertSame(Probe(("free", GesValue.GesList(Enumerable.Repeat(Int(1), count).ToArray())))));
        CollectionAssert.AreEquivalent(new[] { true, false }, outcomes.ToArray());
        // The text may be 4 MiB UTF-16 code units long, escapes and surrogate pairs included.
        var room = 4194304 - JsonLength(Probe(("free", Text("")))) - 1;
        foreach (var (unit, width) in new[] { ("a", 1), ("\\", 2), ("😀", 2), ("\u0001", 6) })
        {
            outcomes.Clear();
            for (var count = room / width - 1; count <= room / width + 2; count++) outcomes.Add(AssertSame(Probe(("free", Text(string.Concat(Enumerable.Repeat(unit, count)))))));
            CollectionAssert.AreEquivalent(new[] { true, false }, outcomes.ToArray(), unit);
        }

        // Nesting up to and beyond the codec's depth of 64.
        var deep = Int(1);
        for (var depth = 0; depth < 70; depth++)
        {
            deep = GesValue.GesList([deep]);
            AssertSame(Probe(("free", deep)));
        }
    }

    // The JSON values and the text length of a state's content hash input by its definition.
    private static GesValue Json(GesValue state)
        => new GesMessageJsonCodec().Encode(GesSchemaValues.NormalizeState(Probed.Resolved.State!, state, Probed.Declarations, null), 0);

    private static int JsonItems(GesValue state) => Count(Json(state));

    private static int Count(GesValue json)
    {
        var count = 1;
        if (json.ValueKind == GesBytecodeTypeKind.List) for (var index = 0; index < json.AsList().Length; index++) count += Count(json.AsList()[index]);
        if (json.ValueKind == GesBytecodeTypeKind.Map) foreach (var entry in json.AsMap()!) count += Count(entry.Value);
        return count;
    }

    private static int JsonLength(GesValue state) => GesJson.Write(Json(state)).Length;

    [TestMethod]
    public void AModelAnswersPassedContentHashIsTrustedUnlessTheHostChecksModels()
    {
        var state = Probe(("inner", Bound(1, 2)));
        var hash = GesSchemaValues.ContentHash(Probed, state);
        var other = GesValue.GesBytes(new byte[32]);
        var model = new Model(Set.Schema("Probe"), state);
        var handle = GesHandle.Create("Probed", Int(5));
        foreach (var checks in new[] { false, true })
        {
            // The passed hash of the state is the version either way.
            var call = new GesHandleResolveCall(handle, Probed);
            call.SetState(model, Bytes(hash));
            Assert.AreEqual(Bytes(hash), GameEventScript.Runtime.Vm.GesHandleStates.Check(Probed, call, checks).Version);
            // Another one is trusted without model checks and fails with them.
            call = new GesHandleResolveCall(handle, Probed);
            call.SetState(model, other);
            if (!checks) Assert.AreEqual(other, GameEventScript.Runtime.Vm.GesHandleStates.Check(Probed, call, checks).Version);
            else Assert.AreEqual(GesDiagnosticCodes.RuntimeHandleVersionMismatch, Assert.ThrowsExactly<GameEventScript.Runtime.Vm.GesVmException>(() => GameEventScript.Runtime.Vm.GesHandleStates.Check(Probed, call, checks)).Diagnostic.Code);
            // A projected view of a trusted state is still hashed.
            var view = Set.Schema("ProbeView");
            call = new GesHandleResolveCall(GesHandle.Create("Probed", Int(5)).WithProjection("ProbeView"), Probed, view);
            call.SetState(model, checks ? Bytes(hash) : other);
            var viewed = GameEventScript.Runtime.Vm.GesHandleStates.Check(Probed, call, checks);
            Assert.AreEqual(Bytes(GesSchemaValues.ContentHash(Probed, view, state)!.Value), viewed.Version);
        }
    }

    private static GesValue Bytes(GesHash32 hash)
    {
        var bytes = new byte[GesHash32.Length];
        hash.CopyTo(bytes);
        return GesValue.GesBytes(bytes);
    }

    // A hand-written model of a state, as generated models are.
    private sealed class Model(GesSchema schema, GesValue state) : IGesModel
    {
        public string SchemaName => schema.Name;

        public ulong SchemaHash => schema.Hash;

        public GesValue ToGesValue() => state;

        public GesValue ToStoredValue() => state;
    }

    // Asserts that the writer hashes a state as the definition does, or gives up where it fails; returns whether it hashed.
    private static bool AssertSame(GesValue state)
    {
        var schema = Probed.Resolved.State!;
        var expected = Outcome(() => GesSchemaValues.JsonContentHash(schema, state, Probed.Declarations));
        var written = GesContentHashWriter.TryHash(schema, state, Probed.Declarations);
        if (expected.StartsWith("error ", StringComparison.Ordinal)) Assert.IsNull(written, expected);
        else Assert.AreEqual(expected, written?.ToString(), state.ToString());
        Assert.AreEqual(expected, Outcome(() => GesSchemaValues.ContentHash(Probed, state)));
        return written is not null;
    }

    private static string Outcome(Func<GesHash32> hash)
    {
        try
        {
            return hash().ToString();
        }
        catch (Exception exception)
        {
            return "error " + exception.GetType().Name + " " + (exception as GesWireException)?.Code + (exception as GesMessageFormatException)?.Code;
        }
    }

    // Values of every kind product JSON writes, with edge cases of numbers, text and key order.
    private static IEnumerable<GesValue> Values(Random random, int count)
    {
        for (var index = 0; index < count; index++) yield return Value(random, 0);
    }

    private static readonly double[] Doubles =
    [
        0.1, -0.0, double.Epsilon, double.MaxValue, double.MinValue, 1e15, 1e16, 1e17, 1e21, 1e-4, 1e-5, 1e-7, 123456789012345680, 0.30000000000000004,
        double.NaN, double.PositiveInfinity, double.NegativeInfinity, 5e-324, 2.5, -7.75e-310,
    ];

    private static readonly long[] Longs = [0, 1, -1, long.MaxValue, long.MinValue, 9007199254740993, 42];

    private static readonly string[] Texts = ["", "a", "\"", "\\", "\u0000", "\u001f", "\u007f", "é", "€", "😀", "𝄞x", "\u2028\u2029", "tab\tnew\nline", "Ünïcödé", "a\"b\\c/d"];

    private static GesValue Value(Random random, int depth)
    {
        var kind = random.Next(depth > 3 ? 12 : 21);
        switch (kind)
        {
            case 0: return GesValue.GesNothing();
            case 1: return Int(Longs[random.Next(Longs.Length)], Unit(random));
            case 2: return Real(random.Next(3) == 0 ? BitConverter.Int64BitsToDouble(NextLong(random)) : Doubles[random.Next(Doubles.Length)], Unit(random));
            case 3: return GesValue.GesPercentage(Doubles[random.Next(Doubles.Length)]);
            case 4: return GesValue.GesBoolean(random.Next(2) == 0);
            case 5: return Text(Texts[random.Next(Texts.Length)] + Texts[random.Next(Texts.Length)]);
            case 6: return GesValue.GesTag(random.Next(2) == 0 ? "aimed" : "x1");
            case 7:
                return random.Next(2) == 0
                ? GesValue.GesPoint(Doubles[random.Next(Doubles.Length)], random.NextDouble(), -random.NextDouble(), Unit(random))
                : GesValue.GesVector(random.NextDouble() * 1e20, Doubles[random.Next(Doubles.Length)], 0, Unit(random));
            case 8: return GesValue.GesDice(Enumerable.Range(0, random.Next(4)).Select(_ => 1 + random.Next(20)).OrderByDescending(roll => roll).ToArray());
            case 9: return GesValue.GesBytes(Enumerable.Range(0, random.Next(7)).Select(_ => (byte)random.Next(256)).ToArray());
            case 10: return random.Next(2) == 0 ? GesValue.GesRange(Longs[random.Next(Longs.Length)], random.Next(100), 1 + random.Next(5)) : GesValue.GesRange(0.5, 2.25, 0.25);
            case 11:
                return GesValue.GesHandle(random.Next(3) switch
                {
                    0 => GesHandle.Create("Target", Int(random.Next(10))),
                    1 => GesHandle.Create("Unit", Text("u\"1"), GesValue.GesBytes(new byte[32])),
                    _ => GesHandle.CreateKeyed("Log", GesHandle.Create("Drone", Int(3)), Int(random.Next(4)), Int(7)),
                });
            case 12: return GesValue.GesList(Enumerable.Range(0, random.Next(4)).Select(_ => Value(random, depth + 1)).ToArray());
            case 13:
            {
                var keys = Enumerable.Range(0, random.Next(5)).Select(_ => Texts[random.Next(Texts.Length)] + random.Next(3)).Distinct().ToArray();
                return GesValue.GesMap(keys, keys.Select(_ => Value(random, depth + 1)).ToArray());
            }
            case 14:
            {
                var keys = Enumerable.Range(0, random.Next(4)).Select(index => GesValue.GesHandle(Target(random.Next(5)))).Distinct().Append(Text("k")).ToArray();
                return GesValue.GesMapOfKeys(keys, keys.Select(_ => Value(random, depth + 1)).ToArray());
            }
            case 15: return GesValue.GesRecord(random.Next(2) == 0 ? "Bound" : "Loose_Type", ("low", Value(random, depth + 1)), ("b", Value(random, depth + 1)), ("Ä", Int(1)));
            case 16: return Lazy(random.Next(2) == 0 ? "Bound" : "Ring", ("low", Value(random, depth + 1)), ("radius", Value(random, depth + 1)), ("high", GesValue.GesNothing()));
            case 17: return GesValue.GesSeries(random.Next(2) == 0 ? GesSeriesValue.Fibonacci() : GesSeriesValue.Factorial().Drop(random.Next(5)));
            case 18:
                return random.Next(2) == 0
                ? GesValue.GesHandler(GesMessageSignature.Create("Seen", ["target", "_"]))
                : GesValue.GesHandlerSet([GesMessageSignature.Create("Seen", ["a"]), GesMessageSignature.Create("Gone", [])]);
            case 19: return GesValue.GesType(GesTypeReference.Parse(random.Next(2) == 0 ? ":Number" : ":List(:Quantity(m))"));
            default:
                return GesValue.GesMessage(GameEventScriptMessage.Create("Seen", [new GesMessageArgument("target", Value(random, depth + 1)), new GesMessageArgument("_", Int(2))], ["urgent", "x"]));
        }
    }

    private static long NextLong(Random random) => ((long)random.Next() << 33) ^ ((long)random.Next() << 11) ^ random.Next();

    private static GesQuantityUnit Unit(Random random) => random.Next(3) switch
    {
        0 => GesQuantityUnit.UnitNone,
        1 => (GesQuantityUnit)random.Next(1, 40),
        _ => GesQuantityUnit.UnitDegree,
    };

    private static GesValue Lazy(string name, params (string Name, GesValue Value)[] fields) => GesValue.GesRecord(new Source(name, fields));

    // A lazy Record over fixed values; absent fields give Nothing.
    private sealed class Source(string name, (string Name, GesValue Value)[] fields) : IGesRecordSource
    {
        public GesRecordShape Shape { get; } = new(name, fields.Select(field => field.Name).ToArray(),
            fields.Select(field => field.Value.ValueKind is GesBytecodeTypeKind.List or GesBytecodeTypeKind.Map or GesBytecodeTypeKind.Custom or GesBytecodeTypeKind.Message
                ? GesRecordFieldKind.Nested
                : field.Value.ValueKind == GesBytecodeTypeKind.Handle ? GesRecordFieldKind.Handle : GesRecordFieldKind.Cached).ToArray());

        public int PresentFieldCount { get; } = fields.Count(field => !field.Value.IsNothing);

        public GesValue Field(int index) => fields[index].Value;
    }
}
