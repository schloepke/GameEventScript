// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Bound = GameEventScript.Tests.Generator.Roles.Bound;
using Model = GameEventScript.Tests.Generator.Roles.Model;
using Wire = GameEventScript.Tests.Generator.Roles.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in wire and model code of conformance/fixtures/SchemaGeneration/roles: groups that reference each other, a
// part reached from both roles, spatial fields in 2D and 3D, and model types of every supported field type.
[TestClass]
public sealed class GesRolesGeneratedCodeTests
{
    private static readonly string[] Files = ["World.gess", "Panels.gess", "View.gess"];

    private static GesSchemaSet Set()
    {
        var directory = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "roles");
        return GesSchemaSet.Parse([.. Files.Select(file => new GesSchemaSource(file, File.ReadAllText(Path.Combine(directory, file))))]);
    }

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space, bool values = false) => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = values };

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = Set();
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var wire = GesSchemaGenerator.WireRoots(set, "world");
        var model = GesSchemaGenerator.ModelRoots(set, "view");
        CollectionAssert.AreEqual(new[] { "World", "World_Cards", "Panel_Report" }, wire.ToArray());
        CollectionAssert.AreEqual(new[] { "Panel_Report", "WorldView" }, model.ToArray());
        var parameters = new GesSchemaParameters().With("worldWidth", "2000m");
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "RolesWire.g.cs")), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Roles.Wire", true)));
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "RolesModel.g.cs")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Roles.Model", true)));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "RolesWire.swift")), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.Swift, "RolesWire", true)));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "RolesModel.swift")), GesSchemaGenerator.GenerateModels(set, model, Options(GesSchemaLanguage.Swift, "RolesModel", true)));
        var bound = Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Roles.Bound", true);
        bound.Bindings = true;
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "RolesBound.g.cs")), GesSchemaGenerator.GenerateModels(set, model, bound));
        bound = Options(GesSchemaLanguage.Swift, "RolesBound", true);
        bound.Bindings = true;
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "RolesBound.swift")), GesSchemaGenerator.GenerateModels(set, model, bound));
        Assert.AreEqual("generate.usage", Assert.ThrowsExactly<GesGeneratorException>(() => GesSchemaGenerator.Generate(set, wire, parameters, bound)).Code);
    }

    private static Model.Panel_Report Report(string title = "Pump") => new(
        title,
        Model.Panel_Report.StatusTag.Warn,
        640,
        new GesPoint(1.5, 2.25),
        null,
        [new Model.Panel_Entry("left", 0.25), new Model.Panel_Entry("right", 1)],
        new Model.Panel_Report.ReadingAlternative.Number(42),
        Model.Panel_Report.AlarmsFlags.Power);

    [TestMethod]
    public void AModelRoundTripsThroughItsPlainValue()
    {
        var report = Report();
        var value = report.ToGesValue();
        Assert.AreEqual("Panel_Report", value.CustomTypeName);
        var fields = value.AsMap()!;
        // An absent optional field is left out, as the host keeps a state; a wire record's value keeps it as nothing.
        CollectionAssert.AreEqual(
            new[] { "title", "status", "load", "spot", "entries", "reading", "alarms" },
            Enumerable.Range(0, fields.Length).Select(fields.KeyAt).OrderBy(key => Array.IndexOf(new[] { "title", "status", "load", "spot", "entries", "reading", "alarms" }, key)).ToArray());
        Assert.AreEqual("Panel_Entry", fields.Get("entries")!.Value.AsList()[0].CustomTypeName, "A nested record is a Record, not an external value.");
        Assert.IsNull(fields.Get("note"), "An absent optional field is left out.");
        Assert.AreEqual(42L, fields.Get("reading")!.Value.AsInteger(), "A union holds its alternative's value.");
        Assert.AreEqual(report, Model.Panel_Report.FromGesValue(value));
        var other = Report();
        other.Note = "spare";
        other.Reading = new Model.Panel_Report.ReadingAlternative.Code("x");
        other.Alarms = Model.Panel_Report.AlarmsFlags.Heat | Model.Panel_Report.AlarmsFlags.Power;
        Assert.AreEqual(other, Model.Panel_Report.FromGesValue(other.ToGesValue()));
    }

    [TestMethod]
    public void AModelConvertsToAWireRecordAndBack()
    {
        var report = Report();
        var wire = new Wire.Panel_Report();
        wire.ReadGesValue(report.ToGesValue());
        Assert.AreEqual("Pump", wire.Title);
        Assert.HasCount(2, wire.Entries);
        Assert.AreEqual(report, Model.Panel_Report.FromGesValue(wire.ToGesValue()));
        var back = new Wire.Panel_Report();
        back.Read(wire.ToBytes());
        Assert.AreEqual(report, Model.Panel_Report.FromGesValue(back.ToGesValue()));
    }

    [TestMethod]
    public void ListsOfTextsSetTheirElementsFromStrings()
    {
        var cards = new Wire.World_Cards();
        cards.LabelsValues = ["red", "blue"];
        CollectionAssert.AreEqual(new[] { "red", "blue" }, cards.LabelsValues);
        var first = cards.Labels[0];
        cards.SetLabelsCount(1);
        Assert.AreSame(first, cards.Labels[0], "The record reuses its elements.");
        cards.Labels[0].SetValueUtf8("green"u8);
        var back = new Wire.World_Cards();
        back.Read(cards.ToBytes());
        CollectionAssert.AreEqual(new[] { "green" }, back.LabelsValues);
    }

    [TestMethod]
    public void ByteCountsAreExactBeforeWriting()
    {
        var wire = new Wire.Panel_Report();
        wire.ReadGesValue(Report().ToGesValue());
        var buffer = new byte[Wire.Panel_Report.MaxByteCount];
        Assert.AreEqual(wire.Write(buffer), wire.ByteCount());
        Assert.HasCount(wire.ByteCount(), wire.ToBytes());
        var baseline = new Wire.Panel_Report();
        Assert.AreEqual(wire.WriteDelta(baseline, buffer), wire.DeltaByteCount(baseline));
        CollectionAssert.AreEqual(buffer.AsSpan(0, wire.DeltaByteCount(baseline)).ToArray(), wire.ToDeltaBytes(baseline));
        wire.Title = "a title that is far too long";
        Assert.AreEqual(GesWireException.TooLong, Assert.ThrowsExactly<GesWireException>(() => wire.ByteCount()).Code);
    }

    [TestMethod]
    public void AModelValueThatDoesNotFitFailsOnTheWireSide()
    {
        var report = Report("a title that is far too long");
        var value = report.ToGesValue();
        Assert.AreEqual(report, Model.Panel_Report.FromGesValue(value), "The model value itself holds any text.");
        var wire = new Wire.Panel_Report();
        var failure = Assert.ThrowsExactly<GesWireException>(() => wire.ReadGesValue(value));
        Assert.AreEqual(GesWireException.TooLong, failure.Code);
        Assert.AreEqual("title", failure.Path);
    }

    [TestMethod]
    public void AValueThatDoesNotConvertNamesItsField()
    {
        var fields = Report().ToGesValue().AsMap()!;
        var keys = Enumerable.Range(0, fields.Length).Select(fields.KeyAt).ToArray();
        var values = keys.Select(key => key == "load" ? GesValue.GesFloat(640, GesQuantityUnit.UnitMeter) : fields.Get(key)!.Value).ToArray();
        var failure = Assert.ThrowsExactly<GesWireException>(() => Model.Panel_Report.FromGesValue(GesValue.GesRecord("Panel_Report", keys, values)));
        Assert.AreEqual(GesWireException.TypeMismatch, failure.Code);
        Assert.AreEqual("load", failure.Path);
        Assert.AreEqual("", Assert.ThrowsExactly<GesWireException>(() => Model.Panel_Report.FromGesValue(GesValue.GesRecord("Other", keys, values))).Path);
        var map = GesValue.GesMap(keys, keys.Select(key => fields.Get(key)!.Value).ToArray());
        Assert.AreEqual(Report(), Model.Panel_Report.FromGesValue(map), "A Map of only the fields reads too.");
    }

    [TestMethod]
    public void ANestedValueThatDoesNotConvertNamesItsPathAsTheWireSideDoes()
    {
        var fields = Report().ToGesValue().AsMap()!;
        var keys = Enumerable.Range(0, fields.Length).Select(fields.KeyAt).ToArray();
        var entry = GesValue.GesRecord("Panel_Entry", ["name", "level"], [GesValue.GesText("left"), GesValue.GesFloat(0.25, GesQuantityUnit.UnitMeter)]);
        foreach (var (entries, path) in new[]
        {
            (GesValue.GesList([entry]), "entries[].level"),
            (GesValue.GesList([GesValue.GesText("left")]), "entries[]"),
            (GesValue.GesText("left"), "entries"),
        })
        {
            var value = GesValue.GesRecord("Panel_Report", keys, keys.Select(key => key == "entries" ? entries : fields.Get(key)!.Value).ToArray());
            var failure = Assert.ThrowsExactly<GesWireException>(() => Model.Panel_Report.FromGesValue(value));
            Assert.AreEqual(GesWireException.TypeMismatch, failure.Code);
            Assert.AreEqual(path, failure.Path);
            Assert.AreEqual(path, Assert.ThrowsExactly<GesWireException>(() => new Wire.Panel_Report().ReadGesValue(value)).Path);
        }
    }

    [TestMethod]
    public void MissingAndNothingValuesHaveTheCodesOfTheWireSide()
    {
        var fields = Report().ToGesValue().AsMap()!;
        var keys = Enumerable.Range(0, fields.Length).Select(fields.KeyAt).ToArray();
        GesValue Without(string name) => GesValue.GesMap(keys.Where(key => key != name).ToArray(), keys.Where(key => key != name).Select(key => fields.Get(key)!.Value).ToArray());
        GesValue With(string name, GesValue held) => GesValue.GesMap(keys, keys.Select(key => key == name ? held : fields.Get(key)!.Value).ToArray());
        foreach (var (value, code, path) in new[]
        {
            (Without("title"), GesWireException.MissingField, "title"),
            (With("title", GesValue.GesNothing()), GesWireException.NothingValue, "title"),
            (With("entries", GesValue.GesList([GesValue.GesNothing()])), GesWireException.NothingValue, "entries[]"),
        })
        {
            var failure = Assert.ThrowsExactly<GesWireException>(() => Model.Panel_Report.FromGesValue(value));
            Assert.AreEqual(code, failure.Code);
            Assert.AreEqual(path, failure.Path);
            var wire = Assert.ThrowsExactly<GesWireException>(() => new Wire.Panel_Report().ReadGesValue(value));
            Assert.AreEqual(code, wire.Code);
            Assert.AreEqual(path, wire.Path);
        }

        Assert.AreEqual(Report(), Model.Panel_Report.FromGesValue(Without("note")), "An optional field may be left out.");
    }

    [TestMethod]
    public void ModelsCarryTheSchemaHashOfTheirWireRecords()
    {
        var hashes = new[] { Wire.Panel_Report.SchemaHash, Model.Panel_Report.SchemaHash, Bound.Panel_Report.SchemaHash };
        Assert.HasCount(1, hashes.Distinct());
    }

    [TestMethod]
    public void LetsAreStaticMembersInBaseUnits()
    {
        object[] values = [Wire.World_Body.Heaviest, Model.World_Body.Heaviest, Wire.World_Body.Wear, Model.World_Body.Wear, Wire.World_Cards.Deck];
        CollectionAssert.AreEqual(new object[] { 1000.0, 1000.0, 0.025, 0.025, 4L }, values);
    }

    [TestMethod]
    public void DefaultsFillWhatAModelOrValueLeavesOut()
    {
        var empty = new Model.RadarView();
        Assert.AreEqual(new Model.RadarView(500, 500, [], null, null, true), empty);
        var radar = new Model.RadarView(300, null, [1], Model.Side.Left);
        Assert.AreEqual(300.0, radar.Reach);
        Assert.AreEqual(Model.Side.Left, radar.Lead);
        Assert.IsTrue(radar.Active);
        Assert.AreEqual(Model.World_Body.HullTag.Light, new Model.World_Body().Hull);

        var read = Model.RadarView.FromGesValue(GesValue.GesMap(["contacts", "side"], [GesValue.GesList([]), GesValue.GesTag("right")]));
        Assert.AreEqual(new Model.RadarView(500, 500, [], Model.Side.Right, Model.Side.Right, true), read);
        var kept = Model.RadarView.FromGesValue(GesValue.GesMap(["contacts", "side", "lead"], [GesValue.GesList([]), GesValue.GesTag("right"), GesValue.GesNothing()]));
        Assert.IsNull(kept.Lead);
        var bound = Bound.RadarView.FromGesValue(GesValue.GesMap(["range", "contacts"], [GesValue.GesFloat(7, GesQuantityUnit.UnitMeter), GesValue.GesList([])]));
        Assert.AreEqual(7.0, bound.Reach);

        var body = new Wire.World_Body();
        body.ReadGesValue(GesValue.GesMap(["mass"], [GesValue.GesInteger(3, GesQuantityUnit.UnitKilogram)]));
        Assert.AreEqual(Wire.World_Body.HullTag.Light, body.Hull);
    }

    [TestMethod]
    public void ALeftOutRecordTakesItsRecordDefault()
    {
        var view = new Model.WorldView();
        Assert.AreEqual(new Model.Tuning(1, Model.Tuning.ModeTag.Soft, 100, 100), view.Tuning, "[:] gives every field its own default.");
        Assert.AreEqual(new Model.Rig(null, 1, null, new Model.Tuning(0.5)), view.Rig, "A nested literal fills in the record it names.");
        Assert.AreEqual(view.Rig.Tuning, view.Rig.Spare, "A field left out of a literal takes the sibling it defaults to.");
        Assert.AreEqual(1, view.Rig.Level);
        Assert.IsNull(view.Rig.Note);
        Assert.AreEqual(new Model.Tuning(1.5, Model.Tuning.ModeTag.Hard, 2000, 2000), view.Boost, "A field that defaults to a named field takes its value.");

        var built = new Model.WorldView(1, 0, new GesVector(0, 0), [], null, [], null, null);
        Assert.AreEqual(view.Boost, built.Boost);
        Assert.AreEqual(new Model.Tuning(), new Model.WorldView(1, 0, new GesVector(0, 0), [], null, [], null, null, boost: new Model.Tuning()).Boost);

        var fields = built.ToGesValue().AsMap()!;
        var keys = Enumerable.Range(0, fields.Length).Select(fields.KeyAt).Where(key => key is not ("rig" or "tuning" or "boost")).ToArray();
        Assert.AreEqual(built, Model.WorldView.FromGesValue(GesValue.GesMap(keys, keys.Select(key => fields.Get(key)!.Value).ToArray())));
    }

    [TestMethod]
    public void TakenFieldsAdoptTheInterfaceOfTheirSchema()
    {
        Model.IGear gear = new Model.GearView(3, "drill", Model.Side.Left, 2, Model.GearView.GradeTag.High);
        Model.IPart part = gear;
        Assert.AreEqual("drill", part.Label);
        Assert.AreEqual(Model.Side.Left, part.Side);
        Assert.AreEqual(2.0, gear.Weight);
        Model.IRadarView echo = new Model.RadarEcho(500, null, [], null, null, true, 0.5);
        Assert.AreEqual(500.0, echo.Reach);
        Assert.IsInstanceOfType<Model.IRadarView>(new Model.RadarView());
        Assert.IsNotInstanceOfType<Model.IGear>(new Model.GearPreset());
        Assert.IsNull(new Model.GearPreset().Weight);
    }

    [TestMethod]
    public void ComputedFieldsDeriveTheValuesOfAScriptRecord()
    {
        // depth: reach - range * strength; a percentage scales the quantity on its left.
        var echo = new Model.RadarEcho(500, 600, [], null, null, true, 0.25);
        Assert.AreEqual(475.0, echo.Depth);
        var value = echo.ToGesValue();
        Assert.AreEqual(GesValue.GesInteger(475, GesQuantityUnit.UnitMeter), Field(value, "depth"));
        Assert.AreEqual(echo, Model.RadarEcho.FromGesValue(value));
        // burden: mass + wear, with wear the let 2.5%; models and wire records derive it alike.
        Assert.AreEqual(205.0, new Model.World_Body(200).Burden);
        var body = new Wire.World_Body { Mass = 200 };
        Assert.AreEqual(205.0, body.Burden);
        Assert.AreEqual(GesValue.GesInteger(205, GesQuantityUnit.UnitKilogram), Field(body.ToGesValue(), "burden"));
    }

    private static GesValue Field(GesValue record, string name) => record.AsMap()!.Get(name) ?? throw new AssertFailedException($"The record has no field {name}.");

    [TestMethod]
    public void BoundModelsAlsoConvertToPlainValues()
    {
        var value = Report().ToGesValue();
        var bound = Bound.Panel_Report.FromGesValue(value);
        Assert.AreEqual(value, bound.ToGesValue());
        Assert.AreEqual(bound, Bound.Panel_Report.FromExternalValue(bound.ToExternalValue()));
    }

    [TestMethod]
    public void ARootOfAnotherGroupIsAPartWithoutItsGroup()
    {
        var layout = GesSchemaGenerator.Layout(Set(), GesSchemaGenerator.WireRoots(Set(), "world"), new GesSchemaParameters().With("worldWidth", "2000m"));
        StringAssert.Contains(layout, "\"name\": \"Panel_Badge\"");
        Assert.IsFalse(layout.Contains("\"name\": \"Panel\"", StringComparison.Ordinal));
        Assert.IsFalse(layout.Contains("Panel_Log", StringComparison.Ordinal));
        Assert.IsFalse(layout.Contains("BotView", StringComparison.Ordinal));
    }

    [TestMethod]
    public void SpatialFieldsUseTheRuntimeTypesIn2DAnd3D()
    {
        var world = new Wire.World { Tick = 7, Arena = new GesVector(2000, 1500) };
        world.Bots.Add(new Wire.World_Bot { Id = 3, Position = new GesPoint(12.34, 56.78), Velocity = new GesVector(-1.5, 2.25, 0.5), Body = new Wire.World_Body { Mass = 120 } });
        world.Bots[0].SetToken([0xa0, 0x00, 0xff]);
        var read = new Wire.World { Arena = new GesVector(0, 0, 9) };
        read.Read(world.ToBytes());
        Assert.AreEqual(new GesVector(2000, 1500), read.Arena, "A 2D field reads its omitted axis as zero.");
        Assert.AreEqual(new GesPoint(12.34, 56.78), read.Bots[0].Position);
        Assert.AreEqual(new GesVector(-1.5, 2.25, 0.5), read.Bots[0].Velocity);
        CollectionAssert.AreEqual(new byte[] { 0xa0, 0x00, 0xff }, read.Bots[0].Token.ToArray(), "Bytes need not be UTF-8.");
        Assert.IsTrue(read.WireEquals(world));
    }

    [TestMethod]
    public void ANonzeroOmittedAxisIsATypeMismatch()
    {
        var world = new Wire.World { Arena = new GesVector(1, 2, 3) };
        var error = Assert.ThrowsExactly<GesWireException>(() => world.ToBytes());
        Assert.AreEqual(GesWireException.TypeMismatch, error.Code);
        Assert.AreEqual("arena", error.Path);
        var bot = new Wire.World { };
        bot.Bots.Add(new Wire.World_Bot { Position = new GesPoint(1, 1, 1) });
        error = Assert.ThrowsExactly<GesWireException>(() => bot.ToBytes());
        Assert.AreEqual(GesWireException.TypeMismatch, error.Code);
        Assert.AreEqual("bots[].position", error.Path);
        var baseline = new Wire.World();
        var delta = new byte[Wire.World.MaxByteCount];
        error = Assert.ThrowsExactly<GesWireException>(() => world.WriteDelta(baseline, delta));
        Assert.AreEqual(GesWireException.TypeMismatch, error.Code);
    }

    [TestMethod]
    public void ModelsCompareByValue()
    {
        static Model.BotView Bot() => new()
        {
            Bot = 4,
            Name = "Ada",
            Position = new GesPoint(1, 2),
            Body = new Model.World_Body(80, Model.World_Body.HullTag.Heavy),
            Facing = new Model.BotView.FacingAlternative.Tag(Model.BotView.FacingTagTag.North),
            Marks = { new GesPoint(0, -0.0), new GesPoint(3, 4) },
            Units = { new Model.BotView.UnitsItemAlternative.Text("x"), new Model.BotView.UnitsItemAlternative.World_Body(new Model.World_Body()) },
            Grid = { new List<long> { 1, 2 }, new List<long>() },
            Rolls = { 6, 3 },
            Hints = { Model.Side.Left }
        };

        var left = Bot();
        var right = Bot();
        right.Marks[0] = new GesPoint(0, 0);
        Assert.AreEqual(left, right, "0 and -0 are equal.");
        Assert.AreEqual(left.GetHashCode(), right.GetHashCode());
        Assert.IsTrue(left == right);
        right.Grid[0].Add(3);
        Assert.AreNotEqual(left, right);
        right = Bot();
        right.Facing = new Model.BotView.FacingAlternative.Quantity(0);
        Assert.AreNotEqual(left, right);
        right.Facing = null;
        Assert.AreNotEqual(left, right);
        var view = new Model.WorldView { Bots = { left }, Badge = new Model.Panel_Badge("hi") };
        Assert.AreEqual(view, new Model.WorldView { Bots = { Bot() }, Badge = new Model.Panel_Badge("hi") });
    }

    [TestMethod]
    public void ModelDefaultsAreZeroValues()
    {
        var bot = new Model.BotView();
        Assert.AreEqual("", bot.Name);
        Assert.AreEqual("", bot.Team);
        Assert.AreEqual(GesPoint.Zero, bot.Position);
        Assert.IsNull(bot.Radar);
        Assert.IsNull(bot.Facing);
        Assert.IsNull(bot.Note);
        Assert.IsEmpty(bot.Marks);
        Assert.AreEqual(new Model.World_Body(), bot.Body);
    }

    [TestMethod]
    public void ModelRunsRejectWireOptions()
    {
        var error = Assert.ThrowsExactly<GesGeneratorException>(() => GesSchemaGenerator.GenerateModels(Set(), ["WorldView"], new GesSchemaGenerateOptions { CheckedExclusivity = true }));
        Assert.AreEqual("generate.usage", error.Code);
        error = Assert.ThrowsExactly<GesGeneratorException>(() => GesSchemaGenerator.GenerateModels(Set(), ["WorldView"], new GesSchemaGenerateOptions { Models = "Model" }));
        Assert.AreEqual("generate.usage", error.Code);
        error = Assert.ThrowsExactly<GesGeneratorException>(() => GesSchemaGenerator.ModelLayout(GesSchemaSet.Parse("message M()\n"), ["M"]));
        Assert.AreEqual("generate.usage", error.Code);
        error = Assert.ThrowsExactly<GesGeneratorException>(() => GesSchemaGenerator.ModelLayout(GesSchemaSet.Parse("schema :A as { m: :Range }\n"), ["A"]));
        Assert.AreEqual("generate.unsupported", error.Code);
    }
}

// Generated models with --bindings: scripts read and construct them as external types.
[TestClass]
public sealed class GesRolesBindingTests
{
    private const string Script = """
        on Start(view) {
          let bot be view.bots[1]
          let made be :World_Body(fields: [mass: 90kg, hull: #light])
          let radar be :RadarView(fields: [range: 300m, contacts: [1, 2]])
          let built be :BotView(fields: [bot: 7, name: 'Bo', alive: true, health: 50%, speed: 2.5, heading: 90°, mood: #angry, team: 'blue', position: :Point(3m, 4m),
            velocity: :Vector(1m, 0m), body: made, radar: radar, facing: #north, marks: [:Point(1m, 1m)], units: ['x', made], grid: [[1, 2]], rolls: :Dice[6, 3],
            seal: :Bytes("a0ff"), chunks: [:Bytes[1], :Bytes[]], status: [armed:, cloaked: false], ranks: [[gold:, silver:], [:]], hints: [#left, #right]])
          emit Seen(name: bot.name, x: bot.position.x, mass: bot.body.mass, radar: bot.radar, facing: bot.facing, units: bot.units[:count], hint: bot.hints[1], built: built,
            bad: :World_Body(fields: [mass: 90m, hull: #light]), unknown: :World_Body(fields: [mass: 1kg, hull: #light, extra: 1]), copied: :World_Body(fields: made.fields))
        }
        """;

    private sealed class Seen : IGesNativeMessageHandler
    {
        public GameEventScriptMessage? Message { get; private set; }

        public void Handle(GameEventScriptMessage message, GesContext context) => Message = message;
    }

    [TestMethod]
    public void ScriptsReadAndConstructGeneratedRecords()
    {
        var types = new Bound.GesTypes();
        var program = new GesProgramBuilder().WithExternalTypeCatalog(types).AddScript(Script, "bound.ges").Compile();
        var host = GameEventScriptHost.CreateBuilder().WithExternalTypeRegistry(types).Build();
        host.Load(program);
        var seen = new Seen();
        host.Subscribe(GesMessageSignature.Create("Seen", ["name", "x", "mass", "radar", "facing", "units", "hint", "built", "bad", "unknown", "copied"]), seen);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var view = new Bound.WorldView { Tick = 1 };
        view.Bots.Add(new Bound.BotView
        {
            Bot = 4,
            Name = "Ada",
            Position = new GesPoint(2, 5),
            Body = new Bound.World_Body(120, Bound.World_Body.HullTag.Heavy),
            Facing = new Bound.BotView.FacingAlternative.Quantity(45),
            Units = { new Bound.BotView.UnitsItemAlternative.Text("a") },
            Hints = { Bound.Side.Right }
        });
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create("Start", [new("view", view.ToExternalValue())])));
        Assert.AreEqual(GesExecutionState.Completed, host.RunToCompletion().State);
        var arguments = seen.Message!.Arguments;
        Assert.AreEqual("Ada", arguments[0].AsText());
        Assert.AreEqual(2d, arguments[1].AsNumber());
        Assert.AreEqual(GesQuantityUnit.UnitMeter, arguments[1].ValueUnit);
        Assert.AreEqual(120d, arguments[2].AsNumber());
        Assert.IsTrue(arguments[3].IsNothing, "An absent optional record reads as nothing.");
        Assert.AreEqual(45d, arguments[4].AsNumber());
        Assert.AreEqual(1L, arguments[5].AsInteger());
        Assert.AreEqual("right", arguments[6].AsText());
        var built = Bound.BotView.FromExternalValue(arguments[7]);
        Assert.IsNotNull(built);
        Assert.AreEqual(7L, built.Bot);
        Assert.AreEqual(0.5, built.Health);
        Assert.AreEqual(Bound.BotView.MoodTag.Angry, built.Mood);
        Assert.AreEqual(new GesPoint(3, 4), built.Position);
        Assert.AreEqual(new Bound.World_Body(90, Bound.World_Body.HullTag.Light), built.Body);
        Assert.AreEqual(new Bound.RadarView(300, null, [1, 2], null), built.Radar);
        Assert.AreEqual(new Bound.BotView.FacingAlternative.Tag(Bound.BotView.FacingTagTag.North), built.Facing);
        Assert.IsNull(built.Note);
        Assert.HasCount(2, built.Units);
        Assert.AreEqual(new Bound.BotView.UnitsItemAlternative.World_Body(new Bound.World_Body(90, Bound.World_Body.HullTag.Light)), built.Units[1]);
        CollectionAssert.AreEqual(new List<long> { 1, 2 }, built.Grid[0]);
        CollectionAssert.AreEqual(new List<int> { 6, 3 }, built.Rolls);
        CollectionAssert.AreEqual(new[] { Bound.Side.Left, Bound.Side.Right }, built.Hints);
        Assert.AreEqual(Bound.BotView.StatusFlags.Armed, built.Status);
        CollectionAssert.AreEqual(new[] { Bound.BotView.RanksItemFlags.Gold | Bound.BotView.RanksItemFlags.Silver, default }, built.Ranks);
        Assert.IsTrue(arguments[8].IsNothing, "A value of another unit constructs nothing.");
        Assert.IsTrue(arguments[9].IsNothing, "A field that the type does not declare constructs nothing.");
        Assert.AreEqual(new Bound.World_Body(90, Bound.World_Body.HullTag.Light), Bound.World_Body.FromExternalValue(arguments[10]), "The fields of a record construct an equal record.");
    }

    [TestMethod]
    public void ASetRefusesATypeThatTheNextCatalogDeclares()
    {
        var first = new Bound.GesTypes();
        Assert.ThrowsExactly<ArgumentException>(() => new Bound.GesTypes(first));
        CollectionAssert.AreEqual(
            new[] { "World_Body", "RadarView", "BotView", "GearPreset", "GearView", "Panel_Badge", "Panel_Entry", "Panel_Report", "RadarEcho", "Tuning", "Rig", "WorldView" },
            new Bound.GesTypes().Types.Select(type => type.Name).ToArray());
    }
}
