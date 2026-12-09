// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Generator;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Unions.Model;
using Wire = GameEventScript.Tests.Generator.Unions.Wire;

namespace GameEventScript.Tests.Generator;

// The checked-in code of conformance/fixtures/SchemaGeneration/unions.gess: a named union generates one type that every
// field of it takes, while a union that flattens it keeps a type of its field.
[TestClass]
public sealed class GesUnionsGeneratedCodeTests
{
    private static GesSchemaSet Set()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "unions.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("unions.gess", File.ReadAllText(fixture)));
    }

    private static GesSchemaGenerateOptions Options(GesSchemaLanguage language, string space, string? models = null)
        => new() { Language = language, Namespace = space, Access = GesSchemaAccess.Internal, Values = true, Models = models };

    [TestMethod]
    public void CheckedInCodeIsCurrent()
    {
        var set = Set();
        var csharp = Path.Combine(TestRepositoryPaths.CSharpDirectory, "GameEventScript.Generator", "tests", "Generated");
        var swift = Path.Combine(TestRepositoryPaths.Root, "implementation", "swift", "GameEventScriptConformance", "Tests", "GameEventScriptConformanceTests", "Generated");
        var models = GesSchemaGenerator.ModelRoots(set, "commands");
        var wire = GesSchemaGenerator.WireRoots(set, "commands");
        var parameters = new GesSchemaParameters();
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "UnionsModel.g.cs")), GesSchemaGenerator.GenerateModels(set, models, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Unions.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "UnionsModel.swift")), GesSchemaGenerator.GenerateModels(set, models, Options(GesSchemaLanguage.Swift, "UnionsModel")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(csharp, "UnionsWire.g.cs")),
            GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.CSharp, "GameEventScript.Tests.Generator.Unions.Wire", "GameEventScript.Tests.Generator.Unions.Model")));
        Assert.AreEqual(File.ReadAllText(Path.Combine(swift, "UnionsWire.swift")), GesSchemaGenerator.Generate(set, wire, parameters, Options(GesSchemaLanguage.Swift, "UnionsWire", "UnionsModel")));
    }

    [TestMethod]
    public void EveryFieldOfANamedUnionTakesItsType()
    {
        Assert.AreEqual(typeof(Model.Speed), typeof(Model.Cruise).GetProperty("Speed")!.PropertyType);
        Assert.AreEqual(typeof(List<Model.Speed>), typeof(Model.Patrol).GetProperty("Legs")!.PropertyType);
        Assert.AreEqual(typeof(Model.Reach), typeof(Model.Patrol).GetProperty("Reach")!.PropertyType);
        // Flattened into a bigger union, a named union keeps the field's own type.
        Assert.AreEqual(typeof(Model.Cruise.OtherAlternative), typeof(Model.Cruise).GetProperty("Other")!.PropertyType);
        Assert.AreEqual(typeof(Model.Cruise.ReachAlternative), typeof(Model.Cruise).GetProperty("Reach")!.PropertyType);
        Assert.AreEqual(typeof(Model.Course), typeof(Model.Patrol).GetProperty("Course")!.PropertyType);

        Model.Speed speed = new Model.Speed.Tag(Model.DriveSpeed.FullReverse);
        var head = new Model.Head(new Model.Bearing.Point("north"), speed, turnSpeed: speed);
        var cruise = new Model.Cruise(speed, null, new Model.Cruise.OtherAlternative.Text("slow"));
        var patrol = new Model.Patrol([speed, new Model.Speed.Percentage(0.5)], new Model.Reach.Mode(Model.Reach.ModeTag.Far), new Model.Course.Boolean(true));
        Assert.AreEqual(head.Speed, cruise.Speed);
        Assert.AreEqual(head.TurnSpeed, patrol.Legs[0]);
    }

    [TestMethod]
    public void MessagesRoundTrip()
    {
        var head = new Model.Head(new Model.Bearing.Degrees(90), new Model.Speed.Tag(Model.DriveSpeed.Max));
        Assert.AreEqual(head, Model.Head.FromMessage(head.ToMessage()));

        var reach = new Model.Reach.List([new Model.Reach.ListItemAlternative.Text("x"), new Model.Reach.ListItemAlternative.Quantity(3)]);
        var patrol = new Model.Patrol([new Model.Speed.Quantity(2)], reach, new Model.Course.Tag(Model.DriveSpeed.Stop));
        Assert.AreEqual(patrol, Model.Patrol.FromMessage(patrol.ToMessage()));

        var bound = new Model.Patrol([], new Model.Reach.Bound(new Model.Bound(1, 2)), new Model.Course.Percentage(0.25));
        Assert.AreEqual(bound, Model.Patrol.FromMessage(bound.ToMessage()));

        var lenient = Model.Head.FromMessageLenient(GameEventScriptMessage.Create("Head", [new GesMessageArgument("bearing", GesValue.GesFloat(45, GesQuantityUnit.UnitDegree))]));
        Assert.AreEqual(new Model.Head(new Model.Bearing.Degrees(45)), lenient);
    }

    [TestMethod]
    public void WireConvertsToTheNamedUnions()
    {
        var commands = new Model.Commands(new Model.Commands.Case.Patrol(new Model.Patrol(
            [new Model.Speed.Tag(Model.DriveSpeed.Reverse), new Model.Speed.Percentage(1)],
            new Model.Reach.List([new Model.Reach.ListItemAlternative.Tag(Model.DriveSpeed.Max)]),
            new Model.Course.Boolean(false))));
        var wire = new Wire.Commands();
        wire.CopyFrom(commands);
        Assert.AreEqual(commands, wire.ToModel());
        Assert.AreEqual(commands.ToMessage(), wire.ToMessage());

        var read = new Wire.Commands();
        read.Read(wire.ToBytes());
        Assert.AreEqual(commands, read.ToModel());
    }
}
