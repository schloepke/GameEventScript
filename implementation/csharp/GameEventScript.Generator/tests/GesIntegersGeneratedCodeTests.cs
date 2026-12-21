// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Integers.Model;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/integers.gess: integers at the bounds of Int32 and beyond,
// which C# holds in a long and generated Swift in an Int within Int32 and an Int64 otherwise
// (specs/Schemas.md#integer-types); the Swift Conformance tests check its types.
[TestClass]
public sealed class GesIntegersGeneratedCodeTests
{
    private static GesSchemaSet Set()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "integers.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("integers.gess", File.ReadAllText(fixture)));
    }

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space, string? models = null) => new()
    {
        Language = language,
        Namespace = space,
        Access = GesSchemaAccess.Internal,
        Values = true,
        Models = models
    };

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = Set();
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var model = GesSchemaGenerator.ModelRoots(set, "integers");
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "IntegersModel.g.cs")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Integers.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "IntegersModel.swift")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.Swift, "IntegersModel")));
        var wire = GesSchemaGenerator.WireRoots(set, "integers");
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "IntegersWire.g.cs")),
            GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Integers.Wire", "GameEventScript.Tests.Generator.Integers.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "IntegersWire.swift")), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.Swift, "IntegersWire", "IntegersModel")));
    }

    [TestMethod]
    public void IntegersBeyondInt32RoundTrip()
    {
        var slot = new Model.SlotHandle(3);
        var counts = new Model.Counts(int.MinValue, 2147483648, -2147483649, long.MaxValue, 2147483648, [int.MinValue, int.MaxValue], [4294967295], new() { [slot] = int.MaxValue },
            new() { [slot] = long.MinValue });
        Assert.AreEqual(counts, Model.Counts.FromGesValue(counts.ToGesValue()));
        var tally = new Model.Tally(int.MaxValue, -2147483649);
        Assert.AreEqual(tally, Model.Tally.FromMessage(tally.ToMessage()));
        Assert.AreEqual(2147483648L, counts.ToGesValue().AsMap()!.Get("above")!.Value.AsInteger());
    }
}
