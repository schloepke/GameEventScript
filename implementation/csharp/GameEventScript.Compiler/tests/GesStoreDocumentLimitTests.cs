// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Compiler;

// The limits of store documents (specs/HostRuntime.md#store-document-limits): a print decides by cheap upper bounds whether a load of
// the same host takes its text, so random stores are printed with limits exactly at, one below and one above what the reader
// counts, in every layout. Mirrors the Swift tests (StoreDocumentLimitTests).
[TestClass]
public sealed class GesStoreDocumentLimitTests
{
    // The free data of a Bag holds values of every kind; a View gives blocks, geometry and names.
    private const string Schemas = """
        schema :Node as {
          kind: :Tag(#row, #text, #gap) block word
          text: :Text max 64 optional block value
          width: :Number optional
          mark: :Tag max 16 optional
          note: :Text max 64 optional
          children: :List(:Node) max 8 depth 20 optional block body
        }
        schema :View as { title: :Text max 64 default '', area: :Box optional, line: :Poly max 8 optional, disc: :Disc optional, body: :Node }
        schema :Bag as { value: :List default [], more: :Map default [:], name: :Text default '' }
        handle @Bag of :Bag with id :Number integer between 0 and 99
        handle @View of :View with id :Text max 32
        handle @Hashed of :View with id :Text max 32 versioned by hash(#ges)
        handle @Pin of :Pin with id :Number integer between 0 and 99
        schema :Pin as { view: @Hashed~ }
        """;

    private static readonly GesSchemaSet Types = GesSchemaSet.Parse(Schemas);
    private static readonly GesHandleType View = Types.HandleType("View");
    private static readonly GesHandleType Bag = Types.HandleType("Bag");

    [TestMethod]
    [DataRow(0x5EEDu)]
    [DataRow(0xC0DEu)]
    [DataRow(0x7A11u)]
    public void APrintIsRefusedExactlyWhenTheReaderRefusesIt(uint seed)
    {
        var random = new Generator(seed);
        var (tight, deep, tooDeep) = (0, 0, 0);
        for (var round = 0; round < 150; round++)
        {
            var writer = new Writer();
            var host = Host(builder => builder.WithCommitWriter(writer));
            var other = Host(builder => builder);
            Fill(random, host);
            for (var layout = 0; layout < 5; layout++)
            {
                var format = new GesDocumentFormat { Blocks = layout % 2 == 1, LineWidth = new[] { 1, 40, 100, 100, 1000 }[layout], Indentation = random.Next(5) };
                string[]? types = random.Next(3) switch { 0 => ["Bag"], 1 => ["View"], _ => null };
                host.StoreDocumentLimits = new GesDocumentLimits { MaxInputScalars = 0, MaxItems = -1 };
                string text;
                try
                {
                    text = host.PrintStores(types, format);
                }
                catch (GesDocumentException exception)
                {
                    Assert.AreEqual("MaxLiteralDepth", exception.LimitName);
                    Assert.AreEqual(64, exception.Limit);
                    tooDeep++;
                    continue;
                }

                if (types?[0] != "View" && host.StoredEntries(Bag).Any(entry => entry.State["value"].NestingDepth > 30)) deep++;
                Assert.IsNull(GesDocumentReader.ReadStore(text, int.MaxValue, int.MaxValue).Diagnostic, text);
                var scalars = text.EnumerateRunes().Count();
                var items = Items(text);
                foreach (var (maxScalars, maxItems) in new[] { (scalars, items), (scalars + 1, items + 1), (scalars - 1, items), (scalars, items - 1), (0, items), (scalars, 0), (scalars + 1, items - 1), (0, items - 1) })
                {
                    var limits = new GesDocumentLimits { MaxInputScalars = maxScalars, MaxItems = maxItems };
                    host.StoreDocumentLimits = limits;
                    other.StoreDocumentLimits = limits;
                    var expected = maxScalars == scalars - 1 ? "MaxLiteralInputScalars" : maxItems == items - 1 && maxItems > 0 ? "MaxLiteralItems" : null;
                    var usage = limits.Measure(text);
                    Assert.AreEqual((scalars, items, expected is null), (usage.InputScalars, usage.Items, usage.Percent <= 100), text);
                    Assert.AreSame(limits, usage.Limits);
                    if (expected is null)
                    {
                        Assert.AreEqual(text, host.PrintStores(types, format));
                        Assert.IsTrue(other.LoadStores(text).IsCommitted, text);
                        Assert.AreEqual(text, other.PrintStores(types, format));
                        tight++;
                        continue;
                    }

                    var refused = Assert.ThrowsExactly<GesDocumentException>(() => host.PrintStores(types, format), $"{expected} {items} {scalars}\n{text}");
                    var unread = Assert.ThrowsExactly<GesStoreException>(() => other.LoadStores(text)).Diagnostics[0];
                    Assert.AreEqual(expected, refused.LimitName);
                    Assert.AreEqual(expected == "MaxLiteralItems" ? maxItems : maxScalars, refused.Limit);
                    Assert.AreEqual("document.limitExceeded", refused.Code);
                    Assert.AreEqual((refused.Code, refused.Line, refused.Column), (unread.Code, unread.Location.Line, unread.Location.Column));
                }

                // The writer prints the state after the commit with the same check, by the limits of the moment.
                host.StoreDocumentLimits = GesDocumentLimits.Stores;
                var held = host.StoredState(GesHandle.Create("Bag", GesValue.GesInteger(0)))!.Value.State;
                Assert.AreEqual("None", Put(host, 0, held["value"], held["more"], "other"));
                var at = new GesDocumentLimits { MaxInputScalars = scalars, MaxItems = items };
                host.StoreDocumentLimits = new GesDocumentLimits { MaxInputScalars = 1 };
                writer.Print = commit =>
                {
                    Assert.ThrowsExactly<GesDocumentException>(() => commit.PrintStores(types, format));
                    host.StoreDocumentLimits = at;
                    Assert.AreEqual(text, commit.PrintStores(types, format));
                    var usage = commit.Host.StoreDocumentLimits.Measure(text);
                    Assert.AreEqual((scalars, items, 100), (usage.InputScalars, usage.Items, usage.Percent));
                };
                Assert.AreEqual("None", Put(host, 0, held["value"], held["more"], held["name"].AsText()));
                Assert.AreSame(at, host.StoreDocumentLimits);
                writer.Print = null;
            }
        }

        Assert.IsGreaterThan(1000, tight);
        Assert.IsGreaterThan(5, deep);
        Assert.IsGreaterThan(5, tooDeep);
    }

    // The share of the closer limit, rounded up, so that 100 is the last value a read takes, also where 32 bits do not hold it.
    [TestMethod]
    public void TheUsageIsThatOfTheCloserLimit()
    {
        const string text = ":Store(@Bag)\n1: [name: 'twos']\n";
        foreach (var (scalars, items, percent) in new[]
                 {
                     (31, 0, 100), (0, 2, 100), (62, 4, 50), (30, 2, 104), (31, 1, 200), (1000, 1000, 4), (0, 0, 0), (-1, -5, 0), (int.MaxValue, int.MaxValue, 1), (0, 3, 67), (1, 1, 3100),
                 })
        {
            var usage = new GesDocumentLimits { MaxInputScalars = scalars, MaxItems = items }.Measure(text);
            Assert.AreEqual((31, 2, percent), (usage.InputScalars, usage.Items, usage.Percent), $"{scalars} {items}");
        }

        foreach (var limits in new[] { GesDocumentLimits.Default, GesDocumentLimits.Stores, new GesDocumentLimits { MaxInputScalars = 1, MaxItems = 0 } })
            Assert.AreEqual((0, 0, 0), (limits.Measure("").InputScalars, limits.Measure("").Items, limits.Measure("").Percent));

        var host = Host(builder => builder);
        Assert.AreEqual(0, host.StoreDocumentLimits.Measure(host.PrintStores([])).Percent);
        var (blank, one) = (new string(' ', 30_000_000), new GesDocumentLimits { MaxInputScalars = 1, MaxItems = 1 });
        Assert.AreEqual((30_000_000, int.MaxValue), (one.Measure(blank).InputScalars, one.Measure(blank).Percent));
    }

    // Any document can be measured, one over its limits as well; a text no reader takes has no count and says why.
    [TestMethod]
    public void EveryDocumentIsMeasuredAndNoOtherText()
    {
        var limits = new GesDocumentLimits { MaxInputScalars = 1, MaxItems = 1 };
        foreach (var (text, items) in new[]
                 {
                     (":Store(@View)\nimport 'b.gesd'\nb: import 'c.gesd'\nmodule m {\n  c: [title: 'x']\n}\n", 5),
                     (":Schema(:View)\nbody: row { text \"a\", @b~, SetLevel(level, _) }\n", 8), ("a: 1, b: 2 // , [\n", 2), ("// nothing\n", 0),
                 })
            Assert.AreEqual((text.Length, items), (limits.Measure(text).InputScalars, limits.Measure(text).Items), text);

        Assert.ThrowsExactly<ArgumentNullException>(() => limits.Measure(null!));
        foreach (var (text, code, line, column) in new[] { ("a: 1\nb: [", "document.unclosedBracket", 2, 4), (":Store(Bag)", "document.invalidSchemaHeader", 1, 8), ("a", "document.missingColon", 1, 2) })
        {
            var error = Assert.ThrowsExactly<GesDocumentException>(() => limits.Measure(text));
            Assert.AreEqual((code, line, column), (error.Code, error.Line, error.Column));
        }

        var deep = Assert.ThrowsExactly<GesDocumentException>(() => limits.Measure("a: " + new string('[', 65) + new string(']', 65)));
        Assert.AreEqual(("document.limitExceeded", "MaxLiteralDepth", 64), (deep.Code, deep.LimitName, deep.Limit));
    }

    // Texts that hold the most items for what separates them, one for each thing the bound counts: a bound that counts it less lets
    // such a text through one item over the limit.
    [TestMethod]
    [DataRow("text \"a\"", 100)]
    [DataRow("text \"a\" {}", 100)]
    [DataRow(":Vector(x: 1, y: 2, z: 0)", 10_000)]
    [DataRow("[1]", 10_000)]
    [DataRow("7", 10_000)]
    [DataRow("7", 1)]
    public void TheDensestTextsStayWithinTheBound(string item, int width)
    {
        var host = Host(builder => builder);
        var blocks = item.StartsWith("text", StringComparison.Ordinal);
        if (blocks)
        {
            var leaf = item.EndsWith('}') ? "[kind: #text, text: 'a', children: []]" : "[kind: #text, text: 'a']";
            var row = "[kind: #row, children: [" + string.Join(", ", Enumerable.Repeat(leaf, 8)) + "]]";
            Assert.IsTrue(host.LoadStores(":Store(@View)\na: [body: [kind: #row, children: [" + string.Join(", ", Enumerable.Repeat(row, 8)) + "]]]\n").IsCommitted);
        }
        else
        {
            Assert.IsTrue(host.LoadStores(":Store(@Bag)\n1: [value: [" + string.Join(", ", Enumerable.Repeat(item, 64)) + "]]\n").IsCommitted);
        }

        string[] types = [blocks ? "View" : "Bag"];
        var format = new GesDocumentFormat { Blocks = blocks, LineWidth = width };
        var text = host.PrintStores(types, format);
        Assert.IsGreaterThanOrEqualTo(64, text.Split(item).Length - 1, text);
        var items = Items(text);
        host.StoreDocumentLimits = new GesDocumentLimits { MaxItems = items };
        Assert.AreEqual(text, host.PrintStores(types, format));
        for (var fewer = 1; fewer < 40; fewer++)
        {
            host.StoreDocumentLimits = new GesDocumentLimits { MaxItems = items - fewer };
            Assert.AreEqual(items - fewer, Assert.ThrowsExactly<GesDocumentException>(() => host.PrintStores(types, format)).Limit);
        }
    }

    // The two nesting bounds at their edges: the values that take the most reader levels for their nesting, Records in the List of a
    // field around every kind of leaf, and the shortest text for its levels, empty Lists on one line with names of one character.
    [TestMethod]
    public void TheNestingBoundsHoldAtTheirEdges()
    {
        GesValue[] leaves =
        [
            GesValue.GesVector(1, 2), GesValue.GesDice([1]), GesValue.GesBytes([1]), GesValue.GesRange(0, 9, 2), GesValue.GesDate(new GesDate(2026, 1, 1)),
            GesValue.GesHandler(GesMessageSignature.Create("Hit", ["a"])), GesValue.GesHandlerSet([GesMessageSignature.Create("Hit", ["a"])]),
        ];
        foreach (var leaf in leaves)
        {
            var value = leaf;
            for (var depth = 1; depth <= 31; depth++)
            {
                value = GesValue.GesRecord("R", ("a", value));
                // The entry's Map, the List and the leaf take one level each and a Record two, so 64 levels hold 30 Records.
                if (depth >= 28) foreach (var width in new[] { 1, 10_000 }) Assert.AreEqual(depth <= 30, Prints(Bag, "value", GesValue.GesList([value]), width), $"{leaf} {depth} {width}");
            }

            // A leaf takes one level: the entry's Map, 62 Lists and the leaf are 64.
            var listed = leaf;
            for (var depth = 1; depth <= 63; depth++)
            {
                listed = GesValue.GesList([listed]);
                if (depth >= 61) Assert.AreEqual(depth <= 62, Prints(Bag, "value", listed, 10_000), $"{leaf} {depth}");
            }
        }

        // The 64 levels are the entry's Map and 63 Lists; one List more takes a line of at least 136 characters.
        var thin = GesSchemaSet.Parse("schema :Thin as { a: :List }\nhandle @Thin of :Thin with id :Number integer between 0 and 9\n").HandleType("Thin");
        var list = GesValue.GesList([]);
        for (var depth = 2; depth <= 64; depth++)
        {
            list = GesValue.GesList([list]);
            if (depth < 62) continue;
            for (var width = 120; width <= 150; width++) Assert.AreEqual(depth <= 63, Prints(thin, "a", list, width), $"{depth} {width}");
        }
    }

    // Whether a host prints an entry with this field, which must then load again.
    private static bool Prints(GesHandleType type, string field, GesValue value, int width)
    {
        GameEventScriptHost Storing()
        {
            var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(type).Build();
            host.Start();
            return host;
        }

        var host = Storing();
        var sink = new Reasons();
        var operation = new GesChangeOperation(GesChangeVerb.Set, type.Name, GesHandle.Create(type.Name, GesValue.GesInteger(1)), null, GesValue.GesRecord(type.Name, (field, value)));
        host.SubmitChangeRequest(new GesChangeRequest(1, 1, [operation]), sink);
        host.RunToCompletion();
        Assert.AreEqual("None", sink.Last);
        string text;
        try
        {
            text = host.PrintStores(null, new GesDocumentFormat { LineWidth = width, Indentation = 0 });
        }
        catch (GesDocumentException exception)
        {
            Assert.AreEqual("MaxLiteralDepth", exception.LimitName);
            return false;
        }

        Assert.IsNull(GesDocumentReader.ReadStore(text, int.MaxValue, int.MaxValue).Diagnostic, text);
        Assert.IsTrue(Storing().LoadStores(text).IsCommitted, text);
        return true;
    }

    // Every nesting around the border at which the reader has to decide, for containers of one and of two reader levels.
    [TestMethod]
    public void EveryNestingThatPrintsLoads()
    {
        var refused = new List<string>();
        for (var kind = 0; kind < 4; kind++)
        {
            var value = GesValue.GesVector(1, 2);
            for (var depth = 1; depth <= 64; depth++)
            {
                value = kind switch
                {
                    0 => GesValue.GesList([value]),
                    1 => GesValue.GesMap([("a", value)]),
                    2 => GesValue.GesRecord("Unknown", ("a", value)),
                    _ => GesValue.GesMessage(GameEventScriptMessage.Create("M", [new("a", value)])),
                };
                foreach (var width in new[] { 1, 100, 127, 200, 10_000 })
                {
                    var host = Host(builder => builder);
                    Assert.AreEqual("None", Put(host, 1, value, GesValue.GesInteger(1)));
                    string text;
                    try
                    {
                        text = host.PrintStores(["Bag"], new GesDocumentFormat { LineWidth = width, Indentation = 0 });
                    }
                    catch (GesDocumentException exception)
                    {
                        Assert.AreEqual("MaxLiteralDepth", exception.LimitName);
                        refused.Add($"{kind} {depth} {width}");
                        continue;
                    }

                    Assert.IsTrue(host.LoadStores(text).IsCommitted, $"{kind} {depth} {width}");
                }
            }
        }

        // The entry's Map, the List around a Record and the Vector take one level each, a Record two.
        Assert.IsTrue(refused.Contains("0 63 1") && !refused.Contains("0 62 1"));
        Assert.IsTrue(refused.Contains("2 31 10000") && !refused.Contains("2 30 10000"));
    }

    [TestMethod]
    public void ARefusedPrintLeavesTheHostAsItWasAndRejectsTheTransactionItLeaves()
    {
        var writer = new Writer { Print = commit => commit.PrintStores() };
        Assert.ThrowsExactly<ArgumentNullException>(() => GameEventScriptHost.CreateBuilder().WithStoreDocumentLimits(null!));
        var host = Host(builder => builder.WithStoreDocumentLimits(new GesDocumentLimits { MaxInputScalars = 130 }).WithCommitWriter(writer));
        Assert.ThrowsExactly<ArgumentNullException>(() => host.StoreDocumentLimits = null!);
        Assert.AreEqual(GesDocumentLimits.Default.MaxItems, host.StoreDocumentLimits.MaxItems);
        Assert.AreEqual("None", Put(host, 1, GesValue.GesInteger(1), GesValue.GesText("a")));
        var (text, id, bytes) = (host.PrintStores(["Bag"]), host.LastTransactionId, host.StorageBytes);
        Assert.AreEqual("DocumentLimit", Put(host, 2, GesValue.GesInteger(1), GesValue.GesText(new string('b', 130))));
        Assert.AreEqual((text, id, bytes), (host.PrintStores(["Bag"]), host.LastTransactionId - 1, host.StorageBytes));

        // The host goes on, and a writer may catch the error and store something else, or raise the limit and print again.
        Assert.AreEqual("None", Put(host, 2, GesValue.GesInteger(2), GesValue.GesText("c")));
        writer.Print = commit =>
        {
            Assert.ThrowsExactly<GesDocumentException>(() => commit.PrintStores());
            Assert.IsNotEmpty(commit.PrintStores(["View"]) + "caught");
        };
        Assert.AreEqual("None", Put(host, 3, GesValue.GesInteger(1), GesValue.GesText(new string('d', 130))));
        writer.Print = commit =>
        {
            Assert.ThrowsExactly<GesDocumentException>(() => commit.PrintStores());
            host.StoreDocumentLimits = GesDocumentLimits.Stores;
            Assert.IsNotEmpty(commit.PrintStores());
        };
        Assert.AreEqual("None", Put(host, 4, GesValue.GesInteger(1), GesValue.GesText(new string('e', 130))));
        Assert.IsTrue(host.LoadStores(host.PrintStores()).IsCommitted);
    }

    // Only a refused print is #documentLimit, whatever kind of transaction it ends; every other error stays #sourceFailed and a fatal
    // one fatal, and so does what a native source throws (specs/HostRuntime.md#commit-writer).
    [TestMethod]
    public void OnlyTheLimitErrorThatLeavesTheWriterIsTheDocumentLimit()
    {
        var writer = new Writer();
        var host = Host(builder => builder.WithCommitWriter(writer));
        Assert.AreEqual("None", Put(host, 1, GesValue.GesInteger(1), GesValue.GesInteger(1)));
        const string document = ":Store(@Bag)\n2: [name: 'two']\n";
        var refused = new GesDocumentException("document.limitExceeded", 1, 1, "MaxLiteralItems", 5);
        foreach (var (error, reason) in new (Exception, GesTransactionReason)[]
                 {
                     (refused, GesTransactionReason.DocumentLimit),
                     (new GesDocumentException("document.limitExceeded", 1, 1), GesTransactionReason.SourceFailed),
                     (new GesDocumentException("document.duplicateKey", 1, 1), GesTransactionReason.SourceFailed),
                     (Assert.ThrowsExactly<GesStoreException>(() => GesStore.ReadState(View, "body: [kind: #row]", limits: new GesDocumentLimits { MaxItems = 1 })), GesTransactionReason.SourceFailed),
                     (new InvalidOperationException("The disk is full.", refused), GesTransactionReason.SourceFailed),
                 })
        {
            writer.Print = _ => throw error;
            var (id, bag) = (host.LastTransactionId, host.PrintStores(["Bag"]));
            Assert.AreEqual(reason.ToString(), Put(host, 2, GesValue.GesInteger(1), GesValue.GesInteger(1)));
            var result = host.LoadStores(document);
            Assert.AreEqual((id + 2, reason, false), (result.TransactionId, result.Reason, result.IsCommitted));
            Assert.AreEqual(bag, host.PrintStores(["Bag"]));
        }

        writer.Print = _ => throw new GesExtensionFaultException("disk.unknown", "The files are in an unknown state.");
        Assert.ThrowsExactly<GesExtensionFaultException>(() => host.LoadStores(document));

        var source = GameEventScriptHost.CreateBuilder().WithHandleSource(Bag, new Refusing(refused)).Build();
        source.Start();
        Assert.AreEqual("SourceFailed", Put(source, 2, GesValue.GesInteger(1), GesValue.GesInteger(1)));
        Assert.AreEqual(GesTransactionReason.SourceFailed, source.LoadStores(document).Reason);
    }

    // Every reason has the tag of its name, which scripts, answers and the network share.
    [TestMethod]
    public void EveryReasonHasItsTag()
    {
        foreach (var reason in Enum.GetValues<GesTransactionReason>().Skip(1))
        {
            var name = reason.ToString();
            Assert.AreEqual(char.ToLowerInvariant(name[0]) + name[1..], GesTransactionLog.ReasonTag(reason));
            Assert.IsFalse(Host(builder => builder).ReceiveCompensationAnswer(1, reason));
        }

        Assert.IsTrue(GesTransactionLog.AnswersChange(GesTransactionReason.DocumentLimit));
    }

    // The hash a pinned handle is written with makes the print longer than the text it was loaded from.
    [TestMethod]
    public void AStoreThatLoadedCanPrintBeyondTheLimit()
    {
        const string text = ":Store(@Hashed, @Pin)\n@Hashed {\na: [body: [kind: #row]]\n}\n@Pin {\n1: [view: @a~]\n}\n";
        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(Types.HandleType("Hashed")).WithHandleStorage(Types.HandleType("Pin"))
            .WithStoreDocumentLimits(new GesDocumentLimits { MaxInputScalars = text.Length + 10 }).Build();
        host.Start();
        Assert.IsTrue(host.LoadStores(text).IsCommitted);
        Assert.AreEqual("MaxLiteralInputScalars", Assert.ThrowsExactly<GesDocumentException>(() => host.PrintStores()).LimitName);
        Assert.IsGreaterThan(0, host.PrintStores(["Hashed"]).Length);
        host.StoreDocumentLimits = GesDocumentLimits.Stores;
        Assert.IsTrue(host.LoadStores(host.PrintStores()).IsCommitted);
    }

    [TestMethod]
    public void ReadsTakeTheLimitsPerFile()
    {
        const string entry = "a: [body: [kind: #row]]\n";
        var files = new Files(new() { ["a.gesd"] = ":Store(@View)\nimport 'b.gesd'\nb: import 'c.gesd'\n", ["b.gesd"] = ":Store(@View)\n" + entry, ["c.gesd"] = ":Schema(:View)\nbody: [kind: #row]\n" });
        var longest = files.Texts.Values.Max(text => text.Length);
        GesStoreRoot[] roots = [new("r", "a.gesd")];
        Assert.HasCount(2, GesStore.Read(View, roots, files, null, new GesDocumentLimits { MaxInputScalars = longest, MaxItems = 3 }).Entries);
        Assert.AreEqual("document.limitExceeded", Assert.ThrowsExactly<GesStoreException>(() => GesStore.Read(View, roots, files, limits: new GesDocumentLimits { MaxInputScalars = longest - 1 })).Diagnostics[0].Code);
        Assert.AreEqual("document.limitExceeded", Assert.ThrowsExactly<GesStoreException>(() => GesStore.Read(View, roots, files, limits: new GesDocumentLimits { MaxItems = 1 })).Diagnostics[0].Code);
        Assert.AreEqual("Node", GesStore.ReadState(View, files.Texts["c.gesd"], limits: new GesDocumentLimits { MaxItems = 2 })["body"].CustomTypeName);
        Assert.AreEqual("document.limitExceeded", Assert.ThrowsExactly<GesStoreException>(() => GesStore.ReadState(View, files.Texts["c.gesd"], limits: new GesDocumentLimits { MaxItems = 1 })).Diagnostics[0].Code);

        // A longer text than any document may have, which only the stores of a host take.
        var text = ":Store(@View)\n" + entry + "//" + new string('-', GesDocumentLimits.Default.MaxInputScalars);
        Assert.ThrowsExactly<GesStoreException>(() => GesStore.Read(View, roots, new Files(new() { ["a.gesd"] = text })));
        Assert.HasCount(1, GesStore.Read(View, roots, new Files(new() { ["a.gesd"] = text }), limits: GesDocumentLimits.Stores).Entries);
        Assert.IsTrue(Host(builder => builder).LoadStores(text).IsCommitted);
    }

    // The least item limit with which the reader takes a text.
    private static int Items(string text)
    {
        var (low, high) = (0, text.Length + 1);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (GesDocumentReader.ReadStore(text, int.MaxValue, middle).Diagnostic is null) high = middle;
            else low = middle + 1;
        }

        return low;
    }

    private static void Fill(Generator random, GameEventScriptHost host)
    {
        for (var entry = 0; entry < 1 + random.Next(4); entry++)
        {
            var value = random.Next(4) == 0 ? Deep(random, 20 + random.Next(20)) : Value(random, random.Next(5));
            Assert.AreEqual("None", Put(host, entry, value, Value(random, random.Next(4)), Text(random)));
        }

        var views = new StringBuilder(":Store(@View)\n");
        for (var entry = random.Next(4); entry > 0; entry--)
        {
            views.Append('v').Append(entry).Append(": [body: ");
            Node(random, views, random.Next(6) == 0 ? 15 : 3);
            if (random.Next(2) == 0) views.Append(", title: ").Append(Quoted(Text(random)));
            if (random.Next(2) == 0) views.Append(", area: [lower: :Point(0, 0), upper: :Point(2, 3)], disc: [center: :Point(1, 1), radius: 4]");
            if (random.Next(2) == 0) views.Append(", line: [:Point(0, 0), :Point(2, 3), :Point(4, 0)]");
            views.Append("]\n");
        }

        Assert.IsTrue(host.LoadStores(views.ToString()).IsCommitted, views.ToString());
    }

    private static void Node(Generator random, StringBuilder text, int depth)
    {
        text.Append("[kind: #").Append(random.Next(3) switch { 0 => "row", 1 => "text", _ => "gap" });
        if (random.Next(2) == 0) text.Append(", text: ").Append(Quoted(Text(random)));
        if (random.Next(2) == 0) text.Append(", width: ").Append(random.Next(100));
        if (random.Next(3) == 0) text.Append(", mark: #m");
        if (random.Next(4) == 0) text.Append(", note: ").Append(Quoted(Text(random)));
        if (depth > 0 && random.Next(4) != 0)
        {
            text.Append(", children: [");
            // A deep tree stays narrow.
            for (var child = depth > 3 ? 1 : random.Next(4); child > 0; child--)
            {
                Node(random, text, depth - 1);
                if (child > 1) text.Append(", ");
            }

            text.Append(']');
        }

        text.Append(']');
    }

    private static string Quoted(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";

    // Texts with what the bounds count: line breaks, commas and brackets, and characters of two UTF-16 units.
    private static string Text(Generator random)
    {
        var text = new StringBuilder();
        for (var length = random.Next(9); length > 0; length--)
            text.Append(random.Next(12) switch { 0 => "\n", 1 => ",", 2 => "[", 3 => "{", 4 => "\U0001F600", 5 => "é", 6 => "\"", 7 => "€", _ => "a" });
        return text.ToString();
    }

    private static GesValue Deep(Generator random, int depth)
    {
        var value = Value(random, 0);
        var most = random.Next(4);
        while (depth-- > 0) value = Wrapped(random, [value], random.Next(4) == 0 ? random.Next(4) : most);
        return value;
    }

    private static GesValue Wrapped(Generator random, GesValue[] items, int kind)
    {
        var names = items.Select((_, index) => "k" + index).ToArray();
        return kind switch
        {
            1 => GesValue.GesMap(random.Next(2) == 0 ? names : names.Select(name => name + " [").ToArray(), items),
            2 => GesValue.GesRecord("Unknown", names, items),
            3 => GesValue.GesMessage(GameEventScriptMessage.Create("Hit", items.Select((item, index) => new GesMessageArgument(names[index], item)).ToArray())
                .WithTags(random.Next(2) == 0 ? [] : ["one", "two"])),
            _ => GesValue.GesList(items),
        };
    }

    private static GesValue Value(Generator random, int depth)
    {
        if (depth > 0) return Wrapped(random, Enumerable.Range(0, random.Next(5)).Select(_ => Value(random, random.Next(depth))).ToArray(), random.Next(4));
        return random.Next(16) switch
        {
            0 => GesValue.GesVector(random.Next(3), random.Next(3), 1),
            1 => GesValue.GesPoint(1.5, 2),
            2 => GesValue.GesDice(Enumerable.Range(0, random.Next(4)).Select(_ => 1 + random.Next(6)).ToArray()),
            3 => GesValue.GesBytes(Enumerable.Range(0, random.Next(9)).Select(_ => (byte)random.Next(256)).ToArray()),
            4 => GesValue.GesRange(0, random.Next(9), 2),
            5 => GesValue.GesHandler(Signature(random)),
            6 => GesValue.GesHandlerSet([Signature(random), GesMessageSignature.Create("Bare", [])]),
            7 => GesValue.GesPercentage(0.5),
            8 => GesValue.GesDate(new GesDate(2026, 1, 1 + random.Next(20))),
            9 => GesValue.GesTag("tag"),
            10 => GesValue.GesBoolean(true),
            11 => GesValue.GesFloat(random.Next(9) / 4d),
            12 => GesValue.GesHandle(GesHandle.Create("Far", GesValue.GesInteger(random.Next(9)))),
            _ => GesValue.GesText(Text(random)),
        };
    }

    private static GesMessageSignature Signature(Generator random) => GesMessageSignature.Create("Hit", Enumerable.Range(0, random.Next(4)).Select(index => "k" + index).ToArray());

    // Writes a Bag, any value within the containers its fields hold, and gives the outcome of its transaction.
    private static string Put(GameEventScriptHost host, int id, GesValue value, GesValue more, string name = "")
    {
        if (value.ValueKind != GesBytecodeTypeKind.List) value = GesValue.GesList([value]);
        if (more.ValueKind != GesBytecodeTypeKind.Map) more = GesValue.GesMap([("more", more)]);
        var state = GesValue.GesRecord("Bag", ("value", value), ("more", more), ("name", GesValue.GesText(name)));
        var sink = new Reasons();
        host.SubmitChangeRequest(new GesChangeRequest(1, ++transaction, [new GesChangeOperation(GesChangeVerb.Set, "Bag", GesHandle.Create("Bag", GesValue.GesInteger(id)), null, state)]), sink);
        host.RunToCompletion();
        return sink.Last;
    }

    private static long transaction;

    private static GameEventScriptHost Host(Func<GesHostBuilder, GesHostBuilder> configure)
    {
        var host = configure(GameEventScriptHost.CreateBuilder().WithHandleStorage(View).WithHandleStorage(Bag)).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        return host;
    }

    private sealed class Writer : IGesCommitWriter
    {
        internal Action<GesStorageCommit>? Print { get; set; }

        public void Write(GesStorageCommit commit) => Print?.Invoke(commit);
    }

    // An empty native source whose commit throws.
    private sealed class Refusing(Exception error) : IGesHandleSource
    {
        public void Resolve(GesHandleResolveCall call) => call.SetMissing();

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => [];

        public void Commit(IReadOnlyList<GesHandleChange> changes) => throw error;
    }

    private sealed class Reasons : IGesChangeAnswerSink
    {
        internal string Last { get; private set; } = "?";

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer) => Last = answer.Reason.ToString();
    }

    private sealed class Files(Dictionary<string, string> texts) : IGesStoreFiles
    {
        internal Dictionary<string, string> Texts => texts;

        public string? Read(string root, string path) => texts.GetValueOrDefault(path);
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
}
