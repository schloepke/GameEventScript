// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Schema;

// The direct check of a state value (GesSchemaValueCheck) accepts exactly the states the document check accepts after printing
// them and reading them back, and yields the same state (specs/HostRuntime.md#handles): random and mutated Records of every
// record schema of the generation corpus run through both, the document round trip serving as the oracle.
[TestClass]
public sealed class GesSchemaValueCheckTests
{
    private const int ValuesPerSchema = 400;

    // The sources of a fixture; opencontent.gess and openwire.gess build on the schemas of open.gess.
    private static string[] Sources(string file)
        => Path.GetFileName(file) is "opencontent.gess" or "openwire.gess" ? [Path.Combine(Path.GetDirectoryName(file)!, "open.gess"), file] : [file];

    [TestMethod]
    public void TheDirectCheckAgreesWithTheDocumentRoundTrip()
    {
        var root = Path.Combine(TestRepositoryPaths.Root, "conformance", "fixtures", "SchemaGeneration");
        var groups = Directory.GetFiles(root, "*.gess").Select(Sources)
            .Concat(Directory.GetDirectories(root).Select(directory => Directory.GetFiles(directory, "*.gess", SearchOption.AllDirectories)))
            .Where(group => group.Length > 0);
        var random = new Random(1601);
        var compared = 0;
        var accepted = 0;
        var failures = new List<string>();
        foreach (var group in groups)
        {
            var sources = group.Select(file => new GesSchemaSource(Path.GetFileName(file), File.ReadAllText(file))).ToList();
            GesSchemaSet plain;
            try
            {
                plain = GesSchemaSet.Parse([.. sources]);
            }
            catch (GesSchemaException)
            {
                continue;
            }

            var declarations = plain.Schemas.Select(schema => schema.Declaration)
                .Where(declaration => declaration.Kind == GesSchemaKind.Schema && !declaration.Abstract && !declaration.IsProjection && declaration.Fields.Length > 0)
                .ToList();
            var handles = string.Join("\n", declarations.Select((declaration, index) => $"handle @Check{index} of :{declaration.Name} with id :Number integer between 0 and 9"));
            GesSchemaSet set;
            try
            {
                set = GesSchemaSet.Parse([.. sources, new GesSchemaSource("checks.gess", handles)]);
            }
            catch (GesSchemaException)
            {
                continue;
            }

            for (var index = 0; index < declarations.Count; index++)
            {
                var type = set.HandleTypes.Single(candidate => candidate.Name == $"Check{index}");
                var declaration = type.Resolved.State!;
                // Dependent fields are checked against their anchors only in documents (specs/Schemas.md#dependent-fields).
                if (Dependent(declaration, [])) continue;
                for (var sample = 0; sample < ValuesPerSchema; sample++)
                {
                    var record = Mutate(random, Record(random, declaration, 0), declaration);
                    var expected = RoundTrip(type, record);
                    var actual = GesHandleStates.Normalized(type, record);
                    compared++;
                    if (expected is not null) accepted++;
                    if (!Agrees(type, expected, actual) && failures.Count < 10)
                        failures.Add($"{Path.GetFileName(group[0])} :{declaration.Name}: {Text(record)} → expected {Text(expected)}, got {Text(actual)}");
                }
            }
        }

        Assert.IsEmpty(failures, string.Join("\n", failures));
        Assert.IsGreaterThan(1000, compared);
        Assert.IsGreaterThan(compared / 10, accepted, $"{accepted} of {compared} accepted");
        Assert.IsLessThan(compared - compared / 10, accepted, $"{accepted} of {compared} accepted");
    }

    // The unions, defaults and Lists whose normal form depends on more than the alternative that holds, beside the corpus.
    private const string PlanSchemas = """
        schema :Leaf as { a: :Number integer between -5 and 5 default 1, b: :Text max 6 optional, twice: :Number computed by a * 2 }
        schema :Twin as { a: :Number integer between -5 and 5 default 2, b: :Text max 6 optional }
        schema :Other as { c: :Boolean, d: :Leaf optional }
        schema :Shape as {
          area: :Box(m), spot: :Disc(m) optional, way: :Poly(m) max 5 optional
          frame: :Box(m) computed by :Box(lower: :Point(x: 0m, y: 0m), upper: :Point(x: 1m, y: 1m))
        }
        schema :Tree as { name: :Text max 4 default 't', kids: :List(:Tree) max 3 depth 3 default [], size: :Number computed by kids[:count] }
        schema :Branch as { name: :Text max 4 default 't', kids: :List(:Branch | :Map) max 3 depth 3 default [] }
        schema :Defaults as {
          base: :Number between -1.5 and 2.5 default 0.5
          copy: :Number between -1.5 and 2.5 default base
          last: :Number between -1.5 and 2.5 default copy
          named: :Text max 8 default 'x'
          leaf: :Leaf default [b: 'q']
          tag: :Tag(#one, #two, #averylongtagname) default #one
          none: :Number | :Nothing
          maybe: :Number optional
          three: :List(:Number integer) exactly 3 default 7
          four: :List(:Number) exactly 4
          wrap: :Number wrapping between 0 and 10 default 0
        }
        schema :Unions as {
          one: :Leaf | :Twin | :Nothing
          two: :Twin | :Leaf | :Text max 3
          lists: :List(:Number | :Leaf | :Map) max 2 | :Leaf | :Map
          mixed: :List(:Leaf | :Twin | :Other) max 4
          entries: :Map(@Plan0 → :Leaf | :Number) max 2 optional
          free: :Map | :Leaf optional
          deep: :List(:List(:Leaf | :Other) max 2 | :Leaf) max 3 optional
          shape: :Box(m) | :Shape | :Number optional
          flags: :Flags(#a, #b) | :Leaf optional
          held: :Leaf | :Map(@Plan0 → :Leaf | :Twin) max 2 optional
          tree: :Map | :Branch optional
        }
        schema :Kinds as {
          big: :Number integer between -9000000000000000000 and 9000000000000000000 optional
          small: :Number between 0.5 and 7.25 optional
          ratio: :Percentage between 0% and 100% optional
          at: :Point(m) {
            x between 0m and 10m
            y between -1m and 1m
          } optional
          go: :Vector optional
          day: :Date between '2026-01-01' and '2026-12-31' optional
          when: :Instant optional
          span: :Duration optional
          bytes: :Bytes max 3 optional
          dice: :Dice max 3 between 1 and 6 optional
          range: :Range optional
          type: :Type optional
          any: :Map optional
          to: @Plan0 optional
        }
        open schema :Grown as { m: :Number integer between -5 and 5 default 3, leaf: :Leaf optional }
        extend schema :Grown with { a: :Leaf | :Twin optional, many: :List(:Grown2 | :Number) max 2 optional, word: :Text max 4 optional }
        open schema :Grown2 as { c: :Boolean default true }
        extend schema :Grown2 with { b: :Number between 0 and 1 optional }
        schema :Holder as { one: :Grown, two: :Grown2 default [c: false], many: :List(:Grown2 | :Leaf) max 3 default [] }
        """;

    // Places that take a failure, by themselves, beside a nothing, with details and inside of them, and places that take none.
    private const string FailureSchemas = """
        schema :Why as { cell: :Number integer between -5 and 5 default 1, note: :Text max 6 optional, deeper: :Number | :Failure(#one) optional, twice: :Number computed by cell * 2 }
        schema :Taking as {
          one: :Number | :Failure(#one, #two)
          two: :Number | :Nothing | :Failure(#one) with :Why
          any: :Text max 8 | :Failure with :Why optional
          why: :Why | :Failure(#one, #averylongtagname) with :Why optional
          list: :List(:Number | :Failure(#one) with :Why) max 3 optional
          entries: :Map(@Plan0 → :Why | :Failure(#two)) max 2 optional
        }
        schema :Refusing as {
          number: :Number optional
          nothing: :Number | :Nothing
          default: :Text max 8 default 'x'
          union: :Why | :Text max 8 | :Nothing
          single: :Why default [cell: 2]
          list: :List(:Number | :Nothing) max 3 optional
          free: :Map | :Taking optional
          entries: :Map(@Plan0 → :Why | :Nothing) max 2 optional
        }
        schema :Both as { taking: :Taking | :Nothing, refusing: :Refusing optional, all: :List(:Taking | :Refusing | :Failure(#two)) max 3 optional }
        """;

    // The walk that checks and normalizes a state at once (GesStatePlan) gives exactly what the full check and normalization
    // after it give, with and without computed fields, and knows a state that does not fit; it leaves few states to them.
    [TestMethod]
    public void ThePlanAgreesWithTheFullCheck()
    {
        var root = Path.Combine(TestRepositoryPaths.Root, "conformance", "fixtures", "SchemaGeneration");
        var groups = Directory.GetFiles(root, "*.gess").Order(StringComparer.Ordinal).Select(file => Array.ConvertAll(Sources(file), path => new GesSchemaSource(Path.GetFileName(path), File.ReadAllText(path)))).ToList();
        // The names of the state types repeat, so the first schema of the own set is Plan0.
        groups.Add([new GesSchemaSource("plan.gess", PlanSchemas)]);
        groups.Add([new GesSchemaSource("failure.gess", FailureSchemas)]);
        var random = new Random(2212);
        var outcomes = new int[4];
        var failures = new List<string>();
        foreach (var sources in groups)
        {
            var source = sources[^1];
            var isFailing = source.Name == "failure.gess";
            var own = isFailing || source.Name == "plan.gess";
            string[] names = isFailing ? ["Why", "Taking", "Refusing", "Both"]
                : own
                ? ["Leaf", "Twin", "Other", "Shape", "Tree", "Branch", "Defaults", "Unions", "Kinds", "Grown", "Holder"]
                : [.. GesSchemaSet.Parse(sources).Schemas.Select(schema => schema.Declaration).Where(declaration => declaration is { Kind: GesSchemaKind.Schema, Abstract: false, IsProjection: false }).Select(declaration => declaration.Name)];
            var handles = string.Join("\n", names.Select((name, index) => $"handle @Plan{index} of :{name} with id :Number integer between 0 and 9"));
            GesSchemaSet set;
            try
            {
                set = GesSchemaSet.Parse([.. sources, new GesSchemaSource("plans.gess", handles)]);
            }
            catch (GesSchemaException) when (!own)
            {
                continue;
            }

            for (var index = 0; index < names.Length; index++)
            {
                var type = set.HandleTypes.Single(candidate => candidate.Name == $"Plan{index}");
                var declaration = type.Resolved.State!;
                var plan = GesStatePlan.Of(type)!;
                // A state in normal form and what a script reads of it, of which the next records share parts.
                GesValue earlier = default, read = default;
                for (var sample = 0; sample < (own ? 6000 : 300); sample++)
                {
                    var record = Mutate(random, Record(random, declaration, 0), declaration);
                    if (!earlier.IsNothing && random.Next(3) != 0) record = earlier;
                    for (var change = random.Next(3); change > 0; change--) record = Wild(random, record, isFailing);
                    if (record.ObjectValue is not GesCustomObject || record.CustomTypeName != declaration.Name) continue;
                    foreach (var derive in new[] { false, true })
                    {
                        var expected = Full(type, record, derive);
                        var outcome = plan.Normalize(in record, derive, default, default, out var state);
                        // Parts of an earlier state need no second look, but change no result.
                        var sharing = plan.Normalize(in record, derive, in earlier, in read, out var shared);
                        var known = outcome != GesStatePlan.Outcome.Unknown && sharing != GesStatePlan.Outcome.Unknown;
                        var fits = outcome <= GesStatePlan.Outcome.Changed;
                        if (known && (fits != sharing <= GesStatePlan.Outcome.Changed || fits && !Same(state, shared)) && failures.Count < 10)
                            failures.Add($"{source.Name} :{declaration.Name} derive {derive}, earlier {earlier}: {record} → {sharing} {shared}, expected {outcome} {state}");
                        if (!derive && failures.Count < 10 && FieldFailure(type, record, earlier) is { } failure) failures.Add(failure);
                        var agrees = outcome switch
                        {
                            GesStatePlan.Outcome.Same => expected is { } same && Same(same, record) && Same(same, state),
                            GesStatePlan.Outcome.Changed => expected is { } changed && Same(changed, state),
                            GesStatePlan.Outcome.Fails => expected is null,
                            _ => true,
                        };
                        outcomes[(int)outcome]++;
                        if (!agrees && failures.Count < 10) failures.Add($"{source.Name} :{declaration.Name} derive {derive}: {record} → {outcome} {state}, expected {Text(expected)}");
                    }

                    if (GesHandleStates.Normalized(type, record) is not { } stored) continue;
                    earlier = stored;
                    read = GesHandleStates.Derived(type, record);
                }
            }
        }

        Assert.IsEmpty(failures, string.Join("\n", failures));
        var total = outcomes.Sum();
        for (var outcome = 0; outcome < 3; outcome++) Assert.IsGreaterThan(total / 20, outcomes[outcome], string.Join(", ", outcomes));
        Assert.IsLessThan(total / 10, outcomes[3], string.Join(", ", outcomes));
    }

    // One value object at several places of a state: each place takes its own choices, also those of the unions inside it.
    [TestMethod]
    public void AValueThatOccursTwiceTakesItsChoicesAtEveryPlace()
    {
        var type = Single("""
            schema :Small as { a: :Number }
            schema :Large as { a: :Number, b: :Number default 5 }
            schema :Holder as { item: :Small | :Large | :Map, more: :List(:Small | :Large) max 2 optional }
            schema :State as { first: :Holder | :Nothing, second: :Holder | :Nothing, all: :List(:Holder | :Small) max 4 optional }
            """);
        var large = GesValue.GesMap(["a", "b"], [GesValue.GesInteger(1), GesValue.GesInteger(2)]);
        var holder = GesValue.GesMap(["item", "more"], [large, GesValue.GesList([large, large])]);
        var state = GesValue.GesRecord("State", ["first", "second", "all"], [holder, holder, GesValue.GesList([holder, holder])]);
        const string Large = ":Record(\"Large\", [a: 1, b: 2])";
        const string Holder = $":Record(\"Holder\", [item: {Large}, more: [{Large}, {Large}]])";
        const string Expected = $":Record(\"State\", [all: [{Holder}, {Holder}], first: {Holder}, second: {Holder}])";
        Assert.AreEqual(Expected, Full(type, state, false).ToString());
        Assert.AreEqual(Expected, GesHandleStates.Normalized(type, state).ToString());
    }

    // The answer for a value at one place holds for another only at the same depth of its recursive Lists, and for a value of the
    // same kind: a Text and a Tag may share their characters.
    [TestMethod]
    public void AValueThatOccursTwiceIsCheckedForEachPlace()
    {
        var tree = Single("schema :State as { kids: :List(:State | :Map) max 2 depth 3 default [] }");
        var leaf = GesValue.GesMap(["kids"], [GesValue.GesList([GesValue.GesMap([], [])])]);
        var node = GesValue.GesMap(["kids"], [GesValue.GesList([leaf])]);
        // One level below, the List of the leaf is too deep for a State, so the leaf is a Map there.
        const string Leaf = ":Record(\"State\", [kids: [:Record(\"State\", [kids: []])]])";
        const string Node = ":Record(\"State\", [kids: [[kids: [[:]]]]])";
        Assert.AreEqual($":Record(\"State\", [kids: [{Leaf}, {Node}]])", Full(tree, GesValue.GesRecord("State", ["kids"], [GesValue.GesList([leaf, node])]), false).ToString());
        Assert.AreEqual($":Record(\"State\", [kids: [{Node}, {Leaf}]])", Full(tree, GesValue.GesRecord("State", ["kids"], [GesValue.GesList([node, leaf])]), false).ToString());

        var words = Single("schema :State as { words: :List(:Text max 4 | :Number) max 2 }");
        Assert.IsNull(Full(words, GesValue.GesRecord("State", ["words"], [GesValue.GesList([GesValue.GesText("one"), GesValue.GesTag("one")])]), false));
    }

    // A Map stays the alternative that took it, also beside a schema whose fields it lacks (specs/Schemas.md#document-checking).
    [TestMethod]
    public void AMapOfAMapAlternativeStaysAMapBesideASchema()
    {
        var type = Single("""
            schema :Leaf as { a: :Number, twice: :Number computed by a * 2 }
            schema :State as { free: :Map | :Leaf, late: :Leaf | :Map, flags: :Flags(#a, #b) | :Leaf, items: :List(:Map | :Leaf) max 4 }
            """);
        var free = GesValue.GesMap(["a"], [GesValue.GesInteger(1)]);
        var other = GesValue.GesMap(["k"], [GesValue.GesInteger(1)]);
        var flags = GesValue.GesMap(["a"], [GesValue.GesBoolean(true)]);
        var leaf = GesValue.GesRecord("Leaf", ["a"], [GesValue.GesInteger(3)]);
        var state = GesValue.GesRecord("State", ["free", "late", "flags", "items"], [free, other, flags, GesValue.GesList([other, leaf, free])]);
        const string Stored = ":Record(\"State\", [flags: [a: true], free: [a: 1], items: [[k: 1], :Record(\"Leaf\", [a: 3]), [a: 1]], late: [k: 1]])";
        const string Derived = ":Record(\"State\", [flags: [a: true], free: [a: 1], items: [[k: 1], :Record(\"Leaf\", [a: 3, twice: 6]), [a: 1]], late: [k: 1]])";
        Assert.AreEqual(Stored, Full(type, state, false).ToString());
        Assert.AreEqual(Derived, Full(type, state, true).ToString());
        Assert.AreEqual(Stored, GesHandleStates.Normalized(type, state).ToString());
        Assert.AreEqual(Derived, GesHandleStates.Derived(type, state).ToString());
        // The hash of the state as an application holds it is that of the state the host keeps.
        Assert.AreEqual(GesSchemaValues.ContentHash(type, GesHandleStates.Normalized(type, state)!.Value), GesSchemaValues.ContentHash(type, state));
    }

    // A List without an element type holds free data like a Map: whatever a document cannot print fails, at every depth.
    [TestMethod]
    public void AFreeListTakesOnlyWhatADocumentPrints()
    {
        var type = Single("schema :State as { items: :List, more: :Map }");
        GesValue State(GesValue[] items, GesValue more) => GesValue.GesRecord("State", ["items", "more"], [GesValue.GesList(items), GesValue.GesMap(["a"], [more])]);
        var one = GesValue.GesInteger(1);
        var box = new GesBox(new GesPoint(0, 0), new GesPoint(1, 1)).ToValue();
        GesValue[] refused = [box, GesValue.GesList([box]), GesValue.GesMap(["b"], [box]), GesValue.GesRecord("Any", ["b"], [box]), GesValue.GesDice([0])];
        foreach (var value in refused)
        {
            foreach (var state in (GesValue[])[State([one, value], one), State([one], value)])
            {
                Assert.IsNull(Full(type, state, false), state.ToString());
                Assert.IsNull(GesHandleStates.Normalized(type, state), state.ToString());
            }
        }

        Assert.IsNotNull(Full(type, State([one, GesValue.GesList([one])], one), false));
    }

    // A part of free data that occurs many times is checked once.
    [TestMethod]
    [Timeout(20_000, CooperativeCancellation = true)]
    public void SharedFreeDataIsCheckedOnce()
    {
        var type = Single("schema :State as { items: :List, more: :Map }");
        GesValue State(GesValue items, GesValue more) => GesValue.GesRecord("State", ["items", "more"], [GesValue.GesList([items]), GesValue.GesMap(["a"], [more])]);
        var one = GesValue.GesInteger(1);
        var shared = GesValue.GesList([one]);
        for (var level = 0; level < 40; level++) shared = GesValue.GesList([shared, shared]);
        Assert.IsNotNull(Full(type, State(shared, one), false));
        Assert.IsNotNull(Full(type, State(one, shared), false));
    }

    private static GesHandleType Single(string schemas)
        => GesSchemaSet.Parse(new GesSchemaSource("single.gess", schemas), new GesSchemaSource("handle.gess", "handle @State of :State with id :Number integer between 0 and 9")).HandleTypes[0];

    private static GesValue? Full(GesHandleType type, GesValue record, bool derive)
    {
        try
        {
            return GesHandleStates.FullyChecked(type, null, record, new GesHandleStates.Symbol(""), type.Resolved.State!, derive);
        }
        catch (GesVmException)
        {
            return null;
        }
    }

    // The fields of a commit's row, checked beside those the entry had before, give the normal form of the Record they make.
    private static string? FieldFailure(GesHandleType type, GesValue record, GesValue earlier)
    {
        var store = new GesInternalStore(type, null, true);
        var map = record.AsMap()!;
        for (var index = 0; index < map.Length; index++)
            if (store.FieldIndex(map.KeyAt(index)) < 0) return null;
        var slot = -1;
        var fields = new GesValue[store.FieldCount];
        if (!earlier.IsNothing)
        {
            slot = store.Insert(0, GesHandle.Create(type.Name, GesValue.GesInteger(1)));
            store.ReadState(in earlier, fields);
            store.Write(slot, fields, 0, true);
            store.State(slot);
        }

        for (var field = 0; field < fields.Length; field++)
        {
            var value = map.Get(store.FieldName(field)) ?? default;
            // No verb writes a failure into a field that takes none.
            var declared = Array.Find(type.Resolved.State!.Fields, candidate => candidate.Name == store.FieldName(field));
            fields[field] = value.IsFailure && declared is not null && GesSchemaRules.FailureType(declared.Alternatives) is null ? default : value;
        }

        // A row does not tell a field that holds nothing from one that is left out.
        var expected = Full(type, store.StateRecord(fields), false);
        var fits = store.Normalize(fields, slot);
        var actual = store.StateRecord(fields);
        if (expected is { } state)
        {
            // The row drops what holds nothing once more, and computed fields that free data holds.
            var kept = new GesValue[fields.Length];
            store.ReadState(in state, kept);
            var read = Full(type, actual, true);
            // What the commit reuses of the entry before changes neither the state a script reads nor the entry's bytes.
            var bytes = slot < 0 ? 0 : GesInternalStore.EntryBytesOf(store.Key(slot), fields) - GesInternalStore.EntryBytesOf(store.Key(slot), kept);
            for (var field = 0; field < fields.Length && slot >= 0; field++)
                bytes += GesInternalStore.ValueBytes(in fields[field]) - GesInternalStore.ValueBytes(in store.Field(slot, field)) - GesInternalStore.MoreBytes(in fields[field], in store.Field(slot, field));
            if (fits && bytes == 0 && Same(store.StateRecord(kept), actual) && read is { } derived && Same(store.State(in actual, slot), derived)) return null;
        }
        else if (!fits) return null;
        return $"{type.Name}: the fields of {record} give {(fits ? actual : "(fails)")}, expected {Text(expected)}";
    }

    // Equality in kind, exact number, reason of a failure and key order; geometry values, which equal only themselves, by their shape.
    private static bool Same(GesValue left, GesValue right)
    {
        if (left.Kind != right.Kind || left.NestingDepth != right.NestingDepth || left.MayHoldHandle != right.MayHoldHandle || left.HoldsFailure != right.HoldsFailure) return false;
        if (left.ExternalValue is not null || right.ExternalValue is not null) return left.ExternalValue is not null && right.ExternalValue is not null && Shape(left) == Shape(right);
        if (left.ObjectValue is GesValue[] items && right.ObjectValue is GesValue[] others) return items.Length == others.Length && items.Zip(others).All(pair => Same(pair.First, pair.Second));
        if (left.AsMap() is not { } a || right.AsMap() is not { } b) return left.EqualsWithReasons(in right);
        return left.CustomTypeName == right.CustomTypeName && a.Length == b.Length
            && Enumerable.Range(0, a.Length).All(index => a.KeyValueAt(index).Equals(b.KeyValueAt(index)) && a.KeyAt(index) == b.KeyAt(index) && Same(a.ValueAt(index), b.ValueAt(index)));
    }

    // The shape of a geometry value.
    private static string Shape(GesValue value) => value.ExternalValue switch
    {
        GesGeometryLibrary.BoxValue box => $"box {box.Unit} {Shape(box.Box.Min)} {Shape(box.Box.Max)}",
        GesGeometryLibrary.DiscValue disc => $"disc {disc.Unit} {Shape(disc.Disc.Center)} {disc.Disc.Radius:R}",
        GesGeometryLibrary.PolyValue poly => $"poly {poly.Unit} {string.Join(' ', poly.Poly.Points.Select(Shape))}",
        _ => "",
    };

    private static string Shape(GesPoint point) => $"({point.X:R}, {point.Y:R}, {point.Z:R})";

    // One part at any depth replaced by a value of any kind, dropped, or by a copy of another part.
    private static GesValue Wild(Random random, GesValue value, bool isFailing)
    {
        if (value.ExternalValue is null && random.Next(4) != 0)
        {
            if (value.ObjectValue is GesValue[] { Length: > 0 } list)
            {
                var items = list.ToList();
                var at = random.Next(items.Count);
                switch (random.Next(6))
                {
                    case 0: items.RemoveAt(at); break;
                    case 1: items.Add(items[at]); break;
                    default: items[at] = Wild(random, items[at], isFailing); break;
                }

                return GesValue.GesList(items.ToArray());
            }

            if (value.AsMap() is { Length: > 0, HasHandleKeys: false } map)
            {
                var keys = Enumerable.Range(0, map.Length).Select(map.KeyAt).ToList();
                var values = Enumerable.Range(0, map.Length).Select(map.ValueAt).ToList();
                var at = random.Next(values.Count);
                switch (random.Next(8))
                {
                    case 0:
                        keys.RemoveAt(at);
                        values.RemoveAt(at);
                        break;
                    case 1: values[at] = values[random.Next(values.Count)]; break;
                    default: values[at] = Wild(random, values[at], isFailing); break;
                }

                return value.CustomTypeName is { } name && random.Next(12) != 0 ? GesValue.GesRecord(name, keys.ToArray(), values.ToArray()) : GesValue.GesMap(keys.ToArray(), values.ToArray());
            }
        }

        if (isFailing && value.IsFailure && Wild(random, value.FailureDetails, true) is { IsFailureDetails: true } details) return GesValue.Failure("one", details);
        return random.Next(isFailing ? 36 : 26) switch
        {
            26 or 27 => GesValue.Failure("one", default),
            28 => GesValue.Failure("averylongtagname", default),
            29 => GesValue.Failure("other", default),
            30 or 31 => GesValue.Failure("one", GesValue.GesMap(["cell"], [GesValue.GesInteger(random.Next(-6, 7))])),
            32 => GesValue.Failure("two", GesValue.GesRecord("Why", ["cell", "deeper"], [GesValue.GesInteger(2), GesValue.Failure(random.Next(2) == 0 ? "one" : "two", default)])),
            33 => GesValue.GesList([GesValue.GesInteger(1), GesValue.Failure("one", default)]),
            34 => GesValue.GesMap(["a", "note"], [GesValue.Failure("one", default), GesValue.Failure("two", default)]),
            35 => GesValue.GesRecord("Why", ["cell", "note"], [GesValue.Failure("one", default), GesValue.Failure("two", default)]),
            0 => default,
            1 => GesValue.GesBoolean(true),
            2 => GesValue.GesInteger(random.Next(-9, 10), value.Unit),
            3 => GesValue.GesFloat(random.Next(-40, 41) / 8d, value.Unit),
            4 => GesValue.GesPercentage(random.Next(-4, 13) / 8d),
            5 => GesValue.GesInteger(random.Next(2) == 0 ? long.MaxValue : long.MinValue),
            6 => GesValue.GesFloat(double.PositiveInfinity, value.Unit),
            7 => GesValue.GesText("text"),
            8 => GesValue.GesText("äöüß€"),
            9 => GesValue.GesTag("averylongtagname"),
            10 => GesValue.GesTag("one"),
            11 => GesValue.GesList([]),
            12 => GesValue.GesList([GesValue.GesInteger(1), GesValue.GesInteger(2)]),
            13 => GesValue.GesMap([], []),
            14 => GesValue.GesMap(["a"], [GesValue.GesInteger(3)]),
            15 => GesValue.GesMap(["a", "b"], [GesValue.GesBoolean(true), GesValue.GesBoolean(false)]),
            16 => GesValue.GesHandle(GesHandle.Create("Plan0", GesValue.GesInteger(random.Next(11)))),
            17 => GesValue.GesDice([3, 2]),
            18 => GesValue.Temporal(GesBytecodeTypeKind.Date, 20_500 + random.Next(-400, 401)),
            19 => GesValue.Temporal(GesBytecodeTypeKind.Instant, 5),
            20 => GesValue.DurationValue(1, 2, 3),
            21 => GesValue.GesRecord("Leaf", ["a"], [GesValue.GesInteger(4)]),
            22 => GesValue.GesRecord("Twin", [], []),
            23 => GesValue.GesFloat(double.NaN, value.Unit),
            24 => GesValue.GesPercentage(double.NaN),
            _ => GesValue.GesPoint(1, 0.5, 0, GesQuantityUnit.UnitMeter),
        };
    }

    // Whether a record reaches a field whose document check depends on another field.
    private static bool Dependent(GesResolvedDeclaration declaration, HashSet<GesResolvedDeclaration> seen)
        => seen.Add(declaration) && declaration.Fields.Any(field => field.Alternatives.Any(alternative => Dependent(alternative, seen)));

    private static bool Dependent(GesResolvedType type, HashSet<GesResolvedDeclaration> seen)
        => type.Anchor != GesSchemaAnchorKind.None || type.Kind == GesSchemaTypeKind.Dependent
        || (type.Element ?? []).Any(element => Dependent(element, seen)) || (type.Reference is { } reference && Dependent(reference, seen));

    // The check through text that the direct check replaces: the Record printed as a document, read back, checked against its
    // schema and normalized, or null when any step fails.
    private static GesValue? RoundTrip(GesHandleType type, GesValue record)
    {
        var declaration = type.Resolved.State!;
        if (record.ObjectValue is not GesCustomObject || record.CustomTypeName != declaration.Name) return null;
        try
        {
            var text = new GesDocument(ShapeDocuments(declaration, record, type.Declarations)).Print();
            var syntax = GesDocumentReader.Read(text);
            var value = GesDocumentReading.Read(syntax, out _);
            if (GesSchemaDocumentCheck.Failing(syntax.Lines, syntax.Root!, declaration, null, out var chosen) is not null) return null;
            return GesSchemaValues.NormalizeState(declaration, GesSchemaValues.DocumentShapes(declaration, value, chosen), type.Declarations, chosen);
        }
        catch (Exception exception) when (exception is ArgumentException or GesDocumentException or GesWireException)
        {
            return null;
        }
    }

    // States compare as the documents they print, which tells what a difference is.
    private static bool Agrees(GesHandleType type, GesValue? expected, GesValue? actual)
        => expected is null ? actual is null : actual is not null && Printed(type, expected.Value) == Printed(type, actual.Value);

    private static string Printed(GesHandleType type, GesValue state)
        => new GesDocument(ShapeDocuments(type.Resolved.State!, state, type.Declarations)).Print();

    private static string Text(GesValue? value) => value is null ? "(fails)" : value.Value.ToString();

    // A Record of the schema whose fields mostly fit it.
    private static GesValue Record(Random random, GesResolvedDeclaration declaration, int depth)
    {
        var keys = new List<string>();
        var values = new List<GesValue>();
        foreach (var field in declaration.Fields)
        {
            // A field with a default, an optional one or one that takes Nothing may be left out.
            if (!GesSchemaRules.Required(field) && random.Next(3) == 0) continue;
            keys.Add(field.Name);
            values.Add(Value(random, field.Alternatives[random.Next(field.Alternatives.Length)], depth + 1));
        }

        return GesValue.GesRecord(declaration.Name, keys.ToArray(), values.ToArray());
    }

    private static GesValue Value(Random random, GesResolvedType type, int depth)
    {
        switch (type.Kind)
        {
            case GesSchemaTypeKind.Boolean: return GesValue.GesBoolean(random.Next(2) == 0);
            case GesSchemaTypeKind.Number:
            case GesSchemaTypeKind.Quantity:
            {
                var number = Number(random, type.Constraints);
                if (type.Constraints.Integer || random.Next(4) == 0)
                    return GesValue.GesInteger((long)Math.Round(number), type.Unit);
                return GesValue.GesFloat(number, type.Unit);
            }
            case GesSchemaTypeKind.Percentage: return GesValue.GesPercentage(Number(random, type.Constraints));
            case GesSchemaTypeKind.Point: return GesValue.GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), Axis(random, type, "z"), type.Unit);
            case GesSchemaTypeKind.Vector: return GesValue.GesVector(Axis(random, type, "x"), Axis(random, type, "y"), Axis(random, type, "z"), type.Unit);
            case GesSchemaTypeKind.Box:
            {
                var lower = new GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), Axis(random, type, "z"));
                var upper = new GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), Axis(random, type, "z"));
                return random.Next(3) == 0
                    ? GesValue.GesMap(["lower", "upper"], [lower.ToValue(type.Unit), upper.ToValue(type.Unit)])
                    : new GesBox(lower, upper).ToValue(type.Unit);
            }
            case GesSchemaTypeKind.Disc:
            {
                var center = new GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), 0);
                var radius = Math.Abs(Axis(random, type, "radius"));
                return random.Next(3) == 0
                    ? GesValue.GesMap(["center", "radius"], [center.ToValue(type.Unit), GesValue.GesFloat(radius, type.Unit)])
                    : new GesDisc(center, radius).ToValue(type.Unit);
            }
            case GesSchemaTypeKind.Poly:
            {
                var count = random.Next(3, (int)Math.Min(type.Max ?? 6, 6) + 1);
                var points = Enumerable.Range(0, count).Select(_ => new GesPoint(Axis(random, type, "x"), Axis(random, type, "y"), 0)).ToArray();
                return random.Next(3) == 0 ? GesValue.GesList(points.Select(point => point.ToValue(type.Unit)).ToArray()) : new GesPoly(points).ToValue(type.Unit);
            }
            case GesSchemaTypeKind.Tag:
                return GesValue.GesTag(type.Tags is { Length: > 0 } tags ? tags[random.Next(tags.Length)] : "alpha");
            case GesSchemaTypeKind.Text: return GesValue.GesText(new string('t', random.Next((int)Math.Min(type.Max ?? 8, 8) + 1)));
            case GesSchemaTypeKind.Bytes: return GesValue.GesBytes(new byte[random.Next((int)Math.Min(type.Max ?? 4, 4) + 1)]);
            case GesSchemaTypeKind.List:
            {
                var element = type.Element;
                var count = type.Exact ? (int)type.Max!.Value : random.Next((int)Math.Min(type.Max ?? 3, 3) + 1);
                if (element is null || depth > 4) return GesValue.GesList([]);
                return GesValue.GesList(Enumerable.Range(0, count).Select(_ => Value(random, element[random.Next(element.Length)], depth + 1)).ToArray());
            }
            case GesSchemaTypeKind.Reference when type.Reference is { } reference:
            {
                if (depth > 4 || reference.Kind != GesSchemaKind.Schema || reference.Abstract) return default;
                var record = Record(random, reference, depth);
                return random.Next(4) == 0 ? GesValue.GesMap(record.AsMap()!) : record;
            }
            case GesSchemaTypeKind.Handle: return GesValue.GesHandle(Handle(random, type.Handle!, type.Versioned));
            case GesSchemaTypeKind.Map when type.Handle is { } key && type.Element is { } values:
            {
                var count = random.Next((int)Math.Min(type.Max ?? 3, 3) + 1);
                var entries = new Dictionary<GesHandle, GesValue>();
                for (var index = 0; index < count; index++) entries[Handle(random, key, false)] = Value(random, values[random.Next(values.Length)], depth + 1);
                return GesValue.GesMapOfKeys(entries.Keys.Select(GesValue.GesHandle).ToArray(), entries.Values.ToArray());
            }
            case GesSchemaTypeKind.Map: return GesValue.GesMap(["a"], [GesValue.GesInteger(1)]);
            case GesSchemaTypeKind.Flags:
            {
                var members = type.Tags!.Where(_ => random.Next(2) == 0).ToArray();
                return GesValue.GesMap(members, members.Select(_ => GesValue.GesBoolean(random.Next(2) == 0)).ToArray());
            }
            case GesSchemaTypeKind.Dice: return GesValue.GesDice([1 + random.Next(6), 1 + random.Next(6)]);
            case GesSchemaTypeKind.Failure:
            {
                var details = type.Details is not { } named || random.Next(2) == 0 ? default : Value(random, named[0], depth + 1);
                return GesValue.Failure(type.Tags is { Length: > 0 } reasons ? reasons[random.Next(reasons.Length)] : "alpha", details);
            }
            default: return default;
        }
    }

    private static GesHandle Handle(Random random, GesResolvedHandle type, bool versioned)
    {
        GesValue Key(GesResolvedType key) => key.Kind == GesSchemaTypeKind.Text ? GesValue.GesText("k" + random.Next(4)) : GesValue.GesInteger((long)Math.Round(Number(random, key.Constraints)));
        var root = type.Root ?? type;
        var version = !versioned ? default
            : root.VersionOwner.Revision is not null ? GesValue.GesInteger(random.Next(1, 9))
            : GesValue.GesBytes(new byte[root.VersionOwner.VersionKind == GesHandleVersionKind.Sha1 ? 20 : 32]);
        if (type.Root is null) return version.IsNothing ? GesHandle.Create(type.Name, Key(type.Id)) : GesHandle.Create(type.Name, Key(type.Id), version);
        var rootHandle = version.IsNothing || type.IsKeyed ? GesHandle.Create(type.Root.Name, Key(type.Root.Id)) : GesHandle.Create(type.Root.Name, Key(type.Root.Id), version);
        var part = type.HasPart ? Key(type.Id) : default;
        return type.IsKeyed
            ? GesHandle.CreateKeyed(type.Name, rootHandle, part, version)
            : GesHandle.CreateAttached(type.Name, rootHandle, part);
    }

    private static double Number(Random random, GesResolvedConstraints constraints)
    {
        var lower = constraints.Lower is { IsParameter: false } low ? double.Parse(low.Value.Canonical, System.Globalization.CultureInfo.InvariantCulture) : -50;
        var upper = constraints.Upper is { IsParameter: false } high ? double.Parse(high.Value.Canonical, System.Globalization.CultureInfo.InvariantCulture) : 50;
        if (upper - lower > 1e6) upper = lower + 1e6;
        var number = lower + random.NextDouble() * (upper - lower);
        return constraints.Integer ? Math.Round(number) : number;
    }

    private static double Axis(Random random, GesResolvedType type, string axis)
    {
        if (type.Axes is not { } axes) return axis == "z" ? 0 : random.Next(-5, 6);
        var declared = Array.Find(axes, candidate => candidate.Axis == axis);
        return declared is null ? 0 : Number(random, declared.Constraints);
    }

    // One change to a Record in most samples: a field dropped, retyped, set to Nothing, a Nothing-valued number or out of
    // range, an unknown field added, or the Record renamed or turned into a Map.
    private static GesValue Mutate(Random random, GesValue record, GesResolvedDeclaration declaration)
    {
        var map = record.AsMap()!;
        var keys = Enumerable.Range(0, map.Length).Select(map.KeyAt).ToList();
        var values = Enumerable.Range(0, map.Length).Select(map.ValueAt).ToList();
        var choice = random.Next(12);
        var at = keys.Count == 0 ? -1 : random.Next(keys.Count);
        switch (choice)
        {
            case 0 when at >= 0:
                keys.RemoveAt(at);
                values.RemoveAt(at);
                break;
            case 1 when at >= 0: values[at] = GesValue.GesText("wrong"); break;
            case 2 when at >= 0: values[at] = default; break;
            case 3 when at >= 0: values[at] = GesValue.GesFloat(double.NaN, values[at].ValueUnit); break;
            case 4 when at >= 0: values[at] = GesValue.GesInteger(1_000_000_000, values[at].ValueUnit); break;
            case 5:
                keys.Add("unknownField");
                values.Add(GesValue.GesInteger(1));
                break;
            case 6: return GesValue.GesRecord(declaration.Name + "Other", keys.ToArray(), values.ToArray());
            case 7: return GesValue.GesMap(keys.ToArray(), values.ToArray());
            case 8 when at >= 0: values[at] = Nested(random, values[at]); break;
        }

        return GesValue.GesRecord(declaration.Name, keys.ToArray(), values.ToArray());
    }

    // A change inside a nested Record or List: its first field or element dropped or set to Nothing.
    private static GesValue Nested(Random random, GesValue value)
    {
        if (value.ValueKind == GesBytecodeTypeKind.List && value.AsList().Length > 0)
        {
            var slice = value.AsList();
            var items = new GesValue[slice.Length];
            for (var index = 0; index < items.Length; index++) items[index] = slice[index];
            items[random.Next(items.Length)] = random.Next(2) == 0 ? default : GesValue.GesText("x");
            return GesValue.GesList(items);
        }

        if (value.AsMap() is { Length: > 0 } map && value.ExternalValue is null)
        {
            var keys = Enumerable.Range(0, map.Length).Select(map.KeyAt).ToArray();
            var values = Enumerable.Range(0, map.Length).Select(map.ValueAt).ToArray();
            values[random.Next(values.Length)] = random.Next(2) == 0 ? default : GesValue.GesFloat(double.NaN);
            return value.CustomTypeName is { } name ? GesValue.GesRecord(name, keys, values) : GesValue.GesMap(keys, values);
        }

        return value;
    }

    // The Box, Poly and Disc values of a Record where its schema declares that shape, written as the document forms DocumentShapes
    // reads back, so that a state prints as a document, as the host printed state answers before it checked them directly;
    // a shape where the schema declares none stays external, which a document cannot print. A map with a key that is no Text
    // stays as it is: it holds no fields, and its keys keep their kind for the check that rejects it.
    private static GesValue ShapeDocuments(GesResolvedDeclaration schema, GesValue value, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        if (value.ExternalValue is not null || value.AsMap() is not { } map) return value;
        for (var index = 0; index < map.Length; index++)
        {
            if (map.KeyValueAt(index).ValueKind != GesBytecodeTypeKind.Text) return value;
        }

        var keys = new string[map.Length];
        var values = new GesValue[map.Length];
        for (var index = 0; index < map.Length; index++)
        {
            keys[index] = map.KeyAt(index);
            var entry = map.ValueAt(index);
            var field = Array.Find(schema.Fields, candidate => candidate.Name == keys[index]);
            values[index] = field is null ? entry : ShapeDocument(field.Alternatives, entry, declarations);
        }

        return value.CustomTypeName is { } name ? GesValue.GesRecord(name, keys, values) : GesValue.GesMap(keys, values);
    }

    private static bool Knows(GesResolvedDeclaration schema, GesValueMap map)
    {
        for (var index = 0; index < map.Length; index++)
        {
            if (map.KeyValueAt(index).ValueKind != GesBytecodeTypeKind.Text || !Array.Exists(schema.Fields, field => field.Name == map.KeyAt(index))) return false;
        }

        return true;
    }

    private static GesValue ShapeDocument(GesResolvedType[] alternatives, GesValue value, IReadOnlyDictionary<string, GesResolvedDeclaration> declarations)
    {
        if (value.ExternalValue is { } external)
        {
            foreach (var type in alternatives)
            {
                switch (external)
                {
                    case GesGeometryLibrary.BoxValue box when type.Kind == GesSchemaTypeKind.Box:
                        return GesValue.GesMap(["lower", "upper"], [box.Box.Min.ToValue(box.Unit), box.Box.Max.ToValue(box.Unit)]);
                    case GesGeometryLibrary.PolyValue poly when type.Kind == GesSchemaTypeKind.Poly:
                        var points = new GesValue[poly.Poly.Points.Count];
                        for (var index = 0; index < points.Length; index++) points[index] = poly.Poly.Points[index].ToValue(poly.Unit);
                        return GesValue.GesList(points);
                    case GesGeometryLibrary.DiscValue disc when type.Kind == GesSchemaTypeKind.Disc:
                        return GesValue.GesMap(["center", "radius"], [disc.Disc.Center.ToValue(disc.Unit), GesValue.GesFloat(disc.Disc.Radius, disc.Unit)]);
                }
            }

            return value;
        }

        foreach (var type in alternatives)
        {
            switch (type.Kind)
            {
                case GesSchemaTypeKind.Reference when type.Reference is { } reference && value.AsMap() is not null:
                {
                    var declaration = reference;
                    // A Map names no schema, so its shapes are those of the first alternative that knows all its fields.
                    if (value.CustomTypeName is null)
                        declaration = Array.Find(alternatives, other => other.Reference is { } schema && Knows(schema, value.AsMap()!))?.Reference ?? reference;
                    if (value.CustomTypeName is { } name && name != reference.Name && declarations.TryGetValue(name, out var named)) declaration = named;
                    return ShapeDocuments(declaration, value, declarations);
                }
                case GesSchemaTypeKind.List when type.Element is { } element && value.ValueKind == GesBytecodeTypeKind.List:
                {
                    var items = value.AsList();
                    var shaped = new GesValue[items.Length];
                    for (var index = 0; index < shaped.Length; index++) shaped[index] = ShapeDocument(element, items[index], declarations);
                    return GesValue.GesList(shaped);
                }
                case GesSchemaTypeKind.Map when type.Element is { } element && value.AsMap() is { } entries && value.CustomTypeName is null:
                {
                    var keys = new GesValue[entries.Length];
                    var shaped = new GesValue[entries.Length];
                    for (var index = 0; index < keys.Length; index++)
                    {
                        keys[index] = entries.KeyValueAt(index);
                        shaped[index] = ShapeDocument(element, entries.ValueAt(index), declarations);
                    }

                    return GesValue.GesMapOfKeys(keys, shaped);
                }
            }
        }

        return value;
    }
}
