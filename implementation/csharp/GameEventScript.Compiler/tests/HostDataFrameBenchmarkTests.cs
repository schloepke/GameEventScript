// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Compiler;

// The reads of a game server's bot per frame (docs/development/HostDataReadPerformance.md#8-step-16-host-data-reads): a
// small state record a resolver answers as a model with a new version on every read, and a frame of one handler that reads
// an entity view and eight part views the host holds across handlers (answered unchanged) and eight such state records.
// The allocated bytes per handler are ratchets; times are printed, not asserted. Mirrors the Swift tests.
[TestClass]
[DoNotParallelize]
public sealed class HostDataFrameBenchmarkTests
{
    private const int WarmupFrames = 300;
    private const int MeasuredFrames = 3000;
    private const int Parts = 8;
    private const int Slots = 24;

    // Upper bounds of the bytes allocated per handler, reads minus nothing. A benchmark that allocates less lowers its bound
    // in the same change.
    private const double SmallModelBytes = 720;
    private const double FrameBytes = 5_760;

    // A state record that changes every frame: a point, a vector and four quantities.
    private const string BodySchema = """
        schema :BodyState as {
          position: :Point(m) { x between -10000m and 10000m step 1cm, y between -10000m and 10000m step 1cm }
          velocity: :Vector(m/s) { x between -500m/s and 500m/s step 0.01m/s, y between -500m/s and 500m/s step 0.01m/s }
          speed: :Quantity(m/s) between 0m/s and 500m/s step 0.01m/s
          heading: :Quantity(°) between 0° and 360° step 0.01°
          reach: :Quantity(m) between 0m and 10000m step 1cm
          heat: :Quantity(K) between 0K and 2000K step 0.1K
        }
        handle @State of :BodyState with id :Number integer between 0 and 65535 versioned by revision
        """;

    // The views that rarely change: an entity with a Map of its parts and parts with many optional handles.
    private static readonly string ViewSchemas = """
        handle @Gear with id :Number integer between 0 and 65535
        schema :EntityView as {
          name: :Text max 32
          kind: :Text max 16
          team: :Number integer between 0 and 15
          hull: :Number between 0 and 10000 step 0.1
          armor: :Number between 0 and 10000 step 0.1
          rank: :Number integer between 0 and 100
          leader: :Boolean
          callsign: :Text max 16
          tags: :List(:Text max 16) max 8
          parts: :Map(@Part → :Text max 8) max 16
        }
        schema :PartView as {
          name: :Text max 32
          label: :Text max 32
          tags: :List(:Text max 16) max 8
          rating: :Number integer between 0 and 100
          state: @State

        """ + string.Concat(Enumerable.Range(1, Slots).Select(slot => $"  slot{slot}: @Gear optional\n")) + """
        }
        handle @Entity of :EntityView with id :Number integer between 0 and 65535 versioned by revision
        handle @Part of :PartView with id :Number integer between 0 and 65535 versioned by revision
        """;

    private const string SmallRead = "let sum be (body.position.x + body.reach) / 1m + (body.velocity.x + body.speed) / 1m/s + body.heading / 1° + body.heat / 1K";

    private static string FrameRead
    {
        get
        {
            var lines = new List<string> { "let parts be entity.parts[:keys]" };
            var terms = new List<string> { "entity.hull" };
            for (var part = 1; part <= Parts; part++)
            {
                lines.Add($"let part{part} be parts[{part}]");
                lines.Add($"let state{part} be part{part}.state");
                terms.Add($"part{part}.rating + (state{part}.position.x + state{part}.reach) / 1m");
            }

            lines.Add("let sum be " + string.Join(" + ", terms));
            return string.Join('\n', lines);
        }
    }

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void SmallModelAnswerCost()
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("body.gess", BodySchema)]);
        var type = set.HandleTypes.Single(type => type.Name == "State");
        var model = new BodyModel(type.Resolved.State!.Public.Hash) { Tick = 7 };
        var lines = new List<string>();

        // toGesValue() alone, as the host calls it once per answer.
        var value = Loop(() => model.ToGesValue());
        lines.Add($"toGesValue: {value.Microseconds:0.00} µs, {value.Bytes:0.0} bytes");

        // The host's resolve of one answer: the call, the version check and the cache entry, without the VM.
        var resolver = new Resolver(type.Resolved.State!.Public.Hash);
        var binding = new GesHandleBinding(type, resolver);
        var call = new GesHandleResolveCall();
        var cache = new GesHandleCache(GesHandleCache.DefaultLimit);
        var handle = GesHandle.Create("State", GesValue.GesInteger(1));
        var resolve = Loop(() =>
        {
            resolver.Tick++;
            var held = cache.Find(type, handle, 0);
            var state = GesHandleStates.Resolve(binding, call, handle, null, 0, false, held);
            cache.Store(type, handle, 0, state, held);
        });
        lines.Add($"resolve: {resolve.Microseconds:0.00} µs, {resolve.Bytes:0.0} bytes");

        // The reads in a handler, minus the same handler without them.
        var nothing = Measure(Small(reads: false));
        var reads = Measure(Small(reads: true));
        var bytes = (reads.Bytes - nothing.Bytes) / (double)MeasuredFrames;
        lines.Add($"handler read of six fields: {Microseconds(reads.Ticks - nothing.Ticks):0.00} µs, {bytes:0.0} bytes");
        Console.WriteLine("Small model answer (C#):\n" + string.Join('\n', lines));
        Assert.IsLessThanOrEqualTo(SmallModelBytes, bytes);
    }

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void FrameCost()
    {
        var nothing = Measure(Frame(reads: false));
        var reads = Measure(Frame(reads: true));
        var bytes = (reads.Bytes - nothing.Bytes) / (double)MeasuredFrames;
        Console.WriteLine($"Frame of 1 entity view, {Parts} part views, {Parts} state records (C#): nothing {Microseconds(nothing.Ticks):0.00} µs, "
            + $"reads +{Microseconds(reads.Ticks - nothing.Ticks):0.00} µs, +{bytes:0.0} bytes per handler");
        Assert.IsLessThanOrEqualTo(FrameBytes, bytes);
    }

    private static double Microseconds(long ticks) => Math.Max(0, ticks) * 1_000_000.0 / Stopwatch.Frequency / MeasuredFrames;

    private static (double Microseconds, double Bytes) Loop(Action body)
    {
        for (var round = 0; round < WarmupFrames; round++) body();
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (var round = 0; round < MeasuredFrames; round++) body();
        var elapsed = Stopwatch.GetTimestamp() - start;
        return (Microseconds(elapsed), (GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)MeasuredFrames);
    }

    private sealed record Setup(string Schemas, string Script, string Parameter, GesValue Argument, double Expected);

    private static Setup Small(bool reads)
    {
        const string parameter = "body as @State";
        var script = "module main\n"
            + $"on Probe({parameter}) {{ {SmallRead}\nemit Out(value: sum) }}\n"
            + (reads ? $"on Read({parameter}) {{ {SmallRead}\nif sum < 0 {{ emit Out(value: sum) }} }}" : $"on Read({parameter}) {{ if 1 < 0 {{ emit Out(value: 0) }} }}");
        var (x, _, vx, speed, heading, reach, heat) = BodyModel.Values(2);
        return new Setup(BodySchema, script, "body", GesValue.GesHandle(GesHandle.Create("State", GesValue.GesInteger(1))), x + reach + vx + speed + heading + heat);
    }

    private static Setup Frame(bool reads)
    {
        var script = "module main\n"
            + $"on Probe(entity as @Entity) {{ {FrameRead}\nemit Out(value: sum) }}\n"
            + (reads ? $"on Read(entity as @Entity) {{ {FrameRead}\nif sum < 0 {{ emit Out(value: sum) }} }}" : "on Read(entity as @Entity) { if 1 < 0 { emit Out(value: 0) } }");
        var expected = 500.0;
        for (var part = 1; part <= Parts; part++)
        {
            var (x, _, _, _, _, reach, _) = BodyModel.Values(1 + part);
            expected += part + x + reach;
        }

        return new Setup(BodySchema + "\n" + ViewSchemas, script, "entity", GesValue.GesHandle(GesHandle.Create("Entity", GesValue.GesInteger(1))), expected);
    }

    private readonly record struct Sample(long Ticks, long Bytes);

    private static Sample Measure(Setup setup)
    {
        var set = GesSchemaSet.Parse([new GesSchemaSource("frame.gess", setup.Schemas)]);
        var builder = GameEventScriptHost.CreateBuilder();
        var resolver = new Resolver(set.HandleTypes.Single(type => type.Name == "State").Resolved.State!.Public.Hash);
        foreach (var type in set.HandleTypes) builder.WithHandleResolver(type, resolver);
        var program = new GesProgramBuilder().WithHandleTypes(set.HandleTypes, GesHandleAccess.Unknown).AddScript(setup.Script).Compile();
        var host = builder.Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var output = new Out();
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), output);

        void Frame(string name)
        {
            resolver.Tick++;
            host.Receive(GameEventScriptMessage.Create(name, [new(setup.Parameter, setup.Argument)]));
            host.RunToCompletion();
        }

        Frame("Probe");
        Assert.HasCount(1, output.Values);
        Assert.AreEqual(setup.Expected, output.Values[0], 1e-9);
        for (var frame = 0; frame < WarmupFrames; frame++) Frame("Read");
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (var frame = 0; frame < MeasuredFrames; frame++) Frame("Read");
        var elapsed = Stopwatch.GetTimestamp() - start;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Assert.HasCount(1, output.Values);
        return new Sample(elapsed, bytes);
    }

    // Answers a state record as a model with the frame as its version, and the views once with revision 1, then unchanged.
    private sealed class Resolver(ulong hash) : IGesHandleResolver
    {
        private readonly BodyModel _model = new(hash);
        private readonly GesValue _revision = GesValue.GesInteger(1);

        public long Tick { get; set; }

        public void Resolve(GesHandleResolveCall call)
        {
            var handle = call.Handle;
            if (handle.TypeName == "State")
            {
                // A state record's id is its part's, so the frame's first read shows which part it belongs to.
                _model.Tick = Tick + handle.Id.AsInteger();
                call.SetState(_model, GesValue.GesInteger(Tick));
                return;
            }

            if (call.HeldVersion.ValueKind == GesBytecodeTypeKind.Integer && call.HeldVersion.AsInteger() == 1)
            {
                call.SetUnchanged();
                return;
            }

            call.SetState(handle.TypeName == "Entity" ? Entity() : PartView(handle.Id.AsInteger()), _revision);
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => null;

        private static GesValue Entity()
        {
            var parts = new GesValue[Parts];
            var slots = new GesValue[Parts];
            for (var part = 1; part <= Parts; part++)
            {
                parts[part - 1] = GesValue.GesHandle(GesHandle.Create("Part", GesValue.GesInteger(part)));
                slots[part - 1] = GesValue.GesText("p" + part);
            }

            return GesValue.GesRecord(
                "EntityView",
                ("name", GesValue.GesText("Warden")),
                ("kind", GesValue.GesText("walker")),
                ("team", GesValue.GesInteger(2)),
                ("hull", GesValue.GesFloat(500)),
                ("armor", GesValue.GesFloat(120)),
                ("rank", GesValue.GesInteger(3)),
                ("leader", GesValue.GesBoolean(false)),
                ("callsign", GesValue.GesText("W-1")),
                ("tags", GesValue.GesList([GesValue.GesText("heavy"), GesValue.GesText("scout")])),
                ("parts", GesValue.GesMapOfKeys(parts, slots)));
        }

        private static GesValue PartView(long id)
        {
            var fields = new List<(string, GesValue)>
            {
                ("name", GesValue.GesText("part" + id)),
                ("label", GesValue.GesText("Part " + id)),
                ("tags", GesValue.GesList([GesValue.GesText("active")])),
                ("rating", GesValue.GesInteger(id)),
                ("state", GesValue.GesHandle(GesHandle.Create("State", GesValue.GesInteger(id)))),
            };
            for (var slot = 1; slot <= 5; slot++) fields.Add(("slot" + slot, GesValue.GesHandle(GesHandle.Create("Gear", GesValue.GesInteger(id * 10 + slot)))));
            return GesValue.GesRecord("PartView", [.. fields]);
        }
    }

    // A model as generated code holds it: its value is the Record of its six fields, built from native values.
    private sealed class BodyModel(ulong hash) : IGesModel
    {
        private static readonly string[] Fields = ["heading", "heat", "position", "reach", "speed", "velocity"];

        public long Tick { get; set; }

        public string SchemaName => "BodyState";

        public ulong SchemaHash => hash;

        internal static (double X, double Y, double VelocityX, double Speed, double Heading, double Reach, double Heat) Values(long tick)
            => (tick % 1000, tick * 3 % 1000, tick % 50, tick % 100, tick % 360, tick % 500, 300 + (tick % 200));

        public GesValue ToGesValue()
        {
            var (x, y, velocityX, speed, heading, reach, heat) = Values(Tick);
            var values = new GesValue[6];
            values[0] = GesValue.GesFloat(heading, GesQuantityUnit.UnitDegree);
            values[1] = GesValue.GesFloat(heat, GesQuantityUnit.UnitKelvin);
            values[2] = GesValue.GesPoint(x, y, 0, GesQuantityUnit.UnitMeter);
            values[3] = GesValue.GesFloat(reach, GesQuantityUnit.UnitMeter);
            values[4] = GesValue.GesFloat(speed, GesQuantityUnit.UnitMeterPerSecond);
            values[5] = GesValue.GesVector(velocityX, 0, 0, GesQuantityUnit.UnitMeterPerSecond);
            return GesValue.GesRecord("BodyState", Fields, values);
        }

        public GesValue ToStoredValue() => ToGesValue();
    }

    private sealed class Out : IGesNativeMessageHandler
    {
        public List<double> Values { get; } = [];

        public void Handle(GameEventScriptMessage message, GesContext context) => Values.Add(message.Arguments.GetAsNumber(0));
    }
}
