// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// Host subscription counting and its lifecycle through the embedding API (specs/HostRuntime.md#subscriptions), which the
// Markdown transport cannot drive: an embedding's refusal, a failed initialization, a reset, the release order and fatal
// route errors, and the builder's rules for routes and store listeners.
[TestClass]
public sealed class GesSubscriptionTests
{
    private const string Schemas = """
        schema :Contact as { label: :Text max 16 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        """;

    private const string Strong = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        projection :Strong of :Contact as { label, strength } where strength > 50
        """;

    private const string Counter = """
        module main
        on Sub { emit Out(value: subscribe @Target) }
        on Un { emit Out(value: unsubscribe @Target) }
        """;

    private const string Entries = """
        module main
        on Sub(target as @Target) { subscribe target }
        on Drop(target as @Target) { unsubscribe target }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("targets.gess", Schemas)]);

    private static readonly IReadOnlyList<GesHandleType> HandleTypes = Set.HandleTypes;

    private static readonly GesSubscriptionTarget Store = GesSubscriptionTarget.ForStore("Target");

    [TestMethod]
    public void TheRouteHearsOnlyTheFirstAndTheLastHolder()
    {
        var (host, route, _, _, seen) = Start(Counter, Counter);

        Send(host, "Sub");
        CollectionAssert.AreEqual(new[] { "true", "true" }, seen);
        CollectionAssert.AreEqual(new[] { "subscribe @Target" }, route.Events);

        Send(host, "Un");
        CollectionAssert.AreEqual(new[] { "subscribe @Target", "unsubscribe @Target" }, route.Events);
    }

    [TestMethod]
    public void DetachReleasesTheInstancesSubscriptions()
    {
        var (host, route, _, instances, _) = Start(Counter, Counter);
        Send(host, "Sub");

        Assert.IsTrue(instances[0].Detach());
        CollectionAssert.AreEqual(new[] { "subscribe @Target" }, route.Events);
        Assert.IsTrue(instances[1].Detach());
        CollectionAssert.AreEqual(new[] { "subscribe @Target", "unsubscribe @Target" }, route.Events);
    }

    [TestMethod]
    public void ARefusalEndsTheTargetHostWideWithoutTellingTheRoute()
    {
        var (host, route, observer, _, seen) = Start(Counter, Counter);
        Send(host, "Sub");

        Assert.IsTrue(host.RefuseSubscription(Store, GesSubscriptionRefusal.Limit));
        CollectionAssert.AreEqual(new[] { "@Target Limit" }, observer.Refused);
        CollectionAssert.AreEqual(new[] { "subscribe @Target" }, route.Events);
        Assert.IsFalse(host.RefuseSubscription(Store, GesSubscriptionRefusal.Limit), "The refused target has no holder left.");

        seen.Clear();
        Send(host, "Un");
        CollectionAssert.AreEqual(new[] { "false", "false" }, seen);
        CollectionAssert.AreEqual(new[] { "subscribe @Target" }, route.Events);

        Send(host, "Sub");
        CollectionAssert.AreEqual(new[] { "subscribe @Target", "subscribe @Target" }, route.Events);
    }

    [TestMethod]
    public void RefusingAnUnheldTargetOnlyReportsIt()
    {
        var (host, route, observer, _, _) = Start(Counter);

        Assert.IsFalse(host.RefuseSubscription(Store, GesSubscriptionRefusal.Missing));
        CollectionAssert.AreEqual(new[] { "@Target Missing" }, observer.Refused, "A route's own subscription, such as a static one, is still reported.");
        Assert.IsEmpty(route.Events);
        Assert.ThrowsExactly<ArgumentNullException>(() => host.RefuseSubscription(null!, GesSubscriptionRefusal.Limit));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => host.RefuseSubscription(Store, (GesSubscriptionRefusal)99));
    }

    [TestMethod]
    public void DetachAndResetReleaseInSubscriptionOrder()
    {
        var (host, route, _, instances, _) = Start(Entries);
        Send(host, "Sub", 3, 1, 2);
        Send(host, "Drop", 3);
        Send(host, "Sub", 4);
        route.Events.Clear();

        host.Reset();
        CollectionAssert.AreEqual(new[] { "unsubscribe @Target:1", "unsubscribe @Target:2", "unsubscribe @Target:4" }, route.Events);

        (host, route, _, instances, _) = Start(Entries);
        Send(host, "Sub", 3, 1, 2);
        Send(host, "Drop", 3);
        Send(host, "Sub", 4);
        route.Events.Clear();

        Assert.IsTrue(instances[0].Detach());
        CollectionAssert.AreEqual(new[] { "unsubscribe @Target:1", "unsubscribe @Target:2", "unsubscribe @Target:4" }, route.Events);
    }

    [TestMethod]
    public void DetachReleasesEveryTargetBeforeItRaisesTheFirstFatalRouteError()
    {
        var (host, route, _, instances, _) = Start(Entries);
        Send(host, "Sub", 3, 1, 2);
        route.Events.Clear();
        route.FatalOn = "@Target:3";

        Assert.ThrowsExactly<Fatal>(() => instances[0].Detach());
        CollectionAssert.AreEqual(new[] { "unsubscribe @Target:3", "unsubscribe @Target:1", "unsubscribe @Target:2" }, route.Events);
        Assert.IsFalse(host.RefuseSubscription(GesSubscriptionTarget.ForHandle(GesHandle.Create("Target", GesValue.GesInteger(1)), false), GesSubscriptionRefusal.Limit));
    }

    [TestMethod]
    public void AFailedLaterInitializationReleasesItsSubscriptions()
    {
        var (host, route, _, _, _) = Start();
        var instance = host.Load(Compile("module late\non initialization {\n  subscribe @Target\n  emit Out(value: @Target[:count])\n}"));
        host.RunToCompletion();

        Assert.AreEqual(GesStartState.RuntimeError, instance.StartResult!.Value.State);
        CollectionAssert.AreEqual(new[] { "subscribe @Target", "unsubscribe @Target" }, route.Events);
        Assert.IsFalse(host.RefuseSubscription(Store, GesSubscriptionRefusal.Limit));
    }

    [TestMethod]
    public void AFailedInitialGroupReleasesEverySubscription()
    {
        var route = new Route();
        var host = Build(route, new Errors());
        host.Load(Compile("module first\non initialization { subscribe @Target }"));
        host.Load(Compile("module second\non initialization { emit Out(value: @Target[:count]) }"));

        Assert.AreEqual(GesStartState.RuntimeError, host.Start().State);
        CollectionAssert.AreEqual(new[] { "subscribe @Target", "unsubscribe @Target" }, route.Events);
    }

    [TestMethod]
    public void ResetEndsTheSubscriptionsAtTheRoute()
    {
        var (host, route, _, _, _) = Start(Counter);
        Send(host, "Sub");

        host.Reset();

        CollectionAssert.AreEqual(new[] { "subscribe @Target", "unsubscribe @Target" }, route.Events);
        Assert.IsFalse(host.RefuseSubscription(Store, GesSubscriptionRefusal.Limit));
    }

    [TestMethod]
    public void TheBuilderKeepsListenersOnOwnedTypesAndRoutesOnOthers()
    {
        var type = HandleTypes[0];
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithChangeRoute(type, new Route()).WithStoreListener("Target", new Listener()));
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithStoreListener("Target", new Listener()).WithChangeRoute(type, new Route()));
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithHandleResolver(type, new Failing()).WithStoreListener("Target", new Listener()));
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithStoreListener("Target", new Listener()).WithHandleResolver(type, new Failing()));
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithStoreListener("Transaction", new Listener()));
        // A type takes several listeners, but each one once.
        var listener = new Listener();
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithStoreListener("Target", listener).WithStoreListener("Target", listener));
        GameEventScriptHost.CreateBuilder().WithStoreListener("Target", listener).WithStoreListener("Target", new Listener()).Build();

        GameEventScriptHost.CreateBuilder().WithHandleResolver(type, new Owner()).WithStoreListener("Target", new Listener()).Build();
        GameEventScriptHost.CreateBuilder().WithStoreListener("Target", new Listener()).WithHandleResolver(type, new Owner()).Build();
        GameEventScriptHost.CreateBuilder().WithHandleResolver(type, new Failing()).WithChangeRoute(type, new Route()).Build();
    }

    [TestMethod]
    public void AFailingListenerIsReportedAndTheCommitStands()
    {
        var observer = new Errors();
        var listener = new Listener { Fails = true };
        var host = GameEventScriptHost.CreateBuilder().WithStoreListener("Unit", listener).WithRuntimeObserver(observer).Build();
        host.Load(new GesProgramBuilder().AddScript("""
            module main
            record :Unit as { hp: :Number default 50 }
            handle @Unit of :Unit with id :Number integer between 1 and 99
            on Set { transaction { set @Unit(1).hp to 7 } }
            on Read { emit Out(value: @Unit(1).hp) }
            """).Compile());
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var seen = Listen(host);

        Send(host, "Set");
        Send(host, "Read");

        Assert.AreEqual(1, listener.Calls);
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeStoreListenerFailure }, observer.Codes);
        CollectionAssert.AreEqual(new[] { "7" }, seen);
    }

    [TestMethod]
    public void AFilteredWatchOfACacheFollowsWhatTheCacheApplies()
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("strong.gess", Strong)]);
        var types = set.HandleTypes;
        var cache = new Cache();
        cache.Held[Id(3)] = Contact("Alpha", 20);
        cache.Held[Id(4)] = Contact("Bravo", 80);
        cache.Held[Id(5)] = Contact("Gamma", 60);
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(types[0], cache).WithChangeRoute(types[0], new Route()).Build();
        host.Load(new GesProgramBuilder().ImportHandles(set, GesHandleAccess.Cached).AddScript("""
            module main
            on Go {
              let before be emit on creation of @Target(:Strong) Early()
              subscribe @Target
              let enter be emit on every creation of @Target(:Strong) as entered named 'enter' Entered(target: entered)
              let leave be emit on every removal of @Target(:Strong) as left named 'leave' Left(target: left)
              let change be emit on every change of @Target(:Strong) as changed named 'change' Changed(target: changed)
              emit Out(value: before)
              emit Out(value: enter and leave and change)
            }
            on Early {}
            on Probe(target as @Target(:Strong)) { emit Out(value: emit on creation of target Out(value: 'born')) }
            on Entered(target as @Target(:Strong) resolved) { emit Out(value: 'enter ' + target.label) }
            on Left(target as @Target(:Strong)) { emit Out(value: 'leave') }
            on Changed(target as @Target(:Strong) resolved) { emit Out(value: 'change ' + target.label) }
            """).Compile());
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var seen = Listen(host);

        // Without a covering subscription the watch is not set up; with one it is.
        Send(host, "Go");
        CollectionAssert.AreEqual(new[] { "false", "true" }, seen);

        // A cached entry watch holds nothing as it is set up: a member's creation waits for a reported one.
        seen.Clear();
        Send(host, "Probe", 4);
        CollectionAssert.AreEqual(new[] { "true" }, seen);

        // Entering the view is a creation, a change inside it a change, a removal by the owner leaving it.
        seen.Clear();
        cache.Held[Id(3)] = Contact("Alpha", 70);
        cache.Held[Id(4)] = Contact("Bravo", 90);
        cache.Held.Remove(Id(5));
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(3)), new(GesHandleChangeKind.Changed, Target(4)), new(GesHandleChangeKind.Removed, Target(5))]);
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { "enter Alpha", "leave", "change Bravo" }, seen);

        // An eviction reports nothing and keeps the membership; a later creation of the evicted entry enters afresh.
        seen.Clear();
        cache.Held.Remove(Id(4));
        host.ReportChanges([]);
        host.RunToCompletion();
        Assert.IsEmpty(seen);
        cache.Held[Id(3)] = Contact("Able", 75);
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(3))]);
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { "change Able" }, seen);
        seen.Clear();
        cache.Held[Id(4)] = Contact("Bravo", 95);
        host.ReportChanges([new(GesHandleChangeKind.Created, Target(4))]);
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { "born", "enter Bravo" }, seen);

        // Leaving the filter by a change is a removal.
        seen.Clear();
        cache.Held[Id(3)] = Contact("Able", 10);
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(3))]);
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { "leave" }, seen);
    }

    [TestMethod]
    public void AnAcceptanceTakesAFilteredCacheWatchsMembershipWithoutFiring()
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("strong.gess", Strong)]);
        var types = set.HandleTypes;
        var cache = new Cache();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(types[0], cache).WithChangeRoute(types[0], new Route()).Build();
        host.Load(new GesProgramBuilder().ImportHandles(set, GesHandleAccess.Cached).AddScript("""
            module main
            on Go {
              subscribe @Target
              emit on every creation of @Target(:Strong) as entered named 'enter' Entered(target: entered)
              emit on every removal of @Target(:Strong) as left named 'leave' Left(target: left)
              emit on every change of @Target(:Strong) as changed named 'change' Changed(target: changed)
            }
            on Entered(target as @Target(:Strong) resolved) { emit Out(value: 'enter ' + target.label) }
            on Left(target as @Target(:Strong)) { emit Out(value: 'leave') }
            on Changed(target as @Target(:Strong) resolved) { emit Out(value: 'change ' + target.label) }
            """).Compile());
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var seen = Listen(host);
        Send(host, "Go");

        // The initial state fills the cache unreported; the acceptance takes the members from it and fires nothing.
        cache.Held[Id(4)] = Contact("Bravo", 80);
        cache.Held[Id(5)] = Contact("Gamma", 60);
        Assert.IsTrue(host.AcceptSubscription(Store));
        host.RunToCompletion();
        Assert.IsEmpty(seen);

        cache.Held[Id(4)] = Contact("Bravo", 90);
        cache.Held.Remove(Id(5));
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(4)), new(GesHandleChangeKind.Removed, Target(5))]);
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { "leave", "change Bravo" }, seen);

        Assert.IsFalse(host.AcceptSubscription(GesSubscriptionTarget.ForHandle(Target(9), false)), "No instance holds the entry target.");
        Assert.ThrowsExactly<ArgumentNullException>(() => host.AcceptSubscription(null!));
        Assert.IsFalse(GameEventScriptHost.CreateBuilder().Build().AcceptSubscription(Store), "A type without a route is not accepted.");
    }

    // An acceptance runs outside any handler, so a failing listing or an entry that does not fit the view reaches the
    // observer instead of escaping the pump, and the entry does not become a member.
    [TestMethod]
    public void AFaultWhileAnAcceptanceTakesTheMembershipReachesTheObserver()
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("strong.gess", Strong)]);
        var types = set.HandleTypes;
        var cache = new Cache();
        var observer = new Errors();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(types[0], cache).WithChangeRoute(types[0], new Route()).WithRuntimeObserver(observer).Build();
        host.Load(new GesProgramBuilder().ImportHandles(set, GesHandleAccess.Cached).AddScript("""
            module main
            on Go {
              subscribe @Target
              emit on every creation of @Target(:Strong) as entered named 'enter' Entered(target: entered)
            }
            on Entered(target as @Target(:Strong)) { emit Out(value: 'enter') }
            """).Compile());
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var seen = Listen(host);
        Send(host, "Go");

        cache.Held[Id(4)] = Contact("Bravo", 80);
        cache.ListingFails = true;
        Assert.IsTrue(host.AcceptSubscription(Store));
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { "runtime.handleResolveFailed" }, observer.Codes);

        cache.ListingFails = false;
        cache.Held[Id(4)] = GesValue.GesRecord("Contact", ("label", GesValue.GesText("Bravo")), ("strength", GesValue.GesInteger(500)));
        Assert.IsTrue(host.AcceptSubscription(Store));
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { "runtime.handleResolveFailed", "runtime.invalidHandleState" }, observer.Codes);
        Assert.IsEmpty(seen);

        // Neither acceptance made the entry a member, so its reported change into the view enters it.
        cache.Held[Id(4)] = Contact("Bravo", 80);
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(4))]);
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { "enter" }, seen);
    }

    private static GesHandle Target(long id) => GesHandle.Create("Target", Id(id));

    private static GesValue Id(long id) => GesValue.GesInteger(id);

    private static GesValue Contact(string label, long strength) => GesValue.GesRecord("Contact", ("label", GesValue.GesText(label)), ("strength", GesValue.GesInteger(strength)));

    private static (GameEventScriptHost Host, Route Route, Errors Observer, List<GesProgramInstance> Instances, List<string> Seen) Start(params string[] scripts)
    {
        var route = new Route();
        var observer = new Errors();
        var host = Build(route, observer);
        var instances = scripts.Select(script => host.Load(Compile(script))).ToList();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return (host, route, observer, instances, Listen(host));
    }

    private static GameEventScriptHost Build(Route route, Errors observer)
        => GameEventScriptHost.CreateBuilder().WithHandleResolver(HandleTypes[0], new Failing()).WithChangeRoute(HandleTypes[0], route).WithRuntimeObserver(observer).Build();

    private static GameEventScriptProgram Compile(string script)
        => new GesProgramBuilder().ImportHandles(Set, GesHandleAccess.Cached).AddScript(script).Compile();

    private static List<string> Listen(GameEventScriptHost host)
    {
        var seen = new List<string>();
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), new SeenHandler(seen));
        return seen;
    }

    private static void Send(GameEventScriptHost host, string name, params long[] targets)
    {
        foreach (var target in targets)
        {
            var handle = GesValue.GesHandle(GesHandle.Create("Target", GesValue.GesInteger(target)));
            Assert.IsTrue(host.Receive(GameEventScriptMessage.Create(name, [new GesMessageArgument("target", handle)])));
            host.RunToCompletion();
        }
    }

    private static void Send(GameEventScriptHost host, string name)
    {
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create(name, [])));
        host.RunToCompletion();
    }

    private sealed class Route : IGesChangeRoute
    {
        public List<string> Events { get; } = [];

        public void Send(long transactionId, GesValue key, IReadOnlyList<GesChangeOperation> operations, bool overwrite) => throw new InvalidOperationException("No change is sent.");

        public void Compensate(long transactionId, string typeName) => throw new InvalidOperationException("No change is compensated.");

        public bool Subscribe(GesSubscriptionTarget target)
        {
            Events.Add("subscribe " + target);
            return true;
        }

        public string? FatalOn { get; set; }

        public void Unsubscribe(GesSubscriptionTarget target)
        {
            Events.Add("unsubscribe " + target);
            if (target.ToString() == FatalOn) throw new Fatal(new GesDiagnostic(GesDiagnosticPhase.Runtime, "route.fault", "The route fails."));
        }

        public bool SubscribesStore(string typeName, string projection) => false;
    }

    // A network cache that cannot reach the owner: every read fails the reading handler.
    private sealed class Failing : IGesHandleResolver
    {
        public GesHandleAuthority Authority => GesHandleAuthority.Cache;

        public void Resolve(GesHandleResolveCall call) => throw new InvalidOperationException("The owner is offline.");

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => throw new InvalidOperationException("The owner is offline.");
    }

    // A network cache: it answers only the entries it holds, whatever view a read names, and lists them.
    private sealed class Cache : IGesHandleResolver
    {
        public Dictionary<GesValue, GesValue> Held { get; } = [];

        public GesHandleAuthority Authority => GesHandleAuthority.Cache;

        public void Resolve(GesHandleResolveCall call)
        {
            if (Held.TryGetValue(call.Handle.Id, out var state)) call.SetState(state);
            else call.SetMissing();
        }

        public bool? Contains(GesHandle handle) => Held.ContainsKey(handle.Id);

        public bool ListingFails { get; set; }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root)
            => ListingFails ? throw new InvalidOperationException("The listing fails.") : [.. Held.Keys.Select(id => GesHandle.Create("Target", id))];
    }

    private sealed class Owner : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call) => call.SetMissing();
    }

    private sealed class Listener : IGesStoreListener
    {
        public bool Fails { get; init; }

        public int Calls { get; private set; }

        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
        {
            Calls++;
            if (Fails) throw new InvalidOperationException("The listener fails.");
        }
    }

    private sealed class Fatal(GesDiagnostic diagnostic) : GesFatalRuntimeException(diagnostic);

    private sealed class Errors : IGesRuntimeObserver
    {
        public List<string> Codes { get; } = [];

        public List<string> Refused { get; } = [];

        public void RuntimeError(GesDiagnostic diagnostic) => Codes.Add(diagnostic.Code);

        public void SubscriptionRefused(GesSubscriptionTarget target, GesSubscriptionRefusal reason) => Refused.Add(target + " " + reason);
    }

    private sealed class SeenHandler(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => seen.Add(message.Arguments.GetAsText(0));
    }
}
