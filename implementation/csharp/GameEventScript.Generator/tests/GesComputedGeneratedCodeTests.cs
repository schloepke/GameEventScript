// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Computed.Model;
using Wire = GameEventScript.Tests.Generator.Computed.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/computed.gess: computed fields in plain binary64 and Boolean
// code where binding proves the bits of the virtual machine, the dynamic form where it cannot, and both agree with the value
// path of the runtime.
[TestClass]
public sealed class GesComputedGeneratedCodeTests
{
    private static GesSchemaSet Set()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "computed.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("computed.gess", File.ReadAllText(fixture)));
    }

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space) => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true };

    private static string Generated(string name) => File.ReadAllText(Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated", name));

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = Set();
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var wire = GesSchemaGenerator.WireRoots(set, "computed");
        var model = GesSchemaGenerator.ModelRoots(set, "computed");
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(Generated("ComputedWire.g.cs"), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Computed.Wire")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "ComputedWire.swift")), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.Swift, "ComputedWire")));
        Assert.AreEqual(Generated("ComputedModel.g.cs"), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Computed.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "ComputedModel.swift")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.Swift, "ComputedModel")));
        // TypeScript wire code converts no GES values; its models always do.
        var typescript = Path.Combine(TestRepositoryPaths.Root, "implementation", "typescript", "Generated");
        var plain = new GesSchemaGenerateOptions { Language = GesSchemaLanguage.TypeScript };
        Assert.AreEqual(File.ReadAllText(Path.Combine(typescript, "ComputedWire.ts")), GesSchemaGenerator.Generate(set, wire, parameters, plain));
        Assert.AreEqual(File.ReadAllText(Path.Combine(typescript, "ComputedModel.ts")), GesSchemaGenerator.GenerateModels(set, model, plain));
    }

    [TestMethod]
    public void BoundExpressionsBecomePlainCode()
    {
        var code = Generated("ComputedWire.g.cs");
        string[] lines =
        [
            "public double Power => Duration <= 0.0 ? 0.0 : Energy / Duration;",
            "public double Boosted => GesComputed.AddPercentage(Power, Boost);",
            "public double Level => HasTrim ? Trim : 0.0;",
            "public bool Marked => HasTrim && Trim > 1.0;",
            "public double CellCount => (double)Cells.Count;",
            "public bool Steady => GesComputed.GreaterOrNothing(Energy / Duration, 1000.0) == false;",
            "public bool Balanced => GesComputed.Equal(Energy / Duration, Power);"
        ];
        foreach (var line in lines) StringAssert.Contains(code, line);

        // An integer field without a range may hold whole numbers beyond 2^53, which the virtual machine multiplies exactly.
        StringAssert.Contains(code, "public double Doubled => GesComputed.Number(__Doubled_());");

        // Functions call the platform's math as the virtual machine does, the square root directly.
        StringAssert.Contains(code, "public double Side => global::System.Math.Sqrt(Area);");
        StringAssert.Contains(code, "public double Lean => GesComputed.Sine(GesComputed.Radians(Heading));");
        StringAssert.Contains(code, "public double Half => Length / 2.0;");
        StringAssert.Contains(code, "public double Settled => GesComputed.Number(__Settled_());");
        Assert.IsFalse(code.Contains("internal double __Power_", StringComparison.Ordinal), "A static field has no exact-value method.");

        // A fallback or right side that is not a literal is evaluated only when the left side does not decide.
        StringAssert.Contains(code, "(((HasTrim ? Trim : double.NaN) * 2.0) switch { var _held0 when !double.IsNaN(_held0) => _held0, _ => Length + 1.0 })");
        StringAssert.Contains(code, "switch { { Kind: not 0 } _held0 => _held0, _ => GesComputed.Multiply(");
        StringAssert.Contains(code, "switch { { Kind: 5 } _held0 => _held0, var _held0 => GesComputed.Or(_held0, ");

        // Filtered projections of the record give its model their rule tests; wire code has none.
        var model = Generated("ComputedModel.g.cs");
        StringAssert.Contains(model, "public bool MatchesCharged => Energy > 1000.0 && Duration > 0.0;");
        Assert.IsFalse(code.Contains("MatchesCharged", StringComparison.Ordinal), "Wire code has no rule test.");
    }

    private static Wire.Reactor Reactor(double energy, double duration, double? trim, long ticks, params double[] draws)
    {
        var reactor = new Wire.Reactor
        {
            Energy = energy,
            Duration = duration,
            Boost = 0.25,
            TrimOptional = trim,
            Ticks = ticks,
            Span = (ticks & 0xFF) / 4.0,
            Heading = Math.Abs(ticks % 720) / 2.0,
            Length = Math.Abs(ticks % 21) / 2.0
        };
        foreach (var draw in draws) reactor.Cells.Add(new Wire.Cell { Draw = draw });
        return reactor;
    }

    private static GesValue Field(GesValue record, string name) => record.AsMap()!.Get(name) ?? throw new AssertFailedException($"The record has no field {name}.");

    private static void AssertNumber(GesValue expected, double? actual, string name)
    {
        if (expected.IsNothing)
        {
            Assert.IsTrue(actual is null || double.IsNaN(actual.Value), $"{name}: expected nothing, got {actual}");
            return;
        }

        Assert.AreEqual(BitConverter.DoubleToInt64Bits(expected.AsNumber()), BitConverter.DoubleToInt64Bits(actual!.Value), $"{name}: expected {expected.AsNumber()}, got {actual}");
    }

    [TestMethod]
    public void StaticAndDynamicFieldsGiveTheBitsOfTheValuePath()
    {
        Wire.Reactor[] reactors =
        [
            Reactor(900000, 0.3, 2.5, 12, 100, 250),
            Reactor(0, 0, null, -7),
            Reactor(1, 3, -10, long.MaxValue / 4, 5000, 5000, 5000),
            Reactor(1000000, 60, 1, 1L << 53, 1),
            Reactor(250, 0.001, 0.5, 0)
        ];
        foreach (var reactor in reactors)
        {
            var value = reactor.ToGesValue();
            AssertNumber(Field(value, "power"), reactor.Power, "power");
            AssertNumber(Field(value, "boosted"), reactor.Boosted, "boosted");
            AssertNumber(Field(value, "level"), reactor.Level, "level");
            AssertNumber(Field(value, "trimmed"), reactor.Trimmed, "trimmed");
            AssertNumber(Field(value, "load"), reactor.Load, "load");
            AssertNumber(Field(value, "cellCount"), reactor.CellCount, "cellCount");
            AssertNumber(Field(value, "doubled"), reactor.Doubled, "doubled");
            AssertNumber(Field(value, "area"), reactor.Area, "area");
            AssertNumber(Field(value, "side"), reactor.Side, "side");
            AssertNumber(Field(value, "reach"), reactor.Reach, "reach");
            AssertNumber(Field(value, "lean"), reactor.Lean, "lean");
            AssertNumber(Field(value, "half"), reactor.Half, "half");
            AssertNumber(Field(value, "settled"), reactor.Settled, "settled");
            AssertNumber(Field(value, "fallen"), reactor.Fallen, "fallen");
            AssertNumber(Field(value, "stretched"), reactor.Stretched, "stretched");
            Assert.AreEqual(Field(value, "paired").AsBoolean(), reactor.Paired, "paired");
            Assert.AreEqual(Field(value, "marked").AsBoolean(), reactor.Marked, "marked");
            Assert.AreEqual(Field(value, "steady").AsBoolean(), reactor.Steady, "steady");
            Assert.AreEqual(Field(value, "balanced").AsBoolean(), reactor.Balanced, "balanced");

            // A model computes the same values from the same fields and converts them back unchanged.
            var model = Model.Reactor.FromGesValue(value);
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(reactor.Power), BitConverter.DoubleToInt64Bits(model.Power));
            Assert.AreEqual(reactor.Steady, model.Steady);
            // The model leaves out an absent optional field that the wire record's value holds as nothing; a computed field
            // that gives nothing stays.
            Assert.AreEqual(WithoutAbsent(value, "trim"), model.ToGesValue());

            // The rule tests of the filtered projections; an absent trimmed value fails its rule.
            Assert.AreEqual(reactor.Energy > 1000 && reactor.Duration > 0, model.MatchesCharged, "matchesCharged");
            Assert.AreEqual(reactor.Trimmed is > 4, model.MatchesTrimmed, "matchesTrimmed");
        }
    }

    // Tags compare by name within one set, across two sets and against a literal, handles by identity without the version; an
    // absent operand gives nothing, which `or` lets a true side decide (specs/Schemas.md#computed-fields).
    [TestMethod]
    public void TagAndHandleComparisonsGiveTheValuesOfTheValuePath()
    {
        Wire.Rank?[] ranks = [null, Wire.Rank.Private, Wire.Rank.Public, Wire.Rank.Boss];
        Wire.Card.TeamTag?[] teams = [null, Wire.Card.TeamTag.Red, Wire.Card.TeamTag.Boss];
        Wire.ProfileHandle?[] viewers = [null, new Wire.ProfileHandle(1, 7), new Wire.ProfileHandle(2, 3)];
        var cards = new List<Wire.Card>();
        foreach (var kind in new[] { Wire.Card.KindTag.Minion, Wire.Card.KindTag.Boss, Wire.Card.KindTag.Elite })
        {
            foreach (var rank in ranks)
            {
                foreach (var team in teams)
                {
                    foreach (var viewer in viewers)
                    {
                        cards.Add(new Wire.Card { Kind = kind, RankOptional = rank, TeamOptional = team, Owner = new Wire.ProfileHandle(1), ViewerOptional = viewer });
                        cards.Add(new Wire.Card { Kind = kind, RankOptional = rank, TeamOptional = team, Owner = new Wire.ProfileHandle(1), ViewerOptional = viewer, IsPublic = true });
                    }
                }
            }
        }

        var count = 0;
        foreach (var card in cards)
        {
            AssertCard(card);
            var tally = new Wire.Tally { Ticks = count % 3 - 1, Kind = (Wire.Tally.KindTag)card.Kind, Owner = card.Owner, ViewerOptional = card.ViewerOptional?.WithoutVersion() };
            var tallied = tally.ToGesValue();
            Assert.AreEqual(Field(tallied, "big").AsBoolean(), tally.Big, "big");
            Assert.AreEqual(tally.Big, Model.Tally.FromGesValue(tallied).Big, "big of the model");
            count++;
        }

        Assert.AreEqual(216, count);
    }

    private static void AssertCard(Wire.Card card)
    {
        var value = card.ToGesValue();
        var model = Model.Card.FromGesValue(value);
        (string Name, bool Wire, bool Model)[] fields =
        [
            ("boss", card.Boss, model.Boss), ("notBoss", card.NotBoss, model.NotBoss), ("sameTeam", card.SameTeam, model.SameTeam),
            ("own", card.Own, model.Own), ("visible", card.Visible, model.Visible), ("hidden", card.Hidden, model.Hidden),
            ("ranked", card.Ranked, model.Ranked), ("guarded", card.Guarded, model.Guarded)
        ];
        var described = $"{card.Kind} {card.RankOptional} {card.TeamOptional} {card.ViewerOptional} {card.IsPublic}";
        foreach (var (name, wire, fromModel) in fields)
        {
            Assert.AreEqual(Field(value, name).AsBoolean(), wire, $"{name} of {described}");
            Assert.AreEqual(wire, fromModel, name);
        }

        // A public card is visible without a viewer; a private one only to its owner, whatever the viewer's version.
        Assert.AreEqual(card.IsPublic || card.ViewerOptional?.Id == 1, card.Visible, described);
        Assert.AreEqual(card.Kind == Wire.Card.KindTag.Boss && card.TeamOptional == Wire.Card.TeamTag.Boss, card.SameTeam, described);
    }

    // Aggregates over a List of the element and over an element that is a List, beside a List of the same name in the record
    // and with no elements; models, lazy Records, the value path and wire code give the numbers below.
    [TestMethod]
    public void NestedAggregatesReadTheListOfTheElement()
    {
        var steps = new List<Model.Step>
        {
            new([3, 4], [5, 6, 7], true, 3, new Model.StepCard([1])),
            new([], [8], false, null, new Model.StepCard([])),
            new([9], [], false, 0, new Model.StepCard([2, 3]))
        };
        AssertWorkflow(new Model.Workflow([1, 2], steps, [[1, 2, 3], [], [9]]), 3, 57, 8, 26, 104, null, 6, 4, 15);
        AssertWorkflow(new Model.Workflow([1, 2], [steps[0]], []), 2, 24, 7, 18, 72, 6, 1, 0, 0);
        AssertWorkflow(new Model.Workflow([1], [], [[]]), 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }

    private static void AssertWorkflow(Model.Workflow model, double counted, double summed, double chosen, double ticked, double mixed, double? partly, double pooled, double cells, double total)
    {
        var bytes = new byte[4096];
        var bound = Set().Schema("Workflow").Bind();
        var count = GesSchemaValues.Encode(bound, model.ToStoredValue(), bytes);
        var value = GesSchemaValues.Decode(bound, bytes.AsSpan(0, count)).Value;
        var wire = new Wire.Workflow();
        wire.Read(bytes.AsSpan(0, count));
        var converted = model.ToGesValue();
        (string Name, double? Expected, double? Model, double? Wire)[] fields =
        [
            ("counted", counted, model.Counted, wire.Counted), ("summed", summed, model.Summed, wire.Summed), ("chosen", chosen, model.Chosen, wire.Chosen),
            ("ticked", ticked, model.Ticked, wire.Ticked), ("mixed", mixed, model.Mixed, wire.Mixed), ("partly", partly, model.Partly, wire.Partly),
            ("pooled", pooled, model.Pooled, wire.Pooled), ("cells", cells, model.Cells, wire.Cells), ("total", total, model.Total, wire.Total)
        ];
        foreach (var (name, expected, fromModel, fromWire) in fields)
        {
            Assert.AreEqual(expected, fromModel, $"{name} of the model");
            Assert.AreEqual(expected, fromWire, $"{name} of the wire record");
            AssertNumber(Field(value, name), expected, name);
            AssertNumber(Field(converted, name), expected, $"{name} of the lazy Record");
        }

        Assert.AreEqual(model, Model.Workflow.FromGesValue(value));
    }

    // Counts and tests with a condition over records, integers, tags and handles; the second check has no score, so its conditions
    // give nothing, and `high` and `exact` compare integers beyond 2^53.
    [TestMethod]
    public void SelectorsCountAndTestTheElementsThatPass()
    {
        var first = new Model.ProfileHandle(1);
        List<Model.Check> checks = [new(6, [1, 4]), new(null, [9]), new(3, [2, 3, 1])];
        List<long> levels = [9007199254740992, 5, 9007199254740993];
        AssertChecklist(
            new Model.Checklist(2, first, true, checks, levels, [Model.Rank.Boss, Model.Rank.Public, Model.Rank.Boss], [new(2), new(1, 7)]),
            [1, 1.0 / 3.0, 2, 3, 2, 1],
            [true, false, false, true, false]);
        AssertChecklist(new Model.Checklist(null, null, true, [new(6, []), new(9, [5, 5])], [9007199254740993], [], [first]), [2, 1, 1, 2, 0, 1], [false, false, true, false, true]);
        AssertChecklist(new Model.Checklist(4, first, true, [new(5, [])], [1], [Model.Rank.Private], [first, new(2)]), [1, 1, 0, 1, 0, 0], [false, true, true, true, false]);
        AssertChecklist(new Model.Checklist(2, first, false, [], [], [], []), [0, null, 0, 0, 0, 0], [false, true, false, false, true]);
    }

    private static void AssertChecklist(Model.Checklist model, double?[] numbers, bool[] tests)
    {
        var bytes = new byte[256];
        var bound = Set().Schema("Checklist").Bind();
        var count = GesSchemaValues.Encode(bound, model.ToStoredValue(), bytes);
        var value = GesSchemaValues.Decode(bound, bytes.AsSpan(0, count)).Value;
        var wire = new Wire.Checklist();
        wire.Read(bytes.AsSpan(0, count));
        var converted = model.ToGesValue();
        (string Name, double Model, double Wire)[] counted =
        [
            ("done", model.Done, wire.Done), ("share", model.Share, wire.Share), ("noted", model.Noted, wire.Noted),
            ("opened", model.Opened, wire.Opened), ("bosses", model.Bosses, wire.Bosses), ("high", model.High, wire.High)
        ];
        foreach (var ((name, fromModel, fromWire), expected) in counted.Zip(numbers))
        {
            Assert.AreEqual(expected ?? double.NaN, fromModel, $"{name} of the model");
            Assert.AreEqual(expected ?? double.NaN, fromWire, $"{name} of the wire record");
            AssertNumber(Field(value, name), expected, name);
            AssertNumber(Field(converted, name), expected, $"{name} of the model's value");
        }

        (string Name, bool Model, bool Wire)[] tested =
        [
            ("missing", model.Missing, wire.Missing), ("scored", model.Scored, wire.Scored), ("ready", model.Ready, wire.Ready),
            ("watched", model.Watched, wire.Watched), ("exact", model.Exact, wire.Exact)
        ];
        foreach (var ((name, fromModel, fromWire), expected) in tested.Zip(tests))
        {
            Assert.AreEqual(expected, fromModel, $"{name} of the model");
            Assert.AreEqual(expected, fromWire, $"{name} of the wire record");
            Assert.AreEqual(GesValue.GesBoolean(expected), Field(value, name), name);
            Assert.AreEqual(GesValue.GesBoolean(expected), Field(converted, name), $"{name} of the model's value");
        }

        Assert.AreEqual(model, Model.Checklist.FromGesValue(value));
    }

    // Fields written `integer` are whole numbers of the language in models and wire records, exact beyond 2^53, and equal the
    // values of the runtime; `twice` negates twice, `flat` reads no element and `ratio` reads a required field behind an
    // optional record.
    [TestMethod]
    public void IntegerFieldsGiveExactIntegers()
    {
        List<Model.Check> checks = [new(6, [1, 4]), new(null, [9]), new(9, [2, 3, 1])];
        var full = new Model.Totals(checks, 9, 700, 9007199254740993, new(60), new(30));
        AssertTotals(
            full,
            [checks.Count(check => check.Passed), 6, checks.Sum(check => check.Passed ? check.Notes.Sum() : -1), -700, -673, 9, 100, int.MaxValue, 2147483648, 9007199254740991, 9007199254740989, 9000000000000000027, 120, 180],
            0.5,
            6);
        AssertTotals(
            new Model.Totals([], null, -1000, long.MinValue, new(100), null),
            [0, 0, 0, 3000, null, 5, 0, int.MinValue, 0, -9007199254740991, 9007199254740992, null, 150, null],
            null,
            0);
        Assert.AreEqual(typeof(long), typeof(Model.Totals).GetProperty(nameof(Model.Totals.Passed))!.PropertyType);
        Assert.AreEqual(typeof(long?), typeof(Wire.Totals).GetProperty(nameof(Wire.Totals.Wide))!.PropertyType);
    }

    private static void AssertTotals(Model.Totals model, long?[] expected, double? ratio, double flat)
    {
        var bytes = new byte[256];
        var bound = Set().Schema("Totals").Bind();
        var count = GesSchemaValues.Encode(bound, model.ToStoredValue(), bytes);
        var value = GesSchemaValues.Decode(bound, bytes.AsSpan(0, count)).Value;
        var wire = new Wire.Totals();
        wire.Read(bytes.AsSpan(0, count));
        var converted = model.ToGesValue();
        (string Name, long? Model, long? Wire)[] fields =
        [
            ("passed", model.Passed, wire.Passed), ("noted", model.Noted, wire.Noted), ("points", model.Points, wire.Points),
            ("offset", model.Offset, wire.Offset), ("extra", model.Extra, wire.Extra), ("kept", model.Kept, wire.Kept),
            ("clamped", model.Clamped, wire.Clamped), ("top", model.Top, wire.Top), ("over", model.Over, wire.Over),
            ("safe", model.Safe, wire.Safe), ("beyond", model.Beyond, wire.Beyond), ("wide", model.Wide, wire.Wide),
            ("width", model.Width, wire.Width), ("across", model.Across, wire.Across)
        ];
        foreach (var ((name, fromModel, fromWire), integer) in fields.Zip(expected))
        {
            Assert.AreEqual(integer, fromModel, $"{name} of the model");
            Assert.AreEqual(integer, fromWire, $"{name} of the wire record");
            foreach (var field in new[] { Field(value, name), Field(converted, name) })
            {
                Assert.AreEqual(integer is null, field.IsNothing, name);
                if (integer is { } present) Assert.AreEqual(present, field.AsInteger(), name);
            }
        }

        Assert.AreEqual(ratio, model.Ratio);
        Assert.AreEqual(ratio, wire.Ratio);
        Assert.AreEqual(flat, model.Flat);
        Assert.AreEqual(flat, wire.Flat);
        Assert.AreEqual(model.Passed > 0, model.Twice);
        Assert.AreEqual(model.Passed > 0, wire.Twice);
        AssertNumber(Field(value, "share"), model.Share, "share");
        AssertNumber(Field(value, "mixed"), wire.Mixed, "mixed");
        AssertNumber(Field(value, "halfSpare"), model.HalfSpare, "halfSpare");
        Assert.AreEqual(model, Model.Totals.FromGesValue(value));
    }

    // A model holds values outside the ranges of its schema; its integers then stay within their type.
    [TestMethod]
    public void IntegerFieldsOfAModelOutsideItsRangesStayWithinInt64()
    {
        var model = new Model.Totals([], long.MaxValue, long.MaxValue, 0, new(long.MaxValue), null);
        Assert.AreEqual(long.MinValue, model.Offset);
        Assert.AreEqual(150, model.Width);
        Assert.AreEqual(long.MaxValue, model.Wide);
    }

    // A computed field reads one of the elements that stands behind it in the recursive schema.
    [TestMethod]
    public void RecursiveRecordsReadLaterComputedFieldsOfTheirElements()
    {
        var model = new Model.Branch(1, [new(2, [new(3, []), new(4, [])]), new(5, [])]);
        var bytes = new byte[64];
        var bound = Set().Schema("Branch").Bind();
        var count = GesSchemaValues.Encode(bound, model.ToStoredValue(), bytes);
        var value = GesSchemaValues.Decode(bound, bytes.AsSpan(0, count)).Value;
        var wire = new Wire.Branch();
        wire.Read(bytes.AsSpan(0, count));
        foreach (var (name, expected, fromModel, fromWire) in new[] { ("below", 14.0, model.Below, wire.Below), ("grand", 2.0, model.Grand, wire.Grand), ("size", 2.0, model.Size, wire.Size) })
        {
            Assert.AreEqual(expected, fromModel, name);
            Assert.AreEqual(expected, fromWire, name);
            AssertNumber(Field(value, name), expected, name);
            AssertNumber(Field(model.ToGesValue(), name), expected, name);
        }

        Assert.AreEqual(14.0, model.Branches[0].Below);
        Assert.AreEqual(value, model.ToGesValue());
    }

    private static GesValue WithoutAbsent(GesValue value, string optional)
    {
        var fields = value.AsMap()!;
        var keys = new List<string>();
        var values = new List<GesValue>();
        for (var index = 0; index < fields.Length; index++)
        {
            if (fields.KeyAt(index) == optional && fields.ValueAt(index).IsNothing) continue;
            keys.Add(fields.KeyAt(index));
            values.Add(fields.ValueAt(index));
        }

        return GesValue.GesRecord(value.CustomTypeName!, keys.ToArray(), values.ToArray());
    }

    // A resolver answers a model's stored value, without the computed fields of the reactor and of its nested cells, and the
    // host computes them; the model's full value carries them and fails as an answer (specs/HostRuntime.md#handles).
    [TestMethod]
    public void AResolverAnswersTheStoredValueOfAModel()
    {
        var reactor = new Model.Reactor(600, 2, 0.1, null, [new Model.Cell(100), new Model.Cell(250)], 3, 4, 90, 2);
        var stored = reactor.ToStoredValue();
        Assert.IsNull(stored.AsMap()!.Get("power"));
        Assert.IsNull(Field(stored, "cells").AsList()[0].AsMap()!.Get("peak"));
        Assert.IsNotNull(Field(reactor.ToGesValue(), "cells").AsList()[0].AsMap()!.Get("peak"));
        Assert.AreEqual(reactor.ToGesValue(), Model.Reactor.FromGesValue(stored).ToGesValue());

        var (seen, codes) = Resolve(stored);
        Assert.IsEmpty(codes, string.Join("|", codes));
        CollectionAssert.AreEqual(new[] { "300W", "330W", "700W" }, seen, string.Join("|", seen));
        (seen, codes) = Resolve(reactor.ToGesValue());
        Assert.IsEmpty(seen);
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeInvalidHandleState }, codes);
    }

    // A resolver answers the model itself (specs/HostRuntime.md#model-answers): the host keeps its value with the computed
    // fields as it is, and reads give what the stored value gives.
    [TestMethod]
    public void AResolverAnswersTheModelItself()
    {
        var reactor = new Model.Reactor(600, 2, 0.1, null, [new Model.Cell(100), new Model.Cell(250)], 3, 4, 90, 2);
        var (seen, codes) = Resolve(new ModelAnswer(reactor));
        Assert.IsEmpty(codes, string.Join("|", codes));
        CollectionAssert.AreEqual(new[] { "300W", "330W", "700W" }, seen, string.Join("|", seen));
        (seen, codes) = Resolve(new ModelAnswer(reactor), checks: true);
        Assert.IsEmpty(codes, string.Join("|", codes));
        CollectionAssert.AreEqual(new[] { "300W", "330W", "700W" }, seen, string.Join("|", seen));
        IGesModel model = reactor;
        Assert.AreEqual("Reactor", model.SchemaName);
        Assert.AreEqual(Model.Reactor.SchemaHash, model.SchemaHash);
    }

    // The host trusts a model of the right schema; with model checks it checks the model's stored value like a Record.
    [TestMethod]
    public void ModelChecksRejectAModelOutsideItsSchema()
    {
        var reactor = new Model.Reactor(2_000_000, 2, 0.1, null, [], 3, 4, 90, 2);
        var (seen, codes) = Resolve(new ModelAnswer(reactor));
        Assert.IsEmpty(codes, string.Join("|", codes));
        Assert.AreEqual("1000000W", seen[0]);
        (seen, codes) = Resolve(new ModelAnswer(reactor), checks: true);
        Assert.IsEmpty(seen);
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeInvalidHandleState }, codes);
    }

    // A model of another schema, or of a schema with the same name and another hash, fails the read.
    [TestMethod]
    public void AModelOfAnotherSchemaFails()
    {
        foreach (var model in new IGesModel[] { new Model.Cell(100), new Impostor("Reactor", Model.Reactor.SchemaHash ^ 1) })
        {
            var (seen, codes) = Resolve(new ModelAnswer(model));
            Assert.IsEmpty(seen);
            CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeInvalidHandleState }, codes);
        }
    }

    // The model a resolver answers equals, as the host keeps it, the state the host derives from its stored value.
    [TestMethod]
    public void AModelAnswerReadsLikeItsStoredValue()
    {
        var random = new Random(16);
        for (var index = 0; index < 50; index++)
        {
            var cells = new List<Model.Cell>();
            for (var cell = random.Next(0, 5); cell > 0; cell--) cells.Add(new Model.Cell(random.Next(0, 5000)));
            var trim = random.Next(0, 3) == 0 ? (double?)null : random.Next(-20, 21) / 2.0;
            var reactor = new Model.Reactor(random.Next(0, 1_000_000), random.Next(0, 60_000) / 1000.0, random.Next(0, 51) / 100.0, trim, cells,
                random.Next(-1000, 1000), random.Next(0, 10_000) / 100.0, random.Next(0, 721) / 2.0, random.Next(0, 21) / 2.0);
            var whole = Resolve(new ModelAnswer(reactor), whole: true);
            var stored = Resolve(new Answer(reactor.ToStoredValue()), whole: true);
            Assert.IsEmpty(whole.Codes, string.Join("|", whole.Codes));
            CollectionAssert.AreEqual(stored.Seen, whole.Seen, "STORED " + string.Join("|", stored.Seen) + " WHOLE " + string.Join("|", whole.Seen));
        }
    }

    // Native code passes its own call to a resolver and reads the model it answered.
    [TestMethod]
    public void NativeCodeReadsTheModelOfItsOwnCall()
    {
        var reactor = new Model.Reactor(600, 2, 0.1, null, [], 3, 4, 90, 2);
        var type = HandleSet().HandleTypes.Single(handle => handle.Name == "Reactor");
        var call = new GesHandleResolveCall(GesHandle.Create("Reactor", GesValue.GesInteger(1)), type);
        ((IGesHandleResolver)new ModelAnswer(reactor)).Resolve(call);
        Assert.AreSame(reactor, call.Model);
        call = new GesHandleResolveCall(GesHandle.Create("Reactor", GesValue.GesInteger(1)), type);
        ((IGesHandleResolver)new Answer(reactor.ToStoredValue())).Resolve(call);
        Assert.IsNull(call.Model);
    }

    private static GesSchemaSet HandleSet()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "computed.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("computed.gess", File.ReadAllText(fixture) + "\nhandle @Reactor of :Reactor with id :Number integer between 0 and 9\n"));
    }

    private static (List<string> Seen, List<string> Codes) Resolve(GesValue state) => Resolve(new Answer(state));

    private static (List<string> Seen, List<string> Codes) Resolve(IGesHandleResolver resolver, bool checks = false, bool whole = false)
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "computed.gess");
        var set = HandleSet();
        var program = new GesProgramBuilder().WithHandleTypes(set.HandleTypes, GesHandleAccess.Unknown).AddScript(whole ? """
            module main
            on Read(reactor as @Reactor) {
              emit Out(value: (reactor as :Reactor) as :Text)
            }
            """ : """
            module main
            on Read(reactor as @Reactor) {
              emit Out(value: reactor.power as :Text)
              emit Out(value: reactor.boosted as :Text)
              emit Out(value: reactor.cells[:sum cell => cell.peak] as :Text)
            }
            """).Compile();
        var seen = new List<string>();
        var codes = new List<string>();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(set.HandleTypes.Single(handle => handle.Name == "Reactor"), resolver).WithModelChecks(checks).WithRuntimeObserver(new Errors(codes)).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), new Seen(seen));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Read", [new("reactor", GesValue.GesHandle(GesHandle.Create("Reactor", GesValue.GesInteger(1))))])));
        host.RunToCompletion();
        return (seen, codes);
    }

    private sealed class Answer(GesValue state) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call) => call.SetState(state);

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => null;
    }

    private sealed class ModelAnswer(IGesModel model) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call) => call.SetState(model);
    }

    private sealed class Impostor(string name, ulong hash) : IGesModel
    {
        public string SchemaName => name;

        public ulong SchemaHash => hash;

        public GesValue ToGesValue() => GesValue.GesNothing();

        public GesValue ToStoredValue() => GesValue.GesNothing();
    }

    private sealed class Errors(List<string> codes) : IGesRuntimeObserver
    {
        public void RuntimeError(GesDiagnostic diagnostic) => codes.Add(diagnostic.Code);
    }

    private sealed class Seen(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => seen.Add(message.Arguments.GetAsText(0));
    }
}
