// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// A resolver answers a state with the geometry library's Box, Poly and Disc values, which the host checks as the schema's
// spatial fields, and the host adds the state's computed fields while the content hash stays over the stored ones
// (specs/HostRuntime.md#resolvers); the Markdown transport answers documents, which have no external values.
[TestClass]
public sealed class GesHostStateShapesTests
{
    private const string Schemas = """
        schema :Zone as {
          width: :Quantity(m) between 0m and 100m step 1cm
          area: :Box(m) {
            x between 0m and 100m step 1cm
            y between 0m and 100m step 1cm
          }
          outline: :Poly(m) max 8 {
            x between 0m and 100m step 1cm
            y between 0m and 100m step 1cm
          }
          reach: :Disc(m) {
            x between 0m and 100m step 1cm
            y between 0m and 100m step 1cm
            radius between 0m and 50m step 1cm
          }
          span: :Quantity(m) computed by width * 2
          square: :Box(m) computed by :Box(lower: :Point(x: 0m, y: 0m, z: 0m), upper: :Point(x: width, y: width, z: 0m))
        }
        schema :Plain as { width: :Quantity(m) between 0m and 100m step 1cm }
        handle @Field of :Zone with id :Number integer between 0 and 65535 versioned by hash(#ges)
        handle @Flat of :Plain with id :Number integer between 0 and 65535
        """;

    private const string Script = """
        module main
        on Read(field as @Field) {
          emit Out(value: field.area.upper.x as :Text)
          emit Out(value: :geometry.contains(field.area, :Point(2m, 3m)) as :Text)
          emit Out(value: :geometry.contains(field.outline, :Point(1m, 1m)) as :Text)
          emit Out(value: field.reach.radius as :Text)
          emit Out(value: field.span as :Text)
          emit Out(value: field.square.upper.y as :Text)
          let state be field as :Zone
          emit Out(value: state.span as :Text)
          emit Out(value: state.square.upper.x as :Text)
        }
        on Flat(flat as @Flat) { emit Out(value: flat.width as :Text) }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("zones.gess", Schemas)]);

    private static GesHandleType Field => Set.HandleTypes.Single(type => type.Name == "Field");

    private static GesHandleType Flat => Set.HandleTypes.Single(type => type.Name == "Flat");

    [TestMethod]
    public void AStateWithShapesAndComputedFieldsReads()
    {
        var (seen, codes) = Run(Zone(), null);

        Assert.IsEmpty(codes, string.Join("|", codes));
        CollectionAssert.AreEqual(new[] { "4m", "true", "true", "1.5m", "5m", "2.5m", "5m", "2.5m" }, seen, string.Join("|", seen));
    }

    [TestMethod]
    public void AShapeOfAnotherUnitOrOutsideItsAxesFails()
    {
        Assert.AreEqual(GesDiagnosticCodes.RuntimeInvalidHandleState, Failure(Zone(area: new GesBox(new GesPoint(0, 0), new GesPoint(4, 5)).ToValue(GesQuantityUnit.UnitSecond))));
        Assert.AreEqual(GesDiagnosticCodes.RuntimeInvalidHandleState, Failure(Zone(area: new GesBox(new GesPoint(0, 0), new GesPoint(4, 500)).ToValue(GesQuantityUnit.UnitMeter))));
        Assert.AreEqual(GesDiagnosticCodes.RuntimeInvalidHandleState, Failure(Zone(area: new GesBox(new GesPoint(0, 0, 0), new GesPoint(4, 5, 1)).ToValue(GesQuantityUnit.UnitMeter))));
        Assert.AreEqual(GesDiagnosticCodes.RuntimeInvalidHandleState, Failure(Zone(reach: new GesDisc(new GesPoint(1, 1), 80).ToValue(GesQuantityUnit.UnitMeter))));
    }

    [TestMethod]
    public void AShapeWhereTheSchemaDeclaresNoneFails()
    {
        var (seen, codes) = Run(null, GesValue.GesRecord("Plain", ("width", new GesBox(new GesPoint(0, 0), new GesPoint(1, 1)).ToValue(GesQuantityUnit.UnitMeter))));

        Assert.IsEmpty(seen);
        CollectionAssert.AreEqual(new[] { GesDiagnosticCodes.RuntimeInvalidHandleState }, codes);
    }

    [TestMethod]
    public void AnAnswerThatSetsAComputedFieldFails()
        => Assert.AreEqual(GesDiagnosticCodes.RuntimeInvalidHandleState, Failure(Zone(span: GesValue.GesFloat(5, GesQuantityUnit.UnitMeter))));

    [TestMethod]
    public void TheContentHashLeavesTheComputedFieldsOut()
    {
        var hash = GesSchemaValues.ContentHash(Field, Zone());
        Assert.AreEqual(hash, GesSchemaValues.ContentHash(Field, Zone(span: GesValue.GesFloat(5, GesQuantityUnit.UnitMeter))));

        // The resolver passes the hash of the stored fields, which the host's own hash of the answer must equal.
        var (seen, codes) = Run(Zone(), null, Bytes(hash));
        Assert.IsEmpty(codes, string.Join("|", codes));
        Assert.HasCount(8, seen);
    }

    private static GesValue Bytes(GesHash32 hash)
    {
        var bytes = new byte[GesHash32.Length];
        hash.CopyTo(bytes);
        return GesValue.GesBytes(bytes);
    }

    private static GesValue Zone(GesValue? area = null, GesValue? reach = null, GesValue? span = null)
    {
        var fields = new List<(string, GesValue)>
        {
            ("width", GesValue.GesFloat(2.5, GesQuantityUnit.UnitMeter)),
            ("area", area ?? new GesBox(new GesPoint(4, 5), new GesPoint(1, 1)).ToValue(GesQuantityUnit.UnitMeter)),
            ("outline", new GesPoly([new GesPoint(0, 0), new GesPoint(3, 0), new GesPoint(0, 3)]).ToValue(GesQuantityUnit.UnitMeter)),
            ("reach", reach ?? new GesDisc(new GesPoint(1, 1), 1.5).ToValue(GesQuantityUnit.UnitMeter)),
        };
        if (span is { } given) fields.Add(("span", given));
        return GesValue.GesRecord("Zone", [.. fields]);
    }

    private static string Failure(GesValue zone)
    {
        var (seen, codes) = Run(zone, null);
        Assert.IsEmpty(seen);
        return codes.Single();
    }

    private static (List<string> Seen, List<string> Codes) Run(GesValue? zone, GesValue? flat, GesValue version = default)
    {
        var program = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes, GesHandleAccess.Unknown).WithExternalTypeCatalog(GesGeometryLibrary.Catalog())
            .AddScript(Script).Compile();
        var seen = new List<string>();
        var codes = new List<string>();
        var host = GameEventScriptHost.CreateBuilder().WithHandleResolver(Field, new Answer(zone ?? default, version)).WithHandleResolver(Flat, new Answer(flat ?? default, default))
            .WithExternalTypeRegistry(GesGeometryLibrary.ExternalTypes()).WithExtensionRegistry(GesGeometryLibrary.Extensions()).WithRuntimeObserver(new Errors(codes)).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), new SeenHandler(seen));
        var message = zone is null ? "Flat" : "Read";
        var argument = zone is null ? "flat" : "field";
        var handle = GesHandle.Create(zone is null ? "Flat" : "Field", GesValue.GesInteger(1));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create(message, [new(argument, GesValue.GesHandle(handle))])));
        host.RunToCompletion();
        return (seen, codes);
    }

    private sealed class Answer(GesValue state, GesValue version) : IGesHandleResolver
    {
        public void Resolve(GesHandleResolveCall call)
        {
            if (version.IsNothing) call.SetState(state);
            else call.SetState(state, version);
        }

        public IReadOnlyList<GesHandle>? Handles(GesHandle? root) => null;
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
