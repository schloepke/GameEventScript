// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// Native sources report and take changes through host API calls the Markdown transport has no actions for: batches of
// reported changes, the watched entries a source is told about, the changes a writable source receives and the
// registration faults.
[TestClass]
public sealed class GesOwnershipTests
{
    private const string Schemas = """
        schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }
        handle @Target of :Contact with id :Number integer between 0 and 65535
        """;

    private static GesHandleType TargetType => GesSchemaSet.Parse([new GesSchemaSource("targets.gess", Schemas)]).HandleTypes[0];

    [TestMethod]
    public void AReportedBatchFiresEachWatcherOnceAndAnEmptyBatchNothing()
    {
        var source = new Objects();
        source.States[Target(3)] = Contact("Alpha", 42);
        var (host, seen) = Start("""
            on Watch(target as @Target, other as @Target) {
              emit on every change of target named 'changes' Changed()
              emit on creation of other Created()
              emit on removal of target Removed()
            }
            """, builder => builder.WithHandleResolver(TargetType, source));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Watch",
            [new("target", GesValue.GesHandle(Target(3))), new("other", GesValue.GesHandle(Target(4)))])));
        Pump(host);
        Assert.IsTrue(host.IsWatched("Target"));
        CollectionAssert.AreEqual(new[] { Target(3), Target(4) }, host.WatchedHandles("Target")!.ToArray());
        Assert.IsGreaterThan(0, source.WatchCalls);

        host.ReportChanges([]);
        Pump(host);
        Assert.IsEmpty(seen);

        // Two changes of one entry in one batch fire its `every change` watcher once.
        source.States[Target(3)] = Contact("Alpha", 44);
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(3)), new(GesHandleChangeKind.Changed, Target(3))]);
        Pump(host);
        Assert.AreEqual("Changed", string.Join(",", seen));

        seen.Clear();
        source.States[Target(4)] = Contact("Beta", 1);
        source.States.Remove(Target(3));
        host.ReportChanges([new(GesHandleChangeKind.Created, Target(4)), new(GesHandleChangeKind.Removed, Target(3))]);
        Pump(host);
        CollectionAssert.AreEquivalent(new[] { "Created", "Removed" }, seen);
        Assert.IsFalse(host.IsWatched("Target"));
    }

    [TestMethod]
    public void TheSourceIsToldWhichEntriesAreWatched()
    {
        var source = new Objects();
        source.States[Target(3)] = Contact("Alpha", 42);
        var (host, seen) = Start("on Watch(target as @Target) { emit on change of target Changed() }",
            builder => builder.WithHandleResolver(TargetType, source));
        Assert.IsFalse(host.IsWatched("Target"));
        CollectionAssert.AreEqual(Array.Empty<GesHandle>(), host.WatchedHandles("Target")!.ToArray());

        Send(host, "Watch", 3);
        var watches = source.WatchCalls;
        CollectionAssert.AreEqual(new[] { Target(3) }, host.WatchedHandles("Target")!.ToArray());

        source.States[Target(3)] = Contact("Alpha", 43);
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(3))]);
        Pump(host);
        CollectionAssert.AreEqual(new[] { "Changed" }, seen);
        Assert.IsFalse(host.IsWatched("Target"));
        Assert.IsGreaterThan(watches, source.WatchCalls);
    }

    [TestMethod]
    public void AReportMakesLaterReadsAskTheSourceAgain()
    {
        var source = new Objects();
        source.States[Target(3)] = Contact("Alpha", 42);
        var (host, seen) = Start("on Read(target as @Target) { emit Out(value: target.strength as :Text) }",
            builder => builder.WithHandleResolver(TargetType, source));
        Send(host, "Read", 3);
        source.States[Target(3)] = Contact("Alpha", 50);
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(3))]);
        Send(host, "Read", 3);
        Assert.AreEqual("42,50", string.Join(",", seen));
    }

    [TestMethod]
    public void AWritableSourceTakesTheCommitAndFiresItsWatchersOnce()
    {
        var source = new Objects();
        source.States[Target(3)] = Contact("Alpha", 42);
        var (host, seen) = Start("""
            on Write(target as @Target) {
              emit on change of target Changed()
              transaction { set target.strength to 7 }
              emit Out(value: target.strength as :Text)
            }
            """, builder => builder.WithHandleSource(TargetType, source), GesHandleAccess.Writable);
        Send(host, "Write", 3);
        Assert.HasCount(1, source.Commits);
        var change = source.Commits[0];
        Assert.AreEqual(GesHandleChangeKind.Changed, change.Kind);
        Assert.AreEqual(Target(3), change.Handle);
        Assert.AreEqual(7L, change.State["strength"].AsInteger());
        // The firing is queued at the commit, ahead of the handler's later emit.
        Assert.AreEqual("Changed,7", string.Join(",", seen));
        Assert.AreEqual(0, host.StorageBytes);
    }

    [TestMethod]
    public void AThrowingCommitRejectsTheBlockAsSourceFailed()
    {
        var source = new Objects { FailCommits = true };
        source.States[Target(3)] = Contact("Alpha", 42);
        var (host, seen) = Start("""
            on Write(target as @Target) {
              let result be transaction { set target.strength to 7 }
              emit Out(value: result.reason as :Text, after: target.strength as :Text)
            }
            """, builder => builder.WithHandleSource(TargetType, source), GesHandleAccess.Writable);
        Send(host, "Write", 3);
        CollectionAssert.AreEqual(new[] { "#sourceFailed42" }, seen);
    }

    [TestMethod]
    public void ReportsAndSecondSourcesAreFaults()
    {
        var source = new Objects();
        var type = TargetType;
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithHandleResolver(type, source).WithHandleSource(type, source));
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithHandleStorage(type).WithHandleResolver(type, source));
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithHandleSource(type, new Objects { Cached = true }));

        // The host's own storage is no native source, so nothing reports changes to it.
        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(type).Build();
        Assert.ThrowsExactly<ArgumentException>(() => host.ReportChanges([new(GesHandleChangeKind.Changed, Target(1))]));
        Assert.ThrowsExactly<ArgumentException>(() => host.ReportChanges([new(GesHandleChangeKind.Changed, GesHandle.Create("Drone", GesValue.GesInteger(1)))]));
    }

    [TestMethod]
    public void TheHostNamespaceNeedsTheLibrary()
    {
        const string Source = "on Go { emit Out(value: :host.storage().bytes as :Text) }";
        var exception = Assert.ThrowsExactly<GesCompileException>(() => new GesProgramBuilder().AddScript(Source).Compile());
        Assert.AreEqual("validate.missingCallable", exception.Diagnostics[0].Code);
        Assert.IsNotNull(new GesProgramBuilder().WithExternalTypeCatalog(GesHostLibrary.Catalog()).AddScript(Source).Compile());
    }

    private static (GameEventScriptHost Host, List<string> Seen) Start(string script, Func<GesHostBuilder, GesHostBuilder> configure, GesHandleAccess access = GesHandleAccess.Unknown)
    {
        GameEventScriptProgram program;
        try
        {
            program = new GesProgramBuilder().WithHandleTypes([TargetType], access).AddScript(script).Compile();
        }
        catch (GesCompileException exception)
        {
            throw new AssertFailedException(string.Join("; ", exception.Diagnostics.Select(item => item.Code + " " + item.Message)));
        }

        var host = configure(GameEventScriptHost.CreateBuilder()).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var seen = new List<string>();
        var handler = new SeenHandler(seen);
        foreach (var name in new[] { "Store", "Created", "Removed", "Changed" }) host.Subscribe(GesMessageSignature.Create(name, []), handler);
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), handler);
        host.Subscribe(GesMessageSignature.Create("Out", ["value", "after"]), handler);
        return (host, seen);
    }

    private static void Send(GameEventScriptHost host, string name, long id)
    {
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create(name, [new("target", GesValue.GesHandle(Target(id)))])));
        Pump(host);
    }

    private static void Pump(GameEventScriptHost host) => Assert.AreEqual(GesExecutionState.Completed, host.RunToCompletion().State);

    private static GesHandle Target(long id) => GesHandle.Create("Target", GesValue.GesInteger(id));

    private static GesValue Contact(string label, long strength)
        => GesValue.GesRecord("Contact", ("label", GesValue.GesText(label)), ("strength", GesValue.GesInteger(strength)));

    private sealed class Objects : IGesHandleSource
    {
        public Dictionary<GesHandle, GesValue> States { get; } = [];

        public List<GesHandleChange> Commits { get; } = [];

        public int WatchCalls { get; private set; }

        public bool FailCommits { get; init; }

        public bool Cached { get; init; }

        public GesHandleAuthority Authority => Cached ? GesHandleAuthority.Cache : GesHandleAuthority.Authoritative;

        public void Resolve(GesHandleResolveCall call)
        {
            if (States.TryGetValue(call.Handle, out var state)) call.SetState(state);
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [.. States.Keys];

        public void WatchesChanged(GameEventScriptHost host) => WatchCalls++;

        public void Commit(IReadOnlyList<GesHandleChange> changes)
        {
            if (FailCommits) throw new InvalidOperationException("The source is offline.");
            foreach (var change in changes)
            {
                Commits.Add(change);
                if (change.Kind == GesHandleChangeKind.Removed) States.Remove(change.Handle);
                else States[change.Handle] = change.State;
            }
        }
    }

    private sealed class SeenHandler(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context)
        {
            if (message.Arguments.Count == 0) seen.Add(message.Name);
            else
            {
                var text = "";
                for (var index = 0; index < message.Arguments.Count; index++) text += message.Arguments.GetAsText(index);
                seen.Add(text);
            }
        }
    }
}
