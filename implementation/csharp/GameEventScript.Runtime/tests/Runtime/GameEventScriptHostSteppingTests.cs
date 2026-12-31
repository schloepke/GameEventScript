// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.CSharpBridge;
using GameEventScript.Runtime.Vm;
using static GameEventScript.Api.GameEventScriptMessage;

namespace GameEventScript.Tests.Native.Runtime;

[TestClass]
public sealed class GameEventScriptHostSteppingTests
{
    [TestMethod]
    public void HostReusesOneContext()
    {
        var contexts = new List<GesContext>();
        var host = GameEventScriptHost.CreateBuilder().Build().StartForTest();
        host.Subscribe("Start", [], (_, context) => contexts.Add(context));

        Assert.IsTrue(host.Receive(Create("Start")));
        host.RunToCompletion();
        Assert.IsTrue(host.Receive(Create("Start")));
        host.RunToCompletion();

        Assert.HasCount(2, contexts);
        Assert.AreSame(contexts[0], contexts[1]);
    }

    [TestMethod]
    public void LoadedProgramsShareOneFullyResetHostVirtualMachine()
    {
        var host = GameEventScriptHost.CreateBuilder().Build().StartForTest();
        host.Load(Compile("on First { emit Done }"));
        var vm = host.VirtualMachine;
        host.Load(Compile("on Second { emit Done }"));
        host.Subscribe("Done", [], (_, _) => { });

        Assert.AreSame(vm, host.VirtualMachine);
        host.Receive(Create("First"));
        host.Receive(Create("Second"));
        host.RunToCompletion();

        Assert.IsNotNull(vm);
        Assert.AreEqual(GesVirtualMachine.StateValue.Ready, vm.State);
        Assert.IsNull(vm.ActiveProgram);
        Assert.IsNull(vm.ProcessingMessage);
        Assert.IsTrue(vm.RegisterValues.All(value => value.IsNothing));
    }

    [TestMethod]
    public void HostsBuiltFromTheSameConfigurationOwnIndependentRandomStreams()
    {
        var builder = GameEventScriptHost.CreateBuilder().WithRandomSeed(42L);
        var firstHost = builder.Build().StartForTest();
        var secondHost = builder.Build().StartForTest();
        var firstValues = new List<long>();
        var secondValues = new List<long>();
        firstHost.Subscribe("Take", [], (_, context) => firstValues.Add(context.Random.NextInclusiveInteger(long.MinValue, long.MaxValue)));
        secondHost.Subscribe("Take", [], (_, context) => secondValues.Add(context.Random.NextInclusiveInteger(long.MinValue, long.MaxValue)));

        firstHost.Receive(Create("Take"));
        firstHost.Receive(Create("Take"));
        secondHost.Receive(Create("Take"));
        firstHost.RunToCompletion();
        secondHost.RunToCompletion();

        Assert.HasCount(2, firstValues);
        Assert.HasCount(1, secondValues);
        Assert.AreEqual(firstValues[0], secondValues[0]);
        Assert.AreNotEqual(firstValues[0], firstValues[1]);
    }

    [TestMethod]
    public void NativeRandomOverpushFaultsTheHandlerAndRestoresTheHostStream()
    {
        var limits = new List<TestRuntimeLimitEvent>();
        var rejectedEmitAccepted = true;
        long? followingValue = null;
        var observer = TestRuntimeObserver.ObserveMessages(runtimeLimitReached: (name, detail, limit) => limits.Add(new TestRuntimeLimitEvent(name, detail, limit)));
        var host = GameEventScriptHost.CreateBuilder()
            .WithRandomSeed(0L)
            .WithRuntimeLimits(new GesRuntimeLimits { MaxRandomScopeDepth = 1 })
            .WithRuntimeObserver(observer)
            .Build().StartForTest();
        host.Subscribe("Start", [], (message, context) =>
        {
            _ = message;
            Assert.IsTrue(context.Random.Push(7L));
            Assert.IsFalse(context.Random.Push(8L));
            _ = context.Random.NextInclusiveInteger(1, 100);
            rejectedEmitAccepted = context.Emit("Rejected");
            Assert.IsFalse(context.Random.Pop());
            Assert.IsFalse(context.Random.Pop());
        });
        host.Subscribe("Rejected", [], (_, _) => Assert.Fail("A faulted native handler must not enqueue messages."));
        host.Subscribe("Check", [], (_, context) => followingValue = context.Random.NextInclusiveInteger(long.MinValue, long.MaxValue));
        host.Receive(Create("Start"));
        host.Receive(Create("Check"));

        var limited = host.RunToCompletion();
        var completed = host.RunToCompletion();

        var expected = GesRandomGenerator.FromSeed(0L).NextInclusiveInteger(long.MinValue, long.MaxValue);
        Assert.AreEqual(GesExecutionState.RuntimeLimitReached, limited.State);
        Assert.AreEqual(GesExecutionState.Completed, completed.State);
        Assert.IsFalse(rejectedEmitAccepted);
        Assert.AreEqual(expected, followingValue);
        Assert.HasCount(1, limits);
        Assert.AreEqual(nameof(GesRuntimeLimits.MaxRandomScopeDepth), limits[0].Name);
        Assert.AreEqual(1, limits[0].Limit);
    }

    [TestMethod]
    public void ExtensionRandomOverpushFaultsTheVmAndRestoresTheHostStream()
    {
        var emitted = new List<GameEventScriptMessage>();
        var limits = new List<TestRuntimeLimitEvent>();
        var observer = TestRuntimeObserver.ObserveMessages(
            messageEmitted: emitted.Add,
            runtimeLimitReached: (name, detail, limit) => limits.Add(new TestRuntimeLimitEvent(name, detail, limit)));
        var host = GameEventScriptHost.CreateBuilder()
            .WithRandomSeed(0L)
            .WithRuntimeLimits(new GesRuntimeLimits { MaxRandomScopeDepth = 1 })
            .WithRuntimeObserver(observer)
            .WithExtensionRegistry(RandomScopeExtensionRegistry.Instance)
            .Build().StartForTest();
        host.Load(Compile("on Start { let value be :randomTest.overpush; emit Done(value: value) }"));
        long? followingValue = null;
        host.Subscribe("Rejected", [], (_, _) => Assert.Fail("A faulted extension must not enqueue messages."));
        host.Subscribe("Done", ["value"], (_, _) => Assert.Fail("The VM must halt before emitting the extension result."));
        host.Subscribe("Check", [], (_, context) => followingValue = context.Random.NextInclusiveInteger(long.MinValue, long.MaxValue));
        host.Receive(Create("Start"));
        host.Receive(Create("Check"));

        var limited = host.RunToCompletion();
        var completed = host.RunToCompletion();

        var expected = GesRandomGenerator.FromSeed(0L).NextInclusiveInteger(long.MinValue, long.MaxValue);
        Assert.AreEqual(GesExecutionState.RuntimeLimitReached, limited.State);
        Assert.AreEqual(GesExecutionState.Completed, completed.State);
        Assert.AreEqual(expected, followingValue);
        Assert.HasCount(1, limits);
        Assert.AreEqual(nameof(GesRuntimeLimits.MaxRandomScopeDepth), limits[0].Name);
        Assert.IsTrue(emitted.Any(message => message.Name == "Rejected"));
        Assert.IsFalse(emitted.Any(message => message.Name == "Done"));
    }

    [TestMethod]
    public void ExtensionCannotLeakARandomScopeAcrossItsBoundary()
    {
        var diagnostics = new List<GesDiagnostic>();
        var host = GameEventScriptHost.CreateBuilder()
            .WithRandomSeed(0L)
            .WithRuntimeObserver(TestRuntimeObserver.ObserveMessages(runtimeError: diagnostics.Add))
            .WithExtensionRegistry(RandomScopeExtensionRegistry.Instance)
            .Build().StartForTest();
        host.Load(Compile("on Start { let value be :randomTest.leak; emit Done(value: value) }"));
        long? followingValue = null;
        host.Subscribe("Done", ["value"], (_, _) => Assert.Fail("The VM must halt when an extension leaks a random scope."));
        host.Subscribe("Check", [], (_, context) => followingValue = context.Random.NextInclusiveInteger(long.MinValue, long.MaxValue));
        host.Receive(Create("Start"));
        host.Receive(Create("Check"));

        var result = host.RunToCompletion();

        var expected = GesRandomGenerator.FromSeed(0L).NextInclusiveInteger(long.MinValue, long.MaxValue);
        Assert.AreEqual(GesExecutionState.RuntimeError, result.State);
        Assert.AreEqual(expected, followingValue);
        Assert.HasCount(1, diagnostics);
        Assert.AreEqual(GesDiagnosticCodes.RuntimeRandomScopeImbalance, diagnostics[0].Code);
    }

    [TestMethod]
    public void RandomHandlerScopeCanResumeAcrossSerializedThreadHandoffs()
    {
        var values = new List<long>();
        var host = GameEventScriptHost.CreateBuilder().WithRandomSeed(0L).Build().StartForTest();
        host.Load(Compile("on Start { random with 7 { emit Done(value: random from 1 to 100) } }"));
        host.Subscribe("Done", ["value"], (message, _) => values.Add(message.Arguments.GetAsInteger("value")));
        host.Subscribe("Check", [], (_, context) => values.Add(context.Random.NextInclusiveInteger(long.MinValue, long.MaxValue)));
        host.Receive(Create("Start"));

        while (!host.IsIdle)
        {
            var result = ExecuteOneFrameOnNewThread(host);
            Assert.AreNotEqual(GesExecutionState.RuntimeError, result.State);
            Assert.AreNotEqual(GesExecutionState.RuntimeLimitReached, result.State);
        }
        host.Receive(Create("Check"));
        ExecuteOneFrameOnNewThread(host, int.MaxValue);

        Assert.HasCount(2, values);
        Assert.AreEqual(GesRandomGenerator.FromSeed(7L).NextInclusiveInteger(1, 100), values[0]);
        Assert.AreEqual(GesRandomGenerator.FromSeed(0L).NextInclusiveInteger(long.MinValue, long.MaxValue), values[1]);
    }

    [TestMethod]
    public void CSharpAutoRunnerSerializesReceiveAndPumps()
    {
        var completed = new ManualResetEventSlim(false);
        var host = GameEventScriptHost.CreateBuilder().Build().StartForTest();
        using var runner = host.RunAutomatically();
        runner.Subscribe("Start", [], (_, _) => completed.Set());
        Assert.IsTrue(runner.Receive(Create("Start")));
        Assert.IsTrue(completed.Wait(TimeSpan.FromSeconds(2)));
    }

    [TestMethod]
    public void CSharpAutoRunnerSerializesConcurrentReceives()
    {
        const int messageCount = 32;
        using var completed = new CountdownEvent(messageCount);
        var active = 0;
        var maximumActive = 0;
        var host = GameEventScriptHost.CreateBuilder().Build().StartForTest();
        using var runner = host.RunAutomatically();
        runner.Subscribe("Start", [], (_, _) =>
        {
            var nowActive = Interlocked.Increment(ref active);
            UpdateMaximum(ref maximumActive, nowActive);
            Thread.SpinWait(10_000);
            Interlocked.Decrement(ref active);
            completed.Signal();
        });

        Parallel.For(0, messageCount, _ => Assert.IsTrue(runner.Receive(Create("Start"))));

        Assert.IsTrue(completed.Wait(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(1, maximumActive);
    }

    [TestMethod]
    public void CSharpAutoRunnerSupportsDynamicSubscribeAndDetachWithSnapshots()
    {
        using var nativeCompleted = new CountdownEvent(2);
        using var scriptCompleted = new ManualResetEventSlim(false);
        var nativeCalls = 0;
        var observer = TestRuntimeObserver.ObserveMessages(
            messageEmitted: message =>
            {
                if (message.Name == "ScriptDone") scriptCompleted.Set();
            });
        var host = GameEventScriptHost.CreateBuilder().WithRuntimeObserver(observer).Build().StartForTest();
        using var runner = host.RunAutomatically();

        var first = runner.Subscribe("Native", [], (_, _) =>
        {
            Interlocked.Increment(ref nativeCalls);
            nativeCompleted.Signal();
        });
        Assert.IsTrue(runner.Receive(Create("Native")));
        Assert.IsTrue(first.Detach());

        var second = runner.Subscribe("Native", [], (_, _) =>
        {
            Interlocked.Increment(ref nativeCalls);
            nativeCompleted.Signal();
        });
        Assert.IsTrue(runner.Receive(Create("Native")));
        Assert.IsTrue(second.Detach());
        Assert.IsFalse(second.Detach(), "Detaching is idempotent.");
        Assert.IsFalse(second.IsAttached);

        var instance = runner.Load(Compile("on ScriptStart { emit ScriptDone }"));
        Assert.IsTrue(runner.Receive(Create("ScriptStart")));
        Assert.IsTrue(instance.Detach());

        Assert.IsTrue(nativeCompleted.Wait(TimeSpan.FromSeconds(5)));
        Assert.IsTrue(scriptCompleted.Wait(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(2, nativeCalls);
        Assert.IsFalse(runner.Receive(Create("Native")));
        Assert.IsFalse(runner.Receive(Create("ScriptStart")));
    }

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void WarmQueueDispatchFrameResultAndVmResumeDoNotAllocate()
    {
        const int iterations = 1_000;
        var host = GameEventScriptHost.CreateBuilder().Build().StartForTest();
        host.Load(Compile("""
                          on Tick {
                            let value be 1 + 2 + 3
                            random with 7 {
                              let outer be random from 1 to 6
                              random with (nothing as :Number) {
                                let inner be random from 1 to 6
                              }
                            }
                          }
                          """));
        var message = Create("Tick");

        for (var index = 0; index < 100; index++)
        {
            host.Receive(message);
            while (!host.IsIdle) host.ExecuteFrame(1);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < iterations; index++)
        {
            host.Receive(message);
            while (!host.IsIdle) host.ExecuteFrame(1);
        }

        Assert.AreEqual(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [TestMethod]
    public void DelayedMessagesBehaveIdenticallyWithAndWithoutAnObserver()
    {
        var silent = RunDelayedScenario(null);
        var observed = RunDelayedScenario(TestRuntimeObserver.ObserveMessages());

        CollectionAssert.AreEqual(new[] { "delay 1000000", "1000000 Later", "1000000 Later", "2000000 publish Out", "delay none" }, silent);
        CollectionAssert.AreEqual(silent, observed);
    }

    [TestMethod]
    public void ResetIsRejectedFromCallbacksOfOtherHostOperations()
    {
        GameEventScriptHost? host = null;
        var rejected = new List<string>();
        void TryReset(string origin)
        {
            try { host!.Reset(); }
            catch (InvalidOperationException) { rejected.Add(origin); }
        }

        host = GameEventScriptHost.CreateBuilder()
            .WithRuntimeObserver(new DiscardObserver(() => TryReset("discarded")))
            .WithPublishSink(new TestPublishSink(_ => TryReset("publish")))
            .Build().StartForTest();
        GesContext? captured = null;
        host.Subscribe("Capture", [], (_, context) => captured = context);
        var instance = host.Load(Compile("on Start { emit every 1s named 'beat' Beat() }\non Beat { }"));
        host.Receive(Create("Capture"));
        host.Receive(Create("Start"));
        host.RunToCompletion();

        captured!.Publish(Create("Out"));
        instance.Detach();

        CollectionAssert.AreEqual(new[] { "publish", "discarded" }, rejected);
        Assert.IsTrue(host.IsReady);
        host.Reset();
    }

    private sealed class DiscardObserver(Action discarded) : IGesRuntimeObserver
    {
        public void MessageDiscarded(long id) => discarded();
    }

    private static List<string> RunDelayedScenario(IGesRuntimeObserver? observer)
    {
        var clock = new ManualClock();
        var events = new List<string>();
        var builder = GameEventScriptHost.CreateBuilder()
            .WithClock(clock)
            .WithPublishSink(new TestPublishSink(message => events.Add(clock.ElapsedMicroseconds + " publish " + message.Name)));
        if (observer is not null) builder.WithRuntimeObserver(observer);
        var host = builder.Build().StartForTest();
        host.Load(Compile("on Work { emit after 1s Later(); publish after 2s Out(); emit after 1s Later() }"));
        host.Subscribe("Later", [], (message, _) => events.Add(clock.ElapsedMicroseconds + " " + message.Name));

        host.Receive(Create("Work"));
        host.RunToCompletion();
        events.Add("delay " + host.NextMessageDelay);
        clock.ElapsedMicroseconds = 1_000_000;
        host.RunToCompletion();
        clock.ElapsedMicroseconds = 2_000_000;
        host.RunToCompletion();
        events.Add("delay " + (host.NextMessageDelay?.ToString() ?? "none"));
        return events;
    }

    private sealed class ManualClock : IGesClock
    {
        public long ElapsedMicroseconds { get; set; }
    }

    private static GameEventScriptProgram Compile(string source)
        => new GesProgramBuilder().AddScript(source).WithSchemas(GesSchemaSet.Parse("extension :randomTest { function overpush() → :Number, function leak() → :Number }")).WithImports(":randomTest").Compile();

    private static void UpdateMaximum(ref int target, int candidate)
    {
        int current;
        do
        {
            current = Volatile.Read(ref target);
            if (candidate <= current) return;
        }
        while (Interlocked.CompareExchange(ref target, candidate, current) != current);
    }

    private static GesExecutionResult ExecuteOneFrameOnNewThread(GameEventScriptHost host, int budget = 1)
    {
        var result = default(GesExecutionResult);
        var thread = new Thread(() => result = host.ExecuteFrame(budget));
        thread.Start();
        thread.Join();
        return result;
    }

    private sealed class RandomScopeExtensionRegistry : IGesExtensionRegistry
    {
        internal static RandomScopeExtensionRegistry Instance { get; } = new();

        private static readonly IGesExtensionFunction Overpush = new RandomScopeOverpushExtension();
        private static readonly IGesExtensionFunction Leak = new RandomScopeLeakExtension();

        public IGesExtensionFunction? Resolve(GesExtensionReference reference)
        {
            if (reference.ExtensionName != "randomTest" || reference.ArgumentLabels.Count != 0) return null;
            return reference.FunctionName switch
            {
                "overpush" => Overpush,
                "leak" => Leak,
                _ => null
            };
        }
    }

    private sealed class RandomScopeOverpushExtension : IGesExtensionFunction
    {
        public void Invoke(GesExtensionCall call)
        {
            Assert.IsTrue(call.Random.Push(7L));
            Assert.IsFalse(call.Random.Push(8L));
            _ = call.Random.NextInclusiveInteger(1, 100);
            Assert.IsFalse(call.Context.Emit("Rejected"));
            call.SetInteger(99);
        }
    }

    private sealed class RandomScopeLeakExtension : IGesExtensionFunction
    {
        public void Invoke(GesExtensionCall call)
        {
            Assert.IsTrue(call.Random.Push(7L));
            _ = call.Random.NextInclusiveInteger(1, 100);
            call.SetInteger(99);
        }
    }

}
