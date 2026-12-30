// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// Reading a host's own storage from native code (specs/HostRuntime.md#reading-the-storage): the resolver a connection owns a
// stored type with, the reads of one entry and of a type or a root's parts, an enumeration a change ends, several store
// listeners and what a reset tells them. The API and allocation details have no Conformance transport. Mirrors the Swift
// tests (StorageReadTests).
[TestClass]
[DoNotParallelize]
public sealed class GesStorageReadTests
{
    private const string Schemas = """
        schema :Step as { title: :Text max 16, done: :Boolean default false }
        schema :Workflow as {
          name: :Text max 16
          steps: :List(:Step) max 4 default []
          stepCount: :Number computed by steps[:count]
        }
        schema :Profile as { label: :Text max 16 }
        schema :PageQuery as { tags: :List(:Text max 8) max 4, page: :Number integer between 1 and 99 default 1 }
        handle @Workflow of :Workflow with id :Number integer between 0 and 999 versioned by revision
        handle @Profile of :Profile with id :Text max 16
        handle @Task of :Profile attached to @Workflow with part :Number integer between 1 and 9
        handle @ResultPage of :Profile with id :PageQuery
        handle @Remote of :Profile with id :Number integer between 0 and 9
        """;

    private static readonly GesSchemaSet Types = GesSchemaSet.Parse(Schemas);
    private static readonly GesHandleType WorkflowType = Types.HandleType("Workflow");
    private static readonly GesHandleType ProfileType = Types.HandleType("Profile");
    private static readonly GesHandleType TaskType = Types.HandleType("Task");
    private static readonly GesHandleType PageType = Types.HandleType("ResultPage");
    private static readonly GesHandleType RemoteType = Types.HandleType("Remote");

    private static GesHandle Workflow(long id) => GesHandle.Create("Workflow", GesValue.GesInteger(id));

    private static GesHandle Profile(string id) => GesHandle.Create("Profile", GesValue.GesText(id));

    private static GesHandle Task(long root, long part) => GesHandle.CreateAttached("Task", Workflow(root), GesValue.GesInteger(part));

    private static GesValue Flow(string name, params string[] steps)
        => GesValue.GesRecord("Workflow", ("name", GesValue.GesText(name)),
            ("steps", GesValue.GesList(steps.Select(title => GesValue.GesRecord("Step", ("title", GesValue.GesText(title)))).ToArray())));

    private static GesValue Label(string typeName, string label) => GesValue.GesRecord(typeName, ("label", GesValue.GesText(label)));

    private static GameEventScriptHost Host(Action<GesHostBuilder>? configure = null)
    {
        var builder = GameEventScriptHost.CreateBuilder();
        foreach (var type in new[] { WorkflowType, ProfileType, TaskType, PageType }) builder.WithHandleStorage(type);
        builder.WithHandleResolver(RemoteType, new Missing());
        configure?.Invoke(builder);
        var host = builder.Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return host;
    }

    private static long transaction;

    private static GesChangeAnswer Submit(GameEventScriptHost host, params GesChangeOperation[] operations)
    {
        var sink = new Answers();
        host.SubmitChangeRequest(new GesChangeRequest(1, ++transaction, operations), sink);
        host.RunToCompletion();
        return sink.Last!;
    }

    private static GesChangeOperation Set(GesHandle entry, GesValue state) => new(GesChangeVerb.Set, entry.TypeName, entry, null, state);

    [TestMethod]
    public void TheStorageResolverIsOneAuthoritativeObjectPerStoredType()
    {
        var host = Host();
        var resolver = host.StorageResolver(WorkflowType);
        Assert.AreSame(resolver, host.StorageResolver(WorkflowType));
        Assert.AreNotSame(resolver, host.StorageResolver(ProfileType));
        Assert.AreEqual(GesHandleAuthority.Authoritative, resolver.Authority);
        Assert.ThrowsExactly<ArgumentException>(() => host.StorageResolver(RemoteType));
        Assert.ThrowsExactly<ArgumentException>(() => host.StorageResolver(GesSchemaSet.Parse("schema :S as { a: :Text max 2 }\nhandle @Other of :S with id :Number integer between 0 and 9").HandleType("Other")));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.StorageResolver(null!));

        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Workflow(2), Flow("two")), Set(Workflow(1), Flow("one", "a")),
            Set(Task(2, 1), Label("Profile", "x")), Set(Task(1, 2), Label("Profile", "y")), Set(Task(1, 1), Label("Profile", "z"))).Reason);
        CollectionAssert.AreEqual(new[] { "@Workflow:1", "@Workflow:2" }, resolver.Handles(null)!.Select(handle => handle.ToString()).ToArray());
        var tasks = host.StorageResolver(TaskType);
        CollectionAssert.AreEqual(new[] { Task(1, 1).ToString(), Task(1, 2).ToString() }, tasks.Handles(Workflow(1))!.Select(handle => handle.ToString()).ToArray());
        CollectionAssert.AreEqual(new[] { Task(2, 1).ToString() }, tasks.Handles(Workflow(2))!.Select(handle => handle.ToString()).ToArray());
        Assert.IsEmpty(tasks.Handles(Workflow(3))!);
        CollectionAssert.AreEqual(new[] { Task(1, 1).WithVersion(GesValue.GesInteger(3)).ToString(), Task(1, 2).WithVersion(GesValue.GesInteger(2)).ToString() }, tasks.Enumerate(Workflow(1))!.Select(entry => entry.Handle.ToString()).ToArray());

        // A resolve answers the committed state with its revision; the host reads it unchecked as a script does.
        var call = new GesHandleResolveCall(Workflow(1), WorkflowType);
        resolver.Resolve(call);
        Assert.AreEqual(GesHandleResolveCall.AnswerKind.State, call.Answer);
        Assert.AreSame(host.StoredState(Workflow(1))!.Value.State.ObjectValue, call.Record.ObjectValue);
        // Every call gets the same answer object until the entry changes, so a network checks, encodes and hashes it once for
        // all its connections (specs/Network.md#push-work).
        var other = new GesHandleResolveCall(Workflow(1), WorkflowType);
        resolver.Resolve(other);
        Assert.AreSame(call.Record.ObjectValue, other.Record.ObjectValue);
    }

    [TestMethod]
    public void StoredStateGivesTheCommittedRecordWithComputedFieldsWithoutCopying()
    {
        var host = Host();
        Assert.IsNull(host.StoredState(Workflow(1)));
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Workflow(1), Flow("one", "a", "b"))).Reason);
        var entry = host.StoredState(Workflow(1))!.Value;
        Assert.AreEqual("@Workflow:1~1", entry.Handle.ToString());
        Assert.AreEqual(2L, entry.State.AsMap()!.Get("stepCount")!.Value.AsInteger());
        var again = host.StoredState(Workflow(1).WithVersion(GesValue.GesInteger(7)))!.Value;
        Assert.AreSame(entry.State.ObjectValue, again.State.ObjectValue);
        Assert.AreSame(entry.Handle, again.Handle);
        // What a script reads with `as :Workflow`.
        var program = new GesProgramBuilder().ImportHandles(Types, GesHandleAccess.Writable, "Workflow")
            .AddScript("module main\non Look(flow as @Workflow) { emit Seen(state: flow as :Workflow) }").Compile();
        host.Load(program);
        var seen = new List<GesValue>();
        host.Subscribe("Seen", ["state"], new Handler(message => seen.Add(message.Arguments[0])));
        host.Receive(GameEventScriptMessage.Create("Look", [new("flow", GesValue.GesHandle(Workflow(1)))]));
        host.RunToCompletion();
        Assert.IsTrue(seen.Single().EqualsValue(entry.State));

        Assert.AreEqual(GesTransactionReason.None, Submit(host, new GesChangeOperation(GesChangeVerb.Set, "Workflow", Workflow(1), "steps[1].done", GesValue.GesBoolean(true))).Reason);
        var changed = host.StoredState(Workflow(1))!.Value;
        Assert.AreNotSame(entry.State.ObjectValue, changed.State.ObjectValue);
        Assert.AreEqual("@Workflow:1~2", changed.Handle.ToString());
        Assert.AreEqual(Profile("a").ToString(), Submit(host, Set(Profile("a"), Label("Profile", "A"))).Reason == GesTransactionReason.None ? host.StoredState(Profile("a"))!.Value.Handle.ToString() : "");
        Assert.ThrowsExactly<ArgumentException>(() => host.StoredState(GesHandle.Create("Remote", GesValue.GesInteger(1))));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.StoredState(null!));
    }

    [TestMethod]
    public void AnIdOfSeveralValuesReadsByItsCanonicalTextOnly()
    {
        var host = Host();
        var page = PageType.CreateHandle(GesValue.GesRecord("PageQuery", ("tags", GesValue.GesList([GesValue.GesText("b"), GesValue.GesText("a")]))));
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(page, Label("Profile", "first"))).Reason);
        var entry = host.StoredState(page)!.Value;
        Assert.AreEqual("first", entry.State.AsMap()!.Get("label")!.Value.AsText());
        Assert.AreEqual(page.ToString(), host.StoredEntries(PageType).Single().Handle.ToString());
        var spelled = GesHandle.Create("ResultPage", GesValue.GesText("{\"page\":1,\"tags\":[\"a\",\"b\"]}"));
        Assert.AreNotEqual(page.ToString(), spelled.ToString());
        Assert.IsNull(host.StoredState(spelled));
    }

    [TestMethod]
    public void StoredEntriesReadAStoreOrThePartsOfOneRootInKeyOrder()
    {
        var host = Host();
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Workflow(2), Flow("two")), Set(Workflow(1), Flow("one")),
            Set(Task(2, 1), Label("Profile", "x")), Set(Task(1, 2), Label("Profile", "y")), Set(Task(1, 1), Label("Profile", "z"))).Reason);
        CollectionAssert.AreEqual(new[] { "@Workflow:1~2", "@Workflow:2~1" }, host.StoredEntries(WorkflowType).Select(entry => entry.Handle.ToString()).ToArray());
        CollectionAssert.AreEqual(new[] { "z", "y" }, host.StoredEntries(TaskType, Workflow(1)).Select(entry => entry.State.AsMap()!.Get("label")!.Value.AsText()).ToArray());
        Assert.AreEqual(Task(2, 1).WithVersion(GesValue.GesInteger(1)).ToString(), host.StoredEntries(TaskType, Workflow(2)).Single().Handle.ToString());
        Assert.IsEmpty(host.StoredEntries(TaskType, Workflow(5)));
        Assert.ThrowsExactly<ArgumentException>(() => host.StoredEntries(RemoteType));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.StoredEntries(null!));
    }

    [TestMethod]
    public void AnEnumerationEndsWithTheNextChangeOfItsType()
    {
        var host = Host();
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Workflow(1), Flow("one")), Set(Workflow(2), Flow("two")), Set(Profile("a"), Label("Profile", "A"))).Reason);
        var kept = host.StoredEntries(WorkflowType).ToList();
        using (var entries = host.StoredEntries(WorkflowType).GetEnumerator())
        {
            Assert.IsTrue(entries.MoveNext());
            // A commit of another type leaves the enumeration valid.
            Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Profile("b"), Label("Profile", "B"))).Reason);
            Assert.IsTrue(entries.MoveNext());
            Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Workflow(3), Flow("three"))).Reason);
            Assert.ThrowsExactly<InvalidOperationException>(() => entries.MoveNext());
        }

        CollectionAssert.AreEqual(new[] { "@Workflow:1~1", "@Workflow:2~2" }, kept.Select(entry => entry.Handle.ToString()).ToArray());
        using (var entries = host.StoredEntries(WorkflowType).GetEnumerator())
        {
            Assert.IsTrue(entries.MoveNext());
            Assert.IsTrue(host.LoadStores(":Store(@Workflow)\n9: [name: 'nine']\n").IsCommitted);
            Assert.ThrowsExactly<InvalidOperationException>(() => entries.MoveNext());
        }

        using (var entries = host.StoredEntries(WorkflowType).GetEnumerator())
        {
            Assert.IsTrue(entries.MoveNext());
            host.Reset();
            Assert.ThrowsExactly<InvalidOperationException>(() => entries.MoveNext());
        }
    }

    [TestMethod]
    public void AReadDuringAnOpenRequestSeesTheStateBeforeIt()
    {
        var reads = new List<string>();
        GameEventScriptHost? built = null;
        var host = Host(builder => builder.WithChangeValidator("Profile", new Validator(() => reads.Add(built!.StoredState(Profile("a")) is { } entry ? entry.State.AsMap()!.Get("label")!.Value.AsText() : "none"))));
        built = host;
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Profile("a"), Label("Profile", "A"))).Reason);
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Profile("a"), Label("Profile", "B"))).Reason);
        CollectionAssert.AreEqual(new[] { "none", "A" }, reads);
        Assert.AreEqual("B", host.StoredState(Profile("a"))!.Value.State.AsMap()!.Get("label")!.Value.AsText());
    }

    [TestMethod]
    public void SeveralListenersHearEachCommitInRegistrationOrder()
    {
        var heard = new List<string>();
        GameEventScriptHost? built = null;
        var failing = new Listener(heard, "first", fail: true);
        // A listener sees the whole commit, the other type of the request included.
        var second = new Listener(heard, "second", read: () => built!.StoredState(Profile("a")) is { } entry ? entry.State.AsMap()!.Get("label")!.Value.AsText() : "none");
        var errors = new Errors();
        var host = Host(builder => builder.WithStoreListener("Workflow", failing).WithStoreListener("Workflow", second).WithRuntimeObserver(errors));
        built = host;
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Workflow(1), Flow("one")), Set(Profile("a"), Label("Profile", "A"))).Reason);
        CollectionAssert.AreEqual(new[] { "first Workflow +@Workflow:1", "second Workflow +@Workflow:1 A" }, heard);
        CollectionAssert.AreEqual(new[] { "runtime.storeListenerFailure" }, errors.Codes);
        Assert.ThrowsExactly<ArgumentException>(() => GameEventScriptHost.CreateBuilder().WithStoreListener("Workflow", second).WithStoreListener("Workflow", second));
        GameEventScriptHost.CreateBuilder().WithStoreListener("Workflow", second).WithStoreListener("Profile", second);
    }

    [TestMethod]
    public void AResetWithoutTheStorageTellsTheListenersTheEntriesAreGone()
    {
        var heard = new List<string>();
        var listener = new Listener(heard, "l");
        var host = Host(builder => builder.WithStoreListener("Workflow", listener).WithStoreListener("Task", listener).WithStoreListener("Profile", listener));
        var resolver = host.StorageResolver(WorkflowType);
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Workflow(2), Flow("two")), Set(Workflow(1), Flow("one")), Set(Task(1, 1), Label("Profile", "z"))).Reason);
        heard.Clear();

        host.Reset(keepStorage: true);
        Assert.IsEmpty(heard);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        Assert.HasCount(2, resolver.Handles(null)!);

        host.Reset();
        // The empty Profile store is not reported; the others in the order of their type names.
        CollectionAssert.AreEqual(new[] { "l Task -" + Task(1, 1), "l Workflow -@Workflow:1 -@Workflow:2" }, heard);
        Assert.AreSame(resolver, host.StorageResolver(WorkflowType));
        Assert.IsEmpty(resolver.Handles(null)!);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        heard.Clear();

        // The revision counter goes on, and a load is one commit.
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Workflow(1), Flow("one"))).Reason);
        Assert.AreEqual("@Workflow:1~3", host.StoredState(Workflow(1))!.Value.Handle.ToString());
        heard.Clear();
        Assert.IsTrue(host.LoadStores(":Store(@Workflow)\n2: [name: 'two']\n").IsCommitted);
        CollectionAssert.AreEqual(new[] { "l Workflow +@Workflow:2 -@Workflow:1" }, heard);
    }

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void ARepeatedReadOfOneEntryAllocatesNothing()
    {
        var host = Host();
        Assert.AreEqual(GesTransactionReason.None, Submit(host, Set(Workflow(1), Flow("one", "a", "b")), Set(Profile("a"), Label("Profile", "A"))).Reason);
        var workflow = Workflow(1);
        var profile = Profile("a");
        long sum = 0;
        void Read()
        {
            for (var index = 0; index < 1000; index++)
            {
                sum += host.StoredState(workflow)!.Value.State.AsMap()!.Length;
                sum += host.StoredState(profile)!.Value.State.AsMap()!.Length;
            }
        }

        Read();
        _ = AllocationMeasurement.MeasureBytes(Read);
        Assert.AreEqual(0L, AllocationMeasurement.MeasureBytes(Read), "Reading a committed entry again must not allocate.");
        Assert.IsGreaterThan(0L, sum);
    }

    private sealed class Answers : IGesChangeAnswerSink
    {
        internal GesChangeAnswer? Last { get; private set; }

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer) => Last = answer;
    }

    private sealed class Missing : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call) => call.SetMissing();
    }

    private sealed class Validator(Action read) : IGesChangeValidator
    {
        public GesChangeDecision? Validate(string typeName, GesChangeRequest request)
        {
            read();
            return GesChangeDecision.Accept;
        }
    }

    private sealed class Listener(List<string> heard, string name, bool fail = false, Func<string>? read = null) : IGesStoreListener
    {
        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
        {
            var line = $"{name} {typeName}" + string.Concat(created.Select(handle => " +" + handle)) + string.Concat(changed.Select(handle => " ~" + handle))
                + string.Concat(removed.Select(handle => " -" + handle));
            heard.Add(read is null ? line : line + " " + read());
            if (fail) throw new InvalidOperationException("The first listener fails.");
        }
    }

    private sealed class Handler(Action<GameEventScriptMessage> handle) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => handle(message);
    }

    private sealed class Errors : IGesRuntimeObserver
    {
        internal List<string> Codes { get; } = [];

        public void RuntimeError(GesDiagnostic diagnostic) => Codes.Add(diagnostic.Code);
    }
}
