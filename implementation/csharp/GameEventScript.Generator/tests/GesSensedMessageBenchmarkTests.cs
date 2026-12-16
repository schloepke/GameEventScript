// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Sensed.Model;

namespace GameEventScript.Tests.Generator;

// A game server's sensor message per detection: `Sensed(part, contact)` of conformance/fixtures/SchemaGeneration/sensed.gess,
// whose contact is a model of 16 fields, built by the generated toMessage() as an eager Record and, as a control, by a
// hand-written external value whose getters convert one field per read. Each message is built and queued, then delivered
// to a script handler that reads nothing, three fields, every field, or formats the whole contact as text (an external
// value's text is only its kind, so that row prices nothing). Per message, the bytes allocated by build+queue and by
// delivery+handler are ratchets, apart from that row; times are printed, not asserted. This is the baseline of lazy model
// Records. Mirrors the Swift tests (GeneratedSensedMessageBenchmarkTests).
[TestClass]
[DoNotParallelize]
public sealed class GesSensedMessageBenchmarkTests
{
    private const int WarmupMessages = 5_000;
    private const int MeasuredMessages = 20_000;

    // Upper bounds of the bytes allocated per message. A benchmark that allocates less lowers its bound in the same change. A
    // bound below one byte means no allocation per message: it leaves room only for the rest of an allocation context that
    // a background collection may add once.
    private const double EagerBuildBytes = 2_640;
    private const double ExternalBuildBytes = 800;
    private const double NoBytes = 1;
    private const double EagerTextDeliveryBytes = 3_740;
    private const double ExternalReadAllDeliveryBytes = 128;

    internal static readonly string[] FieldNames =
        ["family", "class", "part", "time", "bearing", "kind", "strength", "tracked", "change", "range", "position", "elevation", "level", "revision", "label", "target"];

    // The script handlers of Sensed: each binds what it reads, so that every read executes, under a condition that never holds.
    private static readonly (string Name, string Body)[] Handlers =
    [
        ("nothing", "if part = \"\" { emit Out(value: 0) }"),
        ("3 fields", "let bearing be contact.bearing\nlet kind be contact.kind\nlet range be contact.range\n"
            + "if bearing < 0° and kind = #none and range = nothing { emit Out(value: 0) }"),
        ("16 fields", string.Concat(FieldNames.Select(name => $"let f{name} be contact.{name}\n"))
            + "if " + string.Join(" and ", FieldNames.Select(name => $"f{name} = nothing")) + " { emit Out(value: 0) }"),
        ("as :Text", "let text be contact as :Text\nif text = \"\" { emit Out(value: 0) }"),
    ];

    // Contacts as a radar reports them: the eight required fields, and of the optional ones a change, a range, a position,
    // a level and the target for a bot, nothing more for an obstacle.
    internal static Model.SensorContact[] Contacts() =>
    [
        new(Model.SensorFamily.Radar, Model.SensorContact.ClassTag.Search, "radar", 12.5, 47.25, "bot", 0.75, true,
            Model.SensorContact.ChangeTag.Moved, 120.5, new GesPoint(30, 40), null, 18.5, null, null, new Model.TargetHandle(42)),
        new(Model.SensorFamily.Proximity, Model.SensorContact.ClassTag.Lidar, "nose", 12.5, 310, "obstacle", 0.25, false,
            null, 8.25, null, 3.5, null, 7, "rock", null),
    ];

    private enum Form
    {
        Eager,
        External,
    }

    private readonly record struct Sample(double BuildMicroseconds, double BuildBytes, double DeliveryMicroseconds, double DeliveryBytes);

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void SensedMessageCost()
    {
        var lines = new List<string>();
        var samples = new Dictionary<(Form, string), Sample>();
        // The first pass lets tiered compilation settle the code of every combination; the second one counts.
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var form in new[] { Form.Eager, Form.External })
            {
                foreach (var (name, body) in Handlers) samples[(form, name)] = Measure(form, body);
            }
        }

        foreach (var ((form, name), sample) in samples)
        {
            lines.Add($"{form,-8} {name,-9}: build+queue {sample.BuildMicroseconds:0.000} µs, {sample.BuildBytes:0.0} bytes; "
                + $"delivery+handler {sample.DeliveryMicroseconds:0.000} µs, {sample.DeliveryBytes:0.0} bytes");
        }

        Console.WriteLine("Sensed(part, contact) per message (C#):\n" + string.Join('\n', lines));
        foreach (var (name, _) in Handlers)
        {
            Assert.IsLessThanOrEqualTo(EagerBuildBytes, samples[(Form.Eager, name)].BuildBytes, name);
            Assert.IsLessThanOrEqualTo(ExternalBuildBytes, samples[(Form.External, name)].BuildBytes, name);
        }

        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.Eager, "nothing")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.Eager, "3 fields")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.Eager, "16 fields")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(EagerTextDeliveryBytes, samples[(Form.Eager, "as :Text")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.External, "nothing")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.External, "3 fields")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(ExternalReadAllDeliveryBytes, samples[(Form.External, "16 fields")].DeliveryBytes);
    }

    private static Sample Measure(Form form, string body)
    {
        var program = new GesProgramBuilder().AddScript($"module main\non Sensed(part, contact) {{\n{body}\n}}").Compile();
        var host = GameEventScriptHost.CreateBuilder().Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var output = new Out();
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), output);
        var contacts = Contacts();
        var messages = contacts.Select(contact => new Model.Sensed(contact.Part, contact)).ToArray();
        long buildTicks = 0, buildBytes = 0, deliveryTicks = 0, deliveryBytes = 0;

        void Message(int round)
        {
            // Each message differs from the last, as consecutive detections do.
            var index = round % contacts.Length;
            var contact = contacts[index];
            contact.Time = round * 0.01;
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            host.Receive(form == Form.Eager ? messages[index].ToMessage() : ExternalMessage(contact.Part, contact));
            var built = Stopwatch.GetTimestamp();
            var builtBytes = GC.GetAllocatedBytesForCurrentThread();
            host.RunToCompletion();
            var delivered = Stopwatch.GetTimestamp();
            var deliveredBytes = GC.GetAllocatedBytesForCurrentThread();
            buildTicks += built - start;
            buildBytes += builtBytes - bytes;
            deliveryTicks += delivered - built;
            deliveryBytes += deliveredBytes - builtBytes;
        }

        for (var round = 0; round < WarmupMessages; round++) Message(round);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        buildTicks = buildBytes = deliveryTicks = deliveryBytes = 0;
        for (var round = 0; round < MeasuredMessages; round++) Message(round);
        Assert.IsEmpty(output.Values);
        return new Sample(Microseconds(buildTicks), buildBytes / (double)MeasuredMessages, Microseconds(deliveryTicks), deliveryBytes / (double)MeasuredMessages);
    }

    private static double Microseconds(long ticks) => ticks * 1_000_000.0 / Stopwatch.Frequency / MeasuredMessages;

    // The message the generated toMessage() builds, with the contact as the hand-written external value.
    internal static GameEventScriptMessage ExternalMessage(string part, Model.SensorContact contact)
    {
        var arguments = new GesMessageArgument[2];
        arguments[0] = new GesMessageArgument("part", GesValue.GesText(part));
        arguments[1] = new GesMessageArgument("contact", GesValue.GesExternal(new ContactValue(contact)));
        return GameEventScriptMessage.Create("Sensed", arguments, new List<string>(0));
    }

    // A contact as a hand-written external value: one getter per field that converts the model's field on each read.
    private sealed class ContactValue(Model.SensorContact contact) : IGesExternalValue
    {
        private static readonly GesExternalTypeDefinition Declaration = new(
            "SensorContact",
            [
                new("family", GesBytecodeTypeKind.Tag), new("class", GesBytecodeTypeKind.Tag), new("part", GesBytecodeTypeKind.Text), new("time", GesBytecodeTypeKind.Float, GesQuantityUnit.UnitSecond),
                new("bearing", GesBytecodeTypeKind.Float, GesQuantityUnit.UnitDegree), new("kind", GesBytecodeTypeKind.Tag), new("strength", GesBytecodeTypeKind.Float), new("tracked", GesBytecodeTypeKind.Boolean),
                new("change", GesBytecodeTypeKind.Tag), new("range", GesBytecodeTypeKind.Float, GesQuantityUnit.UnitMeter), new("position", GesBytecodeTypeKind.Point, GesQuantityUnit.UnitMeter),
                new("elevation", GesBytecodeTypeKind.Float, GesQuantityUnit.UnitDegree), new("level", GesBytecodeTypeKind.Float, GesQuantityUnit.UnitDecibel), new("revision", GesBytecodeTypeKind.Float), new("label", GesBytecodeTypeKind.Text),
                new("target", "Value"),
            ],
            []);

        public GesExternalTypeDefinition Definition => Declaration;

        public GesValue? GetField(string fieldName) => fieldName switch
        {
            "family" => GesValue.GesTag(Family(contact.Family)),
            "class" => GesValue.GesTag(Class(contact.Class)),
            "part" => GesValue.GesText(contact.Part),
            "time" => GesValue.GesFloat(contact.Time, GesQuantityUnit.UnitSecond),
            "bearing" => GesValue.GesFloat(contact.Bearing, GesQuantityUnit.UnitDegree),
            "kind" => GesValue.GesTag(contact.Kind),
            "strength" => GesValue.GesFloat(contact.Strength),
            "tracked" => GesValue.GesBoolean(contact.Tracked),
            "change" => contact.Change is { } change ? GesValue.GesTag(Change(change)) : null,
            "range" => contact.Range is { } range ? GesValue.GesFloat(range, GesQuantityUnit.UnitMeter) : null,
            "position" => contact.Position is { } position ? position.ToValue(GesQuantityUnit.UnitMeter) : null,
            "elevation" => contact.Elevation is { } elevation ? GesValue.GesFloat(elevation, GesQuantityUnit.UnitDegree) : null,
            "level" => contact.Level is { } level ? GesValue.GesFloat(level, GesQuantityUnit.UnitDecibel) : null,
            "revision" => contact.Revision is { } revision ? GesValue.GesInteger(revision) : null,
            "label" => contact.Label is { } label ? GesValue.GesText(label) : null,
            "target" => contact.Target is { } target ? GesValue.GesHandle(target.ToHandle()) : null,
            _ => null,
        };

        private static string Family(Model.SensorFamily family) => family switch
        {
            Model.SensorFamily.Proximity => "proximity",
            Model.SensorFamily.Radar => "radar",
            Model.SensorFamily.Passive => "passive",
            _ => "field",
        };

        private static string Class(Model.SensorContact.ClassTag tag) => tag switch
        {
            Model.SensorContact.ClassTag.Ultrasonic => "ultrasonic",
            Model.SensorContact.ClassTag.Lidar => "lidar",
            Model.SensorContact.ClassTag.Search => "search",
            _ => "tracking",
        };

        private static string Change(Model.SensorContact.ChangeTag tag) => tag switch
        {
            Model.SensorContact.ChangeTag.Entered => "entered",
            Model.SensorContact.ChangeTag.Left => "left",
            _ => "moved",
        };
    }

    private sealed class Out : IGesNativeMessageHandler
    {
        public List<GameEventScriptMessage> Values { get; } = [];

        public void Handle(GameEventScriptMessage message, GesContext context) => Values.Add(message);
    }
}
