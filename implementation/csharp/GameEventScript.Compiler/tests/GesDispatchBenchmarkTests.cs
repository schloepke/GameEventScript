// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GameEventScript.Api;
using GameEventScript.Compiler;
using GameEventScript.Runtime.Values;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Compiler;

// Receiving one message with three arguments and four tags and running its handler, whose body reads one argument: in a host
// of 30 handlers of different message names, and of 30 handlers of one name of which the tag filter of one matches, each with
// short and long tags; and one message for 30 handlers without filters. The same messages are asked for with Wants, and made
// from texts and from checked tags. Dispatch allocates nothing; the times, the best of several samples, are printed, not
// asserted. Mirrors the Swift tests (DispatchBenchmarkTests).
[TestClass]
[DoNotParallelize]
public sealed class GesDispatchBenchmarkTests
{
    private static readonly string[] ShortTags = ["radar", "contact", "enemy", "tracked"];
    private static readonly string[] LongTags = ["sensorradarcontact", "detectedenemyvehicle", "relationenemyfaction", "contactstatetracked"];
    private const string Body = "if range < 0 { emit Out(value: 0) }";

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void ReceiveAndRun()
    {
        // A pass that is not printed, and a pause for the background compilation, so that the first rows measure optimized code.
        MeasureAll(false);
        Thread.Sleep(300);
        MeasureAll(true);
    }

    // Reading by name in a handler: a constant name of one Map and of Maps that hold it at different places in turn, and the
    // keys of a List as Texts and as Tags. A read allocates nothing, so wide Maps cost the bytes of narrow ones.
    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void ReadByName()
    {
        MeasureReads(false);
        Thread.Sleep(300);
        MeasureReads(true);
    }

    private static void MeasureReads(bool print)
    {
        foreach (var (row, read) in new[]
                 {
                     ("constant name", ":Range(1, 992)[:sum index => map.speed]"),
                     ("constant name, two layouts in turn", ":Range(1, 62)[:sum index => maps[:sum each => each.speed]]"),
                     ("Texts in turn", ":Range(1, 124)[:sum index => texts[:sum key => map[key]]]"),
                     ("Tags in turn", ":Range(1, 124)[:sum index => tags[:sum key => map[key]]]"),
                 })
        {
            var narrow = MeasureRead(row, read, 4, print);
            Assert.AreEqual(narrow, MeasureRead(row, read, 64, print), row);
        }
    }

    private static long MeasureRead(string row, string read, int width, bool print)
    {
        var keys = Enumerable.Range(0, width - 1).Select(index => $"k{index}").Append("speed").ToArray();
        var literal = "[" + string.Join(", ", keys.Select(key => key + ": 1")) + "]";
        var other = "[" + string.Join(", ", keys.Select(key => (key == "speed" ? key : "z" + key) + ": 1")) + "]";
        var asked = Enumerable.Range(0, 8).Select(index => keys[index * width / 8]).ToArray();
        var host = GameEventScriptHost.CreateBuilder().WithRuntimeLimits(new GesRuntimeLimits { MaxExecutionSteps = 0, MaxLoopIterations = 0 }).Build();
        host.Load(new GesProgramBuilder().AddScript($$"""
            module bench
            on Make {
              let map be {{literal}}
              let other be {{other}}
              emit Made(map: map, maps: [map, other, map, other, map, other, map, other, map, other, map, other, map, other, map, other])
            }
            on Go(texts, tags, map, maps) { if {{read}} < 0 { emit Out(value: 0) } }
            """).Compile());
        // The Maps of the literals are made once, outside the measured handler.
        var made = new MadeHandler();
        host.SubscribeMessageName("Made", made);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Make")));
        host.RunToCompletion();
        var message = GameEventScriptMessage.Create("Go", [
            new GesMessageArgument("texts", GesValue.GesList(asked.Select(GesValue.GesText).ToArray())),
            new GesMessageArgument("tags", GesValue.GesList(asked.Select(GesValue.GesTag).ToArray())),
            .. made.Arguments,
        ]);

        void Run()
        {
            if (!host.Receive(message) || host.RunToCompletion().ProcessedMessages != 1) Assert.Fail(row);
        }

        for (var warmup = 0; warmup < 200; warmup++) Run();
        var best = long.MaxValue;
        for (var sample = 0; sample < 100; sample++)
        {
            var start = Stopwatch.GetTimestamp();
            Run();
            best = Math.Min(best, Stopwatch.GetTimestamp() - start);
        }

        if (print) Console.WriteLine($"{width} keys, {row}: {best * 1e9 / Stopwatch.Frequency / 992:0.0} ns per read with its loop");
        return AllocationMeasurement.MeasureBytes(Run);
    }

    private sealed class MadeHandler : IGesNativeMessageHandler
    {
        internal GesMessageArgument[] Arguments { get; private set; } = [];

        public void Handle(GameEventScriptMessage message, GesContext context) => Arguments = message.Arguments.ToArray();
    }

    private static void MeasureAll(bool print)
    {
        foreach (var (kind, tags) in new[] { ("short tags", ShortTags), ("long tags", LongTags) })
        {
            Measure($"30 names, {kind}", Enumerable.Range(0, 30).Select(index => $"on Sensed{index}(part, contact, range) matching #{tags[3]} without #silent {{ {Body} }}"), tags, print);
            Measure($"30 filters, {kind}", Enumerable.Range(0, 30).Select(index => $"on Sensed7(part, contact, range) matching #{(index == 17 ? tags[3] : tags[0] + index)} without #silent {{ {Body} }}"), tags, print);
        }

        Measure("30 handlers of one message", Enumerable.Repeat($"on Sensed7(part, contact, range) {{ {Body} }}", 30), [], print);
    }

    private static void Measure(string row, IEnumerable<string> handlers, string[] tags, bool print)
    {
        var host = GameEventScriptHost.CreateBuilder().Build();
        host.Load(new GesProgramBuilder().AddScript("module bench\n" + string.Join("\n", handlers)).Compile());
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var values = new[] { GesValue.GesText("radar"), GesValue.GesInteger(4), GesValue.GesFloat(120.5) };
        var arguments = new[] { new GesMessageArgument("part", values[0]), new GesMessageArgument("contact", values[1]), new GesMessageArgument("range", values[2]) };
        var signature = GesMessageSignature.Create("Sensed7", ["part", "contact", "range"]);
        var checkedTags = GesMessageTags.Create(tags);
        var message = GameEventScriptMessage.Create("Sensed7", arguments, tags);
        Assert.AreEqual(message, signature.CreateMessage(values, checkedTags));

        Print("receive and run", 0, () =>
        {
            if (!host.Receive(message) || host.RunToCompletion().ProcessedMessages != 1) Assert.Fail(row);
        });
        Print("wants", 0, () =>
        {
            if (!host.Wants("Sensed7", checkedTags)) Assert.Fail(row);
        });
        Print("make from texts", null, () => GameEventScriptMessage.Create("Sensed7", arguments, tags));
        Print("make from checked tags", null, () => signature.CreateMessage(values, checkedTags));

        void Print(string step, long? expectedBytes, Action action)
        {
            void Run()
            {
                for (var index = 0; index < 500; index++) action();
            }

            for (var warmup = 0; warmup < 40; warmup++) Run();
            var best = long.MaxValue;
            for (var sample = 0; sample < 20; sample++)
            {
                var start = Stopwatch.GetTimestamp();
                Run();
                best = Math.Min(best, Stopwatch.GetTimestamp() - start);
            }

            var bytes = AllocationMeasurement.MeasureBytes(Run);
            if (expectedBytes is { } expected) Assert.AreEqual(expected, bytes, $"{row}, {step}");
            if (print) Console.WriteLine($"{row}, {step}: {best * 1e9 / Stopwatch.Frequency / 500:0.0} ns, {bytes / 500} B");
        }
    }
}
