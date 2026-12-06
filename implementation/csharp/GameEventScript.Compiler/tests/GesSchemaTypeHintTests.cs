// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

using GameEventScript.Api;
using GameEventScript.Runtime.Values;

namespace GameEventScript.Tests.Native.Compiler;

// The schema types a program knows through its declared handle types serve as parameter hints, casts and tests like script
// records, with their fields known to the validator; they have no constructor (specs/Schemas.md#schema-types-in-scripts).
[TestClass]
public sealed class GesSchemaTypeHintTests
{
    private const string Schemas = """
        schema :SensorContact as {
          range: :Quantity(m) between 0m and 1000m step 1cm
          hostile: :Boolean
        }
        schema :Radar as { contacts: :List(:SensorContact) max 8 }
        schema :Escort as { leader: @Ship, scout: @Ship(:ShipView), pilot: @Pilot, wingmen: :List(@Ship) max 4 }
        schema :Ship as {
          speed: :Number integer between 0 and 100
          radar: :Radar
          escorts: :Map(@Ship -> :Escort) max 2
          fast: :Boolean computed by speed > 50
        }
        projection :ShipView of :Ship as { speed }
        schema :Pilot as { name: :Text }
        schema :Lonely as { value: :Number integer between 0 and 9 }
        handle @Ship of :Ship with id :Number integer between 0 and 65535
        handle @Pilot of :Pilot with id :Number integer between 0 and 65535
        """;

    private const string Script = """
        module main
        on Seen(contact as :SensorContact) {
          if contact is :SensorContact { emit Out(value: contact.range as :Text) } else { emit Out(value: "nothing") }
        }
        on Probe(value) {
          let contact be value as :SensorContact
          emit Out(value: (value is :SensorContact) as :Text)
          emit Out(value: (contact is :SensorContact) as :Text)
        }
        """;

    private static readonly GesSchemaSet Set = GesSchemaSet.Parse([new GesSchemaSource("ships.gess", Schemas)]);

    private static GesValue Contact(double range) => GesValue.GesRecord("SensorContact", ("range", GesValue.GesFloat(range, GesQuantityUnit.UnitMeter)), ("hostile", GesValue.GesBoolean(true)));

    [TestMethod]
    public void AHintReachableOnlyThroughAFieldPassesItsRecords()
        => CollectionAssert.AreEqual(new[] { "12.5m" }, Run("Seen", "contact", Contact(12.5)));

    [TestMethod]
    public void AHintTurnsAnotherSchemasRecordOrANumberIntoNothing()
    {
        CollectionAssert.AreEqual(new[] { "nothing" }, Run("Seen", "contact", GesValue.GesRecord("Radar", ("contacts", GesValue.GesList([])))));
        CollectionAssert.AreEqual(new[] { "nothing" }, Run("Seen", "contact", GesValue.GesInteger(3)));
    }

    [TestMethod]
    public void CastsAndTestsWorkAsForScriptRecords()
    {
        CollectionAssert.AreEqual(new[] { "true", "true" }, Run("Probe", "value", Contact(1)));
        CollectionAssert.AreEqual(new[] { "false", "false" }, Run("Probe", "value", GesValue.GesInteger(3)));
    }

    [TestMethod]
    public void AnUnreachableSchemaTypeIsUnknown()
        => Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidTypeConstructor, Failure("on Go(value as :Lonely) { emit Out(value: value) }"));

    [TestMethod]
    public void ASchemaTypeHasNoConstructor()
        => Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidTypeConstructor, Failure("on Go { emit Out(value: :SensorContact(range: 1m, hostile: true)) }"));

    [TestMethod]
    public void AScriptRecordNamedLikeASchemaTypeIsADuplicate()
        => Assert.AreEqual(GesDiagnosticCodes.ValidateDuplicateType, Failure("record :SensorContact as { range: :Number }\non Go { emit Out(value: 1) }"));

    // The validator knows the fields with their types: a predicate over a Quantity field fails as over a script record's.
    [TestMethod]
    public void FieldsAreCheckedAsForScriptRecords()
    {
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidPredicate, Failure("record :Contact as { range: :Quantity(m) }\npredicate far(contact as :Contact) be contact.range", false));
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidPredicate, Failure("predicate far(contact as :SensorContact) be contact.range"));
        Assert.IsNotNull(Compile("predicate hostile(contact as :SensorContact) be contact.hostile"));
    }

    // A projection is a schema type too, with only the fields it takes.
    [TestMethod]
    public void AProjectionIsASchemaTypeWithItsFields()
    {
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidPredicate, Failure("predicate p(view as :ShipView) be view.speed"));
        Assert.IsNotNull(Compile("on Go(view as :ShipView) { if view is :ShipView { emit Out(value: view.speed) } }"));
    }

    // :Escort is reached only as the value of a Map field; a computed field reads with its result type.
    [TestMethod]
    public void MapValuesAndComputedFieldsAreKnown()
    {
        Assert.IsNotNull(Compile("on Go(escort as :Escort) { emit Out(value: escort) }"));
        Assert.IsNotNull(Compile("predicate p(ship as :Ship) be ship.fast"));
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidPredicate, Failure("predicate p(ship as :Ship) be ship.speed"));
    }

    // A handle field reads as its handle type: its members are checked against the projection and its meta members are
    // allowed, while a field of a handle type the program does not declare stays unknown.
    [TestMethod]
    public void AHandleFieldReadsAsItsHandleType()
    {
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidProjection, Failure("on Go(escort as :Escort) { emit Out(value: escort.scout.radar) }"));
        Assert.IsNotNull(Compile("on Go(escort as :Escort) { emit Out(value: escort.scout.speed + escort.leader.@id) }"));
        Assert.AreEqual(GesDiagnosticCodes.ValidateInvalidHandleUse, Failure("on Go(escort as :Escort) { emit Out(value: escort.wingmen.@id) }"));
        Assert.IsNotNull(Compile("on Go(escort as :Escort) { emit Out(value: escort.pilot.@id) }", ShipsOnly));
    }

    // A catalog type named like a reachable schema type is a duplicate, as a script record is.
    [TestMethod]
    public void ACatalogTypeNamedLikeASchemaTypeIsADuplicate()
    {
        var catalog = new GesDeclaredExternalTypeCatalog([new GesExternalTypeDefinition("SensorContact", [new GesExternalTypeFieldDefinition("x", "Number")], [])]);
        var builder = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes, GesHandleAccess.Unknown).WithExternalTypeCatalog(catalog);
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.AddScript("module main\non Go { emit Out(value: 1) }").Compile());
        Assert.AreEqual(GesDiagnosticCodes.ValidateDuplicateType, error.Diagnostics[0].Code);
    }

    // Two schema sets may share a schema type only with the same fields.
    [TestMethod]
    public void SchemaSetsDeclaringATypeDifferentlyConflict()
    {
        var other = GesSchemaSet.Parse([new GesSchemaSource("other.gess", """
            schema :SensorContact as { hostile: :Boolean }
            schema :Buoy as { contact: :SensorContact }
            handle @Buoy of :Buoy with id :Number integer between 0 and 65535
            """)]);
        var builder = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes, GesHandleAccess.Unknown).WithHandleTypes(other.HandleTypes, GesHandleAccess.Unknown);
        var error = Assert.ThrowsExactly<GesCompileException>(() => builder.AddScript("module main\non Go { emit Out(value: 1) }").Compile());
        Assert.AreEqual(GesDiagnosticCodes.ValidateDuplicateType, error.Diagnostics[0].Code);
        var same = GesSchemaSet.Parse([new GesSchemaSource("same.gess", """
            schema :SensorContact as {
              range: :Quantity(m) between 0m and 1000m step 1cm
              hostile: :Boolean
            }
            schema :Buoy as { contact: :SensorContact }
            handle @Buoy of :Buoy with id :Number integer between 0 and 65535
            """)]);
        Assert.IsNotNull(new GesProgramBuilder().WithHandleTypes(Set.HandleTypes).WithHandleTypes(same.HandleTypes).AddScript("module main\non Go { emit Out(value: 1) }").Compile());
    }

    private static readonly GesHandleType[] ShipsOnly = [.. Set.HandleTypes.Where(type => type.Name != "Pilot")];

    private static GameEventScriptProgram Compile(string script, bool withHandles = true) => Compile(script, withHandles ? Set.HandleTypes : []);

    private static GameEventScriptProgram Compile(string script, IEnumerable<GesHandleType> handleTypes)
    {
        var builder = new GesProgramBuilder().WithHandleTypes(handleTypes, GesHandleAccess.Unknown);
        return builder.AddScript("module main\n" + script).Compile();
    }

    private static string Failure(string script, bool withHandles = true)
        => Assert.ThrowsExactly<GesCompileException>(() => Compile(script, withHandles)).Diagnostics[0].Code;

    private static List<string> Run(string message, string label, GesValue value)
    {
        var program = new GesProgramBuilder().WithHandleTypes(Set.HandleTypes, GesHandleAccess.Unknown).AddScript(Script).Compile();
        var seen = new List<string>();
        var codes = new List<string>();
        var host = GameEventScriptHost.CreateBuilder().WithRuntimeObserver(new Errors(codes)).Build();
        host.Load(program);
        Assert.AreEqual(GesStartState.Ready, host.Start().State);
        host.Subscribe(GesMessageSignature.Create("Out", ["value"]), new SeenHandler(seen));
        Assert.IsTrue(host.Receive(GameEventScriptMessage.Create(message, [new(label, value)])));
        host.RunToCompletion();
        Assert.IsEmpty(codes, string.Join("|", codes));
        return seen;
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
