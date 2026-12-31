// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// What the shared corpus (conformance/suites/runtime/function-calls.md) cannot show of calls through a host: random comparisons
// with handlers and with a host that never made a call, throwing observers, calls between hosts and allocations. Mirrors the
// Swift tests (HostFunctionCallTests), which draw the same random cases.
[TestClass]
[DoNotParallelize]
public sealed class GesHostFunctionCallTests
{
    private const string Unit = """
        record :Unit as { load: :Number default 0, tags: :List(:Text) max 2 default [] }
        handle @Unit of :Unit with id :Number integer between 1 and 9

        """;

    // Types of the host's own storage, whose entries are tied to their root.
    private const string Schemas = """
        schema :Ship as { load: :Number integer between 0 and 60 default 0, tags: :List(:Text max 24) max 2 default [] }
        schema :Named as { name: :Text max 24 default '' }
        handle @Ship of :Ship with id :Number integer between 1 and 9
        handle @Crew of :Named keyed by @Ship with part :Number integer between 1 and 9 on remove cascade
        handle @Cargo of :Named keyed by @Ship on remove restrict
        handle @Note of :Named keyed by @Ship with part :Number integer between 1 and 9 on remove keep
        extension :test { function boom() → :Number }
        """;

    private static readonly string[] Types = ["Ship", "Crew", "Cargo", "Note"];

    // The entries the blocks write, which a script cannot name itself, as parameters.
    private static readonly string[] Labels = ["s1", "s2", "s3", "c1", "c2", "c3", "g1", "g2", "g3", "n1", "n2", "n3"];

    private const string Parameters = "s1 as @Ship, s2 as @Ship, s3 as @Ship, c1 as @Crew, c2 as @Crew, c3 as @Crew, g1 as @Cargo, g2 as @Cargo, g3 as @Cargo, n1 as @Note, n2 as @Note, n3 as @Note";

    private const string View = "[@Ship[:keys], @Ship[:values][:map x by x.load], s1.tags, @Crew[:entries], @Cargo[:keys], @Note[:count], @Unit[:entries], @Unit[:bytes]]";

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("stores.gess", Schemas)]);

    private static GesValue[] Entries()
    {
        static GesValue Of(int type, int ship, int? part = null)
        {
            var root = GesHandle.Create("Ship", GesValue.GesInteger(ship));
            return GesValue.GesHandle(type == 0 ? root : GesHandle.CreateKeyed(Types[type], root, part is { } number ? GesValue.GesInteger(number) : default));
        }

        return [Of(0, 1), Of(0, 2), Of(0, 3), Of(1, 1, 1), Of(1, 1, 2), Of(1, 2, 1), Of(2, 1), Of(2, 2), Of(2, 3), Of(3, 1, 1), Of(3, 2, 1), Of(3, 3, 2)];
    }

    private static GameEventScriptProgram Compile(string source) => new GesProgramBuilder().ImportHandles(Set).WithImports(":test").AddScript(source, "calls.ges").Compile();

    private static GameEventScriptMessage Message(string name, int index)
    {
        var entries = Entries();
        return GameEventScriptMessage.Create(name, Labels.Select((label, place) => new GesMessageArgument(label, entries[place])).ToArray(), ["n" + index]);
    }

    private static GesPreparedFunction Prepare(GesProgramInstance instance, string name)
    {
        var function = instance.PrepareFunction(name, Labels);
        var entries = Entries();
        for (var place = 0; place < entries.Length; place++) function.Arguments[place] = entries[place];
        return function;
    }

    private static void Store(GesHostBuilder builder)
    {
        foreach (var type in Set.HandleTypes) builder.WithHandleStorage(type);
    }

    [TestMethod]
    public void BlocksOfACallGiveWhatTheySayInAHandler()
    {
        var applied = 0;
        var rejected = 0;
        for (var seed = 1UL; seed <= 60; seed++)
        {
            var random = new Draw(seed);
            var bodies = Enumerable.Range(0, 6).Select(_ => Blocks(random)).ToArray();
            var source = new StringBuilder("module blocks\n" + Unit + "record :Log as { text: :Text default '' }\nhandle @Log of :Log with id :Number integer between 0 and 9\n");
            for (var index = 0; index < bodies.Length; index++)
            {
                source.Append(CultureInfo.InvariantCulture, $"export function run{index}({Parameters}) {{\n{bodies[index].Text}  return {bodies[index].Results}\n}}\n");
                source.Append(CultureInfo.InvariantCulture, $"on Run({Parameters}) matching #n{index} {{\n{bodies[index].Text}  let results be {bodies[index].Results}\n  emit Out(results: results)\n}}\n");
            }

            var program = Compile(source.ToString());
            var limit = random.Next(2) == 0 ? 0 : 300 + random.Next(300);
            var called = Start(program, out var instance, builder => { Store(builder); builder.WithStorageLimit(limit); });
            var handled = Start(program, out _, builder => { Store(builder); builder.WithStorageLimit(limit); });
            var outputs = new List<GesValue>();
            handled.Subscribe(GesMessageSignature.Create("Out", ["results"]), new Handler((message, _) => outputs.Add(message.Arguments[0])));
            for (var index = 0; index < bodies.Length; index++)
            {
                outputs.Clear();
                handled.Receive(Message("Run", index));
                handled.RunToCompletion();
                var result = Prepare(instance, "run" + index).CallWithArguments();
                var context = $"seed {seed}, run {index}\n{bodies[index].Text}";
                Assert.AreEqual(GesFunctionStatus.Completed, result.Status, context + result.Diagnostic?.Message);
                Assert.HasCount(1, outputs, context);
                Assert.AreEqual(outputs[0].AsText(), result.Value.AsText(), context);
                Assert.AreEqual(handled.PrintStores(Types), called.PrintStores(Types), context);
                Assert.AreEqual(handled.StorageBytes, called.StorageBytes, context);
                var text = result.Value.AsText();
                applied += text.Split("#applied").Length - 1;
                rejected += text.Split("#rejected").Length - 1;
            }
        }

        Assert.IsGreaterThan(300, applied);
        Assert.IsGreaterThan(300, rejected);
    }

    [TestMethod]
    public void AnUndoneCallLeavesTheHostAsItWas()
    {
        for (var seed = 1UL; seed <= 40; seed++)
        {
            var random = new Draw(seed + 1000);
            var source = new StringBuilder("module undone\n" + Unit);
            for (var index = 0; index < 5; index++)
            {
                var kept = Blocks(random);
                var lost = Blocks(random);
                source.Append(CultureInfo.InvariantCulture, $"on Step({Parameters}) matching #n{index} {{\n{kept.Text}{Effects(random, 4).Text}  emit Seen(drawn: random from 1 to 1000000, view: {View})\n}}\n");
                source.Append(CultureInfo.InvariantCulture, $"export function lose{index}({Parameters}, mode) {{\n{lost.Text}{Effects(random, 5).Text}  let drawn be random from 1 to 1000000\n  if mode = 1 {{ fail #lost }}\n  if mode = 2 {{ for i from 1 to 10000 {{ let x be i }} }}\n  transaction {{ set s1.tags to [(drawn + mode) as :Text] }}\n  if mode = 3 {{ return :test.boom() }}\n  return drawn\n}}\n");
            }

            source.Append("on Seen(drawn, view) { }\non X(n) { }\non Y(n) { }\n");
            var program = Compile(source.ToString());
            var one = new Trace();
            var other = new Trace();
            var clocks = new[] { new Clock(), new Clock() };
            var refuses = new Writer();
            void Configure(GesHostBuilder builder, Trace trace, Clock clock)
            {
                Store(builder);
                builder.WithRuntimeObserver(trace).WithClock(clock).WithRandomSeed(7).WithExtensionRegistry(new Boom()).WithRuntimeLimits(new GesRuntimeLimits { MaxExecutionSteps = 20000, MaxQueuedMessages = 40 });
            }

            var called = Start(program, out var instance, builder => { Configure(builder, one, clocks[0]); builder.WithCommitWriter(refuses); });
            var spared = Start(program, out _, builder => { Configure(builder, other, clocks[1]); builder.WithCommitWriter(new Writer()); });
            for (var index = 0; index < 5; index++)
            {
                var function = instance.PrepareFunction("lose" + index, [.. Labels, "mode"]);
                for (var place = 0; place < Labels.Length; place++) function.Arguments[place] = Entries()[place];
                for (var mode = 1; mode <= 4; mode++)
                {
                    one.IsMuted = true;
                    refuses.Refuses = mode == 4;
                    var before = called.PrintStores();
                    function.Arguments[Labels.Length] = GesValue.GesInteger(mode);
                    var result = function.CallWithArguments();
                    refuses.Refuses = false;
                    one.IsMuted = false;
                    var expected = mode switch { 1 => GesFunctionStatus.Failed, 2 => GesFunctionStatus.LimitReached, 3 => GesFunctionStatus.Faulted, _ => GesFunctionStatus.Rejected };
                    Assert.AreEqual(expected, result.Status, $"seed {seed}, step {index}, mode {mode}: {result.Diagnostic?.Message}");
                    Assert.AreEqual(before, called.PrintStores());
                }

                foreach (var (host, clock) in new[] { (called, clocks[0]), (spared, clocks[1]) })
                {
                    host.Receive(Message("Step", index));
                    host.RunToCompletion();
                    clock.ElapsedMicroseconds += 700_000;
                    host.RunToCompletion();
                }

                Assert.AreEqual(string.Join("\n", other.Lines), string.Join("\n", one.Lines), $"seed {seed}, step {index}");
                Assert.AreEqual(spared.PrintStores(), called.PrintStores());
                Assert.AreEqual(spared.StorageBytes, called.StorageBytes);
                Assert.AreEqual(spared.LastTransactionId, called.LastTransactionId);
                Assert.AreEqual(Timers(spared), Timers(called));
                Assert.AreEqual(spared.PendingMessageCount, called.PendingMessageCount);
            }
        }
    }

    [TestMethod]
    public void HeldEffectsAnswerAndActLikeThoseOfAHandler()
    {
        var limited = 0;
        var completed = 0;
        for (var seed = 1UL; seed <= 300; seed++)
        {
            var random = new Draw(seed + 5000);
            var source = new StringBuilder("module effects\n" + Unit + "record :Log as { text: :Text default '' }\nhandle @Log of :Log with id :Number integer between 0 and 9\non Setup { transaction { set @Unit(1).load to 1; set @Unit(2).load to 2 } }\n");
            var texts = Enumerable.Range(0, 4).Select(_ => Effects(random, 8)).ToArray();
            for (var index = 0; index < 4; index++)
            {
                var effects = texts[index];
                source.Append(CultureInfo.InvariantCulture, $"export function run{index}() {{\n{effects.Text}  return {effects.Results} as :Text\n}}\n");
                source.Append(CultureInfo.InvariantCulture, $"on Run matching #n{index} {{\n{effects.Text}  transaction {{ set @Log({index}).text to {effects.Results} as :Text }}\n}}\nexport function log{index}() be @Log({index}).text\n");
            }

            source.Append("on X(n) { }\non Y(n) { }\n");
            var program = Compile(source.ToString());
            var traces = new[] { new Trace { HasIds = false }, new Trace { HasIds = false } };
            var clocks = new[] { new Clock(), new Clock() };
            var limits = new GesRuntimeLimits { MaxQueuedMessages = 3 + random.Next(6), MaxNamedTimers = 1 + random.Next(3) };
            var called = Start(program, out var instance, builder => builder.WithRuntimeObserver(traces[0]).WithClock(clocks[0]).WithRuntimeLimits(limits));
            var handled = Start(program, out var handledInstance, builder => builder.WithRuntimeObserver(traces[1]).WithClock(clocks[1]).WithRuntimeLimits(limits));
            foreach (var host in new[] { called, handled })
            {
                host.Receive(GameEventScriptMessage.Create("Setup", Array.Empty<GesMessageArgument>()));
                host.RunToCompletion();
            }

            for (var index = 0; index < 4; index++)
            {
                foreach (var trace in traces) trace.Lines.Clear();
                var context = $"seed {seed}, run {index}, queue {limits.MaxQueuedMessages}, names {limits.MaxNamedTimers}\n{texts[index].Text}";
                if (!handled.Receive(GameEventScriptMessage.Create("Run", Array.Empty<GesMessageArgument>(), ["n" + index]))) break;
                // With one step per frame no other message begins.
                while (!traces[1].Lines.Any(line => line.StartsWith("done Run", StringComparison.Ordinal))) handled.ExecuteFrame(1);
                var result = instance.PrepareFunction("run" + index).Call();
                var log = handledInstance.PrepareFunction("log" + index).Call().Value;
                if (result.Status == GesFunctionStatus.LimitReached)
                {
                    // The handler stopped at the same limit, but what it did before stays; the hosts are no longer alike.
                    Assert.IsTrue(log.IsNothing, context);
                    limited++;
                    break;
                }

                Assert.AreEqual(GesFunctionStatus.Completed, result.Status, context + result.Diagnostic?.Message);
                Assert.AreEqual(log.AsText(), result.Value.AsText(), context);
                completed++;
                Assert.AreEqual(Timers(handled), Timers(called), context);
                for (var turn = 0; turn < 3; turn++)
                {
                    // The last turn leaves nothing due, which a handler would find in the queue and a call would not.
                    if (turn > 0) foreach (var clock in clocks) clock.ElapsedMicroseconds += 600_000;
                    called.RunToCompletion();
                    handled.RunToCompletion();
                }

                Assert.AreEqual(string.Join("\n", Effective(traces[1])), string.Join("\n", Effective(traces[0])), context);
                Assert.AreEqual(Timers(handled), Timers(called), context);
            }
        }

        Assert.IsGreaterThan(40, limited);
        Assert.IsGreaterThan(200, completed);
    }

    // The order of what happened, without the step of the test itself.
    private static List<string> Effective(Trace trace) => trace.Lines.Where(line => !line.Contains(" Run", StringComparison.Ordinal) && !line.StartsWith("commit", StringComparison.Ordinal) && !line.StartsWith("call", StringComparison.Ordinal)).ToList();

    [TestMethod]
    public void AnObserverThatThrowsLeavesTheHostUsable()
    {
        var trace = new Trace();
        var host = Start(new GesProgramBuilder().AddScript(Unit + """
            export function change() {
              transaction { add 1 to @Unit(1).load }
              emit X(n: 1)
              return @Unit(1).load
            }
            export function loop() {
              transaction { for i from 1 to 5000 { add 1 to @Unit(1).load } }
              return 1
            }
            on Loop { transaction { for i from 1 to 5000 { add 1 to @Unit(1).load } } }
            on X(n) { }
            """).Compile(), out var instance, builder => builder.WithRuntimeObserver(trace).WithRuntimeLimits(new GesRuntimeLimits { MaxExecutionSteps = 500 }));
        var change = instance.PrepareFunction("change");
        var loop = instance.PrepareFunction("loop");

        // At the start nothing has run yet; at the end the call has committed; at a limit the block stands open.
        trace.ThrowsAt = "call started";
        Assert.ThrowsExactly<InvalidOperationException>(() => change.Call());
        Assert.AreEqual(0, host.LastTransactionId);
        trace.ThrowsAt = "limit";
        Assert.ThrowsExactly<InvalidOperationException>(() => loop.Call());
        Assert.AreEqual(0, host.LastTransactionId);
        trace.ThrowsAt = null;
        Assert.AreEqual(1L, change.Call().Value.AsInteger());
        trace.ThrowsAt = "call ended";
        Assert.ThrowsExactly<InvalidOperationException>(() => change.Call());
        trace.ThrowsAt = null;
        Assert.AreEqual(3L, change.Call().Value.AsInteger());
        Assert.AreEqual(3, host.LastTransactionId);

        // A handler's block that an observer left open refuses calls until the next frame closed it.
        host.RunToCompletion();
        trace.ThrowsAt = "limit";
        host.Receive(GameEventScriptMessage.Create("Loop", Array.Empty<GesMessageArgument>()));
        Assert.ThrowsExactly<InvalidOperationException>(() => host.RunToCompletion());
        trace.ThrowsAt = null;
        var refused = change.Call();
        Assert.AreEqual(GesFunctionStatus.Refused, refused.Status);
        Assert.AreEqual("runtime.functionBusy", refused.Diagnostic!.Code);
        host.RunToCompletion();
        Assert.AreEqual(4L, change.Call().Value.AsInteger());
    }

    [TestMethod]
    public void ACallIsRefusedFromInsideItsHostAndReachesOthersAtAnyDepth()
    {
        var program = new GesProgramBuilder().AddScript(Unit + """
            export function ask(_ depth) {
              transaction { add 1 to @Unit(1).load }
              return :test.next(depth)
            }
            on Trigger { }
            """).WithSchemas(GesSchemaSet.Parse("extension :test { function next(_ depth: :Number) → :Number }")).WithImports(":test").Compile();
        var hosts = new GameEventScriptHost[4];
        var functions = new GesPreparedFunction[4];
        var refusals = 0;
        for (var index = 0; index < hosts.Length; index++)
        {
            var next = index + 1;
            var own = index;
            hosts[index] = Start(program, out var instance, builder => builder.WithExtensionRegistry(new Next(depth =>
            {
                if (functions[own].Call(GesValue.GesInteger(0)).Diagnostic?.Code == "runtime.functionBusy") refusals++;
                return next < functions.Length ? functions[next].Call(GesValue.GesInteger(depth + 1)).Value : GesValue.GesInteger(depth);
            })));
            functions[index] = instance.PrepareFunction("ask", ["_"]);
        }

        Assert.AreEqual(3L, functions[0].Call(GesValue.GesInteger(0)).Value.AsInteger());
        Assert.AreEqual(4, refusals);
        foreach (var host in hosts) Assert.AreEqual(1, host.LastTransactionId);

        // A native handler belongs to the run of its host.
        var status = GesFunctionStatus.Completed;
        hosts[0].Subscribe(GesMessageSignature.Create("Trigger", []), new Handler((_, _) => status = functions[0].Call(GesValue.GesInteger(0)).Status));
        hosts[0].Receive(GameEventScriptMessage.Create("Trigger", Array.Empty<GesMessageArgument>()));
        hosts[0].RunToCompletion();
        Assert.AreEqual(GesFunctionStatus.Refused, status);
        Assert.ThrowsExactly<ArgumentException>(() => functions[0].Call(GesValue.GesInteger(0), context: new Receiver()));
    }

    [TestMethod]
    public void ACommitWriterHearsOneCommitPerCall()
    {
        var writer = new Writer();
        var host = Start(Compile($$"""
            export function change({{Parameters}}) {
              transaction { set s1.load to 1; set s2.load to 1; set c1.name to 'one' }
              transaction { add 1 to s1.load; remove s2; set s3.load to 3; remove c1 }
              transaction { set s1.load to 'x' }
              transaction { add 1 to s1.load }
              return s1.load
            }
            """), out var instance, builder => { Store(builder); builder.WithCommitWriter(writer); });
        var change = Prepare(instance, "change");
        Assert.AreEqual(3L, change.CallWithArguments().Value.AsInteger());
        CollectionAssert.AreEqual(new[] { "1: created @Ship:1, created @Ship:3" }, writer.Commits);
        var before = host.PrintStores();
        writer.Refuses = true;
        var refused = change.CallWithArguments();
        Assert.AreEqual(GesFunctionStatus.Completed, refused.Status, "Nothing changed, so nothing was written.");
        change.Arguments[0] = Entries()[1];
        change.Arguments[1] = Entries()[0];
        refused = change.CallWithArguments();
        Assert.AreEqual(GesFunctionStatus.Rejected, refused.Status);
        Assert.AreEqual(GesTransactionReason.SourceFailed, refused.Reason);
        Assert.IsNull(refused.Diagnostic);
        Assert.IsTrue(refused.Value.IsNothing);
        Assert.AreEqual(before, host.PrintStores());
        writer.Refuses = false;
        writer.Commits.Clear();
        Assert.IsTrue(change.CallWithArguments().IsCompleted);
        // Two calls took two ids each, one for their accepted blocks and one for the rejected block; the refused call took none.
        CollectionAssert.AreEqual(new[] { "5: created @Ship:2, removed @Ship:1" }, writer.Commits);
    }

    [TestMethod]
    [TestCategory("Allocation")]
    public void WarmCallsWithoutATransactionAllocateNothing()
    {
        var host = Start(new GesProgramBuilder().AddScript(Unit + """
            export function damage(base as :Number, _ armor as :Number, range as :Number, critical as :Boolean) {
              let reduced be base - armor * 0.5
              if critical { return reduced * 2 / (1 + range) }
              return reduced / (1 + range)
            }
            export function load(_ unit as @Unit) be unit.load
            export function fill() { transaction { set @Unit(1).load to 7 } }
            export function draw() be random from 1 to 6
            """).Compile(), out var instance, _ => { });
        Assert.IsTrue(instance.PrepareFunction("fill").Call().IsCompleted);
        var damage = instance.PrepareFunction("damage", ["base", "_", "range", "critical"]);
        var load = instance.PrepareFunction("load", ["_"]);
        var draw = instance.PrepareFunction("draw");
        var unit = GesValue.GesHandle(GesHandle.Create("Unit", GesValue.GesInteger(1)));
        double sum = 0;
        var calls = new Func<GesFunctionResult>[]
        {
            () => damage.Call(GesValue.GesInteger(20), GesValue.GesInteger(8), GesValue.GesInteger(3), GesValue.GesBoolean(false)),
            () => load.Call(unit),
            () => draw.Call()
        };
        foreach (var call in calls)
        {
            for (var round = 0; round < 5000; round++) sum += call().Value.AsNumber();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var round = 0; round < 1000; round++) sum += call().Value.AsNumber();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.AreEqual(0L, allocated, $"call {Array.IndexOf(calls, call)}");
        }

        Assert.IsGreaterThan(6000 * 11, sum);
        Assert.IsTrue(host.IsIdle);
    }

    // Random blocks over the four stores, and what the script sees after each.
    private static (string Text, string Results) Blocks(Draw random)
    {
        var text = new StringBuilder();
        var results = new List<string>();
        var count = 2 + random.Next(4);
        for (var block = 0; block < count; block++)
        {
            var key = random.Next(4) == 0 ? $" keyed by 'k{random.Next(6)}'" : "";
            text.Append(CultureInfo.InvariantCulture, $"  let t{block} be transaction{key} {{\n");
            var verbs = 1 + random.Next(4);
            for (var verb = 0; verb < verbs; verb++) text.Append("    ").Append(Verb(random)).Append('\n');
            text.Append(CultureInfo.InvariantCulture, $"  }}\n  let v{block} be {View}\n");
            results.Add($"[t{block}.status, t{block}.reason, v{block}]");
        }

        return (text.ToString(), "[" + string.Join(", ", results) + "]");
    }

    private static string Verb(Draw random)
    {
        var ship = 1 + random.Next(3);
        var part = 1 + random.Next(3);
        var number = random.Next(20);
        return random.Next(18) switch
        {
            0 or 1 => $"set s{ship}.load to {number}",
            2 => $"add {number} to s{ship}.load",
            3 => $"append '{new string('t', 1 + number)}' to s{ship}.tags",
            4 => $"remove first from s{ship}.tags",
            5 or 6 => $"set c{part}.name to '{new string('c', number)}'",
            7 => $"set g{ship}.name to '{new string('g', number)}'",
            8 => $"set n{part}.name to '{new string('n', number)}'",
            9 or 10 => $"remove s{ship}",
            11 => $"remove c{part}",
            12 => $"remove g{ship}",
            13 => $"set @Unit({ship}).load to {number}",
            14 => $"append 'u' to @Unit({ship}).tags",
            15 => $"remove @Unit({ship})",
            16 => $"add @Crew[:count] to @Unit({ship}).load",
            _ => random.Next(3) == 0 ? $"set s{ship}.load to 'x'" : $"set @Unit({ship}) to :Unit(load: {number}, tags: ['a'])"
        };
    }

    // Random sends, timers, deferred sends and cancels, and their answers.
    private static (string Text, string Results) Effects(Draw random, int count)
    {
        var text = new StringBuilder();
        var results = new List<string>();
        for (var index = 0; index < count; index++)
        {
            var name = "'" + (char)('a' + random.Next(3)) + "'";
            var after = 1 + random.Next(20);
            var verb = random.Next(12) switch
            {
                0 => $"emit X(n: {index})",
                1 => $"publish Y(n: {index})",
                2 => $"emit after 0.{after}s X(n: {index})",
                3 or 4 => $"emit after 0.{after}s named {name} X(n: {index})",
                5 => $"emit every 0.{after}s named {name} X(n: {index})",
                6 => $"cancel {name}",
                7 => random.Next(2) == 0 ? "cancel named" : "cancel all",
                8 => $"emit on every change of @Unit({1 + random.Next(4)}) named {name} X(n: {index})",
                9 => $"emit on creation of @Unit({1 + random.Next(4)}) X(n: {index})",
                10 => $"emit on every creation of @Unit({1 + random.Next(4)}) named {name} Y(n: {index})",
                _ => $"emit Nobody(n: {index})"
            };
            // A cancel is always read; a send also stands alone.
            if (!verb.StartsWith("cancel", StringComparison.Ordinal) && random.Next(3) == 0)
            {
                text.Append("  ").Append(verb).Append('\n');
                continue;
            }

            text.Append(CultureInfo.InvariantCulture, $"  let e{index} be {verb}\n");
            results.Add("e" + index);
        }

        return (text.ToString(), "[" + string.Join(", ", results) + "]");
    }

    private static string Timers(GameEventScriptHost host)
        => string.Join("\n", host.PendingTimers.Select(timer => $"{timer.Name} {timer.MessageName} {timer.Deadline} {timer.Period}"));

    private static GameEventScriptHost Start(GameEventScriptProgram program, out GesProgramInstance instance, Action<GesHostBuilder> configure)
    {
        var builder = GameEventScriptHost.CreateBuilder();
        configure(builder);
        var host = builder.Build();
        instance = host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return host;
    }

    // The generator of the random cases, equal in both ports.
    private sealed class Draw(ulong seed)
    {
        private ulong _state = seed * 0x9E3779B97F4A7C15UL;

        internal int Next(int count)
        {
            _state = unchecked(_state * 6364136223846793005UL + 1442695040888963407UL);
            return (int)((_state >> 33) % (ulong)count);
        }
    }

    private sealed class Clock : IGesClock
    {
        public long ElapsedMicroseconds { get; set; }
    }

    private sealed class Handler(Action<GameEventScriptMessage, GesContext> action) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => action(message, context);
    }

    private sealed class Receiver : IGesMessageReceiver
    {
        public bool Emit(GameEventScriptMessage message) => true;

        public GesPublishResult Publish(GameEventScriptMessage message) => default;
    }

    private sealed class Writer : IGesCommitWriter
    {
        internal bool Refuses { get; set; }

        internal List<string> Commits { get; } = new();

        public void Write(GesStorageCommit commit)
        {
            Commits.Add(commit.TransactionId.ToString(CultureInfo.InvariantCulture) + ": " + string.Join(", ", commit.Changes.Select(change => $"{change.Kind.ToString().ToLowerInvariant()} {change.Handle}")));
            if (Refuses) throw new InvalidOperationException("The test refuses the commit.");
        }
    }

    private sealed class Boom : IGesExtensionRegistry, IGesExtensionFunction
    {
        public IGesExtensionFunction? Resolve(GesExtensionReference reference) => reference.SignatureId == "test.boom()" ? this : null;

        public void Invoke(GesExtensionCall call) => throw new InvalidOperationException("The test fails the call.");
    }

    private sealed class Next(Func<long, GesValue> call) : IGesExtensionRegistry, IGesExtensionFunction
    {
        public IGesExtensionFunction? Resolve(GesExtensionReference reference) => reference.SignatureId == "test.next(_)" ? this : null;

        public void Invoke(GesExtensionCall invocation) => invocation.SetValue(call(invocation.Arguments[0].AsInteger()));
    }

    private sealed class Trace : IGesRuntimeObserver
    {
        internal List<string> Lines { get; } = new();

        internal bool IsMuted { get; set; }

        internal bool HasIds { get; init; } = true;

        internal string? ThrowsAt { get; set; }

        private void Add(string line)
        {
            if (!IsMuted) Lines.Add(line);
            if (ThrowsAt is not null && line.StartsWith(ThrowsAt, StringComparison.Ordinal)) throw new InvalidOperationException("The test's observer throws.");
        }

        private string Id(long id) => HasIds ? " " + id.ToString(CultureInfo.InvariantCulture) : "";

        public void MessageEmitted(GameEventScriptMessage message, long id, bool accepted) => Add($"emit {message}{Id(id)} {accepted}");

        public void MessagePublished(GameEventScriptMessage message, long id, GesPublishResult result) => Add($"publish {message}{Id(id)} {result.LocalAccepted}");

        public void DispatchStarted(GameEventScriptMessage message, long id, string dispatchSignatureId) => Add($"dispatch {message}{Id(id)}");

        public void DispatchCompleted(GameEventScriptMessage message, long id, string dispatchSignatureId) => Add($"done {message}{Id(id)}");

        public void RuntimeLimitReached(string limitName, string detail, int limit) => Add($"limit {limitName} {limit}");

        public void RuntimeError(GesDiagnostic diagnostic) => Add($"error {diagnostic.Code}");

        public void MessageScheduled(GameEventScriptMessage message, long id, long deadline, bool publish, GesValue name, long period) => Add($"schedule {message}{Id(id)} {deadline} {name} {period}");

        public void MessageDiscarded(long id) => Add($"discard{Id(id)}");

        public void TransactionCommitted(long id, long delta) => Add($"commit {id} {delta}");

        public void TransactionRejected(long id, GesTransactionReason reason) => Add($"reject {id} {reason}");

        public void FunctionCallStarted(GesExportedFunction function) => Add($"call started {function.SignatureId}");

        public void FunctionCallCompleted(GesExportedFunction function, GesFunctionStatus status, int steps) => Add($"call ended {function.SignatureId} {status} {steps}");
    }
}
