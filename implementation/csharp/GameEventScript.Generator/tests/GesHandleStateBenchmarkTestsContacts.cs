// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using ContactModel = GameEventScript.Tests.Generator.Contacts.Model;

namespace GameEventScript.Tests.Generator;

// Nested model records per tick (artifacts/design/doctrine2-handle-reads-draft.md, R11): the states of
// conformance/fixtures/SchemaGeneration/contacts.gess, which a resolver answers as generated models with a new revision on
// every tick, the readings of two 16-field contacts, up to eight passive signals and the contacts of two sweeps, and a bot's
// view and part view once and then as unchanged. A message `Tick(readings, passive, bot)` reaches script handlers that read
// one nested field, the count of a List of records, both, format a nested record as text, read both from unchanged answers,
// reach the contacts through the bot's Map of part handles and the part view's handle and count them or run `:min` over both
// Lists, one field per element; a message `SweepCompleted(part, contacts)` built from its model reaches a handler that runs
// the same `:min` over its argument. Per read the time and the bytes allocated are printed; the bytes per tick of each row are
// ratchets. Mirrors the Swift tests (GeneratedHandleStateBenchmarkTests, contacts).
public sealed partial class GesHandleStateBenchmarkTests
{
    // Upper bounds of the bytes allocated per tick by each row. A benchmark that allocates less lowers its bound in the same
    // change. A bound of one byte means no allocation per tick. Nested model records and the records of Lists are lazy Records
    // of their own (Doctrine-2 phase A); as eager Records they allocated 3 624 bytes for the nested field, 2 205 for the count,
    // 8 903 as text, 27 816 for the count through the parts, 27 848 for `:min` and 14 040 for the message.
    private static readonly Dictionary<string, double> ContactBounds = new()
    {
        ["empty handler"] = 1,
        ["empty, handle parameters"] = 1,
        ["nested field"] = 1_700,
        ["list count"] = 1_150,
        ["both"] = 2_800,
        ["nested as :Text"] = 7_600,
        ["both, unchanged"] = 1,
        ["parts → contacts count"] = 12_100,
        ["parts → contacts :min"] = 12_150,
        ["message, empty handler"] = 6_200,
        ["message :min"] = 6_250,
    };

    private const string ContactParameters = "readings as @Readings, passive as @Passive, bot as @Bot";
    private const string EmptyBody = "if 1 < 0 { emit Out(value: 0) }";
    private const string MinBody = "let s be bot.parts['em'].scannerContacts\nlet m be s.contacts[:min c => c.range] default s.previousContacts[:min c => c.range]\n"
        + "if m = nothing { emit Out(value: 0) }";

    // The rows: the handler, the reference row its reads are measured against, the number of reads, whether the resolver
    // answers unchanged after the first tick and whether the tick sends `SweepCompleted` instead of `Tick`. Each body binds
    // what it reads, so that every read executes, under a condition that never holds.
    private static readonly (string Name, string Handler, string Reference, int Reads, bool Frozen, bool Sweep)[] ContactRows =
    [
        ("empty handler", $"on Tick(readings, passive, bot) {{\n{EmptyBody}\n}}", "", 0, false, false),
        ("empty, handle parameters", Tick(EmptyBody), "empty handler", 0, false, false),
        ("nested field", Tick("let r be readings.latestReading.range\nif r = nothing { emit Out(value: 0) }"), "empty, handle parameters", 1, false, false),
        ("list count", Tick("let n be passive.signals[:count]\nif n < 0 { emit Out(value: 0) }"), "empty, handle parameters", 1, false, false),
        ("both", Tick("let r be readings.latestReading.range\nlet n be passive.signals[:count]\nif r = nothing and n < 0 { emit Out(value: 0) }"), "empty, handle parameters", 2, false, false),
        ("nested as :Text", Tick("let t be readings.latestReading as :Text\nif t = \"\" { emit Out(value: 0) }"), "empty, handle parameters", 1, false, false),
        ("both, unchanged", Tick("let r be readings.latestReading.range\nlet n be passive.signals[:count]\nif r = nothing and n < 0 { emit Out(value: 0) }"), "empty, handle parameters", 2, true, false),
        ("parts → contacts count", Tick("let n be bot.parts['em'].scannerContacts.contacts[:count]\nif n < 0 { emit Out(value: 0) }"), "empty, handle parameters", 1, false, false),
        ("parts → contacts :min", Tick(MinBody), "empty, handle parameters", 1, false, false),
        ("message, empty handler", $"on SweepCompleted(part, contacts) {{\n{EmptyBody}\n}}", "", 0, false, true),
        ("message :min", "on SweepCompleted(part, contacts) {\nlet m be contacts[:min c => c.range]\nif m = nothing { emit Out(value: 0) }\n}", "message, empty handler", 1, false, true),
    ];

    private static string Tick(string body) => $"on Tick({ContactParameters}) {{\n{body}\n}}";

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void NestedModelValueCost()
    {
        var samples = new Dictionary<string, Sample>();
        // The first two passes let tiered compilation settle the code of every row, including the many small methods of the
        // generated sources; the third one counts.
        for (var pass = 0; pass < 3; pass++)
        {
            foreach (var row in ContactRows) samples[row.Name] = MeasureContacts(row.Handler, row.Frozen, row.Sweep);
        }

        var lines = new List<string>();
        foreach (var (name, _, reference, reads, _, _) in ContactRows)
        {
            var sample = samples[name];
            var line = $"{name,-24}: {sample.Microseconds:0.000} µs, {sample.Bytes:0.0} bytes per tick";
            if (reads > 0)
            {
                var held = samples[reference];
                line += $"; per read {(sample.Microseconds - held.Microseconds) / reads:0.000} µs, {(sample.Bytes - held.Bytes) / reads:0.0} bytes";
            }

            lines.Add(line);
        }

        Console.WriteLine("Nested model values per tick (C#):\n" + string.Join('\n', lines));
        foreach (var (name, _, _, _, _, _) in ContactRows) Assert.IsLessThanOrEqualTo(ContactBounds[name], samples[name].Bytes, name);
    }

    // Upper bounds of the bytes one eager build of each row allocates: the stored value of a generated model, which stays an
    // eager Record with eager nested records (specs/Schemas.md#lazy-model-values), as a store keeps it. Generated code lists
    // the fields in canonical order and the runtime takes such keys without sorting (Doctrine-2 phase C); sorted, the rows
    // allocated 1 648, 3 632, 27 976 and 1 672 bytes in about twice the time.
    private static readonly Dictionary<string, double> EagerBounds = new()
    {
        ["contact"] = 1_600,
        ["readings"] = 3_500,
        ["contacts"] = 26_600,
        ["scanner state"] = 1_600,
    };

    // The eager rows: one 16-field contact, the readings with two of them, the contacts of two sweeps with eight each and the
    // 19-field scanner state of scanner.gess.
    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void EagerModelValueCost()
    {
        var resolver = new ContactResolver();
        resolver.Advance();
        var scanner = new Resolver();
        scanner.Advance();
        var rows = new (string Name, Func<GesValue> Build)[]
        {
            ("contact", () => resolver.Readings.LatestReading!.ToStoredValue()),
            ("readings", resolver.Readings.ToStoredValue),
            ("contacts", resolver.Contacts.ToStoredValue),
            ("scanner state", scanner.ScannerState.ToStoredValue),
        };
        var samples = new Dictionary<string, Sample>();
        for (var pass = 0; pass < 3; pass++)
        {
            foreach (var (name, build) in rows) samples[name] = MeasureEager(build);
        }

        Console.WriteLine("Eager model values per build (C#):\n" + string.Join('\n', rows.Select(row => $"{row.Name,-14}: {samples[row.Name].Microseconds:0.000} µs, {samples[row.Name].Bytes:0.0} bytes")));
        foreach (var (name, _) in rows) Assert.IsLessThanOrEqualTo(EagerBounds[name], samples[name].Bytes, name);
    }

    private static Sample MeasureEager(Func<GesValue> build)
    {
        const int Warmup = 20_000, Measured = 100_000;
        var keep = 0;
        for (var index = 0; index < Warmup; index++) keep += build().Length;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (var index = 0; index < Measured; index++) keep += build().Length;
        var end = Stopwatch.GetTimestamp();
        var after = GC.GetAllocatedBytesForCurrentThread();
        Assert.IsGreaterThan(0, keep);
        return new Sample((end - start) * 1_000_000.0 / Stopwatch.Frequency / Measured, (after - before) / (double)Measured);
    }

    // Each benchmark read gives what the resolver answered in that tick: the nested field, the count, the text of the nested
    // record, the count and the minimum through the bot's parts, and the minimum of a message's argument.
    [TestMethod]
    public void ScriptsReadTheNestedModelValues()
    {
        var (host, resolver, output) = ContactHost(
            $"module main\non Tick({ContactParameters}) {{\n"
            + "  let s be bot.parts['em'].scannerContacts\n"
            + "  emit Out(value: [range: readings.latestReading.range, count: passive.signals[:count], text: readings.latestReading as :Text, contacts: s.contacts[:count], "
            + "least: (s.contacts[:min c => c.range] default s.previousContacts[:min c => c.range]).range, previous: readings.previousReading.tick])\n"
            + "}\non SweepCompleted(part, contacts) {\n  emit Out(value: contacts[:min c => c.range].range)\n}\n");
        for (var tick = 1; tick <= 3; tick++)
        {
            resolver.Advance();
            host.Receive(ContactMessage());
            host.Receive(resolver.Sweep().ToMessage());
            host.RunToCompletion();
            Assert.HasCount(2, output.Values);
            var value = output.Values[0].Arguments.ValueAt(0);
            var latest = resolver.Readings.LatestReading!;
            Assert.AreEqual(GesValue.GesFloat(latest.Range!.Value, GesQuantityUnit.UnitMeter), value["range"]);
            Assert.AreEqual(GesValue.GesInteger(resolver.Passive.Signals.Count), value["count"]);
            Assert.AreEqual(latest.ToGesValue().ToString(), value["text"].AsText());
            Assert.AreEqual(GesValue.GesInteger(resolver.Contacts.Contacts.Count), value["contacts"]);
            var least = resolver.Contacts.Contacts.Min(contact => contact.Range!.Value);
            Assert.AreEqual(GesValue.GesFloat(least, GesQuantityUnit.UnitMeter), value["least"]);
            Assert.AreEqual(GesValue.GesInteger(resolver.Readings.PreviousReading!.Tick!.Value), value["previous"]);
            Assert.AreEqual(GesValue.GesFloat(least, GesQuantityUnit.UnitMeter), output.Values[1].Arguments.ValueAt(0));
            output.Values.Clear();
        }
    }

    private static Sample MeasureContacts(string handler, bool frozen, bool sweep)
    {
        var (host, resolver, output) = ContactHost("module main\n" + handler + "\n");
        resolver.Frozen = frozen;
        long ticks = 0, bytes = 0;

        void Tick(bool counted)
        {
            resolver.Advance();
            var message = sweep ? null : ContactMessage();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            // A game server builds the sweep's message from its model when it sends it.
            host.Receive(message ?? resolver.Sweep().ToMessage());
            host.RunToCompletion();
            var end = Stopwatch.GetTimestamp();
            var after = GC.GetAllocatedBytesForCurrentThread();
            if (!counted) return;
            ticks += end - start;
            bytes += after - before;
        }

        for (var tick = 0; tick < WarmupTicks; tick++) Tick(false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        for (var tick = 0; tick < MeasuredTicks; tick++) Tick(true);
        Assert.IsEmpty(output.Values);
        return new Sample(ticks * 1_000_000.0 / Stopwatch.Frequency / MeasuredTicks, bytes / (double)MeasuredTicks);
    }

    internal static GesSchemaSet ContactSet()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "contacts.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("contacts.gess", File.ReadAllText(fixture)));
    }

    // A ready host that loads the script with the fixture's handle types, every type with a state resolved by one resolver.
    internal static (GameEventScriptHost Host, ContactResolver Resolver, Out Output) ContactHost(string script)
    {
        var set = ContactSet();
        var resolver = new ContactResolver();
        var builder = GameEventScriptHost.CreateBuilder();
        foreach (var type in set.HandleTypes.Where(type => type.Resolved.State is not null)) builder.WithHandleResolver(type, resolver);
        var program = new GesProgramBuilder().WithHandleTypes(set.HandleTypes, GesHandleAccess.Unknown).AddScript(script).Compile();
        var host = builder.Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var output = new Out();
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), output);
        return (host, resolver, output);
    }

    private static readonly ContactModel.EntityHandle ContactEntity = new(1);
    // No model names the readings', signals', part view's or bot view's own types, so the generated code has no handle structs
    // of them.
    private static readonly GesHandle ReadingsHandle = GesHandle.CreateKeyed("Readings", ContactEntity.ToHandle(), GesValue.GesInteger(3));
    private static readonly GesHandle PassiveHandle = GesHandle.CreateKeyed("Passive", ContactEntity.ToHandle(), GesValue.GesInteger(4));
    private static readonly GesHandle BotHandle = GesHandle.CreateKeyed("Bot", ContactEntity.ToHandle());
    private static readonly GesHandle PartHandle = GesHandle.CreateKeyed("Part", ContactEntity.ToHandle(), GesValue.GesInteger(3));

    // The tick's message: the bot's handles, without versions, as a game server sends them.
    internal static GameEventScriptMessage ContactMessage() => GameEventScriptMessage.Create("Tick",
    [
        new("readings", GesValue.GesHandle(ReadingsHandle)),
        new("passive", GesValue.GesHandle(PassiveHandle)),
        new("bot", GesValue.GesHandle(BotHandle)),
    ]);

    // Answers the readings, the signals and the scanner contacts with the tick's content and the tick as their revision,
    // unchanged when the asker holds it; the bot view and the part view with revision 1, then unchanged. A game system keeps
    // one model per state and changes its fields every tick; frozen, it keeps the first tick's content.
    internal sealed class ContactResolver : IGesHandleResolver
    {
        private readonly GesValue _viewRevision = GesValue.GesInteger(1);
        private GesValue _revision = GesValue.GesInteger(0);

        public long Tick { get; private set; }

        public bool Frozen { get; set; }

        public ContactModel.ScannerReadings Readings { get; } = new(Contact(0), Contact(1));

        public ContactModel.PassiveSignals Passive { get; } = new();

        public ContactModel.ScannerContacts Contacts { get; } = new([.. Enumerable.Range(0, 8).Select(index => Contact(index))], [.. Enumerable.Range(0, 8).Select(index => Contact(index + 8))]);

        public ContactModel.BotView Bot { get; } = new(GesDataMap.FromValue(GesValue.GesMap(("em", GesValue.GesHandle(PartHandle)), ("radar", GesValue.GesHandle(PartHandle))))!.Value);

        public ContactModel.PartView Part { get; } = new("radar", new ContactModel.ScannerContactsHandle(ContactEntity, 3));

        private static ContactModel.SensorContact Contact(long seed) => new(10 + seed, 20, 1, 3, 90, 2, 0.5, 0.9, 0.1, seed, 1, new GesPoint(seed, 2), new GesPoint(1, 0),
            ContactModel.ContactKind.Bot, false, new ContactModel.EntityHandle(seed % 64));

        // The sweep's message: the contacts of the last sweep.
        public ContactModel.SweepCompleted Sweep() => new("radar", Contacts.Contacts);

        // The next tick: new content for the readings, the signals and the contacts.
        public void Advance()
        {
            if (Frozen && Tick > 0) return;
            Tick++;
            _revision = GesValue.GesInteger(Tick);
            var latest = Readings.LatestReading!;
            var previous = Readings.PreviousReading!;
            previous.Range = latest.Range;
            previous.Tick = latest.Tick;
            latest.Range = Tick * 7 % 500;
            latest.Bearing = Tick % 360;
            latest.Tick = Tick;
            latest.Position = new GesPoint(Tick % 100, 1);
            var count = (int)(Tick % 9);
            var signals = Passive.Signals;
            while (signals.Count > count) signals.RemoveAt(signals.Count - 1);
            while (signals.Count < count) signals.Add(new ContactModel.SensorSignal(signals.Count * 40, 0.5, ContactModel.ContactKind.Projectile));
            if (count > 0) signals[0].Bearing = Tick % 360;
            for (var index = 0; index < Contacts.Contacts.Count; index++) Contacts.Contacts[index].Range = (Tick * 13 + index * 37) % 900;
        }

        public void Resolve(GesHandleResolveCall call)
        {
            var held = call.HeldVersion;
            switch (call.Handle.TypeName)
            {
                case "Bot" or "Part" when held.ValueKind == GesBytecodeTypeKind.Integer && held.AsInteger() == 1:
                case "Readings" or "Passive" or "ScannerContacts" when held.ValueKind == GesBytecodeTypeKind.Integer && held.AsInteger() == Tick:
                    call.SetUnchanged();
                    return;
                case "Readings":
                    call.SetState(Readings, _revision);
                    return;
                case "Passive":
                    call.SetState(Passive, _revision);
                    return;
                case "ScannerContacts":
                    call.SetState(Contacts, _revision);
                    return;
                case "Bot":
                    call.SetState(Bot, _viewRevision);
                    return;
                default:
                    call.SetState(Part, _viewRevision);
                    return;
            }
        }
    }
}
