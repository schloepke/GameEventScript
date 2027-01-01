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

// What the API of a function caller adds to the shared corpus (conformance/suites/api/function-calls.md): argument checks, the
// argument buffer, receivers and contexts, reentrant calls, references after a call and allocations. Mirrors the Swift tests
// (FunctionCallerTests).
[TestClass]
[DoNotParallelize]
public sealed class GesFunctionCallerTests
{
    private const string Source = """
        module calls
        export function damage(base as :Number, _ armor as :Number, range as :Number, critical as :Boolean) {
          let reduced be base - armor * 0.5
          if critical { return reduced * 2 / (1 + range) }
          return reduced / (1 + range)
        }
        export function same(_ value) be value
        export function count(a, b, c, d, f, g) be [a, b, c, d, f, g]
        export function seven(a, b, c, d, f, g, h) be h
        export function announce(_ value) {
          emit First(value: value)
          let accepted be emit Second(value: value)
          publish Third(value: value)
          if value < 0 { fail #negative }
          return accepted
        }
        export function draw() be random 1 to 1000000
        export function outside(_ value) be :game.outside(value)
        on Go(value) { emit Done(:game.outside(value)) }
        on First(value) { }
        on Second(value) { }
        on Third(value) { }
        """;

    private static GameEventScriptProgram Program => new GesProgramBuilder().AddScript(Source, "calls.ges")
        .WithSchemas(GesSchemaSet.Parse("extension :game { function outside(_ value: :Number) → :Number optional }")).WithImports(":game").Compile();

    [TestMethod]
    public void ArgumentsAreCheckedAndTheBufferKeepsThem()
    {
        var caller = new GesFunctionCaller(Program);
        var damage = caller.Prepare("damage", ["base", null, "range", "critical"]);
        Assert.AreEqual("damage(base,_,range,critical)", damage.Function.SignatureId);
        var result = damage.Call(GesValue.GesInteger(20), GesValue.GesInteger(8), GesValue.GesInteger(3), GesValue.GesBoolean(false));
        Assert.AreEqual(GesFunctionStatus.Completed, result.Status);
        Assert.AreEqual(GesValue.GesFloat(4), result.Value);
        Assert.IsGreaterThan(0, result.Steps);
        Assert.ThrowsExactly<ArgumentException>(() => damage.Call(GesValue.GesInteger(20)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => damage.CallWithArguments(stepLimit: 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => caller.Prepare("total", ["_"], stepLimit: -1));

        Assert.AreEqual(4, damage.Arguments.Count);
        damage.Arguments[0] = GesValue.GesInteger(20);
        damage.Arguments[1] = GesValue.GesInteger(8);
        damage.Arguments[2] = GesValue.GesInteger(3);
        damage.Arguments[3] = GesValue.GesBoolean(false);
        Assert.AreEqual(GesValue.GesFloat(4), damage.CallWithArguments().Value);
        damage.Arguments[3] = GesValue.GesBoolean(true);
        Assert.AreEqual(GesValue.GesFloat(8), damage.CallWithArguments().Value);
        damage.Arguments.Clear();
        Assert.IsTrue(damage.Arguments[0].IsNothing);
        Assert.ThrowsExactly<IndexOutOfRangeException>(() => damage.Arguments[4]);

        var values = Enumerable.Range(1, 6).Select(value => GesValue.GesInteger(value)).ToArray();
        var six = caller.Prepare("count", ["a", "b", "c", "d", "f", "g"]).Call(values[0], values[1], values[2], values[3], values[4], values[5]);
        Assert.AreEqual(GesValue.GesList(values), six.Value);
        var seven = caller.Prepare("seven", ["a", "b", "c", "d", "f", "g", "h"]);
        seven.Arguments[6] = values[5];
        Assert.AreEqual(values[5], seven.CallWithArguments().Value);
    }

    [TestMethod]
    public void AReceiverGetsTheMessagesOfACompletedCallInOrder()
    {
        var announce = new GesFunctionCaller(Program).Prepare("announce", ["_"]);
        Assert.AreEqual(GesFunctionStatus.Refused, announce.Call(GesValue.GesInteger(1)).Status);
        var receiver = new Receiver();
        var result = announce.Call(GesValue.GesInteger(1), context: receiver);
        Assert.AreEqual(GesValue.GesBoolean(true), result.Value);
        CollectionAssert.AreEqual(new[] { "emit First", "emit Second", "publish Third" }, receiver.Messages);
        receiver.Messages.Clear();
        result = announce.Call(GesValue.GesInteger(-1), context: receiver);
        Assert.AreEqual(GesFunctionStatus.Failed, result.Status);
        Assert.AreEqual("negative", result.Failure.FailureTag);
        Assert.IsTrue(result.Value.IsNothing);
        Assert.IsEmpty(receiver.Messages);
    }

    [TestMethod]
    public void AFailingReceiverLeavesTheCallerUsable()
    {
        var announce = new GesFunctionCaller(Program).Prepare("announce", ["_"]);
        var receiver = new Receiver { Action = message => { if (message.Name == "Second") throw new InvalidOperationException("full"); } };
        Assert.ThrowsExactly<InvalidOperationException>(() => announce.Call(GesValue.GesInteger(1), context: receiver));
        CollectionAssert.AreEqual(new[] { "emit First" }, receiver.Messages);
        receiver.Action = null;
        receiver.Messages.Clear();
        Assert.IsTrue(announce.Call(GesValue.GesInteger(1), context: receiver).IsCompleted);
        Assert.HasCount(3, receiver.Messages);
    }

    [TestMethod]
    public void ACallInsideACallOfTheSameCallerIsRefused()
    {
        var statuses = new List<GesFunctionStatus>();
        GesPreparedFunction? same = null;
        var registry = new Registry((value, _) =>
        {
            statuses.Add(same!.Call(value).Status);
            return value;
        });
        var caller = new GesFunctionCaller(Program, registry);
        same = caller.Prepare("same", ["_"]);
        var outside = caller.Prepare("outside", ["_"]);
        Assert.AreEqual(GesValue.GesInteger(3), outside.Call(GesValue.GesInteger(3)).Value);
        var receiver = new Receiver { Action = _ => statuses.Add(same.Call(GesValue.GesInteger(1)).Status) };
        Assert.IsTrue(caller.Prepare("announce", ["_"]).Call(GesValue.GesInteger(3), context: receiver).IsCompleted);
        CollectionAssert.AreEqual(Enumerable.Repeat(GesFunctionStatus.Refused, 4).ToArray(), statuses);
        Assert.IsTrue(same.Call(GesValue.GesInteger(1)).IsCompleted);
    }

    // An extension that calls a function into the host of the calling script: the queue of the host answers, counting what
    // the call holds, and gets the messages when the function has returned.
    [TestMethod]
    [DataRow(0, "First,Second,Third,Done")]
    [DataRow(4, "First,Second,Third,Done")]
    public void AnExtensionLendsTheContextOfItsScript(int queue, string expected)
    {
        var announce = new GesFunctionCaller(Program).Prepare("announce", ["_"]);
        var pending = new List<int>();
        var seen = new Observer();
        var registry = new Registry((value, context) =>
        {
            var result = announce.Call(value, context: context);
            pending.Add(context.PendingMessageCount);
            return result.Value;
        });
        var host = GameEventScriptHost.CreateBuilder().WithExtensionRegistry(registry).WithRuntimeObserver(seen).WithRuntimeLimits(new GesRuntimeLimits { MaxQueuedMessages = queue }).Build();
        host.Load(Program);
        host.SubscribeMessageName("Done", new Handler());
        host.Start();
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Go", [new("value", GesValue.GesInteger(1))])));
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { 3 }, pending);
        Assert.AreEqual(expected, string.Join(",", seen.Emitted));
    }

    [TestMethod]
    public void AFullQueueOfTheLentContextIsALimitOfTheCall()
    {
        var announce = new GesFunctionCaller(Program).Prepare("announce", ["_"]);
        GesFunctionResult result = default;
        var registry = new Registry((value, context) => (result = announce.Call(value, context: context)).Value);
        var host = GameEventScriptHost.CreateBuilder().WithExtensionRegistry(registry).WithRuntimeLimits(new GesRuntimeLimits { MaxQueuedMessages = 1 }).Build();
        host.Load(Program);
        host.Start();
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Go", [new("value", GesValue.GesInteger(1))])));
        host.ExecuteFrame(1000);
        Assert.AreEqual(GesFunctionStatus.LimitReached, result.Status);
        Assert.AreEqual(nameof(GesRuntimeLimits.MaxQueuedMessages), result.Diagnostic!.Symbol);
        Assert.IsTrue(host.IsIdle);
    }

    [TestMethod]
    public void AMissingExtensionMattersOnlyToTheFunctionThatCallsIt()
    {
        var caller = new GesFunctionCaller(Program);
        Assert.IsTrue(caller.Prepare("same", ["_"]).Call(GesValue.GesNothing()).IsCompleted);
        var error = Assert.ThrowsExactly<GesDynamicLinkException>(() => caller.Prepare("outside", ["_"]));
        Assert.AreEqual(GesDiagnosticCodes.LinkMissingExtension, error.Diagnostic.Code);
        Assert.AreEqual("game.outside(_)", error.Diagnostic.Symbol);
        Assert.HasCount(2, error.Diagnostics);
    }

    [TestMethod]
    public void AHandleWithARefIsNotPassed()
    {
        var types = GesSchemaSet.Parse([new GesSchemaSource("t.gess", "schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 9")]).HandleTypes;
        var same = new GesFunctionCaller(Program).Prepare("same", ["_"]);
        var handle = GesValue.GesHandle(types[0].CreateHandle(GesValue.GesInteger(1)));
        Assert.AreEqual(handle, same.Call(handle).Value);
        Assert.ThrowsExactly<GesWireException>(() => same.Call(GesValue.GesHandle(GesHandle.CreateWithRef(types[0].CreateHandle(GesValue.GesInteger(1)), GesValue.GesInteger(4)))));
        Assert.AreEqual(handle, same.Call(handle).Value);
    }

    [TestMethod]
    public void RandomStatesFollowTheSeedAndTheSignature()
    {
        Assert.AreEqual(GesFunctionCaller.FunctionSeed(7, "draw()"), GesFunctionCaller.FunctionSeed(7, "draw()"));
        Assert.AreNotEqual(GesFunctionCaller.FunctionSeed(7, "draw()"), GesFunctionCaller.FunctionSeed(8, "draw()"));
        // FNV-1a 64 of the nine bytes 00 00 00 00 00 00 00 00 61, computed independently.
        Assert.AreEqual(Fnv([0, 0, 0, 0, 0, 0, 0, 0, (byte)'a']), GesFunctionCaller.FunctionSeed(0, "a"));
        var first = Draws(new GesFunctionCaller(Program, seed: 7));
        CollectionAssert.AreEqual(first, Draws(new GesFunctionCaller(Program, seed: 7)));
        CollectionAssert.AreNotEqual(first, Draws(new GesFunctionCaller(Program, seed: 8)));

        static GesValue[] Draws(GesFunctionCaller caller)
        {
            var draw = caller.Prepare("draw");
            return Enumerable.Range(0, 8).Select(_ => draw.Call().Value).ToArray();
        }

        static long Fnv(byte[] bytes)
        {
            var hash = 0xcbf29ce484222325;
            foreach (var value in bytes) hash = unchecked((hash ^ value) * 0x100000001b3);
            return unchecked((long)hash);
        }
    }

    // A call keeps nothing alive: neither its arguments nor the result it gave.
    [TestMethod]
    public void NothingOfACallStaysReferenced()
    {
        var same = new GesFunctionCaller(Program).Prepare("same", ["_"]);
        var reference = CallOnce(same);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.IsFalse(reference.IsAlive);
        Assert.IsTrue(same.Call(GesValue.GesNothing()).IsCompleted);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference CallOnce(GesPreparedFunction same)
        {
            var text = new string('x', 100);
            Assert.AreEqual(text, same.Call(GesValue.GesText(text)).Value.AsText());
            return new WeakReference(text);
        }
    }

    // Calls allocate nothing once warmed, sends only the messages themselves.
    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void WarmedCallsAllocateNothing()
    {
        var damage = new GesFunctionCaller(Program).Prepare("damage", ["base", null, "range", "critical"]);
        var same = new GesFunctionCaller(Program).Prepare("same", ["_"]);
        var list = GesValue.GesList(Enumerable.Range(0, 32).Select(value => GesValue.GesInteger(value)).ToArray());
        GesValue a = GesValue.GesInteger(20), b = GesValue.GesInteger(8), c = GesValue.GesFloat(3.5), d = GesValue.GesBoolean(true);
        damage.Arguments[0] = a;
        AssertNoAllocation(() => damage.Call(in a, in b, in c, in d));
        AssertNoAllocation(() => damage.CallWithArguments());
        AssertNoAllocation(() => same.Call(in list));

        static void AssertNoAllocation(Func<GesFunctionResult> call)
        {
            void Run()
            {
                for (var index = 0; index < 500; index++)
                    if (!call().IsCompleted) Assert.Fail();
            }

            for (var warmup = 0; warmup < 40; warmup++) Run();
            Thread.Sleep(100);
            Run();
            Assert.AreEqual(0L, AllocationMeasurement.MeasureBytes(Run));
        }
    }

    // The function with four arguments through the caller, as a message through a host and as a native closure, and calls whose
    // body is nearly empty. The times, the best of several samples, are printed, not asserted.
    [TestMethod]
    [TestCategory("Performance")]
    public void CallBenchmark()
    {
        var caller = new GesFunctionCaller(Program);
        var damage = caller.Prepare("damage", ["base", null, "range", "critical"]);
        var same = caller.Prepare("same", ["_"]);
        var announce = caller.Prepare("announce", ["_"]);
        GesValue a = GesValue.GesInteger(20), b = GesValue.GesInteger(8), c = GesValue.GesFloat(3.5), d = GesValue.GesBoolean(true);
        damage.Arguments[0] = a;
        damage.Arguments[1] = b;
        damage.Arguments[2] = c;
        damage.Arguments[3] = d;
        var answers = new Handler();
        var host = GameEventScriptHost.CreateBuilder().Build();
        var instance = host.Load(new GesProgramBuilder().AddScript("""
            module message
            on Damage(base as :Number, armor as :Number, range as :Number, critical as :Boolean) {
              let reduced be base - armor * 0.5
              if critical { emit Answer(reduced * 2 / (1 + range)) }
              else { emit Answer(reduced / (1 + range)) }
            }
            record :Unit as { hp: :Number default 100, armor: :Number default 5, shield: :Number default 50 }
            handle @Unit of :Unit with id :Number integer between 1 and 999
            export function damage(base as :Number, _ armor as :Number, range as :Number, critical as :Boolean) {
              let reduced be base - armor * 0.5
              if critical { return reduced * 2 / (1 + range) }
              return reduced / (1 + range)
            }
            export function hp(_ unit as @Unit) be unit.hp
            export function absorb(_ unit as @Unit, damage as :Number) {
              let held be damage when damage < unit.shield otherwise unit.shield
              transaction {
                subtract held from unit.shield
                subtract damage - held from unit.hp
              }
              if unit.hp < 0 { emit Died(unit: unit) }
              return damage - held
            }
            on Absorb(unit as @Unit, damage as :Number) {
              let held be damage when damage < unit.shield otherwise unit.shield
              transaction {
                subtract held from unit.shield
                subtract damage - held from unit.hp
              }
              if unit.hp < 0 { emit Died(unit: unit) }
              emit Answer(damage - held)
            }
            on Fill(unit as @Unit) { transaction { set unit.hp to 1000000; set unit.shield to 1000000 } }
            """).Compile());
        host.SubscribeMessageName("Answer", answers);
        host.Start();
        var hosted = instance.PrepareFunction("damage", ["base", null, "range", "critical"]);
        var hp = instance.PrepareFunction("hp", ["_"]);
        var absorb = instance.PrepareFunction("absorb", ["_", "damage"]);
        var unit = GesValue.GesHandle(GesHandle.Create("Unit", GesValue.GesInteger(1)));
        var zero = GesValue.GesFloat(0.0625);
        host.Receive(GameEventScriptMessage.Create("Fill", [new("unit", unit)]));
        host.RunToCompletion();
        var receiver = new Receiver { Keeps = false };
        Func<GesValue, GesValue, GesValue, GesValue, GesValue> closure = static (@base, armor, range, critical) =>
        {
            var reduced = @base.AsNumber() - armor.AsNumber() * 0.5;
            return GesValue.GesFloat(critical.AsBoolean() ? reduced * 2 / (1 + range.AsNumber()) : reduced / (1 + range.AsNumber()));
        };
        for (var pass = 0; pass < 2; pass++)
        {
            Measure("call of 4 arguments", () => { if (!damage.Call(in a, in b, in c, in d).IsCompleted) Assert.Fail(); });
            Measure("call with the argument buffer", () => { if (!damage.CallWithArguments().IsCompleted) Assert.Fail(); });
            Measure("call that returns its argument", () => { if (!same.Call(in a).IsCompleted) Assert.Fail(); });
            Measure("call with 3 sends to a receiver", () => { if (!announce.Call(in a, context: receiver).IsCompleted) Assert.Fail(); });
            Measure("host call of 4 arguments", () => { if (!hosted.Call(in a, in b, in c, in d).IsCompleted) Assert.Fail(); });
            Measure("host call that reads an entry", () => { if (!hp.Call(in unit).IsCompleted) Assert.Fail(); });
            Measure("host call with a transaction", () => { if (!absorb.Call(in unit, in zero).IsCompleted) Assert.Fail(); });
            Measure("message with the same transaction", () =>
            {
                host.Receive(GameEventScriptMessage.Create("Absorb", [new("unit", unit), new("damage", zero)]));
                host.RunToCompletion();
            });
            Measure("message and answer through a host", () =>
            {
                host.Receive(GameEventScriptMessage.Create("Damage", [new("base", a), new("armor", b), new("range", c), new("critical", d)]));
                host.RunToCompletion();
            });
            Measure("native closure", () => { if (closure(a, b, c, d).IsNothing) Assert.Fail(); });
            Thread.Sleep(300);

            void Measure(string row, Action action)
            {
                void Run()
                {
                    for (var index = 0; index < 1000; index++) action();
                }

                for (var warmup = 0; warmup < 60; warmup++) Run();
                var best = long.MaxValue;
                for (var sample = 0; sample < 50; sample++)
                {
                    var start = Stopwatch.GetTimestamp();
                    Run();
                    best = Math.Min(best, Stopwatch.GetTimestamp() - start);
                }

                var bytes = AllocationMeasurement.MeasureBytes(Run);
                if (pass == 1) Console.WriteLine($"{row}: {best * 1e9 / Stopwatch.Frequency / 1000:0.0} ns, {bytes / 1000} B");
            }
        }
    }

    private sealed class Receiver : IGesMessageReceiver
    {
        internal List<string> Messages { get; } = [];
        internal Action<GameEventScriptMessage>? Action { get; set; }
        internal bool Keeps { get; init; } = true;

        public bool Emit(GameEventScriptMessage message) => Take("emit ", message);

        public GesPublishResult Publish(GameEventScriptMessage message)
        {
            Take("publish ", message);
            return default;
        }

        private bool Take(string verb, GameEventScriptMessage message)
        {
            Action?.Invoke(message);
            if (Keeps) Messages.Add(verb + message.Name);
            return true;
        }
    }

    private sealed class Handler : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) { }
    }

    private sealed class Observer : IGesRuntimeObserver
    {
        internal List<string> Emitted { get; } = [];

        public void MessageEmitted(GameEventScriptMessage message, long id, bool accepted) => Emitted.Add(message.Name);

        public void MessagePublished(GameEventScriptMessage message, long id, GesPublishResult result) => Emitted.Add(message.Name);
    }

    private sealed class Registry(Func<GesValue, GesContext, GesValue> function) : IGesExtensionRegistry, IGesExtensionFunction
    {
        public IGesExtensionFunction? Resolve(GesExtensionReference reference) => reference.SignatureId == "game.outside(_)" ? this : null;

        public void Invoke(GesExtensionCall call) => call.SetValue(function(call.Arguments[0], call.Context));
    }
}
