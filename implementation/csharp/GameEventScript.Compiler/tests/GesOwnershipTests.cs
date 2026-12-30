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
        handle @Drone of :Contact with id :Number integer between 0 and 65535
        """;

    private static GesHandleType TargetType => HandleTypes[0];

    private static GesHandleType DroneType => HandleTypes[1];

    private static IReadOnlyList<GesHandleType> HandleTypes => Set.HandleTypes;

    private static GesSchemaSet Set => GesSchemaSet.Parse([new GesSchemaSource("targets.gess", Schemas)]);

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
    public void ABlockThatFaultsLeavesNoShadowForTheNextBlock()
    {
        var source = new Objects();
        source.States[Target(3)] = Contact("Alpha", 42);
        source.States[Target(4)] = Contact("Beta", 1);
        source.FailResolve.Add(Target(4));
        var (host, _) = Start("""
            on Both(target as @Target, other as @Target) { transaction { set target.strength to 1; set other.strength to 2 } }
            on Add(target as @Target) { transaction { add 1 to target.strength } }
            """, builder => builder.WithHandleSource(TargetType, source), GesHandleAccess.Writable);
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Both",
            [new("target", GesValue.GesHandle(Target(3))), new("other", GesValue.GesHandle(Target(4)))])));
        host.RunToCompletion();
        Assert.IsEmpty(source.Commits);

        // The source changes the entry itself; the next block starts from that state, not from the faulted block's shadow.
        source.States[Target(3)] = Contact("Alpha", 50);
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(3))]);
        Send(host, "Add", 3);
        Assert.HasCount(1, source.Commits);
        Assert.AreEqual(51L, source.Commits[0].State["strength"].AsInteger());
        Assert.AreEqual("Alpha", source.Commits[0].State["label"].AsText());
    }

    [TestMethod]
    public void ABlockThatWritesTwoSourcesCallsNeitherAndFiresNothing()
    {
        // One object registered for two types is still two sources: each type takes its own Commit call.
        var targets = new Objects();
        targets.States[Target(3)] = Contact("Alpha", 42);
        targets.States[Drone(3)] = Contact("Drone", 5);
        var (host, seen) = Start("""
            on Write(target as @Target, drone as @Drone) {
              emit on change of target Changed()
              let result be transaction { set target.strength to 7; set drone.strength to 8 }
              emit Out(value: result.reason as :Text, after: target.strength as :Text)
            }
            """, builder => builder.WithHandleSource(TargetType, targets).WithHandleSource(DroneType, targets), GesHandleAccess.Writable);
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Write",
            [new("target", GesValue.GesHandle(Target(3))), new("drone", GesValue.GesHandle(Drone(3)))])));
        Pump(host);
        Assert.IsEmpty(targets.Commits);
        Assert.AreEqual("#severalSources42", string.Join(",", seen));
    }

    [TestMethod]
    public void AFailingSourceDoesNotFireARemovalWatchAtOnce()
    {
        var source = new Objects { FailContains = true };
        source.States[Target(3)] = Contact("Alpha", 42);
        var observer = new Errors();
        var (host, seen) = Start("on Watch(target as @Target) { emit on removal of target Removed() }",
            builder => builder.WithHandleResolver(TargetType, source).WithRuntimeObserver(observer));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Watch", [new("target", GesValue.GesHandle(Target(3)))])));
        host.RunToCompletion();
        Assert.IsEmpty(seen);
        Assert.IsFalse(host.IsWatched("Target"));
        CollectionAssert.Contains(observer.Codes, GesDiagnosticCodes.RuntimeHandleResolveFailed);
    }

    [TestMethod]
    public void AHiddenEntryHoldsNeitherCreationNorRemovalAtOnce()
    {
        var source = new Objects();
        source.States[Target(3)] = Contact("Alpha", 42);
        source.Hidden.Add(Target(3));
        var (host, seen) = Start("""
            on Watch(target as @Target) {
              emit on removal of target Removed()
              emit on creation of target Created()
            }
            """, builder => builder.WithHandleResolver(TargetType, source));
        Send(host, "Watch", 3);
        Assert.IsEmpty(seen);
        Assert.IsTrue(host.IsWatched("Target"));
    }

    [TestMethod]
    public void ABlockThatWritesAHiddenEntryIsRejected()
    {
        var source = new Objects();
        source.States[Target(3)] = Contact("Alpha", 42);
        source.Hidden.Add(Target(3));
        var (host, seen) = Start("""
            on Write(target as @Target) {
              let result be transaction { set target.strength to 7 }
              emit Out(value: result.reason as :Text)
            }
            """, builder => builder.WithHandleSource(TargetType, source), GesHandleAccess.Writable);
        Send(host, "Write", 3);
        Assert.IsEmpty(source.Commits);
        CollectionAssert.AreEqual(new[] { "#sourceFailed" }, seen);
    }

    [TestMethod]
    public void WatchedHandlesAreKeysWithoutAVersion()
    {
        var source = new Objects();
        source.States[Target(3)] = Contact("Alpha", 42);
        var (host, _) = Start("""
            on Watch(target as @Target, other as @Target) {
              emit on change of target Changed()
              emit on change of other Changed()
            }
            """, builder => builder.WithHandleResolver(TargetType, source));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Watch",
            [new("target", GesValue.GesHandle(Target(3).WithVersion(GesValue.GesInteger(5)))), new("other", GesValue.GesHandle(Target(3)))])));
        Pump(host);
        var watched = host.WatchedHandles("Target")!;
        Assert.HasCount(1, watched);
        Assert.IsFalse(watched[0].HasVersion);
    }

    [TestMethod]
    public void PrintingReadsEachKindOfSource()
    {
        // A read-only source prints nothing before its first applied report, then what it reads, in key order.
        var source = new Objects();
        source.States[Target(9)] = Contact("Alpha", 42);
        source.States[Target(3)] = Contact("Beta", 0);
        source.Hidden.Add(Target(5));
        source.States[Target(5)] = Contact("Hidden", 1);
        var (host, _) = Start("on Read(target as @Target) { }", builder => builder.WithHandleResolver(TargetType, source));
        Assert.AreEqual(":Store(@Target)\n", host.PrintStores(["Target"]));
        host.ReportChanges([new(GesHandleChangeKind.Changed, Target(9))]);
        Pump(host);
        Assert.AreEqual(":Store(@Target)\n3: [label: \"Beta\", strength: 0]\n9: [label: \"Alpha\", strength: 42]\n", host.PrintStores(["Target"]));
        Assert.AreEqual("", host.PrintStores());

        // A writable source prints what it holds and loads it back; the host's own storage prints its entries.
        var writable = new Objects();
        writable.States[Target(1)] = Contact("One", 1);
        var (written, _) = Start("on Read(target as @Target) { }", builder => builder.WithHandleSource(TargetType, writable), GesHandleAccess.Writable);
        var printed = written.PrintStores(["Target"]);
        Assert.AreEqual(":Store(@Target)\n1: [label: \"One\", strength: 1]\n", printed);
        writable.States.Clear();
        Assert.IsTrue(written.LoadStores(printed).IsCommitted);
        Assert.AreEqual(printed, written.PrintStores(["Target"]));
        Assert.AreEqual("", written.PrintStores());

        var (stored, _) = Start("""
            on Read(target as @Target) { transaction { set target.label to 'Two'; set target.strength to 0 } }
            """, builder => builder.WithHandleStorage(TargetType).WithHandleStorage(DroneType), GesHandleAccess.Writable);
        Send(stored, "Read", 2);
        Assert.AreEqual(":Store(@Drone, @Target)\n@Target {\n  2: [label: \"Two\", strength: 0]\n}\n", stored.PrintStores());

        // A cache is not owned, and a callback cannot print.
        var (cached, _) = Start("on Read(target as @Target) { }", builder => builder.WithHandleResolver(TargetType, new Objects { Cached = true }));
        Assert.AreEqual("", cached.PrintStores());
        Assert.ThrowsExactly<ArgumentException>(() => cached.PrintStores(["Target"]));
        var refused = false;
        host.Subscribe(GesMessageSignature.Create("Print", []), new PrintingHandler(() =>
        {
            try
            {
                host.PrintStores();
            }
            catch (InvalidOperationException)
            {
                refused = true;
            }
        }));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Print", [])));
        Pump(host);
        Assert.IsTrue(refused);
    }

    // The printed layout at every line width, indentation and form, as a digest of the printer of commit ad6a8d9d0: where a
    // value stops fitting its line, with line feeds, characters of several bytes, computed fields and nested records. The same
    // digest as in the Swift tests (OwnershipTests).
    [TestMethod]
    public void PrintedStoresKeepTheirLayoutAtEveryWidth()
    {
        var type = GesSchemaSet.Parse([new GesSchemaSource("trees.gess", """
            schema :Leaf as { label: :Text max 60, size: :Number default 0, twice: :Number computed by size * 2 }
            schema :Tree as {
              name: :Text max 60 default 'new', leaves: :List(:Leaf) max 6 default [], best: :Leaf optional
              marks: :List(:Text max 12) max 8 default [], at: :Point optional
            }
            handle @Tree of :Tree with id :Text max 12
            """)]).HandleTypes[0];
        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(type).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        Assert.IsTrue(host.LoadStores("""
            :Store(@Tree)
            'a': [name: "short"]
            'b
            c': [name: "two
            lines", marks: ["äöü", "漢字", "😀", "x
            y"], at: :Point(x: 1.5, y: -2)]
            'ä': [
              name: "漢字 äöü 😀 é", best: [label: "a ""quoted"" one", size: 0.1]
              leaves: [[label: "one", size: 1], [label: "line
            feed", size: -2.5], [label: "ääääääääääääääääääää", size: 1e21]]
            ]
            """).IsCommitted);
        var digest = 14695981039346656037;
        foreach (var width in Enumerable.Range(1, 260).Append(int.MaxValue))
            foreach (var indentation in new[] { 0, 2, 3 })
                foreach (var blocks in new[] { false, true })
                {
                    var printed = host.PrintStores(format: new GesDocumentFormat { LineWidth = width, Indentation = indentation, Blocks = blocks });
                    foreach (var unit in System.Text.Encoding.UTF8.GetBytes(printed)) digest = (digest ^ unit) * 1099511628211;
                    Assert.IsTrue(host.LoadStores(printed).IsCommitted);
                }

        Assert.AreEqual("8ee725cab5930021", digest.ToString("x16"));
    }

    // The Markdown adapter reports every pending answer as arrived before each step, which would release the message anyway.
    [TestMethod]
    public void ALatestMessageThatReplacesTheOnlyHeldOneIsDispatchedAtOnce()
    {
        var source = new Objects { Cached = true };
        source.Pending.Add(Target(3));
        source.States[Target(4)] = Contact("Beta", 7);
        var (host, seen) = Start("on Seen(target as @Target resolved) { emit Out(value: target.label) }", builder => builder.WithHandleResolver(TargetType, source));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Seen", [new("target", GesValue.GesHandle(Target(3)))]), 1, 2, true));
        Assert.AreEqual(GesExecutionState.Waiting, host.RunToCompletion().State);
        Assert.AreEqual(1, host.HeldMessageCount);
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Seen", [new("target", GesValue.GesHandle(Target(4)))]), 1, 2, true));
        Pump(host);
        Assert.AreEqual(0, host.HeldMessageCount);
        CollectionAssert.AreEqual(new[] { "Beta" }, seen);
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

        // An undefined change kind is a fault, not a change.
        var sourced = GameEventScriptHost.CreateBuilder().WithHandleResolver(type, source).Build();
        Assert.ThrowsExactly<ArgumentException>(() => sourced.ReportChanges([new((GesHandleChangeKind)7, Target(1))]));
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
            program = new GesProgramBuilder().ImportHandles(Set, access).AddScript(script).Compile();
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

    private static GesHandle Drone(long id) => GesHandle.Create("Drone", GesValue.GesInteger(id));

    private static GesValue Contact(string label, long strength)
        => GesValue.GesRecord("Contact", ("label", GesValue.GesText(label)), ("strength", GesValue.GesInteger(strength)));

    private sealed class Objects : IGesHandleSource
    {
        public Dictionary<GesHandle, GesValue> States { get; } = [];

        public List<GesHandleChange> Commits { get; } = [];

        public int WatchCalls { get; private set; }

        public bool FailCommits { get; init; }

        public bool FailContains { get; init; }

        public HashSet<GesHandle> FailResolve { get; } = [];

        public HashSet<GesHandle> Hidden { get; } = [];

        public HashSet<GesHandle> Pending { get; } = [];

        public bool Cached { get; init; }

        public GesHandleAuthority Authority => Cached ? GesHandleAuthority.Cache : GesHandleAuthority.Authoritative;

        public bool? Contains(GesHandle handle) => FailContains ? throw new InvalidOperationException("The source is offline.") : null;

        public void Resolve(GesHandleResolveCall call)
        {
            if (FailResolve.Contains(call.Handle)) throw new InvalidOperationException("The source is offline.");
            if (Pending.Contains(call.Handle)) call.SetPending();
            else if (Hidden.Contains(call.Handle)) call.SetNotVisible();
            else if (States.TryGetValue(call.Handle, out var state)) call.SetState(state);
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

    private sealed class Errors : IGesRuntimeObserver
    {
        public List<string> Codes { get; } = [];

        public void RuntimeError(GesDiagnostic diagnostic) => Codes.Add(diagnostic.Code);
    }

    private sealed class PrintingHandler(Action action) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => action();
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
