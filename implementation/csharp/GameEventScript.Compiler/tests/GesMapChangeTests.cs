// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using GameEventScript.Api;
using GameEventScript.Compiler;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Compiler;

// Changed Maps share what they can of the Maps they come from (GesValueMap.Merged and Selecting), which must never show: every
// change gives what a plain construction gives, and no Map changes. Portable behavior belongs to the conformance suite
// runtime/map-changes.md. Mirrors the Swift tests (MapChangeTests).
[TestClass]
public sealed class GesMapChangeTests
{
    private const string Changes = """
        module changes
        on Change(a, b, keys, key) {
          emit Out(union: a | b, keysAdded: a | keys, common: a & b, listed: a & keys, rest: a - b, unlisted: a - keys, single: a - key)
        }
        """;

    [TestMethod]
    public void EveryChangeGivesWhatAPlainConstructionGives()
    {
        var random = new Random(5511);
        var host = GameEventScriptHost.CreateBuilder().Build();
        host.Load(new GesProgramBuilder().AddScript(Changes).Compile());
        var results = new OutHandler();
        host.SubscribeMessageName("Out", results);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        for (var round = 0; round < 6000; round++)
        {
            // Mostly small Maps, and some with more keys than a change keeps places for on the stack.
            var names = Names(random, round % 20 == 0 ? 400 : 12);
            var a = RandomMap(random, names);
            var b = random.Next(4) == 0 ? a.WithValues(a.Select(_ => RandomValue(random)).ToArray()) : RandomMap(random, names);
            var keys = Enumerable.Range(0, random.Next(5)).Select(_ => names[random.Next(names.Length)]).ToArray();
            var key = names[random.Next(names.Length)];
            var (entriesA, entriesB) = (Entries(a), Entries(b));

            var list = GesValue.GesList(keys.Select(GesValue.GesText).ToArray());
            Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Change", [new("a", GesValue.GesMap(a)), new("b", GesValue.GesMap(b)), new("keys", list), new("key", GesValue.GesText(key))])));
            Assert.IsNull(host.RunToCompletion().Diagnostic);

            Check(entriesA.Where(entry => entriesB.All(other => other.Key != entry.Key)).Concat(entriesB), results.Last![0]);
            Check(entriesA.Concat(keys.Distinct().Where(name => entriesA.All(entry => entry.Key != name)).Select(name => KeyValuePair.Create(name, GesValue.GesBoolean(true)))), results.Last[1]);
            Check(entriesA.Where(entry => entriesB.Any(other => other.Key == entry.Key)), results.Last[2]);
            Check(entriesA.Where(entry => keys.Contains(entry.Key)), results.Last[3]);
            Check(entriesA.Where(entry => entriesB.All(other => other.Key != entry.Key)), results.Last[4]);
            Check(entriesA.Where(entry => !keys.Contains(entry.Key)), results.Last[5]);
            Check(entriesA.Where(entry => entry.Key != key), results.Last[6]);
            CollectionAssert.AreEqual(entriesA, Entries(a));
            CollectionAssert.AreEqual(entriesB, Entries(b));
        }
    }

    private const string HandleChanges = """
        module handlechanges
        on Change(a, b, keys, key) {
          emit Out(
            union: a | b, keysAdded: a | keys, common: a & b, listed: a & keys, rest: a - b, unlisted: a - keys, single: a - key, again: a[:entries][:map k, v by k => v],
            unionValues: [:union a, b][:select v => v], addedValues: [:union a, keys][:select v => v], commonValues: [:intersect a, b][:select v => v], listedValues: [:intersect a, keys][:select v => v],
            restValues: [:difference a, b][:select v => v], unlistedValues: [:difference a, keys][:select v => v], singleValues: [:difference a, key][:select v => v]
          )
        }
        """;

    // Maps of Text and handle keys against a plain list of entries that is searched one by one.
    [TestMethod]
    public void EveryChangeOfHandleKeysGivesWhatAPlainConstructionGives()
    {
        var random = new Random(5513);
        var host = GameEventScriptHost.CreateBuilder().Build();
        host.Load(new GesProgramBuilder().AddScript(HandleChanges).Compile());
        var results = new OutHandler();
        host.SubscribeMessageName("Out", results);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        for (var round = 0; round < 3000; round++)
        {
            var a = RandomEntries(random);
            var b = RandomEntries(random);
            var keys = Enumerable.Range(0, random.Next(5)).Select(_ => RandomKey(random)).ToArray();
            var key = RandomKey(random);
            var (mapA, mapB) = (Plain(a), Plain(b));
            Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Change", [new("a", mapA), new("b", mapB), new("keys", GesValue.GesList(keys)), new("key", key)])));
            Assert.IsNull(host.RunToCompletion().Diagnostic);

            Entry[][] expected =
            [
                [.. a.Where(entry => !Has(b, entry.Key)), .. b],
                [.. a, .. keys.Where(other => !Has(a, other)).Select(other => new Entry(other, GesValue.GesBoolean(true)))],
                [.. a.Where(entry => Has(b, entry.Key))],
                [.. a.Where(entry => keys.Contains(entry.Key))],
                [.. a.Where(entry => !Has(b, entry.Key))],
                [.. a.Where(entry => !keys.Contains(entry.Key))],
                [.. a.Where(entry => !entry.Key.Equals(key))],
                a,
            ];
            for (var index = 0; index < expected.Length; index++)
            {
                var plain = Plain(expected[index]);
                CheckKeys(plain, results.Last![index]);
                if (index < 7) Assert.AreEqual(GesValue.GesList(plain.AsMap()!.ValueList), results.Last[8 + index]);
            }

            CheckKeys(Plain(a), mapA);
            CheckKeys(Plain(b), mapB);
        }
    }

    // Maps with handle keys share the keys where no handle comes from the other side, and are the result where it has their entries.
    [TestMethod]
    public void AChangeOfHandleKeysSharesWhatStays()
    {
        var handle = GesValue.GesHandle(GesHandle.Parse("@Unit:3~1"));
        var map = GesValueMap.FromKeyValues([GesValue.GesText("a"), handle], [GesValue.GesInteger(1), GesValue.GesInteger(2)])!;
        Assert.IsTrue(map.MergedByKeys(new GesValueMap(["a"], [GesValue.GesInteger(3)])).SharesKeys(map));
        Assert.AreSame(map, map.MergedByKeys(GesValueMap.Empty));
        Assert.AreSame(map, GesValueMap.OfKeys([handle])!.MergedByKeys(map));
        Assert.AreSame(map, map.SelectingByKeys(new GesValueMap(["@Unit:3~1"], [handle]), keep: false));
        Assert.AreSame(map, map.SelectingByKeys(map, keep: true));
        Assert.AreSame(GesValueMap.Empty, map.SelectingByKeys(map, keep: false));
        Assert.IsNull(GesValueMap.OfKeys([handle, GesValue.GesInteger(1)]));
    }

    [TestMethod]
    public void OneChangedEntryGivesWhatAPlainConstructionGives()
    {
        var random = new Random(5512);
        for (var round = 0; round < 6000; round++)
        {
            var names = Names(random, 12);
            var map = RandomMap(random, names);
            var entries = Entries(map);
            var key = names[random.Next(names.Length)];
            var value = random.Next(4) == 0 ? GesValue.GesNothing() : RandomValue(random);
            var others = entries.Where(entry => entry.Key != key).ToArray();
            var set = others.Append(KeyValuePair.Create(key, value));
            Check(value.IsNothing ? others : set, GesValue.GesMap(map.With(key, in value)));
            Check(value.IsNothing && !map.ContainsKey(key) ? others : set, GesValue.GesMap(map.WithField(key, in value)));
            CollectionAssert.AreEqual(entries, Entries(map));
        }
    }

    [TestMethod]
    public void AChangeWithoutANewKeySharesTheKeys()
    {
        foreach (var count in new[] { 2, 16, 300 })
        {
            var map = NumberedMap(count, 1);
            ushort place = 0;
            var one = map.Merged(new GesValueMap(["k0001"], [GesValue.GesInteger(2)]), ref place, out var kept);
            Assert.IsTrue(kept && one.SharesKeys(map) && !ReferenceEquals(one, map));
            Assert.IsTrue(one.Merged(new GesValueMap(["k0000"], [GesValue.GesInteger(3)]), ref place, out _).SharesKeys(map));
            Assert.IsTrue(map.With("k0001", GesValue.GesInteger(2)).SharesKeys(map));
            Assert.IsTrue(map.WithField("k0001", GesValue.GesNothing()).SharesKeys(map));
            var several = new GesValueMap(Enumerable.Range(0, count - 1).Select(Key).ToArray(), Enumerable.Repeat(GesValue.GesInteger(4), count - 1).ToArray());
            Assert.IsTrue(map.Merged(several, ref place, out _).SharesKeys(map));

            // A Map that keeps its entries, or takes all of the other one, is that Map.
            Assert.AreSame(map, map.Merged(GesValueMap.Empty, ref place, out _));
            Assert.AreSame(map, GesValueMap.Empty.Merged(map, ref place, out _));
            Assert.AreSame(map, several.Merged(map, ref place, out _));
            Assert.AreSame(map, map.Without("other"));
            Assert.AreSame(map, map.Selecting(NumberedMap(count, 2), keep: true));
            Assert.AreSame(map, map.Selecting(["other"], keep: false));

            // A new key takes an array of its own.
            Assert.IsFalse(map.Merged(new GesValueMap(["other"], [GesValue.GesInteger(5)]), ref place, out _).SharesKeys(map));
            CollectionAssert.AreEqual(Entries(NumberedMap(count, 1)), Entries(map));
        }
    }

    // Maps of handle keys share them with those that hold other values.
    [TestMethod]
    public void OtherValuesKeepTheHandleKeys()
    {
        var handle = GesHandle.Parse("@Unit:3");
        var map = GesValueMap.FromKeyValues([GesValue.GesHandle(handle), GesValue.GesText("a")], [GesValue.GesInteger(1), GesValue.GesInteger(2)])!;
        var other = map.WithValues([GesValue.GesInteger(3), GesValue.GesInteger(4)]);
        Assert.IsTrue(other.SharesKeys(map));
        Assert.AreEqual(GesValue.GesInteger(4), other.Get(handle));
        Assert.AreEqual(GesValue.GesInteger(1), map.Get(handle));
        Assert.AreEqual(handle, other.HandleKey(1));
    }

    private static string Key(int index) => "k" + index.ToString("D4");

    private static GesValueMap NumberedMap(int count, int value)
        => new(Enumerable.Range(0, count).Select(Key).ToArray(), Enumerable.Repeat(GesValue.GesInteger(value), count).ToArray());

    // The value is the Map of the entries, and its depth and handle bit are those of a Map made of them.
    private static void Check(IEnumerable<KeyValuePair<string, GesValue>> expected, GesValue actual)
    {
        var entries = expected.OrderBy(entry => entry.Key, GesText.ScalarComparer).ToArray();
        CollectionAssert.AreEqual(entries, Entries(actual.AsMap()!));
        var plain = GesValue.GesMap(new GesValueMap(entries.Select(entry => entry.Key).ToArray(), entries.Select(entry => entry.Value).ToArray()));
        Assert.AreEqual(plain, actual);
        Assert.AreEqual(plain.GetHashCode(), actual.GetHashCode());
        Assert.AreEqual(plain.HasValue, actual.HasValue);
        Assert.AreEqual(plain.NestingDepth, actual.NestingDepth);
        Assert.AreEqual(plain.MayHoldHandle, actual.MayHoldHandle);
        foreach (var entry in entries) Assert.AreEqual(entry.Value, actual.AsMap()!.Get(entry.Key));
    }

    private static KeyValuePair<string, GesValue>[] Entries(GesValueMap map) => map.ToArray();

    private readonly record struct Entry(GesValue Key, GesValue Value);

    private static bool Has(Entry[] entries, GesValue key) => entries.Any(entry => entry.Key.Equals(key));

    private static GesValue Plain(Entry[] entries) => GesValue.GesMap(GesValueMap.FromKeyValues(entries.Select(entry => entry.Key).ToArray(), entries.Select(entry => entry.Value).ToArray())!);

    // Equal Maps whose handle keys have the same versions, which equality leaves out.
    private static void CheckKeys(GesValue plain, GesValue actual)
    {
        var (expected, map) = (plain.AsMap()!, actual.AsMap()!);
        CollectionAssert.AreEqual(Entries(expected), Entries(map));
        Assert.AreEqual(plain, actual);
        Assert.AreEqual(plain.GetHashCode(), actual.GetHashCode());
        Assert.AreEqual(plain.HasValue, actual.HasValue);
        Assert.AreEqual(plain.NestingDepth, actual.NestingDepth);
        Assert.AreEqual(plain.MayHoldHandle, actual.MayHoldHandle);
        for (var index = 0; index < expected.Length; index++)
        {
            Assert.AreEqual(expected.HandleKey(index)?.ToString(), map.HandleKey(index)?.ToString());
            Assert.AreEqual(expected.ValueAt(index), expected.HandleKey(index) is { } handle ? map.Get(handle) : map.Get(expected.KeyAt(index)));
        }
    }

    // A Text, among them those of handles, or a handle with or without a version.
    private static GesValue RandomKey(Random random)
    {
        var text = (random.Next(2) == 0 ? "@Unit:" : "@Drone:") + random.Next(1, 5);
        return random.Next(5) switch
        {
            0 => GesValue.GesText("k" + random.Next(4)),
            1 => GesValue.GesText(text),
            2 => GesValue.GesHandle(GesHandle.Parse(text)),
            _ => GesValue.GesHandle(GesHandle.Parse(text + "~" + random.Next(1, 4))),
        };
    }

    // Entries of distinct keys; every third time of Texts only.
    private static Entry[] RandomEntries(Random random)
    {
        var textOnly = random.Next(3) == 0;
        var entries = new List<Entry>();
        for (var count = random.Next(10); count > 0; count--)
        {
            var key = RandomKey(random);
            if (!Has(entries.ToArray(), key) && !(textOnly && key.Handle is not null)) entries.Add(new Entry(key, RandomValue(random)));
        }

        return entries.ToArray();
    }

    // Names that are packed as Tags, share a beginning, are longer than a packed name or are no name at all.
    private static string[] Names(Random random, int count)
        => Enumerable.Range(0, count).Select(index => (random.Next(5) switch { 0 => "a", 1 => "contactabc", 2 => "sensorcontacts", 3 => "ä ", _ => "k" }) + index).ToArray();

    private static GesValueMap RandomMap(Random random, string[] names)
    {
        var share = random.Next(1, 11);
        var packed = random.Next(2) == 0;
        var keys = names.Where(name => random.Next(10) < share && (!packed || GesNameWord.Pack(name) != GesNameWord.None)).OrderBy(name => name, GesText.ScalarComparer).ToArray();
        return new GesValueMap(keys, keys.Select(_ => RandomValue(random)).ToArray(), packed ? GesMapKeys.Create(keys) : null);
    }

    private static GesValue RandomValue(Random random) => random.Next(12) switch
    {
        0 => GesValue.GesNothing(),
        1 => GesValue.GesText("text" + random.Next(100)),
        2 => GesValue.GesList([GesValue.GesInteger(random.Next(100))]),
        3 => GesValue.GesList([GesValue.GesList([GesValue.GesInteger(random.Next(100))])]),
        4 => GesValue.GesHandle(GesHandle.Parse("@Unit:" + random.Next(1, 100))),
        5 => GesValue.GesList([GesValue.GesHandle(GesHandle.Parse("@Unit:" + random.Next(1, 100)))]),
        _ => GesValue.GesInteger(random.Next(1000)),
    };

    private sealed class OutHandler : IGesNativeMessageHandler
    {
        internal GesValue[]? Last { get; private set; }

        public void Handle(GameEventScriptMessage message, GesContext context) => Last = message.Arguments.Select(argument => argument.Value).ToArray();
    }
}
