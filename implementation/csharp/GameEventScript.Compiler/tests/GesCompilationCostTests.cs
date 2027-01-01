// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// The cost of compiling and loading grows about linearly with the program, and that of loading stores with their entries. Each case compares
// one large input with sixteen of a sixteenth of its size, which together are as much work. A step that takes quadratic time makes the large
// one up to sixteen times as expensive; the comparison needs no time limit and allows three times, because a large input also misses more
// caches and survives more collections.
[TestClass]
[DoNotParallelize]
public sealed class GesCompilationCostTests
{
    private const int Parts = 16;
    private const int MaximumRounds = 10;
    private const double MaximumTimeRatio = 3;
    private const double MaximumAllocationRatio = 1.5;

    [TestMethod]
    [DataRow("handlers", 16_000)]
    [DataRow("assembly", 16_000)]
    [DataRow("findings", 16_000)]
    [DataRow("loops", 8_000)]
    [DataRow("functions", 8_000)]
    [DataRow("records", 8_000)]
    [DataRow("constants", 16_000)]
    [DataRow("sources", 2_000)]
    public void CompilingGrowsLinearly(string kind, int count)
    {
        var (large, small) = (Sources(kind, count), Sources(kind, count / Parts));
        AssertLinear(() => Compile(large), () => Compile(small));
    }

    [TestMethod]
    public void LoadingHandlersOfOneMessageGrowsLinearly()
    {
        var (large, small) = (Compile(Sources("same", 16_000)), Compile(Sources("same", 16_000 / Parts)));
        AssertLinear(() => Load(large), () => Load(small));

        static void Load(GameEventScriptProgram program) => GameEventScriptHost.CreateBuilder().Build().Load(program);
    }

    // A document with one entry on each line, in the reverse order of the keys, and entries of a second type that name them as their root.
    [TestMethod]
    public void LoadingStoresGrowsLinearly()
    {
        var types = GesSchemaSet.Parse("""
            schema :Item as { n: :Number integer between 0 and 9 default 0 }
            handle @Root of :Item with id :Number integer between 0 and 99999
            handle @Part of :Item keyed by @Root with part :Number integer between 0 and 9 on remove cascade
            """).HandleTypes;
        var (large, small) = (Document(32_000), Document(32_000 / Parts));
        AssertLinear(() => Load(large), () => Load(small));

        static string Document(int count)
        {
            var keys = Enumerable.Range(0, count).Reverse().ToArray();
            return ":Store(@Root, @Part)\n@Root {\n" + string.Concat(keys.Select(key => $"  {key}: [n: 1]\n")) + "}\n@Part {\n" + string.Concat(keys.Select(key => $"  {key}/1: [n: 2]\n")) + "}\n";
        }

        void Load(string text)
        {
            var builder = GameEventScriptHost.CreateBuilder();
            foreach (var type in types) builder.WithHandleStorage(type);
            var host = builder.Build();
            host.Start();
            Assert.IsTrue(host.LoadStores(text).IsCommitted);
        }
    }

    // Handlers of one signature are registered together; they still run by priority and then in the order of their registration.
    [TestMethod]
    public void HandlersOfSeveralProgramsRunByPriorityAndThenInLoadOrder()
    {
        var seen = new List<string>();
        var host = GameEventScriptHost.CreateBuilder().Build();
        host.Subscribe("Log", ["text"], new SeenHandler(seen));
        foreach (var (name, priority) in new[] { ("a", 0), ("b", 5), ("c", 0), ("d", -1), ("f", 5) })
            host.Load(Compile([$"module {name}\non Tick(amount) {{ emit Log(text: \"{name}1\") }}\non Other {{ }}\non Tick(amount) {{ emit Log(text: \"{name}2\") }}\non Tick as any {{ emit Log(text: \"{name}3\") }}\n"]), priority);

        host.StartForTest();
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Tick", [new("amount", GesValue.GesInteger(1))])));
        Assert.AreEqual(GesExecutionState.Completed, host.RunToCompletion().State);
        Assert.AreEqual("b1 b2 b3 f1 f2 f3 a1 a2 a3 c1 c2 c3 d1 d2 d3", string.Join(' ', seen));
    }

    private sealed class SeenHandler(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => seen.Add(message.Arguments.GetAsText(0)!);
    }

    // Repeats until the fastest runs fit, so that other work of the machine costs rounds and no failure.
    private static void AssertLinear(Action large, Action small)
    {
        var (largeTime, smallTime) = (TimeSpan.MaxValue, TimeSpan.MaxValue);
        long largeBytes = 0, smallBytes = 0;
        for (var round = 0; round < MaximumRounds; round++)
        {
            (var time, smallBytes) = Measure(() => { for (var part = 0; part < Parts; part++) small(); });
            if (time < smallTime) smallTime = time;
            (time, largeBytes) = Measure(large);
            if (time < largeTime) largeTime = time;
            if (largeTime < smallTime * MaximumTimeRatio) break;
        }

        Assert.IsLessThan(MaximumAllocationRatio, (double)largeBytes / smallBytes, $"{largeBytes} bytes against {smallBytes}.");
        Assert.IsLessThan(MaximumTimeRatio, largeTime / smallTime, $"{largeTime.TotalMilliseconds:F1} ms against {smallTime.TotalMilliseconds:F1} ms.");
    }

    private static (TimeSpan Time, long Bytes) Measure(Action action)
    {
        GC.Collect();
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        action();
        return (watch.Elapsed, GC.GetAllocatedBytesForCurrentThread() - bytes);
    }

    private static GameEventScriptProgram Compile(IReadOnlyList<string> sources)
    {
        var builder = new GesProgramBuilder();
        for (var index = 0; index < sources.Count; index++) builder.AddScript(sources[index], $"source{index}.ges");
        return builder.Compile();
    }

    private static string[] Sources(string kind, int count)
    {
        var sources = new List<string>();
        var text = new StringBuilder("module cost\n");
        for (var index = 0; index < count; index++)
        {
            text.Append(kind switch
            {
                "handlers" or "assembly" or "sources" => $"on Event{index}(amount) {{\n    emit Event{(index + 1) % count}(amount)\n}}\n",
                "findings" => $"on Event{index}(amount) {{\n    emit Event{(index + 1) % count}(wrong: amount)\n}}\n",
                "loops" => $"on Event{index}(items) {{\n    for item in items {{ emit Log(item) }}\n}}\n",
                "functions" => $"function {Name(index)}(_ value) be value + {index}\n",
                "records" => $"record :Record{index} as {{ id: :Number, name: :Text }}\n",
                "constants" => $"constant ${Name(index)} be {index}\n",
                _ => "on Tick(amount) { }\n"
            });
            if (kind != "sources") continue;
            sources.Add(text.ToString());
            text.Clear();
        }

        // One routine with inline assembly is optimized apart from all others.
        if (kind == "assembly") text.Append("on Direct(value) {\n    let sum be asm { Add sum, value, value }\n    emit Event0(amount: sum)\n}\n");
        if (text.Length > 0) sources.Add(text.ToString());
        return [.. sources];

        // Digits as letters, because names of this kind have none.
        static string Name(int index) => "name" + string.Concat(index.ToString(System.Globalization.CultureInfo.InvariantCulture).Select(digit => (char)('a' + digit - '0')));
    }
}
