// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Network;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Network;

// What the portable cases of network/trimmed-text.md cannot show: the pass over encoded records against an independent oracle
// on random and broken bytes, values that stay the same objects, and the counters and allocations of a connection
// (specs/Network.md#trimmed-text).
[TestClass]
public sealed class GesNetworkTrimTests
{
    private const string Source = """
        handle @Thing with id :Text max 6
        handle @Part keyed by @Thing with part :Text max 6
        type :Code as :Text max 8 untrimmed
        schema :Inner as {
          flag: :Boolean
          name: :Text max 9
          raw: :Text max 9 untrimmed
          note: :Text max 9 optional
          thing: @Thing optional
          part: @Part optional
          code: :Tag max 8 optional
          data: :Bytes max 4
        }
        schema :Tree as { label: :Text max 6, children: :List(:Tree) max 2 depth 3 }
        schema :Pair as { left: :Text max 5, right: :Text max 5 }
        wire schema :Everything as {
          flag: :Boolean
          speed: :Number between -10 and 10 step 0.1
          inner: :Inner
          free: :Number
          tree: :Tree
          choice: :Text max 7 | :Number integer between 0 and 9 | :Pair | :Nothing
          coded: :Code
          words: :List(:Text max 5) max 4
          numbers: :List(:Number integer between 0 and 6) max 5
          both: :List(:Pair | :Text max 4) exactly 2
          map: :Map(@Thing → :Text max 5) max 3
          tail: :Text max 70
          last: :Number integer between 0 and 7
        }
        wire message Say(bit: :Boolean, text: :Text max 12, inner: :Inner optional) tags (#loud, #near)
        wire message Stop()
        wire messages Commands(session: :Number integer between 0 and 7, title: :Text max 10) as (Say, Stop)
        """;

    private static readonly string[] Edges =
        ["", " ", "\t", "\n", "\r\n", "\u000B", "\u000C", "\u0085", "\u00A0", "\u1680", "\u2000", "\u200A", "\u2028", "\u2029", "\u202F", "\u205F", "\u3000", "\u200B", "\uFEFF", "\u180E", "é", "à", "Ā", "\u2020", "\u3001", "😀", "a"];

    private static readonly HashSet<char> White =
        [.. "\t\n\u000B\u000C\r \u0085\u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000"];

    [TestMethod]
    [DataRow("Everything", 11)]
    [DataRow("Commands", 12)]
    public void ATrimmedPayloadIsTheEncodingOfTheTrimmedValue(string root, int seed)
    {
        var schema = GesSchemaSet.Parse(Source).Schema(root).Bind();
        var random = new Random(seed);
        var payload = new byte[schema.MaxByteCount + 8];
        var expected = new byte[schema.MaxByteCount];
        var buffer = Array.Empty<byte>();
        var trimmed = 0;
        for (var round = 0; round < 20_000; round++)
        {
            var value = root == "Commands" ? Command(random) : Everything(random);
            var length = GesSchemaValues.Encode(schema, value, payload);
            var shorter = GesSchemaValues.Encode(schema, Trim(value), expected);
            // Whatever follows the record stays.
            var rest = round % 4;
            random.NextBytes(payload.AsSpan(length, rest));
            var data = payload.AsSpan(0, length + rest);
            var result = GesSchemaTrim.Payload(schema, data, ref buffer);
            Assert.AreEqual(Convert.ToHexString([.. expected.AsSpan(0, shorter), .. payload.AsSpan(length, rest)]), Convert.ToHexString(result), $"{round}: {value}");
            if (data.Overlaps(result)) continue;
            trimmed++;
            // Trimming twice equals trimming once.
            var again = Array.Empty<byte>();
            var once = result.ToArray();
            Assert.IsTrue(GesSchemaTrim.Payload(schema, once, ref again).Overlaps(once));
        }

        Assert.IsGreaterThan(5_000, trimmed);
    }

    [TestMethod]
    [DataRow("Everything", 21)]
    [DataRow("Commands", 22)]
    public void BrokenPayloadsFailAsBefore(string root, int seed)
    {
        var schema = GesSchemaSet.Parse(Source).Schema(root).Bind();
        var random = new Random(seed);
        var payload = new byte[schema.MaxByteCount];
        var expected = new byte[schema.MaxByteCount];
        var buffer = Array.Empty<byte>();
        var failed = 0;
        for (var round = 0; round < 60_000; round++)
        {
            var length = GesSchemaValues.Encode(schema, root == "Commands" ? Command(random) : Everything(random), payload);
            if (round % 5 == 0) random.NextBytes(payload.AsSpan(0, length));
            for (var change = random.Next(4); change > 0 && length > 0; change--) payload[random.Next(length)] ^= (byte)(1 << random.Next(8));
            if (random.Next(3) == 0) length = random.Next(length + 1);
            var data = payload.AsSpan(0, length);
            var before = data.ToArray();
            var result = GesSchemaTrim.Payload(schema, data, ref buffer);
            CollectionAssert.AreEqual(before, data.ToArray());
            GesSchemaDecoded decoded;
            try
            {
                decoded = GesSchemaValues.Decode(schema, data);
            }
            catch (GesWireException error)
            {
                failed++;
                // Only a Map out of order, an error of its values, may be trimmed before its reader finds it.
                if (data.Overlaps(result) || data.IsEmpty) continue;
                Assert.AreEqual(GesWireException.InvalidKeyOrder, error.Code, $"{round}: {error.Message}");
                try
                {
                    GesSchemaValues.Decode(schema, result);
                }
                catch (GesWireException after)
                {
                    Assert.AreEqual((error.Code, error.Path), (after.Code, after.Path));
                    continue;
                }

                Assert.Fail("Trimming repaired a payload.");
                continue;
            }

            var shorter = GesSchemaValues.Encode(schema, Trim(decoded.Value), expected);
            Assert.AreEqual(Convert.ToHexString([.. expected.AsSpan(0, shorter), .. data[decoded.ByteCount..]]), Convert.ToHexString(result), $"{round}");
        }

        Assert.IsGreaterThan(5_000, failed);
    }

    [TestMethod]
    public void AnOperationWithoutAChangeStaysTheSame()
    {
        var type = GesSchemaSet.Parse("""
            schema :Step as { name: :Text max 8, raw: :Text max 8 untrimmed }
            schema :Other as { title: :Text max 8 }
            schema :State as { name: :Text max 8, steps: :List(:Step) max 4, any: :Step | :Other | :Text max 8 optional, free: :Map optional, names: :Map(@Thing → :Text max 8) max 4 optional }
            handle @Thing of :State with id :Text max 8
            """).HandleTypes[0];
        var entry = GesHandle.Create("Thing", GesValue.GesText(" a"));
        GesChangeOperation Set(string? path, GesValue operand, GesChangeVerb verb = GesChangeVerb.Set) => new(verb, "Thing", entry, path, operand);
        GesValue Step(string name, string raw = " r ") => GesValue.GesRecord("Step", ("name", GesValue.GesText(name)), ("raw", GesValue.GesText(raw)));

        GesChangeOperation[] same =
        [
            Set("name", GesValue.GesText("a b")),
            Set("name", GesValue.GesInteger(1)),
            Set("steps[1].raw", GesValue.GesText(" a ")),
            Set("steps", GesValue.GesList([Step("a"), Step("b")])),
            Set("nothing", GesValue.GesText(" a ")),
            Set("name.a", GesValue.GesText(" a ")),
            Set("free", GesValue.GesMap(("a", GesValue.GesText(" a ")))),
            Set("any", GesValue.GesRecord("Third", ("title", GesValue.GesText(" a ")))),
            Set("any", GesValue.GesMap(("title", GesValue.GesText(" a ")), ("more", GesValue.GesNothing()))),
            Set("steps", GesValue.GesInteger(1), GesChangeVerb.RemoveFirst),
            Set(null, GesValue.GesRecord("Other", ("name", GesValue.GesText(" a ")))),
        ];
        foreach (var operation in same) Assert.AreSame(operation, GesChangeCheck.Trimmed(type, operation), $"{operation.Path}");

        void Becomes(GesChangeOperation operation, GesValue expected)
        {
            var trimmed = GesChangeCheck.Trimmed(type, operation);
            Assert.AreEqual(expected.ToString(), trimmed.Operand.ToString());
            Assert.AreEqual((operation.Verb, operation.TypeName, operation.Path, operation.Projection), (trimmed.Verb, trimmed.TypeName, trimmed.Path, trimmed.Projection));
            Assert.AreSame(operation.Entry, trimmed.Entry);
            Assert.AreSame(operation.Base, trimmed.Base);
        }

        Becomes(Set("name", GesValue.GesText(" a b\n")), GesValue.GesText("a b"));
        Becomes(Set("steps[1].name", GesValue.GesText(" ")), GesValue.GesText(""));
        Becomes(Set("steps", Step(" b"), GesChangeVerb.Append), Step("b"));
        Becomes(Set("any", GesValue.GesMap(("title", GesValue.GesText(" a ")))), GesValue.GesMap(("title", GesValue.GesText("a"))));
        Becomes(Set("any", Step(" b ")), Step("b"));
        Becomes(Set("any", GesValue.GesText(" b ")), GesValue.GesText("b"));
        GesValue Names(string name) => GesValue.GesMapOfKeys([GesValue.GesHandle(entry)], [GesValue.GesText(name)]);
        Becomes(Set("names", Names("a ")), Names("a"));
        Becomes(Set(null, GesValue.GesMap(("names", Names(" b")), ("name", GesValue.GesText("c")))), GesValue.GesMap(("names", Names("b")), ("name", GesValue.GesText("c"))));
        // What does not change is shared with the operand.
        var kept = Step("kept");
        var list = GesChangeCheck.Trimmed(type, Set(null, GesValue.GesRecord("State", ("name", GesValue.GesText("n ")), ("steps", GesValue.GesList([kept, Step("b ")]))))).Operand.AsMap()!;
        Assert.AreEqual("n", list.Get("name")!.Value.AsText());
        Assert.AreSame(kept.AsMap(), list.Get("steps")!.Value.AsList()[0].AsMap());
        Assert.AreEqual(Step("b").ToString(), list.Get("steps")!.Value.AsList()[1].ToString());
    }

    private static readonly GesNetworkOptions Plain = new()
    {
        ClientSecurity = GesNetworkClientSecurity.None,
        ServerSecurity = GesNetworkServerSecurity.None,
        MaxPacketBytes = 1200,
        MaxPendingReceiveBytes = 4096
    };

    private const string Session = """
        wire schema :Draft as { name: :Text max 30, body: :Text max 600 }
        wire schema :Upload as { name: :Text max 30, body: :Text max 601 }
        wire message Say(text: :Text max 40)
        network :Game as {
          trim text from client
          client sends Say reliable
          client publishes :Draft latest
          client sends :Upload bulk
        }
        """;

    // The pending bytes count the trimmed length, when an event is added and when it leaves; an error of one byte for a message
    // would close the connection long before the last round.
    [TestMethod]
    [TestCategory("Allocation")]
    [DoNotParallelize]
    [DataRow("")]
    [DataRow(" \n")]
    public void AWarmedSessionThatTrimsAllocatesNothing(string edge)
    {
        var network = GesSchemaSet.Parse(Session).Network("Game").Bind();
        var client = GesNetworkConnection.CreateClient(network, default, 0, Plain);
        var server = GesNetworkConnection.CreateServer(network, 0, Plain);
        var loop = new GesNetworkSimulator(client, server, 0, 0, 0);
        loop.Advance(0);
        Assert.AreEqual(GesNetworkEventKind.Connecting, server.NextEvent().Kind);
        server.Accept();
        loop.Advance(0);
        while (server.NextEvent().Kind != GesNetworkEventKind.None) { }

        byte[] Encoded(int route, GesValue value)
        {
            var bytes = new byte[1024];
            return bytes[..GesSchemaValues.Encode(network.Roots[route], value, bytes)];
        }

        GesValue Text(string name, string text) => GesValue.GesRecord(name, ("name", GesValue.GesText("Iron Wolf")), ("body", GesValue.GesText(edge + text + edge)));
        var say = Encoded(0, GesValue.GesMessage(GameEventScriptMessage.Create("Say", [new GesMessageArgument("text", GesValue.GesText(edge + "Hold the bridge" + edge))], [])));
        byte[][] drafts = [Encoded(1, Text("Draft", "one")), Encoded(1, Text("Draft", "two and more"))];
        var upload = Encoded(2, Text("Upload", new string('x', 500)));
        long time = 0;
        long received = 0;
        void Round()
        {
            time += 16_667;
            client.Send(0, say);
            client.Publish(1, drafts[time / 16_667 % 2]);
            client.Send(2, upload);
            loop.Advance(time);
            for (var next = server.NextEvent(); next.Kind != GesNetworkEventKind.None; next = server.NextEvent()) received += next.Payload.Length;
            while (client.NextEvent().Kind != GesNetworkEventKind.None) { }
        }

        for (var round = 0; round < 50; round++) Round();
        received = 0;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 5000; round++) Round();
        Assert.AreEqual(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.AreEqual(GesNetworkState.Connected, server.State);
        var removed = 2 * edge.Length;
        Assert.AreEqual(5000L * (say.Length + upload.Length - (2 * removed)) + (2500L * (drafts[0].Length + drafts[1].Length - (2 * removed))), received);
    }

    private static string Word(Random random, int bytes)
    {
        var text = Edges[random.Next(Edges.Length)] + (random.Next(3) == 0 ? "" : random.Next(2) == 0 ? "x y" : "ü") + Edges[random.Next(Edges.Length)];
        while (System.Text.Encoding.UTF8.GetByteCount(text) > bytes) text = text[(char.IsHighSurrogate(text[0]) ? 2 : 1)..];
        return text;
    }

    private static GesValue Text(Random random, int bytes) => GesValue.GesText(Word(random, bytes));

    private static GesValue Thing(Random random) => GesValue.GesHandle(GesHandle.Create("Thing", Text(random, 6)));

    private static GesValue Inner(Random random)
    {
        var data = new byte[random.Next(5)];
        random.NextBytes(data);
        if (data.Length > 0) data[0] = 0x20;
        var fields = new List<(string, GesValue)>
        {
            ("flag", GesValue.GesBoolean(random.Next(2) == 0)), ("name", Text(random, 9)), ("raw", Text(random, 9)), ("data", GesValue.GesBytes(data))
        };
        if (random.Next(2) == 0) fields.Add(("note", Text(random, 9)));
        if (random.Next(2) == 0) fields.Add(("thing", Thing(random)));
        if (random.Next(2) == 0) fields.Add(("part", GesValue.GesHandle(GesHandle.CreateKeyed("Part", GesHandle.Create("Thing", Text(random, 6)), Text(random, 6)))));
        if (random.Next(2) == 0) fields.Add(("code", GesValue.GesTag("red")));
        return GesValue.GesRecord("Inner", [.. fields]);
    }

    private static GesValue Tree(Random random, int depth) => GesValue.GesRecord("Tree", ("label", Text(random, 6)),
        ("children", GesValue.GesList([.. Enumerable.Range(0, depth == 2 ? 0 : random.Next(3)).Select(_ => Tree(random, depth + 1))])));

    private static GesValue Pair(Random random) => GesValue.GesRecord("Pair", ("left", Text(random, 5)), ("right", Text(random, 5)));

    private static GesValue Everything(Random random)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal) { " a", "a", "b " }.Take(random.Next(4)).Select(id => GesValue.GesHandle(GesHandle.Create("Thing", GesValue.GesText(id)))).ToArray();
        return GesValue.GesRecord("Everything",
            ("flag", GesValue.GesBoolean(random.Next(2) == 0)),
            ("speed", GesValue.GesFloat(random.Next(-100, 101) / 10d)),
            ("inner", Inner(random)),
            ("free", GesValue.GesFloat(random.NextDouble())),
            ("tree", Tree(random, 0)),
            ("choice", random.Next(4) switch { 0 => Text(random, 7), 1 => GesValue.GesInteger(random.Next(10)), 2 => Pair(random), _ => GesValue.GesNothing() }),
            ("coded", Text(random, 8)),
            ("words", GesValue.GesList([.. Enumerable.Range(0, random.Next(5)).Select(_ => Text(random, 5))])),
            ("numbers", GesValue.GesList([.. Enumerable.Range(0, random.Next(6)).Select(_ => GesValue.GesInteger(random.Next(7)))])),
            ("both", GesValue.GesList([random.Next(2) == 0 ? Pair(random) : Text(random, 4), random.Next(2) == 0 ? Pair(random) : Text(random, 4)])),
            ("map", GesValue.GesMapOfKeys(keys, [.. keys.Select(_ => Text(random, 5))])),
            ("tail", GesValue.GesText(Word(random, 30) + new string(' ', random.Next(20)) + Word(random, 10))),
            ("last", GesValue.GesInteger(random.Next(8))));
    }

    private static GesValue Command(Random random)
    {
        var message = random.Next(5) == 0
            ? GameEventScriptMessage.Create("Stop", [], [])
            : GameEventScriptMessage.Create("Say",
                [new("bit", GesValue.GesBoolean(random.Next(2) == 0)), new("text", Text(random, 12)), new("inner", random.Next(2) == 0 ? Inner(random) : GesValue.GesNothing())],
                random.Next(2) == 0 ? ["loud"] : []);
        return GesValue.GesMessage(GameEventScriptMessage.Create("Commands",
            [new("session", GesValue.GesInteger(random.Next(8))), new("title", Text(random, 10)), new("message", GesValue.GesMessage(message))], []));
    }

    // The oracle: every Text of a value trimmed but those of the untrimmed fields, in a way of its own.
    private static GesValue Trim(GesValue value)
    {
        switch (value.ValueKind)
        {
            case GesBytecodeTypeKind.Text:
                return GesValue.GesText(string.Concat(value.AsText().SkipWhile(White.Contains).Reverse().SkipWhile(White.Contains).Reverse()));
            case GesBytecodeTypeKind.List:
                return GesValue.GesList([.. Enumerable.Range(0, value.AsList().Length).Select(index => Trim(value.AsList()[index]))]);
            case GesBytecodeTypeKind.Message:
                var message = value.Message!;
                return GesValue.GesMessage(GameEventScriptMessage.Create(message.Name, [.. message.Arguments.Select(argument => new GesMessageArgument(argument.Name, Trim(argument.Value)))], [.. message.Tags]));
        }

        if (value.AsMap() is not { } map) return value;
        var keys = Enumerable.Range(0, map.Length).ToArray();
        return value.CustomTypeName is { } name
            ? GesValue.GesRecord(name, [.. keys.Select(index => (map.KeyAt(index), map.KeyAt(index) is "raw" or "coded" ? map.ValueAt(index) : Trim(map.ValueAt(index))))])
            : GesValue.GesMapOfKeys([.. keys.Select(map.KeyValueAt)], [.. keys.Select(index => Trim(map.ValueAt(index)))]);
    }
}
