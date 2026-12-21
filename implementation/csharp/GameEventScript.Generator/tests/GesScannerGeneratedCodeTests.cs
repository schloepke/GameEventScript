// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Scanner.Model;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/scanner.gess, the handle states of the handle state benchmark
// (GesHandleStateBenchmarkTests), and the values scripts read from the models its resolver answers.
[TestClass]
public sealed class GesScannerGeneratedCodeTests
{
    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = GesHandleStateBenchmarkTests.Set();
        var model = GesSchemaGenerator.ModelRoots(set, "scanner");
        GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space) => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true };
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "ScannerModel.g.cs")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Scanner.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "ScannerModel.swift")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.Swift, "ScannerModel")));
        Assert.AreEqual(Model.ScannerState.SchemaHash, set.Schema("ScannerState").Hash);
        Assert.AreEqual(Model.PartView.SchemaHash, set.Schema("PartView").Hash);
    }

    // Each benchmark read gives the field of the model the resolver answered in that tick, through the state, the projection,
    // the part view, a computed field and a state versioned by its content hash; the part view answered unchanged keeps it.
    [TestMethod]
    public void ScriptsReadTheAnsweredStates()
    {
        var fields = string.Join(", ", GesHandleStateBenchmarkTests.ScannerFields.Select(name => $"f{name}: scanner.{name}"));
        var (host, resolver, output) = GesHandleStateBenchmarkTests.Host($$"""
            module main
            on Tick(scanner as @Scanner, sensor as @Sensor, heat as @Heat, definition as @Definition, part as @Part) {
              emit Out(value: [{{fields}}])
              emit Out(value: part.scanner.bearing)
              emit Out(value: heat.margin)
              emit Out(value: heat.overheated)
              emit Out(value: definition.cost)
              emit Out(value: (scanner as :ScannerState) as :Text)
            }
            on Tick(scanner as @Scanner, sensor as @Sensor(:ScannerSweep), heat as @Heat, definition as @Definition, part as @Part) {
              emit Out(value: [bearing: sensor.bearing, origin: sensor.origin])
            }
            """);
        for (var tick = 1; tick <= 3; tick++)
        {
            resolver.Advance();
            host.Receive(GesHandleStateBenchmarkTests.Message());
            host.RunToCompletion();
            var values = output.Values.Select(message => message.Arguments.ValueAt(0)).ToArray();
            output.Values.Clear();
            Assert.HasCount(7, values);
            var state = resolver.ScannerState.ToGesValue();
            foreach (var name in GesHandleStateBenchmarkTests.ScannerFields) Assert.AreEqual(state[name], values[0]["f" + name], name);
            Assert.AreEqual(GesValue.GesFloat(resolver.ScannerState.Bearing, GesQuantityUnit.UnitDegree), values[1]);
            Assert.AreEqual(GesValue.GesFloat(resolver.HeatState.Limit - resolver.HeatState.Temperature, GesQuantityUnit.UnitKelvin), values[2]);
            Assert.AreEqual(GesValue.GesBoolean(false), values[3]);
            Assert.AreEqual(GesValue.GesInteger(tick), values[4]);
            Assert.AreEqual(state.ToString(), values[5].AsText());
            Assert.AreEqual(state["bearing"], values[6]["bearing"]);
            Assert.AreEqual(state["origin"], values[6]["origin"]);
        }
    }
}
