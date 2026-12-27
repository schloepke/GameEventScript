// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Content = GameEventScript.Tests.Generator.Open.Content;
using Full = GameEventScript.Tests.Generator.Open.Full;
using Model = GameEventScript.Tests.Generator.Open.Model;
using Wire = GameEventScript.Tests.Generator.Open.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/open.gess: models of open schemas, whose AddedFields keep what the
// schemas of a further source add, read and written with a set built on theirs (specs/Schemas.md#added-fields).
[TestClass]
public sealed class GesOpenGeneratedCodeTests
{
    private const string Kit = "repairKit: [charges: 5, extras: [note: 'spare']]";

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", name));

    private static readonly GesSchemaSet Contract = GesSchemaSet.Parse(new GesSchemaSource("open.gess", Fixture("open.gess")));

    private static readonly GesSchemaSet Extended = GesSchemaSet.Extend(Contract, new GesSchemaSource("opencontent.gess", Fixture("opencontent.gess")));

    private static readonly string StoreText = $":Store(@Composition)\nraft: [name: 'Raft', components: [slots: 3], spares: []]\n"
        + $"tug: [name: 'Tug', components: [heat: [limit: 40], {Kit}, mode: #slow], spares: [[slots: 1], [repairKit: [:]]], "
        + "part: [slots: 4, zone: [lower: :Point(0m, 0m), upper: :Point(2m, 1m)]], extras: [note: 'red']]\n";

    private static Model.CompositionStore Store(GesSchemaSet schemas) => Model.CompositionStore.Read([new GesStoreRoot("content", "compositions.gesd")], new Files(StoreText), schemas);

    private static GesValue Field(GesDataMap added, string name) => added.Get(name) ?? throw new AssertFailedException($"No added field {name} in {added}.");

    private static GesDataMap Added(params (string Name, GesValue Value)[] fields)
        => GesDataMap.FromValue(GesValue.GesMap(Array.ConvertAll(fields, field => field.Name), Array.ConvertAll(fields, field => field.Value)))!.Value;

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var roots = GesSchemaGenerator.ModelRoots(Contract, "open");
        GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space) => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Stores = true, Bindings = true };
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "OpenModel.g.cs")), GesSchemaGenerator.GenerateModels(Contract, roots, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Open.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "OpenModel.swift")), GesSchemaGenerator.GenerateModels(Contract, roots, Options(GesSchemaLanguage.Swift, "OpenModel")));
    }

    // What a server does: the contract's generated store, read with the content's schemas.
    [TestMethod]
    public void AStoreReadWithAnExtendedSetKeepsAddedFieldsAtAnyDepth()
    {
        var store = Store(Extended);
        Assert.AreSame(Extended.HandleType("Composition"), store.Store.Type);
        var tug = store["tug"]!.Value;
        var kit = Field(tug.Components.AddedFields, "repairKit");
        Assert.AreEqual("RepairKit", kit.CustomTypeName);
        Assert.AreEqual(5, kit.AsMap()!.Get("charges")!.Value.AsInteger());
        Assert.AreEqual("Extras", kit.AsMap()!.Get("extras")!.Value.CustomTypeName);
        Assert.AreEqual("slow", Field(tug.Components.AddedFields, "mode").AsText());
        Assert.AreEqual(2, tug.Components.AddedFields.Length);
        Assert.AreEqual(40, tug.Components.Heat!.Limit);

        // Defaults are filled in, in a List as well; a component without added fields has none.
        Assert.AreEqual(0, tug.Spares[0].AddedFields.Length);
        Assert.AreEqual(3, Field(tug.Spares[1].AddedFields, "repairKit").AsMap()!.Get("charges")!.Value.AsInteger());
        // In a union, a Map that names no schema is the first alternative it fits, and a spatial value stays one.
        var part = (Model.Composition.PartAlternative.Components)tug.Part!;
        Assert.AreEqual(new GesBox(new GesPoint(0, 0), new GesPoint(2, 1)), GesBox.FromValue(Field(part.Value.AddedFields, "zone"), GesQuantityUnit.UnitMeter));
        // An open schema without fields of its own.
        Assert.AreEqual("red", Field(tug.Extras!.AddedFields, "note").AsText());
        Assert.AreEqual(0, store["raft"]!.Value.Components.AddedFields.Length);

        // The entries make the same store again, but not without the set.
        var entries = store.Entries.Select(entry => (entry.Handle, entry.Value)).ToArray();
        Assert.AreEqual(store.Print(), Model.CompositionStore.Create(entries, Extended).Print());
        Assert.ThrowsExactly<ArgumentException>(() => Model.CompositionStore.Create(entries));
        Assert.ThrowsExactly<GesStoreException>(() => Model.CompositionStore.Read([new GesStoreRoot("content", "compositions.gesd")], new Files(StoreText)));

        // A projection that takes the open field keeps its added fields.
        Assert.AreEqual(tug.Components, Model.CompositionView.From(tug).Components);
        Assert.AreEqual(2, Model.CompositionView.FromGesValue(Model.CompositionView.From(tug).ToGesValue()).Components.AddedFields.Length);
    }

    // What an editor does: a document and the content's schemas arrive as Text, and the changed document goes back.
    [TestMethod]
    public void ADocumentReadWithTheSetComesBackChanged()
    {
        var text = ":Schema(:Composition)\n" + $"name: 'Tug'\ncomponents: [slots: 3, {Kit}]\nspares: []\n";
        var composition = Model.Composition.FromDocument(text, Extended);
        Assert.AreEqual(3, composition.Components.Slots);
        composition.Name = "Tug II";
        composition.Components.Slots = 4;
        // An editor writes a component as a Map or Record of its schema; the reader fills in the rest.
        composition.Components.AddedFields = Added(("repairKit", GesValue.GesRecord("RepairKit", ["charges"], [GesValue.GesInteger(1)])), ("mode", GesValue.GesTag("fast")));
        var changed = composition.ToDocument(schemas: Extended);
        var back = Model.Composition.FromDocument(changed, Extended);
        Assert.AreEqual("Tug II", back.Name);
        Assert.AreEqual(4, back.Components.Slots);
        Assert.AreEqual(composition, back, changed);
        Assert.AreEqual(changed, back.ToDocument(schemas: Extended));

        // The document type reads with the set as well.
        Assert.AreEqual(back, ((Model.Document.Composition)Model.Document.FromDocument(changed, Extended)).Value);

        // Without the set neither direction loses the field: both fail.
        Assert.AreEqual("document.unknownField", Assert.ThrowsExactly<GesDocumentException>(() => Model.Composition.FromDocument(changed)).Code);
        Assert.ThrowsExactly<ArgumentException>(() => composition.ToDocument());
        // A plain document needs no set, and gives the same model with one.
        var plain = ":Schema(:Composition)\nname: 'Raft'\ncomponents: [:]\nspares: []\n";
        Assert.AreEqual(Model.Composition.FromDocument(plain), Model.Composition.FromDocument(plain, Extended));
        Assert.AreEqual(Model.Composition.FromDocument(plain).ToDocument(), Model.Composition.FromDocument(plain).ToDocument(schemas: Extended));
    }

    [TestMethod]
    public void ASetThatDeclaresTheTypeDifferentlyIsAUsageError()
    {
        var other = GesSchemaSet.Parse(new GesSchemaSource("open.gess", Fixture("open.gess").Replace("max 32", "max 33", StringComparison.Ordinal)));
        var none = GesSchemaSet.Parse(new GesSchemaSource("other.gess", "schema :Other as { }"));
        foreach (var set in new[] { other, none })
        {
            var document = Assert.ThrowsExactly<ArgumentException>(() => Model.Composition.FromDocument(":Schema(:Composition)\nname: 'a'\ncomponents: [:]\nspares: []\n", set));
            StringAssert.Contains(document.Message, ":Composition");
            Assert.ThrowsExactly<ArgumentException>(() => new Model.Composition().ToDocument(schemas: set));
            Assert.ThrowsExactly<ArgumentException>(() => Model.Document.FromDocument(":Schema(:Composition)\nname: 'a'\ncomponents: [:]\nspares: []\n", set));
        }

        StringAssert.Contains(Assert.ThrowsExactly<ArgumentException>(() => Store(none)).Message, "@Composition");
        StringAssert.Contains(Assert.ThrowsExactly<ArgumentException>(() => Model.CompositionStore.Create([], none)).Message, "@Composition");
    }

    [TestMethod]
    public void ValuesKeepAddedFieldsAndAreLazyOnlyWithoutThem()
    {
        var plain = new Model.Components(new Model.Heat(1), 3, null);
        Assert.IsNotNull(plain.ToGesValue().RecordSource);
        var components = new Model.Components(new Model.Heat(1), 3, null, Added(("tow", GesValue.GesInteger(2))));
        var value = components.ToGesValue();
        Assert.IsNull(value.RecordSource);
        Assert.AreEqual(2, value.AsMap()!.Get("tow")!.Value.AsInteger());
        Assert.AreEqual(5, value.AsMap()!.Get("room")!.Value.AsNumber());
        Assert.IsNull(components.ToStoredValue().AsMap()!.Get("room"));

        // The computed field of the read value is known, so only the added one is kept, from a Record and from a Map.
        Assert.AreEqual(components, Model.Components.FromGesValue(value));
        Assert.AreEqual(components, Model.Components.FromGesValue(GesValue.GesMap(value.AsMap()!)));
        Assert.AreEqual(components.GetHashCode(), Model.Components.FromGesValue(value).GetHashCode());
        Assert.AreNotEqual(plain, components);

        // Whatever holds the record holds the field.
        var composition = new Model.Composition("a", components, [components, plain], new Model.Composition.PartAlternative.Components(components), null);
        Assert.AreEqual(composition, Model.Composition.FromGesValue(composition.ToGesValue()));
        Assert.AreEqual(composition, Model.Composition.FromGesValue(composition.ToStoredValue()));
        var equip = new Model.Equip(components, 1);
        Assert.AreEqual(equip, Model.Equip.FromMessage(equip.ToMessage()));
        Assert.AreEqual(components, ((Model.Orders.Case.Equip)Model.Orders.FromMessage(equip.ToMessage()).Message).Value.Components);
        Assert.AreEqual(components, Model.Components.FromExternalValue(components.ToExternalValue()));

        // A field that holds nothing is absent, and a closed neighbour takes none.
        Assert.AreEqual(plain, Model.Components.FromGesValue(GesValue.GesRecord("Components", ["heat", "slots", "tow"], [new Model.Heat(1).ToGesValue(), GesValue.GesInteger(3), GesValue.GesNothing()])));
        Assert.AreEqual(new Model.Heat(1), Model.Heat.FromGesValue(GesValue.GesRecord("Heat", ["limit", "tow"], [GesValue.GesInteger(1), GesValue.GesInteger(3)])));
        // Added fields of a union alternative without a type name: the closed schema fits first when it knows every field.
        Assert.IsInstanceOfType<Model.Composition.PartAlternative.Heat>(Model.Composition.FromGesValue(Raw("limit")).Part);
        Assert.IsInstanceOfType<Model.Composition.PartAlternative.Components>(Model.Composition.FromGesValue(Raw("slots", "tow")).Part);
    }

    private static GesValue Raw(params string[] keys) => GesValue.GesMap(["name", "components", "spares", "part"], [
        GesValue.GesText("a"), GesValue.GesMap([], []), GesValue.GesList([]), GesValue.GesMap(keys, keys.Select(_ => GesValue.GesInteger(1)).ToArray())]);

    [TestMethod]
    [DataRow("slots")]
    [DataRow("room")]
    public void AnAddedFieldCannotTakeTheNameOfADeclaredOne(string name)
    {
        var components = new Model.Components(null, 3, null, Added((name, GesValue.GesInteger(2))));
        Assert.Contains("'" + name + "'", Assert.ThrowsExactly<InvalidOperationException>(() => components.ToGesValue()).Message);
        Assert.ThrowsExactly<InvalidOperationException>(() => new Model.Composition("a", components, [], null, null).ToStoredValue());
    }

    // Generated code whose own sources hold the blocks knows their fields without a given set.
    [TestMethod]
    public void EmbeddedBlocksAreKnownWithoutAGivenSet()
    {
        var store = Content.CompositionStore.Read([new GesStoreRoot("content", "compositions.gesd")], new Files(StoreText));
        var tug = store["tug"]!.Value;
        Assert.AreEqual(5, Field(tug.Components.AddedFields, "repairKit").AsMap()!.Get("charges")!.Value.AsInteger());
        Assert.AreEqual(store.Print(), Content.CompositionStore.Create(store.Entries.Select(entry => (entry.Handle, entry.Value))).Print());
        Assert.AreEqual(tug, Content.Composition.FromDocument(tug.ToDocument()));
        Assert.AreEqual(Store(Extended).Print(), store.Print());
        // A plain set lacks them, but is no other contract.
        Assert.AreEqual("document.unknownField", Assert.ThrowsExactly<GesDocumentException>(() => Content.Composition.FromDocument(tug.ToDocument(), Contract)).Code);
    }

    // Added fields have no encoding: a wire record refuses a model that holds one and writes any other as before.
    [TestMethod]
    public void WireRecordsRefuseAddedFields()
    {
        var added = Added(("tow", GesValue.GesInteger(2)));
        var composition = new Full.Composition("a", new Full.Components(null, 3, null), [new Full.Components(null, 1, null)], null, new Full.Extras());
        var wire = new Wire.Composition();
        wire.CopyFrom(composition);
        Assert.AreEqual(composition, wire.ToModel());

        composition.Spares.Add(new Full.Components(null, 2, null, added));
        var refused = Assert.ThrowsExactly<GesWireException>(() => wire.CopyFrom(composition));
        Assert.AreEqual(GesWireException.TypeMismatch, refused.Code);
        Assert.Contains("tow", refused.Path);
        composition.Spares.RemoveAt(1);
        composition.Extras!.AddedFields = added;
        Assert.ThrowsExactly<GesWireException>(() => wire.CopyFrom(composition));
        Assert.ThrowsExactly<GesWireException>(() => new Wire.Equip().CopyFrom(new Full.Equip(new Full.Components(null, 2, null, added), 1)));
        // The value path as well.
        var buffer = new byte[4096];
        composition.Extras = null;
        composition.Components.AddedFields = added;
        Assert.AreEqual("components.tow", Assert.ThrowsExactly<GesWireException>(() => GesSchemaValues.Encode(Contract.Schema("Composition").Bind(), composition.ToGesValue(), buffer)).Path);
    }

    private const string Script = """
        module main
        on Read(composition as @Composition) {
          emit Out(value: composition.components.repairKit as :Text)
          emit Out(value: composition.components.repairKit.used as :Text)
          emit Out(value: composition.components.room as :Text)
        }
        """;

    // A host takes the handle type of the extended set, for the generated store and for a resolver that answers models.
    [TestMethod]
    public void AHostReadsAddedFieldsThroughTheExtendedHandleType()
    {
        var store = Store(Extended);
        string[] expected = [":Record(\"RepairKit\", [charges: 5, extras: :Record(\"Extras\", [note: \"spare\"]), used: 4])", "4", "6"];
        var (seen, codes) = Run(store, Extended);
        Assert.IsEmpty(codes, string.Join("|", codes));
        CollectionAssert.AreEqual(expected, seen, string.Join("|", seen));

        // A model a resolver gives: what its added fields hold is checked and normalized, here a Map without the computed field.
        var tug = store["tug"]!.Value;
        (seen, codes) = Run(new ModelAnswer(tug), Extended);
        Assert.IsEmpty(codes, string.Join("|", codes));
        CollectionAssert.AreEqual(expected, seen, string.Join("|", seen));
        tug.Components.AddedFields = Added(("repairKit", GesValue.GesMap(["charges"], [GesValue.GesInteger(12)])));
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeInvalidHandleState }, Run(new ModelAnswer(tug), Extended).Codes);

        // The plain type refuses the state, and takes a model without added fields as ever.
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeInvalidHandleState }, Run(new ModelAnswer(store["tug"]!.Value), Contract).Codes);
        (seen, codes) = Run(new ModelAnswer(store["raft"]!.Value), Contract);
        Assert.IsEmpty(codes, string.Join("|", codes));
        Assert.AreEqual("5", seen[2]);
    }

    private static (List<string> Seen, List<string> Codes) Run(IGesHandleResolver resolver, GesSchemaSet schemas)
    {
        var program = new GesProgramBuilder().WithHandleTypes(Extended.HandleTypes, GesHandleAccess.Unknown).AddScript(Script).Compile();
        var seen = new List<string>();
        var codes = new List<string>();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(schemas.HandleType("Composition"), resolver).WithRuntimeObserver(new Errors(codes)).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), new Seen(seen));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Read", [new("composition", GesValue.GesHandle(GesHandle.Create("Composition", GesValue.GesText("tug"))))])));
        host.RunToCompletion();
        return (seen, codes);
    }

    [TestMethod]
    public void AFieldNamedAsTheMemberCollides()
    {
        string Code(string word, GesSchemaLanguage language)
        {
            var set = GesSchemaSet.Parse(new GesSchemaSource("a.gess", $"model(a) {word}schema :A as {{ addedFields: :Boolean }}"));
            try
            {
                GesSchemaGenerator.GenerateModels(set, GesSchemaGenerator.ModelRoots(set, "a"), new GesSchemaGenerateOptions { Language = language, Namespace = "A" });
                return "";
            }
            catch (GesGeneratorException exception)
            {
                return exception.Code;
            }
        }

        Assert.AreEqual("generate.nameCollision", Code("open ", GesSchemaLanguage.CSharp));
        Assert.AreEqual("generate.nameCollision", Code("open ", GesSchemaLanguage.Swift));
        Assert.AreEqual("", Code("open ", GesSchemaLanguage.TypeScript));
        Assert.AreEqual("", Code("", GesSchemaLanguage.CSharp));
        Assert.AreEqual("", Code("", GesSchemaLanguage.Swift));
    }

    private sealed class ModelAnswer(IGesModel model) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call) => call.SetState(model, GesValue.GesBytes(new byte[32]));
    }

    private sealed class Errors(List<string> codes) : IGesRuntimeObserver
    {
        public void RuntimeError(GesDiagnostic diagnostic) => codes.Add(diagnostic.Code);
    }

    private sealed class Seen(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => seen.Add(message.Arguments.GetAsText(0));
    }

    private sealed class Files(string text) : IGesStoreFiles
    {
        public string? Read(string root, string path) => text;
    }
}
