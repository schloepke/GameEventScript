// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;

namespace GameEventScript.Tests.Generator;

/// <summary>Checks the generation rules that the corpus harness cannot reach: names, namespaces and the shape of types.</summary>
[TestClass]
public sealed class GesSchemaGenerateTests
{
    private static string Generate(string source, string root, GesSchemaLanguage language, string space = "")
        => GesSchemaGenerator.Generate(GesSchemaSet.Parse(source), [root], new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = language, Namespace = space });

    private static string Code(Action action) => Assert.ThrowsExactly<GesGeneratorException>(action).Code;

    private static string Models(string source, string space) => GesSchemaGenerator.GenerateModels(GesSchemaSet.Parse(source), ["Document"], new GesSchemaGenerateOptions { Namespace = space, Documents = true });

    [TestMethod]
    public void TheDocumentTypeTakesNoGeneratedName()
    {
        // In a namespace the reading type is Document, which a model root of that name would also be.
        Assert.AreEqual("generate.nameCollision", Code(() => Models("schema :Document as { a: :Boolean }\n", "Game.Units")));
        StringAssert.Contains(Models("schema :Document as { a: :Boolean }\n", ""), "abstract class ModelDocument");
    }

    [TestMethod]
    public void TheValuesOfRecordDefaultsTakeNoTypeName()
    {
        // The values of the record defaults of :S are held by SDefaults, which the schema of that name would also be.
        var set = GesSchemaSet.Parse("schema :C as { a: :Number default 1 }\nschema :SDefaults as { b: :Boolean }\nschema :S as {\n  c: :C default [:]\n  d: :SDefaults\n}\n");
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
        {
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(set, ["S"], new GesSchemaGenerateOptions { Language = language, Values = true })));
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(set, ["S"], new GesSchemaGenerateOptions { Language = language, Bindings = true })));
            StringAssert.Contains(GesSchemaGenerator.GenerateModels(set, ["S"], new GesSchemaGenerateOptions { Language = language }), "SDefaults");
        }
    }

    [TestMethod]
    public void TheDecodersOfTheValuesTakeDistinctNames()
    {
        // Each source has two decoders of one name: the List alternative of :Reach and the field item of :ReachList, the
        // fields bC of :A and c of :AB, the record :SXAlternative and the field x of :S, the List alternative b of the named union
        // :A and the named union :ABItemAlternative, the alternative b of :A and the tag set :ABTag.
        string[] sources =
        [
            "type :Reach as :Percentage | :List(:Number | :Text max 4) max 3\nschema :ReachList as { item: :Number | :Boolean }\nschema :S as { reach: :Reach, list: :ReachList }\n",
            "schema :A as { bC: :Number | :Boolean }\nschema :AB as { c: :Number | :Text max 4 }\nschema :S as { a: :A, ab: :AB }\n",
            "schema :SXAlternative as { b: :Boolean }\nschema :S as { x: :Number | :Boolean, y: :SXAlternative }\n",
            "type :A as :Percentage | b: :List(:Number | :Text max 4) max 3\ntype :ABItemAlternative as :Number | :Boolean\nschema :S as { a: :A, c: :ABItemAlternative }\n",
            "tags :ABTag as (#x, #y)\ntype :A as :Percentage | b: :Tag(#p, #q)\nschema :S as { a: :A, t: :ABTag }\n"
        ];
        foreach (var source in sources)
        {
            var set = GesSchemaSet.Parse(source);
            foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
            {
                Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(set, ["S"], new GesSchemaGenerateOptions { Language = language, Values = true })));
                Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(set, ["S"], new GesSchemaGenerateOptions { Language = language, Bindings = true })));
                // Without values or bindings the models hold no decoders.
                Assert.IsFalse(string.IsNullOrEmpty(GesSchemaGenerator.GenerateModels(set, ["S"], new GesSchemaGenerateOptions { Language = language })));
            }
        }
    }

    [TestMethod]
    public void NamesFollowTheLanguage()
    {
        const string source = "schema :S as {\n  default: :Boolean\n  state: :Tag(#idle, #in)\n}\n";
        var csharp = Generate(source, "S", GesSchemaLanguage.CSharp, "Game.Net");
        StringAssert.Contains(csharp, "namespace Game.Net\n{");
        StringAssert.Contains(csharp, "public bool Default;");
        StringAssert.Contains(csharp, "public StateTag State;");
        StringAssert.Contains(csharp, "            In,\n");
        var swift = Generate(source, "S", GesSchemaLanguage.Swift, "Game.Net");
        StringAssert.Contains(swift, "public enum Game {\n    /// The namespace `Net` of generated schema types.\n    public enum Net {");
        StringAssert.Contains(swift, "public var `default`: Bool = false");
        StringAssert.Contains(swift, "case `in`");
        StringAssert.Contains(swift, "public struct S: Sendable {");
    }

    [TestMethod]
    public void CollidingNamesAreRejected()
    {
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("schema :S as {\n  write: :Boolean\n}\n", "S", GesSchemaLanguage.CSharp)));
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("schema :S as {\n  write: :Boolean\n}\n", "S", GesSchemaLanguage.Swift)));
        StringAssert.Contains(Generate("schema :S as {\n  s: :Boolean\n}\n", "S", GesSchemaLanguage.CSharp), "public bool SValue;");
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("schema :S as {\n  s: :Boolean\n  sValue: :Boolean\n}\n", "S", GesSchemaLanguage.CSharp)));
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("schema :S as {\n  quantize: :Boolean\n}\n", "S", GesSchemaLanguage.Swift)));
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("schema :S as {\n  state: :Tag(#a)\n  stateTag: :Boolean\n}\n", "S", GesSchemaLanguage.CSharp)));
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("schema :S as {\n  heat: :Boolean optional\n  hasHeat: :Boolean\n}\n", "S", GesSchemaLanguage.Swift)));
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("schema :S as {\n  mode: :Flags(#rawValue, #other)\n}\n", "S", GesSchemaLanguage.Swift)));
        StringAssert.Contains(Generate("schema :S as {\n  mode: :Flags(#rawValue, #other)\n}\n", "S", GesSchemaLanguage.CSharp), "RawValue = 1UL << 0,");
        StringAssert.Contains(Generate("schema :S as {\n  s: :Boolean\n}\n", "S", GesSchemaLanguage.Swift), "public var sValue: Bool = false");
    }

    [TestMethod]
    public void NetworkTypesHideNoTopLevelType()
    {
        // A network nests its typed ends, their handler or event types and, in an end that publishes, Topic and Tick; each
        // would hide a root, a tag set or the network of its name for the code inside.
        static string Network(string root, string network, string verb = "publishes")
            => $"wire schema :{root} as {{\n  x: :Number integer between 0 and 255\n}}\nnetwork :{network} as {{\n  server {verb} :{root} reliable\n}}\n";
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
        {
            foreach (var (root, network) in new[] { ("Client", "Game"), ("Server", "Game"), ("Topic", "Game"), ("Tick", "Game"), ("Chunk", "Client"), ("Chunk", "Server") })
                Assert.AreEqual("generate.nameCollision", Code(() => Generate(Network(root, network), network, language)), $"{root} in {network}");
            StringAssert.Contains(Generate(Network("Topic", "Game", "sends"), "Game", language), "Game");
            Assert.AreEqual("generate.nameCollision", Code(() => Generate(Network("Chunk", language == GesSchemaLanguage.Swift ? "ServerEvent" : "IServerHandler"), language == GesSchemaLanguage.Swift ? "ServerEvent" : "IServerHandler", language)));
        }

        StringAssert.Contains(Generate(Network("ClientEvent", "Game"), "Game", GesSchemaLanguage.CSharp), "ClientEvent");
        StringAssert.Contains(Generate(Network("IClientHandler", "Game"), "Game", GesSchemaLanguage.Swift), "IClientHandler");

        // C# forbids a member named like the network class: its hash, bound network, route constants and functions.
        foreach (var network in new[] { "Hash", "Bound", "ServerPublishesChunk", "ServerPublishChunk" })
        {
            Assert.AreEqual("generate.nameCollision", Code(() => Generate(Network("Chunk", network), network, GesSchemaLanguage.CSharp)), network);
            StringAssert.Contains(Generate(Network("Chunk", network), network, GesSchemaLanguage.Swift), network);
        }

        // The members of the network type must also differ from one another: a rate constant may not repeat a route constant.
        const string rates = "wire schema :X as {\n  a: :Number integer between 0 and 255\n}\nwire schema :XEveryMicroseconds as {\n  a: :Number integer between 0 and 255\n}\n"
            + "network :Net as {\n  server publishes :X latest at most every 50ms\n  server publishes :XEveryMicroseconds latest\n}\n";
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
            Assert.AreEqual("generate.nameCollision", Code(() => Generate(rates, "Net", language)), language.ToString());

        // Swift reserves Void, which the closures of the typed ends name.
        Assert.AreEqual("generate.nameCollision", Code(() => Generate(Network("Void", "Game"), "Game", GesSchemaLanguage.Swift)));
        StringAssert.Contains(Generate(Network("Void", "Game"), "Game", GesSchemaLanguage.CSharp), "Void");
    }

    [TestMethod]
    public void RouteDocumentationSpellsTheDeclaredRoute()
    {
        // A message set goes by its bare name, a schema with `:`, and a rate in the largest of s and ms that writes it exactly.
        const string source = "wire schema :X as {\n  a: :Number integer between 0 and 255\n}\nwire schema :Y as {\n  a: :Boolean\n}\nwire messages Commands as (Go)\nmessage Go()\n"
            + "network :Net as {\n  client sends Commands reliable\n  server publishes :X latest at most every 1.5ms\n  server publishes :Y reliable at most every 2s\n}\n";
        foreach (var (language, open, close) in new[] { (GesSchemaLanguage.CSharp, "<c>", "</c>"), (GesSchemaLanguage.Swift, "`", "`") })
        {
            var code = Generate(source, "Net", language);
            foreach (var route in new[] { "client sends Commands reliable", "server publishes :X latest at most every 1.5ms", "server publishes :Y reliable at most every 2s" })
                StringAssert.Contains(code, $"The index of the route {open}{route}{close}", language.ToString());
            Assert.DoesNotContain(" :Commands", code);
        }
    }

    [TestMethod]
    public void TypedEndsHandleTheStoreEventsOfTheirOwners()
    {
        // The end with a store of the other side learns its updates, an owner accepting changes their requests, and the
        // requesting end their answers; a network without owners keeps its ends unchanged.
        const string schemas = "wire schema :World as { tick: :Number integer between 0 and 255 }\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 255\n";
        var owned = schemas + "network :Game as {\n  server publishes :World latest\n  server owns @Target sending state accepting changes from client\n}\n";
        var plain = schemas + "network :Game as {\n  server publishes :World latest\n}\n";

        var csharp = Generate(owned, "Game", GesSchemaLanguage.CSharp);
        string[] members =
        [
            "void OnStoreUpdated(int store, IReadOnlyList<GesHandle> added, IReadOnlyList<GesHandle> changed, IReadOnlyList<GesStoreRemoval> removed, IReadOnlyList<GesStoreRemoval> evicted)",
            "void OnChangeRequested(", "void OnCompensationRequested(", "void OnChangeAnswered(long transaction", "void OnCompensationAnswered(long transaction",
        ];
        foreach (var member in members)
            StringAssert.Contains(csharp, member);
        var swift = Generate(owned, "Game", GesSchemaLanguage.Swift);
        foreach (var member in new[] { "case storeUpdated(", "case changeRequested(", "case compensationRequested(", "case changeAnswered(", "case compensationAnswered(" })
            StringAssert.Contains(swift, member);

        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
        {
            var code = Generate(plain, "Game", language);
            foreach (var member in new[] { "StoreUpdated", "storeUpdated", "ChangeRequested", "changeRequested", "ChangeAnswered", "changeAnswered" })
                Assert.IsFalse(code.Contains(member, StringComparison.Ordinal), $"{member} in {language}");
        }
    }

    [TestMethod]
    public void CaseFieldsOfTypedEndsStayDistinct()
    {
        // Message-set roots Foo_Bar with Baz and Foo with Bar_Baz would share one case field if its parts joined with one `_`.
        const string source = "wire messages Foo_Bar as (Baz, Qux)\nwire messages Foo as (Bar_Baz, Qux)\nmessage Baz()\nmessage Qux()\nmessage Bar_Baz()\n\nnetwork :Net as {\n  client sends Foo_Bar reliable\n  client sends Foo reliable\n}\n";
        var code = Generate(source, "Net", GesSchemaLanguage.CSharp);
        StringAssert.Contains(code, "__case_foo_Bar__Baz");
        StringAssert.Contains(code, "__case_foo__Bar_Baz");
    }

    [TestMethod]
    public void PackedRootsReserveTheirWireMembers()
    {
        // Wire code that declares a packed root extends its type with the wire members, which its fields must not take.
        const string root = "packed schema :P as {\n  encoded: :Boolean\n}\n";
        Assert.AreEqual("generate.nameCollision", Code(() => Generate(root, "P", GesSchemaLanguage.Swift)));
        StringAssert.Contains(Generate(root, "P", GesSchemaLanguage.CSharp), "public bool Encoded");
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("packed schema :P as {\n  toBytes: :Boolean\n}\n", "P", GesSchemaLanguage.CSharp)));
        // A packed type that only a field holds gets no wire members.
        StringAssert.Contains(Generate(root + "schema :S as {\n  p: :P\n}\n", "S", GesSchemaLanguage.Swift), "public var encoded: Bool {");
        // A packed schema without fields has keys without a raw type, which Swift requires of an enum without cases.
        StringAssert.Contains(Generate("packed schema :E as {\n}\n", "E", GesSchemaLanguage.Swift), "private enum __CodingKeys: Swift.CodingKey {\n");
    }

    [TestMethod]
    public void ModelsBoundedByParametersDescribeTheirNames()
    {
        // A parameter's name may hold an e, which a canonical decimal also holds.
        var set = GesSchemaSet.Parse("parameter worldHeight: :Quantity(m)\nmodel schema :Spot as { y: :Quantity(m) between 0m and worldHeight step 1cm }\n");
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
            StringAssert.Contains(GesSchemaGenerator.GenerateModels(set, ["Spot"], new GesSchemaGenerateOptions { Language = language }), "worldHeight");
    }

    [TestMethod]
    public void GeneratedCodeIsTheSameInEveryCulture()
    {
        // Canonical decimals, hashes and code use ASCII signs also where the culture's minus sign is U+2212.
        var set = GesSchemaSet.Parse("wire schema :S as { x: :Quantity(m) between -5m and 5m step 1cm }\n");
        var invariant = GesSchemaGenerator.Generate(set, ["S"], new GesSchemaParameters(), new GesSchemaGenerateOptions());
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("sv-SE");
            Assert.AreEqual(invariant, GesSchemaGenerator.Generate(set, ["S"], new GesSchemaParameters(), new GesSchemaGenerateOptions()));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    [TestMethod]
    public void LentFieldsKeepOneNameInTheirInterfaceAndEveryTypeTakingThem()
    {
        // A field named like the lending schema, or like a schema that takes it, is renamed alike everywhere it is lent.
        var lent = new[]
        {
            ("abstract schema :Base as { base: :Number }\nmodel schema :Child as {\n  with :Base\n  b: :Boolean\n}\n", "BaseValue", "baseValue"),
            ("abstract schema :Base as { child: :Number }\nmodel schema :Child as {\n  with :Base\n  b: :Boolean\n}\n", "ChildValue", "childValue")
        };
        foreach (var (source, csharp, swift) in lent)
        {
            var set = GesSchemaSet.Parse(source);
            var roots = GesSchemaGenerator.ModelRoots(set, "default");
            var code = GesSchemaGenerator.GenerateModels(set, roots, new GesSchemaGenerateOptions { Language = GesSchemaLanguage.CSharp });
            StringAssert.Contains(code, $"double {csharp} {{ get; }}");
            StringAssert.Contains(code, $"public double {csharp} {{ get; set; }}");
            code = GesSchemaGenerator.GenerateModels(set, roots, new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift });
            StringAssert.Contains(code, $"var {swift}: Double {{ get }}");
            StringAssert.Contains(code, $"public var {swift}: Double");
        }
    }

    [TestMethod]
    public void CSharpModelMembersDoNotTakeTheNameOfTheirType()
    {
        // C# rejects a member named like its type: a record FromGesValue with values, and a document class Value or FromDocument
        // beside the document type's members. Swift takes all of them.
        foreach (var (source, options) in new[]
        {
            ("model schema :FromGesValue as { a: :Boolean }\n", new GesSchemaGenerateOptions { Language = GesSchemaLanguage.CSharp, Values = true }),
            ("model schema :Value as { a: :Boolean }\n", new GesSchemaGenerateOptions { Language = GesSchemaLanguage.CSharp, Documents = true }),
            ("model schema :FromDocument as { a: :Boolean }\n", new GesSchemaGenerateOptions { Language = GesSchemaLanguage.CSharp, Documents = true })
        })
        {
            var set = GesSchemaSet.Parse(source);
            var roots = GesSchemaGenerator.ModelRoots(set, "default");
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(set, roots, options)), source);
            options.Language = GesSchemaLanguage.Swift;
            GesSchemaGenerator.GenerateModels(set, roots, options);
        }
    }

    [TestMethod]
    public void SwiftModelsEscapeKeywordsOnlyWhereSwiftNeedsIt()
    {
        var set = GesSchemaSet.Parse("model schema :S as {\n  default: :Text\n  in: :Boolean\n  var: :Boolean\n}\n");
        var options = new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift, Values = true, Bindings = true };
        var swift = GesSchemaGenerator.GenerateModels(set, GesSchemaGenerator.ModelRoots(set, "default"), options);
        StringAssert.Contains(swift, "var `default`: String");
        StringAssert.Contains(swift, "init(default: String, in: Bool, `var`: Bool)");
        StringAssert.Contains(swift, "self.`default` = `default`");
        StringAssert.Contains(swift, "S(default: field0, in: field1, var: field2)");
    }

    [TestMethod]
    public void InvalidNamespacesAreRejected()
    {
        Assert.AreEqual("generate.invalidNamespace", Code(() => Generate("schema :S as {\n  a: :Boolean\n}\n", "S", GesSchemaLanguage.CSharp, "Game..Net")));
        Assert.AreEqual("generate.invalidNamespace", Code(() => Generate("schema :S as {\n  a: :Boolean\n}\n", "S", GesSchemaLanguage.CSharp, "class")));
        Assert.AreEqual("generate.invalidNamespace", Code(() => Generate("schema :S as {\n  a: :Boolean\n}\n", "S", GesSchemaLanguage.Swift, "1Wire")));
    }

    [TestMethod]
    public void StorageMakesClassesAndMessagesGetTagsAndSets()
    {
        const string source = "schema :Cell as {\n  x: :Boolean\n}\nschema :S as {\n  name: :Text max 4\n  cells: :List(:Cell) max 2\n  words: :List(:Text max 2) max 2\n  heat: :Number optional\n}\n"
            + "message Hit(target: :Number integer between 0 and 9) tags (#critical)\nmessage Miss()\nmessages Events as (Hit, Miss)\n";
        var set = GesSchemaSet.Parse(source);
        var csharp = GesSchemaGenerator.Generate(set, ["S", "Events"], new GesSchemaParameters(), new GesSchemaGenerateOptions());
        StringAssert.Contains(csharp, "public sealed partial class S");
        StringAssert.Contains(csharp, "public partial struct Cell");
        StringAssert.Contains(csharp, "public List<Cell> Cells = new List<Cell>();");
        StringAssert.Contains(csharp, "public sealed partial class WordsItem");
        StringAssert.Contains(csharp, "public ReadOnlySpan<byte> NameUtf8");
        StringAssert.Contains(csharp, "public double? HeatOptional");
        StringAssert.Contains(csharp, "public bool Critical;");
        StringAssert.Contains(csharp, "public partial struct Events");
        StringAssert.Contains(csharp, "public Member Selected;");
        var swift = GesSchemaGenerator.Generate(set, ["S", "Events"], new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift });
        StringAssert.Contains(swift, "public final class S {");
        StringAssert.Contains(swift, "public var cells: [Cell] = []");
        StringAssert.Contains(swift, "public var nameUTF8: [UInt8] = []");
        StringAssert.Contains(swift, "public var heatOptional: Double? {");
        StringAssert.Contains(swift, "public var critical = false");
        StringAssert.Contains(swift, "public var selected: Member = .hit");
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("schema :S as {\n  name: :Text max 4\n  nameUtf8: :Boolean\n}\n", "S", GesSchemaLanguage.CSharp)));
        Assert.AreEqual("generate.nameCollision", Code(() => Generate("message M(critical: :Boolean) tags (#critical)\n", "M", GesSchemaLanguage.Swift)));
    }

    // Only a private name of a declared field holds `_` after its leading two, behind the field's name, which holds none. So no
    // field name gives a name that the generator itself uses.
    [TestMethod]
    public void PrivateNamesOfFieldsNeverMeetInternalOnes()
    {
        const string source = "schema :S as {\n  first: :Text max 4\n  second: :List(:Item) max 2\n  third: :Number integer\n  fourth: :Number computed by third * 2 + 1\n"
            + "  fifth: :Number computed by third + second[:sum item => item.value]\n}\nschema :Item as {\n  id: :Text max 4 key\n  value: :Number integer\n}\n";
        string[] fields = ["first", "second", "third", "fourth", "fifth", "id", "value"];
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift, GesSchemaLanguage.TypeScript })
        {
            var derived = 0;
            foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(Generate(source, "S", language), @"\b__([A-Za-z0-9]+)(_?)"))
            {
                var name = char.ToLowerInvariant(match.Groups[1].Value[0]) + match.Groups[1].Value.Substring(1);
                var marked = match.Groups[2].Length > 0;
                if (marked) derived++;
                if (language != GesSchemaLanguage.TypeScript || Array.IndexOf(fields, name) >= 0) Assert.AreEqual(Array.IndexOf(fields, name) >= 0, marked, language + ": " + match.Value);
            }

            Assert.IsGreaterThan(0, derived, language.ToString());
        }
    }

    [TestMethod]
    public void SchemasGetDeltasWithKeyedLists()
    {
        const string source = "schema :Item as {\n  id: :Number integer between 0 and 9 key\n}\nschema :S as {\n  x: :Number integer between 0 and 9 delta within 2\n  name: :Text max 4\n}\n"
            + "schema :K as {\n  items: :List(:Item) max 2\n}\nmessage M(a: :Boolean)\n";
        var set = GesSchemaSet.Parse(source);
        var csharp = GesSchemaGenerator.Generate(set, ["S", "K", "M"], new GesSchemaParameters(), new GesSchemaGenerateOptions());
        StringAssert.Contains(csharp, "public int WriteDelta(S baseline, Span<byte> buffer)");
        StringAssert.Contains(csharp, "public void CopyFrom(S other)");
        StringAssert.Contains(csharp, "public bool WireEquals(S other)");
        StringAssert.Contains(csharp, "GesWireRules.WriteDeltaRange(ref writer");
        StringAssert.Contains(csharp, "public int WriteDelta(K baseline, Span<byte> buffer)");
        StringAssert.Contains(csharp, "private bool __WriteKeyed0(K baseline, ref GesBitWriter writer, string[] paths, int at)");
        StringAssert.Contains(csharp, "internal readonly ulong __KeyOrder(string[] paths, int at) => __Wire0(Id, paths, at);");
        StringAssert.Contains(csharp, "var order = global::Item.__ReadKeyOrder(ref reader, paths, at + 2);");
        Assert.IsFalse(csharp.Contains("WriteDelta(in M baseline", StringComparison.Ordinal));
        var spaced = GesSchemaGenerator.Generate(set, ["K"], new GesSchemaParameters(), new GesSchemaGenerateOptions { Namespace = "Game.Net" });
        StringAssert.Contains(spaced, "global::Game.Net.Item.__ReadKeyOrder(");
        var swift = GesSchemaGenerator.Generate(set, ["S", "K", "M"], new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift });
        StringAssert.Contains(swift, "public func writeDelta(against baseline: S, into buffer: UnsafeMutableRawBufferPointer) throws(GesWireError) -> Int {");
        StringAssert.Contains(swift, "public func copy(from other: S) {");
        StringAssert.Contains(swift, "public func quantize() throws(GesWireError) {");
        StringAssert.Contains(swift, "public func writeDelta(against baseline: K, into buffer: UnsafeMutableRawBufferPointer) throws(GesWireError) -> Int {");
        StringAssert.Contains(swift, "let order = try Item.__readKeyOrder(&reader, paths, at + 2)");
    }

    [TestMethod]
    public void TextKeysCompareByTheirBytes()
    {
        const string source = "schema :Item as {\n  name: :Text max 7 key\n}\nschema :Unit as {\n  name: :Tag max 7 key\n}\n"
            + "schema :K as {\n  items: :List(:Item) max 4\n}\n";
        var set = GesSchemaSet.Parse(source);
        var csharp = GesSchemaGenerator.Generate(set, ["K", "Unit"], new GesSchemaParameters(), new GesSchemaGenerateOptions());
        StringAssert.Contains(csharp, "internal ReadOnlySpan<byte> __Key(string[] paths, int at)");
        StringAssert.Contains(csharp, "public static string ReadKey(ReadOnlySpan<byte> data)");
        StringAssert.Contains(csharp, "if (position > 0 && order.SequenceCompareTo(previous) <= 0) return false;");
        StringAssert.Contains(csharp, "var keyCount = global::Item.__ReadKey(ref reader, ref __keyA0, paths, at + 2);");
        StringAssert.Contains(csharp, "if (!key.SequenceEqual(baseline.__Key(paths, at))) throw new GesWireException(GesWireException.KeyMismatch, paths[0]);");
        StringAssert.Contains(csharp, "if (!GesWireRules.IsTagName(text)) throw new GesWireException(GesWireException.InvalidTag, paths[at + 0]);");
        Assert.IsFalse(csharp.Contains("__KeyOrder", StringComparison.Ordinal));
        var swift = GesSchemaGenerator.Generate(set, ["K", "Unit"], new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift });
        StringAssert.Contains(swift, "static func __compareKeys(_ a: [UInt8], _ b: [UInt8]) -> Int {");
        StringAssert.Contains(swift, "public static func readKey(from data: UnsafeRawBufferPointer) throws(GesWireError) -> String {");
        StringAssert.Contains(swift, "if item > 0 && Item.__compareKeys(self.__keyA0, self.__keyB0) <= 0 {");
        StringAssert.Contains(swift, "@exclusivity(unchecked) private var __keyA0: [UInt8] = []");
        Assert.IsFalse(swift.Contains("__keyOrder", StringComparison.Ordinal));
    }

    [TestMethod]
    public void ValuesEmbedTheSourcesAndParameters()
    {
        const string source = "parameter p: :Percentage\nparameter w: :Quantity(°)\nschema :S as {\n  a: :Percentage between 0% and p step 1%\n  b: :Quantity(°) between 0° and w\n}\nmessage M(a: :Boolean)\n";
        var set = GesSchemaSet.Parse(new GesSchemaSource("dir/s.gess", source));
        var parameters = new GesSchemaParameters().With("p", "50%").With("w", "90°");
        var csharp = GesSchemaGenerator.Generate(set, ["S", "M"], parameters, new GesSchemaGenerateOptions { Values = true });
        StringAssert.Contains(csharp, "public readonly global::GameEventScript.Runtime.Values.GesValue ToGesValue()");
        StringAssert.Contains(csharp, "public void ReadMessage(GameEventScriptMessage message)");
        StringAssert.Contains(csharp, "new GesSchemaSource(\"s.gess\", string.Join(\"\\n\", new[]");
        StringAssert.Contains(csharp, "\"parameter w: :Quantity(\\u00B0)\",");
        StringAssert.Contains(csharp, ".With(\"p\", \"5e1%\").With(\"w\", \"9e1\\u00B0\")");
        Assert.IsFalse(GesSchemaGenerator.Generate(set, ["S"], parameters, new GesSchemaGenerateOptions()).Contains("ToGesValue", StringComparison.Ordinal));
        var swift = GesSchemaGenerator.Generate(set, ["S", "M"], parameters, new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift, Values = true });
        StringAssert.Contains(swift, "public func toGesValue() throws -> GesValue {");
        StringAssert.Contains(swift, "public mutating func read(message: GameEventScriptMessage) throws {");
        StringAssert.Contains(swift, "try parameters.with(\"w\", literal: \"9e1\\u{B0}\")");
        const string storage = "schema :T as {\n  name: :Text max 4\n  flag: :Boolean\n}\n";
        var uncheckedCode = GesSchemaGenerator.Generate(GesSchemaSet.Parse(storage), ["T"], new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift });
        StringAssert.Contains(uncheckedCode, "@exclusivity(unchecked) public var flag: Bool = false");
        StringAssert.Contains(uncheckedCode, "@exclusivity(unchecked) public var nameUTF8: [UInt8] = []");
        var checkedCode = GesSchemaGenerator.Generate(GesSchemaSet.Parse(storage), ["T"], new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift, CheckedExclusivity = true });
        Assert.IsFalse(checkedCode.Contains("@exclusivity", StringComparison.Ordinal));
        Assert.IsFalse(GesSchemaGenerator.Generate(set, ["S"], parameters, new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift }).Contains("@exclusivity", StringComparison.Ordinal));
        const string collision = "schema :S as {\n  toGesValue: :Boolean\n}\n";
        Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.Generate(GesSchemaSet.Parse(collision), ["S"], new GesSchemaParameters(), new GesSchemaGenerateOptions { Values = true })));
        Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.Generate(GesSchemaSet.Parse(collision), ["S"], new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift, Values = true })));
        // A model with `--values` also declares toStoredValue (C# ToStoredValue), plain or packed.
        foreach (var stored in new[] { "schema :S as {\n  toStoredValue: :Boolean\n}\n", "packed schema :S as {\n  toStoredValue: :Boolean\n}\n" })
        {
            foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
                Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(GesSchemaSet.Parse(stored), ["S"], new GesSchemaGenerateOptions { Language = language, Values = true })));
        }
    }

    [TestMethod]
    public void ModelsReserveTheirMessageNameAndReader()
    {
        static string? Generate(string source, GesSchemaLanguage language, bool values)
        {
            var set = GesSchemaSet.Parse(source);
            try
            {
                GesSchemaGenerator.GenerateModels(set, GesSchemaGenerator.ModelRoots(set, "default"), new GesSchemaGenerateOptions { Language = language, Values = values });
                return null;
            }
            catch (GesGeneratorException exception)
            {
                return exception.Code;
            }
        }

        const string collision = "generate.nameCollision";
        // The model of a message and of a set with parameters, also without values: (source, the code in C#, the code in Swift).
        foreach (var (source, csharp, swift) in new[]
                 {
                     ("message M(messageName: :Boolean)\nmodel messages S as (M)\n", collision, collision),
                     ("message M(modelReader: :Boolean)\nmodel messages S as (M)\n", collision, null),
                     ("message M()\nmodel messages S(messageName: :Boolean) as (M)\n", collision, collision),
                     ("message M()\nmodel messages S(modelReader: :Boolean) as (M)\n", collision, null),
                     // A C# member cannot take the name of its type, but a set without parameters has neither member.
                     ("message ModelReader()\nmodel messages S as (ModelReader)\n", collision, null),
                     ("message M()\nmodel messages MessageName as (M)\n", null, null)
                 })
        {
            Assert.AreEqual(csharp, Generate(source, GesSchemaLanguage.CSharp, values: false), source);
            Assert.AreEqual(swift, Generate(source, GesSchemaLanguage.Swift, values: false), source);
        }

        // The model of a schema has a reader with values only, plain or packed, and only in C#.
        foreach (var source in new[] { "model schema :S as { modelReader: :Boolean }\n", "model packed schema :S as { modelReader: :Boolean }\n" })
        {
            Assert.AreEqual(collision, Generate(source, GesSchemaLanguage.CSharp, values: true), source);
            Assert.IsNull(Generate(source, GesSchemaLanguage.CSharp, values: false), source);
            Assert.IsNull(Generate(source, GesSchemaLanguage.Swift, values: true), source);
        }
    }

    [TestMethod]
    public void EveryMessageModelOfTheFixturesNamesItsMessage()
    {
        // Every model message and every set with parameters conforms under its declared name, whatever suffix its type takes; a
        // set without parameters does not.
        var fixtures = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration");
        var inputs = Directory.GetFiles(fixtures, "*.gess")
            // These two build on the schemas of open.gess.
            .Select(path => Path.GetFileName(path) is "opencontent.gess" or "openwire.gess" ? new[] { Path.Combine(fixtures, "open.gess"), path } : [path]).Concat(Directory.GetDirectories(fixtures).Select(folder => Directory.GetFiles(folder, "*.gess"))).ToList();
        var csharp = new System.Text.RegularExpressions.Regex("The model of the message (set )?<c>(\\w+)</c>: (its parameters)?(?:(?!sealed class)[\\s\\S])*sealed class \\w+ : ([^\\n]*)\\n(?:(?!\\n    }\\n)[\\s\\S])*");
        var swift = new System.Text.RegularExpressions.Regex("The model of the message (set )?`(\\w+)`: (its parameters)?[^\\n]*\\n(?:[^\\n]*\\n)??public struct \\w+: ([^\\n]*) \\{\\n(?:(?!\\n}\\n)[\\s\\S])*");
        var named = 0;
        foreach (var files in inputs)
        {
            var sources = files.Order(StringComparer.Ordinal).Select(path => new GesSchemaSource(Path.GetFileName(path), File.ReadAllText(path))).ToArray();
            var set = GesSchemaSet.Parse(sources);
            var groups = sources.SelectMany(source => System.Text.RegularExpressions.Regex.Matches(source.Text, @"\bmodel\((\w+)\)").Select(match => match.Groups[1].Value)).Append("default").Distinct();
            foreach (var group in groups)
            {
                var roots = GesSchemaGenerator.ModelRoots(set, group);
                if (roots.Count == 0) continue;
                foreach (var (language, pattern, conformance, name) in new[]
                         {
                             (GesSchemaLanguage.CSharp, csharp, "IGesMessageModel", "const string MessageName = "),
                             (GesSchemaLanguage.Swift, swift, "GesMessageModel", "static let messageName = ")
                         })
                {
                    var text = GesSchemaGenerator.GenerateModels(set, roots, new GesSchemaGenerateOptions { Language = language, MessageSuffix = "Message" });
                    foreach (System.Text.RegularExpressions.Match match in pattern.Matches(text))
                    {
                        var expected = !match.Groups[1].Success || match.Groups[3].Success;
                        var what = $"{files[0]} {group} {language} {match.Groups[2].Value}";
                        Assert.AreEqual(expected, match.Groups[4].Value.EndsWith(", " + conformance, StringComparison.Ordinal), what);
                        Assert.AreEqual(expected, match.Value.Contains($"{name}\"{match.Groups[2].Value}\"", StringComparison.Ordinal), what);
                        if (expected) named++;
                    }

                    Assert.HasCount(pattern.Matches(text).Count, System.Text.RegularExpressions.Regex.Matches(text, "The model of the message (?:set )?[<`]"), files[0]);
                }
            }
        }

        Assert.IsGreaterThan(20, named);
    }

    [TestMethod]
    public void SharedTypesAreGeneratedOnce()
    {
        const string source = "schema :Inner as {\n  a: :Boolean\n}\nschema :A as {\n  i: :Inner\n}\nschema :B as {\n  i: :Inner\n}\n";
        var text = GesSchemaGenerator.Generate(GesSchemaSet.Parse(source), ["A", "B"], new GesSchemaParameters(), new GesSchemaGenerateOptions());
        Assert.HasCount(2, text.Split("partial struct Inner"));
        StringAssert.Contains(text, "from the roots A, B.");
        StringAssert.Contains(text, "\"i.a\",");
    }
    [TestMethod]
    public void SplitOutputPlacesAMessageSetInItsOwnFileBesideASchemaOfTheSameName()
    {
        var set = GesSchemaSet.Parse(
            new GesSchemaSource("order.gess", "schema :Order as {\n  on: :Boolean\n}\n"),
            new GesSchemaSource("commands.gess", "message Go()\nmessages Order as (Go)\n"));
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
        {
            var extension = language == GesSchemaLanguage.Swift ? ".swift" : ".g.cs";
            var options = new GesSchemaGenerateOptions { Language = language, Namespace = "Game.Wire", Split = GesSchemaSplit.File };
            var files = GesSchemaGenerator.GenerateFiles(set, ["Order()"], new GesSchemaParameters(), options);
            Assert.AreEqual("Game.Wire.commands" + extension, files[0].Path);
            Assert.IsFalse(files.Any(file => file.Path.Contains("order", StringComparison.Ordinal)));
        }
    }

    [TestMethod]
    public void SplitOutputPlacesEachDeclarationInTheFileOfItsDeclaration()
    {
        var set = GesSchemaSet.Parse(
            new GesSchemaSource("maps/world.gess", "tags :Side as (#left, #right)\nschema :World as {\n  bot: :Bot\n  side: :Side\n}\n"),
            new GesSchemaSource("bots.gess", "schema :Bot as {\n  names: :List(:Text max 4) max 2\n}\n"));
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
        {
            var extension = language == GesSchemaLanguage.Swift ? ".swift" : ".g.cs";
            var options = new GesSchemaGenerateOptions { Language = language, Namespace = "Game.Wire", Values = true, Split = GesSchemaSplit.Schema };
            var files = GesSchemaGenerator.GenerateFiles(set, ["World"], new GesSchemaParameters(), options);
            CollectionAssert.AreEqual(new[] { "Game.Wire.Bot", "Game.Wire.Side", "Game.Wire.World", "_Game.Wire", ".ges-generated" },
                files.Select(file => file.Path.Replace(extension, "", StringComparison.Ordinal).Replace(".json", "", StringComparison.Ordinal)).ToArray());
            StringAssert.Contains(files[0].Text, "NamesItem");
            Assert.IsFalse(files[2].Text.Contains("NamesItem", StringComparison.Ordinal));
            StringAssert.Contains(files[3].Text, "__GesSchemas");
            StringAssert.Contains(files[4].Text, "\"split\": \"schema\"");
            StringAssert.Contains(files[4].Text, "\"files\": [\n    \"Game.Wire.Bot" + extension);
            options.Split = GesSchemaSplit.File;
            files = GesSchemaGenerator.GenerateFiles(set, ["World"], new GesSchemaParameters(), options);
            CollectionAssert.AreEqual(new[] { "Game.Wire.bots" + extension, "Game.Wire.world" + extension, "_Game.Wire" + extension, ".ges-generated.json" }, files.Select(file => file.Path).ToArray());
            StringAssert.Contains(files[1].Text, "Side");
        }

        var swift = GesSchemaGenerator.GenerateFiles(set, ["World"], new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift, Namespace = "Game.Wire", Split = GesSchemaSplit.Schema });
        StringAssert.Contains(swift[0].Text, "extension Game.Wire {\n");
        StringAssert.Contains(swift[3].Text, "public enum Game {\n    /// The namespace `Wire` of generated schema types.\n    public enum Wire {}\n}\n");
        Assert.IsFalse(swift[0].Text.Contains("from the root", StringComparison.Ordinal));
    }

    [TestMethod]
    public void SplitOutputPlacesAHandleTypeInTheFileOfItsDeclaration()
    {
        var set = GesSchemaSet.Parse(
            new GesSchemaSource("states.gess", "schema :Composition as { name: :Text max 4 }\n"),
            new GesSchemaSource("handles.gess", "handle @Unit of :Composition with id :Text max 4 versioned by hash(#ges)\n"),
            new GesSchemaSource("commands.gess", "model schema :Move as { unit: @Unit, units: :List(@Unit~) max 2 }\n"));
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
        {
            var extension = language == GesSchemaLanguage.Swift ? ".swift" : ".g.cs";
            var options = new GesSchemaGenerateOptions { Language = language, Namespace = "Game.Net", Split = GesSchemaSplit.File };
            // Swift wire code declares its namespace enums in the shared file.
            var shared = language == GesSchemaLanguage.Swift ? new[] { "_Game.Net" + extension } : [];
            var wire = GesSchemaGenerator.GenerateFiles(set, ["Move"], new GesSchemaParameters(), options);
            CollectionAssert.AreEqual(new[] { "Game.Net.commands" + extension, "Game.Net.handles" + extension }.Concat(shared).Append(".ges-generated.json").ToArray(), wire.Select(file => file.Path).ToArray());
            StringAssert.Contains(wire[1].Text, " UnitHandle");
            Assert.IsFalse(wire[0].Text.Contains("struct UnitHandle", StringComparison.Ordinal));
            var models = GesSchemaGenerator.GenerateModelFiles(set, ["Move"], options);
            CollectionAssert.AreEqual(new[] { "Game.Net.commands", "Game.Net.handles", "_Game.Net", ".ges-generated" },
                models.Select(file => file.Path.Replace(extension, "", StringComparison.Ordinal).Replace(".json", "", StringComparison.Ordinal)).ToArray());
            StringAssert.Contains(models[1].Text, " UnitHandle");
            options.Split = GesSchemaSplit.Schema;
            CollectionAssert.AreEqual(new[] { "Game.Net.Move" + extension, "Game.Net.UnitHandle" + extension }.Concat(shared).Append(".ges-generated.json").ToArray(),
                GesSchemaGenerator.GenerateFiles(set, ["Move"], new GesSchemaParameters(), options).Select(file => file.Path).ToArray());
            CollectionAssert.AreEqual(new[] { "Game.Net.Move", "Game.Net.UnitHandle", "_Game.Net", ".ges-generated" },
                GesSchemaGenerator.GenerateModelFiles(set, ["Move"], options).Select(file => file.Path.Replace(extension, "", StringComparison.Ordinal).Replace(".json", "", StringComparison.Ordinal)).ToArray());
        }
    }

    [TestMethod]
    public void HandlesWithAPartCheckTheirFormOnlyWithAVersion()
    {
        // `@Log:3/7` reads as attached, so a keyed handle with a part but without a version must still convert.
        var set = GesSchemaSet.Parse(
            "schema :Note as { text: :Text max 16 }\nhandle @Drone with id :Number integer between 0 and 9 versioned by revision\n" +
            "handle @Log of :Note keyed by @Drone with part :Number integer between 0 and 9 versioned by revision\n" +
            "handle @Slot of :Note attached to @Drone with part :Number integer between 0 and 9\nmodel schema :Move as { log: @Log~, slot: @Slot~ }\n");
        var csharp = GesSchemaGenerator.GenerateModels(set, ["Move"], new GesSchemaGenerateOptions { Language = GesSchemaLanguage.CSharp });
        StringAssert.Contains(csharp, "|| !handle.HasPart || (handle.HasVersion && !handle.IsKeyed)) return false;");
        StringAssert.Contains(csharp, "|| !handle.HasPart || (handle.HasVersion && handle.IsKeyed)) return false;");
        var swift = GesSchemaGenerator.GenerateModels(set, ["Move"], new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift });
        StringAssert.Contains(swift, ", handle.hasPart, !handle.hasVersion || handle.isKeyed else { return nil }");
        StringAssert.Contains(swift, ", handle.hasPart, !handle.hasVersion || !handle.isKeyed else { return nil }");
    }

    [TestMethod]
    public void HandleFieldsReachTheirHandleTypesButNotTheirStates()
    {
        var set = GesSchemaSet.Parse(
            "schema :Composition as { name: :Text max 4 }\nschema :Source as { text: :Text }\n" +
            "handle @Unit of :Composition with id :Text max 4 versioned by hash(#ges)\n" +
            "handle @Repository of :Source with id :Text max 4 versioned by hash(#sha1)\n" +
            "handle @UnitFile of :Composition attached to @Repository with part :Text max 8\n" +
            "model schema :Move as { unit: @Unit~, parts: :List(@Unit) max 2, file: @UnitFile~ | :Nothing }\n" +
            "model schema :Stock as { move: :Move, unit: :Composition }\n");
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
        {
            var extension = language == GesSchemaLanguage.Swift ? ".swift" : ".g.cs";
            var options = new GesSchemaGenerateOptions { Language = language, Namespace = "Game.Net", Split = GesSchemaSplit.Schema };
            string[] Types(params string[] roots) => [.. GesSchemaGenerator.GenerateModelFiles(set, roots, options).Select(file => file.Path.Replace(extension, "", StringComparison.Ordinal))];

            // An attached type brings its root's handle type, which it holds, and neither handle brings its state.
            CollectionAssert.AreEqual(new[] { "Game.Net.Move", "Game.Net.RepositoryHandle", "Game.Net.UnitFileHandle", "Game.Net.UnitHandle", "_Game.Net", ".ges-generated.json" }, Types("Move"));
            // A state that a root reaches otherwise is a model type; a state of no reached field stays out.
            CollectionAssert.AreEqual(new[] { "Game.Net.Composition", "Game.Net.Move", "Game.Net.RepositoryHandle", "Game.Net.Stock", "Game.Net.UnitFileHandle", "Game.Net.UnitHandle", "_Game.Net", ".ges-generated.json" }, Types("Stock"));
        }
    }

    [TestMethod]
    public void SplitOutputRejectsMismatchedRequestsAndCollidingFileNames()
    {
        var set = GesSchemaSet.Parse("schema :S as {\n  on: :Boolean\n}\n");
        var split = new GesSchemaGenerateOptions { Split = GesSchemaSplit.Schema };
        Assert.AreEqual("generate.usage", Code(() => GesSchemaGenerator.Generate(set, ["S"], new GesSchemaParameters(), split)));
        Assert.AreEqual("generate.usage", Code(() => GesSchemaGenerator.GenerateModels(set, ["S"], split)));
        Assert.AreEqual("generate.usage", Code(() => GesSchemaGenerator.GenerateFiles(set, ["S"], new GesSchemaParameters(), new GesSchemaGenerateOptions())));
        Assert.AreEqual("generate.usage", Code(() => GesSchemaGenerator.GenerateModelFiles(set, ["S"], new GesSchemaGenerateOptions())));
        var cases = GesSchemaSet.Parse("schema :Ab as {\n  b: :AB\n}\nschema :AB as {\n  on: :Boolean\n}\n");
        Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateFiles(cases, ["Ab"], new GesSchemaParameters(), split)));
        var sources = GesSchemaSet.Parse(new GesSchemaSource("a/s.gess", "schema :A as {\n  b: :B\n}\n"), new GesSchemaSource("b/s.gess", "schema :B as {\n  on: :Boolean\n}\n"));
        Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModelFiles(sources, ["A"], new GesSchemaGenerateOptions { Split = GesSchemaSplit.File })));
        Assert.HasCount(4, GesSchemaGenerator.GenerateModelFiles(sources, ["A"], new GesSchemaGenerateOptions { Split = GesSchemaSplit.Schema }));
    }

    [TestMethod]
    public void NestedTypesMustNotHideTopLevelTypes()
    {
        var set = GesSchemaSet.Parse("tags :ModeTag as (#p, #q, #r)\nschema :SlotsItem as {\n  a: :Boolean\n}\nschema :Squad as {\n  mode: :Tag(#a, #b)\n  other: :ModeTag\n}\n"
            + "schema :Crew as {\n  slots: :List(:Text max 4 | :Number integer between 0 and 3) max 3\n  spare: :SlotsItem\n}\n");
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
        {
            var options = new GesSchemaGenerateOptions { Language = language };
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.Generate(set, ["Squad"], new GesSchemaParameters(), options)));
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.Generate(set, ["Crew"], new GesSchemaParameters(), options)));
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(set, ["Squad"], options)));
        }
    }

    [TestMethod]
    public void TypesMustNotTakeNamesThatGeneratedCodeUses()
    {
        var swift = new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift };
        var csharp = new GesSchemaGenerateOptions();
        foreach (var name in new[] { "String", "Int", "Protocol", "Swift", "Hasher", "UInt16" })
        {
            var set = GesSchemaSet.Parse($"schema :{name} as {{\n  on: :Boolean\n}}\n");
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.Generate(set, [name], new GesSchemaParameters(), swift)));
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(set, [name], swift)));
            GesSchemaGenerator.Generate(set, [name], new GesSchemaParameters(), csharp);
        }

        // Only GES's own schemas may declare such a name at all (schema.reservedName); the generator still keeps them off the
        // runtime's names.
        var runtime = GesSchemaSet.ParseBuiltin(new GesSchemaSource("schema.gess", "schema :GesValue as {\n  on: :Boolean\n}\n"));
        foreach (var options in new[] { csharp, swift })
        {
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.Generate(runtime, ["GesValue"], new GesSchemaParameters(), options)));
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(runtime, ["GesValue"], options)));
        }

        var member = GesSchemaSet.Parse("schema :S as {\n  gesValue: :Boolean\n  gesture: :Boolean\n}\n");
        Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.Generate(member, ["S"], new GesSchemaParameters(), csharp)));
        GesSchemaGenerator.Generate(GesSchemaSet.Parse("schema :Gesture as {\n  gesture: :Boolean\n}\n"), ["Gesture"], new GesSchemaParameters(), csharp);
    }

    [TestMethod]
    public void TheRuntimeNamesCoverTheCheckedInGeneratedCode()
    {
        // Every runtime type that checked-in generated code names without qualification, in every language, is a name that
        // no generated type may take, while GES's own schemas take every other name of the reserved prefix.
        var names = new SortedSet<string>(StringComparer.Ordinal);
        string[] folders =
        [
            Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated"),
            Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated"),
            Path.Combine(TestRepositoryPaths.Root, "implementation", "typescript", "Generated"),
            Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Tool", "src", "Generated"),
            Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptTool", "Sources", "GameEventScriptTool", "Generated")
        ];
        // A name after `:` is a schema type of an embedded source.
        var identifier = new System.Text.RegularExpressions.Regex(@"(?<![A-Za-z0-9_.:])I?Ges[A-Z][A-Za-z0-9_]*");
        var declared = new System.Text.RegularExpressions.Regex(@"\b(?:class|struct|enum|interface|protocol|typealias|type)\s+(I?Ges[A-Z][A-Za-z0-9_]*)");
        var texts = new List<string>();
        foreach (var folder in folders)
            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                if (Path.GetExtension(path) is ".cs" or ".swift" or ".ts") texts.Add(File.ReadAllText(path));
        // The types that generated code declares itself, such as those of the build schema, and the names it derives from
        // them, such as their field lists, are no runtime names.
        var own = new List<string>();
        foreach (var text in texts)
            foreach (System.Text.RegularExpressions.Match match in declared.Matches(text)) own.Add(match.Groups[1].Value);
        foreach (var text in texts)
            foreach (System.Text.RegularExpressions.Match match in identifier.Matches(text))
                if (!own.Exists(name => match.Value.StartsWith(name, StringComparison.Ordinal))) names.Add(match.Value);

        Assert.IsTrue(names.Contains("GesValue") && names.Contains("IGesModel"), string.Join(", ", names));
        var free = new List<string>();
        foreach (var name in names)
        {
            var set = GesSchemaSet.ParseBuiltin(new GesSchemaSource("schema.gess", $"schema :{name} as {{\n  on: :Boolean\n}}\n"));
            foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift, GesSchemaLanguage.TypeScript })
            {
                try
                {
                    GesSchemaGenerator.Generate(set, [name], new GesSchemaParameters(), new GesSchemaGenerateOptions { Language = language });
                    free.Add($"{name} ({language})");
                }
                catch (GesGeneratorException exception) when (exception.Code == "generate.nameCollision")
                {
                }
            }
        }

        Assert.IsEmpty(free, "Add these names to the runtime names of the generator: " + string.Join(", ", free));

        // A name of the prefix that no generated code uses stays free for GES's own schemas.
        var builtin = GesSchemaSet.ParseBuiltin(new GesSchemaSource("schema.gess", "schema :GesBuild as {\n  on: :Boolean\n}\n"));
        StringAssert.Contains(GesSchemaGenerator.GenerateModels(builtin, ["GesBuild"], new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift, Documents = true }), "try GesSchemaSet(builtinSources: [");
        StringAssert.Contains(GesSchemaGenerator.GenerateModels(builtin, ["GesBuild"], new GesSchemaGenerateOptions { Documents = true }), "GesSchemaSet.ParseBuiltin(");
        Assert.AreEqual("schema.reservedName", Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaSet.Parse("schema :GesBuild as {\n  on: :Boolean\n}\n")).Code);
    }

    [TestMethod]
    public void SwiftModelsReserveTheHashableMembers()
    {
        foreach (var field in new[] { "hashValue", "hash" })
        {
            var set = GesSchemaSet.Parse($"schema :Unit as {{\n  {field}: :Number integer between 0 and 9\n}}\n");
            Assert.AreEqual("generate.nameCollision", Code(() => GesSchemaGenerator.GenerateModels(set, ["Unit"], new GesSchemaGenerateOptions { Language = GesSchemaLanguage.Swift })));
            GesSchemaGenerator.GenerateModels(set, ["Unit"], new GesSchemaGenerateOptions());
        }
    }

    [TestMethod]
    public void ManifestNamesTheValueConversionsThatDocumentsInclude()
    {
        var set = GesSchemaSet.Parse("schema :S as {\n  on: :Boolean\n}\n");
        var documents = GesSchemaGenerator.GenerateModelFiles(set, ["S"], new GesSchemaGenerateOptions { Split = GesSchemaSplit.Schema, Documents = true });
        var both = GesSchemaGenerator.GenerateModelFiles(set, ["S"], new GesSchemaGenerateOptions { Split = GesSchemaSplit.Schema, Documents = true, Values = true });
        Assert.HasCount(both.Count, documents);
        for (var index = 0; index < both.Count; index++) Assert.AreEqual(both[index].Text, documents[index].Text, both[index].Path);
        StringAssert.Contains(documents[^1].Text, "\"values\": true");
    }

    // Generated code follows the contract alone: the fields of `extend schema` blocks give no member, though the sources a C# or Swift
    // model embeds hold the blocks, and `open` changes neither TypeScript models nor wire code. Wire code for a root that reaches
    // added fields has nothing to write them with and is refused, as binding the root is.
    [TestMethod]
    public void AddedFieldsStayOutOfGeneratedCode()
    {
        const string contract = "schema :Heat as { limit: :Number integer between 0 and 100 }\nschema :Unit as { name: :Text max 16, heat: :Heat }\nschema :Trip as { unit: @Unit }\nhandle @Unit of :Unit with id :Text max 16\n";
        const string added = "schema :Kit as { charges: :Number }\nextend schema :Heat with { kit: :Kit optional }\n";
        var plain = GesSchemaSet.Parse(new GesSchemaSource("contract.gess", contract));
        var open = GesSchemaSet.Parse(new GesSchemaSource("contract.gess", "open " + contract));
        var extended = GesSchemaSet.Parse(new GesSchemaSource("contract.gess", "open " + contract), new GesSchemaSource("kit.gess", added));
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift, GesSchemaLanguage.TypeScript })
        {
            var model = GesSchemaGenerator.GenerateModels(open, ["Unit"], new() { Language = language });
            Assert.AreEqual(model, GesSchemaGenerator.GenerateModels(extended, ["Unit"], new() { Language = language }));
            Assert.AreEqual(language == GesSchemaLanguage.TypeScript, model == GesSchemaGenerator.GenerateModels(plain, ["Unit"], new() { Language = language }));
            Assert.AreEqual(GesSchemaGenerator.Generate(plain, ["Trip"], new(), new() { Language = language }), GesSchemaGenerator.Generate(extended, ["Trip"], new(), new() { Language = language }));
            var refused = Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaGenerator.Generate(extended, ["Unit"], new(), new() { Language = language }));
            Assert.AreEqual("kit.gess(2,1) schema.notEncodable", $"{refused.SourceName}({refused.Line},{refused.Column}) {refused.Code}");
        }

        Assert.AreEqual(GesSchemaGenerator.ModelLayout(open, ["Unit"]), GesSchemaGenerator.ModelLayout(extended, ["Unit"]));
        Assert.AreNotEqual(GesSchemaGenerator.ModelLayout(plain, ["Unit"]), GesSchemaGenerator.ModelLayout(open, ["Unit"]));
        // The wire layout marks the open schema, so that an encoder over it refuses a field without an encoding.
        Assert.AreEqual(1, GesSchemaGenerator.Layout(open, ["Unit"], new()).Split("\"open\": true").Length - 1);
        Assert.AreEqual(GesSchemaGenerator.Layout(plain, ["Trip"], new()), GesSchemaGenerator.Layout(extended, ["Trip"], new()));
        Assert.AreEqual("schema.notEncodable", Assert.ThrowsExactly<GesSchemaException>(() => GesSchemaGenerator.Layout(extended, ["Unit"], new())).Code);
    }
}
