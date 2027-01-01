// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using GameEventScript.Api;
using GameEventScript.Compiler;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Compiler;

// What an instruction remembers of its last read by name (GesValueMap.IndexOfKey) and the words of a map literal's keys
// (GesMapKeys), which must never show: every read finds what a plain search finds, whatever was read before, on whichever
// thread. Portable behavior belongs to the conformance suite runtime/named-reads.md. Mirrors the Swift tests (NamedReadTests).
[TestClass]
public sealed class GesNamedReadTests
{
    // Names that share their first ten characters, that no tag can have, and one that names a meta member.
    private static readonly string[] Names = ["a", "aa", "b", "contactabc", "contactabcd", "contactabce", "speed", "zz", "Upper", "ä", "", "@id"];

    private const string Reads = """
        module reads
        on Read(rows, keys) {
          emit Out(
            speed: rows[:select row => row.speed],
            long: rows[:select row => row["contactabcd"]],
            meta: rows[:select row => row["@id"]],
            each: rows[:select row => keys[:select key => row[key]]]
          )
        }
        """;

    [TestMethod]
    public void EveryPlaceFindsWhatAPlainSearchFinds()
    {
        var random = new Random(4211);
        var places = new ushort[Names.Length];
        ushort shared = 0;
        for (var round = 0; round < 20000; round++)
        {
            var map = RandomMap(random);
            for (var read = 0; read < 3; read++)
            {
                var index = random.Next(Names.Length);
                // A Text of its own half of the time, so that not only the same object is found.
                var name = random.Next(2) == 0 ? Names[index] : new string(Names[index].AsSpan());
                var expected = Array.IndexOf(Keys(map), name);
                Assert.AreEqual(expected, map.IndexOfKey(name, ref shared), name);
                var key = name.Length > 0 && char.IsAsciiLetterLower(name[0]) && random.Next(2) == 0 ? GesValue.GesTag(name) : GesValue.GesText(name);
                Assert.AreEqual(expected, map.IndexOfKey(in key, ref shared), name);
                Assert.AreEqual(expected >= 0, map.ContainsKey(in key), name);
                Assert.AreEqual(name == "@id" ? -1 : expected, map.IndexOfConstantKey(name, in key, ref places[index]), name);
            }
        }
    }

    // The place has no room for every position of a very large Map; a key beyond it is found by searching.
    [TestMethod]
    public void AVeryLargeMapIsSearched()
    {
        var keys = Enumerable.Range(0, 70000).Select(index => "k" + index.ToString("D6")).ToArray();
        var map = GesValue.GesMap(keys, keys.Select((_, index) => GesValue.GesInteger(index)).ToArray()).AsMap()!;
        ushort place = 0;
        foreach (var index in new[] { 0, 0, 0, 32765, 32765, 32766, 32766, 32767, 32767, 32768, 32768, 65535, 65535, 65536, 65536, 69999, 1, 1 })
            Assert.AreEqual(index, map.IndexOfKey(keys[index], ref place));
    }

    // A handle key stands behind the Text keys with its text form, which is no Text key.
    [TestMethod]
    public void AHandleKeyIsNoTextKey()
    {
        const string text = "@Unit:3";
        var texts = GesValue.GesMap((text, GesValue.GesInteger(1))).AsMap()!;
        var handles = GesValueMap.FromKeyValues([GesValue.GesHandle(GesHandle.Parse(text))], [GesValue.GesInteger(2)])!;
        ushort place = 0;
        for (var round = 0; round < 3; round++)
        {
            Assert.AreEqual(0, texts.IndexOfKey(text, ref place));
            Assert.AreEqual(0, texts.IndexOfKey(text, ref place));
            Assert.AreEqual(-1, handles.IndexOfKey(text, ref place));
            Assert.AreEqual(-1, handles.IndexOfConstantKey(text, GesValue.GesText(text), ref place));
        }
    }

    // Random Maps and Records read by one handler, in a host that is reset and gets the same Program again.
    [TestMethod]
    public void AHandlerReadsRandomRows()
    {
        var random = new Random(4212);
        var program = new GesProgramBuilder().AddScript(Reads).Compile();
        var (host, results) = Started(program);
        for (var round = 0; round < 600; round++)
        {
            if (round == 200) host.Reset();
            if (round == 200) Assert.AreEqual(GesStartState.Ready, host.Start().State);
            if (round == 400) Assert.IsTrue(host.Load(program).Detach() && host.Receive(Message([], [])));
            Check(host, results, random);
        }
    }

    // Hosts on several threads run one Program; what an instruction remembers belongs to each host.
    [TestMethod]
    public void HostsOnSeveralThreadsShareAProgram()
    {
        var program = new GesProgramBuilder().AddScript(Reads).Compile();
        Parallel.For(0, 4, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            var (host, results) = Started(program);
            var random = new Random(seed);
            for (var round = 0; round < 300; round++) Check(host, results, random);
        });
    }

    [TestMethod]
    public void AReadMapIsNotKept()
    {
        var (host, results) = Started(new GesProgramBuilder().AddScript(Reads).Compile());
        var map = ReadOnce(host, results);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.IsFalse(map.IsAlive);
        GC.KeepAlive(host);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ReadOnce(GameEventScriptHost host, OutHandler results)
    {
        var row = GesValue.GesMap(("speed", GesValue.GesInteger(3)));
        Assert.IsTrue(host.Receive(Message([row, row, row], [GesValue.GesText("speed")])));
        host.RunToCompletion();
        Assert.AreEqual("[3, 3, 3]", results.Last![0].ToString());
        results.Last = null;
        return new WeakReference(row.AsMap()!);
    }

    private static void Check(GameEventScriptHost host, OutHandler results, Random random)
    {
        var rows = new GesValueMap[random.Next(1, 8)];
        for (var index = 0; index < rows.Length; index++) rows[index] = RandomMap(random);
        var keys = Enumerable.Range(0, random.Next(1, 6)).Select(_ => Names[random.Next(Names.Length)]).ToArray();
        var values = rows.Select(row => random.Next(2) == 0 ? GesValue.GesMap(row) : GesValue.GesRecord("Row", Keys(row), row.ValueList)).ToArray();
        Assert.IsTrue(host.Receive(Message(values, keys.Select(key => key.Length > 0 && char.IsAsciiLetterLower(key[0]) && random.Next(2) == 0 ? GesValue.GesTag(key) : GesValue.GesText(key)).ToArray())));
        host.RunToCompletion();

        Assert.AreEqual(List(rows.Select(row => Read(row, "speed"))), results.Last![0]);
        Assert.AreEqual(List(rows.Select(row => Read(row, "contactabcd"))), results.Last[1]);
        Assert.AreEqual(List(rows.Select(_ => GesValue.GesNothing())), results.Last[2]);
        Assert.AreEqual(List(rows.Select(row => List(keys.Select(key => Read(row, key))))), results.Last[3]);
    }

    private static GesValue List(IEnumerable<GesValue> values) => GesValue.GesList(values.ToArray());

    private static GesValue Read(GesValueMap row, string key)
    {
        var index = key == "@id" ? -1 : Array.IndexOf(Keys(row), key);
        return index < 0 ? GesValue.GesNothing() : row.ValueList[index];
    }

    private static string[] Keys(GesValueMap map) => map.Select(entry => entry.Key).ToArray();

    // A Map of some of the names, whose keys have words half of the time when all of them are short.
    private static GesValueMap RandomMap(Random random)
    {
        var allowed = random.Next(2) == 0 ? Names : Names.Where(name => name.Length is > 0 and <= 10 && char.IsAsciiLetter(name[0])).ToArray();
        var keys = allowed.Where(_ => random.Next(2) == 0).ToArray();
        var map = GesValue.GesMap(keys, keys.Select(_ => GesValue.GesInteger(random.Next(1000))).ToArray()).AsMap()!;
        return random.Next(2) == 0 ? map : new GesValueMap(Keys(map), map.ValueList, GesMapKeys.Create(Keys(map)));
    }

    private static GameEventScriptMessage Message(GesValue[] rows, GesValue[] keys)
        => GameEventScriptMessage.Create("Read", [new GesMessageArgument("rows", GesValue.GesList(rows)), new GesMessageArgument("keys", GesValue.GesList(keys))]);

    private static (GameEventScriptHost Host, OutHandler Results) Started(GameEventScriptProgram program)
    {
        var host = GameEventScriptHost.CreateBuilder().Build();
        host.Load(program);
        var results = new OutHandler();
        host.SubscribeMessageName("Out", results);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return (host, results);
    }

    private sealed class OutHandler : IGesNativeMessageHandler
    {
        internal GesValue[]? Last { get; set; }

        public void Handle(GameEventScriptMessage message, GesContext context) => Last = message.Arguments.Select(argument => argument.Value).ToArray();
    }
}
