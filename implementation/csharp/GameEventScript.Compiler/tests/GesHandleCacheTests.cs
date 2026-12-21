// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// The states a host holds across handlers (specs/HostRuntime.md#state-cache): the limit, the least recently used order,
// the states a running handler keeps, forgetting and the diagnostics. Markdown Conformance covers the unchanged read itself.
[TestClass]
public sealed class GesHandleCacheTests
{
    private const string Schemas = "schema :DroneState as { altitude: :Number integer between 0 and 1000 }\n"
        + "handle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\n"
        + "handle @Rover of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\n"
        + "handle @Plain of :DroneState with id :Number integer between 0 and 255\n";

    private const string Script = """
        module main
        on Seen(drone as @Drone) { emit Out(altitude: drone.altitude) }
        on Driven(rover as @Rover) { emit Out(altitude: rover.altitude) }
        on Aimed(plain as @Plain) { emit Out(altitude: plain.altitude) }
        on Fleet(drones as :List) {
          let first be drones[1]
          let second be drones[2]
          emit Out(altitude: first.altitude + second.altitude)
        }
        on Guarded(drone as @Drone resolved) { emit Out(altitude: drone.altitude) }
        on Swarm(first as @Drone, second as @Drone, third as @Drone) { emit Out(altitude: first.altitude + second.altitude + third.altitude) }
        """;

    [TestMethod]
    public void TheNextHandlerPassesTheHeldVersion()
    {
        var (host, resolver) = Host();
        Read(host, "Seen", "Drone", 7);
        Read(host, "Seen", "Drone", 7);
        CollectionAssert.AreEqual(new[] { "Drone:7 held -", "Drone:7 held 1" }, resolver.Calls);
        Assert.AreEqual(1, resolver.Unchanged);
        Assert.AreEqual(1, host.HandleCacheCount);

        // A new revision answers the state again, and the next handler holds that one.
        resolver.Revision = 2;
        Read(host, "Seen", "Drone", 7);
        Read(host, "Seen", "Drone", 7);
        CollectionAssert.AreEqual(new[] { "Drone:7 held -", "Drone:7 held 1", "Drone:7 held 1", "Drone:7 held 2" }, resolver.Calls);
        Assert.AreEqual(2, resolver.Unchanged);
    }

    [TestMethod]
    public void BatchesAndResolvedArgumentsPassTheHeldVersion()
    {
        var (host, resolver) = Host();
        for (var round = 0; round < 2; round++)
        {
            host.Receive(GameEventScriptMessage.Create("Fleet", [new("drones", GesValue.GesList([Drone(1), Drone(2)]))]));
            host.RunToCompletion();
        }

        CollectionAssert.AreEqual(new[] { "Drone:1 held -", "Drone:2 held -", "Drone:1 held 1", "Drone:2 held 1" }, resolver.Calls);
        resolver.Calls.Clear();
        Read(host, "Guarded", "Drone", 3);
        Read(host, "Guarded", "Drone", 3);
        CollectionAssert.AreEqual(new[] { "Drone:3 held -", "Drone:3 held 1" }, resolver.Calls);
        Assert.AreEqual(3, resolver.Unchanged);
    }

    [TestMethod]
    public void TheLeastRecentlyUsedStatesGoBeyondTheLimit()
    {
        var (host, resolver) = Host(limit: 2);
        Read(host, "Seen", "Drone", 1);
        Read(host, "Seen", "Drone", 2);
        Read(host, "Seen", "Drone", 1);
        Read(host, "Seen", "Drone", 3);
        Assert.AreEqual(2, host.HandleCacheCount);
        Assert.AreEqual(1, host.HandleCacheEvictions);

        // Drone 2 was used least recently; 1 and 3 stay held.
        resolver.Calls.Clear();
        Read(host, "Seen", "Drone", 2);
        Read(host, "Seen", "Drone", 3);
        CollectionAssert.AreEqual(new[] { "Drone:2 held -", "Drone:3 held 1" }, resolver.Calls);
    }

    [TestMethod]
    public void AHandlerKeepsTheStatesItReadBeyondTheLimit()
    {
        var (host, resolver) = Host(limit: 1);
        resolver.Host = host;
        host.Receive(GameEventScriptMessage.Create("Swarm", [new("first", Drone(1)), new("second", Drone(2)), new("third", Drone(3))]));
        host.RunToCompletion();
        // Each read of the handler found the states it read before still held.
        CollectionAssert.AreEqual(new[] { 0, 1, 2 }, resolver.Counts);
        Assert.AreEqual(1, host.HandleCacheCount);
        Assert.AreEqual(2, host.HandleCacheEvictions);
    }

    [TestMethod]
    public void ForgettingDropsHeldStates()
    {
        var (host, resolver) = Host();
        Read(host, "Seen", "Drone", 1);
        Read(host, "Seen", "Drone", 2);
        Read(host, "Driven", "Rover", 1);
        Assert.AreEqual(3, host.HandleCacheCount);

        host.ForgetHandleStates(GesHandle.Create("Drone", GesValue.GesInteger(1)).WithVersion(GesValue.GesInteger(1)));
        Assert.AreEqual(2, host.HandleCacheCount);
        host.ForgetHandleStates("Rover");
        Assert.AreEqual(1, host.HandleCacheCount);
        host.ForgetHandleStates();
        Assert.AreEqual(0, host.HandleCacheCount);
        Assert.AreEqual(0, host.HandleCacheEvictions);

        resolver.Calls.Clear();
        Read(host, "Seen", "Drone", 2);
        CollectionAssert.AreEqual(new[] { "Drone:2 held -" }, resolver.Calls);
        Assert.ThrowsExactly<ArgumentNullException>(() => host.ForgetHandleStates((string)null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.ForgetHandleStates((GesHandle)null!));
    }

    [TestMethod]
    public void AReportedChangeAndAResetDropHeldStates()
    {
        var (host, resolver) = Host(source: true);
        Read(host, "Seen", "Drone", 1);
        Read(host, "Seen", "Drone", 2);
        host.ReportChanges([new GesHandleChange(GesHandleChangeKind.Changed, GesHandle.Create("Drone", GesValue.GesInteger(1)))]);
        host.RunToCompletion();
        Assert.AreEqual(1, host.HandleCacheCount);

        host.Reset();
        Assert.AreEqual(0, host.HandleCacheCount);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        resolver.Calls.Clear();
        Read(host, "Seen", "Drone", 2);
        CollectionAssert.AreEqual(new[] { "Drone:2 held -" }, resolver.Calls);
    }

    [TestMethod]
    public void ATypeWithoutVersionsAndALimitOfZeroHoldNothing()
    {
        var (host, resolver) = Host();
        Read(host, "Aimed", "Plain", 1);
        Read(host, "Aimed", "Plain", 1);
        CollectionAssert.AreEqual(new[] { "Plain:1 held -", "Plain:1 held -" }, resolver.Calls);
        Assert.AreEqual(0, host.HandleCacheCount);

        var (off, offResolver) = Host(limit: 0);
        Read(off, "Seen", "Drone", 1);
        Read(off, "Seen", "Drone", 1);
        CollectionAssert.AreEqual(new[] { "Drone:1 held -", "Drone:1 held -" }, offResolver.Calls);
        Assert.AreEqual(0, off.HandleCacheCount);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GameEventScriptHost.CreateBuilder().WithHandleCacheLimit(-1));
    }

    private static GesValue Drone(long id) => GesValue.GesHandle(GesHandle.Create("Drone", GesValue.GesInteger(id)));

    // Sends the message and checks that its handler read the state.
    private static void Read(GameEventScriptHost host, string message, string type, long id)
    {
        Assert.IsTrue(Outputs.TryGetValue(host, out var output));
        var before = output.Count;
        host.Receive(GameEventScriptMessage.Create(message, [new(type.ToLowerInvariant(), GesValue.GesHandle(GesHandle.Create(type, GesValue.GesInteger(id))))]));
        host.RunToCompletion();
        Assert.HasCount(before + 1, output.Values);
        Assert.AreEqual(GesValue.GesInteger(100 + id), output.Values[^1]);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameEventScriptHost, Out> Outputs = new();

    private static (GameEventScriptHost Host, Revisions Resolver) Host(int? limit = null, bool source = false)
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("drones.gess", Schemas)]);
        var program = new GesProgramBuilder().WithHandleTypes(set.HandleTypes, GesHandleAccess.Unknown).AddScript(Script).Compile();
        var builder = GameEventScriptHost.CreateBuilder();
        if (limit is { } entries) builder.WithHandleCacheLimit(entries);
        var resolver = new Revisions();
        foreach (var type in set.HandleTypes)
        {
            if (source && type.Name == "Drone") builder.WithHandleSource(type, resolver);
            else builder.WithHandleResolver(type, resolver);
        }

        var host = builder.Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var output = new Out();
        host.Subscribe(GesMessageSignature.Create("Out", ["altitude"]), output);
        Outputs.Add(host, output);
        return (host, resolver);
    }

    private sealed class Out : IGesNativeMessageHandler
    {
        public List<GesValue> Values { get; } = [];

        public int Count => Values.Count;

        public void Handle(GameEventScriptMessage message, GesContext context) => Values.Add(message.Arguments.ValueAt(0));
    }

    // Answers unchanged while the held version is the current revision, else the state with that revision; records each
    // call with its held version and, with a host, how many states the host held when it was asked.
    private sealed class Revisions : IGesHandleSource
    {
        public long Revision { get; set; } = 1;

        public List<string> Calls { get; } = [];

        public List<int> Counts { get; } = [];

        public int Unchanged { get; private set; }

        public GameEventScriptHost? Host { get; set; }

        public void Resolve(GesHandleResolveCall call)
        {
            var held = call.HeldVersion;
            Calls.Add($"{call.Handle.TypeName}:{call.Handle.Id.AsInteger()} held {(held.IsNothing ? "-" : held.AsInteger().ToString())}");
            if (Host is { } host) Counts.Add(host.HandleCacheCount);
            var record = GesValue.GesRecord("DroneState", ("altitude", GesValue.GesInteger(100 + call.Handle.Id.AsInteger())));
            if (call.Handle.TypeName == "Plain") call.SetState(record);
            else if (!held.IsNothing && held.AsInteger() == Revision)
            {
                call.SetUnchanged();
                Unchanged++;
            }
            else call.SetState(record, GesValue.GesInteger(Revision));
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => null;

        public void Commit(IReadOnlyList<GesHandleChange> changes)
        {
        }
    }
}
