// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// Host configuration of the storage (limit, log capacity, reset) has no Conformance transport, and the commit's
// allocation behaviour needs a native measurement.
[TestClass]
[DoNotParallelize]
public sealed class GesTransactionTests
{
    private const string Declarations = """
        record :Wave as { origin: :Number default 0, direction: :Number default 1, speed: :Number default 0 }
        handle @Wave of :Wave with id :Number integer between 0 and 65535
        """;

    [TestMethod]
    public void AStorageLimitRejectsAGrowingTransaction()
    {
        var host = Start($$"""
            {{Declarations}}
            on Go(key) {
              let result be transaction { set @Wave(key as :Number).speed to 1 }
              emit Seen(reason: result.reason)
            }
            """, builder => builder.WithStorageLimit(100));
        var seen = Subscribe(host);
        Send(host, 1);
        Send(host, 2);
        Assert.AreEqual(2 * Entry(host), host.StorageBytes);
        Send(host, 3);
        Send(host, 1);
        CollectionAssert.AreEqual(new[] { "", "", "storageLimit", "" }, seen);
        Assert.AreEqual(host.StorageBytes, host.StorageBytesOf("Wave"));
        Assert.AreEqual(4, host.LastTransactionId);
    }

    [TestMethod]
    public void TheProgramAndTheHostReportTheEntryBytesTheScriptReads()
    {
        var source = $$"""
            {{Declarations}}
            on Go(key) {
              emit Seen(reason: @Wave[:entryBytes] as :Text)
            }
            """;
        var program = new GesProgramBuilder().AddScript(source).Compile();
        var host = GameEventScriptHost.CreateBuilder().Build();
        Assert.AreEqual(0, host.EntryBytesOf("Wave"));
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var seen = Subscribe(host);
        Send(host, 1);
        var bytes = long.Parse(seen[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.AreEqual(bytes, program.EntryBytesOf("Wave"));
        Assert.AreEqual(bytes, host.EntryBytesOf("Wave"));
        Assert.AreEqual(0, program.EntryBytesOf("Other"));
        Assert.AreEqual(0, host.EntryBytesOf("Other"));
        StringAssert.Contains(program.Dump(), " entryBytes=" + bytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.ThrowsExactly<ArgumentNullException>(() => program.EntryBytesOf(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.EntryBytesOf(null!));
    }

    [TestMethod]
    public void ResetClearsTheStoresAndRestartsTransactionIdsUnlessKept()
    {
        var host = Start($$"""
            {{Declarations}}
            on Go(key) {
              transaction { set @Wave(key as :Number).speed to 1 }
            }
            """);
        Send(host, 1);
        Send(host, 2);
        host.Reset(keepStorage: true);
        Assert.AreEqual(2, host.LastTransactionId);
        Assert.AreEqual(2 * Entry(host), host.StorageBytes);
        host.Reset();
        Assert.AreEqual(0, host.LastTransactionId);
        Assert.AreEqual(0, host.StorageBytes);
    }

    // The idempotency window has no Conformance transport for 0, and Reset has none at all.
    [TestMethod]
    public void AZeroWindowTurnsKeysOffButStillChecksThem()
    {
        const string source = $$"""
            {{Declarations}}
            on Go(key) {
              let result be transaction keyed by key { add 1 to @Wave(1).speed }
              emit Seen(reason: result.@id as :Text)
            }
            """;
        var host = Start(source, builder => builder.WithIdempotencyWindow(0));
        var seen = Subscribe(host);
        Send(host, 7);
        Send(host, 7);
        CollectionAssert.AreEqual(new[] { "1", "2" }, seen);

        host.Receive(GameEventScriptMessage.Create("Go", [new("key", GesValue.GesBoolean(true))]));
        host.RunToCompletion();
        Assert.HasCount(2, seen);
        Assert.AreEqual(2, host.LastTransactionId);
    }

    [TestMethod]
    public void ResetForgetsTheKeysEvenWhenItKeepsTheStores()
    {
        var host = Start($$"""
            {{Declarations}}
            on Go(key) {
              let result be transaction keyed by key { add 1 to @Wave(1).speed }
              emit Seen(reason: result.@id as :Text)
            }
            """);
        var seen = Subscribe(host);
        Send(host, 7);
        Send(host, 7);
        host.Reset(keepStorage: true);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        seen.Clear();
        Send(host, 7);
        CollectionAssert.AreEqual(new[] { "2" }, seen);
    }

    // Whether a block is open between frames has no Conformance transport, nor has a reset with its storage kept; the frames'
    // steps and the limit are cases of runtime/transaction-frames.md.
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AFrameNeverEndsInsideABlock(bool keepStorage)
    {
        const string source = $$"""
            {{Declarations}}
            on Go(key) {
              transaction keyed by key {
                add 1 to @Wave(2).speed
                add 1 to @Wave(3).speed
              }
              emit Seen(reason: (@Wave(2).speed * 10 + @Wave(3).speed) as :Text)
            }
            """;
        var whole = Start(source);
        Send(whole, 1);
        Assert.IsTrue(whole.Receive(GameEventScriptMessage.Create("Go", [new("key", GesValue.GesInteger(2))])));
        var steps = whole.RunToCompletion().ExecutedOpcodes;
        var overruns = 0;
        for (var budget = 1; budget <= steps + 1; budget++)
        {
            var host = Start(source);
            Send(host, 1);
            Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Go", [new("key", GesValue.GesInteger(2))])));
            var executed = 0;
            GesExecutionResult frame;
            do
            {
                frame = host.ExecuteFrame(budget);
                Assert.IsFalse(host.Storage.InBlock, $"budget {budget}");
                if (frame.ExecutedOpcodes > budget) overruns++;
                executed += frame.ExecutedOpcodes;
            }
            while (frame.State == GesExecutionState.Paused);
            Assert.AreEqual(GesExecutionState.Completed, frame.State);
            Assert.AreEqual(steps, executed, $"budget {budget}");

            // A reset between two frames finds the transaction whole or not begun.
            host = Start(source);
            var seen = Subscribe(host);
            Send(host, 1);
            var before = host.PrintStores();
            Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Go", [new("key", GesValue.GesInteger(2))])));
            _ = host.ExecuteFrame(budget);
            var committed = host.LastTransactionId == 2;
            host.Reset(keepStorage);
            var printed = host.PrintStores();
            if (keepStorage) Assert.AreEqual(!committed, before == printed, $"budget {budget}");
            host.LoadStores(printed);
            Assert.AreEqual(GesStartState.Ready, host.Start().State);
            seen.Clear();
            Send(host, 2);
            var speed = !keepStorage ? 1 : committed ? 3 : 2;
            CollectionAssert.AreEqual(new[] { $"{speed}{speed}" }, seen, $"budget {budget}");
        }

        Assert.IsGreaterThan(5, overruns);
    }

    // An exception of the observer leaves the frame where it is, here inside the block at the limit: the one way a block stays
    // open behind a frame.
    [TestMethod]
    public void AResetEndsTheBlockAnObserverExceptionLeftOpen()
    {
        var observer = new ThrowingLimitObserver();
        var host = Start($$"""
            {{Declarations}}
            on Go(key) {
              transaction { for step from 1 to 100 { add key to @Wave(2).speed } }
            }
            """, builder => builder.WithRuntimeLimits(new GesRuntimeLimits { MaxExecutionSteps = 60 }).WithRuntimeObserver(observer));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Go", [new("key", GesValue.GesInteger(2))])));
        Assert.ThrowsExactly<InvalidOperationException>(() => host.ExecuteFrame(1000));
        Assert.IsTrue(host.Storage.InBlock);
        host.Reset(keepStorage: true);
        Assert.IsFalse(host.Storage.InBlock);
        Assert.AreEqual(0, host.LastTransactionId);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        host.LoadStores(host.PrintStores());
    }

    private sealed class ThrowingLimitObserver : IGesRuntimeObserver
    {
        public void RuntimeLimitReached(string name, string detail, int limit) => throw new InvalidOperationException(name);
    }

    [TestMethod]
    public void EachTypeCountsItsRevisionsAcrossChangesRemovalsAndLoads()
    {
        // Revisions are not script-visible, so their counter is checked on the host's stores.
        var host = Start($$"""
            {{Declarations}}
            handle @Tide of :Wave with id :Number integer between 0 and 65535
            on Set(key, speed) {
              transaction { set @Wave(key as :Number).speed to speed }
            }
            on Drop(key) {
              transaction { remove @Wave(key as :Number) }
            }
            on Ebb(key, speed) {
              transaction { set @Tide(key as :Number).speed to speed }
            }
            """);
        Send(host, "Set", 1, 5);
        Send(host, "Set", 2, 5);
        Send(host, "Set", 1, 6);
        Send(host, "Set", 1, 6);
        Send(host, "Ebb", 1, 5);
        CollectionAssert.AreEqual(new long[] { 3, 2 }, Revisions(host, "Wave"));
        CollectionAssert.AreEqual(new long[] { 1 }, Revisions(host, "Tide"));

        // A removal takes the next value, so the entry written again after it is newer than every earlier change.
        Send(host, "Drop", 2, 0);
        Send(host, "Set", 2, 5);
        CollectionAssert.AreEqual(new long[] { 3, 5 }, Revisions(host, "Wave"));

        // A load replaces the entries as one transaction whose writes continue the counter.
        Assert.IsTrue(host.LoadStores(":Store(@Wave)\n1: [speed: 7]\n", ["Wave"]).IsCommitted);
        var loaded = Revisions(host, "Wave");
        Assert.HasCount(1, loaded);
        Assert.IsGreaterThan(5L, loaded[0]);
        CollectionAssert.AreEqual(new long[] { 1 }, Revisions(host, "Tide"));
    }

    [TestMethod]
    public void TheLogCapacityFollowsTheRuntimeLimit()
    {
        var host = Start($$"""
            {{Declarations}}
            on Go(key) {
              transaction { set @Wave(1).speed to key }
              emit Seen(reason: @Transaction[:count] as :Text)
            }
            """, builder => builder.WithRuntimeLimits(new GesRuntimeLimits { MaxTransactionLog = 3 }));
        var seen = Subscribe(host);
        for (var key = 1; key <= 5; key++) Send(host, key);
        CollectionAssert.AreEqual(new[] { "1", "2", "3", "3", "3" }, seen);
    }

    [TestMethod]
    public void AHostReadsItsLogBeforeTheFirstTransactionAndAfterAReset()
    {
        var host = Start($$"""
            {{Declarations}}
            on Go(key) {
              if key > 0 { transaction { set @Wave(1).speed to key } }
              emit Seen(reason: @Transaction[:count] as :Text)
              emit Seen(reason: @Transaction(1).status)
            }
            """);
        var seen = Subscribe(host);
        Send(host, 0);
        host.Reset();
        host.Start();
        Send(host, 0);
        Send(host, 1);
        host.Reset(keepStorage: true);
        host.Start();
        Send(host, 0);
        host.Reset();
        host.Start();
        Send(host, 0);
        Send(host, 1);
        CollectionAssert.AreEqual(new[] { "0", "", "0", "", "1", "applied", "1", "applied", "0", "", "1", "applied" }, seen);
    }

    // A host creates its log with its first transaction.
    [TestMethod]
    [TestCategory("Allocation")]
    public void AHostWithoutTransactionsAllocatesNoLog()
    {
        static long Bytes(int capacity)
        {
            var builder = GameEventScriptHost.CreateBuilder().WithRuntimeLimits(new GesRuntimeLimits { MaxTransactionLog = capacity });
            for (var round = 0; round < 10; round++) builder.Build();
            return AllocationMeasurement.MeasureBytes(() => builder.Build());
        }

        Assert.AreEqual(Bytes(1), Bytes(4096));
    }

    [TestMethod]
    public void ANotANumberResultRejectsTheBlockAtItsPlace()
    {
        // Infinity minus Infinity is not a number: the block is rejected with #invalidMath at the field or the first List element
        // it happens at, and no verb of it takes effect.
        var host = Start("""
            record :Gauge as { level: :Number default 2, marks: :List(:Number) max 3 default [] }
            handle @Gauge of :Gauge with id :Number integer between 1 and 9
            on Go(key) {
              transaction {
                set @Gauge(1).level to 1 / 0
                append 5 to @Gauge(1).marks
                append 1 / 0 to @Gauge(1).marks
              }
              let field be transaction {
                set @Gauge(2).level to 7
                subtract 1 / 0 from @Gauge(1).level
              }
              let list be transaction { subtract 1 / 0 from @Gauge(1).marks }
              let written be transaction { set @Gauge(2).level to 0 / 0 }
              for t in [field, list, written] {
                emit Seen(reason: (t.reason as :Text) + " " + (failure of t.failure as :Text) + " " + (t.issues[1].entry as :Text) + " " + t.issues[1].path)
              }
              emit Seen(reason: (@Gauge(1).level as :Text) + " " + (@Gauge(1).marks as :Text) + " " + (@Gauge(2).level as :Text))
            }
            """);
        var seen = Subscribe(host);
        Send(host, 1);
        CollectionAssert.AreEqual(new[]
        {
            "#failedValue #invalidMath @Gauge:1 level", "#failedValue #invalidMath @Gauge:1 marks[2]", "#failedValue #invalidMath @Gauge:2 level", "Infinity [5, Infinity] nothing",
        }, seen);
    }

    [TestMethod]
    public void PrintedDateAndTimeFieldsLoadBackEqual()
    {
        // A Program's record holds free values, which print in their constructor form.
        var host = Start("""
            record :Task as { due: :Date default :Date('2026-01-31'), span: :Duration }
            handle @Task of :Task with id :Number integer between 1 and 99
            on Go(key) {
              transaction {
                add :Duration('P1M') to @Task(key).due
                set @Task(key).span to 'P1DT2H'
              }
            }
            """);
        Send(host, 4);
        var printed = host.PrintStores();
        Assert.AreEqual(":Store(@Task)\n4: [due: :Date(\"2026-02-28\"), span: :Duration(\"P1DT2H\")]\n", printed);
        host.Reset();
        Assert.IsTrue(host.LoadStores(printed).IsCommitted);
        Assert.AreEqual(printed, host.PrintStores());
    }

    [TestMethod]
    public void TheHostReadsItsWallClockOncePerLogicalMessage()
    {
        var program = new GesProgramBuilder().WithExternalTypeCatalog(GesHostLibrary.Catalog()).AddScript("""
            on Go(key) { emit Seen(reason: :host.now().iso) }
            on Go(key) { emit Seen(reason: :host.now().iso) }
            on Quiet(key) { emit Seen(reason: 'quiet') }
            """).Compile();
        GameEventScriptHost Build(IGesWallClock clock)
        {
            var host = GameEventScriptHost.CreateBuilder().WithExtensionRegistry(GesHostLibrary.Extensions()).WithWallClock(clock).Build();
            host.Load(program);
            Assert.AreEqual(GesStartState.Ready, host.Start().State);
            return host;
        }

        // A clock that moves at each reading shows one reading per message that calls it, none for one that does not.
        var counting = new CountingWallClock();
        var host = Build(counting);
        var seen = Subscribe(host);
        Send(host, 1);
        if (!host.Receive(GameEventScriptMessage.Create("Quiet", [new("key", GesValue.GesInteger(1))]))) Assert.Fail();
        host.RunToCompletion();
        Send(host, 2);
        Assert.AreEqual(2, counting.Readings);
        CollectionAssert.AreEqual(new[] { "1970-01-01T00:00Z", "1970-01-01T00:00Z", "quiet", "1970-01-01T00:00:01Z", "1970-01-01T00:00:01Z" }, seen);

        // A virtual clock goes back when set; a reading outside the years 0001 to 9999 is nothing.
        var clock = new GesVirtualWallClock(1_797_411_600_000);
        host = Build(clock);
        seen = Subscribe(host);
        Send(host, 1);
        clock.UnixMilliseconds = -62_135_596_800_000;
        Send(host, 2);
        clock.UnixMilliseconds = -62_135_596_800_001;
        Send(host, 3);
        CollectionAssert.AreEqual(new[] { "2026-12-16T09:00Z", "2026-12-16T09:00Z", "0001-01-01T00:00Z", "0001-01-01T00:00Z", "", "" }, seen);
        Assert.IsLessThan(60_000L, Math.Abs(new GesSystemWallClock().UnixMilliseconds - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    private sealed class CountingWallClock : IGesWallClock
    {
        public int Readings { get; private set; }

        public long UnixMilliseconds => Readings++ * 1000L;
    }

    [TestMethod]
    public void PrintedStoresLoadBackEqual()
    {
        // Keys with and without a part, defaults left out, a computed field never written.
        var host = Start("""
            record :Unit as { name: :Text default "", tags: :List(:Text) max 2 default [], label: :Text computed by name + '!' }
            handle @Unit of :Unit with id :Text max 16
            record :Part as { mass: :Number default 1 }
            handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
            on Go(key) {
              transaction {
                set @Unit('drone.a').name to 'A'
                append 'x' to @Unit('7').tags
                set @Part(@Unit('drone.a'), 3).mass to 2.5
                set @Part(@Unit('7'), 0).mass to key
                set @Part(@Unit('7'), 1).mass to 1
              }
            }
            """);
        Send(host, 4);
        var printed = host.PrintStores();
        Assert.AreEqual("""
            :Store(@Part, @Unit)
            @Part {
              '7'/0: [mass: 4]
              '7'/1: [:]
              drone.a/3: [mass: 2.5]
            }
            @Unit {
              '7': [tags: ["x"]]
              drone.a: [name: "A"]
            }

            """, printed);
        Assert.AreEqual(":Store(@Unit, @Part)\n@Unit {\n  '7': [tags: [\"x\"]]\n  drone.a: [name: \"A\"]\n}\n@Part {\n  '7'/0: [mass: 4]\n  '7'/1: [:]\n  drone.a/3: [mass: 2.5]\n}\n",
            host.PrintStores(["Unit", "Part"]));
        Assert.AreEqual(":Store(@Unit)\n'7': [tags: [\"x\"]]\ndrone.a: [name: \"A\"]\n", host.PrintStores(["Unit"]));
        host.Reset();
        Assert.AreEqual(":Store(@Part, @Unit)\n", host.PrintStores());
        Assert.IsTrue(host.LoadStores(printed).IsCommitted);
        Assert.AreEqual(printed, host.PrintStores());
        Assert.ThrowsExactly<ArgumentException>(() => host.PrintStores(["Missing"]));
        Assert.ThrowsExactly<ArgumentException>(() => host.PrintStores(["Transaction"]));
        Assert.ThrowsExactly<ArgumentException>(() => host.PrintStores(["Unit", "Unit"]));
    }

    // The type hash covers the fields of a nested record, so Programs whose nested records differ cannot share a store.
    [TestMethod]
    public void LoadRejectsAStoreWhoseNestedRecordHasOtherFields()
    {
        static GameEventScriptProgram Compile(string field) => new GesProgramBuilder().AddScript($$"""
            record :Inner as { {{field}}: :Number default 0 }
            record :Slot as { inner: :Inner }
            handle @Slot of :Slot with id :Number integer between 0 and 9
            on Go { transaction { remove @Slot(1) } }
            """).Compile();

        var host = GameEventScriptHost.CreateBuilder().Build();
        host.Load(Compile("a"));
        host.Load(Compile("a"));
        var error = Assert.ThrowsExactly<GesDynamicLinkException>(() => host.Load(Compile("b")));
        Assert.AreEqual(GesDiagnosticCodes.LinkMismatchedStoreType, error.Diagnostic.Code);
    }

    [TestMethod]
    public void LoadRejectsAnEntrySizeBelowTheKeyWithItsRoot()
    {
        // The validator knows only the part's own key; the root's 2 + 16 bytes are known once @Unit is linked.
        var program = new GesProgramBuilder().AddScript("""
            record :Unit as { name: :Text default "" }
            handle @Unit of :Unit with id :Text max 16
            record :Part as { mass: :Number default 1 }
            handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
            on Go(key) { transaction { set @Part(@Unit('a'), 3).mass to key } }
            """).Compile();
        var entries = program.Bindings.Entries.ToArray();
        var index = Array.FindIndex(entries, entry => entry.Kind == GesBinaryBindKind.StoreType && program.StringConstants.Resolve(entry.Name) == "Part");
        var layout = GesStoreTypeLayout.Read(entries[index].ArgumentNames);
        var forged = new GesStoreTypeLayout(layout.Hash, layout.StateName, layout.Flags, layout.RootName, layout.IdMinimum, layout.IdMaximum,
            layout.IdMaxLength, layout.PartMinimum, layout.PartMaximum, layout.PartMaxLength, 8 + 8);
        var source = entries[index];
        entries[index] = new GesBindingSegment.Entry(source.Kind, source.Name, forged.Write(), source.EntryAddress, source.Id, source.RequiredTags,
            source.ExcludedTags, source.RequiredRegisterCount, source.RequiredCallStackDepth);
        var copy = new GameEventScriptProgram(program.FormatVersion, program.ModuleName, program.ProgramVersion, program.RequiredRegisterCount,
            program.RequiredCallStackDepth, program.StringConstants, program.UInt16IndexLists, new GesBindingSegment(entries), program.Code,
            program.DebugSymbols, program.SourceMap, program.SourceArchive, program.BuildMetadata, program.OpaqueSections);
        copy.Validate();

        var host = GameEventScriptHost.CreateBuilder().Build();
        var error = Assert.ThrowsExactly<GesDynamicLinkException>(() => host.Load(copy));
        Assert.AreEqual(GesDiagnosticCodes.LinkMismatchedStoreType, error.Diagnostic.Code);
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
    }

    [TestMethod]
    public void AVerbOutsideOfABlockLeavesNothingBehind()
    {
        // No compiler writes such a Program, and the validator accepts it (specs/Bytecode.md#transactions).
        var type = GesSchemaSet.Parse([new GesSchemaSource("flow.gess", """
            schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5 }
            schema :Flow as { card: :Card optional }
            handle @Flow of :Flow with id :Number integer between 0 and 9
            """)]).HandleTypes.Single(type => type.Name == "Flow");
        var bytes = new GesProgramBuilder().WithHandleTypes([type], GesHandleAccess.Writable).AddScript("""
            on Go(flow as @Flow) {
              transaction { set flow.card.bio to 'lost' }
            }
            on Next(flow as @Flow) {
              transaction { add 1 to flow.card.points }
              emit Seen(reason: flow.card as :Text)
            }
            """).Compile(new GesCompileOptions { DebugInfo = GesDebugInfoOptions.None }).Encode();
        foreach (var opcode in new[] { GesBytecodeOpCode.TransactionBegin, GesBytecodeOpCode.TransactionCommit })
        {
            var row = new byte[16];
            row[0] = (byte)opcode;
            var at = bytes.AsSpan().IndexOf(row);
            Assert.IsGreaterThan(0, at);
            bytes[at] = (byte)GesBytecodeOpCode.Nop;
        }

        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(type).Build();
        host.Load(GameEventScriptProgram.Read(bytes));
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var seen = Subscribe(host);
        var flow = new GesMessageArgument("flow", GesValue.GesHandle(GesHandle.Create("Flow", GesValue.GesInteger(1))));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Go", [flow])));
        Assert.AreEqual(GesExecutionState.Completed, host.RunToCompletion().State);
        Assert.AreEqual(0, host.LastTransactionId);
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Next", [flow])));
        Assert.AreEqual(GesExecutionState.Completed, host.RunToCompletion().State);
        CollectionAssert.AreEqual(new[] { ":Record(\"Card\", [points: 6])" }, seen);
    }

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void CommittingAnExistingEntryHasNoPerTransactionAllocation()
    {
        // The handles are built once: making a handle value allocates it, the block and its commit must not.
        var host = Start($$"""
            {{Declarations}}
            on Go(key) {
              let first be @Wave(1)
              let second be @Wave(2)
              for step in (from 1 to key) as :Range {
                transaction {
                  add 1 to first.speed
                  scale second.direction by 1
                }
              }
            }
            """, builder => builder.WithRuntimeLimits(new GesRuntimeLimits { MaxExecutionSteps = 0, MaxLoopIterations = 0 }));
        var iterations = 16;
        void Run() => Send(host, iterations);
        for (var index = 0; index < 10; index++) Run();
        var small = AllocationMeasurement.MeasureBytes(Run);
        iterations = 1024;
        for (var index = 0; index < 10; index++) Run();
        var large = AllocationMeasurement.MeasureBytes(Run);
        Assert.AreEqual(small, large, "Additional transactions on existing entries must not allocate additional heap storage.");
    }

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void AWatcherOnAnotherEntryAddsNoPerTransactionAllocation()
    {
        // A watcher on @Wave(3) must not make commits of other entries allocate: the commit only looks up watchers.
        var host = Start($$"""
            {{Declarations}}
            on Watch() {
              emit on every change of @Wave(3) named 'w' Seen(reason: "changed")
            }
            on Go(key) {
              let first be @Wave(1)
              for step in (from 1 to key) as :Range {
                transaction { add 1 to first.speed }
              }
            }
            """, builder => builder.WithRuntimeLimits(new GesRuntimeLimits { MaxExecutionSteps = 0, MaxLoopIterations = 0 }));
        if (!host.Receive(GameEventScriptMessage.Create("Watch", [])) || host.RunToCompletion().State != GesExecutionState.Completed)
            throw new InvalidOperationException("The watcher setup did not complete.");
        var iterations = 16;
        void Run() => Send(host, iterations);
        for (var index = 0; index < 10; index++) Run();
        var small = AllocationMeasurement.MeasureBytes(Run);
        iterations = 1024;
        for (var index = 0; index < 10; index++) Run();
        var large = AllocationMeasurement.MeasureBytes(Run);
        Assert.AreEqual(small, large, "Commits of an unwatched entry must not allocate additional heap storage while another entry is watched.");
    }

    private static GameEventScriptHost Start(string source, Func<GesHostBuilder, GesHostBuilder>? configure = null)
    {
        var program = new GesProgramBuilder().AddScript(source).Compile();
        var builder = GameEventScriptHost.CreateBuilder();
        var host = (configure?.Invoke(builder) ?? builder).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return host;
    }

    private static List<string> Subscribe(GameEventScriptHost host)
    {
        var handler = new SeenHandler();
        host.Subscribe(GesMessageSignature.Create("Seen", ["reason"]), handler);
        return handler.Seen;
    }

    private static void Send(GameEventScriptHost host, long key)
    {
        if (!host.Receive(GameEventScriptMessage.Create("Go", [new("key", GesValue.GesInteger(key))])) || host.RunToCompletion().State != GesExecutionState.Completed)
            throw new InvalidOperationException("The transaction workload did not complete.");
    }

    private static void Send(GameEventScriptHost host, string name, long key, long speed)
    {
        GesMessageArgument[] arguments = name == "Drop"
            ? [new("key", GesValue.GesInteger(key))]
            : [new("key", GesValue.GesInteger(key)), new("speed", GesValue.GesInteger(speed))];
        if (!host.Receive(GameEventScriptMessage.Create(name, arguments)) || host.RunToCompletion().State != GesExecutionState.Completed)
            throw new InvalidOperationException("The transaction workload did not complete.");
    }

    // The revisions of a store's entries in key order.
    private static long[] Revisions(GameEventScriptHost host, string type)
    {
        var store = host.Storage.Store(type)!;
        var revisions = new long[store.Count];
        for (var slot = 0; slot < revisions.Length; slot++) revisions[slot] = store.Revision(slot);
        return revisions;
    }

    // The logical bytes of one @Wave entry, as the script reads them.
    private static long Entry(GameEventScriptHost host) => host.StorageBytesOf("Wave") / Math.Max(1, host.SnapshotStores()[0].Count);

    private sealed class SeenHandler : IGesNativeMessageHandler
    {
        public List<string> Seen { get; } = [];

        public void Handle(GameEventScriptMessage message, GesContext context)
        {
            Seen.Add(message.Arguments.IsNothingAt(0) ? "" : message.Arguments.GetAsText(0));
        }
    }
}
