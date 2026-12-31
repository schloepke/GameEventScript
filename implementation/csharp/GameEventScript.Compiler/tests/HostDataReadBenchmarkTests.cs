// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using GameEventScript.Api;
using GameEventScript.Runtime;
using GameEventScript.Runtime.Values;
using GameEventScript.Runtime.Vm;
using GameEventScript.Syntax;

namespace GameEventScript.Tests.Native.Compiler;

// The cost of reading host data in a handler, per path (docs/development/HostDataReadPerformance.md): an external value
// with getters, a handle an external resolver answers with a Record or a model, a static handle the host holds across handlers
// and the resolver answers unchanged, an internal store the host writes each frame and a message argument carrying the
// Record. Each handler reads five numeric fields, one of a nested record and one computed; the data changes every frame,
// apart from the static handle's. The allocated bytes per handler are ratchets; times are printed, not asserted. Mirrors
// the Swift tests.
[TestClass]
[DoNotParallelize]
public sealed class HostDataReadBenchmarkTests
{
    private const int WarmupFrames = 300;
    private const int MeasuredFrames = 3000;

    private const string Read = "let sum be body.position.x + body.position.y + body.speed + body.heading + body.energy";

    private const string Schemas = """
        schema :Vec as {
          x: :Number between -100000 and 100000 step 0.01
          y: :Number between -100000 and 100000 step 0.01
        }
        schema :Body as {
          position: :Vec
          speed: :Number between 0 and 100000 step 0.01
          heading: :Number between 0 and 360 step 0.01
          mass: :Number between 0 and 1000 step 0.01
          energy: :Number computed by speed * mass
        }
        handle @Bot of :Body with id :Number integer between 0 and 65535
        """;

    // A static object of a type with revisions: across handlers the host holds its state and the resolver answers unchanged.
    private static readonly string RigSchemas = Schemas.Replace("handle @Bot of :Body with id :Number integer between 0 and 65535", "handle @Rig of :Body with id :Number integer between 0 and 65535 versioned by revision");

    // A part whose state has many optional fields, of which a frame sets two, as Doctrine's views hold optional handles.
    private const string SparseRead = "let sum be body.speed + body.heading + body.slot1";

    private static readonly string PartSchemas = "schema :Part as {\n  speed: :Number between 0 and 100000 step 0.01\n  heading: :Number between 0 and 360 step 0.01\n"
        + string.Concat(Enumerable.Range(1, SlotCount).Select(slot => $"  slot{slot}: :Number between 0 and 1000 step 0.01 optional\n"))
        + "}\nhandle @Part of :Part with id :Number integer between 0 and 65535\n";

    private const int SlotCount = 20;

    private const string Records = """
        record :Vec as { x: :Number default 0, y: :Number default 0 }
        record :Body as {
          position: :Vec default :Vec(x: 0, y: 0)
          speed: :Number default 0
          heading: :Number default 0
          mass: :Number default 2
          energy: :Number computed by speed * mass
        }
        """;

    // Upper bounds of the bytes allocated per handler of each path and number of handlers, read minus nothing. A path that
    // allocates less lowers its bound in the same change.
    private static readonly Dictionary<ReadPath, double> ByteBudgets = new()
    {
        [ReadPath.External] = 64,
        [ReadPath.Resolver] = 5_200,
        [ReadPath.Model] = 1_350,
        [ReadPath.SparseResolver] = 4_100,
        [ReadPath.SparseModel] = 1_300,
        [ReadPath.Unchanged] = 0,
        [ReadPath.Store] = 450,
        [ReadPath.Argument] = 0,
    };

    private enum ReadPath
    {
        External,
        Resolver,
        Model,
        SparseResolver,
        SparseModel,
        Unchanged,
        Store,
        Argument,
    }

    [TestMethod]
    [TestCategory("Performance")]
    [TestCategory("Allocation")]
    public void HostDataReadCostPerPath()
    {
        var lines = new List<string>();
        var failures = new List<string>();
        foreach (var path in Enum.GetValues<ReadPath>())
        {
            foreach (var handlers in new[] { 1, 3 })
            {
                var nothing = Measure(path, handlers, reads: false);
                var reads = Measure(path, handlers, reads: true);
                double perHandler = handlers * MeasuredFrames;
                var microseconds = Math.Max(0, reads.Ticks - nothing.Ticks) * 1_000_000.0 / Stopwatch.Frequency / perHandler;
                var bytes = (reads.Bytes - nothing.Bytes) / perHandler;
                var baseline = nothing.Ticks * 1_000_000.0 / Stopwatch.Frequency / perHandler;
                lines.Add($"{path} x{handlers}: nothing {baseline:0.00} µs, reads +{microseconds:0.00} µs, +{bytes:0.0} bytes per handler");
                if (bytes > ByteBudgets[path]) failures.Add($"{path} x{handlers}: {bytes:0.0} bytes per handler exceed {ByteBudgets[path]}");
            }
        }

        Console.WriteLine("Host data reads per handler (C#):\n" + string.Join('\n', lines));
        Assert.IsEmpty(failures, string.Join('\n', failures));
    }

    // The steps of one resolve of a Record answer, timed apart: the direct check GesHandleStates.Check runs on a Record, and
    // for comparison the steps a document answer still takes.
    [TestMethod]
    [TestCategory("Performance")]
    public void ResolveStepBreakdown()
    {
        var type = GesSchemaSet.Parse([new GesSchemaSource("bots.gess", Schemas)]).HandleTypes.Single(type => type.Name == "Bot");
        var declaration = type.Resolved.State!;
        var record = Body(7);
        Assert.IsNull(GesSchemaValueCheck.Failing(record.AsMap()!, declaration, out var chosen));
        var shaped = GesSchemaValues.DocumentShapes(declaration, record, chosen);
        var text = new GesDocument(shaped).Print();
        var syntax = GesDocumentReader.Read(text);
        var value = GesDocumentReading.Read(syntax, out _);
        const int rounds = 3000;
        var lines = new List<string>();

        void Step(string name, Action body)
        {
            for (var round = 0; round < 300; round++) body();
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var round = 0; round < rounds; round++) body();
            var elapsed = Stopwatch.GetTimestamp() - start;
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            lines.Add($"{name}: {elapsed * 1_000_000.0 / Stopwatch.Frequency / rounds:0.00} µs, {(double)bytes / rounds:0.0} bytes");
        }

        Step("value check", () => GesSchemaValueCheck.Failing(record.AsMap()!, declaration, out _));
        Step("value shapes", () => GesSchemaValues.DocumentShapes(declaration, record, chosen));
        Step("normalize, defaults", () => GesSchemaValues.NormalizeState(declaration, shaped, type.Declarations, chosen, derive: false));
        Step("normalize, computed", () => GesSchemaValues.NormalizeState(declaration, shaped, type.Declarations, chosen, derive: true));
        Step("document answer: read syntax", () => GesDocumentReader.Read(text));
        Step("document answer: read values", () => GesDocumentReading.Read(syntax, out _));
        Step("document answer: check", () => GesSchemaDocumentCheck.Failing(syntax.Lines, syntax.Root!, declaration, null, out _));
        Console.WriteLine("Resolve steps of one Record answer (C#):\n" + string.Join('\n', lines));
    }

    private static string Script(ReadPath path, int handlers, bool reads)
    {
        var lines = new List<string> { "module main" };
        string parameter;
        switch (path)
        {
            case ReadPath.External:
                parameter = "body as :XBody";
                break;
            case ReadPath.Resolver or ReadPath.Model:
                parameter = "body as @Bot";
                break;
            case ReadPath.SparseResolver or ReadPath.SparseModel:
                parameter = "body as @Part";
                break;
            case ReadPath.Unchanged:
                parameter = "body as @Rig";
                break;
            case ReadPath.Store:
                lines.Add(Records);
                lines.Add("handle @Bot of :Body with id :Number integer between 0 and 65535");
                lines.Add(
                    "on Write(x as :Number, y as :Number, speed as :Number, heading as :Number) { transaction { set @Bot(1).position to :Vec(x: x, y: y)\nset @Bot(1).speed to speed\nset @Bot(1).heading to heading } }");
                parameter = "body as @Bot";
                break;
            default:
                lines.Add(Records);
                parameter = "body as :Body";
                break;
        }

        var read = Sparse(path) ? SparseRead : Read;
        lines.Add($"on Probe({parameter}) {{ {read}\nemit Out(value: sum) }}");
        for (var index = 0; index < handlers; index++)
        {
            lines.Add(reads ? $"on Read({parameter}) {{ {read}\nif sum < 0 {{ emit Out(value: sum) }} }}" : $"on Read({parameter}) {{ if 1 < 0 {{ emit Out(value: 0) }} }}");
        }

        return string.Join('\n', lines);
    }

    private static bool Sparse(ReadPath path) => path is ReadPath.SparseResolver or ReadPath.SparseModel;

    private const string ExternalSchemas = """
        external :XVec as { x: :Number, y: :Number }
        external :XBody as { position: :XVec, speed: :Number, heading: :Number, mass: :Number, energy: :Number }
        """;

    private readonly record struct Sample(long Ticks, long Bytes);

    private static Sample Measure(ReadPath path, int handlers, bool reads)
    {
        var builder = new GesProgramBuilder();
        var hostBuilder = GameEventScriptHost.CreateBuilder();
        var resolver = new Resolver();
        var external = new BodyValue();
        switch (path)
        {
            case ReadPath.External:
                builder.WithSchemas(GesSchemaSet.Parse(ExternalSchemas)).WithImports(":XBody", ":XVec");
                break;
            case ReadPath.Resolver or ReadPath.Model:
                var set = GesSchemaSet.Parse([new GesSchemaSource("bots.gess", Schemas)]);
                var bot = set.HandleTypes.Single(type => type.Name == "Bot");
                builder.ImportHandles(set);
                resolver.Model = path == ReadPath.Model ? new BodyModel(bot.Resolved.State!.Public.Hash) : null;
                hostBuilder.WithHandleResolver(bot, resolver);
                break;
            case ReadPath.SparseResolver or ReadPath.SparseModel:
                var parts = GesSchemaSet.Parse([new GesSchemaSource("parts.gess", PartSchemas)]);
                var part = parts.HandleTypes.Single(type => type.Name == "Part");
                builder.ImportHandles(parts);
                resolver.Part = path == ReadPath.SparseModel ? new PartModel(part.Resolved.State!.Public.Hash) : null;
                resolver.Sparse = true;
                hostBuilder.WithHandleResolver(part, resolver);
                break;
            case ReadPath.Unchanged:
                var rigs = GesSchemaSet.Parse([new GesSchemaSource("rigs.gess", RigSchemas)]);
                var rig = rigs.HandleTypes.Single(type => type.Name == "Rig");
                builder.ImportHandles(rigs);
                resolver.Model = new BodyModel(rig.Resolved.State!.Public.Hash) { Tick = 1 };
                resolver.Revision = 1;
                hostBuilder.WithHandleResolver(rig, resolver);
                break;
        }

        var program = builder.AddScript(Script(path, handlers, reads)).Compile();
        var host = hostBuilder.Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        var output = new Out();
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), output);
        var handle = GesHandle.Create(Sparse(path) ? "Part" : path == ReadPath.Unchanged ? "Rig" : "Bot", GesValue.GesInteger(1));
        long tick = 0;

        GesValue Argument() => path switch
        {
            ReadPath.External => GesValue.GesExternal(external),
            ReadPath.Resolver or ReadPath.Model or ReadPath.SparseResolver or ReadPath.SparseModel or ReadPath.Unchanged or ReadPath.Store => GesValue.GesHandle(handle),
            _ => Body(tick, energy: true),
        };

        void Frame(string name)
        {
            tick++;
            resolver.Tick = tick;
            external.Tick = tick;
            if (path == ReadPath.Store)
            {
                var (x, y, speed, heading) = State(tick);
                host.Receive(GameEventScriptMessage.Create(
                    "Write",
                    [new("x", GesValue.GesFloat(x)), new("y", GesValue.GesFloat(y)), new("speed", GesValue.GesFloat(speed)), new("heading", GesValue.GesFloat(heading))]));
            }

            host.Receive(GameEventScriptMessage.Create(name, [new("body", Argument())]));
            host.RunToCompletion();
        }

        Frame("Probe");
        var state = State(path == ReadPath.Unchanged ? 1 : tick);
        var expected = Sparse(path) ? state.Speed + state.Heading + state.X : state.X + state.Y + state.Speed + state.Heading + (state.Speed * 2);
        CollectionAssert.AreEqual(new[] { expected }, output.Values, $"{path}: {string.Join(", ", output.Values)} at tick {tick}");
        for (var frame = 0; frame < WarmupFrames; frame++) Frame("Read");
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (var frame = 0; frame < MeasuredFrames; frame++) Frame("Read");
        var elapsed = Stopwatch.GetTimestamp() - start;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Assert.HasCount(1, output.Values, path.ToString());
        return new Sample(elapsed, bytes);
    }

    private static (double X, double Y, double Speed, double Heading) State(long tick) => (tick % 1000, tick * 3 % 1000, tick % 100, tick % 360);

    // A resolver answers the stored fields and the host derives the computed one; a message argument is a value the host
    // builds without a constructor, so it carries the computed field itself.
    private static GesValue Body(long tick, bool energy = false)
    {
        var (x, y, speed, heading) = State(tick);
        var position = GesValue.GesRecord("Vec", ("x", GesValue.GesFloat(x)), ("y", GesValue.GesFloat(y)));
        return energy
            ? GesValue.GesRecord(
                "Body",
                ("position", position),
                ("speed", GesValue.GesFloat(speed)),
                ("heading", GesValue.GesFloat(heading)),
                ("mass", GesValue.GesFloat(2)),
                ("energy", GesValue.GesFloat(speed * 2)))
            : GesValue.GesRecord("Body", ("position", position), ("speed", GesValue.GesFloat(speed)), ("heading", GesValue.GesFloat(heading)), ("mass", GesValue.GesFloat(2)));
    }

    private sealed class Resolver : IGesHandleResolver
    {
        public long Tick { get; set; }

        public BodyModel? Model { get; set; }

        public PartModel? Part { get; set; }

        public bool Sparse { get; set; }

        // The revision of a static object: a call that holds it is answered unchanged.
        public long? Revision { get; set; }

        public void Resolve(GesHandleResolveCall call)
        {
            if (Revision is { } revision)
            {
                if (call.HeldVersion.ValueKind == GesBytecodeTypeKind.Integer && call.HeldVersion.AsInteger() == revision) call.SetUnchanged();
                else call.SetState(Model!, GesValue.GesInteger(revision));
            }
            else if (Part is { } part)
            {
                part.Tick = Tick;
                call.SetState(part);
            }
            else if (Sparse) call.SetState(PartRecord(Tick));
            else if (Model is { } model)
            {
                model.Tick = Tick;
                call.SetState(model);
            }
            else call.SetState(Body(Tick));
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => null;
    }

    // A model as generated code holds it: its value is the Record of every field, the computed one included.
    private sealed class BodyModel(ulong hash) : IGesModel
    {
        public long Tick { get; set; }

        public string SchemaName => "Body";

        public ulong SchemaHash => hash;

        public GesValue ToGesValue() => Body(Tick, energy: true);

        public GesValue ToStoredValue() => Body(Tick);
    }

    // The stored fields of a part that are set: speed, heading and the first two slots.
    private static GesValue PartRecord(long tick)
    {
        var (x, y, speed, heading) = State(tick);
        return GesValue.GesRecord(
            "Part", ("speed", GesValue.GesFloat(speed)), ("heading", GesValue.GesFloat(heading)), ("slot1", GesValue.GesFloat(x)), ("slot2", GesValue.GesFloat(y)));
    }

    // A model as generated code holds it: one value per field, the absent slots nothing, left out of its Record.
    private sealed class PartModel(ulong hash) : IGesModel
    {
        private static readonly string[] Names = ["speed", "heading", .. Enumerable.Range(1, SlotCount).Select(slot => "slot" + slot)];

        private static readonly int[] Absentable = [.. Enumerable.Range(2, SlotCount)];

        public long Tick { get; set; }

        public string SchemaName => "Part";

        public ulong SchemaHash => hash;

        public GesValue ToGesValue()
        {
            var (x, y, speed, heading) = State(Tick);
            var values = new GesValue[Names.Length];
            values[0] = GesValue.GesFloat(speed);
            values[1] = GesValue.GesFloat(heading);
            values[2] = GesValue.GesFloat(x);
            values[3] = GesValue.GesFloat(y);
            for (var index = 4; index < values.Length; index++) values[index] = GesValue.GesNothing();
            return Present(values);
        }

        public GesValue ToStoredValue() => ToGesValue();

        // The generated helper: the Record without its absent optional fields.
        private static GesValue Present(GesValue[] values)
        {
            var absent = 0;
            foreach (var index in Absentable)
                if (values[index].IsNothing) absent++;
            if (absent == 0) return GesValue.GesRecord("Part", Names, values);
            var keys = new string[values.Length - absent];
            var kept = new GesValue[keys.Length];
            for (int index = 0, target = 0, next = 0; index < values.Length; index++)
            {
                if (next < Absentable.Length && Absentable[next] == index && values[Absentable[next++]].IsNothing) continue;
                keys[target] = Names[index];
                kept[target++] = values[index];
            }

            return GesValue.GesRecord("Part", keys, kept);
        }
    }

    private sealed class VecValue : IGesExternalValue
    {
        public static readonly GesExternalTypeDefinition Type = new(
            "XVec",
            [new GesExternalTypeFieldDefinition("x", GesBytecodeTypeKind.Float), new GesExternalTypeFieldDefinition("y", GesBytecodeTypeKind.Float)],
            []);

        public double X { get; set; }

        public double Y { get; set; }

        public GesExternalTypeDefinition Definition => Type;

        public GesValue? GetField(string fieldName) => fieldName switch
        {
            "x" => GesValue.GesFloat(X),
            "y" => GesValue.GesFloat(Y),
            _ => null,
        };
    }

    // The getters read the host's current object; the computed field is a getter too.
    private sealed class BodyValue : IGesExternalValue
    {
        public static readonly GesExternalTypeDefinition Type = new(
            "XBody",
            [
                new GesExternalTypeFieldDefinition("position", "XVec"),
                new GesExternalTypeFieldDefinition("speed", GesBytecodeTypeKind.Float),
                new GesExternalTypeFieldDefinition("heading", GesBytecodeTypeKind.Float),
                new GesExternalTypeFieldDefinition("mass", GesBytecodeTypeKind.Float),
                new GesExternalTypeFieldDefinition("energy", GesBytecodeTypeKind.Float),
            ],
            []);

        private readonly VecValue position = new();
        private double speed;
        private double heading;
        private const double Mass = 2;

        public long Tick
        {
            set
            {
                var state = State(value);
                position.X = state.X;
                position.Y = state.Y;
                speed = state.Speed;
                heading = state.Heading;
            }
        }

        public GesExternalTypeDefinition Definition => Type;

        public GesValue? GetField(string fieldName) => fieldName switch
        {
            "position" => GesValue.GesExternal(position),
            "speed" => GesValue.GesFloat(speed),
            "heading" => GesValue.GesFloat(heading),
            "mass" => GesValue.GesFloat(Mass),
            "energy" => GesValue.GesFloat(speed * Mass),
            _ => null,
        };
    }

    private sealed class Out : IGesNativeMessageHandler
    {
        public List<double> Values { get; } = [];

        public void Handle(GameEventScriptMessage message, GesContext context) => Values.Add(message.Arguments.GetAsNumber(0));
    }
}
