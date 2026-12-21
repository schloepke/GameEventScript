// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.UnitUnions.Model;
using Wire = GameEventScript.Tests.Generator.UnitUnions.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/unitunions.gess: Quantities that differ by unit are
// alternatives of one union, each named after its unit, and a value's unit selects its alternative.
[TestClass]
public sealed class GesUnitUnionsGeneratedCodeTests
{
    private static GesSchemaSet Set()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "unitunions.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("unitunions.gess", File.ReadAllText(fixture)));
    }

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space, string? models = null)
        => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true, Models = models };

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = Set();
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var models = GesSchemaGenerator.ModelRoots(set, "ui");
        var wire = GesSchemaGenerator.WireRoots(set, "ui");
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "UnitUnionsModel.g.cs")), GesSchemaGenerator.GenerateModels(set, models, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.UnitUnions.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "UnitUnionsModel.swift")), GesSchemaGenerator.GenerateModels(set, models, Options(GesSchemaLanguage.Swift, "UnitUnionsModel")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "UnitUnionsWire.g.cs")),
            GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.UnitUnions.Wire", "GameEventScript.Tests.Generator.UnitUnions.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "UnitUnionsWire.swift")), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.Swift, "UnitUnionsWire", "UnitUnionsModel")));
    }

    [TestMethod]
    public void EachQuantityIsNamedAfterItsUnit()
    {
        var bound = Set().Schema("UI_Panel").Bind();
        Assert.AreEqual("width:Quantity(displayPoint)", bound.Field("width:Quantity(displayPoint)").Path);
        Assert.AreEqual("width:Quantity(em)", bound.Field("width:Quantity(em)").Path);
        // A Quantity alone beside a Number keeps its path.
        Assert.AreEqual("gap:Quantity", bound.Field("gap:Quantity").Path);

        var panel = new Model.UI_Panel(new Model.UI_Size.Em(1.5), new Model.UI_Panel.GapAlternative.Quantity(4), new Model.UI_Panel.InsetAlternative.DisplayPoint(8),
            [new Model.UI_Panel.SizesItemAlternative.DisplayPoint(12), new Model.UI_Panel.SizesItemAlternative.Wide(2), new Model.UI_Panel.SizesItemAlternative.Percentage(0.5)]);
        var wire = new Wire.UI_Panel();
        wire.CopyFrom(panel);
        Assert.AreEqual(Wire.UI_Panel.WidthAlternative.Em, wire.Width);
        Assert.AreEqual(1.5, wire.WidthEm);
        Assert.AreEqual(Wire.UI_Panel.InsetAlternative.DisplayPoint, wire.Inset);

        var read = new Wire.UI_Panel();
        read.Read(wire.ToBytes());
        Assert.AreEqual(panel, read.ToModel());
    }

    [TestMethod]
    public void TheUnitOfAValueSelectsTheAlternative()
    {
        var panel = new Model.UI_Panel(new Model.UI_Size.DisplayPoint(3), new Model.UI_Panel.GapAlternative.Number(2), null, []);
        Assert.AreEqual(panel, Model.UI_Panel.FromGesValue(panel.ToGesValue()));

        var em = Model.UI_Panel.FromGesValue(GesValue.GesRecord("UI_Panel", ["width", "gap", "inset", "sizes"],
            [GesValue.GesFloat(2, GesQuantityUnit.UnitEm), GesValue.GesFloat(5, GesQuantityUnit.UnitDisplayPoint), GesValue.GesNothing(), GesValue.GesList([])]));
        Assert.AreEqual(new Model.UI_Size.Em(2), em.Width);
        Assert.AreEqual(new Model.UI_Panel.GapAlternative.Quantity(5), em.Gap);

        // No unit converts: a value in meters fits neither alternative.
        var mismatch = Assert.Throws<GesWireException>(() => Model.UI_Panel.FromGesValue(GesValue.GesRecord("UI_Panel", ["width", "gap", "inset", "sizes"],
            [GesValue.GesFloat(2, GesQuantityUnit.UnitMeter), GesValue.GesFloat(5, GesQuantityUnit.UnitNone), GesValue.GesNothing(), GesValue.GesList([])])));
        Assert.AreEqual(GesWireException.TypeMismatch, mismatch.Code);
        Assert.AreEqual("width", mismatch.Path);
    }
}
