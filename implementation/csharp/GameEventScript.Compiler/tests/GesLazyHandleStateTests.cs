// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// Lazy handle states from model answers (specs/HostRuntime.md#lazy-records): which fields of a hand-written source the
// host and the VM read, which the value-based corpus cannot observe. A source that is asked for a field it should not
// need shows that a map was built.
[TestClass]
public sealed class GesLazyHandleStateTests
{
    private const string Schemas = """
        schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }
        projection :ProbeLabel of :Probe as { label, range }
        handle @Probe of :Probe with id :Number integer between 0 and 255 versioned by revision max 1000
        """;

    private const string Script = """
        module main
        on Read(probe as @Probe) { emit Out(value: probe.range as :Text) }
        on Viewed(probe as @Probe(:ProbeLabel)) { emit Out(value: probe.label) }
        on Cast(probe as @Probe) {
          let view be probe as :ProbeLabel
          emit Out(value: view.range as :Text)
        }
        on Group(squad, lead as @Probe) { emit Out(value: lead.range as :Text) }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("probes.gess", Schemas)]);

    private static GesHandleType Probe => Set.HandleTypes.Single(type => type.Name == "Probe");

    private static readonly GesRecordShape ProbeShape = new("Probe", ["label", "range", "armed"], [GesRecordFieldKind.Cached, GesRecordFieldKind.Plain, GesRecordFieldKind.Plain]);

    [TestMethod]
    public void AHandleMemberReadsOneFieldOfALazyState()
    {
        var resolver = new Models();
        var seen = Run(resolver, Message("Read"), Message("Read"));

        CollectionAssert.AreEqual(new[] { "120", "120" }, seen);
        // One read per message, each of the new revision the resolver answers: never the other fields, so no map is built.
        CollectionAssert.AreEqual(new[] { 0, 2, 0 }, resolver.Reads);
        Assert.AreEqual(2, resolver.Answers);
    }

    [TestMethod]
    public void AProjectedLazyStateIsALazyRecordOverTheState()
    {
        var resolver = new Models();
        var seen = Run(resolver, Message("Viewed"), Message("Cast"));

        CollectionAssert.AreEqual(new[] { "Alpha", "120" }, seen);
        // Each projection reads its taken fields to count them and the scripts read one of them through it; `armed`, which
        // the projections leave out, is never asked for, so neither state builds its map.
        Assert.AreEqual(0, resolver.Reads[2]);
        Assert.AreEqual(2, resolver.Reads[0]);
    }

    [TestMethod]
    public void HandleListsReadOnlyTheHandleAndNestedFieldsOfALazyArgument()
    {
        var resolver = new Models();
        var squad = new SquadSource();
        var message = GameEventScriptMessage.Create("Group",
            [new("squad", GesValue.GesRecord(squad)), new("lead", GesValue.GesHandle(GesHandle.Create("Probe", GesValue.GesInteger(1))))]);
        var seen = Run(resolver, message);

        CollectionAssert.AreEqual(new[] { "120" }, seen);
        // The plain `name` field is never read: collecting the Lists that hold handles walks only the nested `members`.
        Assert.AreEqual(0, squad.NameReads);
    }

    private static GameEventScriptMessage Message(string name)
        => GameEventScriptMessage.Create(name, [new("probe", GesValue.GesHandle(GesHandle.Create("Probe", GesValue.GesInteger(1))))]);

    private static List<string> Run(Models resolver, params GameEventScriptMessage[] messages)
    {
        var program = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes, GesHandleAccess.Unknown).AddScript(Script).Compile();
        var seen = new List<string>();
        var codes = new List<string>();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(Probe, resolver).WithRuntimeObserver(new Errors(codes)).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), new SeenHandler(seen));
        foreach (var message in messages)
        {
            Assert.IsTrue(host.Receive(message));
            host.RunToCompletion();
        }

        Assert.IsEmpty(codes, string.Join("|", codes));
        return seen;
    }

    // Answers a model of a new revision on every read, whose value is a lazy Record over a source counting its field reads.
    private sealed class Models : IGesHandleResolver
    {
        internal int[] Reads { get; } = new int[3];

        internal int Answers { get; private set; }

        public void Resolve(GesHandleResolveCall call)
        {
            Answers++;
            call.SetState(new ProbeModel(this), GesValue.GesInteger(Answers));
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => null;
    }

    private sealed class ProbeModel(Models owner) : IGesModel
    {
        public string SchemaName => "Probe";

        public ulong SchemaHash => Set.Schemas.Single(schema => schema.Name == "Probe").Hash;

        public GesValue ToGesValue() => GesValue.GesRecord(new ProbeSource(owner));

        public GesValue ToStoredValue() => ToGesValue();
    }

    private sealed class ProbeSource(Models owner) : IGesRecordSource
    {
        public GesRecordShape Shape => ProbeShape;

        public int PresentFieldCount => 3;

        public GesValue Field(int index)
        {
            owner.Reads[index]++;
            return index switch
            {
                0 => GesValue.GesText("Alpha"),
                1 => GesValue.GesInteger(120),
                _ => GesValue.GesBoolean(true),
            };
        }
    }

    private static readonly GesRecordShape SquadShape = new("Squad", ["name", "members"], [GesRecordFieldKind.Plain, GesRecordFieldKind.Nested]);

    private sealed class SquadSource : IGesRecordSource
    {
        private static readonly GesValue Members = GesValue.GesList(
            [GesValue.GesHandle(GesHandle.Create("Probe", GesValue.GesInteger(1))), GesValue.GesHandle(GesHandle.Create("Probe", GesValue.GesInteger(2)))]);

        internal int NameReads { get; private set; }

        public GesRecordShape Shape => SquadShape;

        public int PresentFieldCount => 2;

        public GesValue Field(int index)
        {
            if (index == 1) return Members;
            NameReads++;
            return GesValue.GesFloat(1.5);
        }
    }

    private sealed class Errors(List<string> codes) : IGesRuntimeObserver
    {
        public void RuntimeError(GesDiagnostic diagnostic) => codes.Add(diagnostic.Code);
    }

    private sealed class SeenHandler(List<string> seen) : IGesNativeMessageHandler
    {
        public void Handle(GameEventScriptMessage message, GesContext context) => seen.Add(message.Arguments.GetAsText(0));
    }
}
