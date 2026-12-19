// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using GameEventScript.Api;
using GameEventScript.Generator;
using Model = GameEventScript.Tests.Generator.Store.Model;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/stores.gess: typed stores that read their entries into
// models, look them up by id and module, take the stores they depend on and resolve their handles like GesStore.
[TestClass]
public sealed class GesStoreGeneratedCodeTests
{
    private static GesSchemaSet Set()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "stores.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("stores.gess", File.ReadAllText(fixture)));
    }

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space) => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Stores = true };

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = Set();
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var model = GesSchemaGenerator.ModelRoots(set, "store");
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "StoreModel.g.cs")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Store.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "StoreModel.swift")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.Swift, "StoreModel")));
    }

    private static Model.HullStore Hulls() => Model.HullStore.Read([new GesStoreRoot("content", "hulls.gesd")],
        new Files(("content", "hulls.gesd", ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy', armor: 80]\n")));

    private static readonly Files UnitFiles = new(
        ("content", "units.gesd", ":Store(@Unit)\nscout: [name: 'Scout', hull: @Hull:light~, escorts: [], speed: 120m/s]\nmodule drone {\n"
            + "  gnabblo: [name: 'Gnabblo', hull: @Hull:heavy~, escorts: [@scout], speed: 40m/s]\n"
            + "  brakk: [name: 'Brakk', hull: @Hull:light~, escorts: [@scout, @gnabblo], speed: 60m/s]\n}\n"));

    [TestMethod]
    public void ReadsEntriesIntoModelsAndLooksThemUp()
    {
        var hulls = Hulls();
        var units = Model.UnitStore.Read([new GesStoreRoot("content", "units.gesd")], UnitFiles, hull: hulls);

        CollectionAssert.AreEqual(new[] { "drone.brakk", "drone.gnabblo", "scout" }, units.Entries.Select(entry => entry.Id).ToArray());
        CollectionAssert.AreEqual(units.Entries.Select(entry => entry.Handle).ToArray(), units.Index.ToArray());
        CollectionAssert.AreEqual(new[] { "drone.brakk", "drone.gnabblo" }, units.Module("drone").Select(entry => entry.Id).ToArray());
        Assert.IsEmpty(units.Module("dron"));
        Assert.IsNull(units["drone"]);
        Assert.IsEmpty(units.Sources);
        var brakk = units["drone.brakk"]!;
        Assert.AreEqual(new Model.UnitHandle("drone.brakk"), brakk.Handle);
        Assert.AreEqual("Brakk", brakk.Value.Name);
        Assert.AreEqual(60, brakk.Value.Speed);
        Assert.AreEqual(hulls["light"]!.Handle, brakk.Value.Hull.WithoutVersion());
        Assert.IsNotNull(brakk.Value.Hull.Version);
        CollectionAssert.AreEqual(new[] { new Model.UnitHandle("scout"), new Model.UnitHandle("drone.gnabblo") }, brakk.Value.Escorts);
        Assert.AreEqual(5, brakk.Origin.Line);
        Assert.AreEqual(80, hulls["heavy"]!.Value.Armor);
        Assert.AreSame(units.Store.Type, units.Store.Type);
        Assert.AreEqual("Unit", units.Store.Type.Name);
    }

    [TestMethod]
    public void WritesDocumentsAndStoresThatReadBackToTheSameEntries()
    {
        var hulls = Hulls();
        var units = Model.UnitStore.Read([new GesStoreRoot("content", "units.gesd")], UnitFiles, hull: hulls);

        // A model prints the document that FromDocument and the document type read back.
        var gnabblo = units["drone.gnabblo"]!.Value;
        var text = gnabblo.ToDocument();
        StringAssert.StartsWith(text, ":Schema(:Unit)\n");
        Assert.AreEqual(gnabblo, Model.Unit.FromDocument(text));
        Assert.AreEqual(gnabblo, ((Model.Document.Unit)Model.Document.FromDocument(text)).Value);
        Assert.AreEqual(gnabblo, Model.Unit.FromDocument(gnabblo.ToDocument(new GesDocumentFormat { LineWidth = 20, Indentation = 4 })));

        // A store created from typed entries in any order holds them as the read one does and prints the same document.
        var created = Model.UnitStore.Create(units.Entries.Reverse().Select(entry => (entry.Handle, entry.Value)));
        CollectionAssert.AreEqual(units.Entries.Select(entry => (entry.Id, entry.Handle, entry.Value)).ToArray(), created.Entries.Select(entry => (entry.Id, entry.Handle, entry.Value)).ToArray());
        CollectionAssert.AreEqual(units.Index.ToArray(), created.Index.ToArray());
        CollectionAssert.AreEqual(units.UnitDisplayIndex.ToArray(), created.UnitDisplayIndex.ToArray());
        Assert.AreEqual("", created.Entries[0].Origin.SourceName);
        Assert.AreEqual("Unit", created.Store.Type.Name);
        Assert.AreEqual(units.Print(), created.Print());
        Assert.AreEqual(created.Store.Print(), created.Print());

        // Reading the printed store gives the same entries back.
        var reread = Model.UnitStore.Read([new GesStoreRoot("content", "units.gesd")], new Files(("content", "units.gesd", created.Print())), hull: hulls);
        CollectionAssert.AreEqual(created.Entries.Select(entry => (entry.Id, entry.Handle, entry.Value)).ToArray(), reread.Entries.Select(entry => (entry.Id, entry.Handle, entry.Value)).ToArray());

        // Several typed stores print as one document through their untyped stores.
        var hullsCreated = Model.HullStore.Create([(new Model.HullHandle("light"), new Model.Hull("Light", 20))]);
        StringAssert.StartsWith(GesStore.Print([hullsCreated.Store, created.Store]), ":Store(@Hull, @Unit)\n");

        // Entries are checked as the untyped store checks them.
        Assert.ThrowsExactly<ArgumentNullException>(() => Model.UnitStore.Create(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => Model.HullStore.Create([(new Model.HullHandle("light"), null!)]));
        Assert.ThrowsExactly<ArgumentException>(() => Model.HullStore.Create([(new Model.HullHandle("light"), new Model.Hull("Light", 20)), (new Model.HullHandle("light"), new Model.Hull("Other", 30))]));
        Assert.ThrowsExactly<ArgumentException>(() => Model.HullStore.Create([(new Model.HullHandle("light"), new Model.Hull("Light", 2000))]));
        Assert.ThrowsExactly<ArgumentException>(() => Model.UnitStore.Create([(units.UnitDisplayIndex[0], gnabblo)]));
        Assert.IsEmpty(Model.HullStore.Create([]).Entries);
    }

    [TestMethod]
    public void OrdersAndLooksUpIdsByScalarValue()
    {
        // U+FF01 orders before U+1F600 by scalar value, where UTF-16 code units would put U+1F600 first; the generated
        // lookup must search the entries in the order the untyped store sorts them.
        string[] ids = ["\U0001F600", "z", "\uFF01", "m.\U0001F600", "m.\uFF01", "m.z"];
        var hulls = Model.HullStore.Create(ids.Select(id => (new Model.HullHandle(id), new Model.Hull(id, 1))));
        var sorted = hulls.Entries.Select(entry => entry.Value.Name).ToArray();
        CollectionAssert.AreEqual(new[] { "m.z", "m.\uFF01", "m.\U0001F600", "z", "\uFF01", "\U0001F600" }, sorted);
        foreach (var entry in hulls.Entries) Assert.AreSame(entry, hulls[entry.Id], entry.Id);
        CollectionAssert.AreEqual(new[] { "m.z", "m.\uFF01", "m.\U0001F600" }, hulls.Module("m").Select(entry => entry.Value.Name).ToArray());
        Assert.IsNull(hulls["\uFFFF"]);
    }

    [TestMethod]
    public void NarrowsEntriesToProjectionsAndIndexesTheirVersions()
    {
        var files = new Files(("content", "units.gesd", ":Store(@Unit)\nscout: [name: 'Scout', hull: @Hull:light~, escorts: [], speed: 120m/s, look: [icon: 'eye']]\n"
            + "module drone {\n  brakk: [name: 'Brakk', hull: @Hull:light~, escorts: [@scout], speed: 60m/s]\n}\n"));
        var units = Model.UnitStore.Read([new GesStoreRoot("content", "units.gesd")], files, hull: Hulls());

        var scout = units["scout"]!.Value;
        var display = Model.UnitDisplay.From(scout);
        Assert.AreEqual(new Model.UnitDisplay("Scout", scout.Hull, "eye"), display);
        scout.Look!.Icon = "ear";
        Assert.AreEqual("eye", display.Icon);
        // An absent optional Record on the path leaves the taken field absent.
        Assert.IsNull(Model.UnitDisplay.From(units["drone.brakk"]!.Value).Icon);
        Assert.AreEqual("Scout", Model.UnitLabel.From(display).Name);
        Assert.AreEqual(Model.UnitLabel.From(display), Model.UnitLabel.From(scout));
        Assert.ThrowsExactly<ArgumentNullException>(() => Model.UnitDisplay.From(null!));

        CollectionAssert.AreEqual(units.Index.ToArray(), units.UnitDisplayIndex.Select(handle => handle.WithoutVersion()).ToArray());
        Assert.IsTrue(units.UnitDisplayIndex.All(handle => handle.Version is not null));
        // Each projection has its own content hash.
        Assert.AreNotEqual(units.UnitDisplayIndex[1].Version, units.UnitLabelIndex[1].Version);
        CollectionAssert.AreEqual(new[] { units.UnitLabelIndex[0] }, units.UnitLabelModule("drone").ToArray());
        Assert.IsEmpty(units.UnitDisplayModule("dron"));
        Assert.ThrowsExactly<ArgumentNullException>(() => units.UnitDisplayModule(null!));

        // A projection index keeps its projection, which the runtime handle gives back and equality ignores.
        Assert.IsTrue(units.UnitDisplayIndex.All(handle => handle.Projection == "UnitDisplay" && handle.ToHandle().Projection == "UnitDisplay"));
        Assert.AreEqual("UnitLabel", units.UnitLabelIndex[0].WithoutVersion().Projection);
        Assert.AreEqual("UnitLabel", Model.UnitHandle.FromHandle(units.UnitLabelIndex[0].ToHandle()).Projection);
        Assert.AreEqual(units.Index[0], units.UnitLabelIndex[0].WithoutVersion());
        Assert.AreEqual("", units.Index[0].Projection);
        Assert.AreEqual("", units.UnitLabelIndex[0].WithProjection("").ToHandle().Projection);
        Assert.ThrowsExactly<ArgumentException>(() => units.Index[0].WithProjection("Unit"));
        Assert.ThrowsExactly<ArgumentException>(() => Model.UnitHandle.FromHandle(units.Index[0].ToHandle().WithProjection("Other")));
    }

    [TestMethod]
    public void DelegatesEveryResolverMemberToTheUntypedStore()
    {
        // A member the generated store leaves out falls back to the interface's default instead of the store's answer.
        foreach (var type in new[] { typeof(Model.HullStore), typeof(Model.UnitStore) })
        {
            var map = type.GetInterfaceMap(typeof(IGesHandleResolver));
            for (var index = 0; index < map.InterfaceMethods.Length; index++)
            {
                // A store keeps one view, so both it and its generated wrapper leave the members of several views at their default.
                var views = map.InterfaceMethods[index].Name == "get_HasViews" || map.InterfaceMethods[index].GetParameters().Length == 2 && map.InterfaceMethods[index].Name == "Handles";
                Assert.AreEqual(views ? typeof(IGesHandleResolver) : type, map.TargetMethods[index].DeclaringType, $"{type.Name} does not delegate {map.InterfaceMethods[index].Name}.");
            }
        }

        Assert.IsFalse(((IGesHandleResolver)Hulls().Store).HasViews);

        // Swift has no interface map: each requirement of GesHandleResolver must be implemented by both generated stores.
        var swift = GesSchemaGenerator.GenerateModels(Set(), GesSchemaGenerator.ModelRoots(Set(), "store"), Options(GesSchemaLanguage.Swift, "StoreModel"));
        foreach (var member in new[] { "func resolve(_ call: GesHandleResolveCall)", "func resolveRef(_ handle: GesHandle)", "func resolveMany(_ batch: GesHandleResolveBatch)", "func handles(root: GesHandle?)" })
            Assert.AreEqual(2, swift.Split(member).Length - 1, $"The Swift stores do not delegate {member}.");

        var units = Model.UnitStore.Read([new GesStoreRoot("content", "units.gesd")], UnitFiles, hull: Hulls());
        IGesHandleResolver resolver = units;
        CollectionAssert.AreEqual(units.Store.Handles(null)!.ToArray(), resolver.Handles(null)!.ToArray());
    }

    [TestMethod]
    public void RejectsPinsWithoutTheStoreItDependsOn()
    {
        var exception = Assert.ThrowsExactly<GesStoreException>(() => Model.UnitStore.Read([new GesStoreRoot("content", "units.gesd")], UnitFiles));
        Assert.IsTrue(exception.Diagnostics.All(diagnostic => diagnostic.Code == GesStoreException.InvalidPin));
    }

    private static string Code(string schemas, GesSchemaLanguage language)
    {
        var set = GesSchemaSet.Parse(new GesSchemaSource("names.gess", schemas));
        return Assert.ThrowsExactly<GesGeneratorException>(() => GesSchemaGenerator.GenerateModels(set, GesSchemaGenerator.ModelRoots(set, "store"), Options(language, "Names"))).Code;
    }

    [TestMethod]
    [DataRow("model(store) schema :Roots as { name: :Text max 8 }\nhandle @Roots of :Roots with id :Text max 8 versioned by hash(#ges)\n"
        + "model(store) schema :Unit as { roots: @Roots }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n")]
    [DataRow("model(store) schema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n"
        + "model(store) schema :UnitStore as { name: :Text max 8 }\n")]
    [DataRow("model(store) schema :Entry as { name: :Text max 8 }\nhandle @Entry of :Entry with id :Text max 8 versioned by hash(#ges)\n")]
    [DataRow("model(store) schema :Source as { name: :Text max 8 }\nhandle @Source of :Source with id :Text max 8 versioned by hash(#ges)\n"
        + "model(store) schema :Unit as { source: @Source }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n")]
    public void RejectsStoresWhoseNamesCollide(string schemas)
    {
        Assert.AreEqual("generate.nameCollision", Code(schemas, GesSchemaLanguage.CSharp));
        Assert.AreEqual("generate.nameCollision", Code(schemas, GesSchemaLanguage.Swift));
    }

    [TestMethod]
    public void AProjectionNamedEntriesKeepsItsIndexApartFromTheEntries()
    {
        // The projection's local once shared the name of the entries local (CS0128).
        var set = GesSchemaSet.Parse(new GesSchemaSource("names.gess",
            "model(store) schema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Text max 8 versioned by hash(#ges)\n"
            + "model(store) projection :Entries of :Unit as { name }\n"));
        var code = GesSchemaGenerator.GenerateModels(set, GesSchemaGenerator.ModelRoots(set, "store"), Options(GesSchemaLanguage.CSharp, "Names"));
        Assert.AreEqual(1, Regex.Count(code, @"var entries\b"));
        Assert.Contains("var entriesIndex = store.Index(", code);
    }

    [TestMethod]
    public void LeavesHandleTypesWithoutAModelStoreOut()
    {
        // A Number id, an attached type and a state that is no model root generate no store.
        var set = GesSchemaSet.Parse(new GesSchemaSource("names.gess",
            "model(store) schema :Contact as { label: :Text max 8 }\nhandle @Target of :Contact with id :Number integer between 0 and 9\n"
            + "handle @Slot of :Contact attached to @Target with part :Text max 8\nschema :Other as { label: :Text max 8 }\n"
            + "handle @Other of :Other with id :Text max 8\n"));
        var code = GesSchemaGenerator.GenerateModels(set, GesSchemaGenerator.ModelRoots(set, "store"), Options(GesSchemaLanguage.CSharp, "Names"));
        Assert.DoesNotContain("Store :", code);
    }

    [TestMethod]
    public void SplitOutputPlacesAStoreInTheFileOfItsHandleType()
    {
        // The store type has no declaration of its own; it goes with the handle type, as <Name>Handle does.
        var set = GesSchemaSet.Parse(
            new GesSchemaSource("states.gess", "model(data) schema :Unit as { name: :Text max 64 }\n"),
            new GesSchemaSource("handles.gess", "handle @Unit of :Unit with id :Text max 64 versioned by hash(#ges)\n"));
        var single = GesSchemaSet.Parse(new GesSchemaSource("units.gess",
            "handle @Unit of :Unit with id :Text max 64 versioned by hash(#ges)\nmodel(data) schema :Unit as { name: :Text max 64 }\n"));
        foreach (var language in new[] { GesSchemaLanguage.CSharp, GesSchemaLanguage.Swift })
        {
            var extension = language == GesSchemaLanguage.Swift ? ".swift" : ".g.cs";
            var options = new GesSchemaGenerateOptions { Language = language, Namespace = "Game.Data", Split = GesSchemaSplit.File, Stores = true };
            var files = GesSchemaGenerator.GenerateModelFiles(set, GesSchemaGenerator.ModelRoots(set, "data"), options);
            var handles = files.Single(file => file.Path == "Game.Data.handles" + extension);
            StringAssert.Contains(handles.Text, "UnitStore");
            StringAssert.Contains(handles.Text, " UnitHandle");
            Assert.IsFalse(files.Single(file => file.Path == "Game.Data.states" + extension).Text.Contains("UnitStore", StringComparison.Ordinal));
            var one = GesSchemaGenerator.GenerateModelFiles(single, GesSchemaGenerator.ModelRoots(single, "data"), options);
            StringAssert.Contains(one.Single(file => file.Path == "Game.Data.units" + extension).Text, "UnitStore");
            options.Split = GesSchemaSplit.Schema;
            Assert.IsTrue(GesSchemaGenerator.GenerateModelFiles(set, GesSchemaGenerator.ModelRoots(set, "data"), options).Any(file => file.Path == "Game.Data.UnitStore" + extension));
        }
    }

    [TestMethod]
    public void RejectsStoresInWireCode()
    {
        var set = Set();
        Assert.AreEqual("generate.usage", Assert.ThrowsExactly<GesGeneratorException>(
            () => GesSchemaGenerator.Generate(set, GesSchemaGenerator.ModelRoots(set, "store"), new GesSchemaParameters(), Options(GesSchemaLanguage.CSharp, "Names"))).Code);
    }

    private sealed class Files(params (string Root, string Path, string Text)[] files) : IGesStoreFiles
    {
        public string? Read(string root, string path)
        {
            foreach (var file in files)
                if (file.Root == root && file.Path == path) return file.Text;
            return null;
        }
    }
}
