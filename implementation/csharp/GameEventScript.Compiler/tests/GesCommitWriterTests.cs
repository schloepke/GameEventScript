// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// The commit writer of a host's own storage (specs/HostRuntime.md#commit-writer): what the Markdown transport cannot say, the
// calls the host refuses meanwhile, the end of the commit object, a fatal error of the writer or a source on every kind of
// transaction and the replay of random transactions into a second store. Mirrors the Swift tests (CommitWriterTests).
[TestClass]
public sealed class GesCommitWriterTests
{
    private const string Schemas = """
        schema :Step as { title: :Text max 16, done: :Boolean default false }
        schema :Flow as {
          name: :Text max 16 default 'new'
          points: :Number integer between -1000 and 1000 default 0
          ratio: :Number default 0
          note: :Text max 16 optional
          steps: :List(:Step) max 4 default []
          stepCount: :Number computed by steps[:count]
        }
        schema :Page as { label: :Text max 16 default 'page', rank: :Number integer between 0 and 9 default 0 }
        handle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision
        handle @Page of :Page attached to @Flow with part :Number integer between 0 and 99
        handle @Plain of :Page with id :Text max 8
        handle @Remote of :Page with id :Number integer between 0 and 9
        """;

    private const string Script = """
        module main
        record :Tally as { count: :Number default 0 }
        handle @Tally of :Tally with id :Number integer between 0 and 9
        on Block(flow as @Flow, page as @Page, plain as @Plain, n as :Number) {
          let t be transaction {
            add n to flow.points
            set plain.rank to 3
            set flow.name to 'b{n}'
            append :Record('Step', [title: 's{n}']) to flow.steps
            add 1 to @Tally(1).count
          }
          emit Out(reason: t.reason as :Text, points: flow.points as :Text)
        }
        on Keyed(flow as @Flow) {
          let t be transaction keyed by 'k' { add 1 to flow.points }
          emit Out(reason: t.reason as :Text, points: flow.points as :Text)
        }
        """;

    private static readonly GesSchemaSet Types = GesSchemaSet.Parse(Schemas);
    private static readonly GesHandleType FlowType = Types.HandleType("Flow");
    private static readonly GesHandleType PageType = Types.HandleType("Page");
    private static readonly GesHandleType PlainType = Types.HandleType("Plain");
    private static readonly GesHandleType RemoteType = Types.HandleType("Remote");

    private static GesHandle Flow(long id) => GesHandle.Create("Flow", GesValue.GesInteger(id));

    private static GesHandle Page(long root, long part) => GesHandle.CreateAttached("Page", Flow(root), GesValue.GesInteger(part));

    private static GesHandle Plain(string id) => GesHandle.Create("Plain", GesValue.GesText(id));

    private static GesValue FlowState(string name, long points) => GesValue.GesRecord("Flow", ("name", GesValue.GesText(name)), ("points", GesValue.GesInteger(points)));

    private static GesChangeOperation Set(GesHandle entry, GesValue state) => new(GesChangeVerb.Set, entry.TypeName, entry, null, state);

    private static GesChangeOperation Remove(GesHandle entry) => new(GesChangeVerb.Remove, entry.TypeName, entry, null, default);

    [TestMethod]
    public void OneWriterPerBuilderHearsOnlyTheHostsOwnStorage()
    {
        var writer = new Writer();
        var builder = GameEventScriptHost.CreateBuilder();
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.WithCommitWriter(null!));
        Assert.AreSame(builder, builder.WithCommitWriter(writer));
        Assert.ThrowsExactly<ArgumentException>(() => builder.WithCommitWriter(writer));
        Assert.ThrowsExactly<ArgumentException>(() => builder.WithCommitWriter(new Writer()));

        // Without a type in its own storage the host never calls it, a native source included.
        var source = new Objects();
        source.States[Flow(1)] = FlowState("one", 1);
        var host = Start(builder.WithHandleSource(FlowType, source).WithHandleStorage(PlainType));
        Assert.AreEqual(GesTransactionReason.None, Submit(host, new GesChangeOperation(GesChangeVerb.Add, "Flow", Flow(1), "points", GesValue.GesInteger(1))));
        Assert.AreEqual(1, source.Commits);
        Assert.AreEqual(0, writer.Calls);

        // Hosts of one builder share the writer, which tells them apart by the commit.
        var hosts = new List<GameEventScriptHost>();
        var shared = new Writer { OnWrite = commit => hosts.Add(commit.Host) };
        var sharing = GameEventScriptHost.CreateBuilder().WithHandleStorage(PlainType).WithCommitWriter(shared);
        var (first, second) = (Start(sharing), Start(sharing));
        Submit(second, Set(Plain("a"), Label("A")));
        Submit(first, Set(Plain("a"), Label("A")));
        CollectionAssert.AreEqual(new[] { second, first }, hosts);
    }

    [TestMethod]
    public void TheHostRefusesToPumpResetLoadAndPrintDuringTheCall()
    {
        var refused = 0;
        var reads = new List<string>();
        var writer = new Writer
        {
            OnWrite = commit =>
            {
                var host = commit.Host;
                Action[] calls =
                [
                    () => host.ExecuteFrame(100), () => host.RunToCompletion(), () => host.Start(), () => host.Reset(), () => host.Reset(true),
                    () => host.LoadStores(":Store(@Plain)\n"), () => host.PrintStores(), () => host.SnapshotStores(),
                ];
                foreach (var call in calls)
                {
                    Assert.ThrowsExactly<InvalidOperationException>(call);
                    refused++;
                }

                // Reads see the state before the transaction.
                reads.Add(string.Join(",", host.StoredEntries(PlainType).Select(entry => entry.State["label"].AsText())) + "|" + (host.StoredState(Plain("a")) is null));
                Assert.ThrowsExactly<ArgumentException>(() => commit.PrintStores(["Remote"]));
                Assert.ThrowsExactly<ArgumentException>(() => commit.PrintStores(["Nowhere"]));
                Assert.ThrowsExactly<ArgumentException>(() => commit.PrintStores(["Transaction"]));
                Assert.ThrowsExactly<ArgumentException>(() => commit.PrintStores(["Plain", "Plain"]));
                Assert.ThrowsExactly<ArgumentException>(() => commit.PrintStores([null!]));
                foreach (var names in new string[][] { ["Remote"], ["Nowhere"], ["Transaction"], ["Plain", "Plain"], [null!] })
                    Assert.ThrowsExactly<ArgumentException>(() => commit.PrintStoresUtf8(names));
            },
        };
        var host = Host(builder => builder.WithCommitWriter(writer));
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Plain("a"), Label("A"))));
        // A load runs outside the pump, and nothing else marks its call.
        Assert.IsTrue(host.LoadStores(":Store(@Plain)\nb: [label: 'B']\n").IsCommitted);
        Assert.AreEqual(16, refused);
        CollectionAssert.AreEqual(new[] { "|True", "A|False" }, reads);
        // The host works as before afterwards.
        Assert.AreEqual(":Store(@Plain)\nb: [label: \"B\"]\n", host.PrintStores(["Plain"]));
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Remove(Plain("b"))));

        // A loading host refuses to start from the call as well; a native source's Commit counts as a callback, too.
        writer.OnWrite = commit => Assert.ThrowsExactly<InvalidOperationException>(() => commit.Host.Start());
        var loading = Builder(builder => builder.WithCommitWriter(writer)).Build();
        Assert.IsTrue(loading.LoadStores(":Store(@Plain)\nb: [label: 'B']\n").IsCommitted);
        Assert.AreEqual(GesStartState.Ready, loading.Start().State);
        GameEventScriptHost? owner = null;
        var source = new Objects
        {
            OnCommit = () =>
            {
                Assert.ThrowsExactly<InvalidOperationException>(() => owner!.ExecuteFrame(100));
                Assert.ThrowsExactly<InvalidOperationException>(() => owner!.PrintStores());
                Assert.ThrowsExactly<InvalidOperationException>(() => owner!.LoadStores(":Store(@Flow)\n"));
                Assert.ThrowsExactly<InvalidOperationException>(() => owner!.Reset());
            },
        };
        owner = Start(GameEventScriptHost.CreateBuilder().WithHandleSource(FlowType, source));
        Assert.IsTrue(owner.LoadStores(":Store(@Flow)\n1: [name: 'one']\n").IsCommitted);
        Assert.AreEqual(1, source.Commits);
    }

    [TestMethod]
    public void TheCommitEndsWithTheCall()
    {
        GesStorageCommit? kept = null;
        IReadOnlyList<string>? types = null;
        IReadOnlyList<GesCommitChange>? changes = null;
        GesCommitChange change = default;
        var writer = new Writer
        {
            OnWrite = commit =>
            {
                kept = commit;
                types = commit.Types;
                changes = commit.Changes;
                Assert.AreSame(changes, commit.Changes);
                change = changes[0];
            },
        };
        var host = Host(builder => builder.WithCommitWriter(writer));
        Submit(host, Set(Flow(1), FlowState("one", 0)));
        Action[] uses =
        [
            () => _ = kept!.Host, () => _ = kept!.Kind, () => _ = kept!.TransactionId, () => _ = kept!.Author, () => _ = kept!.Types, () => _ = kept!.Changes,
            () => kept!.PrintStores(), () => kept!.PrintStoresUtf8(), () => _ = types!.Count, () => _ = types![0], () => types!.ToList(), () => _ = changes!.Count, () => _ = changes![0], () => changes!.ToList(),
        ];
        foreach (var use in uses) Assert.ThrowsExactly<InvalidOperationException>(use);

        // The handle and the state stay: the stored fields, without the computed one and the absent optional one.
        Assert.AreEqual("@Flow:1", change.Handle.ToString());
        Assert.AreEqual(1L, change.Revision);
        Assert.AreEqual("name,points,ratio,steps", string.Join(",", Enumerable.Range(0, change.State.AsMap()!.Length).Select(change.State.AsMap()!.KeyAt)));
        Assert.AreEqual("one", change.State["name"].AsText());
    }

    // The four kinds of transaction, each with a fatal error of the writer and of a native source: nothing moves, nobody hears
    // of it and no key is kept; the error reaches the caller of the pump or of the load, or ends the script's handler.
    [TestMethod]
    [DataRow("Block", false)]
    [DataRow("ChangeRequest", false)]
    [DataRow("Compensation", false)]
    [DataRow("Load", false)]
    [DataRow("Block", true)]
    [DataRow("ChangeRequest", true)]
    [DataRow("Compensation", true)]
    [DataRow("Load", true)]
    public void AFatalErrorMovesNothing(string kind, bool native)
    {
        var fail = false;
        var writer = new Writer { OnWrite = _ => Fail() };
        var source = new Objects { OnCommit = Fail };
        void Fail()
        {
            if (fail) throw new GesExtensionFaultException("disk.unknown", "The files are in an unknown state.");
        }

        var listener = new Listener();
        var observer = new Observer();
        var builder = GameEventScriptHost.CreateBuilder().WithCompensationWindow(1_000_000).WithStoreListener("Flow", listener).WithRuntimeObserver(observer).WithHandleStorage(PlainType);
        if (native) builder.WithHandleSource(FlowType, source).WithHandleStorage(RemoteType);
        else builder.WithHandleStorage(FlowType).WithHandleStorage(PageType).WithCommitWriter(writer);
        var host = builder.Build();
        host.Load(Program("on Keyed(flow as @Flow) { transaction keyed by 'k' { add 1 to flow.points }; emit Out() }\non Next { emit Out() }"));
        var outs = 0;
        host.Subscribe("Out", [], new Handler(() => outs++));
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var answers = new Answers();
        host.SubmitChangeRequest(new GesChangeRequest(1, 7, [Set(Flow(1), FlowState("one", 5))]), answers);
        host.RunToCompletion();
        Assert.AreEqual(GesTransactionReason.None, answers.Reasons.Single());
        string State() => $"{(native ? source.States[Flow(1)] : host.StoredState(Flow(1))!.Value.State)["points"].AsInteger()} {(native ? "" : host.StoredState(Flow(1))!.Value.Handle)} " +
            $"{host.StorageBytes} {host.LastTransactionId} {host.PrintStores()}";
        var before = State();
        listener.Calls = 0;
        observer.Transactions = 0;
        answers.Reasons.Clear();

        fail = true;
        if (kind == "Block")
        {
            Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Keyed", [new("flow", GesValue.GesHandle(Flow(1)))])));
            Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Next", [])));
            var result = host.RunToCompletion();
            // The VM turns it into the handler's runtime error, and the host goes on with the next message.
            Assert.AreEqual("disk.unknown", result.Diagnostic?.Code);
            CollectionAssert.AreEqual(new[] { "disk.unknown" }, observer.Errors);
            Assert.AreEqual(1, outs);
        }
        else
        {
            if (kind == "ChangeRequest")
                host.SubmitChangeRequest(new GesChangeRequest(1, 8, [new(GesChangeVerb.Add, "Flow", Flow(1), "points", GesValue.GesInteger(1))], key: GesValue.GesText("k")), answers);
            if (kind == "Compensation") host.CompensateChangeRequest(new GesCompensationRequest(1, 7, "Flow"), answers);
            var fault = kind == "Load"
                ? Assert.ThrowsExactly<GesExtensionFaultException>(() => host.LoadStores(":Store(@Flow)\n2: [name: 'two']\n"))
                : Assert.ThrowsExactly<GesExtensionFaultException>(() => host.RunToCompletion());
            Assert.AreEqual("disk.unknown", fault.Diagnostic.Code);
            Assert.IsEmpty(observer.Errors);
        }

        Assert.AreEqual(before, State());
        Assert.AreEqual(0, listener.Calls);
        Assert.AreEqual(0, observer.Transactions);
        Assert.IsEmpty(answers.Reasons);
        Assert.IsFalse(host.KnowsKey(1, GesValue.GesText("k")));
        Assert.AreEqual(0L, host.Storage.Keys.Find(new GameEventScript.Runtime.Vm.GesIdempotencyKey(0, "k", 0)));
    }

    // A fatal error a source throws while a load lists or resolves its current entries reaches the caller of the load, which
    // changes nothing and leaves no open block behind, while an ordinary one rejects the load: the host prints, reads and
    // loads as before.
    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public void AFatalErrorWhileALoadReadsItsSourceChangesNothing(bool lists, bool fatal)
    {
        var source = new Objects();
        var listener = new Listener();
        var observer = new Observer();
        var host = Start(GameEventScriptHost.CreateBuilder().WithStoreListener("Flow", listener).WithRuntimeObserver(observer).WithHandleSource(FlowType, source).WithHandleStorage(PlainType));
        Assert.IsTrue(host.LoadStores(":Store(@Flow)\n1: [name: 'one']\n2: [name: 'two']\n").IsCommitted);
        var before = host.PrintStores(["Flow", "Plain"]);
        var (id, calls, transactions, commits) = (host.LastTransactionId, listener.Calls, observer.Transactions, source.Commits);

        void Fail() => throw (fatal ? new GesExtensionFaultException("disk.unknown", "The files are in an unknown state.") : new IOException("The disk is full."));
        // The second entry fails, so the first one's shadow already stands.
        var resolved = 0;
        if (lists) source.OnList = Fail;
        else source.OnResolve = () => { if (++resolved == 2) Fail(); };
        const string document = ":Store(@Flow, @Plain)\n@Flow {\n  3: [name: 'three']\n}\n@Plain {\n  'p': [rank: 1]\n}\n";
        if (fatal)
        {
            var fault = Assert.ThrowsExactly<GesExtensionFaultException>(() => host.LoadStores(document));
            Assert.AreEqual("disk.unknown", fault.Diagnostic.Code);
        }
        else
        {
            // The rejected load takes the next id, as every rejected transaction.
            var result = host.LoadStores(document);
            Assert.AreEqual((++id, GesTransactionReason.SourceFailed), (result.TransactionId, result.Reason));
            transactions++;
        }

        source.OnList = source.OnResolve = null;

        Assert.IsFalse(host.Storage.InBlock);
        Assert.AreEqual(before, host.PrintStores(["Flow", "Plain"]));
        Assert.AreEqual((id, calls, transactions, commits), (host.LastTransactionId, listener.Calls, observer.Transactions, source.Commits));
        Assert.IsEmpty(observer.Errors);
        Assert.AreEqual(id + 1, host.LoadStores(":Store(@Flow)\n3: [name: 'three']\n").TransactionId);
        CollectionAssert.AreEqual(new[] { Flow(3) }, source.States.Keys.ToArray());
    }

    // An answer that does not fit the type rejects the load like an ordinary failure; the same failure of another host that
    // the source asks is the source's own fatal error.
    [TestMethod]
    public void AnInvalidAnswerRejectsALoadAndTheOneOfAnotherHostReachesTheCaller()
    {
        var source = new Objects();
        var host = Start(GameEventScriptHost.CreateBuilder().WithHandleSource(FlowType, source));
        source.States[Flow(1)] = GesValue.GesInteger(1);
        Assert.AreEqual(GesTransactionReason.SourceFailed, host.LoadStores(":Store(@Flow)\n").Reason);

        var other = Start(GameEventScriptHost.CreateBuilder().WithHandleSource(FlowType, source));
        foreach (var lists in new[] { true, false })
        {
            var outer = new Objects();
            outer.States[Flow(1)] = FlowState("one", 1);
            void Ask() => other.PrintStores(["Flow"]);
            if (lists) outer.OnList = Ask;
            else outer.OnResolve = Ask;
            var asking = Start(GameEventScriptHost.CreateBuilder().WithHandleSource(FlowType, outer));
            var fault = Assert.Throws<GesFatalRuntimeException>(() => asking.LoadStores(":Store(@Flow)\n"));
            Assert.AreEqual(GesDiagnosticCodes.RuntimeInvalidHandleState, fault.Diagnostic.Code);
            Assert.AreEqual(0, asking.LastTransactionId);
        }
    }

    // A source that fails while a change request replays rejects it with #sourceFailed, an invalid answer included, as it does a store
    // load; a fatal error reaches the caller of the pump with its own code. Both change nothing, close the block, free the key and
    // leave the host usable, and an ordinary failure does not keep the frame from the next request
    // (specs/HostRuntime.md#change-requests).
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ASourceThatFailsWhileARequestReplaysRejectsIt(bool lists)
    {
        var source = new Objects();
        source.States[Flow(1)] = FlowState("one", 1);
        source.States[Flow(2)] = FlowState("two", 2);
        var observer = new Observer();
        var host = Start(GameEventScriptHost.CreateBuilder().WithRuntimeObserver(observer).WithHandleSource(FlowType, source).WithHandleStorage(PlainType));
        GesChangeOperation[] operations = lists
            ? [new(GesChangeVerb.RemoveAll, "Flow", null, null, default)]
            : [new(GesChangeVerb.Add, "Flow", Flow(1), "points", GesValue.GesInteger(1)), new(GesChangeVerb.Add, "Flow", Flow(2), "points", GesValue.GesInteger(1))];
        var key = GesValue.GesText("k");
        GesHandle[] keys = [Flow(1), Flow(2)];

        foreach (var failure in new[] { "ordinary", "invalid", "fatal", "other host" })
        {
            var id = host.LastTransactionId;
            var logged = observer.Transactions;
            var resolved = 0;
            void Fail()
            {
                if (failure == "ordinary") throw new IOException("The disk is full.");
                else if (failure == "fatal") throw new GesExtensionFaultException("disk.unknown", "The files are in an unknown state.");
                else Failing().PrintStores(["Flow"]);
            }

            if (failure == "invalid") source.States[Flow(2)] = GesValue.GesInteger(1);
            else if (lists) source.OnList = Fail;
            else source.OnResolve = () => { if (++resolved == 2) Fail(); };
            var answers = new Answers();
            host.SubmitChangeRequest(new GesChangeRequest(1, ++transaction, operations, key: key), answers);
            host.SubmitChangeRequest(new GesChangeRequest(1, ++transaction, [Set(Plain("a"), Label(failure))]), answers);
            if (failure is "ordinary" or "invalid")
            {
                host.RunToCompletion();
                CollectionAssert.AreEqual(new[] { GesTransactionReason.SourceFailed, GesTransactionReason.None }, answers.Reasons, failure);
                Assert.AreEqual((id + 2, logged + 2), (host.LastTransactionId, observer.Transactions));
            }
            else
            {
                var fault = Assert.Throws<GesFatalRuntimeException>(() => host.RunToCompletion());
                Assert.AreEqual(failure == "fatal" ? "disk.unknown" : GesDiagnosticCodes.RuntimeHandleResolveFailed, fault.Diagnostic.Code);
                Assert.IsEmpty(answers.Reasons);
                Assert.AreEqual((id, logged), (host.LastTransactionId, observer.Transactions));
                Assert.IsFalse(host.Storage.InBlock);
                Assert.IsNotNull(host.PrintStores(["Plain"]));
                host.RunToCompletion();
                CollectionAssert.AreEqual(new[] { GesTransactionReason.None }, answers.Reasons, failure);
            }

            source.OnList = source.OnResolve = null;
            source.States[Flow(2)] = FlowState("two", 2);
            Assert.AreEqual(0, source.Commits);
            CollectionAssert.AreEquivalent(keys, source.States.Keys);
            Assert.AreEqual($":Store(@Plain)\na: [label: \"{failure}\"]\n", host.PrintStores(["Plain"]));
        }

        var last = new Answers();
        host.SubmitChangeRequest(new GesChangeRequest(1, ++transaction, operations, key: key), last);
        host.RunToCompletion();
        Assert.AreEqual((GesTransactionReason.None, 1), (last.Reasons.Single(), source.Commits));
        Assert.HasCount(lists ? 0 : 2, source.States);
    }

    // A compensation reads the source as a request does: a failure answers #conflict, the first answer a repeat gets again, and a
    // fatal error leaves no answer behind.
    [TestMethod]
    public void ASourceThatFailsWhileACompensationReadsAnswersConflict()
    {
        foreach (var fatal in new[] { true, false })
        {
            var source = new Objects();
            source.States[Flow(1)] = FlowState("one", 1);
            var host = Start(GameEventScriptHost.CreateBuilder().WithHandleSource(FlowType, source).WithCompensationWindow(1_000_000));
            var applied = new Answers();
            host.SubmitChangeRequest(new GesChangeRequest(1, 7, [new(GesChangeVerb.Add, "Flow", Flow(1), "points", GesValue.GesInteger(1))]), applied);
            host.RunToCompletion();
            Assert.AreEqual(GesTransactionReason.None, applied.Reasons.Single());
            var request = new GesCompensationRequest(1, 7, "Flow");
            source.OnResolve = () => throw (fatal ? new GesExtensionFaultException("disk.unknown", "The files are in an unknown state.") : new IOException("The disk is full."));
            var answers = new Answers();
            host.CompensateChangeRequest(request, answers);
            if (fatal) Assert.AreEqual("disk.unknown", Assert.Throws<GesFatalRuntimeException>(() => host.RunToCompletion()).Diagnostic.Code);
            else host.RunToCompletion();
            Assert.IsFalse(host.Storage.InBlock);
            Assert.HasCount(fatal ? 0 : 1, answers.Reasons);
            source.OnResolve = null;
            host.CompensateChangeRequest(request, answers);
            host.RunToCompletion();
            CollectionAssert.AreEqual(fatal ? [GesTransactionReason.None] : new[] { GesTransactionReason.Conflict, GesTransactionReason.Conflict }, answers.Reasons);
            Assert.AreEqual(fatal ? 1 : 2, source.States[Flow(1)]["points"].AsNumber());
        }
    }

    // A host whose own source fails, whose failure is fatal for a host that asks it.
    private static GameEventScriptHost Failing()
        => Start(GameEventScriptHost.CreateBuilder().WithHandleSource(FlowType, new Objects { OnList = () => throw new IOException("The disk is full.") }));

    // An ordinary failure of a writer or a source frees the key of the request, so a repeat tries again.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AFailedWriteFreesTheKey(bool native)
    {
        var fail = true;
        void Fail()
        {
            if (fail) throw new InvalidOperationException("The disk is full.");
        }

        var source = new Objects { OnCommit = Fail };
        var builder = GameEventScriptHost.CreateBuilder();
        var host = Start(native ? builder.WithHandleSource(FlowType, source) : builder.WithHandleStorage(FlowType).WithCommitWriter(new Writer { OnWrite = _ => Fail() }));
        var answers = new Answers();
        GesChangeRequest Request(long transaction) => new(1, transaction, [Set(Flow(1), FlowState("one", 5))], key: GesValue.GesText("k"));
        host.SubmitChangeRequest(Request(1), answers);
        host.RunToCompletion();
        fail = false;
        host.SubmitChangeRequest(Request(2), answers);
        host.SubmitChangeRequest(Request(3), answers);
        host.RunToCompletion();
        CollectionAssert.AreEqual(new[] { GesTransactionReason.SourceFailed, GesTransactionReason.None, GesTransactionReason.None }, answers.Reasons);
        Assert.AreEqual(2L, host.LastTransactionId);
    }

    // Random transactions of every kind, some of them refused by the writer: the changes replayed into a second store print the
    // bytes the host prints, and so does the commit's own print before the transaction counts.
    [TestMethod]
    public void TheReplayedChangesPrintTheBytesOfTheHost()
    {
        var random = new Generator(0x5EED);
        var replay = new Dictionary<GesHandle, GesValue>();
        var revisions = new Dictionary<string, long>();
        var printed = "";
        var fail = false;
        var kinds = new HashSet<GesStorageCommitKind>();
        string[] names = ["Flow", "Page", "Plain"];
        var writer = new Writer
        {
            OnWrite = commit =>
            {
                kinds.Add(commit.Kind);
                Assert.AreEqual(commit.Host.LastTransactionId + 1, commit.TransactionId);
                printed = commit.PrintStores(names) + commit.PrintStores();
                if (fail) throw new InvalidOperationException("The disk is full.");
                var types = new List<string>();
                foreach (var change in commit.Changes)
                {
                    var name = change.Handle.TypeName;
                    if (!types.Contains(name)) types.Add(name);
                    // The revisions of one type follow each other, also over a refused transaction.
                    revisions.TryGetValue(name, out var last);
                    if (name != "Plain") revisions[name] = ++last;
                    Assert.AreEqual(last, change.Revision);
                    Assert.AreEqual(replay.ContainsKey(change.Handle), change.Kind != GesHandleChangeKind.Created);
                    if (change.Kind == GesHandleChangeKind.Removed) replay.Remove(change.Handle);
                    else replay[change.Handle] = change.State;
                }

                CollectionAssert.AreEqual(types, commit.Types.ToArray());
            },
        };
        var host = Host(builder => builder.WithCommitWriter(writer).WithCompensationWindow(1_000_000_000));
        host.Load(Program(Script));
        var answers = new Answers();
        var documents = new List<string> { ":Store(@Flow, @Page, @Plain)\n" };
        string Replayed() => GesStore.Print([Store(FlowType), Store(PageType), Store(PlainType)]);
        GesStore Store(GesHandleType type) => GesStore.Create(type, replay.Where(entry => entry.Key.TypeName == type.Name).Select(entry => (entry.Key, entry.Value)));
        var refused = 0;
        for (var round = 0; round < 600; round++)
        {
            var calls = writer.Calls;
            var before = host.PrintStores(names);
            fail = random.Next(6) == 0;
            switch (random.Next(8))
            {
                case 0:
                    Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Block", [new("flow", GesValue.GesHandle(Flow(random.Next(6)))),
                        new("page", GesValue.GesHandle(Page(random.Next(6), random.Next(4)))), new("plain", GesValue.GesHandle(Plain("p" + random.Next(5)))),
                        new("n", GesValue.GesInteger(random.Next(20)))])));
                    break;
                case 1:
                    host.CompensateChangeRequest(new GesCompensationRequest(1, Math.Max(1, round - random.Next(4)), "Flow"), answers);
                    break;
                case 2:
                    Assert.IsNotNull(host.LoadStores(documents[random.Next(documents.Count)]));
                    break;
                default:
                    var operations = new List<GesChangeOperation>();
                    for (var count = 1 + random.Next(4); count > 0; count--) operations.Add(Operation(random));
                    host.SubmitChangeRequest(new GesChangeRequest(1, round + 1, operations), answers);
                    break;
            }

            host.RunToCompletion();
            var text = host.PrintStores(names);
            Assert.AreEqual(text, Replayed(), $"round {round}");
            if (writer.Calls == calls) Assert.AreEqual(before, text, $"round {round} changed the stores without a call");
            else if (fail)
            {
                refused++;
                Assert.AreEqual(before, text);
            }
            else Assert.AreEqual(text + host.PrintStores(), printed, $"round {round}");
            if (random.Next(10) == 0) documents.Add(text);
        }

        Assert.HasCount(4, kinds);
        Assert.IsGreaterThan(20, refused);
    }

    private static GesChangeOperation Operation(Generator random)
    {
        var flow = Flow(random.Next(6));
        var page = Page(random.Next(6), random.Next(4));
        var plain = Plain("p" + random.Next(5));
        return random.Next(12) switch
        {
            0 => Set(flow, FlowState("n" + random.Next(3), random.Next(3))),
            1 => Remove(flow),
            2 => new(GesChangeVerb.Set, "Flow", flow, "ratio", GesValue.GesFloat(random.Next(5) switch { 0 => -0.0, 1 => 0.0, 2 => 1.5, 3 => 1.0, _ => 1e300 })),
            3 => new(GesChangeVerb.Set, "Flow", flow, "note", random.Next(2) == 0 ? default : GesValue.GesText("it's " + random.Next(3))),
            4 => new(GesChangeVerb.Append, "Flow", flow, "steps", GesValue.GesRecord("Step", ("title", GesValue.GesText("t" + random.Next(3))), ("done", GesValue.GesBoolean(random.Next(2) == 0)))),
            5 => new(GesChangeVerb.Add, "Flow", flow, "points", GesValue.GesInteger(random.Next(4))),
            6 => Set(page, Label("l" + random.Next(2))),
            7 => Remove(page),
            8 => new(GesChangeVerb.Set, "Page", page, "rank", GesValue.GesInteger(random.Next(3))),
            9 => Remove(plain),
            10 => random.Next(8) == 0 ? new(GesChangeVerb.RemoveAll, "Flow", null, null, default) : Set(plain, Label("page")),
            _ => Set(plain, Label("x" + random.Next(3))),
        };
    }

    private static GesValue Label(string label) => GesValue.GesRecord("Page", ("label", GesValue.GesText(label)));

    private static GesHostBuilder Builder(Func<GesHostBuilder, GesHostBuilder> configure)
        => configure(GameEventScriptHost.CreateBuilder().WithHandleStorage(FlowType).WithHandleStorage(PageType).WithHandleStorage(PlainType).WithHandleResolver(RemoteType, new Objects()));

    private static GameEventScriptHost Host(Func<GesHostBuilder, GesHostBuilder> configure) => Start(Builder(configure));

    private static GameEventScriptHost Start(GesHostBuilder builder)
    {
        var host = builder.Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return host;
    }

    private static GameEventScriptProgram Program(string script)
        => new GesProgramBuilder().WithHandleTypes([FlowType, PageType, PlainType], GesHandleAccess.Writable).AddScript(script).Compile();

    private static long transaction;

    private static GesTransactionReason Submit(GameEventScriptHost host, params GesChangeOperation[] operations)
    {
        var sink = new Answers();
        host.SubmitChangeRequest(new GesChangeRequest(1, ++transaction, operations), sink);
        host.RunToCompletion();
        return sink.Reasons.Single();
    }

    // The same sequence in both ports.
    private sealed class Generator(uint seed)
    {
        private uint _state = seed;

        internal int Next(int bound)
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return (int)(_state % (uint)bound);
        }
    }

    private sealed class Writer : IGesCommitWriter
    {
        internal int Calls { get; private set; }

        internal Action<GesStorageCommit>? OnWrite { get; set; }

        public void Write(GesStorageCommit commit)
        {
            Calls++;
            OnWrite?.Invoke(commit);
        }
    }

    private sealed class Answers : IGesChangeAnswerSink, IGesCompensationSink
    {
        internal List<GesTransactionReason> Reasons { get; } = [];

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer) => Reasons.Add(answer.Reason);

        public void CompensationAnswered(GesCompensationRequest request, GesTransactionReason reason) => Reasons.Add(reason);
    }

    private sealed class Listener : IGesStoreListener
    {
        internal int Calls { get; set; }

        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed) => Calls++;
    }

    private sealed class Observer : IGesRuntimeObserver
    {
        internal List<string> Errors { get; } = [];

        internal int Transactions { get; set; }

        public void RuntimeError(GesDiagnostic diagnostic) => Errors.Add(diagnostic.Code);

        public void TransactionCommitted(long id, long delta) => Transactions++;

        public void TransactionRejected(long id, GesTransactionReason reason) => Transactions++;
    }

    private sealed class Handler(Action handle) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => handle();
    }

    private sealed class Objects : IGesHandleSource
    {
        internal Dictionary<GesHandle, GesValue> States { get; } = [];

        internal int Commits { get; private set; }

        internal Action? OnCommit { get; set; }

        internal Action? OnResolve { get; set; }

        internal Action? OnList { get; set; }

        public void Resolve(GesHandleResolveCall call)
        {
            OnResolve?.Invoke();
            if (States.TryGetValue(call.Handle.WithoutVersion(), out var state)) call.SetState(state, GesValue.GesInteger(1));
            else call.SetMissing();
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root)
        {
            OnList?.Invoke();
            return [.. States.Keys];
        }

        public void Commit(IReadOnlyList<GesHandleChange> changes)
        {
            OnCommit?.Invoke();
            Commits++;
            foreach (var change in changes)
            {
                if (change.Kind == GesHandleChangeKind.Removed) States.Remove(change.Handle);
                else States[change.Handle] = change.State;
            }
        }
    }
}
