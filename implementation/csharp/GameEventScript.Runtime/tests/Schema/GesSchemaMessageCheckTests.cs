// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Schema;

// The message check (specs/Schemas.md#message-check) against the encoder as its oracle: random valid and broken messages over the
// messages and record schemas of the generation corpus and over a set of its own. What a message gives is owned by the shared corpus
// (api/message-check.md); allocation, limits and untrusted values are checked here.
[TestClass]
public sealed class GesSchemaMessageCheckTests
{
    // The types and combinations that the generation corpus holds rarely or not at all.
    private const string OwnSchemas = """
        parameter reach: :Quantity(m)
        parameter share: :Percentage
        tags :Mood as (#calm, #angry, #averylongtagname)
        schema :State as { n: :Number integer between 0 and 9 }
        handle @Bot of :State with id :Number integer between 0 and 9 versioned by revision max 100
        handle @File of :State with id :Text max 4 versioned by hash(#ges)
        handle @Old of :State with id :Text max 4 versioned by hash(#sha1)
        handle @Slot of :State attached to @Bot with part :Number integer between 0 and 3
        handle @Log of :State keyed by @Bot with part :Text max 2 versioned by revision
        handle @Many with id :List(:Number integer between 0 and 9) max 3
        schema :Leaf as { a: :Number integer between -5 and 5 default 1, b: :Text max 6 optional }
        schema :Twin as { a: :Number integer between -9 and 5 default 2, c: :Boolean optional }
        schema :Inner as { one: :Leaf | :Twin, deep: :Leaf | :Twin | :Nothing }
        schema :Outer as { one: :Inner | :Leaf, two: :Inner | :Twin | :Flags(#a, #c) }
        schema :Chain as {
          last: :Number between -1.5 and 2.5 default copy
          copy: :Number between -1.5 and 2.5 default base
          base: :Number between -1.5 and 2.5
          word: :Text max 3 default other
          other: :Text max 3
        }
        schema :Tree as { name: :Text max 4, kids: :List(:Tree) max 3 depth 3 }
        schema :Branch as { kids: :List(:Branch | word: :Text max 3 | :Number integer between 0 and 9) max 3 depth 2 }
        schema :Fixed as { three: :List(:Number integer between 0 and 9) exactly 3 default 7, two: :List(:Leaf | :Number between 0 and 1) exactly 2 }
        open schema :Grown as { m: :Number integer between -5 and 5 default 3, leaf: :Leaf optional }
        schema :Why as { cell: :Number integer between 0 and 5, note: :Text max 2 optional }
        message Numbers(
          turn: :Quantity(°) wrapping between 0° and 360° step 0.5°, cycle: :Number integer wrapping between -10 and 10,
          wide: :Number integer between -9000000000000000000 and 9000000000000000000, all: :Number integer, plain: :Number,
          steps: :Number between 0 and 1125899906842624 step 1, fine: :Number between -1 and 1 step 0.000000000000001 optional,
          near: :Number wrapping between 0 and 1 step 0.000000000000001, far: :Quantity(m) between 0m and reach step 0.5m,
          part: :Percentage between 0% and share, tiny: :Number between 0.1 and 0.3)
        message Kinds(
          on: :Boolean, mood: :Mood, tag: :Tag max 8, text: :Text max 5, bytes: :Bytes max 3, flags: :Flags(#a, #b), dice: :Dice max 3 between 2 and 6,
          at: :Point(m) {
            x between 0m and 10m
            y between -1m and 1m step 0.5m
          }, go: :Vector, any: :Dice max 2)
        message Times(day: :Date between '2026-01-01' and '2026-12-31', at: :Time, now: :Instant, span: :Duration, exact: :Duration exact between 'PT0S' and 'PT1H', calendar: :Duration calendar)
        message Handles(bot: @Bot, pin: @Bot~, file: @File~, old: @Old~, slot: @Slot, slots: @Slot~, log: @Log~, many: @Many,
          map: :Map(@Bot → :Leaf | :Twin) max 2, either: :Map(@Bot → :Number) max 2 | :Leaf | @File | :Boolean)
        message Unions(one: :Outer, two: :List(:List(:Leaf | :Text max 3) max 2 | :Number integer between 0 and 9 | :Quantity(m) | :Quantity(kg)) max 3, three: :Inner | :Outer, four: :Leaf | @Bot,
          five: :Grown | :Leaf optional, six: :Mood | :Flags(#a) | :Bytes max 2)
        message Trees(tree: :Tree, branch: :Branch, chain: :Chain, fixed: :Fixed, grown: :Grown)
        message Reasons(one: :Number integer between 0 and 9 | :Failure(#one, #two), two: :Leaf | :Nothing | :Failure(#one) with :Why, list: :List(:Boolean | :Failure(#one) with :Why) max 2 optional)
        message Args(first: :Number integer between 0 and 9, _ second: :Text max 3 optional, third: :Quantity(m) between 0m and 9m default 2m, _ fourth: :Boolean, fifth: :List(:Number integer between 0 and 9) max 3 default []) tags (#fast, #slow)
        messages All as (Numbers, Kinds, Times, Handles, Unions, Trees, Reasons, Args)
        messages Framed(tick: :Number integer between 0 and 9 default 3, _ who: :Text max 2, notes: :List(:Leaf) max 2 optional) as (Args, Reasons)
        """;

    private static IEnumerable<GesSchemaSource[]> Groups()
    {
        yield return [new GesSchemaSource("own.gess", OwnSchemas)];
        var root = Path.Combine(TestRepositoryPaths.Root, "conformance", "fixtures", "SchemaGeneration");
        foreach (var file in Directory.GetFiles(root, "*.gess").Order(StringComparer.Ordinal))
        {
            var isBuilt = Path.GetFileName(file) is "opencontent.gess" or "openwire.gess";
            string[] files = isBuilt ? [Path.Combine(root, "open.gess"), file] : [file];
            yield return Array.ConvertAll(files, path => new GesSchemaSource(Path.GetFileName(path), File.ReadAllText(path)));
        }
    }

    // A set beside messages that carry each of its record schemas alone, in a List and beside other alternatives.
    private static GesSchemaSet Parse(GesSchemaSource[] sources)
    {
        var plain = GesSchemaSet.Parse(sources);
        var names = plain.Schemas.Where(schema => schema.Kind == GesSchemaKind.Schema && !schema.IsAbstract && schema.Source is null).Select(schema => schema.Name).ToArray();
        var messages = string.Join("\n", names.Select((name, index) => $"message Carried{index}(value: :{name}, list: :List(:{name} | :Number) max 3 optional, either: :Text max 4 | :{name} optional)"));
        try
        {
            return GesSchemaSet.Parse([.. sources, new GesSchemaSource("carried.gess", messages)]);
        }
        catch (GesSchemaException)
        {
            return plain;
        }
    }

    private static GesSchemaParameters Parameters(GesSchema schema)
    {
        var parameters = new GesSchemaParameters();
        foreach (var parameter in schema.Parameters)
        {
            if (parameter.Kind == GesSchemaTypeKind.Percentage) parameters.With(parameter.Name, "50%");
            else parameters.With(parameter.Name, 1000, parameter.Unit);
        }

        return parameters;
    }

    // For a message with a wire form the list is empty exactly when the completed message encodes; otherwise its first issue about
    // a value is the error of encoding.
    [TestMethod]
    public void TheCheckAgreesWithEncoding()
    {
        var random = new Random(4711);
        var failures = new List<string>();
        var codes = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int valid = 0, broken = 0, incomplete = 0;
        foreach (var sources in Groups())
        {
            var set = Parse(sources);
            foreach (var schema in set.Schemas.Where(schema => schema.Kind != GesSchemaKind.Schema))
            {
                var parameters = Parameters(schema);
                GesBoundSchema? bound = null;
                try
                {
                    bound = schema.Bind(parameters);
                }
                catch (GesSchemaException)
                {
                    // Free data and Lists without a maximum have no wire form; such messages are only checked.
                }

                var buffer = bound is { MaxByteCount: < 1 << 22 } ? new byte[bound.MaxByteCount] : null;
                for (var sample = 0; sample < (sources[0].Name == "own.gess" ? 4000 : 300); sample++)
                {
                    var message = Message(random, schema, sample % 3 == 0 ? 0 : sample % 3 == 1 ? 0.03 : 0.2);
                    var issues = GesSchemaValues.CheckMessage(schema, message, parameters);
                    foreach (var issue in issues)
                    {
                        codes[issue.Code] = codes.GetValueOrDefault(issue.Code) + 1;
                        if (issue.Detail.Length == 0 || Pathlike(issue.Place) != issue.Path) failures.Add($"{schema.Name}: {issue}, path {issue.Path}");
                    }

                    GameEventScriptMessage completed;
                    try
                    {
                        completed = GesSchemaValues.CompleteMessage(schema, message);
                    }
                    catch (GesWireException)
                    {
                        incomplete++;
                        if (issues.Count == 0) failures.Add($"{schema.Name}: {message} misses arguments, but has no issue");
                        continue;
                    }

                    if (!Same(issues, GesSchemaValues.CheckMessage(schema, completed, parameters))) failures.Add($"{schema.Name}: {message} and {completed} have other issues");
                    if (buffer is null) continue;
                    string? expected = null;
                    try
                    {
                        GesSchemaValues.Encode(bound!, GesValue.GesMessage(completed), buffer);
                        valid++;
                    }
                    catch (GesWireException exception)
                    {
                        expected = $"{exception.Code} at '{exception.Path}'";
                        broken++;
                    }

                    var actual = issues.Count == 0 ? null : $"{issues[0].Code} at '{issues[0].Path}'";
                    if (expected != actual) failures.Add($"{schema.Name}: {message} → {actual ?? "(fits)"}, expected {expected ?? "(fits)"}");
                }
            }
        }

        Assert.IsEmpty(failures.Take(12), string.Join("\n", failures.Take(12)));
        var summary = $"{valid} valid, {broken} broken, {incomplete} incomplete; {string.Join(", ", codes)}";
        Assert.IsGreaterThan(5000, valid, summary);
        Assert.IsGreaterThan(5000, broken, summary);
        Assert.IsGreaterThan(500, incomplete, summary);
        foreach (var code in new[]
        {
            GesWireException.MissingField, GesWireException.NothingValue, GesWireException.TypeMismatch, GesWireException.OutOfRange, GesWireException.NotRepresentable,
            GesWireException.UnknownTag, GesWireException.TooLong, GesWireException.TooShort, GesWireException.TooDeep, GesWireException.MissingVersion, GesWireException.UnresolvedRef, GesWireException.InvalidText
        })
            Assert.IsGreaterThan(10, codes.GetValueOrDefault(code), code + ": " + summary);
    }

    private static GesSchemaSet Set(string schemas) => GesSchemaSet.Parse(new GesSchemaSource("check.gess", schemas));

    private static string[] Check(GesSchema schema, params (string Label, GesValue Value)[] arguments)
        => [.. GesSchemaValues.CheckMessage(schema, GameEventScriptMessage.Create(schema.Name, Array.ConvertAll(arguments, argument => new GesMessageArgument(argument.Label, argument.Value)))).Select(issue => issue.ToString())];

    [TestMethod]
    public void AListStopsAtOneHundredIssues()
    {
        var schema = Set("message Many(values: :List(:Number integer between 0 and 9) max 500, last: :Boolean)").Schemas[0];
        var issues = GesSchemaValues.CheckMessage(schema, GameEventScriptMessage.Create("Many", [new("values", GesValue.GesList([.. Enumerable.Repeat(GesValue.GesInteger(10), 300)]))]));
        Assert.HasCount(100, issues);
        Assert.AreEqual("values[100]", issues[99].Place);
        Assert.AreEqual("values[]", issues[99].Path);
    }

    // The details are the same in both ports; no value of the message is in them.
    [TestMethod]
    public void ADetailSaysWhatTheSchemaAllows()
    {
        var schema = Set("parameter most: :Number\n" + """
            tags :Mood as (#calm, #angry)
            schema :Leaf as { a: :Number, b: :Text max 9 }
            handle @Bot with id :Number integer between 0 and 99
            handle @Cell with id :List(:Number integer between 0 and 9) max 2
            message Say(
              whole: :Number integer between 0 and 100, part: :Quantity(m/s) between -0.05m/s and 2.5m/s, large: :Number between 0 and 1000000, tiny: :Number between 0 and 0.0000001,
              open: :Number between 0 and most, share: :Percentage between 0% and 12.5%, turn: :Quantity(°) wrapping between 0° and 360° step 0.5°,
              odd: :Number integer, day: :Date between '2026-01-01' and '2026-12-31', span: :Duration exact between 'PT0S' and 'PT1H30M',
              text: :Text max 1, tag: :Mood, flags: :Flags(#a, #b), list: :List(:Boolean) max 1, two: :List(:Boolean) exactly 2, map: :Map(@Bot → :Boolean) max 1,
              one: :Boolean | :Quantity(m) | :Leaf | @Bot, leaf: :Leaf, none: :Text max 3, bot: @Bot, cell: @Cell) tags (#fast)
            """).Schemas.Single(candidate => candidate.Name == "Say");
        var message = GameEventScriptMessage.Create("Say", [
            new("whole", GesValue.GesInteger(101)),
            new("part", GesValue.GesFloat(2.6, GesQuantityUnit.UnitMeterPerSecond)),
            new("large", GesValue.GesInteger(-1)),
            new("tiny", GesValue.GesInteger(1)),
            new("open", GesValue.GesInteger(-1)),
            new("share", GesValue.GesPercentage(0.13)),
            new("turn", GesValue.GesFloat(double.PositiveInfinity, GesQuantityUnit.UnitDegree)),
            new("odd", GesValue.GesFloat(0.5)),
            new("day", GesValue.Temporal(GesBytecodeTypeKind.Date, 0)),
            new("span", GesValue.DurationValue(0, 0, 6_000_000)),
            new("text", GesValue.GesText("ab")),
            new("tag", GesValue.GesTag("sad")),
            new("flags", GesValue.GesInteger(1)),
            new("list", GesValue.GesList([GesValue.GesBoolean(true), GesValue.GesBoolean(true)])),
            new("two", GesValue.GesList([GesValue.GesBoolean(true)])),
            new("map", GesValue.GesMapOfKeys([GesValue.GesHandle(GesHandle.Create("Bot", GesValue.GesInteger(1))), GesValue.GesHandle(GesHandle.Create("Bot", GesValue.GesInteger(2)))], [GesValue.GesBoolean(true), GesValue.GesBoolean(true)])),
            new("one", GesValue.GesInteger(1)),
            new("leaf", GesValue.GesInteger(1)),
            new("none", default),
            new("bot", GesValue.GesHandle(GesHandle.Create("Bot", GesValue.GesInteger(100)))),
            new("cell", GesValue.GesHandle(GesHandle.Create("Cell", GesValue.GesText("[1,2,3]")))),
            new("more", GesValue.GesInteger(1))], ["odd"]);
        CollectionAssert.AreEqual(new[]
        {
            ": only #fast",
            "whole: between 0 and 100",
            "part: between -0.05m/s and 2.5m/s",
            "large: between 0 and 1000000",
            "tiny: between 0 and 1e-7",
            "open: at least 0",
            "share: between 0% and 12.5%",
            "turn: at most 2^50 steps from zero",
            "odd: a whole number",
            "day: between '2026-01-01' and '2026-12-31'",
            "span.milliseconds: between 'PT0S' and 'PT1H30M'",
            "text: at most 1 byte",
            "tag: one of #calm, #angry",
            "flags: a Map of a, b to Booleans",
            "list: at most 1 element",
            "two: exactly 2 elements",
            "map: at most 1 entry",
            "one: expected :Boolean | :Quantity(m) | :Leaf | @Bot",
            "leaf: expected :Leaf",
            "none: expected :Text",
            "bot.id: between 0 and 99",
            "cell.id: at most 5 bytes",
            "more: the arguments whole, part, large, tiny, open, share, turn, odd, day, span, text, tag and 9 more once and in this order"
        }, GesSchemaValues.CheckMessage(schema, message).Select(issue => issue.Place + ": " + issue.Detail).ToArray());
    }

    [TestMethod]
    public void OnlyAWrongCallThrows()
    {
        var set = Set("parameter most: :Number\nschema :Leaf as { a: :Boolean }\nmessage Set(value: :Number between 0 and most)");
        var schema = set.Schemas.Single(candidate => candidate.Name == "Set");
        var message = GameEventScriptMessage.Create("Set", [new("value", GesValue.GesInteger(12))]);
        Assert.ThrowsExactly<ArgumentException>(() => GesSchemaValues.CheckMessage(set.Schemas.Single(candidate => candidate.Name == "Leaf"), message));
        Assert.ThrowsExactly<ArgumentNullException>(() => GesSchemaValues.CheckMessage(null!, message));
        Assert.ThrowsExactly<ArgumentNullException>(() => GesSchemaValues.CheckMessage(schema, null!));
        Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaValues.CheckMessage(schema, message, new GesSchemaParameters().With("most", 10, GesQuantityUnit.UnitMeter)));
        // A bound whose parameter has no value is not checked.
        Assert.IsEmpty(GesSchemaValues.CheckMessage(schema, message));
        Assert.HasCount(1, GesSchemaValues.CheckMessage(schema, message, new GesSchemaParameters().With("most", 10)));
    }

    // A value whose parts share their storage many times over, and one that is nested deeply, cost no more than what they hold.
    [TestMethod]
    [Timeout(20_000, CooperativeCancellation = true)]
    public void SharedAndDeepValuesStayCheap()
    {
        var set = Set("""
            schema :A as { kids: :List(:A) max 2 depth 16 }
            schema :L0 as { v: :Number integer between 0 and 9 }
            schema :M0 as { v: :Number integer between 0 and 8 }
            """ + "\n" + string.Join("\n", Enumerable.Range(1, 30).Select(level => $"schema :L{level} as {{ v: :L{level - 1} | :M{level - 1} }}\nschema :M{level} as {{ v: :M{level - 1} | :L{level - 1} }}"))
            + "\nmessage Shared(forest: :List(:A) max 60000)\nmessage Nested(value: :L30 | :M30)\nmessage Free(data: :Map, list: :List)");
        GesSchema Schema(string name) => set.Schemas.Single(schema => schema.Name == name);
        var tree = GesValue.GesMap(["kids"], [GesValue.GesList([])]);
        for (var level = 1; level < 16; level++) tree = GesValue.GesMap(["kids"], [GesValue.GesList([tree, tree])]);
        Assert.IsEmpty(Check(Schema("Shared"), ("forest", GesValue.GesList([.. Enumerable.Repeat(tree, 60_000)]))));

        // Every level tries two schemas, each of which tries two for the level below.
        foreach (var (number, count) in new[] { (9, 0), (10, 1) })
        {
            var nested = GesValue.GesMap(["v"], [GesValue.GesInteger(number)]);
            for (var level = 1; level <= 30; level++) nested = GesValue.GesMap(["v"], [nested]);
            Assert.HasCount(count, Check(Schema("Nested"), ("value", nested)));
        }

        var data = GesValue.GesInteger(1);
        for (var level = 0; level < 200; level++) data = GesValue.GesList([data, data]);
        Assert.IsEmpty(Check(Schema("Free"), ("data", GesValue.GesMap(["a"], [data])), ("list", data)));
    }

    // Neither data that no document can hold nor its place in a Map or List gets past the check.
    [TestMethod]
    public void FreeDataIsWhatADocumentHolds()
    {
        var schema = Set("message Free(data: :Map, list: :List, either: :Text | :Map)").Schemas[0];
        var foreign = GesValue.GesExternal(new Foreign());
        var held = GesValue.GesList([GesValue.GesMap(["a"], [foreign])]);
        CollectionAssert.AreEqual(new[] { "data", "list[1]", "either" },
            GesSchemaValues.CheckMessage(schema, GameEventScriptMessage.Create("Free", [new("data", GesValue.GesMap(["a"], [foreign])), new("list", held), new("either", GesValue.GesMap(["a"], [held]))])).Select(issue => issue.Place).ToArray());
    }

    private sealed class Foreign : IGesExternalValue
    {
        public GesExternalTypeDefinition Definition { get; } = new("Foreign", [], []);

        public GesValue? GetField(string fieldName) => null;
    }

    // A handle Map beside other alternatives reaches the wire and comes back (specs/Schemas.md#record-values).
    [TestMethod]
    public void AHandleMapOfAUnionRoundTrips()
    {
        var set = Set("""
            handle @Bot with id :Number integer between 0 and 9
            schema :Leaf as { a: :Number integer between 0 and 9 }
            message Say(value: :Map(@Bot → :Leaf) max 2 | :Leaf | :Boolean)
            """);
        var bound = set.Schemas.Single(schema => schema.Name == "Say").Bind();
        var leaf = GesValue.GesRecord("Leaf", ["a"], [GesValue.GesInteger(3)]);
        foreach (var value in new[] { GesValue.GesMapOfKeys([GesValue.GesHandle(GesHandle.Create("Bot", GesValue.GesInteger(1)))], [leaf]), leaf, GesValue.GesBoolean(true) })
        {
            var message = GesValue.GesMessage(GameEventScriptMessage.Create("Say", [new("value", value)]));
            var bytes = new byte[bound.MaxByteCount];
            var count = GesSchemaValues.Encode(bound, message, bytes);
            var decoded = GesSchemaValues.Decode(bound, bytes.AsSpan(0, count));
            Assert.AreEqual(message.ToString(), decoded.Value.ToString());
        }
    }

    [TestMethod]
    [TestCategory("Allocation")]
    public void AValidMessageAllocatesNothing()
    {
        var set = Set("""
            tags :Mood as (#calm, #angry)
            handle @Bot with id :Number integer between 0 and 99
            schema :Leaf as { a: :Number between -5 and 5 step 0.25 default 1, b: :Text max 9 optional, on: :Boolean }
            message Move(
              to: :Point(m) {
                x between 0m and 100m step 0.05m
                y between -1.5m and 1.5m
              }, speed: :Quantity(m/s) | :Percentage between 0% and 100%, mood: :Mood, bot: @Bot | :Nothing, area: :Box(m), way: :Poly max 4,
              leaves: :List(:Leaf) max 4, one: :Leaf | :Nothing, day: :Date, span: :Duration exact between 'PT0S' and 'PT1H', flags: :Flags(#a, #b), dice: :Dice max 3,
              map: :Map(@Bot → :Number) max 2, free: :Map, _ note: :Text max 20 optional, count: :Number integer between 0 and 9 default 2) tags (#fast)
            """);
        var schema = set.Schemas.Single(candidate => candidate.Name == "Move");
        var leaf = GesValue.GesRecord("Leaf", ["a", "on"], [GesValue.GesFloat(0.5), GesValue.GesBoolean(true)]);
        var bot = GesHandle.Create("Bot", GesValue.GesInteger(7), GesValue.GesInteger(3));
        var message = GameEventScriptMessage.Create("Move", [
            new("to", GesValue.GesPoint(1.05, 1, 0, GesQuantityUnit.UnitMeter)), new("speed", GesValue.GesPercentage(0.5)), new("mood", GesValue.GesTag("angry")), new("bot", GesValue.GesHandle(bot)),
            new("area", new GesBox(new GesPoint(0, 0), new GesPoint(1, 1)).ToValue(GesQuantityUnit.UnitMeter)), new("way", new GesPoly([new GesPoint(0, 0), new GesPoint(1, 1)]).ToValue()),
            new("leaves", GesValue.GesList([leaf, leaf, GesValue.GesMap(["b", "on"], [GesValue.GesText("x"), GesValue.GesBoolean(false)])])), new("one", leaf),
            new("day", GesValue.Temporal(GesBytecodeTypeKind.Date, 20000)), new("span", GesValue.DurationValue(0, 0, 1000)), new("flags", GesValue.GesMap(["a"], [GesValue.GesBoolean(true)])), new("dice", GesValue.GesDice([3, 2])),
            new("map", GesValue.GesMapOfKeys([GesValue.GesHandle(GesHandle.Create("Bot", GesValue.GesInteger(1)))], [GesValue.GesInteger(1)])), new("free", GesValue.GesMap(["k"], [GesValue.GesInteger(1)])),
            new("_", GesValue.GesText("note"))], ["fast"]);
        for (var warm = 0; warm < 200; warm++) Assert.IsEmpty(GesSchemaValues.CheckMessage(schema, message));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var issues = 0;
        for (var round = 0; round < 1000; round++) issues += GesSchemaValues.CheckMessage(schema, message).Count;
        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.AreEqual(0, issues);
    }

    // The place without its indexes.
    private static string Pathlike(string place) => System.Text.RegularExpressions.Regex.Replace(place, "\\[[0-9]+\\]", "[]");

    private static bool Same(IReadOnlyList<GesSchemaIssue> left, IReadOnlyList<GesSchemaIssue> right)
        => left.Count == right.Count && left.Zip(right).All(pair => pair.First.ToString() == pair.Second.ToString() && pair.First.Path == pair.Second.Path);

    // A message of the schema whose parts each break with the given chance.
    private static GameEventScriptMessage Message(Random random, GesSchema schema, double chance)
    {
        var isEnvelope = schema.Kind == GesSchemaKind.Messages && schema.Fields.Count > 0;
        if (schema.Kind == GesSchemaKind.Messages && !isEnvelope) return Message(random, schema.Members[random.Next(schema.Members.Count)], chance);
        var arguments = new List<GesMessageArgument>();
        foreach (var field in schema.Declaration.Fields)
        {
            if ((field.Default is not null || field.Marker == GesSchemaFieldMarker.Optional) && random.Next(4) == 0) continue;
            arguments.Add(new GesMessageArgument(field.Unlabeled ? "_" : field.Name, FieldValue(random, field, chance)));
        }

        if (isEnvelope) arguments.Add(new GesMessageArgument("message", GesValue.GesMessage(Message(random, schema.Members[random.Next(schema.Members.Count)], chance))));
        if (arguments.Count > 0 && random.NextDouble() < chance)
        {
            var at = random.Next(arguments.Count);
            switch (random.Next(4))
            {
                case 0: arguments.RemoveAt(at); break;
                case 1: arguments[at] = new GesMessageArgument("unknown", arguments[at].Value); break;
                case 2: arguments.Add(new GesMessageArgument("_", arguments[at].Value)); break;
                default:
                    var other = random.Next(arguments.Count);
                    (arguments[at], arguments[other]) = (arguments[other], arguments[at]);
                    break;
            }
        }

        var tags = schema.Tags.Where(_ => random.Next(2) == 0).ToList();
        if (random.NextDouble() < chance / 4) tags.Add("odd");
        return GameEventScriptMessage.Create(random.NextDouble() < chance / 10 ? "Other" : schema.Name, arguments, tags);
    }

    private static GesValue FieldValue(Random random, GesResolvedField field, double chance)
    {
        if (field.Marker == GesSchemaFieldMarker.Optional && random.Next(4) == 0) return default;
        return Value(random, field.Alternatives, chance, 0);
    }

    private static GesValue Value(Random random, GesResolvedType[] alternatives, double chance, int depth)
        => random.NextDouble() < chance ? Junk(random) : Value(random, alternatives[random.Next(alternatives.Length)], chance, depth);

    private static GesValue Junk(Random random) => random.Next(22) switch
    {
        0 or 1 => default,
        2 => GesValue.GesInteger(random.Next(-20, 20)),
        3 => GesValue.GesFloat(random.NextDouble() * 20 - 10),
        4 => GesValue.GesText("junk"),
        5 => GesValue.GesTag("junk"),
        6 => GesValue.GesBoolean(true),
        7 => GesValue.GesList([GesValue.GesInteger(1), default]),
        8 => GesValue.GesMap([], []),
        9 => GesValue.GesMap(["a"], [GesValue.GesInteger(random.Next(-20, 20))]),
        10 => GesValue.GesMap(["a", "zz"], [GesValue.GesBoolean(true), GesValue.GesInteger(1)]),
        11 => GesValue.GesRecord("Leaf", ["a", "zz"], [GesValue.GesInteger(random.Next(-9, 9)), GesValue.GesInteger(1)]),
        12 => GesValue.Failure("one", random.Next(2) == 0 ? default : GesValue.GesMap(["cell"], [GesValue.GesInteger(random.Next(9))])),
        13 => GesValue.Failure("strange"),
        14 => GesValue.GesDice([1, 2, 3, 4]),
        15 => GesValue.GesHandle(GesHandle.Create("Bot", GesValue.GesInteger(random.Next(12)), GesValue.GesInteger(3))),
        16 => GesValue.GesMapOfKeys([GesValue.GesHandle(GesHandle.Create("Bot", GesValue.GesInteger(1))), GesValue.GesText("a")], [GesValue.GesInteger(1), GesValue.GesInteger(1)]),
        17 => new GesBox(new GesPoint(0, 0, 0), new GesPoint(1, 1, 1)).ToValue(GesQuantityUnit.UnitMeter),
        18 => GesValue.GesPercentage(0.25),
        19 => GesValue.GesFloat(double.PositiveInfinity),
        20 => GesValue.GesPoint(1, 2, 3),
        _ => GesValue.GesBytes([1, 2, 3, 4])
    };

    private static double Bound(GesResolvedValue? value, double otherwise) => value is null ? otherwise : value.IsParameter ? value.Parameter == "share" ? 0.5 : 1000 : GesSchemaRules.Binary(value.Value);

    private static double Number(Random random, GesResolvedConstraints constraints, double chance)
    {
        double lower = Bound(constraints.Lower, -100), upper = Bound(constraints.Upper, 100);
        if (random.NextDouble() < chance)
            return random.Next(9) switch { 0 => upper + 1, 1 => lower - 1, 2 => double.PositiveInfinity, 3 => double.NegativeInfinity, 4 => 1e300, 5 => 9007199254740993d * 4, 6 => Math.BitIncrement(upper), 7 => Math.BitDecrement(lower), _ => (lower + upper) / 3 };
        if (random.Next(4) == 0) return random.Next(2) == 0 ? lower : constraints.Wrapping ? upper * 3 + lower : upper;
        var value = lower + random.NextDouble() * (upper - lower);
        return constraints.Integer ? Math.Floor(value) : value;
    }

    private static GesPoint Point(Random random, GesResolvedType type, double chance, bool isFlat)
    {
        double Part(string name)
        {
            if (type.Axes is not { } axes) return isFlat && name == "z" ? 0 : random.Next(-50, 50) / 4d;
            return Array.Find(axes, axis => axis.Axis == name) is { } declared ? Number(random, declared.Constraints, chance) : random.NextDouble() < chance ? 1 : 0;
        }

        return new GesPoint(Part("x"), Part("y"), Part("z"));
    }

    private static GesValue Value(Random random, GesResolvedType type, double chance, int depth)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Nothing: return default;
            case GesSchemaTypeKind.Boolean: return GesValue.GesBoolean(random.Next(2) == 0);
            case GesSchemaTypeKind.Number:
            case GesSchemaTypeKind.Quantity:
            case GesSchemaTypeKind.Percentage:
                var number = Number(random, type.Constraints, chance);
                if (type.Kind == GesSchemaTypeKind.Percentage) return GesValue.GesPercentage(number);
                var unit = random.NextDouble() < chance ? GesQuantityUnit.UnitKilogram : type.Unit;
                if (random.NextDouble() < chance) return GesValue.GesInteger(random.Next(3) switch { 0 => long.MaxValue, 1 => long.MinValue, _ => (1L << 53) + 1 }, unit);
                return Math.Abs(number) < 9e18 && number == Math.Floor(number) && random.Next(2) == 0 ? GesValue.GesInteger((long)number, unit) : GesValue.GesFloat(number, unit);
            case GesSchemaTypeKind.Tag:
                return GesValue.GesTag(type.Tags is { } tags && random.NextDouble() >= chance ? tags[random.Next(tags.Length)] : "a" + new string('b', random.Next(random.NextDouble() < chance ? 30 : 4)));
            case GesSchemaTypeKind.Text: return GesValue.GesText(string.Concat(Enumerable.Repeat(random.Next(3) == 0 && random.NextDouble() < chance * 3 ? "ß" : "x", random.Next((int)Math.Min(type.Max ?? 9, 60) + (random.NextDouble() < chance ? 6 : 1)))));
            case GesSchemaTypeKind.Bytes: return GesValue.GesBytes(new byte[random.Next((int)Math.Min(type.Max ?? 9, 60) + (random.NextDouble() < chance ? 6 : 1))]);
            case GesSchemaTypeKind.Flags:
                var keys = type.Tags!.Where(_ => random.Next(2) == 0).ToList();
                if (random.NextDouble() < chance) keys.Add("strange");
                return GesValue.GesMap([.. keys], [.. keys.Select(_ => random.NextDouble() < chance ? GesValue.GesInteger(1) : GesValue.GesBoolean(random.Next(2) == 0))]);
            case GesSchemaTypeKind.Dice:
                return GesValue.GesDice([.. Enumerable.Range(0, random.Next((int)(type.Max ?? 4) + (random.NextDouble() < chance ? 3 : 1))).Select(_ => random.NextDouble() < chance ? 99 : random.Next(2, 7))]);
            case GesSchemaTypeKind.Point: return Point(random, type, chance, false).ToValue(type.Unit);
            case GesSchemaTypeKind.Vector:
                var vector = Point(random, type, chance, false);
                return GesValue.GesVector(vector.X, vector.Y, vector.Z, type.Unit);
            case GesSchemaTypeKind.Box: return new GesBox(Point(random, type, chance, false), Point(random, type, chance, false)).ToValue(type.Unit);
            case GesSchemaTypeKind.Disc:
                var radius = type.Axes is null ? new GesResolvedConstraints() : Array.Find(type.Axes, axis => axis.Axis == "radius")?.Constraints;
                return new GesDisc(Point(random, type, chance, true), radius is null ? random.NextDouble() < chance ? 1 : 0 : Math.Abs(Number(random, radius, chance))).ToValue(type.Unit);
            case GesSchemaTypeKind.Poly:
                return new GesPoly(Enumerable.Range(0, random.Next((int)(type.Max ?? 4) + (random.NextDouble() < chance ? 3 : 1))).Select(_ => Point(random, type, chance, true))).ToValue(type.Unit);
            case GesSchemaTypeKind.Duration:
                var wrong = random.NextDouble() < chance;
                var months = GesSchemaTemporal.Holds(type.DurationForm, 0) || wrong ? random.Next(20) : 0;
                var days = GesSchemaTemporal.Holds(type.DurationForm, 1) || wrong && random.Next(2) == 0 ? random.Next(20) : 0;
                var milliseconds = GesSchemaTemporal.Holds(type.DurationForm, 2) || wrong ? random.Next(random.NextDouble() < chance ? 9_000_000 : 3_600_000) : 0;
                return GesValue.DurationValue(months, days, milliseconds);
            case var temporal when GesSchemaTypeNames.IsTemporal(temporal):
                var lower = type.Constraints.Lower is { } first ? GesSchemaTemporal.Count(first.Value) : GesSchemaTemporal.Lower(temporal);
                var upper = type.Constraints.Upper is { } last ? GesSchemaTemporal.Count(last.Value) : GesSchemaTemporal.Upper(temporal);
                if (type.Constraints.Lower is not null && random.NextDouble() < chance) return GesValue.Temporal(GesSchemaValues.BytecodeKind(temporal), random.Next(2) == 0 ? lower - 1 : upper + 1);
                return GesValue.Temporal(GesSchemaValues.BytecodeKind(temporal), lower + (long)(random.NextDouble() * (upper - lower)));
            case GesSchemaTypeKind.List:
                var isDeepest = depth > 5 || type.Recursion is not null && depth >= type.Depth && random.NextDouble() >= chance;
                var most = (int)Math.Min(type.Max ?? 3, 4);
                var count = isDeepest ? 0 : type.Exact && random.NextDouble() >= chance ? most : random.Next(most + (random.NextDouble() < chance ? 3 : 1));
                return GesValue.GesList([.. Enumerable.Range(0, count).Select(_ => type.Element is { } element ? Value(random, element, chance, depth + 1) : Junk(random))]);
            case GesSchemaTypeKind.Reference: return Record(random, type.Reference!, chance, depth);
            case GesSchemaTypeKind.Failure:
                return GesValue.Failure(type.Tags is { } reasons && random.NextDouble() >= chance ? reasons[random.Next(reasons.Length)] : "strange",
                    type.Details is { } details && random.Next(3) != 0 ? Value(random, details[0], chance, depth + 1) is { IsFailureDetails: true } described ? described : default
                    : random.NextDouble() < chance ? GesValue.GesMap(["cell"], [GesValue.GesInteger(1)]) : default);
            case GesSchemaTypeKind.Handle: return GesValue.GesHandle(Handle(random, type.Handle!, type.Versioned, chance));
            case GesSchemaTypeKind.Map when type.Handle is { } key:
                var handles = Enumerable.Range(0, random.Next((int)Math.Min(type.Max ?? 3, 3) + (random.NextDouble() < chance ? 3 : 1))).Select(_ => Handle(random, key, random.Next(2) == 0, chance)).Distinct().ToArray();
                return GesValue.GesMapOfKeys(Array.ConvertAll(handles, GesValue.GesHandle), [.. handles.Select(_ => Value(random, type.Element!, chance, depth + 1))]);
            case GesSchemaTypeKind.Map: return GesValue.GesMap(["k"], [Junk(random)]);
            case GesSchemaTypeKind.Message: return GesValue.GesMessage(GameEventScriptMessage.Create("Any", [new("x", Junk(random))]));
            case GesSchemaTypeKind.Range: return GesValue.GesRange(1, 5);
            default: return Junk(random);
        }
    }

    private static GesValue Record(Random random, GesResolvedDeclaration schema, double chance, int depth)
    {
        var fields = new Dictionary<string, GesValue>(StringComparer.Ordinal);
        foreach (var field in schema.Fields)
        {
            if ((!GesSchemaRules.Required(field) ? random.Next(3) == 0 : false) || random.NextDouble() < chance / 2) continue;
            fields[field.Name] = field.Marker == GesSchemaFieldMarker.Optional && random.Next(4) == 0 ? default : Value(random, field.Alternatives, chance, depth);
        }

        if (random.NextDouble() < chance / 2) fields["zz"] = random.Next(2) == 0 ? default : GesValue.GesInteger(1);
        return random.Next(3) switch
        {
            0 => GesValue.GesMap([.. fields.Keys], [.. fields.Values]),
            _ => GesValue.GesRecord(random.NextDouble() < chance / 2 ? "Strange" : schema.Name, [.. fields.Keys], [.. fields.Values])
        };
    }

    private static GesValue Key(Random random, GesResolvedType type, double chance)
    {
        if (type.IdForm is null) return Value(random, type, chance, 0) is { ValueKind: GesBytecodeTypeKind.Integer or GesBytecodeTypeKind.Text, ValueUnit: GesQuantityUnit.UnitNone } key ? key : GesValue.GesInteger((long)Bound(type.Constraints.Lower, 0));
        string[] texts = ["[]", "[1]", "[1,3]", "[3,1]", "[\"a\"]", "{\"on\":false,\"page\":1}", "[\"west\"]", "x"];
        var valid = texts.Where(type.IdForm.Accepts).ToArray();
        return GesValue.GesText(random.NextDouble() < chance || valid.Length == 0 ? texts[random.Next(texts.Length)] : valid[random.Next(valid.Length)]);
    }

    private static GesHandle Handle(Random random, GesResolvedHandle type, bool isVersioned, double chance)
    {
        var name = random.NextDouble() < chance / 2 ? "Strange" : type.Name;
        var id = Key(random, (type.Root ?? type).Id, chance);
        GesValue version = default;
        if (isVersioned && random.NextDouble() >= chance)
        {
            var kind = type.VersionOwner.VersionKind;
            var other = random.NextDouble() < chance;
            version = kind == GesHandleVersionKind.Revision && !other || kind == GesHandleVersionKind.None ? GesValue.GesInteger(random.Next(1, random.NextDouble() < chance ? 200 : 100))
                : GesValue.GesBytes(new byte[kind == GesHandleVersionKind.Sha1 != other ? 20 : 32]);
        }

        var part = type.HasPart && random.NextDouble() >= chance ? Key(random, type.Id, chance) : default;
        GesHandle handle;
        if (type.Root is null) handle = GesHandle.Create(name, id, version);
        else if (type.IsKeyed) handle = GesHandle.CreateKeyed(name, GesHandle.Create(type.Root.Name, id), part, version);
        else handle = GesHandle.CreateAttached(name, GesHandle.Create(type.Root.Name, id, version), part);
        return random.NextDouble() < chance / 2 ? GesHandle.CreateWithRef(handle, GesValue.GesTag("live")) : handle;
    }
}
