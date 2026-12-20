// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// The cost of one committed block with top-level verbs, or with verbs at places inside its fields, on a type another host
// owns, whose operations go to a route that answers at once: without bases, and on a type `without overwrite`, whose
// operations carry the bases of the state read. The allocated bytes per block are ratchets; times are printed, not
// asserted. The owner's side measures the same verbs as a change request that the host checks, replays and commits into
// its own storage. Mirrors the Swift tests.
[TestClass]
[DoNotParallelize]
public sealed class RoutedVerbBenchmarkTests
{
    private const int BlocksPerMessage = 64;
    private const int WarmupMessages = 6000;
    private const int MeasuredMessages = 400;
    private const int Samples = 7;

    private const string State = """
        schema :Ship as {
          speed: :Number integer between 0 and 1000
          heading: :Number integer between 0 and 1000
          name: :Text max 20
          tags: :List(:Number integer between 0 and 1000) max 8
        }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
        """;

    private const string Script = """
        module main
        on Steer(ship as @Ship, speed as :Number) {
            if ship.speed < 0 { emit Out(value: 0) }
            for step in (from 1 to 64) as :Range {
                transaction {
                    set ship.speed to speed
                    add step to ship.heading
                    set ship.tags[2] to step
                    append step to ship.tags
                }
            }
        }
        """;

    private const string NestedState = """
        schema :Engine as {
          thrust: :Number integer between 0 and 1000
          heat: :Number integer between 0 and 1000
          marks: :List(:Number integer between 0 and 1000) max 8
        }
        schema :Leg as {
          speed: :Number integer between 0 and 1000
          name: :Text max 20
        }
        schema :Ship as {
          speed: :Number integer between 0 and 1000
          engine: :Engine
          legs: :List(:Leg) max 4
        }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
        """;

    private const string NestedScript = """
        module main
        on Steer(ship as @Ship, speed as :Number) {
            if ship.speed < 0 { emit Out(value: 0) }
            for step in (from 1 to 64) as :Range {
                transaction {
                    set ship.engine.thrust to speed
                    add step to ship.engine.heat
                    set ship.legs[2].speed to step
                    append step to ship.engine.marks
                }
            }
        }
        """;

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    [DataRow("", 720)]
    [DataRow(" without overwrite", 990)]
    public void RoutedTopLevelVerbsCost(string clause, int byteBudget) => Measure("top-level", State, Script, TopLevelShip, clause, byteBudget);

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    [DataRow("", 790)]
    [DataRow(" without overwrite", 1110)]
    public void RoutedNestedVerbsCost(string clause, int byteBudget) => Measure("nested", NestedState, NestedScript, NestedShip, clause, byteBudget);

    private static void Measure(string places, string state, string script, GesValue value, string clause, int byteBudget)
    {
        var type = GesSchemaSet.Parse([new GesSchemaSource("ships.gess", state + clause)]).HandleTypes.Single(type => type.Name == "Ship");
        var program = new GesProgramBuilder().WithHandleTypes([type], GesHandleAccess.AcceptsChanges).AddScript(script).Compile();
        var route = new Route();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(type, new Resolver(value)).WithChangeRoute(type, route).Build();
        route.Host = host;
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var ship = GesValue.GesHandle(GesHandle.Create("Ship", GesValue.GesInteger(1)));

        void Run(int messages)
        {
            for (var message = 0; message < messages; message++)
            {
                host.Receive(GameEventScriptMessage.Create("Steer", [new("ship", ship), new("speed", GesValue.GesInteger(message % 100))]));
                host.RunToCompletion();
            }
        }

        Run(WarmupMessages);
        Assert.AreEqual(WarmupMessages * BlocksPerMessage, route.Blocks);
        Assert.AreEqual(clause.Length == 0 ? 0 : 2 * WarmupMessages * BlocksPerMessage, route.Bases);
        var times = new long[Samples];
        long bytes = 0;
        for (var sample = 0; sample < Samples; sample++)
        {
            bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            Run(MeasuredMessages);
            times[sample] = Stopwatch.GetTimestamp() - start;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        }

        Array.Sort(times);
        const double blocks = MeasuredMessages * BlocksPerMessage;
        var microseconds = times[Samples / 2] * 1_000_000.0 / Stopwatch.Frequency / blocks;
        var fastest = times[0] * 1_000_000.0 / Stopwatch.Frequency / blocks;
        Console.WriteLine($"Routed block{clause} (C#): median {microseconds:0.000} µs, fastest {fastest:0.000} µs, {bytes / blocks:0.0} bytes per block of 4 {places} verbs");
        Assert.IsLessThanOrEqualTo(byteBudget, bytes / blocks);
    }

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void OwnedTopLevelOperationsCost()
    {
        var type = GesSchemaSet.Parse([new GesSchemaSource("ships.gess", State + " without overwrite")]).HandleTypes.Single(type => type.Name == "Ship");
        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(type).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var sink = new Sink();
        var entry = GesHandle.Create("Ship", GesValue.GesInteger(1));
        var start = GesValue.GesRecord("Ship", ("speed", GesValue.GesInteger(1)), ("heading", GesValue.GesInteger(90)), ("name", GesValue.GesText("Nautilus")), ("tags", Tags(1)));
        Submit(new GesChangeRequest(1, 1, [new GesChangeOperation(GesChangeVerb.Set, "Ship", entry, null, start, GesChangeBase.Absent)]));
        // Two requests that undo each other, so that every one of them writes the entry with bases that match.
        GesChangeRequest[] requests = [Request(1, 2, GesChangeVerb.Add), Request(2, 1, GesChangeVerb.Subtract)];

        GesChangeRequest Request(long from, long to, GesChangeVerb turn) => new(1, 2,
        [
            new GesChangeOperation(GesChangeVerb.Set, "Ship", entry, "speed", GesValue.GesInteger(to), Base("speed", from)),
            new GesChangeOperation(turn, "Ship", entry, "heading", GesValue.GesInteger(1)),
            new GesChangeOperation(GesChangeVerb.Set, "Ship", entry, "tags[2]", GesValue.GesInteger(to), Base("tags[2]", from)),
        ]);

        GesChangeBase? Base(string path, long number) => GesChangeBase.Of(type, GesValue.GesMap(("speed", GesValue.GesInteger(number)), ("tags", Tags(number))), path);

        static GesValue Tags(long second) => GesValue.GesList([GesValue.GesInteger(7), GesValue.GesInteger(second)]);

        void Submit(GesChangeRequest request)
        {
            host.SubmitChangeRequest(request, sink);
            host.RunToCompletion();
        }

        void Run(int count)
        {
            for (var index = 0; index < count; index++) Submit(requests[index % 2]);
        }

        const int measured = MeasuredMessages * BlocksPerMessage;
        Run(WarmupMessages * 10);
        Assert.AreEqual(1 + WarmupMessages * 10, sink.Applied);
        var times = new long[Samples];
        long bytes = 0;
        for (var sample = 0; sample < Samples; sample++)
        {
            bytes = GC.GetAllocatedBytesForCurrentThread();
            var begin = Stopwatch.GetTimestamp();
            Run(measured);
            times[sample] = Stopwatch.GetTimestamp() - begin;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        }

        Array.Sort(times);
        var microseconds = times[Samples / 2] * 1_000_000.0 / Stopwatch.Frequency / measured;
        var fastest = times[0] * 1_000_000.0 / Stopwatch.Frequency / measured;
        Console.WriteLine($"Owned request (C#): median {microseconds:0.000} µs, fastest {fastest:0.000} µs, {(double)bytes / measured:0.0} bytes per request of 3 operations");
        Assert.IsLessThanOrEqualTo(6000, (double)bytes / measured);
    }

    private const string WorkflowState = """
        schema :Step as {
          title: :Text max 40
          owner: :Text max 20
          done: :Boolean
          estimate: :Number integer between 0 and 1000
          notes: :List(:Text max 40) max 4
        }
        schema :Workflow as {
          name: :Text max 40
          revision: :Number integer between 0 and 100000
          steps: :List(:Step) max 16
        }
        handle @Workflow of :Workflow with id :Number integer between 0 and 65535
        """;

    // A change request of one operation to an entry of ten steps, as a workflow editor sends it: the host checks it, normalizes
    // the entry and commits it into its own storage. Two requests that undo each other keep the entry's size.
    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void OwnedWorkflowRequestCost()
    {
        var type = GesSchemaSet.Parse([new GesSchemaSource("workflows.gess", WorkflowState)]).HandleTypes.Single(type => type.Name == "Workflow");
        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(type).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var sink = new Sink();
        var entry = GesHandle.Create("Workflow", GesValue.GesInteger(1));
        var steps = new GesValue[10];
        for (var index = 0; index < steps.Length; index++)
            steps[index] = GesValue.GesRecord("Step", ("title", GesValue.GesText($"Step {index + 1} of the release")), ("owner", GesValue.GesText("Ada")),
                ("done", GesValue.GesBoolean(false)), ("estimate", GesValue.GesInteger(10 * index)), ("notes", GesValue.GesList([GesValue.GesText("check"), GesValue.GesText("sign")])));
        var start = GesValue.GesRecord("Workflow", ("name", GesValue.GesText("Release 0.7")), ("revision", GesValue.GesInteger(1)), ("steps", GesValue.GesList(steps)));
        host.SubmitChangeRequest(new GesChangeRequest(1, 1, [new GesChangeOperation(GesChangeVerb.Set, "Workflow", entry, null, start)]), sink);
        host.RunToCompletion();
        GesChangeRequest[] requests =
        [
            new(1, 2, [new GesChangeOperation(GesChangeVerb.Set, "Workflow", entry, "steps[5].done", GesValue.GesBoolean(true))]),
            new(1, 3, [new GesChangeOperation(GesChangeVerb.Set, "Workflow", entry, "steps[5].done", GesValue.GesBoolean(false))]),
        ];

        void Run(int count)
        {
            for (var index = 0; index < count; index++)
            {
                host.SubmitChangeRequest(requests[index % 2], sink);
                host.RunToCompletion();
            }
        }

        const int measured = 20_000;
        Run(measured);
        Assert.AreEqual(1 + measured, sink.Applied);
        var times = new long[Samples];
        long bytes = 0;
        for (var sample = 0; sample < Samples; sample++)
        {
            bytes = GC.GetAllocatedBytesForCurrentThread();
            var begin = Stopwatch.GetTimestamp();
            Run(measured);
            times[sample] = Stopwatch.GetTimestamp() - begin;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        }

        Array.Sort(times);
        var microseconds = times[Samples / 2] * 1_000_000.0 / Stopwatch.Frequency / measured;
        var fastest = times[0] * 1_000_000.0 / Stopwatch.Frequency / measured;
        Console.WriteLine($"Owned workflow request (C#): median {microseconds:0.000} µs, fastest {fastest:0.000} µs, {(double)bytes / measured:0.0} bytes per request of 1 operation on 10 steps");
        Assert.IsLessThanOrEqualTo(32000, (double)bytes / measured);
    }

    private sealed class Sink : IGesChangeAnswerSink
    {
        public int Applied { get; private set; }

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer)
        {
            if (answer.Reason == GesTransactionReason.None) Applied++;
        }
    }

    private static readonly GesValue TopLevelShip = GesValue.GesRecord(
        "Ship",
        ("speed", GesValue.GesInteger(5)),
        ("heading", GesValue.GesInteger(90)),
        ("name", GesValue.GesText("Nautilus")),
        ("tags", GesValue.GesList([GesValue.GesInteger(1), GesValue.GesInteger(2)])));

    private static readonly GesValue NestedShip = GesValue.GesRecord(
        "Ship",
        ("speed", GesValue.GesInteger(5)),
        ("engine", GesValue.GesRecord("Engine", ("thrust", GesValue.GesInteger(5)), ("heat", GesValue.GesInteger(90)), ("marks", GesValue.GesList([GesValue.GesInteger(1)])))),
        ("legs", GesValue.GesList([Leg(1), Leg(2)])));

    private static GesValue Leg(long speed) => GesValue.GesRecord("Leg", ("speed", GesValue.GesInteger(speed)), ("name", GesValue.GesText("Nautilus")));

    private sealed class Resolver(GesValue state) : IGesHandleResolver
    {
        public GesHandleAuthority Authority => GesHandleAuthority.Cache;

        public void Resolve(GesHandleResolveCall call) => call.SetState(state);

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => null;
    }

    // Answers each block at once, so that no transaction stays pending.
    private sealed class Route : IGesChangeRoute
    {
        public GameEventScriptHost? Host { get; set; }

        public int Blocks { get; private set; }

        public int Bases { get; private set; }

        public void Send(long transactionId, GesValue key, IReadOnlyList<GesChangeOperation> operations, bool overwrite)
        {
            Blocks++;
            for (var index = 0; index < operations.Count; index++)
                if (operations[index].Base is not null) Bases++;
            Host!.ReceiveChangeAnswer(transactionId, GesTransactionReason.None);
        }

        public void Compensate(long transactionId, string typeName) => throw new InvalidOperationException("No change is compensated.");

        public bool Subscribe(GesSubscriptionTarget target) => true;

        public void Unsubscribe(GesSubscriptionTarget target)
        {
        }

        public bool SubscribesStore(string typeName, string projection) => false;
    }
}
