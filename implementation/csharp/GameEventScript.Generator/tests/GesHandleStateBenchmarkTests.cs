// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using GameEventScript.Api;
using GameEventScript.Runtime.Values;
using Model = GameEventScript.Tests.Generator.Scanner.Model;

namespace GameEventScript.Tests.Generator;

// A game server's handle states per tick: the states of conformance/fixtures/SchemaGeneration/scanner.gess, which a
// resolver answers as generated models, the scanner's, the heat's and the part definition's with new content on every tick
// (a new revision, a new content hash), the part view once and then as unchanged. A message `Tick(scanner, sensor,
// heat, definition, part)` reaches script handlers that read nothing, one, two or all 19 fields of the scanner state, format it
// as text, read a field through the unfiltered projection `:ScannerSweep`, read the scanner state through the part view,
// read a computed field of the heat state or a field of the definition versioned by `hash(#ges)`; 64 handlers of one tick
// read nothing or one field, so the 63 later ones find the state answered unchanged. Per tick the bytes the delivery
// allocates are ratchets; times are printed, not asserted. Phase A measured the eager model answers here, phase C the lazy
// ones of the generated models (artifacts/design/lazy-handle-states-draft.md). Mirrors the Swift tests
// (GeneratedHandleStateBenchmarkTests).
[TestClass]
[DoNotParallelize]
public sealed partial class GesHandleStateBenchmarkTests
{
    private const int WarmupTicks = 2_000;
    private const int MeasuredTicks = 10_000;
    private const int Handlers = 64;

    // Upper bounds of the bytes allocated per tick by each row. A benchmark that allocates less lowers its bound in the same
    // change. A bound of one byte means no allocation per tick: it leaves room only for the rest of an allocation context that
    // a background collection may add once. Every state with a new version is a lazy Record over a snapshot of the model
    // (phase C: lazy model answers), which a read of a few fields does not build; the eager answers of phase A allocated
    // 1 672 bytes for one field, 6 721 as text, 3 064 for the projection field, 712 for the computed field and 10 512 for the
    // hash(#ges) field. The host's content hash of a hash(#ges) answer streams into SHA-256 since subscription hashing phase D
    // (10 376 bytes before).
    private static readonly Dictionary<string, double> Bounds = new()
    {
        ["nothing"] = 1,
        ["1 field"] = 330,
        ["2 fields"] = 330,
        ["19 fields"] = 330,
        ["as :Text"] = 6_200,
        ["projection field"] = 1_200,
        ["part → scanner field"] = 330,
        ["computed field"] = 240,
        ["hash(#ges) field"] = 400,
        ["64 handlers, nothing"] = 1,
        ["64 handlers, 1 field"] = 330,
    };

    internal static readonly string[] ScannerFields =
        ["bearing", "angle", "distance", "revision", "sweep", "found", "time", "rotor", "placed", "travel", "clockwise", "phase", "arc", "window", "blind", "seed", "origin", "located", "pause"];

    private const string Parameters = "scanner as @Scanner, sensor as @Sensor, heat as @Heat, definition as @Definition, part as @Part";

    // The rows: the handler's parameters, its body and the number of handlers. Each body binds what it reads, so that every
    // read executes, under a condition that never holds.
    private static readonly (string Name, string Parameters, string Body, int Count)[] Rows =
    [
        ("nothing", Parameters, "if 1 < 0 { emit Out(value: 0) }", 1),
        ("1 field", Parameters, "let bearing be scanner.bearing\nif bearing = nothing { emit Out(value: 0) }", 1),
        ("2 fields", Parameters, "let bearing be scanner.bearing\nlet reach be scanner.distance\nif bearing = nothing and reach = nothing { emit Out(value: 0) }", 1),
        ("19 fields", Parameters, string.Concat(ScannerFields.Select(name => $"let f{name} be scanner.{name}\n"))
            + "if " + string.Join(" and ", ScannerFields.Select(name => $"f{name} = nothing")) + " { emit Out(value: 0) }", 1),
        ("as :Text", Parameters, "let text be (scanner as :ScannerState) as :Text\nif text = \"\" { emit Out(value: 0) }", 1),
        ("projection field", "scanner as @Scanner, sensor as @Sensor(:ScannerSweep), heat as @Heat, definition as @Definition, part as @Part",
            "let bearing be sensor.bearing\nif bearing = nothing { emit Out(value: 0) }", 1),
        ("part → scanner field", Parameters, "let bearing be part.scanner.bearing\nif bearing = nothing { emit Out(value: 0) }", 1),
        ("computed field", Parameters, "let margin be heat.margin\nif margin = nothing { emit Out(value: 0) }", 1),
        ("hash(#ges) field", Parameters, "let range be definition.range\nif range = nothing { emit Out(value: 0) }", 1),
        ("64 handlers, nothing", Parameters, "if 1 < 0 { emit Out(value: 0) }", Handlers),
        ("64 handlers, 1 field", Parameters, "let bearing be scanner.bearing\nif bearing = nothing { emit Out(value: 0) }", Handlers),
    ];

    private readonly record struct Sample(double Microseconds, double Bytes);

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void HandleStateCost()
    {
        var samples = new Dictionary<string, Sample>();
        // The first pass lets tiered compilation settle the code of every row; the second one counts.
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var row in Rows) samples[row.Name] = Measure(row.Parameters, row.Body, row.Count);
        }

        var nothing = samples["nothing"];
        var lines = new List<string>();
        foreach (var (name, _, _, count) in Rows)
        {
            var sample = samples[name];
            var reference = count == 1 ? nothing : samples["64 handlers, nothing"];
            var reads = name.EndsWith("nothing", StringComparison.Ordinal) ? "" :
                $"; reads {sample.Microseconds - reference.Microseconds:0.000} µs, {sample.Bytes - reference.Bytes:0.0} bytes"
                + (count == 1 ? "" : $" ({(sample.Microseconds - reference.Microseconds) / count:0.000} µs, {(sample.Bytes - reference.Bytes) / count:0.0} bytes per handler)");
            lines.Add($"{name,-21}: {sample.Microseconds:0.000} µs, {sample.Bytes:0.0} bytes per tick{reads}");
        }

        Console.WriteLine("Handle states per tick (C#):\n" + string.Join('\n', lines));
        foreach (var (name, _, _, _) in Rows) Assert.IsLessThanOrEqualTo(Bounds[name], samples[name].Bytes, name);
    }

    private static Sample Measure(string parameters, string body, int count)
    {
        var handlers = string.Concat(Enumerable.Repeat($"on Tick({parameters}) {{\n{body}\n}}\n", count));
        var (host, resolver, output) = Host("module main\n" + handlers);
        long ticks = 0, bytes = 0;

        void Tick(bool counted)
        {
            resolver.Advance();
            var message = Message();
            var before = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            host.Receive(message);
            host.RunToCompletion();
            var end = Stopwatch.GetTimestamp();
            var after = GC.GetAllocatedBytesForCurrentThread();
            if (!counted) return;
            ticks += end - start;
            bytes += after - before;
        }

        for (var tick = 0; tick < WarmupTicks; tick++) Tick(false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        for (var tick = 0; tick < MeasuredTicks; tick++) Tick(true);
        Assert.IsEmpty(output.Values);
        return new Sample(ticks * 1_000_000.0 / Stopwatch.Frequency / MeasuredTicks, bytes / (double)MeasuredTicks);
    }

    internal static GesSchemaSet Set()
    {
        var fixture = Path.Combine(TestRepositoryPaths.ConformanceDirectory, "fixtures", "SchemaGeneration", "scanner.gess");
        return GesSchemaSet.Parse(new GesSchemaSource("scanner.gess", File.ReadAllText(fixture)));
    }

    // A ready host that loads the script with the fixture's handle types, every type resolved by one resolver.
    internal static (GameEventScriptHost Host, Resolver Resolver, Out Output) Host(string script)
    {
        var set = Set();
        var resolver = new Resolver();
        var builder = GameEventScriptHost.CreateBuilder();
        foreach (var type in set.HandleTypes.Where(type => type.Resolved.State is not null)) builder.WithHandleResolver(type, resolver);
        var program = new GesProgramBuilder().WithHandleTypes(set.HandleTypes, GesHandleAccess.Unknown).AddScript(script).Compile();
        var host = builder.Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var output = new Out();
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), output);
        return (host, resolver, output);
    }

    private static readonly Model.EntityHandle Entity = new(1);
    internal static readonly Model.ScannerHandle Scanner = new(Entity, 3);
    // The scanner state as a type with an id, which projections need.
    internal static readonly GesHandle Sensor = GesHandle.Create("Sensor", GesValue.GesInteger(3));
    internal static readonly Model.HeatHandle Heat = new(Entity, 3);
    internal static readonly Model.DefinitionHandle Definition = new("scanner-mk2");
    // No model names the part view's own handle type, so the generated code has no handle struct of it.
    internal static readonly GesHandle Part = GesHandle.CreateKeyed("Part", Entity.ToHandle(), GesValue.GesInteger(3));

    // The tick's message: the scanner part's handles, without versions, as a game server sends them.
    internal static GameEventScriptMessage Message() => GameEventScriptMessage.Create("Tick",
    [
        new("scanner", GesValue.GesHandle(Scanner.ToHandle())),
        new("sensor", GesValue.GesHandle(Sensor)),
        new("heat", GesValue.GesHandle(Heat.ToHandle())),
        new("definition", GesValue.GesHandle(Definition.ToHandle())),
        new("part", GesValue.GesHandle(Part)),
    ]);

    // Answers the scanner, heat and definition models with the tick's content, the scanner and heat with the tick as their
    // revision, unchanged when the asker holds it; the part view with revision 1, then unchanged. A game system keeps one
    // model per state and changes its fields every tick.
    internal sealed class Resolver : IGesHandleResolver
    {
        private readonly GesValue _partRevision = GesValue.GesInteger(1);
        private GesValue _revision = GesValue.GesInteger(0);

        public long Tick { get; private set; }

        public Model.ScannerState ScannerState { get; } = new(0, 360, 0, 0, 0, 0, 0, 0, true, 0, true, 0, 6, -1, false, 17, new GesPoint(0, 0), true, Model.SensorPause.None);

        public Model.HeatState HeatState { get; } = new(300, 400, 290, 12);

        public Model.PartDefinition PartDefinition { get; } = new("scanner-mk2", 18.5, 1200, 0, 2);

        public Model.PartView PartView { get; } = new()
        {
            Key = "radar",
            Name = "front radar",
            Kind = "radar",
            Mount = "nose",
            Groups = ["sensors", "front"],
            Primary = true,
            Facing = 0,
            Heat = Heat,
            Scanner = Scanner,
            Wear = new(Entity, 3),
            Drain = new(Entity, 3),
            Controller = new(Entity, 3),
            Readings = new(Entity, 3),
            Contacts = new(Entity, 3),
            Definition = Definition,
        };

        // The next tick: new content for the scanner, the heat and the definition.
        public void Advance()
        {
            Tick++;
            _revision = GesValue.GesInteger(Tick);
            var state = ScannerState;
            state.Bearing = Tick * 6 % 360;
            state.Distance = Tick % 1000;
            state.Revision = Tick;
            state.Sweep = Tick / 60;
            state.Time = Tick * 0.02;
            state.Rotor = Tick * 6 % 360;
            state.Travel = Tick * 6 % 360;
            state.Phase = Tick * 3 % 360;
            state.Seed = Tick * 7919 % 65_536;
            state.Origin = new GesPoint(Tick % 100, 40);
            HeatState.Temperature = 300 + (Tick % 50);
            PartDefinition.Cost = Tick;
        }

        public void Resolve(GesHandleResolveCall call)
        {
            var held = call.HeldVersion;
            switch (call.Handle.TypeName)
            {
                case "Scanner" or "Sensor" or "Heat" when held.ValueKind == GesBytecodeTypeKind.Integer && held.AsInteger() == Tick:
                    call.SetUnchanged();
                    return;
                case "Scanner" or "Sensor":
                    call.SetState(ScannerState, _revision);
                    return;
                case "Heat":
                    call.SetState(HeatState, _revision);
                    return;
                case "Definition":
                    call.SetState(PartDefinition);
                    return;
                case "Part" when held.ValueKind == GesBytecodeTypeKind.Integer && held.AsInteger() == 1:
                    call.SetUnchanged();
                    return;
                default:
                    call.SetState(PartView, _partRevision);
                    return;
            }
        }
    }

    internal sealed class Out : IGesNativeMessageHandler
    {
        public List<GameEventScriptMessage> Values { get; } = [];

        public void Handle(GameEventScriptMessage message, GesContext context) => Values.Add(message);
    }
}
