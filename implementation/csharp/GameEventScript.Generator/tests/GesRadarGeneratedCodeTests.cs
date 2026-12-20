// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Radar.Model;
using Wire = GameEventScript.Tests.Generator.Radar.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/radar.gess: ranges per power in meters per watt, which a
// document writes with `m/kW`, and computed fields that derive meters, watts and meters per watt from them.
[TestClass]
public sealed class GesRadarGeneratedCodeTests
{
    private const string Document = ":Schema(:Radar)\npower: 2kW\nshare: 25%\nperPower: [focus: 100m/kW, full: 50m/kW]\n";

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space, string? models = null)
        => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true, Documents = models is null, Models = models };

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "radar.gess");
        var set = GesSchemaSet.Parse(new GesSchemaSource("radar.gess", File.ReadAllText(fixture)));
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var typescript = Path.Combine(TestRepositoryPaths.Root, "implementation", "typescript", "Generated");
        var models = GesSchemaGenerator.ModelRoots(set, "radar");
        var wire = GesSchemaGenerator.WireRoots(set, "radar");
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "RadarModel.g.cs")), GesSchemaGenerator.GenerateModels(set, models, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Radar.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "RadarModel.swift")), GesSchemaGenerator.GenerateModels(set, models, Options(GesSchemaLanguage.Swift, "RadarModel")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "RadarWire.g.cs")),
            GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Radar.Wire", "GameEventScript.Tests.Generator.Radar.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "RadarWire.swift")), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.Swift, "RadarWire", "RadarModel")));
        var plain = new GesSchemaGenerateOptions { Language = GesSchemaLanguage.TypeScript };
        Assert.AreEqual(File.ReadAllText(Path.Combine(typescript, "RadarModel.ts")), GesSchemaGenerator.GenerateModels(set, models, plain));
        Assert.AreEqual(File.ReadAllText(Path.Combine(typescript, "RadarWire.ts")), GesSchemaGenerator.Generate(set, wire, parameters, plain));
    }

    [TestMethod]
    public void ARangePerPowerPassesFromADocumentOverTheWireIntoTheModel()
    {
        var radar = Model.Radar.FromDocument(Document);
        Assert.AreEqual(new Model.ScanRange(0.1, 0.05), radar.PerPower);
        Assert.AreEqual((125.0, 0.025, 2000.0), (radar.Range, radar.Measured, radar.Needed));
        Assert.AreEqual(new GesVector(100, 200, 0), radar.Beam);
        Assert.AreEqual(new GesVector(0.025, 0.05, 0), radar.Spread);
        Assert.AreEqual(radar, Model.Radar.FromDocument(radar.ToDocument()));

        var wire = new Wire.Radar();
        wire.CopyFrom(radar);
        Assert.AreEqual("d047860c1900", Convert.ToHexString(wire.ToBytes()).ToLowerInvariant());
        var read = new Wire.Radar();
        read.Read(wire.ToBytes());
        Assert.AreEqual(radar, read.ToModel());
        Assert.AreEqual(125.0, read.Range);

        var fields = read.ToGesValue().AsMap()!;
        Assert.AreEqual(GesQuantityUnit.UnitMeterPerWatt, fields.Get("perPower")!.Value.AsMap()!.Get("full")!.Value.Unit);
        Assert.AreEqual(GesQuantityUnit.UnitMeterPerWatt, fields.Get("measured")!.Value.Unit);
        Assert.AreEqual(GesQuantityUnit.UnitMeterPerWatt, fields.Get("spread")!.Value.Unit);
        Assert.AreEqual(radar, Model.Radar.FromGesValue(read.ToGesValue()));
    }
}
