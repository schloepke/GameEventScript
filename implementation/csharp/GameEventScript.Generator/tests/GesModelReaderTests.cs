// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using ComputedModel = GameEventScript.Tests.Generator.Computed.Model;
using ContactModel = GameEventScript.Tests.Generator.Contacts.Model;
using FailuresModel = GameEventScript.Tests.Generator.Failures.Model;
using IntegersModel = GameEventScript.Tests.Generator.Integers.Model;
using OpenContent = GameEventScript.Tests.Generator.Open.Content;
using OpenFull = GameEventScript.Tests.Generator.Open.Full;
using OpenModel = GameEventScript.Tests.Generator.Open.Model;
using PackedModel = GameEventScript.Tests.Generator.Packed.Model;
using SensedModel = GameEventScript.Tests.Generator.Sensed.Model;
using SetsModel = GameEventScript.Tests.Generator.Sets.Model;
using ShieldModel = GameEventScript.Tests.Generator.Shield.Model;
using TemporalModel = GameEventScript.Tests.Generator.Temporal.Model;
using UnionsModel = GameEventScript.Tests.Generator.Unions.Model;

namespace GameEventScript.Tests.Generator;

// Generic code over the checked-in generated models: every message model and every set with parameters converts to a message of
// its name and back through its reader, and schema models read back from both values they give (specs/Schemas.md#generic-code-over-models).
// Mirrors the Swift tests (GeneratedModelProtocolTests).
[TestClass]
public sealed class GesModelReaderTests
{
    private sealed class Registry
    {
        internal readonly Dictionary<string, Func<GameEventScriptMessage, object>> Handlers = new(StringComparer.Ordinal);

        internal void On<TModel>(GesMessageModelReader<TModel> reader, Func<TModel, object> handle)
            where TModel : IGesMessageModel
            => Handlers.Add(reader.MessageName, message => handle(reader.Read(message)));
    }

    [TestMethod]
    public void EveryMessageModelReadsItsMessageBack()
    {
        var covered = new HashSet<Type>();
        void Check<TModel>(GesMessageModelReader<TModel> reader, string name, TModel model)
            where TModel : IGesMessageModel, IEquatable<TModel>
        {
            covered.Add(typeof(TModel));
            var message = model.ToMessage();
            Assert.AreEqual(name, reader.MessageName);
            Assert.AreEqual(name, model.MessageName);
            Assert.AreEqual(name, message.Name);
            Assert.AreEqual(model.SchemaHash, reader.SchemaHash);
            Assert.IsTrue(model.Equals(reader.Read(message)), name);
            var other = Assert.ThrowsExactly<GesWireException>(() => reader.Read(GameEventScriptMessage.Create("Other")));
            Assert.AreEqual((GesWireException.TypeMismatch, ""), (other.Code, other.Path));
            Assert.ThrowsExactly<ArgumentNullException>(() => reader.Read(null!));
        }

        var move = new SetsModel.MoveTo(new GesPoint(1.5, -2, 3), "north", fast: true);
        Check(SetsModel.MoveTo.ModelReader, "MoveTo", move);
        Check(SetsModel.MoveTo.ModelReader, "MoveTo", new SetsModel.MoveTo(new GesPoint(1, 2, 3)));
        Check(SetsModel.Stop.ModelReader, "Stop", new SetsModel.Stop());
        Check(SetsModel.Land.ModelReader, "Land", new SetsModel.Land(slow: true));
        Check(SetsModel.DroneCommands.ModelReader, "DroneCommands", new SetsModel.DroneCommands(new SetsModel.DroneCommands.Case.MoveTo(move), [new SetsModel.DroneId(7)], urgent: true));
        Check(SetsModel.DroneCommands.ModelReader, "DroneCommands", new SetsModel.DroneCommands(new SetsModel.DroneCommands.Case.Stop(new SetsModel.Stop())));
        Check(SetsModel.Landing.ModelReader, "Landing", new SetsModel.Landing(new SetsModel.Landing.Case.Land(new SetsModel.Land())));
        Check(SetsModel.Squads.ModelReader, "Squads", new SetsModel.Squads(new SetsModel.Squads.Case.Stop(new SetsModel.Stop()), 3, 4, "red"));
        // The type takes the message suffix of its generation, the message keeps its declared name.
        Check(ShieldModel.ShieldMessage.ModelReader, "Shield", new ShieldModel.ShieldMessage(12.5));
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts()) Check(SensedModel.Sensed.ModelReader, "Sensed", new SensedModel.Sensed("nose", contact));
        // A List of nested records, each a lazy Record of its own in the message.
        var contacts = new GesHandleStateBenchmarkTests.ContactResolver();
        contacts.Advance();
        Check(ContactModel.SweepCompleted.ModelReader, "SweepCompleted", contacts.Sweep());
        Check(ContactModel.SweepCompleted.ModelReader, "SweepCompleted", new ContactModel.SweepCompleted("radar", []));
        Check(IntegersModel.Tally.ModelReader, "Tally", new IntegersModel.Tally(int.MinValue, int.MaxValue));
        Check(IntegersModel.Tallies.ModelReader, "Tallies", new IntegersModel.Tallies(new IntegersModel.Tallies.Case.Tally(new IntegersModel.Tally(1, 2)), 2147483648));
        Check(UnionsModel.Head.ModelReader, "Head", new UnionsModel.Head(new UnionsModel.Bearing.Degrees(90), new UnionsModel.Speed.Percentage(0.5)));
        Check(UnionsModel.Cruise.ModelReader, "Cruise", new UnionsModel.Cruise(new UnionsModel.Speed.Quantity(3), null, new UnionsModel.Cruise.OtherAlternative.Text("far")));
        Check(UnionsModel.Patrol.ModelReader, "Patrol",
            new UnionsModel.Patrol([new UnionsModel.Speed.Tag(UnionsModel.DriveSpeed.Max)], new UnionsModel.Reach.Bound(new UnionsModel.Bound(1, 2)), new UnionsModel.Course.Boolean(true)));
        // Date and time arguments: the runtime's value types in the message.
        var due = new TemporalModel.Due(GesInstant.Parse("2026-12-16T09:00Z")!.Value, GesDuration.Parse("PT36H"));
        Check(TemporalModel.Due.ModelReader, "Due", due);
        Check(TemporalModel.Due.ModelReader, "Due", new TemporalModel.Due(default));
        Check(TemporalModel.Deadlines.ModelReader, "Deadlines", new TemporalModel.Deadlines(new TemporalModel.Deadlines.Case.Due(due), GesYearWeek.Parse("2026-W51")!.Value));
        // Models of an open schema, whose added fields a message carries, in each generation of the fixture.
        var tow = GesDataMap.FromValue(GesValue.GesMap(["tow"], [GesValue.GesInteger(2)]))!.Value;
        Check(OpenModel.Equip.ModelReader, "Equip", new OpenModel.Equip(new OpenModel.Components(null, 3, null, tow), 1));
        Check(OpenModel.Clear.ModelReader, "Clear", new OpenModel.Clear());
        Check(OpenFull.Equip.ModelReader, "Equip", new OpenFull.Equip(new OpenFull.Components(null, 3, null, tow), 1));
        Check(OpenFull.Clear.ModelReader, "Clear", new OpenFull.Clear());
        Check(OpenContent.Equip.ModelReader, "Equip", new OpenContent.Equip(new OpenContent.Components(null, 3, null, tow), 1));
        Check(OpenContent.Clear.ModelReader, "Clear", new OpenContent.Clear());

        // Failures: a reason with details in a message.
        Check(FailuresModel.Answered.ModelReader, "Answered", new FailuresModel.Answered(3, new FailuresModel.Answered.ResultAlternative.Failure(FailuresModel.Answered.ResultFailureTag.Refused, new FailuresModel.Obstacle(1, null))));
        Check(FailuresModel.Asked.ModelReader, "Asked", new FailuresModel.Asked(3));

        var missing = typeof(GesModelReaderTests).Assembly.GetTypes().Where(type => typeof(IGesMessageModel).IsAssignableFrom(type) && !covered.Contains(type)).Select(type => type.FullName);
        Assert.AreEqual("", string.Join(", ", missing));
        // A set without parameters is the message it carries and names none itself.
        Assert.IsFalse(typeof(IGesMessageModel).IsAssignableFrom(typeof(ShieldModel.ShieldCommands)));
    }

    [TestMethod]
    public void ARegistryDispatchesByTheNameOfTheModel()
    {
        var registry = new Registry();
        registry.On(SetsModel.MoveTo.ModelReader, move => move.Note!);
        registry.On(ShieldModel.ShieldMessage.ModelReader, shield => shield.Range);
        var message = new ShieldModel.ShieldMessage(4).ToMessage();
        Assert.AreEqual(4.0, registry.Handlers[message.Name](message));
        message = new SetsModel.MoveTo(new GesPoint(1, 2, 3), "north").ToMessage();
        Assert.AreEqual("north", registry.Handlers[message.Name](message));
    }

    [TestMethod]
    public void SchemaModelsReadBothTheirValuesBack()
    {
        static void Check<TModel>(GesModelReader<TModel> reader, string name, TModel model)
            where TModel : IGesModel, IEquatable<TModel>
        {
            Assert.AreEqual(name, reader.SchemaName);
            Assert.AreEqual(name, model.SchemaName);
            Assert.AreEqual(model.SchemaHash, reader.SchemaHash);
            Assert.IsTrue(model.Equals(reader.Read(model.ToGesValue())), name);
            Assert.IsTrue(model.Equals(reader.Read(model.ToStoredValue())), name + " stored");
            Assert.AreEqual(GesWireException.TypeMismatch, Assert.ThrowsExactly<GesWireException>(() => reader.Read(GesValue.GesInteger(1))).Code);
        }

        // Computed fields, which only ToGesValue gives, with and without the optional field they read.
        foreach (var trim in new double?[] { null, 2.5 })
            Check(ComputedModel.Reactor.ModelReader, "Reactor", new ComputedModel.Reactor(5000, 2, 0.1, trim, [new ComputedModel.Cell(100)], 7, 12.5, 90, 4));
        Check(ComputedModel.Card.ModelReader, "Card",
            new ComputedModel.Card(ComputedModel.Card.KindTag.Boss, null, null, new ComputedModel.ProfileHandle(4), null, true));
        // Packed models are value types.
        var cell = new PackedModel.Cell(9, false, PackedModel.Cell.KindTag.Rock, 1, PackedModel.Cell.MarksFlags.Seen);
        Check(PackedModel.Cell.ModelReader, "Cell", cell);
        Check(PackedModel.Pair.ModelReader, "Pair", new PackedModel.Pair(cell, cell));
        // Absent optional fields, which both values leave out.
        foreach (var contact in GesSensedMessageBenchmarkTests.Contacts()) Check(SensedModel.SensorContact.ModelReader, "SensorContact", contact);
        // Nested records and Lists of records, which the lazy value holds as lazy Records of their own.
        var resolver = new GesHandleStateBenchmarkTests.ContactResolver();
        resolver.Advance();
        Check(ContactModel.ScannerReadings.ModelReader, "ScannerReadings", resolver.Readings);
        Check(ContactModel.ScannerReadings.ModelReader, "ScannerReadings", new ContactModel.ScannerReadings());
        Check(ContactModel.ScannerContacts.ModelReader, "ScannerContacts", resolver.Contacts);
    }
}
