// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Sensed.Model;

namespace GameEventScript.Tests.Generator;

// A game server's sensor message per detection: `Sensed(part, contact)` of conformance/fixtures/SchemaGeneration/sensed.gess,
// whose contact is a model of 16 fields, built as an eager Record with a checked message (the code generated before lazy
// message arguments, written out by hand), by the generated toMessage() as a lazy Record bound to a held signature, by the
// hand-written source and message that the generated code follows (a control the generated code must match) and, as a
// control, by a hand-written external value whose getters convert one field per read. Each message is built and queued,
// then delivered to a script handler that reads nothing, three fields, every field, or formats the whole contact as text
// (an external value's text is only its kind, so that row prices nothing). Per message, the bytes allocated by build+queue
// and by delivery+handler are ratchets, apart from that row; a lazy Record's field reads allocate nothing. Times are
// printed, not asserted. Mirrors the Swift tests (GeneratedSensedMessageBenchmarkTests).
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
    private const double GeneratedBuildBytes = 765;
    private const double PreparedBuildBytes = 790;
    private const double LazyTextDeliveryBytes = 4_350;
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
        Generated,
        Prepared,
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
            foreach (var form in new[] { Form.Eager, Form.Generated, Form.Prepared, Form.External })
            {
                foreach (var (name, body) in Handlers) samples[(form, name)] = Measure(form, body);
            }
        }

        foreach (var ((form, name), sample) in samples)
        {
            lines.Add($"{form,-9} {name,-9}: build+queue {sample.BuildMicroseconds:0.000} µs, {sample.BuildBytes:0.0} bytes; "
                + $"delivery+handler {sample.DeliveryMicroseconds:0.000} µs, {sample.DeliveryBytes:0.0} bytes");
        }

        Console.WriteLine("Sensed(part, contact) per message (C#):\n" + string.Join('\n', lines));
        foreach (var (name, _) in Handlers)
        {
            Assert.IsLessThanOrEqualTo(EagerBuildBytes, samples[(Form.Eager, name)].BuildBytes, name);
            Assert.IsLessThanOrEqualTo(GeneratedBuildBytes, samples[(Form.Generated, name)].BuildBytes, name);
            Assert.IsLessThanOrEqualTo(PreparedBuildBytes, samples[(Form.Prepared, name)].BuildBytes, name);
            Assert.IsLessThanOrEqualTo(ExternalBuildBytes, samples[(Form.External, name)].BuildBytes, name);
        }

        // A lazy contact reads its fields without allocating, and builds its full map once for the text.
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.Generated, "nothing")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.Generated, "3 fields")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.Generated, "16 fields")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(LazyTextDeliveryBytes, samples[(Form.Generated, "as :Text")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.Prepared, "nothing")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.Prepared, "3 fields")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(NoBytes, samples[(Form.Prepared, "16 fields")].DeliveryBytes);
        Assert.IsLessThanOrEqualTo(LazyTextDeliveryBytes, samples[(Form.Prepared, "as :Text")].DeliveryBytes);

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
            host.Receive(form switch
            {
                Form.Eager => EagerMessage(contact.Part, contact),
                Form.Generated => messages[index].ToMessage(),
                Form.Prepared => PreparedMessage(contact.Part, contact),
                _ => ExternalMessage(contact.Part, contact),
            });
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

    // The message toMessage() built before lazy message arguments: the contact as an eager Record, the message checked. The
    // generated values class still builds the eager Record, which ToGesValue gave before it gave a lazy one.
    internal static GameEventScriptMessage EagerMessage(string part, Model.SensorContact contact)
    {
        var arguments = new GesMessageArgument[2];
        arguments[0] = new GesMessageArgument("part", GesValue.GesText(part));
        arguments[1] = new GesMessageArgument("contact", Model.__GesModelValuesea1004d0a4a4b37b.Value(contact, false));
        return GameEventScriptMessage.Create("Sensed", arguments, new List<string>(0));
    }

    // The message type's signature, checked once for every message, as the generated code holds it.
    private static readonly GesMessageSignature SensedSignature = GesMessageSignature.Create("Sensed", ["part", "contact"]);

    // The message the generated code follows: the lazy contact bound to the held signature with checked (here no) tags, so no
    // name, label or tag is checked per message.
    internal static GameEventScriptMessage PreparedMessage(string part, Model.SensorContact contact)
        => SensedSignature.CreateMessage(new[] { GesValue.GesText(part), GesValue.GesRecord(new ContactSource(contact)) }, GesMessageTags.Empty)!;

    // A contact as a hand-written lazy Record source, which the generated source follows: an immutable snapshot of the
    // model's fields, taken when the message is built. Numbers and closed tags convert on each read; texts and the open tag are checked once with
    // the snapshot, and the Point and the handle, whose values allocate, are built with it, so reads allocate nothing. The
    // shape is shared by every contact.
    internal sealed class ContactSource : IGesRecordSource
    {
        private static readonly GesRecordShape ContactShape = new("SensorContact", FieldNames,
        [
            GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain,
            GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain,
            GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain, GesRecordFieldKind.Handle,
        ]);

        private static readonly GesValue[] Families = [GesValue.GesTag("proximity"), GesValue.GesTag("radar"), GesValue.GesTag("passive"), GesValue.GesTag("field")];
        private static readonly GesValue[] Classes = [GesValue.GesTag("ultrasonic"), GesValue.GesTag("lidar"), GesValue.GesTag("search"), GesValue.GesTag("tracking")];
        private static readonly GesValue[] Changes = [GesValue.GesTag("entered"), GesValue.GesTag("left"), GesValue.GesTag("moved")];

        private readonly Model.SensorFamily _family;
        private readonly Model.SensorContact.ClassTag _class;
        private readonly GesValue _part;
        private readonly double _time;
        private readonly double _bearing;
        private readonly GesValue _kind;
        private readonly double _strength;
        private readonly bool _tracked;
        private readonly Model.SensorContact.ChangeTag? _change;
        private readonly double? _range;
        private readonly GesValue? _position;
        private readonly double? _elevation;
        private readonly double? _level;
        private readonly long? _revision;
        private readonly GesValue? _label;
        private readonly GesValue? _target;

        internal ContactSource(Model.SensorContact contact)
        {
            _family = contact.Family;
            _class = contact.Class;
            _part = GesValue.GesText(contact.Part);
            _time = contact.Time;
            _bearing = contact.Bearing;
            _kind = GesValue.GesTag(contact.Kind);
            _strength = contact.Strength;
            _tracked = contact.Tracked;
            _change = contact.Change;
            _range = contact.Range;
            _position = contact.Position is { } position ? position.ToValue(GesQuantityUnit.UnitMeter) : null;
            _elevation = contact.Elevation;
            _level = contact.Level;
            _revision = contact.Revision;
            _label = contact.Label is { } label ? GesValue.GesText(label) : null;
            _target = contact.Target is { } target ? GesValue.GesHandle(target.ToHandle()) : null;
            PresentFieldCount = 8 + (_change is null ? 0 : 1) + (_range is null ? 0 : 1) + (_position is null ? 0 : 1) + (_elevation is null ? 0 : 1)
                + (_level is null ? 0 : 1) + (_revision is null ? 0 : 1) + (_label is null ? 0 : 1) + (_target is null ? 0 : 1);
        }

        public GesRecordShape Shape => ContactShape;

        public int PresentFieldCount { get; }

        public GesValue Field(int index) => index switch
        {
            0 => Families[(int)_family],
            1 => Classes[(int)_class],
            2 => _part,
            3 => GesValue.GesFloat(_time, GesQuantityUnit.UnitSecond),
            4 => GesValue.GesFloat(_bearing, GesQuantityUnit.UnitDegree),
            5 => _kind,
            6 => GesValue.GesFloat(_strength),
            7 => GesValue.GesBoolean(_tracked),
            8 => _change is { } change ? Changes[(int)change] : default,
            9 => _range is { } range ? GesValue.GesFloat(range, GesQuantityUnit.UnitMeter) : default,
            10 => _position ?? default,
            11 => _elevation is { } elevation ? GesValue.GesFloat(elevation, GesQuantityUnit.UnitDegree) : default,
            12 => _level is { } level ? GesValue.GesFloat(level, GesQuantityUnit.UnitDecibel) : default,
            13 => _revision is { } revision ? GesValue.GesInteger(revision) : default,
            14 => _label ?? default,
            15 => _target ?? default,
            _ => default,
        };
    }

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
