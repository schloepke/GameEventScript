// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Fills.Model;
using Wire = GameEventScript.Tests.Generator.Reached.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/reached.gess, whose item names an entry of the document
// around it and binds as a reached type, and of fills.gess, whose fixed Lists a model fills with their defaults.
[TestClass]
public sealed class GesReachedGeneratedCodeTests
{
    private static GesSchemaSet Set(string name)
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", name);
        return GesSchemaSet.Parse(new GesSchemaSource(name, File.ReadAllText(fixture)));
    }

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space) => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true };

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var reached = Set("reached.gess");
        var wire = GesSchemaGenerator.WireRoots(reached, "reached");
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "ReachedWire.g.cs")), GesSchemaGenerator.Generate(reached, wire, parameters, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Reached.Wire")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "ReachedWire.swift")), GesSchemaGenerator.Generate(reached, wire, parameters, Options(GesSchemaLanguage.Swift, "ReachedWire")));
        var fills = Set("fills.gess");
        var model = GesSchemaGenerator.ModelRoots(fills, "fills");
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "FillsModel.g.cs")), GesSchemaGenerator.GenerateModels(fills, model, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Fills.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "FillsModel.swift")), GesSchemaGenerator.GenerateModels(fills, model, Options(GesSchemaLanguage.Swift, "FillsModel")));
        var typescript = Path.Combine(TestRepositoryPaths.Root, "implementation", "typescript", "Generated");
        Assert.AreEqual(File.ReadAllText(Path.Combine(typescript, "FillsModel.ts")), GesSchemaGenerator.GenerateModels(fills, model, new GesSchemaGenerateOptions { Language = GesSchemaLanguage.TypeScript }));
    }

    [TestMethod]
    public void AReachedTypeConvertsItsValuesOnItsOwn()
    {
        // The item cannot be a root: its anchor `vars` is a field of the document around it.
        var set = Set("reached.gess");
        Assert.AreEqual("schema.unknownName", Assert.ThrowsExactly<GesSchemaException>(() => set.Schema("Item").Bind()).Code);
        Assert.AreEqual(Wire.Item.BindingHash, set.Schema("Item").BindReached().BindingHash);

        var item = new Wire.Item { Ref = "speed", Count = 42 };
        var value = item.ToGesValue();
        var fields = value.AsMap()!;
        Assert.AreEqual("Item", value.CustomTypeName);
        Assert.AreEqual("speed", fields.Get("ref")!.Value.AsText());
        Assert.AreEqual(42L, fields.Get("count")!.Value.AsInteger());
        var copy = new Wire.Item();
        copy.ReadGesValue(value);
        Assert.IsTrue(copy.WireEquals(item));

        // Its bytes are those it has inside the document, since a dependent field encodes as its base type.
        var bytes = item.ToBytes();
        var read = new Wire.Item();
        read.Read(bytes);
        Assert.IsTrue(read.WireEquals(item));
        Assert.AreEqual(value.ToJson(), GesSchemaValues.Decode(set.Schema("Item").BindReached(), bytes).Value.ToJson());

        var doc = new Wire.Doc();
        doc.Vars.Add(new Wire.Var { Name = "speed", Weight = 3 });
        doc.Item.CopyFrom(item);
        var whole = doc.ToGesValue();
        Assert.AreEqual(value.ToJson(), whole.AsMap()!.Get("item")!.Value.ToJson());
        var again = new Wire.Doc();
        again.ReadGesValue(whole);
        Assert.IsTrue(again.WireEquals(doc));
    }

    [TestMethod]
    public void AFixedListLeftOutOfAValueIsFilledWithItsDefault()
    {
        // The value path fills every element of a left-out fixed List with the default; the model reads the same Lists.
        var schema = Set("fills.gess").Schema("Gear").Bind();
        var buffer = new byte[schema.MaxByteCount];
        var expected = GesSchemaValues.Decode(schema, new ReadOnlySpan<byte>(buffer, 0, GesSchemaValues.Encode(schema, GesValue.GesMap(), buffer))).Value;
        var gear = Model.Gear.FromGesValue(GesValue.GesRecord("Gear"));
        CollectionAssert.AreEqual(new[] { Model.Gear.WeaponsItemTag.None, Model.Gear.WeaponsItemTag.None }, gear.Weapons);
        CollectionAssert.AreEqual(new[] { Model.Rank.Guest, Model.Rank.Guest }, gear.Ranks);
        CollectionAssert.AreEqual(new[] { "mark", "mark" }, gear.Marks);
        CollectionAssert.AreEqual(new[] { true, true, true }, gear.Flags);
        CollectionAssert.AreEqual(new[] { 3L, 3L }, gear.Levels);
        CollectionAssert.AreEqual(new[] { 0.5, 0.5 }, gear.Scales);
        CollectionAssert.AreEqual(new[] { "-", "-" }, gear.Names);
        Assert.AreEqual(new Model.Gear(), gear);
        Assert.AreEqual(expected.ToJson(), gear.ToGesValue().ToJson());
        Assert.AreEqual(gear, Model.Gear.FromGesValue(GesValue.GesMap()));
    }
}
