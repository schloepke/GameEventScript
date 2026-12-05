// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// Host subscription counting and its lifecycle through the embedding API (specs/HostRuntime.md#subscriptions), which the
// Markdown transport cannot drive: an embedding's refusal, a failed initialization, a reset, and the builder's rules for
// routes and store listeners.
[TestClass]
public sealed class GesSubscriptionTests
{
    private const string Schemas = """
        schema :Contact as { label: :Text max 16 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        """;

    private const string Counter = """
        module main
        on Sub { emit Out(value: subscribe @Target) }
        on Un { emit Out(value: unsubscribe @Target) }
        """;

    private static readonly IReadOnlyList<GesHandleType> HandleTypes = GesSchemaSet.Parse([new GesSchemaSource("targets.gess", Schemas)]).HandleTypes;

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
    public void RefusingAnUnheldTargetChangesNothing()
    {
        var (host, route, observer, _, _) = Start(Counter);

        Assert.IsFalse(host.RefuseSubscription(Store, GesSubscriptionRefusal.NotVisible));
        Assert.IsEmpty(observer.Refused);
        Assert.IsEmpty(route.Events);
        Assert.ThrowsExactly<ArgumentNullException>(() => host.RefuseSubscription(null!, GesSubscriptionRefusal.Limit));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => host.RefuseSubscription(Store, (GesSubscriptionRefusal)99));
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
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithStoreListener("Target", new Listener()).WithStoreListener("Target", new Listener()));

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
        => new GesProgramBuilder().WithHandleTypes(HandleTypes, GesHandleAccess.Cached).AddScript(script).Compile();

    private static List<string> Listen(GameEventScriptHost host)
    {
        var seen = new List<string>();
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), new SeenHandler(seen));
        return seen;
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

        public void Unsubscribe(GesSubscriptionTarget target) => Events.Add("unsubscribe " + target);

        public bool SubscribesStore(string typeName) => false;
    }

    // A network cache that cannot reach the owner: every read fails the reading handler.
    private sealed class Failing : IGesHandleResolver
    {
        public GesHandleAuthority Authority => GesHandleAuthority.Cache;

        public void Resolve(GesHandleResolveCall call) => throw new InvalidOperationException("The owner is offline.");

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => throw new InvalidOperationException("The owner is offline.");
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
