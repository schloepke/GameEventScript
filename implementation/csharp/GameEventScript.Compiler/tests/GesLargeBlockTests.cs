// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// Blocks of many entries, which the storage finds by an index and commits with one pass per store (GesStorage.SearchedRows): random
// loads and change requests give the same outcome, entries, revisions, prints and calls of the commit writer, listeners and
// sources as in a host that handles every row on its own, as it does those of a small block. Mirrors the Swift tests
// (LargeBlockTests).
[TestClass]
public sealed class GesLargeBlockTests
{
    private const string Schemas = """
        schema :Item as { n: :Number integer between -1000 and 1000 default 0, note: :Text max 16 optional }
        handle @Root of :Item with id :Number integer between 0 and 9999 versioned by revision
        handle @Name of :Item with id :Text max 8 versioned by revision
        handle @Part of :Item keyed by @Root with part :Number integer between 0 and 99 on remove cascade
        handle @Lock of :Item keyed by @Name on remove restrict
        handle @Far of :Item with id :Number integer between 0 and 9999
        """;

    private static readonly GesSchemaSet Types = GesSchemaSet.Parse(Schemas);
    private static readonly string[] Own = ["Root", "Name", "Part", "Lock"];

    // The keys of the entries of each type: written out of key order, since Text order is not that of Numbers.
    private static string Key(string type, int number) => type switch
    {
        "Name" or "Lock" => $"k{number}",
        "Part" => $"{number / 3}/{number % 3 * 7}",
        _ => $"{number}"
    };

    private static GesHandle Handle(string type, int number)
    {
        var id = GesValue.GesInteger(type == "Part" ? number / 3 : number);
        return type switch
        {
            "Name" => GesHandle.Create(type, GesValue.GesText(Key(type, number))),
            "Lock" => GesHandle.CreateKeyed(type, GesHandle.Create("Name", GesValue.GesText(Key(type, number))), default),
            "Part" => GesHandle.CreateKeyed(type, GesHandle.Create("Root", id), GesValue.GesInteger(number % 3 * 7)),
            _ => GesHandle.Create(type, id)
        };
    }

    [TestMethod]
    [DataRow(0x5EEDu)]
    [DataRow(0xC0DEu)]
    [DataRow(0x1234567u)]
    public void ALargeBlockGivesWhatManySmallStepsGive(uint seed)
    {
        var random = new Generator(seed);
        var large = new Party(large: true);
        var small = new Party(large: false);
        var reasons = new HashSet<string>();
        for (var round = 0; round < 90; round++)
        {
            var size = random.Next(4) == 0 ? random.Next(20) : 40 + random.Next(260);
            string outcome;
            if (random.Next(2) == 0)
            {
                var document = Document(random, size, out var expected);
                outcome = large.Load(document);
                Assert.AreEqual(outcome, small.Load(document), document);
                if (outcome == "None") Holds(large.Host, expected);
            }
            else
            {
                var operations = Operations(random, size, large);
                outcome = large.Submit(round, operations);
                Assert.AreEqual(outcome, small.Submit(round, operations));
            }

            reasons.Add(outcome.Split(' ')[0]);
            Assert.AreEqual(string.Join("\n", small.Log), string.Join("\n", large.Log), $"round {round}");
            large.Log.Clear();
            small.Log.Clear();
            Assert.AreEqual(small.Everything(), large.Everything(), $"round {round}");
        }

        foreach (var reason in new[] { "None", "store.duplicateId", "MissingRoot" }) Assert.Contains(reason, reasons, string.Join(", ", reasons));
    }

    // A large block leaves neither rows nor an index behind that a later small one would find.
    [TestMethod]
    public void SmallBlocksFollowLargeOnes()
    {
        var party = new Party(large: true);
        for (var round = 0; round < 3; round++)
        {
            var text = new StringBuilder(":Store(@Root)\n");
            for (var number = 0; number < 5000; number++) text.Append(number).Append(": [n: ").Append(number % 7 + round).Append("]\n");
            Assert.AreEqual("None", party.Load(text.ToString()));
            var root = Handle("Root", 17);
            Assert.AreEqual("None", party.Submit(round, [new(GesChangeVerb.Remove, "Root", root, null, default)]));
            Assert.IsNull(party.Host.StoredState(root));
            Assert.AreEqual(4999, party.Host.StoredEntries(Types.HandleType("Root")).Count());
            Assert.AreEqual("None", party.Load(":Store(@Root)\n3: [n: 5]\n"));
            Assert.AreEqual(":Store(@Root)\n3: [n: 5]\n", party.Host.PrintStores(["Root"]));
        }
    }

    // The suggestions of many unknown references are those of specs/Documents.md#references computed plainly: the first id with the
    // same last segment, else the first of the smallest distance of at most 3, the id qualified with the module included.
    [TestMethod]
    public void SuggestionsAreThePlainlyComputedOnes()
    {
        var type = GesSchemaSet.Parse("schema :Node as { next: @Node optional }\nhandle @Node of :Node with id :Text max 32\n").HandleType("Node");
        var random = new Generator(0xFACE);
        string Name(int length)
        {
            var name = new StringBuilder("a");
            while (name.Length < length) name.Append(random.Next(9) == 0 && name[^1] != '.' ? '.' : (char)('a' + random.Next(3)));
            return name.ToString().Trim('.').Replace(".", ".b");
        }

        var suggested = new int[5];
        for (var round = 0; round < 200; round++)
        {
            var module = round % 2 == 0 ? "" : Name(1 + random.Next(4));
            var ids = Enumerable.Range(0, 1 + random.Next(12)).Select(_ => Name(1 + random.Next(12))).ToHashSet();
            var wrong = Enumerable.Range(0, 20).Select(_ => Name(1 + random.Next(12))).Where(name => !ids.Contains(name) && !ids.Contains(module + "." + name)).ToArray();
            var text = new StringBuilder(":Store(@Node)\n");
            foreach (var id in ids) text.Append(id).Append(": [:]\n");
            if (module.Length > 0) text.Append("module ").Append(module).Append(" {\n");
            for (var index = 0; index < wrong.Length; index++) text.Append($"zzzzzzzzzzzzzzzzzzzz{index:00}: [next: @{wrong[index]}]\n");
            if (module.Length > 0) text.Append("}\n");
            var all = ids.Concat(wrong.Select((_, index) => (module.Length > 0 ? module + "." : "") + $"zzzzzzzzzzzzzzzzzzzz{index:00}")).Order(StringComparer.Ordinal).ToArray();
            var expected = wrong.Select(name => Plain(name, name.Contains('.') || module.Length == 0 ? null : module + "." + name, all)).ToArray();
            if (wrong.Length == 0) continue;
            var error = Assert.Throws<GesStoreException>(() => GesStore.Read(type, [new GesStoreRoot("r", "a")], new Files(text.ToString())));
            CollectionAssert.AreEqual(expected, error.Diagnostics.Select(item => item.Suggestion).ToArray(), text.ToString());
            for (var index = 0; index < wrong.Length; index++) suggested[expected[index] is { } id ? Math.Min(3, Levenshtein(wrong[index], id)) : 4]++;
        }

        for (var distance = 1; distance < 5; distance++) Assert.IsGreaterThan(20, suggested[distance], string.Join(",", suggested));
    }

    // A file reports its first 100 errors, each with its suggestion, and counts the later ones at the first of them.
    [TestMethod]
    [DataRow(99)]
    [DataRow(100)]
    [DataRow(101)]
    [DataRow(3000)]
    public void AFileReportsItsFirstHundredUnknownReferences(int count)
    {
        var text = new StringBuilder(":Store(@Node)\nnode: [:]\n");
        for (var number = 0; number < count; number++) text.Append($"zzzzzzzz{number}: [next: @nodd]\n");
        var types = GesSchemaSet.Parse(Nodes);
        for (var read = 0; read < 2; read++)
        {
            // Every read starts anew.
            var errors = Assert.Throws<GesStoreException>(() => GesStore.Read(types.HandleType("Node"), [new GesStoreRoot("r", "a")], new Files(text.ToString()))).Diagnostics;
            Assert.HasCount(Math.Min(count, 101), errors);
            if (count > 100)
            {
                Assert.AreEqual("document.moreErrors", errors[100].Code);
                Assert.AreEqual(103, errors[100].Location.Line);
                Assert.AreEqual(count == 101 ? "There is 1 more error, here." : "There are 2900 more errors, the first of them here.", errors[100].Message);
            }

            for (var index = 0; index < Math.Min(count, 100); index++)
            {
                Assert.AreEqual(GesStoreException.UnknownReference, errors[index].Code);
                Assert.AreEqual(index + 3, errors[index].Location.Line);
                Assert.AreEqual("node", errors[index].Suggestion);
                Assert.AreEqual("@nodd names no entry. Did you mean @node?", errors[index].Message);
            }
        }
    }

    // Only the first 100 unknown references of one read search for a suggestion; the later ones keep code, position and message.
    // The first references are those of the reported order over all files and types: the errors of the root file stand before those
    // of its imports, which are found first here. Errors without a search count nothing, searches without a result do.
    [TestMethod]
    public void TheFirstUnknownReferencesAreThoseReportedFirst()
    {
        var types = GesSchemaSet.Parse(Nodes);
        var root = new StringBuilder(":Store(@Node, @Part)\nimport 'more.gesd'\n@Node {\n  doc: import 'doc.gesd'\n  node: [:]\n");
        for (var number = 0; number < 24; number++) root.Append($"  zzzzzzzz{number}: [next: @nodd, lost: @gone, part: @weel, links: [@xxxxxxxxxxxxxxxx]]\n");
        root.Append("}\n@Part { wheel: [:] }\n");
        var files = new Files(new Dictionary<string, string>
        {
            ["a"] = root.ToString(),
            ["more.gesd"] = ":Store(@Node)\n" + string.Concat(Enumerable.Range(0, 20).Select(number => $"yyyyyyyy{number}: [next: @nodd]\n")),
            ["doc.gesd"] = ":Schema(:Node)\nlinks: [" + string.Join(", ", Enumerable.Repeat("@nodd", 20)) + "]\n"
        });
        var errors = Assert.Throws<GesStoreException>(() => GesStore.Read([types.HandleType("Node"), types.HandleType("Part")], [new GesStoreRoot("r", "a")], files)).Diagnostics;
        var expected = Enumerable.Range(0, 24).SelectMany(_ => new[] { "node", null, "wheel", null })
            .Concat(Enumerable.Range(0, 40).Select(index => index < 28 ? "node" : null)).ToArray();
        CollectionAssert.AreEqual(expected, errors.Select(error => error.Suggestion).ToArray());
        Assert.AreEqual("a a a a more.gesd doc.gesd", string.Join(" ", new[] { 0, 1, 2, 95, 96, 135 }.Select(index => errors[index].Location.SourceName)));
    }

    // A state document read alone and a host's load have the same limit, and a dependency's ids are searched like read ones.
    [TestMethod]
    public void StateDocumentsAndLoadsHaveTheSameLimit()
    {
        var types = GesSchemaSet.Parse(Nodes);
        var type = types.HandleType("Node");
        var store = GesStore.Read(type, [new GesStoreRoot("r", "a")], new Files(":Store(@Node)\nnode: [:]\n"));
        var links = string.Join(", ", Enumerable.Repeat("@nodd", 120));
        var expected = Enumerable.Range(0, 101).Select(index => index < 100 ? "node" : null).ToArray();
        var alone = Assert.Throws<GesStoreException>(() => GesStore.ReadState(type, $":Schema(:Node)\nlinks: [{links}]\n", [store]));
        CollectionAssert.AreEqual(expected, alone.Diagnostics.Select(error => error.Suggestion).ToArray());
        var host = GameEventScriptHost.CreateBuilder().WithHandleStorage(type).Build();
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var loaded = Assert.Throws<GesStoreException>(() => host.LoadStores($":Store(@Node)\nnode: [links: [{links}]]\n"));
        CollectionAssert.AreEqual(expected, loaded.Diagnostics.Select(error => error.Suggestion).ToArray());
    }

    private const string Nodes = """
        schema :Node as { next: @Node optional, part: @Part optional, lost: @Lost optional, links: :List(@Node) max 128 optional }
        handle @Node of :Node with id :Text max 32
        schema :Piece as { n: :Number integer between 0 and 9 default 0 }
        handle @Part of :Piece with id :Text max 32
        handle @Lost of :Piece with id :Text max 32
        """;

    private static string? Plain(string id, string? qualified, string[] ids)
    {
        static string Last(string id) => id[(id.LastIndexOf('.') + 1)..];
        int Distance(string other) => Math.Min(Levenshtein(id, other), qualified is null ? 99 : Levenshtein(qualified, other));
        return ids.FirstOrDefault(other => Last(other) == Last(id)) ?? ids.Where(other => Distance(other) <= 3).OrderBy(Distance).FirstOrDefault();
    }

    private static int Levenshtein(string left, string right)
    {
        var row = Enumerable.Range(0, right.Length + 1).ToArray();
        foreach (var letter in left)
        {
            var next = new int[row.Length];
            next[0] = row[0] + 1;
            for (var index = 1; index < row.Length; index++) next[index] = Math.Min(row[index - 1] + (letter == right[index - 1] ? 0 : 1), Math.Min(row[index], next[index - 1]) + 1);
            row = next;
        }

        return row[^1];
    }

    private sealed class Files(Dictionary<string, string> texts) : IGesStoreFiles
    {
        internal Files(string text) : this(new Dictionary<string, string> { ["a"] = text }) { }

        public string? Read(string root, string path) => texts.GetValueOrDefault(path);
    }

    // A document of the entries of some types in a random order, now and then with a repeated id or a value that does not fit.
    private static string Document(Generator random, int size, out Dictionary<GesHandle, int> expected)
    {
        expected = [];
        string[] types = random.Next(3) switch { 0 => Own, 1 => ["Name"], _ => ["Root", "Part", "Far"] };
        var text = new StringBuilder($":Store({string.Join(", ", types.Select(type => "@" + type))})\n");
        var roots = 1 + random.Next(size + 1);
        foreach (var type in types)
        {
            var written = new List<string>();
            var taken = new HashSet<int>();
            for (var index = random.Next(size + 1); index > 0; index--)
            {
                // Most entries of a type with a root have one.
                var number = random.Next(type is "Part" ? roots * 3 : type is "Lock" ? roots : 400);
                if (random.Next(40) != 0 && type is "Root" or "Name" && index <= roots) number = roots - index;
                if (!taken.Add(number) && random.Next(400) != 0) continue;
                var value = random.Next(3000) == 0 ? 5000 : random.Next(9);
                expected[Handle(type, number)] = value;
                written.Add($"{Key(type, number)}: [n: {value}]");
            }

            for (var index = written.Count - 1; index > 0; index--)
            {
                var other = random.Next(index + 1);
                (written[index], written[other]) = (written[other], written[index]);
            }

            var separator = random.Next(3) == 0 ? ", " : random.Next(2) == 0 ? "\r\n" : "\n";
            if (types.Length == 1) text.AppendJoin(separator, written).Append('\n');
            else text.Append('@').Append(type).Append(" { ").AppendJoin(separator, written).Append(" }\n");
        }

        return text.ToString();
    }

    // Operations that change, remove, write again and create entries, all of one source.
    private static GesChangeOperation[] Operations(Generator random, int size, Party party)
    {
        var far = random.Next(4) == 0;
        var operations = new List<GesChangeOperation>();
        var kinds = 1 + random.Next(6);
        for (var index = 0; index < size; index++)
        {
            var type = far ? "Far" : Own[random.Next(random.Next(3) == 0 ? 4 : 3)];
            var entry = Handle(type, random.Next(400));
            switch (random.Next(kinds))
            {
                case 1:
                    operations.Add(new(GesChangeVerb.Remove, type, entry, null, default));
                    break;
                case 2:
                    operations.Add(new(GesChangeVerb.Remove, type, entry, null, default));
                    operations.Add(new(GesChangeVerb.Set, type, entry, null, Item(random.Next(9))));
                    break;
                case 3 when random.Next(size) == 0:
                    operations.Add(new(GesChangeVerb.RemoveAll, type, null, null, default));
                    break;
                case 4 when random.Next(size) == 0:
                    operations.Add(new(GesChangeVerb.RemoveAll, "Part", Handle("Root", random.Next(130)), null, default));
                    if (far) operations.RemoveAt(operations.Count - 1);
                    break;
                default:
                    if (!party.Has(entry)) operations.Add(new(GesChangeVerb.Set, type, entry, null, Item(random.Next(9))));
                    else operations.Add(new(GesChangeVerb.Add, type, entry, "n", GesValue.GesInteger(random.Next(3))));
                    break;
            }
        }

        if (operations.Count == 0) operations.Add(new(GesChangeVerb.Remove, "Name", Handle("Name", 1), null, default));
        return operations.ToArray();
    }

    private static GesValue Item(int n) => GesValue.GesRecord("Item", ("n", GesValue.GesInteger(n)));

    private static void Holds(GameEventScriptHost host, Dictionary<GesHandle, int> expected)
    {
        foreach (var group in expected.GroupBy(entry => entry.Key.TypeName))
        {
            if (group.Key == "Far") continue;
            var held = host.StoredEntries(Types.HandleType(group.Key)).ToList();
            CollectionAssert.AreEqual(group.Select(entry => entry.Key).Order().ToArray(), held.Select(entry => entry.Handle.WithoutVersion()).ToArray());
            foreach (var (handle, state, _) in held.Select(entry => (entry.Handle.WithoutVersion(), entry.State, 0))) Assert.AreEqual(expected[handle], (int)state["n"].AsInteger());
        }
    }

    // A host with every kind of owned type and a source, and all it reports.
    private sealed class Party : IGesCommitWriter, IGesStoreListener, IGesHandleSource, IGesChangeAnswerSink
    {
        private readonly List<(GesHandle Handle, GesValue State)> _far = [];

        internal Party(bool large)
        {
            var builder = GameEventScriptHost.CreateBuilder();
            foreach (var name in Own) builder.WithHandleStorage(Types.HandleType(name)).WithStoreListener(name, this);
            Host = builder.WithHandleSource(Types.HandleType("Far"), this).WithStoreListener("Far", this).WithCommitWriter(this).Build();
            if (!large) Host.Storage.SearchedRows = int.MaxValue;
            Assert.AreEqual(GesStartState.Ready, Host.Start().State);
        }

        internal GameEventScriptHost Host { get; }

        internal List<string> Log { get; } = [];

        internal bool Has(GesHandle entry) => entry.TypeName == "Far" ? _far.Exists(held => held.Handle.Equals(entry)) : Host.StoredState(entry) is not null;

        internal string Load(string document)
        {
            try
            {
                var result = Host.LoadStores(document);
                return result.Reason + string.Concat(result.Orphans.Select(orphan => $" {orphan.Handle} {orphan.Origin}"));
            }
            catch (GesStoreException exception)
            {
                // Each position is that of a walk from the start of the document.
                return string.Join("; ", exception.Diagnostics.Select(error => $"{error.Code} {error.Location} {error.Other} {error.Message}"));
            }
        }

        internal string Submit(int transaction, GesChangeOperation[] operations)
        {
            Host.SubmitChangeRequest(new GesChangeRequest(1, transaction + 1, operations), this);
            Host.RunToCompletion();
            var answer = Log[^1];
            Log.RemoveAt(Log.Count - 1);
            return answer;
        }

        internal string Everything()
        {
            var text = new StringBuilder(Host.PrintStores(Own));
            foreach (var name in Own)
                foreach (var entry in Host.StoredEntries(Types.HandleType(name))) text.Append(entry.Handle).Append(entry.Handle.Version).Append('=').Append(entry.State).Append('\n');
            foreach (var (handle, state) in _far) text.Append(handle).Append('=').Append(state).Append('\n');
            return text.Append(Host.StorageBytes).ToString();
        }

        public void Write(GesStorageCommit commit)
            => Log.Add($"{commit.Kind} {commit.TransactionId}: " + string.Join(", ", commit.Changes.Select(change => $"{change.Kind} {change.Handle} {change.Revision} {change.State}")));

        public void StoreChanged(string typeName, IReadOnlyList<GesHandle> created, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesHandle> removed)
            => Log.Add($"{typeName}: {string.Join(",", created)} | {string.Join(",", changed)} | {string.Join(",", removed)}");

        public void ChangeAnswered(GesChangeRequest request, GesChangeAnswer answer)
            => Log.Add(answer.Reason + string.Concat(answer.Issues.Select(issue => $" {issue.Operation} {issue.Detail}")));

        public void Resolve(GesHandleResolveCall call)
        {
            var index = _far.FindIndex(entry => entry.Handle.Equals(call.Handle));
            if (index < 0) call.SetMissing();
            else call.SetState(_far[index].State, GesValue.GesInteger(1));
        }

        // In the order they came, which is no key order.
        public IReadOnlyList<GesHandle> Handles(GesHandle? root) => _far.ConvertAll(entry => entry.Handle);

        public void Commit(IReadOnlyList<GesHandleChange> changes)
        {
            Log.Add("source: " + string.Join(", ", changes.Select(change => $"{change.Kind} {change.Handle} {change.State}")));
            foreach (var change in changes)
            {
                var index = _far.FindIndex(entry => entry.Handle.Equals(change.Handle));
                if (change.Kind == GesHandleChangeKind.Removed) _far.RemoveAt(index);
                else if (index < 0) _far.Insert(_far.Count / 2, (change.Handle, change.State));
                else _far[index] = (change.Handle, change.State);
            }
        }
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
