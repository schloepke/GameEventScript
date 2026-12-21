// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Temporal.Model;
using Wire = GameEventScript.Tests.Generator.Temporal.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/temporal.gess: date and time values of every type, Duration
// forms and ranges, which generated code holds as GesDate and the other runtime types and writes as integers with a range.
// The Swift and TypeScript tests read the same bytes.
[TestClass]
public sealed class GesTemporalGeneratedCodeTests
{
    internal const string Bytes = "5d01b42e1da0531064898e40b49390253ada3903ef2598baeedcdb7f1b4ab9be47008ab97796baf0dc9b0a951643a5a5cf372d727d8f68545a00";

    private const string Document = ":Schema(:Plan)\ndue: '2026-12-16'\ncreatedAt: '2026-12-16T09:00Z'\nlocal: '20261216T1030'\nweek: '2026-W51'\n"
        + "span: 'P1Y2M3DT4H'\nestimate: 'PT36H'\nrepeat: 'P1W'\nholidays: ['2026-12-24', '2026-W52-5']\nbreaks: ['PT15M']\nuntil: '2027-01-01'\n";

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space, string? models = null)
        => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true, Documents = models is null, Models = models };

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "temporal.gess");
        var set = GesSchemaSet.Parse(new GesSchemaSource("temporal.gess", File.ReadAllText(fixture)));
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var typescript = Path.Combine(TestRepositoryPaths.Root, "implementation", "typescript", "Generated");
        var models = GesSchemaGenerator.ModelRoots(set, "temporal");
        var wire = GesSchemaGenerator.WireRoots(set, "temporal");
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "TemporalModel.g.cs")), GesSchemaGenerator.GenerateModels(set, models, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Temporal.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "TemporalModel.swift")), GesSchemaGenerator.GenerateModels(set, models, Options(GesSchemaLanguage.Swift, "TemporalModel")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "TemporalWire.g.cs")),
            GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Temporal.Wire", "GameEventScript.Tests.Generator.Temporal.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "TemporalWire.swift")), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.Swift, "TemporalWire", "TemporalModel")));
        var plain = new GesSchemaGenerateOptions { Language = GesSchemaLanguage.TypeScript };
        Assert.AreEqual(File.ReadAllText(Path.Combine(typescript, "TemporalModel.ts")), GesSchemaGenerator.GenerateModels(set, models, plain));
        Assert.AreEqual(File.ReadAllText(Path.Combine(typescript, "TemporalWire.ts")), GesSchemaGenerator.Generate(set, wire, parameters, plain));
    }

    [TestMethod]
    public void APlanPassesFromADocumentOverTheWireIntoTheModel()
    {
        var plan = Model.Plan.FromDocument(Document);
        Assert.AreEqual(GesDate.Parse("2026-12-16"), plan.Due);
        Assert.AreEqual(GesTime.Parse("17:00"), plan.RemindAt);
        Assert.AreEqual(GesYearMonth.Parse("2026-05"), plan.Month);
        Assert.AreEqual(GesDateTime.Parse("2026-12-16T10:30"), plan.Local);
        Assert.AreEqual(new GesDuration(0, 7, 0), plan.Repeat);
        Assert.AreEqual(GesDate.Parse("2026-12-25"), plan.Holidays[1]);
        Assert.AreEqual(new Model.Plan.UntilAlternative.Date(GesDate.Parse("2027-01-01")!.Value), plan.Until);
        Assert.AreEqual(plan, Model.Plan.FromDocument(plan.ToDocument()));

        var wire = new Wire.Plan();
        wire.CopyFrom(plan);
        Assert.AreEqual(Bytes, Convert.ToHexString(wire.ToBytes()).ToLowerInvariant());
        var read = new Wire.Plan();
        read.Read(wire.ToBytes());
        Assert.AreEqual(plan, read.ToModel());
        Assert.AreEqual(GesDuration.Parse("PT36H"), read.Estimate);

        var fields = read.ToGesValue().AsMap()!;
        Assert.AreEqual(GesValue.GesDate(GesDate.Parse("2026-12-16")!.Value), fields.Get("due")!.Value);
        Assert.AreEqual(GesValue.GesDuration(new GesDuration(14, 3, 4 * 3_600_000)), fields.Get("span")!.Value);
        Assert.AreEqual(plan, Model.Plan.FromGesValue(read.ToGesValue()));
        Assert.AreEqual(plan, Model.Plan.FromGesValue(plan.ToGesValue()));
    }

    [TestMethod]
    public void ComputedFieldsReadPartsAndCompareValues()
    {
        var plan = Model.Plan.FromDocument(Document);
        var wire = new Wire.Plan();
        wire.CopyFrom(plan);
        foreach (var (year, week, days, hour, holiday, breaks, planned, repeat) in new[]
                 {
                     (plan.DueYear, plan.DueWeek, plan.MonthDays, plan.LocalHour, plan.OnHoliday, plan.LongBreaks, plan.Planned, plan.RepeatDays),
                     (wire.DueYear, wire.DueWeek, wire.MonthDays, wire.LocalHour, wire.OnHoliday, wire.LongBreaks, wire.Planned, wire.RepeatDays)
                 })
        {
            Assert.AreEqual(2026L, year);
            Assert.AreEqual(202651L, week);
            Assert.AreEqual(31L, days);
            Assert.AreEqual(10L, hour);
            Assert.IsFalse(holiday);
            Assert.AreEqual(0L, breaks);
            Assert.IsFalse(planned);
            Assert.AreEqual(7L, repeat);
        }

        // Without the optional fields, an absent hour is absent and a Duration falls back to the span's days.
        var other = Model.Plan.FromDocument(":Schema(:Plan)\ndue: '2026-12-24'\ncreatedAt: '2026-12-16T09:00Z'\nweek: '2026-W51'\nspan: 'PT36H'\n"
            + "estimate: 'PT1H'\nholidays: ['2026-12-24']\nbreaks: ['PT2H', 'PT30M']\nuntil: '2027-01-01'\n");
        Assert.IsNull(other.LocalHour);
        Assert.IsTrue(other.OnHoliday);
        Assert.AreEqual(1L, other.LongBreaks);
        Assert.IsFalse(other.Planned);
        Assert.AreEqual(0L, other.RepeatDays);
        var fields = other.ToGesValue().AsMap()!;
        Assert.IsTrue(fields.Get("localHour")!.Value.IsNothing);
        Assert.AreEqual(GesValue.GesBoolean(true), fields.Get("onHoliday")!.Value);
    }

    [TestMethod]
    public void AValueOutsideItsFieldIsRefused()
    {
        var plan = Model.Plan.FromDocument(Document);
        var wire = new Wire.Plan();
        wire.CopyFrom(plan);
        wire.Due = GesDate.Parse("2031-01-01")!.Value;
        Assert.AreEqual(GesWireException.OutOfRange, Assert.ThrowsExactly<GesWireException>(() => wire.ToBytes()).Code);
        wire.CopyFrom(plan);
        wire.Estimate = new GesDuration(0, 1, 0);
        Assert.AreEqual(GesWireException.OutOfRange, Assert.ThrowsExactly<GesWireException>(() => wire.ToBytes()).Code);
        wire.CopyFrom(plan);
        wire.Estimate = GesDuration.Parse("PT41H")!.Value;
        Assert.AreEqual("estimate.milliseconds", Assert.ThrowsExactly<GesWireException>(() => wire.ToBytes()).Path);
    }

    [TestMethod]
    public void DeltasCarryTheChangedPartsOfADuration()
    {
        var baseline = new Wire.Plan();
        baseline.CopyFrom(Model.Plan.FromDocument(Document));
        var changed = new Wire.Plan();
        changed.CopyFrom(baseline);
        changed.Span = new GesDuration(14, 5, 4 * 3_600_000);
        changed.Week = GesYearWeek.Parse("2026-W52")!.Value;
        var delta = changed.ToDeltaBytes(baseline);
        var read = new Wire.Plan();
        read.CopyFrom(baseline);
        read.ReadDelta(delta, baseline);
        Assert.IsTrue(read.WireEquals(changed));
        Assert.AreEqual(new GesDuration(14, 5, 4 * 3_600_000), read.Span);
    }
}
