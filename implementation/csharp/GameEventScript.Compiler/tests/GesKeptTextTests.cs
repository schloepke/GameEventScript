// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;

namespace GameEventScript.Tests.Native.Compiler;

// The texts a host keeps of the entries its commit writer prints (specs/HostRuntime.md#commit-writer): every print gives what a host
// without them prints, whatever changed in between. Debug builds also print each kept text again. Mirrors the Swift tests
// (KeptTextTests).
[TestClass]
public sealed class GesKeptTextTests
{
    private const string Schemas = """
        schema :Node as { kind: :Tag(#row, #text) block word, text: :Text max 16 optional block value, children: :List(:Node) max 4 depth 6 optional block body }
        schema :Flow as {
          name: :Text max 200 default 'new'
          points: :Number integer between -1000 and 1000 default 0
          ratio: :Number default 0
          mass: :Quantity(kg) optional
          body: :Node optional
          free: :List default []
          size: :Number computed by points + 1
        }
        schema :Page as { label: :Text max 16 default 'page', rank: :Number integer between 0 and 9 default 0 }
        handle @Flow of :Flow with id :Number integer between 0 and 999 versioned by revision
        handle @Page of :Page attached to @Flow with part :Number integer between 0 and 99
        handle @Plain of :Page with id :Text max 8
        """;

    private const string Script = """
        module main
        record :Tally as { count: :Number default 0 }
        handle @Tally of :Tally with id :Number integer between 0 and 9
        on Block(flow as @Flow, plain as @Plain, n as :Number) {
          transaction {
            add n to flow.points
            set plain.rank to n
            add 1 to @Tally(1).count
          }
        }
        export function blocks(_ flow as @Flow, plain as @Plain, n as :Number) {
          transaction {
            add n to flow.points
            set plain.rank to n
          }
          transaction {
            set flow.name to 'called'
            add n to flow.points
            add 1 to @Tally(1).count
          }
          if n = 4 { fail #no }
          return flow.points
        }
        on Many(flow as @Flow, count as :Number) {
          for step in (from 1 to count) as :Range { transaction { set flow.points to step } }
        }
        """;

    private static readonly GesSchemaSet Types = GesSchemaSet.Parse(Schemas);
    private static readonly GesHandleType FlowType = Types.HandleType("Flow");
    private static readonly GesHandleType PageType = Types.HandleType("Page");
    private static readonly GesHandleType PlainType = Types.HandleType("Plain");

    private static readonly GesDocumentFormat[] Formats =
    [
        new(), new() { LineWidth = 30 }, new() { Indentation = 0 }, new() { PrefixedUnits = false }, new() { Blocks = true }, new() { LineWidth = 1000, Blocks = true },
    ];

    [TestMethod]
    [DataRow(0x5EEDu)]
    [DataRow(0xC0DEu)]
    [DataRow(0x7A11u)]
    public void EveryPrintIsThatOfAHostThatKeepsNothing(uint seed)
    {
        var random = new Generator(seed);
        var (keeping, plain) = (new Side(true), new Side(false));
        var (refused, tight, compensated, reused, reusedBytes) = (0, 0, 0, 0, 0);
        var utf8 = false;
        var documents = new List<string> { ":Store(@Flow, @Page, @Plain)\n" };
        for (var round = 0; round < 500; round++)
        {
            // Mostly one format, as a host that saves has, and several prints of one commit now and then.
            var prints = new List<(string[]? Types, GesDocumentFormat Format, bool Utf8)>();
            for (var count = random.Next(8) switch { 0 => 0, 1 => 2, 2 => 3, _ => 1 }; count > 0; count--)
            {
                // The form changes now and then, within one commit too.
                if (random.Next(6) == 0) utf8 = !utf8;
                prints.Add((random.Next(6) switch { 0 => ["Flow"], 1 => ["Plain", "Page"], 2 => ["Page"], _ => null }, Formats[random.Next(3) == 0 ? random.Next(Formats.Length) : 0], utf8));
            }

            var failure = random.Next(8) == 0 ? 1 + random.Next(2) : 0;
            var rows = random.Next(4) == 0 ? 0 : 64;
            // Limits around what the host prints now decide by the counts of the kept texts.
            var limits = GesDocumentLimits.Stores;
            if (random.Next(3) == 0 && prints.Count > 0)
            {
                var text = plain.Print(prints[0].Types, prints[0].Format, limits);
                var usage = limits.Measure(text.StartsWith(":Store", StringComparison.Ordinal) ? text : documents[0]);
                plain.Heard.Clear();
                limits = random.Next(2) == 0
                    ? new GesDocumentLimits { MaxInputScalars = Math.Max(1, usage.InputScalars + random.Next(7) - 3), MaxItems = 0 }
                    : new GesDocumentLimits { MaxInputScalars = 0, MaxItems = Math.Max(1, usage.Items + random.Next(5) - 2) };
                tight++;
            }

            var kind = random.Next(16);
            var operations = new List<GesChangeOperation>();
            for (var count = 1 + random.Next(4); count > 0; count--) operations.Add(Operation(random));
            var message = GameEventScriptMessage.Create("Block",
                [new("flow", GesValue.GesHandle(Flow(random.Next(6)))), new("plain", GesValue.GesHandle(Plain(random.Next(5)))), new("n", GesValue.GesInteger(random.Next(9)))]);
            var back = Math.Max(1, round - random.Next(4));
            var document = documents[random.Next(documents.Count)];
            foreach (var side in new[] { keeping, plain })
            {
                var host = side.Host;
                host.StoreDocumentLimits = limits;
                host.Storage.SearchedRows = rows;
                side.Prints = prints;
                side.Failure = failure;
                switch (kind)
                {
                    case 0:
                        Assert.IsTrue(host.Receive(message));
                        break;
                    case 1:
                        side.Note(() => side.Blocks.Call(message.Arguments[0], message.Arguments[1], message.Arguments[2]).Status.ToString());
                        break;
                    case 2:
                        host.CompensateChangeRequest(new GesCompensationRequest(1, back, "Flow"), side);
                        break;
                    case 3 when random.Peek(3) == 0:
                        host.StoreDocumentLimits = GesDocumentLimits.Stores;
                        side.Limits = limits;
                        side.Note(() => host.LoadStores(document).Reason.ToString());
                        side.Limits = null;
                        break;
                    case 4 when random.Peek(6) == 0:
                        host.Reset(keepStorage: random.Peek(5) != 0);
                        Assert.AreEqual(GesStartState.Ready, host.Start().State);
                        break;
                    default:
                        host.SubmitChangeRequest(new GesChangeRequest(1, round + 1, operations), side);
                        break;
                }

                side.Note(() => host.RunToCompletion().State.ToString());
                host.StoreDocumentLimits = limits;
                foreach (var (types, format, _) in prints) side.Print(types, format, limits);
                side.Print(null, Formats[0], GesDocumentLimits.Stores);
                side.Print(["Page", "Flow"], Formats[4], limits);
                side.Failure = 0;
            }

            Assert.AreEqual(string.Join("\n---\n", plain.Heard), string.Join("\n---\n", keeping.Heard), $"round {round} {kind}");
            refused += plain.Heard.Count(line => line.StartsWith("DocumentLimit", StringComparison.Ordinal));
            compensated += kind == 2 && plain.Heard.Contains("None") ? 1 : 0;
            if (Formats.Any(format => keeping.Host.Storage.Store("Flow")!.KeepsTexts(format, 0, true) || keeping.Host.Storage.Store("Flow")!.KeepsTexts(format, 1, true))) reusedBytes += Kept(keeping.Host, "Flow").Length;
            else reused += Kept(keeping.Host, "Flow").Length;
            Assert.IsNull(Texts(plain.Host, "Flow"));
            if (random.Next(20) == 0 && plain.Print(["Flow", "Page", "Plain"], Formats[random.Next(Formats.Length)], GesDocumentLimits.Stores) is { } printed && printed.StartsWith(":Store", StringComparison.Ordinal)) documents.Add(printed);
            _ = random.Next(2);
            keeping.Heard.Clear();
            plain.Heard.Clear();
        }

        Assert.IsGreaterThan(20, tight);
        Assert.IsGreaterThan(5, refused);
        Assert.IsGreaterThan(3, compensated);
        Assert.IsGreaterThan(300, reused);
        Assert.IsGreaterThan(300, reusedBytes);
    }

    private static GesChangeOperation Operation(Generator random)
    {
        var (flow, plain) = (Flow(random.Next(6)), Plain(random.Next(5)));
        var page = Page(random.Next(6), random.Next(4));
        GesChangeOperation Set(string path, GesValue value) => new(GesChangeVerb.Set, "Flow", flow, path, value);
        return random.Next(14) switch
        {
            0 or 1 => new(GesChangeVerb.Set, "Flow", flow, null, GesValue.GesRecord("Flow", ("name", Text(random)), ("points", GesValue.GesInteger(random.Next(3))))),
            2 => new(GesChangeVerb.Remove, "Flow", flow, null, default),
            3 => Set("ratio", GesValue.GesFloat(random.Next(5) switch { 0 => -0.0, 1 => 0.0, 2 => 1.5, 3 => 1.0, _ => 1e300 })),
            4 => Set("mass", GesValue.GesFloat(random.Next(3) * 500, GesQuantityUnit.UnitKilogram)),
            5 => Set("body", Node(random, 4)),
            6 => Set("free", GesValue.GesList([Text(random), GesValue.GesMap([("a [", GesValue.GesInteger(random.Next(3)))]), Nested(random.Next(40))])),
            7 => Set("name", Text(random)),
            8 => new(GesChangeVerb.Add, "Flow", flow, "points", GesValue.GesInteger(random.Next(3))),
            9 => new(GesChangeVerb.Set, "Page", page, null, Label("l" + random.Next(2))),
            10 => new(GesChangeVerb.Remove, "Page", page, null, default),
            11 => random.Next(6) == 0 ? new(GesChangeVerb.RemoveAll, "Flow", null, null, default) : new(GesChangeVerb.Remove, "Plain", plain, null, default),
            _ => new(GesChangeVerb.Set, "Plain", plain, null, Label("x" + random.Next(3))),
        };
    }

    // Texts of every length around the ends of a line, with what the bounds count and characters of two UTF-16 units.
    private static GesValue Text(Generator random)
    {
        var text = "";
        for (var length = random.Next(4) == 0 ? random.Next(60) : random.Next(6); length > 0; length--)
            text += random.Next(9) switch { 0 => "\n", 1 => ",", 2 => "[", 3 => "\U0001F600", 4 => "é", 5 => "\"", _ => "a" };
        return GesValue.GesText(text);
    }

    private static GesValue Node(Generator random, int depth)
    {
        if (random.Next(2) == 0 || depth == 0) return GesValue.GesRecord("Node", ("kind", GesValue.GesTag("text")), ("text", GesValue.GesText("t" + random.Next(3))));
        var children = Enumerable.Range(0, random.Next(3)).Select(_ => Node(random, depth - 1)).ToArray();
        return GesValue.GesRecord("Node", ("kind", GesValue.GesTag("row")), ("children", GesValue.GesList(children)));
    }

    // Records in each other, whose depth decides from 31 on whether a document may hold them.
    private static GesValue Nested(int depth)
    {
        var value = GesValue.GesInteger(1);
        while (depth-- > 0) value = GesValue.GesRecord("R", ("a", value));
        return value;
    }

    // The bytes are the UTF-8 form of the text, whatever is printed and whichever call came before.
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void TheBytesAreThoseOfTheText(bool keepsTexts)
    {
        var side = new Side(keepsTexts);
        var compared = 0;
        side.OnWrite = commit =>
        {
            foreach (var format in Formats)
                foreach (var types in new string[]?[] { null, ["Flow"], ["Plain", "Page"], ["Page"], ["Page", "Flow", "Plain"], [] })
                {
                    var expected = Strict.GetBytes(commit.PrintStores(types, format));
                    var printed = commit.PrintStoresUtf8(types, format);
                    CollectionAssert.AreEqual(expected, printed);
                    Assert.IsTrue(types is { Length: 0 } ? printed.Length == 0 : printed[0] == (byte)':');
                    // The bytes belong to the caller: what it does to them changes no later print.
                    Array.Fill(printed, (byte)'x');
                    CollectionAssert.AreEqual(expected, commit.PrintStoresUtf8(types, format));
                    compared++;
                }
        };
        void Submit(params GesChangeOperation[] operations)
        {
            side.Host.SubmitChangeRequest(new GesChangeRequest(1, ++_transaction, operations), side);
            side.Host.RunToCompletion();
            Assert.AreEqual("None", side.Heard[^1]);
        }

        GesChangeOperation Set(long id, string path, params string[] texts)
            => new(GesChangeVerb.Set, "Flow", Flow(id), path, path == "free" ? GesValue.GesList(texts.Select(GesValue.GesText).ToArray()) : GesValue.GesText(texts[0]));

        // One, two, three and four bytes, a combining mark and the replacement character.
        Submit(Set(1, "name", "a\u007Fé\u07FF中\uFFFD\uFFFF\U00010000\U0001F600\U0010FFFFe\u0301\n\"["));
        Submit([.. Enumerable.Range(3, 300).Select(id => Set(id, "name", new string('é', id % 100)))]);
        Submit(new GesChangeOperation(GesChangeVerb.Set, "Page", Page(1, 1), null, Label("é")), new GesChangeOperation(GesChangeVerb.Set, "Plain", Plain(1), null, Label("\U0001F600")));
        // Pairs on both sides of any part of 8,000 or 16,384 units.
        Submit(Set(2, "free", string.Concat(Enumerable.Repeat("\U0001F600", 20_000)), "a" + string.Concat(Enumerable.Repeat("\U0001F600", 9_000)), new string('中', 9_000)));
        Assert.AreEqual(4 * 36, compared);

        // No value holds half a pair, so none reaches a print.
        Assert.Throws<ArgumentException>(() => GesValue.GesText("a\uD83D"));
        Assert.Throws<ArgumentException>(() => GesValue.GesText("\uDE00a"));
    }

    // The texts are kept in the form the last print gave.
    [TestMethod]
    public void TheKeptFormFollowsTheCall()
    {
        var side = new Side(true);
        var flows = side.Host.Storage.Store("Flow")!;
        foreach (var utf8 in new[] { true, false, true })
        {
            side.Prints = [(["Flow"], Formats[0], utf8)];
            for (var id = 1; id <= 3; id++)
            {
                side.Host.SubmitChangeRequest(new GesChangeRequest(1, ++_transaction, [new(GesChangeVerb.Add, "Flow", Flow(id), "points", GesValue.GesInteger(1))]), side);
                side.Host.RunToCompletion();
            }

            Assert.IsTrue(flows.KeepsTexts(Formats[0], 0, utf8));
            Assert.IsFalse(flows.KeepsTexts(Formats[0], 0, !utf8));
            Assert.AreEqual("1,2,3", Kept(side.Host, "Flow"));
            Assert.AreEqual(side.Heard[^2], side.Host.PrintStores(["Flow"]));
            Assert.IsTrue(flows.KeepsTexts(Formats[0], 0, utf8), "The host's print keeps nothing.");
            side.Compare();
        }
    }

    // The limits count characters and items, so a document of more bytes than either still prints; one below what it has it is refused.
    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public void TheLimitsCountCharactersAndNotBytes(bool utf8, bool keepsTexts)
    {
        var side = new Side(keepsTexts) { Prints = [(["Flow"], Formats[0], utf8)] };
        var host = side.Host;
        void Submit(params GesChangeOperation[] operations)
        {
            host.SubmitChangeRequest(new GesChangeRequest(1, ++_transaction, operations), side);
            host.RunToCompletion();
        }

        GesChangeOperation Points(long points) => new(GesChangeVerb.Set, "Flow", Flow(1), "points", GesValue.GesInteger(points));
        Submit(Points(1), new(GesChangeVerb.Set, "Flow", Flow(2), "name", GesValue.GesText("é中\U0001F600,\U0001F600[é")));
        var text = host.PrintStores(["Flow"]);
        var usage = GesDocumentLimits.Stores.Measure(text);
        Assert.IsGreaterThan(usage.InputScalars, Strict.GetByteCount(text));
        var points = 1;
        foreach (var items in new[] { false, true })
            foreach (var below in new[] { 0, 1, 0 })
            {
                host.StoreDocumentLimits = items ? new() { MaxInputScalars = 0, MaxItems = usage.Items - below } : new() { MaxInputScalars = usage.InputScalars - below, MaxItems = 0 };
                var before = host.StoredState(Flow(1))!.Value.State;
                Submit(Points(++points));
                Assert.AreEqual(below == 0 ? "None" : "DocumentLimit", side.Heard[^1]);
                Assert.AreEqual(below == 0 ? points : before["points"].AsInteger(), host.StoredState(Flow(1))!.Value.State["points"].AsInteger());
                if (below == 0) Assert.AreEqual(text.Replace("points: 1", "points: " + points, StringComparison.Ordinal), side.Heard[^2]);
            }
    }

    // What lets go of a text and what does not, one path after the other.
    [TestMethod]
    public void AnEntryKeepsItsTextUntilItChanges()
    {
        var side = new Side(true) { Prints = [(null, Formats[0], false)] };
        var host = side.Host;
        void Submit(params GesChangeOperation[] operations)
        {
            host.SubmitChangeRequest(new GesChangeRequest(1, ++_transaction, operations), side);
            host.RunToCompletion();
        }

        GesChangeOperation Points(long id, long points) => new(GesChangeVerb.Set, "Flow", Flow(id), "points", GesValue.GesInteger(points));
        GesChangeOperation Create(long id) => new(GesChangeVerb.Set, "Flow", Flow(id), null, GesValue.GesRecord("Flow", ("points", GesValue.GesInteger(id))));
        GesChangeOperation Remove(string type, GesHandle entry) => new(GesChangeVerb.Remove, type, entry, null, default);

        // Only the print of a commit keeps texts, of the host's own storage and all of it.
        side.Prints = [];
        Submit([.. Enumerable.Range(1, 4).Select(id => Create(id)), new(GesChangeVerb.Set, "Page", Page(2, 1), null, Label("two"))]);
        _ = host.PrintStores();
        Assert.IsNull(Texts(host, "Flow"));
        side.Prints = [(null, Formats[0], false)];
        Submit(Points(1, 10));
        Assert.AreEqual("1,2,3,4", Kept(host, "Flow"));
        Assert.AreEqual("2", Kept(host, "Page"));
        Assert.IsNull(Texts(host, "Tally"));
        Assert.IsNull(Texts(host, "Conflict"));

        // Without a print a change lets go of its own text only; the host's print fills no gap.
        side.Prints = [];
        Submit(Points(2, 20));
        _ = host.PrintStores();
        Assert.AreEqual("1,3,4", Kept(host, "Flow"));
        // The same values again are no change.
        Submit(Points(3, 3), Points(4, 4));
        Assert.AreEqual("1,3,4", Kept(host, "Flow"));

        // A new entry takes a slot between the others, a removed one frees its own, and its part goes with it.
        Submit(Remove("Flow", Flow(2)));
        Submit(Create(2));
        Assert.AreEqual("1,3,4", Kept(host, "Flow"));
        Assert.AreEqual("", Kept(host, "Page"));

        // A refused transaction leaves the texts as they were, also when its writer printed before it failed.
        side.Prints = [(null, Formats[0], false)];
        side.Failure = 1;
        Submit(Points(1, 11), Create(5), Remove("Flow", Flow(3)));
        Assert.AreEqual("1,2,3,4", Kept(host, "Flow"), "The print also writes the entries the transaction does not touch.");
        side.Failure = 2;
        Assert.Throws<GesFatalRuntimeException>(() => Submit(Points(1, 12)));
        Assert.AreEqual("1,2,3,4", Kept(host, "Flow"));
        side.Failure = 0;
        side.Compare();

        // Many rows at once move the entries in one pass.
        host.Storage.SearchedRows = 0;
        side.Prints = [];
        Submit(Remove("Flow", Flow(1)), Create(0), Create(6), Remove("Flow", Flow(3)));
        Assert.AreEqual("2,4", Kept(host, "Flow"));
        side.Prints = [(null, Formats[0], false)];
        Submit(Points(2, 21), Remove("Flow", Flow(0)), Create(9));
        Assert.AreEqual("2,4,6,9", Kept(host, "Flow"));
        side.Compare();

        // Another format or level starts again, within one commit too; the last one stays.
        side.Prints = [(null, Formats[1], false), (["Flow"], Formats[1], false)];
        Submit(Points(2, 22));
        Assert.IsTrue(Texts(host, "Flow")!.KeepsTexts(Formats[1], 0, false));
        Assert.IsFalse(Texts(host, "Flow")!.KeepsTexts(Formats[1], 1, false));
        Assert.IsTrue(Texts(host, "Page")!.KeepsTexts(new GesDocumentFormat { LineWidth = 30 }, 1, false));
        Assert.AreEqual("2,4,6,9", Kept(host, "Flow"));
        side.Compare();

        // A load replaces entries, a reset keeps or empties the storage.
        side.Prints = [];
        Assert.IsTrue(host.LoadStores(":Store(@Flow)\n1: [:]\n2: [points: 5]\n").IsCommitted);
        Assert.AreEqual("", Kept(host, "Flow"));
        side.Prints = [(["Flow"], Formats[0], false)];
        Submit(Points(1, 1));
        host.Reset(keepStorage: true);
        Assert.AreEqual("1,2", Kept(host, "Flow"));
        host.Reset();
        Assert.IsNull(Texts(host, "Flow"));
        side.Compare();
    }

    // A change of a row after its text was printed lets go of it, and a store tells equal values from the very ones.
    [TestMethod]
    public void ALaterVerbAndAnEqualValueLetGoOfTheText()
    {
        var side = new Side(true);
        var storage = side.Host.Storage;
        var flows = storage.Store("Flow")!;
        storage.Begin();
        var row = storage.Upsert(flows, Flow(1));
        flows.KeepTexts(Formats[0], 0, false);
        Action[] verbs = [() => storage.Field(row, 0) = default, () => storage.Fields(row).Clear(), () => storage.Remove(flows, Flow(1)), () => storage.Upsert(flows, Flow(1)), () => storage.RemoveAll(flows, null)];
        foreach (var verb in verbs)
        {
            storage.RowText(row) = new GesEntryText("old", false, 0);
            verb();
            Assert.IsFalse(storage.RowText(row).IsKept);
        }

        storage.Discard();
        var slot = flows.Insert(~flows.Find(Flow(1)), Flow(1));
        var fields = flows.Defaults.ToArray();
        var name = flows.FieldIndex("name");
        var (first, second) = (GesValue.GesText("ab"), GesValue.GesText(new string("ab")));
        fields[name] = first;
        flows.Write(slot, fields, 0, true);
        foreach (var (value, stays) in new[] { (first, true), (second, false), (second, true) })
        {
            // The caller says that nothing changed, as it does for equal values, which nothing promises to print alike.
            flows.Text(slot) = new GesEntryText("old", false, 0);
            Assert.IsTrue(value.EqualsValue(in fields[name]));
            fields[name] = value;
            flows.Write(slot, fields, 0, false);
            Assert.AreEqual(stays, flows.Text(slot).IsKept);
        }

        // A changed entry never keeps it, whatever its values are.
        flows.Text(slot) = new GesEntryText("old", false, 0);
        flows.Write(slot, fields, 0, true);
        Assert.IsFalse(flows.Text(slot).IsKept);
    }

    // The fields of an external value in free data may change without a transaction, but a document never shows them.
    [TestMethod]
    public void AnExternalValueKeepsItsText()
    {
        var side = new Side(true) { Prints = [(["Flow"], Formats[0], false)] };
        var probe = new Probe();
        GesChangeOperation Free(long id, GesValue value) => new(GesChangeVerb.Set, "Flow", Flow(id), "free", GesValue.GesList([value]));
        side.Host.SubmitChangeRequest(new GesChangeRequest(1, 1, [
            Free(1, GesValue.GesExternal(probe)), Free(2, GesValue.GesInteger(1)), Free(3, GesValue.GesMessage(GameEventScriptMessage.Create("M", [new("a", GesValue.GesExternal(probe))]))),
        ]), side);
        side.Host.RunToCompletion();
        Assert.AreEqual("None", side.Heard[^1]);
        var before = side.Host.PrintStores(["Flow"]);
        Assert.AreEqual(before, side.Heard[^2]);
        probe.Value = 7;
        Assert.AreEqual(before, side.Host.PrintStores(["Flow"]));
        side.Host.Storage.Store("Flow")!.KeepTexts(Formats[0], 0, false);
        Assert.AreEqual(before, side.Host.PrintStores(["Flow"]));
    }

    // A commit whose writer prints nothing allocates nothing for the texts, whether the stores hold any or not.
    [TestMethod]
    [DoNotParallelize]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    [DataRow(false)]
    [DataRow(true)]
    public void ACommitThatPrintsNothingAllocatesNothing(bool printed)
    {
        var side = new Side(true, new GesRuntimeLimits { MaxExecutionSteps = 0, MaxLoopIterations = 0 }) { Records = false };
        var host = side.Host;
        if (printed) side.Prints = [(null, Formats[0], false)];
        host.SubmitChangeRequest(new GesChangeRequest(1, 1, [new(GesChangeVerb.Set, "Flow", Flow(1), null, GesValue.GesRecord("Flow", ("points", GesValue.GesInteger(1))))]), side);
        host.RunToCompletion();
        side.Prints = [];
        Assert.AreEqual(printed ? "1" : null, Texts(host, "Flow") is null ? null : Kept(host, "Flow"));
        long Measure(int count)
        {
            var message = GameEventScriptMessage.Create("Many", [new("flow", GesValue.GesHandle(Flow(1))), new("count", GesValue.GesInteger(count))]);
            void Run()
            {
                host.Receive(message);
                if (host.RunToCompletion().State != GesExecutionState.Completed) throw new InvalidOperationException("The commits did not complete.");
            }

            for (var index = 0; index < 5; index++) Run();
            return AllocationMeasurement.MeasureBytes(Run);
        }

        Assert.AreEqual(Measure(4), Measure(400));
    }

#if DEBUG
    // Debug builds print each kept text again: a text left from before a change is found in every print that takes it, and one with a
    // wrong count as well.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AnOldTextIsFound(bool utf8)
    {
        var side = new Side(true) { Prints = [(["Flow"], Formats[0], utf8)] };
        var host = side.Host;
        void Points(long id, long points)
        {
            host.SubmitChangeRequest(new GesChangeRequest(1, ++_transaction, [new(GesChangeVerb.Set, "Flow", Flow(id), "points", GesValue.GesInteger(points))]), side);
            host.RunToCompletion();
        }

        var found = new List<GesHandle>();
        host.Storage.StaleText = found.Add;
        Points(1, 1);
        Points(2, 2);
        var flows = host.Storage.Store("Flow")!;
        var old = flows.Text(0);
        Points(1, 5);
        Points(2, 4);
        Assert.IsEmpty(found);

        // Each print of a commit takes the text of the other entry.
        var current = flows.Text(0);
        flows.Text(0) = old;
        Points(2, 3);
        CollectionAssert.AreEqual(new[] { Flow(1) }, found);
        // The same text with counts of other values.
        flows.Text(0) = utf8 ? new GesEntryText(current.Utf8, Encoding.UTF8.GetString(current.Utf8), true, 0) : new GesEntryText(current.Text, true, 0);
        Points(2, 2);
        Assert.HasCount(2, found);
        flows.Text(0) = current;
        Points(2, 1);
        Assert.HasCount(2, found);

        // The host's print takes texts only as Strings.
        flows.Text(0) = old;
        _ = side.Host.PrintStores(["Flow"]);
        Assert.HasCount(utf8 ? 2 : 3, found);
    }
#endif

    private static readonly UTF8Encoding Strict = new(false, true);

    private long _transaction;

    private static GesInternalStore? Texts(GameEventScriptHost host, string type)
    {
        var store = host.Storage.Store(type)!;
        return Formats.Any(format => store.KeepsTexts(format, 0, false) || store.KeepsTexts(format, 1, false) || store.KeepsTexts(format, 0, true) || store.KeepsTexts(format, 1, true)) ? store : null;
    }

    // The ids of the entries with a kept text.
    private static string Kept(GameEventScriptHost host, string type)
        => Texts(host, type) is { } store ? string.Join(",", Enumerable.Range(0, store.Count).Where(slot => store.Text(slot).IsKept).Select(slot => store.Key(slot).Id.ToString())) : "";

    private static GesHandle Flow(long id) => GesHandle.Create("Flow", GesValue.GesInteger(id));

    private static GesHandle Page(long root, long part) => GesHandle.CreateAttached("Page", Flow(root), GesValue.GesInteger(part));

    private static GesHandle Plain(int id) => GesHandle.Create("Plain", GesValue.GesText("p" + id));

    private static GesValue Label(string label) => GesValue.GesRecord("Page", ("label", GesValue.GesText(label)));

    // A host with its writer, which notes everything it answers and prints.
    private sealed class Side : IGesCommitWriter, IGesChangeAnswerSink, IGesCompensationSink
    {
        internal Side(bool keepsTexts, GesRuntimeLimits? limits = null)
        {
            _keepsTexts = keepsTexts;
            var builder = GameEventScriptHost.CreateBuilder().WithHandleStorage(FlowType).WithHandleStorage(PageType).WithHandleStorage(PlainType).WithCompensationWindow(1_000_000_000);
            if (limits is not null) builder.WithRuntimeLimits(limits);
            Host = (keepsTexts ? builder.WithCommitWriter(this) : builder.WithCommitWriter(this, keepsTexts: false)).Build();
            Blocks = Host.Load(new GesProgramBuilder().WithHandleTypes([FlowType, PageType, PlainType], GesHandleAccess.Writable).AddScript(Script).Compile()).PrepareFunction("blocks", ["_", "plain", "n"]);
            Assert.AreEqual(GesStartState.Ready, Host.Start().State);
        }

        internal GameEventScriptHost Host { get; }

        internal GesPreparedFunction Blocks { get; }

        internal List<string> Heard { get; } = [];

        internal List<(string[]? Types, GesDocumentFormat Format, bool Utf8)> Prints { get; set; } = [];

        // Whether the writer fails after its prints: 1 ordinarily, 2 fatally.
        internal int Failure { get; set; }

        // The limits of the prints of a load, which reads its document with others.
        internal GesDocumentLimits? Limits { get; set; }

        internal bool Records { get; init; } = true;

        internal Action<GesStorageCommit>? OnWrite { get; set; }

        private readonly bool _keepsTexts;

        public void Write(GesStorageCommit commit)
        {
            if (Limits is not null) Host.StoreDocumentLimits = Limits;
            for (var index = 0; index < Prints.Count; index++)
            {
                try
                {
                    Heard.Add(Print(commit, Prints[index].Types, Prints[index].Format, Prints[index].Utf8));
                }
                catch (GesDocumentException exception) when (index + 1 < Prints.Count)
                {
                    Heard.Add(Text(exception));
                }
            }

            OnWrite?.Invoke(commit);
            if (Failure == 1) throw new InvalidOperationException("The disk is full.");
            if (Failure == 2) throw new GesExtensionFaultException("disk.unknown", "The files are in an unknown state.");
        }

        // The side that keeps nothing prints in both forms, which give the same document or the same error.
        private string Print(GesStorageCommit commit, string[]? types, GesDocumentFormat format, bool utf8)
        {
            if (!_keepsTexts)
            {
                var (text, bytes) = (Answer(() => commit.PrintStores(types, format)), Answer(() => Strict.GetString(commit.PrintStoresUtf8(types, format))));
                Assert.AreEqual(text, bytes);
            }

            return utf8 ? Strict.GetString(commit.PrintStoresUtf8(types, format)) : commit.PrintStores(types, format);
        }

        private static string Answer(Func<string> print)
        {
            try
            {
                return print();
            }
            catch (GesDocumentException exception)
            {
                return Text(exception);
            }
        }

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer)
        {
            if (Records) Heard.Add(answer.Reason.ToString());
        }

        public void CompensationAnswered(GesCompensationRequest request, GesTransactionReason reason) => Heard.Add(reason.ToString());

        internal string Print(string[]? types, GesDocumentFormat format, GesDocumentLimits limits)
        {
            Host.StoreDocumentLimits = limits;
            return Note(() => Host.PrintStores(types, format));
        }

        internal string Note(Func<string> action)
        {
            string text;
            try
            {
                text = action();
            }
            catch (GesDocumentException exception)
            {
                text = Text(exception);
            }
            catch (GesFatalRuntimeException exception)
            {
                text = exception.Diagnostic.Code;
            }

            Heard.Add(text);
            return text;
        }

        private static string Text(GesDocumentException exception) => $"{exception.Code} {exception.Line} {exception.Column} {exception.LimitName} {exception.Limit}";

        // The host prints what one that loads its document prints.
        internal void Compare()
        {
            foreach (var format in Formats)
            {
                var other = new Side(false);
                Assert.IsTrue(other.Host.LoadStores(Host.PrintStores(["Flow", "Page", "Plain"])).IsCommitted);
                foreach (var types in new string[][] { ["Flow", "Page", "Plain"], ["Flow"], ["Page"] }) Assert.AreEqual(other.Host.PrintStores(types, format), Host.PrintStores(types, format));
            }
        }
    }

    private sealed class Probe : IGesExternalValue
    {
        internal long Value { get; set; } = 1;

        public GesExternalTypeDefinition Definition { get; } = new("Probe", [new GesExternalTypeFieldDefinition("value", GesBytecodeTypeKind.Float)], []);

        public GesValue? GetField(string fieldName) => GesValue.GesInteger(Value);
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

        // A choice both hosts of a round share.
        internal int Peek(int bound) => (int)(_state / 7 % (uint)bound);
    }
}
